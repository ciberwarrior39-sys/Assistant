using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Assistant.Core.Health;

/// <summary>
/// Reads the table "winget upgrade" prints. The headers are translated and names contain spaces, so the columns are found
/// by where they start on the screen (a Chinese or Japanese character is two wide), not by their titles.
/// </summary>
public static partial class WingetTable
{
    const int NeededColumns = 4; // name, id, installed, available; a fifth (source) isn't always there

    /// <summary>The apps in the table, or in all of them: apps that update only by name come in a second one. Empty: no table, so nothing to update.</summary>
    public static IReadOnlyList<AppUpdate> Parse(string output)
    {
        List<string> lines = output.Split('\n').Select(Clean).ToList();
        var updates = new List<AppUpdate>();
        for (int i = 1; i + 1 < lines.Count; i++)
        {
            if (!Rule().IsMatch(lines[i])) continue;
            List<int> starts = Columns(lines[i - 1], lines[i + 1]);
            if (starts.Count < NeededColumns) continue;
            while (i + 1 < lines.Count && Row(lines[i + 1], starts) is { } update)
            {
                updates.Add(update);
                i++;
            }
        }
        return updates.DistinctBy(update => (update.Id, update.Installed)).ToList();
    }

    /// <summary>Whether the id is whole and holds nothing but what winget's ids are made of, so it may go on a command line.</summary>
    public static bool IsId(string id) => Id().IsMatch(id);

    // What is left on screen: a spinner and progress bars are drawn over by going back to the line's start.
    static string Clean(string line)
    {
        line = Escape().Replace(line, "").TrimEnd('\r', ' ').TrimStart('\uFEFF');
        return line[(line.LastIndexOf('\r') + 1)..];
    }

    // Where a word of the header starts and the first app has a value starting too. Korean headers have a space inside
    // ("장치 ID"), but no app's value starts there.
    static List<int> Columns(string header, string first)
    {
        string head = Wide(header), row = Wide(first);
        return Enumerable.Range(0, head.Length)
            .Where(at => head[at] != ' ' && (at == 0 || head[at - 1] == ' ') && at < row.Length && row[at] != ' ' && (at == 0 || row[at - 1] == ' '))
            .ToList();
    }

    // Null when the line isn't a row: "3 upgrades available." or an empty line.
    static AppUpdate? Row(string line, List<int> starts)
    {
        string row = Wide(line);
        if (row.Length <= starts[NeededColumns - 1] || starts.Any(at => at > 0 && at < row.Length && row[at - 1] != ' ')) return null;
        string Cell(int column) => row[starts[column]..(column + 1 < starts.Count ? Math.Min(starts[column + 1], row.Length) : row.Length)].Replace(Filler, "").Trim();
        string name = Cell(0), id = Cell(1), installed = Cell(2), available = Cell(3);
        return name.Length == 0 || id.Length == 0 || id.Contains(' ') || installed.Length == 0 || available.Length == 0 || !available.Any(char.IsAsciiDigit)
            ? null
            : new AppUpdate(name, id, installed, available);
    }

    const string Filler = "\0";

    // One char per screen column: a filler after each wide character, and none for accents that sit on the letter before.
    static string Wide(string line)
    {
        var text = new StringBuilder(line.Length);
        foreach (char c in line.Normalize(NormalizationForm.FormC))
        {
            if (char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format) continue;
            text.Append(c);
            if (IsWide(c)) text.Append(Filler);
        }
        return text.ToString();
    }

    // shortcut: the East Asian blocks only; emoji are two chars and two columns, so they fit by themselves.
    static bool IsWide(char c) => c is >= '\u1100' and <= '\u115F' or >= '\u2E80' and <= '\uA4CF' or >= '\uAC00' and <= '\uD7A3'
        or >= '\uF900' and <= '\uFAFF' or >= '\uFE30' and <= '\uFE6F' or >= '\uFF00' and <= '\uFF60' or >= '\uFFE0' and <= '\uFFE6';

    [GeneratedRegex(@"^-{20,}$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)")]
    private static partial Regex Escape();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9+_-]*(?:\.[A-Za-z0-9+_-]+)+\z")]
    private static partial Regex Id();
}
