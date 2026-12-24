using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Assistant.Web;

/// <summary>
/// Saves the running site as plain files, for a host that only serves files. It follows every link from the start page,
/// so a page is saved because something links to it, and a link that leads nowhere stops the export with an error.
/// </summary>
public static partial class Export
{
    /// <returns>How many broken links it found.</returns>
    public static async Task<int> SaveAsync(string from, string folder, string? address)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        // The folder is emptied first, so it must be one this export made (or a new one).
        string marker = Path.Combine(folder, ".site-export");
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            if (!File.Exists(marker) || Path.Exists(Path.Combine(folder, ".git")))
            {
                Console.Error.WriteLine($"{folder} isn't empty and isn't only this export's. Choose another folder.");
                return 1;
            }
            Directory.Delete(folder, recursive: true);
        }
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(marker, "Made by Assistant.Web --export; emptied on every run.\n");

        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(from) };
        var linkedFrom = new Dictionary<string, string> { ["/"] = "the start", ["/404"] = "the start" };
        var queue = new Queue<string>(linkedFrom.Keys);
        var ids = new Dictionary<string, HashSet<string>>();
        var jumps = new List<(string Page, string Target, string Id)>();
        int broken = 0;

        while (queue.TryDequeue(out string? path))
        {
            using HttpResponseMessage response = await http.GetAsync(path);
            // The "not found" page answers 404 by design.
            if (response.StatusCode != HttpStatusCode.OK && path != "/404")
            {
                Console.Error.WriteLine($"Broken link: {path} ({(int)response.StatusCode}), on {linkedFrom[path]}");
                broken++;
                continue;
            }

            byte[] content = await response.Content.ReadAsByteArrayAsync();
            string file = Path.GetFullPath(Path.Combine(folder, FileFor(path)));
            if (!file.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidOperationException($"{path} would be saved outside {folder}.");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, content);

            string type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (type is not ("text/html" or "text/css")) continue;
            string text = Encoding.UTF8.GetString(content);
            if (type == "text/html") ids[path] = [.. Ids().Matches(text).Select(match => match.Groups[1].Value)];

            foreach (Match match in (type == "text/html" ? Links() : CssLinks()).Matches(text))
            {
                string link = WebUtility.HtmlDecode(match.Groups[1].Value);
                if (!Uri.TryCreate(new Uri(http.BaseAddress!, path), link, out Uri? target) || target.Authority != http.BaseAddress!.Authority) continue;
                string next = target.AbsolutePath;
                if (target.Fragment.Length > 1) jumps.Add((path, next, Uri.UnescapeDataString(target.Fragment[1..])));
                if (linkedFrom.TryAdd(next, path)) queue.Enqueue(next);
            }
        }

        foreach ((string page, string target, string id) in jumps.Distinct())
        {
            if (!ids.TryGetValue(target, out HashSet<string>? there) || there.Contains(id)) continue;
            Console.Error.WriteLine($"Broken link: {target} has no #{id}, on {page}");
            broken++;
        }

        string[] pages = [.. ids.Keys.Where(path => path is not ("/" or "/404")).Order()];
        if (address is not null)
            await File.WriteAllTextAsync(Path.Combine(folder, "sitemap.xml"),
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n" +
                string.Concat(pages.Select(page => $"<url><loc>{WebUtility.HtmlEncode(address + page)}</loc></url>\n")) + "</urlset>\n");

        Console.WriteLine($"{pages.Length} pages saved in {folder}{(broken > 0 ? $", {broken} broken link(s)" : "")}.");
        return broken;
    }

    // /en/help/ -> en/help/index.html, /site.css -> site.css, /404 -> 404.html (the name hosts look for)
    static string FileFor(string path)
    {
        string name = Uri.UnescapeDataString(path).TrimStart('/');
        if (path == "/404") return "404.html";
        return name.Length == 0 || name.EndsWith('/') ? name + "index.html"
            : Path.HasExtension(name) ? name
            : name + "/index.html";
    }

    [GeneratedRegex("""\s(?:href|src)="([^"]+)["]""")]
    private static partial Regex Links();

    [GeneratedRegex("""url\(["']?([^"')]+)""")]
    private static partial Regex CssLinks();

    [GeneratedRegex("\\sid=\"([^\"]+)\"")]
    private static partial Regex Ids();
}
