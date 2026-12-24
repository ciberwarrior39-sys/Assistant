using System.Text.Json;
using System.Text.RegularExpressions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Storage;

namespace Assistant.Core.Characters;

/// <summary>What one mood slot of a custom character holds.</summary>
public sealed record SlotContent(SlotKind Kind, IReadOnlyList<string> Files)
{
    public static readonly SlotContent Empty = new(SlotKind.Empty, []);
}

/// <summary>Empty; one animated GIF; or PNG files, played in name order (one PNG is a still picture).</summary>
public enum SlotKind { Empty, Gif, Frames }

/// <summary>A character's character.json: PNG frame speed, and the optional author and description.</summary>
public sealed record CharacterInfo(int FramesPerSecond, string Author, string Description)
{
    public static readonly CharacterInfo Default = new(CharacterPacks.DefaultFramesPerSecond, "", "");

    /// <summary>Glow colors by mood, only in exported files (the receiver chooses whether to use them).</summary>
    public IReadOnlyDictionary<string, string> Colors { get; init; } = new Dictionary<string, string>();

    /// <summary>Reads character.json leniently: anything missing or odd gets the default.</summary>
    public static CharacterInfo Parse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Default;

            int fps = root.TryGetProperty("framesPerSecond", out JsonElement f) && f.TryGetInt32(out int value)
                ? Math.Clamp(value, 1, 60)
                : CharacterPacks.DefaultFramesPerSecond;
            var colors = new Dictionary<string, string>();
            if (root.TryGetProperty("colors", out JsonElement c) && c.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty color in c.EnumerateObject())
                {
                    if (CharacterPacks.Slots.Contains(color.Name) && color.Value.ValueKind == JsonValueKind.String
                        && Storage.Appearance.IsColor(color.Value.GetString()))
                        colors[color.Name] = color.Value.GetString()!;
                }
            }
            return new CharacterInfo(fps, Text(root, "author", 60), Text(root, "description", 300)) { Colors = colors };
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string ToJson(IReadOnlyDictionary<string, string>? colors)
    {
        var json = new Dictionary<string, object> { ["framesPerSecond"] = FramesPerSecond };
        if (Author.Length > 0) json["author"] = Author;
        if (Description.Length > 0) json["description"] = Description;
        if (colors is { Count: > 0 }) json["colors"] = colors;
        return JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true });
    }

    // One line of plain text, bounded: it's shown to someone else when they import the character.
    static string Text(JsonElement root, string name, int max)
    {
        if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String) return "";
        string text = string.Join(' ', (value.GetString() ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > max ? text[..max] : text;
    }
}

/// <summary>
/// Custom characters in Documents\Assistant\characters: one folder per character, with one folder per mood
/// ("Idle", "Thinking", ...) holding an animated GIF or numbered PNG frames. Only Idle is needed; a mood without
/// files shows the Idle animation with the mood's label and a glow in the mood's color.
/// Plain folders, so files can be dropped in by hand as well as through Settings.
/// </summary>
public sealed partial class CharacterPacks(string folder)
{
    public const int MaxFrames = 240;
    public const long MaxFileBytes = 30 * 1024 * 1024;
    public const int DefaultFramesPerSecond = 12;
    const string PackFile = "character.json";

    /// <summary>
    /// Optional, not a mood: plays instead of Idle while the cursor is near the character
    /// (custom characters can't follow it with their eyes, so this is their way to react).
    /// </summary>
    public const string NoticedSlot = "Noticed";

    /// <summary>The slots, in the order Settings shows them: the moods (folder names match the mood names), then Noticed.</summary>
    public static IReadOnlyList<string> Slots { get; } = [.. Appearance.DefaultColors.Keys, NoticedSlot];

    public string Folder { get; } = folder;

    public string PackFolder(string name) => Path.Combine(Folder, name);

    public string SlotFolder(string name, string slot) => Path.Combine(Folder, name, slot);

    /// <summary>A folder name: letters, digits, spaces, dashes and underscores, up to 40 characters.</summary>
    public static bool IsValidName(string name) => name.Length is > 0 and <= 40 && NamePattern().IsMatch(name) && name.Trim() == name;

    /// <summary>The custom characters, by folder name.</summary>
    public IReadOnlyList<string> Names()
    {
        if (!Directory.Exists(Folder)) return [];
        return Directory.GetDirectories(Folder)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(IsValidName)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool Exists(string name) => IsValidName(name) && Directory.Exists(PackFolder(name));

    /// <summary>
    /// Makes a new character with an empty folder for every mood and a how-to, and returns its folder name
    /// ("My character", or "My character 2" when that one exists).
    /// </summary>
    public string Create(string wanted)
    {
        string name = FreeName(wanted);
        foreach (string slot in Slots) Directory.CreateDirectory(SlotFolder(name, slot));
        WriteInfo(name, new CharacterInfo(DefaultFramesPerSecond, "", ""));
        File.WriteAllText(Path.Combine(PackFolder(name), "README.txt"), HowTo);
        return name;
    }

    /// <summary>A valid folder name not used yet: "Wizard Cat", or "Wizard Cat 2" when that one exists.</summary>
    public string FreeName(string wanted)
    {
        string baseName = Regex.Replace(wanted.Trim(), @"[^\p{L}\p{N} _-]", "").Trim();
        if (baseName.Length == 0) baseName = "My character";
        if (baseName.Length > 36) baseName = baseName[..36].Trim();

        string name = baseName;
        for (int number = 2; Directory.Exists(PackFolder(name)); number++) name = $"{baseName} {number}";
        return name;
    }

    /// <summary>character.json: frame speed, and who made it (shown when someone imports it).</summary>
    public CharacterInfo ReadInfo(string name)
    {
        try
        {
            string file = Path.Combine(PackFolder(name), PackFile);
            return File.Exists(file) ? CharacterInfo.Parse(File.ReadAllText(file)) : CharacterInfo.Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CharacterInfo.Default;
        }
    }

    public void WriteInfo(string name, CharacterInfo info) =>
        File.WriteAllText(Path.Combine(PackFolder(name), PackFile), info.ToJson(colors: null));

    public const string InfoFile = PackFile;

    /// <summary>The README every character folder gets.</summary>
    public static string ReadMe => HowTo;

    /// <summary>How fast PNG frames play, from character.json (GIFs keep their own timing).</summary>
    public int FramesPerSecond(string name) => ReadInfo(name).FramesPerSecond;

    /// <summary>What a slot holds now. A GIF wins over PNGs if both were dropped in.</summary>
    public SlotContent Slot(string name, string slot)
    {
        string path = SlotFolder(name, slot);
        if (!Directory.Exists(path)) return SlotContent.Empty;
        try
        {
            string? gif = Directory.GetFiles(path, "*.gif").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (gif is not null) return new SlotContent(SlotKind.Gif, [gif]);

            var pngs = Directory.GetFiles(path, "*.png").OrderBy(NaturalKey, StringComparer.OrdinalIgnoreCase).Take(MaxFrames).ToList();
            return pngs.Count > 0 ? new SlotContent(SlotKind.Frames, pngs) : SlotContent.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Error("Could not read a character folder", ex);
            return SlotContent.Empty;
        }
    }

    /// <summary>
    /// Changes when files in the slot change, so the character can tell its cached animation is out of date
    /// (also after files are dropped in by hand).
    /// </summary>
    public string Stamp(string name, string slot)
    {
        SlotContent content = Slot(name, slot);
        return string.Join("|", content.Files.Select(file => $"{file}:{File.GetLastWriteTimeUtc(file).Ticks}"));
    }

    /// <summary>
    /// Checks files the user picked for a slot: one GIF, or one or more PNGs. Returns a problem to show, or null.
    /// </summary>
    public static string? Check(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return Ui.T("No file was chosen.", "Не е избран файл.");
        var kinds = files.Select(file => Path.GetExtension(file).ToLowerInvariant()).Distinct().ToList();
        if (kinds.Any(kind => kind is not (".gif" or ".png"))) return Ui.T("Only .gif and .png files can be used.", "Може да се ползват само .gif и .png файлове.");
        if (kinds.Count > 1) return Ui.T("Choose either one GIF, or PNG frames, not both.", "Избери или един GIF, или PNG кадри, не и двете.");
        if (kinds[0] == ".gif" && files.Count > 1) return Ui.T("Choose one GIF per mood (or several PNG frames).", "Избери по един GIF за настроение (или няколко PNG кадъра).");
        if (files.Count > MaxFrames) return Ui.T($"That's {files.Count} frames; up to {MaxFrames} fit in one mood.", $"Това са {files.Count} кадъра, а в едно настроение се побират до {MaxFrames}.");
        if (files.FirstOrDefault(file => new FileInfo(file).Length > MaxFileBytes) is { } big)
            return Ui.T($"{Path.GetFileName(big)} is over {MaxFileBytes / 1024 / 1024} MB.", $"{Path.GetFileName(big)} е над {MaxFileBytes / 1024 / 1024} MB.");
        return null;
    }

    /// <summary>
    /// Copies the picked files into the slot, after the old ones were removed (by the caller, to the Recycle Bin).
    /// PNGs are renamed 001.png, 002.png... in name order, so they play in the order the user expects.
    /// </summary>
    public void Fill(string name, string slot, IReadOnlyList<string> files)
    {
        string target = SlotFolder(name, slot);
        Directory.CreateDirectory(target);
        if (files.Count == 1 && Path.GetExtension(files[0]).Equals(".gif", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(files[0], Path.Combine(target, "animation.gif"), overwrite: true);
            return;
        }

        int number = 1;
        foreach (string file in files.OrderBy(file => NaturalKey(Path.GetFileName(file)), StringComparer.OrdinalIgnoreCase))
            File.Copy(file, Path.Combine(target, $"{number++:000}.png"), overwrite: true);
    }

    /// <summary>The animation files in a slot (what Clear removes). Other files the user put there are left alone.</summary>
    public IReadOnlyList<string> SlotFiles(string name, string slot)
    {
        string path = SlotFolder(name, slot);
        if (!Directory.Exists(path)) return [];
        return Directory.GetFiles(path, "*.gif").Concat(Directory.GetFiles(path, "*.png")).ToList();
    }

    // "frame2.png" sorts before "frame10.png": every number is padded to 10 digits for sorting.
    static string NaturalKey(string path) =>
        Digits().Replace(Path.GetFileName(path), match => match.Value.PadLeft(10, '0'));

    [GeneratedRegex(@"^[\p{L}\p{N} _-]+$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    const string HowTo = """
        Your own character
        ==================

        Every folder here is one mood. Put ONE of these in a folder:
          - an animated GIF, or
          - PNG frames, numbered in the order they play (001.png, 002.png, ...). One PNG is a still picture.

        Transparent backgrounds look best: the character floats over your desktop.
        Square-ish pictures around 256 x 256 pixels are ideal; bigger ones are shrunk.

        Only Idle is needed. A mood without files shows the Idle animation, with the mood's label
        ("thinking...") and a glow in the mood's color (Settings > Character > Colors).

        The moods:
          Idle        normal, nothing going on (needed)
          Thinking    working on an answer
          FoundIt     found files
          Confused    found nothing
          Happy       something went well
          Tired       the cloud chat is unavailable
          Sleepy      no use for 10 minutes
          Review      the weekly review is waiting
          HandRaised  "!" - it thinks you might be stuck
          Listening   push-to-talk is held
          Speaking    reading a reply aloud
          TimeUp      a timer you set is due
          Noticed     the mouse pointer is close to the character (optional; plays instead of Idle,
                      for example looking at the pointer or waving)

        PNG frames play at the speed in character.json ("framesPerSecond", 1 to 60). GIFs keep their own speed.
        You can also fill the moods in Settings > Character, which copies the files here for you.
        Changes show the next time the character changes mood.
        """;
}
