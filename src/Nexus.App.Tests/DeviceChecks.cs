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
        return Task.CompletedTask;
    }
}
