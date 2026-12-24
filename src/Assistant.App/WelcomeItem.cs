using Assistant.Core;

namespace Assistant.App;

/// <summary>
/// A suggestion under the greeting. Text: what goes in the box. Send: send it straight away, or leave it there to be
/// finished ("find my …"). Null text: help with selected text, which has its own flow.
/// </summary>
public sealed record Suggestion(string Label, string? Text, bool Send);

/// <summary>The greeting at the top of a chat, with a few real things to try.</summary>
public sealed class WelcomeItem
{
    public IReadOnlyList<Suggestion> Suggestions { get; } =
    [
        new(TroubleLabel.Text, TroubleLabel.Request, Send: true),
        new(Ui.T("Find a file", "Намери файл"), Ui.T("find my ", "намери ми "), Send: false),
        new(Ui.T("What did I do today?", "Какво правих днес?"), Ui.T("what did I do today?", "какво правих днес?"), Send: true),
        new(Ui.T("Set a timer", "Пусни таймер"), Ui.T("set a timer for ", "пусни таймер за "), Send: false),
        new(Ui.T("My to-do list", "Моите задачи"), Ui.T("my list", "моите задачи"), Send: true),
        new(Ui.T("Help with selected text", "Помощ с маркиран текст"), null, Send: false),
    ];
}

/// <summary>The "Something's wrong" button: in the interface's language, so the answer to it is too.</summary>
public static class TroubleLabel
{
    /// <summary>What it says without being asked follows the interface's language too.</summary>
    public static bool Bulgarian => Ui.Bulgarian;

    public static string Text => Bulgarian ? "Нещо не е наред" : "Something's wrong";
    public static string Request => Bulgarian ? "нещо не е наред" : "something's wrong";
}
