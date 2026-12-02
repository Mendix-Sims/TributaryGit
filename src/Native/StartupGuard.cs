using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TributaryGit.Native
{
    /// <summary>
    ///     Makes startup failures visible on Windows. Without it, a missing native library (for example when only
    ///     TributaryGit.exe is copied without the DLLs next to it) makes the app close silently.
    /// </summary>
    internal static class StartupGuard
    {
        // Native libraries the app loads from its own folder. Without the first two no window can be drawn.
        private static readonly (string Name, string File)[] s_windowsLibraries =
        [
            ("libSkiaSharp", "libSkiaSharp.dll"),
            ("libHarfBuzzSharp", "libHarfBuzzSharp.dll"),
            ("av_libglesv2", "av_libglesv2.dll"),
            ("e_sqlite3", "e_sqlite3.dll"),
            ("libonigwrap", "libonigwrap.dll"),
        ];

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        private const uint MB_ICONERROR = 0x10;

        /// <summary>Returns false (after telling the user) when required files are missing next to the executable.</summary>
        public static bool CheckNativeLibraries()
        {
            if (!OperatingSystem.IsWindows())
                return true;

            var missing = new List<string>();
            foreach (var (name, file) in s_windowsLibraries)
            {
                // Same lookup the runtime uses for the real calls (app folder, or runtimes/ in development builds).
                if (NativeLibrary.TryLoad(name, typeof(StartupGuard).Assembly, null, out _))
                    continue;
                missing.Add(file);
            }

            if (missing.Count == 0)
                return true;

            ShowError(
                "TributaryGit can't start because these files are missing next to TributaryGit.exe:\n\n    "
                + string.Join("\n    ", missing)
                + "\n\nTributaryGit.exe needs the other files from its folder. Copy or extract the whole TributaryGit folder "
                + "(for example the complete TributaryGit-win-x64.zip), not only the .exe.\n\nFolder: "
                + AppContext.BaseDirectory);
            return false;
        }

        /// <summary>Tells the user that startup failed and where the details are, instead of closing silently.</summary>
        public static void ReportStartupFailure(Exception ex, string crashLogPath)
        {
            if (!OperatingSystem.IsWindows() || ex == null)
                return;

            var details = string.IsNullOrEmpty(crashLogPath) ? string.Empty : "\n\nDetails were saved to:\n" + crashLogPath;
            ShowError($"TributaryGit could not start.\n\n{ex.GetType().Name}: {(ex.InnerException ?? ex).Message}{details}");
        }

        private static void ShowError(string text)
        {
            try
            {
                MessageBoxW(IntPtr.Zero, text, "TributaryGit", MB_ICONERROR);
            }
            catch
            {
                // nothing else we can do
            }
        }
    }
}
