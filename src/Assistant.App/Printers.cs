using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>
/// "I can't print": reads the printers and their queues from Windows' spooler, sets the default printer and cancels the
/// user's own waiting documents; <see cref="PrinterReport"/> puts it into words. A network printer can make any of these
/// calls hang, so each has a time limit.
/// </summary>
static class Printers
{
    static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(12);

    const uint EnumLocal = 2, EnumConnections = 4;
    const int InsufficientBuffer = 122, SpoolerUnavailable = 1722, NoEndpoint = 1753;
    const uint JobControlDelete = 5;
    const uint JobDeleting = 0x4, JobPrinted = 0x80, JobDeleted = 0x100;

    public static async Task<ActionReply> CheckAsync(bool bulgarian, CancellationToken ct)
    {
        PrinterFacts facts = await LimitedAsync(Read, new PrinterFacts(null, TimedOut: true), ct);
        DiagnosticLog.Info($"Printer check-up: {facts.Printers?.Count} printers, spooler down {facts.SpoolerDown}, timed out {facts.TimedOut}, " +
                           $"status {string.Join(",", facts.Printers?.Select(printer => printer.Status) ?? [])}");
        return PrinterReport.Check(facts, bulgarian);
    }

    public static async Task<ActionReply> UseAsync(UseDefaultPrinter use, CancellationToken ct)
    {
        (bool done, bool windowsChooses) = await LimitedAsync(() => (SetDefaultPrinter(use.Printer), WindowsChoosesDefault()), (false, false), ct);
        DiagnosticLog.Info($"Default printer changed: {done}");
        return PrinterReport.DefaultSet(use.Printer, done, windowsChooses, use.Bulgarian);
    }

    public static async Task<ActionReply> ClearAsync(ClearPrintJobs clear, CancellationToken ct)
    {
        (int? mine, int others, int refused) = await LimitedAsync(() => Jobs(clear.Printer, clear.Confirmed), (null, 0, 0), ct);
        if (!clear.Confirmed) return PrinterReport.AskToClear(clear.Printer, mine, others, clear.Bulgarian);
        DiagnosticLog.Info($"Print jobs cancelled: {mine}, refused {refused}");
        return PrinterReport.Cleared(clear.Printer, mine, refused, clear.Bulgarian);
    }

    static async Task<T> LimitedAsync<T>(Func<T> work, T tooSlow, CancellationToken ct)
    {
        try
        {
            return await Task.Run(work, ct).WaitAsync(TimeLimit, ct);
        }
        catch (TimeoutException)
        {
            return tooSlow;
        }
    }

    static PrinterFacts Read()
    {
        IntPtr buffer = IntPtr.Zero;
        try
        {
            uint size = 0, count;
            while (!EnumPrinters(EnumLocal | EnumConnections, null, 2, buffer, size, out uint needed, out count))
            {
                int error = Marshal.GetLastWin32Error();
                if (error is SpoolerUnavailable or NoEndpoint) return new PrinterFacts(null, SpoolerDown: true);
                if (error != InsufficientBuffer)
                {
                    DiagnosticLog.Info($"Couldn't list printers: error {error}");
                    return new PrinterFacts(null);
                }
                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;
                buffer = Marshal.AllocHGlobal((int)needed);
                size = needed;
            }

            string? standard = DefaultPrinter();
            var printers = new List<PrinterInfo>();
            for (int i = 0; i < count; i++)
            {
                PrinterInfo2 info = Marshal.PtrToStructure<PrinterInfo2>(buffer + i * Marshal.SizeOf<PrinterInfo2>());
                string name = Marshal.PtrToStringUni(info.PrinterName) ?? "";
                printers.Add(new PrinterInfo(name, Marshal.PtrToStringUni(info.PortName) ?? "",
                    name.Equals(standard, StringComparison.OrdinalIgnoreCase), info.Status, info.Attributes, (int)info.Jobs));
            }
            return new PrinterFacts(printers, WindowsChoosesDefault: WindowsChoosesDefault());
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    static string? DefaultPrinter()
    {
        uint length = 0;
        GetDefaultPrinter(null, ref length); // says how long the name is
        if (length == 0) return null;
        var name = new char[length];
        return GetDefaultPrinter(name, ref length) ? new string(name).TrimEnd('\0') : null;
    }

    // Windows 10's "Let Windows manage my default printer": on unless the old behaviour was chosen.
    static bool WindowsChoosesDefault()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Windows");
            return key?.GetValue("LegacyDefaultPrinterMode") is 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    // The user's own waiting documents (cancelled when delete is set) and how many are other people's.
    // Mine is null when the queue couldn't be read; with delete, it counts the ones Windows accepted to cancel.
    static (int? Mine, int Others, int Refused) Jobs(string printer, bool delete)
    {
        if (!OpenPrinter(printer, out IntPtr handle, IntPtr.Zero)) return (null, 0, 0);
        IntPtr buffer = IntPtr.Zero;
        try
        {
            uint size = 0, count;
            while (!EnumJobs(handle, 0, 1000, 1, buffer, size, out uint needed, out count))
            {
                if (Marshal.GetLastWin32Error() != InsufficientBuffer) return (null, 0, 0);
                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;
                buffer = Marshal.AllocHGlobal((int)needed);
                size = needed;
            }

            int mine = 0, others = 0, refused = 0;
            for (int i = 0; i < count; i++)
            {
                JobInfo1 job = Marshal.PtrToStructure<JobInfo1>(buffer + i * Marshal.SizeOf<JobInfo1>());
                if ((job.Status & (JobDeleting | JobDeleted | JobPrinted)) != 0) continue; // not waiting
                if (!string.Equals(Marshal.PtrToStringUni(job.UserName), Environment.UserName, StringComparison.OrdinalIgnoreCase)) others++;
                else if (!delete || SetJob(handle, job.JobId, 0, IntPtr.Zero, JobControlDelete)) mine++;
                else refused++;
            }
            return (mine, others, refused);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            ClosePrinter(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PrinterInfo2
    {
        public IntPtr ServerName, PrinterName, ShareName, PortName, DriverName, Comment, Location, DevMode, SepFile,
            PrintProcessor, DataType, Parameters, SecurityDescriptor;
        public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, Jobs, AveragePagesPerMinute;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JobInfo1
    {
        public uint JobId;
        public IntPtr PrinterName, MachineName, UserName, Document, DataType, StatusText;
        public uint Status, Priority, Position, TotalPages, PagesPrinted;
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; // SYSTEMTIME
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr buffer, uint size, out uint needed, out uint returned);

    [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetDefaultPrinter([Out] char[]? name, ref uint length);

    [DllImport("winspool.drv", EntryPoint = "SetDefaultPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetDefaultPrinter(string name);

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);

    [DllImport("winspool.drv")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ClosePrinter(IntPtr handle);

    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EnumJobs(IntPtr printer, uint first, uint count, uint level, IntPtr buffer, uint size, out uint needed, out uint returned);

    [DllImport("winspool.drv", EntryPoint = "SetJobW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetJob(IntPtr printer, uint job, uint level, IntPtr info, uint command);
}
