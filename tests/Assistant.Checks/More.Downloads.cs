using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Assistant.Core.Setup;

namespace Assistant.Checks;

/// <summary>
/// Downloads of fixed versions: a file is only used when its SHA-256 is the expected one, a wrong one is deleted, and
/// no half-written ".download" file stays behind after a failure or a cancel. Served by a stand-in, not the internet.
/// Also the signature check run before the Everything installer.
/// </summary>
static partial class More
{
    static partial void Downloads(CheckFn check, string root, string cases)
    {
        try
        {
            Directory.CreateDirectory(root);
            DownloadHashes(check, root);
            DownloadSignatures(check, root);
        }
        catch (Exception ex)
        {
            check("downloads: ran without errors", false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    static void DownloadHashes(CheckFn check, string root)
    {
        byte[] body = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("a small model file ", 10_000))); // several reads
        string right = Convert.ToHexStringLower(SHA256.HashData(body));
        string wrong = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("something else")));
        var progress = new Progress<SetupProgress>();
        var url = new Uri("https://example.invalid/model.onnx");

        // Runs one download; returns the exception it ended with, if any.
        Exception? Fetch(HttpMessageHandler handler, string target, string? sha256, CancellationToken ct = default)
        {
            using var http = new HttpClient(handler);
            try
            {
                Assistant.Core.Setup.Downloads.FileAsync(http, url, target, "Downloading", progress, ct, sha256).GetAwaiter().GetResult();
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        string matching = Path.Combine(root, "matching.onnx");
        Exception? error = Fetch(new StandIn(() => new MemoryStream(body)), matching, right);
        check("download: the expected SHA-256 is kept", error is null && File.Exists(matching) && File.ReadAllBytes(matching).SequenceEqual(body),
              error?.Message ?? "");
        check("download: no temporary file after a good download", !File.Exists(matching + ".download"));
        check("download: the hash matches in capitals too",
              Fetch(new StandIn(() => new MemoryStream(body)), Path.Combine(root, "capitals.onnx"), right.ToUpperInvariant()) is null);
        check("download: without a hash it isn't checked (latest Ollama)",
              Fetch(new StandIn(() => new MemoryStream(body)), Path.Combine(root, "unchecked.onnx"), null) is null);

        string mismatched = Path.Combine(root, "mismatched.onnx");
        error = Fetch(new StandIn(() => new MemoryStream(body)), mismatched, wrong);
        check("download: another SHA-256 fails with an IOException (which the callers handle)", error is IOException, error?.GetType().Name ?? "no error");
        check("download: a file that doesn't match is deleted", !File.Exists(mismatched) && !File.Exists(mismatched + ".download"));

        // A good copy already there stays as it was when a new download doesn't match.
        string kept = Path.Combine(root, "kept.onnx");
        File.WriteAllText(kept, "the earlier copy");
        Fetch(new StandIn(() => new MemoryStream(body)), kept, wrong);
        check("download: a wrong download doesn't replace the earlier copy", File.ReadAllText(kept) == "the earlier copy");

        string broken = Path.Combine(root, "broken.onnx");
        error = Fetch(new StandIn(() => new FailingStream(body, new IOException("connection reset"))), broken, right);
        check("download: a broken connection fails", error is IOException, error?.GetType().Name ?? "no error");
        check("download: no temporary file after a broken connection", !File.Exists(broken) && !File.Exists(broken + ".download"));

        string cancelled = Path.Combine(root, "cancelled.onnx");
        using (var cancel = new CancellationTokenSource())
        {
            error = Fetch(new StandIn(() => new FailingStream(body, null, cancel)), cancelled, right, cancel.Token);
            check("download: a cancel stops it", error is OperationCanceledException, error?.GetType().Name ?? "no error");
        }
        check("download: no temporary file after a cancel", !File.Exists(cancelled) && !File.Exists(cancelled + ".download"));

        check("hash: a file with this SHA-256", Assistant.Core.Setup.Downloads.HasSha256(matching, right));
        check("hash: a file with another SHA-256", !Assistant.Core.Setup.Downloads.HasSha256(matching, wrong));
    }

    static void DownloadSignatures(CheckFn check, string root)
    {
        string unsigned = Path.Combine(root, "unsigned.exe");
        File.WriteAllText(unsigned, "MZ not really a program");
        check("signature: an unsigned file is refused", !EverythingSetup.IsSignedBy(unsigned, "voidtools PTY LTD"));

        // .NET's own files are signed by Microsoft with a certificate named ".NET": that name passes, any other doesn't.
        string signed = typeof(object).Assembly.Location;
        check("signature: a validly signed file from the named signer passes", EverythingSetup.IsSignedBy(signed, ".NET"), signed);
        check("signature: a validly signed file from someone else is refused", !EverythingSetup.IsSignedBy(signed, "voidtools PTY LTD"));
    }

    /// <summary>Answers every request with 200 and a fresh body: the internet's stand-in.</summary>
    sealed class StandIn(Func<Stream> body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body()) });
    }

    /// <summary>Gives the first part of the body, then fails (or cancels the download) halfway.</summary>
    sealed class FailingStream(byte[] body, Exception? failure, CancellationTokenSource? cancel = null) : MemoryStream(body)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            FailHalfway();
            return base.Read(buffer, offset, Math.Min(count, 1000));
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            FailHalfway();
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, 1000)], ct);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        void FailHalfway()
        {
            if (Position < Length / 2) return;
            cancel?.Cancel();
            if (failure is not null) throw failure;
            throw new OperationCanceledException(cancel?.Token ?? default);
        }
    }
}
