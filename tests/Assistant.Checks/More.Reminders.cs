using System.Globalization;
using Assistant.Core;
using Assistant.Core.Organizer;

namespace Assistant.Checks;

/// <summary>
/// Reminders in UTC: kept and compared in UTC so the clocks going back in autumn (an hour shown twice) or forward in
/// spring (an hour skipped) never make a timer go off an hour late. Uses a made-up time zone with Sofia's rules
/// (UTC+2, summer time UTC+3 from 03:00 on the last Sunday of March to 04:00 on the last Sunday of October), so the
/// checks don't depend on this computer's clock or time zone.
/// </summary>
static partial class More
{
    static partial void Reminders(CheckFn check, string root, string cases)
    {
        Directory.CreateDirectory(root);
        TimeZoneInfo zone = SofiaRules();
        static DateTime Utc(int month, int day, int hour, int minute = 0, int year = 2026) =>
            new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
        static DateTime Wall(int month, int day, int hour, int minute = 0, int year = 2026) =>
            new(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        static string Show(DateTime time) => time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " " + time.Kind;

        // ---- Wall clock and UTC ----------------------------------------------------------------------------------
        // In 2026 the clocks go back on Sunday 25 October (04:00 summer time becomes 03:00) and forward on Sunday 29
        // March (03:00 becomes 04:00).
        DateTime winter = WallClock.ToUtc(Wall(12, 24, 9), zone);
        check("reminders: a winter wall clock time is 2 hours ahead of UTC", winter == Utc(12, 24, 7) && winter.Kind == DateTimeKind.Utc, Show(winter));
        DateTime summer = WallClock.ToUtc(Wall(7, 1, 9), zone);
        check("reminders: a summer wall clock time is 3 hours ahead of UTC", summer == Utc(7, 1, 6), Show(summer));
        DateTime twice = WallClock.ToUtc(Wall(10, 25, 3, 5), zone);
        check("reminders: 03:05 on the night the clocks go back (shown twice) is the first one, never late",
              twice == Utc(10, 25, 0, 5), Show(twice));
        DateTime skipped = WallClock.ToUtc(Wall(3, 29, 3, 30), zone);
        check("reminders: 03:30 on the night the clocks skip it is the moment they jump (04:00 summer time)",
              skipped == Utc(3, 29, 1, 0), Show(skipped));
        check("reminders: a time already in UTC is kept", WallClock.ToUtc(Utc(10, 25, 0, 5), zone) == Utc(10, 25, 0, 5));
        check("reminders: UTC back to the wall clock", WallClock.ToLocal(Utc(10, 25, 1, 5), zone) == Wall(10, 25, 3, 5),
              Show(WallClock.ToLocal(Utc(10, 25, 1, 5), zone)));
        check("reminders: the very first day a calendar holds doesn't crash", WallClock.ToUtc(DateTime.MinValue, zone) == DateTime.MinValue);

        // ---- Timers and "in 2 hours" across a clock change -------------------------------------------------------
        // A 10-minute timer set at 03:55 summer time (00:55 UTC) on the night the clocks go back. Kept as a wall clock
        // time it was "due 04:05", which only comes after the repeated hour: 70 minutes later.
        string timerFile = Path.Combine(root, "timer.json");
        var timers = new ReminderStore(timerFile, zone);
        DateTime setAt = Utc(10, 25, 0, 55);
        timers.Add(new ReminderEntry(setAt + TimeSpan.FromMinutes(10), "tea", Timer: true));
        check("reminders: a 10-minute timer across the clocks going back isn't due after 9 minutes",
              timers.TakeDue(setAt + TimeSpan.FromMinutes(9)).Count == 0);
        IReadOnlyList<ReminderEntry> rang = timers.TakeDue(setAt + TimeSpan.FromMinutes(10));
        check("reminders: a 10-minute timer across the clocks going back is due after 10 minutes, not 70",
              rang.Count == 1 && rang[0].Text == "tea", $"{rang.Count} due");
        check("reminders: that timer reads 03:05 on the wall clock (the second 03:05)",
              rang.Count == 1 && timers.ToLocal(rang[0].Due) == Wall(10, 25, 3, 5), rang.Count == 1 ? Show(timers.ToLocal(rang[0].Due)) : "");
        string oldWay = Wall(10, 25, 3, 55).AddMinutes(10).ToString("HH:mm", CultureInfo.InvariantCulture);
        check("reminders: (the old wall clock sum said 04:05, an hour late)", oldWay == "04:05", oldWay);

        DateTime autumn = WallClock.After(Wall(10, 25, 2, 30), TimeSpan.FromHours(2), zone);
        check("reminders: \"in 2 hours\" at 02:30 on the night the clocks go back is 03:30, not 04:30", autumn == Wall(10, 25, 3, 30), Show(autumn));
        DateTime spring = WallClock.After(Wall(3, 29, 2, 30), TimeSpan.FromHours(2), zone);
        check("reminders: \"in 2 hours\" at 02:30 on the night the clocks go forward is 05:30, not 04:30", spring == Wall(3, 29, 5, 30), Show(spring));
        DateTime quiet = WallClock.After(Wall(12, 1, 10), TimeSpan.FromHours(2), zone);
        check("reminders: \"in 2 hours\" on an ordinary day is just 2 hours on", quiet == Wall(12, 1, 12), Show(quiet));
        check("reminders: \"in 2 hours\" is a length of time", WhenParser.After("in 2 hours") == TimeSpan.FromHours(2)
              && WhenParser.After("след половин час") == TimeSpan.FromMinutes(30), $"{WhenParser.After("in 2 hours")}");
        check("reminders: \"tomorrow at 9\" isn't a length of time", WhenParser.After("tomorrow at 9") is null);

        // ---- Kept in UTC -----------------------------------------------------------------------------------------
        string savedFile = Path.Combine(root, "saved.json");
        var saved = new ReminderStore(savedFile, zone);
        saved.Add(new ReminderEntry(Wall(12, 24, 9), "gifts", Timer: false));  // "on 24 December at 9", from the wall clock
        saved.Add(new ReminderEntry(Utc(10, 25, 1, 5), "tea", Timer: true));   // a timer, already in UTC
        string written = File.ReadAllText(savedFile);
        check("reminders: a wall clock time is written to the file in UTC", written.Contains("\"2026-12-24T07:00:00Z\"", StringComparison.Ordinal), written);
        check("reminders: a UTC time is written as it is", written.Contains("\"2026-10-25T01:05:00Z\"", StringComparison.Ordinal), written);
        check("reminders: every time in the store is marked UTC", saved.All.All(entry => entry.Due.Kind == DateTimeKind.Utc));
        bool notYet = saved.TakeDue(Utc(12, 24, 6, 59)).Select(entry => entry.Text).SequenceEqual(["tea"]);
        bool now9 = saved.TakeDue(Utc(12, 24, 7, 0)).Select(entry => entry.Text).SequenceEqual(["gifts"]);
        check("reminders: \"24 December at 9\" is due at 07:00 UTC, not a minute before and not at 09:00 UTC", notYet && now9, $"{notYet} {now9}");

        // Saved and read back: the same entries, the same times, no second shift.
        string roundFile = Path.Combine(root, "round.json");
        var first = new ReminderStore(roundFile, zone);
        first.Add(new ReminderEntry(Wall(12, 24, 9), "gifts", Timer: false));
        first.Add(new ReminderEntry(Utc(10, 25, 1, 5), "tea", Timer: true));
        first.Add(new ReminderEntry(Wall(3, 29, 3, 30, year: 2027), "", Timer: false));
        var second = new ReminderStore(roundFile, zone);
        var third = new ReminderStore(roundFile, zone);
        bool same = first.All.Count == 3
                    && first.All.SequenceEqual(second.All) && second.All.SequenceEqual(third.All)
                    && third.All.All(entry => entry.Due.Kind == DateTimeKind.Utc);
        check("reminders: saved and read back twice, nothing lost or moved", same,
              string.Join(" | ", third.All.Select(entry => $"{Show(entry.Due)} {entry.Text} {entry.Timer}")));

        // ---- An old reminders.json (wall clock times, no "Z") ----------------------------------------------------
        string oldFile = Path.Combine(root, "old.json");
        File.WriteAllText(oldFile, """
            {
              "reminders": [
                { "due": "2026-10-25T03:05:00", "text": "tea", "timer": true },
                { "due": "2026-12-24T09:00:00", "text": "gifts", "timer": false },
                { "due": "2026-07-01T09:00:00", "text": "summer", "timer": false },
                { "due": "2027-03-28T03:30:00", "text": "", "timer": false }
              ]
            }
            """);
        var old = new ReminderStore(oldFile, zone);
        IReadOnlyList<ReminderEntry> migrated = old.All;
        string list = string.Join(" | ", migrated.Select(entry => $"{Show(entry.Due)} {entry.Text}"));
        check("reminders: an old file keeps all its reminders", migrated.Count == 4, list);
        check("reminders: an old file's wall clock times become UTC",
              migrated.Count == 4 && migrated.All(entry => entry.Due.Kind == DateTimeKind.Utc)
              && migrated.Single(entry => entry.Text == "gifts").Due == Utc(12, 24, 7)
              && migrated.Single(entry => entry.Text == "summer").Due == Utc(7, 1, 6)
              && migrated.Single(entry => entry.Text == "tea").Due == Utc(10, 25, 0, 5)  // the first 03:05, as before
              && migrated.Single(entry => entry.Text == "").Due == Utc(3, 28, 1, 0, year: 2027), list);
        check("reminders: an old file keeps whether each was a timer",
              migrated.Count == 4 && migrated.Single(entry => entry.Text == "tea").Timer && !migrated.Single(entry => entry.Text == "gifts").Timer, list);
        string rewritten = File.ReadAllText(oldFile);
        check("reminders: an old file is written back in UTC straight away",
              rewritten.Contains("\"2026-12-24T07:00:00Z\"", StringComparison.Ordinal) && !rewritten.Contains("\"2026-12-24T09:00:00\"", StringComparison.Ordinal), rewritten);
        var reopened = new ReminderStore(oldFile, zone);
        check("reminders: an old file read a second time isn't shifted again", reopened.All.SequenceEqual(migrated),
              string.Join(" | ", reopened.All.Select(entry => $"{Show(entry.Due)} {entry.Text}")));
        check("reminders: an old file leaves no reminders.json.bad behind", !File.Exists(oldFile + ".bad"));

        // ---- What reaches IReminders from "remind me …" ----------------------------------------------------------
        var recorded = new RecordingReminders();
        var organizer = new OrganizerAnswers(new NotesStore(Path.Combine(root, "notes.md")), new TodoStore(Path.Combine(root, "todo.md")), recorded);
        var now = new DateTime(2026, 12, 1, 10, 0, 0);
        string inTwo = organizer.TryAnswer("remind me in 2 hours to stretch", now)?.Text ?? "(no answer)";
        check("reminders: \"remind me in 2 hours\" is set as 2 hours of real time",
              recorded.Calls.Count == 1 && recorded.Calls[0] == "after 02:00:00 stretch", string.Join("; ", recorded.Calls) + " / " + inTwo);
        check("reminders: \"remind me in 2 hours\" still says the time", inTwo.Contains("today at 12:00"), inTwo);
        recorded.Calls.Clear();
        string tomorrow = organizer.TryAnswer("remind me tomorrow at 9 to call the bank", now)?.Text ?? "(no answer)";
        check("reminders: \"remind me tomorrow at 9\" is set on the wall clock",
              recorded.Calls.Count == 1 && recorded.Calls[0] == "at 2026-12-02 09:00 call the bank", string.Join("; ", recorded.Calls) + " / " + tomorrow);
        recorded.Calls.Clear();
        organizer.TryAnswer("remind me to stretch in 30 minutes", now);
        check("reminders: \"remind me to … in 30 minutes\" is real time too",
              recorded.Calls.Count == 1 && recorded.Calls[0] == "after 00:30:00 stretch", string.Join("; ", recorded.Calls));
    }

    /// <summary>A time zone with Sofia's rules, made here so the checks are the same on every computer.</summary>
    static TimeZoneInfo SofiaRules()
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 4, 0, 0), 10, 5, DayOfWeek.Sunday));
        return TimeZoneInfo.CreateCustomTimeZone("Checks Sofia", TimeSpan.FromHours(2), "Checks Sofia", "EET", "EEST", [rule]);
    }

    sealed class RecordingReminders : IReminders
    {
        public List<string> Calls { get; } = [];
        public bool Start(TimeSpan after, string label) { Calls.Add($"timer {after} {label}"); return true; }
        public bool At(DateTime due, string label) { Calls.Add($"at {due.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} {label}"); return true; }
        public bool After(TimeSpan after, string label) { Calls.Add($"after {after} {label}"); return true; }
        public IReadOnlyList<(string Label, TimeSpan Left)> Running => [];
        public IReadOnlyList<(string Label, DateTime Due, bool Timer)> Upcoming => [];
        public int CancelAll() => 0;
        public IReadOnlyList<string> Cancel(string words) => [];
    }
}
