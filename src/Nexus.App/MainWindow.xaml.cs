using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nexus.App.Services;
using Nexus.App.Views;

namespace Nexus.App;

public sealed partial class MainWindow : Window
{
    private readonly Preferences preferences = new(LocalStore.Current);
    private readonly Dictionary<string, FrameworkElement> pages = new();

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        Root.ActualThemeChanged += (_, _) => UpdateCaption();
        UpdateCaption();
        if (MicaController.IsSupported()) SystemBackdrop = new MicaBackdrop();
        else Root.Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1140, 790));
        Root.Loaded += Start;
        AppWindow.Closing += OnClosing;
    }

    private void UpdateCaption()
    {
        var bar = AppWindow.TitleBar;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        bar.ButtonForegroundColor = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        bar.ButtonInactiveForegroundColor = dark ? Microsoft.UI.Colors.LightGray : Microsoft.UI.Colors.DimGray;
    }

    private async void Start(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= Start;
        try { await preferences.LoadAsync(); }
        catch (Exception) { Warn("Couldn’t load local settings. Using defaults."); }
        if (closing) return;
        Root.RequestedTheme = preferences.Theme;
        AppLog.Current.Write("App", $"Started ({(ElevationService.IsElevated() ? "Administrator" : "Standard user")})");
        tray = new TrayService(this, Restore, () => { exitRequested = true; Close(); });
        pages["Settings"] = new SettingsView(preferences, theme => Root.RequestedTheme = theme, Warn,
            SetBackground, SetStartMinimized, RequestExitForElevation, ExportAsync, ExportLogAsync);
        var overview = new OverviewView(dashboard);
        pages["Overview"] = overview;
        pages["Network"] = new NetworkView(dashboard);
        pages["Storage"] = new StorageView(dashboard, WinRT.Interop.WindowNative.GetWindowHandle(this));
        pages["Performance"] = new PerformanceView(dashboard);
        pages["Power"] = new PowerView();
        pages["Display"] = new DisplayView();
        pages["Audio"] = new AudioView();
        await ActivityMonitor.Current.StartAsync(Warn);
        if (closing) return;
        pages["Gaming"] = new GamingView(WinRT.Interop.WindowNative.GetWindowHandle(this));
        pages["Automation"] = new AutomationView();
        sampler = new Sampler(DispatcherQueue, preferences, (sample, error) =>
        {
            dashboard.Update(sample, error);
            ActivityMonitor.Current.Observe(sample);
            Stamp.Text = dashboard.Updated;
        });
        sampler.Start();
        Nav.SelectedItem = Home;
        devices = new DevicesView();
        pages["Devices"] = devices;
        overview.EnableDevices(() => Nav.SelectedItem = DevicesItem);
        devices.Changed += () =>
        {
            overview.UpdateDevices(devices.Summary);
            ActivityMonitor.Current.ObserveDevices(devices.Rows.Select(row => row.Device), devices.AlertThreshold, devices.AlertsEnabled);
            if (background && !tray.TryShow(devices.Summary)) Restore();
        };
        devices.LowBattery += message =>
        {
            Warn(message);
            if (background) tray.TryNotify("Low battery", message);
        };
        overview.UpdateDevices(devices.Summary);
        try { await devices.StartAsync(LocalStore.Current); }
        catch (Exception) { Warn("Couldn’t start Bluetooth monitoring. Try Refresh in Devices."); }
    }

    private void Navigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string? page = args.IsSettingsSelected ? "Settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string;
        if (page is null || !pages.TryGetValue(page, out var view)) return;
        Heading.Text = page;
        Body.Content = view;
    }

    private void Warn(string message)
    {
        AppLog.Current.Write("Notice", message);
        Notice.Message = message;
        Notice.IsOpen = true;
    }

    private readonly ViewModels.Dashboard dashboard = new();
    private DevicesView? devices;
    private Sampler? sampler;
    private bool closing;
    private async void OnClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        if (closing) return;
        if (!exitRequested && background && tray!.TryShow(devices?.Summary ?? "NEXUS"))
        {
            HideToTray();
            return;
        }
        closing = true;
        tray?.Dispose();
        Nav.IsEnabled = false;
        await Task.Yield();
        if (sampler != null) await sampler.StopAsync();
        if (devices != null) await devices.StopAsync();
        await ActivityMonitor.Current.StopAsync();
        await preferences.FlushAsync();
        AppLog.Current.Write("App", "Closed cleanly");
        await AppLog.Current.FlushAsync();
        AppWindow.Closing -= OnClosing;
        Close();
    }
}

