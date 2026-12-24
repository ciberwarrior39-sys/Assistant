using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Assistant.Core.Diagnostics;

namespace Assistant.Core.Setup;

/// <summary>
/// Everything (voidtools) is a separate app with its own background service, so it's offered, never
/// installed silently: the wizard downloads the official installer and runs it, and the user clicks through
/// it (one Windows admin prompt). If the download link has moved, the downloads page opens instead.
/// It runs with admin rights, so it must be exactly the file voidtools published (its SHA-256, the same as in
/// voidtools' own Everything-1.4.1.1032.sha256) and carry voidtools' valid signature; otherwise it isn't run.
/// </summary>
public static class EverythingSetup
{
    const string Installer = "https://www.voidtools.com/Everything-1.4.1.1032.x64-Setup.exe";
    const string InstallerSha256 = "c42efad041d4c0bb4d4ac97ae7cbe89f153ec1fe078772392e749c7f5d5282d3";
    const string Signer = "voidtools PTY LTD";
    public const string DownloadsPage = "https://www.voidtools.com/downloads/";

    /// <summary>True if the installer ran and finished; false if the user cancelled it or the page was opened instead.</summary>
    public static async Task<bool> InstallAsync(HttpClient http, IProgress<SetupProgress> progress, CancellationToken ct)
    {
        string target = Path.Combine(Path.GetTempPath(), "Assistant-setup", "Everything-Setup.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            await Downloads.FileAsync(http, new Uri(Installer), target, Ui.T("Downloading Everything", "Изтегляне на Everything"), progress, ct, InstallerSha256);
        }
        catch (HttpRequestException ex)
        {
            DiagnosticLog.Error("Everything installer download failed; opening the downloads page", ex);
            Process.Start(new ProcessStartInfo(DownloadsPage) { UseShellExecute = true });
            return false;
        }

        try
        {
            if (!IsSignedBy(target, Signer))
            {
                DiagnosticLog.Info("The Everything installer isn't validly signed by voidtools; it wasn't run");
                throw new IOException(Ui.T("The Everything installer isn't signed by voidtools, so it wasn't run.", "Инсталаторът на Everything не е подписан от voidtools, затова не го пуснах."));
            }

            progress.Report(new SetupProgress(Ui.T("Waiting for the Everything installer to finish", "Изчаквам инсталатора на Everything да приключи"), 0, 0));
            using Process? installer = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            if (installer is null) return false;
            await installer.WaitForExitAsync(ct);
            return installer.ExitCode == 0;
        }
        catch (Win32Exception ex)
        {
            DiagnosticLog.Error("Everything installer was cancelled", ex); // e.g. "No" on the admin prompt
            return false;
        }
        finally
        {
            try { File.Delete(target); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// True if Windows trusts the file's Authenticode signature (WinVerifyTrust, the check Windows itself makes; a
    /// timestamped signature stays valid after its certificate expires) and the signer's name is this one.
    /// </summary>
    public static bool IsSignedBy(string file, string signer)
    {
        if (!WindowsTrusts(file)) return false;
        try
        {
#pragma warning disable SYSLIB0057 // reads the signer of an Authenticode signature; X509CertificateLoader has no equivalent
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            return string.Equals(certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false), signer, StringComparison.OrdinalIgnoreCase);
        }
        catch (CryptographicException)
        {
            return false; // no signature
        }
    }

    // ---- WinVerifyTrust ----------------------------------------------------------------------------------------

    static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2

    static bool WindowsTrusts(string file)
    {
        IntPtr path = Marshal.StringToHGlobalUni(file);
        IntPtr fileInfo = IntPtr.Zero;
        try
        {
            var info = new WinTrustFileInfo { Size = (uint)Marshal.SizeOf<WinTrustFileInfo>(), FilePath = path };
            fileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(info, fileInfo, fDeleteOld: false);
            var data = new WinTrustData
            {
                Size = (uint)Marshal.SizeOf<WinTrustData>(),
                UiChoice = 2,       // WTD_UI_NONE
                RevocationChecks = 0, // WTD_REVOKE_NONE: no network needed
                UnionChoice = 1,    // WTD_CHOICE_FILE
                File = fileInfo,
                StateAction = 0,    // WTD_STATEACTION_IGNORE
            };
            Guid action = GenericVerifyV2;
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0; // -1: never show any UI
        }
        finally
        {
            if (fileInfo != IntPtr.Zero) Marshal.FreeHGlobal(fileInfo);
            Marshal.FreeHGlobal(path);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WinTrustFileInfo
    {
        public uint Size;
        public IntPtr FilePath, File, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WinTrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData, SipClientData;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData, UrlReference;
        public uint ProvFlags, UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WinTrustData data);
}
