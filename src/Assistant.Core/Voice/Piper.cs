using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Setup;
using NAudio.Wave;

namespace Assistant.Core.Voice;

/// <summary>
/// A natural voice the app offers: its config id, what Settings shows, the credit line, and the SHA-256 of its two
/// files (the .onnx and its .onnx.json) at the pinned piper-voices commit.
/// </summary>
public sealed record PiperVoice(string Id, string Label, string Credit, string RepoFolder, string ModelSha256, string? ConfigSha256,
                                string Commit = PiperVoices.Commit)
{
    /// <summary>How config.json stores it in voiceName: "piper:en_US-ljspeech-medium".</summary>
    public string Setting => PiperVoices.Prefix + Id;
}

/// <summary>
/// The natural voices on offer. Only voices whose recordings are public domain (checked in each voice's
/// MODEL_CARD on huggingface.co/rhasspy/piper-voices), so they can be used and passed on freely.
/// More languages come later.
/// </summary>
public static class PiperVoices
{
    public const string Prefix = "piper:";

    /// <summary>The piper-voices commit the voices come from (not "main", which can change).</summary>
    public const string Commit = "a2a2ad2739cb8a08e4fca97d6d08cd635d8333b7";

    /// <summary>
    /// Reads replies written in Bulgarian, whatever voice is chosen (the English ones can't). Not offered in the list:
    /// downloaded the first time a Bulgarian reply is spoken. Recordings CC0 (public domain). Added after the commit
    /// above, so from its own.
    /// </summary>
    public static readonly PiperVoice Bulgarian = new("bg_BG-dimitar-medium", "Natural: Bulgarian, male",
        "\"Dimitar\", Open Home Foundation recordings (CC0)", "bg/bg_BG/dimitar/medium",
        "4972fe764468e8501416407ad81662de94cc6c9cdc680fcf807daef04e319f13",
        "ec9a9abdd17384d3db225e83085b2f68b790b112f058417c3a8a2ac58b79e7f0", "6249c8a9178e606f0de19227d5426e5dfaf9fc9e");

    /// <summary>Mostly Cyrillic letters: a Bulgarian reply, for the Bulgarian voice.</summary>
    public static bool IsBulgarian(string text)
    {
        int cyrillic = text.Count(letter => letter is >= 'А' and <= 'я' or 'ѝ' or 'Ѝ');
        int latin = text.Count(char.IsAsciiLetter);
        return cyrillic > 0 && cyrillic >= latin;
    }

    public static readonly IReadOnlyList<PiperVoice> All =
    [
        new("en_US-ljspeech-medium", "Natural: US English, female", "LJ Speech recordings (public domain)", "en/en_US/ljspeech/medium",
            "6f52a751e2349abe7a76735eb09dc1875298c77ea2342ffd2fef79ff81b87f22", "141d612cc0a95ed7efc1ca936b845c2364967f2e9217c5dbfcf69fc4d6c65860"),
        new("en_US-john-medium", "Natural: US English, male", "\"John\", LibriVox recordings (public domain)", "en/en_US/john/medium",
            "789c6c875726e627ddee93d51d8727859abe9c091c3d141591f4b83c2072e988", "af60f177b6b550f3d7a302720c0fb89e7f94a82b5dca464775ef63b1c69ba09a"),
        new("en_GB-cori-medium", "Natural: UK English, female", "\"Cori\", LibriVox recordings (public domain)", "en/en_GB/cori/medium",
            "2e0a55e140de672aa19b182602b407607bd2e6c35fc6020c0b1516053c02e995", "7204f5ead17759278419129290e51ebb414f09f7ac6cd0e567532592956bbbac"),
    ];

    /// <summary>The Piper voice a voiceName setting means, or null for a Windows voice.</summary>
    public static PiperVoice? FromSetting(string voiceName) =>
        voiceName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            ? All.FirstOrDefault(voice => voice.Id.Equals(voiceName[Prefix.Length..], StringComparison.OrdinalIgnoreCase))
            : null;
}

/// <summary>
/// Piper's program and voices in %LocalAppData%\Assistant\piper, downloaded on request (Settings > Voice or the
/// setup wizard). Piper is the last Windows release of rhasspy/piper (MIT; the project was archived in 2025).
/// It runs as a separate program, so the GPL espeak-ng inside it stays separate from the app.
/// </summary>
public sealed class PiperInstall(string folder)
{
    // Fixed versions, each checked against its SHA-256: the engine from its release, the voices from one commit of
    // piper-voices (not "main", which can change). A new voice's hashes: Hugging Face lists the .onnx's SHA-256 as its
    // LFS oid at that commit.
    const string EngineZip = "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip";
    const string EngineSha256 = "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea";
    const string VoiceBase = "https://huggingface.co/rhasspy/piper-voices/resolve/";
    public const int EngineMegabytes = 22, VoiceMegabytes = 64;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    string EngineFolder => Path.Combine(folder, "engine");
    string VoiceFolder => Path.Combine(folder, "voices");

    /// <summary>piper.exe inside the unpacked zip (it has its own "piper" folder), or null before the download.</summary>
    public string? ExePath =>
        Directory.Exists(EngineFolder)
            ? Directory.EnumerateFiles(EngineFolder, "piper.exe", SearchOption.AllDirectories).FirstOrDefault()
            : null;

    public string ModelPath(PiperVoice voice) => Path.Combine(VoiceFolder, voice.Id + ".onnx");

    public bool IsReady(PiperVoice voice) =>
        ExePath is not null && File.Exists(ModelPath(voice)) && File.Exists(ModelPath(voice) + ".json");

    /// <summary>
    /// Deletes the downloaded voices other than this one (null: a Windows voice is in use, so all of them), about 64 MB
    /// each. Piper itself stays, so picking one again only downloads the voice. Returns the bytes freed.
    /// </summary>
    public long RemoveVoicesExcept(PiperVoice? keep)
    {
        if (!Directory.Exists(VoiceFolder)) return 0;
        long freed = 0;
        foreach (string file in Directory.EnumerateFiles(VoiceFolder).ToList())
        {
            string name = Path.GetFileName(file);
            if (keep is not null && name.StartsWith(keep.Id + ".onnx", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.StartsWith(PiperVoices.Bulgarian.Id + ".onnx", StringComparison.OrdinalIgnoreCase)) continue; // reads Bulgarian replies
            try
            {
                long size = new FileInfo(file).Length;
                File.Delete(file);
                freed += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DiagnosticLog.Error("Couldn't delete a voice that isn't used", ex);
            }
        }
        if (freed > 0) DiagnosticLog.Info($"Removed voices that aren't used ({freed / 1_000_000} MB)");
        return freed;
    }

    /// <summary>Megabytes still to download for this voice (the program the first time, then the voice).</summary>
    public int MegabytesNeeded(PiperVoice voice) =>
        (ExePath is null ? EngineMegabytes : 0) + (File.Exists(ModelPath(voice)) ? 0 : VoiceMegabytes);

    /// <summary>Downloads whatever this voice still needs: Piper itself the first time, then the voice.</summary>
    public async Task InstallAsync(PiperVoice voice, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        if (ExePath is null)
        {
            Directory.CreateDirectory(folder);
            string zip = Path.Combine(folder, "piper.zip");
            await Downloads.FileAsync(Http, new Uri(EngineZip), zip, Ui.T("Downloading the voice program", "Изтегляне на програмата за гласа"), progress, ct, EngineSha256);
            progress.Report(new SetupProgress(Ui.T("Unpacking", "Разархивиране"), 0, 0));
            if (Directory.Exists(EngineFolder)) Directory.Delete(EngineFolder, recursive: true);
            ZipFile.ExtractToDirectory(zip, EngineFolder);
            File.Delete(zip);
            if (ExePath is null) throw new IOException("piper.exe wasn't in the download.");
        }

        Directory.CreateDirectory(VoiceFolder);
        string model = ModelPath(voice);
        string source = VoiceBase + voice.Commit + "/" + voice.RepoFolder + "/" + voice.Id + ".onnx";
        if (!File.Exists(model + ".json"))
            await Downloads.FileAsync(Http, new Uri(source + ".json"), model + ".json", Ui.T("Downloading the voice", "Изтегляне на гласа"), progress, ct, voice.ConfigSha256);
        if (!File.Exists(model))
            await Downloads.FileAsync(Http, new Uri(source), model, Ui.T($"Downloading the voice ({voice.Label.Replace("Natural: ", "")})", "Изтегляне на гласа"), progress, ct,
                                     voice.ModelSha256);
    }

    /// <summary>The voice's sample rate from its .onnx.json (22050 for the voices offered).</summary>
    public int SampleRate(PiperVoice voice)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(ModelPath(voice) + ".json"));
            return json.RootElement.TryGetProperty("audio", out JsonElement audio)
                   && audio.TryGetProperty("sample_rate", out JsonElement rate) && rate.TryGetInt32(out int value)
                ? value
                : 22050;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return 22050;
        }
    }
}

/// <summary>
/// Speaks with Piper: the text goes to piper.exe one sentence per line, and the sound it writes back is played
/// as it arrives, so the first sentence starts while the rest is still being made. Nothing is written to disk.
/// </summary>
sealed partial class PiperSpeech : IDisposable
{
    readonly SynchronizationContext? ui = SynchronizationContext.Current; // events arrive where Speaker was made
    Process? process;
    WaveOutEvent? output;
    CancellationTokenSource? stop;

    /// <summary>The sentence-by-sentence playback ended by itself (not through Stop).</summary>
    public event Action? Finished;

    /// <summary>Piper produced no sound (crashed, or a bad voice file): the caller can say it another way.</summary>
    public event Action<string>? Failed;

    public void Speak(string exe, string model, int sampleRate, double lengthScale, string text)
    {
        Stop();
        var cancel = new CancellationTokenSource();
        stop = cancel;

        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), // a BOM would be read aloud
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (string argument in new[] { "--model", model, "--output_raw", "--length_scale", lengthScale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(argument);

        Process piper;
        try
        {
            piper = Process.Start(start) ?? throw new InvalidOperationException("Piper didn't start.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            DiagnosticLog.Error("Piper didn't start", ex);
            Post(() => Failed?.Invoke(text));
            return;
        }
        process = piper;
        piper.ErrorDataReceived += (_, _) => { }; // Piper logs to stderr; it must be read or Piper stalls
        piper.BeginErrorReadLine();

        var buffer = new BufferedWaveProvider(new WaveFormat(sampleRate, 16, 1))
        {
            BufferDuration = TimeSpan.FromMinutes(10), // a long reply is still only a few MB
            ReadFully = true,                          // silence while waiting for the next sentence
        };
        var player = new WaveOutEvent();
        try
        {
            player.Init(buffer);
        }
        catch (NAudio.MmException ex)
        {
            // No sound output right now (none plugged in, or the device went away): Piper is ended, the caller decides.
            player.Dispose();
            DiagnosticLog.Error("Piper couldn't open the sound output", ex);
            Stop();
            Post(() => Failed?.Invoke(text));
            return;
        }
        output = player;

        _ = Task.Run(() => PumpAsync(piper, buffer, player, text, cancel.Token));
    }

    async Task PumpAsync(Process piper, BufferedWaveProvider buffer, WaveOutEvent player, string text, CancellationToken ct)
    {
        long total = 0;
        try
        {
            // One sentence per line: Piper finishes each line before reading the next.
            await piper.StandardInput.WriteAsync(string.Join("\n", Sentences(text)) + "\n");
            piper.StandardInput.Close();

            var chunk = new byte[8192];
            bool playing = false;
            int read;
            Stream sound = piper.StandardOutput.BaseStream;
            while ((read = await sound.ReadAsync(chunk, ct)) > 0)
            {
                buffer.AddSamples(chunk, 0, read);
                total += read;
                if (!playing)
                {
                    player.Play();
                    playing = true;
                }
            }

            // Everything is made; wait for the rest to be heard.
            while (!ct.IsCancellationRequested && buffer.BufferedBytes > 0) await Task.Delay(50, ct);
            await Task.Delay(150, ct); // the sound card's own buffer
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return; // stopped
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NAudio.MmException)
        {
            DiagnosticLog.Error("Piper playback failed", ex);
        }

        if (ct.IsCancellationRequested) return;
        if (total == 0)
        {
            DiagnosticLog.Info("Piper made no sound; using the Windows voice");
            Post(() => Failed?.Invoke(text));
        }
        else
        {
            Post(() => Finished?.Invoke());
        }
        Post(() =>
        {
            if (stop?.Token == ct) Stop();
        });
    }

    /// <summary>Stops speaking now: the sound stops and Piper is ended. Raises nothing.</summary>
    public void Stop()
    {
        stop?.Cancel();
        stop = null;
        try
        {
            if (process is { HasExited: false }) process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
        process?.Dispose();
        process = null;
        output?.Stop();
        output?.Dispose();
        output = null;
    }

    void Post(Action action)
    {
        if (ui is null) action();
        else ui.Post(_ => action(), null);
    }

    // Lines for Piper: one sentence each, no line breaks inside (a list item is its own sentence).
    static IEnumerable<string> Sentences(string text) =>
        SentenceEnd().Split(text.Replace("\r", ""))
            .Select(sentence => sentence.Replace('\n', ' ').Trim())
            .Where(sentence => sentence.Length > 0);

    [GeneratedRegex(@"(?<=[.!?])\s+|\n+")]
    private static partial Regex SentenceEnd();

    public void Dispose() => Stop();
}
