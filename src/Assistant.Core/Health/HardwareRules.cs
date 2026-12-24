using System.Globalization;
using Assistant.Core.Actions;
using Assistant.Core.Trouble;

namespace Assistant.Core.Health;

public enum DiskKind { Unknown, Ssd, Hdd }

public enum DiskHealth { Unknown, Healthy, Warning, Unhealthy }

/// <summary>An entry of the System log. Level: 1 critical, 2 error, 3 warning, 4 information.</summary>
public sealed record SystemEvent(string Provider, int Id, int Level, DateTime Time);

public sealed record MemoryUse(long TotalBytes, long UsedBytes);

public sealed record RamStick(long Bytes, int? Mhz);

public sealed record DiskInfo(int Number, string Name, DiskKind Kind, DiskHealth Health, bool Usb = false);

public sealed record VolumeInfo(string Name, long FreeBytes, long TotalBytes, bool System);

public sealed record GpuDriver(string Name, long? VramBytes, string? Version, DateTime? Date);

/// <summary>In milliwatt-hours, as the battery itself reports them.</summary>
public sealed record BatteryFacts(int? Design, int? Full);

public sealed record NetFacts(bool Connected, bool Wifi, int? Signal);

/// <summary>What the check-up read about the hardware. Null always means "couldn't be read", except where noted.</summary>
public sealed record HardwareFacts
{
    public string? CpuName { get; init; }
    public double? CpuLoad { get; init; }
    /// <summary>Lowest thermal zone "passive limit", percent: under 100 means held back by heat.</summary>
    public int? PassiveLimit { get; init; }
    public IReadOnlyList<SystemEvent>? HardwareEvents { get; init; }
    public MemoryUse? Memory { get; init; }
    public IReadOnlyList<RamStick>? Sticks { get; init; }
    /// <summary>Windows Memory Diagnostic's results, newest first; empty: never run.</summary>
    public IReadOnlyList<SystemEvent>? MemoryTest { get; init; }
    public IReadOnlyList<DiskInfo>? Disks { get; init; }
    public int? SystemDisk { get; init; }
    public IReadOnlyList<VolumeInfo>? Volumes { get; init; }
    public IReadOnlyList<SystemEvent>? DiskEvents { get; init; }
    public IReadOnlyList<GpuDriver>? Gpus { get; init; }
    /// <summary>NVIDIA only; null also when not asked.</summary>
    public int? GpuTemperature { get; init; }
    /// <summary>Null: no battery. Present with null values: there is one that couldn't be read.</summary>
    public BatteryFacts? Battery { get; init; }
    public IReadOnlyList<PnpDevice>? Devices { get; init; }
    public NetFacts? Net { get; init; }
    public DateTime Now { get; init; } = DateTime.Now;
}

/// <summary>Turns the hardware facts into the check-up's findings: every threshold and word is here.</summary>
public static class HardwareRules
{
    const long Gib = 1L << 30;
    const int BusyLoad = 90;                    // percent: almost nothing left for anything else
    const int HotLimit = 90;                    // a passive limit under this takes real speed away
    const long SmallRam = 17 * Gib / 2;         // "8 GB" reports a little less
    const long TinyRam = 9 * Gib / 2;           // 4 GB: below what Windows 11 and a browser need comfortably
    const int SystemFullBytesGb = 2;            // under this, updates and even saving files start to fail
    const int SystemLowGb = 10;                 // under this (and a tenth of the drive), a big Windows update won't fit
    const int RepeatedEvents = 10;              // one retried read is noise, this many a month is a pattern
    const int RepeatedDays = 3;                 // and on this many days, or it was one bad moment
    const int OldDriverYears = 2;               // graphics makers release several drivers a year
    const int GpuTooHot = 90;                   // °C: games reach the low 80s normally
    const int BatteryWorn = 80;                 // percent of new: makers' own line for a worn battery
    const int BatteryBad = 50;                  // half the time unplugged is gone
    const int WeakSignal = 40;                  // percent, as the internet check-up
    const int MaxDevices = 4;

    public static IReadOnlyList<HealthFinding> Judge(HardwareFacts facts, bool bulgarian)
    {
        var judge = new Judging(facts, bulgarian);
        judge.Processor();
        judge.Memory();
        judge.Disks();
        judge.Graphics();
        judge.Battery();
        judge.Devices();
        judge.Internet();
        return judge.Findings;
    }

    sealed class Judging(HardwareFacts facts, bool bulgarian)
    {
        public List<HealthFinding> Findings { get; } = [];

        string T(string english, string bg) => bulgarian ? bg : english;

        void Add(string id, HealthArea area, HealthLevel level, string title, string detail, string fact, params ActionOption[] options) =>
            Findings.Add(new HealthFinding(id, area, level, title, detail, fact) { Options = options });

        ActionOption Restart() => new(T("Restart the PC", "Рестартирай компютъра"), new PowerOff(Restart: true, Confirmed: false, bulgarian));

        ActionOption WindowsUpdate() => new("Windows Update", new OpenSettings("Windows Update", "ms-settings:windowsupdate", bulgarian));

        public void Processor()
        {
            string name = facts.CpuName ?? T("Processor", "Процесор");
            if (facts.CpuLoad is not { } load)
                Add("cpu", HealthArea.Processor, HealthLevel.Unknown, T("Processor load", "Натоварване на процесора"),
                    T($"{name}: I couldn't read how busy it is.", $"{name}: не успях да прочета колко е натоварен."), "Processor load unreadable.");
            else if (load >= BusyLoad)
                Add("cpu", HealthArea.Processor, HealthLevel.Note, T("The processor is very busy", "Процесорът е много натоварен"),
                    T($"{name} was {load:0}% busy while I looked. That's fine during a game or a video export; if you're doing nothing, see which app it is.",
                      $"{name} беше натоварен {load:0}%, докато гледах. При игра или обработка на видео това е нормално; ако не правиш нищо, виж коя програма го товари."),
                    $"CPU {facts.CpuName}: {load:0}% busy over 2 s.",
                    new ActionOption(T("See what's using it", "Виж какво го товари"), new PcCheckUp(CheckUpKind.Speed, bulgarian)));
            else
                Add("cpu", HealthArea.Processor, HealthLevel.Good, T("Processor", "Процесор"),
                    T($"{name}, {load:0}% busy right now.", $"{name}, в момента е натоварен {load:0}%."), $"CPU {facts.CpuName}: {load:0}% busy, fine.");

            if (facts.PassiveLimit is not { } limit)
                Add("cpu-heat", HealthArea.Processor, HealthLevel.Unknown, T("Processor heat", "Загряване на процесора"),
                    T("I couldn't find out whether heat is slowing the processor down. Not every PC reports it.",
                      "Не успях да разбера дали топлината забавя процесора. Не всеки компютър го съобщава."), "CPU thermal throttling unreadable.");
            else if (limit < 100)
                Add("cpu-heat", HealthArea.Processor, limit < HotLimit ? HealthLevel.Warning : HealthLevel.Note,
                    T("Heat is slowing the processor down", "Топлината забавя процесора"),
                    T($"Right now Windows lets it run at {limit}% because of temperature. Check that the air openings aren't blocked and are free of dust, and don't use a laptop on a bed or blanket.",
                      $"В момента заради температурата Windows го пуска на {limit}%. Провери дали отворите за въздух не са запушени или прашни и не ползвай лаптопа върху легло или одеяло."),
                    $"CPU thermally limited to {limit}% right now.");
            else
                Add("cpu-heat", HealthArea.Processor, HealthLevel.Good, T("Processor heat", "Загряване на процесора"),
                    T("Heat isn't slowing it down right now.", "В момента топлината не го забавя."), "CPU not thermally throttled.");

            HardwareErrors();
        }

        void HardwareErrors()
        {
            string title = T("Hardware errors", "Хардуерни грешки");
            if (facts.HardwareEvents is not { } events)
            {
                Add("cpu-errors", HealthArea.Processor, HealthLevel.Unknown, title,
                    T("I couldn't read Windows' record of hardware errors.", "Не успях да прочета записите на Windows за хардуерни грешки."),
                    "Hardware error log unreadable.");
                return;
            }
            // Level 1 and 2: the hardware couldn't recover. Level 3: it corrected the error itself.
            int serious = events.Count(e => e.Level is 1 or 2), corrected = events.Count(e => e.Level == 3);
            if (serious > 0)
                Add("cpu-errors", HealthArea.Processor, HealthLevel.Warning, title,
                    T($"Windows recorded {serious} serious hardware error(s) in the last 30 days. Undo any overclocking, update Windows and the maker's drivers; if the PC freezes or restarts by itself, take it to a technician.",
                      $"Windows е записал сериозни хардуерни грешки за последните 30 дни: {serious}. Махни овърклока, ако има, обнови Windows и драйверите от производителя; ако компютърът забива или се рестартира сам, занеси го на техник."),
                    $"WHEA: {serious} uncorrected, {corrected} corrected hardware errors in 30 days.", WindowsUpdate());
            else if (corrected >= RepeatedEvents)
                Add("cpu-errors", HealthArea.Processor, HealthLevel.Note, title,
                    T($"The hardware fixed {corrected} small errors by itself in the last 30 days. Nothing was lost; updating Windows and drivers usually stops them.",
                      $"Хардуерът сам е поправил {corrected} дребни грешки за последните 30 дни. Нищо не е загубено; обикновено спират след обновяване на Windows и драйверите."),
                    $"WHEA: {corrected} corrected hardware errors in 30 days.", WindowsUpdate());
            else
                Add("cpu-errors", HealthArea.Processor, HealthLevel.Good, title,
                    T("No serious hardware errors in the last 30 days.", "Няма сериозни хардуерни грешки за последните 30 дни."),
                    $"WHEA: no uncorrected errors, {corrected} corrected, 30 days.");
        }

        public void Memory()
        {
            string title = T("Memory", "Памет");
            string sticks = "", stickFact = "";
            if (facts.Sticks is { Count: > 0 } list)
            {
                string each = string.Join(" + ", list.Select(stick => Gb(stick.Bytes))), factEach = string.Join(" + ", list.Select(stick => Gb(stick.Bytes, fact: true)));
                int? mhz = list.Min(stick => stick.Mhz);
                sticks = T($" Installed: {each}{(mhz is null ? "" : $" at {mhz} MHz")}.", $" Поставени: {each}{(mhz is null ? "" : $" на {mhz} MHz")}.");
                stickFact = $" Sticks {factEach}{(mhz is null ? "" : $" {mhz} MHz")}.";
            }

            if (facts.Memory is not { TotalBytes: > 0 } memory)
                Add("memory", HealthArea.Memory, HealthLevel.Unknown, title,
                    T("I couldn't read how much memory is in use.", "Не успях да прочета колко памет се ползва.") + sticks, "Memory use unreadable." + stickFact);
            else
            {
                long percent = memory.UsedBytes * 100 / memory.TotalBytes;
                bool small = memory.TotalBytes <= SmallRam;
                string use = T($"{Gb(memory.UsedBytes)} of {Gb(memory.TotalBytes)} in use ({percent}%).",
                               $"Заети са {Gb(memory.UsedBytes)} от {Gb(memory.TotalBytes)} ({percent}%).");
                string fact = $"RAM {Gb(memory.TotalBytes, fact: true)}, {percent}% used.{stickFact}";
                var see = new ActionOption(T("See what's using it", "Виж какво я заема"), new PcCheckUp(CheckUpKind.Speed, bulgarian));
                if (percent >= 90)
                    Add("memory", HealthArea.Memory, HealthLevel.Warning, T("Memory is tight", "Паметта не стига"),
                        use + " " + T("With what's running now, the PC has to use the disk instead, which is slow. Close what you don't need" + (small ? "; more memory would help a lot." : "."),
                                      "С това, което работи сега, компютърът посяга към диска, а той е бавен. Затвори каквото не ти трябва" + (small ? "; повече памет би помогнала много." : ".")) + sticks,
                        fact, see);
                else if (memory.TotalBytes <= TinyRam || percent >= (small ? 75 : 80))
                    Add("memory", HealthArea.Memory, HealthLevel.Note, title,
                        use + " " + (memory.TotalBytes <= TinyRam
                            ? T("This is little for today's Windows: keep few apps and browser tabs open.", "Това е малко за днешния Windows: дръж отворени малко програми и раздели в браузъра.")
                            : T("It's getting full.", "Започва да се пълни.")) + sticks, fact, see);
                else
                    Add("memory", HealthArea.Memory, HealthLevel.Good, title, use + " " + T("Enough for what's running.", "Стига за това, което работи.") + sticks, fact);
            }
            MemoryTest();
        }

        void MemoryTest()
        {
            if (facts.MemoryTest is not { Count: > 0 } results) return; // never run, or unreadable: nothing was checked
            // Only the newest run counts; one run can write two entries.
            var newest = results.Where(e => results[0].Time - e.Time < TimeSpan.FromMinutes(5)).ToList();
            string date = Date(results[0].Time);
            string title = T("Windows memory test", "Тест на паметта от Windows");
            if (newest.Any(e => e.Id is 1102 or 1202 || e.Level is 1 or 2))
                Add("memory-test", HealthArea.Memory, HealthLevel.Problem, title,
                    T($"The memory test on {date} found hardware errors. Back up your files and have the memory sticks checked or replaced.",
                      $"Тестът на паметта от {date} е открил хардуерни грешки. Направи копие на файловете си и дай паметта да я проверят или сменят."),
                    $"Windows memory test {Iso(results[0].Time)}: errors found.");
            else if (newest.Any(e => e.Id is 1101 or 1201))
                Add("memory-test", HealthArea.Memory, HealthLevel.Good, title,
                    T($"The last test ({date}) found no errors.", $"Последният тест ({date}) не е открил грешки."),
                    $"Windows memory test {Iso(results[0].Time)}: no errors.");
        }

        public void Disks()
        {
            if (facts.Disks is not { Count: > 0 } disks)
                Add("disk-health", HealthArea.Disks, HealthLevel.Unknown, T("Disk health", "Състояние на дисковете"),
                    T("Windows wouldn't tell me about the disks without administrator rights.", "Windows не ми даде данни за дисковете без администраторски права."),
                    "Disk health unreadable.");
            else
            {
                foreach (DiskInfo disk in disks) Disk(disk);
                if (disks.FirstOrDefault(disk => disk.Number == facts.SystemDisk) is { Kind: DiskKind.Hdd } slow)
                    Add("disk-system-hdd", HealthArea.Disks, HealthLevel.Note, T("Windows runs from a hard disk", "Windows е на твърд диск (HDD)"),
                        T("A spinning hard disk makes starting and opening things slow. Moving Windows to an SSD is the upgrade you'd feel the most.",
                          "Въртящият се диск прави пускането и отварянето бавни. Преместването на Windows на SSD е подобрението, което най-много се усеща."),
                        $"Windows is on an HDD ({slow.Name}).");
            }
            DiskErrors();
            Space();
        }

        void Disk(DiskInfo disk)
        {
            string kind = disk.Kind switch { DiskKind.Ssd => "SSD", DiskKind.Hdd => "HDD", _ => T("disk", "диск") };
            string title = $"{disk.Name} ({(disk.Usb ? "USB " : "")}{kind})";
            (HealthLevel level, string detail, string fact) = disk.Health switch
            {
                DiskHealth.Unhealthy => (HealthLevel.Problem,
                    T("The disk reports that it's failing. Copy your important files somewhere else now, then replace it.",
                      "Дискът съобщава, че се разваля. Копирай важните си файлове другаде още сега, после го смени."), "failing"),
                DiskHealth.Warning => (HealthLevel.Warning,
                    T("Windows reports a warning for this disk. Back up your important files and keep an eye on it.",
                      "Windows дава предупреждение за този диск. Направи копие на важните файлове и го наглеждай."), "health warning"),
                DiskHealth.Healthy => (HealthLevel.Good, T("Reports no problems.", "Не съобщава за проблеми."), "healthy"),
                _ => (HealthLevel.Unknown, T("I couldn't read its health.", "Не успях да прочета състоянието му."), "health unreadable"),
            };
            Add($"disk-health-{disk.Number}", HealthArea.Disks, level, title, detail, $"{kind} {disk.Name}: {fact}.");
        }

        void DiskErrors()
        {
            string title = T("Disk errors", "Грешки от дисковете");
            if (facts.DiskEvents is not { } events)
            {
                Add("disk-errors", HealthArea.Disks, HealthLevel.Unknown, title,
                    T("I couldn't read Windows' record of disk errors.", "Не успях да прочета записите на Windows за грешки от дисковете."),
                    "Disk error log unreadable.");
                return;
            }
            bool Disk(SystemEvent e, int id) => e.Id == id && e.Provider.Equals("disk", StringComparison.OrdinalIgnoreCase);
            int failing = events.Count(e => Disk(e, 52));             // the drive predicts its own failure
            int bad = events.Count(e => Disk(e, 7));                  // bad block
            int files = events.Count(e => e.Id == 55);                // file system structure damaged
            // Retries, resets and controller errors: often a cable, a sleeping drive or a driver.
            var retries = events.Where(e => Disk(e, 51) || Disk(e, 153) || e.Id is 11 or 129).ToList(); // 11 and 129 also come from the drive's controller
            int hiccups = retries.Count, days = retries.Select(e => e.Time.Date).Distinct().Count(); // one pulled USB stick writes many at once
            string fact = $"Disk log 30 days: {failing} failure predictions, {bad} bad blocks, {files} file system damage, {hiccups} retries/resets.";
            string usb = T(" (It can also be a USB drive or stick you plugged in.)", " (Може да е и външен диск или флашка, която си включвал.)");

            if (failing > 0)
                Add("disk-errors", HealthArea.Disks, HealthLevel.Problem, title,
                    T("A disk has warned Windows that it's about to fail. Copy your important files somewhere else now.",
                      "Диск е предупредил Windows, че ще откаже. Копирай важните си файлове другаде още сега.") + usb, fact);
            else if (bad > 0 || files > 0)
                Add("disk-errors", HealthArea.Disks, HealthLevel.Warning, title,
                    (bad > 0 ? T("Windows couldn't read parts of a disk (bad blocks).", "Windows не е успял да прочете части от диск (лоши сектори).")
                             : T("Windows found damage in a disk's file system.", "Windows е открил повреда във файловата система на диск."))
                    + " " + T("Back up your files, then check the drive: right-click it in This PC, Properties, Tools, Check.",
                              "Направи копие на файловете, после провери диска: десен бутон върху него в „Този компютър“, „Свойства“, „Инструменти“, „Проверка“.") + usb,
                    fact);
            else if (hiccups > 0)
                Add("disk-errors", HealthArea.Disks, hiccups >= RepeatedEvents && days >= RepeatedDays ? HealthLevel.Warning : HealthLevel.Note, title,
                    T($"A disk was slow to answer or had to retry {hiccups} time(s) in the last 30 days. If it keeps happening, check its cable and back up your files.",
                      $"За последните 30 дни диск се е бавил или е повтарял опит ({hiccups} пъти). Ако продължава, провери кабела му и направи копие на файловете.") + usb,
                    fact);
            else
                Add("disk-errors", HealthArea.Disks, HealthLevel.Good, title,
                    T("No disk errors in the last 30 days.", "Няма грешки от дисковете за последните 30 дни."), "No disk errors in 30 days.");
        }

        void Space()
        {
            if (facts.Volumes is not { Count: > 0 } volumes)
            {
                Add("disk-space", HealthArea.Disks, HealthLevel.Unknown, T("Free space", "Свободно място"),
                    T("I couldn't read the free space.", "Не успях да прочета свободното място."), "Free space unreadable.");
                return;
            }
            foreach (VolumeInfo volume in volumes)
            {
                bool full = volume.FreeBytes < SystemFullBytesGb * Gib;
                bool low = volume.FreeBytes < Math.Min(SystemLowGb * Gib, volume.TotalBytes / 10);
                HealthLevel level = volume.System
                    ? full ? HealthLevel.Problem : low ? HealthLevel.Warning : HealthLevel.Good
                    : low ? HealthLevel.Note : HealthLevel.Good; // a full data drive slows nothing down
                string free = T($"{Gb(volume.FreeBytes)} free of {Gb(volume.TotalBytes)}.", $"Свободни са {Gb(volume.FreeBytes)} от {Gb(volume.TotalBytes)}.");
                string why = level switch
                {
                    HealthLevel.Good => "",
                    HealthLevel.Note => " " + T("It's nearly full.", "Почти е пълен."),
                    _ => " " + T("Windows needs room to work and update. Free some up.", "На Windows му трябва място, за да работи и да се обновява. Освободи малко."),
                };
                Add($"disk-space-{volume.Name.TrimEnd(':').ToLowerInvariant()}", HealthArea.Disks, level,
                    T($"Space on {volume.Name}", $"Място на {volume.Name}"), free + why,
                    $"{volume.Name}{(volume.System ? " (Windows)" : "")} {Gb(volume.FreeBytes, fact: true)} free of {Gb(volume.TotalBytes, fact: true)}.",
                    level == HealthLevel.Good ? [] : [new ActionOption(T("Find what's taking space", "Виж какво заема място"), new PcCheckUp(CheckUpKind.Space, bulgarian))]);
            }
        }

        public void Graphics()
        {
            // Remote-desktop and virtual-screen adapters aren't the PC's hardware.
            var cards = facts.Gpus?.Where(gpu => !new[] { "Virtual", "Remote", "Mirror", "Parsec" }
                .Any(word => gpu.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();
            if (cards is not { Count: > 0 })
            {
                Add("gpu", HealthArea.Graphics, HealthLevel.Unknown, T("Graphics", "Видеокарта"),
                    T("I couldn't read the graphics card.", "Не успях да прочета видеокартата."), "Graphics card unreadable.");
                return;
            }
            for (int i = 0; i < cards.Count; i++)
            {
                GpuDriver gpu = cards[i];
                string memory = gpu.VramBytes is { } vram ? T($"{Gb(vram)} memory. ", $"{Gb(vram)} памет. ") : "";
                string driver = gpu.Version is null ? T("Driver version unreadable.", "Версията на драйвера не се чете.")
                    : T($"Driver {gpu.Version}", $"Драйвер {gpu.Version}") + (gpu.Date is { } d ? T($" from {Date(d)}.", $" от {Date(d)}.") : ".");
                int? temperature = gpu.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? facts.GpuTemperature : null;
                string heat = temperature is null ? "" : T($" Temperature now: {temperature} °C.", $" Температура сега: {temperature} °C.");
                string fact = $"GPU {gpu.Name}{(gpu.VramBytes is { } bytes ? $" {Gb(bytes, fact: true)}" : "")}, driver {gpu.Version ?? "?"}" +
                              $"{(gpu.Date is { } date ? $" {Iso(date)}" : "")}{(temperature is null ? "" : $", {temperature} C")}.";

                if (gpu.Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) || gpu.Name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase))
                    Add($"gpu-{i}", HealthArea.Graphics, HealthLevel.Warning, T("The graphics driver is missing", "Липсва драйвер за видеокартата"),
                        T("Windows is using its basic stand-in driver, so video and games are slow. Run Windows Update (also its optional updates) or get the driver from the maker's site.",
                          "Windows ползва основен заместващ драйвер, затова видеото и игрите са бавни. Пусни Windows Update (и незадължителните актуализации) или свали драйвера от сайта на производителя."),
                        fact, WindowsUpdate());
                else if (temperature >= GpuTooHot)
                    Add($"gpu-{i}", HealthArea.Graphics, HealthLevel.Warning, gpu.Name,
                        T($"It's very hot: {temperature} °C. Close games or heavy apps and check the fans and air openings for dust.",
                          $"Много е гореща: {temperature} °C. Затвори игрите или тежките програми и провери вентилаторите и отворите за прах.") + " " + driver, fact);
                else if (gpu.Date is { } made && made < facts.Now.AddYears(-OldDriverYears))
                    Add($"gpu-{i}", HealthArea.Graphics, HealthLevel.Note, gpu.Name,
                        memory + driver + heat + " " + T("It's an old driver. If games or video misbehave, look in Windows Update's optional updates or on the maker's site.",
                                                         "Драйверът е стар. Ако игри или видео правят проблеми, виж незадължителните актуализации в Windows Update или сайта на производителя."),
                        fact, WindowsUpdate());
                else
                    Add($"gpu-{i}", HealthArea.Graphics, HealthLevel.Good, gpu.Name, memory + driver + heat, fact);
            }
        }

        public void Battery()
        {
            if (facts.Battery is not { } battery) return; // a desktop
            string title = T("Battery", "Батерия");
            if (battery is not { Design: > 0 and { } design, Full: > 0 and { } full })
            {
                Add("battery", HealthArea.Battery, HealthLevel.Unknown, title,
                    T("The battery doesn't say how worn it is.", "Батерията не казва колко е износена."), "Battery wear unreadable.");
                return;
            }
            long percent = Math.Min(100, full * 100L / design); // a new battery can hold a bit more than its label
            string holds = T($"A full charge holds {percent}% of what it did when new.", $"При пълно зареждане побира {percent}% от това, което е побирала като нова.");
            (HealthLevel level, string advice) =
                percent >= BatteryWorn ? (HealthLevel.Good, "")
                : percent >= BatteryBad ? (HealthLevel.Note, " " + T("Normal wear: it just lasts less unplugged.", "Нормално износване: просто издържа по-малко без зарядно."))
                : (HealthLevel.Warning, " " + T("It's badly worn. If it dies too quickly, have it replaced.", "Силно износена е. Ако свършва твърде бързо, смени я."));
            Add("battery", HealthArea.Battery, level, title, holds + advice, $"Battery holds {percent}% of design capacity ({full} of {design} mWh).");
        }

        public void Devices()
        {
            string title = T("Devices", "Устройства");
            if (facts.Devices is not { } devices)
            {
                Add("devices", HealthArea.Devices, HealthLevel.Unknown, title,
                    T("I couldn't read the list of devices.", "Не успях да прочета списъка с устройства."), "Device list unreadable.");
                return;
            }
            // 45: not connected. 47: safely removed, still plugged in. Switched-off ones (22) last: someone did that on purpose.
            var faulty = devices.Where(device => device.Problem is not (0 or 45 or 47)).OrderBy(device => device.Problem == 22).ToList();
            if (faulty.Count == 0)
            {
                Add("devices", HealthArea.Devices, HealthLevel.Good, title,
                    T("Windows reports no problem with any connected device.", "Windows не отчита проблем с нито едно свързано устройство."),
                    $"{devices.Count} devices, none with a problem code.");
                return;
            }
            for (int i = 0; i < Math.Min(faulty.Count, MaxDevices); i++)
            {
                PnpDevice device = faulty[i];
                ActionOption[] options = device.Problem switch
                {
                    10 or 14 or 43 => [Restart()],
                    28 or 31 => [WindowsUpdate()],
                    _ => [],
                };
                // By name, not by place in the list: the weekly look must know a new problem from an old one.
                string id = $"device-{new string([.. device.Name.Where(char.IsLetterOrDigit).Take(30)]).ToLowerInvariant()}-{device.Problem}";
                Add(Findings.Any(finding => finding.Id == id) ? $"{id}-{i}" : id, HealthArea.Devices, device.Problem == 22 ? HealthLevel.Note : HealthLevel.Warning, device.Name,
                    DeviceReport.Explain(device, bulgarian), $"Device {device.Name}: problem code {device.Problem}.", options);
            }
            if (faulty.Count > MaxDevices)
                Add("devices", HealthArea.Devices, HealthLevel.Note, title,
                    T($"{faulty.Count - MaxDevices} more device(s) have a problem. Device Manager (right-click Start) marks them.",
                      $"Още устройства с проблем: {faulty.Count - MaxDevices}. „Диспечер на устройствата“ (десен бутон върху Старт) ги отбелязва."),
                    $"{faulty.Count - MaxDevices} more devices with problem codes.");
        }

        public void Internet()
        {
            string title = T("Network", "Мрежа");
            var wifi = new ActionOption(T("Wi-Fi settings", "Настройки на Wi-Fi"), new OpenSettings("Wi-Fi", "ms-settings:network-wifi", bulgarian));
            if (facts.Net is not { } net)
                Add("internet", HealthArea.Internet, HealthLevel.Unknown, title,
                    T("I couldn't read the network connection.", "Не успях да прочета мрежовата връзка."), "Network state unreadable.");
            else if (!net.Connected)
                Add("internet", HealthArea.Internet, HealthLevel.Note, title,
                    T("The PC isn't connected to a network right now. If that's not on purpose, check Wi-Fi or the cable.",
                      "В момента компютърът не е свързан с мрежа. Ако не е нарочно, провери Wi-Fi или кабела."), "Not connected to a network.", wifi);
            else if (net.Signal is < WeakSignal)
                Add("internet", HealthArea.Internet, HealthLevel.Note, T("Weak Wi-Fi signal", "Слаб Wi-Fi сигнал"),
                    T($"The signal is {net.Signal}%. Closer to the router, or with fewer walls in between, it will be faster and steadier.",
                      $"Сигналът е {net.Signal}%. По-близо до рутера или с по-малко стени помежду ще е по-бързо и по-стабилно."),
                    $"Connected by Wi-Fi, weak signal {net.Signal}%.", wifi);
            else
            {
                string how = net.Wifi ? "Wi-Fi" + (net.Signal is { } signal ? T($", signal {signal}%", $", сигнал {signal}%") : "") : T("a cable", "кабел");
                Add("internet", HealthArea.Internet, HealthLevel.Good, title,
                    T($"Connected by {how}. I didn't go online to test it.", $"Свързан с {how}. Не съм го пробвал онлайн."),
                    $"Connected by {(net.Wifi ? $"Wi-Fi, signal {net.Signal?.ToString() ?? "?"}%" : "cable")}; internet not tested.");
            }
        }

        /// <summary>Bulgarian gets "1,9 GB"; a Fact is for the model, so it always keeps the point.</summary>
        string Gb(long bytes, bool fact = false)
        {
            string text = (bytes / (double)Gib).ToString(bytes >= 10 * Gib ? "0" : "0.#", CultureInfo.InvariantCulture);
            return (bulgarian && !fact ? text.Replace('.', ',') : text) + " GB";
        }

        string Date(DateTime date) => date.ToString(bulgarian ? "d.MM.yyyy 'г.'" : "d MMM yyyy", CultureInfo.InvariantCulture);

        static string Iso(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
