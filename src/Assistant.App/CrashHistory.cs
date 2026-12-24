using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>
/// "Why did my PC restart?" and "why did Word crash?": reads the last two weeks of Windows' event log (no administrator
/// rights needed). What the entries mean and what is said is in <see cref="CrashReport"/>.
/// </summary>
static class CrashHistory
{
    const int MostEntries = 300; // for each question to the log, the newest first
    static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(10);

    static readonly AppCatalog Catalog = new();

    const string TwoWeeks = "TimeCreated[timediff(@SystemTime) <= 1209600000]"; // CrashReport.Days in milliseconds

    // Separate questions, so that many entries of one kind (a user's daily shutdowns) don't push out the others.
    static readonly string[] Stops =
    [
        $"*[System[(Provider[@Name='{CrashReport.KernelPower}'] and (EventID=41 or EventID=86 or EventID=88 or EventID=524)) and {TwoWeeks}]]",
        $"*[System[((Provider[@Name='{CrashReport.BlueScreenReport}' or @Name='{CrashReport.BlueScreenReportOld}'] and EventID=1001) or (Provider[@Name='{CrashReport.EventLogItself}'] and EventID=6008)) and {TwoWeeks}]]",
        $"*[System[Provider[@Name='{CrashReport.RestartRequest}'] and EventID=1074 and {TwoWeeks}]]",
        $"*[System[Provider[@Name='{CrashReport.KernelPower}'] and EventID=42 and {TwoWeeks}] and EventData[Data[@Name='Reason']=2]]",
        // Critical and error only: the warnings are errors the PC corrected by itself.
        $"*[System[Provider[@Name='{CrashReport.Hardware}'] and (Level=1 or Level=2) and {TwoWeeks}]]",
    ];

    static readonly string[] Crashes =
    [
        $"*[System[((Provider[@Name='{CrashReport.AppError}'] and EventID=1000) or (Provider[@Name='{CrashReport.AppHang}'] and EventID=1002) or (Provider[@Name='{CrashReport.DotNet}'] and EventID=1026)) and {TwoWeeks}]]",
    ];

    public static async Task<ActionReply?> AppsAsync(CrashHistoryCheck check, CancellationToken ct)
    {
        List<CrashedApp>? crashed = await CrashedAsync(ct);
        DiagnosticLog.Info($"Crash check: {crashed?.Count.ToString(CultureInfo.InvariantCulture) ?? "no"} apps with crashes read");
        return CrashReport.Apps(crashed, check.App, () => IsApp(check.App), DateTime.Now, check.Bulgarian);
    }

    public static async Task<ActionReply> RestartsAsync(RestartHistoryCheck check, CancellationToken ct)
    {
        Task<List<CrashedApp>?> crashed = CrashedAsync(ct);
        List<LogEvent>? system = await ReadAsync("System", Stops, ct);
        DiagnosticLog.Info($"Restart check: {system?.Count.ToString(CultureInfo.InvariantCulture) ?? "no"} entries read");
        return CrashReport.Restarts(system, await crashed, DateTime.Now, check.Bulgarian);
    }

    /// <summary>
    /// When Windows noted, since it started, that it hadn't been shut down properly before (event 41); null when it was.
    /// With Fast Startup a shutdown doesn't count as a new start, so the same time can come back on later days: tell each
    /// time only once.
    /// </summary>
    public static async Task<DateTime?> UnexpectedRestartAsync(CancellationToken ct)
    {
        long sinceStart = Environment.TickCount64 + 120_000; // a little earlier: the clock may have been set right meanwhile
        string query = $"*[System[Provider[@Name='{CrashReport.KernelPower}'] and EventID=41 and TimeCreated[timediff(@SystemTime) <= {sinceStart}]]]";
        List<LogEvent>? found = await ReadAsync("System", [query], ct);
        return found is { Count: > 0 } ? found[0].Time : null;
    }

    /// <summary>The full check-up's look further back: the restarts and stops of the last days, or null when the log can't be read.</summary>
    internal static async Task<List<PcStop>?> StopsAsync(int days, CancellationToken ct) =>
        await ReadAsync("System", Within(Stops, days), ct) is { } events ? CrashReport.Stops(events) : null;

    static string[] Within(string[] queries, int days) => [.. queries.Select(query => query.Replace(TwoWeeks, $"TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]"))];

    internal static async Task<List<CrashedApp>?> CrashedAsync(CancellationToken ct, int days = CrashReport.Days) =>
        await ReadAsync("Application", Within(Crashes, days), ct) is { } events ? await Task.Run(() => CrashReport.Crashed(events, Description), ct) : null;

    // Null when the log can't be read or takes too long.
    static async Task<List<LogEvent>?> ReadAsync(string log, string[] queries, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeLimit);
        CancellationToken stop = limit.Token;
        try
        {
            return await Task.Run(() => queries.SelectMany(query => Read(log, query, stop)).ToList(), stop).WaitAsync(stop);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            DiagnosticLog.Info($"Reading the {log} log took too long");
            return null;
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
            DiagnosticLog.Error($"Couldn't read the {log} log", ex);
            return null;
        }
    }

    static List<LogEvent> Read(string log, string query, CancellationToken ct)
    {
        var events = new List<LogEvent>();
        using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query) { ReverseDirection = true });
        while (events.Count < MostEntries && reader.ReadEvent() is { } record)
        {
            using (record)
            {
                ct.ThrowIfCancellationRequested();
                if (record.TimeCreated is { } time)
                    events.Add(new LogEvent(time.ToLocalTime(), record.ProviderName, record.Id, record.Properties.Select(property => Text(property.Value)).ToList()));
            }
        }
        return events;
    }

    static string Text(object? value) => value is byte[] bytes
        ? bytes.Length <= 256 ? Convert.ToHexString(bytes) : "" // a hardware error's raw record is long, and not needed
        : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    // "Microsoft Outlook" for ...\OUTLOOK.EXE, from the file itself; only on this PC's own drives, as a network one can hang.
    static string? Description(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || StuckReport.IsRiot(Path.GetFileName(path)) || !File.Exists(path)) return null;
            string? description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            return string.IsNullOrEmpty(description) || description.Length > 40 ? null : description;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // Installed, or running right now (the names come from Windows' list; no process is opened).
    static bool IsApp(string name)
    {
        // The name as whole words of the app's ("photoshop" for "Adobe Photoshop 2024").
        (IReadOnlyList<InstalledApp> apps, int score) = Catalog.Find(name);
        if (score == 100 || apps.Any(app => $" {app.Name} ".Contains($" {name.Trim()} ", StringComparison.OrdinalIgnoreCase))) return true;
        Process[] processes = Process.GetProcesses();
        try
        {
            return processes.Any(process => process.ProcessName.Equals(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidOperationException)
        {
            return false; // one ended just now
        }
        finally
        {
            foreach (Process process in processes) process.Dispose();
        }
    }
}
