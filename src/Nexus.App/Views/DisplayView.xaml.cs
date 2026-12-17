using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class DisplayView : UserControl
{
    public DisplayViewModel Model { get; } = new();

    public DisplayView()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Model.RefreshAsync();
        Unloaded += (_, _) => Model.Stop();
    }

    private async void ApplyBrightness(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DisplayInfo screen, Parent: Grid grid }) return;
        var slider = grid.Children.OfType<Slider>().FirstOrDefault();
        if (slider == null) return;
        IsEnabled = false;
        try { await Model.SetBrightnessAsync(screen, (int)Math.Round(slider.Value)); }
        finally { IsEnabled = true; }
    }

    private async void SwitchMode(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DisplayInfo screen, Parent: Grid grid }) return;
        var combo = grid.Children.OfType<ComboBox>().FirstOrDefault();
        if (combo?.SelectedItem is not ScreenMode target) return;

        IsEnabled = false;
        try
        {
            var (ok, previous, message) = await Task.Run(() => DisplayProvider.ApplyModeTemporary(screen.DeviceName, target));
            if (!ok || previous is not ScreenMode oldMode)
            {
                await Model.RefreshAsync();
                return;
            }
            using var rollbackCts = new CancellationTokenSource();
            var countdown = new TextBlock { Text = $"Keep {target}? Reverting to {oldMode} in 15 seconds…", TextWrapping = TextWrapping.Wrap };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "Keep display settings?",
                Content = countdown,
                PrimaryButtonText = "Keep changes",
                CloseButtonText = "Revert now",
                DefaultButton = ContentDialogButton.Close
            };
            _ = Task.Run(async () =>
            {
                for (int sec = 14; sec >= 0; sec--)
                {
                    try { await Task.Delay(1000, rollbackCts.Token); }
                    catch (OperationCanceledException) { return; }
                    int remaining = sec;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (remaining == 0) dialog.Hide();
                        else countdown.Text = $"Keep {target}? Reverting to {oldMode} in {remaining} seconds…";
                    });
                }
            });
            var result = await dialog.ShowAsync();
            rollbackCts.Cancel();
            if (result == ContentDialogResult.Primary)
                await Task.Run(() => DisplayProvider.CommitMode(screen.DeviceName, target));
            else
                await Task.Run(() => DisplayProvider.RevertMode(screen.DeviceName, oldMode));
            await Model.RefreshAsync();
        }
        finally { IsEnabled = true; }
    }
}
