using System.Text.RegularExpressions;
using Assistant.Core.Actions;
using Assistant.Core.Trouble;

namespace Assistant.Checks;

/// <summary>
/// Stuck apps, crashes and restarts: which log entry means what, what is offered, and when the watcher speaks up. The log
/// entries have the values real ones have, in their order.
/// </summary>
static partial class More
{
    static partial void Crashes(CheckFn check, string root, string cases)
    {
        StuckChecks(check);
        WatchChecks(check);
        StopChecks(check);
        RestartReplyChecks(check);
        AppCrashChecks(check);
    }

    // All of a reply that is shown.
    static string Shown(ActionReply reply) => reply.Text + "\n" + string.Join("\n", reply.Options.Select(option => option.Label));

    static void InLanguage(CheckFn check, string name, Func<bool, ActionReply?> reply)
    {
        string english = Shown(reply(false)!), bulgarian = Shown(reply(true)!);
        check($"{name}: English only", !Regex.IsMatch(english, @"\p{IsCyrillic}"), english);
        check($"{name}: Bulgarian only", !Regex.IsMatch(bulgarian, @"[A-Za-z]{2,}(?:\s+[A-Za-z]{2,}){2,}") && Regex.IsMatch(bulgarian, @"\p{IsCyrillic}"), bulgarian);
        check($"{name}: at most 5 buttons", reply(false)!.Options.Count <= 5 && reply(true)!.Options.Count <= 5);
        check($"{name}: buttons stay in Bulgarian", reply(true)!.Options.All(option => option.Intent is not TroubleIntent { Bulgarian: false } and not CloseApp { Bulgarian: false }));
    }

    // ---- Stuck apps ---------------------------------------------------------------------------------------------

    static OpenApp App(string name, string program, int id, bool hung = false, long started = 1000, params string[] titles) =>
        new(name, program, id, started, hung, titles);

    static void StuckChecks(CheckFn check)
    {
        OpenApp word = App("Microsoft Word", "WINWORD", 10, titles: "Essay - Word");
        OpenApp chrome = App("Google Chrome", "chrome", 20, titles: "How to use Word - Google Chrome");
        OpenApp stuckWord = word with { Hung = true }, stuckChrome = chrome with { Hung = true };
        ActionReply? Check(string name, params OpenApp[] open) => StuckReport.Check(open, name, false, false);
        static bool Ends(ActionReply? reply) => reply!.Options.Any(option => option.Intent is EndStuckApp);

        check("stuck: a name that isn't an open app goes back to the chat", Check("the ship", word, chrome) is null);
        check("stuck: \"pass\" isn't KeePass's window \"password\"", Check("pass", App("Manager", "km", 1, titles: "password list")) is null);
        ActionReply? named = Check("word", chrome, stuckWord);
        check("stuck: Word is Word, not the browser tab about it",
            named!.Options.Select(option => option.Intent).SequenceEqual([new WaitForStuckApp("Microsoft Word", 10), new EndStuckApp("Microsoft Word", 10, 1000)]), Shown(named));
        check("stuck: a stuck browser isn't taken for the Word that was asked about", !Check("word", stuckChrome, word)!.Text.Contains("isn't responding"));
        check("stuck: found by its program name", Check("chrome", stuckChrome)!.Text.Contains("Google Chrome isn't responding"));
        check("stuck: found by its window title when nothing else fits", Check("essay", stuckWord, chrome)!.Text.Contains("Microsoft Word"));
        check("stuck: the first button is to wait, and ending isn't confirmed yet",
            named.Options[0].Intent is WaitForStuckApp && named.Options[1].Intent is EndStuckApp { Confirmed: false });

        ActionReply? fine = Check("word", word);
        check("stuck: an app that responds is closed the polite way first, by force second",
            fine!.Options.Select(option => option.Intent).SequenceEqual([new CloseApp("Microsoft Word", "WINWORD"), new EndStuckApp("Microsoft Word", 10, 1000)]), Shown(fine));
        check("stuck: without a name only the stuck ones are listed", Check("", word, stuckChrome) is { } one && one.Text.Contains("Chrome") && !one.Text.Contains("Microsoft Word"));
        ActionReply? both = Check("", stuckWord, stuckChrome);
        check("stuck: two stuck apps get a button each", both!.Options.Count(option => option.Intent is EndStuckApp) == 2 && both.Text.Contains("Microsoft Word and Google Chrome"), Shown(both));
        check("stuck: nothing stuck offers the check for slowness", Check("", word)!.Options.Any(option => option.Intent is PcCheckUp { Kind: CheckUpKind.Speed }));
        check("stuck: one whose start can't be read isn't offered to end", !Ends(Check("", stuckWord with { StartedTicks = 0 })) && !Ends(Check("word", word with { StartedTicks = 0 })));
        check("stuck: nothing is offered while a game runs",
            StuckReport.Check([stuckWord], "", true, false)!.Options.Count == 0 && StuckReport.Check([word], "word", true, false)!.Options.Count == 0);

        var end = new EndStuckApp("Microsoft Word", 10, 1000);
        ActionReply ask = StuckReport.Ask(end, false);
        check("stuck: asking says the unsaved work is lost, and yes is the same process, confirmed",
            ask.Text.Contains("lost") && Equals(ask.Options[0].Intent, end with { Confirmed = true }) && ask.Options[1].Intent is WaitForStuckApp { ProcessId: 10 }, Shown(ask));
        check("stuck: only a browser's tabs are mentioned", StuckReport.Ask(end, true).Text.Contains("tabs") && !ask.Text.Contains("tabs"));
        check("stuck: one that won't end isn't called closed", !StuckReport.Ended(end, EndResult.StillThere).Text.Contains("Closed"));
        check("stuck: Riot's programs are left alone", StuckReport.IsRiot("RiotClientServices") && StuckReport.IsRiot("VALORANT-Win64-Shipping")
            && StuckReport.IsRiot("League of Legends") && StuckReport.IsRiot("vgc") && !StuckReport.IsRiot("WINWORD"));

        InLanguage(check, "stuck, one", bg => StuckReport.Check([stuckWord], "", false, bg));
        InLanguage(check, "stuck, two", bg => StuckReport.Check([stuckWord, stuckChrome], "", false, bg));
        InLanguage(check, "stuck, none", bg => StuckReport.Check([], "", false, bg));
        InLanguage(check, "stuck, fine", bg => StuckReport.Check([word], "word", false, bg));
        InLanguage(check, "stuck, can't end", bg => StuckReport.Check([stuckWord with { StartedTicks = 0 }], "", false, bg));
        InLanguage(check, "stuck, in a game", bg => StuckReport.Check([stuckWord], "", true, bg));
        InLanguage(check, "stuck, asking", bg => StuckReport.Ask(end with { Bulgarian = bg }, true));
        InLanguage(check, "stuck, waiting", bg => StuckReport.Waiting(new WaitForStuckApp("Word", 1, bg)));
        foreach (EndResult result in Enum.GetValues<EndResult>())
            InLanguage(check, $"stuck, {result}", bg => StuckReport.Ended(end with { Bulgarian = bg }, result));
        StuckNotice notice = StuckReport.Notice(stuckWord, true);
        check("stuck: the watcher's note is short and its reply has the same buttons",
            notice.Note == "Microsoft Word не реагира" && notice.Reply.Options.Select(option => option.Intent)
                .SequenceEqual([new WaitForStuckApp("Microsoft Word", 10, true), new EndStuckApp("Microsoft Word", 10, 1000, false, true)]));
    }

    static void WatchChecks(CheckFn check)
    {
        var start = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        OpenApp word = App("Word", "WINWORD", 10, true), other = App("Word", "winword", 11, true, 2000);

        // Looks every 5 seconds; returns the seconds at which it told.
        static List<int> Told(StuckWatch watch, DateTime start, int seconds, Func<int, OpenApp?> hung, bool waiting = false)
        {
            var told = new List<int>();
            for (int second = 0; second <= seconds; second += 5)
            {
                OpenApp? app = hung(second);
                HashSet<int> ids = app is null ? [] : [app.ProcessId];
                foreach (int id in watch.Due(ids, start.AddSeconds(second)))
                    if (watch.Tell(id, app, waiting, start.AddSeconds(second))) told.Add(second);
            }
            return told;
        }
        void Is(string name, List<int> got, params int[] want) => check($"watcher: {name}", got.SequenceEqual(want), string.Join(", ", got));

        Is("tells once, after 20 seconds", Told(new StuckWatch(), start, 600, _ => word), 20);
        Is("a break starts the 20 seconds again", Told(new StuckWatch(), start, 60, second => second == 15 ? null : word), 40);
        Is("short hangs are never told", Told(new StuckWatch(), start, 600, second => second % 20 == 0 ? null : word));
        Is("not again for the same process, even hours later", Told(new StuckWatch(), start, 3 * 3600, second => second is > 60 and < 2 * 3600 ? null : word), 20);
        Is("not the same program again within an hour", Told(new StuckWatch(), start, 1800, second => second < 60 ? word : second < 120 ? null : other), 20);
        Is("the same program again after an hour", Told(new StuckWatch(), start, 5400, second => second < 60 ? word : second < 4000 ? null : other), 20, 4020);
        Is("nothing after \"I'll wait\"", Told(new StuckWatch(), start, 600, _ => word, waiting: true));

        var windows = new StuckWatch();
        windows.Due(new HashSet<int> { 5 }, start);
        check("watcher: one with nothing to tell is looked at once",
            windows.Due(new HashSet<int> { 5 }, start.AddSeconds(20)).SequenceEqual([5]) && !windows.Tell(5, null, false, start.AddSeconds(20))
            && windows.Due(new HashSet<int> { 5 }, start.AddSeconds(25)).Count == 0);
        var slept = new StuckWatch();
        slept.Due(new HashSet<int> { 5 }, start);
        check("watcher: the time the PC slept doesn't count", slept.Due(new HashSet<int> { 5 }, start.AddHours(8)).Count == 0);
        var two = new StuckWatch();
        two.Due(new HashSet<int> { 5, 6 }, start);
        two.Due(new HashSet<int> { 6 }, start.AddSeconds(10));
        check("watcher: each process has its own time", two.Due(new HashSet<int> { 5, 6 }, start.AddSeconds(20)).SequenceEqual([6]));
    }

    // ---- Restarts -----------------------------------------------------------------------------------------------

    static readonly DateTime Now = new(2026, 12, 22, 18, 0, 0); // a Tuesday

    static LogEvent Dirty(DateTime time, uint code = 0, long powerButton = 0) =>
        new(time, "Microsoft-Windows-Kernel-Power", 41, [$"{code}", "0", "0", "0", "0", "0", $"{powerButton}", "0", "41", "False", "5", "0", "False", "0"]);

    static LogEvent BlueScreenEntry(DateTime time, string code) =>
        new(time, "Microsoft-Windows-WER-SystemErrorReporting", 1001, [$"{code} (0x0000000000000003, 0xffffb80a4c1b5060, 0xfffff8045b6bf7f0, 0xffffb80a52a2a010)", @"C:\WINDOWS\MEMORY.DMP", "d1529296-da18-4005-8252-b3748a777fa8"]);

    // 6008 with its time as bytes, as in the real log: local time first, then the same in UTC and some counters.
    static LogEvent Unexpected(DateTime time, DateTime alive)
    {
        int[] parts = [alive.Year, alive.Month, (int)alive.DayOfWeek, alive.Day, alive.Hour, alive.Minute, alive.Second, alive.Millisecond];
        string bytes = string.Concat(parts.Select(part => Convert.ToHexString(BitConverter.GetBytes((ushort)part))));
        return new(time, "EventLog", 6008, ["03:01:39", "\u200e22.\u200e03.\u200e2020", "", "", "273358", "", "", bytes + bytes + new string('0', 64)]);
    }

    static LogEvent Request(DateTime time, string process, string code = "0x0", string kind = "restart") =>
        new(time, "User32", 1074, [$"{process} (DESKTOP-1)", "DESKTOP-1", "Other (Unplanned)", code, kind, "", @"DESKTOP-1\me"]);

    static LogEvent BatterySleep(DateTime time, string reason = "2") => new(time, "Microsoft-Windows-Kernel-Power", 42, ["5", "5", reason, "0", "30"]);

    static LogEvent CriticalBattery(DateTime time, string index = "0", string ignored = "0", string action = "3") =>
        new(time, "Microsoft-Windows-Kernel-Power", 524, [index, "1", "4", "0", "128", ignored, "1", action, "5", "1", "4"]);

    static LogEvent TooHot(DateTime time) => new(time, "Microsoft-Windows-Kernel-Power", 86, ["9", @"\_TZ.TZ00", "", "378"]);

    static void StopChecks(CheckFn check)
    {
        void Is(string name, IEnumerable<LogEvent> events, params PcStop[] want)
        {
            List<PcStop> got = CrashReport.Stops(events);
            check($"restarts: {name}", got.SequenceEqual(want), string.Join(" | ", got));
        }
        DateTime at = Now.AddDays(-1);

        Is("nothing in the log", []);
        Is("41 without a code is a sudden stop", [Dirty(at)], new PcStop(at, StopKind.Sudden));
        Is("41 has the code as a decimal number (159 is 0x9F)", [Dirty(at, 159)], new PcStop(at, StopKind.BlueScreen, 0x9F));
        Is("1001 has it as text, when 41 has none", [Dirty(at), BlueScreenEntry(at.AddMinutes(2), "0x0000001e")], new PcStop(at, StopKind.BlueScreen, 0x1E));
        Is("1001 alone counts too, also under its old name", [BlueScreenEntry(at, "0x00000124") with { Source = "BugCheck" }], new PcStop(at, StopKind.BlueScreen, 0x124));
        Is("a code with the top bit set", [BlueScreenEntry(at, "0xc000021a")], new PcStop(at, StopKind.BlueScreen, 0xC000021A));
        Is("41, 6008 and 1001 of one start are one stop, at the time Windows was last alive",
            [Unexpected(at.AddSeconds(8), at.AddHours(-9)), Dirty(at, 209), BlueScreenEntry(at.AddMinutes(3), "0x000000d1")], new PcStop(at.AddHours(-9), StopKind.BlueScreen, 0xD1));
        Is("6008 without readable bytes keeps the time of the start", [new LogEvent(at, "EventLog", 6008, ["03:01:39", "22.03.2020", new string('F', 128)])], new PcStop(at, StopKind.Sudden));
        Is("two crashes a few minutes apart are two", [Dirty(at, 26), BlueScreenEntry(at.AddMinutes(1), "0x0000001a"), Dirty(at.AddMinutes(6), 80), BlueScreenEntry(at.AddMinutes(7), "0x00000050")],
            new PcStop(at, StopKind.BlueScreen, 0x1A), new PcStop(at.AddMinutes(6), StopKind.BlueScreen, 0x50));
        Is("the held power button", [Dirty(at, powerButton: 131728546170882432)], new PcStop(at, StopKind.PowerButtonHeld));
        Is("a blue screen after which the button was held is still a blue screen", [Dirty(at, 159, 131728546170882432)], new PcStop(at, StopKind.BlueScreen, 0x9F));

        Is("too hot, then off", [TooHot(at), Dirty(at.AddMinutes(5))], new PcStop(at.AddMinutes(5), StopKind.Overheated));
        Is("too hot alone", [TooHot(at)], new PcStop(at, StopKind.Overheated));
        Is("the battery ran out in the evening, and the PC was started in the morning",
            [CriticalBattery(at.AddHours(-10)), BatterySleep(at.AddHours(-10)), Dirty(at), Unexpected(at.AddSeconds(5), at.AddHours(-10).AddMinutes(1))], new PcStop(at.AddHours(-10).AddMinutes(1), StopKind.Battery));
        Is("an empty battery that put the PC to sleep in time is one stop", [CriticalBattery(at), BatterySleep(at.AddSeconds(2))], new PcStop(at, StopKind.Battery));
        Is("going to sleep for another reason isn't the battery", [BatterySleep(at, "0"), BatterySleep(at, "7")]);
        Is("battery levels Windows ignored, only low, or without an action don't count", [CriticalBattery(at, ignored: "1"), CriticalBattery(at, index: "1"), CriticalBattery(at, action: "0")]);
        Is("yesterday's empty battery isn't today's cause", [BatterySleep(at.AddDays(-1)), Dirty(at)], new PcStop(at.AddDays(-1), StopKind.Battery), new PcStop(at, StopKind.Sudden));
        Is("a hardware error around it", [Dirty(at), new LogEvent(at.AddSeconds(20), "Microsoft-Windows-WHEA-Logger", 18, ["3", "0", "27"])], new PcStop(at, StopKind.Sudden, HardwareError: true));

        Is("updates, by Windows' installer", [Request(at, @"C:\WINDOWS\servicing\TrustedInstaller.exe", "0x80020003")], new PcStop(at, StopKind.Updates, Program: "TrustedInstaller.exe"));
        Is("updates, by the update service", [Request(at, @"C:\WINDOWS\uus\packages\preview\AMD64\MoUsoCoreWorker.exe", "0x80020010")], new PcStop(at, StopKind.Updates, Program: "MoUsoCoreWorker.exe"));
        Is("updates, by a shared service: the reason tells", [Request(at, @"C:\Windows\system32\svchost.exe", "0x80020002")], new PcStop(at, StopKind.Updates, Program: "svchost.exe"));
        Is("a shared service for another reason isn't updates", [Request(at, @"C:\Windows\system32\svchost.exe", "0x80040001")], new PcStop(at, StopKind.Program, Program: "svchost.exe"));
        Is("the Start menu", [Request(at, @"C:\Windows\System32\RuntimeBroker.exe", kind: "изключване")], new PcStop(at, StopKind.Person, Program: "RuntimeBroker.exe"));
        Is("the sign-in screen or power button", [Request(at, @"C:\Windows\system32\winlogon.exe", "0x500ff", "power off")], new PcStop(at, StopKind.Person, Program: "winlogon.exe"));
        Is("a command", [Request(at, @"C:\WINDOWS\system32\shutdown.exe", "0x800000ff")], new PcStop(at, StopKind.Command, Program: "shutdown.exe"));
        Is("an installer in a folder with brackets", [Request(at, @"C:\Program Files (x86)\Foo\setup.exe", "0x80040002")], new PcStop(at, StopKind.Program, Program: "setup.exe"));
        Is("\"Update and restart\" is the updates, once", [Request(at, @"C:\Windows\System32\RuntimeBroker.exe"), Request(at.AddMinutes(4), @"C:\WINDOWS\servicing\TrustedInstaller.exe", "0x80020003")],
            new PcStop(at.AddMinutes(4), StopKind.Updates, Program: "TrustedInstaller.exe"));
        Is("newest first in, oldest first out", [Dirty(at), Request(at.AddDays(-2), @"C:\Windows\explorer.exe")], new PcStop(at.AddDays(-2), StopKind.Person, Program: "explorer.exe"), new PcStop(at, StopKind.Sudden));
        Is("other programs' entries with the same numbers don't count", [new LogEvent(at, "Foo", 41, ["1"]), new LogEvent(at, "Foo", 1001, ["0x1"]), new LogEvent(at, "Foo", 1074, ["x"])]);
        Is("entries without values don't break it", [new LogEvent(at, "Microsoft-Windows-Kernel-Power", 41, []), new LogEvent(at.AddDays(-1), "User32", 1074, [])],
            new PcStop(at.AddDays(-1), StopKind.Program), new PcStop(at, StopKind.Sudden));
    }

    static void RestartReplyChecks(CheckFn check)
    {
        CrashedApp word = new("Word", "WINWORD.EXE", 2, 0, Now.AddHours(-3), false);
        static ActionReply Say(bool bg, params LogEvent[] events) => CrashReport.Restarts(events, [], Now, bg);
        static bool Has<T>(ActionReply reply) => reply.Options.Any(option => option.Intent is T);
        LogEvent menu = Request(Now.AddHours(-10), @"C:\Windows\System32\RuntimeBroker.exe"), updates = Request(Now.AddDays(-1), @"C:\WINDOWS\servicing\TrustedInstaller.exe", "0x80020003");

        ActionReply normal = Say(false, menu);
        check("restart reply: a normal one, and no crash", normal.Text.Contains("today at 8:00") && normal.Text.Contains("shows no crash") && normal.Options.Count == 0, Shown(normal));
        ActionReply before = Say(false, menu, Dirty(Now.AddDays(-4)));
        check("restart reply: the last one was normal, but the crash before it is told too",
            before.Text.IndexOf("normal one", StringComparison.Ordinal) is var first and >= 0 && before.Text.IndexOf("stopped suddenly on Friday at 18:00", StringComparison.Ordinal) > first, Shown(before));
        check("restart reply: updates offer the active hours", Say(false, updates).Options.Any(option => option.Intent is OpenSettings { Link: "ms-settings:windowsupdate-activehours" }));
        ActionReply sudden = Say(false, Dirty(Now.AddDays(-1)));
        check("restart reply: a sudden stop names both causes and claims neither", sudden.Text.Contains("yesterday at 18:00") && sudden.Text.Contains("either the power went or the PC froze"), Shown(sudden));
        check("restart reply: one stop isn't a series", !sudden.Text.Contains("in the last two weeks") && !Has<BackupNow>(sudden));

        ActionReply blue = Say(false, Dirty(Now.AddDays(-10), 159));
        check("restart reply: the code as Windows shows it, and the date", blue.Text.Contains("0x0000009F") && blue.Text.Contains("on 12 December at 18:00"), Shown(blue));
        check("restart reply: an unknown code isn't explained", Say(false, Dirty(Now, 0xDEADBEEF)).Text.Contains("I don't know this code") && Say(true, Dirty(Now, 0xDEADBEEF)).Text.Contains("няма да гадая"));

        ActionReply twice = Say(false, Dirty(Now.AddDays(-3)), Dirty(Now.AddDays(-1), 159));
        check("restart reply: twice is said, without the long list", twice.Text.Contains("twice in the last two weeks") && !twice.Text.Contains("1. "), Shown(twice));
        ActionReply often = Say(false, Dirty(Now.AddDays(-5), 26), Dirty(Now.AddDays(-3), 159), Dirty(Now.AddDays(-1), 159));
        check("restart reply: three times: files first, then heat, memory and what's new, with every code once",
            often.Text.Contains("three times") && often.Text.Contains("1. Back up") && often.Text.Contains("Windows Memory Diagnostic") && often.Text.Contains("codes: 0x0000001A, 0x0000009F.") && Has<BackupNow>(often), Shown(often));
        ActionReply hot = Say(false, TooHot(Now.AddDays(-5)), TooHot(Now.AddDays(-3)), TooHot(Now.AddDays(-1)));
        check("restart reply: when it overheats, heat comes before what's new", hot.Text.Contains("2. Check that it isn't overheating"), Shown(hot));
        ActionReply battery = Say(false, BatterySleep(Now.AddDays(-5)), BatterySleep(Now.AddDays(-3)), BatterySleep(Now.AddDays(-1)), Dirty(Now.AddDays(-2)));
        check("restart reply: empty batteries aren't counted as crashes", battery.Text.Contains("battery has run out three times") && !Has<BackupNow>(battery), Shown(battery));

        ActionReply apps = CrashReport.Restarts([menu], [word], Now, false);
        check("restart reply: crashed apps are mentioned with their own button", apps.Text.Contains("Word (twice)") && apps.Options.Any(option => Equals(option.Intent, new CrashHistoryCheck())));
        ActionReply unread = CrashReport.Restarts(null, [word], Now, false);
        check("restart reply: an unread log isn't \"no crash\"", unread.Text.Contains("can't tell") && !unread.Text.Contains("no crash") && unread.Text.Contains("Word (twice)"), Shown(unread));
        check("restart reply: an empty log says what it is", Say(false).Text.Contains("shows no crash or restart"));

        InLanguage(check, "restart, normal", bg => Say(bg, menu));
        InLanguage(check, "restart, nothing", bg => Say(bg));
        InLanguage(check, "restart, unread", bg => CrashReport.Restarts(null, null, Now, bg));
        InLanguage(check, "restart, updates after a crash", bg => CrashReport.Restarts([updates, Dirty(Now.AddDays(-5), 0xDEADBEEF), Dirty(Now.AddDays(-4)), Dirty(Now.AddDays(-3))], [word], Now, bg));
        foreach (string asker in new[] { "shutdown.exe", "setup.exe" })
            InLanguage(check, $"restart, {asker}", bg => Say(bg, Request(Now, asker)));
        InLanguage(check, "restart, hot", bg => Say(bg, TooHot(Now)));
        InLanguage(check, "restart, battery", bg => Say(bg, BatterySleep(Now), BatterySleep(Now.AddDays(-1))));
        InLanguage(check, "restart, button held", bg => Say(bg, Dirty(Now, powerButton: 1)));
        InLanguage(check, "restart, hardware", bg => Say(bg, Dirty(Now), new LogEvent(Now, "Microsoft-Windows-WHEA-Logger", 18, [])));
        check("restart reply: Bulgarian days", Say(true, Dirty(Now.AddDays(-2))).Text.Contains("в неделя в 18:00") && Say(true, Dirty(Now.AddDays(-14))).Text.Contains("на 8 декември в 18:00"));
    }

    // ---- App crashes --------------------------------------------------------------------------------------------

    static LogEvent Crash(DateTime time, string exe, string path) =>
        new(time, "Application Error", 1000, [exe, "10.0.22621.1105", "83d8a194", "ntdll.dll", "10.0.22621.963", "89a1dc34", "3221225477", "2046210", "28668", "133198", path, @"C:\Windows\System32\ntdll.dll", "45438ba9-b06d-485e-9b19-0722c31fb7c8", "", ""]);

    static LogEvent HangEntry(DateTime time, string exe, string path) =>
        new(time, "Application Hang", 1002, [exe, "16.0.1.2", "5b2c", "01db7f3e8c2f", "4294967295", path, "cab26e78-6acd-42ad-b0fd-1cbe93bbf96b", "", "", "Unknown"]);

    static LogEvent DotNetCrash(DateTime time, string exe) =>
        new(time, ".NET Runtime", 1026, [$"Application: {exe}\nCoreCLR Version: 8.0.324.11423\n.NET Version: 8.0.3\nDescription: The process was terminated due to an unhandled exception.\nException Info: System.IO.FileNotFoundException: C:\\Tools\\helper.exe"]);

    static void AppCrashChecks(CheckFn check)
    {
        const string wordPath = @"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE";
        DateTime at = Now.AddHours(-3);
        static string? Describe(string path) => path.EndsWith("photoeditor.exe", StringComparison.Ordinal) ? "Photo Editor" : null;
        void Is(string name, IEnumerable<LogEvent> events, params CrashedApp[] want)
        {
            List<CrashedApp> got = CrashReport.Crashed(events, Describe);
            check($"app crashes: {name}", got.SequenceEqual(want), string.Join(" | ", got));
        }

        Is("grouped, counted apart from hangs, with the last time, whatever the case of the name",
            [Crash(at, "WINWORD.EXE", wordPath), HangEntry(at.AddDays(-1), "winword.exe", wordPath), Crash(at.AddDays(-2), "WINWORD.EXE", wordPath)], new CrashedApp("Word", "WINWORD.EXE", 2, 1, at, false));
        Is("the name from the file, or else the program's own",
            [Crash(at, "photoeditor.exe", @"D:\Apps\photoeditor.exe"), Crash(at.AddHours(-1), "gone.exe", @"D:\Apps\gone.exe")],
            new CrashedApp("Photo Editor", "photoeditor.exe", 1, 0, at, false), new CrashedApp("gone", "gone.exe", 1, 0, at.AddHours(-1), false));
        Is("a .NET program's crash, logged twice, is one", [DotNetCrash(at, "My Tool.exe"), Crash(at.AddSeconds(2), "My Tool.exe", @"C:\Tools\My Tool.exe")], new CrashedApp("My Tool", "My Tool.exe", 1, 0, at.AddSeconds(2), false));
        Is(".NET's entry alone counts, for its program and not the one in its message", [DotNetCrash(at, "My Tool.exe")], new CrashedApp("My Tool", "My Tool.exe", 1, 0, at, false));
        Is("a part of Windows", [Crash(at, "SearchHost.exe", @"C:\Windows\SystemApps\Search\SearchHost.exe")], new CrashedApp("SearchHost", "SearchHost.exe", 1, 0, at, true));
        Is("an entry that names no program is left out", [Crash(at, "bad_module_info", ""), new LogEvent(at, "Application Error", 1000, []), new LogEvent(at, "Other", 1000, ["a.exe"])]);

        CrashedApp App(string name, int crashes = 1, bool windows = false) => new(name, name + ".exe", crashes, 0, at, windows);
        CrashedApp[] some = [App("Word", 3), App("Discord")];
        ActionReply? Say(CrashedApp[]? crashed, string name, bool isApp = false, bool bg = false) => CrashReport.Apps(crashed, name, () => isApp, Now, bg);
        check("app crashes: not an app and no crash goes back to the chat", Say(some, "stock market") is null && Say(null, "stock market") is null && Say([], "stock market") is null);
        check("app crashes: an app without a crash gets an honest answer", Say(some, "Spotify", isApp: true)!.Text.Contains("I don't see a crash of Spotify"));
        check("app crashes: only the one asked about", Say(some, "word") is { } one && one.Text.Contains("Word: crashed three times, last today at 15:00.") && !one.Text.Contains("Discord"), Say(some, "word")?.Text ?? "");
        check("app crashes: without a name, all of them", Say(some, "")!.Text.Contains("Discord: crashed once"));
        check("app crashes: an unread log isn't \"no crash\"", Say(null, "")!.Text.Contains("can't see") && Say(null, "Word", isApp: true)!.Text.Contains("can't see"));
        check("app crashes: reinstalling is offered for a program", Say(some, "word")!.Options.Any(option => option.Intent is OpenSettings { Link: "ms-settings:appsfeatures" }));
        check("app crashes: but not for a part of Windows", Say([App("Explorer", windows: true)], "") is { } part && !part.Text.Contains("uninstall") && !part.Options.Any(option => option.Intent is OpenSettings { Link: "ms-settings:appsfeatures" }));
        CrashedApp[] many = [App("A1"), App("B2"), App("C3"), App("D4"), App("E5"), App("F6"), App("G7")];
        check("app crashes: many different programs point to the PC", Say(many, "")!.Text.Contains("Windows Memory Diagnostic") && Say(many, "")!.Text.Contains("and 2 more") && !Say(some, "")!.Text.Contains("Memory"));
        check("app crashes: asked about one of many, the advice is about that one", !Say(many, "A1")!.Text.Contains("Memory"));

        InLanguage(check, "app crashes, some", bg => Say(some, "", bg: bg));
        InLanguage(check, "app crashes, one", bg => CrashReport.Apps([new("Word", "WINWORD.EXE", 2, 5, at, false)], "word", () => true, Now, bg));
        InLanguage(check, "app crashes, many", bg => Say(many, "", bg: bg));
        InLanguage(check, "app crashes, Windows", bg => Say([App("Explorer", windows: true)], "", bg: bg));
        InLanguage(check, "app crashes, none", bg => Say([], "", bg: bg));
        InLanguage(check, "app crashes, none of it", bg => Say([], "Spotify", true, bg));
        InLanguage(check, "app crashes, unread", bg => Say(null, "", bg: bg));

        // A stuck part of Windows is said, never denied and never offered to end.
        OpenApp explorer = new(StuckReport.WindowsPart("explorer"), "explorer", 4, 0, true, []) { OfWindows = true };
        foreach (string name in new[] { "", "File Explorer" })
        {
            ActionReply? ofWindows = StuckReport.Check([explorer], name, gameMode: false, bg: false);
            check($"a stuck File Explorer is told (\"{name}\")", ofWindows?.Text.Contains("File Explorer isn't responding") == true && !ofWindows.Options.Any(option => option.Intent is EndStuckApp), ofWindows?.Text ?? "nothing");
        }
    }
}
