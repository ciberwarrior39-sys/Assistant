using System.IO.Compression;
using Assistant.Core.Understanding;

namespace Assistant.Core.Actions;

/// <summary>
/// What a zip holds, from its list of names and sizes (nothing is unpacked to look): a reason not to unzip it at all,
/// and the programs in it to be careful with. Windows Security's scan is the app's part; this is the part that needs
/// no scanner.
/// </summary>
public static class ZipSafety
{
    /// <summary>Danger: why it shouldn't be unzipped (null when it may). Programs and Disguised: names to warn about.</summary>
    public sealed record Report(string? Danger, IReadOnlyList<string> Programs, IReadOnlyList<string> Disguised)
    {
        /// <summary>Something in it runs when opened: worth a card even when file changes don't ask first.</summary>
        public bool Careful => Programs.Count + Disguised.Count > 0;
    }

    const long Gb = 1024L * 1024 * 1024;

    /// <summary>Throws InvalidDataException when it isn't a zip that can be read.</summary>
    public static Report Inspect(string zip)
    {
        using ZipArchive archive = ZipFile.OpenRead(zip);
        return Inspect(archive.Entries.Select(entry => (entry.FullName, entry.Length, entry.CompressedLength)));
    }

    public static Report Inspect(IEnumerable<(string Name, long Size, long Packed)> entries)
    {
        long size = 0, packed = 0;
        var programs = new List<string>();
        var disguised = new List<string>();
        foreach ((string name, long entrySize, long entryPacked) in entries)
        {
            string path = name.Replace('\\', '/');
            if (path.StartsWith('/') || path.Contains(':') || path.Split('/').Contains(".."))
                return new Report("it has files that would land outside its folder, a trick harmful zips use", [], []);
            size += entrySize;
            packed += entryPacked;
            string file = Path.GetFileName(path);
            if (file.Length > 0 && FileFollowUps.Runs(file)) (Disguise(file) ? disguised : programs).Add(file);
        }
        // A "zip bomb": a small file that unpacks into enough to fill the disk.
        if (size > 10 * Gb || (size > Gb && size > 100 * Math.Max(packed, 1)))
            return new Report($"it would unpack to {size / (double)Gb:0.#} GB from {Math.Max(packed, 1) / (1024.0 * 1024):0.#} MB, a trick (a \"zip bomb\") that fills the disk", [], []);
        return new Report(null, programs, disguised);
    }

    /// <summary>
    /// The lines for the card: what Windows Security said (threat false: nothing found; null: it couldn't check), then
    /// the programs to be careful with.
    /// </summary>
    public static string Describe(Report report, bool? threat)
    {
        var lines = new List<string>
        {
            threat == false ? "Windows Security checked it: nothing found."
                            : "Windows Security couldn't check it (it may be turned off), so I only looked at the names inside.",
        };
        if (report.Disguised.Count > 0)
            lines.Add($"Warning: {Names(report.Disguised)} {(report.Disguised.Count == 1 ? "looks like a document but is a program" : "look like documents but are programs")}. Don't open {(report.Disguised.Count == 1 ? "it" : "them")}.");
        if (report.Programs.Count > 0)
            lines.Add($"It has {(report.Programs.Count == 1 ? "a program or script" : $"{report.Programs.Count} programs or scripts")} ({Names(report.Programs)}). Only run {(report.Programs.Count == 1 ? "it" : "them")} if you trust where the zip came from.");
        return string.Join("\n", lines);
    }

    static string Names(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : "");

    // "invoice.pdf.exe", "photo.jpg   .scr": a program dressed up as a document or picture.
    static bool Disguise(string file) =>
        Path.GetExtension(Path.GetFileNameWithoutExtension(file)).Trim().ToLowerInvariant() is
            ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".rtf" or ".jpg" or ".jpeg"
            or ".png" or ".gif" or ".bmp" or ".mp3" or ".mp4" or ".avi" or ".mov" or ".zip" or ".rar" or ".csv";
}
