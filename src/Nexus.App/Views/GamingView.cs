using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Nexus.App.Services;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;

namespace Nexus.App.Views;

public sealed partial class GamingView : UserControl
{
    private readonly ActivityMonitor monitor = ActivityMonitor.Current;
    private readonly Grid library = new() { RowSpacing = 12, ColumnSpacing = 12 };
    private readonly Grid results = new() { RowSpacing = 12, ColumnSpacing = 12 };
    private readonly TextBlock heading = Heading("Game library");
    private readonly TextBlock found = Heading("Discovered on this PC");
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox search = new() { PlaceholderText = "Search games or sources" };
    private readonly Button scan = new() { Content = "Scan PC", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
    private readonly Button folder = new() { Content = "Scan folder" };
    private readonly Button choose = new() { Content = "Add .exe" };
    private readonly Button addAll = new() { Content = "Add all" };
    private readonly Button more = new() { Content = "Show more games", Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, DiscoveredGame> manual = new();
    private readonly Dictionary<string, DiscoveredGame> catalog = new();
    private readonly Dictionary<TrackedGame, TextBlock> labels = new();
    private readonly Dictionary<string, Task<ImageSource?>> artwork = new();
    private readonly Dictionary<string, DiscoveredGame> clients = new();
    private readonly SemaphoreSlim loaders = new(4);
    private CancellationTokenSource? scanning;
    private DiscoveredGame[] detected = [], matches = [];
    private TrackedGame[] tracked = [];
    private PowerPlan[]? plans;
    private bool scanned, batching;
    private int columns = 1, visibleCount = 36;

    private static TextBlock Heading(string text) => new()
    {
        Text = text, Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"]
    };

    public GamingView(IntPtr hwnd)
    {
        AutomationProperties.SetName(search, search.PlaceholderText);
        AutomationProperties.SetName(choose, "Add game executable");
        choose.Click += async (_, _) =>
        {
            choose.IsEnabled = false;
            try
            {
                var picker = new FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.FileTypeFilter.Add(".exe");
                var file = await picker.PickSingleFileAsync();
                if (file != null)
                {
                    if (!GameScanner.IsLocal(file.Path)) { status.Text = "Choose a game on a local fixed drive."; return; }
                    var item = catalog.GetValueOrDefault(TrackedGame.Key(file.Path)) ??
                        new DiscoveredGame(Path.GetFileNameWithoutExtension(file.Path), "Local", file.Path);
                    manual[item.Identity] = catalog[item.Identity] = item;
                    Register([item]);
                }
            }
            catch (Exception) { status.Text = "Couldn’t open this file. Choose an accessible local .exe."; }
            finally { choose.IsEnabled = monitor.Ready && scanning == null; }
        };
        folder.Click += async (_, _) =>
        {
            folder.IsEnabled = false;
            try
            {
                var picker = new FolderPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                picker.FileTypeFilter.Add("*");
                if (await picker.PickSingleFolderAsync() is { } selected) await RunScanAsync(selected.Path);
            }
            catch (Exception) { status.Text = "Couldn’t open this folder. Choose an accessible local games folder."; }
            finally { folder.IsEnabled = monitor.Ready && scanning == null; }
        };
        scan.Click += async (_, _) =>
        {
            if (scanning != null) scanning.Cancel();
            else await RunScanAsync();
        };
        addAll.Click += (_, _) => Register(matches);
        search.TextChanged += (_, _) => { visibleCount = 36; Render(); };
        more.Click += (_, _) => { visibleCount += 36; Render(); };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { scan, folder, choose } };
        var toolbar = new Grid { ColumnSpacing = 10, RowSpacing = 8, Children = { search, actions } };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition());
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(actions, 1);
        toolbar.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 600;
            Grid.SetColumn(actions, narrow ? 0 : 1);
            Grid.SetRow(actions, narrow ? 1 : 0);
            int count = Math.Clamp((int)((e.NewSize.Width + 12) / 242), 1, 6);
            if (columns == count) return;
            columns = count;
            LayoutCards(library);
            LayoutCards(results);
        };
        var subhead = new Grid { Children = { found, addAll } };
        addAll.HorizontalAlignment = HorizontalAlignment.Right;
        found.VerticalAlignment = VerticalAlignment.Center;
        found.Margin = new Thickness(0, 0, 108, 0);
        found.TextWrapping = TextWrapping.Wrap;
        Content = new ScrollViewer
        {
            Content = new StackPanel { Spacing = 12, Padding = new Thickness(0, 0, 12, 24), Children = {
                heading,
                new TextBlock { Text = "Add a game to track playtime. Optional power profiles apply on launch and restore on exit.", TextWrapping = TextWrapping.Wrap },
                toolbar, status, library, subhead, results, more
            }}
        };
        Loaded += async (_, _) =>
        {
            plans = null;
            monitor.Changed += Refresh;
            Render();
            if (!scanned && monitor.Ready && !Environment.GetCommandLineArgs().Contains("--smoke-test"))
                await RunScanAsync();
        };
        Unloaded += (_, _) => { monitor.Changed -= Refresh; scanning?.Cancel(); };
    }

    private async Task RunScanAsync(string? root = null)
    {
        if (scanning != null) return;
        using var cancellation = scanning = new CancellationTokenSource();
        scan.Content = "Cancel";
        choose.IsEnabled = folder.IsEnabled = addAll.IsEnabled = false;
        status.Text = root == null ? "Checking installed game libraries…" : "Checking the selected folder…";
        try
        {
            var games = await GameScanner.ScanAsync(cancellation.Token, root);
            cancellation.Token.ThrowIfCancellationRequested();
            if (root == null) { detected = games; scanned = true; }
            else foreach (var game in games) manual[game.Identity] = game;
            catalog.Clear();
            foreach (var game in detected.Concat(manual.Values)) catalog.TryAdd(game.Identity, game);
            clients.Clear();
            foreach (var game in detected)
                if (game.Client is { } client) clients.TryAdd(client.Identity, client);
            artwork.Clear();
            AppLog.Current.Write("Gaming", $"Scan found {games.Length} installed games");
            status.Text = games.Length == 0 ? "No games found here. Try another folder or choose an .exe."
                : $"Found {games.Length} {(games.Length == 1 ? "game" : "games")} in this scan.";
        }
        catch (OperationCanceledException) { status.Text = "Scan canceled."; }
        catch (ArgumentException) { status.Text = "Select a games folder on a local drive, below the drive root."; }
        catch (Exception) { status.Text = "Couldn’t complete the scan. Try a different folder."; }
        finally
        {
            scanning = null;
            scan.Content = "Scan PC";
            Render();
        }
    }

    private void Register(IEnumerable<DiscoveredGame> items)
    {
        int added = 0;
        string? error = null;
        batching = true;
        try
        {
            foreach (var game in items)
            {
                if (!GameScanner.IsLocal(game.ExecutablePath) || !File.Exists(game.ExecutablePath))
                {
                    error = $"Could not find {game.Title}. Try scanning again.";
                    break;
                }
                error = monitor.Register(game.ExecutablePath, game.Title, game.Source);
                if (error != null) break;
                added++;
            }
        }
        finally { batching = false; }
        status.Text = ((added == 0 ? "" : $"Added {added} {(added == 1 ? "game" : "games")}. ") + error).Trim();
        Render();
    }

    private void LayoutCards(Grid grid)
    {
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < grid.Children.Count; i++)
        {
            if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow((FrameworkElement)grid.Children[i], i / columns);
            Grid.SetColumn((FrameworkElement)grid.Children[i], i % columns);
        }
    }

    private void Render()
    {
        tracked = monitor.Games.ToArray();
        scan.IsEnabled = monitor.Ready;
        choose.IsEnabled = folder.IsEnabled = monitor.Ready && scanning == null;
        if (!monitor.Ready) status.Text = "Monitoring unavailable.";
        string query = search.Text.Trim();
        bool Match(DiscoveredGame g) => $"{g.Title} {g.Source} {Path.GetFileName(g.ExecutablePath)}".Contains(query, StringComparison.OrdinalIgnoreCase);
        labels.Clear();
        library.Children.Clear();
        results.Children.Clear();
        if (tracked.Length > 0 && plans == null)
        {
            try
            {
                var (active, others) = PowerProvider.ReadPlans();
                plans = (active != null ? new[] { active }.Concat(others) : others).OrderBy(p => p.Name).ToArray();
            }
            catch (Exception) { }
        }
        foreach (var game in tracked)
        {
            var item = catalog.GetValueOrDefault(game.Identity) ?? clients.GetValueOrDefault(game.Identity);
            string name = item?.Title ?? game.Title ?? Path.GetFileNameWithoutExtension(game.Name);
            string source = item?.Source ?? game.Source ?? "Local";
            if (!$"{name} {source} {game.Name}".Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (tracked.Count(g => g.Name.Equals(game.Name, StringComparison.OrdinalIgnoreCase)) > 1)
                name += $" · {game.Identity[..8]}";
            var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
            labels.Add(game, label);
            var details = new StackPanel { Spacing = 8, Children = { label, Profile(game, plans ?? [], name) } };
            var remove = new Button { Content = "Remove" };
            AutomationProperties.SetName(remove, $"Remove {name}");
            remove.Click += async (_, _) =>
            {
                var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = $"Remove {name}?",
                    Content = "This deletes saved playtime and stops tracking this entry. Your files stay in place.",
                    CloseButtonText = "Cancel", PrimaryButtonText = "Remove", DefaultButton = ContentDialogButton.Close };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    monitor.Remove(game);
                    status.Text = $"Removed {name}.";
                }
            };
            details.Children.Add(remove);
            library.Children.Add(Card(name, source, game.Name, item, details));
        }
        heading.Text = tracked.Length == 0 ? "Game library" : $"Game library  ·  {tracked.Length}";
        library.Visibility = labels.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        matches = catalog.Values.Where(g => !tracked.Any(t => t.Identity == g.Identity) && Match(g))
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        found.Text = matches.Length > 0 ? $"Discovered  ·  {matches.Length}" :
            query.Length > 0 ? "No matching discoveries" : catalog.Count > 0 ? "All games added" : "Discovered on this PC";
        addAll.Content = query.Length == 0 ? "Add all" : "Add results";
        addAll.IsEnabled = monitor.Ready && scanning == null && matches.Length > 0;
        addAll.Visibility = matches.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var game in matches.Take(visibleCount))
        {
            var add = new Button { Content = "Add game", HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = monitor.Ready };
            AutomationProperties.SetName(add, $"Add {game.Title}");
            add.Click += (_, _) => Register([game]);
            results.Children.Add(Card(game.Title, game.Source, Path.GetFileName(game.ExecutablePath), game, add));
        }
        more.Visibility = matches.Length > visibleCount ? Visibility.Visible : Visibility.Collapsed;
        LayoutCards(library);
        LayoutCards(results);
        Refresh();
    }

    private ComboBox Profile(TrackedGame game, PowerPlan[] plans, string title)
    {
        var profile = new ComboBox { Header = "Power profile on launch", HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(profile, $"Power profile for {title}");
        profile.Items.Add("No profile change");
        int selected = 0;
        for (int i = 0; i < plans.Length; i++)
        {
            profile.Items.Add(plans[i].Name);
            if (string.Equals(game.PowerPlanId, plans[i].Id.ToString("D"), StringComparison.OrdinalIgnoreCase)) selected = i + 1;
        }
        profile.SelectedIndex = selected;
        profile.SelectionChanged += (_, _) =>
        {
            int idx = profile.SelectedIndex;
            if (idx >= 0) monitor.SetGamePowerPlan(game, idx > 0 && idx <= plans.Length ? plans[idx - 1].Id.ToString("D") : null);
        };
        return profile;
    }

    private Border Card(string name, string source, string exe, DiscoveredGame? item, FrameworkElement controls)
    {
        var banner = new Grid { Height = 106, CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(25, 80, 142, 196)) };
        var icon = new FontIcon { Glyph = "\uE7FC", FontSize = 40 };
        banner.Children.Add(icon);
        if (item != null)
        {
            var image = new Image { Stretch = item.Artwork == null ? Stretch.Uniform : Stretch.UniformToFill,
                Height = item.Artwork == null ? 68 : 106 };
            banner.Children.Add(image);
            image.Loaded += async (_, _) =>
            {
                if (!artwork.TryGetValue(item.Identity, out var load)) artwork[item.Identity] = load = LoadArtAsync(item);
                if (await load is { } bitmap && image.IsLoaded)
                {
                    if (bitmap is WriteableBitmap)
                    {
                        image.Height = 68;
                        image.Stretch = Stretch.Uniform;
                    }
                    image.Source = bitmap;
                    icon.Visibility = Visibility.Collapsed;
                }
            };
        }
        var title = new TextBlock { Text = name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis };
        var meta = new TextBlock { Text = $"{source}  ·  {exe}", TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
        ToolTipService.SetToolTip(title, name);
        ToolTipService.SetToolTip(meta, item?.ExecutablePath ?? exe);
        return new Border { Style = (Style)Application.Current.Resources["Surface"], Padding = new Thickness(12),
            Child = new StackPanel { Spacing = 8, Children = { banner, new StackPanel { Spacing = 2, Children = { title, meta } }, controls } } };
    }

    private async Task<ImageSource?> LoadArtAsync(DiscoveredGame game)
    {
        await loaders.WaitAsync();
        try
        {
            if (game.Artwork != null && await Task.Run(() => GameScanner.IsLocal(game.Artwork)))
            {
                try
                {
                    var file = await StorageFile.GetFileFromPathAsync(game.Artwork);
                    using var stream = await file.OpenReadAsync();
                    if (stream.Size is > 0 and <= 8 * 1024 * 1024)
                    {
                        var cover = new BitmapImage { DecodePixelWidth = 460 };
                        await cover.SetSourceAsync(stream);
                        return cover;
                    }
                }
                catch (Exception) { /* A removed or corrupt header can fall back to the executable. */ }
            }
            if (await Task.Run(() => GameIcon.Read(game.ExecutablePath)) is { } pixels)
            {
                var bitmap = new WriteableBitmap(GameIcon.Size, GameIcon.Size);
                using var buffer = bitmap.PixelBuffer.AsStream();
                buffer.Write(pixels);
                bitmap.Invalidate();
                return bitmap;
            }
            if (!await Task.Run(() => GameScanner.IsLocal(game.ExecutablePath))) return null;
            var executable = await StorageFile.GetFileFromPathAsync(game.ExecutablePath);
            using var icon = await executable.GetThumbnailAsync(ThumbnailMode.SingleItem, 128);
            if (icon == null) return null;
            var image = new BitmapImage { DecodePixelWidth = 128 };
            await image.SetSourceAsync(icon);
            return image;
        }
        catch (Exception) { return null; }
        finally { loaders.Release(); }
    }

    private void Refresh()
    {
        if (batching) return;
        if (!monitor.Games.SequenceEqual(tracked)) { Render(); return; }
        foreach (var (game, label) in labels)
        {
            var duration = TimeSpan.FromMilliseconds(game.Milliseconds);
            string state = game.Active switch { true => "Running", false => "Not running", _ => "Status unavailable" };
            label.Text = $"{state}  ·  {(long)duration.TotalHours}h {duration.Minutes}m {duration.Seconds}s";
        }
    }
}
