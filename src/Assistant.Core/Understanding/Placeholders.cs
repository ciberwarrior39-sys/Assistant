using System.Text.RegularExpressions;

namespace Assistant.Core.Understanding;

/// <summary>
/// Text with names, email addresses and phone numbers swapped for placeholders ("[name 1]", "[email 1]"), and what
/// each one stands for. The real ones never leave this computer; <see cref="Restore"/> puts them back in the answer.
/// </summary>
public sealed record Masked(string Text, IReadOnlyDictionary<string, string> Real)
{
    public string Restore(string answer) =>
        Real.Aggregate(answer, (text, pair) => text.Replace(pair.Key, pair.Value, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The level-2 middle way for cloud chat: what a private answer said, with who and what it names hidden. Errs on
/// the side of hiding (a capitalised word mid-sentence counts as a name); the user sees the result before Send.
/// </summary>
public static partial class Placeholders
{
    public static Masked Hide(string text)
    {
        var real = new Dictionary<string, string>();
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<string, int>();

        string Token(string kind, string value)
        {
            if (tokens.TryGetValue(value, out string? token)) return token;
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
            token = $"[{kind} {counts[kind]}]";
            tokens[value] = token;
            real[token] = value;
            return token;
        }

        string hidden = Email().Replace(text, match => Token("email", match.Value));
        hidden = Phone().Replace(hidden, match => Token("number", match.Value));
        hidden = Name().Replace(hidden, match => NotNames.Contains(match.Value) ? match.Value : Token("name", match.Value));
        return new Masked(hidden, real);
    }

    // Capitalised words that are about time or the answer itself, never a person or a thing of the user's.
    static readonly HashSet<string> NotNames = new(StringComparer.Ordinal)
    {
        "I", "Today", "Tomorrow", "Yesterday", "Tonight", "This", "Next", "Last", "Your", "You", "The", "A", "An", "Before",
        "After", "That", "Here", "There", "Nothing", "No", "Yes", "From", "To", "In", "On", "At", "And", "Or", "It", "Its",
        "Subject", "Unread", "New", "Newest", "Re", "Fwd", "Fw", "All", "Day", "Week", "Monday", "Tuesday", "Wednesday",
        "Thursday", "Friday", "Saturday", "Sunday", "January", "February", "March", "April", "May", "June", "July",
        "August", "September", "October", "November", "December", "AM", "PM",
        "Днес", "Утре", "Вчера", "Имаш", "Нямаш", "Нищо", "От", "До", "И", "В", "На", "Тема", "Понеделник", "Вторник",
        "Сряда", "Четвъртък", "Петък", "Събота", "Неделя",
    };

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<![\w:])\+?\d[\d \-]{7,}\d(?![\w:])", RegexOptions.CultureInvariant)]
    private static partial Regex Phone();

    // A capitalised word ("Ivan", "GitHub"; "Soft Uni" is two), so "Today Ivan" hides only Ivan.
    [GeneratedRegex(@"(?<!\p{L})\p{Lu}\p{L}+(?!\p{L})", RegexOptions.CultureInvariant)]
    private static partial Regex Name();
}
