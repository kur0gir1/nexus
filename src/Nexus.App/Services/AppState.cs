using System.Text.Json;

namespace Nexus.App.Services;

public sealed record WindowStateData(string? LastPage, int Width, int Height, int? X, int? Y,
    bool Maximized, string? SelectedGpu, string? SelectedAudioEndpoint, bool TaskbarBatteries = true);

public sealed class AppState(LocalStore store)
{
    public static AppState Current { get; } = new(LocalStore.Current);
    private const string Key = "ui_state.v1";
    private WindowStateData data = new("Overview", 1140, 790, null, null, false, null, null, true);
    private Task save = Task.CompletedTask;

    public WindowStateData Data => data;

    public async Task LoadAsync()
    {
        try
        {
            if (await store.ReadAsync(Key) is not string json) return;
            var loaded = JsonSerializer.Deserialize<WindowStateData>(json);
            if (loaded != null && loaded.Width is >= 640 and <= 7680 && loaded.Height is >= 480 and <= 4320)
                data = loaded;
        }
        catch { /* Keep defaults on corrupt state */ }
    }

    public Task UpdateAsync(Func<WindowStateData, WindowStateData> mutate)
    {
        data = mutate(data);
        return save = WriteSafeAsync(data);
    }

    private async Task WriteSafeAsync(WindowStateData snapshot)
    {
        try { await store.WriteAsync(Key, JsonSerializer.Serialize(snapshot)); }
        catch { }
    }

    public async Task FlushAsync()
    {
        try { await save; }
        catch { }
    }
}
