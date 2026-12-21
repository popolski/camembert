using System.Windows;
using System.Windows.Controls;
using Camembert.App.Controls;
using Camembert.App.ViewModels;

namespace Camembert.App.Views;

public partial class BasketBar : UserControl
{
    public BasketBar() => InitializeComponent();

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool accepted = NodeDrag.Nodes(e) is not null;
        e.Effects = accepted ? DragDropEffects.Move : DragDropEffects.None;
        if (accepted) Highlight(true);
        e.Handled = true;
    }

    void OnDragLeave(object sender, DragEventArgs e) => Highlight(false);

    void OnDrop(object sender, DragEventArgs e)
    {
        Highlight(false);
        if (NodeDrag.Nodes(e) is { } nodes) (DataContext as MainViewModel)?.Collect(nodes);
        e.Handled = true;
    }

    void Highlight(bool on)
    {
        Plate.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, on ? "Accent" : "SecondaryText");
        Plate.Opacity = on ? 1 : 0.55;
    }
}
