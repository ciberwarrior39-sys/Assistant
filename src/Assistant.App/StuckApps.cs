using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Assistant.Core.Actions;
using Assistant.Core.Activity;
using Assistant.Core.Diagnostics;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>
/// "An app is stuck": finds the windows Windows itself considers hung, and ends one by force when that was confirmed.
/// What is said about them is in <see cref="StuckReport"/>.
/// </summary>
static class StuckApps
{
    static readonly TimeSpan EndWait = TimeSpan.FromSeconds(5);

    // Process number -> when "I'll wait" was pressed. A process started after that is another one with the same number.
    static readonly ConcurrentDictionary<int, long> WaitingSince = new();

    public static async Task<ActionReply?> CheckAsync(StuckAppCheck check, bool gameMode, CancellationToken ct)
    {
        List<OpenApp> open = await Task.Run(() => Open(gameMode), ct); // reads every open program's file: off the UI thread
        DiagnosticLog.Info($"Stuck app check: {open.Count(app => app.Hung)} of {open.Count} open apps hung");
        return StuckReport.Check(open, check.Name, gameMode, check.Bulgarian);
    }

    public static async Task<ActionReply> EndAsync(EndStuckApp end, bool gameMode, CancellationToken ct)
    {
        if (gameMode) return StuckReport.Ended(end, EndResult.GameRunning);
        return await Task.Run(async () =>
        {
            Process[] processes = Process.GetProcesses();
            try
            {
                // Found in the list, not opened by its number: Windows' own and Riot's processes are never opened.
                Process? process = processes.FirstOrDefault(item => item.Id == end.ProcessId);
                if (process is null) return StuckReport.Ended(end, EndResult.AlreadyGone);
                string program = process.ProcessName;
                if (CheckUp.HandsOff(program) || StuckReport.IsRiot(program)) return StuckReport.Ended(end, EndResult.HandsOff);
                if (process.StartTime.ToUniversalTime().Ticks != end.StartedTicks) return StuckReport.Ended(end, EndResult.AlreadyGone);
                if (!end.Confirmed) return StuckReport.Ask(end, AppNames.IsBrowser(program + ".exe"));

                EndResult result = await KillAsync(process, ct);
                DiagnosticLog.Info($"Ended a stuck app ({program}): {result}");
                return StuckReport.Ended(end, result);
            }
            catch (InvalidOperationException)
            {
                return StuckReport.Ended(end, EndResult.AlreadyGone); // ended meanwhile
            }
            catch (Win32Exception ex)
            {
                DiagnosticLog.Error("Windows didn't allow ending a stuck app", ex); // it runs as administrator, usually
                return StuckReport.Ended(end, EndResult.NotAllowed);
            }
            finally
            {
                foreach (Process process in processes) process.Dispose();
            }
        }, ct);
    }

    // Only the process with the stuck window: a browser's other processes end with it by themselves, while ending the whole
    // tree could take along other programs that were started from it.
    static async Task<EndResult> KillAsync(Process process, CancellationToken ct)
    {
        process.Kill();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(EndWait);
        try
        {
            await process.WaitForExitAsync(limit.Token);
            return EndResult.Ended;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return EndResult.StillThere; // held up by a driver, usually
        }
    }

    public static ActionReply Wait(WaitForStuckApp wait)
    {
        WaitingSince[wait.ProcessId] = DateTime.UtcNow.Ticks;
        return StuckReport.Waiting(wait);
    }

    public static bool IsWaiting(OpenApp app) => WaitingSince.TryGetValue(app.ProcessId, out long since) && app.StartedTicks <= since;

    /// <summary>
    /// The open programs with a window, without Riot's; Windows' own only when stuck. While a game runs no process is opened: the name
    /// then comes from the program's file name and it can't be ended. Only: just these process numbers.
    /// </summary>
    public static List<OpenApp> Open(bool gameMode, IReadOnlyCollection<int>? only = null)
    {
        ILookup<int, Window> windows = Windows().Where(window => only is null || only.Contains(window.ProcessId)).ToLookup(window => window.ProcessId);
        var open = new List<OpenApp>();
        Process[] processes = Process.GetProcesses();
        try
        {
            foreach (Process process in processes)
            {
                if (!windows.Contains(process.Id)) continue;
                string program;
                try
                {
                    program = process.ProcessName;
                }
                catch (InvalidOperationException)
                {
                    continue; // ended meanwhile
                }
                if (StuckReport.IsRiot(program)) continue;
                if (CheckUp.HandsOff(program))
                {
                    // Windows' own (File Explorer, Settings) only when it's stuck: said, but never offered to end. Never this app.
                    if (process.Id != Environment.ProcessId && windows[process.Id].Any(window => window.Hung))
                        open.Add(new OpenApp(StuckReport.WindowsPart(program), program, process.Id, 0, true, []) { OfWindows = true });
                    continue;
                }
                string name = (gameMode ? null : CheckUp.FriendlyName(process)) ?? AppNames.Name(program + ".exe");
                List<Window> its = windows[process.Id].ToList();
                open.Add(new OpenApp(name, program, process.Id, gameMode ? 0 : Started(process), its.Exists(window => window.Hung), its.ConvertAll(window => window.Title)));
            }
        }
        finally
        {
            foreach (Process process in processes) process.Dispose();
        }
        return open;
    }

    static long Started(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return 0;
        }
    }

    // ---- Windows' windows ---------------------------------------------------------------------------------------

    readonly record struct Window(int ProcessId, string Title, bool Hung);

    /// <summary>The processes with a window that hangs right now. Opens no process.</summary>
    public static HashSet<int> HungProcesses() => Windows().Where(window => window.Hung).Select(window => window.ProcessId).ToHashSet();

    // The visible top-level windows with a title (one without is some program's helper, which nobody sees hanging).
    static List<Window> Windows()
    {
        var found = new List<Window>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || Title(window) is not { Length: > 0 } title) return true;
            bool hung = IsHungAppWindow(window);
            if (hung && IsGhost(window)) window = BehindGhost(window, title);
            else if (hung && IsCloaked(window)) hung = false; // a Store app Windows put on pause: not on screen, and not stuck
            if (window != 0 && GetWindowThreadProcessId(window, out uint id) != 0) found.Add(new Window((int)id, title, hung));
            return true;
        }, 0);
        return found;
    }

    // In place of a hung window Windows shows a "ghost": a picture of it that can be moved. It belongs to Windows (dwm.exe),
    // so the window behind it has to be found to know the program.
    static bool IsGhost(nint window)
    {
        var name = new char[16];
        return new string(name, 0, GetClassName(window, name, name.Length)) == "Ghost";
    }

    static nint BehindGhost(nint ghost, string ghostTitle)
    {
        if (HungWindowFromGhost.Value is { } ask && ask(ghost) is var real and not 0) return real;

        // Without that function: the hung window whose title the ghost's begins with (Windows adds "(Not Responding)").
        nint match = 0;
        EnumWindows((window, _) =>
        {
            if (!IsHungAppWindow(window) || IsGhost(window) || Title(window) is not { Length: > 0 } title || !ghostTitle.StartsWith(title, StringComparison.Ordinal)) return true;
            match = window;
            return false;
        }, 0);
        return match;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate nint WindowOfGhost(nint ghost);

    // In user32.dll but not documented, so it may be missing one day.
    static readonly Lazy<WindowOfGhost?> HungWindowFromGhost = new(() =>
        NativeLibrary.TryLoad("user32.dll", out nint user32) && NativeLibrary.TryGetExport(user32, "HungWindowFromGhostWindow", out nint address)
            ? Marshal.GetDelegateForFunctionPointer<WindowOfGhost>(address)
            : null);

    static bool IsCloaked(nint window) => DwmGetWindowAttribute(window, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    // For another program's window this reads the title Windows keeps, without asking the (hung) program.
    static string Title(nint window)
    {
        var text = new char[512];
        return new string(text, 0, GetWindowText(window, text, text.Length));
    }

    const int DwmwaCloaked = 14;

    delegate bool EnumWindowsProc(nint window, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsHungAppWindow(nint window);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(nint window, [Out] char[] text, int size);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    static extern int GetClassName(nint window, [Out] char[] name, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
