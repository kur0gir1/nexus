using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nexus.App.ViewModels;
using Windows.Foundation;
using Windows.System;

namespace Nexus.App.Views;

public sealed partial class Trend : UserControl
{
    private ReadingSeries? series;
    private DateTimeOffset? inspected;
    private double? pointer;
    private string summary = "", interval = "";

    public Trend()
    {
        InitializeComponent();
        AutomationProperties.SetHelpText(this, "Use left and right arrows to inspect readings. Escape returns to the summary.");
    }

    public void ShowBattery(string label, IEnumerable<(DateTimeOffset Time, double? Value)> samples) =>
        Show(label, ReadingSeries.Battery(samples));

    public void Show(string label, ReadingSeries data)
    {
        series = data;
        AutomationProperties.SetName(this, label);
        var start = data.Start.ToLocalTime();
        var end = data.End.ToLocalTime();
        bool battery = data.Unit == ReadingUnit.Battery;
        interval = battery
            ? start == end ? $"{end:g}" : start.Date == end.Date ? $"{start:t} – {end:t}" : $"{start:M} – {end:M}"
            : $"{(end - start).TotalMinutes:0} min";
        summary = !data.HasValues ? "" : battery
            ? $"Low {data.Format(data.Minimum)}    High {data.Format(data.Maximum)}"
            : $"Avg {data.Format(data.Average)}    Peak {data.Format(data.Maximum)}";
        Top.Text = data.HasValues ? data.Format(data.Ceiling) : "";
        Bottom.Text = data.HasValues ? data.Format(0) : "";
        Empty.Visibility = data.HasValues ? Visibility.Collapsed : Visibility.Visible;
        IsTabStop = data.HasValues;
        Plot();
    }

    private double WidthPx => Math.Max(0, PlotArea.ActualWidth - 8);
    private double HeightPx => Math.Max(0, PlotArea.ActualHeight - 8);
    private double X(Reading p) => 4 + WidthPx * series!.Fraction(p.Time);
    private double Y(double v) => 4 + HeightPx * (1 - v / series!.Ceiling);
    private void Resized(object sender, SizeChangedEventArgs args) => Plot();

    private void Plot()
    {
        if (series == null) return;
        var outline = new PathGeometry();
        var shade = new PathGeometry();
        var dots = new GeometryGroup();
        var samples = series.Points;
        for (int i = 0; i < samples.Length;)
        {
            if (samples[i].Value is not double first) { i++; continue; }
            var start = new Point(X(samples[i]), Y(first));
            var last = start;
            var line = new PolyLineSegment();
            var fill = new PolyLineSegment();
            i++;
            while (i < samples.Length && !samples[i].BreakBefore && samples[i].Value is double value)
            {
                last = new Point(X(samples[i]), Y(value));
                line.Points.Add(last);
                fill.Points.Add(last);
                i++;
            }
            if (line.Points.Count == 0 || i == samples.Length)
                dots.Children.Add(new EllipseGeometry { Center = last, RadiusX = 3, RadiusY = 3 });
            if (line.Points.Count == 0) continue;
            outline.Figures.Add(new PathFigure { StartPoint = start, Segments = { line }, IsClosed = false });
            fill.Points.Add(new Point(last.X, Y(0)));
            fill.Points.Add(new Point(start.X, Y(0)));
            shade.Figures.Add(new PathFigure { StartPoint = start, Segments = { fill }, IsClosed = true, IsFilled = true });
        }
        Trace.Data = outline;
        Area.Data = shade;
        Dots.Data = dots;
        Inspect(pointer is double x ? series.Nearest(x) : Array.FindIndex(samples, p => p.Time == inspected));
    }

    private void Inspect(int index)
    {
        if (series == null) return;
        if (index < 0 || !series.HasValues)
        {
            inspected = null;
            Guide.Visibility = Marker.Visibility = Visibility.Collapsed;
            Range.Text = series.HasValues || series.Unit != ReadingUnit.Battery ? interval : "";
            Stats.Text = summary;
        }
        else
        {
            var point = series.Points[index];
            inspected = point.Time;
            Canvas.SetLeft(Guide, X(point));
            Guide.Height = PlotArea.ActualHeight;
            Guide.Visibility = Visibility.Visible;
            Marker.Visibility = point.Value.HasValue ? Visibility.Visible : Visibility.Collapsed;
            Canvas.SetLeft(Marker, X(point) - 5);
            Canvas.SetTop(Marker, Y(point.Value ?? 0) - 5);
            Range.Text = series.Unit == ReadingUnit.Battery ? $"{point.Time.ToLocalTime():G}" : $"{point.Time.ToLocalTime():T}";
            Stats.Text = series.Format(point.Value);
        }
        AutomationProperties.SetItemStatus(this, series.HasValues ? $"{Range.Text}   {Stats.Text}" : Empty.Text);
    }

    private void FocusPlot(object sender, PointerRoutedEventArgs args)
    {
        if (series?.HasValues != true) return;
        Focus(FocusState.Pointer);
        InspectPointer(sender, args);
    }

    private void InspectPointer(object sender, PointerRoutedEventArgs args)
    {
        if (series == null || WidthPx <= 0) return;
        pointer = (args.GetCurrentPoint(PlotArea).Position.X - 4) / WidthPx;
        Inspect(series.Nearest(pointer.Value));
    }

    private void StopInspecting(object sender, RoutedEventArgs args)
    {
        pointer = null;
        Inspect(-1);
    }

    private void InspectKey(object sender, KeyRoutedEventArgs args)
    {
        if (series?.HasValues != true) return;
        var points = series.Points;
        int current = Array.FindIndex(points, p => p.Time == inspected);
        int last = points.Length - 1;
        int index = args.Key switch
        {
            VirtualKey.Left => current < 0 ? last : Math.Max(0, current - 1),
            VirtualKey.Right => Math.Min(last, current + 1),
            VirtualKey.Home => 0,
            VirtualKey.End => last,
            VirtualKey.Escape => -1,
            _ => -2
        };
        if (index == -2) return;
        pointer = null;
        Inspect(index);
        args.Handled = true;
    }
}
