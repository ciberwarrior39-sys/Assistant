using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using Assistant.Core.Actions;
using Assistant.Core.Diagnostics;
using Assistant.Core.Trouble;

namespace Assistant.App;

/// <summary>
/// "No sound", "they can't hear me", "the camera is black": reads the devices, Windows' privacy switches and who is
/// using them; <see cref="DeviceReport"/> puts it into words. Changes nothing and opens no other program's process.
/// </summary>
static class DeviceCheck
{
    const string Consent = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(10);

    public static async Task<ActionReply> CheckAsync(DeviceCheckUp check, CancellationToken ct)
    {
        bool bg = check.Bulgarian;
        if (check.Kind == DeviceKind.Printer) return await Printers.CheckAsync(bg, ct);
        try
        {
            // A stuck audio or plug-and-play service can hang these calls.
            return await Task.Run(() => check.Kind switch
            {
                DeviceKind.Sound => DeviceReport.Sound(Sound(), bg),
                DeviceKind.Microphone => DeviceReport.Microphone(Microphone(), bg),
                DeviceKind.Camera => DeviceReport.Camera(Camera(), bg),
                _ => DeviceReport.Call(Microphone(), Camera(), bg),
            }, ct).WaitAsync(TimeLimit, ct);
        }
        catch (TimeoutException)
        {
            DiagnosticLog.Info($"Device check-up {check.Kind}: timed out");
            return new ActionReply(bg
                ? "Windows се забави прекалено и спрях да чакам. Рестартирай компютъра и ме питай пак."
                : "Windows took too long to answer, so I stopped waiting. Restart the PC and ask me again.")
            {
                Options = [new ActionOption(bg ? "Рестартирай компютъра" : "Restart the PC", new PowerOff(Restart: true, Confirmed: false, bg))],
            };
        }
    }

    static SoundFacts Sound()
    {
        List<AudioDevice>? outputs = Endpoints(DataFlow.Render, Role.Multimedia);
        List<PnpDevice>? faulty = PnpDevices.OfClass(PnpDevices.Media)?.Where(device => device.Problem != 0).ToList();
        DiagnosticLog.Info($"Sound check-up: {outputs?.Count(device => device.On)} outputs on, muted {outputs?.Any(device => device.IsDefault && device.Muted)}, " +
                           $"problem codes {string.Join(",", faulty?.Select(device => device.Problem) ?? [])}");
        return new SoundFacts(outputs, faulty);
    }

    static MicFacts Microphone()
    {
        var facts = new MicFacts(Endpoints(DataFlow.Capture, Role.Communications), Privacy("microphone"), UsedBy("microphone"));
        DiagnosticLog.Info($"Microphone check-up: {facts.Inputs?.Count(device => device.On)} on, privacy {facts.Privacy}, used by {facts.UsedBy.Count}");
        return facts;
    }

    static CameraFacts Camera()
    {
        List<PnpDevice>? cameras = PnpDevices.OfClass(PnpDevices.Camera);
        List<PnpDevice>? older = PnpDevices.OfClass(PnpDevices.Image, service: "usbvideo");
        var facts = new CameraFacts(cameras is null || older is null ? null : [.. cameras, .. older], Privacy("webcam"), UsedBy("webcam"),
            Environment.OSVersion.Version.Build >= 22000);
        DiagnosticLog.Info($"Camera check-up: {facts.Cameras?.Count} cameras, problem codes " +
                           $"{string.Join(",", facts.Cameras?.Select(camera => camera.Problem) ?? [])}, privacy {facts.Privacy}, used by {facts.UsedBy.Count}");
        return facts;
    }

    // Devices that are on, turned off or unplugged ("not present" ones are leftovers of old hardware).
    static List<AudioDevice>? Endpoints(DataFlow flow, Role role)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? standard = null;
            if (enumerator.HasDefaultAudioEndpoint(flow, role))
            {
                using MMDevice device = enumerator.GetDefaultAudioEndpoint(flow, role);
                standard = device.ID;
            }
            var found = new List<AudioDevice>();
            foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active | DeviceState.Disabled | DeviceState.Unplugged))
            {
                using (device)
                {
                    var entry = new AudioDevice(device.FriendlyName, device.ID == standard,
                        Disabled: device.State == DeviceState.Disabled, Unplugged: device.State == DeviceState.Unplugged);
                    if (entry.On) // only these have a volume
                    {
                        AudioEndpointVolume volume = device.AudioEndpointVolume;
                        entry = entry with { Muted = volume.Mute, Volume = (int)Math.Round(volume.MasterVolumeLevelScalar * 100) };
                        if (entry.IsDefault && flow == DataFlow.Render) entry = entry with { Peak = Peak(device) };
                    }
                    found.Add(entry);
                }
            }
            return found;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or InvalidCastException or NotSupportedException)
        {
            DiagnosticLog.Error("Couldn't read the audio devices", ex);
            return null;
        }
    }

    // The loudest moment of about a second: a single reading can fall between two words.
    static float Peak(MMDevice device)
    {
        float peak = 0;
        for (int i = 0; i < 10; i++)
        {
            peak = Math.Max(peak, device.AudioMeterInformation.MasterPeakValue);
            Thread.Sleep(100);
        }
        return peak;
    }

    // Settings > Privacy: the switch for the whole PC, for this user, and for this user's desktop programs.
    static PrivacyBlock? Privacy(string what)
    {
        try
        {
            static bool Denied(RegistryKey root, string path)
            {
                using RegistryKey? key = root.OpenSubKey(path);
                return key?.GetValue("Value") is string value && value.Equals("Deny", StringComparison.OrdinalIgnoreCase);
            }
            return Denied(Registry.LocalMachine, Consent + what) ? PrivacyBlock.WholePc
                : Denied(Registry.CurrentUser, Consent + what) ? PrivacyBlock.User
                : Denied(Registry.CurrentUser, Consent + what + @"\NonPackaged") ? PrivacyBlock.DesktopApps
                : PrivacyBlock.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    // Windows notes when each app last started and stopped using the device; stopped = 0 means it still is.
    static List<string> UsedBy(string what)
    {
        var apps = new List<string>();
        string own = Environment.ProcessPath?.Replace('\\', '#') ?? ""; // the wake word listens all the time: not news
        try
        {
            void Read(string path, bool desktop)
            {
                using RegistryKey? list = Registry.CurrentUser.OpenSubKey(path);
                foreach (string name in list?.GetSubKeyNames() ?? [])
                {
                    if (!desktop && name == "NonPackaged")
                    {
                        Read(path + @"\NonPackaged", true);
                        continue;
                    }
                    using RegistryKey? app = list!.OpenSubKey(name);
                    if (app?.GetValue("LastUsedTimeStart") is long and > 0 && app.GetValue("LastUsedTimeStop") is 0L
                        && !name.Equals(own, StringComparison.OrdinalIgnoreCase))
                        apps.Add(DeviceReport.AppName(name, desktop));
                }
            }
            Read(Consent + what, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            DiagnosticLog.Error("Couldn't read who uses a device", ex);
        }
        return apps.Distinct().ToList();
    }
}
