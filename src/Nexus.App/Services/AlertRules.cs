using System.Text.Json.Serialization;
using Nexus.App.Models;

namespace Nexus.App.Services;

public enum ActivityTrigger { Connected, Disconnected, LowBattery, GameStarted, GameStopped, OnBattery, PluggedIn }
public enum PowerCondition { Always, PluggedIn, OnBattery }
public enum RuleAction { NotifyOnly, PowerBalanced, PowerHighPerformance, BrightnessLow, BrightnessHigh }

public sealed record AlertRule(bool Enabled, PowerCondition Condition, RuleAction Action = RuleAction.NotifyOnly);

public sealed class AlertRules
{
    public bool Enabled { get; set; }
    public Dictionary<ActivityTrigger, AlertRule> Entries { get; init; } = new();
    private readonly Dictionary<ActivityTrigger, string> results = [];
    private readonly Dictionary<string, bool> connected = [];
    private readonly Dictionary<string, long> lowBattery = [];
    private readonly HashSet<string> recovered = [];
    private bool? onAc;
    private bool delivering;

    public bool Valid() => Entries is not null && Entries.All(entry =>
        Enum.IsDefined(entry.Key) && entry.Value is not null &&
        Enum.IsDefined(entry.Value.Condition) && Enum.IsDefined(entry.Value.Action) &&
        Compatible(entry.Key, entry.Value.Condition));

    public static string ActionLabel(RuleAction action) => action switch
    {
        RuleAction.NotifyOnly => "Show alert only",
        RuleAction.PowerBalanced => "Alert + Balanced power plan",
        RuleAction.PowerHighPerformance => "Alert + High performance plan",
        RuleAction.BrightnessLow => "Alert + Dim internal display (35%)",
        RuleAction.BrightnessHigh => "Alert + Bright internal display (80%)",
        _ => "Show alert only"
    };

    [JsonIgnore]
    public Action<RuleAction, ActivityTrigger>? ActionRunner { get; set; }

    public static bool Compatible(ActivityTrigger trigger, PowerCondition condition) =>
        !(trigger == ActivityTrigger.OnBattery && condition == PowerCondition.PluggedIn ||
          trigger == ActivityTrigger.PluggedIn && condition == PowerCondition.OnBattery);

    public static string Label(ActivityTrigger trigger) => trigger switch
    {
        ActivityTrigger.Connected => "Device connects",
        ActivityTrigger.Disconnected => "Device disconnects",
        ActivityTrigger.LowBattery => "Device battery is low",
        ActivityTrigger.GameStarted => "Tracked game starts",
        ActivityTrigger.GameStopped => "Tracked game stops",
        ActivityTrigger.OnBattery => "Switched to battery",
        ActivityTrigger.PluggedIn => "Switched to AC power",
        _ => throw new ArgumentOutOfRangeException(nameof(trigger))
    };

    public string Result(ActivityTrigger trigger) =>
        results.GetValueOrDefault(trigger, "No activity this session");

    public void Power(bool? next, Action<string> notify)
    {
        var previous = onAc;
        onAc = next;
        if (previous == null || next == null || previous == next) return;
        var trigger = next.Value ? ActivityTrigger.PluggedIn : ActivityTrigger.OnBattery;
        Dispatch(trigger, Label(trigger), notify);
    }

    public void Devices(IEnumerable<Peripheral> inventory, int threshold, bool deviceAlerts, long tick, Action<string> notify)
    {
        var ids = new HashSet<string>();
        foreach (var device in inventory.Take(256))
        {
            ids.Add(device.Id);
            if (device.Connected is not bool live) continue;
            if (connected.TryGetValue(device.Id, out bool previous) && previous != live)
            {
                var trigger = live ? ActivityTrigger.Connected : ActivityTrigger.Disconnected;
                Dispatch(trigger, $"{device.Name} {(live ? "connected" : "disconnected")}", notify);
            }
            connected[device.Id] = live;
            if (!live || device.State != BatteryState.Available || threshold is < 5 or > 50) continue;
            var lowest = device.Levels.Where(x => BatteryLevel.Valid(x.Percent)).MinBy(x => x.Percent);
            if (lowest == null) continue;
            if (lowest.Percent >= threshold + 5) recovered.Add(device.Id);
            if (lowest.Percent > threshold) continue;
            if (lowBattery.TryGetValue(device.Id, out var last) &&
                (!recovered.Contains(device.Id) || tick - last < 1_800_000)) continue;
            lowBattery[device.Id] = tick;
            recovered.Remove(device.Id);
            Dispatch(ActivityTrigger.LowBattery, $"{device.Name} · {lowest.Label}", notify, deviceAlerts);
        }
        foreach (var id in connected.Keys.Where(id => !ids.Contains(id)).ToArray())
        {
            connected.Remove(id);
            lowBattery.Remove(id);
            recovered.Remove(id);
        }
    }

    public void Game(string name, bool started, Action<string> notify)
    {
        var trigger = started ? ActivityTrigger.GameStarted : ActivityTrigger.GameStopped;
        Dispatch(trigger, $"{name} {(started ? "started" : "stopped")}", notify);
    }

    private void Dispatch(ActivityTrigger trigger, string message, Action<string> notify, bool alreadyHandled = false)
    {
        if (delivering || !Enabled || !Entries.TryGetValue(trigger, out var rule) || !rule.Enabled) return;
        string result;
        if (alreadyHandled) result = "Handled by Devices alerts";
        else if (rule.Condition != PowerCondition.Always && onAc == null)
            result = "Skipped · power source unavailable";
        else if ((rule.Condition == PowerCondition.PluggedIn && onAc == false) ||
                 (rule.Condition == PowerCondition.OnBattery && onAc == true))
            result = "Skipped · power condition unmet";
        else
        {
            delivering = true;
            try
            {
                notify(message);
                if (rule.Action != RuleAction.NotifyOnly)
                    ActionRunner?.Invoke(rule.Action, trigger);
                result = rule.Action == RuleAction.NotifyOnly ? "Alert shown" : $"Alert + {ActionLabel(rule.Action)}";
                AppLog.Current.Write("Automation", $"{Label(trigger)}: {message} ({result})");
            }
            catch (Exception) { result = "Couldn’t run rule action"; }
            finally { delivering = false; }
        }
        results[trigger] = $"{DateTimeOffset.UtcNow.LocalDateTime:T}  ·  {result}";
    }
}
