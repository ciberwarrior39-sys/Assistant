using System.Text.Json;
using Assistant.Core;
using Assistant.Core.Agenda;
using Assistant.Core.Llm;
using Assistant.Core.Mail;
using Assistant.Core.Tools;
using Assistant.Core.Understanding;

namespace Assistant.Checks;

/// <summary>
/// Safety: a screenshot only when the user's own message is about the screen, mail and calendar buttons as turns of their
/// own (so a follow-up works), more file types that run code and ask first, and fewer scam false alarms.
/// </summary>
static partial class More
{
    static partial void Safety(CheckFn check, string root, string cases)
    {
        ScreenGateChecks(check);
        ButtonTurnChecks(check, root, cases);
        RunnableChecks(check);
        ScamLinkChecks(check);
    }

    // ---- look_at_screen: only when asked --------------------------------------------------------------------------

    static void ScreenGateChecks(CheckFn check)
    {
        foreach (string asked in new[]
                 {
                     "what does this error mean?", "look at this", "what's on my screen", "can you see my screen?",
                     "read this for me", "explain this message", "what am I looking at?", "solve this exercise",
                     "what's in this window?", "какво пише на екрана?", "погледни това", "какво значи тази грешка?",
                     "обясни ми тази задача", "виждаш ли прозореца?",
                 })
            check($"screen: \"{asked}\" is a screen question", LookAtScreenTool.IsScreenQuestion(asked));

        foreach (string chat in new[] { "tell me a joke", "what's the capital of France?", "remember that I like jazz", "разкажи ми виц", "how are you?" })
            check($"screen: \"{chat}\" isn't a screen question", !LookAtScreenTool.IsScreenQuestion(chat));

        // The tool itself refuses when the message being answered isn't about the screen: no capture at all.
        string userText = "tell me a joke";
        int captures = 0;
        var tool = new LookAtScreenTool(new ScreenModel(), () => { captures++; return new WindowShot([1, 2, 3], "Notepad"); }, () => userText);
        JsonElement arguments = JsonSerializer.SerializeToElement(new { question = "what is on the screen?" });
        ToolOutcome refused = tool.ExecuteAsync(arguments, CancellationToken.None).GetAwaiter().GetResult();
        check("screen: the tool takes no screenshot when the message isn't about the screen",
              captures == 0 && refused.ScreenQuestion is null && !tool.HasRecentShot, refused.TextForModel);

        userText = "какво пише на екрана?";
        ToolOutcome allowed = tool.ExecuteAsync(arguments, CancellationToken.None).GetAwaiter().GetResult();
        check("screen: the tool looks when the (Bulgarian) message asks about the screen",
              captures == 1 && allowed.ScreenQuestion is not null && tool.HasRecentShot, allowed.TextForModel);
        tool.Dispose();
        check("screen: Drop forgets the kept screenshot", !tool.HasRecentShot);

        // Through the assistant: a model that asks for the screen on every message, with no cloud.
        int shots = 0;
        var model = new ScreenModel();
        AssistantService? service = null;
        var screen = new LookAtScreenTool(model, () => { shots++; return new WindowShot([1, 2, 3], "Notepad"); }, () => service?.CurrentUserText ?? "");
        service = new AssistantService(model, [screen]);
        AssistantReply joke = service.SendAsync("tell me a joke", CancellationToken.None).GetAwaiter().GetResult();
        check("screen: the model can't take a screenshot for \"tell me a joke\"", shots == 0 && joke.CloudFollowUp is null, $"{shots} shot(s): {joke.Text}");

        AssistantReply english = service.SendAsync("what does this error mean?", CancellationToken.None).GetAwaiter().GetResult();
        check("screen: \"what does this error mean?\" still looks at the screen (router)", shots == 1 && english.Text == ScreenModel.Seen,
              $"{shots} shot(s): {english.Text}");

        AssistantReply bulgarian = service.SendAsync("какво пише в този прозорец?", CancellationToken.None).GetAwaiter().GetResult();
        check("screen: \"какво пише в този прозорец?\" still looks at the screen (model)", shots == 2 && bulgarian.Text == ScreenModel.Seen,
              $"{shots} shot(s): {bulgarian.Text}");
        screen.Dispose();
    }

    /// <summary>A local model that asks for look_at_screen whenever it may, and describes any screenshot it is shown.</summary>
    sealed class ScreenModel : ILlmProvider
    {
        public const string Seen = "A window with an error in it.";

        public string Name => "stand-in screen model";

        public Task<LlmResponse> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken ct)
        {
            if (messages.Any(message => message.Images is { Count: > 0 })) return Task.FromResult(new LlmResponse(Seen, []));
            if (tools.Any(tool => tool.Name == "look_at_screen") && messages.Count > 0 && messages[^1].Role == ChatRole.User)
            {
                var call = new ToolCall("look_at_screen", JsonSerializer.SerializeToElement(new { question = messages[^1].Content }));
                return Task.FromResult(new LlmResponse("", [call]));
            }
            return Task.FromResult(new LlmResponse("Here's a joke.", []));
        }
    }

    // ---- Mail and calendar buttons -----------------------------------------------------------------------------------

    static void ButtonTurnChecks(CheckFn check, string root, string cases)
    {
        string memory = Path.Combine(cases, "memory");
        AssistantService mail = Program.Build("no-cloud", Path.Combine(root, "mail"), memory);
        AssistantReply pressed = mail.RunActionAsync(new CheckMail(), CancellationToken.None).GetAwaiter().GetResult();
        IReadOnlyList<Turn> recent = mail.Conversation.Recent(DateTime.Now);
        check("button: the mail button is recorded as a mail turn",
              pressed.Route == "mail" && recent.Count == 1 && recent[^1].Route == "mail" && recent[^1].Asked == "any new emails",
              $"{pressed.Route} / {string.Join(", ", recent.Select(turn => $"{turn.Route}: {turn.Asked}"))}");
        check("button: the mail button reads the inbox", pressed.Text.Contains("Ivan", StringComparison.Ordinal), pressed.Text);
        AssistantReply ivan = mail.SendAsync("and from Ivan?", CancellationToken.None).GetAwaiter().GetResult();
        check("button: \"and from Ivan?\" after the mail button is a mail follow-up", ivan.Route == "followup>mail", $"{ivan.Route}: {ivan.Text}");

        AssistantService work = Program.Build("no-cloud", Path.Combine(root, "work"), memory);
        work.RunActionAsync(new CheckMail(From: "Ivan", Account: "work"), CancellationToken.None).GetAwaiter().GetResult();
        check("button: a mail button for one sender and mailbox is recorded in typed words",
              work.Conversation.Recent(DateTime.Now) is [{ Asked: "any emails from Ivan on my work email", Route: "mail" }],
              string.Join(", ", work.Conversation.Recent(DateTime.Now).Select(turn => turn.Asked)));

        AssistantService calendar = Program.Build("no-cloud", Path.Combine(root, "calendar"), memory);
        AssistantReply agenda = calendar.RunActionAsync(new CheckCalendar("tomorrow"), CancellationToken.None).GetAwaiter().GetResult();
        check("button: the calendar button is recorded as a calendar turn",
              agenda.Route == "calendar" && calendar.Conversation.Recent(DateTime.Now) is [{ Route: "calendar", Asked: "what's on my calendar tomorrow" }],
              agenda.Route);
        AssistantReply friday = calendar.SendAsync("and Friday?", CancellationToken.None).GetAwaiter().GetResult();
        check("button: \"and Friday?\" after the calendar button is a calendar follow-up", friday.Route == "followup>calendar", $"{friday.Route}: {friday.Text}");
    }

    // ---- Files that run code ---------------------------------------------------------------------------------------

    static void RunnableChecks(CheckFn check)
    {
        foreach (string file in new[] { @"C:\Users\Me\Desktop\Site.url", @"C:\Apps\Tool.appref-ms", @"C:\Downloads\setup.application", @"C:\Tools\devmgmt.MSC" })
            check($"runs: opening {Path.GetFileName(file)} asks first", FileFollowUps.Runs(file));
        check("runs: a .docx doesn't ask", !FileFollowUps.Runs(@"C:\Docs\CV.docx"));
    }

    // ---- Scam links ------------------------------------------------------------------------------------------------

    static void ScamLinkChecks(CheckFn check)
    {
        foreach (string honest in new[]
                 {
                     "Market news: https://finance.yahoo.com/quote/AAPL", "The docs are at https://cloud.google.com/run/docs",
                     "See https://meta.stackexchange.com/questions/1", "Join our server on https://revolt.chat",
                     "Ask at https://apple.stackexchange.com/questions/2", "The code is at https://github.com/microsoft/vscode",
                     "Recipe: https://www.bbcgoodfood.com/recipes/apple-pie", "Read https://en.wikipedia.org/wiki/PayPal",
                 })
        {
            ScamReport report = ScamSigns.Check(honest);
            check($"scam: no sign for {honest}", report.Signs.Count == 0, string.Join(" / ", report.Signs));
        }

        (string Text, string Brand)[] fakes =
        [
            ("Log in: https://paypal.com.evil.xyz/login", "PayPal"),
            ("Log in: https://paypal.secure-login.com/", "PayPal"),
            ("Log in: https://evil.com/paypal", "PayPal"),
            ("Log in: https://evil.com/paypal-login/index.php", "PayPal"),
            ("Track it: https://ups.com.evil.com/track", "UPS"),
            ("Sign in: https://meta-login.top/", "Facebook"),
            ("Pay at https://www.dhl-paket-help.top/pay", "DHL"),
            ("Your order: https://paypall.com/invoice", "PayPal"),
            ("Your card: https://revoluut.com/card", "Revolut"),
            ("Your Steam account: https://steamcommunlty.com/login", "Steam"),
            ("Log in at https://paypa1-secure.com/login", "PayPal"),
        ];
        foreach ((string text, string brand) in fakes)
        {
            ScamReport report = ScamSigns.Check(text);
            check($"scam: {text} is flagged as not {brand}", report.Signs.Any(sign => sign.Contains(brand, StringComparison.Ordinal)),
                  string.Join(" / ", report.Signs));
        }
    }
}
