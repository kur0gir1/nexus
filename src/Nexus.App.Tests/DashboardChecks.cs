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
            dashboard.Update(new SystemSample(now.AddSeconds(i), i % 100, 2048, 1024, 86461,
                [], [new(42, "Example", 0, 1024)], [], [], null, []), null);
        if (dashboard.Recent.Count() != Dashboard.Limit || dashboard.Recent.First().CpuPercent != 1 ||
            dashboard.Recent.Any(s => s.Processes.Length != 0) || dashboard.Uptime != "1d  0h  1m" ||
            Dashboard.MemoryPercent(dashboard.Current!) != 50 ||
            Dashboard.Percent(null) == Dashboard.Percent(0) || Dashboard.Size(1024) != "1 KiB")
            throw new Exception("Dashboard retention or units");
        if (dashboard.FindProcesses("EXAMP").Length != 1 || dashboard.FindProcesses("42").Length != 1 ||
            dashboard.FindProcesses("absent").Length != 0) throw new Exception("Search");
        dashboard.Update(null, "Offline");
        if (!dashboard.Updated.StartsWith("Stale") || dashboard.Current?.CpuPercent != Dashboard.Limit % 100)
            throw new Exception("Failed samples must preserve the last observation");
        CheckGraphs(dashboard);
        Console.WriteLine("PASS dashboard bounds, stale samples, units and process search");
        var local = await Diagnostics.CheckAsync("localhost", false, default);
        var ping = await Diagnostics.CheckAsync("127.0.0.1", true, default);
        if (!(local.Contains("127.0.0.1") || local.Contains("::1")) || !ping.Contains("ms round trip") ||
            !((await Diagnostics.CheckAsync("a/b", true, default)).Contains("single host")))
            throw new Exception("Loopback diagnostics");
        Console.WriteLine("PASS local DNS resolution, loopback ping and invalid destination");
    }

    private static void CheckGraphs(Dashboard model)
    {
        if (model.History(s => s.CpuPercent).Points.Length != 61 ||
            model.History(s => s.CpuPercent, 5).Points.Length != 301)
            throw new Exception("Wrong rolling time window");
        var sample = model.Current!;
        var start = sample.ObservedAt.AddSeconds(1);
        model.Update(sample with { ObservedAt = start, Networks = [new("LAN", "Up", ["private"], 0, 4097)] }, null);
        model.Update(sample with { ObservedAt = start.AddSeconds(10), Networks = [new("Wi-Fi", "Up", [], 22, 333)] }, null);
        var tx = model.Traffic("LAN", true);
        if (!tx.Points[^2].BreakBefore || !tx.Points[^1].BreakBefore || tx.Points[^1].Value != null ||
            tx.Ceiling != 8192 || tx.Average != 4097 || model.Traffic("LAN", false).Minimum != 0 ||
            model.Recent.Any(s => s.Networks.Any(n => n.Addresses.Length > 0)))
            throw new Exception("Gaps, adapter identity, bounds or privacy");
        var series = new ReadingSeries([new(start, 0), new(start.AddSeconds(10), 100),
            new(start.AddSeconds(12), double.NaN), new(start.AddSeconds(13), 101), new(start.AddSeconds(40), null)],
            ReadingUnit.Percent, start.AddMinutes(1), TimeSpan.FromMinutes(1));
        if (series.Average != 50 || series.Maximum != 100 || series.Minimum != 0 ||
            series.Nearest(0.16) != 1 || series.Fraction(start.AddSeconds(40)) != 2d / 3 ||
            series.Points.Skip(2).Any(p => p.Value != null))
            throw new Exception("Graph values, statistics or elapsed time");
        var cell = ReadingSeries.Battery([(start.AddHours(2), 20), (start, 50)]);
        if (!cell.Points[1].BreakBefore || cell.Points[0].Value != 50 || ReadingSeries.Battery([]).HasValues)
            throw new Exception("Battery timeline");
        model.Update(sample with { ObservedAt = start.AddHours(1) }, null);
        if (model.Recent.Count() != 1) throw new Exception("Old observations retained across suspend");
        Console.WriteLine("PASS graph windows, gaps, axes, statistics, adapter identity and UTC inspection");
    }
}
