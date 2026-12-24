using System.Text.RegularExpressions;
using Assistant.Core;
using Assistant.Core.Actions;
using Assistant.Core.Backup;

namespace Assistant.Checks;

/// <summary>Files, zips and backups answer in Bulgarian when asked in Bulgarian, and in the same English otherwise.</summary>
static partial class More
{
    static partial void BgFiles(CheckFn check, string root, string cases)
    {
        static bool NoEnglish(string text) => !Regex.IsMatch(text, @"\b(?:the|and|is|it|to|of|file|free)\b", RegexOptions.IgnoreCase);
        string[] denied = [@"C:\Windows"];
        (string, long, long)[] zipped = [("a.pdf.exe", 10, 10), ("b.exe", 10, 10), ("c.bat", 10, 10), ("d.bat", 10, 10), ("e.bat", 10, 10)];
        var one = new BackupOutcome { Added = 1, Removed = 1, Skipped = 1, Bytes = 3 << 20 };
        var two = new BackupOutcome { Added = 2, Removed = 2, Skipped = 2 };

        string english = one.Summary();
        try
        {
            ReplyLanguage.Bulgarian = true;
            string path = FilePlaces.Problem(@"C:\Windows\x", @"C:\Users\Me", @"C:\", denied) ?? "";
            check("bg: why a place is refused", path.Length > 0 && NoEnglish(path), path);
            string card = ZipSafety.Describe(ZipSafety.Inspect(zipped), threat: null);
            check("bg: the zip card", NoEnglish(card) && card.Contains("4 програми или скрипта") && card.Contains("и още 1") && card.Contains("прилича на документ"), card);
            check("bg: a zip that isn't unpacked", ZipSafety.Inspect([("../x", 1, 1)]).Danger is { } danger && NoEnglish(danger));
            check("bg: one and several in a backup",
                  one.Summary().Contains("1 нов или променен файл (3 MB)") && one.Summary().Contains("1 зает,")
                  && two.Summary().Contains("2 нови или променени файла") && two.Summary().Contains("2 заети"), one.Summary() + " | " + two.Summary());
            check("bg: the summary kept in English stays English", one.Summary(false) == english, one.Summary(false));
        }
        finally
        {
            ReplyLanguage.Bulgarian = false;
        }
        check("bg: English backup summary unchanged",
              english == "1 new or changed file (3 MB); 1 deleted on the PC (kept 30 days in Older versions); 1 in use, tried again next time.", english);
    }
}
