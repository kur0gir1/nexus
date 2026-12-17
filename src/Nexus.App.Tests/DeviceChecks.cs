using Nexus.App.Models;
using Nexus.App.Services;

namespace Nexus.App.Tests;

public static class DeviceChecks
{
    private static void Check(bool passed, string label)
    {
        if (!passed) throw new InvalidOperationException("Device check failed: " + label);
    }

    public static async Task RunAsync()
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

        var ryOnline = new byte[65];
        ryOnline[2] = 0x45;
        ryOnline[5] = 0x01;
        Check(UsbHidProvider.ParseRongYuanBattery(ryOnline) == (true, 69, false), "RongYuan online battery");
        ryOnline[3] = 0x01;
        Check(UsbHidProvider.ParseRongYuanBattery(ryOnline) == (true, 69, true), "RongYuan charging battery");
        var ryOffline = new byte[65];
        ryOffline[2] = 0x45;
        Check(UsbHidProvider.ParseRongYuanBattery(ryOffline) == (false, null, false), "RongYuan offline must not report live percent");
        var ryInvalid = new byte[65];
        ryInvalid[2] = 150;
        ryInvalid[5] = 1;
        Check(UsbHidProvider.ParseRongYuanBattery(ryInvalid) == (null, null, false), "RongYuan out-of-range percent");

        var asleepDev = new Peripheral("hid-1", "Akko Mouse", "Mouse", "2.4 GHz USB", false, BatteryState.Asleep, []);
        Check(asleepDev.IsHid && asleepDev.Connection == "Asleep" && TrayService.FormatDeviceTip(asleepDev).Contains("Asleep"), "Asleep device state and taskbar tooltip");
        var chargingDev = new Peripheral("hid-2", "Akko KB", "Keyboard", "2.4 GHz USB", true, BatteryState.Available,
            [new("Battery", 81, now, "2.4 GHz HID", Charging: true)]);
        Check(TrayService.FormatDeviceTip(chargingDev).Contains("81% · Charging"), "Charging taskbar tooltip");
        var ordered = TaskbarBatteryStrip.SelectDisplayDevices([asleepDev, chargingDev]);
        Check(ordered.Length == 2 && ordered[0].Kind == "Keyboard" && ordered[1].Kind == "Mouse", "Keyboard before Mouse on taskbar strip");
        Check(TaskbarBatteryStrip.GlyphForKind("Keyboard") == "\uE765" && TaskbarBatteryStrip.GlyphForKind("Mouse") == "\uE962", "Fluent icons for Keyboard and Mouse");

        var ycOnline = new byte[64];
        ycOnline[0] = 0x04; ycOnline[3] = 0x1A; ycOnline[4] = 0x06; ycOnline[8] = 0x51; ycOnline[9] = 0x00;
        Check(UsbHidProvider.ParseYinchenBattery(ycOnline) == (true, 81, false), "Yinchen online battery");
        ycOnline[9] = 0x01;
        Check(UsbHidProvider.ParseYinchenBattery(ycOnline) == (true, 81, true), "Yinchen charging state");
        var ycSleep = new byte[64];
        ycSleep[0] = 0x04; ycSleep[3] = 0x1A; ycSleep[4] = 0x06;
        Check(UsbHidProvider.ParseYinchenBattery(ycSleep) == (false, null, false), "Yinchen asleep must not report 0%");
        Check(UsbHidProvider.ParseYinchenBattery(new byte[64]) == (null, null, false), "Yinchen header validation");

        Check(UsbHidProvider.IsWirelessProduct("Akko 2.4G Wireless Mouse") && !UsbHidProvider.IsWirelessProduct("ITE Device"), "wireless product filter");
        Check(UsbHidProvider.InferKind("Akko 2.4G Wireless Mouse", [(0x0001, 0x0006), (0x0001, 0x0002)]) == "Mouse", "mouse kind inference");
        Check(UsbHidProvider.InferKind("Akko 2.4G Wireless Keyboard", [(0x0001, 0x0006), (0x0001, 0x0002)]) == "Keyboard", "keyboard kind inference");
        Check(UsbHidProvider.DeviceKey(0x3151, 0x5006, "") != UsbHidProvider.DeviceKey(0x38EE, 0x000C, "TLSR82XX"), "distinct USB keys");

        var usbDevices = await new UsbHidProvider().ReadAsync(CancellationToken.None);
        foreach (var usb in usbDevices)
        {
            Check(usb.Id.StartsWith("hid-") && usb.Levels.All(l => BatteryLevel.Valid(l.Percent)), "USB reading invariants");
            Console.WriteLine($"USB HID: {usb.Name} ({usb.Kind}, {usb.Transport}) -> {usb.State} {(usb.Levels.Length > 0 ? usb.Levels[0].Label : "")}");
        }
    }
}
