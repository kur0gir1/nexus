using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class PresetEditor : UserControl
{
    public PresetViewModel Model { get; } = new();

    public PresetEditor() => InitializeComponent();

    private void PresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Presets.SelectedItem is EqPreset preset) Model.Edit(preset);
    }

    private void NewPreset(object sender, RoutedEventArgs e)
    {
        Presets.SelectedIndex = -1;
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
