using System.Text.Json;
using System.Text.Json.Serialization;
using Assistant.Core.Diagnostics;
using Assistant.Core.Storage;

namespace Assistant.Core.Organizer;

/// <summary>
/// A timer ("set a timer for 5 minutes") or a reminder ("remind me tomorrow at 9 to call the bank"). Due is in UTC once
/// it is in the store; see ReminderStore.
/// </summary>
public sealed record ReminderEntry(DateTime Due, string Text, bool Timer);

/// <summary>
/// The clock on the wall and UTC. Reminders are kept in UTC, because the wall clock repeats an hour when the clocks go
/// back in autumn and skips one in spring: a timer kept as "due 03:05" on that night would go off an hour late.
/// </summary>
public static class WallClock
{
    /// <summary>
    /// A time on the wall clock in <paramref name="zone"/>, in UTC. A time already in UTC is kept. A time the clocks
    /// show twice (the hour repeated in autumn) is the first of the two, so nothing goes off late. A time the clocks
    /// skip (the hour lost in spring) is the moment they jump.
    /// </summary>
    public static DateTime ToUtc(DateTime time, TimeZoneInfo zone)
    {
        if (time.Kind == DateTimeKind.Utc) return time;
        DateTime wall = DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
        // The first and last days a calendar can hold have no room to move into UTC: kept as they are.
        if (wall < DateTime.MinValue.AddDays(2) || wall > DateTime.MaxValue.AddDays(-2)) return DateTime.SpecifyKind(wall, DateTimeKind.Utc);

        while (zone.IsInvalidTime(wall)) wall = wall.AddMinutes(1);
        if (zone.IsAmbiguousTime(wall))
            return DateTime.SpecifyKind(wall - zone.GetAmbiguousTimeOffsets(wall).Max(), DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeToUtc(wall, zone);
    }

    /// <summary>A UTC time as the wall clock in <paramref name="zone"/> shows it.</summary>
    public static DateTime ToLocal(DateTime utc, TimeZoneInfo zone)
    {
        if (utc < DateTime.MinValue.AddDays(2) || utc > DateTime.MaxValue.AddDays(-2)) return DateTime.SpecifyKind(utc, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    }

    /// <summary>
    /// What the wall clock will show <paramref name="length"/> from <paramref name="now"/> (a wall clock time): real
    /// time, so "in 2 hours" at 02:30 on the night the clocks go back is 03:30, not 04:30.
    /// </summary>
    public static DateTime After(DateTime now, TimeSpan length, TimeZoneInfo zone) => ToLocal(ToUtc(now, zone) + length, zone);
}

/// <summary>
/// reminders.json: what's waiting to go off, so it survives quitting, restarting and updates. Kept in memory and written
/// on every change. Times are kept in UTC (written with a "Z" at the end); a time given without one is read as the wall
/// clock in this computer's time zone. Files from older versions had wall clock times only: they are read that way and
/// written back in UTC straight away. A file that can't be read is set aside as reminders.json.bad, never overwritten.
/// </summary>
public sealed class ReminderStore
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    readonly string file;
    readonly TimeZoneInfo zone;
    readonly List<ReminderEntry> entries;

    /// <param name="zone">The wall clock's time zone; this computer's when left out (another one only in checks).</param>
    public ReminderStore(string file, TimeZoneInfo? zone = null)
    {
        this.file = file;
        this.zone = zone ?? TimeZoneInfo.Local;
        entries = Load(file, out bool oldTimes).Select(entry => entry with { Due = ToUtc(entry.Due) }).ToList();
        if (oldTimes) Save(); // written in UTC now, so they are never read as wall clock times again
    }

    /// <summary>Everything waiting, soonest first. Due is in UTC.</summary>
    public IReadOnlyList<ReminderEntry> All => entries.OrderBy(entry => entry.Due).ToList();

    /// <summary>A wall clock time (in this store's time zone) in UTC; a UTC time is kept.</summary>
    public DateTime ToUtc(DateTime time) => WallClock.ToUtc(time, zone);

    /// <summary>A UTC time as the wall clock shows it, for the user to read.</summary>
    public DateTime ToLocal(DateTime utc) => WallClock.ToLocal(utc, zone);

    /// <summary>Adds a timer or reminder. A Due that isn't marked UTC is read as the wall clock and turned into UTC.</summary>
    public void Add(ReminderEntry entry)
    {
        entries.Add(entry with { Due = ToUtc(entry.Due) });
        Save();
    }

    /// <summary>Removes and returns everything due at or before <paramref name="now"/> (UTC), oldest first.</summary>
    public IReadOnlyList<ReminderEntry> TakeDue(DateTime now)
    {
        now = ToUtc(now);
        List<ReminderEntry> due = entries.Where(entry => entry.Due <= now).OrderBy(entry => entry.Due).ToList();
        if (due.Count == 0) return due;
        entries.RemoveAll(due.Contains);
        Save();
        return due;
    }

    /// <summary>Removes the one entry matching the words. Returns all that matched.</summary>
    public IReadOnlyList<ReminderEntry> Remove(string words)
    {
        List<ReminderEntry> found = TextMatch.Find(entries, entry => entry.Text, words);
        if (found.Count == 1)
        {
            entries.Remove(found[0]);
            Save();
        }
        return found;
    }

    public int Clear()
    {
        int count = entries.Count;
        entries.Clear();
        Save();
        return count;
    }

    void Save()
    {
        try
        {
            SafeFile.WriteAllText(file, JsonSerializer.Serialize(new Saved(entries.OrderBy(entry => entry.Due).ToList()), Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Could not save reminders.json", ex);
        }
    }

    // oldTimes: some times have no "Z" (a file from an older version, or written by hand), so they are wall clock times.
    static List<ReminderEntry> Load(string file, out bool oldTimes)
    {
        oldTimes = false;
        if (!File.Exists(file)) return [];
        try
        {
            List<ReminderEntry> loaded = JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), Options)?.Reminders?
                .Where(entry => entry is not null).ToList() ?? [];
            oldTimes = loaded.Any(entry => entry.Due.Kind != DateTimeKind.Utc);
            return loaded;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            DiagnosticLog.Error("reminders.json couldn't be read; set aside as reminders.json.bad", ex);
            try
            {
                File.Move(file, file + ".bad", overwrite: true);
            }
            catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
            {
                // Left in place; the next save replaces it.
            }
            return [];
        }
    }

    sealed record Saved(List<ReminderEntry> Reminders);
}
