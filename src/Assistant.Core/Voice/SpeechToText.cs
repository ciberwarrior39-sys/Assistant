using System.Text;
using System.Text.RegularExpressions;
using Assistant.Core.Diagnostics;
using Whisper.net;
using Whisper.net.Ggml;

namespace Assistant.Core.Voice;

/// <summary>
/// Local Whisper (whisper.cpp through Whisper.net) on the CPU, so the GPU stays free for the language model.
/// The model (base.en, about 140 MB, or tiny.en, about 75 MB, by performance profile) downloads once to
/// %LocalAppData%\Assistant\models on first use. It leaves memory 90 seconds after the last question.
/// </summary>
public sealed partial class SpeechToText : IDisposable
{
    static readonly TimeSpan UnloadAfter = TimeSpan.FromSeconds(90);

    readonly string modelFolder;
    readonly GgmlType model;
    readonly string modelFile;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Timer unload;
    WhisperFactory? factory;

    readonly string language;

    /// <param name="modelName">base.en or tiny.en, for English.</param>
    /// <param name="language">
    /// "en" (the small English-only models above), "bg", or "auto" for either language. Anything but English needs
    /// the multilingual "small" model (about 466 MB): the English ones can't hear Bulgarian at all.
    /// </param>
    public SpeechToText(string modelFolder, string modelName = "base.en", string language = "en")
    {
        this.modelFolder = modelFolder;
        this.language = language is "bg" or "auto" ? language : "en";
        (model, modelFile, DownloadMegabytes) = this.language != "en" ? (GgmlType.Small, "ggml-small.bin", 466)
            : modelName == "tiny.en" ? (GgmlType.TinyEn, "ggml-tiny.en.bin", 75)
            : (GgmlType.BaseEn, "ggml-base.en.bin", 140);
        unload = new Timer(_ => Unload(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>About how big the first download is.</summary>
    public int DownloadMegabytes { get; }

    public string ModelPath => Path.Combine(modelFolder, modelFile);
    public bool IsModelDownloaded => File.Exists(ModelPath);

    /// <summary>The model is in memory now (for the resource readout).</summary>
    public bool IsLoaded => factory is not null;

    /// <summary>Downloads the model if it isn't there yet. Written to a temporary file first, so a broken download is never used.</summary>
    public async Task EnsureModelAsync(CancellationToken ct)
    {
        if (IsModelDownloaded) return;
        Directory.CreateDirectory(modelFolder);
        string partial = ModelPath + ".download";

        DiagnosticLog.Info("Downloading the Whisper model");
        await using (Stream source = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(model, cancellationToken: ct))
        await using (FileStream target = File.Create(partial))
        {
            await source.CopyToAsync(target, ct);
        }
        File.Move(partial, ModelPath, overwrite: true);
        DiagnosticLog.Info("Whisper model downloaded");
    }

    /// <summary>The words in a WAV recording, or "" if nothing was said. Runs on a background thread.</summary>
    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            unload.Change(Timeout.Infinite, Timeout.Infinite);
            WhisperFactory loaded = factory ??= WhisperFactory.FromPath(ModelPath); // kept loaded for a follow-up question
            return await Task.Run(async () =>
            {
                (string text, string? heard) = await RunAsync(loaded, wav, language, ct);
                // "English and Bulgarian": Whisper guesses among ~99 languages and now and then hears Bulgarian as
                // Portuguese or Spanish. Only those two are spoken here, so anything it calls neither is Bulgarian.
                if (language == "auto" && heard is not null and not "en" and not "bg" && wav.CanSeek)
                {
                    DiagnosticLog.Info($"Heard as \"{heard}\"; listening again as Bulgarian");
                    wav.Position = 0;
                    (text, _) = await RunAsync(loaded, wav, "bg", ct);
                }
                return text;
            }, ct);
        }
        finally
        {
            unload.Change(UnloadAfter, Timeout.InfiniteTimeSpan);
            gate.Release();
        }
    }

    // The words, and the language Whisper says they're in.
    static async Task<(string Text, string? Language)> RunAsync(WhisperFactory loaded, Stream wav, string language, CancellationToken ct)
    {
        await using WhisperProcessor processor = loaded.CreateBuilder().WithLanguage(language).Build();
        var text = new StringBuilder();
        string? heard = null;
        await foreach (var segment in processor.ProcessAsync(wav, ct))
        {
            text.Append(segment.Text);
            heard ??= segment.Language;
        }
        return (Clean(text.ToString()), heard);
    }

    // 90 seconds without a question: free the model's memory. It loads again (about a second) on the next one.
    void Unload()
    {
        try
        {
            if (!gate.Wait(0)) return; // transcribing right now
        }
        catch (ObjectDisposedException)
        {
            return; // the timer went off while this was being disposed: on a thread-pool thread, this would end the app
        }
        try
        {
            factory?.Dispose();
            factory = null;
        }
        finally
        {
            gate.Release();
        }
    }

    // Whisper marks silence and noise as "[BLANK_AUDIO]", "(wind blowing)" and the like.
    static string Clean(string text) =>
        Spaces().Replace(NonSpeech().Replace(text, " "), " ").Trim();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*")]
    private static partial Regex NonSpeech();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public void Dispose()
    {
        unload.Dispose();
        factory?.Dispose();
        gate.Dispose();
    }
}
