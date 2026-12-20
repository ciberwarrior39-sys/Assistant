using System.Diagnostics;
using System.Runtime.InteropServices;
using Assistant.Core.Diagnostics;

namespace Assistant.App;

/// <summary>
/// Chat apps that show their own pop-up instead of a Windows notification (Viber): a new small, always-on-top window
/// of theirs means a new message. Only that it came is known; nothing in the window is read.
/// </summary>
sealed class PopupWatcher
{
    // shortcut: only Viber is known to do this; add an app here (by its process name) when another turns up.
    static readonly Dictionary<string, string> Apps = new(StringComparer.OrdinalIgnoreCase) { ["Viber"] = "Viber" };

    const int GwlExStyle = -20;
    const long WsExTopmost = 0x8;

    readonly Dictionary<uint, string?> appOf = []; // process id → its app, or null for any other program
    readonly HashSet<nint> described = [];         // windows already in the log (size and style only)
    HashSet<nint>? seen;                           // null until the first look: what's open at start isn't new

    /// <summary>The apps with a new pop-up since the last look.</summary>
    public List<string> CheckForNew()
    {
        var now = new HashSet<nint>();
        var fresh = new List<string>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || !GetWindowRect(window, out Rect box)) return true;
            GetWindowThreadProcessId(window, out uint process);
            if (App(process) is not { } app) return true;

            int width = box.Right - box.Left, height = box.Bottom - box.Top;
            bool topmost = ((long)GetWindowLongPtr(window, GwlExStyle) & WsExTopmost) != 0;
            bool popup = topmost && width is > 50 and < 700 && height is > 30 and < 450; // the main window is bigger
            if (described.Add(window)) DiagnosticLog.Info($"{app} window {width}x{height}, topmost {topmost}: {(popup ? "a pop-up" : "not a pop-up")}");
            if (!popup) return true;
            now.Add(window);
            if (seen is not null && !seen.Contains(window)) fresh.Add(app);
            return true;
        }, 0);
        seen = now; // a pop-up shown again later counts again
        return fresh.Distinct().ToList();
    }

    string? App(uint process)
    {
        if (appOf.TryGetValue(process, out string? app)) return app;
        try
        {
            using Process found = Process.GetProcessById((int)process);
            app = Apps.GetValueOrDefault(found.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            app = null; // gone already
        }
        if (appOf.Count > 2000) appOf.Clear(); // process ids get reused; keep it small
        return appOf[process] = app;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    delegate bool EnumWindowsProc(nint window, nint parameter);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(nint window, out Rect box);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtr(nint window, int index);
}
