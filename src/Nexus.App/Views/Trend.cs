using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Nexus.App.ViewModels;
using Windows.Foundation;

namespace Nexus.App.Views;

public sealed class Trend : Grid
{
    private readonly Microsoft.UI.Xaml.Shapes.Path line = new() { StrokeThickness = 2 };
    private double?[] values = [];

    public Trend()
    {
        Height = 58;
        for (int i = 0; i < 3; i++)
            Children.Add(new Border
            {
                Height = 1, Opacity = .25, Background = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                VerticalAlignment = (VerticalAlignment)i
            });
        line.Stroke = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"];
        Children.Add(line);
        SizeChanged += (_, _) => Plot();
        ActualThemeChanged += (_, _) => line.Stroke = (Brush)ResourcesForTheme();
    }

    private object ResourcesForTheme() => Application.Current.Resources["AccentTextFillColorPrimaryBrush"];

    public void Show(IEnumerable<double?> data)
    {
        values = data.ToArray();
        Plot();
    }

    private void Plot()
    {
        var geometry = new PathGeometry();
        PolyLineSegment? segment = null;
        double step = Math.Max(0, ActualWidth - 2) / (Dashboard.Limit - 1);
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is not double v || v < 0 || v > 100) { segment = null; continue; }
            var point = new Point(1 + (Dashboard.Limit - values.Length + i) * step, 57 - .56 * v);
            if (segment == null)
            {
                segment = new PolyLineSegment();
                var figure = new PathFigure { StartPoint = point, IsClosed = false, IsFilled = false };
                figure.Segments.Add(segment);
                geometry.Figures.Add(figure);
            }
            else segment.Points.Add(point);
        }
        line.Data = geometry;
    }
}
