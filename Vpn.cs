using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

// System-wide VPN through the official WireGuard client: the tunnel runs as a Windows service,
// so it covers every app on the PC, not only the browser.
static class Vpn
{
    public const string Tunnel = "RazzbarOS"; // WireGuard names the tunnel and its network adapter after the file
    public static string ConfigPath; // set at startup: DataDir\vpn\RazzbarOS.conf
    static readonly string WireGuardExe = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard", "wireguard.exe");

    public static bool Installed => File.Exists(WireGuardExe);
    public static bool HasConfig => File.Exists(ConfigPath);
    public static bool Connected => NetworkInterface.GetAllNetworkInterfaces()
        .Any(n => n.Name == Tunnel && n.OperationalStatus == OperationalStatus.Up);

    // Only shows where it connects to; the private key never leaves the file.
    public static string Server => HasConfig
        ? Regex.Match(File.ReadAllText(ConfigPath), @"^\s*Endpoint\s*=\s*(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value
        : "";

    // Checks a WireGuard .conf before saving it. Script hooks are refused: a config must never run commands.
    public static string Validate(string text)
    {
        if (text.Length > 20_000) return "El archivo es demasiado grande para ser una configuración de WireGuard.";
        bool Has(string pattern) => Regex.IsMatch(text, pattern, RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!Has(@"^\s*\[Interface\]") || !Has(@"^\s*PrivateKey\s*=") || !Has(@"^\s*\[Peer\]") || !Has(@"^\s*Endpoint\s*="))
            return "No parece un archivo de WireGuard (.conf). Descárgalo de Proton en Downloads → WireGuard configuration.";
        if (Has(@"^\s*(PreUp|PostUp|PreDown|PostDown)\s*="))
            return "El archivo intenta ejecutar comandos (PostUp/PreUp…). Por seguridad no se importa.";
        return null;
    }

    public static void Save(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
        var tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, ConfigPath, true);
    }

    public static void Remove() { if (HasConfig) File.Delete(ConfigPath); }

    // Turning the tunnel on or off changes a Windows service, so Windows asks for admin rights (UAC).
    // Returns false when the user says no to that prompt.
    public static bool Turn(bool on)
    {
        var args = on ? $"/installtunnelservice \"{ConfigPath}\"" : $"/uninstalltunnelservice {Tunnel}";
        try
        {
            using var p = Process.Start(new ProcessStartInfo(WireGuardExe, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p.WaitForExit(15000);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // UAC cancelled
    }
}
