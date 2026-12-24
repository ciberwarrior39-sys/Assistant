using System.Globalization;
using System.Text.Json;
using Assistant.Core.Storage;

namespace Assistant.Core.Health;

/// <summary>A day's sums for one program: how many samples it was in, and its memory in them.</summary>
public sealed record AppLoadSum(int Times, long TotalMb, long PeakMb);

/// <summary>What a program usually takes, from the samples of the last days.</summary>
public sealed record AppUse(string Program, long TypicalBytes, long PeakBytes);

/// <summary>
/// How much memory each program takes, for "too heavy for this PC": sampled every 10 minutes, kept only as sums per program
/// and day, for 7 days, in one small file on this PC. Program names and sizes, nothing else.
/// </summary>
public sealed class AppLoadLog
{
    const int KeptDays = 7;
    const long SmallestMb = 150;       // less is never heavy, and the file stays small
    const int FewestSamples = 12;      // two hours of use
    const int FewestTimes = 3;         // half an hour: one busy moment isn't "usually"

    public DateTime Since { get; set; }
    public int Samples { get; set; }
    public Dictionary<string, Dictionary<string, AppLoadSum>> Days { get; set; } = [];

    /// <summary>Enough to say "usually": the first sample is a day old and there are a few hours of them.</summary>
    public bool Enough(DateTime now) => Samples >= FewestSamples && now - Since >= TimeSpan.FromDays(1);

    public void Add(IReadOnlyDictionary<string, long> bytes, DateTime now)
    {
        string oldest = Day(now.AddDays(1 - KeptDays)), today = Day(now);
        // A day from the future: the clock was wrong. It would never expire.
        foreach (string day in Days.Keys.Where(day => string.CompareOrdinal(day, oldest) < 0 || string.CompareOrdinal(day, today) > 0).ToList()) Days.Remove(day);
        if (Days.Count == 0) (Since, Samples) = (now, 0);
        if (!Days.TryGetValue(today, out Dictionary<string, AppLoadSum>? sums)) Days[today] = sums = [];
        foreach ((string program, long used) in bytes)
        {
            long mb = used >> 20;
            if (mb < SmallestMb) continue;
            AppLoadSum sum = sums.GetValueOrDefault(program) ?? new AppLoadSum(0, 0, 0);
            sums[program] = new AppLoadSum(sum.Times + 1, sum.TotalMb + mb, Math.Max(sum.PeakMb, mb));
        }
        Samples++;
    }

    /// <summary>Each program's usual (average while it runs) and highest memory, the heaviest first.</summary>
    public IReadOnlyList<AppUse> Usual() => Days.Values.SelectMany(day => day)
        .GroupBy(app => app.Key, app => app.Value, StringComparer.OrdinalIgnoreCase)
        .Where(app => app.Sum(sum => sum.Times) >= FewestTimes)
        .Select(app => new AppUse(app.Key, app.Sum(sum => sum.TotalMb) / app.Sum(sum => sum.Times) << 20, app.Max(sum => sum.PeakMb) << 20))
        .OrderByDescending(app => app.TypicalBytes)
        .ToList();

    /// <summary>An empty log when there's no file yet or it can't be read: it only takes a day to fill again.</summary>
    public static AppLoadLog Load(string path)
    {
        try
        {
            return File.Exists(path) && JsonSerializer.Deserialize<AppLoadLog>(File.ReadAllText(path)) is { Days: not null } log ? log : new AppLoadLog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppLoadLog();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SafeFile.WriteAllText(path, JsonSerializer.Serialize(this));
    }

    static string Day(DateTime when) => when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
