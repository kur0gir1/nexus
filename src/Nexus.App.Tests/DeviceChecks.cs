using Nexus.App.Models;
using Nexus.App.Services;
using Nexus.App.ViewModels;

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
        var historyRow = new DeviceRow(device, "", "", journal.Readings(device.Id), "");
        Check(historyRow.Components.Single().Count() == 1024 &&
            historyRow.History.Split(Environment.NewLine).Length == 12 &&
            historyRow.History.StartsWith(historyRow.Readings[^1].Detail),
            "chart uses retained readings, details show the latest twelve first");
        journal.Clear();
        var cleared = new DeviceRow(device, "", "", journal.Readings(device.Id), "");
        Check(!cleared.Components.Any() && cleared.History == "No readings saved" && journal.Alerts,
            "clear removes charts and preserves preferences");
        journal.Samples = [
            new("a", new("Left", 0, now, "GATT")),
            new("b", new("Left", 77, now, "GATT")),
            new("a", new("Right", 80, now.AddMinutes(-1), "GATT")),
            new("a", new("Left", 100, now.AddMinutes(-45), "GATT", Charging: true)),
            new("a", new("Case", 101, now, "GATT"))
        ];
        journal.Prune(now);
        var saved = new DeviceRow(device, journal.BatteryText(device), "", journal.Readings(device.Id), "");
        var components = saved.Components.ToDictionary(g => g.Key);
        Check(components.Count == 2 && components["Right"].Single().Percent == 80 &&
            components["Left"].Select(r => r.Percent).SequenceEqual([100, 0]) &&
            components["Left"].First().ObservedAt == now.AddMinutes(-45) &&
            saved.History.Contains("Charging") && saved.Battery.Contains("Last saved Left 0%"),
            "separate timestamped battery charts by identity and component, with true zero and cached status");

        var ryOnline = new byte[65];
        ryOnline[2] = 0x45; // keyboard 69%
        ryOnline[3] = 0x52; // mouse 82%
        ryOnline[4] = 0x00; // keyboard online
        ryOnline[5] = 0x01; // mouse offline
        Check(UsbHidProvider.ParseRongYuanBattery(ryOnline, mouseSlot: false) == (true, 69, false), "RongYuan online keyboard battery");
        Check(UsbHidProvider.ParseRongYuanBattery(ryOnline, mouseSlot: true) == (false, null, false), "RongYuan offline mouse slot");
        ryOnline[4] = 0x01; // keyboard asleep/offline
        ryOnline[5] = 0x00; // mouse online
        Check(UsbHidProvider.ParseRongYuanBattery(ryOnline, mouseSlot: false) == (false, null, false), "RongYuan offline keyboard must not report live percent");
        Check(UsbHidProvider.ParseRongYuanBattery(ryOnline, mouseSlot: true) == (true, 82, false), "RongYuan online mouse slot");
        var ryInvalid = new byte[65];
        ryInvalid[2] = 150;
        ryInvalid[4] = 0;
        Check(UsbHidProvider.ParseRongYuanBattery(ryInvalid) == (null, null, false), "RongYuan out-of-range percent");

        var asleepDev = new Peripheral("hid-1", "Akko Mouse", "Mouse", "2.4 GHz USB", false, BatteryState.Asleep, []);
        Check(asleepDev.IsHid && asleepDev.Connection == "Asleep" && TrayService.FormatDeviceTip(asleepDev).Contains("Asleep"), "Asleep device state and taskbar tooltip");
        var chargingDev = new Peripheral("hid-2", "Akko KB", "Keyboard", "2.4 GHz USB", true, BatteryState.Available,
            [new("Battery", 81, now, "2.4 GHz HID", Charging: true)]);
        Check(TrayService.FormatDeviceTip(chargingDev).Contains("81% · Charging"), "Charging taskbar tooltip");
        var cable = chargingDev with { Id = "hid-cable", Name = "Akko Gaming Mouse", Kind = "Mouse" };
        var merged = UsbHidProvider.Reconcile([(0x38EE, 0x000B, cable), (0x38EE, 0x000C, asleepDev),
            (0x3151, 0x5006, chargingDev)]).ToArray();
        Check(merged.Length == 2 && merged.Single(d => d.Kind == "Mouse") is { Id: "hid-1",
            Levels: [{ Charging: true, Percent: 81 }], State: BatteryState.Available },
            "Charging cable replaces sleeping Akko receiver and retains its identity");
        Check(UsbHidProvider.Reconcile([(0x38EE, 0x000B, cable), (0x38EE, 0x000C, asleepDev with
            { Connected = true, State = BatteryState.Available, Levels = cable.Levels })]).Count() == 2,
            "Two active mice are independent");
        Check(UsbHidProvider.Reconcile([(0x38EE, 0x000B, cable), (0x38EE, 0x000C, asleepDev),
            (0x38EE, 0x000C, asleepDev with { Id = "other" })]).Count() == 3, "Ambiguous pairs stay separate");
        Check(UsbHidProvider.Reconcile([(0x38EE, 0x000B, cable), (0x1111, 0x000C, asleepDev)]).Count() == 2,
            "Never group unrelated devices by name or kind");
        Check(UsbHidProvider.Reconcile([(0x38EE, 0x000C, asleepDev)]).Single() == asleepDev,
            "Unplugging the charging cable restores normal sleep reporting");
        var ordered = TaskbarBatteryStrip.SelectDisplayDevices([asleepDev, chargingDev]);
        Check(ordered.Length == 2 && ordered[0].Kind == "Keyboard" && ordered[1].Kind == "Mouse", "Keyboard before Mouse on taskbar strip");
        StripChecks.Run();
        Check(TaskbarBatteryStrip.RecoverHorizontalWidgetX(-61, 59, 1707, 220, 1400, 2) == 1400, "recover keeps last valid X");
        Check(TaskbarBatteryStrip.RecoverHorizontalWidgetX(-61, 59, 1707, 220, -1, 2) == 1426, "recover estimates tray-left on startup");
        Check(TaskbarBatteryStrip.RecoverHorizontalWidgetX(1240, 80, 1707, 220, 900, 2) == 1240, "recover leaves healthy X untouched");
        Check(TaskbarBatteryStrip.RecoverHorizontalWidgetX(1720, 80, 1707, 220, -1, 2) == 1405, "recover handles right overflow");
        Check(TaskbarBatteryStrip.RecoverHorizontalWidgetX(-50, 120, 100, 0, -1, 2) == 0, "recover clamps when bar narrower than strip");

        var ycReq = UsbHidProvider.BuildYinchenQuery();
        Check(ycReq.Length == 64 && ycReq[0] == 0x04 && ycReq[3] == 0x1A && ycReq[4] == 0x03 && ycReq[7] == 0x55 &&
            ycReq[1] == (byte)((0x1A + 0x03 + 0x55) & 0xFF) && ycReq[2] == 0x00, "Yinchen checksummed query frame");
        var ycOnline = new byte[64];
        ycOnline[0] = 0x04; ycOnline[3] = 0x1A; ycOnline[4] = 0x03; ycOnline[8] = 0x51; ycOnline[9] = 0x00;
        Check(UsbHidProvider.ParseYinchenBattery(ycOnline) == (true, 81, false), "Yinchen online battery");
        ycOnline[9] = 0x01;
        Check(UsbHidProvider.ParseYinchenBattery(ycOnline) == (true, 81, true), "Yinchen charging state");
        var ycSleep = new byte[64];
        ycSleep[0] = 0x04; ycSleep[3] = 0x1A; ycSleep[4] = 0x03;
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
