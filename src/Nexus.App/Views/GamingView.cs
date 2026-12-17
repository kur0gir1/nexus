using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.Services;
using Windows.Storage.Pickers;

namespace Nexus.App.Views;

public sealed partial class GamingView : UserControl
{
    private readonly ActivityMonitor monitor = ActivityMonitor.Current;
    private readonly StackPanel list = new() { Spacing = 10 };
    private readonly StackPanel discoveredPanel = new() { Spacing = 8 };
    private readonly TextBlock scanStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button scanButton = new() { Content = "Scan PC for games", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
    private readonly Button addAllButton = new() { Content = "Add all found", IsEnabled = false };
    private readonly Dictionary<TrackedGame, TextBlock> labels = new();
    private DiscoveredGame[] discovered = [];
    private bool autoScanned;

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

        scanButton.Click += async (_, _) => await RunScanAsync();
        addAllButton.Click += (_, _) =>
        {
            int added = 0;
            foreach (var g in discovered)
                if (monitor.Register(g.ExecutablePath) == null) added++;
            scanStatus.Text = added > 0 ? $"Added {added} game(s) to your library." : "All discovered games are already registered (or library limit reached).";
            RenderDiscovered();
        };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { scanButton, add, addAllButton } };
        Content = new ScrollViewer
        {
            Content = new StackPanel { Spacing = 14, Padding = new Thickness(0,0,12,24), Children = {
                new TextBlock { Text = "Game library", Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] },
                new TextBlock { Text = "Automatically discover games from Steam, Epic Games, Xbox, and Riot Games, or choose any local .exe. NEXUS tracks playtime and applies optional power profiles on launch.", TextWrapping = TextWrapping.Wrap },
                actions, message, list,
                new TextBlock { Text = "Discovered on this PC", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(0,8,0,0) },
                scanStatus, discoveredPanel
            }}
        };
        Loaded += async (_, _) =>
        {
            add.IsEnabled = monitor.Ready;
            scanButton.IsEnabled = monitor.Ready;
            monitor.Changed += Refresh;
            Refresh();
            if (!autoScanned && monitor.Ready && !Environment.GetCommandLineArgs().Contains("--smoke-test"))
            {
                autoScanned = true;
                await RunScanAsync();
            }
        };
        Unloaded += (_, _) => monitor.Changed -= Refresh;
    }

    private async Task RunScanAsync()
    {
        scanButton.IsEnabled = addAllButton.IsEnabled = false;
        scanStatus.Text = "Scanning Steam, Epic Games, Xbox, and Riot Games libraries…";
        try
        {
            discovered = await GameScanner.ScanAsync(CancellationToken.None);
            AppLog.Current.Write("Gaming", $"Auto-scan found {discovered.Length} installed game(s)");
            RenderDiscovered();
        }
        catch { scanStatus.Text = "Could not complete game scan."; }
        finally { scanButton.IsEnabled = monitor.Ready; }
    }

    private void RenderDiscovered()
    {
        discoveredPanel.Children.Clear();
        var unregistered = discovered.Where(d => !monitor.Games.Any(g => g.Identity == d.Identity)).ToArray();
        addAllButton.IsEnabled = monitor.Ready && unregistered.Length > 0;
        scanStatus.Text = discovered.Length == 0
            ? "No installed games detected in Steam, Epic Games, Xbox, or Riot libraries."
            : unregistered.Length == 0
                ? $"Found {discovered.Length} game(s) — all are already in your library."
                : $"Found {discovered.Length} game(s) ({unregistered.Length} ready to add):";
        foreach (var item in unregistered.Take(32))
        {
            var addOne = new Button { Content = "Add" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(addOne, $"Add {item.Title}");
            addOne.Click += (_, _) =>
            {
                var err = monitor.Register(item.ExecutablePath);
                if (err != null) scanStatus.Text = err;
                RenderDiscovered();
            };
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel
            {
                Spacing = 2,
                Children = {
                    new TextBlock { Text = item.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = $"{item.Source}  ·  {Path.GetFileName(item.ExecutablePath)}", Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] }
                }
            };
            Grid.SetColumn(addOne, 1);
            grid.Children.Add(info);
            grid.Children.Add(addOne);
            discoveredPanel.Children.Add(new Border { Style = (Style)Application.Current.Resources["Surface"], Child = grid });
        }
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
                    if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                    {
                        monitor.Remove(game);
                        RenderDiscovered();
                    }
                };
                list.Children.Add(new Border { Style = (Style)Application.Current.Resources["Surface"],
                    Child = new StackPanel { Spacing = 8, Children = {
                        new TextBlock { Text = title, FontSize = 18, TextWrapping = TextWrapping.Wrap },
                        label, profile, remove
                    }} });
            }
        }
        if (list.Children.Count == 0)
            list.Children.Add(new TextBlock { Text = monitor.Ready ? "No games registered yet. Use Scan PC for games above." : "Monitoring unavailable." });
        foreach (var (game, label) in labels)
        {
            var duration = TimeSpan.FromMilliseconds(game.Milliseconds);
            string status = game.Active switch { true => "Running", false => "Not running", _ => "Status unavailable" };
            label.Text = $"{status}  ·  {(long)duration.TotalHours}h {duration.Minutes}m {duration.Seconds}s tracked";
        }
    }
}
