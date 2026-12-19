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
        WindowSize.SelectionChanged += (_, _) => Render(dashboard);
    }

    public void EnableDevices(Action open)
    {
        Devices.Visibility = Visibility.Visible;
        Devices.Click += (_, _) => open();
    }

    public void UpdateDevices(string summary) => DeviceSummary.Text = summary;

    private void Adapt(object sender, SizeChangedEventArgs args) => ReadingCard.Arrange(Metrics, args.NewSize.Width);

    private void Render(Dashboard model)
    {
        var data = model.Current;
        Problem.Text = model.Problem ?? string.Join(" · ", data?.Errors ?? []);
        Problem.Visibility = string.IsNullOrEmpty(Problem.Text) ? Visibility.Collapsed : Visibility.Visible;
        int minutes = WindowSize.SelectedIndex == 1 ? 5 : 1;
        CpuCard.Show("CPU", "\uE950", model.Cpu, "Processor utilization", model.History(s => s.CpuPercent, minutes));
        MemoryCard.Show("Memory", "\uE964", data == null ? "—" : Dashboard.Percent(Dashboard.MemoryPercent(data)),
            model.Memory, model.History(Dashboard.MemoryPercent, minutes));
        var gpu = data?.Gpus.OrderByDescending(g => g.UsagePercent).FirstOrDefault();
        var net = model.BusiestAdapter;
        var disk = data?.Drives.FirstOrDefault();
        GpuCard.Show("GPU", "\uE7F4", Dashboard.Percent(gpu?.UsagePercent),
            (gpu?.Name ?? "No adapter reported") + (gpu?.TemperatureC is double t ? $"   ·   {t:0.#} °C" : ""),
            model.GpuUsage(gpu?.Name, minutes));
        DownloadCard.Show("Download", "\uE896", Dashboard.Rate(net?.ReceiveBytesPerSecond),
            net == null ? "No adapter reported" : $"{net.Name}   ·   Upload {Dashboard.Rate(net.SendBytesPerSecond)}",
            model.Traffic(net?.Name, false, minutes));
        Storage.Text = disk == null ? "" : $"{disk.Mount}    {Dashboard.Size(disk.FreeBytes)} free of {Dashboard.Size(disk.TotalBytes)}";
    }
}
