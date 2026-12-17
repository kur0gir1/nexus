using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class PresetEditor : UserControl
{
    public PresetViewModel Model { get; } = new();
    public string? EndpointName { get; set; }

    public PresetEditor()
    {
        InitializeComponent();
        BuiltInPicker.ItemsSource = AudioEnhancementService.BuiltInPresets;
        Loaded += (_, _) => RefreshEngineStatus();
    }

    public void RefreshEngineStatus()
    {
        bool installed = AudioEnhancementService.IsEngineInstalled();
        bool active = installed && AudioEnhancementService.IsNexusActive();
        ApplyLiveButton.IsEnabled = installed;
        RestoreApoButton.IsEnabled = installed;
        EngineStatus.Text = !installed
            ? "Equalizer APO engine not detected. Install it (winget install JonasThedering.EqualizerAPO) to enable real-time system-wide Windows Audio Enhancement."
            : active
                ? "Windows Audio Enhancement: Active via Equalizer APO (live DSP processing enabled)."
                : "Equalizer APO engine detected. Click 'Apply live to Windows Audio' to switch system-wide EQ control to NEXUS.";
        var peace = AudioEnhancementService.ListPeacePresets();
        PeacePicker.ItemsSource = peace;
        PeacePicker.IsEnabled = peace.Length > 0;
    }

    private void PresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Presets.SelectedItem is EqPreset preset) Model.Edit(preset);
    }

    private void BuiltInChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BuiltInPicker.SelectedItem is EqPreset preset)
        {
            Presets.SelectedIndex = -1;
            Model.Edit(preset);
        }
    }

    private void PeaceImportChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PeacePicker.SelectedItem is not PeacePresetItem item) return;
        try
        {
            var imported = AudioEnhancementService.ParsePeacePreset(item.Name, File.ReadAllText(item.FilePath));
            if (imported != null)
            {
                Presets.SelectedIndex = -1;
                Model.Edit(imported);
                EngineStatus.Text = $"Loaded Peace preset \"{imported.Name}\" ({imported.Bands.Length} bands). Click 'Apply live to Windows Audio' or 'Save preset'.";
            }
            else EngineStatus.Text = $"Could not parse bands from {item.Name}.peace.";
        }
        catch { EngineStatus.Text = $"Could not read {item.Name}.peace."; }
    }

    private void NewPreset(object sender, RoutedEventArgs e)
    {
        Presets.SelectedIndex = -1;
        BuiltInPicker.SelectedIndex = -1;
        Model.Edit(null);
    }

    private void AddBand(object sender, RoutedEventArgs e)
    {
        if (Model.Bands.Count < 12) Model.Bands.Add(new());
    }

    private void RemoveBand(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EqBand band }) Model.Bands.Remove(band);
    }

    private EqPreset CurrentDraft() => new(
        string.IsNullOrWhiteSpace(Model.Name) ? "Custom EQ" : Model.Name.Trim(),
        Model.Preamp,
        Model.Bands.Select(b => b with { }).ToArray());

    private async void ApplyLive(object sender, RoutedEventArgs e)
    {
        var draft = CurrentDraft();
        bool all = AllDevicesToggle.IsOn;
        bool antiClip = AntiClipToggle.IsOn;
        bool bypass = BypassToggle.IsOn;
        var (_, message) = await Task.Run(() => AudioEnhancementService.ApplyLive(EndpointName, draft, all, antiClip, bypass));
        EngineStatus.Text = message;
    }

    private async void BypassChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || !AudioEnhancementService.IsNexusActive()) return;
        var draft = CurrentDraft();
        bool all = AllDevicesToggle.IsOn;
        bool antiClip = AntiClipToggle.IsOn;
        bool bypass = BypassToggle.IsOn;
        var (_, message) = await Task.Run(() => AudioEnhancementService.ApplyLive(EndpointName, draft, all, antiClip, bypass));
        EngineStatus.Text = message;
    }

    private async void RestoreApo(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Restore previous Windows Audio Enhancement config?",
            Content = "This restores Equalizer APO's original config.txt (such as Peace GUI) and stops NEXUS from managing live EQ.",
            PrimaryButtonText = "Restore",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var (_, message) = await Task.Run(() => AudioEnhancementService.RestoreOriginalConfig());
        EngineStatus.Text = message;
    }

    private async void OpenSoundSettings(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound"));

    private async Task<bool> ConfirmAsync(string action)
    {
        var dialog = new ContentDialog
        {
            Title = $"{action} “{Model.Existing?.Name}”?",
            Content = "This changes the saved preset for the selected endpoint on this PC.",
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary && IsLoaded;
    }

    private async void SavePreset(object sender, RoutedEventArgs e)
    {
        if (Model.Existing == null || await ConfirmAsync("Replace")) await Model.SaveAsync(false);
    }

    private async void DeletePreset(object sender, RoutedEventArgs e)
    {
        if (Model.Existing == null || await ConfirmAsync("Delete")) await Model.SaveAsync(true);
    }
}
