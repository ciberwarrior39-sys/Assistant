using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Assistant.Core.Actions;

namespace Assistant.Core.Health;

/// <summary>
/// An antivirus as Windows Security Center lists it. The state's bits aren't documented by Microsoft; they are read the way
/// monitoring tools do: 0x1000 on, 0x10 definitions out of date.
/// </summary>
public sealed record AntivirusProduct(string Name, int State, bool IsDefender)
{
    public bool On => (State >> 12 & 0xF) == 1;
    public bool OutOfDate => (State >> 4 & 0xF) != 0;
}

/// <summary>Microsoft Defender's own words about itself. Ages in days; ScanAge is the newer of the quick and full scan's, or null when unread or never.</summary>
public sealed record DefenderStatus(bool? RealTime, int? DefinitionsAge, int? ScanAge);

/// <summary>An entry of Defender's log: 1116 found something, 1117 acted on it, 1118 had a passing problem with that, 1119 couldn't. Action: 6 is "allowed".</summary>
public sealed record ThreatEvent(DateTime When, int Id, string Name, int Action, bool Failed, bool NeedsRestart = false)
{
    const int Allow = 6;
    const string RestartToFinish = "0x80508022";

    public bool Allowed => Id == 1117 && Action == Allow;

    /// <summary>From the entry's XML, where the values have the same names on every Windows version and in every language. Null when it names no threat.</summary>
    public static ThreatEvent? FromXml(string xml, int id, DateTime when)
    {
        Dictionary<string, string> data;
        try
        {
            data = XElement.Parse(xml).Descendants().Where(item => item.Name.LocalName == "Data" && item.Attribute("Name") is not null)
                .DistinctBy(item => item.Attribute("Name")!.Value).ToDictionary(item => item.Attribute("Name")!.Value, item => item.Value.Trim());
        }
        catch (XmlException)
        {
            return null;
        }
        if (data.GetValueOrDefault("Threat Name") is not { Length: > 0 } name) return null;
        int action = int.TryParse(data.GetValueOrDefault("Action ID"), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
        string error = data.GetValueOrDefault("Error Code") ?? "";
        bool restart = error.Equals(RestartToFinish, StringComparison.OrdinalIgnoreCase);
        bool failed = !restart && (id == 1119 || id == 1117 && error.TrimStart('0', 'x', 'X').Length > 0);
        return new ThreatEvent(when, id, name, action, failed, restart);
    }
}

/// <summary>What was read about this PC's protection. Null: couldn't be read. AntivirusFine and Firewall are Windows Security Center's own verdict.</summary>
public sealed record SecurityFacts(IReadOnlyList<AntivirusProduct>? Antivirus, bool? AntivirusFine, DefenderStatus? Defender, IReadOnlyList<ThreatEvent>? Threats, bool? Firewall, bool? Uac)
{
    /// <summary>The antivirus that protects this PC: another one before Defender, which steps back for it. Null: none is on, or unknown.</summary>
    public AntivirusProduct? InCharge => Antivirus?.Where(product => product.On).OrderBy(product => product.IsDefender).FirstOrDefault();
}

/// <summary>How Defender's scan ended. Error: the code it printed, or 0. Found: what its log got since the scan began, or null when unreadable.</summary>
public sealed record ScanResult(int ExitCode, uint Error, IReadOnlyList<ThreatEvent>? Found, TimeSpan Took);

public static partial class SoftwareRules
{
    const int OldDefinitionsDays = 7; // new ones come several times a day, so after a week they aren't arriving
    const int OldScanDays = 30;       // Defender scans by itself about weekly when the PC is idle; real-time protection works anyway

    static ActionOption WindowsSecurity(bool bg, string page = "threat") =>
        Settings(T(bg, "Open Windows Security", "Отвори „Защита в Windows“"), "Windows Security", $"windowsdefender://{page}/", bg);

    public static IReadOnlyList<HealthFinding> Security(SecurityFacts facts, bool bg)
    {
        var findings = new List<HealthFinding> { Antivirus(facts, bg) };
        // Without another antivirus in charge, Defender's details matter.
        if (facts.InCharge is null or { IsDefender: true } && facts.Defender is { RealTime: not false } defender) findings.AddRange([Definitions(defender, bg), LastScan(defender, bg)]);
        if (facts.InCharge is null or { IsDefender: true } || facts.Threats is { Count: > 0 }) findings.Add(Threats(facts.Threats, bg));
        findings.Add(Firewall(facts.Firewall, bg));
        findings.Add(Uac(facts.Uac, bg));
        return findings;
    }

    static HealthFinding Antivirus(SecurityFacts facts, bool bg)
    {
        const string id = "antivirus";
        string title = T(bg, "Virus protection", "Защита от вируси");
        AntivirusProduct? active = facts.InCharge;
        if (active is { IsDefender: false })
            return active.OutOfDate
                ? Finding(id, HealthArea.Security, HealthLevel.Warning, T(bg, $"{active.Name} is out of date", $"{active.Name} не е актуален"),
                    T(bg, $"{active.Name} protects this PC, but says its virus list is old. Open it and update it.",
                        $"{active.Name} пази този компютър, но казва, че списъкът му с вируси е стар. Отвори го и го актуализирай."), $"Antivirus {active.Name}: on, definitions out of date.")
                : Finding(id, HealthArea.Security, HealthLevel.Good, title,
                    T(bg, $"{active.Name} is on and protects this PC.", $"{active.Name} е включен и пази този компютър."), $"Antivirus {active.Name}: on, up to date.");
        if (facts.Defender?.RealTime == true || facts.Defender?.RealTime is null && active is not null)
            return Finding(id, HealthArea.Security, HealthLevel.Good, title,
                T(bg, "Microsoft Defender is on and protects this PC.", "Microsoft Defender е включен и пази този компютър."), "Microsoft Defender: real-time protection on.");
        // Windows' verdict covers products that don't show their state the usual way.
        if (facts.AntivirusFine == true && (active is null || facts.Defender?.RealTime is null))
            return Finding(id, HealthArea.Security, HealthLevel.Good, title,
                T(bg, "Windows says an antivirus is on and up to date.", "Според Windows има включена и актуална антивирусна програма."), "Windows Security Center: antivirus good.");
        if (facts.Defender?.RealTime == false || facts.Antivirus is not null || facts.AntivirusFine == false)
            return Finding(id, HealthArea.Security, HealthLevel.Problem, T(bg, "Virus protection is off", "Защитата от вируси е изключена"),
                T(bg, "No antivirus is guarding this PC right now. Open Windows Security and turn on real-time protection.",
                    "В момента никоя антивирусна програма не пази този компютър. Отвори „Защита в Windows“ и включи защитата в реално време."),
                "No antivirus on; Defender real-time protection off.", WindowsSecurity(bg, "threatsettings"));
        return Finding(id, HealthArea.Security, HealthLevel.Unknown, title,
            T(bg, "I couldn't read which antivirus is on. Windows Security shows it.", "Не успях да прочета коя антивирусна програма е включена. Вижда се в „Защита в Windows“."), "Antivirus state unreadable.", WindowsSecurity(bg));
    }

    static HealthFinding Definitions(DefenderStatus defender, bool bg)
    {
        const string id = "virus-list";
        string title = T(bg, "Defender's virus list", "Списък с вируси на Defender");
        return defender.DefinitionsAge switch
        {
            null => Finding(id, HealthArea.Security, HealthLevel.Unknown, title, T(bg, "I couldn't read how old it is.", "Не успях да прочета колко е стар."), "Defender definitions age unreadable."),
            > OldDefinitionsDays and { } age => Finding(id, HealthArea.Security, HealthLevel.Warning, T(bg, "Defender's virus list is old", "Списъкът с вируси на Defender е стар"),
                T(bg, $"It was last updated {InDays(age, bg)} ago, though new ones come every day. Run Windows Update.",
                    $"Обновен е преди {InDays(age, bg)}, а нови излизат всеки ден. Пусни Windows Update."), $"Defender definitions {age} days old.", WindowsUpdate(bg)),
            { } age => Finding(id, HealthArea.Security, HealthLevel.Good, title,
                age == 0 ? T(bg, "Updated within the last day.", "Обновен е през последното денонощие.") : T(bg, $"Updated {InDays(age, bg)} ago.", $"Обновен е преди {InDays(age, bg)}."), $"Defender definitions {age} days old."),
        };
    }

    static HealthFinding LastScan(DefenderStatus defender, bool bg)
    {
        const string id = "last-scan";
        string title = T(bg, "Last virus scan", "Последно сканиране за вируси");
        return defender.ScanAge switch
        {
            null => Finding(id, HealthArea.Security, HealthLevel.Note, title,
                T(bg, "Defender shows no finished scan. It checks every file you open anyway, but a quick scan now and then is good.",
                    "Defender не показва завършено сканиране. И без това проверява всеки файл, който отваряш, но от време на време е добре да се пусне бързо сканиране."), "Defender: no completed scan known.", WindowsSecurity(bg)),
            > OldScanDays and { } age => Finding(id, HealthArea.Security, HealthLevel.Note, title,
                T(bg, $"The last scan was {InDays(age, bg)} ago. A quick scan takes a few minutes.", $"Последното сканиране е отпреди {InDays(age, bg)}. Бързото отнема няколко минути."), $"Last Defender scan {age} days ago.", WindowsSecurity(bg)),
            { } age => Finding(id, HealthArea.Security, HealthLevel.Good, title,
                age == 0 ? T(bg, "Within the last day.", "През последното денонощие.") : T(bg, $"{InDays(age, bg)} ago.", $"Преди {InDays(age, bg)}."), $"Last Defender scan {age} days ago."),
        };
    }

    static HealthFinding Threats(IReadOnlyList<ThreatEvent>? events, bool bg)
    {
        const string id = "threats";
        string title = T(bg, "Threats found", "Открити заплахи");
        if (events is null)
            return Finding(id, HealthArea.Security, HealthLevel.Unknown, title,
                T(bg, "I couldn't read what Defender found lately. Windows Security shows it.", "Не успях да прочета какво е открил Defender напоследък. Вижда се в „Защита в Windows“."), "Defender log unreadable.", WindowsSecurity(bg));
        if (events.Count == 0)
            return Finding(id, HealthArea.Security, HealthLevel.Good, title, T(bg, "Defender found nothing in the last 30 days.", "Defender не е открил нищо през последните 30 дни."), "Defender: 0 threats in 30 days.");

        // The last entry about each decides: found, then dealt with (or not).
        List<ThreatEvent> last = events.GroupBy(item => item.Name).Select(group => group.OrderBy(item => item.When).ThenBy(item => item.Id).Last()).ToList();
        List<ThreatEvent> failed = last.Where(item => item.Failed).ToList(), waiting = last.Where(item => item.Id is 1116 or 1118 && !item.NeedsRestart).ToList();
        string names = string.Join(", ", (failed.Count > 0 ? failed : waiting.Count > 0 ? waiting : last).Take(3).Select(item => item.Name));
        string fact = $"Defender found {last.Count} threats in 30 days: {last.Count - failed.Count - waiting.Count} dealt with, {waiting.Count} no action noted, {failed.Count} removal failed. {Short(names, 60)}.";
        if (failed.Count > 0)
            return Finding(id, HealthArea.Security, HealthLevel.Problem, T(bg, "A threat couldn't be removed", "Заплаха не можа да бъде премахната"),
                T(bg, $"Defender found {names} but couldn't remove it. Open Windows Security and follow what it says there.",
                    $"Defender откри {names}, но не успя да го премахне. Отвори „Защита в Windows“ и направи каквото пише там."), fact, WindowsSecurity(bg));
        if (last.FirstOrDefault(item => item.NeedsRestart) is { } half)
            return Finding(id, HealthArea.Security, HealthLevel.Warning, T(bg, "Restart to finish removing a threat", "Рестартирай, за да се премахне заплаха докрай"),
                T(bg, $"Defender found {half.Name} and finishes removing it when the PC restarts.", $"Defender откри {half.Name} и ще го премахне докрай, когато компютърът се рестартира."), fact, Restart(bg));
        if (waiting.Count > 0)
            return Finding(id, HealthArea.Security, HealthLevel.Warning, T(bg, "A threat may be waiting for you", "Може би една заплаха чака решение"),
                T(bg, $"Defender found {names}, and its log doesn't say that it was removed. See in Windows Security whether it needs something from you.",
                    $"Defender откри {names}, а в дневника му не пише да е премахнато. Виж в „Защита в Windows“ дали иска нещо от теб."), fact, WindowsSecurity(bg));
        bool allowed = last.Any(item => item.Allowed);
        return Finding(id, HealthArea.Security, HealthLevel.Note, title,
            (last.Count == 1 ? T(bg, $"Defender found and dealt with 1 threat in the last 30 days ({names}).", $"През последните 30 дни Defender откри 1 заплаха и се справи с нея ({names}).")
                : T(bg, $"Defender found and dealt with {last.Count} threats in the last 30 days ({names}).", $"През последните 30 дни Defender откри {last.Count} заплахи и се справи с тях ({names})."))
            + (allowed ? T(bg, " At least one was allowed to stay; check that it was you who chose that.", " Поне една е разрешена да остане; провери дали това е било твое решение.")
                : T(bg, " There's nothing left to do.", " Няма какво повече да се прави.")), fact, WindowsSecurity(bg));
    }

    static HealthFinding Firewall(bool? on, bool bg)
    {
        const string id = "firewall";
        string title = T(bg, "Firewall", "Защитна стена");
        return on switch
        {
            true => Finding(id, HealthArea.Security, HealthLevel.Good, title, T(bg, "It's on.", "Включена е."), "Firewall on."),
            false => Finding(id, HealthArea.Security, HealthLevel.Warning, T(bg, "The firewall is off", "Защитната стена е изключена"),
                T(bg, "It keeps other devices on the network out of this PC. Turn it on for every kind of network.",
                    "Тя не пуска другите устройства в мрежата до този компютър. Включи я за всички видове мрежи."), "Firewall off or not fully on.", WindowsSecurity(bg, "network")),
            null => Finding(id, HealthArea.Security, HealthLevel.Unknown, title, T(bg, "I couldn't read whether it's on.", "Не успях да прочета дали е включена."), "Firewall state unreadable.", WindowsSecurity(bg, "network")),
        };
    }

    static HealthFinding Uac(bool? on, bool bg)
    {
        const string id = "uac";
        string title = T(bg, "Asking before big changes", "Въпрос преди големи промени");
        return on switch
        {
            true => Finding(id, HealthArea.Security, HealthLevel.Good, title,
                T(bg, "Windows asks before an app changes the system (UAC).", "Windows пита, преди приложение да промени системата (UAC)."), "UAC on."),
            false => Finding(id, HealthArea.Security, HealthLevel.Warning, T(bg, "Windows doesn't ask before big changes", "Windows не пита преди големи промени"),
                T(bg, "User Account Control (UAC) is off, so any app can change the system without asking. Open Start, type \"UAC\" and move the slider up to the second line from the top.",
                    "Контролът на потребителските акаунти (UAC) е изключен и всяко приложение може да променя системата, без да пита. Отвори „Старт“, напиши „UAC“ и вдигни плъзгача на второто ниво отгоре."), "UAC off or never asks."),
            null => Finding(id, HealthArea.Security, HealthLevel.Unknown, title, T(bg, "I couldn't read the setting (UAC).", "Не успях да прочета настройката (UAC)."), "UAC setting unreadable."),
        };
    }

    // ---- Defender's quick scan ----------------------------------------------------------------------------------

    const string ScanId = "scan";
    const uint AccessDenied = 0x80070005, NeedsElevation = 0x800702E4, ServiceStopped = 0x800106BA;

    static string ScanTitle(bool bg) => T(bg, "Quick virus scan", "Бързо сканиране за вируси");

    /// <summary>Another antivirus is in charge: Defender doesn't scan next to it.</summary>
    public static HealthFinding ScanByOther(string antivirus, bool bg) => Finding(ScanId, HealthArea.Security, HealthLevel.Unknown, ScanTitle(bg),
        T(bg, $"I didn't scan, because {antivirus} protects this PC and Defender steps back for it. Start a scan in {antivirus} itself.",
            $"Не сканирах, защото този компютър се пази от {antivirus} и Defender му отстъпва. Пусни сканиране от самия {antivirus}."), $"No Defender scan: {antivirus} is in charge.");

    public static HealthFinding ScanNotRun(bool bg) => Finding(ScanId, HealthArea.Security, HealthLevel.Unknown, ScanTitle(bg),
        T(bg, "I couldn't start Defender's scan. You can start one in Windows Security.", "Не успях да пусна сканирането на Defender. Можеш да го пуснеш от „Защита в Windows“."),
        "Defender quick scan couldn't start.", WindowsSecurity(bg));

    // Exit code 0: nothing found, or found and removed. 2: something found that still needs the user, or the scan failed; so
    // the log and the printed code tell which.
    public static HealthFinding Scan(ScanResult result, bool bg)
    {
        int minutes = Math.Max(1, (int)Math.Round(result.Took.TotalMinutes));
        List<string> names = result.Found?.Select(item => item.Name).Distinct().ToList() ?? [];
        string listed = string.Join(", ", names.Take(3));
        if (names.Count > 0)
        {
            bool open = result.ExitCode != 0;
            return Finding(ScanId, HealthArea.Security, open ? HealthLevel.Problem : HealthLevel.Warning, T(bg, "The scan found something", "Сканирането откри нещо"),
                T(bg, $"Defender found: {listed}. Windows Security deals with it: open it to see what was done" + (open ? " and what it needs from you." : "."),
                    $"Defender откри: {listed}. С това се занимава „Защита в Windows“: отвори я, за да видиш какво е направено" + (open ? " и какво иска от теб." : ".")),
                $"Defender quick scan found {names.Count}: {Short(listed, 60)}; {(open ? "action needed" : "dealt with")}.", WindowsSecurity(bg));
        }
        if (result.ExitCode == 0)
            return Finding(ScanId, HealthArea.Security, HealthLevel.Good, ScanTitle(bg), result.Found is not null
                ? T(bg, $"Defender's quick scan found no threats ({minutes} min).", $"Бързото сканиране на Defender не откри заплахи ({minutes} мин).")
                : T(bg, $"Defender's quick scan finished ({minutes} min) and left nothing for you to do.", $"Бързото сканиране на Defender приключи ({minutes} мин) и няма какво да правиш."), $"Defender quick scan: no open threats, {minutes} min.");

        string why = result.Error switch
        {
            AccessDenied or NeedsElevation => T(bg, "On this PC only an administrator may start Defender's scan this way.", "На този компютър само администратор може да пусне сканирането на Defender по този начин."),
            ServiceStopped => T(bg, "Defender's service isn't running, so it couldn't scan.", "Услугата на Defender не работи, затова не можа да сканира."),
            0 => T(bg, "Defender's scan ended with something open: a threat that needs you, or an error. It didn't say which.",
                "Сканирането на Defender завърши с нещо нерешено: заплаха, която чака теб, или грешка. Не каза кое от двете."),
            _ => T(bg, "Defender's scan didn't finish properly, so I can't say whether the PC is clean.", "Сканирането на Defender не завърши както трябва, затова не мога да кажа дали компютърът е чист."),
        };
        return Finding(ScanId, HealthArea.Security, HealthLevel.Unknown, ScanTitle(bg), why + T(bg, " Look in Windows Security; you can start a scan there too.", " Виж в „Защита в Windows“; оттам също може да се пусне сканиране."),
            $"Defender quick scan failed: exit {result.ExitCode}{(result.Error != 0 ? $", 0x{result.Error:X8}" : "")}.", WindowsSecurity(bg));
    }
}
