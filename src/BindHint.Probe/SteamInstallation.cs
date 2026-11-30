using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace BindHint.Probe;

[SupportedOSPlatform("windows")]
public static class SteamInstallation
{
    public static string? Find()
    {
        string? userPath = null;
        try
        {
            userPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Windows may expose the installation even when the registry key is unavailable.
        }
        string defaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return new[] { userPath, defaultPath }.FirstOrDefault(path => path != null &&
            File.Exists(Path.Combine(path, "steam.exe")) && Directory.Exists(Path.Combine(path, "logs")));
    }

    public static int? ForegroundPid()
    {
        nint window = Native.GetForegroundWindow();
        return window != 0 && Native.GetWindowThreadProcessId(window, out int pid) != 0 ? pid : null;
    }
}
