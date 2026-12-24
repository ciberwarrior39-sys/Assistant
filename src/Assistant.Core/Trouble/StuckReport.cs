using Assistant.Core.Actions;
using Assistant.Core.Activity;

namespace Assistant.Core.Trouble;

/// <summary>
/// An open program with a window. StartedTicks: when its process started (UTC), or 0 when that couldn't be read, or wasn't
/// because a game is running; then it's never offered to end. Titles are only for finding it by name.
/// </summary>
public sealed record OpenApp(string Name, string Program, int ProcessId, long StartedTicks, bool Hung, IReadOnlyList<string> Titles)
{
    /// <summary>A part of Windows (File Explorer, Settings): it can be told about, never ended.</summary>
    public bool OfWindows { get; init; }
}

/// <summary>How ending a stuck app went.</summary>
public enum EndResult { Ended, AlreadyGone, StillThere, NotAllowed, HandsOff, GameRunning }

/// <summary>Something to tell without being asked: the short note on the character, and the reply with its buttons in the chat.</summary>
public sealed record StuckNotice(string App, int ProcessId, long StartedTicks, string Note, ActionReply Reply);

/// <summary>
/// "An app is stuck": what is said about programs that stopped answering, and what is offered. Waiting comes first (it may
/// only be busy), then the polite close, and ending it by force last, as that loses what wasn't saved.
/// </summary>
public static class StuckReport
{
    const int Shown = 4; // buttons when several fit

    static readonly string[] Riot = ["Riot", "League", "VALORANT", "vgc", "vgtray"];

    /// <summary>Riot's games, launcher and anti-cheat: never opened, read or ended.</summary>
    public static bool IsRiot(string program) => Riot.Any(start => program.StartsWith(start, StringComparison.OrdinalIgnoreCase));

    // ---- Finding it by name -------------------------------------------------------------------------------------

    /// <summary>
    /// The name as whole words in the text ("word" in "Microsoft Word", not in "password"), the two the same without spaces,
    /// or a one-word program name that contains it ("edge" in "msedge"). The same rules as closing an app by name.
    /// </summary>
    public static bool Means(string wanted, string text)
    {
        if (text.Length == 0 || wanted.Length < 2) return false;
        if (Same(wanted, text)) return true;
        for (int at = text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(wanted, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            int end = at + wanted.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]))) return true;
        }
        return !text.Contains(' ') && wanted.Length >= 4 && text.Contains(wanted.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
    }

    static bool Same(string a, string b) => string.Equals(a.Replace(" ", ""), b.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

    // The best kind of match only: "word" is Word, not also the browser with "word" in its tab.
    static List<OpenApp> Find(IReadOnlyList<OpenApp> apps, string name)
    {
        string wanted = name.Trim();
        Func<OpenApp, bool>[] ways =
        [
            app => Same(wanted, app.Program) || Same(wanted, app.Name),
            app => Means(wanted, app.Program) || Means(wanted, app.Name),
            app => app.Titles.Any(title => Means(wanted, title)),
        ];
        return ways.Select(way => apps.Where(way).ToList()).FirstOrDefault(found => found.Count > 0) ?? [];
    }

    // ---- Checking -----------------------------------------------------------------------------------------------

    /// <summary>Null when a name was given and no such app is open: then it wasn't about this PC.</summary>
    public static ActionReply? Check(IReadOnlyList<OpenApp> open, string name, bool gameMode, bool bg)
    {
        List<OpenApp> found = name.Length == 0 ? [.. open] : Find(open, name);
        if (name.Length > 0 && found.Count == 0) return null;
        List<OpenApp> hung = found.Where(app => app.Hung && !app.OfWindows).ToList();
        if (hung.Count > 0) return Hung(hung, gameMode, bg);
        if (found.Find(app => app.OfWindows) is { } part) return PartOfWindows(part, bg);
        return name.Length == 0 ? NothingStuck(bg) : NotStuck(found.DistinctBy(app => app.Program, StringComparer.OrdinalIgnoreCase).ToList(), gameMode, bg);
    }

    /// <summary>What people call a part of Windows.</summary>
    public static string WindowsPart(string program) => program.ToLowerInvariant() switch
    {
        "explorer" => "File Explorer",
        "systemsettings" => "Settings",
        "taskmgr" => "Task Manager",
        _ => program,
    };

    static ActionReply PartOfWindows(OpenApp part, bool bg) => new(bg
        ? $"{part.Name} не реагира. Това е част от самия Windows, затова не го спирам. Изчакай минута-две. Ако не се оправи, запази работата си в другите програми и рестартирай компютъра."
        : $"{part.Name} isn't responding. It's a part of Windows itself, so I won't end it. Give it a minute or two. If it doesn't recover, save your work in the other programs and restart the PC.")
    {
        Options = [new(bg ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bg))],
    };

    static ActionReply NothingStuck(bool bg) => bg
        ? new ActionReply("В момента няма забила програма. Ако някоя пак спре да реагира, питай ме, докато се случва.\n\nАко всичко върви бавно, мога да видя какво натоварва компютъра.")
        {
            Options = [new("Защо е бавен?", new PcCheckUp(CheckUpKind.Speed, bg)), new("Програма се затвори сама", new CrashHistoryCheck("", true))],
        }
        : new ActionReply("No program is stuck right now. If one stops responding again, ask me while it's happening.\n\nIf everything feels slow, I can look at what's keeping the PC busy.")
        {
            Options = [new("Why is it slow?", new PcCheckUp(CheckUpKind.Speed, bg)), new("A program closed by itself", new CrashHistoryCheck())],
        };

    static ActionReply NotStuck(List<OpenApp> apps, bool gameMode, bool bg)
    {
        string names = Names(apps, bg);
        bool one = apps.Count == 1;
        string text = (bg, one) switch
        {
            (true, true) => $"В момента {names} реагира нормално. Програмата не е забила.",
            (true, false) => $"В момента {names} реагират нормално. Никоя от тези програми не е забила.",
            (false, true) => $"{names} is responding right now, so it isn't stuck.",
            (false, false) => $"{names} are responding right now, so none of them is stuck.",
        };
        if (gameMode) return new ActionReply(text + "\n\n" + LeavingAlone(bg));

        text += bg
            ? "\n\nАко нещо в програмата не работи, първо я затвори по обикновения начин: така тя може да те попита дали да запази."
            : "\n\nIf something in it doesn't work, close it the normal way first: it can still ask you to save.";
        var options = apps.Take(Shown).Select(app => new ActionOption(bg ? $"Затвори {app.Name}" : $"Close {app.Name}", new CloseApp(app.Name, app.Program, bg))).ToList();
        if (one && apps[0].StartedTicks != 0)
        {
            text += bg ? " Ако не се затвори, мога да я спра насила, но незапазеното в нея се губи." : " If it won't close, I can force it to, but anything unsaved in it is lost.";
            options.Add(End(apps[0], bg ? "Спри я насила…" : "Force it to close…", bg));
        }
        return new ActionReply(text) { Options = options };
    }

    static ActionReply Hung(List<OpenApp> apps, bool gameMode, bool bg)
    {
        string names = Names(apps, bg);
        bool one = apps.Count == 1;
        string text = (bg, one) switch
        {
            (true, true) => $"{names} не реагира. Програмата може просто да е заета, например да отваря или запазва нещо голямо. Затова първо изчакай минута-две.",
            (true, false) => $"Тези програми не реагират: {names}. Може просто да са заети, затова първо изчакай минута-две.",
            (false, true) => $"{names} isn't responding. It may only be busy, for example opening or saving something big, so give it a minute or two first.",
            (false, false) => $"These programs aren't responding: {names}. They may only be busy, so give them a minute or two first.",
        };
        if (gameMode) return new ActionReply(text + "\n\n" + LeavingAlone(bg));

        List<OpenApp> closable = apps.Where(app => app.StartedTicks != 0).ToList();
        var options = new List<ActionOption>();
        if (one) options.Add(new(bg ? "Ще изчакам" : "I'll wait", new WaitForStuckApp(apps[0].Name, apps[0].ProcessId, bg)));
        options.AddRange(closable.Take(Shown).Select(app => End(app, (bg, one) switch
        {
            (true, true) => "Затвори я сега…",
            (true, false) => $"Затвори {app.Name}…",
            (false, true) => "Close it now…",
            (false, false) => $"Close {app.Name}…",
        }, bg)));
        text += "\n\n" + (closable.Count, bg, one) switch
        {
            (0, _, _) => ByHand(bg),
            (_, true, true) => "Ако нищо не се промени, мога да я затворя, но незапазеното в нея се губи.",
            (_, true, false) => "Ако нищо не се промени, мога да ги затворя, но незапазеното в тях се губи.",
            (_, false, true) => "If nothing changes, I can close it, but anything unsaved in it is lost.",
            (_, false, false) => "If nothing changes, I can close them, but anything unsaved in them is lost.",
        };
        return new ActionReply(text) { Options = options };
    }

    static ActionOption End(OpenApp app, string label, bool bg) =>
        new(label, new EndStuckApp(app.Name, app.ProcessId, app.StartedTicks, Bulgarian: bg));

    static string Names(IEnumerable<OpenApp> apps, bool bg)
    {
        List<string> names = apps.Select(app => app.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + (bg ? " и " : " and ") + names[^1];
    }

    static string LeavingAlone(bool bg) => bg
        ? "Сега върви игра, затова не пипам други програми. Питай ме пак, като я затвориш."
        : "A game is running, so I'm leaving other programs alone. Ask me again once you've closed it.";

    static string ByHand(bool bg) => bg
        ? "Windows не ми дава да я затворя. Ти можеш: натисни Ctrl+Shift+Esc, избери програмата и натисни „Край на задачата“. Незапазеното в нея се губи."
        : "Windows doesn't let me close it. You can: press Ctrl+Shift+Esc, pick the program and choose \"End task\". Anything unsaved in it is lost.";

    // ---- Ending and waiting ------------------------------------------------------------------------------------

    /// <param name="browser">Browsers bring the tabs back, but not what was being typed in them.</param>
    public static ActionReply Ask(EndStuckApp end, bool browser)
    {
        bool bg = end.Bulgarian;
        string text = bg
            ? $"Да спра ли {end.Name} насила? Всичко незапазено в програмата се губи и не може да се върне."
            : $"Force {end.Name} to close? Anything you haven't saved in it is lost and can't be brought back.";
        if (browser)
            text += bg ? " Браузърът обикновено предлага да отвори пак разделите ти, но не и недовършеното в тях." : " Browsers usually offer to reopen your tabs, but not what you were in the middle of typing.";
        return new ActionReply(text)
        {
            Options = [new(bg ? "Да, затвори я" : "Yes, close it", end with { Confirmed = true }), new(bg ? "Не, ще изчакам" : "No, I'll wait", new WaitForStuckApp(end.Name, end.ProcessId, bg))],
        };
    }

    public static ActionReply Ended(EndStuckApp end, EndResult result)
    {
        bool bg = end.Bulgarian;
        return result switch
        {
            EndResult.Ended => new ActionReply(bg
                ? $"Затворих {end.Name}. Можеш да отвориш програмата отново. Някои програми сами предлагат да върнат незапазеното."
                : $"Closed {end.Name}. You can open it again now. Some programs offer to bring back unsaved work when they start."),
            EndResult.AlreadyGone => new ActionReply(bg ? $"{end.Name} вече е затворен, така че няма какво да правя." : $"{end.Name} isn't running anymore, so there's nothing to close."),
            EndResult.StillThere => new ActionReply(bg
                ? $"Казах на Windows да спре {end.Name}, но програмата още е там. Обикновено помага рестарт на компютъра. Първо запази отвореното в другите програми."
                : $"I told Windows to end {end.Name}, but it's still there. Restarting the PC usually clears that. Save what's open in your other programs first.")
            {
                Options = [new(bg ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bg))],
            },
            EndResult.NotAllowed => new ActionReply(ByHand(bg)),
            EndResult.HandsOff => new ActionReply(bg ? $"По-добре да не спирам {end.Name}. Това не е програма, която е безопасно да затварям." : $"I'd rather not end {end.Name}. It isn't a program I can safely close."),
            _ => new ActionReply(LeavingAlone(bg)),
        };
    }

    public static ActionReply Waiting(WaitForStuckApp wait) => new(wait.Bulgarian
        ? $"Добре, оставям {wait.Name} на мира. Ако и след няколко минути не реагира, питай ме пак."
        : $"OK, I'll leave {wait.Name} alone. If it still isn't responding in a few minutes, ask me again.");

    /// <summary>For the watcher: told once, without being asked.</summary>
    public static StuckNotice Notice(OpenApp app, bool bg) =>
        new(app.Name, app.ProcessId, app.StartedTicks, bg ? $"{app.Name} не реагира" : $"{app.Name} isn't responding", Hung([app], false, bg));
}

/// <summary>
/// Decides when a stuck app is worth telling about: once it has been stuck for 20 seconds without a break, once per
/// process, and not the same program again within an hour. Works with process numbers alone, so that a program is only
/// looked at more closely when there may be something to say.
/// </summary>
public sealed class StuckWatch
{
    static readonly TimeSpan LongEnough = TimeSpan.FromSeconds(20);
    static readonly TimeSpan SameProgram = TimeSpan.FromHours(1);
    static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(30); // the PC slept or a game ran: what was stuck before doesn't count

    readonly Dictionary<int, DateTime> since = [];
    readonly HashSet<int> decided = []; // for as long as they stay stuck
    readonly HashSet<(int Id, long Started)> told = [];
    readonly Dictionary<string, DateTime> toldProgram = new(StringComparer.OrdinalIgnoreCase);
    DateTime lastLook;

    /// <summary>Of the processes stuck right now, the ones stuck long enough and not decided on yet.</summary>
    public List<int> Due(IReadOnlySet<int> hung, DateTime now)
    {
        if (now - lastLook > LongestGap || now < lastLook) since.Clear();
        lastLook = now;
        foreach (int id in since.Keys.Where(id => !hung.Contains(id)).ToList()) since.Remove(id);
        decided.IntersectWith(hung);
        foreach (int id in hung) since.TryAdd(id, now);
        return hung.Where(id => !decided.Contains(id) && now - since[id] >= LongEnough).ToList();
    }

    /// <summary>True when it should be told now. App null: nothing to tell about this one (Windows' own, or gone already).</summary>
    public bool Tell(int processId, OpenApp? app, bool waiting, DateTime now)
    {
        decided.Add(processId);
        if (app is null || waiting || told.Contains((app.ProcessId, app.StartedTicks))) return false;
        if (toldProgram.TryGetValue(app.Program, out DateTime last) && now - last < SameProgram) return false;
        told.Add((app.ProcessId, app.StartedTicks));
        toldProgram[app.Program] = now;
        return true;
    }
}
