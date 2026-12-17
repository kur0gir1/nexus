using System.Runtime.InteropServices;
using System.Text;
using Windows.Devices.Power;
using Windows.System.Power;

namespace Nexus.App.Services;

public record PowerPlan(Guid Id, string Name);

public record BatteryInfo(string Charge, string Source, string Capacity)
{
    public static string FormatCapacity(int? value, bool includeZero = false) =>
        value > 0 || (value == 0 && includeZero) ? $"{value:N0} mWh" : "Unavailable";

    internal static BatteryInfo Read()
    {
        var supply = PowerManager.PowerSupplyStatus switch
        {
            PowerSupplyStatus.Adequate => "Plugged in",
            PowerSupplyStatus.Inadequate => "Insufficient AC power",
            PowerSupplyStatus.NotPresent => "AC disconnected",
            _ => "AC status unavailable"
        };
        var report = Battery.AggregateBattery.GetReport();
        if (report.Status == BatteryStatus.NotPresent) return new("No battery detected", supply, "");
        var state = report.Status switch
        {
            BatteryStatus.Charging => "Charging",
            BatteryStatus.Discharging => "Discharging",
            BatteryStatus.Idle => "Idle",
            _ => "State unavailable"
        };
        var remaining = PowerManager.RemainingChargePercent;
        var capacity = $"Remaining   {FormatCapacity(report.RemainingCapacityInMilliwattHours, true)}\n" +
            $"Full charge   {FormatCapacity(report.FullChargeCapacityInMilliwattHours)}\n" +
            $"Design          {FormatCapacity(report.DesignCapacityInMilliwattHours)}";
        return new(remaining is >= 0 and <= 100 ? $"{remaining}%" : "Charge unavailable",
            $"{supply}  ·  {state}", capacity);
    }
}

internal static class PowerProvider
{
    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(nint root, out nint pointer);
    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint pointer);
    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(nint root, nint scheme, nint group, uint accessor,
        uint index, out Guid result, ref uint size);
    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(nint root, in Guid scheme, nint group,
        nint setting, [Out] byte[] buffer, ref uint size);
    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);

    private static Guid Current()
    {
        if (PowerGetActiveScheme(0, out var ptr) != 0 || ptr == 0) return Guid.Empty;
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { LocalFree(ptr); }
    }

    public static (PowerPlan? Active, PowerPlan[] Alternatives) ReadPlans()
    {
        var active = Current();
        var plans = new List<PowerPlan>();
        for (uint i = 0; i < 128; i++)
        {
            uint size = 16;
            const uint accessScheme = 16;
            if (PowerEnumerate(0, 0, 0, accessScheme, i, out var id, ref size) != 0) break;
            var buffer = new byte[2048];
            size = (uint)buffer.Length;
            if (PowerReadFriendlyName(0, id, 0, 0, buffer, ref size) == 0 && size > 2)
                plans.Add(new(id, Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0')));
        }
        return (plans.Find(p => p.Id == active), plans.Where(p => p.Id != active).ToArray());
    }

    public static string Activate(Guid expected, Guid target)
    {
        var (active, alternatives) = ReadPlans();
        if (active?.Id != expected || !alternatives.Any(p => p.Id == target))
            return "Available plans changed. Review the current plan and try again.";
        return PowerSetActiveScheme(0, target) switch
        {
            0 when Current() == target => "Windows confirmed the new power plan.",
            5 => "Windows denied permission to switch plans.",
            _ => "Windows could not confirm the new plan. Check Windows power settings."
        };
    }
}
