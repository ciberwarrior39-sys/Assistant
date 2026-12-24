using System.Globalization;
using System.Text;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.Core.Agenda;

/// <summary>One thing on the calendar, in this computer's time.</summary>
public sealed record CalendarEvent(string Title, DateTime Start, DateTime End, bool AllDay, string Location = "");

/// <summary>
/// Reads a calendar in the iCalendar format (.ics), which Google Calendar, Outlook and most others hand out as a
/// private link. Understands timed and all-day events, time zones, and events that repeat daily, weekly, monthly or
/// yearly (with an interval, chosen weekdays and the day weeks start on, an end date or a count, and skipped dates), an
/// end given as a length (DURATION), and single occurrences of a repeating event that were moved, renamed or cancelled
/// (RECURRENCE-ID). Reminders and other parts nested inside an event (VALARM) are left out. Not understood: rarer rules
/// like "the last Friday of the month".
///
/// A repeating event is repeated in its own zone (world time for a time ending in Z, the TZID zone otherwise, this
/// computer's time for one with neither) and each occurrence is then turned into this computer's time, so a 09:00 New
/// York meeting stays 09:00 New York time after the clocks change there or here. Skipped and moved dates are compared
/// in this computer's time. A rule whose steps run past the year 9999 simply ends there.
/// </summary>
public static class IcsCalendar
{
    sealed class Entry
    {
        public string Title = "";
        public string Location = "";
        // Start and End are clock times in their own zone (null: this computer's time); see Local.
        public DateTime Start, End;
        public TimeZoneInfo? Zone, EndZone;
        public TimeSpan Length;
        public bool AllDay, Cancelled, HasEnd;
        public string Rule = "";
        public string Uid = "";
        // In this computer's time, like the occurrences they are compared with.
        public DateTime? RecurrenceId;
        public HashSet<DateTime> Skipped = [];
    }

    /// <summary>Everything in the calendar text that happens between two moments, earliest first.</summary>
    public static IReadOnlyList<CalendarEvent> Between(string ics, DateTime from, DateTime to)
    {
        var found = new List<CalendarEvent>();
        List<Entry> entries = Entries(ics).ToList();

        // A moved, renamed or cancelled occurrence comes as its own event with the series' UID and the start it replaces
        // (RECURRENCE-ID): the series skips that start, so it isn't shown twice (or at all, when cancelled).
        ILookup<string, Entry> series = entries.Where(entry => entry.Rule.Length > 0 && entry.Uid.Length > 0).ToLookup(entry => entry.Uid);
        foreach (Entry single in entries.Where(entry => entry.RecurrenceId is not null && entry.Rule.Length == 0))
        {
            foreach (Entry repeating in series[single.Uid]) repeating.Skipped.Add(single.RecurrenceId!.Value);
        }

        foreach (Entry entry in entries)
        {
            if (entry.Cancelled || entry.Start == default) continue;
            try
            {
                DateTime first = Local(entry.Start, entry.Zone);
                DateTime last = entry.HasEnd ? Local(entry.End, entry.EndZone) : first;
                TimeSpan length = entry.HasEnd && last > first ? last - first
                    : entry.Length > TimeSpan.Zero ? entry.Length
                    : entry.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
                var mine = new List<CalendarEvent>();
                foreach (DateTime start in Starts(entry, Shifted(from, -length), to))
                {
                    if (start >= to || start + length <= from && !(length == TimeSpan.Zero && start >= from)) continue;
                    if (entry.Skipped.Contains(start)) continue;
                    mine.Add(new CalendarEvent(entry.Title.Length > 0 ? entry.Title : T("(no title)", "(без заглавие)"), start, start + length, entry.AllDay, entry.Location));
                }
                found.AddRange(mine);
            }
            catch (ArgumentOutOfRangeException)
            {
                // Dates past the year 9999 or before year 1 in one odd event: that event is left out, not the calendar.
            }
        }
        return found.OrderBy(item => item.Start).ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // The times an event starts within a window (this computer's time): once, or as often as its rule says. The rule
    // is followed in the event's own zone and each occurrence turned into this computer's time afterwards.
    static IEnumerable<DateTime> Starts(Entry entry, DateTime from, DateTime to)
    {
        if (entry.Rule.Length == 0)
        {
            yield return Local(entry.Start, entry.Zone);
            yield break;
        }

        // The window in the event's own clock: no two zones are more than 26 hours apart, so two days either side
        // holds every occurrence that could fall in it; the exact test is made in this computer's time below.
        DateTime wallFrom = Shifted(from, TimeSpan.FromDays(-2)), wallTo = Shifted(to, TimeSpan.FromDays(2));
        bool Inside(DateTime local) => local >= from && local < to;

        var rule = entry.Rule.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(part => part.Length == 2)
            .ToDictionary(part => part[0].ToUpperInvariant(), part => part[1], StringComparer.Ordinal);
        string every = rule.GetValueOrDefault("FREQ", "").ToUpperInvariant();
        int interval = int.TryParse(rule.GetValueOrDefault("INTERVAL"), out int step) && step > 0 ? step : 1;
        int count = int.TryParse(rule.GetValueOrDefault("COUNT"), out int times) && times > 0 ? times : int.MaxValue;
        // UNTIL is usually in world time (Z); it is compared in the event's own clock. One without a zone is taken
        // as already being in it.
        DateTime until = rule.TryGetValue("UNTIL", out string? last) && Moment(last, "", out DateTime end, out TimeZoneInfo? endZone, out _)
            ? endZone is null ? end : InZone(end, endZone, entry.Zone)
            : DateTime.MaxValue;
        DayOfWeek[] days = rule.GetValueOrDefault("BYDAY", "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(day => Weekday(day)).OfType<DayOfWeek>().ToArray();
        // The day weeks start on matters for every other week and so on; Monday unless the rule says otherwise.
        DayOfWeek weekStart = Weekday(rule.GetValueOrDefault("WKST", "")) ?? DayOfWeek.Monday;

        int made = 0;
        if (every == "WEEKLY" && days.Length > 0)
        {
            // Week by week from the first one, each chosen weekday at the event's own time.
            int Into(DayOfWeek day) => ((int)day - (int)weekStart + 7) % 7;
            DateTime? week = entry.Start.Date.AddDays(-Into(entry.Start.DayOfWeek));
            for (int guard = 0; guard < 3000 && week is { } monday && monday <= wallTo; guard++, week = Step(monday, "WEEKLY", interval))
            {
                foreach (DayOfWeek day in days.OrderBy(Into))
                {
                    if (Step(monday, "DAILY", Into(day)) is not { } date) yield break;
                    DateTime start = date + entry.Start.TimeOfDay;
                    if (start < entry.Start) continue;
                    if (start > until || ++made > count) yield break;
                    if (start >= wallFrom && start < wallTo && Local(start, entry.Zone) is var local && Inside(local)) yield return local;
                }
            }
            yield break;
        }

        // Daily and weekly series that began long ago start counting near the window, so the 5000 steps below
        // reach it (a daily event from 2010 would otherwise stop showing in 2024). Each step is one occurrence.
        int first = 0;
        if (every is "DAILY" or "WEEKLY" && wallFrom > entry.Start)
            first = (int)Math.Max(0, Math.Floor((wallFrom - entry.Start).TotalDays / ((every == "DAILY" ? 1.0 : 7.0) * interval)) - 1);
        made = first;

        for (int index = first; index < first + 5000; index++)
        {
            DateTime? next = every is "DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY" ? Step(entry.Start, every, (long)index * interval)
                : index == 0 ? entry.Start : null;
            if (next is not { } start || start > until || start >= wallTo) yield break;
            // A monthly event on the 31st skips the months that have no 31st, and a yearly one on 29 February the years
            // that have none; a skipped date doesn't count towards COUNT.
            if (every is "MONTHLY" or "YEARLY" && start.Day != entry.Start.Day) continue;
            if (++made > count) yield break;
            if (start >= wallFrom && Local(start, entry.Zone) is var local && Inside(local)) yield return local;
        }
    }

    // A clock time moved on by a number of days, weeks, months or years; null past the year 9999, so a rule with a huge
    // INTERVAL ends instead of failing.
    static DateTime? Step(DateTime start, string every, long times)
    {
        if (times < 0 || times > 10_000_000) return null;
        long months = every == "YEARLY" ? times * 12 : times;
        if (every is "MONTHLY" or "YEARLY")
            return (start.Year - 1) * 12L + start.Month - 1 + months > 9998 * 12L + 11 ? null
                : every == "YEARLY" ? start.AddYears((int)times) : start.AddMonths((int)months);
        double days = every == "WEEKLY" ? 7.0 * times : times;
        return days > (DateTime.MaxValue - start).TotalDays - 1 ? null : start.AddDays(days);
    }

    // A moment moved by a length, held at the first or last representable moment instead of running past it.
    static DateTime Shifted(DateTime moment, TimeSpan by) =>
        by < TimeSpan.Zero ? (moment - DateTime.MinValue < -by ? DateTime.MinValue : moment + by)
        : DateTime.MaxValue - moment < by ? DateTime.MaxValue : moment + by;

    // A clock time in a zone as this computer's time; null is this computer's own time and stays as it is.
    static DateTime Local(DateTime wall, TimeZoneInfo? zone) =>
        zone is null ? wall : TimeZoneInfo.ConvertTimeFromUtc(Utc(wall, zone), TimeZoneInfo.Local);

    // A clock time in one zone as the clock time in another (null: this computer's).
    static DateTime InZone(DateTime wall, TimeZoneInfo from, TimeZoneInfo? to) =>
        to is null ? Local(wall, from) : DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(Utc(wall, from), to), DateTimeKind.Unspecified);

    // A clock time in a zone as world time. A time the clocks skip (02:30 on the morning they go forward) is read
    // with the offset from before the jump, so it lands an hour later, and a time that happens twice (when they go
    // back) is the first of the two, as iCalendar says.
    static DateTime Utc(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        TimeSpan offset;
        if (zone.IsAmbiguousTime(wall)) offset = zone.GetAmbiguousTimeOffsets(wall).Max();
        else if (zone.IsInvalidTime(wall))
        {
            DateTime before = wall;
            for (int guard = 0; guard < 24 && zone.IsInvalidTime(before); guard++) before = before.AddMinutes(-15);
            offset = zone.GetUtcOffset(before);
        }
        else offset = zone.GetUtcOffset(wall);
        return DateTime.SpecifyKind(wall - offset, DateTimeKind.Utc);
    }

    static IEnumerable<Entry> Entries(string ics)
    {
        Entry? entry = null;
        int nested = 0;
        foreach (string line in Unfolded(ics))
        {
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                entry = new Entry();
                nested = 0;
                continue;
            }
            if (entry is null) continue;
            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                yield return entry;
                entry = null;
                continue;
            }
            // A part inside the event (a reminder, VALARM) has its own SUMMARY and so on, which aren't the event's.
            if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
            {
                nested++;
                continue;
            }
            if (nested > 0)
            {
                if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase)) nested--;
                continue;
            }

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string head = line[..colon], value = line[(colon + 1)..];
            int semicolon = head.IndexOf(';');
            string name = (semicolon < 0 ? head : head[..semicolon]).ToUpperInvariant();
            string parameters = semicolon < 0 ? "" : head[(semicolon + 1)..];
            switch (name)
            {
                case "SUMMARY": entry.Title = Text(value); break;
                case "LOCATION": entry.Location = Text(value); break;
                case "STATUS": entry.Cancelled = value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "RRULE": entry.Rule = value.Trim(); break;
                case "UID": entry.Uid = value.Trim(); break;
                case "RECURRENCE-ID":
                    if (Moment(value, parameters, out DateTime replaced, out TimeZoneInfo? replacedZone, out _) && Safely(replaced, replacedZone) is { } moved)
                        entry.RecurrenceId = moved;
                    break;
                case "DTSTART":
                    if (Moment(value, parameters, out DateTime start, out TimeZoneInfo? zone, out bool allDay))
                    {
                        entry.Start = start;
                        entry.Zone = zone;
                        entry.AllDay = allDay;
                    }
                    break;
                case "DTEND":
                    if (Moment(value, parameters, out DateTime end, out TimeZoneInfo? endZone, out _))
                    {
                        entry.End = end;
                        entry.EndZone = endZone;
                        entry.HasEnd = true;
                    }
                    break;
                case "DURATION":
                    if (Duration(value, out TimeSpan length)) entry.Length = length;
                    break;
                case "EXDATE":
                    foreach (string skipped in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (Moment(skipped, parameters, out DateTime gone, out TimeZoneInfo? goneZone, out _) && Safely(gone, goneZone) is { } local)
                            entry.Skipped.Add(local);
                    }
                    break;
            }
        }
    }

    // A long line is continued on the next one, which then starts with a space or a tab.
    static IEnumerable<string> Unfolded(string ics)
    {
        var whole = new StringBuilder();
        foreach (string raw in ics.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
            {
                whole.Append(line, 1, line.Length - 1);
                continue;
            }
            if (whole.Length > 0) yield return whole.ToString();
            whole.Clear().Append(line);
        }
        if (whole.Length > 0) yield return whole.ToString();
    }

    // A skipped or moved date in this computer's time, or null when it can't be one (a date out of range).
    static DateTime? Safely(DateTime wall, TimeZoneInfo? zone)
    {
        try
        {
            return Local(wall, zone);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // "20261116T090000Z" (world time), "20261116T110000" with TZID=Europe/Sofia (that zone, or this computer's when
    // it isn't known), or "20261116" (a whole day). Out: the clock time as written and its zone (UTC for Z, null for
    // this computer's time); Local turns it into this computer's time.
    static bool Moment(string value, string parameters, out DateTime moment, out TimeZoneInfo? zone, out bool allDay)
    {
        string text = value.Trim();
        allDay = false;
        zone = null;
        if (DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out moment))
        {
            allDay = true;
            return true;
        }
        if (text.EndsWith('Z') && DateTime.TryParseExact(text, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.None, out moment))
        {
            zone = TimeZoneInfo.Utc;
            return true;
        }
        if (!DateTime.TryParseExact(text, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out moment)) return false;

        string name = parameters.Split(';').FirstOrDefault(part => part.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))?[5..].Trim('"') ?? "";
        if (name.Length == 0) return true;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(name);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            // An unknown zone name: taken as this computer's time.
        }
        return true;
    }

    static DayOfWeek? Weekday(string code) => code.Trim().ToUpperInvariant() switch
    {
        "MO" => DayOfWeek.Monday,
        "TU" => DayOfWeek.Tuesday,
        "WE" => DayOfWeek.Wednesday,
        "TH" => DayOfWeek.Thursday,
        "FR" => DayOfWeek.Friday,
        "SA" => DayOfWeek.Saturday,
        "SU" => DayOfWeek.Sunday,
        _ => null, // "1MO", "-1FR": not understood
    };

    // "PT1H", "PT1H30M", "P1D", "P1W": how long an event lasts. A negative or empty length isn't used.
    static bool Duration(string value, out TimeSpan length)
    {
        length = TimeSpan.Zero;
        string text = value.Trim().TrimStart('+').ToUpperInvariant();
        if (!text.StartsWith('P')) return false;
        bool time = false;
        int number = -1;
        foreach (char letter in text[1..])
        {
            if (char.IsAsciiDigit(letter))
            {
                if (number > 1_000_000) return false;
                number = Math.Max(number, 0) * 10 + (letter - '0');
                continue;
            }
            if (letter == 'T' && !time && number < 0)
            {
                time = true;
                continue;
            }
            TimeSpan? part = (letter, time) switch
            {
                ('W', false) => TimeSpan.FromDays(7.0 * number),
                ('D', false) => TimeSpan.FromDays(number),
                ('H', true) => TimeSpan.FromHours(number),
                ('M', true) => TimeSpan.FromMinutes(number),
                ('S', true) => TimeSpan.FromSeconds(number),
                _ => null,
            };
            if (part is null || number < 0) return false;
            length += part.Value;
            number = -1;
        }
        return number < 0 && length > TimeSpan.Zero;
    }

    // "Lunch\, then a walk" is written with backslashes: \\ \; \, and \n (a line break, shown as a space), read left to
    // right so "C:\\notes" stays C:\notes.
    static string Text(string value)
    {
        var text = new StringBuilder(value.Length);
        for (int index = 0; index < value.Length; index++)
        {
            char letter = value[index];
            if (letter == '\\' && index + 1 < value.Length && value[index + 1] is '\\' or ';' or ',' or 'n' or 'N')
            {
                char next = value[++index];
                text.Append(next is 'n' or 'N' ? ' ' : next);
                continue;
            }
            text.Append(letter);
        }
        return text.ToString().Trim();
    }
}
