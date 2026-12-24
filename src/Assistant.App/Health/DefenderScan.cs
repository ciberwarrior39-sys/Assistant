using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Assistant.Core.Diagnostics;
using Assistant.Core.Health;

namespace Assistant.App.Health;

/// <summary>
/// Microsoft Defender's quick scan with its own command line tool, MpCmdRun. Microsoft's page tells people to run it as
/// administrator; where Windows insists on that, the scan fails and the finding says so. Nothing is asked for or worked around.
/// </summary>
static partial class DefenderScan
{
    public static async Task<HealthFinding> RunAsync(bool bg, CancellationToken ct)
    {
        SecurityFacts facts = await SecurityStatus.ReadAsync(ct);
        if (facts.InCharge is { IsDefender: false } other) return SoftwareRules.ScanByOther(other.Name, bg);

        DateTime began = DateTime.Now;
        foreach (string scanner in Scanners())
        {
            Process? process = Start(scanner, "-Scan", "-ScanType", "1");
            if (process is null) continue;
            using (process)
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
                try
                {
                    await process.WaitForExitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    await StopAsync(scanner, process);
                    DiagnosticLog.Info("Defender quick scan stopped");
                    throw;
                }
                uint error = ErrorCode().Match(await output) is { Success: true } code ? uint.Parse(code.ValueSpan[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
                var result = new ScanResult(process.ExitCode, error, await SecurityStatus.ThreatsAsync(began, ct), DateTime.Now - began);
                DiagnosticLog.Info($"Defender quick scan: exit {result.ExitCode}, code 0x{error:X8}, {result.Found?.Count.ToString(CultureInfo.InvariantCulture) ?? "unreadable"} log entries");
                return SoftwareRules.Scan(result, bg);
            }
        }
        return SoftwareRules.ScanNotRun(bg);
    }

    // Defender updates itself into Platform\<version>; the newest there is the one in use. The one in Program Files is the
    // copy Windows came with.
    static IEnumerable<string> Scanners()
    {
        string platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender", "Platform");
        string[] versions = [];
        try
        {
            if (Directory.Exists(platform)) versions = Directory.GetDirectories(platform);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not for standard users here: the other copy does it.
        }
        return versions
            .OrderByDescending(folder => Version.TryParse(Path.GetFileName(folder).Split('-')[0], out Version? version) ? version : new Version())
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender"))
            .Select(folder => Path.Combine(folder, "MpCmdRun.exe")).Where(File.Exists);
    }

    // The scan runs in Defender's service: ending the tool alone would leave it running.
    static async Task StopAsync(string scanner, Process scan)
    {
        using Process? cancel = Start(scanner, "-Scan", "-Cancel");
        if (cancel is not null)
        {
            _ = cancel.StandardOutput.ReadToEndAsync();
            await Task.WhenAny(cancel.WaitForExitAsync(), Task.Delay(TimeSpan.FromSeconds(10)));
        }
        foreach (Process process in new[] { cancel, scan }.OfType<Process>())
        {
            try
            {
                if (!process.HasExited) process.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // It ended by itself.
            }
        }
    }

    static Process? Start(string scanner, params string[] arguments)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(scanner, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
        }
        catch (Win32Exception ex)
        {
            DiagnosticLog.Error("Couldn't start Defender's scanner", ex);
            return null;
        }
    }

    [GeneratedRegex(@"\b0x[0-9A-Fa-f]{8}\b")]
    private static partial Regex ErrorCode();
}
