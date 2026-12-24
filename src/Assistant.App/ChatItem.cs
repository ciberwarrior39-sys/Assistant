using System.Windows;
using Assistant.Core;
using Assistant.Core.Llm;
using Assistant.Core.Search;
using Assistant.Core.Understanding;

namespace Assistant.App;

/// <summary>One message in the chat window: the user's (Who starts with "You") or the assistant's.</summary>
public sealed class ChatItem
{
    public required string Who { get; init; }
    public required string Text
    {
        get => text;
        init
        {
            text = value;
            Parts = CodeBlocks.Split(value).Select(part => new MessagePart(part)).ToList();
        }
    }
    string text = "";

    /// <summary>The message as prose and code blocks (code keeps its exact layout, in a monospace box).</summary>
    public IReadOnlyList<MessagePart> Parts { get; private init; } = [];

    /// <summary>Web pages the cloud model searched for this answer.</summary>
    public IReadOnlyList<WebSource> Sources
    {
        get => sources;
        init
        {
            sources = value;
            SourceLinks = value.Select(source => new SourceLink(source)).ToList();
        }
    }
    IReadOnlyList<WebSource> sources = [];

    public IReadOnlyList<SourceLink> SourceLinks { get; private init; } = [];
    public Visibility SourcesVisibility => SourceLinks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public IReadOnlyList<FileHit> Files
    {
        get => files;
        init
        {
            files = value;
            FileRows = value.Select(hit => new FileRow(hit)).ToList();
        }
    }
    IReadOnlyList<FileHit> files = [];

    /// <summary>The files as rows for the chat (kind, name, folder, date).</summary>
    public IReadOnlyList<FileRow> FileRows { get; private init; } = [];

    /// <summary>Shown word for word under the reply, for example what was saved to memory.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>After a screen or selected-text answer, with cloud chat connected: the request to send there.</summary>
    public string? CloudQuestion { get; init; }

    /// <summary>The selected text to send with it. Null: it's a screen question, read off the screenshot first.</summary>
    public string? CloudText { get; init; }

    /// <summary>After a cloud answer that only heard the topic of private answers: what they said, names hidden.</summary>
    public Masked? Found { get; init; }

    public Visibility CloudButtonVisibility => CloudQuestion is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The language of the labels under it, when the question (or the reply) doesn't say: text help.</summary>
    public bool? InBulgarian { get; init; }

    // Labels are read on the UI thread, outside the turn: the item's own words say the language.
    bool Bulgarian => InBulgarian ?? ReplyLanguage.IsBulgarian(Question ?? Text);

    public string CloudButtonLabel => Found is not null ? (Bulgarian ? "Изпрати намереното, със скрити имена…" : "Send what I found, names hidden…")
                                    : CloudText is null ? (Bulgarian ? "Реши го с облачния чат…" : "Solve with cloud chat…")
                                    : (Bulgarian ? "Питай облачния чат…" : "Ask cloud chat instead…");

    /// <summary>A reworded follow-up: what it was understood as, on the small line under the reply.</summary>
    public string? UnderstoodAs { get; init; }

    /// <summary>Set on answers worth pasting somewhere (translations, fixed text); Copy otherwise copies the reply.</summary>
    public string? CopyText { get; init; }

    /// <summary>On replies to a message: what was asked and who answered, for the 👍/👎 buttons.</summary>
    public string? Question { get; init; }
    public string Source { get; init; } = "";

    /// <summary>A factual question cloud chat answered: "Search the web" looks further (Groq's search).</summary>
    public string? WebSearchQuestion { get; init; }
    public Visibility WebSearchVisibility => WebSearchQuestion is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Cloud chat didn't answer a factual question: "Try again".</summary>
    public string? RetryQuestion { get; init; }
    public Visibility RetryVisibility => RetryQuestion is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The answer came from saved facts: "Look it up" asks cloud chat (and Wikipedia) the same question.</summary>
    public string? LookUpQuestion { get; init; }
    public Visibility LookUpVisibility => LookUpQuestion is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Buttons under the reply: which app to open, or a confirmation.</summary>
    public IReadOnlyList<ChoiceButton> Choices { get; init; } = [];

    public bool IsUser => Who.StartsWith("You", StringComparison.Ordinal);

    public Visibility UserVisibility => IsUser ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ReplyVisibility => IsUser ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Copy, 👍 and 👎: under replies to a message, and under answers worth pasting.</summary>
    public Visibility MetaVisibility => !IsUser && (Question is not null || CopyText is not null) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility RateVisibility => Question is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>"via Groq" when the cloud answered; a note when it was asked but didn't answer; nothing for the app itself.</summary>
    public string SourceLabel => string.Join("  ·  ", new[] { UnderstoodAs is null ? "" : Bulgarian ? $"разбрано като „{UnderstoodAs}“" : $"understood as \"{UnderstoodAs}\"", Via }
                                                         .Where(part => part.Length > 0));

    string Via => Source switch
    {
        "" or "local" => "",
        _ when Source.Contains("cloud unavailable", StringComparison.Ordinal) =>
            Bulgarian ? "Облачният чат не отговори, затова отговори локалният модел" : "Cloud chat didn't answer, so the local model did",
        _ => Bulgarian ? $"чрез {Source}" : $"via {Source}",
    };
}
