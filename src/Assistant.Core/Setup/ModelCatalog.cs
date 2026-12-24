namespace Assistant.Core.Setup;

/// <summary>
/// A local model the app offers: its Ollama name, download size, short name ("2B"), and the video memory it fits in
/// completely (the download plus room for the conversation and the desktop; 0: made for the processor).
/// </summary>
public sealed record LocalModelInfo(string Name, double DownloadGb, string Short, double FitsVramGb);

/// <summary>How long a model took for a typical answer on this PC (<see cref="OllamaRuntime.TimeAnswerAsync"/>).</summary>
public sealed record ModelTiming(bool Answered, TimeSpan Time);

/// <summary>
/// The local models, smallest first, and the rule for trying a bigger one: it's downloaded, timed on this PC on the
/// same kind of request the app sends most (rereading a follow-up), and kept only if that takes at most
/// <see cref="FastEnough"/>. Sizes are Ollama's downloads (model plus its picture reader).
/// </summary>
public static class ModelCatalog
{
    public const string Tiny = "qwen3.5:0.8b";
    public const string Small = "qwen3.5:2b";
    public const string Big = "qwen3.5:4b";

    // 27B is left out: on the 24 GB cards it needs, 35B (a mixture of experts, ~3B used per word) is faster and as good.
    public static readonly IReadOnlyList<LocalModelInfo> All =
    [
        new(Tiny, 1.3, "0.8B", 0),
        new(Small, 2.7, "2B", 3.5),
        new(Big, 4.0, "4B", 5.5),
        new("qwen3.5:9b", 6.6, "9B", 7.5),
        new("qwen3.5:35b", 22.0, "35B", 23.5),
    ];

    /// <summary>The biggest model that fits completely in this much video memory (0.8B on the processor otherwise).</summary>
    public static LocalModelInfo Fitting(double vramGb) => All.Last(model => model.FitsVramGb <= vramGb);

    /// <summary>
    /// The next size up, worth timing on this PC: a few GB of it can run on the processor and the timing decides.
    /// Null without a usable card, or when it's so much bigger that it would be a long download for nothing.
    /// </summary>
    public static LocalModelInfo? ToTry(double vramGb)
    {
        int next = Index(Fitting(vramGb)) + 1;
        return vramGb >= All[1].FitsVramGb && next < All.Count && All[next].DownloadGb <= vramGb + 4 ? All[next] : null;
    }

    /// <summary>
    /// Why (not) the model picked in the wizard, so nobody picks one that would make their PC crawl without knowing.
    /// </summary>
    public static string Advice(LocalModelInfo chosen, HardwarePlan plan)
    {
        if (Find(plan.Model) is not { } fits || chosen == fits) return Ui.T("The best fit for this PC: see above.", "Най-подходящият за този компютър: виж по-горе.");
        double vram = plan.Gpu?.VramGb ?? 0;
        if (Index(chosen) < Index(fits))
            return Ui.T($"Smaller than this PC can run: a little quicker, but it understands less than {fits.Name}.",
                        $"По-малък от това, което компютърът може: малко по-бърз, но разбира по-малко от {fits.Name}.");
        if (chosen.Name == plan.TryModel)
            return Ui.T($"Doesn't fit completely in {vram:0} GB of video memory, so part of it would run on the processor and answers come slower. " +
                        $"Better: pick {fits.Name} now, and try {chosen.Short} from the chat after setup. It's timed on this PC there and kept only if it's quick enough.",
                        $"Не се побира целият в {vram:0} GB видеопамет, затова част от него ще работи на процесора и отговорите ще са по-бавни. " +
                        $"По-добре избери {fits.Name} сега и пробвай {chosen.Short} от чата след настройката. Там се измерва на този компютър и остава само ако е достатъчно бърз.");
        string has = vram > 0
            ? Ui.T($"this PC's graphics card has {vram:0} GB", $"видеокартата на този компютър има {vram:0} GB")
            : Ui.T("this PC has no graphics card that can run models", "този компютър няма видеокарта, която да кара модели");
        return Ui.T($"Too big for this PC: {chosen.Name} needs about {chosen.FitsVramGb:0} GB of video memory, and {has}. Most of it would run on " +
                    $"the processor, so answers could take many seconds and the PC (and games) could stutter while it thinks. Pick {fits.Name}.",
                    $"Твърде голям за този компютър: {chosen.Name} иска около {chosen.FitsVramGb:0} GB видеопамет, а {has}. По-голямата част ще работи на " +
                    $"процесора, така че отговорите може да се бавят много секунди, а компютърът (и игрите) да насичат, докато мисли. Избери {fits.Name}.");
    }

    /// <summary>
    /// The longest a typical answer may take for the bigger model to be kept. The follow-up step runs on every message
    /// the rules miss, so much more than this makes the whole assistant feel slow.
    /// </summary>
    public static readonly TimeSpan FastEnough = TimeSpan.FromSeconds(3);

    public static LocalModelInfo? Find(string name) =>
        All.FirstOrDefault(model => model.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The bigger model to offer someone who has <paramref name="current"/>: what the hardware plan suggests or would
    /// try, when it's bigger than theirs and wasn't offered before. Null for a model of their own (not in the list).
    /// </summary>
    public static LocalModelInfo? Upgrade(HardwarePlan plan, string current, IReadOnlyCollection<string> alreadyOffered)
    {
        if (Find(current) is not { } have || Find(plan.TryModel ?? plan.Model) is not { } fits) return null;
        if (Index(fits) <= Index(have)) return null;
        return alreadyOffered.Contains(fits.Name, StringComparer.OrdinalIgnoreCase) ? null : fits;
    }

    /// <summary>Keep the bigger model only if it answered, and quickly enough.</summary>
    public static bool KeepBigger(ModelTiming bigger) => bigger.Answered && bigger.Time <= FastEnough;

    static int Index(LocalModelInfo model) => All.ToList().IndexOf(model);
}
