using Microsoft.Win32;

namespace Nexus.App.Services;

/// <summary>Only manages the entry for this unpackaged executable in the current user's Run key.</summary>
public static class StartupService
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Nexus.App";

    public static Task<bool> IsEnabledAsync() => Task.Run(() => Access(null));

    public static Task SetEnabledAsync(bool enabled) => Task.Run(() => Access(enabled));

    private static bool Access(bool? enabled)
    {
        try
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path) || !Path.GetFileName(path).Equals("Nexus.App.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Launch NEXUS from its executable to manage startup.");
            var command = $"\"{path}\" --background";
            using var key = enabled == true ? Registry.CurrentUser.CreateSubKey(Run)
                : Registry.CurrentUser.OpenSubKey(Run, writable: enabled == false);
            if (key == null && enabled != true) return false;
            if (key == null) throw new InvalidOperationException("Windows startup settings are unavailable.");
            var existing = key.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (existing != null && !string.Equals(existing as string, command, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A different startup entry already uses the NEXUS name.");
            if (!enabled.HasValue) return existing != null;
            if (enabled.Value)
            {
                if (command.Length > 260) throw new InvalidOperationException("This installation path is too long for Windows startup.");
                key.SetValue(Name, command, RegistryValueKind.String);
            }
            else if (existing != null) key.DeleteValue(Name, throwOnMissingValue: false);
            bool registered = string.Equals(key.GetValue(Name) as string, command, StringComparison.OrdinalIgnoreCase);
            if (registered != enabled) throw new InvalidOperationException("Windows did not confirm the startup setting.");
            return registered;
        }
        catch (Exception error) when (error is not InvalidOperationException)
        {
            throw new InvalidOperationException("Unable to access Windows startup settings for this account.", error);
        }
    }
}
