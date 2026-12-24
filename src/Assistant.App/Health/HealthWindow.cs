using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Assistant.Core.Actions;
using Assistant.Core.Health;

namespace Assistant.App.Health;

/// <summary>
/// The full check-up's report. Opens at once and fills in while the checks run: the verdict, the local model's opinion,
/// what needs attention with its fixes as buttons, what's worth knowing, and what's fine, folded away. It's an answer, so
/// all of it is in the language the check-up was asked in. Closing it doesn't stop the check-up.
/// </summary>
sealed class HealthWindow : Window
{
    readonly bool bg;
    readonly Func<ActionIntent, Task<ActionReply?>> run;
    HealthReport? shown;

    readonly TextBlock verdict = Words("", 19, FontWeights.SemiBold);
    readonly TextBlock status = Words("", 13);
    readonly ProgressBar progress = new() { IsIndeterminate = true, Margin = new Thickness(0, 10, 0, 6) };
    readonly StackPanel steps = new();
    readonly StackPanel busy = new() { Margin = new Thickness(0, 6, 0, 0) };
    readonly StackPanel opinion = new();
    readonly StackPanel attention = new(), notes = new(), unknown = new(), fine = new();
    readonly Button copy, again;
    readonly TextBlock footNote = Words("", 12);

    // A finding keeps its card while the report fills in: what a button answered under it stays, and so does the focus.
    readonly Dictionary<HealthFinding, UIElement> cards = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<HealthArea> unfolded = []; // stay open when more results come in

    public bool Bulgarian => bg;

    string T(string english, string bulgarian) => bg ? bulgarian : english;

    /// <param name="run">A finding's button: runs it like the chat does.</param>
    /// <param name="again">Starts a new check-up; returns why not, or "".</param>
    public HealthWindow(bool bg, Func<ActionIntent, Task<ActionReply?>> run, Func<string> again, Action skipScan)
    {
        this.bg = bg;
        this.run = run;

        Title = T("PC check-up", "Проверка на компютъра");
        Icon = Shell.WindowIcon;
        Width = 720;
        Height = 700;
        MinWidth = 460;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontSize = 13;
        FontFamily = Theme.UiFont;
        SetResourceReference(BackgroundProperty, "Paper");
        SetResourceReference(ForegroundProperty, "Ink");

        // Screen readers say these when they change.
        AutomationProperties.SetLiveSetting(verdict, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(footNote, AutomationLiveSetting.Polite);
        AutomationProperties.SetHeadingLevel(verdict, AutomationHeadingLevel.Level1);
        AutomationProperties.SetName(progress, T("Checking", "Проверявам"));

        var skip = new Button
        {
            Content = T("Skip the virus scan", "Пропусни сканирането за вируси"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0),
        };
        skip.Click += (_, _) =>
        {
            skip.IsEnabled = false;
            skipScan();
        };
        busy.Children.Add(status);
        busy.Children.Add(progress);
        busy.Children.Add(steps);
        busy.Children.Add(skip);
        busy.IsVisibleChanged += (_, _) => skip.IsEnabled = true; // for the next check-up

        var page = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        foreach (UIElement part in new UIElement[] { verdict, busy, opinion, attention, notes, unknown, fine }) page.Children.Add(part);
        var scroller = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        this.again = new Button { Content = T("Check again", "Провери пак") };
        this.again.Click += (_, _) => Say(again());
        copy = new Button { Content = T("Copy the report", "Копирай доклада"), Margin = new Thickness(8, 0, 0, 0), ToolTip = T("As plain text, to send to someone who helps you", "Като обикновен текст, за да го пратиш на някого, който ти помага") };
        copy.Click += (_, _) => CopyReport();
        var close = new Button { Content = T("Close", "Затвори"), IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        close.Click += (_, _) => Close();
        footNote.VerticalAlignment = VerticalAlignment.Center;
        footNote.Margin = new Thickness(0, 0, 12, 0);
        footNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

        var buttons = new DockPanel { Margin = new Thickness(16, 10, 16, 12) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (Button button in new[] { this.again, copy, close }) right.Children.Add(button);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        buttons.Children.Add(footNote);
        var bar = new Border { Child = buttons, BorderThickness = new Thickness(0, 1, 0, 0) };
        bar.SetResourceReference(Border.BorderBrushProperty, "Line");

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(scroller);
        Content = root;
        // The keyboard starts on the report (arrows scroll), not on a button: the Enter that sent the message may still be down.
        Loaded += (_, _) => scroller.Focus();
    }

    // ---- Filling in ----------------------------------------------------------------------------------------------------

    public void Update(HealthReport report)
    {
        // A verdict before the checks are in would only be guessing; the scan at the end can still add to it.
        bool checksIn = report.Finished || report.Done.Contains(HealthStep.Software) && report.Done.Contains(HealthStep.Hardware);
        Set(verdict, checksIn ? report.Verdict : T("Checking your whole PC…", "Проверявам целия компютър…"));

        if (shown is { Finished: true } && !report.Finished) Say(""); // a new check-up: last time's "Copied" goes
        busy.Visibility = report.Finished ? Visibility.Collapsed : Visibility.Visible;
        again.IsEnabled = copy.IsEnabled = report.Finished;
        if (!report.Finished)
        {
            Set(status, report.Running.Count == 0 ? "" : T("Now: ", "Сега: ") + string.Join("; ", report.Running.Select(report.StepName)));
            steps.Children.Clear();
            foreach (HealthStep step in Enum.GetValues<HealthStep>())
            {
                if (step == HealthStep.Opinion && report.OpinionState == OpinionState.Lite) continue;
                bool done = report.Done.Contains(step);
                TextBlock line = Words($"{(done ? "✓" : report.Running.Contains(step) ? "…" : "·")}  {report.StepName(step)}", 12);
                line.SetResourceReference(TextBlock.ForegroundProperty, done ? "Good" : "Muted");
                AutomationProperties.SetName(line, $"{report.StepName(step)}: {(done ? T("done", "готово") : report.Running.Contains(step) ? T("running", "върви") : T("waiting", "чака"))}");
                steps.Children.Add(line);
            }
        }

        if (!ReferenceEquals(shown?.Opinion, report.Opinion) || shown?.OpinionState != report.OpinionState || shown.Finished != report.Finished) ShowOpinion(report);

        foreach (HealthFinding old in cards.Keys.Where(card => !report.Findings.Contains(card, ReferenceEqualityComparer.Instance)).ToList()) cards.Remove(old);
        Fill(attention, report.AttentionHeading, report.Attention, report);
        Fill(notes, report.LevelName(HealthLevel.Note), report.Of(HealthLevel.Note), report);
        Fill(unknown, report.LevelName(HealthLevel.Unknown), report.Of(HealthLevel.Unknown), report);
        if (!SameFine(shown, report)) ShowFine(report);
        shown = report;
    }

    static bool SameFine(HealthReport? before, HealthReport now) =>
        before is not null && before.Of(HealthLevel.Good).SequenceEqual(now.Of(HealthLevel.Good));

    void ShowOpinion(HealthReport report)
    {
        opinion.Children.Clear();
        opinion.Children.Add(Heading(report.OpinionHeading));
        if (report.Opinion is not null)
        {
            TextBlock warning = Words(report.OpinionWarning, 12);
            warning.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            opinion.Children.Add(warning);
        }
        var lines = new StackPanel();
        foreach (string line in report.OpinionLines)
        {
            TextBlock text = Words(line, 13);
            text.Margin = new Thickness(0, 3, 0, 3);
            if (report.Opinion is null) text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            lines.Children.Add(text);
        }
        opinion.Children.Add(Boxed(lines, "Field"));
    }

    // A heading and a card per finding, adding and removing only what changed.
    void Fill(StackPanel panel, string heading, IReadOnlyList<HealthFinding> findings, HealthReport report)
    {
        if (findings.Count == 0)
        {
            panel.Children.Clear();
            return;
        }
        if (panel.Children.Count == 0) panel.Children.Add(Heading(heading));
        List<UIElement> wanted = [panel.Children[0], .. findings.Select(finding => cards.TryGetValue(finding, out UIElement? card) ? card : cards[finding] = Card(finding, report))];
        for (int i = panel.Children.Count - 1; i > 0; i--)
        {
            if (!wanted.Contains(panel.Children[i])) panel.Children.RemoveAt(i);
        }
        for (int i = 1; i < wanted.Count; i++)
        {
            if (i == panel.Children.Count || panel.Children[i] != wanted[i]) panel.Children.Insert(i, wanted[i]);
        }
    }

    UIElement Card(HealthFinding finding, HealthReport report)
    {
        string color = finding.Level switch { HealthLevel.Problem => "Bad", HealthLevel.Warning => "Warn", _ => "Muted" };
        var card = new StackPanel();
        string area = report.AreaName(finding.Area) == finding.Title ? "" : report.AreaName(finding.Area); // the title already says it
        string level = finding.Level is HealthLevel.Note or HealthLevel.Unknown ? "" : report.LevelName(finding.Level);
        string labelText = string.Join(" · ", new[] { level, area }.Where(part => part.Length > 0));
        if (labelText.Length > 0)
        {
            TextBlock label = Words(labelText, 12, FontWeights.SemiBold);
            label.SetResourceReference(TextBlock.ForegroundProperty, color);
            card.Children.Add(label);
        }
        TextBlock title = Words(finding.Title, 14, FontWeights.SemiBold);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level3);
        card.Children.Add(title);
        if (finding.Detail.Length > 0) card.Children.Add(Words(finding.Detail, 13));

        if (finding.Options.Count > 0)
        {
            var answer = new StackPanel(); // under the finding: what the last pressed button did
            card.Children.Add(Buttons(finding.Options, finding.Title, answer, clearAfter: false));
            card.Children.Add(answer);
        }
        return Boxed(card, "Line");
    }

    WrapPanel Buttons(IReadOnlyList<ActionOption> options, string about, StackPanel answer, bool clearAfter)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (ActionOption option in options)
        {
            var button = new Button { Content = new TextBlock { Text = option.Label, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 0, 8, 6) };
            AutomationProperties.SetName(button, option.Label);
            AutomationProperties.SetHelpText(button, about);
            button.Click += async (_, _) => await PressAsync(option, about, row, answer, clearAfter);
            row.Children.Add(button);
        }
        return row;
    }

    // Like the chat: the group is off while it works, and a question's own buttons (clearAfter) can't be pressed twice.
    async Task PressAsync(ActionOption option, string about, WrapPanel row, StackPanel answer, bool clearAfter)
    {
        if (option.Intent is not { } intent)
        {
            answer.Children.Clear();
            return;
        }
        row.IsEnabled = false;
        try
        {
            ActionReply? reply = await run(intent);
            answer.Children.Clear();
            TextBlock said = Words(reply?.Text ?? T("I couldn't do that anymore.", "Това вече не може да се направи."), 13);
            AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
            var inside = new StackPanel();
            inside.Children.Add(said);
            if (reply is { Options.Count: > 0 }) inside.Children.Add(Buttons(reply.Options, about, answer, clearAfter: true));
            answer.Children.Add(Boxed(inside, "Field"));
            Announce(said);
        }
        finally
        {
            if (!clearAfter) row.IsEnabled = true;
        }
    }

    // What's fine: a fold per area, closed.
    void ShowFine(HealthReport report)
    {
        fine.Children.Clear();
        IReadOnlyList<HealthFinding> good = report.Of(HealthLevel.Good);
        if (good.Count == 0) return;
        fine.Children.Add(Heading(report.LevelName(HealthLevel.Good)));
        foreach (IGrouping<HealthArea, HealthFinding> area in good.GroupBy(finding => finding.Area))
        {
            var list = new StackPanel { Margin = new Thickness(26, 4, 0, 8) };
            foreach (HealthFinding finding in area)
            {
                TextBlock title = Words("✓  " + finding.Title, 13, FontWeights.Medium);
                AutomationProperties.SetName(title, finding.Title);
                list.Children.Add(title);
                if (finding.Detail.Length == 0) continue;
                TextBlock detail = Words(finding.Detail, 12);
                detail.Margin = new Thickness(18, 0, 0, 6);
                detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                list.Children.Add(detail);
            }
            string header = $"{report.AreaName(area.Key)} ({area.Count()})";
            var fold = new Expander { Header = header, Content = list, IsExpanded = unfolded.Contains(area.Key), Margin = new Thickness(0, 2, 0, 2) };
            fold.Expanded += (_, _) => unfolded.Add(area.Key);
            fold.Collapsed += (_, _) => unfolded.Remove(area.Key);
            // Windows' own style writes in black, also on dark.
            fold.SetResourceReference(ForegroundProperty, "Ink");
            AutomationProperties.SetName(fold, header);
            fine.Children.Add(fold);
        }
    }

    // ---- The foot ------------------------------------------------------------------------------------------------------

    void CopyReport()
    {
        if (shown is null) return;
        try
        {
            Clipboard.SetText(shown.AsText());
            Say(T("Copied. Paste it in a message.", "Копирано. Постави го в съобщение."));
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Say(T("The clipboard is busy. Try again.", "Клипбордът е зает. Опитай пак."));
        }
    }

    void Say(string text) => Set(footNote, text);

    // ---- Small builders ------------------------------------------------------------------------------------------------

    static void Set(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;
        if (text.Length > 0) Announce(block);
    }

    static void Announce(TextBlock block)
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(block)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    static TextBlock Words(string text, double size, FontWeight? weight = null) =>
        new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };

    static TextBlock Heading(string text)
    {
        TextBlock heading = Words(text, 15, FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 20, 0, 6);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        return heading;
    }

    /// <param name="color">"Line": outlined. "Field": a quiet fill.</param>
    static Border Boxed(UIElement content, string color)
    {
        var box = new Border { Child = content, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 4, 0, 4) };
        if (color == "Field") box.SetResourceReference(Border.BackgroundProperty, "Field");
        else
        {
            box.BorderThickness = new Thickness(1.5);
            box.SetResourceReference(Border.BorderBrushProperty, color);
        }
        return box;
    }
}
