using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Camembert.App.Controls;

/// <summary>
/// Carte à l'ombre douce. L'ombre est faite de quelques contours superposés : un DropShadowEffect transformerait
/// tout le contenu de la carte en image, texte et listes compris.
/// </summary>
public sealed class Card : Border
{
    const int Spread = 14;

    public static readonly DependencyProperty ShadowProperty = DependencyProperty.Register(nameof(Shadow), typeof(Brush), typeof(Card),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Couleur d'un seul contour, donc presque transparente ; null : pas d'ombre.</summary>
    public Brush? Shadow { get => (Brush?)GetValue(ShadowProperty); set => SetValue(ShadowProperty, value); }

    protected override void OnRender(DrawingContext context)
    {
        if (Shadow is { } shadow)
            for (int i = 2; i <= Spread; i += 2)
                context.DrawRoundedRectangle(shadow, null, new Rect(-i, 6 - i, ActualWidth + 2 * i, ActualHeight + 2 * i), CornerRadius.TopLeft + i, CornerRadius.TopLeft + i);
        base.OnRender(context);
    }
}
