using Nexus.App.Services;

namespace Nexus.App.ViewModels;

public sealed class DisplayViewModel : HardwareViewModel
{
    private DisplayInfo[] items = [];
    public DisplayInfo[] Screens { get => items; private set => SetProperty(ref items, value); }

    protected override async Task ReadAsync(CancellationToken token)
    {
        var screens = await Task.Run(() => DisplayProvider.Read(token), token);
        token.ThrowIfCancellationRequested();
        Screens = screens;
        Status = screens.Length == 0 ? "Windows reported no active displays."
            : $"Windows displays, brightness and modes  ·  Updated {DateTimeOffset.UtcNow.ToLocalTime():T}";
    }

    public async Task SetBrightnessAsync(DisplayInfo screen, int percent)
    {
        if (!screen.HasBrightness || string.IsNullOrEmpty(screen.BrightnessKind)) return;
        bool ok = await Task.Run(() => DisplayProvider.SetBrightness(screen.DeviceName, screen.BrightnessKind!, percent));
        Status = ok ? $"Set {screen.Name} brightness to {percent}%." : $"Could not adjust brightness on {screen.Name}.";
        if (ok) await RefreshAsync();
    }
}
