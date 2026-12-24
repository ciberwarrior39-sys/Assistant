using Assistant.Core.Actions;

namespace Assistant.Core.Health;

/// <summary>
/// Whether the user's files have a recent copy, for the full check-up. Only this app's own backups are known, so "none"
/// is worth knowing, not a warning: OneDrive or another program may be doing it.
/// </summary>
public static class BackupRules
{
    const int NoteDays = 7;      // the daily backup has missed a week
    const int WarningDays = 30;  // a month of work would be lost

    public static HealthFinding Finding(bool isSetUp, DateTime? lastUtc, DateTime? setUpUtc, DateTime nowUtc, bool bg)
    {
        HealthFinding Make(HealthLevel level, string title, string detail, string fact, params ActionOption[] options) =>
            new("backup", HealthArea.Security, level, title, detail, fact) { Options = options };

        var backUp = new ActionOption(bg ? "Архивирай сега" : "Back up now", new BackupNow());
        if (!isSetUp)
            return Make(HealthLevel.Note, bg ? "Резервните копия не са настроени" : "Backups aren't set up",
                bg ? "Не копирам файловете ти никъде. Ако не ползваш OneDrive или друга програма за копия, снимките и документите ти ги има само на този компютър."
                   : "I'm not copying your files anywhere. Unless you use OneDrive or another backup program, your photos and documents exist only on this PC.",
                "This app's backups are not set up; whether another program makes copies is unknown.",
                new ActionOption(bg ? "Настрой копията" : "Set up backups", new SetUpBackups()));

        int days = Math.Max(0, (int)(nowUtc - (lastUtc ?? setUpUtc ?? nowUtc)).TotalDays);
        HealthLevel level = days >= WarningDays ? HealthLevel.Warning : days >= NoteDays || lastUtc is null ? HealthLevel.Note : HealthLevel.Good;
        if (lastUtc is null)
            return Make(level, bg ? "Още няма завършено резервно копие" : "No backup has finished yet",
                bg ? "Копията са настроени, но още нито едно не е завършило. Включи диска за тях и ги пусни."
                   : "Backups are set up, but none has finished yet. Plug in the backup drive and start one.",
                $"Backups were set up {days} days ago but none has finished.", backUp);

        string ago = days == 0 ? (bg ? "в последното денонощие" : "within the last day")
            : bg ? $"преди {(days == 1 ? "1 ден" : $"{days} дни")}" : $"{days} day{(days == 1 ? "" : "s")} ago";
        return level == HealthLevel.Good
            ? Make(level, bg ? "Има скорошно резервно копие" : "There's a recent backup",
                bg ? $"Последното копие е отпреди {(days <= 1 ? "по-малко от два дни" : $"{days} дни")}." : $"The last backup finished {ago}.", $"Last backup {days} days ago.")
            : Make(level, bg ? "Резервното копие е старо" : "The backup is old",
                bg ? $"Последното копие е отпреди {days} дни. Каквото е ново оттогава, го има само на този компютър. Включи диска за копията и пусни ново."
                   : $"The last backup finished {ago}. Anything newer exists only on this PC. Plug in the backup drive and start a new one.",
                $"Last backup {days} days ago.", backUp);
    }
}
