using Nexus.App.Models;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;
using Nexus.App.Interop;

namespace Nexus.App.Services;

public sealed class TrackedGame
{
    public required string Name { get; init; }
    public string? Title { get; init; }
    public string? Source { get; init; }
    public required string Identity { get; init; }
    public long Milliseconds { get; set; }
    public string? PowerPlanId { get; set; }
    [JsonIgnore] public bool? Active { get; private set; }
    private long last;
    public static bool ValidDuration(long milliseconds) =>
        milliseconds >= 0 && milliseconds <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond;


    public static string Key(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));

    public bool Observe(bool? running, long tick)
    {
        bool changed = Active.HasValue && running.HasValue && Active != running;
        // Count only consecutive positive observations. Ignore time asleep or without a provider.
        long elapsed = tick - last;
        if (Active == true && running == true && elapsed is > 0 and <= 35_000)
            Milliseconds = Math.Min(TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond, Milliseconds + elapsed);
        Active = running;
        last = tick;
        return changed;
    }
}

// All UI state lives on the dispatcher. Candidate process path checks are serial, read-only and off-thread.
public sealed partial class ActivityMonitor
{
    public static ActivityMonitor Current { get; } = new();
    private const string StorageKey = "activity.v1";
    private const int Limit = 32;
    private sealed class State
    {
        public List<TrackedGame> Games { get; init; } = [];
        public AlertRules Rules { get; init; } = new();
    }

    private State state = new();
    public AlertRules Rules => state.Rules;

    public void EnableRules(bool enabled)
    {
        if (!Ready) return;
        Rules.Enabled = enabled;
        Save();
    }

    public void UpdateRule(ActivityTrigger trigger, AlertRule rule)
    {
        if (!Ready || !Enum.IsDefined(trigger) || !Enum.IsDefined(rule.Condition) ||
            !AlertRules.Compatible(trigger, rule.Condition)) return;
        Rules.Entries[trigger] = rule;
        Save();
    }

    public void ObserveDevices(IEnumerable<Peripheral> devices, int threshold, bool deviceAlerts = false)
    {
        if (!Ready) return;
        Rules.Devices(devices, threshold, deviceAlerts, Environment.TickCount64, alert!);
        Changed?.Invoke();
    }

    public IReadOnlyList<TrackedGame> Games => state.Games;
    public event Action? Changed;
    private Action<string>? alert;
    public bool Ready { get; private set; }
    private Task sampling = Task.CompletedTask;
    private Task saving = Task.CompletedTask;
    private bool dirty;
    private long lastSave;
    private Guid? savedGamePlan;
    private string? activeProfileGameId;

    public async Task StartAsync(Action<string> notify)
    {
        alert = notify;
        try
        {
            if (await LocalStore.Current.ReadAsync(StorageKey) is string json)
                state = JsonSerializer.Deserialize<State>(json) ?? new();
            if (state.Rules is null || !state.Rules.Valid() || state.Games is null || state.Games.Count > Limit ||
                state.Games.Any(g => g is null || string.IsNullOrEmpty(g.Name) || g.Identity?.Length != 64 || !TrackedGame.ValidDuration(g.Milliseconds)))
                throw new InvalidDataException();
            Ready = true;
            Rules.ActionRunner = RunRuleAction;
        }
        catch (Exception)
        {
            state = new();
            notify("Couldn’t read saved games and rules. Monitoring is disabled.");
        }
        Changed?.Invoke();
    }

    public string? Register(string path, string? title = null, string? source = null)
    {
        if (!Ready) return "Monitoring is unavailable.";
        if (Games.Count >= Limit) return $"Remove a game before adding more than {Limit}.";
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            return "Choose a local executable file.";
        var game = new TrackedGame { Name = Path.GetFileName(path), Identity = TrackedGame.Key(path), Title = title, Source = source };
        if (Games.Any(g => g.Identity == game.Identity)) return "This game is already registered.";
        state.Games.Add(game);
        Save();
        Changed?.Invoke();
        return null;
    }

    public void Remove(TrackedGame game)
    {
        if (!Ready || !state.Games.Remove(game)) return;
        if (activeProfileGameId == game.Identity) RestoreGameProfile();
        Save();
        Changed?.Invoke();
    }

    public void SetGamePowerPlan(TrackedGame game, string? planId)
    {
        if (!Ready || !state.Games.Contains(game)) return;
        game.PowerPlanId = Guid.TryParse(planId, out var g) ? g.ToString("D") : null;
        Save();
        Changed?.Invoke();
    }

    private void ApplyGameProfile(TrackedGame game)
    {
        if (string.IsNullOrEmpty(game.PowerPlanId) || !Guid.TryParse(game.PowerPlanId, out var target)) return;
        if (activeProfileGameId != null) return;
        _ = Task.Run(() =>
        {
            try
            {
                var (active, _) = PowerProvider.ReadPlans();
                if (active == null || active.Id == target) return;
                PowerProvider.Activate(active.Id, target);
                savedGamePlan = active.Id;
                activeProfileGameId = game.Identity;
                AppLog.Current.Write("Gaming", $"Applied power plan profile for {game.Name}");
            }
            catch { /* Never crash monitoring on profile switch */ }
        });
    }

    private void RestoreGameProfile()
    {
        if (savedGamePlan is not Guid prev) return;
        savedGamePlan = null;
        activeProfileGameId = null;
        _ = Task.Run(() =>
        {
            try
            {
                var (active, _) = PowerProvider.ReadPlans();
                if (active != null && active.Id != prev)
                {
                    PowerProvider.Activate(active.Id, prev);
                    AppLog.Current.Write("Gaming", "Restored prior Windows power plan after game exit");
                }
            }
            catch { }
        });
    }

    private static void RunRuleAction(RuleAction action, ActivityTrigger trigger)
    {
        _ = Task.Run(() =>
        {
            try
            {
                switch (action)
                {
                    case RuleAction.PowerBalanced:
                    case RuleAction.PowerHighPerformance:
                        var (active, others) = PowerProvider.ReadPlans();
                        if (active == null) break;
                        string needle = action == RuleAction.PowerBalanced ? "Balanced" : "High performance";
                        var target = others.FirstOrDefault(p => p.Name.Contains(needle, StringComparison.OrdinalIgnoreCase));
                        if (target != null) PowerProvider.Activate(active.Id, target.Id);
                        break;
                    case RuleAction.BrightnessLow:
                        DisplayProvider.SetBrightness("", "WMI internal", 35);
                        break;
                    case RuleAction.BrightnessHigh:
                        DisplayProvider.SetBrightness("", "WMI internal", 80);
                        break;
                }
            }
            catch { }
        });
    }

    public void Observe(SystemSample? sample)
    {
        if (!Ready) return;
        Rules.Power(sample?.Power?.OnAc, alert!);
        Changed?.Invoke();
        if (Games.Count > 0 && sampling.IsCompleted)
            sampling = SampleGamesAsync(sample?.Processes);
    }

    private async Task SampleGamesAsync(ProcessSample[]? processes)
    {
        var games = Games.ToArray();
        var tick = Environment.TickCount64;
        var matches = await Task.Run(() => games.Select(g => Match(g, processes)).ToArray());
        if (!Ready) return;
        bool save = false;
        for (int i = 0; i < games.Length; i++)
        {
            var game = games[i];
            if (!Games.Contains(game)) continue;
            if (game.Observe(matches[i], tick))
            {
                bool started = game.Active == true;
                Rules.Game(game.Name, started, alert!);
                if (started) ApplyGameProfile(game);
                else if (activeProfileGameId == game.Identity) RestoreGameProfile();
                save = true;
            }
            if (game.Active == true && tick - lastSave >= 60_000) save = true;
        }
        if (save) Save();
        Changed?.Invoke();
    }

    private static bool? Match(TrackedGame game, ProcessSample[]? processes)
    {
        if (processes is null || processes.Length == 0) return null;
        bool unknown = processes.Length >= 4096;
        foreach (var item in processes)
        {
            if (!string.Equals(item.Name, game.Name, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                // PROCESS_QUERY_LIMITED_INFORMATION. Never request write, debug or termination rights.
                using var process = OpenProcess(0x1000, false, item.Pid);
                int length = 32768;
                var path = new StringBuilder(length);
                if (process.IsInvalid || !QueryFullProcessImageName(process, 0, path, ref length))
                {
                    unknown = true;
                    continue;
                }
                if (TrackedGame.Key(path.ToString()) == game.Identity) return true;
            }
            catch (Exception) { unknown = true; }
        }
        return unknown ? null : false;
    }

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder path, ref int size);

    private void Save()
    {
        lastSave = Environment.TickCount64;
        dirty = true;
        if (saving.IsCompleted) saving = PersistAsync();
    }

    private async Task PersistAsync()
    {
        while (dirty)
        {
            dirty = false;
            try { await LocalStore.Current.WriteAsync(StorageKey, JsonSerializer.Serialize(state)); }
            catch (Exception) { alert?.Invoke("Couldn’t save games or rules. Changes may be lost on exit."); }
        }
    }

    public async Task StopAsync()
    {
        if (!Ready) return;
        Ready = false;
        await sampling;
        if (Games.Count > 0) Save();
        await saving;
    }
}
