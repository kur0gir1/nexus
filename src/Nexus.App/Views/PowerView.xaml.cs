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
}
