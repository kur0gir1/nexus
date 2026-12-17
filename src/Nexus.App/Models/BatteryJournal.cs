namespace Nexus.App.Models;

public sealed record BatterySample(string DeviceId, BatteryLevel Reading);
public sealed record AlertLatch(DateTimeOffset LastAlert, bool Armed);

public sealed class BatteryJournal
{
    public bool Alerts { get; set; }
    public int Threshold { get; set; } = 20;
    public int RetentionDays { get; set; } = 7;
    public List<BatterySample> Samples { get; set; } = [];
    public Dictionary<string, DateTimeOffset> Seen { get; set; } = [];
    public Dictionary<string, AlertLatch> Latches { get; set; } = [];

    public void Prune(DateTimeOffset now)
    {
        if (RetentionDays is not (1 or 7 or 30)) RetentionDays = 7;
        Threshold = Math.Clamp(Threshold / 5, 1, 10) * 5;
        var cutoff = now.AddDays(-RetentionDays);
        Samples = Samples.Where(s => s?.Reading is { } r && BatteryLevel.Valid(r.Percent)
                && r.ObservedAt >= cutoff && r.ObservedAt <= now)
            .TakeLast(1024).ToList();
        Seen = Seen.Where(x => x.Value >= cutoff && x.Value <= now)
            .OrderByDescending(x => x.Value).Take(128).ToDictionary();
        Latches = Latches.Where(x => x.Value?.LastAlert >= cutoff && x.Value.LastAlert <= now)
            .OrderByDescending(x => x.Value.LastAlert).Take(256).ToDictionary();
    }

    public void Clear()
    {
        Seen.Clear();
        Samples.Clear();
        Latches.Clear();
    }

    public List<string> Observe(IEnumerable<Peripheral> devices, DateTimeOffset now)
    {
        var messages = new List<string>();
        foreach (var device in devices.Where(d => d.Connected == true))
        {
            Seen[device.Id] = now;
            if (device.State != BatteryState.Available) continue;
            foreach (var level in device.Levels.Where(l => BatteryLevel.Valid(l.Percent)))
            {
                var previous = Samples.LastOrDefault(x => x.DeviceId == device.Id
                    && x.Reading.Component == level.Component)?.Reading;
                if (previous?.Percent != level.Percent || now - previous.ObservedAt >= TimeSpan.FromHours(1))
                    Samples.Add(new(device.Id, level));

                if (!Alerts) continue;
                string key = device.Id + "/" + level.Component;
                Latches.TryGetValue(key, out var latch);
                if (level.Percent >= Threshold + 5 && latch != null)
                    Latches[key] = latch with { Armed = true };
                if (level.Percent <= Threshold && (latch == null ||
                    latch.Armed && now - latch.LastAlert >= TimeSpan.FromMinutes(30)))
                {
                    Latches[key] = new(now, false);
                    messages.Add($"{device.Name} · {level.Label}");
                }
            }
        }
        Prune(now);
        return messages;
    }

    public string History(string id)
    {
        var history = Samples.Where(x => x.DeviceId == id).Select(x => x.Reading.Detail)
            .TakeLast(12).Reverse();
        return history.Any() ? string.Join(Environment.NewLine, history) : "No readings saved";
    }

    public string BatteryText(Peripheral device)
    {
        if (device.State == BatteryState.Available) return device.BatteryText;
        var previous = Samples.LastOrDefault(s => s.DeviceId == device.Id)?.Reading;
        return previous == null ? device.BatteryText :
            $"{device.BatteryText}  ·  Last saved {previous.Detail}";
    }
}
