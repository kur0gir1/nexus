using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace Nexus.App.Services;

public static class ElevationService
{
    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool RestartElevated()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path) || !Path.GetFileName(path).Equals("Nexus.App.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Launch NEXUS from its executable to elevate.");
        try
        {
            var info = new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(path) ?? ""
            };
            Process.Start(info);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return false; // User cancelled UAC prompt.
        }
    }
}
