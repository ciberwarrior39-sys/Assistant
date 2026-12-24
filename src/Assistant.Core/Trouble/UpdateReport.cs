using System.Globalization;
using System.Text.RegularExpressions;
using Assistant.Core.Actions;

namespace Assistant.Core.Trouble;

/// <summary>One line of Windows Update's history. Result and Operation are the Update Agent's numbers (2 succeeded, 4 failed; 1 install).</summary>
public sealed record UpdateEntry(string Id, string Title, DateTime When, int Result, int HResult, int Operation = 1);

/// <summary>A Windows update that keeps failing, and how often it was tried.</summary>
public sealed record FailingUpdate(string Title, int Times);

/// <summary>How a program's installation ended, from Windows Installer's event 1033.</summary>
public sealed record InstallEvent(string Product, DateTime When, int Status);

/// <summary>What was read about updates and installs; null: that part couldn't be read (PausedUntil: not paused).</summary>
public sealed record UpdateFacts(IReadOnlyList<UpdateEntry>? History, IReadOnlyList<InstallEvent>? Installs, bool? RestartPending,
    long? FreeBytes, DateTime? PausedUntil = null);

/// <summary>"The update failed": what failed, what has since worked, and what to try first.</summary>
public static partial class UpdateReport
{
    const long RoomForBigUpdates = 20L << 30;
    const int Shown = 3;
    static readonly TimeSpan Recent = TimeSpan.FromDays(30);

    [GeneratedRegex(@"^\d{4}-\d{2}\s+|\s+for (?:x64|ARM64|x86)-based Systems", RegexOptions.IgnoreCase)]
    private static partial Regex Noise();

    /// <summary>"2026-10 Cumulative Update … for x64-based Systems (KB1)" without the date and the processor type.</summary>
    public static string CleanTitle(string title) => Noise().Replace(title, "").Trim();

    [GeneratedRegex(@"\s*[(\[](?:KB\d+|[\d.]+)[)\]]|\s*-?\s*KB\d+|\s*\((?:Version|версия)[^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Edition();

    // The same update month after month: a newer month's cumulative update contains the older one.
    static string Family(string title) => Edition().Replace(CleanTitle(title), "").Trim();

    static bool IsDefender(string title) =>
        title.Contains("KB2267602", StringComparison.OrdinalIgnoreCase) || title.Contains("Security Intelligence Update", StringComparison.OrdinalIgnoreCase);

    static string Hex(int hresult) => "0x" + hresult.ToString("X8", CultureInfo.InvariantCulture);

    // 0 done, 3010 and 1641 done with a restart, 1602 the user cancelled.
    static bool Failed(InstallEvent install) => install.Status is not (0 or 3010 or 1641 or 1602);

    static string Date(DateTime when, bool bg) => when.ToString(bg ? "d.MM" : "d MMM", CultureInfo.InvariantCulture);

    /// <summary>The advice for one code, or null when it isn't known.</summary>
    public static ActionReply? Explain(string code, bool bg, Func<string, ErrorAdvice?>? find = null)
    {
        if ((find ?? ErrorCodes.Find)(code) is not { } advice)
        {
            // A blue screen's code, typed from the screen: "0x00000124".
            if (!code.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || !uint.TryParse(code.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint number)
                || StopCodes.Find(number) is not { } stop) return null;
            return new ActionReply(bg ? $"{code} е код от син екран ({stop.Name}). {stop.MeaningBg}\n\n{stop.StepBg}" : $"{code} is a blue screen code ({stop.Name}). {stop.Meaning}\n\n{stop.Step}")
            {
                Options = [new ActionOption(bg ? "Виж последните сривове" : "Look at the latest crashes", new RestartHistoryCheck(bg))],
            };
        }
        return new ActionReply(bg ? $"{code}: {advice.MeaningBg}\n\n{advice.StepBg}" : $"{code}: {advice.Meaning}\n\n{advice.Step}")
        {
            Options = advice.SettingsLink is { } link
                ? [new ActionOption(bg ? "Отвори настройките" : "Open the settings", new OpenSettings(advice.SettingsPage ?? "Settings", link, bg))]
                : [],
        };
    }

    // Newest entry per update decides: a later success means an earlier failure no longer matters.
    static List<(string Title, UpdateEntry Last, int Times, bool Fixed)> Failures(IEnumerable<UpdateEntry> entries, DateTime now)
    {
        List<UpdateEntry> history = entries.Where(entry => entry.Operation == 1).OrderByDescending(entry => entry.When).ToList();
        return history.Where(entry => now - entry.When <= Recent && entry.Result is 4 or 5)
            .GroupBy(entry => CleanTitle(entry.Title), StringComparer.OrdinalIgnoreCase)
            .Select(group => (Title: group.Key, Last: group.First(), Times: group.Count(),
                Fixed: history.Any(other => other.Result is 2 or 3 && other.When > group.First().When
                    && (other.Id == group.First().Id || Family(other.Title).Equals(Family(group.Key), StringComparison.OrdinalIgnoreCase)))))
            .ToList();
    }

    /// <summary>The updates that failed in the last 30 days and haven't gone in since. Not Defender's: new ones come several times a day.</summary>
    public static IReadOnlyList<FailingUpdate> StillFailing(IEnumerable<UpdateEntry> history, DateTime now) =>
        Failures(history, now).Where(update => !update.Fixed && !IsDefender(update.Title)).Select(update => new FailingUpdate(update.Title, update.Times)).ToList();

    public static ActionReply Reply(UpdateFacts facts, DateTime now, bool bg, Func<string, ErrorAdvice?>? find = null)
    {
        find ??= ErrorCodes.Find;
        var lines = new List<string>();
        var codes = new List<string>();

        List<(string Title, UpdateEntry Last, int Times, bool Fixed)> updates = Failures(facts.History ?? [], now);
        var failed = updates.Where(update => !update.Fixed && !IsDefender(update.Title)).ToList();
        var fine = updates.Where(update => update.Fixed && !IsDefender(update.Title)).ToList();

        List<InstallEvent> installs = (facts.Installs ?? []).OrderByDescending(install => install.When)
            .GroupBy(install => install.Product, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First()).Where(Failed).ToList();

        bool anyFailure = failed.Count > 0 || installs.Count > 0;
        bool lowSpace = facts.FreeBytes < RoomForBigUpdates;

        if (facts.RestartPending == true)
            lines.Add(bg
                ? "Windows чака рестарт, за да довърши обновяване. Първо рестартирай: това най-често оправя нещата."
                : "Windows is waiting for a restart to finish updating. Restart first: that fixes it most often.");
        else if (facts.RestartPending is null)
            lines.Add(bg ? "Не успях да проверя дали Windows чака рестарт." : "I couldn't check whether Windows is waiting for a restart.");
        if (lowSpace)
        {
            long free = facts.FreeBytes!.Value >> 30;
            lines.Add(bg
                ? $"На системния диск има само около {free} GB свободни. Големите актуализации може да искат около 20 GB, затова освободи място."
                : $"The system drive has only about {free} GB free. Big updates can need around 20 GB, so make some room.");
        }
        if (facts.PausedUntil is { } paused && paused > now)
            lines.Add(bg
                ? $"Актуализациите са на пауза до {Date(paused, true)}. Можеш да ги пуснеш от Windows Update."
                : $"Updates are paused until {Date(paused, false)}. You can resume them in Windows Update.");

        if (facts.History is null)
            lines.Add(bg ? "Не успях да прочета историята на Windows Update." : "I couldn't read the Windows Update history.");
        else if (facts.History.Count == 0)
            lines.Add(bg ? "Windows Update няма записана история." : "Windows Update has no history recorded.");
        else if (failed.Count > 0)
        {
            lines.Add((bg ? "Не се инсталираха (последните 30 дни):" : "Didn't install (last 30 days):") + string.Concat(failed.Take(Shown).Select(update =>
                $"\n- {update.Title} ({Date(update.Last.When, bg)}, {(bg ? "код" : "code")} {Hex(update.Last.HResult)}" +
                (update.Times > 1 ? (bg ? $", {update.Times} пъти" : $", {update.Times} times") : "") + ")")) +
                (failed.Count > Shown ? (bg ? $"\n- и още {failed.Count - Shown}" : $"\n- and {failed.Count - Shown} more") : ""));
            codes.AddRange(failed.Take(Shown).Select(update => Hex(update.Last.HResult)));
        }
        else
            lines.Add(bg ? "Не виждам неуспешни актуализации на Windows за последните 30 дни." : "I don't see any failed Windows updates in the last 30 days.");

        if (fine.Count > 0)
            lines.Add(bg
                ? $"Неуспешни отначало, но инсталирани по-късно (тях не ги мисли): {string.Join("; ", fine.Take(Shown).Select(update => update.Title))}."
                : $"Failed at first but installed later, so nothing to do there: {string.Join("; ", fine.Take(Shown).Select(update => update.Title))}.");
        if (failed.Count == 0 && updates.Any(update => !update.Fixed && IsDefender(update.Title)))
            lines.Add(bg
                ? "Имаше неуспешно обновяване на антивирусните дефиниции. Те излизат по няколко пъти на ден, така че обикновено се оправя само."
                : "A virus definitions update failed. New ones come several times a day, so it usually sorts itself out.");

        if (facts.Installs is null)
            lines.Add(bg ? "Не успях да прочета дневника за инсталиране на програми." : "I couldn't read the log of program installs.");
        else if (installs.Count > 0)
        {
            lines.Add((bg ? "Програми, чието инсталиране не стана (последните 14 дни):" : "Programs that failed to install (last 14 days):") +
                string.Concat(installs.Take(Shown).Select(install =>
                    $"\n- {install.Product} ({Date(install.When, bg)}, {(bg ? "код" : "code")} {install.Status})")));
            codes.AddRange(installs.Take(Shown).Select(install => install.Status.ToString(CultureInfo.InvariantCulture)));
        }

        var unknown = new List<string>();
        foreach (string code in codes.Distinct())
        {
            if (find(code) is { } advice)
                lines.Add(bg ? $"{code}: {advice.MeaningBg} {advice.StepBg}" : $"{code}: {advice.Meaning} {advice.Step}");
            else
                unknown.Add(code);
        }
        if (unknown.Count > 0)
            lines.Add(bg
                ? $"Нямам обяснение за {(unknown.Count == 1 ? "код" : "кодове")} {string.Join(", ", unknown)}. Рестартирай и пробвай пак; ако не стане, потърси кода в интернет."
                : $"I don't have an explanation for {(unknown.Count == 1 ? "code" : "codes")} {string.Join(", ", unknown)}. Restart and try again; if that fails, search for the code online.");

        if (failed.Count > 0)
            lines.Add(bg
                ? "Ако пак не стане, пусни инструмента на Windows за отстраняване на неизправности и избери този за Windows Update."
                : "If it still fails, run Windows' own troubleshooter and pick the one for Windows Update.");
        else if (!anyFailure && facts.RestartPending != true)
            lines.Add(bg
                ? "Ако нещо все пак не се инсталира, рестартирай компютъра и пробвай пак."
                : "If something still won't install, restart the PC and try again.");

        var options = new List<ActionOption>();
        if (facts.RestartPending == true || !lowSpace)
            options.Add(new ActionOption(bg ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bg)));
        if (lowSpace) options.Add(new ActionOption(bg ? "Освободи място" : "Free up space", new PcCheckUp(CheckUpKind.Space, bg)));
        options.Add(new ActionOption(bg ? "Отвори Windows Update" : "Open Windows Update", new OpenSettings("Windows Update", "ms-settings:windowsupdate", bg)));
        if (anyFailure)
            options.Add(new ActionOption(bg ? "Отстраняване на неизправности" : "Troubleshooter", new OpenSettings("Troubleshoot", "ms-settings:troubleshoot", bg)));
        return new ActionReply(string.Join("\n\n", lines)) { Options = options };
    }
}
