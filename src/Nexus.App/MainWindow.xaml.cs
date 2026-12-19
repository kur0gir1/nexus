using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nexus.App.Services;
using Nexus.App.Views;
using Windows.UI.ViewManagement;

namespace Nexus.App;

public sealed partial class MainWindow : Window
{
    private readonly Preferences preferences = new(LocalStore.Current);
    private readonly UISettings uiSettings = new();
    private readonly EventWaitHandle? restoreSignal;
    private readonly CancellationTokenSource restoreCts = new();
    private readonly Dictionary<string, FrameworkElement> pages = new();
    private bool readyForStateSave;

    public MainWindow(EventWaitHandle? instanceEvent = null)
    {
        restoreSignal = instanceEvent;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Nexus.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        ApplyTheme(ElementTheme.Default);
        uiSettings.ColorValuesChanged += (_, _) =>
        {
            if (preferences.Theme == ElementTheme.Default)
                DispatcherQueue.TryEnqueue(() => ApplyTheme(ElementTheme.Default));
        };
        Root.ActualThemeChanged += (_, _) => UpdateCaption();
        UpdateCaption();
        if (MicaController.IsSupported()) SystemBackdrop = new MicaBackdrop();
        else Root.Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1140, 790));
        Root.Loaded += Start;
        AppWindow.Closing += OnClosing;
        StartRestoreListener();
    }

    private void StartRestoreListener()
    {
        if (restoreSignal == null) return;
        _ = Task.Run(() =>
        {
            var handles = new WaitHandle[] { restoreSignal, restoreCts.Token.WaitHandle };
            while (!restoreCts.IsCancellationRequested)
            {
                if (WaitHandle.WaitAny(handles) == 0)
                    DispatcherQueue.TryEnqueue(Restore);
            }
        });
    }

    private ElementTheme ResolveSystemTheme()
    {
        try
        {
            var bg = uiSettings.GetColorValue(UIColorType.Background);
            return (bg.R + bg.G + bg.B) < 384 ? ElementTheme.Dark : ElementTheme.Light;
        }
        catch { return ElementTheme.Dark; }
    }

    private void ApplyTheme(ElementTheme requested)
    {
        Root.RequestedTheme = requested == ElementTheme.Default ? ResolveSystemTheme() : requested;
        UpdateCaption();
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
        bool smoke = Environment.GetCommandLineArgs().Contains("--smoke-test");
        try { await preferences.LoadAsync(); }
        catch (Exception) { Warn("Couldn’t load local settings. Using defaults."); }
        await AppState.Current.LoadAsync();
        if (closing) return;
        ApplyTheme(preferences.Theme);
        if (!smoke) RestoreWindowBounds();
        AppLog.Current.Write("App", $"Started ({(ElevationService.IsElevated() ? "Administrator" : "Standard user")})");
        tray = new TrayService(this, Restore, () => { Restore(); NavigateTo("Devices"); }, () => { exitRequested = true; Close(); });
        if (!smoke)
            taskbarStrip = new TaskbarBatteryStrip(DispatcherQueue, () => { Restore(); NavigateTo("Devices"); }, Restore);
        pages["Settings"] = new SettingsView(preferences, ApplyTheme, Warn,
            SetBackground, SetStartMinimized, SetTaskbarBatteries, RequestExitForElevation, ExportAsync, ExportLogAsync);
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
            dashboard.Update(sample, error, preferences.RefreshSeconds);
            ActivityMonitor.Current.Observe(sample);
            Stamp.Text = dashboard.Updated;
        });
        sampler.Start();
        devices = new DevicesView();
        pages["Devices"] = devices;
        overview.EnableDevices(() => Nav.SelectedItem = DevicesItem);
        devices.Changed += () =>
        {
            overview.UpdateDevices(devices.Summary);
            var list = devices.Rows.Select(row => row.Device).ToArray();
            ActivityMonitor.Current.ObserveDevices(list, devices.AlertThreshold, devices.AlertsEnabled);
            UpdateTaskbarStatus(devices.Summary, list);
        };
        devices.LowBattery += message =>
        {
            Warn(message);
            if (background) tray.TryNotify("Low battery", message);
        };
        overview.UpdateDevices(devices.Summary);
        readyForStateSave = !smoke;
        NavigateTo(!smoke && !string.IsNullOrEmpty(AppState.Current.Data.LastPage) ? AppState.Current.Data.LastPage! : "Overview");
        try { await devices.StartAsync(LocalStore.Current); }
        catch (Exception) { Warn("Couldn’t start device monitoring. Try Refresh in Devices."); }
    }

    private void RestoreWindowBounds()
    {
        var s = AppState.Current.Data;
        try
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32(s.Width, s.Height));
            if (s.X is int x and >= -3200 and <= 7680 && s.Y is int y and >= -2160 and <= 4320)
                AppWindow.Move(new Windows.Graphics.PointInt32(x, y));
            if (s.Maximized && AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p)
                p.Maximize();
        }
        catch { }
    }

    private void NavigateTo(string page)
    {
        if (page == "Settings") { Nav.SelectedItem = Nav.SettingsItem; return; }
        var item = Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => string.Equals(i.Tag as string, page, StringComparison.OrdinalIgnoreCase));
        Nav.SelectedItem = item ?? Home;
    }

    private void Navigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string? page = args.IsSettingsSelected ? "Settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string;
        if (page is null || !pages.TryGetValue(page, out var view)) return;
        Heading.Text = page;
        Body.Content = view;
        if (readyForStateSave) _ = AppState.Current.UpdateAsync(s => s with { LastPage = page });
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
        if (readyForStateSave)
        {
            bool max = AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p &&
                p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized;
            var size = AppWindow.Size;
            var pos = AppWindow.Position;
            await AppState.Current.UpdateAsync(s => s with
            {
                Width = max ? s.Width : Math.Clamp(size.Width, 640, 7680),
                Height = max ? s.Height : Math.Clamp(size.Height, 480, 4320),
                X = max ? s.X : pos.X,
                Y = max ? s.Y : pos.Y,
                Maximized = max
            });
            await AppState.Current.FlushAsync();
        }
        restoreCts.Cancel();
        restoreSignal?.Dispose();
        taskbarStrip?.Dispose();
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
