using System.Text.Json;
using Assistant.Core.Diagnostics;

namespace Assistant.Core.Activity;

/// <summary>The contents of exclusions.json.</summary>
public sealed class ExclusionRules
{
    public string[] Apps { get; set; } = [];
    public string[] WindowTitlesContaining { get; set; } = [];
}

/// <summary>
/// Apps and window titles that are never logged, from exclusions.json.
/// Edits to the file take effect within seconds, without a restart.
/// </summary>
public sealed class Exclusions(string path)
{
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);

    ExclusionRules rules = new();
    bool loaded; // rules came from the file at least once
    DateTime loadedStamp = DateTime.MinValue;
    DateTime lastCheck = DateTime.MinValue;

    public bool IsExcluded(string app, string title)
    {
        ReloadIfChanged();
        return rules.Apps.Any(excluded => string.Equals(excluded, app, StringComparison.OrdinalIgnoreCase))
            || rules.WindowTitlesContaining.Any(part => part.Length > 0 && title.Contains(part, StringComparison.OrdinalIgnoreCase));
    }

    void ReloadIfChanged()
    {
        if (DateTime.UtcNow - lastCheck < CheckEvery) return;
        lastCheck = DateTime.UtcNow;

        DateTime stamp;
        try
        {
            if (!File.Exists(path)) return;
            stamp = File.GetLastWriteTimeUtc(path);
            if (stamp == loadedStamp) return;
            ExclusionRules read = JsonSerializer.Deserialize<ExclusionRules>(File.ReadAllText(path), Options) ?? new ExclusionRules();
            // A hand edit like "apps": null or [null] would otherwise fail on every check, once a second.
            read.Apps = (read.Apps ?? []).OfType<string>().ToArray();
            read.WindowTitlesContaining = (read.WindowTitlesContaining ?? []).OfType<string>().ToArray();
            rules = read;
            loaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // the file is being saved; try again next time
        }
        catch (JsonException ex)
        {
            // Keep the previous rules rather than logging everything because of a typo. With none yet (the file was
            // already broken at startup), the starter ones: password managers and private windows stay out of the log.
            if (loaded)
            {
                DiagnosticLog.Error("exclusions.json is not valid JSON; keeping the previous rules", ex);
            }
            else
            {
                DiagnosticLog.Error("exclusions.json is not valid JSON; using the starter rules until it's fixed", ex);
                rules = Defaults();
            }
            stamp = File.GetLastWriteTimeUtc(path);
        }
        loadedStamp = stamp;
    }

    /// <summary>The rules exclusions.json starts with.</summary>
    public static ExclusionRules Defaults() =>
        JsonSerializer.Deserialize<ExclusionRules>(Storage.DataFolder.DefaultExclusions, Options) ?? new ExclusionRules();
}
