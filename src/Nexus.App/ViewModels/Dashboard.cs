using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.App.Interop;

namespace Nexus.App.ViewModels;

public sealed class Dashboard : ObservableObject
{
    public const int Limit = 60;
    private readonly Queue<SystemSample> recent = new();
    private SystemSample? current;
    public SystemSample? Current => current;
    public IEnumerable<SystemSample> Recent => recent;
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
    public static string Rate(double? value) => value is >= 0 ? Format(value.Value) + "/s" : Missing;
    private static string Format(double value)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        int i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return $"{value:0.#} {units[i]}";
    }

    public void Update(SystemSample? sample, string? problem)
    {
        Problem = problem;
        if (sample is not null)
        {
            current = sample;
            // History never retains process names, addresses or drive inventories.
            recent.Enqueue(sample with { Processes = [], Networks = [], Drives = [] });
            if (recent.Count > Limit) recent.Dequeue();
        }
        OnPropertyChanged(string.Empty);
    }
}
