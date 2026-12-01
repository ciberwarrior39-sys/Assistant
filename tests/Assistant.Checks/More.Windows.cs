using Assistant.Core;
using Assistant.Core.Storage;

namespace Assistant.Checks;

/// <summary>
/// The app's windows: the Settings window putting only its own changes into the shared config on Save
/// (SettingsChanges), and the character's placement against each monitor's work area (ScreenAreas).
/// </summary>
static partial class More
{
    static partial void Windows(CheckFn check, string root, string cases)
    {
        SettingsChecks(check);
        ScreenChecks(check);
    }

    static void SettingsChecks(CheckFn check)
    {
        check("settings: every owned setting is a setting",
            SettingsChanges.Owned.All(name => typeof(AppConfig).GetProperty(name) is { CanWrite: true }),
            string.Join(", ", SettingsChanges.Owned.Where(name => typeof(AppConfig).GetProperty(name) is not { CanWrite: true })));
        check("settings: the app's own bookkeeping isn't owned",
            !SettingsChanges.Owned.Intersect([nameof(AppConfig.Model), nameof(AppConfig.ModelOffersDone), nameof(AppConfig.SearchLoopTrips),
                                              nameof(AppConfig.LastBirthdayGreeting), nameof(AppConfig.BackupId), nameof(AppConfig.SetupDone)]).Any());

        // Settings opened; then the chat made a shortcut and added a backup folder, and the model was switched, while
        // the user changed the voice speed and the character's size there.
        static AppConfig Start() => new()
        {
            VoiceRate = 0,
            Shortcuts = [new Shortcut { Keys = "Alt+S", Command = "open spotify" }],
            BackupFolders = [@"C:\Users\Me\Documents"],
        };
        AppConfig live = Start(), before = Start(), after = Start();
        live.Shortcuts.Add(new Shortcut { Keys = "Ctrl+Alt+N", Command = "open notepad" });
        live.BackupFolders.Add(@"D:\Projects");
        live.Model = "qwen3.5:4b";
        live.SearchLoopTrips = 5;
        after.VoiceRate = 3;
        after.Appearance.SizePercent = 140;

        IReadOnlyList<string> applied = SettingsChanges.Apply(live, before, after);
        check("settings: only what was changed there is put in",
            applied.Order().SequenceEqual([nameof(AppConfig.Appearance), nameof(AppConfig.VoiceRate)]), string.Join(", ", applied));
        check("settings: its changes arrive", live.VoiceRate == 3 && live.Appearance.SizePercent == 140);
        check("settings: a shortcut made in the chat meanwhile stays",
            live.Shortcuts.Count == 2 && live.Shortcuts[1].Keys == "Ctrl+Alt+N");
        check("settings: a backup folder added meanwhile stays", live.BackupFolders.Contains(@"D:\Projects"));
        check("settings: the model and hand-raise numbers stay", live.Model == "qwen3.5:4b" && live.SearchLoopTrips == 5);
        after.Appearance.SizePercent = 90;
        check("settings: the shared config gets a copy of its own", live.Appearance.SizePercent == 140);
        check("settings: nothing changed, nothing put in", SettingsChanges.Apply(live, before, before).Count == 0);

        AppConfig withMail = new() { MailAccounts = [new MailAccount { Label = "work", Address = "me@example.com", Password = "old" }] };
        AppConfig newPassword = new() { MailAccounts = [new MailAccount { Label = "work", Address = "me@example.com", Password = "new" }] };
        AppConfig mailLive = new() { MailAccounts = [new MailAccount { Label = "work", Address = "me@example.com", Password = "old" }] };
        check("settings: a new app password counts as a change",
            SettingsChanges.Apply(mailLive, withMail, newPassword).SequenceEqual([nameof(AppConfig.MailAccounts)])
            && mailLive.MailAccounts[0].Password == "new");

        // Shortcuts changed on both sides: the rows Settings left alone follow the chat.
        List<Shortcut> opened = [new() { Keys = "Alt+A", Command = "a" }, new() { Keys = "Alt+B", Command = "b" }];
        List<Shortcut> chat = [new() { Keys = "Alt+A", Command = "a2" }, new() { Keys = "Alt+C", Command = "c" }];
        List<Shortcut> page = [new() { Keys = "Alt+A", Command = "a" }, new() { Keys = "Alt+B", Command = "b" }, new() { Keys = "Ctrl+Alt+D", Command = "d" }];
        List<Shortcut> merged = SettingsChanges.MergeShortcuts(chat, opened, page);
        check("settings: shortcuts merge with the chat's",
            string.Join(" ", merged.Select(shortcut => $"{shortcut.Keys}={shortcut.Command}")) == "Alt+A=a2 Ctrl+Alt+D=d Alt+C=c",
            string.Join(" ", merged.Select(shortcut => $"{shortcut.Keys}={shortcut.Command}")));
        page[0].Command = "x";
        merged = SettingsChanges.MergeShortcuts(chat, opened, page);
        check("settings: a row changed there wins", merged.FirstOrDefault(shortcut => shortcut.Keys == "Alt+A")?.Command == "x");
    }

    static void ScreenChecks(CheckFn check)
    {
        // A 1920x1080 main screen and a shorter 1280x1024 one to its right, raised by 200: the box around both has a
        // corner (bottom right) that no screen shows.
        IReadOnlyList<ScreenRect> screens = [new(0, 0, 1920, 1040), new(1920, -200, 1280, 984)];
        check("screens: on the main screen", ScreenAreas.IsOnAny(screens, new ScreenRect(1700, 850, 170, 160)));
        check("screens: on the second screen", ScreenAreas.IsOnAny(screens, new ScreenRect(2500, 0, 170, 160)));
        check("screens: below the shorter screen is off every screen", !ScreenAreas.IsOnAny(screens, new ScreenRect(2500, 900, 170, 160)));
        check("screens: a sliver at an edge doesn't count", !ScreenAreas.IsOnAny(screens, new ScreenRect(3170, 100, 170, 160)));
        check("screens: across two screens counts", ScreenAreas.IsOnAny(screens, new ScreenRect(1850, 400, 170, 160)));
        check("screens: none at all", !ScreenAreas.IsOnAny([], new ScreenRect(0, 0, 170, 160)) && ScreenAreas.Nearest([], new ScreenRect(0, 0, 170, 160)) is null);

        check("screens: the one with most of it", ScreenAreas.Nearest(screens, new ScreenRect(1850, 400, 170, 160)) == screens[1]);
        check("screens: off every screen, the closest one", ScreenAreas.Nearest(screens, new ScreenRect(2500, 900, 170, 160)) == screens[1]);
        check("screens: far left, the main one", ScreenAreas.Nearest(screens, new ScreenRect(-3000, 500, 170, 160)) == screens[0]);
        (double left, double top) = ScreenAreas.Corner(screens[1], 170, 160);
        check("screens: back to the bottom-right corner", left == 3200 - 170 - 16 && top == 784 - 160 - 8, $"{left},{top}");
        check("screens: the corner is on that screen", ScreenAreas.IsOnAny(screens, new ScreenRect(left, top, 170, 160)));
    }
}
