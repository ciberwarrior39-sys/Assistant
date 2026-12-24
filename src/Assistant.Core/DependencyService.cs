using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Assistant.Core.Llm;
using Assistant.Core.Search;

namespace Assistant.Core;

/// <summary>Optional dependencies (the cloud providers) show as "not set up" instead of an error.</summary>
public sealed record DependencyStatus(string Name, bool Ready, string Detail)
{
    public bool Optional { get; init; }

    // What the bubble decides on: Detail is in the interface's language.
    public bool NotSetUp { get; init; }
    public bool ModelMissing { get; init; }
}

/// <summary>
/// The one place that knows whether each external dependency is ready.
/// The setup wizard (build step 10) will plug in here to install what is missing.
/// </summary>
public sealed class DependencyService(
    HttpClient ollama,
    string model,
    IFileSearch fileSearch,
    IReadOnlyList<CloudEndpoint> cloudEndpoints,
    HttpClient cloudHttp,
    bool localModel = true)
{
    /// <summary>The local model checked for; changed with the assistant's when the user switches.</summary>
    public string Model { get; set; } = model;

    public async Task<IReadOnlyList<DependencyStatus>> CheckAllAsync(CancellationToken ct)
    {
        DependencyStatus brain = localModel
            ? await CheckOllamaAsync(ct)
            : new DependencyStatus(Ui.T("Local model", "Локален модел"), true, Ui.T("off (Lite)", "изключен (Lite)")) { Optional = true };
        var statuses = new List<DependencyStatus> { brain, CheckFileSearch() };
        foreach (CloudEndpoint endpoint in cloudEndpoints) statuses.Add(await CheckCloudAsync(endpoint, ct));
        return statuses;
    }

    async Task<DependencyStatus> CheckOllamaAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using HttpResponseMessage response = await ollama.GetAsync("api/tags", timeout.Token);
            response.EnsureSuccessStatusCode();
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));

            bool hasModel = document.RootElement.TryGetProperty("models", out JsonElement models)
                && models.ValueKind == JsonValueKind.Array
                && models.EnumerateArray().Any(m =>
                    m.TryGetProperty("name", out JsonElement name) && IsSameModel(name.GetString(), Model));

            return hasModel
                ? new DependencyStatus("Ollama", true, Model)
                : new DependencyStatus("Ollama", false, Ui.T($"model missing, run: ollama pull {Model}", $"моделът липсва, изпълни: ollama pull {Model}")) { ModelMissing = true };
        }
        catch (HttpRequestException)
        {
            return new DependencyStatus("Ollama", false, Ui.T("not running", "не е стартирана"));
        }
        catch (OperationCanceledException)
        {
            return new DependencyStatus("Ollama", false, Ui.T("not responding", "не отговаря"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Something else answers at that address (not Ollama's JSON): a status, not a crash of the status check.
            return new DependencyStatus("Ollama", false, Ui.T("unexpected answer, check ollamaUrl in config.json", "неочакван отговор, провери ollamaUrl в config.json"));
        }
    }

    DependencyStatus CheckFileSearch() =>
        fileSearch.IsAvailable(out string problem)
            ? new DependencyStatus(fileSearch.Name, true, Ui.T("ready", "готово"))
            : new DependencyStatus(fileSearch.Name, false, problem);

    // A cheap authenticated request that tells whether the key works, without using chat quota.
    async Task<DependencyStatus> CheckCloudAsync(CloudEndpoint endpoint, CancellationToken ct)
    {
        if (!endpoint.HasKey)
            return new DependencyStatus(endpoint.Name, false, Ui.T("not set up (optional)", "не е настроен (по желание)")) { Optional = true, NotSetUp = true };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint.BaseAddress, endpoint.KeyCheckPath));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);
            using HttpResponseMessage response = await cloudHttp.SendAsync(request, timeout.Token);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new DependencyStatus(endpoint.Name, false, Ui.T("key rejected, check config.json", "ключът е отхвърлен, провери config.json"));
            if (response.StatusCode != HttpStatusCode.OK)
                return new DependencyStatus(endpoint.Name, false, Ui.T($"error {(int)response.StatusCode}", $"грешка {(int)response.StatusCode}"));
            if (endpoint.FallbackModels.Count == 0)
                return new DependencyStatus(endpoint.Name, true, endpoint.Model);

            // The key check returned the models this key may use: confirm the configured one is among them.
            IReadOnlyList<string> available = OpenAiCompatibleProvider.ParseModelIds(
                await response.Content.ReadAsStringAsync(timeout.Token));
            if (available.Contains(endpoint.Model))
                return new DependencyStatus(endpoint.Name, true, endpoint.Model);

            string? fallback = endpoint.FallbackModels.FirstOrDefault(model => available.Contains(model));
            return fallback is not null
                ? new DependencyStatus(endpoint.Name, true, Ui.T($"{fallback} ({endpoint.Model} unavailable)", $"{fallback} ({endpoint.Model} не е достъпен)"))
                : new DependencyStatus(endpoint.Name, false, Ui.T($"{endpoint.Model} unavailable, no fallback model", $"{endpoint.Model} не е достъпен, няма резервен модел"));
        }
        catch (HttpRequestException)
        {
            return new DependencyStatus(endpoint.Name, false, Ui.T("offline", "няма връзка"));
        }
        catch (OperationCanceledException)
        {
            return new DependencyStatus(endpoint.Name, false, Ui.T("not responding", "не отговаря"));
        }
    }

    static bool IsSameModel(string? listed, string wanted) =>
        string.Equals(listed, wanted, StringComparison.OrdinalIgnoreCase)
        || string.Equals(listed, wanted + ":latest", StringComparison.OrdinalIgnoreCase);
}
