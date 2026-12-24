using System.Globalization;
using System.Text.RegularExpressions;

namespace Assistant.Core;

/// <summary>
/// The language the app's own answers are in: the one the user wrote or said the message in. AssistantService sets it at
/// the start of a turn (or of a pressed button) and everything answering that turn reads it here, also on other threads.
/// Text for a model, the log and saved files stays English.
/// </summary>
public static partial class ReplyLanguage
{
    static readonly AsyncLocal<bool> bulgarian = new();

    public static bool Bulgarian
    {
        get => bulgarian.Value;
        set => bulgarian.Value = value;
    }

    /// <summary>The one of the two that fits this turn.</summary>
    public static string T(string english, string inBulgarian) => Bulgarian ? inBulgarian : english;

    /// <summary>
    /// Whether a message is in Bulgarian. Names stay in their own script, so "Word не реагира" and "отвори Microsoft Word"
    /// are, while "remind me to call Мама" and "who wrote „Под игото“?" aren't.
    /// </summary>
    public static bool IsBulgarian(string text)
    {
        List<string> words = Words().Matches(Quoted().Replace(text, " ") is { } rest && rest.Any(char.IsLetter) ? rest : text).Select(match => match.Value).ToList();
        int cyrillic = words.Count(IsCyrillic);
        return cyrillic > 0 && (IsCyrillic(words[0]) || cyrillic * 2 >= words.Count);
    }

    static bool IsCyrillic(string word) => word[0] is >= '\u0400' and <= '\u04FF';

    static readonly string[] Days = ["неделя", "понеделник", "вторник", "сряда", "четвъртък", "петък", "събота"];
    static readonly string[] Months = ["януари", "февруари", "март", "април", "май", "юни", "юли", "август", "септември", "октомври", "ноември", "декември"];

    /// <summary>"Monday", "понеделник".</summary>
    public static string Day(DateTime date) => T(date.ToString("dddd", CultureInfo.InvariantCulture), Days[(int)date.DayOfWeek]);

    /// <summary>"on Monday", "в понеделник", "във вторник".</summary>
    public static string OnDay(DateTime date) => T("on ", date.DayOfWeek is DayOfWeek.Tuesday ? "във " : "в ") + Day(date);

    /// <summary>"3 March", "3 март".</summary>
    public static string DayMonth(DateTime date) => $"{date.Day} {T(date.ToString("MMMM", CultureInfo.InvariantCulture), Months[date.Month - 1])}";

    [GeneratedRegex(@"\p{L}[\p{L}\p{N}'’-]*")]
    private static partial Regex Words();

    [GeneratedRegex("\"[^\"]*\"|„[^“”\"]*[“”\"]|“[^”]*”|«[^»]*»")]
    private static partial Regex Quoted();
}
