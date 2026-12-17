using Nexus.App.Models;
using Nexus.App.Services;

namespace Nexus.App.Tests;

public static class DeviceChecks
{
    private static void Check(bool passed, string label)
    {
        if (!passed) throw new InvalidOperationException("Device check failed: " + label);
    }

    public static Task RunAsync()
    {
        Check(BatteryLevel.Valid(0) && BatteryLevel.Valid(100), "percentage endpoints");
        Check(!BatteryLevel.Valid(-1) && !BatteryLevel.Valid(101), "percentage bounds");
        Check(BluetoothProvider.ComponentName(0x010D, null, 3, 1) == "Left", "left earbud");
        Check(BluetoothProvider.ComponentName(0x010E, null, 3, 2) == "Right", "right earbud");
        Check(BluetoothProvider.ComponentName(null, "Charging Case", 3, 3) == "Case", "case");
        Check(BluetoothProvider.ComponentName(null, "main", 3, 4) == "Battery #4", "ambiguous role");

        var now = DateTimeOffset.UtcNow;
        var device = new Peripheral("a", "Pods", "Headset", "Bluetooth", false, BatteryState.Disconnected, []);
        var ble = device with { Transport = "Bluetooth LE", Connected = true, State = BatteryState.Available,
            Levels = [new("Left", 0, now, "GATT")] };
        var rows = new[] { device, ble, device with { Id = "b" } }.GroupBy(x => x.Id).Select(Peripheral.Combine).ToArray();
        Check(rows.Length == 2 && rows[0].Connected == true, "merge by identity only");
        Check(Peripheral.Summary(rows).Contains("1 connected") && Peripheral.Summary(rows).Contains("Left 0%"),
            "zero displayed");
        Check(!device.BatteryText.Contains('%') && !(ble with { State = BatteryState.Stale }).BatteryText.Contains('%'),
            "no live battery for disconnected or stale device");

        var journal = new BatteryJournal { Alerts = true, Threshold = 20 };
        int Observe(int minutes, int percent)
        {
            var time = now.AddMinutes(minutes);
            var reading = ble with { Levels = [new("Left", percent, time, "GATT")] };
            return journal.Observe([reading], time).Count;
        }
        Check(Observe(0, 20) == 1 && Observe(1, 20) == 0, "one threshold alert");
        Check(journal.BatteryText(device).Contains("Last saved Left 20%") &&
            journal.BatteryText(device).Contains(now.LocalDateTime.ToString("g")), "timestamped stale reading");
        Check(journal.Samples.Count == 1, "deduplicate unchanged samples");
        Check(Observe(2, 23) == 0 && Observe(40, 19) == 0, "ignore fluctuations");
        Check(Observe(41, 25) == 0 && Observe(42, 19) == 1, "recovery re-arms");
        Check(Observe(43, 30) == 0 && Observe(44, 0) == 0, "cooldown");
        Check(Observe(73, 0) == 1, "persistent low after cooldown");
        journal.Prune(now.AddDays(8));
        Check(journal.Seen.Count + journal.Samples.Count + journal.Latches.Count == 0, "retention");
        for (int i = 0; i < 1030; i++) Observe(i, i % 100);
        Check(journal.Samples.Count == 1024, "bounded history");
        journal.Clear();
        Check(journal.Samples.Count == 0 && journal.Alerts, "clear preserves preferences");
        return Task.CompletedTask;
    }
}
