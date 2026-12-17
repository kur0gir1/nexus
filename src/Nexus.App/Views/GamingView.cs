using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Windows.Storage.Pickers;

namespace Nexus.App.Views;

public sealed partial class GamingView : UserControl
{
    private readonly ActivityMonitor monitor = ActivityMonitor.Current;
    private readonly StackPanel list = new() { Spacing = 10 };
    private readonly Dictionary<TrackedGame, TextBlock> labels = new();

    public GamingView(IntPtr hwnd)
    {
        var add = new Button { Content = "Choose game executable" };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        add.Click += async (_, _) =>
        {
            add.IsEnabled = false;
            try
            {
                var picker = new FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.FileTypeFilter.Add(".exe");
                var file = await picker.PickSingleFileAsync();
                if (file != null) message.Text = monitor.Register(file.Path) ?? "";
            }
            catch (Exception) { message.Text = "Couldn’t open this file. Choose an accessible local .exe."; }
            finally { add.IsEnabled = monitor.Ready; }
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel { Spacing = 14, Padding = new Thickness(0,0,0,24), Children = {
                new TextBlock { Text = "Game library", Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] },
                new TextBlock { Text = "Choose the game executable directly. NEXUS counts time while the selected executable is running and monitoring is active. It stores the file name, a hash of its path and elapsed time locally.", TextWrapping = TextWrapping.Wrap },
                add, message, list
            }}
        };
        Loaded += (_, _) => { add.IsEnabled = monitor.Ready; monitor.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => monitor.Changed -= Refresh;
    }

    private void Refresh()
    {
        if (!monitor.Games.SequenceEqual(labels.Keys))
        {
            labels.Clear();
            list.Children.Clear();
            PowerPlan[] plans = [];
            try
            {
                var (active, others) = PowerProvider.ReadPlans();
                plans = (active != null ? new[] { active }.Concat(others) : others).OrderBy(p => p.Name).ToArray();
            }
            catch { }
            foreach (var game in monitor.Games)
            {
                var title = monitor.Games.Count(g => string.Equals(g.Name, game.Name, StringComparison.OrdinalIgnoreCase)) > 1
                    ? $"{game.Name} · {game.Identity[..8]}" : game.Name;
                var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
                labels.Add(game, label);
                var profile = new ComboBox { Header = "On-launch power profile (restored on exit)", MinWidth = 240 };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(profile, $"Power profile for {title}");
                profile.Items.Add("No profile change");
                int selected = 0;
                for (int i = 0; i < plans.Length; i++)
                {
                    profile.Items.Add(plans[i].Name);
                    if (string.Equals(game.PowerPlanId, plans[i].Id.ToString("D"), StringComparison.OrdinalIgnoreCase))
                        selected = i + 1;
                }
                profile.SelectedIndex = selected;
                profile.SelectionChanged += (_, _) =>
                {
                    int idx = profile.SelectedIndex;
                    monitor.SetGamePowerPlan(game, idx > 0 && idx <= plans.Length ? plans[idx - 1].Id.ToString("D") : null);
                };
                var remove = new Button { Content = "Remove" };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove {title}");
                remove.Click += async (_, _) =>
                {
                    var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = $"Remove {title}?",
                        Content = "This deletes saved playtime and stops tracking this entry. Your files stay in place.",
                        CloseButtonText = "Cancel", PrimaryButtonText = "Remove", DefaultButton = ContentDialogButton.Close };
                    if (await dialog.ShowAsync() == ContentDialogResult.Primary) monitor.Remove(game);
                };
                list.Children.Add(new Border { Style = (Style)Application.Current.Resources["Surface"],
                    Child = new StackPanel { Spacing = 8, Children = {
                        new TextBlock { Text = title, FontSize = 18, TextWrapping = TextWrapping.Wrap },
                        label, profile, remove
                    }} });
            }
        }
        if (list.Children.Count == 0)
            list.Children.Add(new TextBlock { Text = monitor.Ready ? "No games registered." : "Monitoring unavailable." });
        foreach (var (game, label) in labels)
        {
            var duration = TimeSpan.FromMilliseconds(game.Milliseconds);
            string status = game.Active switch { true => "Running", false => "Not running", _ => "Status unavailable" };
            label.Text = $"{status}  ·  {(long)duration.TotalHours}h {duration.Minutes}m {duration.Seconds}s tracked";
        }
    }
}
