using Nexus.App.Models;
using Nexus.App.Services;

namespace Nexus.App.Tests;

public static class RuleChecks
{
    public static void Run()
    {
        GameScannerChecks.Run();
        if (TrackedGame.ValidDuration(-1) || TrackedGame.ValidDuration(long.MaxValue) ||
            !TrackedGame.ValidDuration(0)) throw new Exception("Invalid duration validation.");

        var game = new TrackedGame { Name = "example.exe", Identity = "synthetic" };
        if (game.Observe(false, 0) || !game.Observe(true, 1_000) || game.Observe(true, 4_000) ||
            game.Observe(true, 50_000) || game.Observe(null, 52_000) || game.Observe(true, 53_000) ||
            !game.Observe(false, 54_000) || game.Milliseconds != 3_000)
            throw new Exception("Session edge or missing observation accounting failed.");

        var rules = new AlertRules();
        foreach (var trigger in Enum.GetValues<ActivityTrigger>())
            rules.Entries[trigger] = new(true, PowerCondition.Always);
        var restored = System.Text.Json.JsonSerializer.Deserialize<AlertRules>(System.Text.Json.JsonSerializer.Serialize(rules));
        if (restored is null || !restored.Valid() || restored.Enabled || restored.Entries.Count != rules.Entries.Count)
            throw new Exception("Rules failed to round-trip.");
        if (!rules.Valid() || AlertRules.Compatible(ActivityTrigger.OnBattery, PowerCondition.PluggedIn))
            throw new Exception("Power condition validation failed.");
        int sent = 0;
        void Alert(string _)
        {
            sent++;
            rules.Game(game.Name, true, Alert);
        }
        rules.Power(true, Alert);
        rules.Power(false, Alert);
        if (sent != 0) throw new Exception("Disabled automation sent an alert.");
        rules.Enabled = true;
        rules.Power(true, Alert);
        rules.Power(true, Alert);
        rules.Entries[ActivityTrigger.GameStarted] = new(true, PowerCondition.OnBattery);
        rules.Game(game.Name, true, Alert);
        rules.Game(game.Name, false, Alert);
        if (sent != 2) throw new Exception("Repeated, recursive or mismatched alerts.");

        void Device(bool live, int level, long tick, bool handled = false) =>
            rules.Devices([new Peripheral("test", "Test", "Mouse", "BLE", live, BatteryState.Available,
                [new BatteryLevel("Main", level, DateTimeOffset.UnixEpoch, "fixture")])], 20, handled, tick, Alert);
        Device(false, 50, 0);
        Device(true, 0, 100);
        Device(true, 20, 200);
        Device(true, 25, 300);
        Device(true, 15, 400);
        Device(true, 15, 1_810_000);
        Device(true, 25, 1_820_000);
        Device(true, 10, 4_000_000, true);
        if (sent != 5) throw new Exception("Device transitions, hysteresis or suppression failed.");
        rules.Entries[ActivityTrigger.Disconnected] = new(false, PowerCondition.Always);
        Device(false, 50, 4_100_000);
        if (sent != 5) throw new Exception("Disabled device rule fired.");
        int ran = 0;
        rules.ActionRunner = (_, _) => ran++;
        var withRunnerJson = System.Text.Json.JsonSerializer.Serialize(rules);
        if (string.IsNullOrEmpty(withRunnerJson)) throw new Exception("Rules with ActionRunner failed to serialize.");
        rules.Entries[ActivityTrigger.PluggedIn] = new(true, PowerCondition.Always, RuleAction.PowerHighPerformance);
        rules.Power(false, Alert);
        rules.Power(true, Alert);
        if (ran != 1) throw new Exception("Rule action did not execute.");
    }
}
