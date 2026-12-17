using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.App.Services;

namespace Nexus.App.ViewModels;

public sealed record EqBand
{
    public int Filter { get; set; }
    public double Frequency { get; set; } = 1000;
    public double Gain { get; set; }
    public double Q { get; set; } = 1;
    public bool IsValid() => Filter is >= 0 and <= 2 && Frequency is >= 20 and <= 20000
        && Gain is >= -24 and <= 24 && Q is >= 0.1 and <= 20;
}

public sealed record EqPreset(string Name, double Preamp, EqBand[] Bands)
{
    public bool IsValid() => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 48 &&
        Preamp is >= -24 and <= 24 && Bands is { Length: >= 1 and <= 12 } && Bands.All(b => b?.IsValid() == true);
}

public sealed class PresetViewModel : ObservableObject
{
    private string? key;
    private int generation;
    private string status = "";
    private bool ready;
    private string name = "";
    private double preamp;
    public EqPreset[] Saved { get; private set; } = [];
    public ObservableCollection<EqBand> Bands { get; } = [];
    public string Name { get => name; set => SetProperty(ref name, value); }
    public double Preamp { get => preamp; set => SetProperty(ref preamp, value); }
    public string Status { get => status; private set => SetProperty(ref status, value); }
    public bool Ready { get => ready; private set => SetProperty(ref ready, value); }

    public void Edit(EqPreset? preset)
    {
        Name = preset?.Name ?? "";
        Preamp = preset?.Preamp ?? 0;
        Bands.Clear();
        foreach (var band in preset?.Bands ?? [new EqBand()]) Bands.Add(band with { });
        Status = "";
    }

    public async Task LoadAsync(string endpointKey)
    {
        int request = ++generation;
        Ready = false;
        key = endpointKey;
        Saved = [];
        OnPropertyChanged(nameof(Saved));
        Edit(null);
        Status = "Reading local presets…";
        try
        {
            var json = await LocalStore.Current.ReadAsync(endpointKey);
            if (request != generation) return;
            var saved = JsonSerializer.Deserialize<EqPreset[]>(json ?? "[]");
            if (saved == null || saved.Length > 32 || saved.Any(p => p?.IsValid() != true))
                throw new InvalidDataException();
            Saved = saved;
            OnPropertyChanged(nameof(Saved));
            Status = saved.Length == 0 ? "No presets saved for this device." : "";
            Ready = true;
        }
        catch
        {
            if (request == generation) Status = "Could not load presets. Refresh to retry.";
        }
    }

    public EqPreset? Existing => Saved.FirstOrDefault(p => p.Name.Equals(Name.Trim(), StringComparison.OrdinalIgnoreCase));

    public async Task SaveAsync(bool delete)
    {
        if (!Ready || key == null) return;
        var existing = Existing;
        var draft = new EqPreset(Name.Trim(), Preamp, Bands.Select(b => b with { }).ToArray());
        if (delete && existing == null)
        {
            Status = "Choose an existing preset to delete.";
            return;
        }
        if (!delete && !draft.IsValid())
        {
            Status = "Enter a name, preamp and 1 to 12 valid filter bands.";
            return;
        }
        var next = Saved.Where(p => p != existing).ToList();
        if (!delete) next.Add(draft);
        if (next.Count > 32)
        {
            Status = "Only 32 presets per device are supported.";
            return;
        }
        int request = generation;
        Ready = false;
        try
        {
            await LocalStore.Current.WriteAsync(key, JsonSerializer.Serialize(next));
            if (request != generation) return;
            Saved = next.ToArray();
            OnPropertyChanged(nameof(Saved));
            if (delete) Edit(null);
            Status = delete ? "Preset deleted." : "Preset saved on this PC.";
        }
        catch
        {
            if (request == generation) Status = "Could not update local presets. Try again.";
        }
        finally
        {
            if (request == generation) Ready = true;
        }
    }
}
