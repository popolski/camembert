using System.Windows;

namespace Camembert.App.Controls;

/// <summary>
/// Glisser des éléments vers la zone « à supprimer ». Le format est propre à Camembert et ne porte que des identifiants :
/// lâcher ailleurs (Explorateur, autre application) ne déplace ni ne copie jamais rien.
/// </summary>
public static class NodeDrag
{
    const string Format = "Camembert.Elements";

    public static bool Started(Point from, Point to) =>
        Math.Abs(to.X - from.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(to.Y - from.Y) >= SystemParameters.MinimumVerticalDragDistance;

    public static void Start(DependencyObject source, int[] nodes)
    {
        if (nodes.Length > 0) DragDrop.DoDragDrop(source, new DataObject(Format, nodes), DragDropEffects.Move);
    }

    public static int[]? Nodes(DragEventArgs e) => e.Data.GetDataPresent(Format) ? e.Data.GetData(Format) as int[] : null;
}
