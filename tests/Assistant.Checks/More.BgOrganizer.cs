using System.Text.Json;
using System.Text.RegularExpressions;
using Assistant.Core;
using Assistant.Core.Activity;
using Assistant.Core.Agenda;
using Assistant.Core.Memory;
using Assistant.Core.Organizer;
using Assistant.Core.Tools;

namespace Assistant.Checks;

/// <summary>Quick answers, notes, the to-do list, reminders, routines and memory answer in Bulgarian on a Bulgarian turn.</summary>
static partial class More
{
    static partial void BgOrganizer(CheckFn check, string root, string cases)
    {
        Directory.CreateDirectory(root);
        var now = new DateTime(2026, 12, 22, 14, 30, 0); // a Tuesday
        var reminders = new BgReminders();
        var organizer = new OrganizerAnswers(new NotesStore(Path.Combine(root, "notes.md")), new TodoStore(Path.Combine(root, "todo.md")), reminders);
        var routines = new RoutineStore(Path.Combine(root, "routines.json"));

        string Quick(string message) => QuickAnswers.TryAnswer(message, now, new Random(1), reminders) ?? "null";
        string Organize(string message) => organizer.TryAnswer(message, now) is { } reply ? string.Join(" | ", [reply.Text, .. reply.Notes]) : "null";
        string Routine(string message) => RoutineAnswers.TryAnswer(message, routines, now) ?? "null";
        void Is(string name, string got, string expected) => check($"bg: {name}", got == expected, got);

        Is("English date unchanged", Quick("what's the date"), "Today is Tuesday, 22 December 2026.");
        Is("English timer unchanged", Quick("set a timer for 1 minute"), "Timer set for 1 minute.");
        Is("English sum unchanged", Quick("5 / 2"), "5 ÷ 2 = 2.5");
        try
        {
            ReplyLanguage.Bulgarian = true;
            Is("time", Quick("what time is it"), "Часът е 14:30.");
            Is("date", Quick("what's the date"), "Днес е вторник, 22 декември 2026 година.");
            Is("sum with a decimal comma", Quick("5 / 2"), "5 ÷ 2 = 2,5");
            Is("one minute", Quick("set a timer for 1 minute"), "Пуснах таймер за една минута.");
            Is("one hour, two minutes", Quick("set a timer for 62 minutes"), "Пуснах таймер за един час и две минути.");
            Is("21 seconds", Quick("set a timer for 21 seconds"), "Пуснах таймер за двайсет и една секунди.");
            Is("two hours", Quick("set a timer for 2 hours"), "Пуснах таймер за два часа.");

            // Asked in Bulgarian.
            Is("„колко е часът“", Quick("Колко е часът?"), "Часът е 14:30.");
            Is("„кой ден сме“", Quick("кой ден сме днес"), "Днес е вторник, 22 декември 2026 година.");
            Is("„пусни таймер за 5 минути“", Quick("Пусни таймер за 5 минути"), "Пуснах таймер за 5 минути.");
            Is("„можеш ли да пуснеш таймер за половин час“", Quick("можеш ли да пуснеш таймер за половин час"), "Пуснах таймер за 30 минути.");
            Is("„колко е 12 по 7“", Quick("колко е 12 по 7"), "12 × 7 = 84");
            Is("„колко е 15% от 200“", Quick("колко е 15% от 200"), "15% от 200 е 30.");
            check("bg: „хвърли монета“", Quick("хвърли монета") is "Ези!" or "Тура!");
            check("bg: „хвърли два зара“", Quick("хвърли два зара").StartsWith("Паднаха се", StringComparison.Ordinal));
            check("bg: „избери пица или бургер“", Quick("избери пица или бургер") is "Избирам пица." or "Избирам бургер.");
            foreach (string chat in new[] { "колко е висок Еверест", "колко време отнема", "таймерът ми се счупи", "избери ми филм" }) Is($"„{chat}“ is chat", Quick(chat), "null");
            check("bg: „запомни, че …“", RememberTool.FromMessage("Запомни, че обичам джаз.") is ("обичам джаз", MemoryKind.AboutMe));
            check("bg: how to answer is a preference", RememberTool.FromMessage("запомни: винаги отговаряй кратко") is ("винаги отговаряй кратко", MemoryKind.Preferences));
            check("bg: a folder is a place", RememberTool.FromMessage("моля те, запомни че фактурите са в папка Финанси") is ("фактурите са в папка Финанси", MemoryKind.Places));
            check("bg: „забрави …“", ForgetTool.IsRequest("забрави, че обичам джаз") && ForgetTool.WhatToForget("забрави, че обичам джаз") == "обичам джаз");
            foreach (string chat in new[] { "той запомни всичко", "какво си запомнил за мен", "Иван забрави ключовете", "забрави за това", "забрави" })
                check($"bg: \"{chat}\" is no request to remember or forget", !RememberTool.IsRequest(chat) && !ForgetTool.IsRequest(chat));

            Is("note", Organize("запиши паролата е на рутера"), "Записах го. | Записано в notes.md: паролата е на рутера");
            Is("one task", Organize("добави мляко в списъка"), "Добавих в списъка: мляко");
            Is("one open task", Organize("моите задачи"), "Остава ти една задача:");
            Organize("добави хляб в списъка");
            Is("two open tasks", Organize("моите задачи"), "Остават ти две задачи:");
            Is("reminder", Organize("напомни ми утре в 9 да се обадя на мама"), "Добре, ще ти напомня утре в 09:00: да се обадя на мама.");
            Is("reminder on a weekday", Organize("напомни ми в петък в 10 да платя тока"), "Добре, ще ти напомня в петък в 10:00: да платя тока.");

            string hint = Routine("моите рутини");
            string example = Regex.Match(hint, "„(.+)“").Groups[1].Value;
            check("bg: the routine hint's example is a routine", Routine(example).StartsWith("Добре: всеки ден в 08:00", StringComparison.Ordinal), hint);
            check("bg: …and what it asks is about the calendar, not the to-do list",
                  organizer.TryAnswer("какво имам в календара днес", now) is null && CalendarAnswers.Parse("какво имам в календара днес", now) is not null);
            Is("routine days", new Routine(8, 0, [DayOfWeek.Wednesday, DayOfWeek.Monday], "x").DaysText, "всеки понеделник, всяка сряда");
            check("bg: routines.json keeps no day names", !File.ReadAllText(Path.Combine(root, "routines.json")).Contains("всеки ден", StringComparison.Ordinal)
                  && !File.ReadAllText(Path.Combine(root, "routines.json")).Contains("DaysText", StringComparison.Ordinal));

            var memory = new MemoryStore(Path.Combine(root, "memory"));
            string Recall() => new RecallTool(memory).ExecuteAsync(JsonSerializer.SerializeToElement(new { topic = "" }), CancellationToken.None).Result.Reply ?? "";
            check("bg: nothing remembered yet", Recall().StartsWith("Още нямам нищо", StringComparison.Ordinal), Recall());
            memory.Add(MemoryKind.AboutMe, "обичам джаз", "test");
            Is("what do you know about me", RecallTool.Say(memory.AllFacts()), "Имам записано: „обичам джаз“.");

            var tracker = new ActivityTracker(new ActivityLog(Path.Combine(root, "activity")), new Exclusions(Path.Combine(root, "exclusions.txt"))) { Enabled = false };
            string off = new RecentActivityTool(tracker).ExecuteAsync(default, CancellationToken.None).Result.Reply ?? "";
            check("bg: activity log off", off.StartsWith("Дневникът", StringComparison.Ordinal), off);
        }
        finally
        {
            ReplyLanguage.Bulgarian = false;
        }
    }

    sealed class BgReminders : IReminders
    {
        public bool Start(TimeSpan after, string label) => true;
        public bool At(DateTime due, string label) => true;
        public IReadOnlyList<(string Label, TimeSpan Left)> Running => [];
        public IReadOnlyList<(string Label, DateTime Due, bool Timer)> Upcoming => [];
        public int CancelAll() => 0;
        public IReadOnlyList<string> Cancel(string words) => [];
    }
}
