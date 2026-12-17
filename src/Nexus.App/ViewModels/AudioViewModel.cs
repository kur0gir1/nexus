using Nexus.App.Services;

namespace Nexus.App.ViewModels;

public sealed class AudioViewModel : HardwareViewModel
{
    public AudioEndpoint[] Endpoints { get; private set; } = [];
    public AudioEndpoint? Selected { get; private set; }

    public void Select(AudioEndpoint? selected)
    {
        Selected = selected;
        OnPropertyChanged(nameof(Selected));
    }

    protected override async Task ReadAsync(CancellationToken token)
    {
        var (endpoints, incomplete) = await Task.Run(() => AudioProvider.Read(token), token);
        token.ThrowIfCancellationRequested();
        var id = Selected?.Id;
        Endpoints = endpoints;
        OnPropertyChanged(nameof(Endpoints));
        Select(endpoints.FirstOrDefault(e => e.Id == id) ?? endpoints.FirstOrDefault(e => e.IsDefault) ?? endpoints.FirstOrDefault());
        Status = incomplete ? "Windows could not report all endpoints. Refresh to retry."
            : endpoints.Length == 0 ? "No active audio endpoints."
            : $"Windows multimedia defaults  ·  Updated {DateTimeOffset.UtcNow.ToLocalTime():T}";
    }

    public async Task ApplyAsync(AudioEndpoint endpoint, double percent, bool muted)
    {
        bool success;
        try { success = await Task.Run(() => AudioProvider.Apply(endpoint, percent, muted)); }
        catch { success = false; }
        await RefreshAsync();
        Status = success ? "Windows confirmed the new volume settings."
            : "The endpoint changed or Windows could not confirm all settings. Review the current values.";
    }
}
