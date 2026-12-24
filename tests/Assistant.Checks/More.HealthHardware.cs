using Assistant.Core.Health;
using Assistant.Core.Setup;
using Assistant.Core.Trouble;

namespace Assistant.Checks;

/// <summary>The check-up's hardware rules: healthy, bad, borderline and unreadable facts, in both languages.</summary>
static partial class More
{
    static partial void HealthHardware(CheckFn check, string root, string cases)
    {
        const long G = 1L << 30;
        var now = new DateTime(2026, 6, 1);
        SystemEvent Event(string provider, int id, int level = 2) => new(provider, id, level, now);
        var healthy = new HardwareFacts
        {
            Now = now, CpuName = "Test CPU", CpuLoad = 12, PassiveLimit = 100, HardwareEvents = [],
            Memory = new(16 * G, 6 * G), Sticks = [new(8 * G, 3200), new(8 * G, 3200)],
            MemoryTest = [Event("Microsoft-Windows-MemoryDiagnostics-Results", 1201, 4)],
            Disks = [new(0, "Fast Disk", DiskKind.Ssd, DiskHealth.Healthy)], SystemDisk = 0,
            Volumes = [new("C:", 200 * G, 500 * G, true)], DiskEvents = [],
            Gpus = [new("NVIDIA GeForce", 4 * G, "1.2.3", now.AddMonths(-3))], GpuTemperature = 50,
            Battery = new(50000, 47000), Devices = [new("Mouse")], Net = new(true, true, 80),
        };
        IReadOnlyList<HealthFinding> Judge(HardwareFacts facts) => HardwareRules.Judge(facts, false);
        HealthLevel? Level(HardwareFacts facts, string id) => Judge(facts).FirstOrDefault(f => f.Id == id)?.Level;
        bool Cyrillic(string text) => text.Any(c => c is >= 'А' and <= 'я');

        check("healthy: all good", Judge(healthy).All(f => f.Level == HealthLevel.Good),
              string.Join(", ", Judge(healthy).Where(f => f.Level != HealthLevel.Good).Select(f => f.Id)));
        check("healthy: every area shown", Judge(healthy).Select(f => f.Area).Distinct().Count() == 7);

        var bad = healthy with
        {
            CpuLoad = 99, PassiveLimit = 60, HardwareEvents = [Event("Microsoft-Windows-WHEA-Logger", 18)],
            Memory = new(8 * G, 15 * G / 2), MemoryTest = [Event("x", 1202)],
            Disks = [new(0, "Old Disk", DiskKind.Hdd, DiskHealth.Unhealthy)],
            Volumes = [new("C:", G, 500 * G, true), new("D:", G, 500 * G, false)], DiskEvents = [Event("disk", 7)],
            Gpus = [new("Microsoft Basic Display Adapter", null, "10.0", new DateTime(2006, 6, 21))],
            Battery = new(50000, 20000), Devices = [new("Card", 28), new("Port", 22), new("Gone", 45), new("Stick", 47)], Net = new(false, false, null),
        };
        check("failing disk, memory errors and a full drive are problems",
              Level(bad, "disk-health-0") == HealthLevel.Problem && Level(bad, "memory-test") == HealthLevel.Problem && Level(bad, "disk-space-c") == HealthLevel.Problem);
        check("a full data drive is only a note", Level(bad, "disk-space-d") == HealthLevel.Note);
        check("heat, hardware errors, memory, bad blocks, no driver, worn battery warn",
              new[] { "cpu-heat", "cpu-errors", "memory", "disk-errors", "gpu-0", "battery" }.All(id => Level(bad, id) == HealthLevel.Warning));
        check("Windows on a hard disk is noted", Level(bad, "disk-system-hdd") == HealthLevel.Note);
        check("disabled is a note, unconnected and safely removed not counted; known by name",
              Level(bad, "device-card-28") == HealthLevel.Warning && Level(bad, "device-port-22") == HealthLevel.Note && Judge(bad).Count(f => f.Area == HealthArea.Devices) == 2);
        check("at most three buttons", Judge(bad).All(f => f.Options.Count <= 3));
        check("facts stay short", Judge(bad).Concat(Judge(healthy)).All(f => f.Fact.Split(' ').Length <= 25),
              string.Join(" | ", Judge(bad).Where(f => f.Fact.Split(' ').Length > 25).Select(f => f.Fact)));

        check("battery 80 is good, 79 a note, 50 a note, 49 a warning",
              Level(healthy with { Battery = new(100, 80) }, "battery") == HealthLevel.Good && Level(healthy with { Battery = new(100, 79) }, "battery") == HealthLevel.Note
              && Level(healthy with { Battery = new(100, 50) }, "battery") == HealthLevel.Note && Level(healthy with { Battery = new(100, 49) }, "battery") == HealthLevel.Warning);
        check("no battery, no finding", Level(healthy with { Battery = null }, "battery") is null);
        check("8 GB at 74% is fine, at 75% a note, at 90% tight; 16 GB at 85% a note",
              Level(healthy with { Memory = new(800, 592) }, "memory") != HealthLevel.Warning
              && Level(healthy with { Memory = new(8 * G, 6 * G) }, "memory") == HealthLevel.Note
              && Level(healthy with { Memory = new(8 * G, 15 * G / 2) }, "memory") == HealthLevel.Warning
              && Level(healthy with { Memory = new(16 * G, 16 * G * 85 / 100 + 1) }, "memory") == HealthLevel.Note);
        check("retries: a few, or many at once, are a note; many over days a warning; the controller's count too",
              Level(healthy with { DiskEvents = [Event("disk", 153, 3)] }, "disk-errors") == HealthLevel.Note
              && Level(healthy with { DiskEvents = [.. Enumerable.Repeat(Event("stornvme", 129, 3), 10)] }, "disk-errors") == HealthLevel.Note
              && Level(healthy with { DiskEvents = [.. Enumerable.Range(0, 10).Select(i => Event("stornvme", 11, 3) with { Time = now.AddDays(-i) })] }, "disk-errors") == HealthLevel.Warning);
        check("another provider's event 7 isn't a bad block", Level(healthy with { DiskEvents = [Event("stornvme", 7)] }, "disk-errors") == HealthLevel.Good);
        check("a few corrected hardware errors are fine", Level(healthy with { HardwareEvents = [Event("w", 17, 3)] }, "cpu-errors") == HealthLevel.Good);
        check("an old driver is only a note",
              Level(healthy with { Gpus = [new("AMD Radeon", null, "1", now.AddYears(-3))] }, "gpu-0") == HealthLevel.Note);
        check("a driver's date is read month first", HardwareCheck.ReadDate("1-31-2026") == new DateTime(2026, 1, 31) && HardwareCheck.ReadDate("12-5-2025") == new DateTime(2025, 12, 5)
              && HardwareCheck.ReadDate(null) is null && HardwareCheck.ReadDate("soon") is null);
        check("memory test never run: no finding", Level(healthy with { MemoryTest = [] }, "memory-test") is null);

        var unreadable = new HardwareFacts { Battery = new(null, null) };
        check("unreadable is unknown, never a problem", Judge(unreadable).Count >= 8 && Judge(unreadable).All(f => f.Level == HealthLevel.Unknown),
              string.Join(", ", Judge(unreadable).Where(f => f.Level != HealthLevel.Unknown).Select(f => f.Id)));

        var halfGb = HardwareRules.Judge(healthy with { Memory = new(3 * G / 2, G / 2) }, true).First(f => f.Id == "memory");
        check("Bulgarian decimals are commas, a fact keeps the point", halfGb.Detail.Contains("от 1,5 GB") && halfGb.Fact.Contains("RAM 1.5 GB"),
              $"{halfGb.Detail} | {halfGb.Fact}");

        foreach (HardwareFacts facts in new[] { healthy, bad, unreadable })
        {
            var bg = HardwareRules.Judge(facts, true);
            check("Bulgarian details are Bulgarian, facts English", bg.All(f => Cyrillic(f.Detail) && !Cyrillic(f.Fact)),
                  string.Join(" | ", bg.Where(f => !Cyrillic(f.Detail) || Cyrillic(f.Fact)).Select(f => f.Detail)));
            check("Bulgarian buttons carry Bulgarian on", bg.SelectMany(f => f.Options).All(o => Cyrillic(o.Label) || o.Label == "Windows Update"));
            check("English has no Cyrillic", Judge(facts).All(f => !Cyrillic(f.Title + f.Detail + string.Concat(f.Options.Select(o => o.Label)))));
        }
    }
}
