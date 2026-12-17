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
            : $"Windows desktop modes  ·  Updated {DateTimeOffset.UtcNow.ToLocalTime():T}";
    }
}
