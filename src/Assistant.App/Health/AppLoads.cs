using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Assistant.Core.Diagnostics;
using Assistant.Core.Health;
using Assistant.Core.Storage;

namespace Assistant.App.Health;

/// <summary>
/// How much memory each program takes, now and over the last days (<see cref="AppLoadLog"/>, in the data folder).
/// Names and sizes come from Windows' list of processes; no process is opened.
/// </summary>
static class AppLoads
{
    static readonly string LogFile = DataFolder.Default().AppMemoryFile;
    static readonly Lock Gate = new();

    public static void Sample()
    {
        Dictionary<string, long> bytes = Running(windows: false).ToDictionary(app => app.Program, app => app.Bytes);
        lock (Gate)
        {
            AppLoadLog log = AppLoadLog.Load(LogFile);
            log.Add(bytes, DateTime.Now);
            try
            {
                log.Save(LogFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DiagnosticLog.Error("Couldn't save the memory samples", ex);
            }
        }
    }

    /// <summary>The activity log is off: what was noted goes too.</summary>
    public static void Forget()
    {
        try
        {
            lock (Gate) File.Delete(LogFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Couldn't delete the memory samples", ex);
        }
    }

    public static IReadOnlyList<HealthFinding> Findings(bool bg)
    {
        List<RunningApp> running = Running(windows: true);
        AppLoadLog log;
        lock (Gate) log = AppLoadLog.Load(LogFile);
        return SoftwareRules.AppLoads(running, log, CheckUp.Memory.Now().TotalBytes, DateTime.Now, bg);
    }

    /// <param name="windows">Also find out which have a window: slower, and only needed for the "Close" buttons.</param>
    static List<RunningApp> Running(bool windows)
    {
        var apps = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == 0) continue; // the idle process
                    string name = process.ProcessName;
                    RunningApp app = apps.GetValueOrDefault(name) ?? new RunningApp(name, 0, false, CheckUp.HandsOff(name));
                    apps[name] = app with { Bytes = app.Bytes + process.WorkingSet64, HasWindow = app.HasWindow || windows && process.MainWindowHandle != IntPtr.Zero };
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Ended meanwhile.
                }
            }
        }
        return [.. apps.Values];
    }
}
