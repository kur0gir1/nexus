using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class AudioView : UserControl
{
    public AudioViewModel Model { get; } = new();

    public AudioView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            await Model.RefreshAsync();
            var savedId = AppState.Current.Data.SelectedAudioEndpoint;
            if (!string.IsNullOrEmpty(savedId))
            {
                var match = Model.Endpoints.FirstOrDefault(ep => ep.Id == savedId);
                if (match != null) Devices.SelectedItem = match;
            }
        };
        Unloaded += (_, _) => Model.Stop();
    }

    private async void DeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        Details.Visibility = Devices.SelectedItem is null ? Visibility.Collapsed : Visibility.Visible;
        if (Devices.SelectedItem is not AudioEndpoint endpoint) return;
        if (!ReferenceEquals(endpoint, Model.Selected)) Model.Select(endpoint);
        _ = AppState.Current.UpdateAsync(s => s with { SelectedAudioEndpoint = endpoint.Id });
        if (endpoint.Volume.HasValue) Level.Value = Math.Round(endpoint.Volume.Value);
        Mute.IsChecked = endpoint.Muted;
        Editor.EndpointName = endpoint.Name;
        Editor.RefreshEngineStatus();
        await Editor.Model.LoadAsync(endpoint.PresetKey);
    }

    private async void Apply(object sender, RoutedEventArgs e)
    {
        if (Model.Selected is not { HasControls: true } endpoint) return;
        double percent = Level.Value;
        bool muted = Mute.IsChecked == true;
        var dialog = new ContentDialog
        {
            Title = "Change device volume?",
            Content = $"{endpoint.Name} will be {(muted ? "muted" : "unmuted")} at {percent:0}% across Windows.",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            PrimaryButtonText = "Update",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || !IsLoaded) return;
        IsEnabled = false;
        try { await Model.ApplyAsync(endpoint, percent, muted); }
        finally { IsEnabled = true; }
    }
}
