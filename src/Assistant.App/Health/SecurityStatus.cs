using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Assistant.Core.Diagnostics;
using Assistant.Core.Health;

namespace Assistant.App.Health;

/// <summary>
/// What protects this PC, read without administrator rights: Windows Security Center (antivirus, firewall), Defender's own
/// status and log, and the UAC setting. Found threats come from Defender's log: its list of detections may be hidden from
/// standard users, and an empty list would look like good news.
/// </summary>
static class SecurityStatus
{
    const string DefenderId = "{D68DDC3A-831F-4fae-9E44-DA132C1ACF46}"; // Defender's entry in Security Center, the same everywhere
    const uint FirewallProvider = 0x1, AntivirusProvider = 0x4;         // WSC_SECURITY_PROVIDER
    const int Good = 0, Poor = 2, Snoozed = 3;                          // WSC_SECURITY_PROVIDER_HEALTH; 1: not monitored
    const int LongestScanAge = 3650;                                    // "never" is a huge number

    public static async Task<SecurityFacts> ReadAsync(CancellationToken ct)
    {
        Task<List<AntivirusProduct>?> products = UpdateCheck.Limited(Products, ct);
        Task<DefenderStatus?> defender = UpdateCheck.Limited(Defender, ct);
        Task<List<ThreatEvent>?> threats = ThreatsAsync(DateTime.Now.AddDays(-SoftwareRules.Days), ct);
        Task<Verdict?> verdict = UpdateCheck.Limited(() => new Verdict(Health(AntivirusProvider), Health(FirewallProvider)), ct);
        return new SecurityFacts(await products, (await verdict)?.Antivirus, await defender, await threats, (await verdict)?.Firewall, Uac());
    }

    public static Task<List<ThreatEvent>?> ThreatsAsync(DateTime since, CancellationToken ct) => UpdateCheck.Limited(() => Threats(since), ct);

    sealed record Verdict(bool? Antivirus, bool? Firewall);

    static List<AntivirusProduct>? Products() =>
        Wmi.Query(@"root\SecurityCenter2", "SELECT * FROM AntiVirusProduct", "displayName", "productState", "instanceGuid")?
            .Select(row => new AntivirusProduct(row["displayName"] as string ?? "?", Number(row["productState"]) ?? 0,
                string.Equals(row["instanceGuid"] as string, DefenderId, StringComparison.OrdinalIgnoreCase) || row["displayName"] is "Windows Defender" or "Microsoft Defender Antivirus"))
            .ToList();

    static DefenderStatus? Defender()
    {
        if (Wmi.Query(@"root\Microsoft\Windows\Defender", "SELECT * FROM MSFT_MpComputerStatus",
                "RealTimeProtectionEnabled", "AntivirusSignatureAge", "QuickScanAge", "FullScanAge") is not [var row, ..]) return null;
        int?[] scans = [Age(row["QuickScanAge"]), Age(row["FullScanAge"])];
        return new DefenderStatus(row["RealTimeProtectionEnabled"] as bool?, Age(row["AntivirusSignatureAge"]), scans.Min());
    }

    static int? Age(object? value) => Number(value) is >= 0 and <= LongestScanAge and { } days ? days : null;

    // WMI hands unsigned numbers to scripts as signed ones; a bigger one doesn't fit and means nothing here.
    static int? Number(object? value) => value switch
    {
        int number => number,
        uint number and <= int.MaxValue => (int)number,
        _ => null,
    };

    static List<ThreatEvent>? Threats(DateTime since)
    {
        long milliseconds = Math.Max(0, (long)(DateTime.Now - since).TotalMilliseconds);
        string query = "*[System[(EventID=1116 or EventID=1117 or EventID=1118 or EventID=1119) and TimeCreated[timediff(@SystemTime) <= " + milliseconds + "]]]";
        try
        {
            var threats = new List<ThreatEvent>();
            using var reader = new EventLogReader(new EventLogQuery("Microsoft-Windows-Windows Defender/Operational", PathType.LogName, query) { ReverseDirection = true });
            while (threats.Count < 200 && reader.ReadEvent() is { } record)
            {
                using (record)
                {
                    if (record.TimeCreated is { } time && ThreatEvent.FromXml(record.ToXml(), record.Id, time) is { } threat) threats.Add(threat);
                }
            }
            return threats;
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
            DiagnosticLog.Error("Couldn't read Defender's log", ex);
            return null;
        }
    }

    // Counts every maker's firewall or antivirus. S_FALSE: the Security Center service isn't running, so nobody knows.
    static bool? Health(uint provider)
    {
        try
        {
            if (WscGetSecurityProviderHealth(provider, out int health) != 0) return null;
            return health switch { Good => true, Poor or Snoozed => false, _ => null };
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null; // Windows Server has no Security Center
        }
    }

    // Off altogether, or set to "Never notify".
    static bool? Uac()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
            return key?.GetValue("EnableLUA") is not int on ? null : on != 0 && key.GetValue("ConsentPromptBehaviorAdmin") is not 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    [DllImport("wscapi.dll")]
    static extern int WscGetSecurityProviderHealth(uint providers, out int health);
}
