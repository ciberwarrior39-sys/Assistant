using System.Globalization;
using System.Text.RegularExpressions;
using Assistant.Core.Actions;
using Assistant.Core.Health;
using Assistant.Core.Trouble;

namespace Assistant.Checks;

/// <summary>The full check-up's software half: winget's table as it's really printed, and what is made of what was read.</summary>
static partial class More
{
    static readonly DateTime HealthNow = new(2026, 12, 24, 12, 0, 0);

    static partial void HealthSoftware(CheckFn check, string root, string cases)
    {
        WingetChecks(check);
        WindowsVersionChecks(check);
        SecurityChecks(check);
        ScanChecks(check);
        StopAndCrashChecks(check);
        StartupChecks(check);
        AppUpdateChecks(check);
        AppLoadChecks(check, root);
        InstalledAppChecks(check);
    }

    // The same facts in both languages: what every finding must keep to. Returns the English ones.
    static IReadOnlyList<HealthFinding> InBoth(CheckFn check, string name, Func<bool, IReadOnlyList<HealthFinding>> judge)
    {
        IReadOnlyList<HealthFinding> english = judge(false), bulgarian = judge(true);
        static string Said(HealthFinding finding) => finding.Title + "\n" + finding.Detail + "\n" + string.Join("\n", finding.Options.Select(option => option.Label));
        foreach (HealthFinding finding in english)
        {
            check($"{name}/{finding.Id}: English only", !Regex.IsMatch(Said(finding), @"\p{IsCyrillic}"), Said(finding));
            check($"{name}/{finding.Id}: the fact is short, whole and English", finding.Fact.EndsWith('.') && finding.Fact.Split(' ').Length <= 28 && !Regex.IsMatch(finding.Fact, @"\p{IsCyrillic}"), finding.Fact);
            check($"{name}/{finding.Id}: at most 3 buttons", finding.Options.Count <= 3);
            check($"{name}/{finding.Id}: a problem has a next step", finding.Level != HealthLevel.Problem || finding.Options.Count > 0);
            check($"{name}/{finding.Id}: no doubled or missing full stop", !finding.Detail.Contains("..") && finding.Detail.EndsWith('.'), finding.Detail);
        }
        foreach (HealthFinding finding in bulgarian)
        {
            check($"{name}/{finding.Id}: Bulgarian only", Regex.IsMatch(finding.Detail, @"\p{IsCyrillic}") && !Regex.IsMatch(Said(finding), @"\b(?:the|and|is|are|you|it|to|of|your)\b"), Said(finding));
            check($"{name}/{finding.Id}: sentences end once in Bulgarian", !finding.Detail.Contains("..") && finding.Detail.EndsWith('.'), finding.Detail);
        }
        check($"{name}: the same findings in both", english.Select(finding => (finding.Id, finding.Level, finding.Fact, finding.Options.Count)).SequenceEqual(bulgarian.Select(finding => (finding.Id, finding.Level, finding.Fact, finding.Options.Count))));
        check($"{name}: ids are unique", english.DistinctBy(finding => finding.Id).Count() == english.Count);
        return english;
    }

    static HealthFinding InBoth(CheckFn check, string name, Func<bool, HealthFinding> judge) => InBoth(check, name, bg => (IReadOnlyList<HealthFinding>)[judge(bg)])[0];

    // A table as winget prints it: each column as wide as its longest value, one space between.
    static string Table(string[] header, params string[][] rows)
    {
        int[] widths = header.Select((title, column) => rows.Append(header).Max(row => row[column].Length)).ToArray();
        string Line(string[] row) => string.Concat(row.Select((value, column) => column + 1 == row.Length ? value : value.PadRight(widths[column] + 1)));
        return string.Join("\r\n", [Line(header), new string('-', widths.Sum() + widths.Length - 1), .. rows.Select(Line)]) + "\r\n";
    }

    // ---- winget's table -----------------------------------------------------------------------------------------

    static void WingetChecks(CheckFn check)
    {
        const string spinner = "\r   - \r   \\ \r   | \r                                                                                \r";
        const string bar = "\r  ██████████████████▒▒▒▒▒▒▒▒▒▒▒▒  1024 KB / 6.12 MB\r  ██████████████████████████████  6.12 MB / 6.12 MB\r                                  \r";
        string english = spinner + bar + Table(["Name", "Id", "Version", "Available", "Source"],
            ["Mozilla Firefox (x64 bg)", "Mozilla.Firefox", "128.0.3", "146.0", "winget"],
            ["7-Zip 23.01 (x64)", "7zip.7zip", "23.01", "25.01", "winget"],
            ["Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.36.32532", "Microsoft.VCRedist.2015+.x64", "14.36.32532.0", "14.44.35211.0", "winget"],
            ["VLC media player", "VideoLAN.VLC", "< 3.0.20", "3.0.21", "winget"])
            + "4 upgrades available.\r\n2 package(s) have version numbers that cannot be determined. Use --include-unknown to see all results.\r\n"
            + "\r\nThe following packages have an upgrade available, but require explicit targeting for upgrade:\r\n"
            + Table(["Name", "Id", "Version", "Available", "Source"], ["Discord", "Discord.Discord", "1.0.9154", "1.0.9200", "winget"]);
        IReadOnlyList<AppUpdate> found = WingetTable.Parse(english);
        check("winget: every row, also of the second table, and no footer", found.Select(update => update.Id).SequenceEqual(
            ["Mozilla.Firefox", "7zip.7zip", "Microsoft.VCRedist.2015+.x64", "VideoLAN.VLC", "Discord.Discord"]), string.Join(" | ", found));
        check("winget: a name with spaces and brackets", found[0] == new AppUpdate("Mozilla Firefox (x64 bg)", "Mozilla.Firefox", "128.0.3", "146.0"), found[0].ToString());
        check("winget: an unsure version keeps its sign", found[3].Installed == "< 3.0.20", found[3].ToString());

        // Bulgarian titles, longer than the values under them, and no source column (newer winget with one source).
        found = WingetTable.Parse("\r   / \r" + Table(["Име", "ИД на пакета".Replace(' ', '_'), "Версия", "Налична"],
            ["Календар за всеки ден", "Ivan.Calendar", "1.2", "1.3"], ["WinRAR 6.02 (64-битова)", "RARLab.WinRAR", "6.02.0", "7.13.0"]) + "Налични са 2 надстройки.\r\n");
        check("winget: a Bulgarian table", found.SequenceEqual([new AppUpdate("Календар за всеки ден", "Ivan.Calendar", "1.2", "1.3"), new AppUpdate("WinRAR 6.02 (64-битова)", "RARLab.WinRAR", "6.02.0", "7.13.0")]),
            string.Join(" | ", found));

        // An older winget, printing to a program: cut to 119 columns with "…".
        found = WingetTable.Parse(Table(["Name", "Id", "Version", "Available", "Source"],
            ["Microsoft Visual Studio Commun…", "Microsoft.VisualStudio.2022.Co…", "17.8.34330.188", "17.14.36", "winget"], ["Google Chrome", "Google.Chrome", "120.0.6099.130", "143.0.7499.170", "winget"]) + "2 upgrades available.");
        check("winget: a shortened id is read, but may not be used", found.Count == 2 && found[0].Id.EndsWith('…') && !WingetTable.IsId(found[0].Id) && WingetTable.IsId(found[1].Id), string.Join(" | ", found));

        // Two columns a character, as winget counts them.
        found = WingetTable.Parse("名前           ID           バージョン 利用可能\n------------------------------------------\n微信輸入法     Tencent.Test 1.0        1.1\nABC            Abc.Abc      2.0        2.1\n2 アップグレードを利用できます。\n");
        check("winget: wide characters", found.SequenceEqual([new AppUpdate("微信輸入法", "Tencent.Test", "1.0", "1.1"), new AppUpdate("ABC", "Abc.Abc", "2.0", "2.1")]), string.Join(" | ", found));
        found = WingetTable.Parse("이름   장치 ID     버전 사용 가능 원본\n---------------------------------------\nABC DE Abc.Program 2.0  2.1       winget\n");
        check("winget: titles with a space inside (Korean)", found.SequenceEqual([new AppUpdate("ABC DE", "Abc.Program", "2.0", "2.1")]), string.Join(" | ", found));

        check("winget: colour codes are ignored", WingetTable.Parse("\x1b[2K\r" + Table(["Name", "Id", "Version", "Available"], ["Some app", "Some.App.Here", "1.0", "2.0"]).Replace("Some app", "\x1b[96mSome app\x1b[0m")).Count == 1);
        check("winget: nothing to update", WingetTable.Parse(spinner + "No packages need an update.\r\n").Count == 0 && WingetTable.Parse("").Count == 0 && WingetTable.Parse("--------------------------").Count == 0);
        check("winget: ids that may go on a command line", WingetTable.IsId("Notepad++.Notepad++") && WingetTable.IsId("Python.Python.3.12")
            && new[] { "", "Chrome", "--all", "-e.x", "A.B C", "A.B\"", "A.B\n", "A.B & calc", "A..B", "A.B|x", "А.Б" }.All(id => !WingetTable.IsId(id)));
    }

    // ---- Windows ------------------------------------------------------------------------------------------------

    static void WindowsVersionChecks(CheckFn check)
    {
        HealthFinding Judge(string name, int build, int revision, string edition, DateTime? now = null) =>
            InBoth(check, $"windows {name}", bg => SoftwareRules.Windows(new WindowsFacts(build, revision, "", edition), now ?? HealthNow, bg));

        HealthFinding fine = Judge("25H2", 26200, 10253, "Core");
        check("windows: 25H2 Home is fine until October 2027", fine.Level == HealthLevel.Good && fine.Title == "Windows 11 Home 25H2" && fine.Detail.Contains("12 October 2027"), fine.Detail);
        check("windows: 24H2 ended for Pro, not for Enterprise", Judge("24H2", 26100, 1, "Professional").Level == HealthLevel.Warning && Judge("24H2 business", 26100, 1, "Enterprise").Level == HealthLevel.Good);
        check("windows: over a year without updates is a problem", Judge("23H2", 22631, 1, "Core").Level == HealthLevel.Problem);
        check("windows: the last day still counts, the next doesn't", Judge("last day", 26100, 1, "Core", new DateTime(2026, 10, 13, 23, 0, 0)).Level == HealthLevel.Note
            && Judge("day after", 26100, 1, "Core", new DateTime(2026, 10, 14)).Level == HealthLevel.Warning);

        HealthFinding ten = Judge("10", 19045, 6466, "Core"), extended = Judge("10 ESU", 19045, 6575, "Core");
        check("windows: Windows 10 is told about ESU and its date", ten.Level == HealthLevel.Problem && ten.Detail.Contains("ESU") && ten.Detail.Contains("12 October 2027"), ten.Detail);
        check("windows: Windows 10 that got ESU updates isn't a problem", extended.Level == HealthLevel.Note, extended.Detail);
        check("windows: after ESU nothing of the sort is offered", Judge("10 later", 19045, 9000, "Core", new DateTime(2027, 10, 13)) is { Level: HealthLevel.Problem } over && !over.Detail.Contains("ESU"));
        check("windows: an older Windows 10 goes to 22H2 first", Judge("10 21H2", 19044, 6575, "Professional").Detail.Contains("22H2"));
        check("windows: long-term, server and newer builds are unknown, not a problem",
            new[] { Judge("LTSC", 19044, 1, "EnterpriseS"), Judge("IoT", 26100, 1, "IoTEnterpriseS"), Judge("server", 26100, 1, "ServerStandard"), Judge("newer", 99999, 1, "Core") }.All(finding => finding.Level == HealthLevel.Unknown));
        InBoth(check, "windows unread", bg => SoftwareRules.Windows(null, HealthNow, bg));

        HealthFinding Restart(string name, bool? pending, double days) => InBoth(check, $"restart {name}", bg => SoftwareRules.RestartNeeded(pending, TimeSpan.FromDays(days), bg));
        check("restart: waiting, long ago, recent", Restart("pending", true, 1).Level == HealthLevel.Warning && Restart("long", false, 20).Level == HealthLevel.Note && Restart("fresh", null, 0.5).Level == HealthLevel.Good
            && Restart("one", false, 1.5).Detail.Contains("1 day ago"));
        check("restart: asks before it does", Restart("asks", true, 1).Options is [{ Intent: PowerOff { Restart: true, Confirmed: false } }]);

        UpdateEntry Entry(string title, int result, int daysAgo) => new(title, title, HealthNow.AddDays(-daysAgo), result, 1);
        IReadOnlyList<FailingUpdate> Failing(params UpdateEntry[] history) => UpdateReport.StillFailing(history, HealthNow);
        HealthFinding Updates(string name, IReadOnlyList<FailingUpdate>? failing) => InBoth(check, $"updates {name}", bg => SoftwareRules.Updates(failing, bg));
        check("updates: gone in later, old and Defender's don't count",
            Failing(Entry("KB1 X", 4, 5), Entry("KB1 X", 2, 1), Entry("KB2 Y", 4, 60), Entry("Security Intelligence Update KB2267602", 4, 1)).Count == 0);
        check("updates: failing twice is a warning, once a note", Updates("twice", Failing(Entry("KB1 X", 4, 5), Entry("KB1 X", 4, 1))).Level == HealthLevel.Warning
            && Updates("once", Failing(Entry("KB1 X", 4, 1))).Level == HealthLevel.Note && Updates("none", []).Level == HealthLevel.Good && Updates("unread", null).Level == HealthLevel.Unknown);
    }

    static void StopAndCrashChecks(CheckFn check)
    {
        PcStop Stop(int daysAgo, StopKind kind, uint code = 0) => new(HealthNow.AddDays(-daysAgo), kind, code);
        HealthFinding Stops(string name, params PcStop[] stops) => InBoth(check, $"stops {name}", bg => SoftwareRules.Stops(stops, HealthNow, bg));
        check("stops: updates, the person and an empty battery aren't faults", Stops("fine", Stop(1, StopKind.Updates), Stop(2, StopKind.Person), Stop(3, StopKind.Battery)).Level == HealthLevel.Good);
        check("stops: one power cut is a note, one blue screen a warning", Stops("sudden", Stop(1, StopKind.Sudden)).Level == HealthLevel.Note && Stops("blue", Stop(1, StopKind.BlueScreen, 0x9F)) is { Level: HealthLevel.Warning } blue && blue.Fact.Contains("0x9F"));
        HealthFinding often = Stops("often", Stop(29, StopKind.BlueScreen, 0x9F), Stop(25, StopKind.Sudden), Stop(20, StopKind.Overheated));
        check("stops: three are a problem: back up first; the two-week look isn't offered for older ones", often.Level == HealthLevel.Problem && often.Options is [{ Intent: BackupNow }], often.Fact);
        InBoth(check, "stops unread", bg => SoftwareRules.Stops(null, HealthNow, bg));

        CrashedApp Crashed(string name, int crashes, int hangs, int daysAgo) => new(name, name + ".exe", crashes, hangs, HealthNow.AddDays(-daysAgo), false);
        HealthFinding Crashes(string name, params CrashedApp[] apps) => InBoth(check, $"crashes {name}", bg => SoftwareRules.Crashes(apps, HealthNow, bg));
        check("crashes: twice isn't repeatedly", Crashes("two", Crashed("Foo", 1, 1, 1)).Level == HealthLevel.Good);
        HealthFinding many = Crashes("many", Crashed("Foo", 2, 1, 1), Crashed("Bar", 12, 0, 20), Crashed("Baz", 1, 0, 1));
        check("crashes: the worst first, a button only where the two-week look finds something",
            many.Level == HealthLevel.Warning && many.Detail.IndexOf("Bar", StringComparison.Ordinal) < many.Detail.IndexOf("Foo", StringComparison.Ordinal) && !many.Detail.Contains("Baz") && many.Options is [{ Intent: CrashHistoryCheck { App: "Foo" } }], many.Detail);
        HealthFinding sound = Crashes("sound", new CrashedApp("Windows Audio Device Graph Isolation", "audiodg.exe", 7, 0, HealthNow, OfWindows: true));
        check("crashes: Windows' sound part gets the driver advice, not \"a newer version of the app\"",
            sound.Detail.Contains("sound driver") && !sound.Detail.Contains("version of the app") && !Crashes("app", Crashed("Foo", 5, 0, 1)).Detail.Contains("sound"));
        InBoth(check, "crashes unread", bg => SoftwareRules.Crashes(null, HealthNow, bg));
    }

    // ---- Security -----------------------------------------------------------------------------------------------

    static void SecurityChecks(CheckFn check)
    {
        // States as real PCs report them: 397568 on and current, 397584 on with old definitions, 393472 off; 266240 another maker's, on.
        AntivirusProduct defender = new("Windows Defender", 397568, true), off = defender with { State = 393472 }, other = new("Avast Antivirus", 266240, false);
        check("security: the product states", defender is { On: true, OutOfDate: false } && (defender with { State = 397584 }) is { On: true, OutOfDate: true } && !off.On && other.On);
        var fine = new SecurityFacts([defender], true, new DefenderStatus(true, 0, 3), [], true, true);
        Dictionary<string, HealthFinding> Judge(string name, SecurityFacts facts) => InBoth(check, $"security {name}", bg => SoftwareRules.Security(facts, bg)).ToDictionary(finding => finding.Id);

        Dictionary<string, HealthFinding> found = Judge("fine", fine);
        check("security: everything looked at is shown, and good", found.Keys.SequenceEqual(["antivirus", "virus-list", "last-scan", "threats", "firewall", "uac"]) && found.Values.All(finding => finding.Level == HealthLevel.Good));
        found = Judge("other antivirus", fine with { Antivirus = [off, other], Defender = new DefenderStatus(false, 90, null), Threats = null });
        check("security: another antivirus in charge is fine, and Defender's state doesn't matter then",
            found["antivirus"] is { Level: HealthLevel.Good } && found["antivirus"].Detail.Contains("Avast") && !found.ContainsKey("virus-list") && !found.ContainsKey("threats"));
        check("security: another antivirus that is old", Judge("other old", fine with { Antivirus = [other with { State = 266256 }] })["antivirus"].Level == HealthLevel.Warning);
        found = Judge("off", fine with { Antivirus = [off], AntivirusFine = false, Defender = new DefenderStatus(false, 1, 1) });
        check("security: no protection is a problem with a way to turn it on", found["antivirus"] is { Level: HealthLevel.Problem, Options: [{ Intent: OpenSettings { Link: "windowsdefender://threatsettings/" } }] });
        check("security: Windows' own verdict beats a product whose state says off", Judge("odd product", fine with { Antivirus = [other with { State = 0 }], Defender = null })["antivirus"].Level == HealthLevel.Good);
        found = Judge("old", fine with { Defender = new DefenderStatus(true, 8, 31), Firewall = false, Uac = false });
        check("security: old definitions, old scan, firewall and UAC off", found["virus-list"].Level == HealthLevel.Warning && found["last-scan"].Level == HealthLevel.Note && found["firewall"].Level == HealthLevel.Warning && found["uac"].Level == HealthLevel.Warning);
        found = Judge("unread", new SecurityFacts(null, null, null, null, null, null));
        check("security: what can't be read is never a problem", found.Values.All(finding => finding.Level == HealthLevel.Unknown));
        Judge("half read", fine with { Defender = new DefenderStatus(true, null, null) });

        ThreatEvent Threat(int id, string name, int hoursAgo, int action = 2, bool failed = false) => new(HealthNow.AddHours(-hoursAgo), id, name, action, failed);
        HealthFinding Threats(string name, params ThreatEvent[] events) => Judge($"threats {name}", fine with { Threats = events })["threats"];
        check("threats: dealt with is a note", Threats("done", Threat(1116, "Trojan:Win32/A", 5), Threat(1117, "Trojan:Win32/A", 5)) is { Level: HealthLevel.Note } done && done.Detail.Contains("nothing left"));
        check("threats: back again after it was removed", Threats("again", Threat(1117, "Trojan:Win32/A", 5), Threat(1116, "Trojan:Win32/A", 1)).Level == HealthLevel.Warning);
        check("threats: one that couldn't be removed is a problem, and is the one named",
            Threats("failed", Threat(1117, "Trojan:Win32/A", 5), Threat(1119, "Trojan:Win32/B", 1, failed: true)) is { Level: HealthLevel.Problem } bad && bad.Detail.Contains("/B") && !bad.Detail.Contains("/A"));
        check("threats: allowed is said", Threats("allowed", Threat(1117, "HackTool:Win32/C", 1, action: 6)).Detail.Contains("allowed"));

        const string xml = """
            <Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><EventID>1117</EventID></System><EventData>
            <Data Name='Product Name'>Microsoft Defender Antivirus</Data><Data Name='Threat ID'>2147519003</Data><Data Name='Threat Name'>Virus:DOS/EICAR_Test_File</Data>
            <Data Name='Action ID'>2</Data><Data Name='Action Name'>Карантина</Data><Data Name='Error Code'>0x00000000</Data><Data Name='Path'>file:_C:\Users\ann\x.com</Data></EventData></Event>
            """;
        check("threats: read from the log's XML", ThreatEvent.FromXml(xml, 1117, HealthNow) == new ThreatEvent(HealthNow, 1117, "Virus:DOS/EICAR_Test_File", 2, false));
        check("threats: an error code is a failure", ThreatEvent.FromXml(xml.Replace("0x00000000", "0x80508023"), 1117, HealthNow) is { Failed: true });
        check("threats: a restart that finishes the removal isn't a failure",
            ThreatEvent.FromXml(xml.Replace("0x00000000", "0x80508022"), 1118, HealthNow) is { Failed: false, NeedsRestart: true } half
            && Threats("restart", half) is { Level: HealthLevel.Warning } toRestart && toRestart.Options.Any(option => option.Intent is PowerOff { Restart: true }));
        check("threats: 1118 alone is no failure", Threats("passing", Threat(1118, "Trojan:Win32/A", 1)).Level == HealthLevel.Warning);
        check("threats: broken or empty XML is no threat", ThreatEvent.FromXml("<Event", 1116, HealthNow) is null && ThreatEvent.FromXml("<Event/>", 1116, HealthNow) is null);
    }

    static void ScanChecks(CheckFn check)
    {
        ThreatEvent threat = new(HealthNow, 1116, "Trojan:Win32/A", 0, false);
        HealthFinding Scan(string name, int exit, uint error, params ThreatEvent[]? found) => InBoth(check, $"scan {name}", bg => SoftwareRules.Scan(new ScanResult(exit, error, found, TimeSpan.FromMinutes(4)), bg));
        check("scan: clean", Scan("clean", 0, 0) is { Level: HealthLevel.Good } clean && clean.Detail.Contains("no threats"));
        check("scan: without the log it doesn't claim that nothing was found", Scan("no log", 0, 0, null) is { Level: HealthLevel.Good } blind && !blind.Detail.Contains("no threats"));
        check("scan: found and removed, found and still there", Scan("removed", 0, 0, threat, threat).Level == HealthLevel.Warning
            && Scan("open", 2, 0, threat) is { Level: HealthLevel.Problem, Options: [{ Intent: OpenSettings { Link: "windowsdefender://threat/" } }] });
        check("scan: exit code 2 alone is no threat: not allowed, stopped service, anything else",
            new[] { Scan("denied", 2, 0x80070005), Scan("service", 2, 0x800106BA), Scan("other", 2, 0x8050111C), Scan("silent", 2, 0) }.All(finding => finding.Level == HealthLevel.Unknown)
            && Scan("denied again", 2, 0x80070005).Detail.Contains("administrator"));
        InBoth(check, "scan by another", bg => SoftwareRules.ScanByOther("Avast", bg));
        InBoth(check, "scan not started", bg => SoftwareRules.ScanNotRun(bg));
    }

    // ---- Apps ---------------------------------------------------------------------------------------------------

    static void StartupChecks(CheckFn check)
    {
        StartupItem Item(string name, bool changeable = true) => new(name, name, false, changeable);
        HealthFinding Startup(string name, params StartupItem[] items) => InBoth(check, $"startup {name}", bg => SoftwareRules.Startup(items, bg));
        check("startup: none and few are fine", Startup("none").Level == HealthLevel.Good && Startup("few", Item("SecurityHealth", false), Item("OneDrive")) is { Level: HealthLevel.Good, Options.Count: 0 });
        HealthFinding some = Startup("some", Item("SecurityHealth", false), Item("com.squirrel.Teams.Teams"), Item("MicrosoftEdgeAutoLaunch_1A2B"), Item("Steam", false));
        check("startup: the optional ones get buttons under names people know, the rest Settings",
            some.Options.Select(option => option.Intent).SequenceEqual([new StartupApp("Teams", "com.squirrel.Teams.Teams", false, false), new StartupApp("Microsoft Edge", "MicrosoftEdgeAutoLaunch_1A2B", false, false),
                new OpenSettings("Startup apps", "ms-settings:startupapps")]) && !some.Detail.Contains("right away: SecurityHealth"), some.Detail);
        check("startup: many", Startup("many", [.. Enumerable.Range(1, 9).Select(i => Item("App" + i))]) is { Level: HealthLevel.Note, Options.Count: 1 });
        check("startup: never more than 3 buttons", Startup("optional", Item("Steam"), Item("Discord"), Item("Spotify"), Item("Viber")).Options.Count == 3);
    }

    static void AppUpdateChecks(CheckFn check)
    {
        string[] header = ["Name", "Id", "Version", "Available", "Source"];
        IReadOnlyList<HealthFinding> Judge(string name, WingetRun run) => InBoth(check, $"app updates {name}", bg => SoftwareRules.AppUpdates(run, bg));
        IReadOnlyList<HealthFinding> found = Judge("some", new WingetRun(0, Table(header, ["Google Chrome", "Google.Chrome", "120.0", "143.0", "winget"], ["7-Zip 25.00", "7zip.7zip", "25.00", "25.01", "winget"],
            ["Paint.NET", "dotPDN.PaintDotNet", "5.0", "5.1", "winget"], ["Mozilla Thunderb…", "Mozilla.Thunderbi…", "115.0", "140.0", "winget"])));
        check("app updates: a summary with all of them, then the ones where old is unsafe", found.Select(finding => finding.Id).SequenceEqual(["app-updates", "update-google-chrome", "update-7zip-7zip"]), string.Join(" ", found.Select(finding => finding.Id)));
        check("app updates: the summary names every app and version", found[0].Level == HealthLevel.Note && found[0].Detail.Contains("Paint.NET: 5.0 → 5.1") && found[0].Detail.Contains("Thunderb…: 115.0 → 140.0"), found[0].Detail);
        check("app updates: a whole version behind is a warning, a small fix a note", found[1].Level == HealthLevel.Warning && found[2].Level == HealthLevel.Note);
        check("app updates: the button updates that app", found[1].Options is [{ Intent: UpdateApp { WingetId: "Google.Chrome", Name: "Google Chrome", Bulgarian: false } }]);
        found = Judge("cut", new WingetRun(0, Table(header, ["Microsoft .NET Runtime", "Microsoft.DotNet.Runti…", "8.0.1", "8.0.22", "winget"])));
        check("app updates: a shortened id gets no button", found.Count == 2 && found[1].Options.Count == 0 && found[1].Detail.Contains("own menu"));
        check("app updates: at most 5 besides the summary", Judge("many", new WingetRun(0, Table(header, [.. Enumerable.Range(1, 9).Select(i => new[] { "Python " + i, "Python.Python.3." + i, "3.1", "3.2", "winget" })]))).Count == 6);
        // Rows from a real Bulgarian PC.
        static string[] Row(string name, string id, string installed, string available) => [name, id, installed, available, "winget"];
        found = Judge("real", new WingetRun(0, Table(header,
            Row("Node.js", "OpenJS.NodeJS.LTS", "24.21.0", "24.22.3"),
            Row("Java 8 Update 401 (64-bit)", "Oracle.JavaRuntimeEnvironment", "8.0.4010.10", "8.0.5130.4"),
            Row("Microsoft Visual C++ v14 Redistributable (x86) - 14.51.36247", "Microsoft.VCRedist.2015+.x86", "14.51.36247.0", "14.52.37029.0"),
            Row("7-Zip 25.01 (x64)", "7zip.7zip", "25.01", "26.06"),
            Row("AnyDesk", "AnyDesk.AnyDesk", "ad 9.0.17", "9.8.6"),
            Row("VLC media player", "VideoLAN.VLC", "3.0.21", "3.0.24"),
            Row("WinRAR 7.13 (64-битова версия)", "RARLab.WinRAR", "7.13.0", "7.30.0"),
            Row("Arduino IDE 2.3.10", "ArduinoSA.IDE.stable", "2.3.10", "2.3.11"),
            Row("K-Lite Codec Pack 19.3.5 Full", "CodecGuide.K-LiteCodecPack.Full", "19.3.5", "20.3.0"),
            Row("Krita (x64) 5.3.3 (git 858d352)", "KDE.Krita", "5.3.3.0", "5.3.5.0"),
            Row("Wireshark 5.0.0 x64", "WiresharkFoundation.Wireshark", "5.0.0", "5.0.1"),
            Row("Microsoft ODBC Driver 17 for SQL Server", "Microsoft.msodbcsql.17", "17.10.6.1", "17.11.1.1"),
            Row("SQL Server Management Studio 22", "Microsoft.SQLServerManagementStudio.22", "22.8.2", "22.13.2"),
            Row("Visual Studio Community 2026", "Microsoft.VisualStudio.Community", "18.0.1", "18.1.0"),
            Row("Unity 6000.3.2f1", "Unity.Unity.6000", "6000.3.2f1", "6000.7.1f1"),
            Row("Unity Hub", "Unity.UnityHub", "< 4.0.4.65535", "4.0.4.65535"))));
        string[] lines = found[0].Detail.Split('\n');
        check("app updates: one app a line, clean names and versions", lines[1..^1].Select(line => line[..line.IndexOf(':')]).SequenceEqual(["Node.js", "Java 8 Update 401",
            "Microsoft Visual C++ v14 Redistributable (x86)", "7-Zip", "AnyDesk", "VLC media player", "WinRAR", "Arduino IDE", "K-Lite Codec Pack Full", "Krita", "Wireshark",
            "Microsoft ODBC Driver 17 for SQL Server", "SQL Server Management Studio 22", "Visual Studio Community 2026"])
            && lines.Contains("7-Zip: 25.01 → 26.06") && lines.Contains("AnyDesk: 9.0.17 → 9.8.6") && !found[0].Fact.Contains('\n'), found[0].Detail);
        check("app updates: the ones that matter most get their own finding", found.Skip(1).Select(finding => finding.Id).SequenceEqual(
            ["update-7zip-7zip", "update-anydesk-anydesk", "update-rarlab-winrar", "update-videolan-vlc", "update-oracle-javaruntimeenvironment"]), string.Join(" ", found.Select(finding => finding.Id)));
        check("app updates: a runtime is a note, with the apps that use it to close", found[^1].Level == HealthLevel.Note && found[^1].Detail.Contains("apps that use it") && !found[^1].Detail.Contains("Save your work"), found[^1].Detail);
        check("app updates: a new main number of a file opener still warns", found[1].Level == HealthLevel.Warning);
        check("app updates: nothing new", Judge("none", new WingetRun(0, "No packages need an update."))[0].Level == HealthLevel.Good && Judge("nothing found", new WingetRun(unchecked((int)0x8A150014), ""))[0].Level == HealthLevel.Good);
        check("app updates: offline, missing and too slow are unknown", Judge("offline", new WingetRun(unchecked((int)0x80072EE7), ""))[0].Level == HealthLevel.Unknown
            && Judge("missing", new WingetRun(null, "", Missing: true))[0].Level == HealthLevel.Unknown && Judge("slow", new WingetRun(null, ""))[0].Level == HealthLevel.Unknown);

        var update = new UpdateApp("Firefox", "Mozilla.Firefox");
        ActionReply Updated(uint code) => SoftwareRules.Updated(update, new WingetRun(unchecked((int)code), ""));
        check("update: done", Updated(0).Text == "Firefox is updated.");
        check("update: only 0 and \"restart to finish\" say it's updated", new uint[] { 0x8A150006, 0x8A150101, 0x800704C7, 0x8A15002B, 0x8A150041, 0x8A15010A, 1 }.All(code => !Updated(code).Text.Contains("is updated")) && Updated(0x8A150109).Text.Contains("is updated"));
        check("update: open apps can be tried again", Updated(0x8A150101).Text.Contains("is open") && Updated(0x8A150101).Options is [{ Intent: UpdateApp }]);
        check("update: a restart asks first", Updated(0x8A15010A).Options is [{ Intent: PowerOff { Restart: true, Confirmed: false } }]);
        check("update: an unknown code is shown", Updated(0x8A150006).Text.Contains("0x8A150006"));
        foreach (uint code in new uint[] { 0, 0x8A15002B, 0x8A150101, 0x8A150109, 0x8A15010A, 0x8A15010B, 0x800704C7, 0x8A150019, 0x8A150041, 0x8A150105, 0x8A150102, 0x8A150008, 0x8A150011, 0x8A15003A, 0x8A15008E, 0x8A150006 })
            InLanguage(check, $"update 0x{code:X8}", bg => SoftwareRules.Updated(update with { Bulgarian = bg }, new WingetRun(unchecked((int)code), "")));
        InLanguage(check, "update, bad id", bg => SoftwareRules.Updated(update with { Bulgarian = bg }, null));
        InLanguage(check, "update, no winget", bg => SoftwareRules.Updated(update with { Bulgarian = bg }, new WingetRun(null, "", Missing: true)));
        InLanguage(check, "update, too long", bg => SoftwareRules.Updated(update with { Bulgarian = bg }, new WingetRun(null, "")));
    }

    static void AppLoadChecks(CheckFn check, string root)
    {
        const long gb = 1L << 30, total = 8 * gb - (200L << 20); // "8 GB" reports a little less
        DateTime start = HealthNow.AddDays(-2);
        var log = new AppLoadLog();
        for (int i = 0; i < 20; i++)
            log.Add(new Dictionary<string, long> { ["chrome"] = i == 0 ? 7 * gb : 5 * gb, ["notepad"] = 50L << 20, ["Unity"] = 2 * gb + gb / 4, ["game"] = i < 2 ? 6 * gb : 0 }, start.AddMinutes(10 * i));
        check("app memory: a few hours aren't \"usually\" yet, a day later they are", !log.Enough(start.AddHours(5)) && log.Enough(HealthNow));
        check("app memory: small ones and one-off moments aren't kept", log.Usual().Select(app => app.Program).SequenceEqual(["chrome", "Unity"]));
        AppUse chrome = log.Usual()[0];
        check("app memory: average and highest", chrome.TypicalBytes >> 20 == (7 * 1024 + 19 * 5 * 1024) / 20 && chrome.PeakBytes == 7 * gb, chrome.ToString());

        IReadOnlyList<HealthFinding> Judge(string name, AppLoadLog samples, params RunningApp[] running) => InBoth(check, $"app memory {name}", bg => SoftwareRules.AppLoads(running, samples, total, HealthNow, bg));
        var open = new RunningApp("chrome", gb, true, false);
        IReadOnlyList<HealthFinding> heavy = Judge("usual", log, open);
        check("app memory: says the numbers against this PC's memory", heavy[0].Level == HealthLevel.Warning && heavy[0].Detail.Contains("Chrome usually takes 5.1 GB of your 8 GB, at times 7 GB"), heavy[0].Detail);
        check("app memory: the close button is only for an open window", heavy[0].Options is [{ Intent: CloseApp { ProcessName: "chrome" } }] && heavy[1].Id == "heavy-unity" && heavy[1] is { Level: HealthLevel.Note, Options.Count: 0 });
        check("app memory: a comma in Bulgarian", SoftwareRules.AppLoads([open], log, total, HealthNow, true)[0].Detail.Contains("5,1 GB"));

        HealthFinding now = Judge("now", new AppLoadLog(), new RunningApp("chrome", 6 * gb, true, false))[0];
        check("app memory: before a day of samples it's a note, and says so", now.Level == HealthLevel.Note && now.Detail.Contains("right now") && !now.Detail.Contains("usually"), now.Detail);
        check("app memory: shared memory never makes it more than the PC has", Judge("over", new AppLoadLog(), new RunningApp("chrome", 20 * gb, true, false))[0].Detail.Contains("7.8 GB of your 8 GB"));
        HealthFinding model = Judge("own model", new AppLoadLog(), new RunningApp("ollama", 4 * gb, false, false))[0];
        check("app memory: its own model is named as its own, with its own settings", model.Title.Contains("My own local model") && model.Options is [{ Intent: OpenSettings { Link: ActionParser.AssistantSettings } }]);
        check("app memory: itself, and parts of Windows, are never offered to close", Judge("itself", new AppLoadLog(), new RunningApp("Assistant", 3 * gb, true, true))[0].Options.Count == 0
            && Judge("windows", new AppLoadLog(), new RunningApp("dwm", 3 * gb, true, true))[0].Options is [{ Intent: PowerOff { Confirmed: false } }]);
        check("app memory: Riot's programs are left alone", Judge("riot", new AppLoadLog(), new RunningApp("VALORANT-Win64-Shipping", 5 * gb, true, false))[0].Options.Count == 0);
        check("app memory: light apps are fine", Judge("light", new AppLoadLog(), new RunningApp("notepad", gb / 2, true, false)) is [{ Level: HealthLevel.Good }]);
        check("app memory: unread is unknown", Judge("unread", new AppLoadLog()) is [{ Level: HealthLevel.Unknown }]);

        string file = Path.Combine(root, "deeper", "app-memory.json");
        log.Save(file);
        AppLoadLog back = AppLoadLog.Load(file);
        check("app memory: kept in the file", back.Usual().SequenceEqual(log.Usual()) && back.Since == log.Since && back.Samples == 20);
        back.Add(new Dictionary<string, long>(), start.AddDays(6));
        check("app memory: a week is kept", back.Days.Count == 2);
        back.Add(new Dictionary<string, long> { ["Unity"] = gb }, start.AddDays(9));
        check("app memory: older days go", back.Days.Count == 2 && back.Usual().Count == 0);
        back.Add(new Dictionary<string, long>(), start.AddDays(60));
        check("app memory: after a long break it starts over", !back.Enough(start.AddDays(60)) && back.Samples == 1);
        File.WriteAllText(file, "{ broken");
        check("app memory: a broken file starts over", AppLoadLog.Load(file).Samples == 0 && AppLoadLog.Load(Path.Combine(root, "none.json")).Samples == 0);
    }

    static void InstalledAppChecks(CheckFn check)
    {
        InstalledEntry App(string name, bool hidden = false) => new(name, hidden);
        IReadOnlyList<string> names = InstalledApps.Names([
            App("Mozilla Firefox (x64 bg)"), App("Mozilla Maintenance Service"), App("7-Zip 23.01 (x64)"), App("7-Zip 23.01"), App("Python 3.12.1 (64-bit)"), App("paint.net"), App("Paint.NET"),
            App("Microsoft 365 - bg-bg"), App("Microsoft Office Professional Plus 2021 - en-us"), App("Left 4 Dead 2"), App("Git version 2.43.0"), App("NVIDIA GeForce Experience 3.27.0.120"), App("Notepad++ (64-bit x64)"),
            App("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.36.32532"), App("Microsoft .NET Runtime - 8.0.1 (x64)"), App("Microsoft Windows Desktop Runtime - 8.0.1 (x64)"), App("Java 8 Update 401 (64-bit)"),
            App("Microsoft Edge WebView2 Runtime"), App("NVIDIA Graphics Driver 551.23"), App("Realtek High Definition Audio Driver"), App("AMD Chipset Software"), App("Security Update for Microsoft Office (KB5002138)"),
            App("Vulkan Run Time Libraries 1.3"), App("Helper part", hidden: true), App("  "),
        ]);
        check("installed apps: names a person knows, once each, without versions, runtimes and drivers",
            names.SequenceEqual(["7-Zip", "Git", "Left 4 Dead 2", "Microsoft 365", "Microsoft Office Professional Plus 2021", "Mozilla Firefox", "Mozilla Maintenance Service", "Notepad++", "NVIDIA GeForce Experience", "paint.net", "Python"]),
            string.Join(" | ", names));
    }
}
