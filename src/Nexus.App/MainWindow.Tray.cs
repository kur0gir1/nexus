namespace Nexus.App;

public sealed partial class MainWindow
{
    private Services.TrayService? tray;
    private bool background, exitRequested;
    private bool launchInTray = Environment.GetCommandLineArgs().Contains("--background");
    private bool startMinimized;

    private bool SetBackground(bool enabled)
    {
        if (closing || tray == null || Environment.GetCommandLineArgs().Contains("--smoke-test")) return false;
        background = enabled && tray.TryShow(devices?.Summary ?? "NEXUS");
        if (!background) tray.Hide();
        if (enabled && !background) Warn("Can’t create a tray icon. NEXUS will exit when closed.");
        ApplyInitialMinimize();
        return background;
    }

    private void SetStartMinimized(bool enabled)
    {
        startMinimized = enabled;
        ApplyInitialMinimize();
    }

    private void ApplyInitialMinimize()
    {
        if (closing || Environment.GetCommandLineArgs().Contains("--smoke-test")) return;
        if (!launchInTray && !startMinimized) return;
        launchInTray = false;
        startMinimized = false;
        if (background) HideToTray();
        else if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
            presenter.Minimize();
    }

    private void RequestExitForElevation()
    {
        Services.AppLog.Current.Write("App", "Restarting with administrator privileges");
        exitRequested = true;
        Close();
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
        Activate();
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
