namespace Assistant.Web;

/// <summary>What the whole site shares. A new name or address is changed here only.</summary>
public static class Site
{
    public const string Name = "Assistant";
    public const string Repo = "https://github.com/ciberwarrior39-sys/Assistant";
    public const string Releases = Repo + "/releases";
    public const string Installer = Releases + "/latest/download/DesktopAssistant-win-Setup.exe";
    public const string FeedbackForm = "https://tally.so/r/Z9jQ2y";

    /// <summary>The address it will live at, such as https://name.pages.dev. Null until it's chosen: search-engine tags and the sitemap wait for it.</summary>
    public static readonly string? Address = null;
}

/// <summary>A text in both of the site's languages.</summary>
public sealed record Text(string En, string Bg)
{
    public string In(bool bulgarian) => bulgarian ? Bg : En;
}
