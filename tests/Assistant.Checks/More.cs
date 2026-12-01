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
        return (passed, failed);
    }

    // Each takes the check function, a folder of its own to write in (not created yet) and the cases folder.
    static partial void Reminders(CheckFn check, string root, string cases);
    static partial void Calendar(CheckFn check, string root, string cases);
    static partial void Windows(CheckFn check, string root, string cases);
    static partial void Downloads(CheckFn check, string root, string cases);
    static partial void Safety(CheckFn check, string root, string cases);
    static partial void Data(CheckFn check, string root, string cases);
}
