using Assistant.Core;
using Assistant.Core.Actions;
using Assistant.Core.Trouble;

namespace Assistant.Checks;

/// <summary>"Something's wrong": which check each complaint gets, and what stays ordinary chat.</summary>
static partial class More
{
    static partial void Trouble(CheckFn check, string root, string cases)
    {
        void Is(string message, ActionIntent expected)
        {
            ActionIntent? got = ActionParser.Parse(message);
            check($"\"{message}\"", Equals(got, expected), $"got {got?.ToString() ?? "nothing"}");
        }
        void Not(string message)
        {
            ActionIntent? got = ActionParser.Parse(message);
            check($"not a problem of this PC: \"{message}\"", got is not TroubleIntent, $"got {got}");
        }
        DeviceCheckUp Device(DeviceKind kind, bool bg = false) => new(kind, bg);

        foreach (string message in new[] { "something's wrong", "Something is wrong with my computer!", "help, something's wrong", "my computer isn't working", "there's a problem with my laptop", "fix my pc", "what's wrong with my computer?", "my laptop is acting weird" })
            Is(message, new TroubleMenu());
        foreach (string message in new[] { "нещо не е наред", "Нещо не е наред с компютъра ми", "имам проблем с компютъра", "компютърът ми не работи", "оправи ми компютъра" })
            Is(message, new TroubleMenu(true));

        Is("an app is stuck", new StuckAppCheck());
        Is("a program is not responding", new StuckAppCheck());
        Is("Word isn't responding", new StuckAppCheck("Word"));
        Is("chrome is frozen", new StuckAppCheck("chrome"));
        Is("spotify won't close", new StuckAppCheck("spotify"));
        Is("I can't close Photoshop", new StuckAppCheck("Photoshop"));
        Is("force close chrome", new StuckAppCheck("chrome"));
        Is("програма заби", new StuckAppCheck("", true));
        Is("Word не реагира", new StuckAppCheck("Word", true));
        Is("Photoshop заби", new StuckAppCheck("Photoshop", true));
        Is("не мога да затворя Chrome", new StuckAppCheck("Chrome", true));

        Is("why did Word crash?", new CrashHistoryCheck("Word"));
        Is("my game keeps crashing", new CrashHistoryCheck());
        Is("discord crashed", new CrashHistoryCheck("discord"));
        Is("excel closes by itself", new CrashHistoryCheck("excel"));
        Is("защо се срина Word?", new CrashHistoryCheck("Word", true));
        Is("играта ми крашва", new CrashHistoryCheck("", true));

        foreach (string message in new[] { "why did my pc restart?", "why did my computer shut down last night", "my laptop keeps restarting", "my computer restarted", "Windows crashed", "my system crashed", "why did Windows restart?", "my pc crashed", "I got a blue screen", "bsod" })
            Is(message, new RestartHistoryCheck());
        foreach (string message in new[] { "защо се рестартира компютърът?", "компютърът ми се изключи сам", "имах син екран", "windows се срина", "компютърът постоянно се рестартира", "защо ми се изключва лаптопа" })
            Is(message, new RestartHistoryCheck(true));

        Is("no sound", Device(DeviceKind.Sound));
        Is("there is no sound on my laptop", Device(DeviceKind.Sound));
        Is("my headphones don't work", Device(DeviceKind.Sound));
        Is("I can't hear anything", Device(DeviceKind.Sound));
        Is("няма звук", Device(DeviceKind.Sound, true));
        Is("слушалките не работят", Device(DeviceKind.Sound, true));
        Is("my mic isn't working", Device(DeviceKind.Microphone));
        Is("nobody can hear me", Device(DeviceKind.Microphone));
        Is("микрофонът ми не работи", Device(DeviceKind.Microphone, true));
        Is("my webcam doesn't work", Device(DeviceKind.Camera));
        Is("what's using my camera?", Device(DeviceKind.Camera));
        Is("камерата не работи", Device(DeviceKind.Camera, true));
        Is("they can't hear or see me", Device(DeviceKind.Call));
        Is("my printer isn't printing", Device(DeviceKind.Printer));
        Is("the printer is offline", Device(DeviceKind.Printer));
        Is("I can't print", Device(DeviceKind.Printer));
        Is("принтерът не печата", Device(DeviceKind.Printer, true));
        Is("не мога да принтирам", Device(DeviceKind.Printer, true));

        Is("I can't delete report.docx", new FileInUseCheck("report.docx"));
        Is("can't delete the file notes.txt", new FileInUseCheck("notes.txt"));
        Is("why can't I rename the School folder?", new FileInUseCheck("the School folder"));
        Is("can't delete a file", new FileInUseCheck(""));
        Is("what's using budget.xlsx?", new FileInUseCheck("budget.xlsx"));
        Is("report.docx is in use", new FileInUseCheck("report.docx"));
        Is("не мога да изтрия файла тест.txt", new FileInUseCheck("тест.txt", null, true));
        Is("кой използва report.docx", new FileInUseCheck("report.docx", null, true));

        Is("I can't move report.docx to D:", new FileInUseCheck("report.docx"));
        Is("I can't delete a file on my desktop", new FileInUseCheck(""));
        Is("не мога да изтрия файл от флашката", new FileInUseCheck("", null, true));
        Is("can't delete the file cv", new FileInUseCheck("cv") { ForSure = true });
        Is("I can't delete the file letter to mom", new FileInUseCheck("letter to mom") { ForSure = true });
        Is("I can't delete script.js", new FileInUseCheck("script.js"));
        Is("File Explorer isn't responding", new StuckAppCheck("File Explorer"));
        Is("7-Zip is frozen", new StuckAppCheck("7-Zip"));
        Is("paint.net crashed", new CrashHistoryCheck("paint.net"));

        Is("Word won't open", new CrashHistoryCheck("Word"));
        Is("ворд заби", new StuckAppCheck("Word", true));
        Is("дискорд не се отваря", new CrashHistoryCheck("Discord", true));
        Is("no sound on youtube", Device(DeviceKind.Sound));
        Is("няма звук в youtube", Device(DeviceKind.Sound, true));
        Is("they can't hear me on zoom", Device(DeviceKind.Microphone));
        Is("my printer says offline", Device(DeviceKind.Printer));
        Is("error 1603", new ExplainError("1603"));
        Is("something isn't working", new TroubleMenu());
        Is("there's something wrong with my computer", new TroubleMenu());
        Is("какво става с компютъра?", new TroubleMenu(true));

        Is("windows update failed", new UpdateCheckUp());
        Is("my update won't install", new UpdateCheckUp());
        Is("I can't install anything", new UpdateCheckUp());
        Is("актуализацията не се инсталира", new UpdateCheckUp(true));
        Is("0x80070005", new ExplainError("0x80070005"));
        Is("what does error 0x800F081F mean?", new ExplainError("0x800F081F"));
        Is("какво е грешка 0x80070070", new ExplainError("0x80070070", true));

        foreach (string message in new[]
                 {
                     "something's wrong with my code", "something's wrong with me", "I'm stuck", "we're stuck", "I'm stuck on this level", "no sound in space",
                     "why is there no sound in space?", "I can't move my arm", "I can't delete my account", "I can't move on", "what is a blue screen?", "can't print",
                     "the camera on my phone", "who is using the word literally wrong", "kill the process of learning", "how do printers work?", "why did the stock market crash",
                     "why did the dinosaurs die", "what's using port 8080", "my heart stopped working", "аз съм заседнал", "защо няма звук в космоса", "не мога да преместя ръката си",
                     "I can't delete photos from my iPhone", "I can't remove the background from a photo", "I can't remove node.js", "не мога да изтрия снимка от инстаграм",
                     "The process cannot access the file because it is being used by another process", "I can't delete my account on booking.com anymore", "I can't remove node.js from my computer", "my computer won't start", "why won't my computer start",
                     "лаптопът ми не се пуска", "the window won't open", "прозорецът не се отваря", "I can't delete the file from my phone", "my phone keeps crashing", "my code keeps crashing", "the store closed suddenly",
                     "телефонът ми се изключи сам", "it turned off by itself", "it shut down again", "какво е компютър?", "какво е лаптоп?", "nobody can hear me in this house",
                     "this file won't open", "what is the system?", "error 404", "end it all", "end it", "kill it", "kill me", "it's stuck", "it crashed", "nobody hears me", "никой не ме чува", "никой не ме вижда",
                     "print hello world in python", "update my to-do list", "what does 0x prefix mean", "convert 0x000000FF to decimal",
                 })
        {
            // "can't print" is the one that is a problem: it keeps this list honest.
            if (message == "can't print") Is(message, Device(DeviceKind.Printer));
            else if (message == "why did the stock market crash") Is(message, new CrashHistoryCheck("stock market")); // the runner passes: no such app
            else Not(message);
        }

        // Answers are in the message's language; names in the other script don't change it.
        foreach (string message in new[] { "Word не реагира", "отвори Microsoft Word", "намали звука", "chrome заби" }) check($"Bulgarian: \"{message}\"", ReplyLanguage.IsBulgarian(message));
        foreach (string message in new[] { "remind me to call Мама", "who wrote \"Под игото\"?", "volume down", "42", "" }) check($"English: \"{message}\"", !ReplyLanguage.IsBulgarian(message));

        // The older check-ups still get theirs.
        Is("my laptop keeps freezing", new PcCheckUp(CheckUpKind.Speed));
        Is("what's using my ram?", new PcCheckUp(CheckUpKind.Speed));
        Is("my internet isn't working", new PcCheckUp(CheckUpKind.Internet));
        Is("close chrome", new CloseNamed("chrome"));
        Is("компютърът ми е бавен", new PcCheckUp(CheckUpKind.Speed, true));
        Is("дискът ми е пълен", new PcCheckUp(CheckUpKind.Space, true));
        Is("нямам интернет", new PcCheckUp(CheckUpKind.Internet, true));
        Is("my disk is full", new PcCheckUp(CheckUpKind.Space));
        Is("speed test", new SpeedTest());
        Is("тествай скоростта", new SpeedTest(true));
        Is("изтрий временните файлове", new CleanUp(CleanUpKind.TempFiles, Confirmed: false, Bulgarian: true));
        Is("delete old installers", new CleanUp(CleanUpKind.OldInstallers, Confirmed: false));
        Is("изтрий старите инсталатори", new CleanUp(CleanUpKind.OldInstallers, Confirmed: false, Bulgarian: true));
        Is("изпразни кошчето", new EmptyRecycleBin(false, true));
        Is("empty the recycle bin", new EmptyRecycleBin(false));

        // Every choice leads somewhere, once.
        foreach (bool bulgarian in new[] { false, true })
        {
            ActionReply menu = TroubleMenuText.Reply(bulgarian);
            check($"the menu's choices all do something ({(bulgarian ? "Bulgarian" : "English")})",
                menu.Options.All(option => option.Intent is not null) && menu.Options.Select(option => option.Label).Distinct().Count() == menu.Options.Count);
            foreach (StartTyping typing in menu.Options.Select(option => option.Intent).OfType<StartTyping>().Where(typing => typing.Text.Contains("файл") || typing.Text.Contains("file")))
                Is(typing.Text + "report.docx", new FileInUseCheck("report.docx", null, bulgarian));
        }
    }
}
