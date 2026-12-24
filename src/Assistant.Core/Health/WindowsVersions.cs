namespace Assistant.Core.Health;

/// <summary>A Windows release and the last day it gets security updates, by edition. Business: Enterprise and Education.</summary>
public sealed record WindowsRelease(int Build, string Version, DateOnly HomeEnds, DateOnly BusinessEnds);

/// <summary>
/// Until when each Windows release gets security updates, from Microsoft's lifecycle pages (checked on 24 December 2026):
/// learn.microsoft.com/lifecycle/products/windows-11-home-and-pro, windows-11-enterprise-and-education and the same two for
/// Windows 10. Their times are Pacific, so "10/14/2026 6:59 AM" there is 13 October.
/// shortcut: a fixed list; a new Windows release needs a line here, until then it's reported as unknown.
/// </summary>
public static class WindowsVersions
{
    /// <summary>Extended security updates (ESU) for Windows 10 at home, extended by a year in June 2026: microsoft.com/windows/extended-security-updates.</summary>
    public static readonly DateOnly ExtendedEnds = new(2027, 10, 12);

    /// <summary>The first update only PCs with extended updates got is 19045.6575 (KB5068781); the last one for all is .6466 (KB5071959).</summary>
    public const int FirstExtendedRevision = 6575;

    public const int LastWindows10 = 19045;
    public const int FirstWindows11 = 22000;

    static readonly WindowsRelease[] Releases =
    [
        new(19041, "2004", new(2021, 12, 14), new(2021, 12, 14)),
        new(19042, "20H2", new(2022, 5, 10), new(2023, 5, 9)),
        new(19043, "21H1", new(2022, 12, 13), new(2022, 12, 13)),
        new(19044, "21H2", new(2023, 6, 13), new(2024, 6, 11)),
        new(19045, "22H2", new(2025, 10, 14), new(2025, 10, 14)),
        new(22000, "21H2", new(2023, 10, 10), new(2024, 10, 8)),
        new(22621, "22H2", new(2024, 10, 8), new(2025, 10, 14)),
        new(22631, "23H2", new(2025, 11, 11), new(2026, 11, 10)),
        new(26100, "24H2", new(2026, 10, 13), new(2027, 10, 12)),
        new(26200, "25H2", new(2027, 10, 12), new(2028, 10, 10)),
        new(28000, "26H1", new(2028, 3, 14), new(2029, 3, 13)),
        new(26300, "26H2", new(2028, 10, 10), new(2029, 10, 9)),
    ];

    public static WindowsRelease? Find(int build) => Array.Find(Releases, release => release.Build == build);

    /// <summary>The last day of security updates for an edition as the registry names it (EditionID); null when it's not in the list (long-term, server).</summary>
    public static DateOnly? Ends(int build, string edition) => Find(build) is not { } release ? null
        : edition.Contains("EnterpriseS", StringComparison.OrdinalIgnoreCase) ? null // long-term releases have dates of their own
        : IsHome(edition) ? release.HomeEnds
        : Starts(edition, "Enterprise") || Starts(edition, "Education") ? release.BusinessEnds
        : null;

    /// <summary>Home, Pro and what Microsoft treats like them (Pro Education, Pro for Workstations).</summary>
    public static bool IsHome(string edition) => Starts(edition, "Core") || Starts(edition, "Professional");

    /// <summary>"Windows 11 Home 25H2". The registry's own product name still says Windows 10 on 11.</summary>
    public static string Name(int build, string version, string edition)
    {
        string kind = Starts(edition, "Core") ? " Home" : Starts(edition, "Professional") ? " Pro"
            : Starts(edition, "Enterprise") ? " Enterprise" : Starts(edition, "Education") ? " Education" : "";
        return $"Windows {(build >= FirstWindows11 ? 11 : 10)}{kind} {Find(build)?.Version ?? version}".TrimEnd();
    }

    static bool Starts(string text, string start) => text.StartsWith(start, StringComparison.OrdinalIgnoreCase);
}
