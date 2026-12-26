using System.Windows;
using System.Windows.Media;
using Camembert.Core.Services;
using SkiaSharp;

namespace Camembert.App.Controls;

/// <summary>Couleurs partagées par le diagramme et la liste, pour qu'un même élément ait la même teinte des deux côtés.</summary>
public static class Palette
{
    public static readonly Brush SmallItemBrush = Frozen(new SKColor(0x6B, 0x6F, 0x7A));

    /// <param name="hue">Teinte 0..1 de l'ancêtre de premier niveau ; négative = gris (regroupement).</param>
    public static SKColor Color(float hue, int depth, bool isDirectory, bool isGroup = false)
    {
        float lightness = Math.Min(49 + depth * 5, 74);
        if (hue < 0 || isGroup) return SKColor.FromHsl(220, 9, 46);
        return SKColor.FromHsl(hue * 360, isDirectory ? 63 : 43, lightness);
    }

    /// <summary>Petits éléments regroupés : la teinte de leur dossier, en sourdine, pour que le regard aille aux gros.</summary>
    public static SKColor GroupColor(float hue) => hue < 0 ? SKColor.FromHsl(220, 9, 50).WithAlpha(70) : SKColor.FromHsl(hue * 360, 45, 55).WithAlpha(75);

    public static Brush Brush(float hue, bool isDirectory) => Frozen(Color(hue, 1, isDirectory));

    /// <summary>Segment du petit camembert d'un disque.</summary>
    public static Brush Brush(SunburstSegment s) => Frozen(s.Node < 0 ? GroupColor(s.Hue) : Color(s.Hue, s.Depth, true));

    static readonly Dictionary<float, Brush> Tiles = [];
    /// <summary>Fond dégradé d'une pastille, lisible dans les deux thèmes sous un symbole blanc.</summary>
    public static Brush Tile(float hue)
    {
        if (Tiles.TryGetValue(hue, out var known)) return known;
        SKColor Tone(float lightness) => hue < 0 ? SKColor.FromHsl(218, 17, lightness) : SKColor.FromHsl(hue * 360, 68, lightness);
        var brush = new LinearGradientBrush(ToColor(Tone(62)), ToColor(Tone(48)), new Point(0, 0), new Point(0.6, 1));
        brush.Freeze();
        return Tiles[hue] = brush;
    }

    /// <summary>Nombre de types de fichiers qui reçoivent une couleur propre ; les suivants sont gris.</summary>
    public const int TypeColors = 16;

    /// <summary>Couleur d'un type de fichier selon son rang (0 = le plus volumineux) ; teintes espacées du nombre d'or.</summary>
    public static SKColor TypeColor(int rank) =>
        rank is >= 0 and < TypeColors ? SKColor.FromHsl(rank * 137.508f % 360, 58, rank < 8 ? 52 : 64) : SKColor.FromHsl(225, 6, 50);

    public static Brush TypeBrush(int rank) => Frozen(TypeColor(rank));

    static Brush Frozen(SKColor c)
    {
        var brush = new SolidColorBrush(ToColor(c));
        brush.Freeze();
        return brush;
    }

    static Color ToColor(SKColor c) => System.Windows.Media.Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);
}
