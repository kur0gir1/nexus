using Microsoft.UI.Xaml.Controls;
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
}
