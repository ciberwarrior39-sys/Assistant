using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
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
    readonly HardwarePlan plan = HardwareCheck.Detect();

    readonly ContentControl page = new();
    readonly StackPanel steps = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 18, 24, 4) };
    static readonly string[] StepNames = ["Welcome", "Brain", "Files and voice", "Cloud chat", "Done"];
    readonly Button back = new() { Content = "Back", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
    readonly Button next = new() { Content = "Next", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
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

        Title = "Set up your assistant";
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
            if (busy && MessageBox.Show(this, "A download is still running. Stop it and close setup?", "Assistant",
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
        page.Content = pages[index]();
        ShowSteps();
        back.IsEnabled = index > 0 && !busy;
        next.Content = index == pages.Count - 1 ? "Start the assistant" : "Next";
        next.IsEnabled = !busy && (index != 1 || brainReady);
    }

    // ---- 1. Welcome and privacy ------------------------------------------------------------------

    UIElement Welcome()
    {
        var panel = NewPage();
        panel.Children.Add(PageTitle("Hi! Let's get your assistant ready."));
        panel.Children.Add(Text("It takes a few minutes, mostly downloading. First, what it does and what stays private:"));
        panel.Children.Add(Bullet("Everything it learns is kept in Documents\\Assistant as plain files you can open, edit or delete."));
        panel.Children.Add(Bullet("It can note which apps and windows you use, kept for 7 days and never sent anywhere. " +
                                  "Password managers and private browsing windows are never noted (exclusions.json)."));
        panel.Children.Add(Bullet("Your files, memory, activity and screenshots never leave this computer. Plain chat goes to a free " +
                                  "cloud model only if you connect one on step 4, and everything sent is logged in the sent folder."));
        panel.Children.Add(Bullet("The microphone is used only while you hold the talk keys, and audio is never saved."));
        panel.Children.Add(Check("Note which apps I use (activity log). You can turn this off any time in Settings.",
            config.ActivityLogging, value => config.ActivityLogging = value));
        return panel;
    }

    // ---- 2. The local brain ----------------------------------------------------------------------

    UIElement Brain()
    {
        var panel = NewPage();
        panel.Children.Add(PageTitle("The assistant's brain"));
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
                        new Run(profile.Label + (profile == recommended ? " (recommended for this PC)" : "")) { FontWeight = FontWeights.SemiBold },
                        new Run(": " + profile.Summary),
                    },
                },
            };
            profiles.Children.Add(option);
        }
        panel.Children.Add(Heading("How heavy may it be?"));
        panel.Children.Add(profiles);
        panel.Children.Add(modelPart);

        List<ModelLine> lines = ModelCatalog.All.Select(info => new ModelLine(info.Name,
            $"{info.Name}  ·  {info.DownloadGb:0.0} GB"
            + (info.Name == plan.Model ? "  ·  recommended"
               : info.Name == plan.TryModel ? "  ·  may fit, slower"
               : info.FitsVramGb > (plan.Gpu?.VramGb ?? 0) ? "  ·  too big for this PC" : ""))).ToList();
        string startWith = ModelCatalog.Find(config.Model) is not null && config.SetupDone ? config.Model : plan.Model;
        var model = new ComboBox
        {
            MinWidth = 280,
            ItemsSource = lines,
            DisplayMemberPath = nameof(ModelLine.Label),
            SelectedValuePath = nameof(ModelLine.Name),
            SelectedValue = startWith,
        };
        modelPart.Children.Add(Heading("The local model"));
        modelPart.Children.Add(Labeled("Model", model));
        // Why (not) the one picked: a model too big for the card would make the whole PC crawl.
        var advice = Hint("");
        void Advise() => advice.Text = ModelCatalog.Find(model.SelectedValue as string ?? "") is { } chosen ? ModelCatalog.Advice(chosen, plan) : "";
        model.SelectionChanged += (_, _) => Advise();
        Advise();
        modelPart.Children.Add(advice);

        var useExisting = new CheckBox
        {
            Content = new TextBlock { Text = "Use the Ollama already installed on this PC (no second copy to download)", TextWrapping = TextWrapping.Wrap },
            IsChecked = !config.OllamaEmbedded,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 0),
        };
        modelPart.Children.Add(useExisting);

        var status = Text("");
        var bar = new ProgressBar { Height = 8, Margin = new Thickness(0, 8, 0, 4), Visibility = Visibility.Collapsed };
        var setUp = new Button { Content = "Download and set up", Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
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
                status.Text = $"✓ Ready: {model.SelectedValue} is already downloaded.";
                setUp.Content = "Check again";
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
                    status.Text = "Starting Ollama...";
                    await runtime.StartAsync(cancel.Token);
                }
                if (!OllamaRuntime.HasModel(await OllamaRuntime.ModelsAsync(http, url, cancel.Token), chosen))
                    await OllamaRuntime.PullAsync(http, url, chosen, progress, cancel.Token);

                Ready(url, chosen);
                bar.Value = bar.Maximum;
                status.Text = $"✓ Ready: {chosen} is set up.";
            }
            catch (OperationCanceledException)
            {
                status.Text = "Stopped.";
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException
                                           or TimeoutException or InvalidDataException or UnauthorizedAccessException)
            {
                status.Text = $"Something went wrong: {ex.Message}\nCheck the internet connection and press the button again.";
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
            setUp.Content = "Download and set up";
            next.IsEnabled = false;
            _ = CheckExistingAsync();
        }
        model.SelectionChanged += (_, _) => Changed();
        useExisting.Click += (_, _) => Changed();

        modelPart.Children.Add(Hint("The sizes are the download; the app's own Ollama (when needed) is about 2 GB more; after the " +
                                    "first answer on the graphics card, the parts made for other graphics cards are removed (usually " +
                                    "0.7–1.2 GB). The app's copies live in its own folder, so uninstalling removes them."));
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
        panel.Children.Add(PageTitle("Finding files and talking"));

        panel.Children.Add(Heading("File search"));
        bool everything = new EverythingSearch().IsAvailable(out _);
        if (everything)
        {
            panel.Children.Add(Text("✓ Everything is installed and running, so file search is instant."));
        }
        else
        {
            panel.Children.Add(Text("Everything (free, from voidtools) finds any file on your drives instantly. Without it, " +
                                    "Windows Search is used, which only knows your own folders (Desktop, Documents, Downloads...)."));
            var status = Text("");
            var bar = new ProgressBar { Height = 8, Margin = new Thickness(0, 6, 0, 4), Visibility = Visibility.Collapsed };
            var install = new Button { Content = "Install Everything (recommended)", Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left };
            install.Click += async (_, _) =>
            {
                SetBusy(true);
                bar.Visibility = Visibility.Visible;
                try
                {
                    bool done = await EverythingSetup.InstallAsync(http, new Progress<SetupProgress>(p => Show(p, bar, status)), cancel.Token);
                    status.Text = done && new EverythingSearch().IsAvailable(out _)
                        ? "✓ Everything is installed and running."
                        : "Everything isn't running yet. You can install it later; Windows Search is used until then.";
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
                {
                    status.Text = "The download didn't work. Windows Search will be used for now.";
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

        panel.Children.Add(Heading("Voice"));
        panel.Children.Add(Check($"Push-to-talk: hold {config.PushToTalkKey} and talk; replies to spoken questions are read aloud.",
            config.VoiceEnabled, value => config.VoiceEnabled = value));
        var speech = new SpeechToText(speechModels, PerformanceProfile.For(config.Performance).SpeechModel);
        if (speech.IsModelDownloaded)
        {
            panel.Children.Add(Text("✓ The speech model is downloaded."));
            speech.Dispose();
        }
        else
        {
            var voiceStatus = Text($"The speech model (about {speech.DownloadMegabytes} MB) downloads the first time you talk, or now:");
            var download = new Button { Content = "Download it now", Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left };
            var bar = new ProgressBar { Height = 8, IsIndeterminate = true, Margin = new Thickness(0, 6, 0, 4), Visibility = Visibility.Collapsed };
            download.Click += async (_, _) =>
            {
                SetBusy(true);
                bar.Visibility = Visibility.Visible;
                try
                {
                    await speech.EnsureModelAsync(cancel.Token);
                    voiceStatus.Text = "✓ The speech model is downloaded.";
                    download.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
                {
                    voiceStatus.Text = "The download didn't work. It will be tried again the first time you talk.";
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

        panel.Children.Add(Text("The voice that reads replies aloud. The natural ones sound much more human (a one-time download):"));
        panel.Children.Add(new VoicePicker(piper, config.VoiceName, setting => config.VoiceName = setting, SetBusy));
        return panel;
    }

    // ---- 4. Optional cloud chat ------------------------------------------------------------------

    UIElement Cloud()
    {
        var panel = NewPage();
        panel.Children.Add(PageTitle("Smarter chat (optional, free)"));
        panel.Children.Add(Text("The small local model is good at finding things, less so at conversation. A free cloud model can " +
                                "answer plain chat instead. Files, memory, activity and screenshots still never leave this computer. " +
                                "Skip this and everything stays local."));

        panel.Children.Add(Heading("Groq (recommended: the most free use)"));
        var steps = Text("1. Sign up at ");
        steps.Inlines.Add(Link("console.groq.com", "https://console.groq.com/keys"));
        steps.Inlines.Add(new Run(" (it asks for a phone number to verify).\n2. Open API Keys and press Create API Key.\n3. Copy the key and paste it here:"));
        panel.Children.Add(steps);
        panel.Children.Add(KeyRow(config.GroqApiKey, value => config.GroqApiKey = value, new Uri("https://api.groq.com/openai/v1/models")));

        panel.Children.Add(Heading("Or OpenRouter (no phone needed, about 50 free messages a day)"));
        var alt = Text("Sign up at ");
        alt.Inlines.Add(Link("openrouter.ai", "https://openrouter.ai/settings/keys"));
        alt.Inlines.Add(new Run(", create a key under Keys, and paste it here:"));
        panel.Children.Add(alt);
        panel.Children.Add(KeyRow(config.OpenRouterApiKey, value => config.OpenRouterApiKey = value, new Uri("https://openrouter.ai/api/v1/key")));

        panel.Children.Add(Hint("Keys are saved encrypted for your Windows account, in config.json on this computer only. " +
                                "You can add or change them later in Settings."));
        return panel;
    }

    UIElement KeyRow(string value, Action<string> set, Uri check)
    {
        var box = new PasswordBox { Width = 330, Password = value };
        var result = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var test = new Button { Content = "Check", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
        box.PasswordChanged += (_, _) =>
        {
            set(box.Password.Trim());
            result.Text = "";
        };
        test.Click += async (_, _) =>
        {
            if (box.Password.Trim().Length == 0) return;
            result.Text = "Checking...";
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, check);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", box.Password.Trim());
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                using HttpResponseMessage response = await http.SendAsync(request, timeout.Token);
                result.Text = response.IsSuccessStatusCode ? "✓ Works" : $"✗ Not accepted ({(int)response.StatusCode})";
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                result.Text = "✗ No connection";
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
        panel.Children.Add(PageTitle("All set!"));
        bool cloudConnected = config.GroqApiKey.Length > 0 || config.OpenRouterApiKey.Length > 0;
        panel.Children.Add(Text(!PerformanceProfile.For(config.Performance).LocalModel
            ? "The assistant runs in Lite mode: no local model. It answers direct requests itself" +
              (cloudConnected ? ", and the free cloud chat handles conversation." : ". Connect the free cloud chat (Settings > Privacy and cloud) for conversation.")
            : brainReady
                ? $"The assistant runs on {config.Model}" + (cloudConnected ? ", with free cloud chat connected." : ", fully on this computer.")
                : "The brain isn't set up yet, so chat won't work until it is. You can run setup again from the tray menu."));
        panel.Children.Add(Heading("Getting started"));
        panel.Children.Add(Bullet("Click the character to chat, for example \"where's my CV?\" or \"what was I working on today?\"."));
        if (config.VoiceEnabled) panel.Children.Add(Bullet($"Hold {config.PushToTalkKey} to talk to it."));
        panel.Children.Add(Bullet("Drag it anywhere. Right-click it for Settings: colors, size, voice and more."));
        panel.Children.Add(Bullet("Say \"remember that…\" to teach it something, and \"flip a coin\" or \"set a timer for 5 minutes\" for quick help."));
        panel.Children.Add(Bullet("The tray icon (near the clock) has Settings, Run setup again and Quit."));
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
            MessageBox.Show(this, $"Couldn't save config.json: {ex.Message}", "Assistant");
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
            status.Text = $"{progress.Stage}: {Megabytes(progress.Done)} of {Megabytes(progress.Total)}";
        }
        else
        {
            bar.IsIndeterminate = true;
            status.Text = progress.Stage + "...";
        }
    }

    static string Megabytes(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (1 << 20)} MB";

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
