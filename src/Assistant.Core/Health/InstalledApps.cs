using System.Text.RegularExpressions;

namespace Assistant.Core.Health;

/// <summary>One entry of Windows' list of installed programs. Hidden: marked as a component, or a part or update of another program.</summary>
public sealed record InstalledEntry(string Name, bool Hidden);

/// <summary>Turns Windows' list of installed programs into the names of the apps a person would recognise.</summary>
public static partial class InstalledApps
{
    public static IReadOnlyList<string> Names(IEnumerable<InstalledEntry> entries) => entries
        .Where(entry => !entry.Hidden && !NotApps().IsMatch(entry.Name))
        .Select(entry => Clean(entry.Name))
        .Where(name => name.Length > 1)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>"7-Zip 23.01 (x64)" is "7-Zip"; "Mozilla Firefox (x64 bg)" is "Mozilla Firefox".</summary>
    public static string Clean(string name) => Spaces().Replace(Version().Replace(Extras().Replace(name, " "), ""), " ").Trim(' ', '-', ',');

    // Updates (KB…), runtimes and drivers.
    [GeneratedRegex(@"\bKB\d{6,}|redistributable|\bruntimes?\b|\bdrivers?\b|(?<!\w)\.NET\b|WebView2|\bchipset\b|\bSDK\b|\bVisual C\+\+|\bVulkan\b|\bDirectX\b|^Java(?:\(TM\)|\s+\d|\s+SE)|^Java Auto Updater|update health tools|^(?:Security )?Update for|language pack|^Realtek|^Intel\(R\)|^NVIDIA (?!GeForce|App\b|Broadcast)", RegexOptions.IgnoreCase)]
    private static partial Regex NotApps();

    [GeneratedRegex(@"\s*[(\[](?:[^)\]]*\b(?:x64|x86|64[- ]?bit|32[- ]?bit|arm64|user|machine|remove only)\b[^)\]]*|[\d.]+|[a-z]{2}-[A-Z]{2})[)\]]|\s+-\s+[a-z]{2}-[a-z]{2}\b|\s+(?:x64|x86|64-bit|32-bit)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Extras();

    // A version at the end ("version 1.2", "v3.4.5", "23.01"), not a year or number that is part of the name ("Office 2021", "Left 4 Dead 2").
    [GeneratedRegex(@"\s+(?:(?:version|версия)\s+v?\d[\w.]*|v?\d+(?:\.\w+)+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Version();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
