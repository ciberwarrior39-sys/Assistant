namespace Assistant.Checks;

/// <summary>
/// Checks that come with a change, one part per area, each in its own file (More.Reminders.cs, More.Calendar.cs and so
/// on). An area without its file adds nothing: the partial method below is then left out by the compiler.
/// </summary>
static partial class More
{
    public static (int Passed, int Failed) Run(string root, string cases, bool showAll)
    {
        int passed = 0, failed = 0;
        void Check(string name, bool ok, string detail = "")
        {
            if (ok)
            {
                passed++;
                if (showAll) Console.WriteLine($"ok    more: {name}");
            }
            else
            {
                failed++;
                Console.WriteLine($"FAIL  more: {name}  {detail}");
            }
        }

        Directory.CreateDirectory(root);
        Reminders(Check, Path.Combine(root, "reminders"), cases);
        Calendar(Check, Path.Combine(root, "calendar"), cases);
        Windows(Check, Path.Combine(root, "windows"), cases);
        Downloads(Check, Path.Combine(root, "downloads"), cases);
        Safety(Check, Path.Combine(root, "safety"), cases);
        Data(Check, Path.Combine(root, "data"), cases);
        Trouble(Check, Path.Combine(root, "trouble"), cases);
        Crashes(Check, Path.Combine(root, "crashes"), cases);
        Devices(Check, Path.Combine(root, "devices"), cases);
        FilesAndUpdates(Check, Path.Combine(root, "files-updates"), cases);
        Codes(Check, Path.Combine(root, "codes"), cases);
        BgOrganizer(Check, Path.Combine(root, "bg-organizer"), cases);
        BgAnswers(Check, Path.Combine(root, "bg-answers"), cases);
        BgFiles(Check, Path.Combine(root, "bg-files"), cases);
        HealthHardware(Check, Path.Combine(root, "health-hardware"), cases);
        HealthSoftware(Check, Path.Combine(root, "health-software"), cases);
        HealthFlow(Check, Path.Combine(root, "health-flow"), cases);
        return (passed, failed);
    }

    // Each takes the check function, a folder of its own to write in (not created yet) and the cases folder.
    static partial void Reminders(CheckFn check, string root, string cases);
    static partial void Calendar(CheckFn check, string root, string cases);
    static partial void Windows(CheckFn check, string root, string cases);
    static partial void Downloads(CheckFn check, string root, string cases);
    static partial void Safety(CheckFn check, string root, string cases);
    static partial void Data(CheckFn check, string root, string cases);
    static partial void Trouble(CheckFn check, string root, string cases);
    static partial void Crashes(CheckFn check, string root, string cases);
    static partial void Devices(CheckFn check, string root, string cases);
    static partial void FilesAndUpdates(CheckFn check, string root, string cases);
    static partial void Codes(CheckFn check, string root, string cases);
    static partial void BgOrganizer(CheckFn check, string root, string cases);
    static partial void BgAnswers(CheckFn check, string root, string cases);
    static partial void BgFiles(CheckFn check, string root, string cases);
    static partial void HealthHardware(CheckFn check, string root, string cases);
    static partial void HealthSoftware(CheckFn check, string root, string cases);
    static partial void HealthFlow(CheckFn check, string root, string cases);
}
