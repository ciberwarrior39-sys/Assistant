using Assistant.Core.Search;

namespace Assistant.Core.Actions;

/// <summary>Something the user asked the assistant to do on the PC ("open Spotify", "volume to 30", "lock my PC").</summary>
public abstract record ActionIntent;

/// <summary>What "open X" should look for first, from words like "website", "folder" or "app".</summary>
public enum OpenKind { Any, App, Folder, Site }

/// <summary>"open Spotify", "open Downloads", "open youtube.com": an app, a folder or a website, whichever matches.</summary>
public sealed record OpenTarget(string Name, OpenKind Kind) : ActionIntent;

/// <summary>A specific app, chosen from several that matched.</summary>
public sealed record LaunchApp(string Name, string Id) : ActionIntent;

public sealed record WebSearch(string Query) : ActionIntent;

public enum VolumeOp { Up, Down, Set, Mute, Unmute, Query }

public sealed record VolumeChange(VolumeOp Op, int Percent = 0, bool Bulgarian = false) : ActionIntent;

public enum MediaOp { PlayPause, Next, Previous }

public sealed record MediaCommand(MediaOp Op) : ActionIntent;

/// <summary>A page of Windows Settings, by its ms-settings: link.</summary>
public sealed record OpenSettings(string Page, string Link, bool Bulgarian = false) : ActionIntent;

public sealed record LockPc : ActionIntent;

public sealed record SetTheme(bool Dark) : ActionIntent;

/// <summary>"Change the theme" without saying which: dark becomes light and light becomes dark.</summary>
public sealed record SwitchTheme : ActionIntent;

public sealed record TakeScreenshot : ActionIntent;

/// <summary>Asks first; Confirmed is set by the "Empty the Recycle Bin" button.</summary>
public sealed record EmptyRecycleBin(bool Confirmed, bool Bulgarian = false) : ActionIntent;

/// <summary>
/// "Why is my PC slow?" (Speed), "my disk is full" (Space) or "my internet isn't working" (Internet): a check-up of this
/// PC, with fixes as buttons. Full: "check my whole PC", hardware and software, with a report in its own window.
/// </summary>
public enum CheckUpKind { Speed, Space, Internet, Full }

/// <summary>Installs an app's newer version with winget, from the full check-up's button. The app's own installer may ask for permission.</summary>
public sealed record UpdateApp(string Name, string WingetId, bool Bulgarian = false) : ActionIntent;

/// <summary>Opens the last full check-up's report.</summary>
public sealed record ShowHealthReport(bool Bulgarian = false) : ActionIntent;

/// <summary>Empties Windows' list of remembered website addresses (the DNS cache), like "ipconfig /flushdns".</summary>
public sealed record FlushDns(bool Bulgarian = false) : ActionIntent;

/// <summary>
/// Measures the download and upload speed with Cloudflare's speed test ("speed test", or the check-up's button).
/// </summary>
public sealed record SpeedTest(bool Bulgarian = false) : ActionIntent;

/// <summary>A web page by its address, such as a café's Wi-Fi login page.</summary>
public sealed record OpenWebPage(string Url, bool Bulgarian = false) : ActionIntent;

/// <summary>Bulgarian: the answer and its buttons are in Bulgarian, because it was asked in Bulgarian.</summary>
public sealed record PcCheckUp(CheckUpKind Kind, bool Bulgarian = false) : ActionIntent;

/// <summary>Closes an app's windows the polite way, like clicking X on each (it may still ask to save).</summary>
public sealed record CloseApp(string Name, string ProcessName, bool Bulgarian = false) : ActionIntent;

/// <summary>
/// Turns an app's start with Windows off or back on, the way Task Manager does (nothing is deleted).
/// InStartupFolder: a shortcut in the Startup folder rather than a Run entry.
/// </summary>
public sealed record StartupApp(string Name, string Entry, bool InStartupFolder, bool Enable, bool Bulgarian = false) : ActionIntent;

/// <summary>"Close chrome": the app is found among the open windows by its name, then closed like CloseApp.</summary>
public sealed record CloseNamed(string Name) : ActionIntent;

/// <summary>
/// "Shut down my computer", "restart my pc". Asks first; Confirmed is set by its button, and Windows then counts
/// down for a few seconds, during which CancelPowerOff stops it.
/// </summary>
public sealed record PowerOff(bool Restart, bool Confirmed, bool Bulgarian = false) : ActionIntent;

/// <summary>Stops a shut down or restart that is counting down.</summary>
public sealed record CancelPowerOff(bool Bulgarian = false) : ActionIntent;

/// <summary>"What's my battery level?"</summary>
public sealed record BatteryLevel : ActionIntent;

public enum CleanUpKind { TempFiles, OldInstallers }

/// <summary>
/// Temporary files are deleted; old installers in Downloads go to the Recycle Bin. Asked for in the chat ("delete my temp
/// files") it says how much first, and its button (Confirmed) does it.
/// </summary>
public sealed record CleanUp(CleanUpKind Kind, bool Confirmed = true, bool Bulgarian = false) : ActionIntent;

/// <summary>
/// "Make a backup of my CV on the desktop", "copy report.docx to the USB": find the file, copy it into that folder.
/// The runner passes (null) when it doesn't know the place, so other help can answer. Source: a file already picked from
/// a list in the chat ("copy it to the USB").
/// </summary>
public sealed record CopyRequest(string What, string Where, string? Source = null, string NewName = "") : ActionIntent;

/// <summary>"Put a shortcut to Spotify on the desktop": to an app, a folder, a file or a website (Where "": the desktop).</summary>
public sealed record LinkRequest(string What, string Where, string? Source = null) : ActionIntent;

/// <summary>"Zip the daskalo folder" (next to it, as daskalo.zip) or "unzip it" (into a folder next to it).</summary>
public sealed record ZipRequest(string What, bool Unzip, string? Source = null, string Where = "") : ActionIntent;

/// <summary>"Move my CV to Documents", "move it to the USB": found like CopyRequest, then a <see cref="FileChange"/>.</summary>
public sealed record MoveRequest(string What, string Where, string? Source = null) : ActionIntent;

/// <summary>"Rename it to CV 2026": the file keeps its type when the new name doesn't say one.</summary>
public sealed record RenameRequest(string What, string NewName, string? Source = null) : ActionIntent;

/// <summary>
/// "Make a folder called School on the desktop", "create a Word document called Essay" (Where "": the desktop).
/// Content: what a new text file holds (an exported to-do list); null for an empty one.
/// </summary>
public sealed record NewItemRequest(string Name, string Where, bool Folder, string? Content = null) : ActionIntent;

/// <summary>
/// "Export my to-do list to the desktop (and name it X)": becomes a <see cref="NewItemRequest"/> with the list in it.
/// Name "": "To-do list".
/// </summary>
public sealed record ExportTodo(string Where, string Name = "") : ActionIntent;

public enum FileOp { Move, Rename, NewFolder, NewFile, CopyAs, Zip, Unzip, Shortcut }

/// <summary>
/// One exact change: Source (none for new items) to Target, the full new path. Shown on a card first unless the user
/// chose "without asking" (Confirmed is set by its button); never overwrites, and can be undone for 7 days.
/// </summary>
public sealed record FileChange(FileOp Op, string Source, string Target, bool Confirmed = false, string? Content = null) : ActionIntent;

/// <summary>"Undo that" (the latest change) or an Undo button (that one).</summary>
public sealed record UndoFileChange(string? Id = null) : ActionIntent;

/// <summary>From the buttons when several files matched: copy this one into that folder.</summary>
public sealed record CopyFile(string Source, string Folder) : ActionIntent;

/// <summary>
/// A file from a list in the chat, asked for by words ("open the second one", "show it in the folder"). Programs and
/// scripts are run only after a press of "Run it" (<see cref="Confirmed"/>).
/// </summary>
public sealed record OpenFoundFile(string Path, bool Reveal, bool Confirmed = false) : ActionIntent;

/// <summary>Backups (the app's Backups class handles all of these).</summary>
public abstract record BackupIntent : ActionIntent;

/// <summary>"Back up my files": starts a backup in the background, or offers to set one up.</summary>
public sealed record BackupNow : BackupIntent;

/// <summary>"When was my last backup?"</summary>
public sealed record BackupStatus : BackupIntent;

/// <summary>"Set up backups": Settings > Backups.</summary>
public sealed record SetUpBackups : BackupIntent;

/// <summary>From the set-up buttons: back up to this drive or folder from now on, starting now.</summary>
public sealed record SetBackupDestination(string Path) : BackupIntent;

/// <summary>"Also back up D:\Projects".</summary>
public sealed record AddBackupFolder(string Path) : BackupIntent;

/// <summary>Opens this PC's folder in the backup, where the copies can be taken back.</summary>
public sealed record OpenBackup : BackupIntent;

/// <summary>A button under the reply: run this intent, or (null) cancel.</summary>
public sealed record ActionOption(string Label, ActionIntent? Intent);

/// <summary>What an action did, in words; file cards (a screenshot) and buttons (choices, confirmations) under it.</summary>
public sealed record ActionReply(string Text)
{
    public IReadOnlyList<FileHit> Files { get; init; } = [];
    public IReadOnlyList<ActionOption> Options { get; init; } = [];
}

/// <summary>Carries out actions; implemented by the app, which has the windows and Windows itself at hand.</summary>
public interface IActionRunner
{
    /// <summary>Null when it isn't something it can do (for example "open my CV", which file search answers instead).</summary>
    Task<ActionReply?> RunAsync(ActionIntent intent, CancellationToken ct);
}
