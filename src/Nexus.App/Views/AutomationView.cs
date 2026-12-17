using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Nexus.App.Services;

namespace Nexus.App.Views;

public sealed partial class AutomationView : UserControl
{
    private readonly ActivityMonitor monitor = ActivityMonitor.Current;
    private readonly Dictionary<ActivityTrigger, TextBlock> results = [];

    public AutomationView()
    {
        var master = new ToggleSwitch { Header = "Enable automation", IsOn = monitor.Rules.Enabled, IsEnabled = monitor.Ready };
        master.Toggled += (_, _) => monitor.EnableRules(master.IsOn);
        var layout = new StackPanel { Spacing = 12, Padding = new Thickness(0,0,0,24) };
        layout.Children.Add(master);
        layout.Children.Add(new TextBlock {
            Text = "Each enabled rule shows an in-app alert when its event occurs. Choose a power condition below. Game events use your library. Low battery uses the Devices threshold and yields to Devices alerts when those are on.",
            TextWrapping = TextWrapping.Wrap });
        foreach (var trigger in Enum.GetValues<ActivityTrigger>())
            layout.Children.Add(BuildRow(trigger));
        Content = new ScrollViewer { Content = layout };
        Loaded += (_, _) => { monitor.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => monitor.Changed -= Refresh;
    }

    private Border BuildRow(ActivityTrigger trigger)
    {
        var label = AlertRules.Label(trigger);
        var rule = monitor.Rules.Entries.GetValueOrDefault(trigger);
        var enabled = new ToggleSwitch { IsOn = rule?.Enabled == true, Header = label };
        var choices = Enum.GetValues<PowerCondition>().Where(c => AlertRules.Compatible(trigger, c)).ToArray();
        var condition = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(condition, $"Power condition for {label}");
        foreach (var choice in choices)
            condition.Items.Add(choice switch {
                PowerCondition.Always => "Any power source",
                PowerCondition.PluggedIn => "Only on AC power",
                _ => "Only on battery"
            });
        condition.SelectedIndex = Array.IndexOf(choices, rule?.Condition ?? PowerCondition.Always);
        void Apply()
        {
            if (condition.SelectedIndex >= 0)
                monitor.UpdateRule(trigger, new AlertRule(enabled.IsOn, choices[condition.SelectedIndex]));
        }
        enabled.Toggled += (_, _) => Apply();
        condition.SelectionChanged += (_, _) => Apply();
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
        results.Add(trigger, result);
        var row = new StackPanel { Spacing = 8, Children = { enabled, condition, result } };
        enabled.IsEnabled = condition.IsEnabled = monitor.Ready;
        return new Border { Style = (Style)Application.Current.Resources["Surface"], Child = row };
    }

    private void Refresh()
    {
        foreach (var (trigger, text) in results)
            text.Text = monitor.Rules.Result(trigger);
    }
}
