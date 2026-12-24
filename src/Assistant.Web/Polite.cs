using System.Text.RegularExpressions;

namespace Assistant.Web;

/// <summary>
/// The app says „ти“, the site says „вие“. The advice for error codes comes from the app, so its Bulgarian verbs are changed here.
/// New advice with a verb that isn't in the list keeps „ти“: add the verb.
/// </summary>
public static partial class Polite
{
    static readonly Dictionary<string, string> Forms = new()
    {
        ["ти прекъсна"] = "прекъснахте", ["си добавил"] = "сте добавили", ["си инсталирал"] = "сте инсталирали", ["не ти"] = "не ви",
        ["искаш"] = "искате", ["ползваш"] = "ползвате", ["ползваше"] = "ползвахте",
        ["виж"] = "вижте", ["дай"] = "дайте", ["забележи"] = "забележете", ["затвори"] = "затворете", ["изключи"] = "изключете", ["изчакай"] = "изчакайте",
        ["инсталирай"] = "инсталирайте", ["копирай"] = "копирайте", ["напиши"] = "напишете", ["натисни"] = "натиснете", ["обнови"] = "обновете",
        ["опитай"] = "опитайте", ["освободи"] = "освободете", ["остави"] = "оставете", ["отвори"] = "отворете", ["помоли"] = "помолете", ["попитай"] = "попитайте",
        ["премахни"] = "премахнете", ["провери"] = "проверете", ["пускай"] = "пускайте", ["пусни"] = "пуснете", ["рестартирай"] = "рестартирайте",
        ["свали"] = "свалете", ["тествай"] = "тествайте",
    };

    public static string Say(string text) => Verbs().Replace(text, match =>
    {
        string polite = Forms[match.Value.ToLowerInvariant()];
        return char.IsUpper(match.Value[0]) ? char.ToUpperInvariant(polite[0]) + polite[1..] : polite;
    });

    // Not after „да“, „се“, „техник“ or „Windows“ ("нека техник провери", "Windows свали"), and not the noun „въздушните отвори“.
    [GeneratedRegex(@"(?<!\b(?:да|се|техник|Windows|въздушните) )\b(?:ти прекъсна|си добавил|си инсталирал|не ти|искаш|ползваше?|виж|дай|забележи|затвори|изключи|изчакай|инсталирай|копирай|напиши|натисни|обнови|опитай|освободи|остави|отвори|помоли|попитай|премахни|провери|пускай|пусни|рестартирай|свали|тествай)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Verbs();
}
