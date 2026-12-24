using static Assistant.Core.ReplyLanguage;

namespace Assistant.Core.Search;

/// <summary>
/// What a found file or folder is, in a line, from the disk: "a C# project (daskalo.csproj) with 12 files", "a plain
/// folder with 3 files, like Proba.accdb", "an Access database, 1.2 MB". For "which one is just a folder?" after a
/// search. Only names and counts are read, never what is inside the files, and none of it leaves the computer.
/// </summary>
public static class FileDescriber
{
    /// <summary>One item: the line, and whether it is a plain folder (no project or repository in it).</summary>
    /// English: the same words in English for a project or repository, which follow-ups ("the unity one") match against.
    public sealed record Description(string Text, bool PlainFolder, string English = "");

    const int MaxEntries = 5000; // enough to count a normal folder; a huge one is "over 5000 items"

    static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// The whole list, numbered like the cards ("1. …"), with a first line that answers "which one is just a folder?"
    /// when <paramref name="plainAsked"/>.
    /// </summary>
    public static string DescribeList(IReadOnlyList<FileHit> hits, bool plainAsked)
    {
        List<Description> described = hits.Select(Describe).ToList();
        var lines = new List<string>();
        if (plainAsked)
        {
            List<int> plain = described.Select((item, index) => (item, index)).Where(pair => pair.item.PlainFolder).Select(pair => pair.index + 1).ToList();
            lines.Add(plain.Count switch
            {
                0 => T("None of them is just a plain folder:", "Нито едно от тях не е обикновена папка:"),
                _ when plain.Count == hits.Count => hits.Count == 1 ? T("It's just a plain folder:", "Това е просто обикновена папка:")
                                                                    : T("All of them are plain folders:", "Всичките са обикновени папки:"),
                1 => T($"Number {plain[0]} is just a plain folder:", $"Номер {plain[0]} е просто обикновена папка:"),
                _ => T($"Numbers {string.Join(" and ", plain)} are just plain folders:", $"Номера {string.Join(" и ", plain)} са просто обикновени папки:"),
            });
        }
        else
        {
            lines.Add(hits.Count == 1 ? T("Here's what it is:", "Ето какво е:") : T("Here's what each one is:", "Ето какво е всяко:"));
        }

        for (int i = 0; i < hits.Count; i++)
            lines.Add($"{i + 1}. {Name(hits[i])} ({Where(hits[i])}): {described[i].Text}.");
        return string.Join("\n", lines);
    }

    public static Description Describe(FileHit hit)
    {
        try
        {
            if (Directory.Exists(hit.FullPath)) return DescribeFolder(hit.FullPath);
            if (File.Exists(hit.FullPath)) return new Description(DescribeFile(hit.FullPath), false);
            return new Description(T("isn't there anymore", "вече не е там"), false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new Description(T("I couldn't look inside it", "не успях да надникна вътре"), false);
        }
    }

    static Description DescribeFolder(string path)
    {
        var fileNames = new List<string>();
        var folderNames = new List<string>();
        int seen = 0;
        foreach (string entry in Directory.EnumerateFileSystemEntries(path))
        {
            if (++seen > MaxEntries) break;
            if (Directory.Exists(entry)) folderNames.Add(Path.GetFileName(entry));
            else fileNames.Add(Path.GetFileName(entry));
        }

        string contents = seen > MaxEntries ? T($"over {MaxEntries} items", $"над {MaxEntries} елемента") : Contents(fileNames.Count, folderNames.Count);
        if (seen == 0) return new Description(T("an empty folder", "празна папка"), true);

        bool Has(string name) => fileNames.Contains(name, StringComparer.OrdinalIgnoreCase);
        bool HasFolder(string name) => folderNames.Contains(name, StringComparer.OrdinalIgnoreCase);
        string? With(string extension) => fileNames.FirstOrDefault(name => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

        (string English, string Bulgarian)? kind =
            With(".sln") is { } solution ? ($"a Visual Studio solution ({solution})", $"Visual Studio solution ({solution})")
            : With(".csproj") is { } csharp ? ($"a C# project ({csharp})", $"C# проект ({csharp})")
            : With(".vcxproj") is { } cpp ? ($"a C++ project ({cpp})", $"C++ проект ({cpp})")
            : With(".fsproj") is { } fsharp ? ($"an F# project ({fsharp})", $"F# проект ({fsharp})")
            : With(".vbproj") is { } vb ? ($"a Visual Basic project ({vb})", $"Visual Basic проект ({vb})")
            : HasFolder("Assets") && HasFolder("ProjectSettings") ? ("a Unity project", "Unity проект")
            : Has("package.json") ? ("a Node.js project", "Node.js проект")
            : Has("pyproject.toml") || Has("requirements.txt") || Has("setup.py") ? ("a Python project", "Python проект")
            : Has("pom.xml") || Has("build.gradle") || Has("build.gradle.kts") ? ("a Java project", "Java проект")
            : Has("Cargo.toml") ? ("a Rust project", "Rust проект")
            : Has("go.mod") ? ("a Go project", "Go проект")
            : null;
        bool git = HasFolder(".git");

        if (kind is var (english, bulgarian))
        {
            string matched = english + (git ? " in a Git repository" : "");
            return new Description($"{T(matched, bulgarian + (git ? " в Git хранилище" : ""))}, {contents}", false, matched);
        }
        if (git)
            return new Description($"{T("a Git repository", "Git хранилище")}, {contents}", false, "a Git repository");

        // A plain folder: a couple of its files by name, so the user can tell which one it is.
        string examples = fileNames.Count == 0 ? "" : $", {T("like", "например")} {string.Join(T(" and ", " и "), fileNames.Take(2))}";
        return new Description($"{T("a plain folder with", "обикновена папка с")} {contents}{examples}", true);
    }

    static string Contents(int files, int folders) => (files, folders) switch
    {
        (_, 0) => Files(files),
        (0, _) => Folders(folders),
        _ => $"{Files(files)}{T(" and ", " и ")}{Folders(folders)}",
    };

    static string Files(int count) => T(Plural(count, "file"), count == 1 ? "1 файл" : $"{count} файла");

    static string Folders(int count) => T(Plural(count, "folder"), count == 1 ? "1 папка" : $"{count} папки");

    static string Plural(int count, string word) => count == 1 ? $"1 {word}" : $"{count} {word}s";

    static string DescribeFile(string path)
    {
        string extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        string kind = Kinds.TryGetValue(extension, out (string English, string Bulgarian) known) ? T(known.English, known.Bulgarian)
                    : extension.Length == 0 ? T("a file with no type", "файл без разширение") : T($"a .{extension} file", $".{extension} файл");
        return $"{kind}, {Size(new FileInfo(path).Length)}";
    }

    static string Size(long bytes) => bytes switch
    {
        < 1024 => T($"{bytes} bytes", bytes == 1 ? "1 байт" : $"{bytes} байта"),
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} {T("KB", "КБ")}",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} {T("MB", "МБ")}",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} {T("GB", "ГБ")}",
    };

    static readonly Dictionary<string, (string, string)> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accdb"] = ("an Access database", "база данни на Access"), ["mdb"] = ("an Access database", "база данни на Access"),
        ["doc"] = ("a Word document", "документ на Word"), ["docx"] = ("a Word document", "документ на Word"), ["odt"] = ("a text document", "текстов документ"), ["rtf"] = ("a text document", "текстов документ"),
        ["xls"] = ("an Excel workbook", "таблица на Excel"), ["xlsx"] = ("an Excel workbook", "таблица на Excel"), ["csv"] = ("a table (CSV)", "таблица (CSV)"),
        ["ppt"] = ("a PowerPoint presentation", "презентация на PowerPoint"), ["pptx"] = ("a PowerPoint presentation", "презентация на PowerPoint"),
        ["pdf"] = ("a PDF", "PDF"), ["txt"] = ("a text file", "текстов файл"), ["md"] = ("a text file (Markdown)", "текстов файл (Markdown)"),
        ["png"] = ("an image", "изображение"), ["jpg"] = ("an image", "изображение"), ["jpeg"] = ("an image", "изображение"), ["gif"] = ("an image", "изображение"), ["webp"] = ("an image", "изображение"), ["heic"] = ("a photo", "снимка"),
        ["mp3"] = ("a song or audio file", "песен или аудио файл"), ["wav"] = ("an audio file", "аудио файл"), ["flac"] = ("an audio file", "аудио файл"), ["m4a"] = ("an audio file", "аудио файл"),
        ["mp4"] = ("a video", "видео"), ["mkv"] = ("a video", "видео"), ["mov"] = ("a video", "видео"), ["avi"] = ("a video", "видео"),
        ["zip"] = ("a zip archive", "zip архив"), ["rar"] = ("a RAR archive", "RAR архив"), ["7z"] = ("a 7-Zip archive", "7-Zip архив"),
        ["exe"] = ("a program", "програма"), ["msi"] = ("an installer", "инсталатор"), ["lnk"] = ("a shortcut", "пряк път"),
        ["sln"] = ("a Visual Studio solution file", "solution файл на Visual Studio"), ["csproj"] = ("a C# project file", "проектен файл на C#"), ["cs"] = ("C# code", "код на C#"), ["py"] = ("Python code", "код на Python"),
        ["js"] = ("JavaScript code", "код на JavaScript"), ["html"] = ("a web page", "уеб страница"), ["json"] = ("a JSON file", "JSON файл"), ["unity"] = ("a Unity scene", "Unity сцена"),
    };

    /// <summary>
    /// A button's label for one of several: its name, and where it is when another in the list has the same name
    /// ("daskalo (Desktop)", "daskalo (…\repos\daskalo)").
    /// </summary>
    public static string Label(FileHit hit, IReadOnlyList<FileHit> all)
    {
        string name = Name(hit);
        if (all.Count(other => Name(other).Equals(name, StringComparison.OrdinalIgnoreCase)) < 2) return name;
        string[] folders = Where(hit).Split('\\', StringSplitOptions.RemoveEmptyEntries);
        string place = folders.Length <= 2 ? string.Join("\\", folders) : "…\\" + string.Join("\\", folders[^2..]);
        return $"{name} ({place})";
    }

    static string Name(FileHit hit) => Path.GetFileName(hit.FullPath.TrimEnd('\\')) is { Length: > 0 } name ? name : hit.FullPath;

    // Where it is, short: "Desktop", "source\repos\daskalo"; outside the user's folder, the full folder path.
    static string Where(FileHit hit)
    {
        string folder = Path.GetDirectoryName(hit.FullPath.TrimEnd('\\')) ?? hit.FullPath;
        if (folder.StartsWith(UserProfile + "\\", StringComparison.OrdinalIgnoreCase)) return folder[(UserProfile.Length + 1)..];
        return folder.Equals(UserProfile, StringComparison.OrdinalIgnoreCase) ? T("your user folder", "потребителската ти папка") : folder;
    }
}
