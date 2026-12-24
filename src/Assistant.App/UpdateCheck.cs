using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CSharp.RuntimeBinder;
using Microsoft.Win32;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>
/// "The update failed", "I can't install a program": reads Windows Update's own history, whether a restart is waiting,
/// the free space and Windows Installer's log. Read only; nothing is searched for or downloaded.
/// </summary>
static class UpdateCheck
{
    const int HistoryEntries = 200;
    static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(20);

    public static async Task<ActionReply> CheckAsync(UpdateCheckUp check, CancellationToken ct)
    {
        Task<List<UpdateEntry>?> history = Limited(History, ct);
        Task<List<InstallEvent>?> installs = Limited(Installs, ct);
        var facts = new UpdateFacts(await history, await installs, RestartPending(), FreeBytes(), PausedUntil());
        DiagnosticLog.Info($"Update check: {facts.History?.Count(entry => entry.Result is 4 or 5).ToString() ?? "unreadable"} failed updates in history, " +
                           $"{facts.Installs?.Count.ToString() ?? "unreadable"} install events, restart pending {facts.RestartPending}");
        return UpdateReport.Reply(facts, DateTime.Now, check.Bulgarian);
    }

    public static ActionReply? Explain(ExplainError error) => UpdateReport.Explain(error.Code, error.Bulgarian);

    internal static async Task<T?> Limited<T>(Func<T?> read, CancellationToken ct) where T : class
    {
        try
        {
            return await Task.Run(read, ct).WaitAsync(TimeLimit, ct);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    // The Windows Update Agent's history, newest first. Thread pool threads are MTA, which these objects accept.
    internal static List<UpdateEntry>? History()
    {
        object? session = null, searcher = null, found = null;
        try
        {
            if (Type.GetTypeFromProgID("Microsoft.Update.Session") is not { } type) return null;
            session = Activator.CreateInstance(type);
            searcher = ((dynamic)session!).CreateUpdateSearcher();
            int total = ((dynamic)searcher!).GetTotalHistoryCount();
            var entries = new List<UpdateEntry>();
            if (total == 0) return entries;
            found = ((dynamic)searcher).QueryHistory(0, Math.Min(total, HistoryEntries));
            int count = ((dynamic)found!).Count;
            for (int i = 0; i < count; i++)
            {
                dynamic entry = ((dynamic)found).Item(i);
                object? identity = null;
                try
                {
                    identity = entry.UpdateIdentity;
                    string? title = entry.Title;
                    if (string.IsNullOrEmpty(title)) continue;
                    DateTime when = entry.Date; // UTC
                    entries.Add(new UpdateEntry((string)((dynamic)identity!).UpdateID, title, DateTime.SpecifyKind(when, DateTimeKind.Utc).ToLocalTime(),
                        (int)entry.ResultCode, (int)entry.HResult, (int)entry.Operation));
                }
                finally
                {
                    Release(identity);
                    Release((object)entry);
                }
            }
            return entries;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or RuntimeBinderException or UnauthorizedAccessException
                                       or System.Reflection.TargetInvocationException)
        {
            DiagnosticLog.Error("Couldn't read the update history", ex);
            return null;
        }
        finally
        {
            Release(found);
            Release(searcher);
            Release(session);
        }
    }

    static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
    }

    // Event 1033: product, version, language, status, manufacturer.
    static List<InstallEvent>? Installs()
    {
        const string query = "*[System[Provider[@Name='MsiInstaller'] and EventID=1033 and TimeCreated[timediff(@SystemTime) <= 1209600000]]]";
        try
        {
            var events = new List<InstallEvent>();
            using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, query) { ReverseDirection = true });
            while (events.Count < 200 && reader.ReadEvent() is { } record)
            {
                using (record)
                {
                    if (record.Properties.Count > 3 && record.TimeCreated is { } when
                        && record.Properties[0].Value?.ToString() is { Length: > 0 } product
                        && int.TryParse(record.Properties[3].Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int status))
                        events.Add(new InstallEvent(product, when, status));
                }
            }
            return events;
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Couldn't read the install events", ex);
            return null;
        }
    }

    // These two keys exist only while a restart is owed.
    internal static bool? RestartPending()
    {
        try
        {
            return new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired",
            }.Any(path =>
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(path);
                return key is not null;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    static DateTime? PausedUntil()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
            // Text like 2026-01-31T08:00:00Z.
            return DateTime.TryParse(key?.GetValue("PauseUpdatesExpiryTime") as string, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTime until)
                ? until
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    static long? FreeBytes()
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
