using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class OverviewView : UserControl
{
    public OverviewView(Dashboard dashboard)
    {
        InitializeComponent();
        DataContext = dashboard;
        dashboard.PropertyChanged += (_, _) => { if (IsLoaded) Render(dashboard); };
        Loaded += (_, _) => Render(dashboard);
    }

    public void EnableDevices(Action open)
    {
        Devices.Visibility = Visibility.Visible;
        Devices.Click += (_, _) => open();
    }

    public void UpdateDevices(string summary) => DeviceSummary.Text = summary;

    private void Adapt(object sender, SizeChangedEventArgs args)
    {
        bool narrow = args.NewSize.Width < 540;
        Grid.SetColumn(MemoryCard, narrow ? 0 : 1);
        Grid.SetRow(MemoryCard, narrow ? 1 : 0);
        Metrics.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Metrics.RowSpacing = narrow ? 12 : 0;
    }

    private void Render(Dashboard model)
    {
        var data = model.Current;
        Problem.Text = model.Problem ?? string.Join(" · ", data?.Errors ?? []);
        Problem.Visibility = string.IsNullOrEmpty(Problem.Text) ? Visibility.Collapsed : Visibility.Visible;
        MemoryLevel.Text = data == null ? "—" : Dashboard.Percent(Dashboard.MemoryPercent(data));
        CpuLine.Show("CPU usage", model.History(s => s.CpuPercent));
        MemoryLine.Show("Physical memory usage", model.History(Dashboard.MemoryPercent));
        if (data == null) return;
        var gpu = data.Gpus.OrderByDescending(g => g.UsagePercent).FirstOrDefault();
        var net = data.Networks.OrderByDescending(n => n.SendBytesPerSecond + n.ReceiveBytesPerSecond).FirstOrDefault();
        var disk = data.Drives.FirstOrDefault();
        Graphics.Text = gpu == null ? "" : $"GPU    {gpu.Name}   ·   {Dashboard.Percent(gpu.UsagePercent)}";
        Network.Text = net == null ? "" : $"{net.Name}    ↓ {Dashboard.Rate(net.ReceiveBytesPerSecond)}    ↑ {Dashboard.Rate(net.SendBytesPerSecond)}";
        Storage.Text = disk == null ? "" : $"{disk.Mount}    {Dashboard.Size(disk.FreeBytes)} free of {Dashboard.Size(disk.TotalBytes)}";
        Activity.Visibility = gpu == null && net == null && disk == null ? Visibility.Collapsed : Visibility.Visible;
    }
}
