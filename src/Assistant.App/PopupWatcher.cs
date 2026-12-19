using System.Diagnostics;
using System.Runtime.InteropServices;
using Assistant.Core.Diagnostics;

namespace Assistant.App;

/// <summary>
/// New messages in chat apps that don't send a Windows notification: Viber, which shows its own pop-up (a new small,
/// always-on-top window of theirs), and Discord during a game, which holds its notifications back then but still counts
/// unread messages at the start of its window title ("(2) Discord"). Only that a message came is known; nothing else in
/// the window or its title is read or kept.
/// </summary>
sealed partial class PopupWatcher
{
    // shortcut: only Viber is known to do this; add an app here (by its process name) when another turns up.
    static readonly Dictionary<string, string> Apps = new(StringComparer.OrdinalIgnoreCase) { ["Viber"] = "Viber" };
    // Apps with an unread count in their window title.
    static readonly Dictionary<string, string> Counted = new(StringComparer.OrdinalIgnoreCase) { ["Discord"] = "Discord" };

    const int GwlExStyle = -20;
    const long WsExTopmost = 0x8;

    readonly Dictionary<uint, string?> appOf = []; // process id → its app, or null for any other program
    readonly Dictionary<uint, string> appName = []; // process id → its program's name
    readonly HashSet<nint> described = [];         // windows already in the log (size and style only)
    HashSet<nint>? seen;                           // null until the first look: what's open at start isn't new
    readonly Dictionary<string, int> unread = [];  // each counted app's unread count at the last look
    readonly HashSet<string> titled = [];

    /// <summary>
    /// The apps with a new message since the last look. withCounts: also apps whose unread count went up (only during a
    /// game, when their Windows notifications don't come; the counts are kept up to date either way).
    /// </summary>
    public List<string> CheckForNew(bool withCounts)
    {
        var now = new HashSet<nint>();
        var fresh = new List<string>();
        var counts = new Dictionary<string, int>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint process);
            if (CountedApp(process) is { } counted) // hidden too: minimised to the tray, the title still changes
            {
                var title = new System.Text.StringBuilder(256);
                GetWindowText(window, title, title.Capacity);
                System.Text.RegularExpressions.Match match = UnreadCount().Match(title.ToString());
                if (title.Length > 0 && titled.Add(counted)) // once: whether this app's title carries a count at all
                    DiagnosticLog.Info($"{counted} window title {(match.Success ? "starts with an unread count" : "has no unread count now")}");
                if (match.Success && int.TryParse(match.Groups[1].Value, out int count))
                    counts[counted] = Math.Max(counts.GetValueOrDefault(counted), count);
                return true;
            }
            if (!IsWindowVisible(window) || !GetWindowRect(window, out Rect box)) return true;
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

        foreach (string counted in Counted.Values)
        {
            int count = counts.GetValueOrDefault(counted); // no "(n)": nothing unread
            if (unread.TryGetValue(counted, out int before) && count != before)
                DiagnosticLog.Info($"{counted} unread: {before} → {count}"); // the number only, never the title
            if (withCounts && unread.ContainsKey(counted) && count > before) fresh.Add(counted);
            unread[counted] = count;
        }
        return fresh.Distinct().ToList();
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\((\d+)\)")]
    private static partial System.Text.RegularExpressions.Regex UnreadCount();

    string? CountedApp(uint process) => App(process) is null && appName.TryGetValue(process, out string? name)
        ? Counted.GetValueOrDefault(name) : null;

    string? App(uint process)
    {
        if (appOf.TryGetValue(process, out string? app)) return app;
        try
        {
            using Process found = Process.GetProcessById((int)process);
            appName[process] = found.ProcessName;
            app = Apps.GetValueOrDefault(found.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            app = null; // gone already
        }
        if (appOf.Count > 2000) // process ids get reused; keep it small
        {
            appOf.Clear();
            appName.Clear();
        }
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtr(nint window, int index);
}
