namespace Nexus.App;

public sealed partial class MainWindow
{
    private Services.TrayService? tray;
    private bool background, exitRequested;
    private bool launchInTray = Environment.GetCommandLineArgs().Contains("--background");

    private bool SetBackground(bool enabled)
    {
        if (closing || tray == null || Environment.GetCommandLineArgs().Contains("--smoke-test")) return false;
        background = enabled && tray.TryShow(devices?.Summary ?? "NEXUS");
        if (!background) tray.Hide();
        if (enabled && !background) Warn("Can’t create a tray icon. NEXUS will exit when closed.");
        if (launchInTray && background) HideToTray();
        launchInTray = false;
        return background;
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
}
