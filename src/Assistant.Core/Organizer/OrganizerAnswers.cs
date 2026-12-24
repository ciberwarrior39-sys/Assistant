using System.Globalization;
using System.Text.RegularExpressions;
using Assistant.Core.Diagnostics;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.Core.Organizer;

/// <summary>An answer about notes, to-dos or reminders. Notes are the green lines under it; ShowTodos adds the checklist card.</summary>
public sealed record OrganizerReply(string Text, IReadOnlyList<string> Notes, bool ShowTodos = false);

/// <summary>
/// Notes, the to-do list and reminders, in English and Bulgarian, answered by code before any model: instant, works in
/// Lite and game mode, and nothing can be made up. These requests are private like memory: the assistant keeps them out
/// of everything plain chat may send to the cloud.
/// </summary>
public sealed partial class OrganizerAnswers(NotesStore notes, TodoStore todos, IReminders reminders)
{
    const int MaxListed = 15;
    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>For the checklist card, which ticks boxes directly.</summary>
    public TodoStore Todos => todos;

    public OrganizerReply? TryAnswer(string message, DateTime now)
    {
        string text = Spaces().Replace(message.Trim().TrimEnd('.', '!').Trim(), " ");
        if (text.Length == 0 || text.Length > 500) return null;
        try
        {
            return NoteRequest(text, now) ?? TodoRequest(text) ?? ReminderRequest(text, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Notes, to-do or reminders file failed", ex);
            return new OrganizerReply(T($"I couldn't read or save that file: {ex.Message}", $"Не успях да прочета или запазя файла: {ex.Message}"), []);
        }
    }

    // ---- Notes ---------------------------------------------------------------------------------------------------

    OrganizerReply? NoteRequest(string text, DateTime now)
    {
        if (First(text, AddNote) is { } added)
        {
            string content = added.Groups["t"].Value.Trim();
            if (content.Length == 0) return null;
            notes.Add(content, now);
            return new OrganizerReply(T("Noted.", "Записах го."),
                                      [T($"Saved to notes.md: {NotesStore.OneLine(content)}", $"Записано в notes.md: {NotesStore.OneLine(content)}")]);
        }

        if (First(text, FindNotes) is { } search)
        {
            string query = search.Groups["q"].Value.Trim();
            IReadOnlyList<Note> found = notes.Find(query);
            return new OrganizerReply(found.Count == 0
                ? T($"No notes about \"{query}\".", $"Нямаш бележки за „{query}“.")
                : T($"Notes about \"{query}\":\n", $"Бележки за „{query}“:\n") + Bullets(found), []);
        }

        if (First(text, ShowNotes) is not null)
        {
            IReadOnlyList<Note> all = notes.All();
            return new OrganizerReply(all.Count == 0
                ? T("You have no notes yet. Say \"note: …\" to add one.", "Още нямаш бележки. Кажи „бележка: …“, за да добавиш.")
                : T("Your notes, newest first:\n", "Бележките ти, най-новите са най-отгоре:\n") + Bullets(all), []);
        }

        if (First(text, DeleteNote) is { } delete)
        {
            string query = delete.Groups["q"].Value.Trim();
            IReadOnlyList<Note> matched = notes.Remove(query);
            return matched.Count switch
            {
                0 => new OrganizerReply(T($"I didn't find a note about \"{query}\".", $"Не намерих бележка за „{query}“."), []),
                1 => new OrganizerReply(T("Deleted that note.", "Изтрих бележката."),
                                        [T($"Removed from notes.md: {matched[0].Text}", $"Изтрито от notes.md: {matched[0].Text}")]),
                _ => new OrganizerReply(T("Several notes match. Say a few more of its words:\n",
                                          "Няколко бележки съвпадат. Кажи още някоя дума от нея:\n") + Bullets(matched), []),
            };
        }
        return null;
    }

    static string Bullets(IReadOnlyList<Note> list)
    {
        string lines = string.Join("\n", list.Take(MaxListed).Select(note =>
            note.Written == DateTime.MinValue ? $"• {note.Text}" : $"• {When(note.Written)} · {note.Text}"));
        return list.Count > MaxListed
            ? lines + T($"\n…and {list.Count - MaxListed} more in notes.md.", $"\n…и още {list.Count - MaxListed} в notes.md.")
            : lines;
    }

    static string When(DateTime written) => T(written.ToString("d MMM HH:mm", CultureInfo.InvariantCulture),
                                              $"{DayMonth(written)}, {written.ToString("HH:mm", CultureInfo.InvariantCulture)}");

    // ---- To-do ---------------------------------------------------------------------------------------------------

    OrganizerReply? TodoRequest(string text)
    {
        // Showing first, so "todo list" or "my list" is never added as a task.
        if (First(text, ShowTodo) is not null)
        {
            IReadOnlyList<TodoItem> items = todos.Items();
            int open = items.Count(item => !item.Done);
            string summary = items.Count == 0
                ? T("Your to-do list is empty. Say \"add … to my list\" to put something on it.",
                    "Списъкът ти със задачи е празен. Кажи „добави … в списъка“, за да сложиш нещо.")
                : open == 0 ? T("Everything on your to-do list is done.", "Всичко в списъка ти е свършено.")
                : open == 1 ? T("1 open task:", "Остава ти една задача:")
                : T($"{open} open tasks:", $"Остават ти {Tasks(open)}:");
            return new OrganizerReply(summary, [], ShowTodos: items.Count > 0);
        }

        if (First(text, AddTodo) is { } added)
        {
            string task = added.Groups["t"].Value.Trim();
            if (task.Length == 0) return null;
            TodoItem item = todos.Add(task);
            return new OrganizerReply(T($"Added to your to-do list: {item.Text}", $"Добавих в списъка: {item.Text}"), [], ShowTodos: true);
        }

        if (First(text, ClearDone) is not null)
        {
            int removed = todos.ClearDone();
            return new OrganizerReply(removed == 0
                ? T("There are no finished tasks to clear.", "Няма свършени задачи за изчистване.")
                : Cleared(removed), [], ShowTodos: true);
        }

        // "Clear my to-do list": the finished tasks go; open ones stay, because a list wiped by a loosely worded
        // message can't be brought back. They are shown, to be ticked off or removed by name.
        if (First(text, ClearList) is not null)
        {
            int removed = todos.ClearDone();
            int open = todos.Items().Count(item => !item.Done);
            string cleared = removed == 0 ? T("There were no finished tasks to clear.", "Нямаше свършени задачи за изчистване.") : Cleared(removed);
            if (open == 0)
                return new OrganizerReply(removed == 0 ? T("Your to-do list is already empty.", "Списъкът ти вече е празен.")
                                                       : cleared + T(" The list is empty now.", " Списъкът вече е празен."), []);
            return new OrganizerReply(T(
                $"{cleared} {(open == 1 ? "1 task isn't done yet and stays" : $"{open} tasks aren't done yet and stay")}, " +
                "so nothing unfinished is lost. Tick them off below, or say \"remove\" and the task's name to delete one.",
                cleared + (open == 1
                    ? " Една задача още не е свършена и остава, за да не се изгуби. Отметни я долу или кажи „махни … от списъка“."
                    : $" {Tasks(open)} още не са свършени и остават, за да не се изгубят. Отметни ги долу или кажи „махни … от списъка“.")),
                [], ShowTodos: true);
        }

        if (First(text, RemoveTodo) is { } remove)
        {
            string query = remove.Groups["q"].Value.Trim();
            IReadOnlyList<TodoItem> matched = todos.Remove(query);
            return matched.Count switch
            {
                0 => new OrganizerReply(T($"\"{query}\" isn't on your to-do list.", $"„{query}“ не е в списъка ти."), []),
                1 => new OrganizerReply(T($"Removed from your to-do list: {matched[0].Text}", $"Махнах от списъка: {matched[0].Text}"), [], ShowTodos: true),
                _ => new OrganizerReply(T("Several tasks match. Say a few more of its words.", "Няколко задачи съвпадат. Кажи още някоя дума от нея."), [], ShowTodos: true),
            };
        }

        // "done: buy milk" always answers; "I finished my homework" only when a task matches (otherwise it's just chat).
        Match? done = First(text, MarkDone);
        bool certain = done is not null;
        done ??= First(text, MaybeDone);
        if (done is not null)
        {
            string query = done.Groups["q"].Value.Trim();
            IReadOnlyList<TodoItem> matched = todos.SetDone(query, true);
            if (matched.Count == 0 && !certain) return null;
            return matched.Count switch
            {
                0 => new OrganizerReply(T($"I couldn't find \"{query}\" among your open tasks.", $"Не намерих „{query}“ сред незавършените задачи."), [], ShowTodos: true),
                1 => new OrganizerReply(T($"Done: {matched[0].Text} ✓", $"Готово: {matched[0].Text} ✓"), [], ShowTodos: true),
                _ => new OrganizerReply(T("Several tasks match. Say a few more of its words, or tick it below.",
                                          "Няколко задачи съвпадат. Кажи още някоя дума или я отметни долу."), [], ShowTodos: true),
            };
        }

        return null;
    }

    static string Tasks(int count) => QuickAnswers.Counted(count, 'f', "задача", "задачи");

    static string Cleared(int count) => T(count == 1 ? "Cleared 1 finished task." : $"Cleared {count} finished tasks.",
                                          count == 1 ? "Изчистих една свършена задача." : $"Изчистих {QuickAnswers.Counted(count, 'f', "свършена задача", "свършени задачи")}.");

    // ---- Reminders -----------------------------------------------------------------------------------------------

    OrganizerReply? ReminderRequest(string text, DateTime now)
    {
        if (First(text, ListReminders) is not null)
        {
            var waiting = reminders.Upcoming;
            if (waiting.Count == 0)
                return new OrganizerReply(T("You have no reminders or timers waiting.", "Нямаш чакащи напомняния или таймери."), []);
            return new OrganizerReply(T("Waiting:\n", "Предстоят:\n") + string.Join("\n", waiting.Select(entry =>
                $"• {Describe(entry.Due, now)} · {(entry.Label.Length > 0 ? entry.Label : entry.Timer ? T("timer", "таймер") : T("reminder", "напомняне"))}")), []);
        }

        if (First(text, CancelAllReminders) is not null)
        {
            int cancelled = reminders.CancelAll();
            return new OrganizerReply(cancelled == 0
                ? T("Nothing was waiting.", "Нямаше какво да отменя.")
                : T($"Cancelled {cancelled}.", $"Отмених {QuickAnswers.Counted(cancelled, 'n', "напомняне", "напомняния")}."), []);
        }

        if (First(text, CancelReminder) is { } cancel)
        {
            string query = cancel.Groups["q"].Value.Trim();
            IReadOnlyList<string> matched = reminders.Cancel(query);
            return matched.Count switch
            {
                0 => new OrganizerReply(T($"I didn't find a reminder about \"{query}\".", $"Не намерих напомняне за „{query}“."), []),
                1 => new OrganizerReply(T($"Cancelled the reminder: {matched[0]}", $"Отмених напомнянето: {matched[0]}"), []),
                _ => new OrganizerReply(T("Several reminders match. Say a few more of its words.", "Няколко напомняния съвпадат. Кажи още някоя дума от него."), []),
            };
        }

        // "remind me tomorrow at 9 to call the bank" / "напомни ми утре в 9 да се обадя в банката"
        if (First(text, RemindWhenWhat) is { } whenFirst)
            return SetReminder(whenFirst.Groups["when"].Value, whenFirst.Groups["what"].Value, now);

        // "remind me to call the bank tomorrow at 9": try each time word as the start of "when".
        if (First(text, RemindWhatWhen) is { } whatFirst)
        {
            string rest = whatFirst.Groups["rest"].Value;
            foreach (Match start in TimeWord().Matches(rest))
            {
                if (start.Index == 0) continue;
                if (WhenParser.Parse(rest[start.Index..], now) is { } due)
                    return SetReminder(due, WhenParser.After(rest[start.Index..]), rest[..start.Index].Trim(), now);
            }
            return new OrganizerReply(NotUnderstood, []);
        }

        // "remind me at 9" with nothing to remind about
        if (First(text, RemindWhenOnly) is { } whenOnly)
            return SetReminder(whenOnly.Groups["when"].Value, "", now);
        return null;
    }

    static string NotUnderstood => T(
        "I didn't understand when. Try \"at 18:00\", \"tomorrow at 9\", \"on Friday at 10\" or \"in 2 hours\".",
        "Не разбрах кога. Пробвай „в 18:00“, „утре в 9“, „в петък в 10“ или „след 2 часа“.");

    OrganizerReply SetReminder(string when, string what, DateTime now) =>
        WhenParser.Parse(when, now) is { } due ? SetReminder(due, WhenParser.After(when), what, now) : new OrganizerReply(NotUnderstood, []);

    // after: set for "in 2 hours" and the like. That is counted in real time from now, not on the wall clock, so it is
    // still 2 hours when the clocks change on the way; the reply then names the time the clock will really show.
    OrganizerReply SetReminder(DateTime due, TimeSpan? after, string what, DateTime now)
    {
        what = NotesStore.OneLine(what);
        if (due <= now)
            return new OrganizerReply(T("That time has already passed. Say another one, for example \"tomorrow at 9\".",
                                        "Този час вече мина. Кажи друг, например „утре в 9“."), []);
        bool added = after is { } length ? reminders.After(length, what) : reminders.At(due, what);
        if (!added)
            return new OrganizerReply(T("That's a lot of reminders already. Cancel some first.", "Вече има твърде много напомняния. Първо отмени някое."), []);
        if (after is { } inRealTime) due = WallClock.After(now, inRealTime, TimeZoneInfo.Local);
        string when = Describe(due, now);
        // "…: call the bank" reads right in English and in Bulgarian ("…: да се обадя в банката").
        string ok = T($"OK, I'll remind you {when}", $"Добре, ще ти напомня {when}");
        return new OrganizerReply(what.Length > 0 ? $"{ok}: {what}." : $"{ok}.", []);
    }

    /// <summary>"today at 18:00", "tomorrow at 09:00", "on Friday at 10:00", "on Mon 3 Nov at 09:00".</summary>
    public static string Describe(DateTime due, DateTime now)
    {
        string time = due.ToString("HH:mm", CultureInfo.InvariantCulture);
        int days = (due.Date - now.Date).Days;
        return days switch
        {
            0 => T($"today at {time}", $"днес в {time}"),
            1 => T($"tomorrow at {time}", $"утре в {time}"),
            > 1 and < 7 => T($"on {due.ToString("dddd", CultureInfo.InvariantCulture)} at {time}", $"{OnDay(due)} в {time}"),
            _ => T($"on {due.ToString("ddd d MMM", CultureInfo.InvariantCulture)} at {time}", $"{OnDay(due)}, {DayMonth(due)}, в {time}"),
        };
    }

    static Match? First(string text, Regex[] patterns)
    {
        foreach (Regex pattern in patterns)
        {
            Match match = pattern.Match(text);
            if (match.Success) return match;
        }
        return null;
    }

    // ---- Phrases -------------------------------------------------------------------------------------------------

    // "to-do", "todo list", "tasks", or just "list" ("add milk to my list").
    const string TodoWord = @"(?:(?:to-?\s?dos?|todos?|tasks?)(?:\s+list)?|list)";
    const string BgList = @"(?:задачите|списъка(?:\s+(?:със|с)\s+задачи)?|нещата\s+за\s+правене)";
    const string Polite = @"(?:(?:please|can\s+you|could\s+you)\s+)?";

    static readonly Regex[] AddNote =
    [
        new(@"^(?:(?:please|can\s+you|could\s+you)\s+)?(?:make|take|write|jot)\s+(?:a\s+)?note(?:\s+that|\s+of)?\s*[:,-]?\s+(?<t>.+)$", Options),
        new(@"^(?:(?:please|can\s+you|could\s+you)\s+)?(?:note|write\s+down|jot\s+down)(?:\s+that)?\s*[:,-]?\s+(?<t>.+)$", Options),
        new(@"^(?:бележка|запиши(?:\s+си)?|отбележи(?:\s+си)?|направи\s+бележка)(?:,?\s+че)?\s*[:,-]?\s+(?<t>.+)$", Options),
    ];

    static readonly Regex[] FindNotes =
    [
        new(@"^(?:(?:show|find|search|any)\s+)?(?:me\s+)?(?:my\s+|the\s+)?notes?\s+(?:about|on|with|for|mentioning)\s+(?<q>.+?)\??$", Options),
        new(@"^search\s+(?:my\s+)?notes\s+for\s+(?<q>.+?)\??$", Options),
        new(@"^(?:(?:покажи(?:\s+ми)?|намери)\s+)?бележки(?:те)?(?:\s+ми)?\s+за\s+(?<q>.+?)\??$", Options),
    ];

    static readonly Regex[] ShowNotes =
    [
        new(@"^(?:(?:show|list|read|open|see)\s+)?(?:me\s+)?(?:all\s+)?(?:my\s+|the\s+)?notes\??$", Options),
        new(@"^what\s+(?:are|were)\s+my\s+notes\??$", Options),
        new(@"^(?:покажи(?:\s+ми)?\s+)?(?:всички\s+)?бележките(?:\s+ми)?\??$", Options),
        new(@"^(?:какви\s+)?бележки\s+имам\??$", Options),
    ];

    static readonly Regex[] DeleteNote =
    [
        new(@"^(?:delete|remove|erase)\s+(?:the\s+|my\s+)?note\s+(?:about|on|with|that\s+says|saying)\s+(?<q>.+)$", Options),
        new(@"^(?:изтрий|премахни|махни)\s+бележка(?:та)?\s+(?:за\s+)?(?<q>.+)$", Options),
    ];

    static readonly Regex[] AddTodo =
    [
        new($@"^{Polite}(?:add|put|write|stick)\s+(?<t>.+?)\s+(?:to|on|in|onto|into)\s+(?:my\s+|the\s+)?{TodoWord}$", Options),
        new($@"^{Polite}(?:add|new|create)\s+(?:a\s+)?(?:task|to-?\s?do|todo)\s*:?\s+(?<t>.+)$", Options),
        new(@"^(?:to-?\s?do|todo|task)\s*:?\s+(?<t>.+)$", Options),
        new($@"^(?:добави|сложи|запиши|пиши)\s+(?<t>.+?)\s+(?:в|към)\s+{BgList}(?:\s+ми)?$", Options),
        new(@"^(?:(?:добави|нова)\s+задача\s*:?|задача\s*:)\s*(?<t>.+)$", Options),
    ];

    static readonly Regex[] ClearList =
    [
        new(@"^(?:clear|empty|wipe|reset|delete|erase)\s+(?:out\s+)?(?:all\s+)?(?:of\s+)?(?:my\s+|the\s+)?(?:to-?\s?do(?:\s+list)?|to-?\s?dos|list|tasks|task\s+list)$", Options),
        new(@"^(?:изчисти|изтрий|изпразни)\s+(?:целия\s+)?(?:списъка|задачите)(?:\s+ми)?(?:\s+със\s+задачи)?$", Options),
    ];

    static readonly Regex[] ClearDone =
    [
        new(@"^(?:clear|remove|delete)\s+(?:all\s+)?(?:the\s+)?(?:done|finished|completed|ticked|checked)(?:\s+(?:tasks|items|to-?\s?dos|todos))?$", Options),
        new(@"^(?:изчисти|изтрий|махни)\s+(?:всички\s+)?(?:готовите|свършените|отметнатите)(?:\s+задачи)?$", Options),
    ];

    static readonly Regex[] RemoveTodo =
    [
        new($@"^(?:remove|delete|take)\s+(?<q>.+?)\s+(?:from|off)\s+(?:my\s+|the\s+)?{TodoWord}$", Options),
        new($@"^(?:махни|изтрий|премахни)\s+(?<q>.+?)\s+от\s+{BgList}(?:\s+ми)?$", Options),
    ];

    static readonly Regex[] MarkDone =
    [
        new(@"^(?:done|finished|completed?)\s*[:,-]\s*(?<q>.+)$", Options),
        new(@"^(?:mark|tick|check)(?:\s+off)?\s+(?<q>.+?)\s+(?:as\s+)?(?:done|complete|completed|finished)$", Options),
        new($@"^(?:tick|check|cross)\s+off\s+(?<q>.+?)(?:\s+(?:from|on)\s+(?:my\s+|the\s+)?{TodoWord})?$", Options),
        new($@"^(?:tick|cross)\s+(?<q>.+?)\s+off(?:\s+(?:my\s+|the\s+)?{TodoWord})?$", Options),
        new(@"^(?:готово|отметни|зачеркни)\s*[:,-]?\s+(?<q>.+)$", Options),
    ];

    static readonly Regex[] MaybeDone =
    [
        new(@"^(?:i\s+(?:did|finished|completed)|i(?:'ve|\s+have)\s+(?:done|finished|completed)|finished|completed)\s+(?<q>.+)$", Options),
        new(@"^i(?:'m|\s+am)\s+(?:done|finished)\s+with\s+(?<q>.+)$", Options),
        new(@"^(?<q>.+?)\s+is\s+(?:done|finished|completed)$", Options),
        new(@"^(?:свърших|направих|приключих|завърших)(?:\s+с)?\s+(?<q>.+)$", Options),
        new(@"^(?<q>.+?)\s+(?:е|са)\s+(?:готово|готова|готов|готови|свършено|свършена|направено|направена)$", Options),
    ];

    static readonly Regex[] ShowTodo =
    [
        new($@"^(?:(?:show|list|open|see|read|check)\s+)?(?:me\s+)?(?:all\s+)?(?:my\s+|the\s+)?{TodoWord}\??$", Options),
        new($@"^what(?:'s|\s+is|\s+are|s)?\s+(?:on|in)\s+(?:my|the)\s+{TodoWord}\??$", Options),
        new($@"^what\s+are\s+my\s+{TodoWord}\??$", Options),
        new(@"^what\s+(?:else\s+)?do\s+i\s+(?:still\s+)?(?:have|need|got)\s+to\s+do(?:\s+today)?\??$", Options),
        new(@"^what(?:'s|\s+is|s)\s+(?:left|next|still\s+open)(?:\s+to\s+do)?(?:\s+on\s+my\s+list)?\??$", Options),
        new(@"^(?:do\s+i\s+have|is\s+there|have\s+i\s+got)\s+(?:anything|something)\s+(?:left\s+)?to\s+do\??$", Options),
        new(@"^anything\s+(?:left\s+)?to\s+do\??$", Options),
        new($@"^(?:покажи(?:\s+ми)?\s+)?{BgList}(?:\s+ми)?\??$", Options),
        new(@"^(?:моите\s+задачи|списъкът\s+ми|задачите\s+ми)\??$", Options),
        new(@"^какви\s+(?:са\s+)?(?:ми\s+)?задачите(?:\s+ми)?\??$", Options),
        new(@"^какво\s+(?:още\s+)?(?:имам|трябва|ми\s+остава)(?:\s+(?:да\s+(?:правя|свърша|направя)|за\s+правене))?(?:\s+днес)?\??$", Options),
        new(@"^какво\s+има\s+в\s+(?:списъка|задачите)(?:\s+ми)?\??$", Options),
    ];

    static readonly Regex[] ListReminders =
    [
        new(@"^(?:(?:show|list)\s+(?:me\s+)?)?(?:all\s+)?(?:my\s+|the\s+)?reminders\??$", Options),
        new(@"^what\s+(?:are\s+my\s+reminders|reminders\s+do\s+i\s+have)\??$", Options),
        new(@"^(?:покажи(?:\s+ми)?\s+)?напомнянията(?:\s+ми)?\??$", Options),
        new(@"^какви\s+напомняния\s+имам\??$", Options),
    ];

    static readonly Regex[] CancelAllReminders =
    [
        new(@"^(?:отмени|изтрий|махни)\s+(?:всички\s+)?напомнянията(?:\s+ми)?$", Options),
    ];

    static readonly Regex[] CancelReminder =
    [
        new(@"^(?:cancel|delete|remove|stop)\s+(?:the\s+|my\s+)?reminder\s+(?:about|to|for)\s+(?<q>.+)$", Options),
        new(@"^(?:отмени|изтрий|махни)\s+напомнянето\s+(?:за|да)\s+(?<q>.+)$", Options),
    ];

    static readonly Regex[] RemindWhenWhat =
    [
        new(@"^(?:please\s+)?remind\s+me\s+(?!to\s)(?<when>.+?)\s+to\s+(?<what>.+)$", Options),
        // "да" stays in the label: "…: да се обадя на мама" (see SetReminder).
        new(@"^напомни\s+ми\s+(?!да\s)(?<when>.+?)\s+(?<what>да\s+.+)$", Options),
    ];

    static readonly Regex[] RemindWhatWhen =
    [
        new(@"^(?:please\s+)?remind\s+me\s+to\s+(?<rest>.+)$", Options),
        new(@"^напомни\s+ми\s+(?<rest>да\s+.+)$", Options),
    ];

    static readonly Regex[] RemindWhenOnly =
    [
        new(@"^(?:please\s+)?remind\s+me\s+(?<when>(?:at|on|in|tomorrow|today|tonight)\b.+|tomorrow|tonight)$", Options),
        new(@"^напомни\s+ми\s+(?<when>(?:в|във|утре|днес|довечера|след|на)\s.+|утре|довечера)$", Options),
    ];

    // Where "when" may start inside "call the bank tomorrow at 9".
    [GeneratedRegex(@"(?<=\s)(?:at|on|in|tomorrow|today|tonight|this|next|monday|tuesday|wednesday|thursday|friday|saturday|sunday|в|във|утре|днес|довечера|вдругиден|след|на|понеделник|вторник|сряда|четвъртък|петък|събота|неделя)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimeWord();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
