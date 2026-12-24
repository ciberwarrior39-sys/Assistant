using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Assistant.Core;
using Assistant.Core.Actions;
using Assistant.Core.Activity;
using Assistant.Core.Diagnostics;
using Assistant.Core.Health;
using Assistant.Core.Llm;
using Assistant.Core.Storage;

namespace Assistant.App.Health;

/// <summary>
/// The full check-up ("check my whole PC"): hardware and software side by side, then newer app versions, the local
/// model's look at the results and Microsoft Defender's quick scan, shown in <see cref="HealthWindow"/> as they come in.
/// And the quiet weekly look: quick local checks only, heard of only when something new needs attention. One check-up at
/// a time, none during a game; a part that fails says so and the others go on. The results go to the local model at
/// most, never to the cloud. Used from the window thread only.
/// </summary>
/// <param name="model">Null in Lite mode.</param>
/// <param name="runAction">What the chat's buttons go through too.</param>
/// <param name="tell">Says something in the chat, with a short note on the character ("": none).</param>
public sealed class HealthCheck(AppConfig config, string statePath, Func<bool> gameMode, OllamaProvider? model, Backups backups,
    Func<ActionIntent, Task<ActionReply?>> runAction, Action<ActionReply, string> tell)
{
    // Far more than each part needs: these only end one that hangs.
    static readonly TimeSpan PartLimit = TimeSpan.FromMinutes(4);
    static readonly TimeSpan ModelLimit = TimeSpan.FromMinutes(6);
    static readonly TimeSpan ScanLimit = TimeSpan.FromMinutes(60);

    readonly HealthState state = HealthState.Load(statePath);
    CancellationTokenSource? asked, weekly, scan; // set while each runs
    HealthReport? report;                         // the one running, or the last
    HealthWindow? window;

    // Riot's games also count with game mode turned off in Settings: nothing is looked into next to their anti-cheat.
    bool InGame => gameMode() || RiotGames.RunningProgram() is not null;

    // ---- Asked for -----------------------------------------------------------------------------------------------------

    public ActionReply Start(bool bg)
    {
        if (asked is not null)
        {
            Open();
            return new ActionReply(bg ? "Проверката вече върви. Ето докъде е стигнала." : "The check-up is already running. Here's how far it is.");
        }
        if (InGame)
            return new ActionReply(bg ? "Сега върви игра или нещо друго на цял екран, а проверката би я забавила. Помоли ме пак, като свършиш."
                                      : "A game or something else full screen is running, and the check-up would slow it down. Ask me again when you're done.");
        Cancel(weekly);
        _ = RunAsync(bg);
        Open();
        return new ActionReply(bg ? "Проверявам целия компютър. Отнема няколко минути: прозорецът се попълва в движение, а аз ще ти пиша тук, щом приключа. За по-новите версии на програмите питам списъка на Microsoft (winget); всичко друго остава на компютъра."
                                  : "I'm checking the whole PC. It takes a few minutes: the window fills in as I go, and I'll tell you here when it's done. For newer app versions I ask Microsoft's list (winget); everything else stays on this PC.");
    }

    public ActionReply Show(bool bg)
    {
        if (report is null)
            return new ActionReply(bg ? "Още няма доклад. Да проверя ли целия компютър?" : "There's no report yet. Shall I check the whole PC?")
            {
                Options = [new ActionOption(bg ? "Провери целия компютър" : "Check the whole PC", new PcCheckUp(CheckUpKind.Full, bg))],
            };
        Open();
        return new ActionReply(bg ? "Ето доклада." : "Here's the report.");
    }

    public bool Running => asked is not null || weekly is not null;

    /// <summary>A game started: whatever is running stops, also the scan and the local model.</summary>
    public void Stop()
    {
        Cancel(asked);
        Cancel(weekly);
    }

    // CancelAsync: what a part does when it's stopped (ending the scan) runs elsewhere, and can't throw into the caller.
    static void Cancel(CancellationTokenSource? running) => _ = running?.CancelAsync();

    void Open()
    {
        if (window is not null && window.Bulgarian != report!.Bulgarian) window.Close(); // asked in the other language this time
        if (window is not null)
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }
        else
        {
            bool bg = report!.Bulgarian;
            window = new HealthWindow(bg,
                run: intent =>
                {
                    ReplyLanguage.Bulgarian = bg; // a press starts no chat turn of its own
                    return runAction(intent);
                },
                again: () =>
                {
                    ActionReply reply = Start(bg);
                    return asked is null ? reply.Text : "";
                },
                skipScan: () => Cancel(scan));
            window.Closed += (_, _) => window = null; // the check-up goes on, and "Show the report" opens a new one
            window.Show();
        }
        window.Update(report!);
    }

    void Update(HealthReport newer)
    {
        report = newer;
        window?.Update(newer);
    }

    async Task RunAsync(bool bg)
    {
        ReplyLanguage.Bulgarian = bg;
        var stopwatch = Stopwatch.StartNew();
        // Not disposed: a part that was given up on may still be looking at its token.
        CancellationTokenSource stop = asked = new CancellationTokenSource();
        scan = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        CancellationToken ct = stop.Token, scanning = scan.Token;
        try
        {
            Update(new HealthReport(DateTime.Now, bg, [backups.Health(bg)]));
            await Task.WhenAll(
                StepAsync(HealthStep.Hardware, PartLimit, token => HardwareProbe.RunAsync(HealthRun.Asked, bg, token), ct),
                StepAsync(HealthStep.Software, PartLimit, token => SoftwareProbe.RunAsync(HealthRun.Asked, bg, token), ct));
            await StepAsync(HealthStep.Updates, PartLimit, token => SoftwareProbe.AppUpdatesAsync(bg, token), ct);
            await AskModelAsync(ct);
            try
            {
                await StepAsync(HealthStep.Scan, ScanLimit, async token => [await SoftwareProbe.DefenderScanAsync(bg, token)], scanning);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Finish(HealthStep.Scan, [HealthReport.ScanSkipped(bg)]);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Update(report! with { Stopped = true, OpinionState = report.OpinionState == OpinionState.Waiting ? OpinionState.Stopped : report.OpinionState });
        }
        finally
        {
            asked = scan = null;
            Update(report! with { Running = [], Finished = true });
        }

        HealthReport done = report!;
        state.LastRun = DateTime.Now;
        WeeklyHealth.Mention(state, done.Attention, DateTime.Now);
        state.Save(statePath);
        LogCounts("Full check-up", done, stopwatch);
        tell(done.Summary(), window is not null ? "" : bg ? "проверката е готова" : "the check-up is done");
    }

    async Task StepAsync(HealthStep step, TimeSpan limit, Func<CancellationToken, Task<IReadOnlyList<HealthFinding>>> part, CancellationToken ct)
    {
        Begin(step);
        Finish(step, await FindAsync(step, limit, part, report!.Bulgarian, ct));
    }

    void Begin(HealthStep step) => Update(report! with { Running = [.. report.Running, step] });

    void Finish(HealthStep step, IReadOnlyList<HealthFinding> found) => Update(report! with
    {
        Findings = [.. report.Findings, .. found],
        Running = [.. report.Running.Where(running => running != step)],
        Done = [.. report.Done, step],
    });

    /// <summary>One part's findings, or one saying that it failed. Throws only when the user or a game stopped it.</summary>
    static async Task<IReadOnlyList<HealthFinding>> FindAsync(HealthStep step, TimeSpan limit, Func<CancellationToken, Task<IReadOnlyList<HealthFinding>>> part,
        bool bg, CancellationToken ct)
    {
        var own = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            return await Task.Run(() => part(own.Token), ct).WaitAsync(limit, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) // whatever went wrong in one part, the others are still worth showing
        {
            Cancel(own);
            DiagnosticLog.Error($"Check-up: the {step} part failed", ex);
            return [HealthReport.Failed(step, bg)];
        }
    }

    static void LogCounts(string what, HealthReport done, Stopwatch stopwatch) =>
        DiagnosticLog.Info($"{what}: {string.Join(", ", Enum.GetValues<HealthLevel>().Select(level => $"{done.Of(level).Count} {level}"))} " +
                           $"in {stopwatch.Elapsed.TotalSeconds:0} s{(done.Stopped ? ", stopped early" : "")}");

    // ---- The local model -----------------------------------------------------------------------------------------------

    async Task AskModelAsync(CancellationToken ct)
    {
        // Ollama can also pass a question on to its own cloud, with models named "…-cloud": not these results.
        if (model is null || model.Model.EndsWith("cloud", StringComparison.OrdinalIgnoreCase))
        {
            Update(report! with { OpinionState = model is null ? OpinionState.Lite : OpinionState.NotAnswering });
            return;
        }
        Begin(HealthStep.Opinion);
        bool bg = report!.Bulgarian;
        var stopwatch = Stopwatch.StartNew();
        ModelOpinion? opinion = null;
        var remarks = new List<AppRemark>();
        OpinionState outcome = OpinionState.Unusable;
        int asks = 0;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ModelLimit);
        try
        {
            (ModelAsk ask, IReadOnlyList<HealthFinding> sent) = HealthReview.AskAboutFindings(report.Findings, bg, model.ContextSize);
            opinion = HealthReview.ReadFindings(await AnswerAsync(ask), sent, bg);
            if (opinion is not null) Update(report with { Opinion = opinion, OpinionState = OpinionState.Given }); // already worth reading

            foreach ((ModelAsk about, IReadOnlyList<string> names) in HealthReview.AskAboutApps(await InstalledAppsAsync(limit.Token), model.ContextSize))
                remarks.AddRange(HealthReview.ReadApps(await AnswerAsync(about), names));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) // not running, out of time, cut off: the checks stand without it
        {
            DiagnosticLog.Error("Check-up: the local model didn't answer", ex);
            outcome = OpinionState.NotAnswering;
        }
        if (remarks.Count > 0) opinion = (opinion ?? new ModelOpinion("", [], [])) with { Apps = remarks };
        if (opinion is not null) outcome = OpinionState.Given;
        DiagnosticLog.Info($"Check-up, local model: {outcome}, {asks} answers in {stopwatch.Elapsed.TotalSeconds:0} s, " +
                           $"{opinion?.First.Count ?? 0} first steps, {opinion?.Connections.Count ?? 0} connections, {remarks.Count} app remarks");
        Update(report with { Opinion = opinion, OpinionState = outcome });
        Finish(HealthStep.Opinion, []);

        async Task<string> AnswerAsync(ModelAsk ask)
        {
            string answer = await model.StructuredAsync(ask.System, ask.Prompt, ask.Schema, ask.MaxTokens, limit.Token);
            asks++;
            return answer;
        }
    }

    static async Task<IReadOnlyList<string>> InstalledAppsAsync(CancellationToken ct)
    {
        try
        {
            return await Task.Run(() => SoftwareProbe.InstalledAppsAsync(ct), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) // the opinion on the results stays
        {
            DiagnosticLog.Error("Check-up: the installed apps couldn't be listed", ex);
            return [];
        }
    }

    // ---- By itself -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every 10 minutes: a note of how much memory each app uses (part of the activity log, so off with it), and about
    /// once a week the quiet look.
    /// </summary>
    public async Task TickAsync()
    {
        if (InGame) return;
        if (config.ActivityLogging)
        {
            try
            {
                await Task.Run(SoftwareProbe.SampleApps);
            }
            catch (Exception ex) // a sample less, not a message box every 10 minutes
            {
                DiagnosticLog.Error("Couldn't note how much memory the apps use", ex);
            }
        }
        else
        {
            AppLoads.Forget();
        }
        (bool hasBattery, bool pluggedIn, _) = Power.Battery();
        if (config.WeeklyHealthCheck && asked is null && weekly is null && WeeklyHealth.Due(DateTime.Now, state.LastRun)
            && WeeklyHealth.GoodMoment(Desktop.IdleTime(), InGame, onBattery: hasBattery && !pluggedIn))
            await LookAsync(Ui.Bulgarian);
    }

    async Task LookAsync(bool bg)
    {
        var stopwatch = Stopwatch.StartNew();
        CancellationTokenSource stop = weekly = new CancellationTokenSource();
        try
        {
            IReadOnlyList<HealthFinding>[] parts = await Task.WhenAll(
                FindAsync(HealthStep.Hardware, PartLimit, token => HardwareProbe.RunAsync(HealthRun.Weekly, bg, token), bg, stop.Token),
                FindAsync(HealthStep.Software, PartLimit, token => SoftwareProbe.RunAsync(HealthRun.Weekly, bg, token), bg, stop.Token));
            stop.Token.ThrowIfCancellationRequested(); // stopped just as it finished: the full check-up owns the report now
            var look = new HealthReport(DateTime.Now, bg, [backups.Health(bg), .. parts.SelectMany(part => part)])
            {
                OpinionState = OpinionState.Weekly, Finished = true,
            };
            LogCounts("Weekly look", look, stopwatch);
            IReadOnlyList<HealthFinding> news = WeeklyHealth.ToMention(look, state, DateTime.Now);
            if (news.Count > 0)
            {
                // It ran because nobody was at the PC: said when someone is again, or it would be missed.
                while (Desktop.IdleTime() > TimeSpan.FromSeconds(10)) await Task.Delay(TimeSpan.FromSeconds(5), stop.Token);
                WeeklyHealth.Mention(state, news, DateTime.Now);
                report = look; // what "Show the report" opens
                tell(look.WeeklyNote(news), bg ? "има нещо за компютъра ти" : "something about your PC");
            }
            state.LastRun = DateTime.Now;
            state.Save(statePath);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // A game started, or the user asked for the full one: another day.
        }
        finally
        {
            weekly = null;
        }
    }
}
