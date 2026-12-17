using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;

namespace Nexus.App.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView(Preferences preferences, Action<ElementTheme> apply, Action<string> warn,
        Func<bool, bool> setBackground, Action<bool, bool> setStartMinimized, Action<bool> setTaskbarBatteries,
        Action exitForElevation, Func<Task> export, Func<Task> exportLog)
    {
        InitializeComponent();
        ThemePicker.SelectedIndex = (int)preferences.Theme;
        Export.Click += async (_, _) => await export();
        ExportLogButton.Click += async (_, _) => await exportLog();
        RefreshLogButton.Click += async (_, _) => await LoadLogsAsync();
        ClearLogButton.Click += async (_, _) => await ConfirmClearLogsAsync();

        bool elevated = ElevationService.IsElevated();
        PrivilegeStatus.Text = elevated
            ? "Current session: Administrator (elevated controls enabled)"
            : "Current session: Standard user (least-privilege mode)";
        ElevateButton.IsEnabled = !elevated;
        ElevateButton.Click += (_, _) =>
        {
            try
            {
                if (ElevationService.RestartElevated()) exitForElevation();
                else warn("Administrator elevation was cancelled.");
            }
            catch (Exception ex) { warn(ex.Message); }
        };

        UpdateRelease? availableUpdate = null;
        UpdateStatus.Text = $"Installed version: v{UpdateService.CurrentVersionString()}";
        CheckUpdateButton.Click += async (_, _) =>
        {
            CheckUpdateButton.IsEnabled = InstallUpdateButton.IsEnabled = false;
            UpdateStatus.Text = "Checking GitHub Releases…";
            try
            {
                var (_, update, message) = await UpdateService.CheckAsync(CancellationToken.None);
                availableUpdate = update;
                UpdateStatus.Text = message;
                InstallUpdateButton.IsEnabled = update != null;
            }
            finally { CheckUpdateButton.IsEnabled = true; }
        };
        InstallUpdateButton.Click += async (_, _) =>
        {
            if (availableUpdate is not UpdateRelease rel) return;
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = $"Install NEXUS {rel.Tag}?",
                Content = "NEXUS will download the update, verify its SHA-256 checksum, install it silently in place, and restart automatically.",
                PrimaryButtonText = "Update and restart",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
            CheckUpdateButton.IsEnabled = InstallUpdateButton.IsEnabled = false;
            UpdateProgress.Value = 0;
            UpdateProgress.Visibility = Visibility.Visible;
            UpdateStatus.Text = $"Downloading {rel.Tag}…";
            var progress = new Progress<(double Percent, long Downloaded, long Total)>(p =>
            {
                UpdateProgress.Value = p.Percent;
                UpdateStatus.Text = p.Total > 0
                    ? $"Downloading {rel.Tag}… {p.Percent:0}% ({ViewModels.Dashboard.Size((ulong)p.Downloaded)} / {ViewModels.Dashboard.Size((ulong)p.Total)})"
                    : $"Downloading {rel.Tag}… {ViewModels.Dashboard.Size((ulong)p.Downloaded)}";
            });
            try
            {
                var (ok, path, message) = await UpdateService.DownloadVerifiedAsync(rel, CancellationToken.None, progress);
                UpdateStatus.Text = ok ? $"Installing {rel.Tag} and restarting…" : message;
                if (ok && path != null)
                {
                    UpdateService.LaunchInstaller(path);
                    exitForElevation();
                    return;
                }
            }
            catch (Exception ex) { UpdateStatus.Text = ex.Message; }
            UpdateProgress.Visibility = Visibility.Collapsed;
            CheckUpdateButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = availableUpdate != null;
        };

        Loaded += async (_, _) => await LoadLogsAsync();
        _ = LoadSwitchesAsync();

        async Task LoadSwitchesAsync()
        {
            try { BackgroundToggle.IsOn = setBackground(await LocalStore.Current.ReadAsync("background") == "true"); }
            catch (Exception) { warn("Background monitoring is unavailable."); }
            BackgroundToggle.IsEnabled = true;
            BackgroundToggle.Toggled += BackgroundChanged;

            try
            {
                bool minimized = await LocalStore.Current.ReadAsync("start_minimized") == "true";
                MinimizedToggle.IsOn = minimized;
                setStartMinimized(minimized, true);
            }
            catch (Exception) { warn("Start minimized setting unavailable."); }
            MinimizedToggle.IsEnabled = true;
            MinimizedToggle.Toggled += MinimizedChanged;

            bool showBatteries = AppState.Current.Data.TaskbarBatteries;
            TaskbarBatteriesToggle.IsOn = showBatteries;
            setTaskbarBatteries(showBatteries);
            TaskbarBatteriesToggle.IsEnabled = true;
            TaskbarBatteriesToggle.Toggled += async (_, _) =>
            {
                bool on = TaskbarBatteriesToggle.IsOn;
                setTaskbarBatteries(on);
                await AppState.Current.UpdateAsync(s => s with { TaskbarBatteries = on });
                AppLog.Current.Write("Settings", $"Taskbar battery icons {(on ? "enabled" : "disabled")}");
            };

            try
            {
                StartupToggle.IsOn = await StartupService.IsEnabledAsync();
                StartupToggle.IsEnabled = true;
                StartupToggle.Toggled += StartupChanged;
            }
            catch (Exception) { warn("Windows startup settings unavailable."); }
        }

        async void BackgroundChanged(object sender, RoutedEventArgs args)
        {
            BackgroundToggle.Toggled -= BackgroundChanged;
            BackgroundToggle.IsEnabled = false;
            bool previous = !BackgroundToggle.IsOn;
            try
            {
                BackgroundToggle.IsOn = setBackground(BackgroundToggle.IsOn);
                await LocalStore.Current.WriteAsync("background", BackgroundToggle.IsOn ? "true" : "false");
                AppLog.Current.Write("Settings", $"Tray background mode {(BackgroundToggle.IsOn ? "enabled" : "disabled")}");
            }
            catch (Exception)
            {
                BackgroundToggle.IsOn = setBackground(previous);
                warn("Couldn’t save tray preferences.");
            }
            finally
            {
                BackgroundToggle.Toggled += BackgroundChanged;
                BackgroundToggle.IsEnabled = true;
            }
        }

        async void MinimizedChanged(object sender, RoutedEventArgs args)
        {
            MinimizedToggle.Toggled -= MinimizedChanged;
            MinimizedToggle.IsEnabled = false;
            bool previous = !MinimizedToggle.IsOn;
            try
            {
                await LocalStore.Current.WriteAsync("start_minimized", MinimizedToggle.IsOn ? "true" : "false");
                AppLog.Current.Write("Settings", $"Start minimized {(MinimizedToggle.IsOn ? "enabled" : "disabled")}");
            }
            catch (Exception)
            {
                MinimizedToggle.IsOn = previous;
                warn("Couldn’t save start-minimized preference.");
            }
            finally
            {
                MinimizedToggle.Toggled += MinimizedChanged;
                MinimizedToggle.IsEnabled = true;
            }
        }

        async void StartupChanged(object sender, RoutedEventArgs args)
        {
            StartupToggle.Toggled -= StartupChanged;
            StartupToggle.IsEnabled = false;
            try
            {
                await StartupService.SetEnabledAsync(StartupToggle.IsOn);
                AppLog.Current.Write("Settings", $"Launch at sign-in {(StartupToggle.IsOn ? "enabled" : "disabled")}");
            }
            catch (InvalidOperationException ex)
            {
                StartupToggle.IsOn = !StartupToggle.IsOn;
                warn(ex.Message);
            }
            finally
            {
                StartupToggle.Toggled += StartupChanged;
                StartupToggle.IsEnabled = true;
            }
        }

        async Task LoadLogsAsync()
        {
            try
            {
                var (text, lines, bytes) = await AppLog.Current.ReadRecentAsync(200);
                LogSummary.Text = $"{lines} entries  ·  {ViewModels.Dashboard.Size(bytes < 0 ? null : (ulong)bytes)}  (newest first)";
                LogOutput.Text = text;
            }
            catch (Exception) { LogSummary.Text = "Couldn’t read local activity log."; }
        }

        async Task ConfirmClearLogsAsync()
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "Clear persistent activity logs?",
                Content = "This permanently deletes all saved entries in nexus.log. Your settings and device history stay intact.",
                PrimaryButtonText = "Clear logs",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await AppLog.Current.ClearAsync();
            await LoadLogsAsync();
        }

        RefreshPicker.ItemsSource = Preferences.Rates.Select(i => i == 1 ? "Every second" : $"Every {i} seconds").ToArray();
        RefreshPicker.SelectedIndex = Array.IndexOf(Preferences.Rates, preferences.RefreshSeconds);
        ThemePicker.SelectionChanged += Changed;
        RefreshPicker.SelectionChanged += Changed;

        async void Changed(object sender, SelectionChangedEventArgs args)
        {
            if (ThemePicker.SelectedIndex < 0 || RefreshPicker.SelectedIndex < 0) return;
            var theme = (ElementTheme)ThemePicker.SelectedIndex;
            apply(theme);
            try
            {
                await preferences.UpdateAsync(theme, Preferences.Rates[RefreshPicker.SelectedIndex]);
                AppLog.Current.Write("Settings", $"Updated theme={theme}, refresh={Preferences.Rates[RefreshPicker.SelectedIndex]}s");
            }
            catch (Exception) { warn("Couldn’t save settings. Changes apply to this session only."); }
        }
    }
}
