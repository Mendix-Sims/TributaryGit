using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TributaryGit.Mendix
{
    /// <summary>Where to find something in Studio Pro (see <see cref="StudioProBridge"/>). Tried in this order: GoTo, Display, ExplorerPath, Fallback.</summary>
    public sealed class StudioProTarget
    {
        /// <summary>"Module.Document": Edit › Go to…, matched on the qualified name.</summary>
        public string GoTo { get; init; } = string.Empty;

        /// <summary>Edit › Go to…, matched on the text Studio Pro shows ("Domain model [Module]", "Navigation", …).</summary>
        public string Display { get; init; } = string.Empty;

        /// <summary>App Explorer path, "|"-separated ("Module|Settings", "@App|Styling|web|main.scss"); "**" = any folders in between
        /// ("Module|**|Page"). Also covers what Go to leaves out (Marketplace modules).</summary>
        public string ExplorerPath { get; init; } = string.Empty;

        /// <summary>Go to display text, tried last.</summary>
        public string Fallback { get; init; } = string.Empty;

        /// <summary>Shown in the menu: "Open in Studio Pro (Label)".</summary>
        public string Label { get; init; } = string.Empty;

        /// <summary>The module it belongs to (empty for app-level items).</summary>
        public string Module { get; init; } = string.Empty;

        /// <summary>
        ///     Element inside the document (a widget, entity, attribute, …), found with Edit › Find… on its name and selected
        ///     via Edit › Next Find Result. <see cref="FindDocument"/> is the document as the Find results show it
        ///     ("FinalInspection_Edit", "(Domain model)"). When it can't be found, the document itself is opened.
        /// </summary>
        public string FindText { get; init; } = string.Empty;
        public string FindDocument { get; init; } = string.Empty;

        /// <summary>The same document, with one of its elements to select.</summary>
        public StudioProTarget WithElement(string elementName, string documentAsFound)
        {
            if (string.IsNullOrEmpty(Module) || !StudioProBridge.IsSafeText(elementName) || !StudioProBridge.IsSafeText(documentAsFound))
                return this;
            return new()
            {
                GoTo = GoTo,
                Display = Display,
                ExplorerPath = ExplorerPath,
                Fallback = Fallback,
                Module = Module,
                FindText = elementName,
                FindDocument = documentAsFound,
                Label = $"{elementName} in {Label}",
            };
        }

        /// <summary>Go to leaves out Marketplace modules: for those, go straight to the App Explorer.</summary>
        public StudioProTarget WithoutGoTo() => ExplorerPath.Length == 0 ? this : new() { ExplorerPath = ExplorerPath, Fallback = Fallback, Label = Label, Module = Module, FindText = FindText, FindDocument = FindDocument };

        public bool IsValid =>
            (GoTo.Length > 0 || Display.Length > 0 || ExplorerPath.Length > 0) &&
            (GoTo.Length == 0 || StudioProBridge.IsValidQualifiedName(GoTo)) &&
            (Display.Length == 0 || StudioProBridge.IsSafeText(Display)) &&
            (Fallback.Length == 0 || StudioProBridge.IsSafeText(Fallback)) &&
            (FindText.Length == 0 || (StudioProBridge.IsSafeText(FindText) && StudioProBridge.IsSafeText(FindDocument) && StudioProBridge.IsSafeText(Module))) &&
            (ExplorerPath.Length == 0 || ExplorerPath.Split('|').All(x => x == "**" || StudioProBridge.IsSafeText(x)));

        /// <summary>What a model unit opens in Studio Pro, or null (folders, modules, …).</summary>
        public static StudioProTarget ForUnit(string type, string name, string module)
        {
            if (string.IsNullOrEmpty(module))
            {
                return type switch
                {
                    "Settings$ProjectSettings" => new() { Display = "Settings", Label = "App settings" },
                    "Navigation$NavigationDocument" => new() { Display = "Navigation", Label = "Navigation" },
                    "Security$ProjectSecurity" => new() { Display = "App security", Label = "App security" },
                    "Texts$SystemTextCollection" => new() { Display = "System texts", Label = "System texts" },
                    _ => null,
                };
            }

            switch (type)
            {
                case "Projects$Folder":
                case "Projects$ModuleImpl":
                case "Projects$Module":
                case "Projects$ProjectConversion":
                case "Projects$Project":
                    return null;
                case "DomainModels$DomainModel":
                    return Checked(new() { Display = $"Domain model [{module}]", ExplorerPath = $"{module}|Domain model", Label = $"{module} domain model", Module = module });
                case "Projects$ModuleSettings":
                    return Checked(new() { ExplorerPath = $"{module}|Settings", Label = $"{module} settings", Module = module });
                case "Security$ModuleSecurity":
                    // Studio Pro 10 lists it under the module; Studio Pro 11 edits module roles in App security.
                    return Checked(new() { ExplorerPath = $"{module}|Security", Fallback = "App security", Label = $"{module} security", Module = module });
            }

            if (string.IsNullOrEmpty(name))
                return null;

            return Checked(new() { GoTo = $"{module}.{name}", ExplorerPath = $"{module}|**|{name}", Label = $"{module}.{name}", Module = module });
        }

        /// <summary>What a file opens in Studio Pro (styling files, Java/JavaScript action sources), or null (vendorlib, widgets, .mpr, …).</summary>
        /// <param name="path">Repository-relative path with '/' separators.</param>
        public static StudioProTarget ForFile(string path)
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                return null;

            // theme/web/main.scss -> App › Styling › web › main.scss
            if (parts[0].Equals("theme", StringComparison.OrdinalIgnoreCase))
                return Checked(new() { ExplorerPath = $"@App|Styling|{string.Join('|', parts[1..])}", Label = $"App styling › {string.Join('/', parts[1..])}" });

            // themesource/atlas_core/web/main.scss -> Atlas_Core › Styling › web › main.scss
            if (parts[0].Equals("themesource", StringComparison.OrdinalIgnoreCase) && parts.Length >= 3)
                return Checked(new() { ExplorerPath = $"{parts[1]}|Styling|{string.Join('|', parts[2..])}", Label = $"{parts[1]} styling › {string.Join('/', parts[2..])}", Module = parts[1] });

            // javasource/mymodule/actions/DoIt.java, javascriptsource/mymodule/actions/DoIt.js -> the action document
            if ((parts[0].Equals("javasource", StringComparison.OrdinalIgnoreCase) || parts[0].Equals("javascriptsource", StringComparison.OrdinalIgnoreCase)) &&
                parts.Length == 4 && parts[2].Equals("actions", StringComparison.OrdinalIgnoreCase))
            {
                var name = Path.GetFileNameWithoutExtension(parts[3]);
                return Checked(new() { GoTo = $"{parts[1]}.{name}", ExplorerPath = $"{parts[1]}|**|{name}", Label = $"{parts[1]}.{name}", Module = parts[1] });
            }

            return null;
        }

        private static StudioProTarget Checked(StudioProTarget t) => t.IsValid ? t : null;
    }

    /// <summary>
    ///     Opens model documents, domain models, settings and styling files in Studio Pro.
    ///     Studio Pro has no command line or API for this, so TributaryGit does what a user would do: it finds the
    ///     Studio Pro window that has this app open (or opens the app), then uses Edit › Go to… or the App Explorer
    ///     search to open the item. Windows only (UI Automation via the built-in PowerShell).
    /// </summary>
    public static partial class StudioProBridge
    {
        public static bool IsSupported => OperatingSystem.IsWindows();

        /// <summary>Module.Document - the only shape accepted (Mendix names are letters, digits and underscores).</summary>
        public static bool IsValidQualifiedName(string name) => !string.IsNullOrEmpty(name) && QualifiedNameRegex().IsMatch(name);

        /// <summary>Names shown in Studio Pro / file names: letters, digits, spaces and a few punctuation marks only.</summary>
        public static bool IsSafeText(string text) => !string.IsNullOrEmpty(text) && text.Length <= 200 && SafeTextRegex().IsMatch(text);

        /// <summary>Opens <paramref name="target"/> for the Mendix app in <paramref name="repoPath"/>. null on success, else a message.</summary>
        public static async Task<string> OpenForRepositoryAsync(string repoPath, StudioProTarget target, string branch = null)
        {
            var mx = MendixProject.TryGet(repoPath);
            if (mx == null || target == null)
                return "This item can't be opened in Studio Pro.";

            var modules = await Task.Run(() =>
            {
                try
                {
                    return ModelSnapshot.Load(ModelSource.WorkingTree(mx.RepoPath), mx.MprRelPath)?.Modules();
                }
                catch
                {
                    return null;
                }
            }).ConfigureAwait(false) ?? [];

            // Go to doesn't list Marketplace modules: use the App Explorer for those right away.
            if (target.Module.Length > 0 && modules.TryGetValue(target.Module, out var fromMarketplace) && fromMarketplace)
                target = target.WithoutGoTo();

            if (string.IsNullOrEmpty(branch))
                branch = (await new Commands.QueryCurrentBranch(repoPath).GetResultAsync().ConfigureAwait(false))?.Trim();

            return await OpenAsync(mx.MprFullPath, target, branch, modules.Keys).ConfigureAwait(false);
        }

        /// <param name="modules">All module names of the app (keeps the App Explorer search inside the right module).</param>
        /// <returns>null on success, otherwise a message for the user.</returns>
        public static async Task<string> OpenAsync(string mprFullPath, StudioProTarget target, string branch, IEnumerable<string> modules)
        {
            if (!IsSupported)
                return "Opening items in Studio Pro is only available on Windows.";
            if (target is not { IsValid: true })
                return "This item can't be opened in Studio Pro.";

            var mpr = Path.GetFullPath(mprFullPath);
            if (!File.Exists(mpr) || !Path.GetExtension(mpr).Equals(".mpr", StringComparison.OrdinalIgnoreCase))
                return "The app's .mpr file was not found.";
            if (!string.IsNullOrEmpty(branch) && !BranchRegex().IsMatch(branch))
                branch = string.Empty;
            var moduleList = string.Join('|', (modules ?? []).Where(m => IsValidQualifiedName($"{m}.x")).Distinct());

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
                foreach (var arg in new[]
                {
                    "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
                    "-Mpr", mpr,
                    "-GoTo", Arg(target.GoTo),
                    "-Display", Arg(target.Display),
                    "-Explorer", Arg(target.ExplorerPath),
                    "-Fallback", Arg(target.Fallback),
                    "-FindText", Arg(target.FindText),
                    "-FindModule", Arg(target.Module),
                    "-FindDocument", Arg(target.FindDocument),
                    "-Modules", Arg(moduleList),
                    "-Branch", Arg(branch),
                })
                {
                    psi.ArgumentList.Add(arg);
                }

                // The scripts bring Studio Pro to the front; TributaryGit is in front (the user just clicked in it), so it may hand that on.
                if (OperatingSystem.IsWindows())
                {
                    try
                    { AllowSetForegroundWindow(-1); }
                    catch { /* best effort */ }
                }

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
                    "NOTFOUND" => $"Studio Pro couldn't find {target.Label} (renamed, moved or deleted in the open version?).",
                    "NOEXPLORER" => $"To open {target.Label}, show the App Explorer in Studio Pro (View › App Explorer) and try again.",
                    "TIMEOUT" => "Studio Pro took too long to open the app. Try again once it has finished loading.",
                    "NOWINDOW" => "Studio Pro's window could not be found.",
                    _ when lastLine.StartsWith("ERROR:", StringComparison.Ordinal) => "Studio Pro: " + lastLine[6..].Trim(),
                    _ => "Could not open it in Studio Pro. " + ((await stderr.ConfigureAwait(false)) ?? string.Empty).Trim(),
                };
            }
            catch (Exception e)
            {
                return $"Could not open it in Studio Pro: {e.Message}";
            }
            finally
            {
                try
                { File.Delete(script); }
                catch { /* best effort */ }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);

        private static string Arg(string value) => string.IsNullOrEmpty(value) ? "~" : value; // "-" alone would be read as a parameter name

        [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]*$")]
        private static partial Regex QualifiedNameRegex();

        [GeneratedRegex(@"^[@(A-Za-z0-9_][A-Za-z0-9_ .\-\[\]()]*$")]
        private static partial Regex SafeTextRegex();

        [GeneratedRegex(@"^[^\x00-\x1f'""`$]+$")]
        private static partial Regex BranchRegex();

        // Output: last line is OK | NOTFOUND | NOEXPLORER | TIMEOUT | NOWINDOW | ERROR: message
        private const string Script = """
            param([string]$Mpr, [string]$GoTo, [string]$Display, [string]$Explorer, [string]$Fallback, [string]$FindText, [string]$FindModule, [string]$FindDocument, [string]$Modules, [string]$Branch, [switch]$DryRun)
            $ErrorActionPreference = 'Stop'
            try {
              Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
              $AE = [System.Windows.Automation.AutomationElement]
              $TS = [System.Windows.Automation.TreeScope]
              $CT = [System.Windows.Automation.ControlType]
              $menuCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::MenuItem)
              $itemCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::DataItem)
              $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
              $mprNorm = $Mpr.Replace('/', '\').ToLowerInvariant()

              function Find-StudioPro {
                $procs = @(Get-CimInstance Win32_Process -Filter "Name='studiopro.exe'")
                foreach ($p in $procs) {
                  if ($p.CommandLine -and $p.CommandLine.Replace('/', '\').ToLowerInvariant().Contains($mprNorm)) { return [int]$p.ProcessId }
                }
                # Opened from Studio Pro's own "Open App" dialog: match the branch in the window title.
                if ($Branch -ne '~') {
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

              # The menu bar is a direct child of the window: much faster than searching the whole (large) UI tree.
              function Get-EditMenu($w) {
                $bar = $w.FindFirst($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Menu)))
                $nameCond = New-Object System.Windows.Automation.AndCondition($menuCond, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Edit')))
                if ($bar) { $e = $bar.FindFirst($TS::Children, $nameCond); if ($e) { return $e } }
                return $w.FindFirst($TS::Descendants, $nameCond)
              }

              # Keys are only sent when the keyboard focus is inside $scope (the Go to box or the App Explorer grid),
              # never to whatever else happens to have focus in Studio Pro.
              function Press([int]$id, $scope, [string]$keys) {
                $f = $AE::FocusedElement
                if (-not $f -or $f.Current.ProcessId -ne $id) { throw 'Studio Pro is not in front; click its window and try again.' }
                $inside = $false
                $e = $f
                for ($k = 0; $k -lt 30 -and $e; $k++) {
                  if ([System.Windows.Automation.Automation]::Compare($e, $scope)) { $inside = $true; break }
                  $e = $walker.GetParent($e)
                }
                if (-not $inside) { throw 'Studio Pro did not accept the selection; click its window and try again.' }
                [System.Windows.Forms.SendKeys]::SendWait($keys)
              }

              # Edit > Go to... ($qualified: match "StorageObject = Module.Name", else match the display text). WAIT | OK | NOTFOUND
              function Try-GoTo([int]$id, [string]$qualified, [string]$display) {
                $w = Get-Window $id
                if (-not $w) { return 'WAIT' }
                $edit = Get-EditMenu $w
                if (-not $edit) { return 'WAIT' }
                $ec = $edit.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $ec.Expand(); Start-Sleep -Milliseconds 250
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

                # Include the module in the search: the result list only builds the rows on screen, so a broad
                # search ("Domain model" in an app with 60 modules) can hide the one we want.
                if ($qualified) { $dot = $qualified.IndexOf('.'); $query = $qualified.Substring($dot + 1) + ' ' + $qualified.Substring(0, $dot); $needle = "StorageObject = $qualified," }
                else { $query = $display.Replace(' [', ' ').Replace(']', ''); $needle = "DisplayText = $display," }
                $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($query)

                $popup = $box
                for ($i = 0; $i -lt 8; $i++) { $n = $walker.GetParent($popup); if (-not $n -or $n.Current.ControlType -eq $CT::Window) { break }; $popup = $n }

                $lastCount = -1; $stable = 0
                for ($i = 0; $i -lt 25 -and $stable -lt 3; $i++) {
                  Start-Sleep -Milliseconds 150
                  $items = @($popup.FindAll($TS::Descendants, $itemCond))
                  if ($items.Count -eq $lastCount -and $i -ge 3) { $stable++ } else { $stable = 0 }
                  $lastCount = $items.Count
                  $match = $items | Where-Object { $_.Current.Name.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0 } | Select-Object -First 1
                  if (-not $match -and $items.Count -gt 0) {
                    try {
                      $ic = $walker.GetParent($items[0]).GetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern)
                      $prevItem = $null
                      for ($k = 0; $k -lt 500; $k++) {
                        $it = $ic.FindItemByProperty($prevItem, $null, $null)
                        if (-not $it) { break }
                        $prevItem = $it
                        if ($it.Current.Name.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                          try { $it.GetCurrentPattern([System.Windows.Automation.VirtualizedItemPattern]::Pattern).Realize() } catch {}
                          try { $it.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
                          $match = $it
                          break
                        }
                      }
                    } catch {}
                  }
                  if ($match) {
                    try { $match.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch {}
                    Start-Sleep -Milliseconds 200
                    try { $box.SetFocus() } catch {}
                    Press $id $popup '{ENTER}'
                    return 'OK'
                  }
                }
                try { Press $id $popup '{ESC}' } catch {}
                Start-Sleep -Milliseconds 300
                return 'NOTFOUND'
              }

              # App Explorer search. NOEXPLORER | OK | NOTFOUND
              function Try-Explorer([int]$id) {
                $w = Get-Window $id
                if (-not $w) { return 'NOEXPLORER' }
                $grid = $null
                foreach ($g in $w.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::DataGrid)))) {
                  try {
                    $first = $g.GetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern).FindItemByProperty($null, $null, $null)
                    if ($first -and $first.Current.Name -like "App '*'") { $grid = $g; break }
                  } catch {}
                }
                if (-not $grid) { return 'NOEXPLORER' }
                $search = $walker.GetParent($grid).FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit))) | Select-Object -First 1
                if (-not $search) { return 'NOEXPLORER' }
                $searchValue = $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)

                $segs = $Explorer.Split('|')
                $searchValue.SetValue($segs[$segs.Length - 1])
                $result = 'NOTFOUND'
                foreach ($wait in 800, 1500, 3000) {
                  # Large apps take a moment to filter the tree: walk again if the item isn't there yet.
                  Start-Sleep -Milliseconds $wait

                # Walk the filtered tree in order. Each next segment must be a direct child of the previous match:
                # rows are indented per level, and the first row after a match is always one level deeper.
                $ic = $grid.GetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern)
                $textCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Text)
                $i = 0; $prev = $null; $parentX = $null; $childX = $null
                for ($guard = 0; $guard -lt 5000; $guard++) {
                  $item = $ic.FindItemByProperty($prev, $null, $null)
                  if (-not $item) { break }
                  $prev = $item
                  try { $item.GetCurrentPattern([System.Windows.Automation.VirtualizedItemPattern]::Pattern).Realize() } catch {}
                  $name = $item.Current.Name
                  $text = $item.FindFirst($TS::Descendants, $textCond)
                  if (-not $name -or -not $text) { continue }
                  $x = $text.Current.BoundingRectangle.X
                  if ($i -gt 0 -and $x -le $parentX + 2) { $i = 0; $parentX = $null; $childX = $null }   # left the matched branch
                  if ($i -eq 0) {
                    $hit = if ($segs[0] -eq '@App') { $name -like "App '*'" } else { $name -ieq $segs[0] }
                    if ($hit) { $i = 1; $parentX = $x; $childX = $null }
                    if ($i -lt $segs.Length) { continue }
                  } elseif ($segs[$i] -eq '**') {
                    # any depth below the current match (document names are unique within a module)
                    if ($name -ine $segs[$i + 1]) { continue }
                    $i += 2; $parentX = $x; $childX = $null
                    if ($i -lt $segs.Length) { continue }
                  } else {
                    if ($null -eq $childX) { $childX = $x }
                    if ([Math]::Abs($x - $childX) -gt 2 -or $name -ine $segs[$i]) { continue }
                    $i++; $parentX = $x; $childX = $null
                    if ($i -lt $segs.Length) { continue }
                  }
                  try { $item.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
                  $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                  if ($DryRun) { $result = 'OK'; break }
                  try { $item.SetFocus() } catch { try { $grid.SetFocus() } catch {} }
                  Start-Sleep -Milliseconds 150
                  Press $id $grid '{ENTER}'
                  $result = 'OK'
                  break
                }
                if ($result -eq 'OK') { break }
                }
                Start-Sleep -Milliseconds 300
                try { $searchValue.SetValue('') } catch {}
                return $result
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
                # (Don't call SetFocus on the window: that hands keyboard focus to the desktop.)
                try { (New-Object -ComObject WScript.Shell).AppActivate($id) | Out-Null } catch {}
                Start-Sleep -Milliseconds 150
              }

              function Invoke-EditMenu([int]$id, [scriptblock]$pick) { return Invoke-Menu $id 'Edit' $pick }

              function Invoke-Menu([int]$id, [string]$menu, [scriptblock]$pick) {
                $w = Get-Window $id
                if (-not $w) { return $false }
                $edit = if ($menu -eq 'Edit') { Get-EditMenu $w } else {
                  $bar = $w.FindFirst($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Menu)))
                  if ($bar) { $bar.FindFirst($TS::Children, (New-Object System.Windows.Automation.AndCondition($menuCond, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $menu))))) }
                }
                if (-not $edit) { return $false }
                $ec = $edit.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $ec.Expand(); Start-Sleep -Milliseconds 250
                $item = $edit.FindAll($TS::Descendants, $menuCond) | Where-Object $pick | Select-Object -First 1
                if (-not $item -or -not $item.Current.IsEnabled) { $ec.Collapse(); return $false }
                $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                return $true
              }

              function Find-Control($root, $type, [string]$name) {
                $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)
                if ($name) { $c = New-Object System.Windows.Automation.AndCondition($c, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name))) }
                return $root.FindFirst($TS::Descendants, $c)
              }

              # An element inside the document: Edit > Find... on its name (match case, whole word), then select the row
              # before ours in Find Results and run Edit > Next Find Result, which opens the document and selects it.
              # OK | NOTFOUND
              function Try-Find([int]$id) {
                if (-not (Invoke-EditMenu $id { $_.Current.Name -like 'Find*' -and $_.Current.Name -notlike 'Find *' })) { return 'NOTFOUND' }
                # The dialog can be nested under other Studio Pro windows (Studio Pro 11 parents it to a hidden "Go To" window).
                $dlgCond = New-Object System.Windows.Automation.AndCondition(
                  (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)),
                  (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Find')))
                # The dialog takes the keyboard focus: walk up from the focused element to it.
                $dlg = $null
                for ($i = 0; $i -lt 30 -and -not $dlg; $i++) {
                  Start-Sleep -Milliseconds 100
                  $e = $AE::FocusedElement
                  for ($k = 0; $k -lt 12 -and $e -and $e.Current.ProcessId -eq $id; $k++) {
                    if ($e.Current.ControlType -eq $CT::Window -and $e.Current.Name -eq 'Find') { $dlg = $e; break }
                    $e = $walker.GetParent($e)
                  }
                }
                if (-not $dlg) { $w = Get-Window $id; if ($w) { $dlg = $w.FindFirst($TS::Descendants, $dlgCond) } }
                if (-not $dlg) { return 'NOTFOUND' }
                (Find-Control $dlg $CT::Edit $null).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($FindText)
                foreach ($option in 'Match case', 'Match whole word') {
                  $cb = Find-Control $dlg $CT::CheckBox $option
                  if ($cb) { $t = $cb.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern); if ($t.Current.ToggleState -ne 'On') { $t.Toggle() } }
                }
                (Find-Control $dlg $CT::Button 'Find').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                $script:findRan = $true

                # Wait for this search's rows (the Text column shows what was searched for), then look for ours.
                # A large app keeps adding rows for a moment: look again a few times before giving up.
                $rowName = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Mendix.Modeler.Core.View.ToolWindows.FindResultViewModel')
                $textCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Text)
                $w = Get-Window $id
                $grid = $null
                $until = (Get-Date).AddSeconds(6)   # no rows by then: nothing found
                while (-not $grid -and (Get-Date) -lt $until) {
                  Start-Sleep -Milliseconds 200
                  $first = $w.FindFirst($TS::Descendants, $rowName)
                  if (-not $first) { continue }
                  $cells = @($first.FindAll($TS::Descendants, $textCond) | ForEach-Object { $_.Current.Name })
                  if ($cells.Count -ge 5 -and $cells[4] -ieq $FindText) { $grid = $walker.GetParent($first) }
                }
                if (-not $grid) { return 'NOTFOUND' }

                $ic = $grid.GetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern)
                $target = $null; $before = $null; $lastSeen = -1
                foreach ($pause in 0, 700, 1200, 2000) {
                  Start-Sleep -Milliseconds $pause
                  $prev = $null; $before = $null; $seen = 0
                  for ($k = 0; $k -lt 3000; $k++) {
                    $row = $ic.FindItemByProperty($prev, $null, $null)
                    if (-not $row) { break }
                    $seen++
                    try { $row.GetCurrentPattern([System.Windows.Automation.VirtualizedItemPattern]::Pattern).Realize() } catch {}
                    # cells: #, Module, Document, Element, Text
                    $cells = @($row.FindAll($TS::Descendants, $textCond) | ForEach-Object { $_.Current.Name })
                    if ($cells.Count -ge 5 -and $cells[1] -ieq $FindModule -and $cells[2] -ceq $FindDocument -and $cells[4] -ceq $FindText) { $target = $row; break }
                    $before = $row; $prev = $row
                  }
                  if ($target -or $seen -eq $lastSeen) { break }   # found, or no new rows since the last look
                  $lastSeen = $seen
                }
                if (-not $target) { return 'NOTFOUND' }

                if ($before) {
                  $before.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                } else {
                  # ours is the first result: clear the selection so "next" is the first row
                  foreach ($sel in $grid.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()) {
                    try { $sel.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).RemoveFromSelection() } catch {}
                  }
                }
                Start-Sleep -Milliseconds 150
                if (-not (Invoke-EditMenu $id { $_.Current.Name -eq 'Next Find Result' })) { return 'NOTFOUND' }
                Start-Sleep -Milliseconds 400
                if (-not $target.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { return 'NOTFOUND' }
                return 'OK'
              }

              function Wait-GoTo([int]$id, [string]$qualified, [string]$display) {
                while ($true) {
                  Activate $id
                  $r = Try-GoTo $id $qualified $display
                  if ($r -ne 'WAIT') { return $r }
                  if ((Get-Date) -gt $script:deadline) { if (Get-Window $id) { return 'TIMEOUT' } else { return 'NOWINDOW' } }
                  Start-Sleep -Seconds 2
                }
              }

              $id = Find-StudioPro
              $script:deadline = (Get-Date).AddSeconds(30)
              if ($id -eq 0) {
                # Not open: the .mpr file association starts the right Studio Pro version (Mendix Version Selector).
                Start-Process -FilePath $Mpr
                $script:deadline = (Get-Date).AddMinutes(5)
                while ($id -eq 0 -and (Get-Date) -lt $script:deadline) { Start-Sleep -Seconds 2; $id = Find-StudioPro }
                if ($id -eq 0) { 'TIMEOUT'; exit 0 }
              }

              $r = 'NOTFOUND'
              if ($FindText -ne '~') {
                # wait until the app is loaded (the Edit menu works), then try the element itself
                for ($k = 0; $k -lt 150 -and (Get-Date) -lt $script:deadline; $k++) {
                  $w = Get-Window $id
                  if ($w -and (Get-EditMenu $w)) { break }
                  Start-Sleep -Seconds 2
                }
                Activate $id
                $r = Try-Find $id
                # Find brings its results to the front: show the Changes pane again.
                if ($script:findRan) { Start-Sleep -Milliseconds 300; [void](Invoke-Menu $id 'View' { $_.Current.Name -eq 'Changes' }) }
                if ($r -eq 'OK') { Activate $id; 'OK'; exit 0 }
              }
              if ($GoTo -ne '~') { $r = Wait-GoTo $id $GoTo $null }
              elseif ($Display -ne '~') { $r = Wait-GoTo $id $null $Display }
              if ($r -in @('TIMEOUT', 'NOWINDOW')) { $r; exit 0 }

              if ($r -ne 'OK' -and $Explorer -ne '~') {
                if ($GoTo -eq '~' -and $Display -eq '~') {
                  # Nothing tried yet: wait for the app to finish loading (Go to becomes available) before searching.
                  for ($k = 0; $k -lt 150 -and (Get-Date) -lt $script:deadline; $k++) {
                    $w = Get-Window $id
                    if ($w -and (Get-EditMenu $w)) { break }
                    Start-Sleep -Seconds 2
                  }
                }
                Activate $id
                $r = Try-Explorer $id
              }
              if ($r -ne 'OK' -and $Fallback -ne '~') { $r = Wait-GoTo $id $null $Fallback }
              Activate $id
              $r
            } catch {
              "ERROR: $($_.Exception.Message)"
            }
            """;

        /// <summary>
        ///     Runs App › Synchronize App Directory in the Studio Pro window that has <paramref name="mprFullPath"/> open,
        ///     so it picks up what a git action changed on disk. Does nothing when Studio Pro doesn't have the app open.
        ///     Doesn't bring Studio Pro to the front.
        /// </summary>
        /// <returns>OK | NOTOPEN | BUSY | FAILED (Studio Pro showed an error) | ERROR: message</returns>
        public static async Task<string> SyncAppDirectoryAsync(string mprFullPath, string branch)
        {
            if (!IsSupported)
                return "NOTOPEN";

            var mpr = Path.GetFullPath(mprFullPath);
            if (!File.Exists(mpr))
                return "NOTOPEN";
            if (string.IsNullOrEmpty(branch) || !BranchRegex().IsMatch(branch))
                branch = string.Empty;
            var appName = Path.GetFileNameWithoutExtension(mpr);
            if (appName.IndexOfAny(['\'', '"', '`', '$']) >= 0)
                appName = string.Empty;

            var script = Path.Combine(Path.GetTempPath(), $"tributarygit-studiopro-sync-{Guid.NewGuid():N}.ps1");
            try
            {
                await File.WriteAllTextAsync(script, SyncScript, new System.Text.UTF8Encoding(true)).ConfigureAwait(false);
                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetTempPath(),
                };
                foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Mpr", mpr, "-App", Arg(appName), "-Branch", Arg(branch) })
                    psi.ArgumentList.Add(arg);

                // The scripts bring Studio Pro to the front; TributaryGit is in front (the user just clicked in it), so it may hand that on.
                if (OperatingSystem.IsWindows())
                {
                    try
                    { AllowSetForegroundWindow(-1); }
                    catch { /* best effort */ }
                }

                using var proc = Process.Start(psi)!;
                var stdout = proc.StandardOutput.ReadToEndAsync();
                _ = proc.StandardError.ReadToEndAsync();
                var exited = proc.WaitForExitAsync();
                if (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(90))).ConfigureAwait(false) != exited)
                {
                    try
                    { proc.Kill(true); }
                    catch { /* ignore */ }
                    return "BUSY";
                }

                var result = ((await stdout.ConfigureAwait(false)) ?? string.Empty).Trim();
                return result.Length == 0 ? "ERROR: no output" : result[(result.LastIndexOf('\n') + 1)..].Trim();
            }
            catch (Exception e)
            {
                return $"ERROR: {e.Message}";
            }
            finally
            {
                try
                { File.Delete(script); }
                catch { /* best effort */ }
            }
        }

        /// <summary>How to recognise an element in Studio Pro's per-document change list.</summary>
        public sealed class ChangesElementHint
        {
            /// <summary>Studio Pro's "Local branch" / "Server" column: Added, Modified, Deleted, Moved or "-".</summary>
            public string Local { get; init; } = "-";
            public string Server { get; init; } = "-";

            /// <summary>Text Studio Pro shows in quotes (a name or caption), or empty.</summary>
            public string Quoted { get; init; } = string.Empty;

            /// <summary>Other text Studio Pro shows for it (an activity's entity), or empty.</summary>
            public string Contains { get; init; } = string.Empty;

            /// <summary>The start of Studio Pro's label ("Sequence flow", "Data grid 2"), or "activity" for microflow activities.</summary>
            public string Kind { get; init; } = string.Empty;

            /// <summary>Among equally good candidates: the how-manieth (0-based), in list order.</summary>
            public int Ordinal { get; init; }

            /// <summary>
            ///     Also double-click the element's row: for documents Studio Pro edits in their own window (App security,
            ///     App settings, Navigation, module security / settings), selecting the row does not open them.
            /// </summary>
            public bool Open { get; init; }
        }

        /// <summary>
        ///     Shows a document's changes in Studio Pro the way a user does it: Changes pane (via the merge banner's Show
        ///     conflicts), double-click the document's row (opens it and lists its changed elements), then select the
        ///     element's row, which makes Studio Pro select the element in the editor. Moves the mouse for the one
        ///     double-click and puts it back. Returns OK, NODOC (no such row), NOELEMENT (document shown, element not
        ///     found), NOPANE (no Changes list, e.g. no merge in progress), NOTOPEN, BUSY, NOFRONT (Studio Pro could not be
        ///     brought to the front, so nothing was clicked) or "ERROR: ...".
        /// </summary>
        public static Task<string> ShowInChangesPaneAsync(string mprFullPath, string branch, string item, string module, ChangesElementHint element)
        {
            if (!IsSafeText(item) || (!string.IsNullOrEmpty(module) && !IsSafeText(module)))
                return Task.FromResult("ERROR: unexpected document name");

            string Status(string s) => string.IsNullOrEmpty(s) || s == "-" ? "none" : Arg(Safe(s));
            string Safe(string s) => !string.IsNullOrEmpty(s) && s.Length <= 120 && s.IndexOfAny(['\r', '\n', '\0', '"', '`']) < 0 ? s : string.Empty;
            string[] args =
            [
                "-Item", item, "-Module", Arg(module ?? string.Empty),
                // "-" alone would be read as a parameter name: Studio Pro's "no change" goes as "none".
                "-Local", Status(element?.Local), "-Server", Status(element?.Server),
                "-Quoted", Arg(Safe(element?.Quoted)), "-Contains", Arg(Safe(element?.Contains)), "-Kind", Arg(Safe(element?.Kind)),
                "-Ordinal", (element?.Ordinal ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-WithElement", element == null ? "0" : "1",
                "-OpenElement", element?.Open == true ? "1" : "0",
            ];
            return RunAppScriptAsync(ShowInChangesScript, mprFullPath, branch, args, 90);
        }

        private static async Task<string> RunAppScriptAsync(string scriptText, string mprFullPath, string branch, string[] extraArgs, int timeoutSeconds)
        {
            if (!IsSupported)
                return "NOTOPEN";

            var mpr = Path.GetFullPath(mprFullPath);
            if (!File.Exists(mpr))
                return "NOTOPEN";
            if (string.IsNullOrEmpty(branch) || !BranchRegex().IsMatch(branch))
                branch = string.Empty;
            var appName = Path.GetFileNameWithoutExtension(mpr);
            if (appName.IndexOfAny(['\'', '"', '`', '$']) >= 0)
                appName = string.Empty;

            var script = Path.Combine(Path.GetTempPath(), $"tributarygit-studiopro-{Guid.NewGuid():N}.ps1");
            try
            {
                await File.WriteAllTextAsync(script, scriptText, new System.Text.UTF8Encoding(true)).ConfigureAwait(false);
                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetTempPath(),
                };
                foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Mpr", mpr, "-App", Arg(appName), "-Branch", Arg(branch) }.Concat(extraArgs))
                    psi.ArgumentList.Add(arg);

                // The scripts bring Studio Pro to the front; TributaryGit is in front (the user just clicked in it), so it may hand that on.
                if (OperatingSystem.IsWindows())
                {
                    try
                    { AllowSetForegroundWindow(-1); }
                    catch { /* best effort */ }
                }

                using var proc = Process.Start(psi)!;
                var stdout = proc.StandardOutput.ReadToEndAsync();
                _ = proc.StandardError.ReadToEndAsync();
                var exited = proc.WaitForExitAsync();
                if (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds))).ConfigureAwait(false) != exited)
                {
                    try
                    { proc.Kill(true); }
                    catch { /* ignore */ }
                    return "BUSY";
                }

                var result = ((await stdout.ConfigureAwait(false)) ?? string.Empty).Trim();
                return result.Length == 0 ? "ERROR: no output" : result[(result.LastIndexOf('\n') + 1)..].Trim();
            }
            catch (Exception e)
            {
                return $"ERROR: {e.Message}";
            }
            finally
            {
                try
                { File.Delete(script); }
                catch { /* best effort */ }
            }
        }

        private const string ShowInChangesScript = """
            param([string]$Mpr, [string]$App, [string]$Branch, [string]$Item, [string]$Module, [string]$Local, [string]$Server,
                  [string]$Quoted, [string]$Contains, [string]$Kind, [int]$Ordinal, [string]$WithElement, [string]$OpenElement)
            $ErrorActionPreference = 'Stop'
            try {
              Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
              Add-Type @"
            using System; using System.Runtime.InteropServices;
            public static class TgMouse {
              [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
              [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
              [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
              [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
              [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
              [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
              [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
              [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
              [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
              [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
              [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
              [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
              [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
              [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
              public struct POINT { public int X; public int Y; }
            }
            "@
              # Screen positions from UI Automation are physical pixels: click in the same units.
              [TgMouse]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
              foreach ($v in 'Module', 'Local', 'Server', 'Quoted', 'Contains', 'Kind') { if ((Get-Variable $v).Value -eq '~') { Set-Variable $v '' } }
              if ($Local -eq 'none') { $Local = '-' }
              if ($Server -eq 'none') { $Server = '-' }
              $AE = [System.Windows.Automation.AutomationElement]
              $TS = [System.Windows.Automation.TreeScope]
              $CT = [System.Windows.Automation.ControlType]
              $PC = [System.Windows.Automation.PropertyCondition]
              $True_ = [System.Windows.Automation.Condition]::TrueCondition
              $mprNorm = $Mpr.Replace('/', '\').ToLowerInvariant()

              $id = 0
              foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='studiopro.exe'")) {
                if ($p.CommandLine -and $p.CommandLine.Replace('/', '\').ToLowerInvariant().Contains($mprNorm)) { $id = [int]$p.ProcessId; break }
              }
              if ($id -eq 0 -and $App -ne '~' -and $Branch -ne '~') {
                $hits = @(Get-Process studiopro -ErrorAction SilentlyContinue | Where-Object { $t = $_.MainWindowTitle; $t -and $t.StartsWith("$App (") -and ($t.Contains("'$Branch'") -or $t.Contains("($Branch,")) })
                if ($hits.Count -eq 1) { $id = [int]$hits[0].Id }
              }
              if ($id -eq 0) { 'NOTOPEN'; exit 0 }
              $p = Get-Process -Id $id -ErrorAction SilentlyContinue
              if (-not $p -or $p.MainWindowHandle -eq 0) { 'NOTOPEN'; exit 0 }
              $h = $p.MainWindowHandle
              if ([TgMouse]::IsIconic($h)) { [TgMouse]::ShowWindow($h, 9) | Out-Null; Start-Sleep -Milliseconds 400 }
              $w = $AE::FromHandle($h)

              # The clicks use the real mouse, so Studio Pro must be in front: TributaryGit (in front when the user
              # double-clicks) allows this script to bring it forward. Before every click the point is checked to be Studio
              # Pro's - a click never lands in another window.
              function Bring-Front {
                for ($t = 0; $t -lt 3; $t++) {
                  if ([TgMouse]::GetForegroundWindow() -eq $h) { return $true }
                  if ([TgMouse]::IsIconic($h)) { [TgMouse]::ShowWindow($h, 9) | Out-Null }
                  [TgMouse]::SetForegroundWindow($h) | Out-Null
                  if ([TgMouse]::GetForegroundWindow() -ne $h) {
                    # Fallback: share input with the window in front for a moment, which lets the call through.
                    $fg = [TgMouse]::GetWindowThreadProcessId([TgMouse]::GetForegroundWindow(), [IntPtr]::Zero)
                    $me = [TgMouse]::GetCurrentThreadId()
                    if ($fg -ne 0 -and $fg -ne $me) {
                      [TgMouse]::AttachThreadInput($me, $fg, $true) | Out-Null
                      [TgMouse]::BringWindowToTop($h) | Out-Null; [TgMouse]::SetForegroundWindow($h) | Out-Null
                      [TgMouse]::AttachThreadInput($me, $fg, $false) | Out-Null
                    }
                  }
                  Start-Sleep -Milliseconds 150
                }
                return [TgMouse]::GetForegroundWindow() -eq $h
              }
              function Is-Ours([int]$x, [int]$y) {
                $pt = New-Object TgMouse+POINT; $pt.X = $x; $pt.Y = $y
                $hw = [TgMouse]::WindowFromPoint($pt)
                return $hw -ne [IntPtr]::Zero -and [TgMouse]::GetAncestor($hw, 2) -eq $h
              }
              # Double-clicks (or one click) at x,y - only when Studio Pro is in front there. $false = not clicked.
              function Click-At([int]$x, [int]$y, [int]$times) {
                if (-not (Is-Ours $x $y)) { Bring-Front | Out-Null; Start-Sleep -Milliseconds 100 }
                if (-not (Is-Ours $x $y)) { return $false }
                [TgMouse]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 60
                for ($i = 0; $i -lt $times; $i++) { [TgMouse]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 20; [TgMouse]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80 }
                return $true
              }

              # Open dialogs are closed first, the way their close button (X) does it - in Studio Pro that cancels them.
              # Toasts ("Notification Stack") are not dialogs. Nested dialogs close one by one.
              $winCond = New-Object $PC($AE::ControlTypeProperty, $CT::Window)
              # Toasts ("Notification Stack") and tooltips (class Popup) are not dialogs.
              function Get-Dialogs { return @($w.FindAll($TS::Children, $winCond) | Where-Object { $_.Current.Name -ne 'Notification Stack' -and $_.Current.ClassName -ne 'Popup' }) }
              # Returns $true when every dialog is gone. Also used later: "Show conflicts" opens an "Information" dialog
              # ("Unresolved conflicts are listed in the changes pane") that blocks every click until it is closed.
              function Close-Dialogs {
                for ($round = 0; $round -lt 6; $round++) {
                  $open = Get-Dialogs
                  if ($open.Count -eq 0) { return $true }
                  foreach ($d in $open) {
                    try { $d.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch {
                      $cancel = $d.FindAll($TS::Descendants, (New-Object $PC($AE::ControlTypeProperty, $CT::Button))) | Where-Object { $_.Current.Name -match '^(Cancel|Close|OK)$' } | Select-Object -First 1
                      if ($cancel) { try { $cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() } catch {} }
                    }
                  }
                  Start-Sleep -Milliseconds 250
                }
                return (Get-Dialogs).Count -eq 0
              }
              if (-not (Close-Dialogs)) { 'BUSY'; exit 0 }

              # One search for all buttons (a full search of Studio Pro's window takes about a second); then only their state is read.
              $script:buttons = $null
              function Find-Button($name) {
                if (-not $script:buttons) {
                  # Only the buttons used here, filtered by Studio Pro itself (much faster than reading every button).
                  $names = New-Object System.Windows.Automation.OrCondition(
                    (New-Object $PC($AE::NameProperty, 'Back')), (New-Object $PC($AE::NameProperty, 'Show conflicts')), (New-Object $PC($AE::NameProperty, 'Go to')))
                  $script:buttons = @($w.FindAll($TS::Descendants, (New-Object System.Windows.Automation.AndCondition((New-Object $PC($AE::ControlTypeProperty, $CT::Button)), $names))))
                }
                return $script:buttons | Where-Object { $_.Current.Name -eq $name } | Select-Object -First 1
              }
              function Is-Enabled($b) { try { return $b -and $b.Current.IsEnabled } catch { return $false } }
              function Click($b) { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
              $gridCond = New-Object $PC($AE::ClassNameProperty, 'CustomEtoDataGrid')
              $rowCond = New-Object $PC($AE::ControlTypeProperty, $CT::DataItem)
              # A document's list starts with an element row, or with a "Conflict #1 (list order)" header row.
              function Is-ElementList($g) {
                $first = $g.FindFirst($TS::Children, $rowCond)
                return $first -and $first.Current.Name -match '\.Conflict(Detail|Header)Row$|DetailRow$'
              }
              # Opened = the pane now lists the document's elements. (The toolbar is rebuilt then: a button found before cannot tell.)
              function Is-DetailOpen {
                try { $g = Get-Grid; return $g -and (Is-ElementList $g) } catch { return $false }
              }
              # The Changes pane is looked up once; the list inside it is replaced when a document is opened, and found
              # again from the pane (about 15 ms, against about 500 ms for a search of the whole window).
              $script:pane = $null
              function Get-Grid {
                if ($script:pane) { try { $g = $script:pane.FindFirst($TS::Descendants, $gridCond); if ($g) { return $g } } catch { } }
                $g = $w.FindFirst($TS::Descendants, $gridCond)
                if ($g) {
                  $e = $g
                  for ($i = 0; $i -lt 8 -and $e; $i++) {
                    $e = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($e)
                    if ($e -and $e.Current.ClassName -eq 'ToolWindow') { $script:pane = $e; break }
                  }
                }
                return $g
              }
              function Cells($row) { return @($row.FindAll($TS::Children, $True_) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -and -not $_.StartsWith('Item: ') }) }

              # 1. The Changes list: the merge banner's "Show conflicts" brings it up; from a document's list, go Back.
              # "Show conflicts" shows the Changes pane filtered to the conflicted documents (a short list instead of every
              # change). It reloads the list: wait until it has settled before touching it.
              $show = Find-Button 'Show conflicts'
              if (Is-Enabled $show) { Click $show }
              $back = Find-Button 'Back'
              if (Is-Enabled $back) { Click $back }
              $grid = $null; $lastCount = -1
              for ($k = 0; $k -lt 50; $k++) {
                Start-Sleep -Milliseconds 150
                if ((Get-Dialogs).Count -gt 0) { if (-not (Close-Dialogs)) { 'BUSY'; exit 0 }; $lastCount = -1; continue }
                $grid = Get-Grid
                if (-not $grid) { continue }
                # Settled = the same list, with the same number of rows, twice in a row.
                $count = "$($grid.GetRuntimeId() -join '.')/$($grid.GetCurrentPattern([System.Windows.Automation.GridPattern]::Pattern).Current.RowCount)"
                # (Still a document's element list = "Back" has not taken effect yet.)
                if ($count -eq $lastCount -and -not $count.EndsWith('/0') -and -not (Is-ElementList $grid)) { break }
                $lastCount = $count
              }
              if (-not $grid) { 'NOPANE'; exit 0 }
              if (-not (Close-Dialogs)) { 'BUSY'; exit 0 }

              # 2. The document's row, scrolled fully into view.
              function Is-DocRow($row) {
                $c = Cells $row
                if ($c -notcontains $Item) { return $false }
                if ($Module) { return $c -contains $Module }
                return @($c | Where-Object { $_ -ne $Item -and $_ -notmatch '^(Conflicted|Modified|Added|Deleted|Moved)$' -and -not $_.StartsWith('You ') }).Count -eq 0
              }
              $gr = $grid.Current.BoundingRectangle
              $sp = $grid.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
              $docRow = $null
              $itemCond = New-Object $PC($AE::NameProperty, $Item)
              # Page by page from the top, like Page Down: a page never skips a row. (Scrolling to a percentage does: in the
              # "Show conflicts" view Studio Pro rounds it to whole percents, about 11 rows in a list of 1100.)
              $gridId = $grid.GetRuntimeId() -join '.'
              if ($sp.Current.VerticallyScrollable) { $sp.SetScrollPercent(-1, 0); Start-Sleep -Milliseconds 60 }
              for ($page = 0; $page -lt 500 -and -not $docRow; $page++) {
                # Studio Pro may replace the list after "Show conflicts" (a list found too early stays empty): use the current one.
                $now = Get-Grid
                if ($now -and ($now.GetRuntimeId() -join '.') -ne $gridId) {
                  $grid = $now; $gridId = $grid.GetRuntimeId() -join '.'
                  $gr = $grid.Current.BoundingRectangle
                  $sp = $grid.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
                  if ($sp.Current.VerticallyScrollable) { $sp.SetScrollPercent(-1, 0); Start-Sleep -Milliseconds 60 }
                }
                # Only cells named like the document are looked at (reading every row's cells is slow).
                foreach ($hit in $grid.FindAll($TS::Descendants, $itemCond)) {
                  $r = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($hit)
                  if (-not $r -or -not (Is-DocRow $r)) { continue }
                  $rb = $r.Current.BoundingRectangle
                  if ($rb.Top -ge $gr.Top -and $rb.Bottom -le $gr.Bottom) { $docRow = $r; break }
                }
                if ($docRow -or -not $sp.Current.VerticallyScrollable) { break }
                $before = $sp.Current.VerticalScrollPercent
                if ($before -ge 99.999) { break }
                $sp.Scroll([System.Windows.Automation.ScrollAmount]::NoAmount, [System.Windows.Automation.ScrollAmount]::LargeIncrement)
                Start-Sleep -Milliseconds 40
                if ($sp.Current.VerticalScrollPercent -eq $before) { break }
              }
              if (-not $docRow) { 'NODOC'; exit 0 }

              # 3. Open it like a user: a click (activates Studio Pro), then a double-click. The mouse is put back.
              $cell = $docRow.FindFirst($TS::Children, (New-Object $PC($AE::NameProperty, $Item)))
              $cb = $cell.Current.BoundingRectangle
              $x = [int]($cb.Left + $cb.Width / 2); $y = [int]($cb.Top + $cb.Height / 2)
              $old = New-Object TgMouse+POINT; [TgMouse]::GetCursorPos([ref]$old) | Out-Null
              if (-not (Close-Dialogs)) { 'BUSY'; exit 0 }
              if (-not (Bring-Front)) { 'NOFRONT'; exit 0 }
              if (-not (Click-At $x $y 1)) { [TgMouse]::SetCursorPos($old.X, $old.Y) | Out-Null; 'NOFRONT'; exit 0 }
              Start-Sleep -Milliseconds 900
              $opened = $false
              for ($attempt = 0; $attempt -lt 3 -and -not $opened; $attempt++) {
                if (-not (Close-Dialogs)) { [TgMouse]::SetCursorPos($old.X, $old.Y) | Out-Null; 'BUSY'; exit 0 }
                if (-not (Click-At $x $y 2)) { [TgMouse]::SetCursorPos($old.X, $old.Y) | Out-Null; 'NOFRONT'; exit 0 }
                # The first double-click after the activating click often does not register: retry soon.
                $wait = if ($attempt -eq 0) { 5 } else { 12 }
                for ($k = 0; $k -lt $wait -and -not $opened; $k++) { Start-Sleep -Milliseconds 200; $opened = Is-DetailOpen }
                if (-not $opened) { Start-Sleep -Milliseconds 300 }
              }
              [TgMouse]::SetCursorPos($old.X, $old.Y) | Out-Null
              if (-not $opened) { 'NODOC'; exit 0 }
              if ($WithElement -ne '1') { 'OK'; exit 0 }

              # 4. The element's row in the document's list; selecting it selects the element in the editor.
              Start-Sleep -Milliseconds 400
              $grid = Get-Grid
              $ic = $grid.GetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern)
              $rows = @(); $seen = @{}; $row = $null
              for ($n = 0; $n -lt 3000; $n++) {
                $row = $ic.FindItemByProperty($row, $null, $null)
                if (-not $row) { break }
                $key = [string]::Join(',', $row.GetRuntimeId()); if ($seen.ContainsKey($key)) { break }; $seen[$key] = 1
                try { $row.GetCurrentPattern([System.Windows.Automation.VirtualizedItemPattern]::Pattern).Realize() } catch {}
                $c = Cells $row
                if ($c.Count -ge 3) { $rows += ,@($row, $c[0], $c[1], $c[2]) }
              }

              $best = -1; $cands = @()
              foreach ($rc in $rows) {
                $text = $rc[1]; $score = 0
                # Status columns: both as expected is best; Studio Pro may also split a change into a Local and a Server row.
                if ($rc[2] -eq $Local -and $rc[3] -eq $Server) { $score += 2 }
                elseif (($Local -ne '-' -and $rc[2] -eq $Local) -or ($Server -ne '-' -and $rc[3] -eq $Server)) { $score += 1 }
                # Names show bare ('grid5') or qualified ('Module.Entity_Association').
                if ($Quoted -and ($text.Contains("'$Quoted'") -or $text.Contains(".$Quoted'") -or $text.Contains('"' + $Quoted + '"'))) { $score += 10 }
                if ($Contains -and $text.Contains($Contains)) { $score += 3 }
                if ($Kind -eq 'activity') { if ($text -match ' activity( |$)') { $score += 4 } }
                elseif ($Kind -and $text.StartsWith($Kind, [StringComparison]::OrdinalIgnoreCase)) { $score += 4 }
                if ($score -gt $best) { $best = $score; $cands = @($rc[0]) } elseif ($score -eq $best) { $cands += $rc[0] }
              }
              if ($best -lt 1) { $cands = @() }   # nothing points at any row
              if ($cands.Count -eq 0) { 'NOELEMENT'; exit 0 }
              $pick = $cands[[Math]::Min($Ordinal, $cands.Count - 1)]
              try { $pick.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
              $pick.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()

              # Selecting the row selects the element in the open editor - but some documents (enumerations) are not opened
              # by the double-click: then "Go to", as a user would, opens the document at the selected element.
              if ($OpenElement -ne '1') {
                Start-Sleep -Milliseconds 300
                $tabCond = New-Object System.Windows.Automation.AndCondition((New-Object $PC($AE::ControlTypeProperty, $CT::TabItem)), (New-Object $PC($AE::NameProperty, "$Item [$Module]")))
                $tabOpen = $Module -and $w.FindFirst($TS::Descendants, $tabCond)
                if (-not $tabOpen) {
                  $scope = if ($script:pane) { $script:pane } else { $w }
                  $goTo = $scope.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.AndCondition((New-Object $PC($AE::ControlTypeProperty, $CT::Button)), (New-Object $PC($AE::NameProperty, 'Go to')))))
                  if ($goTo -and $goTo.Current.IsEnabled) { try { Click $goTo } catch { } }
                }
              }

              # Documents with their own window (App security, settings, navigation): a double-click on the row opens it.
              if ($OpenElement -eq '1') {
                Start-Sleep -Milliseconds 300
                $cellEl = @($pick.FindAll($TS::Children, $True_) | Where-Object { $_.Current.Name -and -not $_.Current.Name.StartsWith('Item: ') -and -not $_.Current.IsOffscreen }) | Select-Object -First 1
                if (-not $cellEl) { 'OK'; exit 0 }
                $rb = $cellEl.Current.BoundingRectangle
                $gr = $grid.Current.BoundingRectangle
                if ($rb.Top -lt $gr.Top -or $rb.Bottom -gt $gr.Bottom) { 'OK'; exit 0 }
                $x = [int]($rb.Left + [Math]::Min(60, $rb.Width / 2)); $y = [int]($rb.Top + $rb.Height / 2)
                $old = New-Object TgMouse+POINT; [TgMouse]::GetCursorPos([ref]$old) | Out-Null
                $clicked = Click-At $x $y 2
                [TgMouse]::SetCursorPos($old.X, $old.Y) | Out-Null
                if (-not $clicked) { 'NOFRONT'; exit 0 }
              }
              'OK'
            } catch {
              "ERROR: $($_.Exception.Message)"
            }
            """;

        /// <summary>The name Studio Pro's Changes pane shows for a document.</summary>
        public static string ChangesPaneName(string type, string name) => type switch
        {
            "Settings$ProjectSettings" or "Projects$ModuleSettings" => "Settings",
            "Navigation$NavigationDocument" => "Navigation",
            "Security$ProjectSecurity" or "Security$ModuleSecurity" => "Security",
            "DomainModels$DomainModel" => "Domain model",
            "Texts$SystemTextCollection" => "System texts",
            _ => name,
        };

        private const string SyncScript = """
            param([string]$Mpr, [string]$App, [string]$Branch)
            $ErrorActionPreference = 'Stop'
            try {
              Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
              $AE = [System.Windows.Automation.AutomationElement]
              $TS = [System.Windows.Automation.TreeScope]
              $CT = [System.Windows.Automation.ControlType]
              $menuCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::MenuItem)
              $mprNorm = $Mpr.Replace('/', '\').ToLowerInvariant()

              # The Studio Pro that has this .mpr open: by command line, else by window title ("App (Branch, ...)" /
              # "App (Merging ('Branch'), ...)"), and only when exactly one window matches.
              $id = 0
              foreach ($p in @(Get-CimInstance Win32_Process -Filter "Name='studiopro.exe'")) {
                if ($p.CommandLine -and $p.CommandLine.Replace('/', '\').ToLowerInvariant().Contains($mprNorm)) { $id = [int]$p.ProcessId; break }
              }
              if ($id -eq 0 -and $App -ne '~' -and $Branch -ne '~') {
                $hits = @(Get-Process studiopro -ErrorAction SilentlyContinue | Where-Object {
                  $t = $_.MainWindowTitle
                  $t -and $t.StartsWith("$App (") -and ($t.Contains("'$Branch'") -or $t.Contains("($Branch,"))
                })
                if ($hits.Count -eq 1) { $id = [int]$hits[0].Id }
              }
              if ($id -eq 0) { 'NOTOPEN'; exit 0 }

              $winCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)
              # Studio Pro's toasts ("Notification Stack") are a child window too, but not a dialog.
              function Get-Dialogs($w) { return @($w.FindAll($TS::Children, $winCond) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -ne 'Notification Stack' }) }

              # Studio Pro may be busy for a moment (saving, a dialog open): try a few times.
              for ($attempt = 0; $attempt -lt 5; $attempt++) {
                if ($attempt -gt 0) { Start-Sleep -Seconds 3 }
                $p = Get-Process -Id $id -ErrorAction SilentlyContinue
                if (-not $p -or $p.MainWindowHandle -eq 0) { 'NOTOPEN'; exit 0 }
                $w = $AE::FromHandle($p.MainWindowHandle)
                # Never start a sync on top of an open dialog (an error, a merge, a progress window...).
                if ((Get-Dialogs $w).Count -gt 0) { continue }
                $bar = $w.FindFirst($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Menu)))
                if (-not $bar) { continue }
                $appMenu = $bar.FindFirst($TS::Children, (New-Object System.Windows.Automation.AndCondition($menuCond, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'App')))))
                if (-not $appMenu -or -not $appMenu.Current.IsEnabled) { continue }
                $ec = $appMenu.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $ec.Expand(); Start-Sleep -Milliseconds 250
                $item = $appMenu.FindAll($TS::Descendants, $menuCond) | Where-Object { $_.Current.Name -eq 'Synchronize App Directory' } | Select-Object -First 1
                if (-not $item -or -not $item.Current.IsEnabled) { try { $ec.Collapse() } catch {}; continue }
                $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()

                # Wait for the sync to finish; Studio Pro reports a failed sync with an "Oops!" window.
                $quiet = 0
                for ($k = 0; $k -lt 300 -and $quiet -lt 8; $k++) {
                  Start-Sleep -Milliseconds 250
                  $names = Get-Dialogs $w
                  if ($names -contains 'Oops!' -or $names -contains 'Crash Report') { 'FAILED'; exit 0 }
                  if ($names.Count -eq 0) { $quiet++ } else { $quiet = 0 }
                }
                'OK'; exit 0
              }
              'BUSY'
            } catch {
              "ERROR: $($_.Exception.Message)"
            }
            """;
    }
}
