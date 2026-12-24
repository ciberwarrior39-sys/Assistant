using Assistant.Core.Actions;
using Assistant.Core.Trouble;

namespace Assistant.Checks;

/// <summary>Sound, microphone, camera and printer answers: which cause comes first, what's offered, both languages.</summary>
static partial class More
{
    static partial void Devices(CheckFn check, string root, string cases)
    {
        bool Offers<T>(ActionReply reply) => reply.Options.Any(option => option.Intent is T);
        bool Opens(ActionReply reply, string link) => reply.Options.Any(option => option.Intent is OpenSettings s && s.Link == link);

        // Sound.
        var speakers = new AudioDevice("Speakers", IsDefault: true);
        SoundFacts One(AudioDevice device, params AudioDevice[] others) => new([device, .. others], []);

        ActionReply muted = DeviceReport.Sound(One(speakers with { Muted = true, Volume = 0 }, new AudioDevice("TV")), false);
        check("muted comes first, with unmute and volume", muted.Text.StartsWith("The sound is muted") && Offers<VolumeChange>(muted)
              && muted.Options[0].Intent is VolumeChange { Op: VolumeOp.Unmute } && muted.Text.Contains("TV"), muted.Text);
        check("very low volume offers 50%", DeviceReport.Sound(One(speakers with { Volume = 3 }), false).Options.Any(o => o.Intent is VolumeChange { Op: VolumeOp.Set, Percent: 50 }));
        ActionReply fine = DeviceReport.Sound(One(speakers), false);
        check("nothing wrong: names the output, no unmute", fine.Text.Contains("\"Speakers\"") && !Offers<VolumeChange>(fine) && Opens(fine, "ms-settings:sound"));
        check("playing right now points at the device", DeviceReport.Sound(One(speakers with { Peak = 0.4f }), false).Text.Contains("playing on it right now"));
        ActionReply none = DeviceReport.Sound(One(new AudioDevice("Headphones", Unplugged: true), new AudioDevice("HDMI", Disabled: true)), false);
        check("no output: says which are off or unplugged", none.Text.StartsWith("Windows has no speakers") && none.Text.Contains("HDMI") && none.Text.Contains("Headphones"));
        ActionReply broken = DeviceReport.Sound(new([speakers], [new PnpDevice("Sound chip", 10)]), false);
        check("a failing sound device is explained, with restart", broken.Text.Contains("Sound chip") && Offers<PowerOff>(broken));
        check("unreadable sound says so", DeviceReport.Sound(new(null, null), false).Text.StartsWith("I couldn't read"));
        check("at most five buttons", DeviceReport.Sound(new([speakers with { Muted = true, Volume = 0 }, new AudioDevice("TV")], [new PnpDevice("x", 43)]), false).Options.Count <= 5);

        // Microphone.
        var mic = new AudioDevice("Headset", IsDefault: true, Volume: 80);
        ActionReply blocked = DeviceReport.Microphone(new([mic with { Muted = true }], PrivacyBlock.DesktopApps, []), false);
        check("privacy before mute", blocked.Text.StartsWith("Windows blocks desktop programs") && blocked.Text.Contains("is muted")
              && Opens(blocked, "ms-settings:privacy-microphone"), blocked.Text);
        check("low microphone", DeviceReport.Microphone(new([mic with { Volume = 5 }], PrivacyBlock.None, []), false).Text.Contains("very low"));
        ActionReply used = DeviceReport.Microphone(new([mic], PrivacyBlock.None, ["Zoom"]), false);
        check("fine microphone: who uses it and the call app", used.Text.Contains("Zoom") && used.Text.Contains("I don't see a problem"));
        check("no microphone", DeviceReport.Microphone(new([], PrivacyBlock.None, []), false).Text.StartsWith("Windows doesn't see a working microphone"));
        check("unreadable isn't reported as no problem", !DeviceReport.Microphone(new(null, null, []), false).Text.Contains("I don't see a problem"));

        // Camera.
        var camera = new PnpDevice("Webcam");
        CameraFacts Seen(PnpDevice device, PrivacyBlock? block = PrivacyBlock.None, params string[] usedBy) => new([device], block, usedBy);
        check("no camera", DeviceReport.Camera(new([], PrivacyBlock.None, []), false).Text.StartsWith("Windows doesn't see any camera"));
        check("turned off camera", DeviceReport.Camera(Seen(camera with { Problem = 22 }), false).Text.Contains("turned off"));
        ActionReply busy = DeviceReport.Camera(Seen(camera, PrivacyBlock.User, "Zoom"), false);
        check("privacy before in use", busy.Text.IndexOf("switch is off") < busy.Text.IndexOf("Zoom") && !busy.Text.Contains("Windows sees the camera"), busy.Text);
        check("fine camera: the cover", DeviceReport.Camera(Seen(camera), false).Text.Contains("cover"));
        check("camera page only on Windows 11", Opens(DeviceReport.Camera(Seen(camera), false), "ms-settings:camera")
              && !Opens(DeviceReport.Camera(Seen(camera) with { Windows11 = false }, false), "ms-settings:camera"));
        ActionReply call = DeviceReport.Call(new([mic with { Muted = true }], PrivacyBlock.User, []), Seen(camera), false);
        check("a call answers both, keeps both privacy pages", call.Text.StartsWith("Microphone\n") && call.Text.Contains("\n\nCamera\n")
              && call.Options.Count <= 5 && Opens(call, "ms-settings:privacy-microphone") && Opens(call, "ms-settings:privacy-webcam"));

        check("app names", DeviceReport.AppName(@"C:#Program Files#Zoom#bin#Zoom.exe", true) == "Zoom"
              && DeviceReport.AppName("MSTeams_8wekyb3d8bbwe", false) == "Microsoft Teams"
              && DeviceReport.AppName("Microsoft.SkypeApp_kzf8qxf38zg5c", false) == "SkypeApp");

        // Printers.
        var pdf = new PrinterInfo("Microsoft Print to PDF", "PORTPROMPT:", IsDefault: true);
        var hp = new PrinterInfo("HP LaserJet", "USB001");
        ActionReply wrongDefault = PrinterReport.Check(new([pdf, hp]), false);
        check("PDF as default with a real printer", wrongDefault.Text.Contains("doesn't print on paper")
              && wrongDefault.Options[0].Intent is UseDefaultPrinter { Printer: "HP LaserJet" }, wrongDefault.Text);
        check("only virtual printers: none installed", PrinterReport.Check(new([pdf, new PrinterInfo("Fax", "SHRFAX:")]), false).Text.StartsWith("No printer is installed"));
        ActionReply offline = PrinterReport.Check(new([hp with { IsDefault = true, Status = 0x80 | 0x10, Waiting = 2 }, new PrinterInfo("Canon", "USB002")]), false);
        check("offline before paper; jobs and the other printer offered", offline.Text.StartsWith("\"HP LaserJet\" is offline") && !offline.Text.Contains("out of paper")
              && offline.Options.Any(o => o.Intent is ClearPrintJobs { Confirmed: false }) && offline.Options.Any(o => o.Intent is UseDefaultPrinter { Printer: "Canon" }), offline.Text);
        check("work offline attribute", PrinterReport.Check(new([hp with { IsDefault = true, Attributes = 0x400 }]), false).Text.Contains("Use Printer Offline"));
        ActionReply quiet = PrinterReport.Check(new([hp with { IsDefault = true }]), false);
        check("no problem reported: no queue button", quiet.Text.StartsWith("Windows reports no problem") && !Offers<ClearPrintJobs>(quiet));
        check("spooler down offers a restart", Offers<PowerOff>(PrinterReport.Check(new(null, SpoolerDown: true), false)));
        check("timed out and unreadable differ", PrinterReport.Check(new(null, TimedOut: true), false).Text.Contains("too long")
              && PrinterReport.Check(new(null), false).Text.StartsWith("I couldn't read"));
        ActionReply ask = PrinterReport.AskToClear("HP", 2, 1, false);
        check("cancelling asks first", ask.Options.Any(o => o.Intent is ClearPrintJobs { Confirmed: true }) && ask.Options.Any(o => o.Intent is null));
        check("nothing of mine: no button", PrinterReport.AskToClear("HP", 0, 3, false) is { Options.Count: 0 } only && only.Text.Contains("3"));
        check("refusals are reported", PrinterReport.Cleared("HP", 1, 2, false).Text.Contains("didn't let me cancel 2"));

        // Languages: every word outside the device names is in the asked one.
        static bool Latin(string text) => System.Text.RegularExpressions.Regex.IsMatch(text, "[A-Za-z]{3,}");
        ActionReply[] bulgarian =
        [
            DeviceReport.Sound(new([new("А", IsDefault: true, Muted: true, Volume: 0), new("Б"), new("В", Disabled: true)], [new("Г", 22)]), true),
            DeviceReport.Sound(new([new("А", IsDefault: true)], []), true),
            DeviceReport.Call(new([new("А", IsDefault: true)], PrivacyBlock.WholePc, []), new([new("Б", 28)], PrivacyBlock.DesktopApps, []), true),
            PrinterReport.Check(new([new("А", IsDefault: true, Status: 0x8, Waiting: 1), new("Б")]), true),
            PrinterReport.AskToClear("А", 1, 0, true), PrinterReport.Cleared("А", 1, 1, true), PrinterReport.DefaultSet("А", true, true, true),
        ];
        foreach (ActionReply reply in bulgarian)
        {
            string all = reply.Text + " " + string.Join(" ", reply.Options.Select(o => o.Label));
            string rest = System.Text.RegularExpressions.Regex.Replace(all, @"Bluetooth|Wi-Fi|Windows Update|Windows|USB|print spooler|PDF", "");
            check("Bulgarian reply has no English", !Latin(rest), all);
            check("Bulgarian is passed on", reply.Options.All(o => o.Intent is not (UseDefaultPrinter { Bulgarian: false } or ClearPrintJobs { Bulgarian: false })));
        }
        check("English reply has no Cyrillic", !(muted.Text + blocked.Text + offline.Text + busy.Text).Any(letter => letter is >= 'А' and <= 'я'));
    }
}
