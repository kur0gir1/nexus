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
        Loaded += (_, _) => Render();
        Unloaded += (_, _) => active?.Cancel();
        dashboard.PropertyChanged += (_, _) => { if (IsLoaded) Render(); };

        void Render()
        {
            var rows = (dashboard.Current?.Networks ?? []).Select(n => new AdapterRow(
                $"{n.Name}  ·  {n.State}",
                n.Addresses.Length == 0 ? "No local address" : string.Join(", ", n.Addresses),
                $"Receive   {Dashboard.Rate(n.ReceiveBytesPerSecond)}      Send   {Dashboard.Rate(n.SendBytesPerSecond)}")).ToArray();
            Adapters.ItemsSource = rows;
            Empty.Visibility = rows.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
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
