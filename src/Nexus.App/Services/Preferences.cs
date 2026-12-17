using Microsoft.UI.Xaml;
using System.Text.Json;

namespace Nexus.App.Services;

public sealed class Preferences(LocalStore store)
{
    private record Options(ElementTheme Theme, int RefreshSeconds);
    private Options options = new(ElementTheme.Default, 1);
    public ElementTheme Theme => options.Theme;
    public int RefreshSeconds => options.RefreshSeconds;
    public static readonly int[] Rates = [1, 2, 5, 10];
    private Task save = Task.CompletedTask;

    public async Task LoadAsync()
    {
        if (await store.ReadAsync("appearance") is not string json) return;
        var value = JsonSerializer.Deserialize<Options>(json);
        if (value != null && Enum.IsDefined(value.Theme) && Rates.Contains(value.RefreshSeconds))
            options = value;
    }

    public Task UpdateAsync(ElementTheme theme, int seconds)
    {
        if (!Enum.IsDefined(theme) || !Rates.Contains(seconds)) throw new ArgumentOutOfRangeException();
        options = new(theme, seconds);
        return save = store.WriteAsync("appearance", JsonSerializer.Serialize(options));
    }

    public async Task FlushAsync()
    {
        try { await save; }
        catch (Exception) { /* SettingsView reports write errors. */ }
    }
}
