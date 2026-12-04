using System.Text.RegularExpressions;

namespace Assistant.Core.Notifications;

/// <summary>One notification another app showed: which app, its title (usually who wrote), its text, and when.</summary>
public sealed record Notice(string App, string Title, string Text, DateTime When);

/// <summary>Where notifications come from: the ones Windows is keeping, read on this computer.</summary>
public interface INoticeSource
{
    /// <summary>The notifications Windows has now, newest first; or, when they can't be read, why (Problem).</summary>
    Task<(IReadOnlyList<Notice> Notices, string? Problem)> ReadAsync(CancellationToken ct);
}

/// <summary>
/// "Any notifications?", "any new Discord messages?", "what did I get on Viber?", "имам ли известия?": answered by
/// code from Windows' notifications, on this computer. What they say never goes to the cloud.
/// </summary>
public static partial class NotificationAnswers
{
    const int MaxShown = 8;
    const int MaxText = 120;

    // Chat apps by the names people say, English and Bulgarian, and what each is called in its notifications.
    static readonly (string Said, string App)[] Apps =
    [
        ("discord", "Discord"), ("дискорд", "Discord"),
        ("viber", "Viber"), ("вайбър", "Viber"),
        ("whatsapp", "WhatsApp"), ("уатсап", "WhatsApp"), ("уотсап", "WhatsApp"),
        ("messenger", "Messenger"), ("месинджър", "Messenger"), ("месенджър", "Messenger"),
        ("telegram", "Telegram"), ("телеграм", "Telegram"),
        ("teams", "Teams"), ("slack", "Slack"), ("signal", "Signal"), ("skype", "Skype"), ("instagram", "Instagram"),
    ];

    /// <summary>
    /// The app asked about ("Discord"), "" for all notifications, or null when it isn't about notifications.
    /// "Open Discord" and "send a message on Viber" aren't: only asking what came is.
    /// </summary>
    public static string? Parse(string message)
    {
        string text = message.Trim().TrimEnd('?', '.', '!').Trim().ToLowerInvariant();
        if (text.Length == 0 || Sending().IsMatch(text)) return null;
        string? app = Apps.FirstOrDefault(pair => Regex.IsMatch(text, $@"(?<!\p{{L}}){pair.Said}(?!\p{{L}})")).App;
        if (NoticeWord().IsMatch(text)) return app ?? "";
        return app is not null && MessageWord().IsMatch(text) ? app : null;
    }

    /// <summary>The reply: the newest notifications (from one app, or all), each on a line, or why there are none.</summary>
    public static string Answer(IReadOnlyList<Notice> notices, string app, string? problem, DateTime now)
    {
        if (problem is not null) return $"I can't read your notifications: {problem}";
        List<Notice> shown = notices.Where(notice => app.Length == 0 || notice.App.Contains(app, StringComparison.OrdinalIgnoreCase))
                                    .OrderByDescending(notice => notice.When).ToList();
        if (shown.Count == 0) return app.Length == 0 ? "No notifications right now." : $"No notifications from {app} right now.";

        var lines = new List<string>
        {
            shown.Count == 1 ? "1 notification:" : shown.Count > MaxShown ? $"{shown.Count} notifications, the newest {MaxShown}:" : $"{shown.Count} notifications:",
        };
        lines.AddRange(shown.Take(MaxShown).Select(notice => "• " + Line(notice, now)));
        return string.Join("\n", lines);
    }

    /// <summary>One notification on a line: "Discord, 17:42 – Ivan: hey, you on?". Also the character's bubble.</summary>
    public static string Line(Notice notice, DateTime now)
    {
        string when = notice.When.Date == now.Date ? notice.When.ToString("HH:mm") : notice.When.ToString("d MMM HH:mm");
        string text = string.Join(": ", new[] { notice.Title, notice.Text }.Where(part => part.Length > 0));
        if (text.Length > MaxText) text = text[..(MaxText - 1)].TrimEnd() + "…";
        return $"{notice.App}, {when} – {text}";
    }

    [GeneratedRegex(@"(?<!\p{L})(?:notifications?|notifs?|известия|известие|нотификации|нотификация)(?!\p{L})")]
    private static partial Regex NoticeWord();

    // Asking what came: "messages", "did anyone write", "what did I get", "писа ли ми някой", "нови съобщения".
    [GeneratedRegex(@"(?<!\p{L})(?:messages?|msgs?|texts?|chats?|dms?|pings?|wrote|written|writes|said|say|says|got|get|received|new|unread|съобщени\p{L}*|писа\p{L}*|нови|нещо|някой)(?!\p{L})")]
    private static partial Regex MessageWord();

    // Writing, opening or changing settings, not asking what came: "send a message on Viber", "open Discord", "how do I
    // mute Discord notifications?", "turn off notifications".
    [GeneratedRegex(@"^(?:please\s+)?(?:send|write|reply|text|message|dm|call|open|start|launch|close|how|why|turn|mute|unmute|disable|enable|stop|block|изпрати|пиши|напиши|отговори|звънни|отвори|пусни|затвори|как|защо|спри|изключи|включи)(?!\p{L})")]
    private static partial Regex Sending();
}
