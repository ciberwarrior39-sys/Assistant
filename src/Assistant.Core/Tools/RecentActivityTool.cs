using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Assistant.Core.Activity;
using Assistant.Core.Llm;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.Core.Tools;

/// <summary>
/// get_recent_activity: which apps and windows the user spent time in. The model picks a period from a
/// fixed list and the code does the time math (rules from the model test). The answer stays on this
/// computer: a turn that uses a tool is never sent to the cloud.
/// </summary>
public sealed class RecentActivityTool(ActivityTracker tracker, Func<string>? currentUserText = null) : ITool
{
    const int MaxApps = 6;
    const int MaxTitlesPerApp = 3;
    const int MaxTitleLength = 70;

    static readonly string[] Periods = ["last_hour", "today", "yesterday", "past_week"];

    public ToolDefinition Definition { get; } = new(
        "get_recent_activity",
        "What the user did on this computer: which apps and windows were active, and for how long.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["period"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("last_hour", "today", "yesterday", "past_week"),
                    ["description"] = "Which stretch of time to look at.",
                },
            },
            ["required"] = new JsonArray("period"),
        });

    public Task<ToolOutcome> ExecuteAsync(JsonElement arguments, CancellationToken ct)
    {
        if (!tracker.Enabled)
            return Task.FromResult(new ToolOutcome("Activity logging is turned off (activityLogging in config.json). Tell the user.")
            {
                Reply = T($"The activity log is turned off, so I don't know. You can turn it on in {Ui.Path("Features")}.",
                          $"Дневникът на активността е изключен, затова не знам. Можеш да го включиш от {Ui.Path("Features")}."),
            });

        string period = arguments.ValueKind == JsonValueKind.Object
                        && arguments.TryGetProperty("period", out JsonElement value)
                        && value.ValueKind == JsonValueKind.String
                        && Periods.Contains(value.GetString())
            ? value.GetString()!
            : "today";

        DateTime now = DateTime.Now;
        (DateTime from, DateTime to, string label) = period switch
        {
            "last_hour" => (now.AddHours(-1), now, "in the last hour"),
            "yesterday" => (now.Date.AddDays(-1), now.Date, "yesterday"),
            "past_week" => (now.Date.AddDays(-6), now, "over the past 7 days"),
            _ => (now.Date, now, "today"),
        };

        IReadOnlyList<ActivityEntry> entries = tracker.Read(from, to);
        List<AppTime> apps = Totals(entries, from, to);
        string when = period switch
        {
            "last_hour" => T("In the last hour", "През последния час"),
            "yesterday" => T("Yesterday", "Вчера"),
            "past_week" => T("Over the past 7 days", "През последните 7 дни"),
            _ => T("Today", "Днес"),
        };
        return Task.FromResult(new ToolOutcome(Summarize(apps, label)) { Reply = Answer(apps, when, currentUserText?.Invoke() ?? "") });
    }

    sealed record AppTime(string Name, double Seconds, List<(string Title, double Seconds)> Titles);

    static List<AppTime> Totals(IReadOnlyList<ActivityEntry> entries, DateTime from, DateTime to)
    {
        var stretches = entries
            .Select(entry => (entry.App, entry.Title,
                              Seconds: (Min(entry.End, to) - Max(entry.Start, from)).TotalSeconds))
            .Where(stretch => stretch.Seconds > 0)
            .ToList();

        return stretches
            .GroupBy(stretch => stretch.App, StringComparer.OrdinalIgnoreCase)
            .Select(app => new AppTime(
                AppName(app.Key),
                app.Sum(stretch => stretch.Seconds),
                app.GroupBy(stretch => stretch.Title)
                   .Select(title => (Title: title.Key, Seconds: title.Sum(stretch => stretch.Seconds)))
                   .OrderByDescending(title => title.Seconds)
                   .Take(MaxTitlesPerApp)
                   .ToList()))
            .OrderByDescending(app => app.Seconds)
            .ToList();
    }

    // Compact on purpose: the local model has a 2048-token context.
    static string Summarize(List<AppTime> all, string label)
    {
        if (all.Count == 0) return $"Nothing was recorded {label}.";
        IEnumerable<AppTime> apps = all.Take(MaxApps);

        var text = new StringBuilder($"Active time {label} (idle time not counted), total {Short(all.Sum(app => app.Seconds))}:\n");
        foreach (var app in apps)
        {
            text.AppendLine($"- {app.Name}: {Short(app.Seconds)}");
            foreach (var title in app.Titles.Where(title => title.Title.Length > 0))
                text.AppendLine($"  - \"{Shorten(title.Title)}\" {Short(title.Seconds)}");
        }
        return text.ToString();
    }

    // The reply, from the numbers (no model call): one app if the question names it, otherwise the top three.
    static string Answer(List<AppTime> apps, string when, string question)
    {
        if (apps.Count == 0)
            return T($"{when} I didn't see you using anything (idle time isn't counted).",
                     $"{when} не засякох никаква активност (времето без действие не се брои).");

        AppTime? asked = apps.FirstOrDefault(app => app.Name.Length >= 3 && question.Contains(app.Name, StringComparison.OrdinalIgnoreCase));
        if (asked is not null)
            return T($"{when} you spent {Duration(asked.Seconds)} in {asked.Name}, out of {Duration(apps.Sum(app => app.Seconds))} of active time.",
                     $"{when} прекара {Duration(asked.Seconds)} {In(asked.Name)}, от общо {Duration(apps.Sum(app => app.Seconds))} активно време.");

        var top = apps.Take(3).ToList();
        string list = top.Count switch
        {
            1 => T($"all of it in {Part(top[0])}", $"изцяло {In(Part(top[0]))}"),
            2 => T($"mostly in {Part(top[0])}, then {Part(top[1])}", $"най-вече {In(Part(top[0]))}, после {In(Part(top[1]))}"),
            _ => T($"mostly in {Part(top[0])}, then {Part(top[1])} and {Part(top[2])}",
                   $"най-вече {In(Part(top[0]))}, после {In(Part(top[1]))} и {In(Part(top[2]))}"),
        };
        string reply = T($"{when} you were active for {Duration(apps.Sum(app => app.Seconds))}, {list}.",
                         $"{when}: {Duration(apps.Sum(app => app.Seconds))} активно време, {list}.");
        if (top[0].Titles.FirstOrDefault(title => title.Title.Length > 0) is { Title.Length: > 0 } main)
            reply += T($" In {top[0].Name} it was mostly \"{Shorten(main.Title)}\".",
                       $" Най-дълго {In(top[0].Name)}: „{Shorten(main.Title)}“.");
        return reply;
    }

    static string Part(AppTime app) => $"{app.Name} ({Duration(app.Seconds)})";

    static string AppName(string exe) => exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;

    static string Shorten(string title) => title.Length > MaxTitleLength ? title[..MaxTitleLength] + "…" : title;

    // "във" before a v or f sound.
    static string In(string name) => (name.Length > 0 && "fvвфFVВФ".Contains(name[0]) ? "във " : "в ") + name;

    // For the reply.
    static string Duration(double seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        if (!Bulgarian) return Short(seconds);
        if (span.TotalMinutes < 1) return "под минута";
        if (span.TotalHours < 1) return QuickAnswers.Minutes((int)span.TotalMinutes);
        return QuickAnswers.Hours((int)span.TotalHours) + (span.Minutes > 0 ? " и " + QuickAnswers.Minutes(span.Minutes) : "");
    }

    // For the model, and the English reply.
    static string Short(double seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        if (span.TotalMinutes < 1) return "under 1 min";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min";
        return $"{(int)span.TotalHours} h {span.Minutes} min";
    }

    static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
