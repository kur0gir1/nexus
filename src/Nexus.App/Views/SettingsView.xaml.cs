using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;

namespace Nexus.App.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView(Preferences preferences, Action<ElementTheme> apply, Action<string> warn)
    {
        InitializeComponent();
        ThemePicker.SelectedIndex = (int)preferences.Theme;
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
