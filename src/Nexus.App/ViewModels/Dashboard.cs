using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.App.Interop;

namespace Nexus.App.ViewModels;

public sealed class Dashboard : ObservableObject
{
    public const int Limit = 301;
    private readonly Queue<(SystemSample Sample, bool Break)> recent = new();
    private bool interrupted;
    private SystemSample? current;
    public SystemSample? Current => current;
    public NetworkSample? BusiestAdapter => Current?.Networks
        .OrderByDescending(n => n.ReceiveBytesPerSecond.HasValue || n.SendBytesPerSecond.HasValue)
        .ThenByDescending(n => (n.ReceiveBytesPerSecond ?? 0) + (n.SendBytesPerSecond ?? 0))
        .ThenByDescending(n => n.State == "Connected").FirstOrDefault();
    public IEnumerable<SystemSample> Recent => recent.Select(r => r.Sample);
    public ReadingSeries History(Func<SystemSample, double?> metric, int minutes = 1, ReadingUnit unit = ReadingUnit.Percent)
    {
        var end = current?.ObservedAt ?? DateTimeOffset.UnixEpoch;
        var span = TimeSpan.FromMinutes(minutes);
        return new ReadingSeries(recent.Where(r => r.Sample.ObservedAt >= end - span)
            .Select(r => new Reading(r.Sample.ObservedAt, metric(r.Sample), r.Break)), unit, end, span);
    }

    public ReadingSeries GpuUsage(string? name, int minutes = 1) =>
        History(s => s.Gpus.FirstOrDefault(g => g.Name == name)?.UsagePercent, minutes);

    public ReadingSeries Traffic(string? name, bool send, int minutes = 1) => History(s =>
    {
        var adapter = s.Networks.FirstOrDefault(n => n.Name == name);
        return send ? adapter?.SendBytesPerSecond : adapter?.ReceiveBytesPerSecond;
    }, minutes, ReadingUnit.Rate);
    public string? Problem { get; private set; }
    public string Updated => Current is null ? "Waiting for data" :
        $"{(Problem == null ? "Updated" : "Stale")}  {Current.ObservedAt.ToLocalTime():T}";
    public string Cpu => Current?.CpuPercent is double cpu ? Percent(cpu) :
        Current?.Errors.Any(s => s.Contains("CPU")) == true || Problem != null ? Missing : "Initializing…";
    public string Memory => Current is { UsedBytes: ulong used, TotalBytes: ulong total }
        ? $"{Size(used)} of {Size(total)}" : Missing;
    public string Uptime => Current?.UptimeSeconds is ulong value
        ? $"{value / 86400}d  {value / 3600 % 24}h  {value / 60 % 60}m" : Missing;
    public string Power => Current?.Power is { BatteryPercent: int level } p ?
        $"{level}%  ·  {(p.Charging == true ? "Charging" : p.OnAc == true ? "Plugged in" : p.OnAc == false ? "On battery" : "Source unknown")}" : Missing;
    public const string Missing = "Unavailable";
    public static double? MemoryPercent(SystemSample sample) =>
        sample.TotalBytes > 0 ? 100d * sample.UsedBytes / sample.TotalBytes : null;
    public static string Percent(double? p) => p is >= 0 and <= 100 ? $"{p:0.#}%" : Missing;
    public static string Size(ulong? bytes) => bytes == null ? Missing : Format(bytes.Value);
    public static string Rate(double? value) => value is >= 0 and < double.PositiveInfinity ? Format(value.Value) + "/s" : Missing;
    private static string Format(double value)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        int i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return $"{value:0.#} {units[i]}";
    }

    public void Update(SystemSample? sample, string? problem, int intervalSeconds = 1)
    {
        Problem = problem;
        if (sample is not null)
        {
            if (current != null && sample.ObservedAt <= current.ObservedAt) recent.Clear();
            bool gap = interrupted || current != null &&
                (sample.ObservedAt - current.ObservedAt).TotalSeconds > intervalSeconds * 1.75;
            current = sample;
            while (recent.TryPeek(out var first) && (recent.Count >= Limit ||
                sample.ObservedAt - first.Sample.ObservedAt > TimeSpan.FromMinutes(5))) recent.Dequeue();
            // Keep rates, never addresses, process names or drive inventories.
            recent.Enqueue((sample with { Processes = [], Drives = [], Errors = [],
                Networks = sample.Networks.Select(n => n with { Addresses = [] }).ToArray() }, gap));
        }
        interrupted = sample == null || problem != null;
        OnPropertyChanged(string.Empty);
    }
}
