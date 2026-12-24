using System.Globalization;
using System.Text;
using System.Text.Json;
using Assistant.Core;
using Assistant.Core.Actions;
using Assistant.Core.Agenda;
using Assistant.Core.Backup;
using Assistant.Core.Memory;
using Assistant.Core.Organizer;
using Assistant.Core.Search;
using Assistant.Core.Storage;
using Assistant.Core.Understanding;

namespace Assistant.Checks;

/// <summary>
/// Edge cases in the parts that are plain logic: times and dates in reminders, sums, the calendar file, Latin and
/// Cyrillic spelling, backups, retention, follow-ups. Each check names the input and what it should give.
///
/// Checks made with <c>Bug(...)</c> pin down a bug found in the code that wasn't fixed when the check was written:
/// they fail until it is, and the run lists them again at the end under "Known bugs still open". Once one passes,
/// turn it into an ordinary <c>Check(...)</c>.
/// </summary>
/// <summary>Records one check: passed or not, and what was seen when not.</summary>
delegate void CheckFn(string name, bool ok, string detail = "");

static class Hunt
{
    static readonly List<string> OpenBugs = [];

    /// <summary>The known bugs that still fail, for the summary at the end of the run.</summary>
    public static IReadOnlyList<string> StillOpen => OpenBugs;

    public static async Task<(int Passed, int Failed)> RunAsync(string root, string cases, bool showAll)
    {
        int passed = 0, failed = 0;
        void Check(string name, bool ok, string detail = "")
        {
            if (ok)
            {
                passed++;
                if (showAll) Console.WriteLine($"ok    hunt: {name}");
            }
            else
            {
                failed++;
                Console.WriteLine($"FAIL  hunt: {name}  {detail}");
            }
        }
        void Bug(string name, bool ok, string detail = "")
        {
            if (ok)
            {
                passed++;
                if (showAll) Console.WriteLine($"ok    hunt (was a known bug, now fixed): {name}");
            }
            else
            {
                failed++;
                OpenBugs.Add(name);
                Console.WriteLine($"FAIL  hunt [known bug]: {name}  {detail}");
            }
        }
        // Runs one part; an exception fails that part only.
        void Part(string name, Action body)
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                Check($"{name} ran without errors", false, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        Part("when", () => WhenChecks(Check, Bug));
        Part("reminders", () => ReminderChecks(Path.Combine(root, "reminders"), Check, Bug));
        Part("quick answers", () => QuickChecks(Check, Bug));
        Part("calendar file", () => CalendarFileChecks(Check, Bug));
        try
        {
            await CalendarAnswerChecks(Check, Bug);
        }
        catch (Exception ex)
        {
            Check("calendar answers ran without errors", false, $"{ex.GetType().Name}: {ex.Message}");
        }
        Part("spelling", () => SpellingChecks(Check, Bug));
        Part("backup", () => BackupChecks(Path.Combine(root, "backup"), Check, Bug));
        Part("retention", () => RetentionChecks(Path.Combine(root, "retention"), Check));
        Part("follow-ups", () => FollowUpChecks(Check, Bug));
        Part("scam signs and actions", () => ScamAndActionChecks(Check, Bug));
        Part("text", () => TextChecks(Path.Combine(root, "text"), Check, Bug));
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover temporary files are harmless.
        }
        return (passed, failed);
    }

    // ---- Times: WhenParser ----------------------------------------------------------------------------------------

    static string When(string text, DateTime now)
    {
        try
        {
            return WhenParser.Parse(text, now)?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "null";
        }
        catch (Exception ex)
        {
            return "throws " + ex.GetType().Name;
        }
    }

    static void WhenChecks(CheckFn check, CheckFn bug)
    {
        var tuesday = new DateTime(2026, 12, 1, 10, 0, 0); // a Tuesday morning
        (string Text, string Want)[] cases =
        [
            ("at 9 a.m.", "2026-12-02 09:00"),          // the final dot used to be trimmed off "a.m." and the time lost
            ("tomorrow at 9 p.m.", "2026-12-02 21:00"),
            ("at 18:30", "2026-12-01 18:30"),
            ("at 6", "2026-12-01 18:00"),                // a bare hour already past: later today
            ("at 24:00", "null"),
            ("at 7:60", "null"),
            ("at 13pm", "null"),
            ("at 12am", "2026-12-02 00:00"),
            ("at 12pm", "2026-12-01 12:00"),
            ("in 1,5 hours", "2026-12-01 11:30"),
            ("in half an hour", "2026-12-01 10:30"),
            ("in 99999999999999 weeks", "null"),          // used to overflow TimeSpan
            ("in 2 years", "null"),
            ("the day after tomorrow at 9", "2026-12-03 09:00"),
            ("on friday at 10", "2026-12-04 10:00"),
            ("at 9 tomorrow", "2026-12-02 09:00"),
            ("утре в 9", "2026-12-02 09:00"),
            ("в петък в 10", "2026-12-04 10:00"),
            ("вдругиден в 8", "2026-12-03 08:00"),
            ("след 2 часа", "2026-12-01 12:00"),
            ("след половин час", "2026-12-01 10:30"),
            ("в 6 вечерта", "2026-12-01 18:00"),
            ("довечера", "2026-12-01 20:00"),
            ("в 18 ч.", "2026-12-01 18:00"),
            ("утре сутринта", "2026-12-02 09:00"),
            ("whenever you like", "null"),
        ];
        foreach ((string text, string want) in cases)
        {
            string got = When(text, tuesday);
            check($"when \"{text}\" on Tue 10:00 is {want}", got == want, $"got {got}");
        }

        // The end of a month, a year and February.
        var newYearsEve = new DateTime(2026, 12, 31, 23, 30, 0);
        check("\"tomorrow at 9\" on 31 December is 1 January", When("tomorrow at 9", newYearsEve) == "2027-01-01 09:00", When("tomorrow at 9", newYearsEve));
        check("\"in 2 hours\" late on 31 December crosses the year", When("in 2 hours", newYearsEve) == "2027-01-01 01:30", When("in 2 hours", newYearsEve));
        check("\"at 7\" late on 31 December is the next morning", When("at 7", newYearsEve) == "2027-01-01 07:00", When("at 7", newYearsEve));
        check("\"tomorrow\" on 28 Feb of a leap year is the 29th", When("tomorrow", new DateTime(2028, 2, 28, 12, 0, 0)) == "2028-02-29 09:00",
              When("tomorrow", new DateTime(2028, 2, 28, 12, 0, 0)));
        check("\"tomorrow\" on 28 Feb of another year is 1 March", When("tomorrow", new DateTime(2027, 2, 28, 12, 0, 0)) == "2027-03-01 09:00",
              When("tomorrow", new DateTime(2027, 2, 28, 12, 0, 0)));
        check("\"on friday at 9am\" said on Friday evening is next week", When("on friday at 9am", new DateTime(2026, 12, 4, 19, 0, 0)) == "2026-12-11 09:00",
              When("on friday at 9am", new DateTime(2026, 12, 4, 19, 0, 0)));

        // "on Friday at 10" said on Friday at 19:00 is next Friday morning, not 22:00 tonight.
        string fridayEvening = When("on friday at 10", new DateTime(2026, 12, 4, 19, 0, 0));
        check("when \"on friday at 10\" said on Friday 19:00 is next Friday 10:00", fridayEvening == "2026-12-11 10:00", $"got {fridayEvening}");

        // Hour 0 is never "pm": "at 00:30" at 10:00 is half past midnight tonight, not 12:30 today.
        string halfPastMidnight = When("at 00:30", tuesday);
        bug("when \"at 00:30\" on Tue 10:00 is 00:30 the next night (WhenParser 'later' rule adds 12h to hour 0)",
            halfPastMidnight == "2026-12-02 00:30", $"got {halfPastMidnight}");

        // "09:00" with a leading zero is a 24-hour time: never 21:00.
        string nineSharp = When("at 09:00", tuesday);
        bug("when \"at 09:00\" on Tue 10:00 is 09:00 tomorrow (a two-digit 24h time is moved to 21:00)",
            nineSharp == "2026-12-02 09:00", $"got {nineSharp}");

        // "tonight at midnight" is the midnight that ends today; "tonight" sets the day to today, so it lands in the past.
        string midnight = When("tonight at midnight", new DateTime(2026, 12, 1, 22, 0, 0));
        bug("when \"tonight at midnight\" at 22:00 is 00:00 the next day", midnight == "2026-12-02 00:00", $"got {midnight}");

        // "next friday" said on a Friday is a week away, not today.
        string nextFriday = When("next friday", new DateTime(2026, 12, 4, 8, 0, 0));
        bug("when \"next friday\" said on Friday morning is next week's Friday", nextFriday == "2026-12-11 09:00", $"got {nextFriday}");

        // A bare hour (1-11, no am/pm, no part of the day, not 24-hour writing) is the next time it comes, morning or afternoon,
        // never 00:00-05:59: "at 3" is the afternoon. A named day: 1-5 the afternoon, 6-11 the morning.
        var evening = new DateTime(2026, 12, 1, 16, 0, 0);
        (string Text, DateTime Now, string Want)[] bareHours =
        [
            ("at 3", evening, "2026-12-02 15:00"),                 // passed 15:00 today: tomorrow's afternoon
            ("at 5", evening, "2026-12-01 17:00"),
            ("at 9", evening, "2026-12-01 21:00"),
            ("at 3", tuesday, "2026-12-01 15:00"),
            ("at 11", tuesday, "2026-12-01 11:00"),
            ("at 3", new DateTime(2026, 12, 1, 2, 0, 0), "2026-12-01 15:00"),
            ("at 3", new DateTime(2026, 12, 1, 23, 30, 0), "2026-12-02 15:00"),
            ("at 9", new DateTime(2026, 12, 1, 22, 0, 0), "2026-12-02 09:00"),
            ("at 3 in the morning", evening, "2026-12-02 03:00"),
            ("at 3pm", evening, "2026-12-02 15:00"),
            ("at 03:00", evening, "2026-12-02 03:00"),           // 24-hour writing stays as written
            ("at 15:00", evening, "2026-12-02 15:00"),
            ("tomorrow at 3", evening, "2026-12-02 15:00"),
            ("tomorrow at 9", evening, "2026-12-02 09:00"),
            ("today at 3", evening, "2026-12-01 15:00"),           // past: refused by the caller, never moved to tomorrow
            ("днес в 3", evening, "2026-12-01 15:00"),
            ("today at 9", new DateTime(2026, 12, 1, 22, 0, 0), "2026-12-01 21:00"),
            ("on friday at 3", tuesday, "2026-12-04 15:00"),
            ("on friday at 9", tuesday, "2026-12-04 09:00"),
            ("в 3", evening, "2026-12-02 15:00"),
            ("в 3 часа", evening, "2026-12-02 15:00"),
            ("в 5", evening, "2026-12-01 17:00"),
            ("утре в 3", evening, "2026-12-02 15:00"),
        ];
        foreach ((string text, DateTime now, string want) in bareHours)
        {
            string got = When(text, now);
            check($"when \"{text}\" at {now:HH:mm} on {now:dd} Dec is {want}", got == want, $"got {got}");
        }
    }

    static void ReminderChecks(string root, CheckFn check, CheckFn bug)
    {
        Directory.CreateDirectory(root);
        var organizer = new OrganizerAnswers(new NotesStore(Path.Combine(root, "notes.md")), new TodoStore(Path.Combine(root, "todo.md")), new FakeReminders());
        var now = new DateTime(2026, 12, 1, 10, 0, 0);
        string Reply(string message) => organizer.TryAnswer(message, now)?.Text ?? "(no answer)";

        string am = Reply("remind me to call mom at 9 a.m.");
        check("\"remind me to call mom at 9 a.m.\" is set for 09:00", am.Contains("tomorrow at 09:00"), am);
        string bank = Reply("remind me to call the bank tomorrow at 5pm");
        check("\"…tomorrow at 5pm\" is set for 17:00", bank.Contains("tomorrow at 17:00") && bank.Contains("call the bank"), bank);
        string huge = Reply("remind me in 99999999999999 weeks to wake up");
        check("a reminder far too far away is refused, not a crash", huge.Contains("didn't understand"), huge);
        string bg = Reply("напомни ми утре в 9 да се обадя на мама");
        check("\"напомни ми утре в 9 да …\" is set for 09:00", bg.Contains("tomorrow at 09:00"), bg);
        // OrganizerAnswers.SetReminder means the label to read "да се обадя …" (see its comment); the patterns drop "да".
        bug("a Bulgarian reminder keeps its \"да\" (\"…: да се обадя на мама\", not \"…: се обадя на мама\")",
            bg.Contains(": да се обадя на мама"), bg);
        string past = Reply("remind me today at 8am to stretch");
        check("a time already past today (\"today at 8am\" at 10:00) is refused", past.Contains("already passed"), past);
        // A routine follows the same rule as "tomorrow at 3": "every day at 3" is 15:00, and a 24-hour "03:00" stays 03:00.
        string daily = RoutineAnswers.TryAnswer("every day at 3 check the mail", new RoutineStore(Path.Combine(root, "routine-3.json")), now) ?? "null";
        check("a routine \"every day at 3\" is at 15:00", daily.Contains("at 15:00"), daily);
        string early = RoutineAnswers.TryAnswer("every morning at 5 check the mail", new RoutineStore(Path.Combine(root, "routine-5.json")), now) ?? "null";
        check("a routine \"every morning at 5\" is at 05:00", early.Contains("at 05:00"), early);
        string dailyAt03 = RoutineAnswers.TryAnswer("every day at 03:00 check the mail", new RoutineStore(Path.Combine(root, "routine-03.json")), now) ?? "null";
        check("a routine \"every day at 03:00\" stays at 03:00", dailyAt03.Contains("at 03:00"), dailyAt03);
        check("Describe: a date more than a week away shows the date",
              OrganizerAnswers.Describe(new DateTime(2026, 12, 20, 9, 0, 0), now) == "on Sun 20 Dec at 09:00",
              OrganizerAnswers.Describe(new DateTime(2026, 12, 20, 9, 0, 0), now));
    }

    // ---- Quick answers ------------------------------------------------------------------------------------------

    static string Quick(string message)
    {
        try
        {
            return QuickAnswers.TryAnswer(message, new DateTime(2026, 12, 1, 10, 0, 0), new Random(1), new FakeReminders()) ?? "(none)";
        }
        catch (Exception ex)
        {
            return "throws " + ex.GetType().Name;
        }
    }

    static void QuickChecks(CheckFn check, CheckFn bug)
    {
        (string Message, Func<string, bool> Ok, string Want)[] cases =
        [
            ("what's 7 / 2", got => got.EndsWith("= 3.5"), "= 3.5"),
            ("what's 1 / 0", got => got.Contains("zero"), "a divide-by-zero answer"),
            ("what's 0.1 + 0.2", got => got.EndsWith("= 0.3"), "= 0.3"),
            ("what's 2 * (3 + 4)", got => got.EndsWith("= 14"), "= 14"),
            ("what's 10 - 2 - 3", got => got.EndsWith("= 5"), "= 5"),
            ("what's 1,000 + 1", got => got.EndsWith("= 1001"), "= 1001"),
            ("what's 12 times 7", got => got == "12 × 7 = 84", "12 × 7 = 84"),
            ("how much is 2 over 3", got => got.EndsWith("= 0.666667"), "= 0.666667"),
            ("what's 99999999999 * 99999999999", got => !got.StartsWith("throws") && !got.Contains('-'), "no crash, no wrapped-around number"),
            ("15% of 200", got => got == "15% of 200 is 30.", "15% of 200 is 30."),
            ("what's 0.5 percent of 1000", got => got == "0.5% of 1000 is 5.", "0.5% of 1000 is 5."),
            ("set a timer for 1.5 hours", got => got == "Timer set for 1 hour 30 minutes.", "Timer set for 1 hour 30 minutes."),
            ("set a timer for 90 seconds", got => got == "Timer set for 1 minute 30 seconds.", "Timer set for 1 minute 30 seconds."),
            ("set a timer for 0 seconds", got => got.Contains("1 second to 24 hours"), "the allowed range"),
            ("set a timer for 99999999999999999999 hours", got => got.Contains("1 second to 24 hours"), "the allowed range, no crash"),
            ("roll a d99999999999", got => got.StartsWith("Dice need"), "too many sides, no crash"),
            ("roll 99999999999 dice", got => got.StartsWith("I can roll"), "too many dice, no crash"),
            ("pick a number between 1 and 9223372036854775807", got => !got.StartsWith("throws"), "no crash"),
            ("pick a number between 5 and 5", got => got == "5.", "5."),
            ("pick a number between 10 and 1", got => int.TryParse(got.TrimEnd('.'), out int n) && n is >= 1 and <= 10, "a number from 1 to 10"),
            ("what's ٣ + ٤", got => !got.StartsWith("throws"), "no crash on Arabic-Indic digits"),
            ("set a timer for ٥ minutes", got => !got.StartsWith("throws"), "no crash on Arabic-Indic digits"),
            ("flip a coin", got => got is "Heads!" or "Tails!", "Heads or Tails"),
        ];
        foreach ((string message, Func<string, bool> ok, string want) in cases)
        {
            string got = Quick(message);
            check($"quick \"{message}\" gives {want}", ok(got), $"got \"{got}\"");
        }

        // A decimal comma (as written in Bulgaria) is read as a thousands separator: "2,5 * 2" becomes 25 × 2 = 50.
        string comma = Quick("what's 2,5 * 2");
        bug("quick \"what's 2,5 * 2\" is 5, not 50 (QuickAnswers.Arithmetic drops every comma)", comma.EndsWith("= 5"), $"got \"{comma}\"");
    }

    // ---- The calendar file: IcsCalendar --------------------------------------------------------------------------

    static string Ics(params string[] lines) => "BEGIN:VCALENDAR\r\n" + string.Join("\r\n", lines) + "\r\nEND:VCALENDAR\r\n";

    static string Starts(IReadOnlyList<CalendarEvent> events) =>
        events.Count == 0 ? "(none)" : string.Join(", ", events.Select(item => item.Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));

    static void CalendarFileChecks(CheckFn check, CheckFn bug)
    {
        var december = (From: new DateTime(2026, 12, 1), To: new DateTime(2027, 1, 1));

        // Regression checks.
        var allDay = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Holiday", "DTSTART;VALUE=DATE:20261201", "END:VEVENT"),
                                         new DateTime(2026, 12, 2), new DateTime(2026, 12, 3));
        check("an all-day event with no end is that day only", allDay.Count == 0, Starts(allDay));

        var overnight = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Night shift", "DTSTART:20261201T230000", "DTEND:20261202T010000", "END:VEVENT"),
                                            new DateTime(2026, 12, 2), new DateTime(2026, 12, 3));
        check("an event over midnight shows on the next day too", overnight.Count == 1, Starts(overnight));

        var old = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Pills", "DTSTART:20100101T080000", "RRULE:FREQ=DAILY", "END:VEVENT"),
                                      new DateTime(2026, 12, 1), new DateTime(2026, 12, 2));
        check("a daily event that began in 2010 still shows in 2026", Starts(old) == "2026-12-01 08:00", Starts(old));

        var counted = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Course", "DTSTART:20100101T080000", "RRULE:FREQ=DAILY;COUNT=10", "END:VEVENT"),
                                          december.From, december.To);
        check("a daily event that ended after 10 times in 2010 doesn't show in 2026", counted.Count == 0, Starts(counted));

        var countNearWindow = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Course", "DTSTART:20261201T080000", "RRULE:FREQ=DAILY;COUNT=3", "END:VEVENT"),
                                                  new DateTime(2026, 12, 3), new DateTime(2026, 12, 10));
        check("COUNT=3 from 1 Dec ends on 3 Dec", Starts(countNearWindow) == "2026-12-03 08:00", Starts(countNearWindow));

        var skipped = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Class", "DTSTART;TZID=Europe/Sofia:20261201T100000", "RRULE:FREQ=DAILY;COUNT=3",
                                              "EXDATE;TZID=Europe/Sofia:20261202T100000", "END:VEVENT"), december.From, december.To);
        check("a skipped date (EXDATE with a time zone) is left out", skipped.Count == 2, Starts(skipped));

        var moved = IcsCalendar.Between(Ics(
            "BEGIN:VEVENT", "UID:standup-1", "SUMMARY:Standup", "DTSTART:20261130T100000", "DTEND:20261130T101500", "RRULE:FREQ=WEEKLY", "END:VEVENT",
            "BEGIN:VEVENT", "UID:standup-1", "RECURRENCE-ID:20261207T100000", "SUMMARY:Standup (moved)", "DTSTART:20261208T150000", "DTEND:20261208T151500", "END:VEVENT"),
            new DateTime(2026, 12, 7), new DateTime(2026, 12, 14));
        check("a moved occurrence (RECURRENCE-ID) shows once, at its new time", Starts(moved) == "2026-12-08 15:00" && moved[0].Title == "Standup (moved)", Starts(moved));

        var folded = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Lunch\\, then", "\ta walk\\;ok", "DTSTART:20261201T120000", "END:VEVENT"), december.From, december.To);
        check("a folded, escaped title is put back together", folded.Count == 1 && folded[0].Title == "Lunch, thena walk;ok", folded.Count == 1 ? folded[0].Title : Starts(folded));

        // A reminder inside the event (VALARM) has its own SUMMARY; Google writes "Alarm notification" there for e-mail
        // reminders, after the event's own SUMMARY. It must not rename the event.
        var alarm = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Dentist", "DTSTART:20261201T090000",
                                            "BEGIN:VALARM", "ACTION:EMAIL", "DESCRIPTION:This is an event reminder", "SUMMARY:Alarm notification",
                                            "TRIGGER:-P0DT0H30M0S", "END:VALARM", "END:VEVENT"), december.From, december.To);
        bug("a VALARM's SUMMARY doesn't replace the event's title (IcsCalendar.Entries reads properties inside VALARM)",
            alarm.Count == 1 && alarm[0].Title == "Dentist", alarm.Count == 1 ? $"title \"{alarm[0].Title}\"" : Starts(alarm));

        // "\\" is an escaped backslash: "C:\\notes" is C:\notes, not "C:\ otes" (the \n inside it isn't a line break).
        var backslash = IcsCalendar.Between(Ics("BEGIN:VEVENT", @"SUMMARY:Back up C:\\notes", "DTSTART:20261201T090000", "END:VEVENT"), december.From, december.To);
        bug(@"an escaped backslash in a title stays a backslash (IcsCalendar.Text replaces \n before \\)",
            backslash.Count == 1 && backslash[0].Title == @"Back up C:\notes", backslash.Count == 1 ? $"title \"{backslash[0].Title}\"" : Starts(backslash));

        // RFC 5545: months without a 31st are skipped and don't count towards COUNT.
        var monthly = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Rent", "DTSTART:20260131T100000", "RRULE:FREQ=MONTHLY;COUNT=3", "END:VEVENT"),
                                          new DateTime(2026, 1, 1), new DateTime(2027, 1, 1));
        bug("monthly on the 31st with COUNT=3 is 31 Jan, 31 Mar, 31 May (skipped months are counted in IcsCalendar.Starts)",
            Starts(monthly) == "2026-01-31 10:00, 2026-03-31 10:00, 2026-05-31 10:00", Starts(monthly));

        // RFC 5545: a yearly event on 29 February only happens in leap years.
        var leap = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Leap birthday", "DTSTART;VALUE=DATE:20280229", "RRULE:FREQ=YEARLY", "END:VEVENT"),
                                       new DateTime(2029, 1, 1), new DateTime(2030, 1, 1));
        bug("a yearly event on 29 Feb doesn't show on 28 Feb in other years (AddYears moves it to the 28th)", leap.Count == 0, Starts(leap));

        // The RFC 5545 example for WKST: weeks start on Monday, so the Sunday after the first Tuesday is in the first week.
        var wkst = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Every other week", "DTSTART:19970805T090000",
                                           "RRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=MO", "END:VEVENT"),
                                       new DateTime(1997, 8, 1), new DateTime(1997, 9, 30));
        bug("every other week on Tue and Sun with WKST=MO is 5, 10, 19, 24 Aug 1997 (IcsCalendar.Starts starts weeks on Sunday)",
            Starts(wkst) == "1997-08-05 09:00, 1997-08-10 09:00, 1997-08-19 09:00, 1997-08-24 09:00", Starts(wkst));

        // A repeating event in world time (Z) keeps its world time: after the clocks change here, it shows an hour off
        // unless the repeats are worked out in UTC. (Passes trivially where this computer has no daylight saving.)
        var utcDaily = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Call", "DTSTART:20260301T090000Z", "RRULE:FREQ=DAILY;COUNT=60", "END:VEVENT"),
                                           new DateTime(2026, 4, 1), new DateTime(2026, 4, 2));
        DateTime utcWant = new DateTime(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc).ToLocalTime();
        bug("a daily 09:00Z event shows at 09:00Z's local time after a clock change (repeats are added in local time)",
            utcDaily.Count == 1 && utcDaily[0].Start == utcWant, $"want {utcWant:yyyy-MM-dd HH:mm}, got {Starts(utcDaily)}");

        // Same for an event in another zone whose clocks change on a different day (New York: 8 March, Europe: 29 March).
        TimeZoneInfo? newYork = null;
        try
        {
            newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // No time zone data: nothing to compare with.
        }
        if (newYork is not null)
        {
            var zoned = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:NY call", "DTSTART;TZID=America/New_York:20260301T090000", "RRULE:FREQ=DAILY;COUNT=60", "END:VEVENT"),
                                            new DateTime(2026, 3, 20), new DateTime(2026, 3, 21));
            DateTime zonedWant = TimeZoneInfo.ConvertTime(new DateTime(2026, 3, 20, 9, 0, 0), newYork, TimeZoneInfo.Local);
            bug("a daily 09:00 New York event is 09:00 New York time after New York's clock change (converted once, then repeated)",
                zoned.Count == 1 && zoned[0].Start == zonedWant, $"want {zonedWant:yyyy-MM-dd HH:mm}, got {Starts(zoned)}");
        }

        // DURATION instead of DTEND (RFC 5545 allows either).
        var duration = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Meeting", "DTSTART:20261201T100000", "DURATION:PT1H", "END:VEVENT"), december.From, december.To);
        bug("an event with DURATION:PT1H ends an hour later (DURATION is not read)",
            duration.Count == 1 && duration[0].End == new DateTime(2026, 12, 1, 11, 0, 0),
            duration.Count == 1 ? $"ends {duration[0].End:yyyy-MM-dd HH:mm}" : Starts(duration));
    }

    // ---- Calendar questions: CalendarAnswers ----------------------------------------------------------------------

    static async Task CalendarAnswerChecks(CheckFn check, CheckFn bug)
    {
        var tuesday = new DateTime(2026, 12, 1, 12, 0, 0);
        var friday = new DateTime(2026, 12, 4, 12, 0, 0);
        string Day(string message, DateTime now) =>
            CalendarAnswers.Parse(message, now) is { } ask ? ask.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "null";

        check("\"on friday\" asked on Tuesday is this Friday", Day("what's on my calendar on friday", tuesday) == "2026-12-04", Day("what's on my calendar on friday", tuesday));
        check("\"last monday\" asked on Tuesday is yesterday", Day("what's on my calendar last monday", tuesday) == "2026-11-30", Day("what's on my calendar last monday", tuesday));
        check("\"next week\" asked on Tuesday starts on Monday", Day("what do I have next week", tuesday) == "2026-12-07", Day("what do I have next week", tuesday));

        string lastFriday = Day("what's on my calendar last friday", friday);
        bug("\"last friday\" asked on a Friday is a week ago, not today (CalendarAnswers.Range: ahead 7 - 7 = 0)",
            lastFriday == "2026-11-27", $"got {lastFriday}");

        // The answer is English; a day name in it must be too, whatever the computer's language.
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("bg-BG");
            CalendarAsk ask = CalendarAnswers.Parse("what's on my calendar on friday", tuesday)!;
            string answer = await CalendarAnswers.AnswerAsync(ask, new FakeCalendar(), tuesday, CancellationToken.None);
            bug("on a Bulgarian Windows the English calendar answer names the day in English (labels use the current culture)",
                !answer.Any(ch => ch is >= 'а' and <= 'я'), $"got \"{answer}\"");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // ---- Latin and Cyrillic: Transliteration ------------------------------------------------------------------------

    static void SpellingChecks(CheckFn check, CheckFn bug)
    {
        (string Word, string? Want)[] cases =
        [
            ("splavi", "сплави"), ("доклад", "doklad"), ("Сплави", "splavi"), ("щастие", "shtastie"), ("shtastie", "щастие"),
            ("zhivot", "живот"), ("България", "balgaria"), ("yunak", "юнак"), ("123", null), ("CVкирилица", null), ("2025", null),
        ];
        foreach ((string word, string? want) in cases)
        {
            string? got = Transliteration.Swap(word);
            check($"swap \"{word}\" is {want ?? "null"}", got == want, $"got {got ?? "null"}");
        }

        // The official Bulgarian system writes "ия" at the end of a word as "ia": София is Sofia, so "sofia" finds София.docx.
        string? sofia = Transliteration.Swap("sofia");
        bug("swap \"sofia\" is \"софия\" (final \"ia\" is \"ия\" in the official system)", sofia == "софия", $"got {sofia ?? "null"}");
        string? sofiaBack = Transliteration.Swap("София");
        bug("swap \"София\" is \"sofia\" (final \"ия\" is \"ia\" in the official system)", sofiaBack == "sofia", $"got {sofiaBack ?? "null"}");
    }

    // ---- Backups: BackupEngine ----------------------------------------------------------------------------------

    static void BackupChecks(string root, CheckFn check, CheckFn bug)
    {
        var labels = BackupEngine.Labels([@"C:\A\Projects", @"D:\Projects", @"C:\B\Projects\", @"E:\"]);
        check("folder labels are unique", string.Join(" | ", labels.Select(item => item.Label)) == "Projects | Projects (D) | Projects (C) | Drive E",
              string.Join(" | ", labels.Select(item => item.Label)));
        check("the same folder twice is one label", BackupEngine.Labels([@"C:\Docs", @"C:\docs\"]).Count == 1);

        // A missing folder "Doc" keeps its copy. "Documents" only starts with the same letters: a file deleted from it must
        // still move to Older versions.
        string source = Path.Combine(root, "pc"), destination = Path.Combine(root, "usb");
        string documents = Path.Combine(source, "Documents"), doc = Path.Combine(source, "Doc");
        Directory.CreateDirectory(documents);
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(documents, "keep.txt"), "keep");
        File.WriteAllText(Path.Combine(documents, "gone.txt"), "gone");
        var now = new DateTime(2026, 12, 1, 10, 0, 0);
        BackupOutcome first = BackupEngine.Run([doc, documents], destination, "id-1", now, CancellationToken.None);
        check("backup: first run copies both files", first.Added == 2 && first.MissingFolders.Count == 1, first.Summary());
        File.Delete(Path.Combine(documents, "gone.txt"));
        BackupOutcome second = BackupEngine.Run([doc, documents], destination, "id-1", now.AddMinutes(5), CancellationToken.None);
        string copy = Path.Combine(BackupEngine.PcFolder(destination), BackupEngine.CurrentFolder, "Documents", "gone.txt");
        bug("backup: a file deleted from \"Documents\" moves to Older versions even when a folder \"Doc\" is missing (BackupEngine.Run checks unreadable folders by bare prefix)",
            second.Removed == 1 && !File.Exists(copy), $"removed {second.Removed}, copy still in Current: {File.Exists(copy)}");
    }

    // ---- Retention ----------------------------------------------------------------------------------------------

    static void RetentionChecks(string root, CheckFn check)
    {
        var data = new DataFolder(root);
        Directory.CreateDirectory(data.ActivityFolder);
        Directory.CreateDirectory(data.MemoryFolder);
        string old = Path.Combine(data.ActivityFolder, "2020-01-01.jsonl");
        string today = Path.Combine(data.ActivityFolder, DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
        string edge = Path.Combine(data.ActivityFolder, DateTime.Today.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
        string fact = Path.Combine(data.MemoryFolder, "about-me.md");
        foreach (string file in new[] { old, today, edge, fact }) File.WriteAllText(file, "x");
        File.SetLastWriteTime(fact, new DateTime(2020, 1, 1));
        int deleted = Retention.Purge(data, Retention.RawLogs);
        check("retention: a log older than 7 days goes", !File.Exists(old));
        check("retention: today's and 7-day-old logs stay", File.Exists(today) && File.Exists(edge), $"deleted {deleted}");
        check("retention: memory is never touched", File.Exists(fact));
    }

    // ---- Follow-ups ---------------------------------------------------------------------------------------------

    static void FollowUpChecks(CheckFn check, CheckFn bug)
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 0);
        Turn calendar = new("what's on my calendar today?", "calendar", "Nothing.", now);
        Rewrite? friday = FollowUps.Carry("and Friday?", [calendar]);
        check("\"and Friday?\" after a calendar answer asks the calendar about Friday",
              friday is { Feature: "calendar" } && CalendarAnswers.Parse(friday.Request, now) is { } ask && ask.From == new DateTime(2026, 12, 4),
              friday?.Request ?? "null");
        check("\"thanks?\" after a calendar answer is not a follow-up", FollowUps.Carry("thanks?", [calendar]) is null);
        check("a model's JSON in a code fence is read", FollowUps.Read("```json\n{\"request\": \"open spotify\", \"feature\": \"action\"}\n```") is { Feature: "action" });
        check("a made-up feature is ignored", FollowUps.Read("{\"request\": \"x\", \"feature\": \"lasers\"}") is null);

        var memory = new ConversationMemory();
        memory.Add("a", "cloud", "x", now);
        check("follow-up memory is forgotten after 10 minutes", memory.Recent(now.AddMinutes(11)).Count == 0);

        // A long answer is cut to 300 characters; cutting between the two halves of an emoji leaves half a character.
        memory.Add("a", "cloud", new string('a', 299) + "😀 and more", now);
        string kept = memory.Recent(now)[^1].Answer;
        bool whole = !kept.Where((ch, index) => char.IsHighSurrogate(ch) && (index + 1 >= kept.Length || !char.IsLowSurrogate(kept[index + 1]))).Any();
        string json;
        try
        {
            json = JsonSerializer.Serialize(kept);
        }
        catch (Exception ex)
        {
            json = "throws " + ex.GetType().Name;
        }
        // Harmless in practice (JSON turns the half into U+FFFD), but the local model then reads a broken character.
        bug("a cut answer in follow-up memory doesn't end in half an emoji (ConversationMemory.Add cuts at a fixed char index)",
            whole, $"ends in a lone surrogate; as JSON: {json[^12..]}");

        var files = new List<FileHit>
        {
            new(@"C:\Users\Me\Desktop\report.docx", now.AddDays(-3)),
            new(@"C:\Users\Me\Documents\report.pdf", now.AddDays(-1)),
            new(@"C:\Users\Me\Downloads\report-old.docx", now.AddDays(-30)),
        };
        Turn found = new("find my report", "tool:search_files", "Found 3.", now) { Files = files };
        check("\"open the 2nd one\" opens the second file", FileFollowUps.Parse("open the 2nd one", [found]) is { File: { } second } && second == files[1]);
        check("\"open the newest\" opens the newest file", FileFollowUps.Parse("open the newest", [found]) is { File: { } newest } && newest == files[1]);
        check("\"open the fifth one\" of three says there were three",
              FileFollowUps.Parse("open the fifth one", [found]) is { File: null, Problem: { } problem } && problem.Contains('3'));
        check("\"отвори второто\" opens the second file", FileFollowUps.Parse("отвори второто", [found]) is { File: { } bg } && bg == files[1]);
        check("\"open the pdf\" opens the pdf", FileFollowUps.Parse("open the pdf", [found]) is { File: { } pdf } && pdf == files[1]);
        check("\"open spotify\" isn't about the list", FileFollowUps.Parse("open spotify", [found]) is null);
    }

    // ---- Scam signs and PC actions ------------------------------------------------------------------------------

    static void ScamAndActionChecks(CheckFn check, CheckFn bug)
    {
        // Ordinary sites whose names are one letter off a brand ("finance" / Binance, "cloud" / iCloud, "revolt" / Revolut)
        // or contain a brand's short word ("meta") are flagged as fakes: ScamSigns.LinkSigns compares every part of the
        // host, subdomains included, with every brand.
        (string Text, string Brand)[] legit =
        [
            ("Market news: https://finance.yahoo.com/quote/AAPL", "Binance"),
            ("The docs are at https://cloud.google.com/run/docs", "Apple (icloud)"),
            ("See https://meta.stackexchange.com/questions/1", "Facebook (meta)"),
            ("Join our server on https://revolt.chat", "Revolut"),
        ];
        foreach ((string text, string brand) in legit)
        {
            ScamReport report = ScamSigns.Check(text);
            bug($"scam: no sign for a real site that only resembles {brand}: {text}", report.Signs.Count == 0, string.Join(" / ", report.Signs));
        }
        check("scam: a look-alike with a digit is still caught", ScamSigns.Check("Log in at https://paypa1-secure.com/login").Signs.Count >= 1);
        check("scam: a brand's own country site is fine", ScamSigns.Check("Order at https://www.amazon.co.uk/dp/B0").Signs.Count == 0,
              string.Join(" / ", ScamSigns.Check("Order at https://www.amazon.co.uk/dp/B0").Signs));
        check("scam: a brand's name in front of another site is caught", ScamSigns.Check("https://amazon.co.uk.verify-login.top/").Signs.Count >= 1);

        check("action: \"set the volume to 50%\" sets 50", ActionParser.Parse("set the volume to 50%") is VolumeChange { Op: VolumeOp.Set, Percent: 50 });
        check("action: \"set volume to 150\" isn't a volume", ActionParser.Parse("set volume to 150") is null);
        check("action: \"close the door\" isn't closing an app", ActionParser.Parse("close the door") is null);
        check("action: \"bluetooth settings\" opens Bluetooth", ActionParser.Parse("open bluetooth settings") is OpenSettings { Link: "ms-settings:bluetooth" });

        // A question that ends in "settings" is read as "open … settings", and any settings word inside it picks the page.
        ActionIntent? audio = ActionParser.Parse("what are the best apex legends audio settings");
        bug("action: \"what are the best apex legends audio settings\" is a question, not opening Sound settings (ActionParser.SettingsRequest: the verb is optional)",
            audio is null, audio?.ToString() ?? "null");
        ActionIntent? discord = ActionParser.Parse("how do I change my discord notification settings");
        bug("action: \"how do I change my discord notification settings\" doesn't open Windows' Notifications",
            discord is null, discord?.ToString() ?? "null");
        // Settings words are matched anywhere inside a word: "npc" has "pc" in it.
        ActionIntent? npc = ActionParser.Parse("open npc settings");
        bug("action: \"open npc settings\" isn't Windows Settings (ActionParser.SettingsPage matches \"pc\" inside \"npc\")",
            npc is not OpenSettings { Link: "ms-settings:" }, npc?.ToString() ?? "null");
        // "quit" is read as closing an app named after the next word.
        ActionIntent? smoking = ActionParser.Parse("quit smoking");
        bug("action: \"quit smoking\" isn't closing an app called \"smoking\"", smoking is null, smoking?.ToString() ?? "null");
    }

    // ---- Text cleanup -------------------------------------------------------------------------------------------

    static void TextChecks(string root, CheckFn check, CheckFn bug)
    {
        check("x^2 becomes x²", MathText.Readable("x^2 + y^2") == "x² + y²", MathText.Readable("x^2 + y^2"));
        check("\\frac{1}{2} becomes 1/2", MathText.Readable(@"$\frac{1}{2}$") == "1/2", MathText.Readable(@"$\frac{1}{2}$"));
        check("money stays money", MathText.Readable("It costs $5 and $10.") == "It costs $5 and $10.", MathText.Readable("It costs $5 and $10."));
        string path = MathText.Readable(@"Saved to C:\new\x^2\file_2.txt, and x^2 is a square.");
        check("a path is left as it is next to maths", path.Contains(@"C:\new\x^2\file_2.txt"), path);
        string code = MathText.Readable("Run:\n```python\nprint(x**2)\n```\nthen x^2.");
        check("code blocks are kept exactly", code.Contains("print(x**2)") && code.Contains("x²"), code);

        var parts = CodeBlocks.Split("Intro\n```cs\nint a = 1;\n```\nOutro\n~~~\nunfinished");
        check("code blocks split into prose and code", parts.Count == 4 && parts[1] is { IsCode: true, Language: "cs" } && parts[3].IsCode,
              string.Join(" | ", parts.Select(part => (part.IsCode ? "code:" : "prose:") + part.Text)));

        // "&" in ordinary words goes once the text has a formula in it (alignment marks are removed everywhere).
        string ampersand = MathText.Readable("Salt & pepper: about x^2 grams.");
        bug("\"&\" in prose survives when the text also has a formula (MathText.Convert removes every \"&\")",
            ampersand.Contains('&'), $"got \"{ampersand}\"");

        check("birthday \"29.02\" is 29 Feb", Birthday.Find(["my birthday is 29.02"]) == (2, 29));
        check("birthday \"31.04\" isn't a date", Birthday.Find(["my birthday is 31.04"]) is null);
        check("birthday \"роден съм на 1 декември\" is 1 Dec", Birthday.Find(["роден съм на 1 декември"]) == (12, 1));
        check("birthday \"born 14 march 1990\" is 14 Mar", Birthday.Find(["I was born 14 march 1990"]) == (3, 14));

        Directory.CreateDirectory(root);
        string written = Path.Combine(root, "settings.json");
        {
            SafeFile.WriteAllText(written, "one");
            SafeFile.WriteAllText(written, "two ✓");
            check("SafeFile overwrites and leaves no temporary file",
                  File.ReadAllText(written, Encoding.UTF8) == "two ✓" && !File.Exists(written + ".tmp"));
        }
    }
}
