using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class PerformanceView : UserControl
{
    private readonly Dashboard model;
    private string[] adapters = [];
    private int? selectedPid;
    private string selectedName = "";
    private bool refreshing;

    public PerformanceView(Dashboard dashboard)
    {
        model = dashboard;
        InitializeComponent();
        Loaded += (_, _) => Render();
        WindowSize.SelectionChanged += (_, _) => Render();
        dashboard.PropertyChanged += (_, _) => { if (IsLoaded) Render(); };
    }

    private void Adapt(object sender, SizeChangedEventArgs args) => ReadingCard.Arrange(Metrics, args.NewSize.Width);
    private int Minutes => WindowSize.SelectedIndex == 1 ? 5 : 1;

    private void Render()
    {
        CpuGraph.Show("CPU", "\uE950", model.Cpu, "Processor utilization", model.History(s => s.CpuPercent, Minutes));
        RamGraph.Show("Memory", "\uE964", model.Current == null ? "—" : Dashboard.Percent(Dashboard.MemoryPercent(model.Current)),
            model.Memory, model.History(Dashboard.MemoryPercent, Minutes));
        string[] names = model.Current?.Gpus.Select(g => g.Name).ToArray() ?? [];
        if (!names.SequenceEqual(adapters))
        {
            adapters = names;
            Graphics.ItemsSource = names;
            if (names.Length > 0)
            {
                var saved = AppState.Current.Data.SelectedGpu;
                int idx = saved != null ? Array.IndexOf(names, saved) : -1;
                Graphics.SelectedIndex = idx >= 0 ? idx : 0;
            }
        }
        RenderGpu();
        ShowProcesses();
    }

    private void GraphicsChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Graphics.SelectedItem is string gpuName)
            _ = AppState.Current.UpdateAsync(s => s with { SelectedGpu = gpuName });
        RenderGpu();
    }

    private void RenderGpu()
    {
        int i = Graphics.SelectedIndex;
        var gpu = model.Current?.Gpus.ElementAtOrDefault(i);
        Graphics.IsEnabled = gpu != null;
        if (gpu == null)
        {
            Gpu.Text = "GPU readings unavailable";
            GpuGraph.Show("GPU", "\uE7F4", "—", "No adapter reported", model.GpuUsage(null, Minutes));
            return;
        }
        string temp = gpu.TemperatureC is double t ? $"{t:0.#} °C" : Dashboard.Missing;
        Gpu.Text = $"{gpu.Provider}   ·   Dedicated {Dashboard.Size(gpu.UsedBytes)} of {Dashboard.Size(gpu.TotalBytes)}   ·   Shared {Dashboard.Size(gpu.SharedBytes)}";
        GpuGraph.Show("GPU", "\uE7F4", Dashboard.Percent(gpu.UsagePercent), $"Temperature   {temp}", model.GpuUsage(gpu.Name, Minutes));
    }

    private void Filter(object sender, TextChangedEventArgs args) => ShowProcesses();

    private void ProcessSelected(object sender, SelectionChangedEventArgs args)
    {
        if (refreshing) return;
        if (Processes.SelectedItem is ProcessRow row && int.TryParse(row.Pid, out int pid))
        {
            selectedPid = pid;
            selectedName = row.Name;
            var (allowed, reason) = ProcessControl.CanTerminate(pid, row.Name);
            EndButton.IsEnabled = allowed;
            ProcessMessage.Text = allowed ? $"Selected {row.Name} (PID {pid})" : reason;
        }
        else
        {
            selectedPid = null;
            selectedName = "";
            EndButton.IsEnabled = false;
            ProcessMessage.Text = "";
        }
    }

    private async void EndSelected(object sender, RoutedEventArgs args)
    {
        if (selectedPid is not int pid || string.IsNullOrEmpty(selectedName)) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = $"End {selectedName}?",
            Content = $"Terminate {selectedName} (PID {pid})? Unsaved work in that application will be lost.",
            PrimaryButtonText = "End process",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var (ok, message) = await Task.Run(() => ProcessControl.Terminate(pid, selectedName));
        ProcessMessage.Text = message;
        if (ok)
        {
            selectedPid = null;
            selectedName = "";
            EndButton.IsEnabled = false;
        }
    }

    private void ShowProcesses()
    {
        var rows = model.FindProcesses(Search.Text.Trim());
        Count.Text = $"Processes ({rows.Length})";
        refreshing = true;
        try
        {
            Processes.ItemsSource = rows;
            if (selectedPid is int pid)
            {
                var match = rows.FirstOrDefault(r => r.Pid == pid.ToString());
                if (match != null) Processes.SelectedItem = match;
                else { selectedPid = null; selectedName = ""; EndButton.IsEnabled = false; }
            }
        }
        finally { refreshing = false; }
    }
}
