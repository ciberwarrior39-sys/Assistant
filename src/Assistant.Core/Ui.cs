using System.Globalization;

namespace Assistant.Core;

/// <summary>
/// The language of the app's own windows, menus and notes (Settings > Language), chosen once at the start.
/// What it answers in the chat follows the message instead: see <see cref="ReplyLanguage"/>.
/// </summary>
public static class Ui
{
    public static bool Bulgarian { get; private set; }

    /// <param name="setting">"en", "bg", or "auto": the language Windows itself is shown in.</param>
    public static void Use(string setting) =>
        Bulgarian = setting == "bg" || (setting != "en" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "bg");

    public static string T(string english, string bulgarian) => Bulgarian ? bulgarian : english;

    /// <summary>A Settings page's name as its tab shows it, from its English one. Every hint uses this, so it names what's on the screen.</summary>
    public static string Page(string english) => T(english, english switch
    {
        "Character" => "Герой",
        "Chat bubble" => "Чат",
        "Voice" => "Глас",
        "Features" => "Възможности",
        "Shortcuts" => "Клавишни комбинации",
        "Performance" => "Производителност",
        "Backups" => "Резервни копия",
        "Calendar and mail" => "Календар и поща",
        "Privacy and cloud" => "Поверителност и облак",
        "Startup and updates" => "Стартиране и обновяване",
        "What's new" => "Какво е новото",
        _ => throw new ArgumentException($"No Settings page is called {english}."),
    });

    /// <summary>
    /// "Settings > Voice" as it's written on the screen, whatever language the answer around it is in:
    /// with an English interface a Bulgarian answer still says "Settings > Voice".
    /// </summary>
    public static string Path(string englishPage) => T("Settings", "Настройки") + " > " + Page(englishPage);
}
