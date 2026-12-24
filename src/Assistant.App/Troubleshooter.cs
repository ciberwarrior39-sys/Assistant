using System.Threading;
using System.Threading.Tasks;
using Assistant.Core.Actions;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>
/// "Something's wrong": hands each problem to its check. Everything is read on this computer by code and answered in
/// plain words, with the fixes as buttons; nothing is changed without a press, and nothing goes to a model or the internet.
/// </summary>
static class Troubleshooter
{
    /// <summary>Null when it isn't a problem of this PC after all ("the ship is stuck"): other help answers.</summary>
    public static async Task<ActionReply?> RunAsync(TroubleIntent trouble, bool gameMode, CancellationToken ct) => trouble switch
    {
        TroubleMenu menu => TroubleMenuText.Reply(menu.Bulgarian),
        StuckAppCheck stuck => await StuckApps.CheckAsync(stuck, gameMode, ct),
        EndStuckApp end => await StuckApps.EndAsync(end, gameMode, ct),
        WaitForStuckApp wait => StuckApps.Wait(wait),
        CrashHistoryCheck crash => await CrashHistory.AppsAsync(crash, ct),
        RestartHistoryCheck restart => await CrashHistory.RestartsAsync(restart, ct),
        DeviceCheckUp device => await DeviceCheck.CheckAsync(device, ct),
        UseDefaultPrinter printer => await Printers.UseAsync(printer, ct),
        ClearPrintJobs jobs => await Printers.ClearAsync(jobs, ct),
        UpdateCheckUp update => await UpdateCheck.CheckAsync(update, ct),
        ExplainError error => UpdateCheck.Explain(error),
        _ => null,
    };
}
