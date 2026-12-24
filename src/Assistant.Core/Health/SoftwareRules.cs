using System.Globalization;
using Assistant.Core.Actions;
using Assistant.Core.Trouble;

namespace Assistant.Core.Health;

/// <summary>Which Windows this is. Edition: EditionID ("Core" is Home). Version: "25H2".</summary>
public sealed record WindowsFacts(int Build, int Revision, string Version, string Edition);

/// <summary>A program that starts with Windows. Changeable: this app may switch it (it's the user's own, not for all users).</summary>
public sealed record StartupItem(string Name, string Entry, bool InStartupFolder, bool Changeable);

/// <summary>
/// The software half of the full check-up: turns what was read into findings, every threshold and word included. Null facts
/// mean "couldn't be read" and are said so. Security and apps are in the other parts of this class.
/// </summary>
public static partial class SoftwareRules
{
    /// <summary>How far back crashes, stops and found threats are looked for.</summary>
    public const int Days = 30;

    const int EndsSoonDays = 90;       // time enough to plan the free upgrade
    const int LongUnsupportedDays = 365; // a year of known, unfixed holes
    const int LongWithoutRestart = 14; // updates come monthly; two weeks is where slow leaks begin to show
    const int Often = 3;               // three in a month is no longer a one-off
    const int VeryOften = 10;          // every third day
    const int ManyStartupApps = 8;     // each one adds seconds and memory; a new PC has 3 to 5
    const int MaxButtons = 3;

    static string T(bool bg, string english, string bulgarian) => bg ? bulgarian : english;

    static HealthFinding Finding(string id, HealthArea area, HealthLevel level, string title, string detail, string fact, params ActionOption[] options) =>
        new(id, area, level, title, detail, fact) { Options = options };

    static ActionOption Settings(string label, string page, string link, bool bg) => new(label, new OpenSettings(page, link, bg));

    static ActionOption WindowsUpdate(bool bg) => Settings("Windows Update", "Windows Update", "ms-settings:windowsupdate", bg);

    static ActionOption Restart(bool bg) => new(T(bg, "Restart the PC", "Рестартирай компютъра"), new PowerOff(Restart: true, Confirmed: false, bg));

    static string Date(DateOnly day, bool bg) => day.ToString(bg ? "d.MM.yyyy" : "d MMMM yyyy", CultureInfo.InvariantCulture) + (bg ? " г." : "");

    static string Times(int count, bool bg) => bg ? (count == 1 ? "1 път" : $"{count} пъти") : count == 1 ? "once" : $"{count} times";

    static string InDays(int count, bool bg) => bg ? (count == 1 ? "1 ден" : $"{count} дни") : count == 1 ? "1 day" : $"{count} days";

    // ---- Windows itself -----------------------------------------------------------------------------------------

    public static HealthFinding Windows(WindowsFacts? facts, DateTime now, bool bg)
    {
        const string id = "windows-version";
        if (facts is null)
            return Finding(id, HealthArea.Windows, HealthLevel.Unknown, T(bg, "Windows version", "Версия на Windows"),
                T(bg, "I couldn't read which version of Windows this is.", "Не успях да прочета коя версия на Windows е това."), "Windows version unreadable.");

        string name = WindowsVersions.Name(facts.Build, facts.Version, facts.Edition);
        string factName = $"{name} (build {facts.Build}.{facts.Revision})";
        DateOnly today = DateOnly.FromDateTime(now);
        if (WindowsVersions.Ends(facts.Build, facts.Edition) is not { } ends)
            return Finding(id, HealthArea.Windows, HealthLevel.Unknown, name,
                T(bg, "I don't have the date until which this version gets security updates. Windows Update shows whether it still does.",
                    "Нямам дата докога тази версия получава актуализации за сигурност. В Windows Update се вижда дали още ги получава."),
                $"{factName}: end of security updates not known to me.", WindowsUpdate(bg));

        int left = ends.DayNumber - today.DayNumber;
        if (left > EndsSoonDays)
            return Finding(id, HealthArea.Windows, HealthLevel.Good, name,
                T(bg, $"It gets security updates until {Date(ends, bg)}.", $"Получава актуализации за сигурност до {Date(ends, bg)}"), $"{factName}: security updates until {ends:yyyy-MM-dd}.");

        bool ten = facts.Build < WindowsVersions.FirstWindows11;
        if (left >= 0)
            return Finding(id, HealthArea.Windows, HealthLevel.Note, name,
                T(bg, $"Its security updates end on {Date(ends, bg)}, in {InDays(left, bg)}. Install the newer version from Windows Update before then; it's free and your files stay.",
                    $"Актуализациите ѝ за сигурност спират на {Date(ends, bg)}, след {InDays(left, bg)}. Дотогава инсталирай по-новата версия от Windows Update. Безплатна е и файловете ти остават."),
                $"{factName}: security updates end {ends:yyyy-MM-dd}, in {left} days.", WindowsUpdate(bg));

        bool last10 = facts.Build == WindowsVersions.LastWindows10;
        bool extended = last10 && facts.Revision >= WindowsVersions.FirstExtendedRevision;
        // Organisations buy their own years of extended updates; the date below is the one for homes.
        bool extendedRuns = today <= WindowsVersions.ExtendedEnds || !WindowsVersions.IsHome(facts.Edition);
        if (extended && extendedRuns)
            return Finding(id, HealthArea.Windows, HealthLevel.Note, name,
                (WindowsVersions.IsHome(facts.Edition)
                    ? T(bg, $"Windows 10's normal support has ended, but this PC has received extended security updates (ESU). They run until {Date(WindowsVersions.ExtendedEnds, bg)}.",
                        $"Обикновената поддръжка на Windows 10 приключи, но този компютър е получил от удължените актуализации за сигурност (ESU). Те са до {Date(WindowsVersions.ExtendedEnds, bg)}")
                    : T(bg, "Windows 10's normal support has ended, but this PC has received extended security updates (ESU).",
                        "Обикновената поддръжка на Windows 10 приключи, но този компютър е получил от удължените актуализации за сигурност (ESU)."))
                + T(bg, " Meanwhile, think about Windows 11 or a newer PC.", " Междувременно помисли за Windows 11 или за по-нов компютър."),
                $"{factName}: normal support over, has extended security updates (ESU), home programme until {WindowsVersions.ExtendedEnds:yyyy-MM-dd}.", WindowsUpdate(bg));

        HealthLevel level = -left > LongUnsupportedDays ? HealthLevel.Problem : HealthLevel.Warning;
        string ended = T(bg, $"This version stopped getting security updates on {Date(ends, bg)}, so newly found holes stay open.",
            $"Тази версия не получава актуализации за сигурност от {Date(ends, bg)} и новооткритите пробойни остават отворени.");
        string next = !ten
            ? T(bg, " Install the newer version from Windows Update; it's free and your files stay.",
                " Инсталирай по-новата версия от Windows Update. Безплатна е и файловете ти остават.")
            : today > WindowsVersions.ExtendedEnds
                ? T(bg, " See in Windows Update whether this PC can move to Windows 11. If it can't, use it for nothing important on the internet.",
                    " Виж в Windows Update дали този компютър може да мине на Windows 11. Ако не може, не го ползвай за важни неща в интернет.")
            : last10
                ? T(bg, $" See in Windows Update whether this PC can move to Windows 11. If it can't, enroll there in the extended security updates (ESU): they run until {Date(WindowsVersions.ExtendedEnds, bg)}, and there's a free option if you sign in with a Microsoft account.",
                    $" Виж в Windows Update дали този компютър може да мине на Windows 11. Ако не може, запиши се там за удължените актуализации за сигурност (ESU): те са до {Date(WindowsVersions.ExtendedEnds, bg)} и има безплатен вариант с профил в Microsoft.")
                : T(bg, " Install Windows 10 22H2 from Windows Update first. From there you can move to Windows 11 or enroll in the extended security updates (ESU).",
                    " Първо инсталирай Windows 10 22H2 от Windows Update. Оттам може да се мине на Windows 11 или да се запишеш за удължените актуализации за сигурност (ESU).");
        return Finding(id, HealthArea.Windows, level, name, ended + next, $"{factName}: no security updates since {ends:yyyy-MM-dd}{(last10 ? ", not seen in ESU" : "")}.", WindowsUpdate(bg));
    }

    /// <param name="pending">Whether Windows waits for a restart; null when that couldn't be read.</param>
    /// <param name="running">Time since Windows started. Shutting down with Fast Startup doesn't count as a restart.</param>
    public static HealthFinding RestartNeeded(bool? pending, TimeSpan running, bool bg)
    {
        const string id = "restart";
        int days = (int)running.TotalDays;
        string fact = $"Last restart {days} days ago, {(pending switch { true => "restart pending for updates", false => "no restart pending", null => "pending restart unreadable" })}.";
        if (pending == true)
            return Finding(id, HealthArea.Windows, HealthLevel.Warning, T(bg, "A restart is waiting", "Чака се рестарт"),
                T(bg, "Windows needs a restart to finish installing updates. Until then the new protection isn't active.",
                    "Windows трябва да се рестартира, за да довърши инсталирането на актуализации. Дотогава новата защита не работи."), fact, Restart(bg));
        if (days >= LongWithoutRestart)
            return Finding(id, HealthArea.Windows, HealthLevel.Note, T(bg, $"No restart for {InDays(days, bg)}", $"Без рестарт от {InDays(days, bg)}"),
                T(bg, "A restart clears out apps that slowly take more memory. Shutting down usually doesn't: Windows then only half stops.",
                    "Рестартът разчиства приложенията, които с времето заемат все повече памет. Изключването обикновено не върши същото, защото тогава Windows спира само наполовина."), fact, Restart(bg));
        return Finding(id, HealthArea.Windows, HealthLevel.Good, T(bg, "Restart", "Рестарт"),
            days == 0 ? T(bg, "Windows was restarted within the last day.", "Windows е рестартиран през последното денонощие.")
                : T(bg, $"Windows was restarted {InDays(days, bg)} ago.", $"Windows е рестартиран преди {InDays(days, bg)}.")
            + (pending is null ? T(bg, " I couldn't check whether it's waiting for another restart.", " Не успях да проверя дали чака нов рестарт.") : ""), fact);
    }

    /// <param name="failing">From <see cref="UpdateReport.StillFailing"/>; null when the history couldn't be read.</param>
    public static HealthFinding Updates(IReadOnlyList<FailingUpdate>? failing, bool bg)
    {
        const string id = "windows-updates";
        string title = T(bg, "Windows updates", "Актуализации на Windows");
        if (failing is null)
            return Finding(id, HealthArea.Windows, HealthLevel.Unknown, title,
                T(bg, "I couldn't read Windows Update's history.", "Не успях да прочета историята на Windows Update."), "Windows Update history unreadable.", WindowsUpdate(bg));
        if (failing.Count == 0)
            return Finding(id, HealthArea.Windows, HealthLevel.Good, title,
                T(bg, "No update has been failing in the last 30 days.", "През последните 30 дни няма актуализация, която да не се инсталира."), "No failing Windows updates in 30 days.");
        // Once can be a lost connection, and Windows tries again by itself.
        bool again = failing.Any(update => update.Times > 1);
        return Finding(id, HealthArea.Windows, again ? HealthLevel.Warning : HealthLevel.Note,
            T(bg, failing.Count == 1 ? "An update isn't installing" : $"{failing.Count} updates aren't installing", failing.Count == 1 ? "Една актуализация не се инсталира" : $"{failing.Count} актуализации не се инсталират"),
            string.Join("; ", failing.Take(3).Select(update => $"{update.Title} ({Times(update.Times, bg)})")) + ". "
            + (again ? T(bg, "Windows has tried more than once, so let me look at why.", "Windows е опитвал повече от веднъж, затова нека видя защо.")
                : T(bg, "Windows usually tries again by itself.", "Обикновено Windows опитва пак сам.")),
            $"{failing.Count} Windows updates failing in 30 days, up to {failing.Max(update => update.Times)} tries: {Short(failing[0].Title, 60)}.",
            new ActionOption(T(bg, "See what's wrong", "Виж какъв е проблемът"), new UpdateCheckUp(bg)));
    }

    // ---- Stops and crashes --------------------------------------------------------------------------------------

    /// <param name="stops">Everything the log has for the last 30 days, or null when it couldn't be read.</param>
    public static HealthFinding Stops(IReadOnlyList<PcStop>? stops, DateTime now, bool bg)
    {
        const string id = "pc-stops";
        string title = T(bg, "Sudden stops", "Внезапни спирания");
        if (stops is null)
            return Finding(id, HealthArea.Windows, HealthLevel.Unknown, title,
                T(bg, "I couldn't read Windows' log of crashes and restarts.", "Не успях да прочета дневника на Windows за сривове и рестарти."), "System event log unreadable.");
        // An empty battery is no fault.
        List<PcStop> bad = stops.Where(stop => stop.Unwanted && stop.Kind != StopKind.Battery).OrderBy(stop => stop.Time).ToList();
        if (bad.Count == 0)
            return Finding(id, HealthArea.Windows, HealthLevel.Good, title,
                T(bg, "No blue screens or sudden stops in the last 30 days.", "Няма сини екрани и внезапни спирания през последните 30 дни."), "No blue screens or unexpected stops in 30 days.");

        int blue = bad.Count(stop => stop.Kind == StopKind.BlueScreen), hot = bad.Count(stop => stop.Kind == StopKind.Overheated);
        bool often = bad.Count >= Often;
        HealthLevel level = often ? HealthLevel.Problem : blue + hot > 0 ? HealthLevel.Warning : HealthLevel.Note;
        string counts = T(bg, $"In the last 30 days the PC stopped by itself {Times(bad.Count, bg)}", $"През последните 30 дни компютърът е спирал сам {Times(bad.Count, bg)}")
            + (blue > 0 ? T(bg, $", {blue} of them with a blue screen", $", от тях {blue} със син екран") : "")
            + (hot > 0 ? T(bg, $", {hot} from overheating", $", {hot} от прегряване") : "") + ". ";
        string advice = often
            ? T(bg, "That's often enough to look for the cause. Back up your important files first.", "Това е достатъчно често, за да се потърси причината. Първо направи резервно копие на важните си файлове.")
            : blue + hot > 0 ? T(bg, "Once can be chance. If it happens again, look for the cause.", "Веднъж може да е случайно. Ако се повтори, потърси причината.")
            : T(bg, "Usually that's the power going out or the power button being held down.", "Обикновено причината е спрял ток или задържан бутон за включване.");
        var options = new List<ActionOption>();
        // That check looks two weeks back.
        if (now - bad[^1].Time < TimeSpan.FromDays(CrashReport.Days)) options.Add(new(T(bg, "See what happened", "Виж какво е станало"), new RestartHistoryCheck(bg)));
        if (often) options.Add(new(T(bg, "Back up my files", "Направи резервно копие"), new BackupNow()));
        return Finding(id, HealthArea.Windows, level, T(bg, "The PC stops by itself", "Компютърът спира сам"), counts + advice,
            $"{bad.Count} unexpected stops in 30 days: {blue} blue screens, {hot} overheating, last {bad[^1].Time:yyyy-MM-dd}"
            + (bad.FindLast(stop => stop.Code != 0) is { } coded ? $", code 0x{coded.Code:X}." : "."), [.. options]);
    }

    /// <param name="crashed">Programs that crashed or froze in the last 30 days, or null when that couldn't be read.</param>
    public static HealthFinding Crashes(IReadOnlyList<CrashedApp>? crashed, DateTime now, bool bg)
    {
        const string id = "app-crashes";
        string title = T(bg, "App crashes", "Сривове на приложения");
        if (crashed is null)
            return Finding(id, HealthArea.Apps, HealthLevel.Unknown, title,
                T(bg, "I couldn't read Windows' log of app crashes.", "Не успях да прочета дневника на Windows за сривове на приложения."), "Application event log unreadable.");
        static int Count(CrashedApp app) => app.Crashes + app.Hangs;
        static bool IsSound(CrashedApp app) => app.Exe.StartsWith("audiodg", StringComparison.OrdinalIgnoreCase);
        List<CrashedApp> repeated = crashed.Where(app => Count(app) >= Often).OrderByDescending(Count).ToList();
        if (repeated.Count == 0)
            return Finding(id, HealthArea.Apps, HealthLevel.Good, title,
                T(bg, "No app keeps crashing (last 30 days).", "Няма приложение, което да се срива постоянно (последните 30 дни)."), $"No app crashed {Often}+ times in 30 days.");
        return Finding(id, HealthArea.Apps, Count(repeated[0]) >= VeryOften ? HealthLevel.Warning : HealthLevel.Note,
            T(bg, repeated.Count == 1 ? $"{repeated[0].Name} keeps crashing" : $"{repeated.Count} apps keep crashing", repeated.Count == 1 ? $"{repeated[0].Name} постоянно се срива" : $"{repeated.Count} приложения постоянно се сриват"),
            T(bg, "Crashed or froze in the last 30 days: ", "Сривове и забивания през последните 30 дни: ")
            + string.Join(", ", repeated.Take(5).Select(app => $"{app.Name} ({Times(Count(app), bg)})"))
            + "."
            + (repeated.Any(app => !app.OfWindows) ? T(bg, " A newer version of the app usually helps.", " Обикновено помага по-нова версия на приложението.") : "")
            + (repeated.Any(IsSound) ? T(bg, " Windows' sound part mostly crashes because of the sound driver or an effects program: update them from the PC maker's site.",
                " Звуковата част на Windows се срива най-често заради драйвера за звука или програма за звукови ефекти: обнови ги от сайта на производителя на компютъра.") : "")
            + (repeated.Any(app => app.OfWindows && !IsSound(app)) ? T(bg, " For parts of Windows, install its updates.", " За частите на Windows инсталирай актуализациите му.") : ""),
            $"Crashes in 30 days: {string.Join(", ", repeated.Take(4).Select(app => $"{app.Name} {Count(app)}"))}.",
            [.. repeated.Where(app => now - app.Last < TimeSpan.FromDays(CrashReport.Days)).Take(MaxButtons)
                .Select(app => new ActionOption(T(bg, $"What's wrong with {app.Name}?", $"Какво му е на {app.Name}?"), new CrashHistoryCheck(app.Name, bg)))]);
    }

    // ---- Starting with Windows ----------------------------------------------------------------------------------

    // Launchers, chats and players: they open just as well when they're needed. Not here: security, backup and cloud
    // folders, and what runs a keyboard, sound or touchpad.
    static readonly string[] Optional =
    [
        "Steam", "Epic", "Battle.net", "EADM", "EA app", "EADesktop", "Ubisoft", "GogGalaxy", "GalaxyClient", "RiotClient", "Discord", "Spotify", "Skype", "Teams",
        "Zoom", "Slack", "Telegram", "WhatsApp", "Viber", "Opera", "Google Chrome", "Microsoft Edge", "Vivaldi", "uTorrent",
        "BitTorrent", "qBittorrent", "iTunes", "CCleaner", "Figma", "Overwolf", "Docker", "Lightshot",
    ];

    /// <param name="starting">The ones that are switched on.</param>
    public static HealthFinding Startup(IReadOnlyList<StartupItem> starting, bool bg)
    {
        const string id = "startup";
        string title = T(bg, "Apps that start with Windows", "Приложения, които се пускат с Windows");
        if (starting.Count == 0)
            return Finding(id, HealthArea.Apps, HealthLevel.Good, title, T(bg, "None that I can see.", "Не виждам такива."), "0 startup apps.");

        List<StartupItem> optional = starting.Where(item => Optional.Any(start => StartupName(item.Name).StartsWith(start, StringComparison.OrdinalIgnoreCase))).ToList();
        bool many = starting.Count >= ManyStartupApps;
        string list = string.Join(", ", starting.Select(item => StartupName(item.Name)));
        string detail = T(bg, $"{(starting.Count == 1 ? "1 app starts" : $"{starting.Count} apps start")} with Windows: {list}. ",
            $"{(starting.Count == 1 ? "1 приложение се пуска" : $"{starting.Count} приложения се пускат")} с Windows: {list}. ");
        detail += optional.Count > 0
            ? T(bg, $"Worth switching off if you don't need them right away: {string.Join(", ", optional.Select(item => StartupName(item.Name)))}. They still open when you start them yourself.",
                $"Ако не ти трябват веднага, си струва да спреш: {string.Join(", ", optional.Select(item => StartupName(item.Name)))}. Пак ще се отварят, когато ги пуснеш.")
            : many ? T(bg, "Each one slows the start a little, so switch off the ones you don't need right away.", "Всяко забавя малко пускането, затова спри тези, които не ти трябват веднага.")
            : T(bg, "That's fine.", "Това е наред.");

        List<ActionOption> options = optional.Where(item => item.Changeable).Take(MaxButtons)
            .Select(item => new ActionOption(T(bg, $"Don't start {StartupName(item.Name)} with Windows", $"Не пускай {StartupName(item.Name)} с Windows"),
                new StartupApp(StartupName(item.Name), item.Entry, item.InStartupFolder, false, bg))).ToList();
        if (options.Count < MaxButtons && (many || optional.Count > options.Count))
            options.Add(Settings(T(bg, "All startup apps", "Всички при стартиране"), "Startup apps", "ms-settings:startupapps", bg));
        return Finding(id, HealthArea.Apps, many || optional.Count >= Often ? HealthLevel.Note : HealthLevel.Good, title, detail,
            $"{starting.Count} startup apps, {optional.Count} optional: {Short(string.Join(", ", (optional.Count > 0 ? optional : starting).Take(5).Select(item => StartupName(item.Name))), 80)}.", [.. options]);
    }

    // Browsers register themselves as "MicrosoftEdgeAutoLaunch_" and a long code.
    static string StartupName(string name) =>
        name.StartsWith("MicrosoftEdgeAutoLaunch", StringComparison.OrdinalIgnoreCase) ? "Microsoft Edge"
        : name.StartsWith("GoogleChromeAutoLaunch", StringComparison.OrdinalIgnoreCase) ? "Google Chrome"
        : name.StartsWith("EADM", StringComparison.OrdinalIgnoreCase) ? "EA app"
        : name.StartsWith("com.squirrel.", StringComparison.OrdinalIgnoreCase) ? name.Split('.')[^1]
        : name;

    static string Short(string text, int most) => text.Length <= most ? text : text[..(most - 1)] + "…";
}
