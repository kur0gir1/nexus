using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nexus.App.ViewModels;

namespace Nexus.App.Views;

public sealed partial class ReadingCard : UserControl
{
    public ReadingCard() => InitializeComponent();

    public static void Arrange(Grid grid, double width)
    {
        int count = grid.Children.Count;
        int columns = count == 3 && width >= 780 ? 3 : width >= 600 ? 2 : 1;
        if (grid.ColumnDefinitions.Count == columns) return;
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new());
        for (int i = 0; i < count; i++)
        {
            if (i % columns == 0) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var card = (ReadingCard)grid.Children[i];
            Grid.SetColumn(card, i % columns);
            Grid.SetRow(card, i / columns);
            Grid.SetColumnSpan(card, i == count - 1 ? columns - i % columns : 1);
        }
    }

    public void Show(string title, string glyph, string value, string detail, ReadingSeries history)
    {
        Title.Text = title;
        Icon.Glyph = glyph;
        Value.Text = value;
        Detail.Text = detail;
        Graph.Show($"{title} history", history);
    }
}
