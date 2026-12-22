using System.Windows;
using System.Windows.Controls;
using Camembert.App.Controls;
using Camembert.App.ViewModels;

namespace Camembert.App.Views;

public partial class BasketBar : UserControl
{
    public BasketBar()
    {
        InitializeComponent();
        NodeDrag.Changed += OnDragChanged; // une seule zone, qui vit autant que la fenêtre
    }

    MainViewModel? Main => DataContext as MainViewModel;

    void OnDragChanged(int[]? nodes)
    {
        Invite.Visibility = nodes is null ? Visibility.Collapsed : Visibility.Visible;
        Idle.Visibility = nodes is null ? Visibility.Visible : Visibility.Hidden; // garde sa hauteur : le dessin ne bouge pas
        Highlight(false);
        if (nodes is null) return;
        string? problem = Main?.DropProblem(nodes);
        InviteIcon.Text = problem is null ? "\uE74D" : "\uE72E"; // corbeille ou cadenas
        InviteText.Text = problem ?? "Lâchez ici pour ajouter à la liste à supprimer";
        InviteText.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "Ink" : "WarningText");
        InviteIcon.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "Accent" : "WarningText");
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool accepted = NodeDrag.Nodes(e) is { } nodes && Main is { } main && main.DropProblem(nodes) is null;
        e.Effects = accepted ? DragDropEffects.Move : DragDropEffects.None;
        if (accepted) Highlight(true);
        e.Handled = true;
    }

    void OnDragLeave(object sender, DragEventArgs e) => Highlight(false);

    void OnDrop(object sender, DragEventArgs e)
    {
        Highlight(false);
        if (NodeDrag.Nodes(e) is { } nodes) Main?.Collect(nodes);
        e.Handled = true;
    }

    void Highlight(bool on)
    {
        Plate.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, on ? "Accent" : "SecondaryText");
        Plate.Opacity = on ? 1 : 0.55;
    }
}
