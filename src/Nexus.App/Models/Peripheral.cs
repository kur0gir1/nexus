namespace Nexus.App.Models;

public enum BatteryState { Available, Unsupported, Disconnected, Denied, NeedsAccess, Error, Stale, UnknownConnection, Asleep }

public sealed record BatteryLevel(string Component, int Percent, DateTimeOffset ObservedAt, string Provider, bool Charging = false)
{
    public static bool Valid(int percent) => percent is >= 0 and <= 100;
    public string Label => Charging ? $"{Component} {Percent}% · Charging" : $"{Component} {Percent}%";
    public string Detail => $"{Label}  ·  {ObservedAt.LocalDateTime:g}  ·  {Provider}";
}

public sealed record Peripheral(string Id, string Name, string Kind, string Transport, bool? Connected,
    BatteryState State, BatteryLevel[] Levels)
{
    public bool IsHid => Id.StartsWith("hid-", StringComparison.OrdinalIgnoreCase);

    public string Connection => State == BatteryState.Asleep ? "Asleep" : Connected switch
    {
        true => "Connected", false => "Disconnected", _ => "Connection unknown"
    };

    public string Description => $"{Connection}  ·  {Kind}  ·  {Transport}";

    public string BatteryText => State switch
    {
        BatteryState.Available => string.Join(Environment.NewLine, Levels.Select(x => x.Detail)),
        BatteryState.Asleep => "Asleep · receiver connected",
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
        int asleep = devices.Count(x => x.State == BatteryState.Asleep);
        int unknown = devices.Count(x => x.Connected == null);
        var parts = new List<string> { $"{connected.Length} connected" };
        if (asleep > 0) parts.Add($"{asleep} asleep");
        if (unknown > 0) parts.Add($"{unknown} unknown");
        var levels = connected.Where(x => x.Levels.Length > 0 && x.State == BatteryState.Available)
            .Select(x => $"{x.Name} {string.Join(", ", x.Levels.Select(l => l.Label))}");
        var asleepNames = devices.Where(x => x.State == BatteryState.Asleep).Select(x => $"{x.Name} Asleep");
        return string.Join("  ·  ", new[] { string.Join(", ", parts) }.Concat(levels).Concat(asleepNames));
    }
}
