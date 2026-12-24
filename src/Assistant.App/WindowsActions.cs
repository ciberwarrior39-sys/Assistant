using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using Assistant.Core;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Search;
using Assistant.Core.Trouble;
using Assistant.Core.Understanding;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.App;

/// <summary>
/// Does what the user asked on the PC: opens apps, folders, websites and Settings pages, searches the web, changes the
/// volume, controls music and video, locks the PC, switches dark/light mode, takes screenshots and empties the Recycle
/// Bin (after asking), and runs the PC check-ups (CheckUp, InternetCheck). No key presses are simulated: volume goes through Windows' audio interface and media control
/// through a Windows command message, so nothing here looks like input automation to anti-cheat software.
/// </summary>
public sealed partial class WindowsActions(
    Func<string> searchEngine,
    Func<IEnumerable<string>> placeFacts,
    Func<bool> gameMode,
    Action openAssistantSettings,
    Action<bool> showAssistant,
    Func<IntPtr> ownWindow,
    Backups backups,
    Health.HealthCheck health,
    IFileSearch files,
    FileChangeLog changeLog,
    Func<bool> askBeforeFileChanges,
    string dataFolder) : IActionRunner
{
    const int VolumeStep = 10;

    readonly AppCatalog catalog = new();

    // Websites people open by name; anything that looks like an address works too ("github.com").
    static readonly Dictionary<string, string> Sites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "https://www.youtube.com", ["google"] = "https://www.google.com", ["gmail"] = "https://mail.google.com",
        ["google drive"] = "https://drive.google.com", ["drive"] = "https://drive.google.com", ["google maps"] = "https://maps.google.com",
        ["maps"] = "https://maps.google.com", ["google translate"] = "https://translate.google.com", ["translate"] = "https://translate.google.com",
        ["github"] = "https://github.com", ["chatgpt"] = "https://chatgpt.com", ["claude"] = "https://claude.ai",
        ["facebook"] = "https://www.facebook.com", ["instagram"] = "https://www.instagram.com", ["twitter"] = "https://x.com",
        ["x"] = "https://x.com", ["tiktok"] = "https://www.tiktok.com", ["reddit"] = "https://www.reddit.com",
        ["twitch"] = "https://www.twitch.tv", ["netflix"] = "https://www.netflix.com", ["wikipedia"] = "https://www.wikipedia.org",
        ["linkedin"] = "https://www.linkedin.com", ["outlook"] = "https://outlook.live.com", ["discord"] = "https://discord.com/app",
        ["spotify"] = "https://open.spotify.com", ["amazon"] = "https://www.amazon.com", ["stack overflow"] = "https://stackoverflow.com",
        ["stackoverflow"] = "https://stackoverflow.com", ["pinterest"] = "https://www.pinterest.com",
    };

    public async Task<ActionReply?> RunAsync(ActionIntent intent, CancellationToken ct)
    {
        try
        {
            return intent switch
            {
                OpenTarget target => Open(target),
                LaunchApp app => Launch(new InstalledApp(app.Name, app.Id)),
                WebSearch search => SearchWeb(search.Query),
                VolumeChange volume => Volume(volume),
                MediaCommand media => Media(media.Op, ownWindow()),
                OpenSettings settings => Settings(settings),
                LockPc => Lock(),
                PowerOff power => Power(power),
                CancelPowerOff cancel => CancelPower(cancel.Bulgarian),
                BatteryLevel => Battery(),
                CloseNamed named => await CheckUp.CloseByNameAsync(named.Name, gameMode(), ReplyLanguage.Bulgarian, ct),
                SetTheme theme => Theme(theme.Dark),
                SwitchTheme => Theme(!IsDark()),
                TakeScreenshot => await ScreenshotAsync(ct),
                EmptyRecycleBin bin => RecycleBin(bin.Confirmed, bin.Bulgarian),
                PcCheckUp { Kind: CheckUpKind.Speed } check => await CheckUp.SpeedAsync(gameMode(), check.Bulgarian, ct),
                PcCheckUp { Kind: CheckUpKind.Space } check => await CheckUp.SpaceAsync(check.Bulgarian, ct),
                PcCheckUp { Kind: CheckUpKind.Internet } check => await InternetCheck.CheckAsync(check.Bulgarian, ct),
                PcCheckUp { Kind: CheckUpKind.Full } check => health.Start(check.Bulgarian),
                ShowHealthReport show => health.Show(show.Bulgarian),
                UpdateApp update => await Health.SoftwareProbe.UpdateAppAsync(update, ct),
                FlushDns flush => await InternetCheck.FlushDnsAsync(flush.Bulgarian, ct),
                SpeedTest test => await InternetCheck.SpeedTestAsync(test.Bulgarian, ct),
                OpenWebPage page => OpenSite(page.Url, page.Bulgarian),
                BackupIntent backup => backups.Handle(backup),
                CopyRequest copy => await CopyAsync(copy, ct),
                CopyFile file => await CopyIntoAsync(file.Source, file.Folder),
                MoveRequest move => await MoveAsync(move, ct),
                RenameRequest rename => await RenameAsync(rename, ct),
                NewItemRequest item => await NewItemAsync(item, ct),
                LinkRequest shortcut => await ShortcutAsync(shortcut, ct),
                ZipRequest zip => await ZipAsync(zip, ct),
                FileChange change => await ChangeAsync(change),
                UndoFileChange undo => await UndoAsync(undo),
                OpenFoundFile found => OpenFound(found),
                CloseApp app => await CheckUp.CloseAsync(app, ct),
                FileInUseCheck file => await InUseAsync(file, ct),
                TroubleIntent trouble => await Troubleshooter.RunAsync(trouble, gameMode(), ct),
                StartupApp startup => CheckUp.SetStartup(startup),
                CleanUp { Confirmed: false } cleanUp => await CheckUp.AskToCleanAsync(cleanUp.Kind, cleanUp.Bulgarian, ct),
                CleanUp cleanUp => await CheckUp.CleanAsync(cleanUp, ct),
                _ => null,
            };
        }
        catch (OperationCanceledException)
        {
            return new ActionReply(InBulgarian(intent) || ReplyLanguage.Bulgarian ? "Беше спряно, преди да приключи." : "That was stopped before it finished.");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or COMException
                                       or InvalidOperationException or ExternalException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException
                                       or System.Net.Http.HttpRequestException or System.Net.Sockets.SocketException
                                       or System.Net.NetworkInformation.PingException)
        {
            DiagnosticLog.Error($"Action {intent.GetType().Name} failed", ex);
            // .NET's own message is English: in Bulgarian it stays in the log only.
            return new ActionReply(InBulgarian(intent) || ReplyLanguage.Bulgarian ? "Не се получи. Опитай пак." : $"That didn't work: {ex.Message}");
        }
    }

    // The check-ups and their buttons, when asked for in Bulgarian: their errors are Bulgarian too.
    static bool InBulgarian(ActionIntent intent) => intent is TroubleIntent { Bulgarian: true } or VolumeChange { Bulgarian: true }
        or PowerOff { Bulgarian: true } or CancelPowerOff { Bulgarian: true } or PcCheckUp { Bulgarian: true } or CloseApp { Bulgarian: true }
        or StartupApp { Bulgarian: true } or CleanUp { Bulgarian: true } or EmptyRecycleBin { Bulgarian: true }
        or FlushDns { Bulgarian: true } or SpeedTest { Bulgarian: true } or OpenWebPage { Bulgarian: true } or OpenSettings { Bulgarian: true }
        or UpdateApp { Bulgarian: true } or ShowHealthReport { Bulgarian: true };

    // ---- Open ----------------------------------------------------------------------------------------------------

    // Folders (Windows' own and the user's saved places), then web addresses, then apps, then known websites.
    // "website", "folder" or "app" in the request narrows it to that kind.
    ActionReply? Open(OpenTarget target)
    {
        string name = target.Name;
        if (FilePlaces.IsLatestDownload(name)) // a program asks "Run it?" first, like any file opened by words
            return NewestDownload() is { } newest ? OpenFound(new OpenFoundFile(newest, Reveal: false)) : new ActionReply(ReplyLanguage.Bulgarian ? "В папката „Изтегляния“ няма файлове." : "There are no files in your Downloads folder.");
        switch (target.Kind)
        {
            case OpenKind.Folder:
                return Folder(name) is { } onlyFolder ? OpenFolder(onlyFolder) : null;
            case OpenKind.Site:
                return Address(name) is { } onlySite ? OpenSite(onlySite, ReplyLanguage.Bulgarian) : null;
        }

        if (target.Kind == OpenKind.Any)
        {
            if (Folder(name) is { } folder) return OpenFolder(folder);
            if (name.Contains('.') && Address(name) is { } typed) return OpenSite(typed, ReplyLanguage.Bulgarian); // "github.com"
        }

        // An installed app, unless it's a well-known website and only a weak match ("gmail" isn't the Mail app).
        (IReadOnlyList<InstalledApp> apps, int score) = catalog.Find(name);
        bool knownSite = target.Kind == OpenKind.Any && Sites.ContainsKey(name.Trim());
        if (apps.Count > 0 && !(knownSite && score < 80))
        {
            if (apps.Count == 1) return Launch(apps[0]);
            return new ActionReply(ReplyLanguage.Bulgarian ? $"Няколко програми съвпадат с „{name}“. Коя точно?" : $"Several apps match \"{name}\". Which one?")
            {
                Options = [.. apps.Select(app => new ActionOption(app.Name, new LaunchApp(app.Name, app.Id))), new ActionOption(ReplyLanguage.Bulgarian ? "Отказ" : "Cancel", null)],
            };
        }

        if (target.Kind != OpenKind.App && Address(name) is { } site) return OpenSite(site, ReplyLanguage.Bulgarian); // "youtube"
        return null; // not something to open: file search may know it ("open my CV")
    }

    ActionReply OpenFolder(string folder)
    {
        Shell.OpenFolder(folder);
        string leaf = Path.GetFileName(folder.TrimEnd('\\'));
        return new ActionReply($"{(ReplyLanguage.Bulgarian ? "Отворих" : "Opened")} {(leaf.Length > 0 ? leaf : folder)}.");
    }

    ActionReply Launch(InstalledApp app)
    {
        AppCatalog.Launch(app);
        return new ActionReply($"{(ReplyLanguage.Bulgarian ? "Отварям" : "Opening")} {app.Name}.");
    }

    static ActionReply OpenSite(string url, bool bg = false)
    {
        // Web addresses only, whoever asked: anything else given to Windows this way could start a program.
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) || address.Scheme is not ("http" or "https"))
            return new ActionReply(bg ? "Това не е уеб адрес, затова не го отворих." : "That isn't a web address, so I didn't open it.");
        using Process? _ = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
        return new ActionReply(bg ? $"Отворих {new Uri(url).Host} в браузъра ти." : $"Opened {new Uri(url).Host} in your browser.");
    }

    // A known site name, or something that looks like a web address. Only http(s) is ever opened.
    static string? Address(string name)
    {
        string clean = name.Trim().ToLowerInvariant();
        if (Sites.TryGetValue(clean, out string? known)) return known;
        if (!WebAddress().IsMatch(clean)) return null;
        string url = clean.StartsWith("http://", StringComparison.Ordinal) || clean.StartsWith("https://", StringComparison.Ordinal)
            ? clean : "https://" + clean;
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" ? uri.ToString() : null;
    }

    // Windows' own folders by name, then folders the user saved with "remember…" (places.md).
    string? Folder(string name)
    {
        string clean = name.Trim().ToLowerInvariant().Replace(" folder", "");
        string? known = clean switch
        {
            "downloads" or "download" or "изтегляния" or "изтеглянията" or "свалени" => KnownFolder(Downloads),
            "documents" or "docs" or "документи" or "документите" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "desktop" or "работния плот" or "десктоп" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "pictures" or "photos" or "images" or "снимки" or "снимките" or "картинки" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "music" or "музика" or "музиката" => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            "videos" or "видеа" or "видеата" or "видео" => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "screenshots" or "скрийншоти" => ScreenshotsFolder,
            "home" or "user folder" => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            _ => null,
        };
        if (known is not null && Directory.Exists(known)) return known;

        // "open my Unity projects folder" when places.md has "Keeps Unity projects in D:\Unity".
        foreach (string fact in placeFacts())
        {
            if (!Assistant.Core.Organizer.TextMatch.Matches(fact, clean)) continue;
            foreach (Match path in SavedPath().Matches(fact))
            {
                string folder = path.Value.TrimEnd('.', ',', ')');
                if (Directory.Exists(folder)) return folder;
            }
        }
        return null;
    }

    // ---- A file from a list in the chat ("open the second one", "show it in the folder") --------------------------

    ActionReply OpenFound(OpenFoundFile found)
    {
        bool folder = Directory.Exists(found.Path);
        string name = folder ? new DirectoryInfo(found.Path).Name : Path.GetFileName(found.Path);
        if (!folder && !File.Exists(found.Path))
            return new ActionReply(ReplyLanguage.Bulgarian ? $"{name} вече не е там. Може да е преместен, преименуван или изтрит." : $"{name} isn't there anymore. It may have been moved, renamed or deleted.");

        if (folder)
        {
            Shell.OpenFolder(found.Path);
            return new ActionReply($"{(ReplyLanguage.Bulgarian ? "Отворих" : "Opened")} {name}.");
        }
        if (found.Reveal)
        {
            Shell.RevealFile(found.Path);
            return new ActionReply(ReplyLanguage.Bulgarian ? $"Ето {name} в папката му." : $"Here's {name} in its folder.");
        }
        // Opening a program or script runs it: only after a press of "Run it", never from words alone.
        if (FileFollowUps.Runs(found.Path) && !found.Confirmed)
            return new ActionReply(ReplyLanguage.Bulgarian ? $"{name} е програма или скрипт и ако се отвори, ще се стартира. Да го стартирам ли?" : $"{name} is a program or script, so opening it runs it. Run it?")
            {
                Options = [new ActionOption(ReplyLanguage.Bulgarian ? "Стартирай го" : "Run it", found with { Confirmed = true }), new ActionOption(ReplyLanguage.Bulgarian ? "Отказ" : "Cancel", null)],
            };

        Shell.OpenFile(found.Path);
        DiagnosticLog.Info("Opened a file from the chat by words");
        return new ActionReply($"{(ReplyLanguage.Bulgarian ? "Отварям" : "Opening")} {name}.");
    }

    // ---- Copying a file somewhere ("make a backup of my CV on the desktop") ---------------------------------------

    // Words that only describe the request, not the file.
    static readonly HashSet<string> NotFileWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "my", "the", "a", "an", "this", "that", "file", "files", "document", "doc", "of", "for", "me", "copy", "backup", "folder", "папка", "папката",
        "моя", "моят", "моето", "моите", "ми", "файла", "файл", "файлът", "документа", "документ", "на", "за",
    };

    // Common slips for the folders people copy to ("desctop", "dowloads").
    static readonly string[] FolderNames = ["desktop", "documents", "downloads", "pictures", "music", "videos"];

    async Task<ActionReply?> CopyAsync(CopyRequest copy, CancellationToken ct)
    {
        if (copy.NewName.Length > 0) return await NamedCopyAsync(copy, ct);
        string? folder = CopyDestination(copy.Where);
        if (folder is null) return null; // not a place known here: other help can answer
        (List<string> found, ActionReply? missing) = await FindAsync(copy.What, copy.Source, folders: false, ct);
        if (missing is not null || found.Count == 0) return missing;
        if (found.Count == 1) return await CopyIntoAsync(found[0], folder);

        return new ActionReply(T($"Several files match \"{copy.What}\". Which one should I copy to {FolderLabel(folder)}?", $"Няколко файла съвпадат с „{copy.What}“. Кой да копирам {InFolder(folder)}?"))
        {
            Files = found.Select(path => new FileHit(path, File.GetLastWriteTime(path))).ToList(),
            Options = [.. found.Take(4).Select(path => new ActionOption(
                $"{Path.GetFileName(path)} ({Shorten(Path.GetDirectoryName(path) ?? "", 30)})", new CopyFile(path, folder))),
                new ActionOption(T("Cancel", "Отказ"), null)],
        };
    }

    // The files "what" names: one picked from a list in the chat (source), a file the user saved the place of ("My CV is
    // in D:\Docs\CV.pdf"), then file search. Nothing found and no reply: the words name no file (other help answers).
    async Task<(List<string> Found, ActionReply? Missing)> FindAsync(string what, string? source, bool folders, CancellationToken ct)
    {
        // "It" that no list in the chat explained: the thing changed last (in the last 10 minutes), never a file named "it".
        if (source is null && Pronoun().IsMatch(what.Trim()))
        {
            if (changeLog.Find(null, DateTime.Now) is { } last && DateTime.Now - last.At < TimeSpan.FromMinutes(10)) source = last.To;
            else return ([], new ActionReply(T("Which file or folder do you mean? Say its name, or find it first (\"find my CV\").", "Кой файл или папка имаш предвид? Кажи името или първо го намери („намери CV-то ми“).")));
        }
        if (source is null && FilePlaces.IsLatestDownload(what))
        {
            if (NewestDownload() is not { } newest) return ([], new ActionReply(T("There are no files in your Downloads folder.", "В папката „Изтегляния“ няма файлове.")));
            source = newest;
        }
        if (source is not null)
        {
            if (File.Exists(source) || Directory.Exists(source)) return ([source], null);
            return ([], new ActionReply(T("That isn't there anymore.", "Това вече го няма там.")));
        }
        string[] words = WordRegex().Matches(what.ToLowerInvariant())
            .Select(match => match.Value.Trim('-'))
            .Where(word => word.Length >= 2 && !NotFileWords.Contains(word))
            .Select(word => word.EndsWith("-то") || word.EndsWith("-та") ? word[..^3] : word) // "CV-то" → "cv"
            .Distinct()
            .ToArray();
        if (words.Length == 0) return ([], null);

        List<string> found = folders ? [] : SavedFiles(what);
        if (found.Count == 0)
        {
            FileSearchResult result = await files.SearchAsync(new FileSearchQuery(words, [], null, 5, folders), ct);
            if (!result.Available) return ([], new ActionReply(T($"File search isn't working right now ({result.Problem}), so I can't find {what}.", $"Търсенето на файлове не работи в момента, затова не мога да намеря {what}.")));
            found = result.Files.Select(file => file.FullPath).Where(path => folders ? Directory.Exists(path) : File.Exists(path)).ToList();
        }
        if (found.Count > 0) return (found, null);
        return ([], new ActionReply(T($"I couldn't find a {(folders ? "folder" : "file")} matching \"{what}\". Try its name, like \"CV.pdf\".",
                                     $"Не намерих {(folders ? "папка, която" : "файл, който")} да отговаря на „{what}“. Опитай с името, например „CV.pdf“.")));
    }

    // "I can't delete report.docx": the file, then the program that has it open.
    async Task<ActionReply?> InUseAsync(FileInUseCheck file, CancellationToken ct)
    {
        bool bg = file.Bulgarian;
        if (file.What.Length == 0 && file.Source is null)
            return new ActionReply(bg ? "Кой файл? Напиши името му, например „не мога да изтрия report.docx“." : "Which file? Say its name, like \"I can't delete report.docx\".");
        if (file.Source is null && Pronoun().IsMatch(file.What)) return null; // "it" that no list in the chat explained
        if (file.Source is not null) return await FileInUse.CheckAsync(file.Source, bg, gameMode(), ct);

        bool folder = FolderWord().IsMatch(file.What);
        (List<string> found, ActionReply? missing) = await FindAsync(file.What, null, folder, ct);
        if (found.Count == 0)
        {
            // Without a file's ending it may not have been about a file here at all ("I can't delete the photo"): other help answers.
            if (missing is null || !file.ForSure && !Path.HasExtension(file.What)) return null;
            return bg ? new ActionReply($"Не успях да намеря „{file.What}“. Провери името му или го намери първо („намери {file.What}“).") : missing;
        }
        if (found.Count == 1) return await FileInUse.CheckAsync(found[0], bg, gameMode(), ct);
        return new ActionReply(bg ? $"Няколко съвпадат с „{file.What}“. Кой точно?" : $"Several match \"{file.What}\". Which one?")
        {
            Files = found.Select(path => new FileHit(path, File.GetLastWriteTime(path))).ToList(),
            Options = [.. found.Take(4).Select(path => new ActionOption($"{Path.GetFileName(path)} ({Shorten(Path.GetDirectoryName(path) ?? "", 30)})", file with { Source = path })),
                       new ActionOption(bg ? "Отказ" : "Cancel", null)],
        };
    }

    [GeneratedRegex(@"\b(?:folder|directory)\b|папк", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FolderWord();

    // Copies a file into a folder, next to anything already there: "CV.pdf", then "CV (copy).pdf", "CV (copy 2).pdf".
    static async Task<ActionReply> CopyIntoAsync(string source, string folder)
    {
        if (!File.Exists(source)) return new ActionReply(T("That file isn't there anymore.", "Този файл вече го няма."));
        if (!Directory.Exists(folder)) return Unplugged(folder);
        string name = Path.GetFileNameWithoutExtension(source), extension = Path.GetExtension(source);
        string target = Path.Combine(folder, name + extension);
        for (int n = 1; File.Exists(target); n++)
            target = Path.Combine(folder, $"{name} (copy{(n == 1 ? "" : " " + n)}){extension}");
        await Task.Run(() => File.Copy(source, target)); // a big video copies for a while: off the UI thread
        DiagnosticLog.Info("Copied a file from the chat");
        return new ActionReply(T($"Copied {Path.GetFileName(source)} to {FolderLabel(folder)}", $"Копирах {Path.GetFileName(source)} {InFolder(folder)}") +
                               (Path.GetFileName(target) == Path.GetFileName(source) ? "."
                                    : T($" as {Path.GetFileName(target)} (one with that name was already there).", $" като {Path.GetFileName(target)} (там вече имаше файл с това име).")))
        {
            Files = [new FileHit(target, File.GetLastWriteTime(target))],
        };
    }

    // "desktop" (or "desctop"), "documents", a saved place, "the USB" / "флашката", "E:", "drive E", or a full path.
    string? CopyDestination(string where)
    {
        string clean = CopyPlaceWords().Replace(where.Trim().TrimEnd('.', '!', '?'), "").Trim();
        if (clean.Length == 0) return null;
        string lower = clean.ToLowerInvariant();

        if (UsbWords().IsMatch(lower))
            return Assistant.Core.Backup.BackupEngine.Drives().FirstOrDefault(drive => drive.Removable)?.Root;
        if (DriveLetter().Match(lower) is { Success: true } drive)
        {
            string root = drive.Groups["l"].Value.ToUpperInvariant() + @":\";
            return Directory.Exists(root) ? root : null;
        }
        if (Path.IsPathFullyQualified(clean)) return Directory.Exists(clean) ? clean : null;
        if (Folder(clean) is { } folder) return folder;

        string? nearest = FolderNames.FirstOrDefault(known => lower.Length >= 5 && EditDistance(lower, known) <= 2);
        return nearest is null ? null : Folder(nearest);
    }

    List<string> SavedFiles(string what)
    {
        var paths = new List<string>();
        foreach (string fact in placeFacts())
        {
            if (!Assistant.Core.Organizer.TextMatch.Matches(fact, what)) continue;
            foreach (Match path in SavedPath().Matches(fact))
            {
                string file = path.Value.TrimEnd('.', ',', ')', ' ');
                if (File.Exists(file) && !paths.Contains(file)) paths.Add(file);
            }
        }
        return paths;
    }

    static string FolderLabel(string folder)
    {
        string leaf = Path.GetFileName(folder.TrimEnd('\\'));
        return leaf.Length > 0 ? leaf : folder;
    }

    static string Shorten(string text, int max) => text.Length <= max ? text : "…" + text[^(max - 1)..];

    static int EditDistance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int previous = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int saved = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = saved;
            }
        }
        return row[b.Length];
    }

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}._-]*")]
    private static partial Regex WordRegex();

    // "the", "my", "folder", "папката" around a place's name.
    [GeneratedRegex(@"^(?:the|my|моя|моят|моята)\s+|\s+(?:folder|папка|папката)$|^(?:папката|папка)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex CopyPlaceWords();

    [GeneratedRegex(@"^(?:usb(?:\s+(?:stick|drive))?|flash\s*drive|thumb\s*drive|memory\s+stick|external\s+(?:drive|disk)|pen\s*drive|флашк\w*|флашка\w*|външни(?:я|ят)\s+диск|usb-?то)$")]
    private static partial Regex UsbWords();

    // "E:", "E:\", "e drive", "drive E", "диск E": the letter in group "l", whichever way it was written.
    [GeneratedRegex(@"^(?:(?<l>[a-z]):\\?|(?<l>[a-z])\s+drive|drive\s+(?<l>[a-z])|диск\s+(?<l>[a-z]))$")]
    private static partial Regex DriveLetter();

    ActionReply SearchWeb(string query)
    {
        string engine = searchEngine();
        string url = engine switch
        {
            "duckduckgo" => "https://duckduckgo.com/?q=",
            "bing" => "https://www.bing.com/search?q=",
            _ => "https://www.google.com/search?q=",
        } + Uri.EscapeDataString(query);
        using Process? _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        string name = engine switch { "duckduckgo" => "DuckDuckGo", "bing" => "Bing", _ => "Google" };
        return new ActionReply(ReplyLanguage.Bulgarian ? $"Търся „{query}“ в {name} в браузъра ти." : $"Searching {name} for \"{query}\" in your browser.");
    }

    ActionReply Settings(OpenSettings page)
    {
        if (page.Link == ActionParser.AssistantSettings)
        {
            openAssistantSettings();
            return new ActionReply(page.Bulgarian ? "Ето моите настройки. За тези на Windows кажи „настройки на Windows“." : "Here are my settings. For Windows' own, say \"Windows settings\".");
        }
        using Process? _ = Process.Start(new ProcessStartInfo(page.Link) { UseShellExecute = true });
        if (page.Bulgarian) return new ActionReply("Отворих настройките на Windows.");
        return new ActionReply(page.Link == "ms-settings:" ? "Opened Windows Settings." : $"Opened {page.Page} settings.");
    }

    // ---- Sound and media -----------------------------------------------------------------------------------------

    static ActionReply Volume(VolumeChange change)
    {
        using var devices = new MMDeviceEnumerator();
        using MMDevice speakers = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        AudioEndpointVolume volume = speakers.AudioEndpointVolume;
        int now = (int)Math.Round(volume.MasterVolumeLevelScalar * 100);

        switch (change.Op)
        {
            case VolumeOp.Query:
                return new ActionReply(change.Bulgarian ? (volume.Mute ? $"Звукът е заглушен (сила {now}%)." : $"Звукът е на {now}%.") : volume.Mute ? $"The sound is muted (volume {now}%)." : $"The volume is at {now}%.");
            case VolumeOp.Mute:
                volume.Mute = true;
                return new ActionReply(change.Bulgarian ? "Заглуших звука." : "Muted.");
            case VolumeOp.Unmute:
                volume.Mute = false;
                return new ActionReply(change.Bulgarian ? $"Звукът е пуснат отново, на {now}%." : $"Sound is back on, at {now}%.");
        }

        int target = change.Op switch
        {
            VolumeOp.Up => now + VolumeStep,
            VolumeOp.Down => now - VolumeStep,
            _ => change.Percent,
        };
        target = Math.Clamp(target, 0, 100);
        volume.MasterVolumeLevelScalar = target / 100f;
        if (target > 0 && volume.Mute) volume.Mute = false;
        return new ActionReply(change.Bulgarian ? $"Звук: {target}%." : $"Volume {target}%.");
    }

    // The same command a media key turns into: sent to the assistant's own window, which passes it on unhandled, so
    // Windows routes it to whatever is playing (Spotify, a browser tab…) exactly as it does for the keyboard's media keys.
    ActionReply Media(MediaOp op, IntPtr window)
    {
        int command = op switch
        {
            MediaOp.Next => AppCommandNextTrack,
            MediaOp.Previous => AppCommandPreviousTrack,
            _ => AppCommandPlayPause,
        };
        if (window == IntPtr.Zero) return new ActionReply(ReplyLanguage.Bulgarian ? "Не успях да управлявам музиката." : "I couldn't reach the media controls.");
        SendMessage(window, WmAppCommand, window, (IntPtr)(command << 16));
        return new ActionReply(op switch
        {
            MediaOp.Next => ReplyLanguage.Bulgarian ? "Следваща песен." : "Next track.",
            MediaOp.Previous => ReplyLanguage.Bulgarian ? "Предишна песен." : "Previous track.",
            _ => ReplyLanguage.Bulgarian ? "Пускане/пауза." : "Play/pause.",
        });
    }

    // ---- System --------------------------------------------------------------------------------------------------

    ActionReply Lock()
    {
        if (!LockWorkStation()) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new ActionReply(ReplyLanguage.Bulgarian ? "Заключих компютъра." : "Locked.");
    }

    const int PowerOffSeconds = 20;

    // Windows' own shutdown, with its countdown notice, so there is time to stop it. Nothing is forced: an app with
    // unsaved work holds it up and asks, the same as Start > Power.
    static ActionReply Power(PowerOff power)
    {
        bool bg = power.Bulgarian;
        string what = bg ? (power.Restart ? "Рестартирай" : "Изключи") : power.Restart ? "Restart" : "Shut down";
        if (!power.Confirmed)
        {
            return new ActionReply(bg ? $"Да {(power.Restart ? "рестартирам" : "изключа")} ли компютъра? Първо запази работата си: всичко отворено ще се затвори."
                                      : $"{what} the PC? Save your work first: everything that's open gets closed.")
            {
                Options = [new ActionOption(what, power with { Confirmed = true }), new ActionOption(bg ? "Отказ" : "Cancel", null)],
            };
        }
        RunShutdown($"{(power.Restart ? "/r" : "/s")} /t {PowerOffSeconds}");
        DiagnosticLog.Info(power.Restart ? "Restart asked for from the chat" : "Shut down asked for from the chat");
        return new ActionReply(bg ? $"Компютърът ще се {(power.Restart ? "рестартира" : "изключи")} след {PowerOffSeconds} секунди."
                                  : $"{(power.Restart ? "Restarting" : "Shutting down")} in {PowerOffSeconds} seconds.")
        {
            Options = [new ActionOption(bg ? "Спри го" : "Stop it", new CancelPowerOff(bg))],
        };
    }

    static ActionReply CancelPower(bool bulgarian)
    {
        RunShutdown("/a");
        return new ActionReply(bulgarian ? "Спрях го. Компютърът остава включен." : "Stopped. The PC stays on.");
    }

    static void RunShutdown(string arguments)
    {
        using Process? process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    ActionReply Battery()
    {
        (bool hasBattery, bool pluggedIn, int percent) = Assistant.Core.Activity.Power.Battery();
        if (!hasBattery) return new ActionReply(ReplyLanguage.Bulgarian ? "Този компютър няма батерия: работи направо от контакта." : "This PC has no battery: it runs straight from the socket.");
        if (ReplyLanguage.Bulgarian)
            return new ActionReply(pluggedIn ? $"Батерията е на {percent}% и зарядното е включено." : $"Батерията е на {percent}%, без зарядно.{(percent <= 20 ? " Време е да го включиш." : "")}");
        return new ActionReply(pluggedIn
            ? $"The battery is at {percent}% and plugged in."
            : $"The battery is at {percent}%, running on battery{(percent <= 20 ? ". Time to plug it in." : ".")}");
    }

    const string ThemeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // Apps are dark unless Windows says light (the value is missing on a PC that never changed it: light).
    static bool IsDark()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(ThemeKey);
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    ActionReply Theme(bool dark)
    {
        bool bg = ReplyLanguage.Bulgarian;
        if (IsDark() == dark)
        {
            return new ActionReply(bg ? $"Windows вече е в {(dark ? "тъмен" : "светъл")} режим." : dark ? "Windows is already in dark mode." : "Windows is already in light mode.")
            {
                Options = [new ActionOption(bg ? $"Включи {(dark ? "светъл" : "тъмен")} режим" : dark ? "Switch to light mode" : "Switch to dark mode", new SetTheme(!dark))],
            };
        }
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(ThemeKey, writable: true);
        key.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
        key.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
        // Tell open windows, so the taskbar and apps switch now.
        SendMessageTimeout(HwndBroadcast, WmSettingChange, IntPtr.Zero, "ImmersiveColorSet", SmtoAbortIfHung, 200, out _);
        return new ActionReply(bg ? $"Включих {(dark ? "тъмния" : "светлия")} режим на Windows." : dark ? "Switched Windows to dark mode." : "Switched Windows to light mode.");
    }

    static string ScreenshotsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    // The whole screen (every monitor), saved as a PNG in Pictures\Screenshots. The assistant hides itself first.
    async Task<ActionReply> ScreenshotAsync(CancellationToken ct)
    {
        if (gameMode())
            return new ActionReply(ReplyLanguage.Bulgarian ? "Върви игра, затова не снимам екрана. Може с клавиша за снимки на самата игра или с Win+Shift+S." : "Game mode is on, so I don't capture the screen. The game's own screenshot key, or Win+Shift+S, works.");

        showAssistant(false);
        try
        {
            await Task.Delay(300, ct); // let the bubble and character disappear from the screen
            System.Drawing.Rectangle screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            using var image = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(image))
                graphics.CopyFromScreen(screen.Left, screen.Top, 0, 0, screen.Size);

            Directory.CreateDirectory(ScreenshotsFolder);
            string file = Path.Combine(ScreenshotsFolder, $"Screenshot {DateTime.Now:yyyy-MM-dd HHmmss}.png");
            image.Save(file, ImageFormat.Png);
            return new ActionReply(ReplyLanguage.Bulgarian ? "Запазих снимка на екрана в папката със снимки (Pictures\\Screenshots)." : "Screenshot saved in Pictures\\Screenshots.") { Files = [new FileHit(file, DateTime.Now)] };
        }
        finally
        {
            showAssistant(true);
        }
    }

    // Asks first, with the number of items and their size; the button runs it with Confirmed.
    static ActionReply RecycleBin(bool confirmed, bool bg)
    {
        var info = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        if (SHQueryRecycleBin(null, ref info) != 0) info.Items = -1;

        if (!confirmed)
        {
            if (info.Items == 0) return new ActionReply(bg ? "Кошчето вече е празно." : "The Recycle Bin is already empty.");
            string what = info.Items < 0 ? (bg ? "всичко в него" : "everything in it")
                : $"{info.Items:N0} {(bg ? (info.Items == 1 ? "елемент" : "елемента") : (info.Items == 1 ? "item" : "items"))}, {Assistant.Core.Backup.BackupEngine.Size(info.Bytes, bg)}";
            return new ActionReply(bg ? $"Да изпразня ли кошчето ({what})? Това не може да се върне." : $"Empty the Recycle Bin ({what})? This can't be undone.")
            {
                Options = [new ActionOption(bg ? "Изпразни кошчето" : "Empty the Recycle Bin", new EmptyRecycleBin(true, bg)), new ActionOption(bg ? "Отказ" : "Cancel", null)],
            };
        }

        int result = SHEmptyRecycleBin(IntPtr.Zero, null, SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
        // S_OK, or "already empty" (0x8000FFFF on some versions).
        bool emptied = result == 0 || info.Items == 0;
        if (bg) return new ActionReply(emptied ? "Изпразних кошчето." : $"Windows не успя да го изпразни (грешка 0x{result:X8}).");
        return new ActionReply(emptied ? "Emptied the Recycle Bin." : $"Windows couldn't empty it (error 0x{result:X8}).");
    }

    /// <summary>The user's Downloads folder (it can be moved, so it's asked from Windows).</summary>
    public static string? DownloadsFolder => KnownFolder(Downloads);

    // The file that arrived last in Downloads, not one still downloading. Some browsers keep the server's date as the
    // change time, so the later of created and changed counts.
    static string? NewestDownload() =>
        DownloadsFolder is { } folder && Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFiles()
                .Where(file => !file.Attributes.HasFlag(FileAttributes.Hidden)
                               && file.Extension.ToLowerInvariant() is not (".crdownload" or ".part" or ".partial" or ".tmp"))
                .MaxBy(file => file.CreationTime > file.LastWriteTime ? file.CreationTime : file.LastWriteTime)?.FullName
            : null;

    static string? KnownFolder(Guid id)
    {
        // The string is freed whether the call worked or not (Windows' rule for this call).
        int result = SHGetKnownFolderPath(id, 0, IntPtr.Zero, out IntPtr path);
        try
        {
            return result == 0 ? Marshal.PtrToStringUni(path) : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    // ---- Windows ---------------------------------------------------------------------------------------------------

    static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    const int WmAppCommand = 0x0319;
    const int AppCommandNextTrack = 11;
    const int AppCommandPreviousTrack = 12;
    const int AppCommandPlayPause = 14;
    const int WmSettingChange = 0x001A;
    static readonly IntPtr HwndBroadcast = new(0xFFFF);
    const uint SmtoAbortIfHung = 0x0002;
    const uint SherbNoConfirmation = 0x1, SherbNoProgressUi = 0x2, SherbNoSound = 0x4;

    // SHQUERYRBINFO, with the natural 8-byte packing of 64-bit Windows.
    [StructLayout(LayoutKind.Sequential)]
    struct RecycleBinInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [GeneratedRegex(@"^(?:https?://)?(?:[a-z0-9-]+\.)+[a-z]{2,}(?:/\S*)?$")]
    private static partial Regex WebAddress();

    [GeneratedRegex(@"[A-Za-z]:\\[^""<>|?*\r\n]*")]
    private static partial Regex SavedPath();

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", SetLastError = true)] static extern bool LockWorkStation();
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? rootPath, ref RecycleBinInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr window, string? rootPath, uint flags);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
