using System.Text.Json;
using System.Text.RegularExpressions;
using Assistant.Core.Diagnostics;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.Core.Actions;

/// <summary>A change the assistant made: what was where (From; "" for new items), and where it is now (To).</summary>
public sealed record FileChangeEntry(string Id, DateTime At, FileOp Op, string From, string To);

/// <summary>
/// What the assistant moved, renamed or made, kept for 7 days in file-changes.json (in the data folder, on this
/// computer only), so each one can be undone, also after a restart.
/// </summary>
public sealed class FileChangeLog(string file)
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    public FileChangeEntry Add(FileOp op, string from, string to, DateTime now)
    {
        List<FileChangeEntry> entries = Load(now);
        var entry = new FileChangeEntry(Guid.NewGuid().ToString("N")[..10], now, op, from, to);
        entries.Add(entry);
        Save(entries);
        return entry;
    }

    /// <summary>That change, or (no id) the latest one; null when there's none from the last 7 days.</summary>
    public FileChangeEntry? Find(string? id, DateTime now)
    {
        List<FileChangeEntry> entries = Load(now);
        return id is null ? entries.LastOrDefault() : entries.Find(entry => entry.Id == id);
    }

    public void Remove(string id, DateTime now)
    {
        List<FileChangeEntry> entries = Load(now);
        entries.RemoveAll(entry => entry.Id == id);
        Save(entries);
    }

    List<FileChangeEntry> Load(DateTime now)
    {
        try
        {
            if (!File.Exists(file)) return [];
            List<FileChangeEntry> entries = JsonSerializer.Deserialize<List<FileChangeEntry>>(File.ReadAllText(file)) ?? [];
            return entries.Where(entry => now - entry.At < KeepFor).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            DiagnosticLog.Error("Could not read the list of file changes", ex);
            return [];
        }
    }

    // A change that can't be written down is still done: only its Undo is lost, and that's logged.
    void Save(List<FileChangeEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(entries));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Could not save the list of file changes", ex);
        }
    }
}

/// <summary>
/// Where the assistant may move, rename and make things: the user's own folders on the Windows drive, and other drives
/// (USB sticks, D:). Never Windows, programs, AppData, the assistant's own folders, hidden or system folders; never a
/// whole drive or the user's main folders themselves (Desktop, Documents…), which programs rely on.
/// </summary>
public static class FilePlaces
{
    static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly string SystemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";

    static IEnumerable<string> Denied(string dataFolder) =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Path.Combine(Profile, "AppData"),
        AppContext.BaseDirectory,
        dataFolder,
    ];

    static IEnumerable<string> MainFolders =>
    [
        Profile,
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Path.Combine(Profile, "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        Path.Combine(Profile, "OneDrive"),
    ];

    /// <summary>Why something may not be put or made at this path ("it's a folder Windows… uses"); null when it may.</summary>
    public static string? Problem(string path, string dataFolder) => Problem(path, Profile, SystemRoot, Denied(dataFolder));

    /// <summary>Why this may not be moved or renamed: everything <see cref="Problem(string,string)"/> says, plus drives and main folders.</summary>
    public static string? SourceProblem(string path, string dataFolder) => SourceProblem(path, Profile, SystemRoot, Denied(dataFolder), MainFolders);

    public static string? Problem(string path, string profile, string systemRoot, IEnumerable<string> denied)
    {
        if (!Path.IsPathFullyQualified(path)) return T("that isn't a full path", "това не е пълен път");
        string full = Path.GetFullPath(path).TrimEnd('\\');
        if (denied.Any(folder => Under(full, folder))) return T("it's in a folder Windows, a program or the assistant itself uses", "намира се в папка, която се ползва от Windows, от програма или от самия асистент");
        if (full.Split('\\').Skip(1).Any(part => part.StartsWith('.') || part.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
                                                 || part.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)))
            return T("it's a hidden or system folder", "това е скрита или системна папка");
        if (Under(full, systemRoot) && !Under(full, profile)) return T("on the Windows drive, only your own folders can be changed", "на диска с Windows могат да се променят само твоите папки");
        return null;
    }

    public static string? SourceProblem(string path, string profile, string systemRoot, IEnumerable<string> denied, IEnumerable<string> mainFolders)
    {
        if (Problem(path, profile, systemRoot, denied) is { } problem) return problem;
        string full = Path.GetFullPath(path).TrimEnd('\\');
        if (Path.GetPathRoot(full + "\\")?.TrimEnd('\\').Equals(full, StringComparison.OrdinalIgnoreCase) == true) return T("it's a whole drive", "това е цял диск");
        if (mainFolders.Any(folder => folder.Length > 0 && full.Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            return T("it's one of your main folders (Desktop, Documents…), which programs rely on", "това е една от основните ти папки (работен плот, „Документи“…), на които програмите разчитат");
        return null;
    }

    static bool Under(string full, string folder)
    {
        string root = folder.TrimEnd('\\');
        return root.Length > 0 && (full.Equals(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// "the latest file I've downloaded", "my last download", "последния изтеглен файл": the newest file in Downloads,
    /// for when the name is forgotten.
    /// </summary>
    public static bool IsLatestDownload(string what) => LatestDownload.IsMatch(what.Trim().TrimEnd('.', '!', '?'));

    static readonly Regex LatestDownload = new(
        @"^(?:my\s+|the\s+)?(?:latest|last|newest|most\s+recent)\s+(?:download|downloaded\s+(?:file|thing)|(?:file|thing|one)\s+(?:(?:that|which)\s+)?(?:i(?:['’]ve|\s+have)?\s+)?(?:just\s+)?downloaded)$"
        + @"|^(?:последни(?:я|ят)|най-новия|най-новият)\s+(?:изтеглен|свален)\s+файл$"
        + @"|^(?:последни(?:я|ят)|най-новия|най-новият)\s+файл,?\s+(?:който|дето)\s+(?:съм\s+)?(?:изтеглих|свалих|изтеглил|свалил)$"
        + @"|^(?:последното|най-новото)(?:\s+(?:изтеглено|свалено)|,?\s+(?:което|дето)\s+(?:съм\s+)?(?:изтеглих|свалих|изтеглил|свалил))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A file or folder name as typed, cleaned up; null when Windows can't use it (\ / : * ? " &lt; &gt; |, CON, too long).</summary>
    public static string? CleanName(string typed)
    {
        string name = typed.Trim().Trim('"', '\'', '„', '“', '”').Trim().TrimEnd('.', ' ');
        if (name.Length is 0 or > 120 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0)
            return null;
        string stem = name.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]))
            ? null : name;
    }

    /// <summary>The path itself if nothing is there yet, otherwise "name (2).ext", "name (3).ext"…, like Windows: nothing is ever overwritten.</summary>
    public static string Free(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        string folder = Path.GetDirectoryName(path) ?? "", name = Path.GetFileNameWithoutExtension(path), extension = Path.GetExtension(path);
        if (Directory.Exists(path)) (name, extension) = (Path.GetFileName(path), ""); // "v1.2" is a folder's whole name
        for (int n = 2; ; n++)
        {
            string next = Path.Combine(folder, $"{name} ({n}){extension}");
            if (!File.Exists(next) && !Directory.Exists(next)) return next;
        }
    }
}
