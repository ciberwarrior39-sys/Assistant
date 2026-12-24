using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Health;

namespace Assistant.App.Health;

/// <summary>
/// Newer versions of the installed apps, with winget, Windows' own package manager. Only its "winget" list is asked, not the
/// Microsoft Store. It compares on this PC, but fetches a small file for each app it knows, so Microsoft's server can see which.
/// </summary>
static class WingetUpdates
{
    static readonly TimeSpan ListLimit = TimeSpan.FromMinutes(2);   // the first run also downloads the list
    static readonly TimeSpan UpdateLimit = TimeSpan.FromMinutes(15);

    public static async Task<IReadOnlyList<HealthFinding>> FindAsync(bool bg, CancellationToken ct)
    {
        WingetRun run = await RunAsync(ListLimit, ct, "upgrade", "--source", "winget", "--accept-source-agreements", "--disable-interactivity");
        IReadOnlyList<HealthFinding> findings = SoftwareRules.AppUpdates(run, bg);
        DiagnosticLog.Info($"App updates: winget {Outcome(run)}, {WingetTable.Parse(run.Output).Count} newer versions");
        return findings;
    }

    /// <summary>
    /// Installs one app's newer version. Licences aren't accepted for the user, so an app that asks isn't updated. The app's own
    /// installer may show Windows' permission question.
    /// </summary>
    public static async Task<ActionReply> UpdateAsync(UpdateApp update, CancellationToken ct)
    {
        if (!WingetTable.IsId(update.WingetId)) return SoftwareRules.Updated(update, null);
        WingetRun run = await RunAsync(UpdateLimit, ct, "upgrade", "--id", update.WingetId, "--exact", "--source", "winget", "--silent",
            "--accept-source-agreements", "--disable-interactivity");
        DiagnosticLog.Info($"App update {update.WingetId}: winget {Outcome(run)}");
        return SoftwareRules.Updated(update, run);
    }

    static string Outcome(WingetRun run) => run.ExitCode is { } code ? $"0x{code:X8}" : run.Missing ? "missing" : "timed out";

    static async Task<WingetRun> RunAsync(TimeSpan longest, CancellationToken ct, params string[] arguments)
    {
        // The user's own winget by its full path: never a "winget.exe" from the current folder or the PATH.
        string winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");
        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo(winget, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8, // whatever Windows' language is
            });
        }
        catch (Win32Exception ex)
        {
            DiagnosticLog.Error("Couldn't start winget", ex);
            return new WingetRun(null, "", Missing: true);
        }
        if (process is null) return new WingetRun(null, "", Missing: true);

        using (process)
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            limit.CancelAfter(longest);
            try
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync(limit.Token);
                await process.WaitForExitAsync(limit.Token);
                return new WingetRun(process.ExitCode, await output);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(); // winget alone: ending an installer halfway could break the app
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // It ended by itself.
                }
                ct.ThrowIfCancellationRequested();
                return new WingetRun(null, "");
            }
        }
    }
}
