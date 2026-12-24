using Assistant.Core.Actions;

namespace Assistant.Core.Trouble;

/// <summary>
/// "Something's wrong" and the checks behind it. Bulgarian: the answer and its buttons are in Bulgarian, because it was
/// asked in Bulgarian (someone with a broken PC shouldn't have to read a second language).
/// </summary>
public abstract record TroubleIntent(bool Bulgarian) : ActionIntent;

/// <summary>"Something's wrong": the list of plain choices.</summary>
public sealed record TroubleMenu(bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>"An app is stuck" (Name "": look for one), "Word isn't responding", "force close Chrome".</summary>
public sealed record StuckAppCheck(string Name = "", bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>
/// Ends a stuck app by force; what wasn't saved is lost, so it asks first (Confirmed is set by its button). The process
/// number is only trusted together with when it started, as Windows gives numbers out again.
/// </summary>
public sealed record EndStuckApp(string Name, int ProcessId, long StartedTicks, bool Confirmed = false, bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>"I'll wait": the app watching for stuck windows leaves this one alone.</summary>
public sealed record WaitForStuckApp(string Name, int ProcessId, bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>"Why did Word crash?" (App "": whatever crashed lately).</summary>
public sealed record CrashHistoryCheck(string App = "", bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>"Why did my PC restart?", "I got a blue screen".</summary>
public sealed record RestartHistoryCheck(bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>Call: the microphone and the camera together ("others can't hear or see me").</summary>
public enum DeviceKind { Sound, Microphone, Camera, Call, Printer }

public sealed record DeviceCheckUp(DeviceKind Kind, bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>Makes this printer the one programs print to unless told otherwise.</summary>
public sealed record UseDefaultPrinter(string Printer, bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>Cancels the user's own documents waiting at this printer; asks first.</summary>
public sealed record ClearPrintJobs(string Printer, bool Confirmed = false, bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>"I can't delete report.docx": which program has it open. Source: a file picked from a list in the chat.</summary>
public sealed record FileInUseCheck(string What, string? Source = null, bool Bulgarian = false) : TroubleIntent(Bulgarian)
{
    /// <summary>They called it a file ("the file cv"), so not finding it is worth saying.</summary>
    public bool ForSure { get; init; }
}

/// <summary>"The update failed", "I can't install a program".</summary>
public sealed record UpdateCheckUp(bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>"What does error 0x80070005 mean?" The runner passes (null) on a code it doesn't know.</summary>
public sealed record ExplainError(string Code, bool Bulgarian = false) : TroubleIntent(Bulgarian);

/// <summary>A button that puts the start of a message in the box for the user to finish. The chat handles it itself.</summary>
public sealed record StartTyping(string Say, string Text) : ActionIntent;
