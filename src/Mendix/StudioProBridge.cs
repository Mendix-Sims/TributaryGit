using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TributaryGit.Mendix
{
    /// <summary>
    ///     Opens a model document (page, microflow, …) in Studio Pro.
    ///     Studio Pro has no command line or API for this, so TributaryGit does what a user would do: it finds the
    ///     Studio Pro window that has this app open (or opens the app), then runs Edit › Go to… with the document's
    ///     qualified name and picks the exact match. Windows only (UI Automation via the built-in PowerShell).
    /// </summary>
    public static partial class StudioProBridge
    {
        public static bool IsSupported => OperatingSystem.IsWindows();

        /// <summary>Module.Document - the only shape accepted (Mendix names are letters, digits and underscores).</summary>
        public static bool IsValidQualifiedName(string name) => !string.IsNullOrEmpty(name) && QualifiedNameRegex().IsMatch(name);

        /// <returns>null on success, otherwise a message for the user.</returns>
        public static async Task<string> OpenDocumentAsync(string mprFullPath, string qualifiedName, string branch)
        {
            if (!IsSupported)
                return "Opening documents in Studio Pro is only available on Windows.";
            if (!IsValidQualifiedName(qualifiedName))
                return $"'{qualifiedName}' is not a document name Studio Pro can go to.";

            var mpr = Path.GetFullPath(mprFullPath);
            if (!File.Exists(mpr) || !Path.GetExtension(mpr).Equals(".mpr", StringComparison.OrdinalIgnoreCase))
                return "The app's .mpr file was not found.";
            if (!string.IsNullOrEmpty(branch) && !BranchRegex().IsMatch(branch))
                branch = string.Empty;

            var script = Path.Combine(Path.GetTempPath(), $"tributarygit-studiopro-{Guid.NewGuid():N}.ps1");
            try
            {
                await File.WriteAllTextAsync(script, Script, new System.Text.UTF8Encoding(true)).ConfigureAwait(false);

                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetTempPath(),
                };
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-NonInteractive");
                psi.ArgumentList.Add("-ExecutionPolicy");
                psi.ArgumentList.Add("Bypass");
                psi.ArgumentList.Add("-File");
                psi.ArgumentList.Add(script);
                psi.ArgumentList.Add("-Mpr");
                psi.ArgumentList.Add(mpr);
                psi.ArgumentList.Add("-Name");
                psi.ArgumentList.Add(qualifiedName);
                psi.ArgumentList.Add("-Branch");
                psi.ArgumentList.Add(string.IsNullOrEmpty(branch) ? "-" : branch);

                using var proc = Process.Start(psi)!;
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                var exited = proc.WaitForExitAsync();
                if (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromMinutes(6))).ConfigureAwait(false) != exited)
                {
                    try
                    { proc.Kill(true); }
                    catch { /* ignore */ }
                    return "Studio Pro did not respond in time.";
                }

                var result = ((await stdout.ConfigureAwait(false)) ?? string.Empty).Trim();
                var lastLine = result.Length == 0 ? string.Empty : result[(result.LastIndexOf('\n') + 1)..].Trim();
                return lastLine switch
                {
                    "OK" => null,
                    "NOTFOUND" => $"Studio Pro couldn't find {qualifiedName} (renamed, moved or deleted in the open version?).",
                    "TIMEOUT" => "Studio Pro took too long to open the app. Try again once it has finished loading.",
                    "NOWINDOW" => "Studio Pro's window could not be found.",
                    _ when lastLine.StartsWith("ERROR:", StringComparison.Ordinal) => "Studio Pro: " + lastLine[6..].Trim(),
                    _ => "Could not open the document in Studio Pro. " + ((await stderr.ConfigureAwait(false)) ?? string.Empty).Trim(),
                };
            }
            catch (Exception e)
            {
                return $"Could not open the document in Studio Pro: {e.Message}";
            }
            finally
            {
                try
                { File.Delete(script); }
                catch { /* best effort */ }
            }
        }

        [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]*$")]
        private static partial Regex QualifiedNameRegex();

        [GeneratedRegex(@"^[^\x00-\x1f'""`$]+$")]
        private static partial Regex BranchRegex();

        // Output: last line is OK | NOTFOUND | TIMEOUT | NOWINDOW | ERROR: message
        private const string Script = """
            param([string]$Mpr, [string]$Name, [string]$Branch)
            $ErrorActionPreference = 'Stop'
            try {
              Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
              $AE = [System.Windows.Automation.AutomationElement]
              $TS = [System.Windows.Automation.TreeScope]
              $CT = [System.Windows.Automation.ControlType]
              $menuCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::MenuItem)
              $itemCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::DataItem)
              $mprNorm = $Mpr.Replace('/', '\').ToLowerInvariant()

              function Find-StudioPro {
                $procs = @(Get-CimInstance Win32_Process -Filter "Name='studiopro.exe'")
                foreach ($p in $procs) {
                  if ($p.CommandLine -and $p.CommandLine.Replace('/', '\').ToLowerInvariant().Contains($mprNorm)) { return [int]$p.ProcessId }
                }
                # Opened from Studio Pro's own "Open App" dialog: match the branch in the window title.
                if ($Branch -ne '-') {
                  $hits = @(Get-Process studiopro -ErrorAction SilentlyContinue | Where-Object {
                    $_.MainWindowTitle -and ($_.MainWindowTitle.Contains("'$Branch'") -or $_.MainWindowTitle.Contains("($Branch,"))
                  })
                  if ($hits.Count -eq 1) { return [int]$hits[0].Id }
                }
                return 0
              }

              function Get-Window([int]$id) {
                $p = Get-Process -Id $id -ErrorAction SilentlyContinue
                if (-not $p -or $p.MainWindowHandle -eq 0) { return $null }
                return $AE::FromHandle($p.MainWindowHandle)
              }

              function Try-GoTo([int]$id) {
                $w = Get-Window $id
                if (-not $w) { return 'WAIT' }
                $edit = $w.FindAll($TS::Children, $menuCond) | Where-Object { $_.Current.Name -eq 'Edit' } | Select-Object -First 1
                if (-not $edit) {
                  $edit = $w.FindAll($TS::Descendants, $menuCond) | Where-Object { $_.Current.Name -eq 'Edit' } | Select-Object -First 1
                }
                if (-not $edit) { return 'WAIT' }
                $ec = $edit.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $ec.Expand(); Start-Sleep -Milliseconds 400
                $goto = $edit.FindAll($TS::Descendants, $menuCond) | Where-Object { $_.Current.Name -like 'Go to*' } | Select-Object -First 1
                if (-not $goto -or -not $goto.Current.IsEnabled) { $ec.Collapse(); return 'WAIT' }
                $goto.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()

                $box = $null
                for ($i = 0; $i -lt 20 -and -not $box; $i++) {
                  Start-Sleep -Milliseconds 150
                  $f = $AE::FocusedElement
                  if ($f -and $f.Current.ProcessId -eq $id -and $f.Current.ControlType -eq $CT::Edit) { $box = $f }
                }
                if (-not $box) { return 'WAIT' }

                $doc = $Name.Substring($Name.IndexOf('.') + 1)
                $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($doc)

                $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
                $popup = $box
                for ($i = 0; $i -lt 8; $i++) { $n = $walker.GetParent($popup); if (-not $n -or $n.Current.ControlType -eq $CT::Window) { break }; $popup = $n }

                $needle = "StorageObject = $Name,"
                for ($i = 0; $i -lt 25; $i++) {
                  Start-Sleep -Milliseconds 200
                  $match = $popup.FindAll($TS::Descendants, $itemCond) | Where-Object { $_.Current.Name.Contains($needle) } | Select-Object -First 1
                  if ($match) {
                    try { $match.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch {}
                    Start-Sleep -Milliseconds 200
                    try { $box.SetFocus() } catch {}
                    $f = $AE::FocusedElement
                    if (-not $f -or $f.Current.ProcessId -ne $id) { return 'ERROR: Studio Pro is not in front; click its window and try again.' }
                    Add-Type -AssemblyName System.Windows.Forms
                    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
                    return 'OK'
                  }
                }
                Add-Type -AssemblyName System.Windows.Forms
                [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
                return 'NOTFOUND'
              }

              function Activate([int]$id) {
                $w = Get-Window $id
                if (-not $w) { return }
                try {
                  $wp = $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
                  if ($wp.Current.WindowVisualState -eq [System.Windows.Automation.WindowVisualState]::Minimized) {
                    $wp.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal)
                  }
                } catch {}
                try { (New-Object -ComObject WScript.Shell).AppActivate($id) | Out-Null } catch {}
                try { $w.SetFocus() } catch {}
              }

              $id = Find-StudioPro
              $deadline = (Get-Date).AddSeconds(30)
              if ($id -eq 0) {
                # Not open: the .mpr file association starts the right Studio Pro version (Mendix Version Selector).
                Start-Process -FilePath $Mpr
                $deadline = (Get-Date).AddMinutes(5)
                while ($id -eq 0 -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 2; $id = Find-StudioPro }
                if ($id -eq 0) { 'TIMEOUT'; exit 0 }
              }

              while ($true) {
                Activate $id
                $r = Try-GoTo $id
                if ($r -ne 'WAIT') { Activate $id; $r; exit 0 }
                if ((Get-Date) -gt $deadline) { if (Get-Window $id) { 'TIMEOUT' } else { 'NOWINDOW' }; exit 0 }
                Start-Sleep -Seconds 2
              }
            } catch {
              "ERROR: $($_.Exception.Message)"
            }
            """;
    }
}
