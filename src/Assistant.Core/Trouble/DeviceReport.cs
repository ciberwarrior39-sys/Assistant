using Assistant.Core.Actions;

namespace Assistant.Core.Trouble;

/// <summary>A speaker, headphones or microphone as Windows lists it. Volume and Peak (0–100, 0–1) mean something only while it's on.</summary>
public sealed record AudioDevice(string Name, bool IsDefault = false, bool Muted = false, int Volume = 100, bool Disabled = false,
    bool Unplugged = false, float Peak = 0)
{
    public bool On => !Disabled && !Unplugged;
}

/// <summary>A piece of hardware and Windows' problem code for it (0: none).</summary>
public sealed record PnpDevice(string Name, int Problem = 0);

/// <summary>Which of Windows' privacy switches keeps apps off the microphone or camera.</summary>
public enum PrivacyBlock { None, WholePc, User, DesktopApps }

/// <summary>Devices, Faulty: null when Windows wouldn't say.</summary>
public sealed record SoundFacts(IReadOnlyList<AudioDevice>? Outputs, IReadOnlyList<PnpDevice>? Faulty);

public sealed record MicFacts(IReadOnlyList<AudioDevice>? Inputs, PrivacyBlock? Privacy, IReadOnlyList<string> UsedBy);

public sealed record CameraFacts(IReadOnlyList<PnpDevice>? Cameras, PrivacyBlock? Privacy, IReadOnlyList<string> UsedBy, bool Windows11 = true);

/// <summary>Turns what was read about sound, microphone and camera into plain words and fix buttons, most likely cause first.</summary>
public static class DeviceReport
{
    const int LowVolume = 10;
    const int LowMicLevel = 20;
    const int MaxButtons = 5;

    public static ActionReply Sound(SoundFacts facts, bool bulgarian)
    {
        string T(string en, string bg) => bulgarian ? bg : en;
        var choose = new ActionOption(T("Choose where sound plays", "Избери откъде да свири"), new OpenSettings("Sound", "ms-settings:sound", bulgarian));
        var bluetooth = new ActionOption(T("Bluetooth settings", "Настройки на Bluetooth"), new OpenSettings("Bluetooth", "ms-settings:bluetooth", bulgarian));

        if (facts.Outputs is not { } outputs)
            return new ActionReply(T("I couldn't read the sound devices. Open the sound settings and check which speakers or headphones are chosen.",
                                     "Не успях да прочета звуковите устройства. Отвори настройките за звук и виж кои колонки или слушалки са избрани."))
            { Options = [choose] };

        var text = new List<string>();
        var options = new List<ActionOption>();
        AudioDevice? current = outputs.FirstOrDefault(device => device.IsDefault && device.On) ?? outputs.FirstOrDefault(device => device.On);
        List<AudioDevice> others = outputs.Where(device => device.On && device != current).ToList();

        if (current is null)
        {
            text.Add(T("Windows has no speakers or headphones it can play on right now.", "В момента Windows няма колонки или слушалки, на които да пусне звук."));
            AddSwitchedOff(text, outputs, bulgarian);
            text.Add(T("Check that they're plugged in all the way (or switched on and connected, if wireless).",
                       "Провери дали кабелът им е пъхнат докрай (или дали са пуснати и свързани, ако са безжични)."));
            options.AddRange([choose, bluetooth]);
        }
        else
        {
            string name = Quote(current.Name, bulgarian);
            bool wrong = false;
            if (current.Muted)
            {
                wrong = true;
                text.Add(T($"The sound is muted on {name}. That's why it's silent.", $"Звукът на {name} е заглушен. Затова не чуваш нищо."));
                options.Add(new ActionOption(T("Unmute", "Пусни звука"), new VolumeChange(VolumeOp.Unmute, 0, bulgarian)));
            }
            if (current.Volume <= LowVolume)
            {
                wrong = true;
                text.Add(T($"The volume is very low: {current.Volume}%.", $"Звукът е намален почти докрай: {current.Volume}%."));
                options.Add(new ActionOption(T("Set volume to 50%", "Звук на 50%"), new VolumeChange(VolumeOp.Set, 50, bulgarian)));
            }
            if (others.Count > 0)
            {
                string list = string.Join(", ", others.Select(device => Quote(device.Name, bulgarian)));
                text.Add(T($"Sound is going to {name}. If you expect it from somewhere else, pick that one in the sound settings. Also connected: {list}.",
                           $"Звукът отива към {name}. Ако го чакаш от друго място, избери него в настройките за звук. Свързани са и: {list}."));
            }
            else
                text.Add(T($"Sound is going to {name}. It's the only output Windows sees as ready.",
                           $"Звукът отива към {name}. Това е единственото готово устройство, което Windows вижда."));

            if (!wrong)
            {
                text.Add(current.Peak > 0.001f
                    ? T("Something is playing on it right now, so Windows is sending the sound. Check the device itself: its own volume knob or mute button, the cable and the power.",
                        "В момента нещо свири на него, значи Windows праща звука. Провери самото устройство: копчето за звук или бутона за заглушаване, кабела и захранването.")
                    : T("Windows isn't muted and the volume is fine, but nothing is playing right now. Start a video or a song. If only one app is silent, check its volume in the volume mixer.",
                        "Звукът не е заглушен и силата е наред, но в момента нищо не свири. Пусни клип или песен. Ако само една програма мълчи, провери нейната сила в миксера за звука."));
                AddSwitchedOff(text, outputs, bulgarian);
                options.Add(new ActionOption(T("Volume per app", "Звук по програми"), new OpenSettings("Volume mixer", "ms-settings:apps-volume", bulgarian)));
            }
            options.Add(choose);
            if (others.Count > 0 || !wrong) options.Add(bluetooth);
        }

        AddFaulty(text, options, facts.Faulty, bulgarian);
        return Reply(text, options);
    }

    public static ActionReply Microphone(MicFacts facts, bool bulgarian)
    {
        string T(string en, string bg) => bulgarian ? bg : en;
        var text = new List<string>();
        var options = new List<ActionOption>();
        var sound = new ActionOption(T("Sound settings", "Настройки на звука"), new OpenSettings("Sound", "ms-settings:sound", bulgarian));
        var privacy = new ActionOption(T("Microphone privacy settings", "Достъп до микрофона"), new OpenSettings("Microphone privacy", "ms-settings:privacy-microphone", bulgarian));

        AudioDevice? current = facts.Inputs?.FirstOrDefault(device => device.IsDefault && device.On) ?? facts.Inputs?.FirstOrDefault(device => device.On);
        bool wrong = false;
        if (facts.Privacy is { } block && block != PrivacyBlock.None)
        {
            wrong = true;
            text.Add(Blocked(block, T("microphone", "микрофона"), bulgarian));
            options.Add(privacy);
        }

        if (facts.Inputs is not { } inputs)
        {
            wrong = true;
            text.Add(T("I couldn't read the microphones. Check them in the sound settings.", "Не успях да прочета микрофоните. Провери ги в настройките за звук."));
        }
        else if (current is null)
        {
            wrong = true;
            text.Add(T("Windows doesn't see a working microphone. Plug it in again (for headsets, all the way in), or connect it if it's wireless.",
                       "Windows не вижда работещ микрофон. Включи го пак (ако е на слушалки, пъхни кабела докрай) или го свържи, ако е безжичен."));
            AddSwitchedOff(text, inputs, bulgarian);
        }
        else
        {
            string name = Quote(current.Name, bulgarian);
            if (current.Muted)
            {
                wrong = true;
                text.Add(T($"The microphone {name} is muted. Turn it on in the sound settings.", $"Микрофонът {name} е заглушен. Пусни го от настройките за звук."));
            }
            else if (current.Volume < LowMicLevel)
            {
                wrong = true;
                text.Add(T($"The microphone {name} is turned very low: {current.Volume}%. Raise it in the sound settings.",
                           $"Микрофонът {name} е намален много: {current.Volume}%. Увеличи го от настройките за звук."));
            }
            else
                text.Add(T($"Windows uses the microphone {name}, at {current.Volume}%.", $"Windows ползва микрофона {name}, на {current.Volume}%."));
            List<AudioDevice> others = inputs.Where(device => device.On && device != current).ToList();
            if (others.Count > 0)
            {
                string list = string.Join(", ", others.Select(device => Quote(device.Name, bulgarian)));
                text.Add(T($"There are other microphones too: {list}. Make sure the right one is chosen.",
                           $"Има и други микрофони: {list}. Виж дали е избран правилният."));
            }
        }

        if (facts.UsedBy.Count > 0)
            text.Add(T($"Windows says it's being used right now by: {string.Join(", ", facts.UsedBy)}.",
                       $"Според Windows в момента го ползва: {string.Join(", ", facts.UsedBy)}."));
        if (facts.Privacy is null)
            text.Add(T("I couldn't read the privacy switches for the microphone.", "Не успях да проверя разрешенията за микрофона."));
        text.Add((wrong ? "" : T("I don't see a problem in Windows. ", "В Windows не виждам проблем. "))
                 + T("In the call app, check that you aren't muted there and that it has the right microphone chosen: it has its own setting.",
                     "В програмата за разговори провери дали не си със спрян микрофон и дали е избран правилният: тя има своя настройка."));
        options.Add(sound);
        if (!options.Contains(privacy)) options.Add(privacy);
        return Reply(text, options);
    }

    public static ActionReply Camera(CameraFacts facts, bool bulgarian)
    {
        string T(string en, string bg) => bulgarian ? bg : en;
        var text = new List<string>();
        var options = new List<ActionOption>();
        var privacy = new ActionOption(T("Camera privacy settings", "Достъп до камерата"), new OpenSettings("Camera privacy", "ms-settings:privacy-webcam", bulgarian));

        bool wrong = false;
        if (facts.Cameras is null)
        {
            wrong = true;
            text.Add(T("I couldn't read whether there's a camera.", "Не успях да проверя дали има камера."));
        }
        else if (facts.Cameras.Count == 0)
        {
            wrong = true;
            text.Add(T("Windows doesn't see any camera. If it's a USB one, unplug it and plug it in again, or try another port. On a laptop, look for a camera switch or a key with a crossed-out camera.",
                       "Windows не вижда никаква камера. Ако е USB, извади я и я включи пак или пробвай друг порт. На лаптоп потърси ключе за камерата или клавиш със зачертана камера."));
        }
        else if (facts.Cameras.Any(camera => camera.Problem != 0)) // a laptop can have a second one, for signing in with your face
        {
            wrong = true;
            foreach (PnpDevice camera in facts.Cameras.Where(camera => camera.Problem != 0)) text.Add(Explain(camera, bulgarian));
            AddRestart(options, facts.Cameras, bulgarian);
        }

        if (facts.Privacy is { } block && block != PrivacyBlock.None)
        {
            wrong = true;
            text.Add(Blocked(block, T("camera", "камерата"), bulgarian));
        }
        if (facts.UsedBy.Count > 0)
        {
            wrong = true;
            string apps = string.Join(", ", facts.UsedBy);
            text.Add(T($"Windows says the camera is being used right now by: {apps}. Often only one program can use it at a time, so close that one first.",
                       $"Според Windows в момента камерата се ползва от: {apps}. Често само една програма може да я ползва, затова първо затвори нея."));
        }
        if (facts.Privacy is null)
            text.Add(T("I couldn't read the privacy switches for the camera.", "Не успях да проверя разрешенията за камерата."));
        if (!wrong)
        {
            text.Add(T("Windows sees the camera and I don't see anything blocking it. Most often it's a cover or a camera key on the laptop: slide the cover open or press the key.",
                       "Windows вижда камерата и не виждам нещо да я спира. Най-често е капаче или клавиш за камерата на лаптопа: отвори капачето или натисни клавиша."));
            text.Add(T("In the call app, check that the camera is turned on and the right one is chosen.",
                       "В програмата за разговори провери дали камерата е пусната и дали е избрана правилната."));
        }
        options.Add(privacy);
        if (facts.Windows11 && facts.Cameras is { Count: > 0 })
            options.Add(new ActionOption(T("Camera settings", "Настройки на камерата"), new OpenSettings("Camera", "ms-settings:camera", bulgarian)));
        return Reply(text, options);
    }

    /// <summary>"Others can't hear or see me": both, in one answer.</summary>
    public static ActionReply Call(MicFacts microphone, CameraFacts camera, bool bulgarian)
    {
        ActionReply mic = Microphone(microphone, bulgarian), cam = Camera(camera, bulgarian);
        // Taken in turns, so neither side loses all its buttons to the limit.
        var options = Enumerable.Range(0, MaxButtons)
            .SelectMany(i => new[] { mic.Options.ElementAtOrDefault(i), cam.Options.ElementAtOrDefault(i) })
            .OfType<ActionOption>().Distinct().Take(MaxButtons).ToList();
        return new ActionReply((bulgarian ? "Микрофон\n" : "Microphone\n") + mic.Text + "\n\n" + (bulgarian ? "Камера\n" : "Camera\n") + cam.Text)
        {
            Options = options,
        };
    }

    /// <summary>The app's name from its key in Windows' list of who used the camera or microphone.</summary>
    public static string AppName(string key, bool desktop)
    {
        // Desktop apps: the program's path with # for \. Store apps: "Publisher.Name_hash".
        string name = desktop
            ? key[(key.LastIndexOf('#') + 1)..]
            : key.Split('_')[0];
        if (desktop && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (!desktop) name = name[(name.LastIndexOf('.') + 1)..];
        return name switch { "MSTeams" or "ms-teams" => "Microsoft Teams", "WindowsCamera" => "Camera", _ => name };
    }

    static ActionReply Reply(List<string> text, List<ActionOption> options) =>
        new(string.Join("\n\n", text)) { Options = options.Take(MaxButtons).ToList() };

    static string Quote(string name, bool bulgarian) => bulgarian ? $"„{name}“" : $"\"{name}\"";

    static void AddSwitchedOff(List<string> text, IReadOnlyList<AudioDevice> devices, bool bulgarian)
    {
        string Names(IEnumerable<AudioDevice> list) => string.Join(", ", list.Select(device => Quote(device.Name, bulgarian)));
        if (devices.Where(device => device.Disabled).ToList() is { Count: > 0 } disabled)
            text.Add(bulgarian ? $"Изключени в Windows: {Names(disabled)}. Ако ти трябва някое от тях, разреши го в настройките за звук."
                               : $"Turned off in Windows: {Names(disabled)}. If you need one of these, allow it in the sound settings.");
        if (devices.Where(device => device.Unplugged).ToList() is { Count: > 0 } unplugged)
            text.Add(bulgarian ? $"Не са свързани: {Names(unplugged)}." : $"Not plugged in: {Names(unplugged)}.");
    }

    static void AddFaulty(List<string> text, List<ActionOption> options, IReadOnlyList<PnpDevice>? faulty, bool bulgarian)
    {
        if (faulty is null)
        {
            text.Add(bulgarian ? "Не успях да проверя дали Windows съобщава за проблем със звуковия хардуер."
                               : "I couldn't check whether Windows reports a problem with the sound hardware.");
            return;
        }
        foreach (PnpDevice device in faulty.Where(device => device.Problem != 0).Take(2)) text.Add(Explain(device, bulgarian));
        AddRestart(options, faulty, bulgarian);
    }

    static void AddRestart(List<ActionOption> options, IReadOnlyList<PnpDevice> devices, bool bulgarian)
    {
        if (devices.Any(device => device.Problem is 10 or 14 or 43))
            options.Insert(0, new ActionOption(bulgarian ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bulgarian)));
    }

    /// <summary>Windows' problem code for a device, in plain words.</summary>
    public static string Explain(PnpDevice device, bool bulgarian)
    {
        (string en, string bg) = device.Problem switch
        {
            22 => ("is turned off. To turn it on: right-click Start, Device Manager, right-click it, Enable (this may ask for an administrator).",
                   "е изключено. Включва се така: десен бутон върху Старт, „Диспечер на устройствата“, десен бутон върху него, „Разреши“ (може да поиска администратор)."),
            28 => ("has no driver (the small program that lets Windows use it). Run Windows Update, or get it from the maker's site.",
                   "няма драйвер (малката програма, с която Windows го управлява). Пусни Windows Update или го свали от сайта на производителя."),
            10 or 43 => ("has stopped working or didn't start. Restart the PC; if it's a USB device, also unplug it and plug it in again.",
                         "е спряло да работи или не е тръгнало. Рестартирай компютъра, а ако е USB устройство, извади го и го включи пак."),
            45 => ("isn't connected. Check the cable.", "не е свързано. Провери кабела."),
            14 => ("needs a restart of the PC to work.", "иска компютърът да се рестартира, за да заработи."),
            _ => ($"isn't working right (Windows code {device.Problem}). A restart and Windows Update are the first things to try.",
                  $"не работи както трябва (код {device.Problem} от Windows). Първо пробвай рестарт и Windows Update."),
        };
        return bulgarian ? $"Устройството {Quote(device.Name, true)} {bg}" : $"{Quote(device.Name, false)} {en}";
    }

    static string Blocked(PrivacyBlock block, string what, bool bulgarian) => (block, bulgarian) switch
    {
        (PrivacyBlock.WholePc, false) => $"Access to the {what} is switched off for this whole PC, in Windows' privacy settings. Turn it on there (this may ask for an administrator).",
        (PrivacyBlock.WholePc, true) => $"Достъпът до {what} е спрян за целия компютър от настройките за поверителност. Включи го оттам (може да поиска администратор).",
        (PrivacyBlock.User, false) => $"Windows doesn't let apps use the {what}: the switch is off in the privacy settings. Turn it on.",
        (PrivacyBlock.User, true) => $"Windows не дава на програмите достъп до {what}: в настройките за поверителност ключът е изключен. Включи го.",
        (_, false) => $"Windows blocks desktop programs from the {what}. In the privacy settings, turn on \"Let desktop apps access your {what}\".",
        (_, true) => $"Windows спира достъпа на обикновените (настолни) програми до {what}. В настройките за поверителност разреши достъпа за настолни приложения.",
    };
}
