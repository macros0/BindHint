using System.Reflection;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace BindHint.Desktop;

[SupportedOSPlatform("windows")]
internal static class WindowsAutostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "BindHint";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) is string command && !string.IsNullOrWhiteSpace(command);
    }

    public static void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            existing?.DeleteValue(Name, throwOnMissingValue: false);
            return;
        }

        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Путь к BindHint недоступен.");
        string command = $"\"{executable}\"";
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string? assembly = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrEmpty(assembly))
                throw new InvalidOperationException("Путь к BindHint недоступен.");
            command += $" \"{assembly}\"";
        }

        if (command.Length > 260)
            throw new InvalidOperationException("Путь к BindHint слишком длинный для автозагрузки Windows.");

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(Name, command, RegistryValueKind.String);
    }
}
