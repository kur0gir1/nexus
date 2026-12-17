using Nexus.App.Interop;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Tests;

public static class DashboardChecks
{
    public static async Task RunAsync()
    {
        var dashboard = new Dashboard();
        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i <= Dashboard.Limit; i++)
            dashboard.Update(new SystemSample(now.AddSeconds(i), i, 2048, 1024, 86461,
                [], [new(42, "Example", 0, 1024)], [], [], null, []), null);
        if (dashboard.Recent.Count() != Dashboard.Limit || dashboard.Recent.First().CpuPercent != 1 ||
            dashboard.Recent.Any(s => s.Processes.Length != 0) || dashboard.Uptime != "1d  0h  1m" ||
            Dashboard.MemoryPercent(dashboard.Current!) != 50 ||
            Dashboard.Percent(null) == Dashboard.Percent(0) || Dashboard.Size(1024) != "1 KiB")
            throw new Exception("Dashboard retention or units");
        if (dashboard.FindProcesses("EXAMP").Length != 1 || dashboard.FindProcesses("42").Length != 1 ||
            dashboard.FindProcesses("absent").Length != 0) throw new Exception("Search");
        dashboard.Update(null, "Offline");
        if (!dashboard.Updated.StartsWith("Stale") || dashboard.Current?.CpuPercent != Dashboard.Limit)
            throw new Exception("Failed samples must preserve the last observation");
        Console.WriteLine("PASS dashboard bounds, stale samples, units and process search");
        var local = await Diagnostics.CheckAsync("localhost", false, default);
        var ping = await Diagnostics.CheckAsync("127.0.0.1", true, default);
        if (!(local.Contains("127.0.0.1") || local.Contains("::1")) || !ping.Contains("ms round trip") ||
            !((await Diagnostics.CheckAsync("a/b", true, default)).Contains("single host")))
            throw new Exception("Loopback diagnostics");
        Console.WriteLine("PASS local DNS resolution, loopback ping and invalid destination");
    }
}
