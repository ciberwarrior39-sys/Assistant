using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace Assistant.Web.Models;

/// <summary>A policy page: its heading and lead in both languages, and the body with both languages in it (one is hidden by CSS).</summary>
public sealed record SourcePage(Text Heading, Text Lead, HtmlString Body);

/// <summary>One version from CHANGELOG.md. Its notes are HTML, already encoded.</summary>
public sealed record Release(string Version, string When, HtmlString[] Notes);

/// <summary>
/// Reads the app's own texts from the copies shipped next to the program (see Assistant.Web.csproj), so the site and the app can't disagree.
/// A missing part throws: the site is exported at build time, and a loud failure is the right result.
/// </summary>
public static partial class SourceFiles
{
    static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content", name));

    /// <param name="file">privacy.html or code-signing.html</param>
    /// <param name="lang">"en" or "bg": the language of the page, where the links in the body go.</param>
    public static SourcePage Page(string file, string lang)
    {
        string html = Read(file);
        int h1 = Once(html, "<h1>", file), h1End = Once(html, "</h1>", file);
        int lead = Once(html, "<p class=\"lead\">", file);
        int leadEnd = html.IndexOf("</p>", lead, StringComparison.Ordinal);
        int footer = Once(html, "<footer>", file);
        if (!(h1 < h1End && h1End < lead && lead < leadEnd && leadEnd < footer))
            throw new InvalidOperationException($"{file}: the heading, the lead and the footer are not in that order.");

        string heading = html[(h1 + "<h1>".Length)..h1End];
        string leadHtml = html[(lead + "<p class=\"lead\">".Length)..leadEnd];
        // The body is everything between the heading and the footer, without the heading and the lead.
        string body = html[(h1End + "</h1>".Length)..lead] + html[(leadEnd + "</p>".Length)..footer];

        return new SourcePage(
            new Text(Lang(heading, "en", file), Lang(heading, "bg", file)),
            new Text(Lang(leadHtml, "en", file), Lang(leadHtml, "bg", file)),
            new HtmlString(Href().Replace(body, match => $"href=\"{Target(match.Groups[1].Value, lang, file)}\"")));
    }

    /// <summary>The versions, newest first, without the ones marked "in progress".</summary>
    public static Release[] Changelog()
    {
        var sections = new List<(string Heading, List<string> Bullets)>();
        foreach (string line in Read("CHANGELOG.md").Split('\n').Select(line => line.TrimEnd('\r')))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
                sections.Add((line[3..], new List<string>()));
            else if (sections.Count == 0)
                continue; // the text above the first version
            else if (line.StartsWith("- ", StringComparison.Ordinal))
                sections[^1].Bullets.Add(line[2..]);
            else if (line.Trim().Length > 0)
            {
                // A bullet may go on over the following lines.
                if (sections[^1].Bullets.Count == 0)
                    throw new InvalidOperationException($"CHANGELOG.md: text before the first bullet of \"## {sections[^1].Heading}\": {line.Trim()}");
                sections[^1].Bullets[^1] += " " + line.Trim();
            }
        }

        var releases = new List<Release>();
        foreach ((string heading, List<string> bullets) in sections)
        {
            Match match = VersionHeading().Match(heading);
            if (!match.Success)
                throw new InvalidOperationException($"CHANGELOG.md: \"## {heading}\" isn't \"## version (date)\".");
            if (heading.Contains("in progress", StringComparison.OrdinalIgnoreCase)) continue;
            releases.Add(new Release(match.Groups[1].Value, match.Groups[2].Value, bullets.Select(Format).ToArray()));
        }
        if (releases.Count == 0) throw new InvalidOperationException("CHANGELOG.md has no version to show.");
        return releases.ToArray();
    }

    static int Once(string html, string text, string file)
    {
        int at = html.IndexOf(text, StringComparison.Ordinal);
        if (at < 0 || html.IndexOf(text, at + 1, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException($"{file} must contain {text} exactly once.");
        return at;
    }

    /// <summary>The text of the span of one language. Nested spans are counted, so it ends at its own closing tag.</summary>
    static string Lang(string html, string lang, string file)
    {
        string open = $"<span class=\"{lang}\">";
        int start = Once(html, open, file) + open.Length;
        int depth = 1;
        foreach (Match tag in SpanTag().Matches(html, start))
        {
            depth += tag.Value[1] == '/' ? -1 : 1;
            if (depth > 0) continue;
            string text = html[start..tag.Index];
            if (text.Contains('<') || text.Contains('&'))
                throw new InvalidOperationException($"{file}: the {lang} heading or lead has markup in it; they must be plain text.");
            return text;
        }
        throw new InvalidOperationException($"{file}: the {lang} span is never closed.");
    }

    /// <summary>The page's links: the download page, the other policy page, and outside addresses. Anything else is an error.</summary>
    static string Target(string href, string lang, string file) => href switch
    {
        "privacy.html" => $"/{lang}/privacy/",
        "code-signing.html" => $"/{lang}/code-signing/",
        "./" => $"/{lang}/download/",
        _ when href.StartsWith("./#", StringComparison.Ordinal) => $"/{lang}/download/{href[2..]}",
        _ when href.StartsWith("https://", StringComparison.Ordinal) => href,
        _ => throw new InvalidOperationException($"{file} links to \"{href}\", which the site doesn't know."),
    };

    /// <summary>Encodes the text first, then turns only **bold** and `code` into tags.</summary>
    static HtmlString Format(string bullet)
    {
        string html = WebUtility.HtmlEncode(bullet);
        return new HtmlString(CodeText().Replace(BoldText().Replace(html, "<strong>$1</strong>"), "<code>$1</code>"));
    }

    [GeneratedRegex("^(\\S+) \\((.+)\\)$")]
    private static partial Regex VersionHeading();

    [GeneratedRegex("\\*\\*(.+?)\\*\\*")]
    private static partial Regex BoldText();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex CodeText();

    [GeneratedRegex("<span\\b[^>]*>|</span>")]
    private static partial Regex SpanTag();

    [GeneratedRegex("href=\"([^\"]*)\"")]
    private static partial Regex Href();
}
