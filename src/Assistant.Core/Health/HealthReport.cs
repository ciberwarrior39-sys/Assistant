using System.Globalization;
using System.Text;
using Assistant.Core.Actions;

namespace Assistant.Core.Health;

/// <summary>The parts of the full check-up, in the order they run (hardware and software together).</summary>
public enum HealthStep { Hardware, Software, Updates, Opinion, Scan }

/// <summary>The local model's opinion: there, still to come, or why there's none.</summary>
public enum OpinionState { Waiting, Given, Weekly, Lite, NotAnswering, Unusable, Stopped }

/// <summary>
/// A check-up's results, finished or still filling in, and every sentence written about them as a whole: the verdict, the
/// chat's short answer and the text to copy. All of it comes from the checks; the local model's words are kept apart
/// under their own heading. In the language it was asked in.
/// </summary>
public sealed record HealthReport(DateTime At, bool Bulgarian, IReadOnlyList<HealthFinding> Findings)
{
    const int ShownInChat = 3;
    const int ShownApps = 8; // names per line of the model's look at the apps

    public ModelOpinion? Opinion { get; init; }
    public OpinionState OpinionState { get; init; }
    public IReadOnlyList<HealthStep> Running { get; init; } = [];
    public IReadOnlyList<HealthStep> Done { get; init; } = [];
    public bool Finished { get; init; }

    /// <summary>A game started (or the app closed) before it was done.</summary>
    public bool Stopped { get; init; }

    string T(string english, string bulgarian) => Bulgarian ? bulgarian : english;

    // ---- What goes where -----------------------------------------------------------------------------------------------

    /// <summary>Needs attention: problems, then warnings.</summary>
    public IReadOnlyList<HealthFinding> Attention => [.. Findings.Where(NeedsAttention).OrderByDescending(finding => finding.Level).ThenBy(finding => finding.Area)];

    public static bool NeedsAttention(HealthFinding finding) => finding.Level is HealthLevel.Problem or HealthLevel.Warning;

    /// <summary>The findings of one level, by area.</summary>
    public IReadOnlyList<HealthFinding> Of(HealthLevel level) => [.. Findings.Where(finding => finding.Level == level).OrderBy(finding => finding.Area)];

    // ---- Words ---------------------------------------------------------------------------------------------------------

    /// <summary>One sentence: how the PC is doing, with the counts.</summary>
    public string Verdict
    {
        get
        {
            int problems = Of(HealthLevel.Problem).Count, warnings = Of(HealthLevel.Warning).Count, notes = Of(HealthLevel.Note).Count,
                good = Of(HealthLevel.Good).Count, unknown = Of(HealthLevel.Unknown).Count;
            string later = T($"{warnings} thing{(warnings == 1 ? "" : "s")} to fix when you can", $"{(warnings == 1 ? "1 нещо" : $"{warnings} неща")} за оправяне, когато имаш време");
            string head = problems > 0
                ? T($"{problems} problem{(problems == 1 ? "" : "s")} to fix now", $"Има {(problems == 1 ? "1 проблем" : $"{problems} проблема")} за оправяне още сега") +
                  (warnings > 0 ? T(" and ", " и ") + later : "")
                : warnings > 0 ? T($"Nothing urgent, but {later}", $"Няма нищо спешно, но има {later}")
                // Mostly unread isn't "fine".
                : good <= unknown ? T("I couldn't check enough to say how this PC is doing", "Не успях да проверя достатъчно, за да кажа как е компютърът")
                : T("This PC is in good shape", "Компютърът е в добра форма");
            var counts = new List<string>();
            if (good > 0) counts.Add(T($"{good} check{(good == 1 ? "" : "s")} came out fine", good == 1 ? "1 проверка е наред" : $"{good} проверки са наред"));
            if (notes > 0) counts.Add(T($"{notes} worth knowing", notes == 1 ? "1 нещо е добре да знаеш" : $"{notes} неща е добре да знаеш"));
            if (unknown > 0) counts.Add(T($"{unknown} not checked", unknown == 1 ? "1 не е проверено" : $"{unknown} не са проверени"));
            return head + (counts.Count > 0 ? ": " + string.Join(", ", counts) : "") + ".";
        }
    }

    /// <summary>The chat's answer when it's done: the verdict, the worst three, and the way to the rest.</summary>
    public ActionReply Summary()
    {
        var text = new StringBuilder(Stopped
            ? T("The check-up stopped before the end, because a game or something else full screen started. So far: ", "Проверката спря преди края, защото се пусна игра или нещо друго на цял екран. Дотук: ")
            : T("The check-up is done. ", "Проверката е готова. "));
        text.Append(Verdict);
        AddTop(text);
        return new ActionReply(text.ToString()) { Options = [ShowButton] };
    }

    /// <summary>The quiet weekly look found something new (only these are named).</summary>
    public ActionReply WeeklyNote(IReadOnlyList<HealthFinding> news)
    {
        var text = new StringBuilder(T("I take a quick look at this PC once a week, and this time something needs your attention:",
                                       "Веднъж седмично преглеждам набързо компютъра и този път има нещо, на което да обърнеш внимание:"));
        AddTop(text, news);
        return new ActionReply(text.ToString()) { Options = [ShowButton] };
    }

    ActionOption ShowButton => new(T("Show the report", "Покажи доклада"), new ShowHealthReport(Bulgarian));

    void AddTop(StringBuilder text, IReadOnlyList<HealthFinding>? which = null)
    {
        IReadOnlyList<HealthFinding> list = which ?? Attention;
        if (list.Count == 0) return;
        text.Append('\n');
        foreach (HealthFinding finding in list.Take(ShownInChat)) text.Append("\n- ").Append(finding.Title);
        if (list.Count > ShownInChat) text.Append("\n- ").Append(T($"and {list.Count - ShownInChat} more in the report", $"и още {list.Count - ShownInChat} в доклада"));
    }

    public string OpinionHeading => T("The local AI's opinion", "Мнението на локалния AI");

    public string OpinionWarning => T("Written by the small AI model on this PC. It can be wrong: go by the checks, which are done by code.",
                                      "Написано е от малкия AI модел на този компютър. Може да греши: водещи са проверките, които се правят от код.");

    /// <summary>The opinion line by line, or the one line saying why there's none.</summary>
    public IReadOnlyList<string> OpinionLines
    {
        get
        {
            if (Opinion is null) return [NoOpinion];
            string Title(string id) => Findings.FirstOrDefault(finding => finding.Id == id)?.Title.TrimEnd('.') ?? id;
            var lines = new List<string>();
            if (Opinion.Summary.Length > 0) lines.Add(Opinion.Summary);
            if (Opinion.First.Count > 0) lines.Add(T("What it would do first:", "С какво би започнал:"));
            lines.AddRange(Opinion.First.Select((step, index) => $"{index + 1}. {Title(step.Id)}: {step.Why}"));
            lines.AddRange(Opinion.Connections.Select(link => $"{string.Join(" + ", link.Ids.Select(Title))}: {link.Text}"));
            void Apps(AppKind kind, string label)
            {
                List<string> names = [.. Opinion.Apps.Where(app => app.Kind == kind).Select(app => app.Name)];
                if (names.Count == 0) return;
                string more = names.Count > ShownApps ? T($" and {names.Count - ShownApps} more", $" и още {names.Count - ShownApps}") : "";
                lines.Add($"{label}: {string.Join(", ", names.Take(ShownApps))}{more}.");
            }
            Apps(AppKind.WorthALook, T("Apps it would look at twice (do you still need them, and did you install them yourself?)", "Програми, на които би хвърлил втори поглед (още ли ти трябват и ти ли си ги инсталирал?)"));
            Apps(AppKind.Unknown, T("Apps it doesn't know", "Програми, които не познава"));
            return lines;
        }
    }

    string NoOpinion => OpinionState switch
    {
        OpinionState.Waiting => T("It looks at the results once the checks are in.", "Ще погледне резултатите, щом проверките са готови."),
        OpinionState.Weekly => T("This was the quick weekly look, done by code only. \"Check again\" runs the full check-up, with the local AI.",
                                 "Това е бързият седмичен преглед, направен само от код. „Провери пак“ пуска пълната проверка, с локалния AI."),
        OpinionState.Lite => T("The local AI is off in Lite mode, so there's no opinion. All the checks were done by code.",
                               "В режим Lite локалният AI е изключен, затова няма мнение. Всички проверки са направени от код."),
        OpinionState.Unusable => T("The local AI answered, but not in a form I can use, so there's no opinion. All the checks were done by code.",
                                   "Локалният AI отговори, но не така, че да мога да го използвам, затова няма мнение. Всички проверки са направени от код."),
        OpinionState.Stopped => T("The check-up stopped before the local AI had its turn.", "Проверката спря, преди да дойде ред на локалния AI."),
        _ => T("The local AI wasn't available (it isn't running, or it took too long), so there's no opinion. All the checks were done by code.",
               "Локалният AI не беше на разположение (не работи или се забави твърде много), затова няма мнение. Всички проверки са направени от код."),
    };

    // ---- Names ---------------------------------------------------------------------------------------------------------

    public string AreaName(HealthArea area) => area switch
    {
        HealthArea.Security => T("Security and backups", "Сигурност и резервни копия"),
        HealthArea.Windows => "Windows",
        HealthArea.Apps => T("Apps", "Програми"),
        HealthArea.Processor => T("Processor", "Процесор"),
        HealthArea.Memory => T("Memory", "Памет"),
        HealthArea.Disks => T("Disks", "Дискове"),
        HealthArea.Graphics => T("Graphics", "Графика"),
        HealthArea.Battery => T("Battery", "Батерия"),
        HealthArea.Devices => T("Devices", "Устройства"),
        _ => T("Internet", "Интернет"),
    };

    public string LevelName(HealthLevel level) => level switch
    {
        HealthLevel.Problem => T("Fix now", "Оправи сега"),
        HealthLevel.Warning => T("Fix when you can", "Оправи, когато можеш"),
        HealthLevel.Note => T("Worth knowing", "Добре е да знаеш"),
        HealthLevel.Good => T("Fine", "Наред"),
        _ => T("Not checked", "Не е проверено"),
    };

    public string StepName(HealthStep step) => step switch
    {
        HealthStep.Hardware => T("Hardware: processor, memory, disks, battery, devices", "Хардуер: процесор, памет, дискове, батерия, устройства"),
        HealthStep.Software => T("Windows, security and apps", "Windows, сигурност и програми"),
        HealthStep.Updates => T("Newer versions of your apps", "По-нови версии на програмите ти"),
        HealthStep.Opinion => T("The local AI looks at the results", "Локалният AI преглежда резултатите"),
        _ => T("Quick virus scan with Microsoft Defender (a few minutes; Defender removes what it finds)", "Бързо сканиране за вируси с Microsoft Defender (няколко минути; Defender премахва каквото открие)"),
    };

    /// <summary>A part that failed or ran out of time: said, and nothing else is lost.</summary>
    public static HealthFinding Failed(HealthStep step, bool bg)
    {
        HealthArea area = step switch { HealthStep.Hardware => HealthArea.Devices, HealthStep.Updates => HealthArea.Apps, HealthStep.Scan => HealthArea.Security, _ => HealthArea.Windows };
        string title = step switch
        {
            HealthStep.Hardware => bg ? "Хардуерът не можа да се провери" : "The hardware couldn't be checked",
            HealthStep.Updates => bg ? "Не можах да проверя за по-нови версии на програмите" : "I couldn't look for newer versions of your apps",
            HealthStep.Scan => bg ? "Сканирането за вируси не завърши" : "The virus scan didn't finish",
            _ => bg ? "Windows и програмите не можаха да се проверят" : "Windows and the apps couldn't be checked",
        };
        return new HealthFinding($"failed-{step.ToString().ToLowerInvariant()}", area, HealthLevel.Unknown, title,
            step == HealthStep.Scan
                ? bg ? "Не приключи до един час или нещо се обърка. Това не значи, че има вирус. Пусни сканиране от „Защита в Windows“ и го остави да работи."
                     : "It took over an hour, or something went wrong. That doesn't mean there's a virus. Start a scan in Windows Security and let it run."
            : bg ? "Нещо се обърка или отне твърде много време. Това не значи, че има проблем. Опитай пак по-късно."
               : "Something went wrong or it took too long. That doesn't mean there's a problem. Try again later.",
            $"The {step} check failed or timed out; nothing is known about it.");
    }

    public static HealthFinding ScanSkipped(bool bg) => new("scan-skipped", HealthArea.Security, HealthLevel.Unknown,
        bg ? "Сканирането за вируси беше пропуснато" : "The virus scan was skipped",
        bg ? "„Провери пак“ го пуска отново." : "\"Check again\" runs it.", "The virus scan was skipped by the user.");

    // ---- To copy -------------------------------------------------------------------------------------------------------

    /// <summary>All of it as plain text, for sending to someone who helps.</summary>
    public string AsText()
    {
        var text = new StringBuilder();
        text.AppendLine($"{T("PC check-up", "Проверка на компютъра")}, {At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
        text.AppendLine(Verdict);
        if (!Finished || Stopped) text.AppendLine(T("(not finished)", "(не е завършена)"));

        text.AppendLine().AppendLine($"== {OpinionHeading} ==");
        if (Opinion is not null) text.AppendLine($"({OpinionWarning})");
        foreach (string line in OpinionLines) text.AppendLine(line);

        void Details(string heading, IReadOnlyList<HealthFinding> findings, bool level)
        {
            if (findings.Count == 0) return;
            text.AppendLine().AppendLine($"== {heading} ==");
            foreach (HealthFinding finding in findings)
            {
                string area = AreaName(finding.Area);
                text.AppendLine($"- {(level ? $"[{LevelName(finding.Level)}] " : "")}{(finding.Title == area ? area : $"{area}: {finding.Title}")}");
                if (finding.Detail.Length > 0) text.AppendLine("  " + finding.Detail.ReplaceLineEndings(Environment.NewLine + "  "));
            }
        }
        Details(AttentionHeading, Attention, level: true);
        Details(LevelName(HealthLevel.Note), Of(HealthLevel.Note), level: false);
        Details(LevelName(HealthLevel.Unknown), Of(HealthLevel.Unknown), level: false);
        Details(LevelName(HealthLevel.Good), Of(HealthLevel.Good), level: false);
        return text.ToString().TrimEnd();
    }

    public string AttentionHeading => T("Needs attention", "Има нужда от внимание");
}
