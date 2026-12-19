using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class DevicesView : UserControl
{
    private static readonly int[] RetentionDays = [1, 7, 30];
    private readonly DevicesViewModel Model = new();
    private bool _loaded;

    public DevicesView()
    {
        InitializeComponent();
        for (var value = 5; value <= 50; value += 5) Threshold.Items.Add($"{value}%");
    }

    public string Summary => Model.Summary;
    internal DeviceRow[] Rows => Model.Rows;
    public int AlertThreshold => Model.Journal.Threshold;
    public bool AlertsEnabled => Model.Journal.Alerts;
    public string Status => Model.Status;
    public event Action? Changed { add => Model.Changed += value; remove => Model.Changed -= value; }
    public event Action<string>? LowBattery { add => Model.LowBattery += value; remove => Model.LowBattery -= value; }

    public async Task StartAsync(LocalStore store)
    {
        await Model.StartAsync(store.ReadAsync, store.WriteAsync);
        Alerts.IsOn = Model.Journal.Alerts;
        Threshold.SelectedIndex = Model.Journal.Threshold / 5 - 1;
        Retention.SelectedIndex = Array.IndexOf(RetentionDays, Model.Journal.RetentionDays);
        _loaded = true;
    }

    public Task StopAsync() => Model.StopAsync();
    public Task ClearHistoryAsync() => Model.ClearHistoryAsync();

    private void ReadingsLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is Expander { IsExpanded: true } expander) ShowReadings(expander);
    }

    private void ReadingsExpanding(Expander sender, ExpanderExpandingEventArgs args) => ShowReadings(sender);

    // Build charts only for open cards. Refresh can replace the row while it is expanded.
    private static void ShowReadings(Expander expander)
    {
        if (expander.DataContext is not DeviceRow row || expander.Content is not StackPanel panel ||
            ReferenceEquals(panel.Tag, row)) return;
        panel.Tag = row;
        while (panel.Children.Count > 1) panel.Children.RemoveAt(0);
        int index = 0;
        foreach (var levels in row.Components)
        {
            string label = levels.Key;
            int count = levels.Count();
            panel.Children.Insert(index++, new TextBlock
            {
                Text = $"{label}  ·  {count} saved {(count == 1 ? "reading" : "readings")}",
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                TextWrapping = TextWrapping.Wrap
            });
            var graph = new Trend();
            graph.ShowBattery($"{row.Device.Name} {label}", levels.Select(r => (r.ObservedAt, (double?)r.Percent)));
            panel.Children.Insert(index++, graph);
        }
    }

    private async void Refresh(object sender, RoutedEventArgs args) => await Model.RefreshAsync(true);
    private async void OpenBluetoothSettings(object sender, RoutedEventArgs args)
    {
        AppLog.Current.Write("Devices", "Opened Windows Bluetooth settings");
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:bluetooth"));
    }
    private async void AlertsChanged(object sender, RoutedEventArgs args) => await SavePreferencesAsync();
    private async void PreferenceChanged(object sender, SelectionChangedEventArgs args) => await SavePreferencesAsync();

    private Task SavePreferencesAsync() =>
        _loaded && Threshold.SelectedIndex >= 0 && Retention.SelectedIndex >= 0
            ? Model.ConfigureAsync(Alerts.IsOn, (Threshold.SelectedIndex + 1) * 5, RetentionDays[Retention.SelectedIndex])
            : Task.CompletedTask;

    private async void ConfirmClear(object sender, RoutedEventArgs args)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Clear device history?",
            Content = "This removes stored battery readings, last-seen times and alert cooldowns on this PC. Your preferences stay in place.",
            CloseButtonText = "Cancel",
            PrimaryButtonText = "Clear",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await ClearHistoryAsync();
    }
}
