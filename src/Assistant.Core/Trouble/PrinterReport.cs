using System.Text.RegularExpressions;
using Assistant.Core.Actions;

namespace Assistant.Core.Trouble;

/// <summary>A printer as Windows lists it; Status and Attributes are winspool's bits, Waiting its queued documents.</summary>
public sealed record PrinterInfo(string Name, string Port = "", bool IsDefault = false, uint Status = 0, uint Attributes = 0, int Waiting = 0);

/// <summary>
/// Printers: null when they couldn't be read. WindowsChoosesDefault: "let Windows manage my default printer" is on, so
/// Windows moves the default to whichever was used last.
/// </summary>
public sealed record PrinterFacts(IReadOnlyList<PrinterInfo>? Printers, bool SpoolerDown = false, bool TimedOut = false, bool WindowsChoosesDefault = false);

/// <summary>Turns what Windows says about the printers into plain words and fix buttons.</summary>
public static class PrinterReport
{
    const uint Paused = 0x1, Error = 0x2, PaperJam = 0x8, PaperOut = 0x10, ManualFeed = 0x20, PaperProblem = 0x40, Offline = 0x80,
        OutputFull = 0x800, NotAvailable = 0x1000, TonerLow = 0x20000, NoToner = 0x40000, Intervention = 0x100000,
        OutOfMemory = 0x200000, DoorOpen = 0x400000, ServerUnknown = 0x800000;
    const uint WorkOffline = 0x400; // attribute: "Use printer offline"
    const int OtherButtons = 2;

    // Print to PDF, XPS, OneNote, fax: they make a file or send a fax, nothing comes out on paper.
    public static bool IsVirtual(PrinterInfo printer) =>
        printer.Port.ToUpperInvariant() is "PORTPROMPT:" or "SHRFAX:" or "NUL:"
        || Regex.IsMatch(printer.Name, @"PDF|\bXPS\b|OneNote|\bfax\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static ActionReply Check(PrinterFacts facts, bool bulgarian)
    {
        string T(string en, string bg) => bulgarian ? bg : en;
        var settings = new ActionOption(T("Printer settings", "Настройки на принтерите"), new OpenSettings("Printers", "ms-settings:printers", bulgarian));
        var restart = new ActionOption(T("Restart the PC", "Рестартирай компютъра"), new PowerOff(Restart: true, Confirmed: false, bulgarian));

        if (facts.SpoolerDown)
            return new ActionReply(T("The part of Windows that handles printing (the print spooler) isn't running, so nothing can print. Restarting the PC usually starts it again.",
                                     "Частта от Windows, която отговаря за печата (print spooler), не работи и затова нищо не се печата. Рестартът на компютъра обикновено я пуска пак."))
            { Options = [restart, settings] };
        if (facts.TimedOut)
            return new ActionReply(T("Windows took too long to answer about the printers, so I stopped waiting. This often happens with a network printer that's off or out of reach. Check that it's on, then ask again.",
                                     "Windows се забави прекалено с отговора за принтерите и спрях да чакам. Често така става с мрежов принтер, който е изключен или недостъпен. Провери дали е включен и ме питай пак."))
            { Options = [settings] };
        if (facts.Printers is not { } printers)
            return new ActionReply(T("I couldn't read the list of printers. Open the printer settings to see them.",
                                     "Не успях да прочета списъка с принтери. Отвори настройките, за да ги видиш."))
            { Options = [settings] };

        List<PrinterInfo> real = printers.Where(printer => !IsVirtual(printer)).ToList();
        if (real.Count == 0)
            return new ActionReply(T("No printer is installed on this PC (only things like \"print to PDF\"). Turn the printer on, connect it with the cable or to the same Wi-Fi, then use \"Add device\" in the printer settings.",
                                     "На този компютър няма инсталиран принтер (само неща като „печат в PDF“). Включи принтера, свържи го с кабела или към същата Wi-Fi мрежа и после го добави от настройките за принтери."))
            { Options = [settings] };

        PrinterInfo? standard = printers.FirstOrDefault(printer => printer.IsDefault);
        // The one they most likely mean: the default, or the first real one that looks usable.
        PrinterInfo printer = real.FirstOrDefault(p => p.IsDefault) ?? real.FirstOrDefault(p => Problem(p, false) is null) ?? real[0];
        string name = Quote(printer.Name, bulgarian);
        string? problem = Problem(printer, bulgarian);
        var text = new List<string>();
        var options = new List<ActionOption>();

        if (!printer.IsDefault)
        {
            text.Add(standard is null
                ? T($"No default printer is set. Your printer is {name}.", $"Няма зададен принтер по подразбиране. Твоят принтер е {name}.")
                : T($"The default printer is {Quote(standard.Name, false)}, which doesn't print on paper. That's very likely why nothing comes out: make {name} the default, or pick it when you print.",
                    $"Принтерът по подразбиране е {Quote(standard.Name, true)}, а той не печата на хартия. Най-вероятно затова нищо не излиза: направи {name} принтер по подразбиране или го избирай при печат."));
            options.Add(Use(printer, bulgarian));
        }
        if (problem is not null) text.Add(problem);
        else text.Add(T($"Windows reports no problem with {name} (some printers don't tell it everything).",
                        $"Windows не отчита проблем с {name} (някои принтери не му казват всичко)."));

        if (printer.Waiting > 0)
        {
            text.Add(T($"Documents waiting at it: {printer.Waiting}. A stuck one can hold up all the rest.",
                       $"Чакащи документи: {printer.Waiting}. Един заседнал може да спре всички останали."));
            options.Add(new ActionOption(T("Cancel my waiting documents", "Отмени чакащите ми документи"), new ClearPrintJobs(printer.Name, false, bulgarian)));
        }
        if ((printer.Status & TonerLow) != 0)
            text.Add(T("The ink or toner is running low.", "Мастилото или тонерът са на привършване."));
        text.Add(T("Try in this order: check it's on and the cable or Wi-Fi is connected; turn the printer off, wait a few seconds and turn it on; then clear the waiting documents.",
                   "Пробвай по ред: провери дали е включен и дали кабелът или Wi-Fi е свързан; изключи принтера, изчакай малко и го включи пак; накрая изчисти чакащите документи."));

        // Another printer to switch to, when this one has trouble or there's a choice to make.
        if (problem is not null)
            options.AddRange(real.Where(p => p != printer && !p.IsDefault).Take(OtherButtons).Select(p => Use(p, bulgarian)));
        options.Add(settings);
        return new ActionReply(string.Join("\n\n", text)) { Options = options };
    }

    public static ActionReply DefaultSet(string printer, bool done, bool windowsChooses, bool bulgarian)
    {
        string name = Quote(printer, bulgarian);
        if (!done)
            return new ActionReply(bulgarian ? $"Windows не ми позволи да направя {name} принтер по подразбиране. Направи го от настройките."
                                             : $"Windows didn't let me make {name} the default. You can do it in the printer settings.")
            { Options = [new ActionOption(bulgarian ? "Настройки на принтерите" : "Printer settings", new OpenSettings("Printers", "ms-settings:printers", bulgarian))] };
        string text = bulgarian ? $"Готово: {name} вече е принтерът по подразбиране. Пробвай да отпечаташ пак."
                                : $"Done: {name} is now the default printer. Try printing again.";
        if (windowsChooses)
            text += bulgarian ? " Windows обаче сам сменя принтера по подразбиране с последно ползвания. Ако не искаш, изключи това в настройките за принтери."
                              : " Windows is set to manage the default itself, so it may switch to the one you used last. You can turn that off in the printer settings.";
        return new ActionReply(text);
    }

    /// <summary>Before cancelling: how many of the waiting documents are the user's (null: couldn't look).</summary>
    public static ActionReply AskToClear(string printer, int? mine, int others, bool bulgarian)
    {
        string name = Quote(printer, bulgarian);
        if (mine is null) return Unreadable(printer, bulgarian);
        if (mine == 0)
            return new ActionReply(bulgarian
                ? $"На {name} няма твои чакащи документи." + (others > 0 ? $" Чакащи на други хора: {others}; тях не ги пипам." : "")
                : $"You have no documents waiting at {name}." + (others > 0 ? $" Other people's waiting there: {others}; I leave those alone." : ""));
        return new ActionReply(bulgarian
            ? $"Твои чакащи документи на {name}: {mine}. Да ги отменя ли? Ще трябва да ги пуснеш за печат наново."
            : $"Your documents waiting at {name}: {mine}. Cancel them? You'd have to print them again.")
        {
            Options =
            [
                new ActionOption(bulgarian ? "Да, отмени ги" : "Yes, cancel them", new ClearPrintJobs(printer, true, bulgarian)),
                new ActionOption(bulgarian ? "Не, остави ги" : "No, keep them", null),
            ],
        };
    }

    public static ActionReply Cleared(string printer, int? cancelled, int refused, bool bulgarian)
    {
        if (cancelled is null) return Unreadable(printer, bulgarian);
        var text = new List<string>
        {
            cancelled == 0 && refused == 0 ? (bulgarian ? "Вече нямаше твои чакащи документи." : "None of your documents were waiting anymore.")
                : bulgarian ? $"Отменени документи: {cancelled}." : $"Documents cancelled: {cancelled}.",
        };
        if (refused > 0)
            text.Add(bulgarian ? $"Windows не ми позволи да отменя още {refused}." : $"Windows didn't let me cancel {refused} more.");
        if (cancelled > 0 || refused > 0)
            text.Add(bulgarian ? "Ако някой още стои в опашката, изключи принтера и рестартирай компютъра."
                               : "If one still sits in the queue, turn the printer off and restart the PC.");
        return new ActionReply(string.Join(" ", text));
    }

    static ActionReply Unreadable(string printer, bool bulgarian) =>
        new(bulgarian ? $"Не успях да видя опашката на {Quote(printer, true)}. Отвори я от настройките за принтери."
                      : $"I couldn't look at the queue of {Quote(printer, false)}. Open it from the printer settings.")
        {
            Options = [new ActionOption(bulgarian ? "Настройки на принтерите" : "Printer settings", new OpenSettings("Printers", "ms-settings:printers", bulgarian))],
        };

    static ActionOption Use(PrinterInfo printer, bool bulgarian) =>
        new(bulgarian ? $"Печатай на {printer.Name}" : $"Use {printer.Name}", new UseDefaultPrinter(printer.Name, bulgarian));

    static string Quote(string name, bool bulgarian) => bulgarian ? $"„{name}“" : $"\"{name}\"";

    // The one thing to sort out first; null when Windows reports nothing.
    static string? Problem(PrinterInfo printer, bool bulgarian)
    {
        string name = Quote(printer.Name, bulgarian);
        bool Has(uint bits) => (printer.Status & bits) != 0;
        (string en, string bg)? found =
            (printer.Attributes & WorkOffline) != 0 ? ($"Windows shows {name} as offline. Usually it's off or the cable is out. If it's on, open its queue in the printer settings and untick \"Use Printer Offline\".", $"Windows показва {name} като офлайн. Обикновено е изключен или кабелът е изваден. Ако е включен, отвори опашката му от настройките за принтери и махни отметката за работа офлайн.")
            : Has(Offline | NotAvailable | ServerUnknown) ? ($"{name} is offline: Windows can't reach it. Usually it's switched off, asleep, or the cable or Wi-Fi is disconnected.", $"{name} е офлайн: Windows не може да се свърже с него. Обикновено е изключен, заспал или кабелът или Wi-Fi не са свързани.")
            : Has(PaperJam) ? ($"{name} has a paper jam. Open it and gently pull the stuck paper out.", $"В {name} е заседнала хартия. Отвори го и внимателно я издърпай.")
            : Has(PaperOut) ? ($"{name} is out of paper.", $"В {name} няма хартия.")
            : Has(DoorOpen) ? ($"A cover on {name} is open. Close it.", $"Капак на {name} е отворен. Затвори го.")
            : Has(NoToner) ? ($"{name} is out of ink or toner.", $"Мастилото или тонерът на {name} са свършили.")
            : Has(PaperProblem | OutputFull | ManualFeed) ? ($"{name} has a paper problem. Look at its screen: it may want paper fed by hand or the output tray emptied.", $"{name} има проблем с хартията. Виж екрана му: може да чака лист, подаден на ръка, или да се изпразни изходната тава.")
            : Has(Paused) ? ($"Printing on {name} is paused. Open its queue in the printer settings and resume it.", $"Печатът на {name} е на пауза. Отвори опашката от настройките за принтери и го продължи.")
            : Has(Error | Intervention | OutOfMemory) ? ($"{name} reports an error. Look at its screen or lights.", $"{name} съобщава за грешка. Виж екрана или лампичките му.")
            : null;
        return found is { } both ? bulgarian ? both.bg : both.en : null;
    }
}
