namespace Nexus.App.Models;

public enum BatteryState { Available, Unsupported, Disconnected, Denied, NeedsAccess, Error, Stale, UnknownConnection }

public sealed record BatteryLevel(string Component, int Percent, DateTimeOffset ObservedAt, string Provider)
{
    public static bool Valid(int percent) => percent is >= 0 and <= 100;
    public string Label => $"{Component} {Percent}%";
    public string Detail => $"{Label}  ·  {ObservedAt.LocalDateTime:g}  ·  {Provider}";
}

public sealed record Peripheral(string Id, string Name, string Kind, string Transport, bool? Connected,
    BatteryState State, BatteryLevel[] Levels)
{
    public string Connection => Connected switch
    {
        true => "Connected", false => "Disconnected", _ => "Connection unknown"
    };

    public string Description => $"{Connection}  ·  {Kind}  ·  {Transport}";

    public string BatteryText => State switch
    {
        BatteryState.Available => string.Join(Environment.NewLine, Levels.Select(x => x.Detail)),
        BatteryState.Unsupported => "Battery reporting unsupported",
        BatteryState.Disconnected => "No live reading",
        BatteryState.NeedsAccess => "Refresh to request battery access",
        BatteryState.Denied => "Battery access denied by Windows",
        BatteryState.UnknownConnection => "Waiting for connection status",
        BatteryState.Stale => "Device status is stale",
        _ => "Could not read the battery"
    };

    public static Peripheral Combine(IGrouping<string, Peripheral> group)
    {
        // Windows can expose both radio protocols for a single device container.
        var best = group.OrderByDescending(x => x.Connected == true)
            .ThenByDescending(x => x.Levels.Any(l => l.Provider == "GATT"))
            .ThenByDescending(x => x.Levels.Length)
            .ThenByDescending(x => x.State != BatteryState.Unsupported).First();
        return best with
        {
            Transport = string.Join(" + ", group.Select(x => x.Transport).Distinct()),
            Kind = group.Select(x => x.Kind).FirstOrDefault(k => k != "Peripheral") ?? best.Kind
        };
    }

    public static string Summary(IReadOnlyList<Peripheral> devices)
    {
        var connected = devices.Where(x => x.Connected == true).ToArray();
        int unknown = devices.Count(x => x.Connected == null);
        string count = unknown == 0 ? $"{connected.Length} connected" :
            $"{connected.Length} connected, {unknown} unknown";
        var levels = connected.Where(x => x.Levels.Length > 0 && x.State == BatteryState.Available)
            .Select(x => $"{x.Name} {string.Join(", ", x.Levels.Select(l => l.Label))}");
        return string.Join("  ·  ", new[] { count }.Concat(levels));
    }
}
