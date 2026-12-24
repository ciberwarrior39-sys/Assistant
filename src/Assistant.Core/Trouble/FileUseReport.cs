using Assistant.Core.Actions;

namespace Assistant.Core.Trouble;

/// <summary>A program that has the file open. App: it has a window, so it can be asked to close.</summary>
public enum HolderKind { App, Background, Service, Explorer, Windows }

/// <summary>Name is what people call it; HandsOff: never offered to close.</summary>
public sealed record FileHolder(string Name, string ProcessName, HolderKind Kind, bool HandsOff = false);

/// <summary>Whose place a path is in: anything but Ordinary is best left alone.</summary>
public enum FilePlace { Ordinary, Windows, Program, OtherUser }

public enum PathState { Found, Gone, DriveMissing }

/// <summary>
/// What was read about a file or folder that won't delete, move or rename. Holders is null when Windows didn't say;
/// Busy: opening it was refused because something has it open; FilesChecked: for a folder, how many of its files were asked about.
/// </summary>
public sealed record FileFacts(string Name)
{
    public PathState State { get; init; }
    public bool IsFolder { get; init; }
    public bool GameMode { get; init; }
    public IReadOnlyList<FileHolder>? Holders { get; init; } = [];
    public bool Busy { get; init; }
    public bool ReadOnly { get; init; }
    public bool NoPermission { get; init; }
    public bool Synced { get; init; }
    public bool WriteProtected { get; init; }
    public FilePlace Place { get; init; }
    public int FilesChecked { get; init; }
    public bool MoreFiles { get; init; }
}

/// <summary>Why a file won't delete, move or rename, in plain words.</summary>
public static class FileUseReport
{
    const int CloseButtons = 3;

    /// <summary>Windows' own folder, a program's folder or another user's folder. Plain text comparison of Windows paths.</summary>
    public static FilePlace PlaceOf(string path, string windows, IReadOnlyList<string> programFolders, string userProfile)
    {
        static bool Under(string path, string folder) =>
            folder.Length > 0 && (path + "\\").StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        if (Under(path, windows)) return FilePlace.Windows;
        if (programFolders.Any(folder => Under(path, folder))) return FilePlace.Program;
        int slash = userProfile.TrimEnd('\\').LastIndexOf('\\');
        if (slash < 0) return FilePlace.Ordinary;
        string users = userProfile[..slash];
        return Under(path, users) && path.TrimEnd('\\').Length > users.Length && !Under(path, userProfile) && !Under(path, users + @"\Public")
            ? FilePlace.OtherUser
            : FilePlace.Ordinary;
    }

    public static ActionReply Reply(FileFacts file, bool bg)
    {
        string name = bg ? $"„{file.Name}“" : $"\"{file.Name}\"";
        if (file.State == PathState.DriveMissing)
            return new ActionReply(bg
                ? $"Дискът, на който беше {name}, го няма. Ако е флашка или външен диск, включи го отново и пробвай пак."
                : $"The drive {name} was on isn't there. If it's a USB stick or external drive, plug it in again and try once more.");
        if (file.State == PathState.Gone)
            return new ActionReply(bg
                ? $"{name} вече не е там. Може да е изтрит, преместен или преименуван. Натисни F5 в папката, за да се опресни."
                : $"{name} isn't there anymore. It may have been deleted, moved or renamed. Press F5 in the folder to refresh it.");

        var lines = new List<string>();
        var options = new List<ActionOption>();
        bool leaveIt = file.Place != FilePlace.Ordinary;

        if (file.WriteProtected)
            lines.Add(bg
                ? "Дискът е защитен от запис: от него нищо не може да се трие или мени. Виж дали флашката или картата има малко ключе за заключване."
                : "The drive is write-protected: nothing on it can be deleted or changed. Check whether the USB stick or card has a small lock switch.");
        if (leaveIt)
            lines.Add(file.Place switch
            {
                FilePlace.Windows => bg ? $"{name} е в папката на Windows. По-добре не го пипай: Windows може да спре да работи."
                                        : $"{name} is in Windows' own folder. Better leave it alone: Windows could stop working.",
                FilePlace.Program => bg ? $"{name} е в папка на програма. По-добре не го пипай. Ако не ти трябва програмата, деинсталирай я от „Настройки“ > „Приложения“."
                                        : $"{name} is in a program's folder. Better leave it alone. If you don't need the program, uninstall it in Settings > Apps.",
                _ => bg ? $"{name} е в папката на друг потребител на този компютър. По-добре го остави или попитай него."
                        : $"{name} is in another user's folder on this PC. Better leave it, or ask them.",
            });
        else if (file.NoPermission)
            lines.Add(bg
                ? $"Нямаш право да триеш или местиш {name}. Може да е на друг потребител. Помоли човека, който се грижи за компютъра."
                : $"You don't have permission to delete or move {name}. It may belong to another user. Ask whoever looks after this PC.");

        bool held = false;
        if (file.GameMode)
            lines.Add(bg
                ? "В момента върви игра, затова не проверявам коя програма го държи. Попитай ме пак, след като я затвориш."
                : "A game is running, so I'm not looking which program has it open. Ask me again after you close it.");
        else if (file.Holders is null)
            lines.Add(bg ? "Не успях да проверя коя програма го държи." : "I couldn't check which program has it open.");
        else if (file.Holders.Count > 0)
        {
            held = true;
            string what = file.IsFolder ? (bg ? $"Файлове в {name} са отворени от:" : $"Files in {name} are open in:")
                                        : (bg ? $"{name} е отворен от:" : $"{name} is open in:");
            lines.Add(what + string.Concat(file.Holders.Select(holder => "\n- " + Describe(holder, bg))));
            List<FileHolder> closable = leaveIt ? [] : file.Holders.Where(holder => holder is { Kind: HolderKind.App, HandsOff: false }).Take(CloseButtons).ToList();
            if (closable.Count > 0)
                lines.Add(bg
                    ? "Затвори програмата и пробвай пак. Тя може да те попита дали да запази промените."
                    : "Close the program and try again. It may ask you whether to save your changes.");
            options.AddRange(closable.Select(holder => new ActionOption(bg ? $"Затвори {holder.Name}" : $"Close {holder.Name}",
                new CloseApp(holder.Name, holder.ProcessName, bg))));
        }
        else if (file.Busy)
        {
            held = true;
            lines.Add(bg ? $"Нещо държи {name} отворен, но Windows не казва какво." : $"Something has {name} open, but Windows doesn't say what.");
        }

        if (file.IsFolder && !file.GameMode && file.Holders is not null)
        {
            string checkedFiles = file.MoreFiles
                ? (bg ? $"Проверих само първите {file.FilesChecked} файла в папката. " : $"I only checked the first {file.FilesChecked} files in the folder. ")
                : (bg ? $"Брой проверени файлове в папката: {file.FilesChecked}. " : $"Files checked in the folder: {file.FilesChecked}. ");
            lines.Add(checkedFiles + (bg
                ? "Папка се блокира и от отворен в нея прозорец на File Explorer или на терминал: затвори ги."
                : "An open File Explorer or terminal window inside a folder also blocks it: close those."));
        }

        if (file.ReadOnly && !leaveIt)
            lines.Add(bg
                ? "Файлът е само за четене. Ако някоя програма отказва да го промени: десен бутон > „Свойства“ и махни отметката „Само за четене“."
                : "The file is read-only. If a program refuses to change it: right-click > Properties and untick Read-only.");
        if (file.Synced && !leaveIt)
            lines.Add(bg
                ? "Намира се в папка, която се копира в интернет (OneDrive или подобна). Ако в момента се синхронизира, изчакай или спри синхронизирането за малко от иконата на програмата до часовника."
                : "It's in a folder that's copied online (OneDrive or a similar app). If it's syncing right now, wait, or pause syncing for a while from that app's icon by the clock.");

        bool explained = file.WriteProtected || leaveIt || file.NoPermission;
        bool nothing = !held && !explained && !file.GameMode && file.Holders is not null;
        if (nothing)
            lines.Add(bg
                ? $"В момента не виждам програма, която да държи {(file.IsFolder ? "проверените файлове" : name)}. Пробвай пак; ако още не става, рестартирай компютъра."
                : $"I don't see any program holding {(file.IsFolder ? "the files I checked" : name)} right now. Try again; if it still won't, restart the PC.");
        else if (held && !explained && options.Count == 0)
            lines.Add(bg ? "Най-лесно е да рестартираш компютъра и тогава да пробваш пак." : "The easiest way is to restart the PC and then try again.");

        if (options.Count == 0 && !explained && (held || nothing))
            options.Add(new ActionOption(bg ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bg)));
        return new ActionReply(string.Join("\n\n", lines)) { Options = options };
    }

    static string Describe(FileHolder holder, bool bg) => holder.Kind switch
    {
        HolderKind.Explorer => bg
            ? "File Explorer (прозорците с папки). Затвори панела за преглед (Alt+P) и отворените прозорци на тази папка."
            : "File Explorer (the folder windows). Turn off the preview pane (Alt+P) and close windows showing this folder.",
        HolderKind.Service => bg ? $"{holder.Name}: Windows го използва на заден план." : $"{holder.Name}: Windows is using it in the background.",
        HolderKind.Windows => bg ? $"{holder.Name}: част от Windows, не я затваряй." : $"{holder.Name}: part of Windows, leave it running.",
        HolderKind.Background => bg
            ? $"{holder.Name} (работи на заден план; спри я от иконата ѝ до часовника)"
            : $"{holder.Name} (runs in the background; quit it from its icon by the clock)",
        _ => holder.Name,
    };
}
