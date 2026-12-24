using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Health;
using Assistant.Core.Trouble;

namespace Assistant.App.Health;

/// <summary>
/// The full check-up's software half: security, Windows, crashes, startup, installed apps. Only reads; what it means and what
/// is said is in <see cref="SoftwareRules"/>.
/// </summary>
static class SoftwareProbe
{
    /// <summary>All of it is local and takes seconds, so it's the same by itself every week as when asked.</summary>
    public static async Task<IReadOnlyList<HealthFinding>> RunAsync(HealthRun run, bool bg, CancellationToken ct)
    {
        Task<SecurityFacts> security = SecurityStatus.ReadAsync(ct);
        Task<List<UpdateEntry>?> history = UpdateCheck.Limited(UpdateCheck.History, ct);
        Task<List<PcStop>?> stops = CrashHistory.StopsAsync(SoftwareRules.Days, ct);
        Task<List<CrashedApp>?> crashed = CrashHistory.CrashedAsync(ct, SoftwareRules.Days);
        Task<IReadOnlyList<HealthFinding>> loads = Task.Run(() => AppLoads.Findings(bg), ct);
        Task<HealthFinding> startup = Task.Run(() => SoftwareRules.Startup(CheckUp.StartupEntries().Where(entry => entry.Enabled)
            .Select(entry => new StartupItem(entry.Name, entry.Entry, entry.InStartupFolder, entry.Changeable)).ToList(), bg), ct);

        DateTime now = DateTime.Now;
        IReadOnlyList<HealthFinding> findings =
        [
            .. SoftwareRules.Security(await security, bg),
            SoftwareRules.Windows(WindowsVersion(), now, bg),
            SoftwareRules.RestartNeeded(UpdateCheck.RestartPending(), TimeSpan.FromMilliseconds(Environment.TickCount64), bg),
            SoftwareRules.Updates(await history is { } entries ? UpdateReport.StillFailing(entries, now) : null, bg),
            SoftwareRules.Stops(await stops, now, bg),
            SoftwareRules.Crashes(await crashed, now, bg),
            await startup,
            .. await loads,
        ];
        DiagnosticLog.Info($"Software check-up: {string.Join(", ", findings.GroupBy(finding => finding.Level).Select(level => $"{level.Count()} {level.Key}"))}");
        return findings;
    }

    /// <summary>Names of the installed apps, for the local model's look at them. No Windows parts, drivers or runtimes.</summary>
    public static Task<IReadOnlyList<string>> InstalledAppsAsync(CancellationToken ct) => Task.Run(() => InstalledApps.Names(Installed()), ct);

    /// <summary>Outdated apps, from winget's list. Goes online (Microsoft's winget list), so only when the user asked.</summary>
    public static Task<IReadOnlyList<HealthFinding>> AppUpdatesAsync(bool bg, CancellationToken ct) => WingetUpdates.FindAsync(bg, ct);

    /// <summary>Microsoft Defender's quick scan: minutes. Stopping (ct) stops the scan too, and throws as usual.</summary>
    public static Task<HealthFinding> DefenderScanAsync(bool bg, CancellationToken ct) => DefenderScan.RunAsync(bg, ct);

    public static Task<ActionReply> UpdateAppAsync(UpdateApp update, CancellationToken ct) => WingetUpdates.UpdateAsync(update, ct);

    /// <summary>Notes how much memory each app uses, for "too heavy for this PC" over days. Called every 10 minutes, never during games. Takes a moment: not on the UI thread.</summary>
    public static void SampleApps() => AppLoads.Sample();

    static WindowsFacts? WindowsVersion()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return key is null ? null : new WindowsFacts(Environment.OSVersion.Version.Build, key.GetValue("UBR") as int? ?? 0,
                key.GetValue("DisplayVersion") as string ?? key.GetValue("ReleaseId") as string ?? "", key.GetValue("EditionID") as string ?? "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    // Windows' list of installed programs: for everyone (64- and 32-bit) and for this user.
    static List<InstalledEntry> Installed()
    {
        var entries = new List<InstalledEntry>();
        foreach ((RegistryHive hive, RegistryView view) in new[]
                 { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Default) })
        {
            try
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey? list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (string name in list?.GetSubKeyNames() ?? [])
                {
                    using RegistryKey? app = list!.OpenSubKey(name);
                    if (app?.GetValue("DisplayName") is not string shown) continue;
                    // ParentKeyName and ReleaseType ("Security Update") mark updates of another program.
                    entries.Add(new InstalledEntry(shown, app.GetValue("SystemComponent") is 1 || app.GetValue("ParentKeyName") is string { Length: > 0 }
                        || app.GetValue("ReleaseType") is string { Length: > 0 }));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                DiagnosticLog.Error("Couldn't read the installed programs", ex);
            }
        }
        return entries;
    }
}
