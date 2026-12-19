using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed record AdapterRow(string Title, string Addresses, string Rates);

public sealed partial class NetworkView : UserControl
{
    private CancellationTokenSource? active;

    public NetworkView(Dashboard dashboard)
    {
        InitializeComponent();
        string[] names = [];
        Metrics.SizeChanged += (_, args) => ReadingCard.Arrange(Metrics, args.NewSize.Width);
        WindowSize.SelectionChanged += (_, _) => Plot();
        Adapter.SelectionChanged += (_, _) => Plot();
        Loaded += (_, _) => Render();
        Unloaded += (_, _) => active?.Cancel();
        dashboard.PropertyChanged += (_, _) => { if (IsLoaded) Render(); };

        void Render()
        {
            var current = dashboard.Current?.Networks.Select(n => n.Name).ToArray() ?? [];
            if (!names.SequenceEqual(current))
            {
                string? selected = Adapter.SelectedItem as string;
                names = current;
                Adapter.ItemsSource = names;
                Adapter.SelectedItem = selected != null && names.Contains(selected) ? selected : dashboard.BusiestAdapter?.Name;
            }
            Adapter.IsEnabled = names.Length > 0;
            Plot();
            var rows = (dashboard.Current?.Networks ?? []).Select(n => new AdapterRow(
                $"{n.Name}  ·  {n.State}",
                n.Addresses.Length == 0 ? "No local address" : string.Join(", ", n.Addresses),
                $"Receive   {Dashboard.Rate(n.ReceiveBytesPerSecond)}      Send   {Dashboard.Rate(n.SendBytesPerSecond)}")).ToArray();
            Adapters.ItemsSource = rows;
            Empty.Visibility = rows.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        void Plot()
        {
            var name = Adapter.SelectedItem as string;
            var adapter = dashboard.Current?.Networks.FirstOrDefault(n => n.Name == name);
            int minutes = WindowSize.SelectedIndex == 1 ? 5 : 1;
            string state = adapter?.State ?? "No adapter reported";
            Download.Show("Download", "\uE896", Dashboard.Rate(adapter?.ReceiveBytesPerSecond), state,
                dashboard.Traffic(name, false, minutes));
            Upload.Show("Upload", "\uE898", Dashboard.Rate(adapter?.SendBytesPerSecond), state,
                dashboard.Traffic(name, true, minutes));
        }
    }

    private async void Check(object sender, RoutedEventArgs args)
    {
        if (active != null) return;
        active = new CancellationTokenSource();
        Dns.IsEnabled = Ping.IsEnabled = Discover.IsEnabled = Host.IsEnabled = false;
        CancelDiscover.IsEnabled = true;
        Status.Text = "Checking…";
        try { Status.Text = await Diagnostics.CheckAsync(Host.Text, ReferenceEquals(sender, Ping), active.Token); }
        catch (Exception) { Status.Text = "Network diagnostic unavailable."; }
        finally
        {
            active.Dispose();
            active = null;
            Dns.IsEnabled = Ping.IsEnabled = Discover.IsEnabled = Host.IsEnabled = true;
            CancelDiscover.IsEnabled = false;
        }
    }

    private async void DiscoverLocal(object sender, RoutedEventArgs args)
    {
        if (active != null) return;
        active = new CancellationTokenSource();
        Dns.IsEnabled = Ping.IsEnabled = Discover.IsEnabled = Host.IsEnabled = false;
        CancelDiscover.IsEnabled = true;
        Status.Text = "Scanning local subnet (bounded to 8 seconds)…";
        try { Status.Text = await Diagnostics.DiscoverLocalAsync(active.Token); }
        catch (Exception) { Status.Text = "Local discovery unavailable."; }
        finally
        {
            active.Dispose();
            active = null;
            Dns.IsEnabled = Ping.IsEnabled = Discover.IsEnabled = Host.IsEnabled = true;
            CancelDiscover.IsEnabled = false;
        }
    }

    private void CancelCheck(object sender, RoutedEventArgs args) => active?.Cancel();
}
