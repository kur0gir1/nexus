using Nexus.App.Interop;

namespace Nexus.App.Tests;

public static class EngineChecks
{
    public static void Run()
    {
        using var engine = new NativeEngine();
        var first = engine.Sample();
        if (first.CpuPercent != null || first.TotalBytes is null or 0 || first.UsedBytes is null ||
            first.UsedBytes > first.TotalBytes || first.UptimeSeconds is null)
            throw new Exception("Unexpected initial CPU, memory or uptime.");
        Thread.Sleep(350);
        var next = engine.Sample();
        if (next.CpuPercent is not (>= 0 and <= 100) || next.UptimeSeconds < first.UptimeSeconds)
            throw new Exception("Invalid CPU delta or uptime.");
        if (!next.Processes.Any(p => p.Pid == Environment.ProcessId) ||
            next.Processes.Any(p => p.CpuPercent is < 0 or > 100) ||
            next.Drives.Any(d => d.FreeBytes > d.TotalBytes) ||
            next.Networks.Any(n => n.SendBytesPerSecond < 0 || n.ReceiveBytesPerSecond < 0))
            throw new Exception("Process, drive or network invariant failed.");
        foreach (var gpu in next.Gpus)
        {
            if (gpu.UsagePercent is < 0 or > 100)
                throw new Exception("Invalid GPU usage.");
            Console.WriteLine($"{gpu.Provider}: {gpu.Name}, usage {gpu.UsagePercent:F1}%, temp {(gpu.TemperatureC is double tc ? $"{tc:F0}C" : "n/a")}, dedicated {gpu.UsedBytes}/{gpu.TotalBytes}, shared {gpu.SharedBytes} bytes.");
        }
        Console.WriteLine($"Native inventory: {next.Processes.Length} processes, {next.Networks.Length} adapters, {next.Drives.Length} drives, {next.Gpus.Length} GPUs, battery {next.Power?.BatteryPercent}.");
        Console.WriteLine($"Engine sample: CPU {next.CpuPercent:F1}%, RAM {next.UsedBytes}/{next.TotalBytes} bytes, uptime {next.UptimeSeconds}s.");
        if (first.ObservedAt.Offset != TimeSpan.Zero || first.ObservedAt.Year < 2020)
            throw new Exception("Expected UTC observation time.");
        engine.Dispose();
        engine.Dispose();
        try
        {
            engine.Sample();
            throw new Exception("Disposed engine accepted a request.");
        }
        catch (ObjectDisposedException) { }
        using var reopened = new NativeEngine();
        reopened.Sample();
    }
}
