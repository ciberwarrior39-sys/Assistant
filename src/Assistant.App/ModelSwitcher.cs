using System.IO;
using System.Net.Http;
using System.Threading;
using System.Text.Json;
using Assistant.Core;
using Assistant.Core.Diagnostics;
using Assistant.Core.Llm;
using Assistant.Core.Setup;
using Assistant.Core.Storage;

namespace Assistant.App;

/// <summary>
/// Trying the bigger local model from the offer card: download it, time it and the current one on this PC, and keep
/// the bigger one only if it's quick enough (<see cref="ModelCatalog.FastEnough"/>). Switching takes effect at once,
/// and only then is the old model deleted; otherwise the download is deleted and nothing changes. Models in an Ollama
/// the user installed themselves are never deleted: other programs may use them.
/// </summary>
public sealed class ModelSwitcher(AppConfig config, Action saveConfig, OllamaProvider localModel, DependencyService dependencies)
{
    public async Task TryAsync(ModelOfferItem card, CancellationToken ct)
    {
        string old = card.Current.Name, bigger = card.Bigger.Name;
        var url = new Uri(config.OllamaUrl.TrimEnd('/') + "/");
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // a 4 GB download takes a while
        bool downloaded = false;
        try
        {
            if (!OllamaRuntime.HasModel(await OllamaRuntime.ModelsAsync(http, url, ct), bigger))
            {
                var progress = new Progress<SetupProgress>(step => card.Show(step.Stage, step.Fraction));
                card.Show(Ui.T($"Downloading {bigger}...", $"Изтеглям {bigger}..."), null);
                await OllamaRuntime.PullAsync(http, url, bigger, progress, ct);
                downloaded = true;
            }

            card.Show(Ui.T($"Timing {card.Current.Short} and {card.Bigger.Short} on this PC (about a minute)...",
                           $"Измервам {card.Current.Short} и {card.Bigger.Short} на този компютър (около минута)..."), null);
            ModelTiming before = await OllamaRuntime.TimeAnswerAsync(http, url, old, config.ContextSize, ct);
            await OllamaRuntime.UnloadAsync(http, url, old, ct);
            ModelTiming after = await OllamaRuntime.TimeAnswerAsync(http, url, bigger, config.ContextSize, ct);
            DiagnosticLog.Info($"Model timing: {old} {before.Time.TotalSeconds:0.0}s, {bigger} {after.Time.TotalSeconds:0.0}s (answered: {after.Answered})");
            string times = Ui.T($"{card.Bigger.Short} answers in {Seconds(after)} here, {card.Current.Short} in {Seconds(before)}",
                                $"тук {card.Bigger.Short} отговаря за {Seconds(after)}, а {card.Current.Short} за {Seconds(before)}");

            if (ModelCatalog.KeepBigger(after))
            {
                // It works: switch now, then free the old one.
                localModel.Model = bigger;
                dependencies.Model = bigger;
                config.Model = bigger;
                Offered(bigger);
                string removed = await RemoveAsync(http, url, old, card.Current, ct);
                card.Finish(Ui.T($"✓ Switched to {bigger}. {times}.{removed}", $"✓ Вече ползвам {bigger}: {times}.{removed}"));
                return;
            }

            await OllamaRuntime.UnloadAsync(http, url, bigger, ct);
            if (downloaded) await OllamaRuntime.DeleteAsync(http, url, bigger, ct);
            Offered(bigger);
            string dropped = downloaded ? Ui.T("The download was deleted again.", "Изтегленото е изтрито.") : "";
            card.Finish(after.Answered
                ? Ui.T($"Staying on {old}: {times}, and more than {ModelCatalog.FastEnough.TotalSeconds:0} seconds would make every " +
                       $"reply feel slow. {dropped}",
                       $"Оставам на {old}: {times}, а над {ModelCatalog.FastEnough.TotalSeconds:0} секунди всеки отговор " +
                       $"би изглеждал бавен. {dropped}")
                : Ui.T($"Staying on {old}: {bigger} didn't give an answer here. {dropped}", $"Оставам на {old}: тук {bigger} не даде отговор. {dropped}"));
        }
        catch (OperationCanceledException)
        {
            if (downloaded && config.Model != bigger) await DropDownloadAsync(http, url, bigger);
            card.Finish(Ui.T($"Stopped. Still on {old}.", $"Спрях. Оставам на {old}."));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or JsonException)
        {
            DiagnosticLog.Error("Trying the bigger model failed", ex);
            if (downloaded && config.Model != bigger) await DropDownloadAsync(http, url, bigger);
            card.Finish(Ui.T($"That didn't work ({ex.Message}). Still on {old}, nothing changed. Is the internet on? " +
                             "The offer comes back next time the assistant starts.",
                             $"Не се получи ({ex.Message}). Оставам на {old}, нищо не е променено. Има ли интернет? " +
                             "Предложението ще се появи пак при следващото стартиране на асистента."));
        }
    }

    // Stopped or failed after the download finished: delete it again (not cancellable), or it stays behind as GBs on disk.
    static async Task DropDownloadAsync(HttpClient http, Uri url, string bigger)
    {
        try { await OllamaRuntime.DeleteAsync(http, url, bigger, CancellationToken.None); }
        catch (Exception ex)
        {
            DiagnosticLog.Error("Deleting the downloaded model failed", ex);
        }
    }

    // The old model, after switching: deleted from the app's own Ollama; left alone in the user's own one.
    async Task<string> RemoveAsync(HttpClient http, Uri url, string old, LocalModelInfo oldInfo, CancellationToken ct)
    {
        if (!config.OllamaEmbedded)
            return Ui.T($" {old} is still in your own Ollama, since other programs may use it (\"ollama rm {old}\" removes it).",
                        $" {old} остава в твоята Ollama, защото може да го ползват и други програми („ollama rm {old}“ го премахва).");
        try
        {
            await OllamaRuntime.UnloadAsync(http, url, old, ct);
            await OllamaRuntime.DeleteAsync(http, url, old, ct);
            return Ui.T($" {old} was deleted ({oldInfo.DownloadGb:0.0} GB freed).", $" Изтрих {old} (освободени {oldInfo.DownloadGb:0.0} GB).");
        }
        // Stopped here too: the switch is already done, so the card must say so, not "Still on …".
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or OperationCanceledException)
        {
            DiagnosticLog.Error("Deleting the old model failed", ex);
            return Ui.T($" {old} couldn't be deleted this time; it isn't used anymore.", $" Този път не успях да изтрия {old}; вече не се ползва.");
        }
    }

    void Offered(string model)
    {
        config.ModelOffersDone = [.. config.ModelOffersDone, model];
        saveConfig();
    }

    static string Seconds(ModelTiming timing) => Ui.T($"{timing.Time.TotalSeconds:0.0} s", $"{timing.Time.TotalSeconds:0.0} сек");
}
