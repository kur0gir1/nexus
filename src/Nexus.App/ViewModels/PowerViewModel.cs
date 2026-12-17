using Nexus.App.Services;

namespace Nexus.App.ViewModels;

public sealed class PowerViewModel : HardwareViewModel
{
    public BatteryInfo Battery { get; private set; } = new("Reading battery…", "", "");
    public PowerPlan? Active { get; private set; }
    public string Current => Active?.Name ?? "Current plan unavailable";
    public PowerPlan[] Alternatives { get; private set; } = [];
    public bool CanChange => Active is not null && Alternatives.Length != 0;
    public LenovoPowerInfo Lenovo { get; private set; } = LenovoPowerInfo.Unsupported;
    public bool HasLenovo => Lenovo.Supported;
    public bool CanChangeThermal => Lenovo.Supported && Lenovo.CanControlThermal;
    public LenovoThermalMode[] ThermalModes => LenovoPowerProvider.SafeModes;

    protected override async Task ReadAsync(CancellationToken token)
    {
        var result = await Task.Run(() =>
        {
            BatteryInfo battery;
            try { battery = BatteryInfo.Read(); }
            catch { battery = new("Battery report unavailable", "", ""); }
            (PowerPlan?, PowerPlan[]) plans;
            try { plans = PowerProvider.ReadPlans(); }
            catch { plans = (null, Array.Empty<PowerPlan>()); }
            LenovoPowerInfo lenovo;
            try { lenovo = LenovoPowerProvider.Read(); }
            catch { lenovo = LenovoPowerInfo.Unsupported; }
            return (battery, plans, lenovo);
        }, token);
        token.ThrowIfCancellationRequested();
        (Battery, (Active, Alternatives), Lenovo) = result;
        OnPropertyChanged(nameof(Battery));
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Alternatives));
        OnPropertyChanged(nameof(CanChange));
        OnPropertyChanged(nameof(Lenovo));
        OnPropertyChanged(nameof(HasLenovo));
        OnPropertyChanged(nameof(CanChangeThermal));
        Status = $"Windows power  ·  Updated {DateTimeOffset.UtcNow.ToLocalTime():T}";
    }

    public async Task ActivateAsync(PowerPlan previous, PowerPlan next)
    {
        Status = "Switching power plan…";
        try
        {
            var message = await Task.Run(() => PowerProvider.Activate(previous.Id, next.Id));
            AppLog.Current.Write("Power", message);
            await RefreshAsync();
            Status = message;
        }
        catch { Status = "Cannot change plans. Check Windows power settings."; }
    }

    public async Task SetThermalModeAsync(LenovoThermalMode mode)
    {
        Status = $"Switching Lenovo thermal mode to {mode.Name}…";
        var (ok, message) = await Task.Run(() => LenovoPowerProvider.SetThermalMode(mode.Code));
        if (ok) await RefreshAsync();
        Status = message;
    }
}
