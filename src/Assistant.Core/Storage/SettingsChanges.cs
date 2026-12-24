using System.Collections;
using System.Reflection;
using System.Text.Json;
using Assistant.Core.Actions;

namespace Assistant.Core.Storage;

/// <summary>
/// The Settings window edits a copy of the config, so nothing it shows is in the app's shared config (or config.json)
/// before Save. On Save, only what was changed on its pages goes into the shared config, setting by setting: what the
/// chat or the app changed meanwhile (a shortcut made in the chat, a backup folder added, the model switched, the
/// hand-raise numbers) stays as it is.
/// </summary>
public static class SettingsChanges
{
    /// <summary>The settings the Settings window edits (AppConfig property names). Everything else belongs to the app.</summary>
    public static readonly IReadOnlyList<string> Owned =
    [
        nameof(AppConfig.Appearance), nameof(AppConfig.BreakReminderMinutes),
        nameof(AppConfig.CalendarLinks), nameof(AppConfig.MailAccounts),
        nameof(AppConfig.VoiceEnabled), nameof(AppConfig.SpeechLanguage), nameof(AppConfig.WakeWordEnabled),
        nameof(AppConfig.WakeWordThreshold), nameof(AppConfig.VoiceName), nameof(AppConfig.VoiceRate), nameof(AppConfig.PushToTalkKey),
        nameof(AppConfig.Shortcuts), nameof(AppConfig.ShortcutsPauseInGames),
        nameof(AppConfig.Performance), nameof(AppConfig.RemoveLocalModel),
        nameof(AppConfig.BackupDestination), nameof(AppConfig.BackupFolders), nameof(AppConfig.BackupAuto),
        nameof(AppConfig.StartWithWindows), nameof(AppConfig.QuitForRiotGames), nameof(AppConfig.UpdateMode),
        nameof(AppConfig.SearchEngine), nameof(AppConfig.InterfaceLanguage), nameof(AppConfig.ActivityLogging), nameof(AppConfig.GameModeEnabled),
        nameof(AppConfig.HandRaiseEnabled), nameof(AppConfig.NoticeTrouble), nameof(AppConfig.WeeklyHealthCheck), nameof(AppConfig.FileChangesWithoutAsking), nameof(AppConfig.ReadNotificationsAloud), nameof(AppConfig.GameNotices), nameof(AppConfig.PeekSide), nameof(AppConfig.ScreensaverEnabled), nameof(AppConfig.ScreensaverMinutesBeforeScreenOff),
        nameof(AppConfig.GroqApiKey), nameof(AppConfig.OpenRouterApiKey),
        nameof(AppConfig.CloudWebSearch), nameof(AppConfig.CloudKnowsAboutMe), nameof(AppConfig.CloudTopicHints),
    ];

    /// <summary>
    /// Puts into live each owned setting (or only those in names) that differs between before (when Settings opened)
    /// and after (its copy now), as a copy of its own. Settings not changed there keep live's value. Shortcuts are
    /// merged: one made or removed elsewhere meanwhile stays made or removed. Returns the names that were put in.
    /// </summary>
    public static IReadOnlyList<string> Apply(AppConfig live, AppConfig before, AppConfig after, IEnumerable<string>? names = null)
    {
        var applied = new List<string>();
        foreach (string name in names ?? Owned)
        {
            PropertyInfo property = typeof(AppConfig).GetProperty(name)
                ?? throw new ArgumentException($"AppConfig has no setting called {name}.", nameof(names));
            object? was = property.GetValue(before), now = property.GetValue(after);
            if (Same(was, now)) continue;
            object? value = name == nameof(AppConfig.Shortcuts)
                ? MergeShortcuts(live.Shortcuts, before.Shortcuts, after.Shortcuts)
                : Clone(now);
            property.SetValue(live, value);
            applied.Add(name);
        }
        return applied;
    }

    /// <summary>
    /// Settings' list of shortcuts, with what happened elsewhere meanwhile: a row Settings left as it was takes the
    /// shared one (its command changed in the chat) or goes (removed in the chat), and one made elsewhere is added at
    /// the end unless Settings now uses its keys.
    /// </summary>
    public static List<Shortcut> MergeShortcuts(List<Shortcut> live, List<Shortcut> before, List<Shortcut> after)
    {
        static bool HasKeys(IEnumerable<Shortcut> list, string keys) =>
            keys.Length > 0 && list.Any(shortcut => HotkeyText.Same(shortcut.Keys, keys));

        var merged = new List<Shortcut>();
        foreach (Shortcut shortcut in after)
        {
            bool untouched = shortcut.Keys.Length > 0 && before.Any(old => SameShortcut(old, shortcut));
            if (!untouched)
            {
                merged.Add(Copy(shortcut));
                continue;
            }
            if (live.FirstOrDefault(other => HotkeyText.Same(other.Keys, shortcut.Keys)) is { } shared) merged.Add(Copy(shared));
        }
        foreach (Shortcut shortcut in live)
        {
            if (!HasKeys(before, shortcut.Keys) && !HasKeys(merged, shortcut.Keys)) merged.Add(Copy(shortcut));
        }
        return merged;
    }

    static Shortcut Copy(Shortcut shortcut) => new() { Keys = shortcut.Keys, Command = shortcut.Command };

    static bool SameShortcut(Shortcut a, Shortcut b) => HotkeyText.Same(a.Keys, b.Keys) && a.Command == b.Command;

    // Equal settings. Lists compare item by item; the appearance and mailboxes by what they hold.
    static bool Same(object? a, object? b) => (a, b) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        (Appearance x, Appearance y) => JsonSerializer.Serialize(x) == JsonSerializer.Serialize(y),
        (MailAccount x, MailAccount y) => (x.Label, x.Address, x.Password, x.Server) == (y.Label, y.Address, y.Password, y.Server),
        (Shortcut x, Shortcut y) => x.Keys == y.Keys && x.Command == y.Command,
        (string x, string y) => x == y,
        (IList x, IList y) => x.Count == y.Count && Enumerable.Range(0, x.Count).All(index => Same(x[index], y[index])),
        _ => a.Equals(b),
    };

    // A copy that shares nothing with the Settings window's, so later edits there can't reach the shared config.
    static object? Clone(object? value) => value switch
    {
        Appearance appearance => appearance.Copy(),
        List<MailAccount> accounts => accounts.Select(account => account.Copy()).ToList(),
        List<Shortcut> shortcuts => shortcuts.Select(Copy).ToList(),
        List<string> strings => new List<string>(strings),
        string[] strings => (string[])strings.Clone(),
        _ => value,
    };
}
