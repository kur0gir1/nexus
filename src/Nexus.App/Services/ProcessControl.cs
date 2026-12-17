using System.ComponentModel;
using System.Diagnostics;

namespace Nexus.App.Services;

public static class ProcessControl
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "System Idle Process", "Registry", "Memory Compression",
        "smss.exe", "csrss.exe", "wininit.exe", "services.exe", "lsass.exe",
        "winlogon.exe", "fontdrvhost.exe", "dwm.exe", "ntoskrnl.exe"
    };

    public static (bool Allowed, string Reason) CanTerminate(int pid, string name)
    {
        if (pid <= 4) return (false, "Protected Windows system process cannot be ended.");
        if (pid == Environment.ProcessId) return (false, "Use Close or Exit to stop NEXUS.");
        if (string.IsNullOrWhiteSpace(name) || Protected.Contains(name.Trim()))
            return (false, $"{name} is a protected Windows process.");
        return (true, "");
    }

    public static (bool Ok, string Message) Terminate(int pid, string expectedName)
    {
        var (allowed, reason) = CanTerminate(pid, expectedName);
        if (!allowed) return (false, reason);
        try
        {
            using var proc = Process.GetProcessById(pid);
            string actual = proc.ProcessName;
            string expectedBase = Path.GetFileNameWithoutExtension(expectedName);
            if (!string.Equals(actual, expectedBase, StringComparison.OrdinalIgnoreCase))
                return (false, $"PID {pid} is now {actual}. Refresh and verify before ending.");
            proc.Kill(entireProcessTree: false);
            proc.WaitForExit(1500);
            string msg = $"Ended {expectedName} (PID {pid}).";
            AppLog.Current.Write("Process", msg);
            return (true, msg);
        }
        catch (ArgumentException) { return (false, $"Process {expectedName} (PID {pid}) already exited."); }
        catch (Win32Exception) { return (false, $"Windows denied ending {expectedName} (PID {pid}). Try running as administrator."); }
        catch (InvalidOperationException) { return (false, $"Process {expectedName} (PID {pid}) already exited."); }
    }
}
