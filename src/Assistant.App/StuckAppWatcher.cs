using System.Threading.Tasks;
using Assistant.Core.Diagnostics;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>
/// Notices by itself when a program has stopped responding, so someone who doesn't know what to do gets help at the right
/// moment. Call <see cref="LookAsync"/> every few seconds from the UI thread: it only asks Windows which windows hang, and looks
/// at a program itself only once it has been stuck for a while.
/// </summary>
sealed class StuckAppWatcher
{
    readonly StuckWatch watch = new();
    bool looking;

    /// <summary>What to tell now, or null. While a game runs nothing is looked at.</summary>
    public async Task<StuckNotice?> LookAsync(bool gameMode, bool bulgarian)
    {
        if (gameMode || looking) return null;
        DateTime now = DateTime.UtcNow;
        List<int> due = watch.Due(StuckApps.HungProcesses(), now);
        if (due.Count == 0) return null;

        // Reads the program's file: off the UI thread, as the drive it's on may be what stopped answering.
        List<OpenApp> open;
        looking = true;
        try
        {
            open = await Task.Run(() => StuckApps.Open(false, due));
        }
        finally
        {
            looking = false;
        }
        foreach (int id in due)
        {
            OpenApp? app = open.Find(item => item.ProcessId == id && !item.OfWindows);
            if (!watch.Tell(id, app, app is not null && StuckApps.IsWaiting(app), now)) continue;
            DiagnosticLog.Info($"Stuck app noticed: {app!.Program}");
            return StuckReport.Notice(app, bulgarian);
        }
        return null;
    }
}
