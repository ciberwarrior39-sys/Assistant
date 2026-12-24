using System.Text.RegularExpressions;
using Assistant.Core.Actions;
using Assistant.Core.Trouble;

namespace Assistant.Checks;

/// <summary>"I can't delete it" and "the update failed": what is said and offered for what was read.</summary>
static partial class More
{
    static partial void FilesAndUpdates(CheckFn check, string root, string cases)
    {
        // Product and file names stay as they are in either language, so the facts below use neutral ones.
        bool OneLanguage(ActionReply reply, bool bg) => bg
            ? !Regex.IsMatch(reply.Text, @"\b(?:the|and|is|you|it|to)\b", RegexOptions.IgnoreCase)
              && reply.Options.All(option => Regex.IsMatch(option.Label, @"\p{IsCyrillic}"))
            : !Regex.IsMatch(reply.Text + string.Concat(reply.Options.Select(option => option.Label)), @"\p{IsCyrillic}");
        int Closes(ActionReply reply) => reply.Options.Count(option => option.Intent is CloseApp);
        bool Restarts(ActionReply reply) => reply.Options.Any(option => option.Intent is PowerOff { Restart: true, Confirmed: false });

        var word = new FileHolder("Word", "WINWORD", HolderKind.App);
        var file = new FileFacts("a.docx");
        foreach (bool bg in new[] { false, true })
        {
            string lang = bg ? "bg" : "en";
            ActionReply Files(string name, FileFacts facts)
            {
                ActionReply reply = FileUseReport.Reply(facts, bg);
                check($"files {name} ({lang}): one language", OneLanguage(reply, bg), reply.Text);
                return reply;
            }

            ActionReply none = Files("no holder", file);
            check($"no holder: restart only ({lang})", Restarts(none) && none.Options.Count == 1);
            ActionReply one = Files("one holder", file with { Holders = [word] });
            check($"one holder: close it ({lang})", one.Options is [{ Intent: CloseApp { ProcessName: "WINWORD" } close }] && close.Bulgarian == bg);
            ActionReply many = Files("many", file with { Holders = [.. Enumerable.Range(1, 5).Select(i => word with { Name = "App" + i, ProcessName = "p" + i })] });
            check($"many holders: at most 3 buttons ({lang})", Closes(many) == 3 && many.Text.Contains("App5"));
            ActionReply hands = Files("hands off", file with { Holders = [word with { HandsOff = true }, new("Explorer", "explorer", HolderKind.Explorer)] });
            check($"hands off and explorer: never closed ({lang})", Closes(hands) == 0 && Restarts(hands) && hands.Text.Contains("Alt+P"));
            ActionReply service = Files("service", file with { Holders = [new("Search", "SearchIndexer", HolderKind.Service)] });
            check($"service: not closed ({lang})", Closes(service) == 0 && Restarts(service));
            ActionReply folder = Files("folder", file with { IsFolder = true, FilesChecked = 500, MoreFiles = true });
            check($"folder: says how many and about Explorer ({lang})", folder.Text.Contains("500") && folder.Text.Contains("Explorer"));
            ActionReply game = Files("game", file with { GameMode = true });
            check($"game: no look, no buttons ({lang})", game.Options.Count == 0);
            ActionReply windows = Files("windows", file with { Place = FilePlace.Windows, Holders = [word] });
            check($"Windows folder: no buttons ({lang})", windows.Options.Count == 0);
            Files("other places", file with { Place = FilePlace.Program });
            Files("other user", file with { Place = FilePlace.OtherUser });
            Files("flags", file with { ReadOnly = true, Synced = true, Busy = true });
            check($"gone and unplugged: no buttons ({lang})",
                Files("gone", file with { State = PathState.Gone }).Options.Count == 0 && Files("drive", file with { State = PathState.DriveMissing }).Options.Count == 0);
            check($"write-protected and no permission: no restart ({lang})",
                Files("protected", file with { WriteProtected = true }).Options.Count == 0 && Files("denied", file with { NoPermission = true }).Options.Count == 0);
            Files("unreadable", file with { Holders = null });
        }

        FilePlace Place(string path) => FileUseReport.PlaceOf(path, @"C:\Windows", [@"C:\Program Files", @"C:\ProgramData"], @"C:\Users\ann");
        check("places", Place(@"c:\windows\x") == FilePlace.Windows && Place(@"C:\Program Files\x") == FilePlace.Program
            && Place(@"C:\Users\bob\x") == FilePlace.OtherUser && Place(@"C:\Users\ann\x") == FilePlace.Ordinary
            && Place(@"C:\Users\Public\x") == FilePlace.Ordinary && Place(@"C:\WindowsOld\x") == FilePlace.Ordinary && Place(@"D:\x") == FilePlace.Ordinary);

        DateTime now = new(2026, 12, 20);
        const string Title = "2026-12 Cumulative Update (KB5000001) for x64-based Systems";
        UpdateEntry Entry(int result, int daysAgo, string title = Title, string id = "u1", int hresult = unchecked((int)0x800F081F)) =>
            new(id, title, now.AddDays(-daysAgo), result, hresult);
        var clean = new UpdateFacts([Entry(2, 1)], [], false, 100L << 30);
        ErrorAdvice advice = new("0x800F081F", "Meaning.", "Значение.", "Step.", "Стъпка.", "Storage", "ms-settings:storagesense");
        ErrorAdvice? Find(string code) => code == advice.Code ? advice : null;

        check("title without noise", UpdateReport.CleanTitle(Title) == "Cumulative Update (KB5000001)");
        foreach (bool bg in new[] { false, true })
        {
            string lang = bg ? "bg" : "en";
            ActionReply Updates(string name, UpdateFacts facts)
            {
                ActionReply reply = UpdateReport.Reply(facts, now, bg, Find);
                // Update titles are Windows' own words.
                check($"updates {name} ({lang}): one language", OneLanguage(reply with { Text = reply.Text.Replace("Cumulative Update", "") }, bg), reply.Text);
                check($"updates {name} ({lang}): at most 5 buttons", reply.Options.Count <= 5);
                return reply;
            }
            bool Troubleshoot(ActionReply reply) => reply.Options.Any(option => option.Intent is OpenSettings { Link: "ms-settings:troubleshoot" });

            check($"later success is fine ({lang})", !Troubleshoot(Updates("later", clean with { History = [Entry(4, 5), Entry(2, 2)] })));
            check($"success before the failure isn't ({lang})", Troubleshoot(Updates("earlier", clean with { History = [Entry(2, 5), Entry(4, 2)] })));
            ActionReply several = Updates("several", clean with { History = [Entry(4, 1), Entry(4, 3), Entry(5, 2, "Other", "u2", 5)] });
            check($"several failures: counted, advised, unknown code shown ({lang})",
                several.Text.Contains(bg ? "2 пъти" : "2 times") && several.Text.Contains("0x00000005") && several.Text.Contains(bg ? "Стъпка." : "Step."), several.Text);
            ActionReply old = Updates("old", clean with { History = [Entry(4, 40)] });
            check($"old failures ignored ({lang})", !Troubleshoot(old));
            check($"Defender failures not listed ({lang})",
                !Troubleshoot(Updates("defender", clean with { History = [Entry(4, 1, "Security Intelligence Update KB2267602")] })));
            ActionReply waiting = Updates("restart", new UpdateFacts([Entry(4, 1)], [], true, 5L << 30, now.AddDays(3)));
            check($"restart first, then space ({lang})", waiting.Text.StartsWith("Windows") && waiting.Text.IndexOf("20 GB") is > 0 and var space
                && space < waiting.Text.IndexOf("0x800F081F") && Restarts(waiting) && waiting.Options.Any(option => option.Intent is PcCheckUp), waiting.Text);
            Updates("no history", clean with { History = [] });
            check($"unreadable is said ({lang})", Updates("unreadable", new UpdateFacts(null, null, null, null)).Text.Length > 100);
            ActionReply install = Updates("install", clean with { Installs = [new("Foo", now.AddDays(-1), 1603)] });
            check($"failed install listed ({lang})", install.Text.Contains("Foo") && install.Text.Contains("1603") && Troubleshoot(install));
            ActionReply later = Updates("installed later", clean with { Installs = [new("Foo", now.AddDays(-2), 1603), new("Foo", now.AddDays(-1), 3010), new("Bar", now, 1602)] });
            check($"installed later or cancelled is fine ({lang})", !later.Text.Contains("Foo") && !later.Text.Contains("Bar"));

            ActionReply? known = UpdateReport.Explain(advice.Code, bg, Find);
            check($"explain known code ({lang})", known is { Options: [{ Intent: OpenSettings { Link: "ms-settings:storagesense" } }] } && OneLanguage(known, bg));
        }
        check("explain unknown code", UpdateReport.Explain("0x12345678", false, Find) is null);
    }
}
