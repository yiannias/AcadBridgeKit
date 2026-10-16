using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;

namespace AcadBridge;

// Starts the product's Rust/egui window as a process owned by AutoCAD's main
// window, and brings an already-open one forward instead of starting a second.
//
// The product sets ExecutableName before first use. Everything else is generic.
internal static class UiLauncher
{
    // The window this AutoCAD session launched, if any. Only touched from
    // AutoCAD commands (one thread).
    private static Process? _window;

    // Program file the Rust window ships as, for example "acad_layer_ui.exe".
    public static string ExecutableName { get; set; } = "";

    // When the window from an earlier launch is still running, brings it forward
    // (restoring it if minimized) and says so on the command line instead of
    // launching a second one. Returns true when it did. Never throws.
    public static bool TryFocusExisting(Document document, string alreadyOpenMessage)
    {
        if (WindowInstance.Decide(IsAlive(_window)) != LaunchDecision.FocusExisting) return false;
        try
        {
            var handle = FindWindowOf(_window!);
            if (handle != IntPtr.Zero)
            {
                if (NativeMethods.IsIconic(handle)) NativeMethods.ShowWindow(handle, NativeMethods.SW_RESTORE);
                NativeMethods.SetForegroundWindow(handle);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"{BridgeServer.ProductName} could not bring its window forward: {ex.Message}");
        }
        try { document.Editor.WriteMessage($"\n{alreadyOpenMessage}"); }
        catch (Exception) { /* the command line is unavailable: nothing else to do */ }
        return true;
    }

    // Starts the window for the active drawing.
    //
    // beforeLaunch runs once the window is known to be needed and the executable
    // is found, before the owner window is read: the product starts its pipe and
    // stores its drawing snapshot there. extraArguments returns text appended to
    // the command line (a leading space included, or empty). onLaunched runs after
    // a successful process start.
    //
    // A missing program file, AutoCAD not being ready, or a failed process start is
    // reported through the outcome (and detail), not thrown.
    public static LaunchOutcome TryLaunch(
        Document document,
        string alreadyOpenMessage,
        Action beforeLaunch,
        Func<string> extraArguments,
        Action onLaunched,
        out string? detail)
    {
        detail = null;
        // The caller has already checked the document; this only guards a null.
        if (document is null)
        {
            detail = "no drawing is open";
            return LaunchOutcome.NotReady;
        }

        var executable = FindUiExecutable(out var searched);
        if (executable is null)
        {
            detail = searched;
            return LaunchOutcome.ExecutableNotFound;
        }

        // One window only; its snapshot is not replaced under it.
        if (TryFocusExisting(document, alreadyOpenMessage)) return LaunchOutcome.AlreadyOpen;

        beforeLaunch();

        var owner = Application.MainWindow.Handle;
        if (owner == IntPtr.Zero)
        {
            detail = "AutoCAD's main window was not found";
            return LaunchOutcome.NotReady;
        }

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            Arguments = $"--owner-hwnd={owner.ToInt64()}" + extraArguments()
        };

        try
        {
            _window = Process.Start(startInfo);
            onLaunched();
            return LaunchOutcome.Launched;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return LaunchOutcome.StartFailed;
        }
    }

    // Also describes, in one readable string, where it looked (for the failure message).
    private static string? FindUiExecutable(out string searched)
    {
        // AutoCAD's AppContext.BaseDirectory points at acad.exe, not the
        // folder from which NETLOAD loaded this plugin.
        var assemblyDirectory = Path.GetDirectoryName(typeof(UiLauncher).Assembly.Location);
        if (string.IsNullOrEmpty(assemblyDirectory))
        {
            searched = "the plug-in's folder, which could not be determined";
            return null;
        }
        searched = $"{assemblyDirectory} and the folders above it, plus rust\\target\\release and rust\\target\\debug under each";

        var directory = new DirectoryInfo(assemblyDirectory);
        while (directory is not null)
        {
            // Installed payloads place the UI beside the plugin DLL.
            var packagedCandidate = Path.Combine(directory.FullName, ExecutableName);
            if (File.Exists(packagedCandidate)) return packagedCandidate;

            // Development builds can run from the repository's Rust target dir.
            foreach (var profile in new[] { "release", "debug" })
            {
                var candidate = Path.Combine(directory.FullName, "rust", "target", profile, ExecutableName);
                if (File.Exists(candidate)) return candidate;
            }

            directory = directory.Parent;
        }

        return null;
    }

    private static bool IsAlive(Process? process)
    {
        if (process is null) return false;
        try { return !process.HasExited; }
        catch (Exception) { return false; }
    }

    // Process.MainWindowHandle skips owned windows, and the window is owned by
    // AutoCAD's main window, so look for the process's visible top-level window.
    private static IntPtr FindWindowOf(Process process)
    {
        var processId = (uint)process.Id;
        var found = IntPtr.Zero;
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var owner);
            if (owner != processId || !NativeMethods.IsWindowVisible(hWnd)) return true;
            found = hWnd;
            return false;
        }, IntPtr.Zero);
        if (found != IntPtr.Zero) return found;
        process.Refresh();
        return process.MainWindowHandle;
    }

    private static class NativeMethods
    {
        public const int SW_RESTORE = 9;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
