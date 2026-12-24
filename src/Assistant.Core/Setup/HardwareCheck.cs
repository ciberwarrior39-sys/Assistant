using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Assistant.Core.Setup;

public sealed record GpuInfo(string Name, string Vendor, long VramBytes)
{
    public string? DriverVersion { get; init; }
    public DateTime? DriverDate { get; init; }
    public double VramGb => VramBytes / 1024.0 / 1024 / 1024;
}

/// <summary>
/// What the wizard found and what it suggests. Model is the local model to download; TryModel a bigger one that may
/// fit, worth downloading and timing on this PC (kept only if it answers quickly enough, see <see cref="ModelCatalog"/>).
/// </summary>
public sealed record HardwarePlan(GpuInfo? Gpu, double RamGb, string Model, bool NeedsRocm, bool CloudRecommended, string Summary,
                                  string? TryModel = null);

/// <summary>
/// Picks the local model from the graphics card: the biggest one that fits in its memory completely
/// (<see cref="ModelCatalog.Fitting"/>), with the next size up to try when part of it could run on the processor and only
/// timing it on the PC tells whether that is quick enough. AMD needs Ollama's ROCm package, and without a usable GPU
/// a tiny model runs on the CPU with the free cloud recommended. Reads the driver's registry entries only.
/// </summary>
public static class HardwareCheck
{
    const string DisplayAdapters = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static HardwarePlan Detect()
    {
        double ram = TotalRamGb();
        GpuInfo? gpu = Gpus()
            .Where(card => card.Vendor is "NVIDIA" or "AMD") // Intel graphics share system memory: not usable for this
            .OrderByDescending(card => card.VramBytes)
            .FirstOrDefault();

        if (gpu is { VramGb: >= 3.5 }) return ForCard(gpu, ram);

        return new HardwarePlan(gpu, ram, "qwen3.5:0.8b", false, true,
            Ui.T((gpu is null ? "No graphics card that can run models was found" : $"{gpu.Name} has too little video memory")
                 + ", so a tiny model (qwen3.5:0.8b) will run on the processor. It's slower and simpler: "
                 + "connecting the free cloud chat on the last page is recommended.",
                 (gpu is null ? "Не открих видеокарта, която може да пуска модели" : $"{gpu.Name} има твърде малко видеопамет")
                 + ", затова на процесора ще работи съвсем малък модел (qwen3.5:0.8b). Той е по-бавен и по-прост: "
                 + "препоръчвам да свържеш безплатния облачен чат на стъпка 4."));
    }

    /// <summary>The plan for a usable graphics card, with why that model: what the wizard shows first.</summary>
    public static HardwarePlan ForCard(GpuInfo gpu, double ram)
    {
        LocalModelInfo fits = ModelCatalog.Fitting(gpu.VramGb);
        LocalModelInfo? bigger = ModelCatalog.ToTry(gpu.VramGb);
        string why = Ui.T($"{gpu.Name} has {gpu.VramGb:0} GB of video memory. {fits.Name} ({fits.DownloadGb:0.0} GB) is the biggest model that "
                          + "fits in it completely, so it answers from the graphics card alone: quick, and games and other programs stay smooth. "
                          + "A model that doesn't fit spills over onto the processor, which makes every answer slow.",
                          $"{gpu.Name} има {gpu.VramGb:0} GB видеопамет. {fits.Name} ({fits.DownloadGb:0.0} GB) е най-големият модел, който "
                          + "се събира изцяло в нея, затова отговаря само с видеокартата: бързо, а игрите и другите програми не насичат. "
                          + "Модел, който не се събира, прелива към процесора и всеки отговор става бавен.");
        if (bigger is not null)
            why += Ui.T($" The smarter {bigger.Name} ({bigger.DownloadGb:0.0} GB) might still be quick enough here: after setup, the assistant "
                        + "offers to time it on this PC and keeps it only if it is.",
                        $" По-умният {bigger.Name} ({bigger.DownloadGb:0.0} GB) може все пак да е достатъчно бърз тук: след настройката асистентът "
                        + "ще предложи да измери скоростта му и ще го задържи само ако е така.");
        return new HardwarePlan(gpu, ram, fits.Name, gpu.Vendor == "AMD", false, why, bigger?.Name);
    }

    /// <summary>Graphics cards from their driver entries. The 64-bit memory value is used because the 32-bit one stops at 4 GB.</summary>
    public static IReadOnlyList<GpuInfo> Gpus()
    {
        var cards = new List<GpuInfo>();
        try
        {
            using RegistryKey? adapters = Registry.LocalMachine.OpenSubKey(DisplayAdapters);
            if (adapters is null) return cards;

            foreach (string name in adapters.GetSubKeyNames().Where(name => name.Length == 4 && name.All(char.IsDigit)))
            {
                try
                {
                    using RegistryKey? adapter = adapters.OpenSubKey(name);
                    if (adapter?.GetValue("DriverDesc") is not string description) continue;

                    long vram = adapter.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long value => value,
                        byte[] { Length: >= 8 } bytes => BitConverter.ToInt64(bytes, 0),
                        _ => adapter.GetValue("HardwareInformation.MemorySize") switch
                        {
                            int value => (uint)value,
                            byte[] { Length: >= 4 } bytes => BitConverter.ToUInt32(bytes, 0),
                            _ => 0,
                        },
                    };
                    string provider = adapter.GetValue("ProviderName") as string ?? "";
                    cards.Add(new GpuInfo(description, Vendor(description + " " + provider), vram)
                    {
                        DriverVersion = adapter.GetValue("DriverVersion") as string,
                        DriverDate = ReadDate(adapter.GetValue("DriverDate") as string),
                    });
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
                {
                    // Some entries are protected; they're never the graphics card itself.
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
        }
        return cards;
    }

    /// <summary>A driver's date as its entry has it, month first: "1-31-2026".</summary>
    public static DateTime? ReadDate(string? text) =>
        DateTime.TryParseExact(text, "M-d-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date) ? date : null;

    static string Vendor(string text) =>
        text.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
        : text.Contains("AMD", StringComparison.OrdinalIgnoreCase) || text.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
          || text.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) ? "AMD"
        : text.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel"
        : "Other";

    static double TotalRamGb()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? status.ullTotalPhys / 1024.0 / 1024 / 1024 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
