using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;

namespace Nexus.App.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView(Preferences preferences, Action<ElementTheme> apply, Action<string> warn,
        Func<bool, bool> setBackground, Func<Task> export)
    {
        InitializeComponent();
        ThemePicker.SelectedIndex = (int)preferences.Theme;
        Export.Click += async (_, _) => await export();
        _ = LoadSwitchesAsync();

        async Task LoadSwitchesAsync()
        {
            try { BackgroundToggle.IsOn = setBackground(await LocalStore.Current.ReadAsync("background") == "true"); }
            catch (Exception) { warn("Background monitoring is unavailable."); }
            BackgroundToggle.IsEnabled = true;
            BackgroundToggle.Toggled += BackgroundChanged;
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

        async void StartupChanged(object sender, RoutedEventArgs args)
        {
            StartupToggle.Toggled -= StartupChanged;
            StartupToggle.IsEnabled = false;
            try { await StartupService.SetEnabledAsync(StartupToggle.IsOn); }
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
        RefreshPicker.ItemsSource = Preferences.Rates.Select(i => i == 1 ? "Every second" : $"Every {i} seconds").ToArray();
        RefreshPicker.SelectedIndex = Array.IndexOf(Preferences.Rates, preferences.RefreshSeconds);
        ThemePicker.SelectionChanged += Changed;
        RefreshPicker.SelectionChanged += Changed;

        async void Changed(object sender, SelectionChangedEventArgs args)
        {
            if (ThemePicker.SelectedIndex < 0 || RefreshPicker.SelectedIndex < 0) return;
            var theme = (ElementTheme)ThemePicker.SelectedIndex;
            apply(theme);
            try { await preferences.UpdateAsync(theme, Preferences.Rates[RefreshPicker.SelectedIndex]); }
            catch (Exception) { warn("Couldn’t save settings. Changes apply to this session only."); }
        }
    }
}
