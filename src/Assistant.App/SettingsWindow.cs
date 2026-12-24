using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Assistant.Core.Characters;
using Assistant.Core.Storage;
using Microsoft.Win32;

namespace Assistant.App;

/// <summary>What the Settings window needs from the rest of the app.</summary>
public sealed record SettingsHost(
    AppConfig Config,                  // the app's shared config: Settings edits a copy and puts its changes in on Save
    string ConfigPath,
    Action<AppConfig> ApplyLive,       // colors, size, bubble theme, features, voice: shown right away (the copy, or Config again)
    Action<Mood> PreviewMood,          // let the character show a mood for a moment
    Action<bool> PreviewBubble,        // show or hide the bubble next to the character, without focus
    Action<string> TestVoice,          // say a sample sentence with the current voice settings
    Action Restart,
    Action TryScreensaver,             // start the screensaver in 2 seconds
    Action DeleteAllData,              // remove Documents\Assistant and close the app
    CharacterPacks Characters,         // the user's own characters in Documents\Assistant\characters
    Func<Task<string>> CheckForUpdates, // check GitHub Releases now; returns what happened
    Func<string?> PendingUpdate,       // the downloaded version waiting for a restart, or null
    Action RestartToUpdate,            // install the downloaded version now
    bool Installed,                    // installed with the setup file (not run from source)
    Func<Task<IReadOnlyList<Assistant.Core.Diagnostics.ResourceUsage>>> Resources, // what each part uses now
    Assistant.Core.Voice.PiperInstall Piper, // the natural voices, downloaded on request
    Backups Backups,                   // copies of the user's folders, to a USB drive or any folder
    string Version,
    Func<string, string?> ShortcutProblem,   // why a shortcut's keys don't work right now, or null
    Action<Shortcut> TestShortcut);         // run a shortcut's command now

/// <summary>
/// Settings, saved to config.json. Most changes show up immediately on the character and the bubble;
/// Cancel puts everything back. Voice on/off, the push-to-talk keys and cloud keys apply after a restart.
/// The window edits a copy of the config, never the app's shared one: what the chat or the app saves while it's open
/// (a shortcut made in the chat, a backup folder, the model) doesn't take unsaved settings with it, and Save puts in
/// only what was changed here (SettingsChanges), so those stay too.
/// </summary>
public sealed class SettingsWindow : Window
{
    static readonly Dictionary<string, string> MoodNames = new()
    {
        ["Idle"] = "Normal",
        ["Thinking"] = "Thinking",
        ["FoundIt"] = "Found it",
        ["Confused"] = "Hmm? (nothing found)",
        ["Happy"] = "Happy",
        ["Tired"] = "Tired (cloud down)",
        ["Sleepy"] = "Sleepy",
        ["Review"] = "Weekly review",
        ["HandRaised"] = "Hand raised (!)",
        ["Listening"] = "Listening",
        ["Speaking"] = "Speaking",
        ["TimeUp"] = "Time's up",
        [CharacterPacks.NoticedSlot] = "Cursor nearby",
    };

    readonly SettingsHost host;
    readonly AppConfig original;  // the settings when the window opened, to tell what was changed here
    readonly AppConfig edited;    // the copy the pages change; previewed with ApplyLive, put into the shared config on Save
    /// <summary>The name of the What's new page, for opening Settings there.</summary>
    public const string WhatsNewPage = "What's new";
    public const string BackupsPage = "Backups";

    TabControl? tabs;

    readonly TextBlock restartNote = new()
    {
        Text = "Some changes apply after a restart.",
        Foreground = Brushes.DarkOrange,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed,
    };
    readonly Dictionary<string, (Button Swatch, TextBox Hex)> colorRows = [];
    readonly ComboBox lookBox = new() { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel slots = new();
    readonly Button openFolder = new() { Content = "Open its folder", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
    readonly Button exportCharacter = new() { Content = "Export…", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0), ToolTip = "Save it as one file to share" };
    readonly TextBlock colorsHint = new() { Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    bool saved;

    /// <summary>An entry in the character list: the config value and what the user sees.</summary>
    sealed record LookChoice(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    public SettingsWindow(SettingsHost host)
    {
        this.host = host;
        original = host.Config.Copy();
        edited = host.Config.Copy();

        Title = "Assistant settings";
        Icon = Shell.WindowIcon;
        Width = 780;
        Height = 640;
        MinWidth = 640;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontSize = 13;
        FontFamily = Theme.UiFont;
        SetResourceReference(BackgroundProperty, "Paper");
        SetResourceReference(ForegroundProperty, "Ink");
        restartNote.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        colorsHint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        // A list of pages on the left. The chat bubble shows next to the character while its page is open.
        var tabs = new TabControl { Style = (Style)FindResource("SideNav") };
        AddPage(tabs, "Character", CharacterTab());
        AddPage(tabs, "Chat bubble", BubbleTab());
        AddPage(tabs, "Voice", VoiceTab());
        AddPage(tabs, "Features", FeaturesSection());
        AddPage(tabs, "Shortcuts", ShortcutsTab());
        AddPage(tabs, "Performance", PerformanceSection());
        AddPage(tabs, BackupsPage, BackupsSection());
        AddPage(tabs, "Calendar and mail", CalendarMailSection());
        AddPage(tabs, "Privacy and cloud", Stack(CloudSection(), DataSection()));
        AddPage(tabs, "Startup and updates", Stack(StartupSection(), UpdatesSection()));
        AddPage(tabs, WhatsNewPage, WhatsNewTab());
        this.tabs = tabs;
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs) host.PreviewBubble(tabs.SelectedIndex == 1);
        };

        var save = new Button { Content = "Save", Style = (Style)FindResource("Primary"), Padding = new Thickness(18, 4, 18, 4), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(16, 4, 16, 4), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => Close();

        var buttons = new DockPanel { Margin = new Thickness(16, 10, 16, 12) };
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(save, Dock.Right);
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        buttons.Children.Add(restartNote);

        var root = new DockPanel();
        var bar = new Border { Child = buttons, BorderThickness = new Thickness(0, 1, 0, 0) };
        bar.SetResourceReference(Border.BorderBrushProperty, "Line");
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(tabs);
        Content = root;

        // Closing with changes that weren't saved (Cancel, ✕, Esc): ask, instead of dropping them silently.
        Closing += (_, e) =>
        {
            if (saved || SettingsChanges.Apply(original.Copy(), original, edited).Count == 0) return;
            MessageBoxResult answer = MessageBox.Show(this, "You changed some settings. Save them before closing?", "Assistant",
                                                      MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.No) return;
            e.Cancel = true;
            if (answer == MessageBoxResult.Yes) Dispatcher.BeginInvoke(new Action(Save)); // Save closes the window; it can't from inside Closing
        };

        Closed += (_, _) =>
        {
            host.PreviewBubble(false);
            if (saved) return;
            host.ApplyLive(host.Config); // Cancel or ✕: the copy is dropped, and the preview shows the real settings again
        };
    }

    // ---- Character -------------------------------------------------------------------------------

    UIElement CharacterTab()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Which character"));
        FillLooks(edited.Appearance.Character);
        lookBox.SelectionChanged += (_, _) =>
        {
            if (lookBox.SelectedItem is not LookChoice choice || choice.Key == edited.Appearance.Character) return;
            edited.Appearance.Character = choice.Key;
            ShowSlots();
            Changed();
        };
        openFolder.Click += (_, _) =>
        {
            if (edited.Appearance.CustomCharacter is { } name) Shell.OpenFolder(host.Characters.PackFolder(name));
        };
        exportCharacter.Click += (_, _) =>
        {
            if (edited.Appearance.CustomCharacter is { } name)
                new ExportCharacterWindow(host.Characters, name, edited.Appearance.MoodColors) { Owner = this }.ShowDialog();
        };
        var pickRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        pickRow.Children.Add(lookBox);
        pickRow.Children.Add(openFolder);
        pickRow.Children.Add(exportCharacter);
        panel.Children.Add(pickRow);

        // A new, empty character: a folder per mood, filled below or by dropping files in.
        var newName = new TextBox { Width = 160, Text = "My character", VerticalContentAlignment = VerticalAlignment.Center };
        var create = new Button { Content = "Create my own", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
        create.Click += (_, _) =>
        {
            string name;
            try
            {
                name = host.Characters.Create(newName.Text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Couldn't create the character's folder: {ex.Message}", "Assistant");
                return;
            }
            edited.Appearance.Character = Appearance.CustomPrefix + name;
            FillLooks(edited.Appearance.Character);
            ShowSlots();
            Changed();
        };
        var createRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        createRow.Children.Add(newName);
        createRow.Children.Add(create);
        panel.Children.Add(Labeled("New character", createRow));

        // A character someone shared: one .assistant-character file (a zip of its folder works too).
        var import = new Button { Content = "Import a character file…", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(110, 2, 0, 4) };
        import.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Import a character",
                Filter = $"Assistant character (*{CharacterSharing.Extension})|*{CharacterSharing.Extension}|Zip file (*.zip)|*.zip",
            };
            if (dialog.ShowDialog(this) == true) ImportFile(dialog.FileName);
        };
        panel.Children.Add(import);

        panel.Children.Add(slots);
        ShowSlots();

        panel.Children.Add(Heading("Colors"));
        panel.Children.Add(colorsHint);

        foreach (string mood in Appearance.DefaultColors.Keys) panel.Children.Add(ColorRow(mood));

        var reset = new Button { Content = "Reset colors", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        reset.Click += (_, _) =>
        {
            foreach ((string mood, string color) in Appearance.DefaultColors) SetColor(mood, color);
            Changed();
        };
        panel.Children.Add(reset);

        panel.Children.Add(Heading("Size and motion"));
        panel.Children.Add(Labeled("Size", SizeControl()));
        panel.Children.Add(Check("Show labels under the character (\"thinking…\", \"found it!\")", edited.Appearance.ShowLabels,
            value => edited.Appearance.ShowLabels = value));
        panel.Children.Add(Check("Calm animations (smaller bounces, no wobble)", edited.Appearance.CalmAnimations,
            value => edited.Appearance.CalmAnimations = value));

        panel.Children.Add(Heading("Life"));
        panel.Children.Add(Hint("Small things that make it feel alive. None of them opens the chat, and all of them stop during a game."));
        panel.Children.Add(Check("Petting and poking (move the mouse back and forth over it, or double-click it)", edited.Appearance.Reactions,
            value => edited.Appearance.Reactions = value));
        panel.Children.Add(Check("React to downloads, the battery and you coming back", edited.Appearance.EventReactions,
            value => edited.Appearance.EventReactions = value));
        panel.Children.Add(Check("Little idle animations (blinking, looking around, stretching)", edited.Appearance.IdleTricks,
            value => edited.Appearance.IdleTricks = value));
        panel.Children.Add(Check("Seasonal hats (Halloween, Christmas, New Year, and your birthday if it remembers it)", edited.Appearance.SeasonalLooks,
            value => edited.Appearance.SeasonalLooks = value));
        panel.Children.Add(Check("Walk around the screen now and then (can be distracting)", edited.Appearance.Wander,
            value => edited.Appearance.Wander = value));

        int[] breaks = [0, 30, 45, 60, 90, 120];
        var breakBox = new ComboBox
        {
            Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = new[] { "Off", "30 minutes", "45 minutes", "1 hour", "1.5 hours", "2 hours" },
        };
        breakBox.SelectedIndex = Math.Max(0, Array.IndexOf(breaks, edited.BreakReminderMinutes));
        breakBox.SelectionChanged += (_, _) =>
        {
            edited.BreakReminderMinutes = breaks[Math.Max(0, breakBox.SelectedIndex)];
            Changed();
        };
        panel.Children.Add(Labeled("Break reminder", breakBox));
        panel.Children.Add(Hint("After this long at the PC it stretches and suggests a break. A 5-minute pause starts the count over; games don't count."));
        return panel;
    }

    // The character's size: drag the slider (steps of 5%), or type any whole percentage from 40 to 300.
    UIElement SizeControl()
    {
        var slider = new Slider
        {
            Minimum = Appearance.MinSizePercent,
            Maximum = Appearance.MaxSizePercent,
            Width = 220,
            SmallChange = 1,
            LargeChange = 10,
            Value = edited.Appearance.SizePercent,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Drag, or click the box and type an exact size",
        };
        var box = new TextBox { Width = 52, Text = edited.Appearance.SizePercent.ToString(), Margin = new Thickness(10, 0, 0, 0),
                                TextAlignment = TextAlignment.Right };
        var percent = new TextBlock { Text = "%", Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var reset = new Button { Content = "100%", Style = (Style)FindResource("Ghost"), Margin = new Thickness(6, 0, 0, 0),
                                 ToolTip = "Back to the normal size" };
        bool updating = false;

        void Apply(int value, bool fromBox)
        {
            value = Math.Clamp(value, Appearance.MinSizePercent, Appearance.MaxSizePercent);
            updating = true;
            if (!fromBox) box.Text = value.ToString();
            // The slider snaps to 5% steps when dragged, but shows a typed value as it is.
            slider.Value = value;
            updating = false;
            if (value == edited.Appearance.SizePercent) return;
            edited.Appearance.SizePercent = value;
            Changed();
        }

        slider.ValueChanged += (_, _) =>
        {
            if (updating) return;
            Apply((int)(Math.Round(slider.Value / 5) * 5), fromBox: false);
        };
        // Typed: applied as soon as it's a number in range; anything else is put right when the box is left.
        box.TextChanged += (_, _) =>
        {
            if (updating) return;
            if (int.TryParse(box.Text.Trim().TrimEnd('%'), out int typed)
                && typed is >= Appearance.MinSizePercent and <= Appearance.MaxSizePercent)
            {
                box.SetResourceReference(ForegroundProperty, "Ink");
                Apply(typed, fromBox: true);
            }
            else box.SetResourceReference(ForegroundProperty, "Bad");
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            updating = true;
            box.Text = edited.Appearance.SizePercent.ToString();
            updating = false;
            box.SetResourceReference(ForegroundProperty, "Ink");
        };
        // Enter just confirms the size (it must not press Save and close Settings).
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Keyboard.ClearFocus();
        };
        reset.Click += (_, _) => Apply(100, fromBox: false);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(slider);
        row.Children.Add(box);
        row.Children.Add(percent);
        row.Children.Add(reset);
        return row;
    }

    // The built-in characters, then the user's own, with the current one selected.
    void FillLooks(string selected)
    {
        var choices = new List<LookChoice>
        {
            new("blob", "Blob (default)"),
            new("robot", "Robot"),
            new("cat", "Cat"),
        };
        choices.AddRange(host.Characters.Names().Select(name => new LookChoice(Appearance.CustomPrefix + name, $"{name} (yours)")));
        lookBox.ItemsSource = choices;
        lookBox.SelectedItem = choices.FirstOrDefault(choice => choice.Key == selected) ?? choices[0];
    }

    /// <summary>
    /// Shows a character file's preview and imports it: it becomes the chosen character (saved with Save, like
    /// any change here). Also used when a character file is double-clicked while Settings is open.
    /// </summary>
    public void ImportFile(string file)
    {
        if (ImportCharacterWindow.Run(this, host.Characters, file) is not { } result) return;
        edited.Appearance.Character = Appearance.CustomPrefix + result.Name;
        if (result.Colors is { } colors)
        {
            foreach ((string mood, string color) in colors) SetColor(mood, color);
        }
        FillLooks(edited.Appearance.Character);
        ShowSlots();
        Changed();
        Activate();
    }

    // For a custom character: one row per mood with a preview, Choose… and Clear.
    void ShowSlots()
    {
        slots.Children.Clear();
        string? name = edited.Appearance.CustomCharacter;
        openFolder.Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
        exportCharacter.Visibility = openFolder.Visibility;
        colorsHint.Text = name is null
            ? "One color per mood. Click a square to pick a color, or type #RRGGBB. Click a name to see it."
            : "Your character keeps its own colors. These are the glow it gets for moods without their own animation.";
        if (name is null) return;

        slots.Children.Add(Heading("Animations"));
        slots.Children.Add(Hint("For each mood, choose an animated GIF, or PNG frames (select them all; they play in name order). " +
                                "Only Normal is needed; the other moods use it with a colored glow until they have their own. " +
                                "Files are copied into the character's folder right away (Cancel doesn't undo that); " +
                                "replaced or cleared ones go to the Recycle Bin. Click a mood's name to see it."));
        foreach (string slot in CharacterPacks.Slots) slots.Children.Add(SlotRow(name, slot));
    }

    UIElement SlotRow(string name, string slot)
    {
        SlotContent content = host.Characters.Slot(name, slot);
        var preview = new Border
        {
            Width = 40,
            Height = 40,
            Margin = new Thickness(0, 0, 8, 0),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = new Image { Source = AnimationFiles.Thumbnail(content, 40), Stretch = Stretch.Uniform },
        };
        preview.SetResourceReference(Border.BorderBrushProperty, "Line");
        preview.SetResourceReference(Border.BackgroundProperty, "Field");

        var title = new TextBlock { Width = 150, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Show this mood on the character" };
        title.Inlines.Add(new Run(MoodNames.GetValueOrDefault(slot, slot)) { TextDecorations = TextDecorations.Underline });
        if (Enum.TryParse(slot, out Mood shown)) title.MouseLeftButtonUp += (_, _) => host.PreviewMood(shown);
        else title.ToolTip = "Plays instead of Normal while the mouse pointer is near the character. Move the mouse close to see it.";

        bool required = slot == nameof(Mood.Idle);
        var status = new TextBlock
        {
            Width = 110,
            VerticalAlignment = VerticalAlignment.Center,
            Text = content.Kind switch
            {
                SlotKind.Gif => "GIF",
                SlotKind.Frames when content.Files.Count == 1 => "picture",
                SlotKind.Frames => $"{content.Files.Count} PNG frames",
                _ => required ? "empty (needed)" : "uses Normal",
            },
        };
        status.SetResourceReference(TextBlock.ForegroundProperty, content.Kind == SlotKind.Empty && required ? "Bad" : "Muted");

        var choose = new Button { Content = "Choose…", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0) };
        var clear = new Button { Content = "Clear", Padding = new Thickness(8, 1, 8, 1), IsEnabled = content.Kind != SlotKind.Empty };
        choose.Click += (_, _) => ChooseFiles(name, slot);
        clear.Click += (_, _) =>
        {
            if (!Recycle(host.Characters.SlotFiles(name, slot))) return;
            SlotChanged(slot);
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        row.Children.Add(preview);
        row.Children.Add(title);
        row.Children.Add(status);
        row.Children.Add(choose);
        row.Children.Add(clear);
        return row;
    }

    void ChooseFiles(string name, string slot)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"{MoodNames.GetValueOrDefault(slot, slot)}: an animated GIF, or PNG frames",
            Filter = "Animated GIF or PNG frames (*.gif;*.png)|*.gif;*.png",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        IReadOnlyList<string> files = dialog.FileNames;
        if (CharacterPacks.Check(files) is { } problem)
        {
            MessageBox.Show(this, problem, "Assistant");
            return;
        }

        // Files picked from the slot's own folder are already in place.
        string folder = Path.GetFullPath(host.Characters.SlotFolder(name, slot)) + Path.DirectorySeparatorChar;
        if (files.Any(file => Path.GetFullPath(file).StartsWith(folder, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Those files are already in this mood's folder.", "Assistant");
            return;
        }

        if (!Recycle(host.Characters.SlotFiles(name, slot))) return;
        try
        {
            host.Characters.Fill(name, slot, files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Couldn't copy the files: {ex.Message}", "Assistant");
        }
        SlotChanged(slot);
    }

    // The row is rebuilt and the character shows the mood with its new animation.
    void SlotChanged(string slot)
    {
        ShowSlots();
        Changed(slot);
    }

    // Replaced and cleared animation files go to the Recycle Bin, in case they were the only copy.
    bool Recycle(IReadOnlyList<string> files)
    {
        try
        {
            foreach (string file in files)
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            MessageBox.Show(this, $"Couldn't remove the old files: {ex.Message}", "Assistant");
            return false;
        }
    }

    UIElement ColorRow(string mood)
    {
        string hex = edited.Appearance.MoodColors[mood];
        var swatch = new Button { Width = 34, Height = 24, Background = Fill(hex), ToolTip = "Pick a color", Margin = new Thickness(0, 0, 8, 0),
                                  Style = (Style)FindResource("Swatch") };
        var text = new TextBox { Width = 90, Text = hex, VerticalContentAlignment = VerticalAlignment.Center };
        var name = new TextBlock
        {
            Width = 170,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "Show this mood on the character",
        };
        name.Inlines.Add(new Run(MoodNames.GetValueOrDefault(mood, mood)) { TextDecorations = TextDecorations.Underline });
        colorRows[mood] = (swatch, text);

        swatch.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(edited.Appearance.MoodColors[mood]) };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            SetColor(mood, $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
            Changed(mood);
        };
        text.TextChanged += (_, _) =>
        {
            string typed = text.Text.Trim().ToUpperInvariant();
            if (!typed.StartsWith('#')) typed = "#" + typed;
            bool valid = Appearance.IsColor(typed);
            text.SetResourceReference(ForegroundProperty, valid ? "Ink" : "Bad");
            if (!valid || typed == edited.Appearance.MoodColors[mood]) return;
            edited.Appearance.MoodColors[mood] = typed;
            swatch.Background = Fill(typed);
            Changed(mood);
        };
        name.MouseLeftButtonUp += (_, _) => host.PreviewMood(Enum.Parse<Mood>(mood));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        row.Children.Add(name);
        row.Children.Add(swatch);
        row.Children.Add(text);
        return row;
    }

    // A color with a swatch (opens the color picker) and its #RRGGBB, like the mood colors.
    UIElement PickColor(string label, Func<string> get, Action<string> set)
    {
        var swatch = new Button { Width = 34, Height = 24, Background = Fill(get()), ToolTip = "Pick a color", Margin = new Thickness(0, 0, 8, 0),
                                  Style = (Style)FindResource("Swatch") };
        var text = new TextBox { Width = 90, Text = get(), VerticalContentAlignment = VerticalAlignment.Center };
        swatch.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(get()) };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            text.Text = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}"; // TextChanged below does the rest
        };
        text.TextChanged += (_, _) =>
        {
            string typed = text.Text.Trim().ToUpperInvariant();
            if (!typed.StartsWith('#')) typed = "#" + typed;
            bool valid = Appearance.IsColor(typed);
            text.SetResourceReference(ForegroundProperty, valid ? "Ink" : "Bad");
            if (!valid || typed == get()) return;
            swatch.Background = Fill(typed);
            set(typed);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
        row.Children.Add(new TextBlock { Text = label, Width = 100, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(swatch);
        row.Children.Add(text);
        return row;
    }

    void SetColor(string mood, string hex)
    {
        edited.Appearance.MoodColors[mood] = hex;
        if (!colorRows.TryGetValue(mood, out var row)) return;
        row.Swatch.Background = Fill(hex);
        row.Hex.Text = hex;
    }

    // ---- Chat bubble -----------------------------------------------------------------------------

    UIElement BubbleTab()
    {
        var panel = new StackPanel();
        panel.Children.Add(Hint("The chat bubble is shown next to the character while this page is open. Its outline and buttons " +
                                "take the character's Normal color (Character > Colors)."));

        panel.Children.Add(Heading("Theme"));
        panel.Children.Add(Hint("For the chat bubble, the menus and these settings."));
        var light = new RadioButton { Content = "Light", GroupName = "theme", IsChecked = edited.Appearance.BubbleTheme == "light", Margin = new Thickness(0, 2, 0, 2) };
        var dark = new RadioButton { Content = "Dark", GroupName = "theme", IsChecked = edited.Appearance.BubbleTheme == "dark", Margin = new Thickness(0, 2, 0, 2) };
        var custom = new RadioButton { Content = "Custom: your own colors", GroupName = "theme", IsChecked = edited.Appearance.BubbleTheme == "custom", Margin = new Thickness(0, 2, 0, 2) };
        light.Checked += (_, _) => { edited.Appearance.BubbleTheme = "light"; Changed(); };
        dark.Checked += (_, _) => { edited.Appearance.BubbleTheme = "dark"; Changed(); };
        panel.Children.Add(light);
        panel.Children.Add(dark);
        panel.Children.Add(custom);

        // The custom theme's two colors; lines, fields and grey text are mixed from them, buttons take the character's color.
        var readable = Hint("");
        readable.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        void CheckReadable() => readable.Text = Theme.Contrast(edited.Appearance.CustomBackground, edited.Appearance.CustomText) < 4.5
            ? "The text and the background are too close to read easily: make one lighter or darker." : "";
        var customColors = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
        customColors.Children.Add(PickColor("Background", () => edited.Appearance.CustomBackground, hex => { edited.Appearance.CustomBackground = hex; CheckReadable(); Changed(); }));
        customColors.Children.Add(PickColor("Text", () => edited.Appearance.CustomText, hex => { edited.Appearance.CustomText = hex; CheckReadable(); Changed(); }));
        customColors.Children.Add(readable);
        void ShowCustom() => customColors.Visibility = custom.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        custom.Checked += (_, _) => { edited.Appearance.BubbleTheme = "custom"; ShowCustom(); Changed(); };
        custom.Unchecked += (_, _) => ShowCustom();
        ShowCustom();
        CheckReadable();
        panel.Children.Add(customColors);

        panel.Children.Add(Heading("Text size"));
        var value = new TextBlock { Width = 30, VerticalAlignment = VerticalAlignment.Center, Text = edited.Appearance.BubbleTextSize.ToString() };
        var slider = new Slider { Minimum = 11, Maximum = 18, Width = 220, IsSnapToTickEnabled = true, TickFrequency = 1, Value = edited.Appearance.BubbleTextSize };
        slider.ValueChanged += (_, _) =>
        {
            edited.Appearance.BubbleTextSize = (int)slider.Value;
            value.Text = edited.Appearance.BubbleTextSize.ToString();
            Changed();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(slider);
        row.Children.Add(value);
        panel.Children.Add(row);
        return panel;
    }

    // ---- Calendar and mail -------------------------------------------------------------------------

    UIElement CalendarMailSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Hint("Read-only, and only on this computer: the app looks things up when you ask (\"what's on my calendar today?\", " +
                                "\"any new emails?\", \"did Ivan reply?\") and answers itself. Nothing about your calendar or mail goes to cloud chat."));

        panel.Children.Add(Heading("Calendar"));
        panel.Children.Add(Hint("Paste your calendar's private iCal link, one per line. Google Calendar: Settings > your calendar > Integrate " +
                                "calendar > \"Secret address in iCal format\". Outlook: Settings > Calendar > Shared calendars > Publish a calendar > " +
                                "ICS link. Anyone who has the link can read the calendar, so it is saved encrypted and never written to a log."));
        var links = new TextBox
        {
            Text = edited.CalendarLinks, AcceptsReturn = true, Height = 72, Width = 440, TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
        };
        links.TextChanged += (_, _) =>
        {
            edited.CalendarLinks = links.Text.Trim();
            Changed(needsRestart: true);
        };
        panel.Children.Add(links);

        panel.Children.Add(Heading("Mail"));
        panel.Children.Add(Hint("One or more mailboxes, each with a label you pick (\"work\", \"personal\"), its address and an app password " +
                                "(not your normal password; Gmail: Google Account > Security > 2-Step Verification > App passwords; Yahoo, " +
                                "iCloud, abv.bg and most others have the same; Outlook.com mail can't be connected this way). Ask \"any new " +
                                "emails?\" for all of them, or \"any new work emails?\" and \"did Ivan reply on my work email?\" for one. The app " +
                                "only reads the list of messages (sender, subject, date): it never opens one, marks nothing as read and can't send."));
        var mailboxes = new StackPanel();
        panel.Children.Add(mailboxes);
        var addMailbox = new Button { Content = "Add a mailbox", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(addMailbox);
        panel.Children.Add(Hint("Leave the server empty for Gmail, Yahoo, iCloud, abv.bg and mail.bg; otherwise your provider's IMAP server, " +
                                "for example imap.example.com. Passwords are saved encrypted for your Windows account."));

        // One box per mailbox, rebuilt when one is added or removed.
        void ShowMailboxes()
        {
            mailboxes.Children.Clear();
            for (int index = 0; index < edited.MailAccounts.Count; index++)
            {
                MailAccount account = edited.MailAccounts[index];
                var box = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
                var frame = new Border { Child = box, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 8), Margin = new Thickness(0, 6, 0, 0) };
                frame.SetResourceReference(Border.BorderBrushProperty, "Line");

                var label = new TextBox { Width = 160, Text = account.Label, HorizontalAlignment = HorizontalAlignment.Left };
                label.TextChanged += (_, _) =>
                {
                    account.Label = label.Text.Trim();
                    Changed(needsRestart: true);
                };
                box.Children.Add(Labeled("Label", label));
                var address = new TextBox { Width = 300, Text = account.Address, HorizontalAlignment = HorizontalAlignment.Left };
                address.TextChanged += (_, _) =>
                {
                    account.Address = address.Text.Trim();
                    Changed(needsRestart: true);
                };
                box.Children.Add(Labeled("Address", address));
                // App passwords are shown in groups of four; no kind of space is part of them.
                box.Children.Add(Labeled("App password", KeyBox(account.Password,
                    value => account.Password = new string(value.Where(letter => !char.IsWhiteSpace(letter)).ToArray()))));
                var server = new TextBox { Width = 300, Text = account.Server, HorizontalAlignment = HorizontalAlignment.Left };
                server.TextChanged += (_, _) =>
                {
                    account.Server = server.Text.Trim();
                    Changed(needsRestart: true);
                };
                box.Children.Add(Labeled("Server (optional)", server));
                var remove = new Button { Content = "Remove this mailbox", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
                remove.Click += (_, _) =>
                {
                    edited.MailAccounts.Remove(account);
                    Changed(needsRestart: true);
                    ShowMailboxes();
                };
                box.Children.Add(remove);
                mailboxes.Children.Add(frame);
            }
            addMailbox.Content = edited.MailAccounts.Count == 0 ? "Add a mailbox" : "Add another mailbox";
        }

        addMailbox.Click += (_, _) =>
        {
            // The first is "personal" and the second "work", as a start; both can be renamed.
            string label = edited.MailAccounts.Count switch { 0 => "personal", 1 => "work", _ => $"mailbox {edited.MailAccounts.Count + 1}" };
            edited.MailAccounts.Add(new MailAccount { Label = label });
            Changed(needsRestart: true);
            ShowMailboxes();
        };
        ShowMailboxes();

        panel.Children.Add(Heading("Routines"));
        panel.Children.Add(Hint("Things it asks itself at set times, set up in the chat: \"every morning at 8 tell me what's on my calendar today\", " +
                                "\"every weekday at 9 any new emails?\". \"My routines\" lists them and \"delete routine 1\" removes one."));
        return panel;
    }

    // ---- Voice -----------------------------------------------------------------------------------

    UIElement VoiceTab()
    {
        var panel = new StackPanel();
        panel.Children.Add(Check("Voice on (push-to-talk and spoken replies)", edited.VoiceEnabled,
            value => edited.VoiceEnabled = value, needsRestart: true));

        panel.Children.Add(Heading("Language you speak to it"));
        string[] languages = ["en", "bg", "auto"];
        var language = new ComboBox
        {
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = new[] { "English", "Bulgarian", "English and Bulgarian" },
        };
        language.SelectedIndex = Math.Max(0, Array.IndexOf(languages, edited.SpeechLanguage));
        language.SelectionChanged += (_, _) =>
        {
            edited.SpeechLanguage = languages[Math.Max(0, language.SelectedIndex)];
            Changed(needsRestart: true);
        };
        panel.Children.Add(language);
        panel.Children.Add(Hint("English uses a small speech model (about 140 MB). Bulgarian needs a bigger one (about 466 MB), downloaded " +
                                "the first time you talk to it, and it is a little slower. Either way your voice is understood on this computer."));

        panel.Children.Add(Heading("Wake word"));
        string wakePhrase = Assistant.Core.Voice.OnnxWakeWord.Phrase(System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Assistant", "models", "wake"));
        panel.Children.Add(Check($"Listen for \"{wakePhrase}\", then ask out loud (no keys)", edited.WakeWordEnabled,
            value => edited.WakeWordEnabled = value, needsRestart: true));

        // How sure it has to be. Shown as sensitivity (higher: wakes more easily), stored as the model's threshold.
        var sensitivityText = new TextBlock { Width = 150, VerticalAlignment = VerticalAlignment.Center };
        var sensitivity = new Slider
        {
            Minimum = 1, Maximum = 8, Width = 200, IsSnapToTickEnabled = true, TickFrequency = 1,
            Value = Math.Clamp(Math.Round((0.9 - edited.WakeWordThreshold) * 10) + 1, 1, 8),
        };
        void ShowSensitivity() => sensitivityText.Text = $"{(int)sensitivity.Value} of 8 (wakes at {edited.WakeWordThreshold:0.0})";
        ShowSensitivity();
        sensitivity.ValueChanged += (_, _) =>
        {
            edited.WakeWordThreshold = Math.Round(0.9 - (sensitivity.Value - 1) / 10, 1);
            ShowSensitivity();
            Changed(needsRestart: true);
        };
        var sensitivityRow = new StackPanel { Orientation = Orientation.Horizontal };
        sensitivityRow.Children.Add(sensitivity);
        sensitivityRow.Children.Add(sensitivityText);
        panel.Children.Add(Labeled("Sensitivity", sensitivityRow));
        panel.Children.Add(Hint("If it doesn't react when you say the phrase, move this to the right; if it wakes up on its own, move it left. " +
                                "An accent or a far-away microphone usually needs a notch or two more."));
        panel.Children.Add(Hint("Off unless you turn it on. With it on the microphone stays open, so Windows shows its microphone icon, and the " +
                                "phrase is listened for on this computer: no sound is saved or sent anywhere. Say the phrase, then your question; " +
                                "it stops recording when you stop talking. It doesn't listen while a game runs, while the PC is locked, or while " +
                                "another app is using the microphone (a call)."));

        panel.Children.Add(Heading("Which voice"));
        panel.Children.Add(Hint("The natural voices sound much more human. Each is a one-time download and runs on this computer."));
        var voice = new VoicePicker(host.Piper, edited.VoiceName, setting =>
        {
            edited.VoiceName = setting;
            Changed();
        });
        voice.Downloaded += () => host.TestVoice("Hi! This is my new voice.");
        panel.Children.Add(voice);

        panel.Children.Add(Heading("Speed"));
        var speed = new Slider { Minimum = -10, Maximum = 10, Width = 300, IsSnapToTickEnabled = true, TickFrequency = 1, Value = edited.VoiceRate, HorizontalAlignment = HorizontalAlignment.Left };
        speed.ValueChanged += (_, _) =>
        {
            edited.VoiceRate = (int)speed.Value;
            Changed();
        };
        panel.Children.Add(speed);

        var test = new Button { Content = "Test voice", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        test.Click += (_, _) => host.TestVoice("Hi! This is how I sound.");
        panel.Children.Add(test);

        panel.Children.Add(Heading("Notifications"));
        panel.Children.Add(Check("Read new notifications out loud (Discord, Viber…)", edited.ReadNotificationsAloud,
            value => edited.ReadNotificationsAloud = value));
        panel.Children.Add(Hint("In the voice above, even when voice chat is off. Only on this PC; nothing is sent anywhere."));

        string[] gameChoices = ["both", "peek", "voice", "off"];
        var during = new ComboBox
        {
            Width = 220, HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = new[] { "Peek in and say it", "Only peek in", "Only say it", "Nothing" },
        };
        during.SelectedIndex = Math.Max(0, Array.IndexOf(gameChoices, edited.GameNotices));
        during.SelectionChanged += (_, _) =>
        {
            edited.GameNotices = gameChoices[Math.Max(0, during.SelectedIndex)];
            Changed();
        };
        panel.Children.Add(Labeled("During games", during));
        string[] sides = ["right", "left"];
        var side = new ComboBox { Width = 120, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Right", "Left" } };
        side.SelectedIndex = Math.Max(0, Array.IndexOf(sides, edited.PeekSide));
        side.SelectionChanged += (_, _) =>
        {
            edited.PeekSide = sides[Math.Max(0, side.SelectedIndex)];
            Changed();
        };
        panel.Children.Add(Labeled("Peek in from the", side));
        panel.Children.Add(Hint("Only chat messages and finished downloads, so nothing else pulls your eyes off the game. The character slides " +
                                "in at half height for a few seconds; it never takes the focus, and clicks go through it. In exclusive " +
                                "fullscreen it can't be seen, but it's still said if voice is on."));

        panel.Children.Add(Heading("Push-to-talk keys"));
        panel.Children.Add(Hint("Click the box, then press the keys together (at least one of Ctrl, Alt, Shift or Win)."));
        var keys = new TextBox { Width = 200, Text = edited.PushToTalkKey, IsReadOnly = true, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand };
        keys.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                    or Key.LWin or Key.RWin or Key.Tab or Key.Escape)
                return;

            var parts = new List<string>();
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            if (parts.Count == 0) return; // a bare key would fire while typing
            parts.Add(key.ToString());

            keys.Text = string.Join("+", parts);
            edited.PushToTalkKey = keys.Text;
            Changed(needsRestart: true);
        };
        panel.Children.Add(keys);
        return panel;
    }

    // ---- Features --------------------------------------------------------------------------------

    /// <summary>Shows one page ("What's new"), for links from the chat and the tray.</summary>
    public void ShowPage(string title)
    {
        if (tabs?.Items.OfType<TabItem>().FirstOrDefault(item => (string)item.Header == title) is { } page) tabs.SelectedItem = page;
        Activate();
    }

    // ---- What's new ------------------------------------------------------------------------------

    UIElement WhatsNewTab()
    {
        var panel = new StackPanel();
        IReadOnlyList<Assistant.Core.ReleaseNotes> releases = Assistant.Core.Changelog.BuiltIn(typeof(SettingsWindow).Assembly);
        panel.Children.Add(Hint($"You have version {host.Version}. The newest is first."));
        if (releases.Count == 0) panel.Children.Add(Hint("The list of changes isn't included in this copy of the app."));
        foreach (Assistant.Core.ReleaseNotes release in releases)
        {
            var heading = Heading(release.Version);
            if (release.Date.Length > 0)
            {
                var date = new Run("  " + release.Date) { FontWeight = FontWeights.Normal, FontSize = 12 };
                date.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                heading.Inlines.Add(date);
            }
            panel.Children.Add(heading);
            foreach (string change in release.Changes)
            {
                (string title, string text) = Assistant.Core.Changelog.Split(change);
                var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
                line.Inlines.Add(new Run("•  "));
                if (title.Length > 0) line.Inlines.Add(new Run(title + " ") { FontWeight = FontWeights.SemiBold });
                line.Inlines.Add(new Run(text));
                panel.Children.Add(line);
            }
        }
        return panel;
    }

    // ---- Shortcuts -------------------------------------------------------------------------------

    readonly StackPanel shortcutRows = new();
    readonly List<(Shortcut Shortcut, TextBlock Problem)> shortcutProblems = [];

    UIElement ShortcutsTab()
    {
        var panel = new StackPanel();
        panel.Children.Add(Hint("Press keys to run anything you'd type to the assistant, for example “open spotify”, “pause”, " +
                                "“volume 30”, “set a timer for 25 minutes” or “my list”. Quick ones show a note on the character; " +
                                "answers open the chat. You can also type “make Alt+S open Spotify” in the chat."));

        var header = new Grid { Margin = new Thickness(0, 10, 0, 2) };
        ShortcutColumns(header);
        header.Children.Add(Small("Keys", 0));
        header.Children.Add(Small("Command", 1));
        panel.Children.Add(header);
        panel.Children.Add(shortcutRows);
        ShowShortcuts();

        var add = new Button { Content = "Add shortcut", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        add.Click += (_, _) =>
        {
            edited.Shortcuts.Add(new Shortcut());
            ShowShortcuts();
            // Straight to the new row's keys box.
            if (shortcutRows.Children[^1] is FrameworkElement row && FindKeysBox(row) is { } box) box.Focus();
        };
        panel.Children.Add(add);

        panel.Children.Add(Heading("While playing"));
        panel.Children.Add(Check("Pause shortcuts while a game runs (so the game gets those keys)", edited.ShortcutsPauseInGames,
            value => edited.ShortcutsPauseInGames = value));
        panel.Children.Add(Hint("Windows gives a key combination to one program at a time: while the assistant has it, other " +
                                "programs don't get it. Alt + a letter is often a menu key in other apps, so Ctrl+Alt or Win " +
                                "combinations are the safest."));
        return panel;

        static TextBlock Small(string text, int column)
        {
            var label = Hint(text);
            label.Margin = new Thickness(0);
            Grid.SetColumn(label, column);
            return label;
        }
    }

    static void ShortcutColumns(Grid grid)
    {
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
    }

    static TextBox? FindKeysBox(FrameworkElement row) =>
        row is StackPanel { Children.Count: > 0 } stack && stack.Children[0] is Grid grid ? grid.Children.OfType<TextBox>().FirstOrDefault() : null;

    void ShowShortcuts()
    {
        shortcutRows.Children.Clear();
        shortcutProblems.Clear();
        foreach (Shortcut shortcut in edited.Shortcuts) shortcutRows.Children.Add(ShortcutRow(shortcut));
        RefreshShortcutProblems();
    }

    UIElement ShortcutRow(Shortcut shortcut)
    {
        var grid = new Grid();
        ShortcutColumns(grid);

        // The keys: click the box, then press them together.
        var keys = new TextBox { Text = Assistant.Core.Actions.HotkeyText.Normalize(shortcut.Keys) ?? shortcut.Keys, IsReadOnly = true,
                                 Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Click, then press the keys together" };
        keys.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Tab) { e.Handled = false; return; }
            if (key is Key.Back or Key.Delete) { keys.Text = shortcut.Keys = ""; ShortcutChanged(); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                    or Key.LWin or Key.RWin or Key.Escape)
                return;

            var parts = new List<string>();
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            // The number-row keys are D0–D9 to Windows; written as plain digits.
            string name = key is >= Key.D0 and <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString();
            parts.Add(name);
            string combination = string.Join("+", parts);
            keys.Text = shortcut.Keys = Assistant.Core.Actions.HotkeyText.Normalize(combination) ?? combination;
            ShortcutChanged();
        };
        Grid.SetColumn(keys, 0);
        grid.Children.Add(keys);

        var command = new TextBox { Text = shortcut.Command, ToolTip = "What it runs, as you'd type it to the assistant" };
        command.TextChanged += (_, _) =>
        {
            shortcut.Command = command.Text.Trim();
            ShortcutChanged();
        };
        Grid.SetColumn(command, 1);
        grid.Children.Add(command);

        var test = new Button { Content = "Test", Style = (Style)FindResource("Ghost"), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Run it now" };
        test.Click += (_, _) => host.TestShortcut(shortcut);
        Grid.SetColumn(test, 2);
        grid.Children.Add(test);

        var delete = new Button { Content = "\uE711", Style = (Style)FindResource("IconButton"), ToolTip = "Delete this shortcut" };
        delete.Click += (_, _) =>
        {
            edited.Shortcuts.Remove(shortcut);
            ShowShortcuts();
            ShortcutChanged();
        };
        Grid.SetColumn(delete, 3);
        grid.Children.Add(delete);

        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(2, 2, 0, 0), Visibility = Visibility.Collapsed };
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Bad");
        shortcutProblems.Add((shortcut, problem));

        var row = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        row.Children.Add(grid);
        row.Children.Add(problem);
        return row;
    }

    // Registered again at once (ApplyLive), then each row says whether its keys work.
    void ShortcutChanged()
    {
        Changed();
        RefreshShortcutProblems();
    }

    void RefreshShortcutProblems()
    {
        foreach ((Shortcut shortcut, TextBlock problem) in shortcutProblems)
        {
            string? text = host.ShortcutProblem(shortcut.Keys);
            problem.Text = text ?? "";
            problem.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    UIElement PerformanceSection()
    {
        var panel = new StackPanel();
        PerformanceProfile recommended = PerformanceProfile.Recommend(Assistant.Core.Setup.HardwareCheck.Detect());
        panel.Children.Add(Hint($"How heavy the assistant may be on this PC. Recommended here: {recommended.Label}. " +
                                "Privacy is the same in all three: what's private stays on this computer."));
        foreach (PerformanceProfile profile in PerformanceProfile.All)
        {
            var option = new RadioButton
            {
                GroupName = "performance",
                IsChecked = edited.Performance == profile.Id,
                Margin = new Thickness(0, 4, 0, 2),
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Inlines =
                    {
                        new Run(profile.Label + (profile == recommended ? " (recommended)" : "")) { FontWeight = FontWeights.SemiBold },
                        new Run(": " + profile.Summary),
                    },
                },
            };
            option.Checked += (_, _) =>
            {
                if (edited.Performance == profile.Id) return;
                edited.Performance = profile.Id;
                edited.RemoveLocalModel = !profile.LocalModel && edited.OllamaEmbedded && AskToRemoveLocalModel();
                Changed(needsRestart: true);
            };
            panel.Children.Add(option);
        }
        panel.Children.Add(Hint("Balanced and Full need the local model; if it isn't set up yet, tray > Run setup again downloads it."));
        panel.Children.Add(Heading("Right now"));
        panel.Children.Add(ResourceTable());
        return panel;
    }

    // Lite runs no local model: offer to free the space it takes. Only the app's own copy, never an Ollama the user installed.
    bool AskToRemoveLocalModel()
    {
        long bytes = Assistant.Core.Setup.OllamaSpace.InstalledBytes();
        if (bytes < 100_000_000) return false;
        MessageBoxResult answer = MessageBox.Show(this,
            $"Lite doesn't use the local model. Free {bytes / 1_000_000_000.0:0.0} GB by removing it and the app's Ollama?\n\n" +
            "They're removed after the restart. If you switch back to Balanced or Full, tray > Run setup again downloads them.",
            "Assistant", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    // ---- Backups -------------------------------------------------------------------------------------------------

    readonly StackPanel backupFolderRows = new();

    UIElement BackupsSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Hint("Copies of your folders on a USB drive (best: it survives if the PC breaks) or in any folder, as normal " +
                                "files you can open without the assistant. Only new and changed files are copied each time, and the " +
                                "previous copy of a changed or deleted file is kept 30 days in \"Older versions\", so a mistake can be undone."));

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        var warning = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 4) };
        warning.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        var destination = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        void Refresh()
        {
            // A new place chosen here isn't in use before Save (or Back up now).
            status.Text = edited.BackupDestination != host.Config.BackupDestination
                ? "Backups go here once you press Save or Back up now."
                : host.Backups.StatusText();
            destination.Text = edited.BackupDestination.Length > 0
                ? Path.Combine(edited.BackupDestination, Assistant.Core.Backup.BackupEngine.FolderName)
                : "Not chosen yet";
            string? same = edited.BackupDestination.Length > 0
                ? Assistant.Core.Backup.BackupEngine.SameDriveWarning(
                    edited.BackupFolders.Count > 0 ? edited.BackupFolders : Assistant.Core.Backup.BackupEngine.DefaultFolders(), edited.BackupDestination)
                : null;
            warning.Text = same ?? "";
            warning.Visibility = same is null ? Visibility.Collapsed : Visibility.Visible;
        }
        void OnBackupChanged() => Dispatcher.Invoke(Refresh);
        host.Backups.Changed += OnBackupChanged;
        Closed += (_, _) => host.Backups.Changed -= OnBackupChanged;
        panel.Children.Add(status);

        // Where.
        panel.Children.Add(Heading("Where the copies go"));
        panel.Children.Add(destination);
        panel.Children.Add(warning);
        void Use(string path)
        {
            // On the copy, like every setting here: Save puts it in (with Backups.SetDestination), Cancel drops it.
            edited.BackupDestination = path;
            if (edited.BackupFolders.Count == 0) edited.BackupFolders = [.. Assistant.Core.Backup.BackupEngine.DefaultFolders()];
            Changed();
            ShowBackupFolders();
            Refresh();
        }
        var drives = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var choose = new Button { Content = "Choose a folder…", Style = (Style)FindResource("Ghost"), Margin = new Thickness(0, 0, 6, 6) };
        choose.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "Where should the backups go?" };
            if (dialog.ShowDialog(this) == true) Use(dialog.FolderName);
        };
        TextBlock noDrives = Hint("No USB or other drive is plugged in right now. Plug one in (the list updates when you come back to this window), or choose any folder.");
        // A button per drive that's plugged in now; shown again whenever the window comes back to the front, so a
        // drive plugged in meanwhile appears without reopening Settings.
        string shownDrives = "";
        void ShowDrives()
        {
            IReadOnlyList<Assistant.Core.Backup.BackupDrive> found = Assistant.Core.Backup.BackupEngine.Drives();
            string plugged = string.Join("|", found.Select(item => item.Root + item.Name));
            if (plugged == shownDrives && drives.Children.Count > 0) return;
            shownDrives = plugged;
            drives.Children.Clear();
            foreach (Assistant.Core.Backup.BackupDrive drive in found)
            {
                var button = new Button
                {
                    Content = $"{drive.Root.TrimEnd('\\')} {drive.Name} ({Assistant.Core.Backup.BackupEngine.Size(drive.FreeBytes)} free)",
                    Style = (Style)FindResource("Ghost"),
                    Margin = new Thickness(0, 0, 6, 6),
                };
                string root = drive.Root;
                button.Click += (_, _) => Use(root);
                drives.Children.Add(button);
            }
            drives.Children.Add(choose);
            noDrives.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowDrives();
        Activated += (_, _) => ShowDrives();
        panel.Children.Add(drives);
        panel.Children.Add(noDrives);

        // What.
        panel.Children.Add(Heading("What's backed up"));
        panel.Children.Add(backupFolderRows);
        var add = new Button { Content = "Add a folder…", Style = (Style)FindResource("Ghost"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        add.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "Which folder should be backed up too?" };
            if (dialog.ShowDialog(this) != true) return;
            if (edited.BackupFolders.Count == 0) edited.BackupFolders = [.. Assistant.Core.Backup.BackupEngine.DefaultFolders()];
            if (!edited.BackupFolders.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase)) edited.BackupFolders.Add(dialog.FolderName);
            Changed();
            ShowBackupFolders();
            Refresh();
        };
        panel.Children.Add(add);
        ShowBackupFolders();

        // When.
        panel.Children.Add(Heading("When"));
        panel.Children.Add(Check("Back up by itself once a day, whenever the drive is plugged in (a reminder comes after 7 days without a backup)",
            edited.BackupAuto, value => edited.BackupAuto = value));

        var now = new Button { Content = "Back up now", Style = (Style)FindResource("Primary"), Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 10, 8, 0) };
        var open = new Button { Content = "Open the backup", Style = (Style)FindResource("Ghost"), Margin = new Thickness(0, 10, 8, 0) };
        var stop = new Button { Content = "Stop", Style = (Style)FindResource("Ghost"), Margin = new Thickness(0, 10, 0, 0) };
        now.Click += async (_, _) =>
        {
            if (edited.BackupDestination.Length == 0)
            {
                status.Text = "Choose where the copies go first.";
                return;
            }
            if (!KeepBackupChoices())
            {
                status.Text = "Couldn't save where the copies go (config.json may be open in another program). Try again in a moment.";
                return;
            }
            now.IsEnabled = false;
            Assistant.Core.Backup.BackupOutcome outcome = await host.Backups.RunAsync();
            now.IsEnabled = true;
            Refresh();
            if (outcome.Problem is not null) status.Text = outcome.Problem;
        };
        open.Click += (_, _) =>
        {
            string? where = Assistant.Core.Backup.BackupEngine.Resolve(edited.BackupDestination, edited.BackupId);
            string folder = where is null ? "" : Assistant.Core.Backup.BackupEngine.PcFolder(where);
            if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
            else status.Text = "There's no backup to open yet, or its drive isn't plugged in.";
        };
        stop.Click += (_, _) => host.Backups.Stop();
        var buttons = new WrapPanel();
        buttons.Children.Add(now);
        buttons.Children.Add(open);
        buttons.Children.Add(stop);
        panel.Children.Add(buttons);
        panel.Children.Add(Hint("Files in use are skipped and copied next time. OneDrive files that are only in the cloud aren't downloaded " +
                                "for the backup. Tool folders (node_modules, .vs) are left out. In the chat: \"back up my files\", " +
                                "\"when was my last backup?\", \"also back up D:\\Projects\"."));
        Refresh();
        return panel;
    }

    // Back up now goes where this page shows: a new place or changed folders are put into the shared config and saved
    // first (Cancel doesn't take them back then, as the backup is already there). False when config.json couldn't be written.
    bool KeepBackupChoices()
    {
        string[] backup = [nameof(AppConfig.BackupDestination), nameof(AppConfig.BackupFolders), nameof(AppConfig.BackupAuto)];
        AppConfig live = host.Config;
        AppConfig kept = live.Copy();
        if (SettingsChanges.Apply(live, original, edited, backup).Count == 0) return true;
        host.Backups.SetDestination(live.BackupDestination, save: false); // its id, and the day backups were set up
        if (!live.Save(host.ConfigPath))
        {
            live.CopyFrom(kept);
            return false;
        }
        // The same now on both sides, so Save doesn't put them in again.
        foreach (AppConfig config in new[] { original, edited })
        {
            config.BackupDestination = live.BackupDestination;
            config.BackupId = live.BackupId;
            config.BackupFolders = [.. live.BackupFolders];
            config.BackupAuto = live.BackupAuto;
        }
        ShowBackupFolders();
        return true;
    }

    void ShowBackupFolders()
    {
        backupFolderRows.Children.Clear();
        IReadOnlyList<string> folders = edited.BackupFolders.Count > 0 ? edited.BackupFolders : Assistant.Core.Backup.BackupEngine.DefaultFolders();
        foreach (string folder in folders)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var remove = new Button { Content = "\uE711", Style = (Style)FindResource("IconButton"), ToolTip = "Stop backing up this folder" };
            if (folders.Count == 1)
            {
                // The last folder stays: a backup of nothing isn't a backup. (Add another first to swap it.)
                remove.IsEnabled = false;
                remove.ToolTip = "At least one folder is backed up. Add another one first to remove this one.";
                ToolTipService.SetShowOnDisabled(remove, true);
            }
            DockPanel.SetDock(remove, Dock.Right);
            string path = folder;
            remove.Click += (_, _) =>
            {
                if (edited.BackupFolders.Count == 0) edited.BackupFolders = [.. Assistant.Core.Backup.BackupEngine.DefaultFolders()];
                edited.BackupFolders.RemoveAll(item => item.Equals(path, StringComparison.OrdinalIgnoreCase));
                if (edited.BackupFolders.Count == 0)
                    edited.BackupFolders.Add(path); // at least one folder: an empty list would mean the defaults again
                Changed();
                ShowBackupFolders();
            };
            row.Children.Add(remove);
            row.Children.Add(new TextBlock { Text = folder, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = folder });
            backupFolderRows.Children.Add(row);
        }
    }

    UIElement StartupSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Starting"));
        var startup = Check("Start with Windows (also in Task Manager > Startup apps)", edited.StartWithWindows,
            value => edited.StartWithWindows = value);
        startup.IsEnabled = host.Installed;
        panel.Children.Add(startup);
        if (!host.Installed) panel.Children.Add(Hint("Only the installed app can start with Windows, not a copy run from source."));
        panel.Children.Add(Check("While I play Riot games, only notifications (when League or Valorant opens)",
            edited.QuitForRiotGames, value => edited.QuitForRiotGames = value));
        panel.Children.Add(Hint("So almost nothing of the assistant runs next to Riot Vanguard: it restarts with only new chat messages " +
                                "and finished downloads, told as Voice > During games says (no chat, file search, screen, keys, " +
                                "microphone or local model), and comes back in full when the game closes, even with the Riot Client left in the tray. With During games " +
                                "set to Nothing, it quits instead, and you start it again yourself."));

        return panel;
    }

    UIElement FeaturesSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Web search"));
        string[] engines = ["google", "duckduckgo", "bing"];
        var engine = new ComboBox { Width = 160, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Google", "DuckDuckGo", "Bing" } };
        engine.SelectedIndex = Math.Max(0, Array.IndexOf(engines, edited.SearchEngine));
        engine.SelectionChanged += (_, _) => edited.SearchEngine = engines[Math.Max(0, engine.SelectedIndex)];
        panel.Children.Add(Labeled("Search with", engine));
        panel.Children.Add(Hint("For \"search the web for …\": the search opens in your browser. DuckDuckGo doesn't tie searches to you."));

        panel.Children.Add(Heading("Watching and helping"));
        panel.Children.Add(Check("Activity log (which apps and windows you use, kept 7 days, never sent anywhere)", edited.ActivityLogging,
            value => edited.ActivityLogging = value));
        panel.Children.Add(Check("Game mode (hide and free the GPU while a fullscreen game runs)", edited.GameModeEnabled,
            value => edited.GameModeEnabled = value));
        panel.Children.Add(Check("Hand-raise (a silent \"!\" when you seem stuck)", edited.HandRaiseEnabled,
            value => edited.HandRaiseEnabled = value));
        panel.Children.Add(Check("Tell me when an app is stuck, or after the PC stopped unexpectedly", edited.NoticeTrouble,
            value => edited.NoticeTrouble = value));

        panel.Children.Add(Heading("Moving and making files"));
        panel.Children.Add(Check("Automatic: move, rename and make files without asking first", edited.FileChangesWithoutAsking,
            value => edited.FileChangesWithoutAsking = value));
        panel.Children.Add(Hint("Off (manual): each change shows a card to confirm first. Either way there's an Undo button for 7 days " +
                                "(or say \"undo that\"), nothing is ever overwritten, and Windows' and programs' folders are never touched."));

        panel.Children.Add(Heading("Screensaver"));
        panel.Children.Add(Check("Bounce around the screen before Windows turns it off", edited.ScreensaverEnabled,
            value => edited.ScreensaverEnabled = value));
        TimeSpan? off = Assistant.Core.Activity.Power.ScreenOffAfter();
        panel.Children.Add(Hint(off is { } screenOff
            ? $"Windows turns your screen off after {screenOff.TotalMinutes:0} minutes without input (Windows Settings > System > Power & battery)."
            : $"Windows never turns your screen off, so it starts after {edited.ScreensaverFallbackMinutes} minutes without input."));
        var before = new TextBlock { Width = 70, VerticalAlignment = VerticalAlignment.Center, Text = $"{edited.ScreensaverMinutesBeforeScreenOff} min" };
        var lead = new Slider { Minimum = 1, Maximum = 10, Width = 200, IsSnapToTickEnabled = true, TickFrequency = 1, Value = edited.ScreensaverMinutesBeforeScreenOff };
        lead.ValueChanged += (_, _) =>
        {
            edited.ScreensaverMinutesBeforeScreenOff = (int)lead.Value;
            before.Text = $"{edited.ScreensaverMinutesBeforeScreenOff} min";
            Changed();
        };
        var leadRow = new StackPanel { Orientation = Orientation.Horizontal };
        leadRow.Children.Add(lead);
        leadRow.Children.Add(before);
        panel.Children.Add(Labeled("Start before", leadRow));
        var tryIt = new Button { Content = "Try it now", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        tryIt.Click += (_, _) => host.TryScreensaver();
        panel.Children.Add(tryIt);
        panel.Children.Add(Hint("It starts 2 seconds after the click; keep the mouse still. Any input stops it."));

        return panel;
    }

    UIElement CloudSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Smarter chat (optional, free)"));
        var hint = Hint("Plain conversation goes to a free cloud model, which is much smarter than the local one. Files, screenshots, " +
                        "activity, notes and memory never go there (except about-me facts, if you allow it below). Groq is recommended. ");
        var link = new Hyperlink(new Run("Get a free Groq key")) { NavigateUri = new Uri("https://console.groq.com/keys") };
        link.RequestNavigate += (_, e) =>
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        };
        hint.Inlines.Add(link);
        panel.Children.Add(hint);
        panel.Children.Add(Labeled("Groq key", KeyBox(edited.GroqApiKey, value => edited.GroqApiKey = value)));
        panel.Children.Add(Labeled("OpenRouter key", KeyBox(edited.OpenRouterApiKey, value => edited.OpenRouterApiKey = value)));
        panel.Children.Add(Hint("Keys are saved encrypted for your Windows account, in config.json on this computer only."));
        panel.Children.Add(Check("Look facts up for cloud chat (Wikipedia; web search when you press Search the web; exact sums)",
            edited.CloudWebSearch, value => edited.CloudWebSearch = value));
        panel.Children.Add(Hint("A factual question is looked up on Wikipedia (only the search words go there) and the answer is " +
                                "based on the article, listed under it. \"Search the web\" under an answer lets Groq's model search " +
                                "further, through its search partner; it's slower and uses far more of the free limit."));
        panel.Children.Add(Check("Let cloud chat know about me: your name and the about-me facts that matter for the message",
            edited.CloudKnowsAboutMe, value => edited.CloudKnowsAboutMe = value));
        panel.Children.Add(Hint("Only lines from memory\\about-me.md, picked per message. Places, files, notes, activity and past " +
                                "conversations never go. Every request, with exactly what was sent, is in the sent folder."));
        panel.Children.Add(Check("After a private answer, tell cloud chat only what it was about (\"their calendar\")",
            edited.CloudTopicHints, value => edited.CloudTopicHints = value));
        panel.Children.Add(Hint("Never what you asked or what the answer said: only the topic, so \"should I go?\" after a calendar " +
                                "answer gets \"I can't see your calendar, tell me about it\" instead of a guess."));

        return panel;
    }

    UIElement UpdatesSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Updates"));
        foreach ((string mode, string label) in new[]
                 {
                     ("auto", "Install updates automatically (downloaded quietly, installed the next time the assistant starts)"),
                     ("notify", "Tell me when there's an update, and I'll install it (tray menu > Install version …)"),
                     ("off", "Don't look for updates (Check now below still works)"),
                 })
        {
            var option = new RadioButton
            {
                GroupName = "updates",
                IsChecked = edited.UpdateMode == mode,
                Margin = new Thickness(0, 4, 0, 2),
                Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            };
            option.Checked += (_, _) =>
            {
                edited.UpdateMode = mode;
                Changed();
            };
            panel.Children.Add(option);
        }
        panel.Children.Add(Hint($"This is version {host.Version}."));

        var updateStatus = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 0), MaxWidth = 300 };
        var checkNow = new Button { Content = "Check now", Padding = new Thickness(10, 2, 10, 2) };
        var install = new Button { Content = "Restart to update", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(8, 0, 0, 0) };
        void ShowPending()
        {
            string? pending = host.PendingUpdate();
            install.Visibility = pending is null ? Visibility.Collapsed : Visibility.Visible;
            if (pending is not null) updateStatus.Text = $"Version {pending} is ready to install.";
        }
        checkNow.Click += async (_, _) =>
        {
            checkNow.IsEnabled = false;
            updateStatus.Text = "Checking…";
            updateStatus.Text = await host.CheckForUpdates();
            checkNow.IsEnabled = true;
            ShowPending();
        };
        install.Click += (_, _) =>
        {
            // Keep the settings changes; the restart that installs the update applies them all.
            if (!Commit()) return;
            Close();
            host.RestartToUpdate();
        };
        ShowPending();
        var updateRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
        updateRow.Children.Add(checkNow);
        updateRow.Children.Add(install);
        updateRow.Children.Add(updateStatus);
        panel.Children.Add(updateRow);

        return panel;
    }

    UIElement DataSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Your data"));
        panel.Children.Add(Hint("Uninstalling the app keeps Documents\\Assistant (memory, settings, logs) in case you come back. " +
                                "To remove it all now, use this button. The assistant closes afterwards and starts fresh next time."));
        var delete = new Button { Content = "Delete all my data…", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
        delete.SetResourceReference(ForegroundProperty, "Bad");
        delete.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Delete everything in Documents\\Assistant: memory, settings, activity and chat logs? This can't be undone.",
                    "Delete all my data", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            saved = true; // nothing to put back
            Close();
            host.DeleteAllData();
        };
        panel.Children.Add(delete);
        return panel;
    }

    // What each part uses right now, refreshed every 2 seconds while Settings is open.
    UIElement ResourceTable()
    {
        var table = new Grid { Margin = new Thickness(0, 8, 0, 4) };
        foreach (double width in new[] { 170.0, 70, 60 }) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        async Task RefreshAsync()
        {
            IReadOnlyList<Assistant.Core.Diagnostics.ResourceUsage> usage;
            try
            {
                usage = await host.Resources();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return;
            }
            table.Children.Clear();
            table.RowDefinitions.Clear();
            AddRow(0, "Using now", "Memory", "CPU", "", header: true);
            for (int i = 0; i < usage.Count; i++)
            {
                var part = usage[i];
                AddRow(i + 1, part.Part, part.Running ? $"{part.MemoryMb:0} MB" : "–", part.Running ? $"{part.CpuPercent:0.0}%" : "–", part.Note);
            }
        }
        void AddRow(int row, string part, string memory, string cpu, string note, bool header = false)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string[] cells = [part, memory, cpu, note];
            for (int column = 0; column < cells.Length; column++)
            {
                var cell = new TextBlock
                {
                    Text = cells[column],
                    FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 6, 1),
                };
                cell.SetResourceReference(TextBlock.ForegroundProperty, column == 3 ? "Muted" : "Ink");
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                table.Children.Add(cell);
            }
        }

        timer.Tick += async (_, _) => await RefreshAsync();
        bool closed = false; // closed before the first sample came back: the timer must not start (it would keep the window alive)
        Loaded += async (_, _) =>
        {
            await RefreshAsync();
            if (!closed) timer.Start();
        };
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
        };
        return table;
    }

    PasswordBox KeyBox(string value, Action<string> set)
    {
        var box = new PasswordBox { Width = 300, Password = value };
        box.PasswordChanged += (_, _) =>
        {
            set(box.Password.Trim());
            Changed(needsRestart: true);
        };
        return box;
    }

    // ---- Saving and previewing -------------------------------------------------------------------

    void Changed(string? mood = null, bool needsRestart = false)
    {
        host.ApplyLive(edited);
        if (mood is not null && Enum.TryParse(mood, out Mood shown)) host.PreviewMood(shown);
        if (needsRestart) restartNote.Visibility = Visibility.Visible;
    }

    void Changed(bool needsRestart) => Changed(null, needsRestart);

    void Save()
    {
        if (!Commit()) return;

        bool restart = restartNote.Visibility == Visibility.Visible
            && MessageBox.Show(this, "Some changes apply after a restart. Restart the assistant now?", "Assistant",
                               MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        Close();
        if (restart) host.Restart();
    }

    // What was changed here goes into the app's shared config, which is saved and shown. Settings changed elsewhere while
    // the window was open keep their new values. False (and a message) when config.json couldn't be written.
    bool Commit()
    {
        edited.Shortcuts.RemoveAll(shortcut => shortcut.Keys.Length == 0 && shortcut.Command.Length == 0); // rows left empty
        AppConfig live = host.Config;
        AppConfig kept = live.Copy(); // to put back if it can't be saved
        IReadOnlyList<string> applied = SettingsChanges.Apply(live, original, edited);
        if (applied.Contains(nameof(AppConfig.BackupDestination)) && live.BackupDestination.Length > 0)
            host.Backups.SetDestination(live.BackupDestination, save: false); // its id, and the day backups were set up
        if (!live.Save(host.ConfigPath))
        {
            live.CopyFrom(kept);
            MessageBox.Show(this, "Couldn't save the settings (config.json may be open in another program). Try again in a moment.", "Assistant");
            return false;
        }
        saved = true;
        host.ApplyLive(live);
        return true;
    }

    // ---- Small builders --------------------------------------------------------------------------

    // A page: its name as a title, then the content, scrolling, at a comfortable reading width.
    void AddPage(TabControl tabs, string title, UIElement content)
    {
        var page = new StackPanel { Margin = new Thickness(28, 20, 28, 24), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
        page.Children.Add(content);
        tabs.Items.Add(new TabItem
        {
            Header = title,
            Style = (Style)FindResource("SideNavItem"),
            Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        });
    }

    static StackPanel Stack(params UIElement[] parts)
    {
        var stack = new StackPanel();
        foreach (UIElement part in parts) stack.Children.Add(part);
        return stack;
    }

    static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 20, 0, 6) };

    static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return hint;
    }

    static UIElement Labeled(string label, UIElement control)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 5) };
        row.Children.Add(new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(control);
        return row;
    }

    CheckBox Check(string text, bool value, Action<bool> set, bool needsRestart = false)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, Margin = new Thickness(0, 4, 0, 4) };
        box.Click += (_, _) =>
        {
            set(box.IsChecked == true);
            Changed(needsRestart);
        };
        return box;
    }

    static SolidColorBrush Fill(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
