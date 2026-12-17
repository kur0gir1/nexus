using Nexus.App.Services;

namespace Nexus.App.ViewModels;

public sealed class PowerViewModel : HardwareViewModel
{
    public BatteryInfo Battery { get; private set; } = new("Reading battery…", "", "");
    public PowerPlan? Active { get; private set; }
    public string Current => Active?.Name ?? "Current plan unavailable";
    public PowerPlan[] Alternatives { get; private set; } = [];
    public bool CanChange => Active is not null && Alternatives.Length != 0;

    protected override async Task ReadAsync(CancellationToken token)
    {
        var result = await Task.Run(() =>
        {
            BatteryInfo battery;
            try { battery = BatteryInfo.Read(); }
            catch { battery = new("Battery report unavailable", "", ""); }
            try { return (battery, PowerProvider.ReadPlans()); }
            catch { return (battery, ((PowerPlan?)null, Array.Empty<PowerPlan>())); }
        }, token);
        token.ThrowIfCancellationRequested();
        (Battery, (Active, Alternatives)) = result;
        OnPropertyChanged(nameof(Battery));
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Alternatives));
        OnPropertyChanged(nameof(CanChange));
        Status = $"Windows power  ·  Updated {DateTimeOffset.UtcNow.ToLocalTime():T}";
    }

    public async Task ActivateAsync(PowerPlan previous, PowerPlan next)
    {
        Status = "Switching power plan…";
        try
        {
            var message = await Task.Run(() => PowerProvider.Activate(previous.Id, next.Id));
            await RefreshAsync();
            Status = message;
        }
        catch { Status = "Cannot change plans. Check Windows power settings."; }
    }
}
