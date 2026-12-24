using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Assistant.Core.Actions;
using Assistant.Core.Activity;

namespace Assistant.Core.Trouble;

/// <summary>One entry of Windows' event log. Data: its values as text, in the event's own order; bytes as hex.</summary>
public sealed record LogEvent(DateTime Time, string Source, int Id, IReadOnlyList<string> Data)
{
    public string this[int index] => index < Data.Count ? Data[index] : "";
}

/// <summary>Why the PC went off or restarted. From BlueScreen on nobody asked for it.</summary>
public enum StopKind { Updates, Person, Command, Program, BlueScreen, Overheated, Battery, PowerButtonHeld, Sudden }

/// <summary>One restart or shutdown. Code: the blue screen's. Program: who asked, for a Program. HardwareError: Windows logged one around it.</summary>
public sealed record PcStop(DateTime Time, StopKind Kind, uint Code = 0, string Program = "", bool HardwareError = false)
{
    public bool Unwanted => Kind >= StopKind.BlueScreen;
}

/// <summary>A program that crashed (closed by itself) or hung until it was closed. OfWindows: a part of Windows, so it can't be reinstalled.</summary>
public sealed record CrashedApp(string Name, string Exe, int Crashes, int Hangs, DateTime Last, bool OfWindows);

/// <summary>
/// "Why did my PC restart?" and "why did Word crash?": turns Windows' own log entries into plain words. What the log can't
/// tell (whether the power went or the PC froze) is said, not guessed.
/// </summary>
public static partial class CrashReport
{
    /// <summary>How far back the log is read, and what "the last two weeks" in the replies means.</summary>
    public const int Days = 14;

    public const string KernelPower = "Microsoft-Windows-Kernel-Power";
    public const string BlueScreenReport = "Microsoft-Windows-WER-SystemErrorReporting";
    public const string BlueScreenReportOld = "BugCheck";
    public const string EventLogItself = "EventLog";
    public const string RestartRequest = "User32";
    public const string Hardware = "Microsoft-Windows-WHEA-Logger";
    public const string AppError = "Application Error";
    public const string AppHang = "Application Hang";
    public const string DotNet = ".NET Runtime";

    const int Often = 3;       // this many times in two weeks is no longer a one-off
    const int ManyApps = 4;    // this many different programs crashing points to the PC
    const int ShownApps = 5;

    static readonly TimeSpan SameStart = TimeSpan.FromMinutes(30);   // what one start of Windows notes about the stop before it
    static readonly TimeSpan SameRequest = TimeSpan.FromMinutes(15); // an update restarts in several steps
    static readonly TimeSpan JustBefore = TimeSpan.FromMinutes(15);

    // ---- Reading the log's entries ------------------------------------------------------------------------------

    /// <summary>The restarts and shutdowns in the System log's entries, oldest first.</summary>
    public static List<PcStop> Stops(IEnumerable<LogEvent> events)
    {
        List<LogEvent> all = events.OrderBy(item => item.Time).ToList();
        var stops = new List<PcStop>();

        // Too hot, or an empty battery. When the PC then went off without shutting down, it's that stop's cause.
        List<LogEvent> causes = all.Where(item => IsHeat(item) || IsBattery(item)).ToList();

        foreach (List<LogEvent> start in Together(all.Where(IsAfterCrash), SameStart, oneOfEach: true))
        {
            DateTime noticed = start[0].Time;
            DateTime stopped = start.Select(StoppedAt).FirstOrDefault(time => time <= noticed) ?? noticed;
            bool Around(LogEvent item) => item.Time >= stopped - JustBefore && item.Time <= noticed + JustBefore;

            uint code = start.Select(BlueScreenCode).FirstOrDefault(code => code != 0);
            List<LogEvent> cause = causes.Where(Around).ToList();
            causes.RemoveAll(cause.Contains);
            StopKind kind = code != 0 ? StopKind.BlueScreen
                : cause.Exists(IsHeat) ? StopKind.Overheated
                : cause.Count > 0 ? StopKind.Battery
                : start.Exists(IsPowerButtonHeld) ? StopKind.PowerButtonHeld
                : StopKind.Sudden;
            stops.Add(new PcStop(stopped, kind, code, HardwareError: all.Exists(item => item.Source == Hardware && Around(item))));
        }

        foreach (List<LogEvent> cause in Together(causes, SameRequest))
            stops.Add(new PcStop(cause[0].Time, cause.Exists(IsHeat) ? StopKind.Overheated : StopKind.Battery));

        foreach (List<LogEvent> request in Together(all.Where(item => item is { Source: RestartRequest, Id: 1074 }), SameRequest))
        {
            // Pressing "Update and restart" is logged as the person's wish first, then as the update's own restarts.
            LogEvent asked = request.Find(item => Asked(item) == StopKind.Updates) ?? request[^1];
            stops.Add(new PcStop(request[^1].Time, Asked(asked), Program: Asker(asked)));
        }
        return stops.OrderBy(stop => stop.Time).ToList();
    }

    // Groups entries less than "within" after the group's first. OneOfEach: a second entry of the same kind starts a new
    // group (a PC that crashes again minutes after it started).
    static List<List<LogEvent>> Together(IEnumerable<LogEvent> events, TimeSpan within, bool oneOfEach = false)
    {
        var groups = new List<List<LogEvent>>();
        foreach (LogEvent item in events)
        {
            if (groups.Count > 0 && item.Time - groups[^1][0].Time <= within && !(oneOfEach && groups[^1].Exists(other => other.Id == item.Id)))
                groups[^1].Add(item);
            else
                groups.Add([item]);
        }
        return groups;
    }

    // Written at the next start: 41 "rebooted without cleanly shutting down", 1001 "rebooted from a bugcheck", 6008 "the
    // previous shutdown was unexpected".
    static bool IsAfterCrash(LogEvent item) => item is { Source: KernelPower, Id: 41 } or { Source: EventLogItself, Id: 6008 } || IsBlueScreenReport(item);

    static bool IsBlueScreenReport(LogEvent item) => item is { Source: BlueScreenReport or BlueScreenReportOld, Id: 1001 };

    // 86: shut down, 88: hibernated, "due to a critical thermal event".
    static bool IsHeat(LogEvent item) => item is { Source: KernelPower, Id: 86 or 88 };

    // 42: going to sleep, reason 2 = battery. 524: the critical (0) battery level was reached and Windows acted on it; it's
    // also logged, but ignored, with a full battery on the charger.
    static bool IsBattery(LogEvent item) => item.Source == KernelPower
        && (item.Id == 42 ? item[2] == "2" : item.Id == 524 && item[0] == "0" && item[5] == "0" && int.TryParse(item[7], out int action) && action >= 2);

    // 41's first value is the code as a decimal number; 1001's first is "0x0000009f (0x…, 0x…, 0x…, 0x…)".
    static uint BlueScreenCode(LogEvent item)
    {
        if (item is { Source: KernelPower, Id: 41 }) return uint.TryParse(item[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint number) ? number : 0;
        return IsBlueScreenReport(item) && HexCode().Match(item[0]) is { Success: true } hex ? uint.Parse(hex.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
    }

    // 41's seventh value: when the power button was held, or 0.
    static bool IsPowerButtonHeld(LogEvent item) => item is { Source: KernelPower, Id: 41 } && item[6] is not ("" or "0");

    // 6008 says when Windows was last alive: as text in the PC's own language, and as bytes, which read the same everywhere
    // (year, month, weekday, day, hour, minute, second, millisecond; two bytes each, local time).
    static DateTime? StoppedAt(LogEvent item)
    {
        if (item is not { Source: EventLogItself, Id: 6008 } || item.Data.LastOrDefault(text => Bytes().IsMatch(text)) is not { } hex) return null;
        byte[] bytes = Convert.FromHexString(hex);
        int Part(int index) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(index * 2));
        try
        {
            return new DateTime(Part(0), Part(1), Part(3), Part(4), Part(5), Part(6));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // not a date after all
        }
    }

    // 1074: "The process {0} has initiated the {4} of computer {1} on behalf of user {6} for the following reason: {2}", code {3}.
    static StopKind Asked(LogEvent item)
    {
        uint code = item[3].StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(item[3].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint number) ? number : 0;
        // Planned (0x80000000), operating system (0x00020000): installation, upgrade, service pack, hotfix or security fix.
        if ((code & 0x80FF0000) == 0x80020000 && (code & 0xFFFF) is 0x2 or 0x3 or 0x10 or 0x11 or 0x12) return StopKind.Updates;
        return Asker(item).ToLowerInvariant() switch
        {
            "trustedinstaller.exe" or "mousocoreworker.exe" or "usocoreworker.exe" or "usoclient.exe" or "wuauclt.exe" or "tiworker.exe"
                or "musnotification.exe" or "musnotificationux.exe" or "monotificationux.exe" or "setuphost.exe" => StopKind.Updates,
            "startmenuexperiencehost.exe" or "runtimebroker.exe" or "explorer.exe" or "shellexperiencehost.exe" or "winlogon.exe" or "logonui.exe"
                or "slidetoshutdown.exe" => StopKind.Person,
            "shutdown.exe" => StopKind.Command,
            _ => StopKind.Program,
        };
    }

    // "C:\Windows\System32\RuntimeBroker.exe (DESKTOP-1)": the file name alone.
    static string Asker(LogEvent item)
    {
        string path = item[0];
        int computer = path.LastIndexOf(" (", StringComparison.Ordinal);
        return (computer > 0 ? path[..computer] : path).Split('\\')[^1];
    }

    /// <summary>The programs that crashed or hung, from the Application log's entries, the latest first.</summary>
    /// <param name="describe">A program file's own description, or null when it has none or is gone.</param>
    public static List<CrashedApp> Crashed(IEnumerable<LogEvent> events, Func<string, string?> describe)
    {
        List<(DateTime Time, string Exe, string Path, bool Hang, bool DotNet)> found = events
            .Select(item => item switch
            {
                { Source: AppError, Id: 1000 } => (item.Time, item[0], item[10], false, false),
                { Source: AppHang, Id: 1002 } => (item.Time, item[0], item[5], true, false),
                { Source: DotNet, Id: 1026 } => (item.Time, ExeName().Match(item[0]).Value, "", false, true),
                _ => (item.Time, "", "", false, false),
            })
            .Where(crash => crash.Item2.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) // "bad_module_info" names no program
            .ToList();
        // A .NET program's crash is logged twice: by .NET, then by Windows.
        found.RemoveAll(crash => crash.DotNet && found.Exists(other => !other.DotNet && !other.Hang && Same(other.Exe, crash.Exe) && (other.Time - crash.Time).Duration() < TimeSpan.FromMinutes(1)));

        return found.GroupBy(crash => crash.Exe, StringComparer.OrdinalIgnoreCase)
            .Select(app =>
            {
                string path = app.OrderByDescending(crash => crash.Time).Select(crash => crash.Path).FirstOrDefault(path => path.Length > 0) ?? "";
                string known = AppNames.Name(app.Key);
                string name = !Same(known, app.Key[..^4]) || path.Length == 0 ? known : describe(path) ?? known;
                return new CrashedApp(name, app.Key, app.Count(crash => !crash.Hang), app.Count(crash => crash.Hang), app.Max(crash => crash.Time), InWindows().IsMatch(path));
            })
            .OrderByDescending(app => app.Last)
            .ToList();
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    // ---- "Why did my PC restart?" -------------------------------------------------------------------------------

    /// <param name="system">The System log's entries, or null when they couldn't be read.</param>
    /// <param name="crashed">Programs that crashed lately, or null when that couldn't be read.</param>
    public static ActionReply Restarts(IReadOnlyList<LogEvent>? system, IReadOnlyList<CrashedApp>? crashed, DateTime now, bool bg)
    {
        var text = new StringBuilder();
        var options = new List<ActionOption>();

        if (system is null)
        {
            text.Append(bg
                ? "Windows не ми показа дневника си, затова не мога да кажа защо компютърът се е рестартирал. Опитай пак след малко."
                : "Windows didn't show me its log, so I can't tell why the PC restarted. Try again in a moment.");
        }
        else
        {
            List<PcStop> stops = Stops(system);
            PcStop? last = stops.LastOrDefault(), unwanted = stops.LastOrDefault(stop => stop.Unwanted);
            if (last is null)
                text.Append(bg
                    ? "В дневника на Windows няма срив или рестарт през последните две седмици."
                    : "Windows' log shows no crash or restart in the last two weeks.");
            else
                text.Append(Explain(last, now, bg));

            if (unwanted is null)
            {
                if (last is not null) text.Append(bg ? "\n\nВ дневника на Windows няма срив през последните две седмици." : "\n\nWindows' log shows no crash in the last two weeks.");
            }
            else
            {
                if (unwanted != last) text.Append(bg ? "\n\nПреди това обаче имаше и нещо друго. " : "\n\nBefore that, though, something else happened. ").Append(Explain(unwanted, now, bg));
                // An empty battery is no crash, so the two are counted apart.
                List<PcStop> alike = stops.Where(stop => stop.Unwanted && (stop.Kind == StopKind.Battery) == (unwanted.Kind == StopKind.Battery)).ToList();
                if (alike.Count > 1)
                    text.Append("\n\n").Append(unwanted.Kind == StopKind.Battery
                        ? bg ? $"През последните две седмици батерията е свършвала {Times(alike.Count, bg)}." : $"The battery has run out {Times(alike.Count, bg)} in the last two weeks."
                        : bg ? $"През последните две седмици компютърът е спирал внезапно {Times(alike.Count, bg)}." : $"The PC has stopped unexpectedly {Times(alike.Count, bg)} in the last two weeks.");
                if (alike.Count >= Often && unwanted.Kind != StopKind.Battery)
                {
                    text.Append("\n\n").Append(KeepsHappening(alike, bg));
                    options.Add(new(bg ? "Направи резервно копие" : "Back up my files", new BackupNow()));
                }
                if (unwanted.Kind is StopKind.BlueScreen or StopKind.PowerButtonHeld or StopKind.Sudden) options.Add(WindowsUpdate(bg));
            }
            if (last?.Kind == StopKind.Updates)
                options.Add(new(bg ? "Избери активни часове" : "Set active hours", new OpenSettings("Active hours", "ms-settings:windowsupdate-activehours", bg)));
        }

        if (crashed is { Count: > 0 })
        {
            text.Append(bg ? "\n\nПрограми, които се сринаха или забиха напоследък: " : "\n\nPrograms that crashed or froze lately: ")
                .Append(string.Join(", ", crashed.Take(ShownApps).Select(app => $"{app.Name} ({Times(app.Crashes + app.Hangs, bg)})"))).Append('.');
            options.Add(new(bg ? "Виж сривовете на програми" : "Look at the program crashes", new CrashHistoryCheck("", bg)));
        }
        return new ActionReply(text.ToString()) { Options = options };
    }

    static string Explain(PcStop stop, DateTime now, bool bg)
    {
        string when = When(stop.Time, now, bg);
        string text = stop.Kind switch
        {
            StopKind.Updates => bg
                ? $"Последния път, {when}, Windows рестартира компютъра, за да довърши инсталирането на актуализации. Това е нормално. За да не става, докато работиш, задай активни часове: времето от деня, в което Windows да не рестартира."
                : $"The last time, {when}, Windows restarted the PC to finish installing updates. That's normal. So that it doesn't happen while you're working, set your active hours: the time of day when Windows shouldn't restart.",
            StopKind.Person => bg
                ? $"Последното изключване или рестартиране беше {when} и беше нормално: поискано е от самия Windows, например от менюто „Старт“, от екрана за вход или с бутона за включване."
                : $"The last shutdown or restart was {when}, and it was a normal one: it was asked for in Windows itself, for example from the Start menu, the sign-in screen or with the power button.",
            StopKind.Command => bg
                ? $"Последното изключване или рестартиране беше {when} и е поискано с команда. Така правят някои програми, а също и аз, ако си ме помолил."
                : $"The last shutdown or restart was {when}, and a command asked for it. Some programs do that, and so do I if you ask me to.",
            StopKind.Program => bg
                ? $"Последното изключване или рестартиране беше {when} и го поиска програмата {AppNames.Name(stop.Program)}. Програмите обикновено правят така, за да довършат инсталиране или обновяване."
                : $"The last shutdown or restart was {when}, and the program {AppNames.Name(stop.Program)} asked for it. Programs usually do that to finish installing or updating something.",
            StopKind.BlueScreen => BlueScreen(stop.Code, when, bg),
            StopKind.Overheated => bg
                ? $"Компютърът прегря {when} и Windows го спря, за да го предпази. Провери дали нищо не закрива отворите за въздух, сложи лаптопа на твърда повърхност и почисти праха от вентилаторите."
                : $"The PC got too hot {when}, and Windows stopped it to protect it. Make sure nothing covers the air vents, put a laptop on a hard surface, and clean the dust out of the fans.",
            StopKind.Battery => bg
                ? $"Батерията свърши {when}, затова компютърът заспа или се изключи. Включи зарядното. Ако се случва, докато показва още много заряд, батерията обикновено е износена."
                : $"The battery ran out {when}, so the PC went to sleep or switched off. Plug in the charger. If it happens while it still shows plenty of charge, the battery is usually worn out.",
            StopKind.PowerButtonHeld => bg
                ? $"Компютърът беше изключен {when} със задържане на бутона за включване. Ако си го направил, защото беше забил: веднъж не е страшно, но инсталирай чакащите актуализации."
                : $"The PC was switched off {when} by holding down the power button. If you did that because it had frozen: once is nothing to worry about, but do install the updates that are waiting.",
            _ => bg
                ? $"Компютърът спря внезапно {when}, без да се изключи както трябва. Windows не е успял да запише защо: или е спряло захранването, или компютърът е забил напълно. Кое от двете, от дневника не личи.\n\nПърво провери дали кабелът или зарядното са пъхнати докрай, и в компютъра, и в контакта. Ако екранът първо замръзна, инсталирай чакащите актуализации."
                : $"The PC stopped suddenly {when}, without shutting down properly. Windows had no chance to note why: either the power went or the PC froze completely. The log can't tell which.\n\nFirst check that the power cable or charger is pushed in all the way, at the PC and at the wall. If the screen froze first, install the updates that are waiting.",
        };
        if (stop.HardwareError)
            text += bg
                ? "\n\nПо същото време Windows е записал и хардуерна грешка, така че може някоя част на самия компютър да не е наред."
                : "\n\nWindows also recorded a hardware error around then, so a part of the PC itself may be faulty.";
        return text;
    }

    static string BlueScreen(uint code, string when, bool bg)
    {
        StopCode? known = StopCodes.Find(code);
        string shown = $"0x{code:X8}" + (known is null ? "" : $", {known.Name}");
        string text = bg
            ? $"Windows попадна на сериозна грешка {when} и спря, за да предпази компютъра (син екран). Кодът беше {shown}."
            : $"Windows ran into a serious error {when} and stopped to protect the PC (a blue screen). The code was {shown}.";
        if (known is not null) return text + (bg ? $" {known.MeaningBg}\n\n{known.StepBg}" : $" {known.Meaning}\n\n{known.Step}");
        return text + (bg
            ? " Не познавам този код, затова няма да гадая.\n\nАко е започнало, след като си инсталирал или включил нещо ново, първо го махни. После инсталирай чакащите актуализации."
            : " I don't know this code, so I won't guess.\n\nIf it began after you installed or plugged in something new, remove that first. Then install the updates that are waiting.");
    }

    // A few times in two weeks: what a technician would go through, the files first.
    static string KeepsHappening(List<PcStop> stops, bool bg)
    {
        var steps = new List<string>
        {
            bg ? "Първо направи резервно копие на важните си файлове, в случай че някоя част се поврежда."
               : "Back up your important files first, in case a part is failing.",
            bg ? "Спомни си кое е ново. Ако е започнало след нова част, устройство или драйвер (малката програма, която управлява дадено устройство), махни го и виж дали ще спре."
               : "Think about what's new. If it began after a new part, device or driver (the small program that runs a device), remove it and see if it stops.",
            bg ? "Провери дали компютърът не прегрява: отворите за въздух да са свободни, вентилаторите да се въртят, да няма прах."
               : "Check that it isn't overheating: vents free, fans turning, no dust.",
            bg ? "Провери паметта: отвори „Старт“, напиши „mdsched“ и натисни Enter. Това е тестът на паметта в Windows. Запази си работата преди това, защото компютърът се рестартира."
               : "Test the memory: open Start, type \"Windows Memory Diagnostic\" and press Enter. Save your work first, because the PC restarts for it.",
            bg ? "Ако продължава, занеси го на сервиз и покажи този отговор." : "If it goes on, take it to a repair shop and show them this reply.",
        };
        if (stops.Exists(stop => stop.Kind == StopKind.Overheated)) (steps[1], steps[2]) = (steps[2], steps[1]); // the known cause first
        string codes = string.Join(", ", stops.Where(stop => stop.Code != 0).Select(stop => $"0x{stop.Code:X8}").Distinct());
        if (codes.Length > 0) steps[^1] += bg ? $" Кодовете на сините екрани: {codes}." : $" The blue screen codes: {codes}.";
        return (bg ? "Щом се случва толкова често, си струва да се намери причината. Направи следното, в този ред:\n" : "That's often enough to look for the cause. Do this, in this order:\n")
               + string.Join("\n", steps.Select((step, index) => $"{index + 1}. {step}"));
    }

    // ---- "Why did Word crash?" ----------------------------------------------------------------------------------

    /// <summary>Null when a name was given that isn't a program here: then it wasn't about this PC.</summary>
    /// <param name="crashed">Programs that crashed lately, or null when the log couldn't be read.</param>
    /// <param name="isApp">Whether the name is an installed or running program; only asked when no crash fits it.</param>
    public static ActionReply? Apps(IReadOnlyList<CrashedApp>? crashed, string name, Func<bool> isApp, DateTime now, bool bg)
    {
        string wanted = name.Trim();
        List<CrashedApp> found = crashed?.Where(app => wanted.Length == 0 || StuckReport.Means(wanted, app.Name) || StuckReport.Means(wanted, app.Exe[..^4])).ToList() ?? [];
        if (found.Count == 0 && wanted.Length > 0 && !isApp()) return null;

        if (crashed is null)
            return new ActionReply(bg
                ? "Windows не ми показа дневника си, затова не мога да видя кои програми са се сривали. Опитай пак след малко."
                : "Windows didn't show me its log, so I can't see which programs crashed. Try again in a moment.");
        if (found.Count == 0)
            return new ActionReply((bg, wanted.Length == 0) switch
            {
                (true, true) => "В дневника на Windows няма срив на програма през последните две седмици. Някои програми, особено игрите, се затварят сами, без Windows да запише нищо.",
                (true, false) => $"Не виждам срив на {wanted} в дневника на Windows през последните две седмици. Някои програми се затварят сами, без Windows да запише нищо.\n\nПърво рестартирай компютъра, после провери дали има по-нова версия на програмата.",
                (false, true) => "Windows' log shows no program crash in the last two weeks. Some programs, games above all, close by themselves without Windows noting anything.",
                (false, false) => $"I don't see a crash of {wanted} in Windows' log for the last two weeks. Some programs close by themselves without Windows noting anything.\n\nRestart the PC first, then check whether there's a newer version of the program.",
            })
            {
                Options = [new(bg ? "Програма е забила сега" : "A program is stuck now", new StuckAppCheck("", bg)), WindowsUpdate(bg)],
            };

        var text = new StringBuilder();
        if (found.Count == 1)
            text.Append(What(found[0], now, bg));
        else
        {
            text.AppendLine(bg ? "През последните две седмици се сринаха или забиха:" : "In the last two weeks these crashed or froze:");
            text.AppendJoin('\n', found.Take(ShownApps).Select(app => "- " + What(app, now, bg)));
            if (found.Count > ShownApps) text.Append(bg ? $"\n- и още {found.Count - ShownApps}" : $"\n- and {found.Count - ShownApps} more");
        }

        bool many = wanted.Length == 0 && found.Count >= ManyApps;
        text.Append("\n\n").Append((many, found[0].OfWindows, bg) switch
        {
            (true, _, true) => "Когато се сриват много различни програми, причината обикновено е в компютъра, а не в тях. Направи следното, в този ред:\n" +
                "1. Рестартирай компютъра и инсталирай чакащите актуализации.\n" +
                "2. Провери паметта: отвори „Старт“, напиши „mdsched“ и натисни Enter. Компютърът се рестартира за теста, затова първо запази работата си.\n" +
                "3. Ако продължава, може да са повредени файлове на самия Windows. Някой, който разбира от компютри, може да ги провери с командата „sfc /scannow“.",
            (true, _, false) => "When many different programs crash, the cause is usually the PC rather than the programs. Do this, in this order:\n" +
                "1. Restart the PC and install the updates that are waiting.\n" +
                "2. Test the memory: open Start, type \"Windows Memory Diagnostic\" and press Enter. The PC restarts for the test, so save your work first.\n" +
                "3. If it goes on, some of Windows' own files may be damaged. Someone who knows computers can check them with the command \"sfc /scannow\".",
            (_, true, true) => $"{found[0].Name} е част от Windows и обикновено се пуска отново автоматично. Ако се повтаря, рестартирай компютъра и инсталирай чакащите актуализации.",
            (_, true, false) => $"{found[0].Name} is a part of Windows and usually starts again by itself. If it keeps happening, restart the PC and install the updates that are waiting.",
            (_, _, true) => "Какво обикновено помага, в този ред:\n" +
                "1. Затвори програмата докрай и я отвори пак. Ако не помогне, рестартирай компютъра.\n" +
                "2. Обнови я: от нейното меню, от Microsoft Store или от сайта ѝ.\n" +
                "3. Поправи я: в „Инсталирани приложения“ натисни трите точки до нея и потърси „Промяна“ или „Разширени опции“. Ако няма такова, деинсталирай я и я инсталирай отново.",
            _ => "What usually helps, in this order:\n" +
                "1. Close the program completely and open it again. If that doesn't help, restart the PC.\n" +
                "2. Update it: from its own menu, the Microsoft Store or its website.\n" +
                "3. Repair it: in Installed apps, press the three dots next to it and look for Modify or Advanced options. If there's neither, uninstall it and install it again.",
        });

        var options = new List<ActionOption>();
        if (many || found[0].OfWindows) options.Add(WindowsUpdate(bg));
        else options.Add(new(bg ? "Инсталирани приложения" : "Installed apps", new OpenSettings("Installed apps", "ms-settings:appsfeatures", bg)));
        options.Add(new(bg ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bg)));
        return new ActionReply(text.ToString()) { Options = options };
    }

    // "Word: crashed twice and froze once, last today at 14:30."
    static string What(CrashedApp app, DateTime now, bool bg)
    {
        var parts = new List<string>();
        if (app.Crashes > 0) parts.Add(bg ? $"{app.Crashes} {(app.Crashes == 1 ? "срив" : "срива")}" : $"crashed {Times(app.Crashes, bg)}");
        if (app.Hangs > 0) parts.Add(bg ? $"{app.Hangs} {(app.Hangs == 1 ? "забиване" : "забивания")}" : $"froze {Times(app.Hangs, bg)}");
        return $"{app.Name}: {string.Join(bg ? " и " : " and ", parts)}, {(bg ? "последно" : "last")} {When(app.Last, now, bg)}.";
    }

    static ActionOption WindowsUpdate(bool bg) => new("Windows Update", new OpenSettings("Windows Update", "ms-settings:windowsupdate", bg));

    // ---- Words --------------------------------------------------------------------------------------------------

    static string Times(int count, bool bg) => (count, bg) switch
    {
        (1, true) => "веднъж", (2, true) => "два пъти", (3, true) => "три пъти", (_, true) => $"{count} пъти",
        (1, false) => "once", (2, false) => "twice", (3, false) => "three times", _ => $"{count} times",
    };

    static readonly string[] DaysBg = ["в неделя", "в понеделник", "във вторник", "в сряда", "в четвъртък", "в петък", "в събота"];
    static readonly string[] MonthsBg = ["януари", "февруари", "март", "април", "май", "юни", "юли", "август", "септември", "октомври", "ноември", "декември"];

    static string When(DateTime time, DateTime now, bool bg)
    {
        string clock = time.ToString("H:mm", CultureInfo.InvariantCulture);
        string day = (now.Date - time.Date).Days switch
        {
            <= 0 => bg ? "днес" : "today",
            1 => bg ? "вчера" : "yesterday",
            < 7 => bg ? DaysBg[(int)time.DayOfWeek] : $"on {time.DayOfWeek}",
            _ => bg ? $"на {time.Day} {MonthsBg[time.Month - 1]}" : $"on {time.Day} {time.ToString("MMMM", CultureInfo.InvariantCulture)}",
        };
        return bg ? $"{day} в {clock}" : $"{day} at {clock}";
    }

    [GeneratedRegex(@"^\s*0x([0-9a-f]{1,8})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HexCode();

    [GeneratedRegex("^(?:[0-9A-F]{2}){16,}$", RegexOptions.CultureInvariant)]
    private static partial Regex Bytes();

    // "Application: Foo.exe\nFramework Version: …"
    [GeneratedRegex(@"[^\\/:\r\n\s][^\\/:\r\n]*?\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExeName();

    [GeneratedRegex(@"^[a-z]:\\Windows\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InWindows();
}
