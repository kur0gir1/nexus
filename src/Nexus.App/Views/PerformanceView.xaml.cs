using Microsoft.UI.Xaml.Controls;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class PerformanceView : UserControl
{
    private readonly Dashboard model;
    private string[] adapters = [];

    public PerformanceView(Dashboard dashboard)
    {
        model = dashboard;
        InitializeComponent();
        Loaded += (_, _) => Render();
        dashboard.PropertyChanged += (_, _) => { if (IsLoaded) Render(); };
    }

    private void Render()
    {
        Cpu.Text = $"CPU   {model.Cpu}";
        Memory.Text = $"RAM   {model.Memory}";
        CpuGraph.Show(model.Recent.Select(s => s.CpuPercent));
        RamGraph.Show(model.Recent.Select(Dashboard.MemoryPercent));
        string[] names = model.Current?.Gpus.Select(g => g.Name).ToArray() ?? [];
        if (!names.SequenceEqual(adapters))
        {
            adapters = names;
            Graphics.ItemsSource = names;
            if (names.Length > 0) Graphics.SelectedIndex = 0;
        }
        RenderGpu();
        ShowProcesses();
    }

    private void GraphicsChanged(object sender, SelectionChangedEventArgs args) => RenderGpu();

    private void RenderGpu()
    {
        int i = Graphics.SelectedIndex;
        var gpu = model.Current?.Gpus.ElementAtOrDefault(i);
        Graphics.IsEnabled = gpu != null;
        if (gpu == null)
        {
            Gpu.Text = "GPU readings unavailable";
            GpuGraph.Show([]);
            return;
        }
        string temp = gpu.TemperatureC is double t ? $"{t:0.#} °C" : Dashboard.Missing;
        Gpu.Text = $"{gpu.Provider}   ·   Load {Dashboard.Percent(gpu.UsagePercent)}   ·   Temperature {temp}\nDedicated {Dashboard.Size(gpu.UsedBytes)} of {Dashboard.Size(gpu.TotalBytes)}   ·   Shared {Dashboard.Size(gpu.SharedBytes)}";
        GpuGraph.Show(model.Recent.Select(s => s.Gpus.ElementAtOrDefault(i) is { } item &&
            item.Name == gpu.Name ? item.UsagePercent : null));
    }

    private void Filter(object sender, TextChangedEventArgs args) => ShowProcesses();

    private void ShowProcesses()
    {
        var rows = model.FindProcesses(Search.Text.Trim());
        Count.Text = $"Processes ({rows.Length})";
        Processes.ItemsSource = rows;
    }
}
