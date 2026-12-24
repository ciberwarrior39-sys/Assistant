using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Assistant.Core.Diagnostics;
using Assistant.Core.Health;
using Assistant.Core.Setup;
using Assistant.Core.Trouble;

namespace Assistant.App.Health;

/// <summary>
/// The full check-up's hardware half: processor, memory, disks, graphics, battery, devices, connection. Gathers facts
/// only; <see cref="HardwareRules"/> judges and words them. Nothing needs administrator rights or goes online.
/// </summary>
static class HardwareProbe
{
    const int EventDays = 30;
    const int MostEvents = 500;
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    static readonly TimeSpan HeatLimit = TimeSpan.FromSeconds(40); // Windows builds its counters for WMI on the first question
    static readonly TimeSpan LoadWindow = TimeSpan.FromSeconds(2);

    public static async Task<IReadOnlyList<HealthFinding>> RunAsync(HealthRun run, bool bg, CancellationToken ct)
    {
        Task<string?> cpuName = Read("processor name", CpuName, ct);
        Task<double?[]?> cpuLoad = Read("processor load", () => new[] { CpuLoad(ct) }, ct);
        Task<int?[]?> heat = Read("processor heat", () => new[] { PassiveLimit() }, ct, HeatLimit);
        // The serious ones have queries of their own: corrected errors and retries can come by the hundred, past MostEvents.
        Task<List<SystemEvent>?> hardwareEvents = Read<List<SystemEvent>>("hardware error events", () =>
            [.. Recent("Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2)"), .. Recent("Provider[@Name='Microsoft-Windows-WHEA-Logger'] and Level=3")], ct);
        Task<MemoryUse?> memory = Read("memory use", MemoryNow, ct);
        Task<List<RamStick>?> sticks = Read("memory sticks", Sticks, ct);
        Task<List<SystemEvent>?> memoryTest = Read("memory test results", () => Events(
            "*[System[Provider[@Name='Microsoft-Windows-MemoryDiagnostics-Results']]]"), ct);
        Task<List<DiskInfo>?> disks = Read("disks", Disks, ct);
        Task<int?[]?> systemDisk = Read("system disk", () => new[] { SystemDiskNumber() }, ct);
        Task<List<VolumeInfo>?> volumes = Read("volumes", Volumes, ct);
        Task<List<SystemEvent>?> diskEvents = Read<List<SystemEvent>>("disk error events", () =>
            [.. Recent("Provider[@Name='disk' or @Name='Ntfs' or @Name='Microsoft-Windows-Ntfs'] and (EventID=7 or EventID=52 or EventID=55)"),
             .. Recent("Provider[@Name='disk' or @Name='storahci' or @Name='stornvme' or @Name='iaStorAC' or @Name='iaStorVD'] and (EventID=11 or EventID=51 or EventID=129 or EventID=153)")], ct);
        Task<List<GpuDriver>?> gpus = Read("graphics cards", Gpus, ct);
        // Not in the quiet weekly run: asking the card wakes it on a laptop that had it asleep.
        Task<int?[]?> gpuTemperature = run == HealthRun.Asked
            ? Read("graphics temperature", () => new[] { NvidiaTemperature() }, ct)
            : Task.FromResult<int?[]?>(null);
        Task<BatteryFacts?[]?> battery = Read("battery", () => new[] { Battery() }, ct);
        Task<List<PnpDevice>?> devices = Read("devices", () => PnpDevices.OfClass(null), ct);
        Task<NetFacts?> net = Read("network", Network, ct);

        await Task.WhenAll(cpuName, cpuLoad, heat, hardwareEvents, memory, sticks, memoryTest, disks, systemDisk, volumes, diskEvents,
                           gpus, gpuTemperature, battery, devices, net);

        var facts = new HardwareFacts
        {
            CpuName = cpuName.Result,
            CpuLoad = cpuLoad.Result?[0],
            PassiveLimit = heat.Result?[0],
            HardwareEvents = hardwareEvents.Result,
            Memory = memory.Result,
            Sticks = sticks.Result,
            MemoryTest = memoryTest.Result,
            Disks = disks.Result,
            SystemDisk = systemDisk.Result?[0],
            Volumes = volumes.Result,
            DiskEvents = diskEvents.Result,
            Gpus = gpus.Result,
            GpuTemperature = gpuTemperature.Result?[0],
            // A battery read that failed or timed out still says whether there is a battery at all.
            Battery = battery.Result is { } read ? read[0] : Assistant.Core.Activity.Power.Battery().HasBattery ? new BatteryFacts(null, null) : null,
            Devices = devices.Result,
            Net = net.Result,
        };
        IReadOnlyList<HealthFinding> findings = HardwareRules.Judge(facts, bg);
        DiagnosticLog.Info($"Hardware check-up: {findings.Count} findings, " +
                           string.Join(", ", findings.Where(finding => finding.Level != HealthLevel.Good).Select(finding => $"{finding.Id} {finding.Level}")));
        return findings;
    }

    // Each source on its own thread with its own time limit; null when it failed or hung.
    // shortcut: a source that hangs keeps its pool thread until Windows lets go; harmless at one check now and then.
    static async Task<T?> Read<T>(string what, Func<T?> read, CancellationToken ct, TimeSpan? limit = null) where T : class
    {
        try
        {
            return await Task.Run(read, ct).WaitAsync(limit ?? Limit, ct);
        }
        catch (TimeoutException)
        {
            DiagnosticLog.Info($"Check-up: reading the {what} took too long");
        }
        catch (Exception ex) when (ex is Win32Exception or COMException or EventLogException or IOException or UnauthorizedAccessException
                                       or System.Security.SecurityException or InvalidOperationException or InvalidCastException or FormatException
                                       or OverflowException or ArgumentException or NotSupportedException or NetworkInformationException
                                       or TypeLoadException or DllNotFoundException or EntryPointNotFoundException)
        {
            DiagnosticLog.Error($"Check-up: couldn't read the {what}", ex);
        }
        return null;
    }

    // ---- Processor ----------------------------------------------------------------------------------------------

    static string? CpuName()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim();
    }

    static double? CpuLoad(CancellationToken ct)
    {
        if (!GetSystemTimes(out long idle0, out long kernel0, out long user0)) return null;
        ct.WaitHandle.WaitOne(LoadWindow);
        ct.ThrowIfCancellationRequested();
        if (!GetSystemTimes(out long idle1, out long kernel1, out long user1)) return null;
        long total = kernel1 - kernel0 + (user1 - user0); // kernel time includes idle time
        return total > 0 ? Math.Clamp(100.0 * (total - (idle1 - idle0)) / total, 0, 100) : null;
    }

    // Task Manager's thermal zones: below 100 means Windows is holding the processor back because of heat. WMI's class
    // and property names are the same in every language, unlike the counters' shown names. Many PCs have no zone.
    static int? PassiveLimit() =>
        Wmi.Query(@"root\cimv2", "SELECT PercentPassiveLimit FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation", "PercentPassiveLimit")?
            .Select(row => Convert.ToInt32(row["PercentPassiveLimit"] ?? 0, CultureInfo.InvariantCulture))
            .Where(limit => limit is > 0 and <= 100) // 0 is a zone the firmware doesn't fill in
            .Select(limit => (int?)limit)
            .Min();

    static List<SystemEvent> Recent(string which) =>
        Events($"*[System[{which} and TimeCreated[timediff(@SystemTime) <= {EventDays * 86_400_000L}]]]");

    static List<SystemEvent> Events(string query)
    {
        var events = new List<SystemEvent>();
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query) { ReverseDirection = true });
        while (events.Count < MostEvents && reader.ReadEvent() is { } record)
        {
            using (record)
                events.Add(new SystemEvent(record.ProviderName, record.Id, record.Level ?? 4, record.TimeCreated?.ToLocalTime() ?? DateTime.MinValue));
        }
        return events;
    }

    // ---- Memory -------------------------------------------------------------------------------------------------

    static MemoryUse? MemoryNow() =>
        CheckUp.Memory.Now() is { TotalBytes: > 0 } now ? new MemoryUse(now.TotalBytes, now.UsedBytes) : null;

    static List<RamStick>? Sticks() =>
        Wmi.Query(@"root\cimv2", "SELECT Capacity, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory", "Capacity", "ConfiguredClockSpeed", "Speed")?
            .Select(row => new RamStick(Number(row["Capacity"]) ?? 0, (int?)(Number(row["ConfiguredClockSpeed"]) ?? Number(row["Speed"]))))
            .ToList();

    // 64-bit numbers come from WMI as text.
    static long? Number(object? value) => value is null ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture) is > 0 and var number ? number : null;

    // ---- Disks --------------------------------------------------------------------------------------------------

    // Windows' storage management first; standard users are often refused there, so then the drives are asked directly.
    static List<DiskInfo>? Disks() => StorageDisks() is { Count: > 0 } disks ? disks : DriveDisks();

    static List<DiskInfo>? StorageDisks() =>
        Wmi.Query(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, FriendlyName, MediaType, HealthStatus, BusType FROM MSFT_PhysicalDisk",
                  "DeviceId", "FriendlyName", "MediaType", "HealthStatus", "BusType")?
            .Select(row => new DiskInfo(
                int.TryParse(row["DeviceId"] as string, out int number) ? number : -1,
                (row["FriendlyName"] as string)?.Trim() ?? "?",
                Number(row["MediaType"]) switch { 3 => DiskKind.Hdd, 4 => DiskKind.Ssd, _ => DiskKind.Unknown },
                Convert.ToInt32(row["HealthStatus"] ?? 5, CultureInfo.InvariantCulture) switch
                {
                    0 => DiskHealth.Healthy, 1 => DiskHealth.Warning, 2 => DiskHealth.Unhealthy, _ => DiskHealth.Unknown,
                },
                Number(row["BusType"]) == 7))
            .ToList();

    // Opening with no access rights is allowed to everyone and is enough for these questions.
    static List<DiskInfo>? DriveDisks()
    {
        var disks = new List<DiskInfo>();
        for (int number = 0; number < 16; number++)
        {
            using SafeFileHandle drive = Open($@"\\.\PhysicalDrive{number}");
            if (drive.IsInvalid) continue;
            var descriptor = new byte[1024];
            if (!Property(drive, 0, descriptor) || descriptor[10] != 0) continue; // removable: a card reader or stick
            int vendor = BitConverter.ToInt32(descriptor, 12), product = BitConverter.ToInt32(descriptor, 16);
            string name = $"{Ascii(descriptor, vendor)} {Ascii(descriptor, product)}".Trim();
            var penalty = new byte[12];
            DiskKind kind = !Property(drive, 7, penalty) ? DiskKind.Unknown : penalty[8] != 0 ? DiskKind.Hdd : DiskKind.Ssd;
            // The drive's own failure prediction (SMART). Some drivers refuse it: then health is simply unknown.
            var prediction = new byte[516];
            DiskHealth health = !DeviceIoControl(drive, 0x002D1100, null, 0, prediction, prediction.Length, out _, IntPtr.Zero) ? DiskHealth.Unknown
                : BitConverter.ToInt32(prediction, 0) != 0 ? DiskHealth.Unhealthy : DiskHealth.Healthy;
            disks.Add(new DiskInfo(number, name.Length == 0 ? "?" : name, kind, health, BitConverter.ToInt32(descriptor, 28) == 7));
        }
        return disks.Count == 0 ? null : disks;
    }

    // IOCTL_STORAGE_QUERY_PROPERTY with a STORAGE_PROPERTY_QUERY for the given property.
    static bool Property(SafeFileHandle drive, int property, byte[] result)
    {
        var query = new byte[12];
        BitConverter.GetBytes(property).CopyTo(query, 0);
        return DeviceIoControl(drive, 0x002D1400, query, query.Length, result, result.Length, out _, IntPtr.Zero);
    }

    static string Ascii(byte[] data, int offset)
    {
        if (offset <= 0 || offset >= data.Length) return "";
        int end = Array.IndexOf(data, (byte)0, offset);
        return System.Text.Encoding.ASCII.GetString(data, offset, (end < 0 ? data.Length : end) - offset).Trim();
    }

    // IOCTL_STORAGE_GET_DEVICE_NUMBER of the volume Windows is on.
    static int? SystemDiskNumber()
    {
        using SafeFileHandle volume = Open(@"\\.\" + Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'));
        var number = new byte[12];
        return !volume.IsInvalid && DeviceIoControl(volume, 0x002D1080, null, 0, number, number.Length, out _, IntPtr.Zero)
            ? BitConverter.ToInt32(number, 4) : null;
    }

    static SafeFileHandle Open(string path) => CreateFile(path, 0, 3 /* share read and write */, IntPtr.Zero, 3 /* open existing */, 0, IntPtr.Zero);

    static List<VolumeInfo> Volumes()
    {
        string system = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var volumes = new List<VolumeInfo>();
        foreach (DriveInfo drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed))
        {
            try
            {
                if (drive.IsReady && drive.TotalSize > 0)
                    volumes.Add(new VolumeInfo(drive.Name.TrimEnd('\\'), drive.TotalFreeSpace, drive.TotalSize,
                                               drive.Name.Equals(system, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked or just removed: the others still count.
            }
        }
        return volumes;
    }

    // ---- Graphics -----------------------------------------------------------------------------------------------

    // From the drivers' own registry entries: WMI takes over 10 seconds on a laptop whose second card is asleep.
    // An entry stays behind when a card is taken out, so only those connected now count.
    static List<GpuDriver>? Gpus()
    {
        List<PnpDevice>? connected = PnpDevices.OfClass(PnpDevices.Display);
        IReadOnlyList<GpuInfo> cards = HardwareCheck.Gpus();
        var present = cards.Where(card => connected?.Any(device => device.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase)) == true).ToList();
        return (present.Count > 0 ? present : cards)
            .OrderByDescending(card => card.DriverDate).DistinctBy(card => card.Name) // a replaced driver can leave its entry behind
            .Select(card => new GpuDriver(card.Name, card.VramBytes > 0 ? card.VramBytes : null, card.DriverVersion, card.DriverDate))
            .ToList();
    }

    // NVIDIA's driver puts its tool in System32; only that copy is run.
    static int? NvidiaTemperature()
    {
        string tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(tool)) return null;
        using var process = Process.Start(new ProcessStartInfo(tool, "--query-gpu=temperature.gpu --format=csv,noheader,nounits")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        });
        if (process is null) return null;
        if (!process.WaitForExit(5000))
        {
            process.Kill();
            return null;
        }
        // One line per card: the hottest.
        return process.StandardOutput.ReadToEnd().Split('\n')
            .Select(line => int.TryParse(line.Trim(), out int degrees) && degrees is > 0 and < 150 ? (int?)degrees : null)
            .Max();
    }

    // ---- Battery and network ------------------------------------------------------------------------------------

    // Null: no battery.
    static BatteryFacts? Battery()
    {
        Windows.Devices.Power.BatteryReport report = Windows.Devices.Power.Battery.AggregateBattery.GetReport();
        return report.Status == Windows.System.Power.BatteryStatus.NotPresent
            ? null
            : new BatteryFacts(report.DesignCapacityInMilliwattHours, report.FullChargeCapacityInMilliwattHours);
    }

    // What Windows already knows: nothing is sent anywhere.
    static NetFacts Network()
    {
        List<NetworkInterface> up = InternetCheck.ActiveAdapters();
        NetworkInterface? main = up.FirstOrDefault(adapter => adapter.GetIPProperties().GatewayAddresses.Any(InternetCheck.IsUsableGateway));
        bool wifi = main?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        return new NetFacts(main is not null, wifi, wifi ? InternetCheck.Wifi()?.Signal : null);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, [Out] byte[] output, int outputSize,
                                       out int returned, IntPtr overlapped);
}
