using System.Globalization;
using System.Text.RegularExpressions;
using Assistant.Core.Actions;
using Assistant.Core.Activity;
using Assistant.Core.Trouble;

namespace Assistant.Core.Health;

/// <summary>A program running now, all its processes together. OfWindows: Windows needs it. HasWindow: it can be closed the polite way.</summary>
public sealed record RunningApp(string Program, long Bytes, bool HasWindow, bool OfWindows);

/// <summary>How a winget run ended. ExitCode null: it couldn't be started (Missing) or ran out of time.</summary>
public sealed record WingetRun(int? ExitCode, string Output, bool Missing = false);

public static partial class SoftwareRules
{
    // ---- Outdated apps ------------------------------------------------------------------------------------------

    const int MaxNotable = 5; // the rest are in the summary

    const string RuntimeWhy = "Other apps run on it, so its holes are theirs too.";

    // winget ids of what reads files and pages from strangers, or lets others in: there an old version is a way in.
    // Listed by what matters most: the order picks which get their own finding.
    static readonly (string Id, string Why, string WhyBg)[] Notable =
    [
        .. Because("It opens websites, and old browsers are the first thing attackers try.", "Отваря сайтове, а старите браузъри са първото, което нападателите пробват.",
            "Google.Chrome", "Mozilla.Firefox", "Microsoft.Edge", "Brave.Brave", "Opera.Opera", "Vivaldi.Vivaldi", "LibreWolf.LibreWolf"),
        .. Because("It lets others control this PC.", "Чрез него други могат да управляват този компютър.",
            "TeamViewer.", "AnyDesk", "RustDesk.", "RealVNC.", "TightVNC.", "uvncbvba."),
        .. Because("Your internet traffic goes through it.", "През него минава интернет връзката ти.",
            "OpenVPNTechnologies.", "WireGuard.WireGuard", "NordSecurity.NordVPN", "Proton.ProtonVPN", "ProtonTechnologies.ProtonVPN", "Surfshark.", "ExpressVPN.", "Cloudflare.Warp",
            "MullvadVPN.", "Fortinet.FortiClient", "Tailscale.", "ZeroTier."),
        .. Because("It opens files that others send you.", "Отваря файлове, които други ти пращат.",
            "7zip.7zip", "RARLab.WinRAR", "Giorgiotani.Peazip", "Bandisoft.Bandizip", "Adobe.Acrobat", "Foxit.", "SumatraPDF.", "TrackerSoftware.", "PDFsam.",
            "VideoLAN.VLC", "Mozilla.Thunderbird", "TheDocumentFoundation.LibreOffice", "Apache.OpenOffice", "Notepad++."),
        .. Because(RuntimeWhy, "Други приложения работят върху него, затова неговите пробойни са и техни.",
            "Oracle.Java", "EclipseAdoptium.", "Microsoft.OpenJDK", "Azul.Zulu", "Amazon.Corretto", "Microsoft.DotNet.", "Microsoft.VCRedist", "Python.Python", "OpenJS.NodeJS"),
    ];

    static IEnumerable<(string, string, string)> Because(string why, string whyBg, params string[] ids) => ids.Select(id => (id, why, whyBg));

    // winget's own codes: github.com/microsoft/winget-cli, doc/windows/package-manager/winget/returnCodes.md
    const uint NothingFound = 0x8A150014, NotApplicable = 0x8A15002B;

    public static IReadOnlyList<HealthFinding> AppUpdates(WingetRun run, bool bg)
    {
        const string id = "app-updates";
        string title = T(bg, "App updates", "Нови версии на приложенията");
        if (run.ExitCode is not { } code)
            return [Finding(id, HealthArea.Apps, HealthLevel.Unknown, title, run.Missing
                    ? T(bg, "I couldn't check for newer versions, because winget, Windows' own app updater, isn't on this PC. It comes with \"App Installer\" from the Microsoft Store.",
                        "Не успях да проверя за нови версии, защото на този компютър няма winget, програмата на Windows за обновяване на приложения. Идва с „App Installer“ от Microsoft Store.")
                    : T(bg, "Microsoft's list of app versions took too long to answer. Try again later.", "Списъкът на Microsoft с версиите на приложенията не отговори навреме. Опитай пак по-късно."),
                run.Missing ? "winget missing: app versions not checked." : "winget timed out: app versions not checked.")];

        List<AppUpdate> updates = WingetTable.Parse(run.Output)
            // "< 4.0" with 4.0 available: winget doesn't know what's there. Unity Editors live side by side, each tied to its projects.
            .Where(update => !(update.Installed.StartsWith('<') && update.Installed.TrimStart('<', ' ') == update.Available)
                && !update.Id.StartsWith("Unity.Unity.", StringComparison.OrdinalIgnoreCase))
            .Select(Readable).ToList();
        if (updates.Count == 0 && code != 0 && (uint)code is not (NothingFound or NotApplicable))
            return [Finding(id, HealthArea.Apps, HealthLevel.Unknown, title,
                T(bg, $"I couldn't check for newer versions: winget answered with an error (0x{code:X8}). Check the internet connection and try again later.", $"Не успях да проверя за нови версии: winget отговори с грешка (0x{code:X8}). Провери интернета и опитай пак по-късно."), $"winget failed with 0x{code:X8}: app versions not checked.")];
        if (updates.Count == 0)
            return [Finding(id, HealthArea.Apps, HealthLevel.Good, title,
                T(bg, "No newer versions of the apps that Microsoft's list knows.", "Няма по-нови версии на приложенията, които са в списъка на Microsoft."), "winget: 0 apps have newer versions.")];

        var findings = new List<HealthFinding>
        {
            Finding(id, HealthArea.Apps, HealthLevel.Note, T(bg, updates.Count == 1 ? "1 app has a newer version" : $"{updates.Count} apps have newer versions", updates.Count == 1 ? "1 приложение има по-нова версия" : $"{updates.Count} приложения имат по-нови версии"),
                T(bg, "Installed and newest:\n", "Инсталирана и най-нова:\n") + string.Join("\n", updates.Select(update => $"{update.Name}: {update.Installed} → {update.Available}"))
                + T(bg, "\nMost apps update from their own menu.", "\nПовечето приложения се обновяват от собственото си меню."),
                $"{updates.Count} outdated apps: {Short(string.Join(", ", updates.Take(8).Select(update => update.Name)), 160)}."),
        };
        var picked = updates.DistinctBy(update => update.Id)
            .Select(update => (update, rank: Array.FindIndex(Notable, item => update.Id.StartsWith(item.Id, StringComparison.OrdinalIgnoreCase))))
            .Where(item => item.rank >= 0)
            .OrderByDescending(item => Behind(item.update)).ThenBy(item => item.rank)
            .Take(MaxNotable);
        foreach ((AppUpdate update, int rank) in picked)
        {
            var notable = Notable[rank];
            bool runtime = notable.Why == RuntimeWhy;
            // A shortened id can't be handed to winget.
            ActionOption[] button = WingetTable.IsId(update.Id) ? [new(T(bg, $"Update {update.Name}", $"Обнови {update.Name}"), new UpdateApp(update.Name, update.Id, bg))] : [];
            findings.Add(Finding($"update-{Slug(update.Id)}", HealthArea.Apps, Behind(update) && !runtime ? HealthLevel.Warning : HealthLevel.Note,
                T(bg, $"{update.Name} is out of date", $"{update.Name} не е с последната версия"),
                T(bg, $"You have {update.Installed}; {update.Available} is out. {notable.Why} ", $"Имаш {update.Installed}, а вече има {update.Available}. {notable.WhyBg} ")
                + (button.Length > 0
                    ? runtime
                        ? T(bg, "Close the apps that use it before you update. Windows may ask for permission.", "Преди да обновиш, затвори приложенията, които го използват. Windows може да поиска разрешение.")
                        : T(bg, "Save your work in it and close it before you update. Windows may ask for permission.", "Преди да обновиш, запази работата си в него и го затвори. Windows може да поиска разрешение.")
                    : T(bg, "Update it from its own menu.", "Обнови го от собственото му меню.")),
                $"{update.Name} {update.Installed}, newest {update.Available}.", button));
        }
        return findings;
    }

    // The name without what the versions beside it already say, and the installed version without a word before it ("ad 9.0.17").
    static AppUpdate Readable(AppUpdate update)
    {
        string installed = Regex.Replace(update.Installed, @"^\p{L}+\s+(?=\d)", "");
        // Only the whole installed version goes: the 22, 2026 or 3.12 of a product's name stays. 32-bit stays too: it tells twins apart.
        string name = Regex.Replace(update.Name, @"(?:\s+-)?\s+v?(\d+(?:\.\d+)+[a-z0-9]*)(?![\w.])",
            match => Bare(match.Groups[1].Value) == Bare(installed) ? "" : match.Value);
        name = Regex.Replace(name, @"\s+(?:\((?:x64|64[- ]?(?:bit|бит)|git )[^)]*\)|x64\b)", "", RegexOptions.IgnoreCase).Trim();
        return update with { Name = name.Length > 0 ? name : update.Name, Installed = installed };

        static string Bare(string version)
        {
            while (version.EndsWith(".0")) version = version[..^2];
            return version;
        }
    }

    // A whole version behind, not a small fix: "120.0" and "143.0".
    static bool Behind(AppUpdate update) => Main(update.Installed) is { } have && Main(update.Available) is { } latest && have < latest;

    static int? Main(string version)
    {
        string digits = string.Concat(version.SkipWhile(c => !char.IsAsciiDigit(c)).TakeWhile(char.IsAsciiDigit));
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
    }

    static string Slug(string text) => string.Concat(text.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');

    // ---- "Update Firefox" ---------------------------------------------------------------------------------------

    /// <summary>What came of updating one app, from winget's exit code. Null run: the id wasn't one that may be used.</summary>
    public static ActionReply Updated(UpdateApp update, WingetRun? run)
    {
        bool bg = update.Bulgarian;
        string name = update.Name;
        if (run is null) return new(T(bg, $"I can't update {name} from here. Use its own menu.", $"Не мога да обновя {name} оттук. Направи го от собственото му меню."));
        if (run.ExitCode is not { } code)
            return new(run.Missing
                ? T(bg, "winget, Windows' own app updater, isn't on this PC. It comes with \"App Installer\" from the Microsoft Store.", "На този компютър няма winget, програмата на Windows за обновяване на приложения. Идва с „App Installer“ от Microsoft Store.")
                : T(bg, $"Updating {name} took over 15 minutes, so I stopped waiting. If its installer is still open, let it finish.", $"Обновяването на {name} продължи над 15 минути и спрях да чакам. Ако инсталаторът още е отворен, остави го да довърши."));
        var again = new ActionOption(T(bg, "Try again", "Опитай пак"), update);
        return (uint)code switch
        {
            0 => new(T(bg, $"{name} is updated.", $"{name} е с последната версия.")),
            NotApplicable or NothingFound or 0x8A15004F or 0x8A150061 or 0x8A15010D or 0x8A15010E =>
                new(T(bg, $"There's nothing newer that winget can install for {name}. It may have updated itself already.", $"Няма нищо по-ново, което winget да може да инсталира за {name}. Може вече да се е обновил сам.")),
            // 0x80073D02: a Store-style app is open.
            0x8A150101 or 0x8A150103 or 0x8A150111 or 0x80073D02 =>
                new(T(bg, $"{name} is open, so it can't be updated. Save your work, close it and try again.", $"{name} е отворен и не може да се обнови. Запази работата си, затвори го и опитай пак.")) { Options = [again] },
            // Restart needed to finish, needed first, or already on its way.
            0x8A150109 => new(T(bg, $"{name} is updated. Restart the PC to finish.", $"{name} е обновен. Рестартирай компютъра, за да завърши.")) { Options = [Restart(bg)] },
            0x8A15010A => new(T(bg, $"{name} can be updated only after a restart. Restart the PC and try again.", $"{name} може да се обнови чак след рестарт. Рестартирай компютъра и опитай пак.")) { Options = [Restart(bg)] },
            0x8A15010B => new(T(bg, $"{name}'s installer is restarting the PC to finish. Save your work now.", $"Инсталаторът на {name} рестартира компютъра, за да завърши. Запази работата си сега.")),
            // 0x800704C7: "No" to Windows' permission question.
            0x800704C7 or 0x8A15010C or 0x8A150005 => new(T(bg, $"Nothing was changed: updating {name} was cancelled, or it didn't get permission.", $"Нищо не е променено: обновяването на {name} беше отказано или не получи разрешение.")) { Options = [again] },
            0x8A150019 or 0x80070005 or 0x800702E4 => new(T(bg, $"{name} can only be updated by an administrator of this PC.", $"Само администратор на този компютър може да обнови {name}.")),
            0x8A150041 or 0x8A150042 or 0x8A150046 => new(T(bg, $"{name} wants you to accept its licence first, and I won't do that for you. Update it from its own menu or website.", $"{name} иска първо да приемеш лиценза му, а аз няма да го направя вместо теб. Обнови го от собственото му меню или от сайта му.")),
            0x8A150105 => new(T(bg, $"There isn't enough free space to update {name}.", $"Няма достатъчно свободно място, за да се обнови {name}.")) { Options = [new(T(bg, "Find what's taking space", "Виж какво заема място"), new PcCheckUp(CheckUpKind.Space, bg))] },
            0x8A150102 => new(T(bg, "Another installation is running. Wait for it to finish and try again.", "В момента върви друга инсталация. Изчакай я да свърши и опитай пак.")) { Options = [again] },
            0x8A150008 or 0x8A150107 or 0x8A15002E or 0x8A150045 or 0x8A150086 => new(T(bg, $"{name}'s new version couldn't be downloaded. Check the internet connection and try again.", $"Новата версия на {name} не можа да се изтегли. Провери интернета и опитай пак.")) { Options = [again] },
            0x8A150011 or 0x8A15002D or 0x8A150060 => new(T(bg, $"I didn't update {name}: the downloaded file isn't the one winget expects, so it was not installed. Try again in a day or two.", $"Не обнових {name}: изтегленият файл не е този, който winget очаква, затова не е инсталиран. Опитай пак след ден-два.")),
            0x8A15003A or 0x8A15010F => new(T(bg, "This PC's rules don't allow installing apps this way. Ask whoever manages it.", "Правилата на този компютър не позволяват така да се инсталират приложения. Питай този, който го управлява.")),
            0x8A15008E or 0x8A150114 => new(T(bg, $"The new version of {name} can't be installed over the old one. Get it from its own website.", $"Новата версия на {name} не може да се инсталира върху старата. Вземи я от сайта му.")),
            _ => new(T(bg, $"{name} wasn't updated: its installer reported a problem (code 0x{code:X8}). Close it and try again, or update it from its own menu.", $"{name} не се обнови: инсталаторът му съобщи за проблем (код 0x{code:X8}). Затвори го и опитай пак или го обнови от собственото му меню.")) { Options = [again] },
        };
    }

    // ---- Too heavy for this PC ----------------------------------------------------------------------------------

    const double HeavyShare = 0.40;  // two like it and nothing is left for Windows itself
    const double NoteShare = 0.25;   // a quarter of everything for one app
    const double PeakShare = 0.50;   // half at its busiest: the moment it feels slow
    const int MaxHeavy = 3;

    // shortcut: working sets count memory that an app's processes share once per process, so many-process apps look a little
    // heavier than they are; private memory would need a handle to each process.
    /// <param name="log">The last days' samples; with less than a day of them, what's running now is judged instead.</param>
    public static IReadOnlyList<HealthFinding> AppLoads(IReadOnlyList<RunningApp> running, AppLoadLog log, long totalBytes, DateTime now, bool bg)
    {
        const string id = "app-memory";
        string title = T(bg, "Heavy apps", "Тежки приложения");
        bool usual = log.Enough(now);
        IReadOnlyList<AppUse> apps = usual ? log.Usual() : running.Select(app => new AppUse(app.Program, app.Bytes, app.Bytes)).OrderByDescending(app => app.TypicalBytes).ToList();
        if (totalBytes <= 0 || apps.Count == 0)
            return [Finding(id, HealthArea.Apps, HealthLevel.Unknown, title, T(bg, "I couldn't read how much memory the apps take.", "Не успях да прочета колко памет заемат приложенията."), "App memory unreadable.")];

        string total = Gb(Math.Round(totalBytes / (double)(1L << 30)) * (1L << 30), bg);
        string soFar = usual ? "" : T(bg, " This is only how it looks right now; after a day of use I'll know what's usual.", " Това е само как е в момента; след ден ползване ще знам какво е обичайното.");
        var findings = new List<HealthFinding>();
        foreach (AppUse app in apps)
        {
            // Never more than there is: shared memory is counted more than once.
            double typical = Math.Min(app.TypicalBytes, totalBytes), peak = Math.Min(app.PeakBytes, totalBytes);
            if (findings.Count == MaxHeavy || typical < NoteShare * totalBytes && peak < PeakShare * totalBytes) continue;
            RunningApp? open = running.FirstOrDefault(item => item.Program.Equals(app.Program, StringComparison.OrdinalIgnoreCase));
            string name = ProgramName(app.Program, bg);
            string takes = usual
                ? T(bg, $"{name} usually takes {Gb(typical, bg)} of your {total}", $"{name} обикновено заема {Gb(typical, bg)} от твоите {total}") + (peak > typical * 1.2 ? T(bg, $", at times {Gb(peak, bg)}.", $", а понякога и {Gb(peak, bg)}.") : ".")
                : T(bg, $"{name} takes {Gb(typical, bg)} of your {total} right now.", $"{name} в момента заема {Gb(typical, bg)} от твоите {total}.");
            string fact = $"{ProgramName(app.Program, false)}: {(usual ? "usually" : "now")} {Gb(typical, false)}, peak {Gb(peak, false)}, of {Gb(totalBytes, false)} memory.";
            string findingId = $"heavy-{Slug(app.Program)}";

            if (IsModel(app.Program))
                findings.Add(Finding(findingId, HealthArea.Apps, HealthLevel.Note, T(bg, "My own local model takes a lot of memory", "Моят собствен локален модел заема много памет"),
                    takes + T(bg, " It's what I think with when I answer without the internet. If the PC feels slow, choose a smaller model in my settings.",
                        " С него мисля, когато отговарям без интернет. Ако компютърът ти се струва бавен, избери по-малък модел в моите настройки.") + soFar,
                    fact, Settings(T(bg, "My settings", "Моите настройки"), "Assistant", ActionParser.AssistantSettings, bg)));
            else if (IsThisApp(app.Program))
                findings.Add(Finding(findingId, HealthArea.Apps, HealthLevel.Note, T(bg, "I take a lot of memory myself", "Аз самият заемам много памет"),
                    takes + T(bg, " Restarting me usually frees it.", " Обикновено се освобождава, ако ме рестартираш.") + soFar, fact));
            else if (open?.OfWindows == true || WindowsParts.ContainsKey(app.Program))
                findings.Add(Finding(findingId, HealthArea.Apps, HealthLevel.Note, T(bg, "Windows itself takes a lot of memory", "Самият Windows заема много памет"),
                    takes + T(bg, " It's a part of Windows, so don't close it; a restart usually brings it down.", " Това е част от Windows, затова не го затваряй; обикновено намалява след рестарт.") + soFar, fact, Restart(bg)));
            else
                findings.Add(Finding(findingId, HealthArea.Apps, usual && typical >= HeavyShare * totalBytes ? HealthLevel.Warning : HealthLevel.Note,
                    T(bg, $"{name} is heavy for this PC", $"{name} е тежко приложение за този компютър"),
                    takes + (AppNames.IsBrowser(app.Program + ".exe")
                        ? T(bg, " Fewer open tabs and extensions help most.", " Най-много помага да държиш по-малко отворени раздели и добавки.")
                        : T(bg, " Close it when you don't need it, and don't run it next to other big apps.", " Затваряй го, когато не ти трябва, и не го ползвай заедно с други големи приложения.")) + soFar, fact,
                    open is { HasWindow: true, OfWindows: false } && !StuckReport.IsRiot(app.Program) ? [new ActionOption(T(bg, $"Close {name}", $"Затвори {name}"), new CloseApp(name, app.Program, bg))] : []));
        }
        if (findings.Count > 0) return findings;

        string top = string.Join(", ", apps.Take(3).Select(app => $"{ProgramName(app.Program, bg)} {Gb(app.TypicalBytes, bg)}"));
        return [Finding(id, HealthArea.Apps, HealthLevel.Good, title,
            T(bg, $"No app is too heavy for this PC. The biggest: {top}, of {total}.", $"Няма приложение, което да е твърде тежко за този компютър. Най-големите: {top}, от общо {total}.") + soFar,
            $"No heavy apps. Top {(usual ? "usually" : "now")}: {string.Join(", ", apps.Take(3).Select(app => $"{ProgramName(app.Program, false)} {Gb(app.TypicalBytes, false)}"))} of {Gb(totalBytes, false)}.")];
    }

    // Processes a person can't place by their name.
    static readonly Dictionary<string, (string English, string Bulgarian)> WindowsParts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dwm"] = ("Windows' desktop (dwm)", "Работният плот на Windows (dwm)"),
        ["explorer"] = ("File Explorer", "File Explorer"),
        ["svchost"] = ("Windows' services", "Услугите на Windows"),
        ["MsMpEng"] = ("Microsoft Defender", "Microsoft Defender"),
        ["Memory Compression"] = ("Windows' compressed memory", "Компресираната памет на Windows"),
        ["SearchIndexer"] = ("Windows search", "Търсенето на Windows"),
    };

    static bool IsModel(string program) => program.StartsWith("ollama", StringComparison.OrdinalIgnoreCase) || program.Equals("llama-server", StringComparison.OrdinalIgnoreCase);

    static bool IsThisApp(string program) => program.Equals("Assistant", StringComparison.OrdinalIgnoreCase);

    static string ProgramName(string program, bool bg) =>
        IsModel(program) ? T(bg, "My local model (Ollama)", "Моят локален модел (Ollama)")
        : IsThisApp(program) ? T(bg, "This assistant", "Този асистент")
        : WindowsParts.TryGetValue(program, out (string English, string Bulgarian) part) ? T(bg, part.English, part.Bulgarian)
        : program.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase) ? T(bg, "Virtual machine or Linux (vmmem)", "Виртуална машина или Linux (vmmem)")
        : program.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase) ? T(bg, "Web views inside other apps (WebView2)", "Уеб страници в други приложения (WebView2)")
        : AppNames.Name(program + ".exe");

    static string Gb(double bytes, bool bg)
    {
        double gb = bytes / (1L << 30);
        string text = gb.ToString(gb >= 10 || Math.Abs(gb - Math.Round(gb)) < 0.05 ? "0" : "0.0", CultureInfo.InvariantCulture);
        return (bg ? text.Replace('.', ',') : text) + " GB";
    }
}
