using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Trouble;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Assistant.App;

/// <summary>
/// "Why can't I delete this?": asks Windows' Restart Manager who has the file open and looks at the other everyday
/// reasons. It only reads: nothing is deleted, unlocked or closed here.
/// </summary>
static class FileInUse
{
    const int FolderFiles = 500; // a folder is asked about through at most this many of its files
    static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(20);

    public static async Task<ActionReply> CheckAsync(string path, bool bulgarian, bool gameMode, CancellationToken ct)
    {
        try
        {
            FileFacts facts = await Task.Run(() => Read(path, gameMode), ct).WaitAsync(TimeLimit, ct);
            DiagnosticLog.Info($"File in use check: {facts.Holders?.Count.ToString() ?? "unknown"} holders" +
                               string.Concat((facts.Holders ?? []).Where(holder => holder.ProcessName.Length > 0).Select(holder => $", {holder.ProcessName}")));
            return FileUseReport.Reply(facts, bulgarian);
        }
        catch (TimeoutException)
        {
            return new ActionReply(bulgarian
                ? "Проверката отне твърде дълго и я спрях. Рестартирай компютъра и пробвай пак."
                : "Checking took too long, so I stopped waiting. Restart the PC and try again.")
            {
                Options = [new ActionOption(bulgarian ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bulgarian))],
            };
        }
    }

    static FileFacts Read(string path, bool gameMode)
    {
        var facts = new FileFacts(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path) { GameMode = gameMode };

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or IOException)
        {
            string? root = Path.GetPathRoot(path);
            return facts with { State = root is { Length: > 0 } && !Directory.Exists(root) ? PathState.DriveMissing : PathState.Gone };
        }
        catch (UnauthorizedAccessException)
        {
            return facts with { NoPermission = true, Holders = null, Place = PlaceOf(path) };
        }

        bool folder = attributes.HasFlag(FileAttributes.Directory);
        facts = facts with
        {
            IsFolder = folder,
            ReadOnly = !folder && attributes.HasFlag(FileAttributes.ReadOnly), // on folders Windows ignores it
            Synced = IsSynced(path, attributes),
            Place = PlaceOf(path),
            WriteProtected = IsWriteProtected(path),
        };
        if (gameMode) return facts;

        // Asking for the right to delete, sharing everything, deletes nothing; the handle is closed at once.
        int error = 0;
        using (SafeFileHandle handle = CreateFile(path, DeleteAccess, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero))
        {
            if (handle.IsInvalid) error = Marshal.GetLastPInvokeError();
        }

        List<string> files = [path];
        bool more = false;
        if (folder)
        {
            var walk = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true, AttributesToSkip = 0 };
            try
            {
                // Files only online can't be open here, and asking about them could download them.
                files = new DirectoryInfo(path).EnumerateFiles("*", walk)
                    .Where(file => ((int)file.Attributes & RecallOnDataAccess) == 0)
                    .Take(FolderFiles + 1).Select(file => file.FullName).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return facts with { Holders = null, NoPermission = error == AccessDenied };
            }
            more = files.Count > FolderFiles;
            if (more) files.RemoveAt(FolderFiles);
        }

        return facts with
        {
            Busy = error == SharingViolation,
            NoPermission = error == AccessDenied,
            FilesChecked = folder ? files.Count : 0,
            MoreFiles = more,
            Holders = files.Count == 0 ? [] : Holders(files.ToArray()),
        };
    }

    static FilePlace PlaceOf(string path) => FileUseReport.PlaceOf(path,
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
         Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)],
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    static bool IsSynced(string path, FileAttributes attributes) =>
        ((int)attributes & (Pinned | Unpinned | RecallOnOpen | RecallOnDataAccess)) != 0
        || new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Any(variable =>
            Environment.GetEnvironmentVariable(variable) is { Length: > 0 } root
            && path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    static bool IsWriteProtected(string path) =>
        Path.GetPathRoot(path) is { Length: > 0 } root
        && GetVolumeInformation(Path.EndsInDirectorySeparator(root) ? root : root + "\\", IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero,
               out uint flags, IntPtr.Zero, 0)
        && (flags & ReadOnlyVolume) != 0;

    // Null when the Restart Manager couldn't say.
    static List<FileHolder>? Holders(string[] files)
    {
        var key = new char[33]; // CCH_RM_SESSION_KEY + 1
        if (RmStartSession(out uint session, 0, key) != 0) return null;
        try
        {
            if (RmRegisterResources(session, (uint)files.Length, files, 0, IntPtr.Zero, 0, IntPtr.Zero) != 0) return null;

            uint count = 0;
            RmProcessInfo[]? infos = null;
            // The list can grow between the two calls, so ask again while it says there's more.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                int result = RmGetList(session, out uint needed, ref count, infos, out _);
                if (result == 0)
                    return (infos ?? []).Take((int)count).Select(Holder).DistinctBy(holder => (holder.ProcessName.ToLowerInvariant(), holder.Name)).ToList();
                if (result != MoreData) return null;
                infos = new RmProcessInfo[needed];
                count = needed;
            }
            return null;
        }
        finally
        {
            _ = RmEndSession(session);
        }
    }

    static FileHolder Holder(RmProcessInfo info)
    {
        string program = "", shown = info.AppName; // the program name is what gets logged: never the shown one
        bool window = info.ApplicationType is RmMainWindow or RmOtherWindow;
        bool handsOff = false;
        try
        {
            using Process process = Process.GetProcessById(info.Process.ProcessId);
            program = process.ProcessName;
            // Riot's programs: no handle to them is ever opened (reading their description would).
            handsOff = IsRiot(program) || CheckUp.HandsOff(program);
            if (!IsRiot(program))
            {
                shown = CheckUp.FriendlyName(process) ?? (shown.Length > 0 ? shown : program);
                window |= process.MainWindowHandle != IntPtr.Zero;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            handsOff = true; // ended meanwhile or protected: nothing to close
        }
        if (shown.Length == 0) shown = program;

        HolderKind kind = program.Equals("explorer", StringComparison.OrdinalIgnoreCase) || info.ApplicationType == RmExplorer ? HolderKind.Explorer
            : info.ApplicationType == RmService ? HolderKind.Service
            : info.ApplicationType == RmCritical ? HolderKind.Windows
            : window ? HolderKind.App
            : HolderKind.Background;
        return new FileHolder(shown, program, kind, handsOff);
    }

    static bool IsRiot(string program) =>
        program.StartsWith("Riot", StringComparison.OrdinalIgnoreCase) || program.StartsWith("League", StringComparison.OrdinalIgnoreCase)
        || program.StartsWith("VALORANT", StringComparison.OrdinalIgnoreCase)
        || program.Equals("vgc", StringComparison.OrdinalIgnoreCase) || program.Equals("vgtray", StringComparison.OrdinalIgnoreCase);

    // ---- Windows ------------------------------------------------------------------------------------------------

    const uint DeleteAccess = 0x00010000, ShareAll = 7, OpenExisting = 3, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
    const int AccessDenied = 5, SharingViolation = 32, MoreData = 234;
    const uint ReadOnlyVolume = 0x00080000;
    const int RecallOnOpen = 0x00040000, Pinned = 0x00080000, Unpinned = 0x00100000, RecallOnDataAccess = 0x00400000;
    const int RmMainWindow = 1, RmOtherWindow = 2, RmService = 3, RmExplorer = 4, RmCritical = 1000;

    [StructLayout(LayoutKind.Sequential)]
    struct RmUniqueProcess
    {
        public int ProcessId;
        public FILETIME StartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct RmProcessInfo
    {
        public RmUniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;         // CCH_RM_MAX_APP_NAME + 1
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceShortName; // CCH_RM_MAX_SVC_NAME + 1
        public int ApplicationType;
        public uint AppStatus;
        public uint SessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmStartSession(out uint session, int flags, [Out] char[] sessionKey);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmRegisterResources(uint session, uint fileCount, string[] files, uint appCount, IntPtr apps, uint serviceCount, IntPtr services);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RmProcessInfo[]? apps, out uint rebootReasons);

    [DllImport("rstrtmgr.dll")]
    static extern int RmEndSession(uint session);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetVolumeInformation(string root, IntPtr volumeName, int volumeNameSize, IntPtr serial, IntPtr maxComponent,
        out uint flags, IntPtr fileSystemName, int fileSystemNameSize);
}
