using System.Globalization;
using System.Windows.Threading;
using Assistant.Core;
using Assistant.Core.Diagnostics;
using Assistant.Core.Organizer;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.App;

/// <summary>
/// Timers ("set a timer for 5 minutes") and reminders ("remind me tomorrow at 9 to call the bank"), kept in
/// reminders.json so they survive quitting and restarting. A clock checks once a second; when one is due, Due is raised
/// on the UI thread with the text to show and say. Whatever fell due while the app was closed is collected as missed.
/// Due times are kept and compared in UTC, so the clocks going back or forward never makes one go off an hour late;
/// the user only ever sees them on the wall clock.
/// </summary>
public sealed class Reminders : IReminders
{
    const int MaxWaiting = 50;

    readonly ReminderStore store;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly List<ReminderEntry> missed;

    public event Action<string>? Due;

    public Reminders(ReminderStore store)
    {
        this.store = store;
        missed = store.TakeDue(DateTime.UtcNow).ToList();
        clock.Tick += (_, _) =>
        {
            // Already taken out of reminders.json: one failing handler mustn't swallow the rest.
            foreach (ReminderEntry entry in store.TakeDue(DateTime.UtcNow))
            {
                try { Due?.Invoke(Message(entry)); }
                catch (Exception ex)
                {
                    DiagnosticLog.Error("Showing a due reminder failed", ex);
                }
            }
        };
        clock.Start();
    }

    /// <summary>
    /// What fell due while the app wasn't running, as one sentence ("While I was off, you missed: …"), or null.
    /// Given once; afterwards it's empty.
    /// </summary>
    public string? TakeMissed()
    {
        if (missed.Count == 0) return null;
        // Said at start, outside any turn: the language comes from what the user wrote, else from Windows.
        bool before = ReplyLanguage.Bulgarian;
        ReplyLanguage.Bulgarian = missed.Any(entry => entry.Text.Length > 0)
            ? missed.Any(entry => IsBulgarian(entry.Text))
            : TroubleLabel.Bulgarian;
        try
        {
            string list = string.Join("; ", missed.Select(entry =>
            {
                DateTime due = store.ToLocal(entry.Due);
                string time = due.ToString("HH:mm", CultureInfo.InvariantCulture);
                string when = due.Date == DateTime.Today
                    ? T($"due {time}", $"за {time}")
                    : T($"due {due.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture)}", $"за {DayMonth(due)}, {time}");
                return $"{(entry.Text.Length > 0 ? entry.Text : entry.Timer ? T("a timer", "таймер") : T("a reminder", "напомняне"))} ({when})";
            }));
            missed.Clear();
            return T($"While I was off, you missed: {list}.", $"Докато ме нямаше, пропусна: {list}.");
        }
        finally
        {
            ReplyLanguage.Bulgarian = before;
        }
    }

    public bool Start(TimeSpan after, string label) => Add(new ReminderEntry(DateTime.UtcNow + after, label, Timer: true));

    // A wall clock time ("tomorrow at 9"): turned into UTC here.
    public bool At(DateTime due, string label) => Add(new ReminderEntry(store.ToUtc(due), label, Timer: false));

    public bool After(TimeSpan after, string label) => Add(new ReminderEntry(DateTime.UtcNow + after, label, Timer: false));

    bool Add(ReminderEntry entry)
    {
        if (store.All.Count >= MaxWaiting) return false;
        store.Add(entry);
        return true;
    }

    public IReadOnlyList<(string Label, TimeSpan Left)> Running =>
        store.All.Select(entry => (entry.Text, Max(TimeSpan.Zero, entry.Due - DateTime.UtcNow))).ToList();

    public IReadOnlyList<(string Label, DateTime Due, bool Timer)> Upcoming =>
        store.All.Select(entry => (entry.Text, store.ToLocal(entry.Due), entry.Timer)).ToList();

    public int CancelAll() => store.Clear();

    public IReadOnlyList<string> Cancel(string words) => store.Remove(words).Select(entry => entry.Text).ToList();

    static string Message(ReminderEntry entry)
    {
        bool bulgarian = entry.Text.Length > 0 ? IsBulgarian(entry.Text) : TroubleLabel.Bulgarian;
        if (entry.Timer)
            return entry.Text.Length > 0
                ? bulgarian ? $"Времето изтече: {entry.Text}." : $"Time's up: {entry.Text}."
                : bulgarian ? "Времето изтече!" : "Time's up!";
        return entry.Text.Length > 0
            ? bulgarian ? $"Напомняне: {entry.Text}." : $"Reminder: {entry.Text}."
            : bulgarian ? "Напомняне!" : "Reminder!";
    }

    static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
