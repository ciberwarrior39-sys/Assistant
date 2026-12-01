using System.Globalization;
using Assistant.Core.Agenda;

namespace Assistant.Checks;

static partial class More
{
    // Calendar time zones: repeats are worked out in the event's own zone, then shown in this computer's time. The
    // expected times are worked out with TimeZoneInfo too, so the checks hold wherever this computer is.
    static partial void Calendar(CheckFn check, string root, string cases)
    {
        static string Ics(params string[] lines) => string.Join("\r\n", ["BEGIN:VCALENDAR", .. lines, "END:VCALENDAR"]);
        static string Starts(IEnumerable<CalendarEvent> events) =>
            string.Join(", ", events.Select(item => item.Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        static string Time(DateTime moment) => moment.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        static TimeZoneInfo? Zone(string id)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return null;
            }
        }
        // A clock time in a zone, as this computer's time.
        static DateTime Here(DateTime wall, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(wall, zone, TimeZoneInfo.Local);
        // The one occurrence expected on that local day, and what was found.
        void OnDay(string name, string ics, DateTime want)
        {
            var found = IcsCalendar.Between(ics, want.Date, want.Date.AddDays(1));
            check(name, found.Count == 1 && found[0].Start == want, $"want {Time(want)}, got {Starts(found)}");
        }

        // A daily event in world time, across New York's change (8 March), Europe's (29 March and 25 October) and
        // New York's again (1 November): always 09:00 UTC.
        string utcDaily = Ics("BEGIN:VEVENT", "SUMMARY:Call", "DTSTART:20260301T090000Z", "DTEND:20260301T093000Z", "RRULE:FREQ=DAILY", "END:VEVENT");
        foreach (DateTime day in new[] { new DateTime(2026, 3, 2), new DateTime(2026, 3, 10), new DateTime(2026, 4, 1), new DateTime(2026, 10, 28), new DateTime(2026, 11, 5) })
        {
            DateTime want = TimeZoneInfo.ConvertTimeFromUtc(day.AddHours(9), TimeZoneInfo.Local);
            OnDay($"a daily 09:00Z event is 09:00 UTC on {day:yyyy-MM-dd}", utcDaily, want);
        }
        var half = IcsCalendar.Between(utcDaily, new DateTime(2026, 7, 1), new DateTime(2026, 7, 2));
        check("a daily 09:00Z event keeps its 30 minutes after a clock change", half.Count == 1 && half[0].End - half[0].Start == TimeSpan.FromMinutes(30),
              half.Count == 1 ? $"{Time(half[0].Start)}-{Time(half[0].End)}" : Starts(half));

        // Floating times (no Z, no TZID) are this computer's clock and stay there.
        OnDay("a daily floating 09:00 event stays 09:00 here after a clock change",
              Ics("BEGIN:VEVENT", "SUMMARY:Pills", "DTSTART:20260301T090000", "RRULE:FREQ=DAILY", "END:VEVENT"), new DateTime(2026, 4, 1, 9, 0, 0));

        TimeZoneInfo? newYork = Zone("America/New_York");
        if (newYork is not null)
        {
            // Weekly on Monday and Wednesday at 09:00 New York time, written with the IANA name and with the Windows one.
            foreach (string id in new[] { "America/New_York", "Eastern Standard Time" })
            {
                string weekly = Ics("BEGIN:VEVENT", "SUMMARY:Standup", $"DTSTART;TZID={id}:20260302T090000", "RRULE:FREQ=WEEKLY;BYDAY=MO,WE", "END:VEVENT");
                foreach (DateTime wall in new[] { new DateTime(2026, 3, 4, 9, 0, 0), new DateTime(2026, 3, 11, 9, 0, 0), new DateTime(2026, 3, 30, 9, 0, 0), new DateTime(2026, 11, 4, 9, 0, 0) })
                    OnDay($"a weekly Mon/Wed 09:00 {id} event is 09:00 New York time on {wall:yyyy-MM-dd}", weekly, Here(wall, newYork));
                var week = IcsCalendar.Between(weekly, Here(new DateTime(2026, 3, 9), newYork), Here(new DateTime(2026, 3, 16), newYork));
                check($"a weekly Mon/Wed {id} event shows twice in the week New York's clocks change",
                      Starts(week) == Starts([new("", Here(new DateTime(2026, 3, 9, 9, 0, 0), newYork), default, false), new("", Here(new DateTime(2026, 3, 11, 9, 0, 0), newYork), default, false)]),
                      Starts(week));
            }

            // 02:30 doesn't exist in New York on 8 March 2026; iCalendar says it's read with the offset from before, so 03:30.
            OnDay("a daily 02:30 New York event is 03:30 New York time on the morning the clocks skip 02:30",
                  Ics("BEGIN:VEVENT", "SUMMARY:Early", "DTSTART;TZID=America/New_York:20260301T023000", "RRULE:FREQ=DAILY", "END:VEVENT"),
                  TimeZoneInfo.ConvertTimeFromUtc(new DateTime(2026, 3, 8, 7, 30, 0), TimeZoneInfo.Local));

            // UNTIL in world time ends a New York series on the right day after New York's change (13:00Z is 09:00 EDT).
            var until = IcsCalendar.Between(Ics("BEGIN:VEVENT", "SUMMARY:Course", "DTSTART;TZID=America/New_York:20260305T090000",
                                                "RRULE:FREQ=DAILY;UNTIL=20260310T130000Z", "END:VEVENT"),
                                            Here(new DateTime(2026, 3, 9), newYork), Here(new DateTime(2026, 3, 13), newYork));
            check("a New York series with UNTIL=…T130000Z includes 10 March 09:00 EDT and stops there",
                  Starts(until) == $"{Time(Here(new DateTime(2026, 3, 9, 9, 0, 0), newYork))}, {Time(Here(new DateTime(2026, 3, 10, 9, 0, 0), newYork))}",
                  Starts(until));
        }

        TimeZoneInfo? berlin = Zone("Europe/Berlin");
        if (berlin is not null)
        {
            // A daily 10:00 Berlin series across Europe's change: one date skipped in Berlin time, one skipped in world time
            // (08:00Z is 10:00 in Berlin's summer), one moved to 15:00 and one cancelled through RECURRENCE-ID.
            string series = Ics("BEGIN:VEVENT", "UID:walk-1", "SUMMARY:Walk", "DTSTART;TZID=Europe/Berlin:20260320T100000", "DTEND;TZID=Europe/Berlin:20260320T110000",
                                "RRULE:FREQ=DAILY", "EXDATE;TZID=Europe/Berlin:20260330T100000", "EXDATE:20260401T080000Z", "END:VEVENT",
                                "BEGIN:VEVENT", "UID:walk-1", "SUMMARY:Walk (later)", "RECURRENCE-ID;TZID=Europe/Berlin:20260331T100000",
                                "DTSTART;TZID=Europe/Berlin:20260331T150000", "DTEND;TZID=Europe/Berlin:20260331T160000", "END:VEVENT",
                                "BEGIN:VEVENT", "UID:walk-1", "SUMMARY:Walk", "RECURRENCE-ID:20260403T080000Z", "STATUS:CANCELLED",
                                "DTSTART;TZID=Europe/Berlin:20260403T100000", "END:VEVENT");
            var walks = IcsCalendar.Between(series, Here(new DateTime(2026, 3, 28, 5, 0, 0), berlin), Here(new DateTime(2026, 4, 4, 20, 0, 0), berlin));
            string want = string.Join(", ", new[] { new DateTime(2026, 3, 28, 10, 0, 0), new DateTime(2026, 3, 29, 10, 0, 0), new DateTime(2026, 3, 31, 15, 0, 0),
                                                    new DateTime(2026, 4, 2, 10, 0, 0), new DateTime(2026, 4, 4, 10, 0, 0) }.Select(wall => Time(Here(wall, berlin))));
            check("a Berlin series skips its EXDATEs (Berlin time and Z) and moved/cancelled dates after Europe's clock change", Starts(walks) == want,
                  $"want {want}, got {Starts(walks)}");
            check("a Berlin series' occurrences are an hour long on both sides of the change",
                  walks.Count > 0 && walks.All(item => item.End - item.Start == TimeSpan.FromHours(1)), Starts(walks));
        }

        // All-day yearly events stay on their date, including 29 February only in leap years.
        string birthday = Ics("BEGIN:VEVENT", "SUMMARY:Birthday", "DTSTART;VALUE=DATE:20200315", "DTEND;VALUE=DATE:20200316", "RRULE:FREQ=YEARLY", "END:VEVENT",
                              "BEGIN:VEVENT", "SUMMARY:Leap day", "DTSTART;VALUE=DATE:20200229", "RRULE:FREQ=YEARLY", "END:VEVENT");
        var year = IcsCalendar.Between(birthday, new DateTime(2026, 1, 1), new DateTime(2027, 1, 1));
        check("an all-day yearly event is on 15 March 2026, all day", year.Count == 1 && year[0].AllDay && year[0].Start == new DateTime(2026, 3, 15)
              && year[0].End == new DateTime(2026, 3, 16), Starts(year));
        var leapYear = IcsCalendar.Between(birthday, new DateTime(2028, 1, 1), new DateTime(2029, 1, 1));
        check("an all-day yearly 29 February event shows in 2028", Starts(leapYear) == "2028-02-29 00:00, 2028-03-15 00:00", Starts(leapYear));

        // A huge INTERVAL ends the series instead of breaking the whole calendar.
        string extreme = Ics("BEGIN:VEVENT", "SUMMARY:Daily huge", "DTSTART:20261201T080000", "RRULE:FREQ=DAILY;INTERVAL=2147483647", "END:VEVENT",
                             "BEGIN:VEVENT", "SUMMARY:Weekly huge", "DTSTART:20261201T090000", "RRULE:FREQ=WEEKLY;INTERVAL=999999999;BYDAY=TU,TH", "END:VEVENT",
                             "BEGIN:VEVENT", "SUMMARY:Monthly huge", "DTSTART:20261201T100000", "RRULE:FREQ=MONTHLY;INTERVAL=2000000000", "END:VEVENT",
                             "BEGIN:VEVENT", "SUMMARY:Yearly huge", "DTSTART:20261201T110000Z", "RRULE:FREQ=YEARLY;INTERVAL=2000000000", "END:VEVENT",
                             "BEGIN:VEVENT", "SUMMARY:Yearly far", "DTSTART:99981201T110000", "RRULE:FREQ=YEARLY;INTERVAL=5000", "END:VEVENT",
                             "BEGIN:VEVENT", "SUMMARY:Dentist", "DTSTART:20261203T140000", "END:VEVENT");
        try
        {
            var odd = IcsCalendar.Between(extreme, new DateTime(2026, 12, 1), new DateTime(2027, 1, 1));
            // The weekly one is on Tuesday 1 and Thursday 3 December, its first week; the others once each.
            string titles = string.Join(", ", odd.Select(item => item.Title).Order(StringComparer.Ordinal));
            check("huge INTERVALs show only their first occurrences and the rest of the calendar still shows",
                  titles == "Daily huge, Dentist, Monthly huge, Weekly huge, Weekly huge, Yearly huge", titles);
            var later = IcsCalendar.Between(extreme, new DateTime(2027, 1, 1), DateTime.MaxValue);
            check("huge INTERVALs don't repeat before the year 9999 (and a search to the end of time doesn't fail)",
                  later.Select(item => item.Title).SequenceEqual(["Yearly far"]), string.Join(", ", later.Select(item => $"{item.Title} {Time(item.Start)}")));
        }
        catch (Exception ex)
        {
            check("a calendar with huge INTERVALs is read without errors", false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }
}
