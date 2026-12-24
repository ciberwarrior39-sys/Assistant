using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Assistant.Core.Llm;

/// <summary>Talks to a local Ollama server through its /api/chat endpoint, with tool calling.</summary>
public sealed class OllamaProvider(HttpClient http, string model, int contextSize) : ILlmProvider
{
    // Thinking makes answers slower and adds nothing for short tool-routing replies.
    // Models without a thinking switch reject the flag, so it is dropped after the first such error.
    bool sendThinkFlag = true;
    DateTime lastWarmUp;

    /// <summary>The model asked; changed when the user switches to a bigger one (no restart needed).</summary>
    public string Model { get; set; } = model;

    public string Name => $"Ollama ({Model})";

    /// <summary>Tokens for the question and the answer together.</summary>
    public int ContextSize => contextSize;

    /// <summary>How long Ollama keeps the model in memory after a request (the performance profile decides).</summary>
    public TimeSpan KeepAlive { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Starts loading the model without asking anything, so it's ready by the time the question is typed
    /// (the chat bubble opening calls this). At most once a minute; errors are ignored.
    /// </summary>
    public async Task WarmUpAsync()
    {
        if (DateTime.UtcNow - lastWarmUp < TimeSpan.FromMinutes(1)) return;
        lastWarmUp = DateTime.UtcNow;
        var body = new JsonObject { ["model"] = Model, ["keep_alive"] = KeepAliveText };
        try
        {
            using HttpResponseMessage response = await http.PostAsync("api/generate", AsContent(body));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Not running yet: the question will report it.
        }
    }

    string KeepAliveText => $"{Math.Max(0, (int)KeepAlive.TotalSeconds)}s";

    public async Task<LlmResponse> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken ct)
    {
        JsonObject body = BuildBody(messages, tools);
        using HttpResponseMessage response = await PostAsync("api/chat", body, HttpCompletionOption.ResponseContentRead, ct);

        if (!response.IsSuccessStatusCode)
        {
            string error = await response.Content.ReadAsStringAsync(ct);
            throw new LlmException($"{(int)response.StatusCode}: {ExtractError(error)}");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(ct);
        try
        {
            using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return ParseResponse(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Not JSON, or JSON without a message (a proxy's page, a cut-off answer): reported like any other model error.
            throw new LlmException($"Ollama's answer couldn't be read ({ex.GetType().Name})");
        }
    }

    /// <summary>
    /// One question answered as JSON of a given shape (Ollama's "format"). The text comes back as the model wrote it: the
    /// caller checks it, as a model can ignore the shape or run out of room halfway. Through api/generate: in
    /// some Ollama versions the chat endpoint ignores "format" for qwen3.5 with thinking off (ollama issue 14645). Streamed, so that a
    /// slow PC isn't cut off by the HTTP time limit, which then only counts until the first word.
    /// </summary>
    public async Task<string> StructuredAsync(string system, string prompt, JsonObject schema, int maxTokens, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = Model,
            ["system"] = system,
            ["prompt"] = prompt,
            ["format"] = schema.DeepClone(),
            ["stream"] = true,
            ["keep_alive"] = KeepAliveText,
            ["options"] = new JsonObject { ["num_ctx"] = contextSize, ["num_predict"] = maxTokens, ["temperature"] = 0 },
        };
        using HttpResponseMessage response = await PostAsync("api/generate", body, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new LlmException($"{(int)response.StatusCode}: {ExtractError(await response.Content.ReadAsStringAsync(ct))}");

        var answer = new StringBuilder();
        using var lines = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        try
        {
            while (await lines.ReadLineAsync(ct) is { } line)
            {
                if (line.Length == 0) continue;
                using JsonDocument part = JsonDocument.Parse(line);
                if (part.RootElement.TryGetProperty("error", out _)) throw new LlmException(ExtractError(line));
                if (part.RootElement.TryGetProperty("response", out JsonElement text)) answer.Append(text.GetString());
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new LlmException($"Ollama's answer couldn't be read ({ex.GetType().Name})");
        }
        return answer.ToString();
    }

    /// <summary>Frees the model's VRAM right away (game mode). It reloads on the next request.</summary>
    public async Task UnloadAsync(CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = Model, ["keep_alive"] = 0 };
        try
        {
            using HttpResponseMessage response = await http.PostAsync("api/generate", AsContent(body), ct);
        }
        catch (HttpRequestException)
        {
            // Ollama isn't running, so nothing is loaded.
        }
        catch (TaskCanceledException)
        {
        }
    }

    async Task<HttpResponseMessage> PostAsync(string path, JsonObject body, HttpCompletionOption completion, CancellationToken ct)
    {
        Task<HttpResponseMessage> Send() => http.SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = AsContent(body) }, completion, ct);

        if (sendThinkFlag) body["think"] = false;
        HttpResponseMessage response = await Send();

        if (response.StatusCode == HttpStatusCode.BadRequest && sendThinkFlag)
        {
            string error = await response.Content.ReadAsStringAsync(ct);
            if (error.Contains("think", StringComparison.OrdinalIgnoreCase))
            {
                sendThinkFlag = false;
                body.Remove("think");
                response.Dispose();
                response = await Send();
            }
        }
        return response;
    }

    JsonObject BuildBody(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools)
    {
        var messageArray = new JsonArray();
        foreach (ChatMessage message in messages) messageArray.Add(ToJson(message));

        var toolArray = new JsonArray();
        foreach (ToolDefinition tool in tools)
        {
            toolArray.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = tool.Parameters.DeepClone(),
                },
            });
        }

        return new JsonObject
        {
            ["model"] = Model,
            ["messages"] = messageArray,
            ["tools"] = toolArray,
            ["stream"] = false,
            ["keep_alive"] = KeepAliveText,
            ["options"] = new JsonObject { ["num_ctx"] = contextSize },
        };
    }

    static JsonObject ToJson(ChatMessage message)
    {
        string role = message.Role switch
        {
            ChatRole.System => "system",
            ChatRole.User => "user",
            ChatRole.Assistant => "assistant",
            _ => "tool",
        };
        var json = new JsonObject { ["role"] = role, ["content"] = message.Content };

        if (message.ToolCalls.Count > 0)
        {
            var calls = new JsonArray();
            foreach (ToolCall call in message.ToolCalls)
            {
                calls.Add(new JsonObject
                {
                    ["function"] = new JsonObject
                    {
                        ["name"] = call.Name,
                        ["arguments"] = JsonNode.Parse(call.Arguments.GetRawText()),
                    },
                });
            }
            json["tool_calls"] = calls;
        }

        if (message.ToolName is not null) json["tool_name"] = message.ToolName;
        if (message.Images.Count > 0) json["images"] = new JsonArray(message.Images.Select(image => (JsonNode?)JsonValue.Create(image)).ToArray());
        return json;
    }

    static LlmResponse ParseResponse(JsonElement root)
    {
        JsonElement message = root.GetProperty("message");
        string content = message.TryGetProperty("content", out JsonElement c) && c.ValueKind == JsonValueKind.String
            ? c.GetString() ?? ""
            : "";

        var calls = new List<ToolCall>();
        if (message.TryGetProperty("tool_calls", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in list.EnumerateArray())
            {
                if (!item.TryGetProperty("function", out JsonElement function)) continue;
                string name = function.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString() ?? ""
                    : "";
                JsonElement arguments = function.TryGetProperty("arguments", out JsonElement a)
                    ? NormalizeArguments(a)
                    : EmptyObject();
                calls.Add(new ToolCall(name, arguments));
            }
        }

        return new LlmResponse(content.Trim(), calls);
    }

    // Small models sometimes send arguments as a JSON string instead of an object.
    static JsonElement NormalizeArguments(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object) return value.Clone();
        if (value.ValueKind == JsonValueKind.String)
        {
            try
            {
                using JsonDocument parsed = JsonDocument.Parse(value.GetString() ?? "{}");
                if (parsed.RootElement.ValueKind == JsonValueKind.Object) return parsed.RootElement.Clone();
            }
            catch (JsonException)
            {
                // Not JSON: fall through to an empty object, and the tool reports missing arguments.
            }
        }
        return EmptyObject();
    }

    static JsonElement EmptyObject()
    {
        using JsonDocument document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    static string ExtractError(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.String)
                return error.GetString() ?? body;
        }
        catch (JsonException)
        {
            // Plain-text error body.
        }
        return body.Length > 200 ? body[..200] : body;
    }

    static StringContent AsContent(JsonObject body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");
}
