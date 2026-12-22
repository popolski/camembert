using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Camembert.Core.Models;
using Camembert.Core.Services;

namespace Camembert.App.Controls;

/// <summary>
/// Glisser des éléments vers la zone « à supprimer ». Le format est propre à Camembert et ne porte que des identifiants :
/// lâcher ailleurs (Explorateur, autre application) ne déplace ni ne copie jamais rien.
/// </summary>
public static class NodeDrag
{
    const string Format = "Camembert.Elements";

    /// <summary>Début (identifiants glissés) et fin (null) d'un glisser, pour que la zone de dépôt réagisse aussitôt.</summary>
    public static event Action<int[]?>? Changed;

    public static bool Started(Point from, Point to) =>
        Math.Abs(to.X - from.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(to.Y - from.Y) >= SystemParameters.MinimumVerticalDragDistance;

    public static void Start(UIElement source, int[] nodes, FileTree tree)
    {
        if (nodes.Length == 0) return;
        var label = Label(nodes, tree);
        var toDip = PresentationSource.FromVisual(source)?.CompositionTarget?.TransformFromDevice ?? default;
        void Follow(object sender, GiveFeedbackEventArgs e)
        {
            if (!GetCursorPos(out var cursor)) return;
            var at = toDip.Transform(new Point(cursor.X, cursor.Y));
            // À côté du pointeur, jamais dessous : l'étiquette cacherait la zone de dépôt à Windows.
            label.HorizontalOffset = at.X + 16;
            label.VerticalOffset = at.Y + 14;
            label.IsOpen = true;
        }
        source.GiveFeedback += Follow;
        Changed?.Invoke(nodes);
        try { DragDrop.DoDragDrop(source, new DataObject(Format, nodes), DragDropEffects.Move); }
        finally
        {
            source.GiveFeedback -= Follow;
            label.IsOpen = false;
            Changed?.Invoke(null);
        }
    }

    public static int[]? Nodes(DragEventArgs e) => e.Data.GetDataPresent(Format) ? e.Data.GetData(Format) as int[] : null;

    /// <summary>Étiquette qui suit le pointeur : ce qui est tenu, et sa taille.</summary>
    static Popup Label(int[] nodes, FileTree tree)
    {
        string what = nodes.Length == 1 ? ShortName.Of(tree.Name(nodes[0])) : $"{SizeFormat.Count(nodes.Length)} éléments";
        var text = new TextBlock { Text = $"{what}   {SizeFormat.Format(nodes.Sum(tree.Size))}", FontWeight = FontWeights.SemiBold, MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
        var plate = new Border { Child = text, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 6, 14, 6) };
        plate.SetResourceReference(Border.BackgroundProperty, "AccentFill");
        return new Popup { Child = plate, Placement = PlacementMode.AbsolutePoint, AllowsTransparency = true, IsHitTestVisible = false };
    }

    struct Pixel { public int X, Y; }
    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Pixel point);
}
