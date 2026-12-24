using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Velopack;
using Assistant.Core;
using Assistant.Core.Actions;
using Assistant.Core.Activity;
using Assistant.Core.Characters;
using Assistant.Core.Diagnostics;
using Assistant.Core.Llm;
using Assistant.Core.Memory;
using Assistant.Core.Organizer;
using Assistant.Core.Search;
using Assistant.Core.Setup;
using Assistant.Core.Storage;
using Assistant.Core.Tools;
using Assistant.Core.Trouble;
using Assistant.Core.Voice;

namespace Assistant.App;

public partial class App : Application
{
    /// <summary>
    /// Velopack runs first: during install, update and uninstall it calls the app with special arguments,
    /// handles them and exits before any window appears.
    /// </summary>
    [STAThread]
    static void Main()
    {
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ =>
            {
                StartWithWindows.Remove();
                CharacterFileType.Remove();
                RemoveAppFiles();
            })
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    /// <summary>
    /// Uninstall: the app's own Ollama, the models and the logs in %LocalAppData%\Assistant go too.
    /// Documents\Assistant (memory, settings, logs of what you did) is the user's and stays; Settings can delete it.
    /// Runs without any window and must finish within Velopack's 30 seconds.
    /// </summary>
    static void RemoveAppFiles()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Assistant");
        foreach (Process process in Process.GetProcessesByName("ollama"))
        {
            try
            {
                if (process.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Not ours, or already gone.
            }
            finally
            {
                process.Dispose();
            }
        }
        try
        {
            Thread.Sleep(500); // let Windows release the killed process's files
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Whatever is left is small; uninstalling must not fail because of it.
        }
    }

    Mutex? singleInstance;
    System.Windows.Forms.NotifyIcon? tray;
    ActivityTracker? tracker;
    Action? reviewNow; // set once the review is wired up, used by the tray menu
    VoiceController? voice;
    Action? openSettings;    // set once everything exists, used by the tray menu
    Action? somethingWrong;  // tray > Something's wrong
    Action<string>? openSettingsAt;                  // Settings at a page ("What's new")
    System.Windows.Controls.MenuItem? installItem;   // "Install version …", shown when an update is out (notify mode)
    Func<Task>? installUpdate;                       // tray > Install version …
    SettingsWindow? settingsWindow;
    Speaker? testSpeaker;    // for "Test voice" while voice is turned off
    OllamaRuntime? ollamaRuntime; // the app's own Ollama, when setup chose it
    AppConfig? appConfig;
    string configFile = "";
    Updater? updater;
    System.Windows.Controls.MenuItem? updateItem;   // "Restart to update", shown once an update is downloaded
    Func<Task>? checkForUpdates;                     // tray > Check for updates

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Ui.Use("auto"); // for a box shown before config.json is read

        // Launching the app twice must not create a second assistant. A second start that came from
        // double-clicking a character file hands the file to the running one instead.
        string? importFile = ImportHandoff.FileFromArguments(e.Args);
        singleInstance = new Mutex(true, @"Local\Assistant.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            singleInstance.Dispose();
            singleInstance = null;
            if (importFile is not null && ImportHandoff.SendToRunning(importFile))
            {
                Shutdown();
                return;
            }
            MessageBox.Show(Ui.T("The assistant is already running.", "Асистентът вече работи."), "Assistant");
            Shutdown();
            return;
        }

        // The windows hide instead of closing, so the app ends only through Quit.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandledException;
        // Errors outside the window thread: logged, so a silent failure or a crash leaves a trace.
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            DiagnosticLog.Error("A background task failed", args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            DiagnosticLog.Error("Crash outside the window thread", args.ExceptionObject as Exception);

        // A failure before the character is up (Documents not writable, a broken config.json) would otherwise leave an
        // invisible process holding the single-instance lock, so every later start says "already running".
        try
        {
            Start(e, importFile);
        }
        catch (Exception ex) when (MainWindow is not CharacterWindow)
        {
            DiagnosticLog.Error("The assistant couldn't start", ex);
            MessageBox.Show(Ui.T($"The assistant couldn't start: {ex.Message}\n\nDetails are in {DiagnosticLog.FolderPath}", $"Асистентът не успя да се стартира: {ex.Message}\n\nПодробностите са в {DiagnosticLog.FolderPath}"), "Assistant");
            Shutdown();
        }
    }

    void Start(StartupEventArgs e, string? importFile)
    {
        DiagnosticLog.Info("Starting");

        DataFolder data = DataFolder.Default();
        data.EnsureCreated();
        AppConfig config = AppConfig.Load(data.ConfigFile);
        appConfig = config;
        configFile = data.ConfigFile;
        Ui.Use(config.InterfaceLanguage); // before the first window
        Theme.Apply(Resources, config.Appearance); // every window's colors, before the first one opens

        // While I play Riot games: with League or Valorant open, only notifications (if Settings tell
        // any during games), or nothing at all.
        if (config.QuitForRiotGames && RiotGames.RunningProgram() is { } riotProgram && config.GameNotices != "off")
        {
            DiagnosticLog.Info($"{riotProgram} is open; notifications only");
            StartNotificationsOnly(config, data);
            return;
        }
        if (config.QuitForRiotGames && RiotGames.RunningProgram() is { } riotOpen)
        {
            DiagnosticLog.Info($"{riotOpen} is open; not starting (Close while I play Riot games)");
            if (!e.Args.Contains(StartWithWindows.AutostartArgument))
                MessageBox.Show(Ui.T("League or Valorant is open, so the assistant won't start " +
                                     $"({Ui.Path("Startup and updates")} > While I play Riot games).\n\nStart it again after you close the game.",
                                     "Отворен е League или Valorant, затова асистентът няма да се стартира " +
                                     $"({Ui.Path("Startup and updates")} > Докато играя игри на Riot).\n\nПусни го пак, след като затвориш играта."),
                                "Assistant");
            Shutdown();
            return;
        }

        Retention.Purge(data, Retention.RawLogs);
        DiagnosticLog.DeleteOld();

        // First run (or "Run setup again"): the wizard sets up the brain, file search, voice and cloud keys.
        string speechModels = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Assistant", "models");
        var piper = new PiperInstall(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Assistant", "piper"));
        var runtimeHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        ollamaRuntime = new OllamaRuntime(runtimeHttp);
        bool wasSetUp = config.SetupDone; // a first install isn't an update: no "what's new" then
        if (!config.SetupDone) new SetupWizard(config, data.ConfigFile, ollamaRuntime, speechModels, piper).ShowDialog();

        // Full, Balanced or Lite: how heavy the assistant may be on this PC (chosen in setup, changed in Settings).
        PerformanceProfile profile = PerformanceProfile.For(config.Performance);
        Motion.FramesPerSecond = profile.AnimationFps;
        DiagnosticLog.Info($"Performance profile: {profile.EnglishLabel}");

        // Disk space: voices that aren't used go (about 64 MB each), and after a switch to Lite the local model too, if the
        // user agreed (Settings > Performance asked). Both download again when they're wanted.
        piper.RemoveVoicesExcept(PiperVoices.FromSetting(config.VoiceName));
        if (config.RemoveLocalModel && !profile.LocalModel)
        {
            OllamaSpace.Remove();
            if (OllamaSpace.InstalledBytes() == 0)
            {
                config.RemoveLocalModel = false;
                config.Save(data.ConfigFile);
            }
        }

        // The app's own Ollama starts in the background; the bubble's status line shows when it's ready.
        // Lite runs no local model, so there's nothing to start.
        if (config.OllamaEmbedded && profile.LocalModel) _ = StartEmbeddedOllamaAsync(ollamaRuntime);

        var exclusions = new Exclusions(data.ExclusionsFile);
        var activity = new ActivityTracker(new ActivityLog(data.ActivityFolder), exclusions)
        {
            Enabled = config.ActivityLogging,
        };
        tracker = activity;

        // The app's own Ollama or one the user installed, as chosen in setup.
        var ollama = new HttpClient
        {
            BaseAddress = new Uri(config.OllamaUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromMinutes(2),
        };
        // Everything when it's installed and running, otherwise Windows' own search index.
        var fileSearch = new FallbackFileSearch(new EverythingSearch(), new WindowsSearch());

        // Optional cloud chat, tried in this order. A provider without a key is skipped.
        CloudEndpoint[] cloudEndpoints =
        [
            new("Groq", new Uri("https://api.groq.com/openai/v1/"), config.GroqApiKey, config.GroqModel, "models")
            {
                // Groq's production chat models, best for conversation first. Used when the configured
                // model is retired or not allowed for this key.
                FallbackModels = ["openai/gpt-oss-120b", "llama-3.3-70b-versatile", "openai/gpt-oss-20b", "llama-3.1-8b-instant"],
            },
            new("OpenRouter", new Uri("https://openrouter.ai/api/v1/"), config.OpenRouterApiKey, config.OpenRouterModel, "key"),
        ];
        var cloudHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(75) }; // a web search inside an answer takes a while
        // Wikipedia, for factual questions going to cloud chat: Wikimedia asks every program to say who it is.
        var wikiHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        wikiHttp.DefaultRequestHeaders.UserAgent.ParseAdd("Assistant/0.6 (+https://github.com/ciberwarrior39-sys/Assistant)");
        var cloud = new CloudChat(
            cloudEndpoints.Where(endpoint => endpoint.HasKey)
                .Select(endpoint => new OpenAiCompatibleProvider(endpoint, cloudHttp))
                .ToList(),
            new SentLog(data.SentFolder));

        var memory = new MemoryStore(data.MemoryFolder);
        // "set a timer for 5 minutes", "remind me tomorrow at 9 to …": kept in reminders.json across restarts.
        var reminders = new Reminders(new ReminderStore(data.RemindersFile));
        // Notes and the to-do list, in notes.md and todo.md.
        var organizer = new OrganizerAnswers(new NotesStore(data.NotesFile), new TodoStore(data.TodoFile), reminders);
        var windowCapture = new WindowCapture(exclusions, config.GameExecutables); // "look at this": the window the user was using
        var localModel = new OllamaProvider(ollama, config.Model, config.ContextSize) { KeepAlive = profile.ModelKeepAlive };
        AssistantService? service = null; // the memory and screen tools check the message being answered
        Func<string> currentUserText = () => service?.CurrentUserText ?? "";
        var tools = new List<ITool>
        {
            new SearchFilesTool(fileSearch),
            new RecentActivityTool(activity, currentUserText),
            new RememberTool(memory, currentUserText),
            new RecallTool(memory),
            new ForgetTool(memory, currentUserText),
        };
        if (profile.ScreenReading) tools.Add(new LookAtScreenTool(localModel, windowCapture.Capture, currentUserText));
        var assistant = new AssistantService(localModel, tools, cloud, memory, reminders)
        {
            LocalModelEnabled = profile.LocalModel,
            // With a graphics card (Full) every message the rules miss is reread for follow-ups; without one, only those
            // that look like follow-ups, since the local model is slow on the processor.
            RewriteEveryMiss = profile.Id == PerformanceProfile.Full.Id,
            Organizer = organizer,
            Conversations = new ConversationLog(data.ConversationsFolder),
            ShareAboutMeWithCloud = config.CloudKnowsAboutMe,
            CloudTopicHints = config.CloudTopicHints,
            CloudWebTools = config.CloudWebSearch,
            Knowledge = new Assistant.Core.Knowledge.WikipediaLookup(wikiHttp),
        };
        service = assistant;
        var resources = new ResourceMonitor(ollama);
        var dependencies = new DependencyService(ollama, config.Model, fileSearch, cloudEndpoints, cloudHttp, profile.LocalModel);

        var mood = new CharacterMood();
        var bubble = new ChatBubbleWindow(assistant, dependencies, data, mood);

        // Two minutes after the chat closes (not reopened meanwhile), the local model notes what it was about.
        var noteChat = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        noteChat.Tick += async (_, _) =>
        {
            noteChat.Stop();
            await assistant.SummarizeAsync(CancellationToken.None);
        };
        bubble.IsVisibleChanged += (_, _) =>
        {
            noteChat.Stop();
            if (!bubble.IsVisible) noteChat.Start();
        };
        var characters = new CharacterPacks(data.CharactersFolder);
        var character = new CharacterWindow(mood, bubble, characters, Path.Combine(data.Root, "placement.json"), data.Root, Shutdown);
        MainWindow = character;
        character.ApplyAppearance(config.Appearance);
        character.ApplyPerformance(profile);
        bubble.ApplyAppearance(config.Appearance);
        character.Show();
        CharacterLife? life = null; // made once game mode is known, below

        somethingWrong = () =>
        {
            character.ShowAgain();
            character.OpenChat();
            bubble.ShowTrouble();
        };
        tray = CreateTrayIcon(character, data.Root);

        // Automatic updates (installed copies only): downloaded quietly, installed on the next start.
        var updates = new Updater();
        updater = updates;
        updater.Ready += version =>
        {
            if (updateItem is not null) updateItem.Visibility = Visibility.Visible;
            bubble.Say(Ui.T($"Version {version} is downloaded. It installs the next time the assistant starts, " +
                            "or right away from the tray menu: Restart to update.",
                            $"Изтеглих версия {version}. Ще се инсталира при следващото пускане на асистента " +
                            "или веднага от менюто на иконата до часовника: „Рестартирай за обновяване“."));
        };
        // "Tell me first": a version is out; nothing is downloaded until the user says Install.
        updater.Available += version =>
        {
            if (installItem is not null)
            {
                installItem.Header = Ui.T($"Install version {version}", $"Инсталирай версия {version}");
                installItem.Visibility = Visibility.Visible;
            }
            bubble.Say(Ui.T($"Version {version} is out. Tray menu > Install version {version} downloads and installs it " +
                            $"(the assistant restarts). {Ui.Path("What's new")} says what's in it once it's installed.",
                            $"Излезе версия {version}. Инсталирай я с „Инсталирай версия {version}“ от менюто на иконата до часовника " +
                            $"(асистентът се рестартира). След това в {Ui.Path("What's new")} пише какво има в нея."));
            if (character.IsVisible) character.ShowNote(Ui.T($"version {version} is out", $"излезе версия {version}"), TimeSpan.FromSeconds(12), character.OpenChat);
        };
        installUpdate = async () =>
        {
            // Like Updater.InstallNowAsync, but through RestartToUpdate below: Velopack exits the process at once, so the
            // activity log, the voice, the app's Ollama and the tray icon are closed down first.
            string result = await updates.CheckNowAsync();
            if (updates.HasPendingUpdate)
            {
                RestartToUpdate();
                return;
            }
            character.ShowAgain();
            bubble.Say(result);
        };
        updater.Start(() => config.UpdateMode);
        StartWithWindows.Sync(config.StartWithWindows);
        CharacterFileType.Register();
        checkForUpdates = async () =>
        {
            string result = await updates.CheckNowAsync();
            character.ShowAgain();
            bubble.Say(result);
        };

        // Push-to-talk. The speech model lives with the app's own files, not in the user's data folder.
        if (config.VoiceEnabled)
        {
            var hotkey = new PushToTalkHotkey(character, config.PushToTalkKey);
            if (!hotkey.IsRegistered)
            {
                DiagnosticLog.Info("Push-to-talk keys could not be registered");
                bubble.Say(Ui.T($"Push-to-talk is off: {config.PushToTalkKey} is already used by another app or isn't a valid key. " +
                                "Change pushToTalkKey in config.json and restart.",
                                $"Говоренето с клавиш е изключено: {config.PushToTalkKey} вече се ползва от друга програма или не е валидна клавишна комбинация. " +
                                "Смени pushToTalkKey в config.json и рестартирай."));
            }
            voice = new VoiceController(hotkey, new SpeechToText(speechModels, profile.SpeechModel, config.SpeechLanguage),
                                        new Speaker(config.VoiceName, config.VoiceRate, piper), bubble, character, mood);
            // Wake word: only when turned on in Settings > Voice. Its models are fetched once, in the background.
            if (config.WakeWordEnabled) _ = StartWakeWordAsync(voice, bubble, Path.Combine(speechModels, "wake"), config.WakeWordThreshold);
        }

        // Custom shortcuts: a key combination runs a command as if typed ("Alt+S" → "open spotify"). Quick results show
        // as a note on the character; answers open the chat. Paused in game mode (gameMode.Changed below).
        var shortcutKeys = new ShortcutKeys(character, config, data.ConfigFile, config.VoiceEnabled ? config.PushToTalkKey : "");
        assistant.Shortcuts = shortcutKeys;
        shortcutKeys.Triggered += async shortcut =>
        {
            mood.Touch();
            await bubble.RunShortcutAsync(Assistant.Core.Actions.HotkeyText.Normalize(shortcut.Keys) ?? shortcut.Keys, shortcut.Command,
                showNote: note =>
                {
                    if (character.IsVisible) character.ShowNote(note, TimeSpan.FromSeconds(4)); // hidden on purpose: stay hidden
                },
                openChat: () =>
                {
                    character.ShowAgain();
                    character.OpenChat();
                });
        };

        // Calendar (private iCal links) and mail (read-only IMAP), both answered by code when asked; and routines:
        // things it asks itself at set times, run like a shortcut. A routine missed while the PC was off, a game ran
        // or the chat was busy runs once it can, the same day.
        var calendarHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        assistant.Agenda = new Assistant.Core.Agenda.IcsCalendarSource(calendarHttp,
            () => config.CalendarLinks.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        assistant.Inbox = new Assistant.Core.Mail.ImapMailbox(() => config.MailAccounts
            .Select(account => new Assistant.Core.Mail.MailAccountSettings(account.Name, account.Address, account.Password, account.Server))
            .ToList());
        var notices = new WindowsNotices();
        assistant.Notices = notices;
        var routines = new RoutineStore(Path.Combine(data.Root, "routines.json"));
        assistant.Routines = routines;
        var routineTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        routineTimer.Tick += async (_, _) =>
        {
            if (windowCapture.GameMode || bubble.IsBusy) return;
            foreach (Routine due in routines.TakeDue(DateTime.Now))
            {
                mood.Touch();
                DiagnosticLog.Info("Running a routine"); // never what it asks
                ReplyLanguage.Bulgarian = ReplyLanguage.IsBulgarian(due.Prompt); // for "every day" in the chat
                await bubble.RunShortcutAsync($"{due.DaysText}, {due.TimeText}", due.Prompt,
                    showNote: note =>
                    {
                        if (character.IsVisible) character.ShowNote(note, TimeSpan.FromSeconds(6));
                    },
                    openChat: () =>
                    {
                        character.ShowAgain();
                        character.OpenChat();
                    });
            }
        };
        routineTimer.Start();

        // Screensaver: bounces around a few minutes before Windows turns the screen off.
        var screensaver = new Screensaver(character, mood, bubble, config);

        // Backups: once a day by themselves when the destination is there, a reminder after 7 days without one.
        var backups = new Backups(config, data.ConfigFile, Path.Combine(data.Root, "backup-state.json"),
            openSetup: () => openSettingsAt?.Invoke(SettingsWindow.BackupsPage),
            showNote: (text, click) =>
            {
                if (character.IsVisible) character.ShowNote(text, TimeSpan.FromSeconds(15), click);
            });

        // Settings: one window at a time, changes shown live on the real character and bubble.
        openSettings = () =>
        {
            if (settingsWindow is { IsLoaded: true })
            {
                settingsWindow.Activate();
                return;
            }
            AppConfig previewed = config; // Settings' copy while it previews unsaved changes
            settingsWindow = new SettingsWindow(new SettingsHost(
                config,
                data.ConfigFile,
                ApplyLive: edited =>
                {
                    previewed = edited;
                    Theme.Apply(Resources, edited.Appearance);
                    character.ApplyAppearance(edited.Appearance);
                    bubble.ApplyAppearance(edited.Appearance);
                    life?.SettingsChanged();
                    activity.Enabled = edited.ActivityLogging;
                    assistant.ShareAboutMeWithCloud = edited.CloudKnowsAboutMe;
                    assistant.CloudTopicHints = edited.CloudTopicHints;
                    assistant.CloudWebTools = edited.CloudWebSearch;
                    StartWithWindows.Sync(edited.StartWithWindows);
                    voice?.ConfigureVoice(edited.VoiceName, edited.VoiceRate);
                    testSpeaker?.Configure(edited.VoiceName, edited.VoiceRate);
                    shortcutKeys.Paused = assistant.CloudOnly && edited.ShortcutsPauseInGames; // CloudOnly: game mode is on
                    shortcutKeys.Previewing = ReferenceEquals(edited, config) ? null : edited.Shortcuts;
                    shortcutKeys.Apply();
                },
                PreviewMood: shown =>
                {
                    character.ShowAgain();
                    mood.Set(shown, TimeSpan.FromSeconds(3));
                },
                PreviewBubble: show =>
                {
                    if (show) bubble.Preview(character.Bounds);
                    else if (!bubble.IsActive) bubble.Hide();
                },
                TestVoice: text =>
                {
                    if (voice is not null)
                    {
                        voice.Announce(text);
                        return;
                    }
                    testSpeaker ??= new Speaker(previewed.VoiceName, previewed.VoiceRate, piper);
                    testSpeaker.Speak(text);
                },
                Restart: Restart,
                TryScreensaver: screensaver.Try,
                DeleteAllData: () => DeleteAllData(data.Root),
                Characters: characters,
                CheckForUpdates: updates.CheckNowAsync,
                PendingUpdate: () => updates.PendingVersion,
                RestartToUpdate: RestartToUpdate,
                Installed: StartWithWindows.IsInstalled,
                Resources: () => resources.SampleAsync(voice?.SpeechModelLoaded == true, CancellationToken.None),
                Piper: piper,
                Backups: backups,
                Version: updater?.CurrentVersion ?? Ui.T("development build", "версия за разработка"),
                ShortcutProblem: shortcutKeys.Problem,
                TestShortcut: shortcut => shortcutKeys.Run(shortcut)));
            settingsWindow.Show();
        };
        openSettingsAt = page =>
        {
            openSettings?.Invoke();
            settingsWindow?.ShowPage(page);
        };
        character.SettingsRequested += () => openSettings?.Invoke();
        bubble.SettingsRequested += () => openSettings?.Invoke();
        bubble.WhatsNewRequested += () => openSettingsAt?.Invoke(SettingsWindow.WhatsNewPage);

        // The first start after an update: a note on the character, and a card with the highlights the next time the
        // chat opens (it doesn't pop open by itself). Installed copies only; a first install stays quiet.
        string? runningVersion = updates.CurrentVersion;
        if (runningVersion is not null && runningVersion != config.LastSeenVersion)
        {
            config.LastSeenVersion = runningVersion;
            try
            {
                config.Save(data.ConfigFile);
            }
            catch (IOException ex)
            {
                DiagnosticLog.Error("Could not save config.json", ex);
            }
            if (wasSetUp && Changelog.For(Changelog.BuiltIn(typeof(App).Assembly), runningVersion) is { } notes)
            {
                bubble.ShowUpdateCard(notes);
                _ = Dispatcher.InvokeAsync(() =>
                {
                    mood.Set(Mood.Happy, TimeSpan.FromSeconds(3));
                    character.ShowNote(Ui.T($"updated to {notes.Version}!", $"обнових се до {notes.Version}!"), TimeSpan.FromSeconds(20), character.OpenChat);
                }, DispatcherPriority.ApplicationIdle);
            }
        }

        // A smarter local model may fit this PC (a 2B user on a card that can try 4B): a card in the chat offers to
        // download it, time it here and switch only if it's quick enough. Once per model; "Later" waits a week.
        if (config.SetupDone && profile.LocalModel && DateTime.Now >= config.ModelOfferLaterUntil
            && ModelCatalog.Upgrade(HardwareCheck.Detect(), config.Model, config.ModelOffersDone) is { } bigger
            && ModelCatalog.Find(config.Model) is { } current)
        {
            void SaveConfig()
            {
                try
                {
                    config.Save(data.ConfigFile);
                }
                catch (IOException ex)
                {
                    DiagnosticLog.Error("Could not save config.json", ex);
                }
            }
            var switcher = new ModelSwitcher(config, SaveConfig, localModel, dependencies);
            bubble.ShowModelOffer(new ModelOfferItem(current, bigger));
            bubble.ModelOfferAnswered += async (offer, answer) =>
            {
                switch (answer)
                {
                    case ModelOfferAnswer.Try:
                        offer.Answered("");
                        await switcher.TryAsync(offer, CancellationToken.None);
                        break;
                    case ModelOfferAnswer.Later:
                        config.ModelOfferLaterUntil = DateTime.Now.AddDays(7);
                        SaveConfig();
                        offer.Answered(Ui.T("OK, I'll ask again in a week.", "Добре, ще те питам пак след седмица."));
                        break;
                    default:
                        config.ModelOffersDone = [.. config.ModelOffersDone, offer.Bigger.Name];
                        SaveConfig();
                        offer.Answered(Ui.T($"OK, staying on {offer.Current.Name}. The tray menu's \"Run setup again\" lets you pick another model.", $"Добре, оставам на {offer.Current.Name}. С „Повтори първоначалната настройка“ от менюто на иконата до часовника можеш да избереш друг модел."));
                        break;
                }
            };
        }

        // Doing things on the PC: "open Spotify", "volume to 30", "take a screenshot", "empty the recycle bin" (asks first).
        // For a screenshot, the character and the bubble step out of the picture for a moment.
        bool bubbleWasOpen = false;
        // "Where is the save button?": looks at the window the user was in and rings the control. Never clicks.
        assistant.Guide = new ScreenGuide(windowCapture, character);
        // "Check my whole PC", and the quiet weekly look: read on this computer; at most the local model sees the results.
        var health = new Health.HealthCheck(config, Path.Combine(data.Root, "health-state.json"), () => windowCapture.GameMode,
            profile.LocalModel ? localModel : null, backups,
            runAction: intent => assistant.Actions!.RunAsync(intent, CancellationToken.None),
            tell: (reply, note) =>
            {
                bubble.Say(reply);
                if (note.Length > 0 && character.IsVisible) character.ShowNote(note, TimeSpan.FromSeconds(15), character.OpenChat);
            });
        var healthTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        healthTimer.Tick += async (_, _) => await health.TickAsync();
        healthTimer.Start();
        assistant.Actions = new WindowsActions(
            searchEngine: () => config.SearchEngine,
            placeFacts: () => memory.Facts(MemoryKind.Places).Select(fact => fact.Text),
            gameMode: () => windowCapture.GameMode,
            openAssistantSettings: () => openSettings?.Invoke(),
            showAssistant: visible =>
            {
                if (!visible)
                {
                    bubbleWasOpen = bubble.IsVisible;
                    bubble.Hide();
                    character.Hide();
                }
                else
                {
                    character.ShowAgain();
                    if (bubbleWasOpen) character.OpenChat();
                }
            },
            ownWindow: () => new WindowInteropHelper(character).EnsureHandle(),
            backups: backups,
            health: health,
            files: fileSearch,
            changeLog: new Assistant.Core.Actions.FileChangeLog(Path.Combine(data.Root, "file-changes.json")),
            askBeforeFileChanges: () => !config.FileChangesWithoutAsking,
            dataFolder: data.Root);

        // Help with selected text: mark text anywhere, right-click the character. Read through Windows' accessibility
        // interface (or the last copied text), shown on a card; nothing is sent anywhere until the user picks a cloud option.
        async void OfferTextHelp(TextHelpRequest? request)
        {
            character.ShowAgain();
            character.OpenChat();
            await bubble.OfferTextHelpAsync(() => SelectedText.PickAsync(windowCapture), request);
        }
        character.TextHelpRequested += () => OfferTextHelp(null);
        bubble.TextHelpRequested += OfferTextHelp; // the suggestion under the greeting, or a typed "translate this"
        ClipboardWatch.Start(character); // when the clipboard last changed (never what's in it), for fresh copied text

        // A character file was double-clicked: preview it, then import it and switch to it.
        void ImportCharacter(string file)
        {
            character.ShowAgain();
            if (settingsWindow is { IsLoaded: true })
            {
                settingsWindow.Activate();
                settingsWindow.ImportFile(file); // Settings owns the config while it's open
                return;
            }
            if (ImportCharacterWindow.Run(null, characters, file) is not { } result) return;
            config.Appearance.Character = Appearance.CustomPrefix + result.Name;
            if (result.Colors is { } colors)
            {
                foreach ((string slot, string color) in colors) config.Appearance.MoodColors[slot] = color;
            }
            try
            {
                config.Save(data.ConfigFile);
            }
            catch (IOException ex)
            {
                DiagnosticLog.Error("Could not save config.json", ex);
            }
            Theme.Apply(Resources, config.Appearance);
            character.ApplyAppearance(config.Appearance);
            mood.Set(Mood.Happy, TimeSpan.FromSeconds(2));
        }
        ImportHandoff.Listen(ImportCharacter);
        if (importFile is not null) _ = Dispatcher.InvokeAsync(() => ImportCharacter(importFile), DispatcherPriority.ApplicationIdle);

        bool gaming = false;

        // Backups: the daily one when it's due, the one-time offer and the 7-day reminder (Backups.TickAsync).
        var backupTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        backupTimer.Tick += async (_, _) =>
        {
            backupTimer.Interval = TimeSpan.FromMinutes(5);
            await backups.TickAsync(gaming);
        };
        backupTimer.Start();

        // A timer is due: show it on the character and in the bubble without stealing focus, and say it aloud.
        // In game mode the character stays hidden, so it is only said.
        reminders.Due += text =>
        {
            bubble.Say(text);
            // Also a Windows notification, seen even when the bubble is closed or the character is hidden.
            tray?.ShowBalloonTip(10_000, "Assistant", text, System.Windows.Forms.ToolTipIcon.None);
            if (!gaming)
            {
                character.ShowAgain();
                mood.Set(Mood.TimeUp, TimeSpan.FromSeconds(15));
            }
            if (voice is not null) voice.Announce(text);
            else System.Media.SystemSounds.Exclamation.Play();
        };

        // New notifications from other apps (Discord, Viber…) in the character's note, once reading them is allowed. Not
        // while a game runs or the character is hidden; "any notifications?" still lists them afterwards.
        var noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        bool checkingNotices = false;
        noticeTimer.Tick += async (_, _) =>
        {
            if (checkingNotices) return;
            checkingNotices = true;
            IReadOnlyList<Assistant.Core.Notifications.Notice> fresh = await notices.CheckForNewAsync();
            checkingNotices = false;
            if (gaming)
            {
                List<Assistant.Core.Notifications.Notice> worth = fresh.Where(Assistant.Core.Notifications.NotificationAnswers.WorthInGame).ToList();
                if (fresh.Count > 0) // app names and counts only
                    DiagnosticLog.Info($"In a game: {fresh.Count} new notification(s) from {string.Join(", ", fresh.Select(notice => notice.App).Distinct())}; {worth.Count} let through");
                if (worth.Count > 0)
                    TellInGame(Assistant.Core.Notifications.NotificationAnswers.Announcement(worth[0]) + (worth.Count > 1 ? $" (+{worth.Count - 1})" : ""));
                return;
            }
            if (fresh.Count == 0 || !character.IsVisible) return;
            string said = Assistant.Core.Notifications.NotificationAnswers.Announcement(fresh[0]);
            character.ShowNote(said + (fresh.Count > 1 ? $" (+{fresh.Count - 1})" : ""), TimeSpan.FromSeconds(10), character.OpenChat);
            if (config.ReadNotificationsAloud)
            {
                // "You've got a new message from Ivan on Discord: hey, you on?", in the voice chosen in Settings (voice
                // chat on or off), or the Bulgarian one for a Bulgarian message.
                string spoken = said;
                if (fresh.Count > 1)
                    spoken += Assistant.Core.Voice.PiperVoices.IsBulgarian(said) ? $". И още {fresh.Count - 1}." : $". And {fresh.Count - 1} more.";
                ReadAloud(spoken);
            }
        };
        noticeTimer.Start();

        // Chat apps with their own pop-ups instead of Windows notifications (Viber): only that a message came, nothing
        // it says. Checked often, as the pop-up is only up for a few seconds.
        var popups = new PopupWatcher();
        var popupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        popupTimer.Tick += (_, _) =>
        {
            List<string> apps = popups.CheckForNew();
            if (apps.Count == 0) return;
            DiagnosticLog.Info($"New {apps[0]} pop-up{(gaming ? " during a game" : "")}");
            string said = Ui.T($"You've got a new message on {apps[0]}.", $"Имаш ново съобщение в {apps[0]}.");
            if (gaming)
            {
                TellInGame(said);
                return;
            }
            if (!character.IsVisible) return;
            character.ShowNote(said, TimeSpan.FromSeconds(10), character.OpenChat);
            if (config.ReadNotificationsAloud) ReadAloud(said);
        };
        popupTimer.Start();

        // During a game, chat apps hold their notifications and pop-ups back but still flash their taskbar button.
        var flashes = new TaskbarFlashes(character);
        flashes.ChatFlashed += app =>
        {
            if (gaming) TellInGame(Ui.T($"You've got a new message on {app}.", $"Имаш ново съобщение в {app}."));
        };

        // During a game: peek in from the screen's edge, say it, or both (Settings > Voice > During games).
        void TellInGame(string text)
        {
            DiagnosticLog.Info($"Telling in a game: {config.GameNotices}, from the {config.PeekSide}");
            if (config.GameNotices is "both" or "peek") character.Peek(text, fromLeft: config.PeekSide == "left");
            if (config.GameNotices is "both" or "voice") ReadAloud(text);
        }

        // In the voice chosen in Settings, voice chat on or off.
        void ReadAloud(string text)
        {
            if (voice is not null) voice.Announce(text);
            else (testSpeaker ??= new Speaker(config.VoiceName, config.VoiceRate, piper)).Speak(text);
        }

        // Reminders that fell due while the app was closed (PC off, or closed for a Riot game): said once, at start.
        if (reminders.TakeMissed() is { } missedText)
        {
            bubble.Say(missedText);
            tray?.ShowBalloonTip(10_000, "Assistant", missedText, System.Windows.Forms.ToolTipIcon.None);
            mood.Set(Mood.TimeUp, TimeSpan.FromSeconds(10));
        }

        // The silent hand-raise, from the same snapshots as the activity log.
        var handRaiser = new HandRaiser(mood, bubble, character, new StruggleDetector(exclusions),
                                        new FeedbackLog(data.FeedbackFolder), config, data.ConfigFile);

        // Petting, idle tricks, downloads, the battery, breaks, coming back, hats and the birthday. Quiet in game mode.
        var characterLife = new CharacterLife(character, mood, config, data.ConfigFile, () => gaming,
                                              () => memory.Facts(MemoryKind.AboutMe).Select(fact => fact.Text), bubble.Say);
        life = characterLife;
        characterLife.DownloadedInGame += TellInGame;

        // Game mode: free the GPU, hide, and answer through the cloud while a game is in front.
        var gameMode = new GameModeDetector(config.GameExecutables);
        gameMode.Changed += async on =>
        {
            DiagnosticLog.Info(on ? "Game mode on" : "Game mode off");
            gaming = on;
            character.SetGameMode(on);
            if (!on) characterLife.WelcomeBack();
            windowCapture.GameMode = on;
            assistant.CloudOnly = on;
            handRaiser.Paused = on;
            if (on) screensaver.Stop();
            if (on) health.Stop();
            if (voice is not null) voice.Paused = on;
            shortcutKeys.Paused = on && config.ShortcutsPauseInGames; // the game gets every key
            if (on) handRaiser.LowerNow();
            if (on) await localModel.UnloadAsync(CancellationToken.None);
        };

        // One look at the foreground window per second feeds both the activity log and game mode.
        var watcher = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        watcher.Tick += (_, _) =>
        {
            ForegroundSnapshot snapshot = Desktop.Capture();
            activity.Observe(snapshot);
            windowCapture.Observe(snapshot);
            if (config.GameModeEnabled) gameMode.Observe(snapshot);
            handRaiser.Observe(snapshot);
            screensaver.Observe(snapshot, gaming);
            characterLife.Observe(snapshot);
        };
        watcher.Start();

        // An app stuck for 20 seconds: a note, and in the chat what can be done about it. Never during a game.
        var stuckApps = new StuckAppWatcher();
        var stuckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        stuckTimer.Tick += async (_, _) =>
        {
            if (!config.NoticeTrouble || !character.IsVisible) return;
            if (await stuckApps.LookAsync(gaming, TroubleLabel.Bulgarian) is not { } stuck || gaming) return;
            bubble.Say(stuck.Reply);
            character.ShowNote(stuck.Note, TimeSpan.FromSeconds(15), character.OpenChat);
        };
        stuckTimer.Start();
        _ = NoticeSuddenStopAsync();

        // The PC stopped without shutting down (a blue screen, a power cut): said once, a little after the start.
        async Task NoticeSuddenStopAsync()
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            if (!config.NoticeTrouble || gaming || !character.IsVisible) return;
            if (await CrashHistory.UnexpectedRestartAsync(CancellationToken.None) is not { } at || DateTime.Now - at > TimeSpan.FromDays(1)) return;
            string start = at.ToString("s", System.Globalization.CultureInfo.InvariantCulture);
            if (config.LastStopNoted == start) return;
            config.LastStopNoted = start;
            try
            {
                config.Save(data.ConfigFile);
            }
            catch (IOException ex)
            {
                DiagnosticLog.Error("Could not save config.json", ex);
            }
            bool bg = TroubleLabel.Bulgarian;
            bubble.Say(new ActionReply(bg ? "Последния път компютърът спря внезапно, без да се изключи както трябва. Искаш ли да видя защо?"
                                          : "Last time, the PC stopped suddenly, without shutting down properly. Shall I look why?")
            {
                Options = [new ActionOption(bg ? "Да, виж защо" : "Yes, look why", new RestartHistoryCheck(bg))],
            });
            character.ShowNote(bg ? "компютърът спря внезапно" : "the PC stopped suddenly", TimeSpan.FromSeconds(15), character.OpenChat);
        }

        // Close while I play Riot games: every 2 seconds, a look at the names of running programs (nothing else).
        // Not while Settings is open, so ticking the box doesn't quit before it's saved.
        var riotWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        riotWatch.Tick += async (_, _) =>
        {
            if (health.Running && RiotGames.RunningProgram() is not null) health.Stop(); // whatever Settings say
            if (!config.QuitForRiotGames || settingsWindow is { IsLoaded: true }) return;
            if (RiotGames.RunningProgram() is not { } riot) return;
            riotWatch.Stop();
            health.Stop();
            DiagnosticLog.Info($"{riot} opened; {(config.GameNotices == "off" ? "quitting" : "restarting with notifications only")}");
            // A separately installed Ollama keeps running, but without our model in memory.
            using var unload = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await localModel.UnloadAsync(unload.Token);
            if (config.GameNotices == "off") Shutdown();
            else Restart(); // the new copy sees the Riot program and starts with notifications only
        };
        riotWatch.Start();

        // The model starts loading when the chat bubble opens, so it's ready by the time the question is typed;
        // between uses it leaves memory after the profile's keep-alive time.
        bubble.IsVisibleChanged += (_, _) =>
        {
            if (bubble.IsVisible && profile.LocalModel && !gaming) _ = WarmUpAsync();
        };

        // Once the model is on the graphics card, the graphics libraries this PC doesn't use can go (OllamaSpace).
        async Task WarmUpAsync()
        {
            await localModel.WarmUpAsync();
            if (config.OllamaEmbedded) await Task.Run(OllamaSpace.RemoveUnusedGpuLibraries);
        }

        // What each part uses, in the developer log every 10 minutes (and live in Settings > Performance).
        var logResources = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        logResources.Tick += async (_, _) =>
            DiagnosticLog.Info(ResourceMonitor.Describe(await resources.SampleAsync(voice?.SpeechModelLoaded == true, CancellationToken.None)));
        logResources.Start();

        // Weekly review: once a week, facts noticed in the activity log wait for Keep or Forget.
        var review = new ReviewSchedule(data.ReviewFile);
        void CheckReview(bool now = false)
        {
            DateTime today = DateTime.Today;
            if (review.Expire(today)) bubble.ExpireReview();
            if (bubble.HasOpenReview) return;

            IReadOnlyList<ReviewCandidate> candidates = review.StartIfDue(today, declined =>
                WeeklyReview.Propose(activity.Read(today.AddDays(-6), DateTime.Now), memory, declined), now);
            if (now && candidates.Count == 0)
                bubble.Say(Ui.T("Nothing to review yet. I need a few days of activity first (an app used 3+ hours on 3+ days, for example).", "Още няма какво да преглеждаме. Първо ми трябват няколко дни активност (например програма, ползвана поне 3 часа в поне 3 дни)."));
            bubble.ShowReview(candidates, (candidate, keptText) =>
            {
                if (keptText is not null) memory.Add(candidate.Kind, keptText, $"weekly review, {candidate.Evidence}");
                review.Decide(candidate, keptText is not null, DateTime.Today);
            });
        }
        CheckReview();
        reviewNow = () =>
        {
            character.ShowAgain();
            CheckReview(now: true);
            character.OpenChat();
        };

        // Every 6 hours: raw logs older than 7 days go (also at startup, above), and the review is checked.
        var purge = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        purge.Tick += (_, _) =>
        {
            Retention.Purge(data, Retention.RawLogs);
            CheckReview();
        };
        purge.Start();
    }

    // The character and the bubble stay out of the taskbar; the tray icon is how to find, hide or quit the app.
    // The tray menu is the same styled menu as the character's (Theme), not Windows Forms' own.
    System.Windows.Forms.NotifyIcon CreateTrayIcon(CharacterWindow character, string dataRoot)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        menu.Items.Add(TrayEntry(Ui.T("Show assistant", "Покажи асистента"), () => character.ShowAgain()));
        menu.Items.Add(TrayEntry(TroubleLabel.Text + "…", () => somethingWrong?.Invoke()));
        menu.Items.Add(TrayEntry(Ui.T("Settings…", "Настройки…"), () => openSettings?.Invoke()));
        menu.Items.Add(TrayEntry(Ui.T("Hide for 1 hour", "Скрий за 1 час"), () => character.HideFor(TimeSpan.FromHours(1))));
        menu.Items.Add(TrayEntry(Ui.T("Open data folder", "Отвори папката с данни"), () => Shell.OpenFolder(dataRoot)));
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(TrayEntry(Ui.T("Weekly review now", "Седмичен преглед сега"), () => reviewNow?.Invoke()));
        menu.Items.Add(TrayEntry(Ui.T("Run setup again", "Повтори първоначалната настройка"), RunSetupAgain));
        menu.Items.Add(TrayEntry(Ui.T("Check for updates", "Провери за обновяване"), async () =>
        {
            if (checkForUpdates is not null) await checkForUpdates();
        }));
        installItem = TrayEntry(Ui.T("Install update", "Инсталирай обновяването"), async () =>
        {
            if (installUpdate is not null) await installUpdate();
        });
        installItem.Visibility = Visibility.Collapsed;
        menu.Items.Add(installItem);
        menu.Items.Add(TrayEntry(Ui.Page("What's new"), () => openSettingsAt?.Invoke(SettingsWindow.WhatsNewPage)));
        updateItem = TrayEntry(Ui.T("Restart to update", "Рестартирай за обновяване"), RestartToUpdate);
        updateItem.Visibility = Visibility.Collapsed;
        menu.Items.Add(updateItem);
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(TrayEntry(Ui.T("Quit", "Изход"), Shutdown));

        var icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = Shell.TrayIcon(),
            Text = "Assistant",
            Visible = true,
        };
        icon.MouseUp += (_, e) =>
        {
            if (e.Button != System.Windows.Forms.MouseButtons.Right) return;
            // Brought to the front first, so a click anywhere else closes the menu.
            SetForegroundWindow(new WindowInteropHelper(character).EnsureHandle());
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
        };
        icon.DoubleClick += (_, _) =>
        {
            character.ShowAgain();
            character.OpenChat();
        };
        return icon;
    }

    static System.Windows.Controls.MenuItem TrayEntry(string header, Action action)
    {
        var item = new System.Windows.Controls.MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    DateTime lastErrorShown = DateTime.MinValue;

    void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        DiagnosticLog.Error("Unhandled exception", e.Exception);
        e.Handled = true;
        // At most one message a minute: an error inside a timer would otherwise bury the screen in boxes.
        if (DateTime.UtcNow - lastErrorShown < TimeSpan.FromMinutes(1)) return;
        lastErrorShown = DateTime.UtcNow;
        MessageBox.Show(
            Ui.T($"Something went wrong: {e.Exception.Message}\n\nDetails are in {DiagnosticLog.FolderPath}", $"Нещо се обърка: {e.Exception.Message}\n\nПодробностите са в {DiagnosticLog.FolderPath}"),
            "Assistant");
    }

    static async Task StartEmbeddedOllamaAsync(OllamaRuntime runtime)
    {
        try
        {
            await runtime.StartAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            DiagnosticLog.Error("The app's Ollama didn't start", ex);
        }
    }

    /// <summary>
    /// Wake word: loads its three small models (downloading them the first time) and starts listening for the phrase.
    /// The microphone is closed again while a game runs (game mode), while the PC is locked and while another app is
    /// recording (a call). A failure here leaves push-to-talk working as before.
    /// </summary>
    async Task StartWakeWordAsync(VoiceController controller, ChatBubbleWindow bubble, string folder, double threshold)
    {
        try
        {
            if (!OnnxWakeWord.IsDownloaded(folder))
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
                await OnnxWakeWord.EnsureDownloadedAsync(folder, http, CancellationToken.None);
            }
            OnnxWakeWord models = await Task.Run(() => OnnxWakeWord.Load(folder));
            models.Detector.Threshold = (float)Math.Clamp(threshold, 0.2, 0.9);
            var listener = new WakeListener(models.Detector);
            listener.TryStart();
            controller.UseWakeWord(listener, OnnxWakeWord.Phrase(folder));

            Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) =>
            {
                if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.SessionLogoff)
                    controller.HoldWake("locked", true);
                else if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.SessionLogon)
                    controller.HoldWake("locked", false);
            };

            // Every 5 seconds: did another program start recording (a call)? From Windows' list of audio sessions, and
            // only which programs, never sound. Whatever already had the microphone open when listening began (noise
            // removal, headset software) is "the usual" and doesn't count, or the wake word would never listen.
            HashSet<uint> usual = await Task.Run(MicInUse.ActiveApps);
            if (usual.Count > 0) DiagnosticLog.Info($"Wake word: {usual.Count} other program(s) keep the microphone open; not treated as a call");
            bool inCall = false;
            int ticks = 0;
            var callWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            callWatch.Tick += async (_, _) =>
            {
                HashSet<uint> active = await Task.Run(MicInUse.ActiveApps);
                usual.IntersectWith(active); // one of the usual closed the microphone: next time it opens, it counts
                bool now = active.Any(program => !usual.Contains(program));
                if (now != inCall)
                {
                    inCall = now;
                    DiagnosticLog.Info(now ? "Wake word paused: another app started using the microphone" : "Wake word listening again");
                    controller.HoldWake("call", now);
                }
                // Once a minute, for tuning: how loud it got and how close anything came to the phrase. Numbers only.
                if (++ticks % 12 == 0 && listener.IsListening)
                {
                    (double loudest, float closest, double gain) = listener.TakeStats();
                    DiagnosticLog.Info($"Wake word listening: loudest {loudest:0} of 32768 (turned up {gain:0.0}x), closest to the phrase {closest:0.00} (wakes at {models.Detector.Threshold:0.00})");
                }
            };
            callWatch.Start();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException
                                       or DllNotFoundException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
        {
            DiagnosticLog.Error("The wake word couldn't start", ex);
            bubble.Say(Ui.T("The wake word couldn't start (its small models may not have downloaded). Push-to-talk still works; " +
                            "I'll try the wake word again the next time I start.",
                            "Думата за събуждане не тръгна (може малките ѝ модели да не са се изтеглили). Говоренето с клавиш все още работи; " +
                            "ще опитам пак с думата за събуждане при следващото стартиране."));
        }
    }

    /// <summary>Installs a downloaded update now: closes everything cleanly, then Velopack restarts the new version.</summary>
    void RestartToUpdate()
    {
        // Nothing to install: closing everything down would leave the app running without voice, Ollama or tray icon.
        if (updater?.HasPendingUpdate != true) return;
        tracker?.Flush(DateTime.Now);
        tracker = null;
        voice?.Dispose();
        voice = null;
        ollamaRuntime?.Stop();
        if (tray is not null) tray.Visible = false;
        singleInstance?.ReleaseMutex();
        singleInstance?.Dispose();
        singleInstance = null;
        DiagnosticLog.Info("Restarting to install an update");
        updater?.RestartToUpdate();
    }

    /// <summary>
    /// Settings > "Delete all my data": removes Documents\Assistant (memory, logs, settings) and closes the app.
    /// The next start begins fresh, with the setup wizard.
    /// </summary>
    void DeleteAllData(string root)
    {
        if (tracker is not null) tracker.Enabled = false;
        tracker = null; // nothing may be written while the folder goes
        try
        {
            Directory.Delete(root, recursive: true);
            DiagnosticLog.Info("All user data deleted");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Some user data couldn't be deleted", ex);
            MessageBox.Show(Ui.T($"Some files couldn't be deleted (one may be open in another program). You can delete what's left in {root} by hand.", $"Някои файлове не можаха да се изтрият (може някой да е отворен в друга програма). Останалото в {root} можеш да изтриеш на ръка."), "Assistant");
        }
        Shutdown();
    }

    // The wizard runs at the next start; restarting also picks up a new model or Ollama.
    void RunSetupAgain()
    {
        if (appConfig is null) return;
        appConfig.SetupDone = false;
        try
        {
            appConfig.Save(configFile);
        }
        catch (IOException ex)
        {
            DiagnosticLog.Error("Could not save config.json", ex);
            return;
        }
        Restart();
    }

    /// <summary>
    /// While League or Valorant is open: only new chat messages and finished downloads, told the way Settings
    /// say (the character peeking in, the voice, or both). Nothing else of the assistant starts: no chat, file search,
    /// screen pictures, clipboard, keys, microphone, activity log or local model, and Riot's programs aren't touched.
    /// When the game closes (the Riot Client may stay in the tray), the app restarts as usual.
    /// </summary>
    void StartNotificationsOnly(AppConfig config, DataFolder data)
    {
        var character = new CharacterWindow(new CharacterMood(), null, new CharacterPacks(data.CharactersFolder),
                                            Path.Combine(data.Root, "placement.json"), data.Root, Shutdown);
        MainWindow = character;
        character.ApplyAppearance(config.Appearance);
        character.SetGameMode(true); // out of sight, only peeking in
        var piper = new PiperInstall(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Assistant", "piper"));
        testSpeaker = new Speaker(config.VoiceName, config.VoiceRate, piper);

        void Tell(string text)
        {
            DiagnosticLog.Info($"Telling during a Riot game: {config.GameNotices}");
            if (config.GameNotices is "both" or "peek") character.Peek(text, fromLeft: config.PeekSide == "left");
            if (config.GameNotices is "both" or "voice") testSpeaker.Speak(text);
        }

        // Windows notifications (most apps hold theirs back during a game, but some still send them).
        var notices = new WindowsNotices();
        var noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        bool checking = false;
        noticeTimer.Tick += async (_, _) =>
        {
            if (checking) return;
            checking = true;
            IReadOnlyList<Assistant.Core.Notifications.Notice> fresh = await notices.CheckForNewAsync();
            checking = false;
            List<Assistant.Core.Notifications.Notice> worth = fresh.Where(Assistant.Core.Notifications.NotificationAnswers.WorthInGame).ToList();
            if (worth.Count > 0)
                Tell(Assistant.Core.Notifications.NotificationAnswers.Announcement(worth[0]) + (worth.Count > 1 ? $" (+{worth.Count - 1})" : ""));
        };
        noticeTimer.Start();

        // Chat apps' taskbar flashes (Discord, Viber…), the way messages show up during a game.
        var flashes = new TaskbarFlashes(character);
        flashes.ChatFlashed += app => Tell(Ui.T($"You've got a new message on {app}.", $"Имаш ново съобщение в {app}."));

        // Finished downloads: only new names in Downloads.
        if (WindowsActions.DownloadsFolder is { } downloads && Directory.Exists(downloads))
        {
            var watcher = new FileSystemWatcher(downloads) { NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
            DateTime lastDownload = DateTime.MinValue;
            watcher.Renamed += (_, e) => character.Dispatcher.InvokeAsync(() =>
            {
                if (e.Name is not { } name || name.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return;
                if (DateTime.UtcNow - lastDownload < TimeSpan.FromSeconds(10)) return;
                lastDownload = DateTime.UtcNow;
                Tell(Ui.T($"Download finished: {(name.Length > 24 ? name[..21] + "…" : name)}", $"Изтеглянето приключи: {(name.Length > 24 ? name[..21] + "…" : name)}"));
            });
            Exit += (_, _) => watcher.Dispose();
        }

        // A tray icon, to see what's going on and to quit.
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(Ui.T("Quit", "Изход"), null, (_, _) => Shutdown());
        tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = Shell.TrayIcon(),
            Text = Ui.T("Assistant: notifications only (League or Valorant is open)", "Асистент: само известия (отворен е League или Valorant)"),
            Visible = true,
            ContextMenuStrip = menu,
        };

        // Back to the whole assistant when the game closes: a look at the names of running programs (nothing else).
        var riotWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        riotWatch.Tick += (_, _) =>
        {
            if (RiotGames.RunningProgram() is not null) return;
            riotWatch.Stop();
            DiagnosticLog.Info("Riot closed; restarting as usual");
            Restart();
        };
        riotWatch.Start();
    }

    /// <summary>Starts a fresh copy of the app and closes this one (for settings that apply on restart).</summary>
    void Restart()
    {
        // Let go of the single-instance lock first, or the new copy would think one is already running.
        singleInstance?.ReleaseMutex();
        singleInstance?.Dispose();
        singleInstance = null;
        DiagnosticLog.Info("Restarting for new settings");
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // No new copy: this one keeps running, so it takes the lock back (a later start must still see it).
            DiagnosticLog.Error("Restarting failed", ex);
            singleInstance = new Mutex(true, @"Local\Assistant.SingleInstance", out _);
            MessageBox.Show(Ui.T("The assistant couldn't restart itself. Quit it and start it again for the new settings.", "Асистентът не успя да се рестартира сам. Затвори го и го пусни пак, за да влязат новите настройки."), "Assistant");
            return;
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tracker?.Flush(DateTime.Now); // write the window in progress
        voice?.Dispose();
        testSpeaker?.Dispose();
        ollamaRuntime?.Stop();

        // Without this, a dead icon lingers in the tray until the mouse passes over it.
        if (tray is not null)
        {
            tray.Visible = false;
            tray.Dispose();
        }
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
