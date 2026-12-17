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
    private Services.CleanupPreview? _preview;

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

    private async void PreviewCleanup(object sender, RoutedEventArgs e)
    {
        if (_lifetime == null) return;
        PreviewCleanupButton.IsEnabled = RunCleanupButton.IsEnabled = false;
        CleanupStatus.Text = "Scanning user Temp folder…";
        try
        {
            _preview = await Services.StorageReader.PreviewCleanupAsync(null, TimeSpan.FromHours(24), _lifetime.Token);
            CleanupStatus.Text = _preview.Files.Length == 0
                ? $"No eligible temp files older than 24 hours ({_preview.Skipped} skipped)."
                : $"Found {_preview.Files.Length} eligible file(s) totaling {Dashboard.Size(_preview.Bytes)} ({_preview.Skipped} recent/skipped).";
            RunCleanupButton.IsEnabled = _preview.Files.Length > 0;
        }
        catch (Exception) { CleanupStatus.Text = "Could not scan the Temp folder."; }
        finally { PreviewCleanupButton.IsEnabled = true; }
    }

    private async void RunCleanup(object sender, RoutedEventArgs e)
    {
        if (_lifetime == null || _preview is not { Files.Length: > 0 } preview) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = $"Move {preview.Files.Length} temp file(s) to Recycle Bin?",
            Content = $"Total size: {Dashboard.Size(preview.Bytes)}. Files are sent to the Recycle Bin so they can be restored if needed.",
            PrimaryButtonText = "Move to Recycle Bin",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        PreviewCleanupButton.IsEnabled = RunCleanupButton.IsEnabled = false;
        CleanupStatus.Text = "Moving files to Recycle Bin…";
        try
        {
            var (recycled, skipped, bytes) = await Services.StorageReader.RecycleFilesAsync(preview.Files, _lifetime.Token);
            _preview = null;
            CleanupStatus.Text = $"Moved {recycled} file(s) ({Dashboard.Size(bytes)}) to Recycle Bin; {skipped} in-use or skipped.";
        }
        catch (Exception) { CleanupStatus.Text = "Cleanup did not finish."; }
        finally { PreviewCleanupButton.IsEnabled = true; }
    }
}
