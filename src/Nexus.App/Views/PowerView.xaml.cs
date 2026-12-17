using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class PowerView : UserControl
{
    public PowerViewModel Model { get; } = new();

    public PowerView()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Model.RefreshAsync();
        Unloaded += (_, _) => Model.Stop();
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SwitchPlan.IsEnabled = Plans.SelectedItem is PowerPlan;

    private async void ChangePlan(object sender, RoutedEventArgs e)
    {
        if (Plans.SelectedItem is not PowerPlan next || Model.Active is not PowerPlan current) return;
        var dialog = new ContentDialog
        {
            Title = "Change Windows power plan?",
            Content = $"Switch from {current.Name} to {next.Name}? This affects performance and battery life across Windows until the plan changes again.",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            PrimaryButtonText = "Change plan",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || !IsLoaded) return;
        IsEnabled = false;
        try { await Model.ActivateAsync(current, next); }
        finally { IsEnabled = true; }
    }

    private void ThermalSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ApplyThermal.IsEnabled = ThermalPicker.SelectedItem is LenovoThermalMode;

    private async void ApplyThermalMode(object sender, RoutedEventArgs e)
    {
        if (ThermalPicker.SelectedItem is not LenovoThermalMode mode) return;
        var dialog = new ContentDialog
        {
            Title = $"Switch Lenovo thermal mode to {mode.Name}?",
            Content = $"Apply {mode.Name} via Lenovo WMI? This adjusts fan curves and system power limits.",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            PrimaryButtonText = "Apply mode",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || !IsLoaded) return;
        IsEnabled = false;
        try { await Model.SetThermalModeAsync(mode); }
        finally { IsEnabled = true; }
    }
}
