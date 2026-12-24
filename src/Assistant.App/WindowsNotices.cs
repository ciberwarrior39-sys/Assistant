using System.Runtime.InteropServices;
using System.Windows;
using Assistant.Core.Diagnostics;
using Assistant.Core.Notifications;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.App;

/// <summary>
/// The notifications Windows keeps (Discord, Viber and the rest), read through Windows' own notification listener after
/// the user allows it once: when asked, and every few seconds for new ones (<see cref="CheckForNewAsync"/>). Nothing
/// is changed or dismissed.
/// </summary>
sealed class WindowsNotices : INoticeSource
{
    HashSet<uint>? seen; // null until the first look: what's already there at start isn't new

    public async Task<(IReadOnlyList<Notice> Notices, string? Problem)> ReadAsync(CancellationToken ct)
    {
        try
        {
            UserNotificationListener listener = UserNotificationListener.Current;
            UserNotificationListenerAccessStatus access = listener.GetAccessStatus();
            if (access == UserNotificationListenerAccessStatus.Unspecified)
            {
                // Windows asks the user once, and only from the UI thread.
                access = await Application.Current.Dispatcher.InvokeAsync(async () => await listener.RequestAccessAsync()).Task.Unwrap();
            }
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                return ([], access == UserNotificationListenerAccessStatus.Denied
                    ? T("Windows doesn't allow it. Turn on Settings > Privacy & security > Notifications > \"Let apps access your notifications\", then ask again.",
                        "Windows не позволява. Включи Настройки > Поверителност и защита > Известия > „Разрешаване на приложенията да имат достъп до известията ви“ и ме попитай пак.")
                    : T("Windows asked whether I may, and got no answer. Ask again to see the question.",
                        "Windows попита дали може да ги чета, но не получи отговор. Попитай ме пак, за да видиш въпроса."));
            }
            return ((await ReadAllAsync(listener, explain: true)).Select(pair => pair.Notice).ToList(), null);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or TypeLoadException)
        {
            DiagnosticLog.Error("Couldn't read notifications", ex);
            return ([], T($"Windows refused ({ex.Message.Trim()}).", $"Windows отказа ({ex.Message.Trim()})."));
        }
    }

    /// <summary>
    /// The notifications that came since the last look, newest first; empty on the first look, and until the user has
    /// allowed reading them (this never asks).
    /// </summary>
    public async Task<IReadOnlyList<Notice>> CheckForNewAsync()
    {
        try
        {
            UserNotificationListener listener = UserNotificationListener.Current;
            if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return [];
            List<(uint Id, Notice Notice)> now = await ReadAllAsync(listener);
            HashSet<uint>? before = seen;
            List<Notice> fresh = before is null ? [] : now.Where(pair => !before.Contains(pair.Id)).Select(pair => pair.Notice)
                                                         .Where(notice => notice.App != "Assistant") // its own tray messages
                                                         .OrderByDescending(notice => notice.When).ToList();
            seen = now.Select(pair => pair.Id).ToHashSet(); // only what Windows still has, so it never grows
            return fresh;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or TypeLoadException)
        {
            DiagnosticLog.Error("Couldn't check for new notifications", ex);
            return [];
        }
    }

    // explain: log how many Windows gave and why any were left out (counts and app names only, never the text).
    static async Task<List<(uint Id, Notice Notice)>> ReadAllAsync(UserNotificationListener listener, bool explain = false)
    {
        IReadOnlyList<UserNotification> all = await listener.GetNotificationsAsync(NotificationKinds.Toast);
        var notices = new List<(uint, Notice)>();
        var left = new List<string>();
        foreach (UserNotification notification in all)
        {
            try
            {
                // The modern layout, or whatever older one the app used.
                NotificationBinding? binding = notification.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)
                                               ?? notification.Notification.Visual.Bindings.FirstOrDefault();
                if (binding is null)
                {
                    left.Add("no layout");
                    continue;
                }
                List<string> texts = binding.GetTextElements().Select(element => element.Text.Trim()).Where(text => text.Length > 0).ToList();
                if (texts.Count == 0)
                {
                    left.Add("no text");
                    continue;
                }
                notices.Add((notification.Id, new Notice(notification.AppInfo.DisplayInfo.DisplayName, texts[0], string.Join(" ", texts.Skip(1)),
                                                         notification.CreationTime.LocalDateTime)));
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException)
            {
                left.Add(ex.GetType().Name);
                DiagnosticLog.Error("Skipped a notification that couldn't be read", ex); // never what it said
            }
        }
        if (explain)
        {
            string apps = string.Join(", ", all.Select(AppName).Distinct());
            DiagnosticLog.Info($"Windows gave {all.Count} notifications ({apps}); {notices.Count} read" + (left.Count > 0 ? $", left out: {string.Join(", ", left)}" : ""));
        }
        return notices;
    }

    static string AppName(UserNotification notification)
    {
        try
        {
            return notification.AppInfo.DisplayInfo.DisplayName;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException)
        {
            return "?";
        }
    }
}
