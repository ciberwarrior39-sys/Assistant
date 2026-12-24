using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Search;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.App;

/// <summary>
/// Moving, renaming and making files and folders from the chat. Every change is one <see cref="FileChange"/>: shown on a
/// card first (unless the user chose "without asking"), only inside <see cref="FilePlaces"/>, never over an existing
/// file, and written to the change log so its Undo button (or "undo that") puts it back for 7 days.
/// </summary>
public sealed partial class WindowsActions
{
    async Task<ActionReply?> MoveAsync(MoveRequest move, CancellationToken ct)
    {
        bool folders = move.Source is null && FolderWords().IsMatch(move.What);
        (List<string> found, ActionReply? missing) = await FindAsync(move.What, move.Source, folders, ct);
        if (missing is not null || found.Count == 0) return missing;
        if (found.Count > 1) return Which(T($"Several match \"{move.What}\". Which one should I move?", $"Намерих няколко за „{move.What}“. Кое да преместя?"), found, path => move with { Source = path });

        string source = found[0], name = Path.GetFileName(source.TrimEnd('\\'));
        (List<string> places, ActionReply? nowhere) = await PlacesAsync(move.Where, ct);
        if (nowhere is not null) return nowhere;
        places.RemoveAll(place => Inside(place, source)); // a folder can't go into itself
        if (places.Count == 0) return new ActionReply(T($"{name} can't go into itself.", $"{name} не може да се премести в себе си."));
        if (places.Count == 1) return await ChangeAsync(new FileChange(FileOp.Move, source, Path.Combine(places[0], name)));
        return Which(T($"Several folders are called \"{move.Where}\". Which one should {name} go into?", $"Има няколко папки с име „{move.Where}“. В коя да сложа {name}?"), places,
                     place => new FileChange(FileOp.Move, source, Path.Combine(place, name)));
    }

    // Where to: a known place (Desktop, the USB, D:\School, a saved place), or else folders found by their name ("daskalo").
    async Task<(List<string> Places, ActionReply? Nowhere)> PlacesAsync(string where, CancellationToken ct)
    {
        if (CopyDestination(where) is { } known) return ([known], null);
        (List<string> found, ActionReply? missing) = await FindAsync(where, null, folders: true, ct);
        if (found.Count > 0) return (found, null);
        return ([], missing ?? new ActionReply(T($"I couldn't find a place called \"{where}\". Say a folder's name, Documents, the USB, or a full path like D:\\School.",
                                             $"Не намерих място с име „{where}“. Кажи име на папка, „Документи“, флашката или пълен път като D:\\School.")));
    }

    static bool Inside(string place, string source)
    {
        string folder = source.TrimEnd('\\');
        return place.TrimEnd('\\').Equals(folder, StringComparison.OrdinalIgnoreCase)
               || place.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    }

    // Several matches: the cards, and a button each (with where it is when names repeat).
    static ActionReply Which(string question, List<string> paths, Func<string, ActionIntent> pick)
    {
        List<FileHit> hits = paths.Select(path => new FileHit(path, Directory.Exists(path) ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path))).ToList();
        return new ActionReply(question)
        {
            Files = hits,
            Options = [.. hits.Take(4).Select(hit => new ActionOption(FileDescriber.Label(hit, hits), pick(hit.FullPath))), new ActionOption(T("Cancel", "Отказ"), null)],
        };
    }

    async Task<ActionReply?> RenameAsync(RenameRequest rename, CancellationToken ct)
    {
        if (FilePlaces.CleanName(rename.NewName) is not { } name)
            return BadName(rename.NewName);
        return await PickAsync(rename.What, rename.Source, T("rename", "преименувам"), ct, source =>
        {
            // "Rename it to CV 2026" keeps the file's type: CV 2026.pdf.
            string extension = Directory.Exists(source) ? "" : Path.GetExtension(source);
            string full = name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name : name + extension;
            return new FileChange(FileOp.Rename, source, Path.Combine(Path.GetDirectoryName(source.TrimEnd('\\')) ?? "", full));
        });
    }

    async Task<ActionReply?> NewItemAsync(NewItemRequest item, CancellationToken ct)
    {
        if (FilePlaces.CleanName(item.Name) is not { } name)
            return BadName(item.Name);
        if (!item.Folder && item.Content is null && NewFileContent(Path.GetExtension(name)) is null)
            return new ActionReply(T($"I can't make a new {Path.GetExtension(name)} file: no program on this PC makes empty ones. Word, Excel, PowerPoint and text files work: \"create a text file called {Path.GetFileNameWithoutExtension(name)}\".",
                                     $"Не мога да създам нов {Path.GetExtension(name)} файл: никоя програма на този компютър не прави празни такива. Мога Word, Excel, PowerPoint и текстови файлове: „създай текстов файл {Path.GetFileNameWithoutExtension(name)}“."));
        List<string> places = [Environment.GetFolderPath(Environment.SpecialFolder.Desktop)]; // no place said: the desktop
        if (item.Where.Length > 0)
        {
            (places, ActionReply? nowhere) = await PlacesAsync(item.Where, ct);
            if (nowhere is not null) return nowhere;
        }
        FileChange Make(string place) => new(item.Folder ? FileOp.NewFolder : FileOp.NewFile, "", Path.Combine(place, name), Content: item.Content);
        return places.Count == 1 ? await ChangeAsync(Make(places[0]))
            : Which(T($"Several folders are called \"{item.Where}\". Which one should {name} go in?", $"Има няколко папки с име „{item.Where}“. В коя да сложа {name}?"), places, Make);
    }

    // The file or folder the words name: one goes straight to its change; several give a button each (each then shows its card).
    async Task<ActionReply?> PickAsync(string what, string? source, string verb, CancellationToken ct, Func<string, FileChange> change)
    {
        bool folders = source is null && FolderWords().IsMatch(what);
        (List<string> found, ActionReply? missing) = await FindAsync(what, source, folders, ct);
        if (missing is not null || found.Count == 0) return missing;
        if (found.Count == 1) return await ChangeAsync(change(found[0]));
        return Which(T($"Several match \"{what}\". Which one should I {verb}?", $"Намерих няколко за „{what}“. Кое да {verb}?"), found, path => change(path));
    }

    static ActionReply BadName(string typed) =>
        new(T($"\"{typed}\" can't be a name in Windows (no \\ / : * ? \" < > |). Try another one.",
              $"„{typed}“ не може да е име в Windows (без \\ / : * ? \" < > |). Опитай с друго."));

    // "Make a copy of CV.pdf called CV old" (in the same folder, or where it says): a copy with its own name, card and Undo.
    async Task<ActionReply?> NamedCopyAsync(CopyRequest copy, CancellationToken ct)
    {
        if (FilePlaces.CleanName(copy.NewName) is not { } name)
            return BadName(copy.NewName);
        string? place = null;
        if (copy.Where.Length > 0)
        {
            (List<string> places, ActionReply? nowhere) = await PlacesAsync(copy.Where, ct);
            if (nowhere is not null) return nowhere;
            if (places.Count > 1)
                return Which(T($"Several folders are called \"{copy.Where}\". Which one should the copy go in?", $"Има няколко папки с име „{copy.Where}“. В коя да сложа копието?"), places, path => copy with { Where = path });
            place = places[0];
        }
        return await PickAsync(copy.What, copy.Source, T("copy", "копирам"), ct, source =>
        {
            string extension = Path.GetExtension(source);
            string full = name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name : name + extension;
            return new FileChange(FileOp.CopyAs, source, Path.Combine(place ?? Path.GetDirectoryName(source) ?? "", full));
        });
    }

    // "Zip the daskalo folder" → daskalo.zip next to it; "unzip it" → a folder next to the .zip, named like it, or in
    // the place said ("unzip it to the desktop").
    async Task<ActionReply?> ZipAsync(ZipRequest zip, CancellationToken ct)
    {
        string? place = null;
        if (zip.Unzip && zip.Where.Length > 0)
        {
            (List<string> places, ActionReply? nowhere) = await PlacesAsync(zip.Where, ct);
            if (nowhere is not null) return nowhere;
            if (places.Count > 1)
                return Which(T($"Several folders are called \"{zip.Where}\". Which one should it be unzipped into?", $"Има няколко папки с име „{zip.Where}“. В коя да го разархивирам?"), places, path => zip with { Where = path });
            place = places[0];
        }
        return await PickAsync(zip.What, zip.Source, zip.Unzip ? T("unzip", "разархивирам") : T("zip", "компресирам"), ct, source =>
        {
            string folder = place ?? Path.GetDirectoryName(source.TrimEnd('\\')) ?? "";
            string name = Directory.Exists(source) ? Path.GetFileName(source.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(source);
            return zip.Unzip ? new FileChange(FileOp.Unzip, source, Path.Combine(folder, name))
                             : new FileChange(FileOp.Zip, source, Path.Combine(folder, name + ".zip"));
        });
    }

    // "Put a shortcut to Spotify on the desktop": a file or folder picked in the chat, a website, one of Windows' or the
    // user's saved folders, an installed app, or else a file or folder found by name. Websites get a .url, the rest a .lnk.
    async Task<ActionReply?> ShortcutAsync(LinkRequest shortcut, CancellationToken ct)
    {
        string? to = shortcut.Source, label = shortcut.Source is null ? null : Path.GetFileNameWithoutExtension(shortcut.Source.TrimEnd('\\'));
        if (to is null && (shortcut.What.Contains('.') || Sites.ContainsKey(shortcut.What.Trim())) && Address(shortcut.What) is { } site)
            (to, label) = (site, new Uri(site).Host.Replace("www.", ""));
        if (to is null && Folder(shortcut.What) is { } known) (to, label) = (known, Path.GetFileName(known.TrimEnd('\\')));
        if (to is null)
        {
            (IReadOnlyList<InstalledApp> apps, int score) = catalog.Find(shortcut.What);
            if (apps.Count > 1 && score >= 60)
                return new ActionReply(T($"Several apps match \"{shortcut.What}\". A shortcut to which one?", $"Няколко програми съвпадат с „{shortcut.What}“. Към коя да е прекият път?"))
                {
                    Options = [.. apps.Take(4).Select(app => new ActionOption(app.Name, shortcut with { What = app.Name, Source = AppLink(app) })), new ActionOption(T("Cancel", "Отказ"), null)],
                };
            if (apps.Count == 1 && score >= 60) (to, label) = (AppLink(apps[0]), apps[0].Name);
        }
        if (to is null)
        {
            bool folders = FolderWords().IsMatch(shortcut.What);
            (List<string> found, ActionReply? missing) = await FindAsync(shortcut.What, null, folders, ct);
            if (missing is not null || found.Count == 0) return missing;
            if (found.Count > 1) return Which(T($"Several match \"{shortcut.What}\". A shortcut to which one?", $"Намерих няколко за „{shortcut.What}“. Към кое да е прекият път?"), found, path => shortcut with { Source = path });
            (to, label) = (found[0], Path.GetFileNameWithoutExtension(found[0].TrimEnd('\\')));
        }

        string name = (FilePlaces.CleanName(label ?? "") ?? "Shortcut") + (to.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? ".url" : ".lnk");
        List<string> places = [Environment.GetFolderPath(Environment.SpecialFolder.Desktop)]; // no place said: the desktop
        if (shortcut.Where.Length > 0)
        {
            (places, ActionReply? nowhere) = await PlacesAsync(shortcut.Where, ct);
            if (nowhere is not null) return nowhere;
        }
        string pointsTo = to;
        return places.Count == 1 ? await ChangeAsync(new FileChange(FileOp.Shortcut, pointsTo, Path.Combine(places[0], name)))
            : Which(T($"Several folders are called \"{shortcut.Where}\". Which one should the shortcut go in?", $"Има няколко папки с име „{shortcut.Where}“. В коя да сложа прекия път?"), places,
                    place => new FileChange(FileOp.Shortcut, pointsTo, Path.Combine(place, name)));
    }

    // An app's own shortcut or program file, its Start menu shortcut (Office apps are listed by an ID), or else a
    // Store app through the Apps folder (like opening it does).
    static string AppLink(InstalledApp app) =>
        File.Exists(app.Id) ? app.Id : AppCatalog.StartMenuLink(app.Name) ?? $"shell:AppsFolder\\{app.Id}";

    // A .url is a small text file; a .lnk is made by Windows' own shortcut maker.
    static void MakeShortcut(string to, string file)
    {
        if (file.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
            stream.Write(System.Text.Encoding.UTF8.GetBytes($"[InternetShortcut]\r\nURL={to}\r\n"));
            return;
        }
        // A shortcut to a shortcut (an app's Start menu one) is a copy of it: same program, same icon.
        if (to.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(to, file, overwrite: false);
            return;
        }
        Type shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows' shortcut maker isn't available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(file);
            if (to.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                // shortcut: a Store app's shortcut opens it through Explorer, so it shows Explorer's icon.
                link.TargetPath = "explorer.exe";
                link.Arguments = to;
            }
            else
            {
                link.TargetPath = to;
            }
            link.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    async Task<ActionReply> ChangeAsync(FileChange change)
    {
        bool moving = change.Op is FileOp.Move or FileOp.Rename;
        bool reading = change.Op is FileOp.CopyAs or FileOp.Zip or FileOp.Unzip;
        bool folder = (moving || reading) && Directory.Exists(change.Source);
        if ((moving || reading) && !folder && !File.Exists(change.Source)) return new ActionReply(T("That isn't there anymore.", "Това вече го няма там."));
        if (change.Op == FileOp.Unzip && (folder || !change.Source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
            string notZip = Path.GetFileName(change.Source.TrimEnd('\\'));
            return new ActionReply(T($"{notZip} isn't a .zip file, so there's nothing to unzip.", $"{notZip} не е .zip файл, така че няма какво да разархивирам."));
        }
        // shortcut: copies with a new name are for files; folders can be zipped, or copied in File Explorer.
        if (change.Op == FileOp.CopyAs && folder) return new ActionReply(T("Copying whole folders isn't supported yet. Zip it, or copy it in File Explorer.", "Още не мога да копирам цели папки. Компресирай я или я копирай от File Explorer."));
        string? problem = (moving ? FilePlaces.SourceProblem(change.Source, dataFolder) : null) ?? FilePlaces.Problem(change.Target, dataFolder);
        if (problem is not null) return new ActionReply(T($"I can't do that: {problem}.", $"Не мога да го направя: {problem}."));
        string place = Path.GetDirectoryName(change.Target) ?? "";
        if (!Directory.Exists(place)) return Unplugged(place);
        if (change.Op == FileOp.Move && string.Equals(Path.GetDirectoryName(change.Source.TrimEnd('\\')), place, StringComparison.OrdinalIgnoreCase))
            return new ActionReply(T($"{Path.GetFileName(change.Source)} is already in {FolderLabel(place)}.", $"{Path.GetFileName(change.Source)} вече е {InFolder(place)}."));
        // shortcut: Windows only moves whole folders within one drive; copy-then-delete across drives if people ask for it.
        if (folder && moving && !string.Equals(Path.GetPathRoot(change.Source), Path.GetPathRoot(change.Target), StringComparison.OrdinalIgnoreCase))
            return new ActionReply(T("Moving a folder to another drive isn't supported yet. Copy it there in File Explorer instead.", "Още не мога да местя папка на друг диск. Копирай я там от File Explorer."));

        // A zip is checked before the card: Windows Security's scan, then the names inside. Programs in it get a card
        // even in automatic mode.
        string safety = "";
        bool careful = false;
        if (change.Op == FileOp.Unzip && !change.Confirmed)
        {
            string zipName = Path.GetFileName(change.Source);
            bool? threat = await DefenderFindsThreatAsync(change.Source);
            if (threat == true)
                return new ActionReply(T($"Windows Security found a threat in {zipName}, so I didn't unzip it. Don't open it; Windows Security can remove it (Virus & threat protection).",
                                         $"Сигурност в Windows откри заплаха в {zipName}, затова не го разархивирах. Не го отваряй; можеш да го премахнеш от Сигурност в Windows (Защита от вируси и заплахи)."));
            ZipSafety.Report report;
            try
            {
                report = await Task.Run(() => ZipSafety.Inspect(change.Source));
            }
            catch (InvalidDataException)
            {
                return new ActionReply(T($"{zipName} isn't a zip I can read: it may be broken, or only half downloaded.", $"Не мога да прочета {zipName} като zip: може да е повреден или изтеглен само наполовина."));
            }
            if (report.Danger is { } danger) return new ActionReply(T($"I didn't unzip {zipName}: {danger}.", $"Не разархивирах {zipName}: {danger}."));
            safety = ZipSafety.Describe(report, threat);
            careful = report.Careful;
        }

        string target = FilePlaces.Free(change.Target); // never over something that's already there
        string what = Describe(change.Op, change.Source, target);
        if (!change.Confirmed && (askBeforeFileChanges() || careful))
            return new ActionReply(what + "?" + (safety.Length > 0 ? "\n" + safety : ""))
            {
                Options = [new ActionOption(change.Op switch
                           {
                               FileOp.Move => T("Move it", "Премести го"), FileOp.Rename => T("Rename it", "Преименувай го"),
                               FileOp.CopyAs => T("Copy it", "Копирай го"), FileOp.Zip => T("Zip it", "Компресирай го"),
                               FileOp.Unzip => T("Unzip it", "Разархивирай го"), _ => T("Make it", "Създай го"),
                           }, change with { Confirmed = true }),
                           new ActionOption(T("Cancel", "Отказ"), null)],
            };

        try
        {
            await Task.Run(() => Do(change.Op, change.Source, target, folder, change.Content)); // a big file to a USB stick takes a while
        }
        catch (IOException ex) when (ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)) // in use, locked
        {
            return new ActionReply(T($"{Path.GetFileName(change.Source)} is open in another program. Close it there and try again.", $"{Path.GetFileName(change.Source)} е отворен в друга програма. Затвори го там и опитай пак."));
        }
        FileChangeEntry entry = changeLog.Add(change.Op, change.Source, target, DateTime.Now);
        DiagnosticLog.Info($"File change from the chat: {change.Op}");
        return new ActionReply(Done(change.Op, change.Source, target) + (safety.Length > 0 ? "\n" + safety : ""))
        {
            Files = [new FileHit(target, Directory.Exists(target) ? Directory.GetLastWriteTime(target) : File.GetLastWriteTime(target))],
            Options = [new ActionOption(T("Undo", "Отмени"), new UndoFileChange(entry.Id))],
        };
    }

    static void Do(FileOp op, string source, string target, bool folder, string? content = null)
    {
        switch (op)
        {
            case FileOp.Move or FileOp.Rename when folder:
                Directory.Move(source, target);
                break;
            case FileOp.Move or FileOp.Rename:
                File.Move(source, target, overwrite: false);
                break;
            case FileOp.NewFolder:
                Directory.CreateDirectory(target);
                break;
            case FileOp.CopyAs:
                File.Copy(source, target, overwrite: false);
                break;
            case FileOp.Zip when folder:
                ZipFile.CreateFromDirectory(source, target, CompressionLevel.Optimal, includeBaseDirectory: true);
                break;
            case FileOp.Zip:
                using (ZipArchive archive = ZipFile.Open(target, ZipArchiveMode.Create)) archive.CreateEntryFromFile(source, Path.GetFileName(source));
                break;
            case FileOp.Unzip:
                ZipFile.ExtractToDirectory(source, target); // .NET refuses entries that would land outside the folder
                MarkFromInternet(source, target);
                break;
            case FileOp.Shortcut:
                MakeShortcut(source, target);
                break;
            case FileOp.NewFile:
                // CreateNew: if something appeared there since, it fails instead of overwriting.
                using (var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                    stream.Write(content is null ? NewFileContent(Path.GetExtension(target)) ?? [] : System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(content)).ToArray());
                break;
        }
    }

    // Files from a downloaded zip keep the "came from the internet" mark, as File Explorer does, so Windows still warns
    // before running them.
    static void MarkFromInternet(string zip, string folder)
    {
        string mark;
        try
        {
            mark = File.ReadAllText(zip + ":Zone.Identifier");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // not downloaded (or on a drive that can't keep the mark): nothing to pass on
        }
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.WriteAllText(file + ":Zone.Identifier", mark);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DiagnosticLog.Error("Couldn't mark an unzipped file as from the internet", ex);
            }
        }
    }

    // Windows Security's own scanner, on this PC. True: it found a threat; false: nothing; null: it couldn't check
    // (turned off, another antivirus in charge, or over 2 minutes).
    static async Task<bool?> DefenderFindsThreatAsync(string path)
    {
        string scanner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        if (!File.Exists(scanner)) return null;
        var start = new ProcessStartInfo(scanner) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string argument in new[] { "-Scan", "-ScanType", "3", "-File", path, "-DisableRemediation" }) start.ArgumentList.Add(argument);
        Process? process = null;
        try
        {
            process = Process.Start(start);
            if (process is null) return null;
            _ = process.StandardOutput.ReadToEndAsync(); // read so a long report never blocks it
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode switch { 0 => false, 2 => true, _ => null }; // 2: threats found and left alone
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (ex is OperationCanceledException) try { process?.Kill(); } catch (InvalidOperationException) { }
            DiagnosticLog.Error("Windows Security couldn't scan a zip", ex);
            return null;
        }
        finally
        {
            process?.Dispose();
        }
    }

    async Task<ActionReply> UndoAsync(UndoFileChange undo)
    {
        if (changeLog.Find(undo.Id, DateTime.Now) is not { } entry)
            return new ActionReply(undo.Id is null ? T("There's nothing to undo: I haven't moved, renamed or made anything in the last 7 days.", "Няма какво да отменя: през последните 7 дни не преместих, не преименувах и не създадох нищо.")
                                                   : T("That was already undone, or it's more than 7 days old.", "Това вече е отменено или е отпреди повече от 7 дни."));
        string name = Path.GetFileName(entry.To.TrimEnd('\\'));
        string result;
        switch (entry.Op)
        {
            case FileOp.Move or FileOp.Rename:
                bool folder = Directory.Exists(entry.To);
                if (!folder && !File.Exists(entry.To)) return Forget(entry, T($"{name} isn't where I put it anymore, so there's nothing to put back.", $"{name} вече не е там, където го сложих, затова няма какво да върна."));
                if (File.Exists(entry.From) || Directory.Exists(entry.From))
                    return new ActionReply(T($"Something new is at {name}'s old place ({entry.From}), so I left it where it is.", $"На старото място на {name} ({entry.From}) вече има нещо друго, затова не го преместих."));
                if (!Directory.Exists(Path.GetDirectoryName(entry.From))) return Unplugged(Path.GetDirectoryName(entry.From) ?? "");
                await Task.Run(() => Do(entry.Op, entry.To, entry.From, folder));
                result = T($"Put back: {Path.GetFileName(entry.From)} is in {FolderLabel(Path.GetDirectoryName(entry.From) ?? "")} again.",
                           $"Върнах го: {Path.GetFileName(entry.From)} пак е {InFolder(Path.GetDirectoryName(entry.From) ?? "")}.");
                break;
            case FileOp.NewFolder:
                if (!Directory.Exists(entry.To)) return Forget(entry, FolderGone(name));
                if (Directory.EnumerateFileSystemEntries(entry.To).Any()) return new ActionReply(T($"{name} has things in it now, so I left it.", $"В {name} вече има неща, затова я оставих."));
                Directory.Delete(entry.To);
                result = T($"Removed the folder {name}.", $"Премахнах папката {name}.");
                break;
            case FileOp.Unzip:
                if (!Directory.Exists(entry.To)) return Forget(entry, FolderGone(name));
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(entry.To,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                result = T($"Moved the unzipped folder {name} to the Recycle Bin.", $"Преместих разархивираната папка {name} в кошчето.");
                break;
            default:
                if (!File.Exists(entry.To)) return Forget(entry, T($"{name} is already gone.", $"{name} вече го няма."));
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(entry.To,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                result = T($"Moved {name} to the Recycle Bin.", $"Преместих {name} в кошчето.");
                break;
        }
        changeLog.Remove(entry.Id, DateTime.Now);
        DiagnosticLog.Info($"Undid a file change: {entry.Op}");
        // Put back: its card, so "it" next means it where it is again ("rename it to Pesho" after Undo).
        string back = entry.From;
        bool there = entry.Op is FileOp.Move or FileOp.Rename && (File.Exists(back) || Directory.Exists(back));
        return new ActionReply(result)
        {
            Files = there ? [new FileHit(back, Directory.Exists(back) ? Directory.GetLastWriteTime(back) : File.GetLastWriteTime(back))] : [],
        };
    }

    ActionReply Forget(FileChangeEntry entry, string text)
    {
        changeLog.Remove(entry.Id, DateTime.Now);
        return new ActionReply(text);
    }

    static ActionReply Unplugged(string folder) =>
        new(T($"{folder} isn't there anymore (a drive may have been unplugged).", $"{folder} вече го няма (може някой диск да е изваден)."));

    static string FolderGone(string name) => T($"The folder {name} is already gone.", $"Папката {name} вече я няма.");

    // "на работния плот", "в „Документи“": the folder as it follows a verb in Bulgarian. Windows' own folders by the names it shows.
    static string InFolder(string folder)
    {
        if (FolderLabel(folder) == "Desktop") return "на работния плот";
        string name = BulgarianName(folder);
        return (name.Length > 0 && "вфВФvfVF".Contains(name[0]) ? "във" : "в") + $" „{name}“";
    }

    static string FromFolder(string folder) => FolderLabel(folder) == "Desktop" ? "от работния плот" : $"от „{BulgarianName(folder)}“";

    static string BulgarianName(string folder) => FolderLabel(folder) switch
    {
        "Documents" => "Документи", "Downloads" => "Изтегляния", "Pictures" => "Картини",
        "Music" => "Музика", "Videos" => "Видеоклипове", string label => label,
    };

    static string Describe(FileOp op, string source, string target) => Bulgarian ? DescribeInBulgarian(op, source, target) : op switch
    {
        FileOp.Move => $"Move {Path.GetFileName(source.TrimEnd('\\'))} from {FolderLabel(Path.GetDirectoryName(source.TrimEnd('\\')) ?? "")} to {FolderLabel(Path.GetDirectoryName(target) ?? "")}"
                       + (Path.GetFileName(target) == Path.GetFileName(source.TrimEnd('\\')) ? "" : $" as {Path.GetFileName(target)} (one with that name is already there)"),
        FileOp.Rename => $"Rename {Path.GetFileName(source.TrimEnd('\\'))} to {Path.GetFileName(target)}",
        FileOp.NewFolder => $"Make a new folder, {Path.GetFileName(target)}, in {FolderLabel(Path.GetDirectoryName(target) ?? "")}",
        FileOp.CopyAs => $"Copy {Path.GetFileName(source)} as {Path.GetFileName(target)} in {FolderLabel(Path.GetDirectoryName(target) ?? "")}",
        FileOp.Zip => $"Zip {Path.GetFileName(source.TrimEnd('\\'))} into {Path.GetFileName(target)}",
        FileOp.Unzip => $"Unzip {Path.GetFileName(source)} into a new folder, {Path.GetFileName(target)}, in {FolderLabel(Path.GetDirectoryName(target) ?? "")}",
        FileOp.Shortcut => $"Put a shortcut, {Path.GetFileNameWithoutExtension(target)}, in {FolderLabel(Path.GetDirectoryName(target) ?? "")}",
        _ => $"Make a new file, {Path.GetFileName(target)}, in {FolderLabel(Path.GetDirectoryName(target) ?? "")}",
    };

    static string DescribeInBulgarian(FileOp op, string source, string target)
    {
        string name = Path.GetFileName(source.TrimEnd('\\')), made = Path.GetFileName(target);
        string into = InFolder(Path.GetDirectoryName(target) ?? "");
        return op switch
        {
            FileOp.Move => $"Да преместя ли {name} {FromFolder(Path.GetDirectoryName(source.TrimEnd('\\')) ?? "")} {into}"
                           + (made == name ? "" : $" като {made} (там вече има нещо с това име)"),
            FileOp.Rename => $"Да преименувам ли {name} на {made}",
            FileOp.NewFolder => $"Да създам ли нова папка {made} {into}",
            FileOp.CopyAs => $"Да копирам ли {name} като {made} {into}",
            FileOp.Zip => $"Да компресирам ли {name} в {made}",
            FileOp.Unzip => $"Да разархивирам ли {name} в нова папка {made} {into}",
            FileOp.Shortcut => $"Да сложа ли пряк път {Path.GetFileNameWithoutExtension(target)} {into}",
            _ => $"Да създам ли нов файл {made} {into}",
        };
    }

    static string DoneInBulgarian(FileOp op, string source, string target)
    {
        string name = Path.GetFileName(source.TrimEnd('\\')), made = Path.GetFileName(target);
        string into = InFolder(Path.GetDirectoryName(target) ?? "");
        return op switch
        {
            FileOp.Move => $"Преместих {made} {into}.",
            FileOp.Rename => $"Преименувах {name} на {made}.",
            FileOp.NewFolder => $"Създадох папката {made} {into}.",
            FileOp.CopyAs => $"Направих копие, {made}, {into}.",
            FileOp.Zip => $"Компресирах го: {made} е {into}.",
            FileOp.Unzip => $"Разархивирах го в {made}, {into}.",
            FileOp.Shortcut => $"Сложих пряк път {Path.GetFileNameWithoutExtension(target)} {into}.",
            _ => $"Създадох {made} {into}.",
        };
    }

    static string Done(FileOp op, string source, string target) => Bulgarian ? DoneInBulgarian(op, source, target) : op switch
    {
        FileOp.Move => $"Moved {Path.GetFileName(target)} to {FolderLabel(Path.GetDirectoryName(target) ?? "")}.",
        FileOp.Rename => $"Renamed {Path.GetFileName(source.TrimEnd('\\'))} to {Path.GetFileName(target)}.",
        FileOp.NewFolder => $"Made the folder {Path.GetFileName(target)} in {FolderLabel(Path.GetDirectoryName(target) ?? "")}.",
        FileOp.CopyAs => $"Made a copy, {Path.GetFileName(target)}, in {FolderLabel(Path.GetDirectoryName(target) ?? "")}.",
        FileOp.Zip => $"Zipped it: {Path.GetFileName(target)} is in {FolderLabel(Path.GetDirectoryName(target) ?? "")}.",
        FileOp.Unzip => $"Unzipped it into {Path.GetFileName(target)}, in {FolderLabel(Path.GetDirectoryName(target) ?? "")}.",
        FileOp.Shortcut => $"Put a shortcut, {Path.GetFileNameWithoutExtension(target)}, in {FolderLabel(Path.GetDirectoryName(target) ?? "")}.",
        _ => $"Made {Path.GetFileName(target)} in {FolderLabel(Path.GetDirectoryName(target) ?? "")}.",
    };

    /// <summary>
    /// What a new file of this type starts as: empty for text, or what Windows' own "New" menu uses (Office's empty
    /// document, when Office is installed). Null when nothing on this PC makes that type.
    /// </summary>
    static byte[]? NewFileContent(string extension)
    {
        if (extension.ToLowerInvariant() is ".txt" or ".md" or ".csv" or ".json") return [];
        // The app's own empty Word, Excel and PowerPoint files: they open in Office, LibreOffice or anything else, and
        // need nothing installed (Office's own "New" makes an empty .docx that only Word can open).
        if (extension.ToLowerInvariant() is ".docx" or ".xlsx" or ".pptx"
            && typeof(WindowsActions).Assembly.GetManifestResourceStream("blank" + extension.ToLowerInvariant()) is { } blank)
        {
            using (blank)
            {
                using var bytes = new MemoryStream();
                blank.CopyTo(bytes);
                return bytes.ToArray();
            }
        }
        try
        {
            using RegistryKey? type = Registry.ClassesRoot.OpenSubKey(extension);
            string? program = type?.GetValue("") as string;
            using RegistryKey? shellNew = (program is null ? null : type?.OpenSubKey(program + @"\ShellNew")) ?? type?.OpenSubKey("ShellNew");
            if (shellNew is null) return null;
            if (shellNew.GetValue("NullFile") is not null) return [];
            if (shellNew.GetValue("Data") is byte[] data) return data;
            if (shellNew.GetValue("FileName") is string template)
            {
                string path = Path.IsPathRooted(template) ? template
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew", template);
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            return null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\p{L})(?:folder|папка|папката)(?!\p{L})", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex FolderWords();

    // Words that point at something instead of naming it.
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:it|that|this|them|(?:that|this|the)\s+(?:one|file|folder|document))$|^(?:го|я|ги|него|нея|това|файла|папката|документа)$",
                                                   System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Pronoun();
}
