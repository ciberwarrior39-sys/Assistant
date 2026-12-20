using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Assistant.Core.Diagnostics;

namespace Assistant.App;

/// <summary>
/// Chat apps flash their taskbar button when a message comes, also during a game, when Discord holds its notifications
/// back and Viber its pop-up. Windows tells the taskbar about every flash, and any window can ask to be told too
/// (the shell's own notice, not a keyboard or mouse hook). Only which program flashed is known, nothing it says.
/// </summary>
sealed class TaskbarFlashes
{
    // Chat apps by their program's name, and what to call them.
    static readonly (string Program, string App)[] ChatApps =
    [
        ("discord", "Discord"), ("viber", "Viber"), ("telegram", "Telegram"), ("whatsapp", "WhatsApp"), ("signal", "Signal"),
        ("teams", "Teams"), ("slack", "Slack"), ("messenger", "Messenger"), ("skype", "Skype"),
    ];

    const int HshellFlash = 0x8006; // HSHELL_REDRAW with the high bit: a window flashes
    readonly int shellMessage;
    readonly Dictionary<string, DateTime> lastFlash = [];

    /// <summary>A chat app flashed (its name), at most once in 15 seconds each: a flash repeats while it blinks.</summary>
    public event Action<string>? ChatFlashed;

    public TaskbarFlashes(Window window)
    {
        nint handle = new WindowInteropHelper(window).EnsureHandle();
        shellMessage = RegisterWindowMessage("SHELLHOOK");
        if (shellMessage == 0 || !RegisterShellHookWindow(handle))
        {
            DiagnosticLog.Info("Taskbar flashes can't be watched on this PC");
            return;
        }
        HwndSource.FromHwnd(handle)?.AddHook(OnMessage);
    }

    nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != shellMessage || (int)wParam != HshellFlash) return 0;
        string program = ProgramOf(lParam);
        string? app = ChatApps.FirstOrDefault(pair => program.Contains(pair.Program, StringComparison.OrdinalIgnoreCase)).App;
        DiagnosticLog.Info($"Taskbar flash: {(app ?? (program.Length > 0 ? program : "?"))}"); // the program only
        if (app is null) return 0;
        if (lastFlash.TryGetValue(app, out DateTime last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(15)) return 0;
        lastFlash[app] = DateTime.UtcNow;
        ChatFlashed?.Invoke(app);
        return 0;
    }

    static string ProgramOf(nint window)
    {
        GetWindowThreadProcessId(window, out uint process);
        try
        {
            using Process found = Process.GetProcessById((int)process);
            return found.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    static extern bool RegisterShellHookWindow(nint window);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, out uint process);
}
