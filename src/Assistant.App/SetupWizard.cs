using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Assistant.Core;
using Assistant.Core.Search;
using Assistant.Core.Setup;
using Assistant.Core.Storage;
using Assistant.Core.Voice;

namespace Assistant.App;

/// <summary>
/// The first-run wizard (setup plan, part 2): privacy in plain words, the local brain (hardware check,
/// Ollama and the model, downloaded with progress bars), optional file search and voice, an optional free
/// cloud key with Groq recommended, and done. Everything it changes lands in config.json; closing it early
/// keeps what was done and shows the wizard again next time. "Run setup again" in the tray reopens it.
/// </summary>
public sealed class SetupWizard : Window
{
    // One line per model in the list: its name, download size, and whether it fits this PC.
    public sealed record ModelLine(string Name, string Label);

    readonly AppConfig config;
    readonly string configPath;
    readonly OllamaRuntime runtime;
    readonly string speechModels;
    readonly PiperInstall piper;
    readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan }; // multi-GB downloads
    readonly CancellationTokenSource cancel = new();
    HardwarePlan plan = HardwareCheck.Detect();

    readonly ContentControl page = new();
    readonly StackPanel steps = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 18, 24, 4) };
    static string[] StepNames => [Ui.T("Welcome", "Начало"), Ui.T("Brain", "Мозък"), Ui.T("Files and voice", "Файлове и глас"),
                                  Ui.T("Cloud chat", "Облачен чат"), Ui.T("Done", "Готово")];
    readonly Button back = new() { Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
    readonly Button next = new() { Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
    readonly List<Func<UIElement>> pages;
    int index;
    bool busy;
    bool brainReady;
    int existingCheck; // the newest CheckExistingAsync: an older one that finishes late is ignored

    public SetupWizard(AppConfig config, string configPath, OllamaRuntime runtime, string speechModels, PiperInstall piper)
    {
        this.piper = piper;
        this.config = config;
        this.configPath = configPath;
        this.runtime = runtime;
        this.speechModels = speechModels;

        Icon = Shell.WindowIcon;
        Width = 660;
        Height = 600;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontSize = 13;
        FontFamily = Theme.UiFont;
        SetResourceReference(BackgroundProperty, "Paper");
        SetResourceReference(ForegroundProperty, "Ink");
        next.Style = (Style)FindResource("Primary");
        next.Padding = new Thickness(18, 4, 18, 4);
        Topmost = false;

        pages = [Welcome, Brain, Extras, Cloud, Done];

        back.Click += (_, _) => Go(index - 1);
        next.Click += (_, _) =>
        {
            if (index == pages.Count - 1) Finish();
            else Go(index + 1);
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 10, 24, 14) };
        buttons.Children.Add(back);
        buttons.Children.Add(next);
        var bar = new Border { Child = buttons, BorderThickness = new Thickness(0, 1, 0, 0) };
        bar.SetResourceReference(Border.BorderBrushProperty, "Line");

        var root = new DockPanel();
        DockPanel.SetDock(steps, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(steps);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = page, Padding = new Thickness(24, 16, 24, 8), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        Closing += (_, e) =>
        {
            if (busy && MessageBox.Show(this, Ui.T("A download is still running. Stop it and close setup?", "Още тече изтегляне. Да го спра ли и да затворя настройката?"), "Assistant",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            cancel.Cancel();
            Save(); // keep whatever was set up so far
        };

        Go(0);
    }

    void Go(int target)
    {
        index = Math.Clamp(target, 0, pages.Count - 1);
        Title = Ui.T("Set up your assistant", "Настройване на асистента");
        back.Content = Ui.T("Back", "Назад");
        page.Content = pages[index]();
        ShowSteps();
        back.IsEnabled = index > 0 && !busy;
        next.Content = index == pages.Count - 1 ? Ui.T("Start the assistant", "Стартирай асистента") : Ui.T("Next", "Напред");
        next.IsEnabled = !busy && (index != 1 || brainReady);
    }

    // ---- 1. Welcome and privacy ------------------------------------------------------------------

    UIElement Welcome()
    {
        var panel = NewPage();
        var languages = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        foreach ((string code, string name) in new[] { ("en", "English"), ("bg", "Български") })
        {
            var option = new RadioButton { GroupName = "language", Content = name, IsChecked = Ui.Bulgarian == (code == "bg"), Margin = new Thickness(0, 0, 18, 0) };
            option.Checked += (_, _) => UseLanguage(code);
            languages.Children.Add(option);
        }
        panel.Children.Add(languages);
        panel.Children.Add(PageTitle(Ui.T("Hi! Let's get your assistant ready.", "Здрасти! Хайде да подготвим асистента ти.")));
        panel.Children.Add(Text(Ui.T("It takes a few minutes, mostly downloading. First, what it does and what stays private:", "Отнема няколко минути, най-вече за изтегляне. Първо: какво прави и какво остава само при теб:")));
        panel.Children.Add(Bullet(Ui.T("Everything it learns is kept in Documents\\Assistant as plain files you can open, edit or delete.", "Всичко, което научава, се пази в Documents\\Assistant като обикновени файлове, които можеш да отваряш, редактираш и триеш.")));
        panel.Children.Add(Bullet(Ui.T("It can note which apps and windows you use, kept for 7 days and never sent anywhere. " +
                                  "Password managers and private browsing windows are never noted (exclusions.json).", "Може да отбелязва кои приложения и прозорци ползваш. Пази се 7 дни и не се изпраща никъде. " +
                                       "Мениджърите на пароли и поверителните прозорци на браузъра не се отбелязват (exclusions.json).")));
        panel.Children.Add(Bullet(Ui.T("Your files, memory, activity and screenshots never leave this computer. Plain chat goes to a free " +
                                  "cloud model only if you connect one on step 4, and everything sent is logged in the sent folder.", "Файловете, паметта, активността и снимките на екрана ти никога не напускат този компютър. Само обикновеният разговор " +
                                       "отива към безплатен облачен модел, ако свържеш такъв на стъпка 4, а всичко изпратено се записва в папката „sent“.")));
        panel.Children.Add(Bullet(Ui.T("The microphone is used only while you hold the talk keys, and audio is never saved.", "Микрофонът се използва само докато държиш клавишите за говорене, а звукът не се записва.")));
        panel.Children.Add(Check(Ui.T("Note which apps I use (activity log). You can turn this off any time in Settings.", "Отбелязвай кои приложения ползвам (дневник на активността). Можеш да го изключиш по всяко време от настройките."),
            config.ActivityLogging, value => config.ActivityLogging = value));
        return panel;
    }

    // Everything already built holds the old language: the hardware summary and the page are made again.
    void UseLanguage(string language)
    {
        config.InterfaceLanguage = language;
        Ui.Use(language);
        plan = HardwareCheck.Detect();
        Save();
        Go(index);
    }

    // ---- 2. The local brain ----------------------------------------------------------------------

    UIElement Brain()
    {
        var panel = NewPage();
        panel.Children.Add(PageTitle(Ui.T("The assistant's brain", "Мозъкът на асистента")));
        panel.Children.Add(Text(plan.Summary));

        // How heavy it may be: Lite needs no model at all, so this page has nothing to download then.
        PerformanceProfile recommended = PerformanceProfile.Recommend(plan);
        if (!config.SetupDone) config.Performance = recommended.Id;
        var modelPart = new StackPanel();
        var profiles = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        foreach (PerformanceProfile profile in PerformanceProfile.All)
        {
            var option = new RadioButton
            {
                GroupName = "performance",
                Tag = profile,
                IsChecked = config.Performance == profile.Id,
                Margin = new Thickness(0, 3, 0, 3),
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Inlines =
                    {
                        new Run(profile.Label + (profile == recommended ? Ui.T(" (recommended for this PC)", " (препоръчано за този компютър)") : "")) { FontWeight = FontWeights.SemiBold },
                        new Run(": " + profile.Summary),
                    },
                },
            };
            profiles.Children.Add(option);
        }
        panel.Children.Add(Heading(Ui.T("How heavy may it be?", "Колко да натоварва компютъра?")));
        panel.Children.Add(profiles);
        panel.Children.Add(modelPart);

        List<ModelLine> lines = ModelCatalog.All.Select(info => new ModelLine(info.Name,
            $"{info.Name}  ·  {info.DownloadGb:0.0} {Ui.T("GB", "GB")}"
            + (info.Name == plan.Model ? Ui.T("  ·  recommended", "  ·  препоръчан")
               : info.Name == plan.TryModel ? Ui.T("  ·  may fit, slower", "  ·  може да стане, но по-бавно")
               : info.FitsVramGb > (plan.Gpu?.VramGb ?? 0) ? Ui.T("  ·  too big for this PC", "  ·  твърде голям за този компютър") : ""))).ToList();
        string startWith = ModelCatalog.Find(config.Model) is not null && config.SetupDone ? config.Model : plan.Model;
        var model = new ComboBox
        {
            MinWidth = 280,
            ItemsSource = lines,
            DisplayMemberPath = nameof(ModelLine.Label),
            SelectedValuePath = nameof(ModelLine.Name),
            SelectedValue = startWith,
        };
        modelPart.Children.Add(Heading(Ui.T("The local model", "Локалният модел")));
        modelPart.Children.Add(Labeled(Ui.T("Model", "Модел"), model));
        // Why (not) the one picked: a model too big for the card would make the whole PC crawl.
        var advice = Hint("");
        void Advise() => advice.Text = ModelCatalog.Find(model.SelectedValue as string ?? "") is { } chosen ? ModelCatalog.Advice(chosen, plan) : "";
        model.SelectionChanged += (_, _) => Advise();
        Advise();
        modelPart.Children.Add(advice);

        var useExisting = new CheckBox
        {
            Content = new TextBlock { Text = Ui.T("Use the Ollama already installed on this PC (no second copy to download)", "Използвай вече инсталираната на компютъра Ollama (без да изтегляш второ копие)"), TextWrapping = TextWrapping.Wrap },
            IsChecked = !config.OllamaEmbedded,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 0),
        };
        modelPart.Children.Add(useExisting);

        var status = Text("");
        var bar = new ProgressBar { Height = 8, Margin = new Thickness(0, 8, 0, 4), Visibility = Visibility.Collapsed };
        var setUp = new Button { Content = Ui.T("Download and set up", "Изтегли и настрой"), Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        modelPart.Children.Add(setUp);
        modelPart.Children.Add(bar);
        modelPart.Children.Add(status);

        // Lite: nothing to set up here. Otherwise: is there already an Ollama with this model? Then the step is done.
        void ShowModelPart()
        {
            bool lite = !PerformanceProfile.For(config.Performance).LocalModel;
            modelPart.Visibility = lite ? Visibility.Collapsed : Visibility.Visible;
            if (lite)
            {
                brainReady = true;
                next.IsEnabled = !busy;
            }
            else if (!brainReady || status.Text.Length == 0)
            {
                brainReady = false;
                next.IsEnabled = false;
                _ = CheckExistingAsync();
            }
        }
        ShowModelPart();

        // Wired up only now: ShowModelPart uses the controls created above.
        foreach (RadioButton option in profiles.Children.OfType<RadioButton>())
        {
            option.Checked += (_, _) =>
            {
                config.Performance = ((PerformanceProfile)option.Tag).Id;
                ShowModelPart();
            };
        }

        async Task CheckExistingAsync()
        {
            int check = ++existingCheck;
            bool installed = await OllamaRuntime.IsAnsweringAsync(http, OllamaRuntime.UsualUrl, cancel.Token);
            if (installed) useExisting.Visibility = Visibility.Visible;
            else useExisting.IsChecked = false;

            Uri url = useExisting.IsChecked == true ? OllamaRuntime.UsualUrl : OllamaRuntime.EmbeddedUrl;
            if (await OllamaRuntime.IsAnsweringAsync(http, url, cancel.Token)
                && OllamaRuntime.HasModel(await OllamaRuntime.ModelsAsync(http, url, cancel.Token), (string)model.SelectedValue))
            {
                if (check != existingCheck) return; // the model or Ollama changed meanwhile: a newer check answers
                Ready(url, (string)model.SelectedValue);
                status.Text = Ui.T($"✓ Ready: {model.SelectedValue} is already downloaded.", $"✓ Готово: {model.SelectedValue} вече е изтеглен.");
                setUp.Content = Ui.T("Check again", "Провери пак");
            }
        }

        setUp.Click += async (_, _) =>
        {
            string chosen = (string)model.SelectedValue;
            bool existing = useExisting.IsChecked == true;
            Uri url = existing ? OllamaRuntime.UsualUrl : OllamaRuntime.EmbeddedUrl;
            SetBusy(true);
            bar.Visibility = Visibility.Visible;
            var progress = new Progress<SetupProgress>(p => Show(p, bar, status));
            try
            {
                if (!existing)
                {
                    if (!OllamaRuntime.IsInstalled) await runtime.InstallAsync(plan.NeedsRocm, progress, cancel.Token);
                    status.Text = Ui.T("Starting Ollama...", "Стартирам Ollama...");
                    await runtime.StartAsync(cancel.Token);
                }
                if (!OllamaRuntime.HasModel(await OllamaRuntime.ModelsAsync(http, url, cancel.Token), chosen))
                    await OllamaRuntime.PullAsync(http, url, chosen, progress, cancel.Token);

                Ready(url, chosen);
                bar.Value = bar.Maximum;
                status.Text = Ui.T($"✓ Ready: {chosen} is set up.", $"✓ Готово: {chosen} е настроен.");
            }
            catch (OperationCanceledException)
            {
                status.Text = Ui.T("Stopped.", "Спряно.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException
                                           or TimeoutException or InvalidDataException or UnauthorizedAccessException)
            {
                status.Text = Ui.T($"Something went wrong: {ex.Message}\nCheck the internet connection and press the button again.", $"Нещо се обърка: {ex.Message}\nПровери интернет връзката и натисни бутона отново.");
            }
            finally
            {
                SetBusy(false);
            }
        };

        // A different model or Ollama: check again whether it's already there.
        void Changed()
        {
            brainReady = false;
            status.Text = "";
            setUp.Content = Ui.T("Download and set up", "Изтегли и настрой");
            next.IsEnabled = false;
            _ = CheckExistingAsync();
        }
        model.SelectionChanged += (_, _) => Changed();
        useExisting.Click += (_, _) => Changed();

        modelPart.Children.Add(Hint(Ui.T("The sizes are the download; the app's own Ollama (when needed) is about 2 GB more; after the " +
                                    "first answer on the graphics card, the parts made for other graphics cards are removed (usually " +
                                    "0.7–1.2 GB). The app's copies live in its own folder, so uninstalling removes them.", "Размерите са на изтеглянето; собствената Ollama на приложението (ако трябва) е още около 2 GB. След първия отговор " +
                                    "с видеокартата частите за други видеокарти се премахват (обикновено 0,7–1,2 GB). Копията на " +
                                    "приложението са в негова папка, така че деинсталирането ги изтрива.")));
        return panel;
    }

    void Ready(Uri url, string model)
    {
        brainReady = true;
        config.OllamaEmbedded = url == OllamaRuntime.EmbeddedUrl;
        config.OllamaUrl = url.ToString();
        config.Model = model;
        next.IsEnabled = !busy;
    }

    // ---- 3. File search and voice ----------------------------------------------------------------

    UIElement Extras()
    {
        var panel = NewPage();
        panel.Children.Add(PageTitle(Ui.T("Finding files and talking", "Търсене на файлове и говорене")));

        panel.Children.Add(Heading(Ui.T("File search", "Търсене на файлове")));
        bool everything = new EverythingSearch().IsAvailable(out _);
        if (everything)
        {
            panel.Children.Add(Text(Ui.T("✓ Everything is installed and running, so file search is instant.", "✓ Everything е инсталиран и работи, така че търсенето на файлове е мигновено.")));
        }
        else
        {
            panel.Children.Add(Text(Ui.T("Everything (free, from voidtools) finds any file on your drives instantly. Without it, " +
                                    "Windows Search is used, which only knows your own folders (Desktop, Documents, Downloads...).", "Everything (безплатен, от voidtools) намира мигновено всеки файл на дисковете ти. Без него се ползва " +
                                         "Windows Search, който познава само твоите папки (Работен плот, Документи, Изтегляния...).")));
            var status = Text("");
            var bar = new ProgressBar { Height = 8, Margin = new Thickness(0, 6, 0, 4), Visibility = Visibility.Collapsed };
            var install = new Button { Content = Ui.T("Install Everything (recommended)", "Инсталирай Everything (препоръчително)"), Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left };
            install.Click += async (_, _) =>
            {
                SetBusy(true);
                bar.Visibility = Visibility.Visible;
                try
                {
                    bool done = await EverythingSetup.InstallAsync(http, new Progress<SetupProgress>(p => Show(p, bar, status)), cancel.Token);
                    status.Text = done && new EverythingSearch().IsAvailable(out _)
                        ? Ui.T("✓ Everything is installed and running.", "✓ Everything е инсталиран и работи.")
                        : Ui.T("Everything isn't running yet. You can install it later; Windows Search is used until then.", "Everything още не работи. Можеш да го инсталираш по-късно; дотогава се ползва Windows Search.");
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
                {
                    status.Text = Ui.T("The download didn't work. Windows Search will be used for now.", "Изтеглянето не стана. Засега ще се ползва Windows Search.");
                }
                finally
                {
                    bar.Visibility = Visibility.Collapsed;
                    SetBusy(false);
                }
            };
            panel.Children.Add(install);
            panel.Children.Add(bar);
            panel.Children.Add(status);
        }

        panel.Children.Add(Heading(Ui.T("Voice", "Глас")));
        panel.Children.Add(Check(Ui.T($"Push-to-talk: hold {config.PushToTalkKey} and talk; replies to spoken questions are read aloud.", $"Говорене с клавиш: задръж {config.PushToTalkKey} и говори; отговорите на изречените въпроси се четат на глас."),
            config.VoiceEnabled, value => config.VoiceEnabled = value));
        var speech = new SpeechToText(speechModels, PerformanceProfile.For(config.Performance).SpeechModel);
        if (speech.IsModelDownloaded)
        {
            panel.Children.Add(Text(Ui.T("✓ The speech model is downloaded.", "✓ Гласовият модел е изтеглен.")));
            speech.Dispose();
        }
        else
        {
            var voiceStatus = Text(Ui.T($"The speech model (about {speech.DownloadMegabytes} MB) downloads the first time you talk, or now:", $"Моделът за разпознаване на реч (около {speech.DownloadMegabytes} MB) се изтегля, когато проговориш за пръв път, или сега:"));
            var download = new Button { Content = Ui.T("Download it now", "Изтегли го сега"), Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left };
            var bar = new ProgressBar { Height = 8, IsIndeterminate = true, Margin = new Thickness(0, 6, 0, 4), Visibility = Visibility.Collapsed };
            download.Click += async (_, _) =>
            {
                SetBusy(true);
                bar.Visibility = Visibility.Visible;
                try
                {
                    await speech.EnsureModelAsync(cancel.Token);
                    voiceStatus.Text = Ui.T("✓ The speech model is downloaded.", "✓ Гласовият модел е изтеглен.");
                    download.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
                {
                    voiceStatus.Text = Ui.T("The download didn't work. It will be tried again the first time you talk.", "Изтеглянето не стана. Ще опитам пак, когато проговориш за пръв път.");
                }
                finally
                {
                    bar.Visibility = Visibility.Collapsed;
                    SetBusy(false);
                }
            };
            panel.Children.Add(voiceStatus);
            panel.Children.Add(download);
            panel.Children.Add(bar);
        }

        panel.Children.Add(Text(Ui.T("The voice that reads replies aloud. The natural ones sound much more human (a one-time download):", "Гласът, който чете отговорите. Естествените звучат много по-човешки (изтеглят се еднократно):")));
        panel.Children.Add(new VoicePicker(piper, config.VoiceName, setting => config.VoiceName = setting, SetBusy));
        return panel;
    }

    // ---- 4. Optional cloud chat ------------------------------------------------------------------

    UIElement Cloud()
    {
        var panel = NewPage();
        panel.Children.Add(PageTitle(Ui.T("Smarter chat (optional, free)", "По-умен разговор (по желание, безплатно)")));
        panel.Children.Add(Text(Ui.T("The small local model is good at finding things, less so at conversation. A free cloud model can " +
                                "answer plain chat instead. Files, memory, activity and screenshots still never leave this computer. " +
                                "Skip this and everything stays local.", "Малкият локален модел се справя добре с търсенето, но не толкова с разговорите. Вместо него на обикновения " +
                                     "разговор може да отговаря безплатен облачен модел. Файловете, паметта, активността и снимките на екрана пак не напускат " +
                                     "този компютър. Ако пропуснеш това, всичко остава локално.")));

        panel.Children.Add(Heading(Ui.T("Groq (recommended: the most free use)", "Groq (препоръчително: най-щедър безплатен лимит)")));
        var steps = Text(Ui.T("1. Sign up at ", "1. Регистрирай се в "));
        steps.Inlines.Add(Link("console.groq.com", "https://console.groq.com/keys"));
        steps.Inlines.Add(new Run(Ui.T(" (it asks for a phone number to verify).\n2. Open API Keys and press Create API Key.\n3. Copy the key and paste it here:", " (иска телефонен номер за потвърждение).\n2. Отвори API Keys и натисни Create API Key.\n3. Копирай ключа и го постави тук:")));
        panel.Children.Add(steps);
        panel.Children.Add(KeyRow(config.GroqApiKey, value => config.GroqApiKey = value, new Uri("https://api.groq.com/openai/v1/models")));

        panel.Children.Add(Heading(Ui.T("Or OpenRouter (no phone needed, about 50 free messages a day)", "Или OpenRouter (без телефон, около 50 безплатни съобщения на ден)")));
        var alt = Text(Ui.T("Sign up at ", "Регистрирай се в "));
        alt.Inlines.Add(Link("openrouter.ai", "https://openrouter.ai/settings/keys"));
        alt.Inlines.Add(new Run(Ui.T(", create a key under Keys, and paste it here:", ", създай ключ в Keys и го постави тук:")));
        panel.Children.Add(alt);
        panel.Children.Add(KeyRow(config.OpenRouterApiKey, value => config.OpenRouterApiKey = value, new Uri("https://openrouter.ai/api/v1/key")));

        panel.Children.Add(Hint(Ui.T("Keys are saved encrypted for your Windows account, in config.json on this computer only. " +
                                "You can add or change them later in Settings.", "Ключовете се пазят шифровани за твоя акаунт в Windows, само в config.json на този компютър. " +
                                     "По-късно можеш да ги добавиш или смениш от настройките.")));
        return panel;
    }

    UIElement KeyRow(string value, Action<string> set, Uri check)
    {
        var box = new PasswordBox { Width = 330, Password = value };
        var result = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var test = new Button { Content = Ui.T("Check", "Провери"), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
        box.PasswordChanged += (_, _) =>
        {
            set(box.Password.Trim());
            result.Text = "";
        };
        test.Click += async (_, _) =>
        {
            if (box.Password.Trim().Length == 0) return;
            result.Text = Ui.T("Checking...", "Проверявам...");
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, check);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", box.Password.Trim());
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                using HttpResponseMessage response = await http.SendAsync(request, timeout.Token);
                result.Text = response.IsSuccessStatusCode ? Ui.T("✓ Works", "✓ Работи") : Ui.T($"✗ Not accepted ({(int)response.StatusCode})", $"✗ Не е приет ({(int)response.StatusCode})");
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                result.Text = Ui.T("✗ No connection", "✗ Няма връзка");
            }
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
        row.Children.Add(box);
        row.Children.Add(test);
        row.Children.Add(result);
        return row;
    }

    // ---- 5. Done ---------------------------------------------------------------------------------

    UIElement Done()
    {
        var panel = NewPage();
        panel.Children.Add(PageTitle(Ui.T("All set!", "Всичко е готово!")));
        bool cloudConnected = config.GroqApiKey.Length > 0 || config.OpenRouterApiKey.Length > 0;
        panel.Children.Add(Text(!PerformanceProfile.For(config.Performance).LocalModel
            ? Ui.T("The assistant runs in Lite mode: no local model. It answers direct requests itself", "Асистентът работи в режим Lite, без локален модел. На преките заявки отговаря сам") +
              (cloudConnected ? Ui.T(", and the free cloud chat handles conversation.", ", а разговорите поема безплатният облачен чат.") : Ui.T($". Connect the free cloud chat ({Ui.Path("Privacy and cloud")}) for conversation.", $". За разговори свържи безплатния облачен чат ({Ui.Path("Privacy and cloud")})."))
            : brainReady
                ? Ui.T($"The assistant runs on {config.Model}", $"Асистентът работи с {config.Model}") + (cloudConnected ? Ui.T(", with free cloud chat connected.", " и със свързан безплатен облачен чат.") : Ui.T(", fully on this computer.", " изцяло на този компютър."))
                : Ui.T("The brain isn't set up yet, so chat won't work until it is. You can run setup again from the tray menu.", "Мозъкът още не е настроен, така че чатът няма да работи дотогава. Можеш да избереш „Повтори първоначалната настройка“ от менюто на иконата до часовника.")));
        panel.Children.Add(Heading(Ui.T("Getting started", "Първи стъпки")));
        panel.Children.Add(Bullet(Ui.T("Click the character to chat, for example \"where's my CV?\" or \"what was I working on today?\".", "Щракни върху героя, за да си пишете, например „къде ми е CV-то?“ или „какво правих днес?“.")));
        if (config.VoiceEnabled) panel.Children.Add(Bullet(Ui.T($"Hold {config.PushToTalkKey} to talk to it.", $"Задръж {config.PushToTalkKey}, за да му говориш.")));
        panel.Children.Add(Bullet(Ui.T("Drag it anywhere. Right-click it for Settings: colors, size, voice and more.", "Влачи го, където искаш. С десен бутон върху него отваряш настройките: цветове, размер, глас и още.")));
        panel.Children.Add(Bullet(Ui.T("Say \"remember that…\" to teach it something, and \"flip a coin\" or \"set a timer for 5 minutes\" for quick help.", "Кажи „запомни, че…“, за да го научиш на нещо, или „хвърли монета“ и „пусни таймер за 5 минути“ за бърза помощ.")));
        panel.Children.Add(Bullet(Ui.T("The tray icon (near the clock) has Settings, Run setup again and Quit.", "От менюто на иконата до часовника отваряш „Настройки…“, „Повтори първоначалната настройка“ или „Изход“.")));
        return panel;
    }

    void Finish()
    {
        config.SetupDone = true;
        Save();
        DialogResult = true; // closes the wizard
    }

    void Save()
    {
        try
        {
            config.Save(configPath);
        }
        catch (IOException ex)
        {
            MessageBox.Show(this, Ui.T($"Couldn't save config.json: {ex.Message}", $"config.json не можа да се запази: {ex.Message}"), "Assistant");
        }
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    void SetBusy(bool value)
    {
        busy = value;
        back.IsEnabled = index > 0 && !busy;
        next.IsEnabled = !busy && (index != 1 || brainReady);
    }

    static void Show(SetupProgress progress, ProgressBar bar, TextBlock status)
    {
        if (progress.Fraction is { } fraction)
        {
            bar.IsIndeterminate = false;
            bar.Maximum = 1;
            bar.Value = fraction;
            status.Text = Ui.T($"{progress.Stage}: {Megabytes(progress.Done)} of {Megabytes(progress.Total)}", $"{progress.Stage}: {Megabytes(progress.Done)} от {Megabytes(progress.Total)}");
        }
        else
        {
            bar.IsIndeterminate = true;
            status.Text = progress.Stage + "...";
        }
    }

    static string Megabytes(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} {Ui.T("GB", "GB")}" : $"{bytes / (1 << 20)} {Ui.T("MB", "MB")}";

    // The five steps across the top: done ones ticked, the current one in the accent color.
    void ShowSteps()
    {
        steps.Children.Clear();
        for (int i = 0; i < StepNames.Length; i++)
        {
            bool done = i < index, current = i == index;
            var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1.5) };
            dot.SetResourceReference(Border.BorderBrushProperty, done || current ? "Accent" : "Line");
            dot.SetResourceReference(Border.BackgroundProperty, done ? "Accent" : current ? "AccentTint" : "Paper");
            var mark = new TextBlock
            {
                Text = done ? "\uE73E" : (i + 1).ToString(),
                FontFamily = done ? (System.Windows.Media.FontFamily)FindResource("IconFont") : this.FontFamily,
                FontSize = done ? 10 : 11.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            mark.SetResourceReference(TextBlock.ForegroundProperty, done ? "OnAccent" : current ? "AccentInk" : "Muted");
            dot.Child = mark;

            var name = new TextBlock { Text = StepNames[i], Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                                       FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal };
            name.SetResourceReference(TextBlock.ForegroundProperty, current ? "Ink" : "Muted");

            var step = new StackPanel { Orientation = Orientation.Horizontal };
            step.Children.Add(dot);
            step.Children.Add(name);
            steps.Children.Add(step);
            if (i < StepNames.Length - 1)
            {
                var line = new Border { Width = 14, Height = 1.5, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                line.SetResourceReference(Border.BackgroundProperty, done ? "Accent" : "Line");
                steps.Children.Add(line);
            }
        }
    }

    static StackPanel NewPage() => new();

    static TextBlock PageTitle(string text) => new() { Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };

    static TextBlock Heading(string text) => new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) };

    static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };

    static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 12, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return hint;
    }

    static TextBlock Bullet(string text) => new() { Text = "•  " + text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 2, 0, 4) };

    static UIElement Labeled(string label, UIElement control)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(new TextBlock { Text = label, Width = 70, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(control);
        return row;
    }

    static CheckBox Check(string text, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, Margin = new Thickness(0, 10, 0, 4) };
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }

    static Hyperlink Link(string text, string url)
    {
        var link = new Hyperlink(new Run(text)) { NavigateUri = new Uri(url) };
        link.RequestNavigate += (_, e) =>
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        };
        return link;
    }
}
