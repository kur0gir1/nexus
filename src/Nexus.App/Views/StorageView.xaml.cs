using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.ViewModels;
using Windows.Storage.Pickers;

namespace Nexus.App.Views;

public sealed partial class StorageView : UserControl
{
    private readonly Dashboard _dashboard;
    private readonly IntPtr _hwnd;
    private readonly StorageViewModel Model = new();
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _analysis;

    public StorageView(Dashboard dashboard, IntPtr hwnd)
    {
        _dashboard = dashboard;
        _hwnd = hwnd;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_lifetime != null) return;
        _lifetime = new();
        var token = _lifetime.Token;
        _dashboard.PropertyChanged += OnDashboardChanged;
        var health = Model.LoadHealthAsync(token);
        Model.Refresh(_dashboard);
        await health;
        if (!token.IsCancellationRequested) Model.Refresh(_dashboard);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _dashboard.PropertyChanged -= OnDashboardChanged;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
    }

    private void OnDashboardChanged(object? sender, PropertyChangedEventArgs args) => Model.Refresh(_dashboard);

    private async void ChooseFolder(object sender, RoutedEventArgs e)
    {
        if (_lifetime == null || _analysis != null) return;
        Choose.IsEnabled = false;
        _analysis = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        try
        {
            var picker = new FolderPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null || _analysis.IsCancellationRequested) return;
            Cancel.IsEnabled = true;
            await Model.AnalyzeAsync(folder.Path, _analysis.Token);
        }
        catch (Exception) { Model.SetFolderStatus("Windows could not open the folder picker."); }
        finally
        {
            _analysis.Dispose();
            _analysis = null;
            Cancel.IsEnabled = false;
            Choose.IsEnabled = true;
        }
    }

    private void CancelAnalysis(object sender, RoutedEventArgs e) => _analysis?.Cancel();
}
