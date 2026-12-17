using Nexus.App.Models;

namespace Nexus.App;

public sealed partial class MainWindow
{
    private Services.TrayService? tray;
    private Services.TaskbarBatteryStrip? taskbarStrip;
    private bool background, exitRequested;
    private bool taskbarBatteries = true;
    private bool launchInBackground = Environment.GetCommandLineArgs().Contains("--background");
    private bool startupMinimizeApplied;

    private bool SetBackground(bool enabled)
    {
        if (closing || tray == null || Environment.GetCommandLineArgs().Contains("--smoke-test")) return false;
        background = enabled && tray.TryShow(devices?.Summary ?? "NEXUS");
        if (!background) tray.HideMain();
        if (enabled && !background) Warn("Can’t create a tray icon. NEXUS will exit when closed.");
        ApplyStartupMinimizeIfNeeded();
        return background;
    }

    private void SetStartMinimized(bool enabled, bool initialLoad)
    {
        // Only apply minimize behavior on app startup—never vanish when the user flips the toggle in Settings.
        if (!initialLoad || startupMinimizeApplied || !enabled) return;
        ApplyStartupMinimizeIfNeeded(forceStartMinimized: true);
    }

    private void ApplyStartupMinimizeIfNeeded(bool forceStartMinimized = false)
    {
        if (closing || startupMinimizeApplied || Environment.GetCommandLineArgs().Contains("--smoke-test")) return;
        if (!launchInBackground && !forceStartMinimized) return;
        startupMinimizeApplied = true;
        if (launchInBackground && background)
        {
            HideToTray();
        }
        else if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            // Keep manual launches visible on the taskbar when minimized so the app never appears to crash/close.
            presenter.Minimize();
        }
    }

    private void SetTaskbarBatteries(bool enabled)
    {
        taskbarBatteries = enabled;
        taskbarStrip?.SetEnabled(enabled);
        if (devices != null)
            UpdateTaskbarStatus(devices.Summary, devices.Rows.Select(r => r.Device).ToArray());
    }

    private void UpdateTaskbarStatus(string summary, Peripheral[] list)
    {
        if (closing || tray == null || Environment.GetCommandLineArgs().Contains("--smoke-test")) return;
        if (background && !tray.TryShow(summary)) Restore();
        tray.SetDeviceSummary(list);
        taskbarStrip?.Update(taskbarBatteries ? list : []);
    }

    private void HideToTray()
    {
        if (sampler != null) sampler.Background = true;
        AppWindow.Hide();
    }

    private void Restore()
    {
        if (closing) return;
        if (sampler != null) sampler.Background = false;
        AppWindow.Show();
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter &&
            presenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
            presenter.Restore();
        Activate();
    }

    private void RequestExitForElevation()
    {
        Services.AppLog.Current.Write("App", "Exiting for elevation or update installer");
        exitRequested = true;
        Close();
    }

    private async Task ExportAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "Nexus-diagnostics" };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var sample = dashboard.Current;
            var report = new
            {
                app = typeof(App).Assembly.GetName().Version?.ToString(),
                os = Environment.OSVersion.VersionString, runtime = Environment.Version.ToString(),
                observed = sample?.ObservedAt, failed = dashboard.Problem != null,
                errors = sample?.Errors.Length, graphics = sample?.Gpus.Length,
                drives = sample?.Drives.Length, adapters = sample?.Networks.Length
            };
            await Windows.Storage.FileIO.WriteTextAsync(file, System.Text.Json.JsonSerializer.Serialize(report));
        }
        catch (Exception) { Warn("Couldn’t export diagnostics. Choose a writable location."); }
    }

    private async Task ExportLogAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "Nexus-activity-log" };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeChoices.Add("Log text", new List<string> { ".log", ".txt" });
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            await Windows.Storage.FileIO.WriteTextAsync(file, await Services.AppLog.Current.ReadAllAsync());
            Services.AppLog.Current.Write("Log", "Exported persistent activity log");
        }
        catch (Exception) { Warn("Couldn’t export activity log. Choose a writable location."); }
    }
}
