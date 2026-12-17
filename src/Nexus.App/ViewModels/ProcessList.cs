using Nexus.App.Interop;

namespace Nexus.App.ViewModels;

public sealed record ProcessRow(string Name, string Pid, string Cpu, string Memory);

public static class ProcessList
{
    public static ProcessRow[] FindProcesses(this Dashboard model, string search) =>
        (model.Current?.Processes ?? []).Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            || p.Pid.ToString().Contains(search, StringComparison.Ordinal))
            .Select(p => new ProcessRow(p.Name, p.Pid.ToString(), Dashboard.Percent(p.CpuPercent),
                Dashboard.Size(p.MemoryBytes))).ToArray();
}
