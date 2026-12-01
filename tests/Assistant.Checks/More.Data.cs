using Assistant.Core.Activity;
using Assistant.Core.Backup;
using Assistant.Core.Diagnostics;

namespace Assistant.Checks;

/// <summary>
/// The user's data kept safe: no part of a file path left in the app's log, backups that keep each folder's own copy
/// when the folder list changes, and exclusions that still hold when exclusions.json is broken.
/// </summary>
static partial class More
{
    static partial void Data(CheckFn check, string root, string cases)
    {
        LogPaths(check);
        try
        {
            BackupLabels(check, Path.Combine(root, "backup"));
            BrokenExclusions(check, Path.Combine(root, "exclusions"));
        }
        catch (Exception ex)
        {
            check("data: ran without errors", false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    static void LogPaths(CheckFn check)
    {
        void Same(string name, string text, string expected)
        {
            string got = DiagnosticLog.WithoutPaths(text);
            check($"log: {name}", got == expected, got);
        }
        Same("a path with spaces goes whole, the text after it stays",
             @"Could not open C:\Users\John Smith\Documents\cv.docx because it is in use",
             "Could not open <path> because it is in use");
        Same("a file name with spaces goes whole",
             @"C:\Users\John Smith\Documents\my taxes 2025.pdf failed", "<path> failed");
        Same("a network path with spaces goes whole",
             @"Couldn't reach \\server\Shared Files\Budget 2026.xlsx right now", "Couldn't reach <path> right now");
        Same("a quoted path with an apostrophe in it goes whole",
             @"Access to the path 'C:\Users\Dan O'Brien\notes.txt' is denied.", "Access to the path '<path>' is denied.");
        Same("a quoted network path goes whole",
             "Could not find file \"\\\\nas\\home\\John Smith\\a b.txt\".", "Could not find file '<path>'.");
        Same("a path with forward slashes and spaces goes whole",
             "C:/Users/John Smith/x.txt was moved", "<path> was moved");
        Same("ordinary text after a bare path stays",
             @"The process cannot access the file D:\Docs\CV.pdf because it is being used by another process.",
             "The process cannot access the file <path> because it is being used by another process.");
        Same("ordinary text stays", "Connection refused (localhost:11434) at 12:30", "Connection refused (localhost:11434) at 12:30");
    }

    static void BackupLabels(CheckFn check, string root)
    {
        // Two folders named Projects, as on C: and D:.
        string first = Path.Combine(root, "pc1", "Projects"), second = Path.Combine(root, "pc2", "Projects");
        string destination = Path.Combine(root, "usb");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(Path.Combine(second, "src"));
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(first, "plan.txt"), "first plan");
        File.WriteAllText(Path.Combine(first, "only-first.txt"), "1");
        File.WriteAllText(Path.Combine(second, "plan.txt"), "second plan, longer");
        File.WriteAllText(Path.Combine(second, "src", "main.cs"), "2");
        string pc = BackupEngine.PcFolder(destination);
        string current = Path.Combine(pc, BackupEngine.CurrentFolder), older = Path.Combine(pc, BackupEngine.OlderFolder);
        var now = new DateTime(2026, 12, 1, 9, 0, 0);
        int OlderFiles() => Directory.Exists(older) ? Directory.GetFiles(older, "*", SearchOption.AllDirectories).Length : 0;

        BackupOutcome made = BackupEngine.Run([first, second], destination, "data", now, CancellationToken.None);
        check("backup: two folders with the same name are both copied", made.Finished && made.Added == 4, made.Summary());

        BackupOutcome reordered = BackupEngine.Run([second, first], destination, "data", now.AddMinutes(1), CancellationToken.None);
        check("backup: the list reordered moves nothing to Older versions and copies nothing again",
              reordered.Finished && reordered.Added + reordered.Updated + reordered.Removed == 0 && OlderFiles() == 0, reordered.Summary());
        var labels = BackupEngine.Labels([first, second], pc).ToDictionary(item => item.Folder, item => item.Label);
        check("backup: each folder keeps its own copy",
              File.ReadAllText(Path.Combine(current, labels[first], "plan.txt")) == "first plan"
              && File.ReadAllText(Path.Combine(current, labels[second], "plan.txt")) == "second plan, longer",
              string.Join(", ", labels.Values));

        // A third Projects put first in the list gets a name of its own.
        string third = Path.Combine(root, "pc3", "Projects");
        Directory.CreateDirectory(third);
        File.WriteAllText(Path.Combine(third, "new.txt"), "3");
        BackupOutcome added = BackupEngine.Run([third, first, second], destination, "data", now.AddMinutes(2), CancellationToken.None);
        check("backup: a same-named folder added first copies only its own files",
              added.Finished && added.Added == 1 && added.Updated + added.Removed == 0 && OlderFiles() == 0, added.Summary());

        // A backup from before the names were saved: the same labels as then, so its copies still match.
        string oldDestination = Path.Combine(root, "old-usb");
        Directory.CreateDirectory(oldDestination);
        BackupEngine.Run([first, second], oldDestination, "old", now, CancellationToken.None);
        string oldPc = BackupEngine.PcFolder(oldDestination);
        string namesFile = Path.Combine(oldPc, "folder-names.json");
        bool hadNames = File.Exists(namesFile);
        File.Delete(namesFile);
        BackupOutcome again = BackupEngine.Run([first, second], oldDestination, "old", now.AddMinutes(1), CancellationToken.None);
        check("backup: one made before the names were saved still matches",
              hadNames && again.Finished && again.Added + again.Updated + again.Removed == 0
              && !Directory.Exists(Path.Combine(oldPc, BackupEngine.OlderFolder)), again.Summary());
        check("backup: its names are saved from then on", File.Exists(namesFile));
        BackupOutcome oldReordered = BackupEngine.Run([second, first], oldDestination, "old", now.AddMinutes(2), CancellationToken.None);
        check("backup: and then reordering it moves nothing",
              oldReordered.Finished && oldReordered.Added + oldReordered.Updated + oldReordered.Removed == 0, oldReordered.Summary());

        // A broken names file: the labels the folders had before, nothing moved.
        File.WriteAllText(namesFile, "{ \"C:\\\\Pro");
        BackupOutcome broken = BackupEngine.Run([first, second], oldDestination, "old", now.AddMinutes(3), CancellationToken.None);
        check("backup: a damaged names file moves nothing",
              broken.Finished && broken.Added + broken.Updated + broken.Removed == 0, broken.Summary());

        // Network folders: a name for one folder, never folders inside folders.
        char[] invalid = Path.GetInvalidFileNameChars();
        var network = BackupEngine.Labels([@"C:\Projects", @"\\server\share\Projects", @"\\nas\photos"]);
        check("backup: a network folder's label has no \\ in it",
              network.Count == 3 && network.All(item => item.Label.Length > 0 && item.Label.IndexOfAny(invalid) < 0),
              string.Join(" | ", network.Select(item => item.Label)));
        check("backup: a network folder with the same name says where it is",
              network[1].Label == "Projects (server share)", network[1].Label);
        var saved = BackupEngine.Labels([@"C:\Projects", @"\\server\share\Projects"], Path.Combine(root, "names-only"));
        check("backup: saved labels of network folders have no \\ in them either",
              saved.All(item => item.Label.IndexOfAny(invalid) < 0), string.Join(" | ", saved.Select(item => item.Label)));
    }

    static void BrokenExclusions(CheckFn check, string root)
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "exclusions.json");
        File.WriteAllText(file, "{ \"apps\": [\"KeePass.exe\", ");
        var broken = new Exclusions(file);
        check("exclusions: a broken file at startup still keeps password managers out", broken.IsExcluded("KeePass.exe", "Database"));
        var brokenTitles = new Exclusions(file);
        check("exclusions: … and private windows", brokenTitles.IsExcluded("msedge.exe", "New tab - InPrivate"));
        var brokenOther = new Exclusions(file);
        check("exclusions: … and nothing else", !brokenOther.IsExcluded("notepad.exe", "notes.txt"));

        File.WriteAllText(file, "{ \"apps\": [\"Game.exe\"], \"windowTitlesContaining\": [] }");
        var edited = new Exclusions(file);
        check("exclusions: a valid file is used as it is", edited.IsExcluded("Game.exe", "") && !edited.IsExcluded("KeePass.exe", "Database"));
    }
}
