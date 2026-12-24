using System.Text.Json;
using Assistant.Core.Diagnostics;

namespace Assistant.Core.Health;

/// <summary>What was said about one finding, and when.</summary>
public sealed record HealthMention(DateTime At, HealthLevel Level);

/// <summary>
/// When the last check-up ran and what the user already heard about, in health-state.json in the data folder. Ids and
/// dates only, never the findings themselves.
/// </summary>
public sealed class HealthState
{
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public DateTime? LastRun { get; set; }
    public Dictionary<string, HealthMention> Mentioned { get; set; } = [];

    public static HealthState Load(string path)
    {
        try
        {
            HealthState state = File.Exists(path) ? JsonSerializer.Deserialize<HealthState>(File.ReadAllText(path), Options) ?? new() : new();
            state.Mentioned ??= []; // "mentioned": null in a file edited by hand
            return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save(string path)
    {
        try
        {
            Storage.SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Couldn't save the check-up state", ex);
        }
    }
}

/// <summary>The quiet weekly look: when it may run, and which of its findings are worth a word.</summary>
public static class WeeklyHealth
{
    static readonly TimeSpan Every = TimeSpan.FromDays(7);
    static readonly TimeSpan Silence = TimeSpan.FromDays(30); // the same thing isn't brought up again before this
    static readonly string[] Momentary = ["memory", "cpu-heat"]; // true for a minute, not worth a note days later
    static readonly TimeSpan Pause = TimeSpan.FromMinutes(1); // hands off the PC: nobody is slowed down by it

    /// <summary>A date in the future (the clock was wrong once) counts as due, or it would never run again.</summary>
    public static bool Due(DateTime now, DateTime? lastRun) => lastRun is not { } last || now - last >= Every || last > now;

    public static bool GoodMoment(TimeSpan idle, bool gaming, bool onBattery) => idle >= Pause && !gaming && !onBattery;

    /// <summary>Problems and warnings not mentioned in the last 30 days, worst first. One that got worse since counts as new.</summary>
    public static IReadOnlyList<HealthFinding> ToMention(HealthReport report, HealthState state, DateTime now) =>
        [.. report.Attention.Where(finding => !Momentary.Contains(finding.Id) && !(state.Mentioned.TryGetValue(finding.Id, out HealthMention? said)
                                                && said.At <= now && now - said.At < Silence && said.Level >= finding.Level))];

    /// <summary>These were told to the user now (or shown in a report they asked for).</summary>
    public static void Mention(HealthState state, IEnumerable<HealthFinding> findings, DateTime now)
    {
        foreach (string old in state.Mentioned.Where(entry => now - entry.Value.At >= Silence).Select(entry => entry.Key).ToList())
            state.Mentioned.Remove(old);
        foreach (HealthFinding finding in findings) state.Mentioned[finding.Id] = new HealthMention(now, finding.Level);
    }
}
