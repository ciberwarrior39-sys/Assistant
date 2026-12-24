using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Assistant.Core;
using Assistant.Core.Actions;
using Assistant.Core.Backup;
using Assistant.Core.Diagnostics;
using Assistant.Core.Storage;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.App;

/// <summary>
/// Backups in the app: runs BackupEngine in the background (one at a time), once a day by itself when the destination
/// is there (a USB drive plugged in), answers the chat's backup requests, and reminds the user after 7 days without one.
/// What to back up and where are settings (config.json); when it last ran is kept apart in backup-state.json.
/// </summary>
public sealed class Backups(AppConfig config, string configPath, string statePath, Action openSetup, Action<string, Action?> showNote)
{
    static readonly TimeSpan Daily = TimeSpan.FromHours(20);   // "once a day", without drifting later each day
    static readonly TimeSpan NudgeAfter = TimeSpan.FromDays(7);

    readonly BackupState state = BackupState.Load(statePath);
    CancellationTokenSource? running;

    /// <summary>A backup started or finished (Settings shows the status).</summary>
    public event Action? Changed;

    public bool Running => running is not null;
    public bool IsSetUp => config.BackupDestination.Length > 0;

    /// <summary>The folders backed up: the user's list, or Documents, Desktop and Pictures.</summary>
    public IReadOnlyList<string> Folders => config.BackupFolders.Count > 0 ? config.BackupFolders : BackupEngine.DefaultFolders();

    /// <summary>For Settings, in the interface's language.</summary>
    public string StatusText() => StatusText(Ui.Bulgarian);

    string StatusText(bool bulgarian)
    {
        bool before = ReplyLanguage.Bulgarian;
        ReplyLanguage.Bulgarian = bulgarian; // T and DayMonth read it
        try
        {
            return Describe();
        }
        finally
        {
            ReplyLanguage.Bulgarian = before;
        }
    }

    string Describe()
    {
        if (!IsSetUp) return T("Backups aren't set up yet: nothing is copied anywhere.", "Резервните копия още не са настроени: нищо не се копира никъде.");
        if (Running) return T("A backup is running now.", "В момента се прави резервно копие.");
        string where = T($"To {config.BackupDestination}.", $"Копията отиват в {config.BackupDestination}.");
        if (state.LastBackupUtc is not { } last) return T($"Set up, but no backup has finished yet. {where}", $"Настроено е, но още няма завършено копие. {where}");
        DateTime local = last.ToLocalTime();
        string when = local.Date == DateTime.Today ? T($"today at {local:HH:mm}", $"днес в {local:HH:mm}")
                    : local.Date == DateTime.Today.AddDays(-1) ? T($"yesterday at {local:HH:mm}", $"вчера в {local:HH:mm}")
                    : T($"{(DateTime.Today - local.Date).Days} days ago ({local:d MMM})", $"преди {(DateTime.Today - local.Date).Days} дни ({DayMonth(local)})");
        string summary = Bulgarian && state.LastSummaryInBulgarian.Length > 0 ? state.LastSummaryInBulgarian : state.LastSummary;
        return T($"Last backup {when}: {summary} {where}", $"Последно копие {when}. {summary} {where}");
    }

    /// <summary>For the full check-up: whether there's a recent copy.</summary>
    public Assistant.Core.Health.HealthFinding Health(bool bg) =>
        Assistant.Core.Health.BackupRules.Finding(IsSetUp, state.LastBackupUtc, state.SetUpUtc, DateTime.UtcNow, bg);

    /// <summary>
    /// Sets where backups go (filling in the default folders and an id the first time). Saved straight away unless the
    /// Settings window is the one changing it (its Save writes the file, and its Cancel can undo it).
    /// </summary>
    public void SetDestination(string path, bool save)
    {
        config.BackupDestination = path;
        if (config.BackupId.Length == 0) config.BackupId = Guid.NewGuid().ToString("N");
        if (config.BackupFolders.Count == 0) config.BackupFolders = [.. BackupEngine.DefaultFolders()];
        if (state.SetUpUtc is null)
        {
            state.SetUpUtc = DateTime.UtcNow;
            state.Save(statePath);
        }
        if (save) config.Save(configPath);
    }

    /// <summary>Starts a backup in the background; the result shows as a note on the character. False if one is running.</summary>
    public bool StartInBackground()
    {
        if (Running || !IsSetUp) return false;
        _ = RunAndTellAsync();
        return true;
    }

    async Task RunAndTellAsync()
    {
        BackupOutcome outcome = await RunAsync();
        showNote(outcome.Finished ? Ui.T("backup done", "копието е готово") : Ui.T("backup stopped", "копирането спря"), openSetup);
    }

    /// <summary>Runs one backup now (in the background thread) and remembers how it went.</summary>
    public async Task<BackupOutcome> RunAsync()
    {
        if (Running) return new BackupOutcome { Problem = "A backup is already running.", ProblemInBulgarian = "Вече се прави копие." };
        if (!IsSetUp) return new BackupOutcome { Problem = "Backups aren't set up yet.", ProblemInBulgarian = "Резервните копия още не са настроени." };
        string destination = config.BackupDestination, id = config.BackupId;

        // Taken before the first await, so a second backup (the daily one and one from the chat) can't start meanwhile.
        CancellationTokenSource cancel = running = new CancellationTokenSource();
        try
        {
            string? where = await Task.Run(() => BackupEngine.Resolve(destination, id));
            if (where is null)
                return new BackupOutcome
                {
                    Problem = $"The backup drive isn't there ({destination}). Plug it in, then try again.",
                    ProblemInBulgarian = $"Дискът за копията го няма ({destination}). Включи го и опитай пак.",
                };

            Changed?.Invoke();
            List<string> folders = [.. Folders];
            CancellationToken token = cancel.Token;
            BackupOutcome outcome = await Task.Run(() => BackupEngine.Run(folders, where, id, DateTime.Now, token));
            if (outcome.Finished) state.LastBackupUtc = DateTime.UtcNow;
            state.LastSummary = outcome.Summary(false);
            state.LastSummaryInBulgarian = outcome.Summary(true);
            state.Save(statePath);
            // Counts only, never file or folder names.
            DiagnosticLog.Info($"Backup: {outcome.Added} added, {outcome.Updated} updated, {outcome.Removed} removed, {outcome.Skipped} skipped, " +
                               $"{outcome.Bytes >> 20} MB in {outcome.Took.TotalSeconds:0} s{(outcome.Problem is null ? "" : ", stopped early")}");
            return outcome;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            DiagnosticLog.Error("Backup failed", ex);
            return new BackupOutcome { Problem = $"The backup stopped: {ex.Message}", ProblemInBulgarian = "Копирането спря." };
        }
        finally
        {
            running = null;
            cancel.Dispose();
            Changed?.Invoke();
        }
    }

    /// <summary>Stops a running backup after the file it's copying (what's done stays done).</summary>
    public void Stop() => running?.Cancel();

    /// <summary>
    /// Every few minutes: the daily backup when it's due and the destination is there, the one-time offer to set backups
    /// up, and the reminder after 7 days without a finished backup (at most once a day). Not during a game.
    /// </summary>
    public async Task TickAsync(bool gaming)
    {
        if (gaming || Running) return;
        if (!IsSetUp)
        {
            if (!state.Offered)
            {
                state.Offered = true;
                state.Save(statePath);
                showNote(TroubleLabel.Bulgarian ? "файловете ти нямат копие" : "your files have no backup", openSetup);
            }
            return;
        }

        DateTime? last = state.LastBackupUtc;
        if (config.BackupAuto && (last is null || DateTime.UtcNow - last > Daily))
        {
            string destination = config.BackupDestination, id = config.BackupId;
            if (await Task.Run(() => BackupEngine.Resolve(destination, id)) is not null)
            {
                BackupOutcome outcome = await RunAsync();
                if (outcome.Problem is not null) showNote(TroubleLabel.Bulgarian ? "копието не завърши" : "backup didn't finish", openSetup);
                return;
            }
        }

        DateTime since = last ?? state.SetUpUtc ?? DateTime.UtcNow;
        string today = DateTime.Today.ToString("yyyy-MM-dd");
        if (DateTime.UtcNow - since > NudgeAfter && state.LastNudge != today)
        {
            state.LastNudge = today;
            state.Save(statePath);
            showNote(TroubleLabel.Bulgarian ? $"без копие от {(DateTime.UtcNow - since).Days} дни" : $"no backup for {(DateTime.UtcNow - since).Days} days", openSetup);
        }
    }

    // ---- The chat --------------------------------------------------------------------------------------------------

    public ActionReply Handle(BackupIntent intent) => intent switch
    {
        BackupNow => Now(),
        BackupStatus => Status(),
        SetUpBackups => SetUp(),
        SetBackupDestination destination => UseDestination(destination.Path),
        AddBackupFolder folder => AddFolder(folder.Path),
        OpenBackup => Open(),
        _ => new ActionReply(T("I can't do that with backups.", "Това не мога да го направя с резервните копия.")),
    };

    ActionReply Now()
    {
        if (!IsSetUp) return Offer(T("Backups aren't set up yet. Where should the copies go?", "Резервните копия още не са настроени. Къде да отиват?"));
        if (Running) return new ActionReply(T("A backup is already running. I'll show a note when it's done.", "Вече се прави копие. Ще ти пусна бележка, щом е готово."));
        string destination = config.BackupDestination;
        if (BackupEngine.Resolve(destination, config.BackupId) is null)
            return new ActionReply(T($"The backup drive isn't there ({destination}). Plug it in and ask again; it also runs by itself once it's plugged in.",
                                     $"Дискът за копията го няма ({destination}). Включи го и ме помоли пак; копието тръгва и само, щом го включиш."));
        StartInBackground();
        return new ActionReply(T($"Backing up {Names()} to {destination} in the background. You can keep working; I'll show a note when it's done.",
                                 $"Копирам {Names()} в {destination} на заден план. Продължавай спокойно; ще ти пусна бележка, щом приключа."));
    }

    ActionReply Status()
    {
        if (!IsSetUp) return Offer(T("Your files aren't backed up anywhere yet. Where should the copies go?", "Файловете ти още нямат резервно копие. Къде да отиват копията?"));
        return new ActionReply($"{StatusText(Bulgarian)}\n\n{T("Backed up", "Копират се")}: {Names()}.{(config.BackupAuto ? T(" It runs by itself once a day when the destination is there.", " Копието се прави само веднъж на ден, когато мястото за него е налично.") : "")}")
        {
            Options = [new ActionOption(T("Back up now", "Архивирай сега"), new BackupNow()), new ActionOption(T("Open the backup", "Отвори копието"), new OpenBackup()),
                       new ActionOption(T("Backup settings", "Настройки на копията"), new SetUpBackups())],
        };
    }

    ActionReply SetUp()
    {
        openSetup();
        return new ActionReply(T("Here are the backup settings: where the copies go, which folders, and whether it runs by itself.", "Ето настройките на копията: къде отиват, кои папки и дали се правят сами."));
    }

    // The quick way: a button per drive, plus Settings for any other folder.
    ActionReply Offer(string question)
    {
        IReadOnlyList<BackupDrive> drives = BackupEngine.Drives();
        var options = drives.Take(4)
            .Select(drive => new ActionOption($"{drive.Root.TrimEnd('\\')} {drive.Name} ({BackupEngine.Size(drive.FreeBytes)} {T("free", "свободни")})",
                                              new SetBackupDestination(drive.Root)))
            .ToList();
        options.Add(new ActionOption(T("Choose a folder…", "Избери папка…"), new SetUpBackups()));
        string text = question + " " + (drives.Any(drive => drive.Removable)
            ? T("A USB or external drive is best: it survives if the PC breaks.", "Най-добре е USB или външен диск: ще оцелее, ако компютърът се повреди.")
            : T("Plug in a USB or external drive for the safest backup, or choose any folder (a OneDrive folder works too).",
                "За най-сигурно копие включи USB или външен диск, или избери каквато и да е папка (става и такава в OneDrive)."));
        return new ActionReply(text) { Options = options };
    }

    ActionReply UseDestination(string path)
    {
        if (!Directory.Exists(path)) return new ActionReply(T($"{path} isn't there anymore. Plug the drive in and try again.", $"{path} вече го няма. Включи диска и опитай пак."));
        SetDestination(path, save: true);
        string? warning = BackupEngine.SameDriveWarning(Folders, path);
        StartInBackground();
        return new ActionReply(T($"From now on, {Names()} are backed up to {Path.Combine(path, BackupEngine.FolderName)}" +
                                 $"{(config.BackupAuto ? ", once a day whenever it's there" : "")}. The first backup is running now and can take a while; " +
                                 "after that only new and changed files are copied. Older versions of changed or deleted files are kept 30 days.",
                                 $"Оттук нататък {Names()} се копират в {Path.Combine(path, BackupEngine.FolderName)}" +
                                 $"{(config.BackupAuto ? ", веднъж на ден, щом е налично" : "")}. Първото копие се прави сега и може да отнеме време; " +
                                 "после се копират само новите и променените файлове. Старите версии на променени или изтрити файлове се пазят 30 дни.") +
                               (warning is null ? "" : "\n\n" + warning))
        {
            Options = [new ActionOption(T("Backup settings", "Настройки на копията"), new SetUpBackups())],
        };
    }

    ActionReply AddFolder(string path)
    {
        string full;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new ActionReply(T($"\"{path}\" isn't a folder path I can use.", $"„{path}“ не е път до папка, който мога да ползвам."));
        }
        if (!Directory.Exists(full)) return new ActionReply(T($"I can't find the folder {full}.", $"Не намирам папката {full}."));
        if (config.BackupFolders.Count == 0) config.BackupFolders = [.. BackupEngine.DefaultFolders()];
        if (config.BackupFolders.Contains(full, StringComparer.OrdinalIgnoreCase)) return new ActionReply(T($"{full} is already backed up.", $"{full} вече се копира."));
        config.BackupFolders.Add(full);
        config.Save(configPath);
        return new ActionReply(T($"Added {full}. Backed up now: {Names()}.", $"Добавих {full}. Вече се копират: {Names()}.") +
                               (IsSetUp ? T($" Backups go to {config.BackupDestination}.", $" Копията отиват в {config.BackupDestination}.")
                                        : T(" Backups aren't set up yet, though.", " Само че копирането още не е настроено.")))
        {
            Options = new[] { new ActionOption(IsSetUp ? T("Back up now", "Архивирай сега") : T("Set up backups", "Настрой копията"), new BackupNow()) },
        };
    }

    ActionReply Open()
    {
        string? where = IsSetUp ? BackupEngine.Resolve(config.BackupDestination, config.BackupId) : null;
        string folder = where is null ? "" : BackupEngine.PcFolder(where);
        if (!Directory.Exists(folder)) return new ActionReply(T("There's no backup to open yet, or its drive isn't plugged in.", "Още няма копие за отваряне или дискът му не е включен."));
        Shell.OpenFolder(folder);
        return new ActionReply(T("Opened the backup. Your files are in Current; earlier versions of changed or deleted files are in Older versions.",
                                 "Отворих копието. Файловете ти са в Current, а по-старите версии на променени или изтрити файлове са в Older versions."));
    }

    string Names() => string.Join(", ", BackupEngine.Labels(Folders).Select(item => item.Label));
}
