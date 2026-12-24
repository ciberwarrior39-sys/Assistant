using Assistant.Core.Actions;

namespace Assistant.Core.Health;

/// <summary>Good: checked and fine. Note: worth knowing. Warning: fix it when you can. Problem: fix it now. Unknown: couldn't be checked.</summary>
public enum HealthLevel { Good, Note, Warning, Problem, Unknown }

/// <summary>The report's sections, in the order they're shown.</summary>
public enum HealthArea { Security, Windows, Apps, Processor, Memory, Disks, Graphics, Battery, Devices, Internet }

/// <summary>One result of the full check-up.</summary>
/// <param name="Id">Short and stable ("disk-health-0"): how the local model points at it.</param>
/// <param name="Title">What it is, in a few plain words, in the report's language.</param>
/// <param name="Detail">What it means for the user and what to do, in the report's language.</param>
/// <param name="Fact">The same as one compact English line with the numbers, for the local model. No personal data beyond app and device names.</param>
public sealed record HealthFinding(string Id, HealthArea Area, HealthLevel Level, string Title, string Detail, string Fact)
{
    /// <summary>Fixes, as buttons. Nothing is changed without a press.</summary>
    public IReadOnlyList<ActionOption> Options { get; init; } = [];
}

/// <summary>
/// Who asked. Asked: the user did, so it may take minutes and look online for app updates.
/// Weekly: by itself, quietly: only what's quick and local.
/// </summary>
public enum HealthRun { Asked, Weekly }

/// <summary>An installed app with a newer version out (winget).</summary>
public sealed record AppUpdate(string Name, string Id, string Installed, string Available);
