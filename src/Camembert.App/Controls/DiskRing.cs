using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Camembert.Core.Services;

namespace Camembert.App.Controls;

/// <summary>
/// Anneau de 0 à 100 : part occupée d'un disque. Avec <see cref="Segments"/>, cette part devient un petit camembert :
/// les dossiers de la racine, et leurs gros sous-dossiers sur un anneau extérieur plus fin.
/// </summary>
public sealed class DiskRing : FrameworkElement
{
    const double Thickness = 15, OuterThickness = 7, Gap = 2;

    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), 0.0, (d, e) => ((DiskRing)d).Animate((double)e.NewValue));
    public static readonly DependencyProperty StrokeProperty = Register<Brush?>(nameof(Stroke), null);
    public static readonly DependencyProperty TrackProperty = Register<Brush?>(nameof(Track), null);
    public static readonly DependencyProperty SegmentsProperty = Register<IReadOnlyList<SunburstSegment>?>(nameof(Segments), null);
    public static readonly DependencyProperty AnimatedProperty = Register(nameof(Animated), true);
    static readonly DependencyProperty ShownProperty = Register("Shown", 0.0);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    /// <summary>Angles sur un tour complet, ramenés à la part occupée ; vide : un seul arc de couleur <see cref="Stroke"/>.</summary>
    public IReadOnlyList<SunburstSegment>? Segments { get => (IReadOnlyList<SunburstSegment>?)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    /// <summary>Réglage de l'application ; sans effet si Windows a désactivé les animations.</summary>
    public bool Animated { get => (bool)GetValue(AnimatedProperty); set => SetValue(AnimatedProperty, value); }

    static DependencyProperty Register<T>(string name, T value, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(DiskRing), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    void Animate(double target)
    {
        BeginAnimation(ShownProperty, null);
        SetValue(ShownProperty, target);
        if (Animated && SystemParameters.ClientAreaAnimation)
            BeginAnimation(ShownProperty, new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(700))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    protected override void OnRender(DrawingContext context)
    {
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double outer = Math.Min(ActualWidth, ActualHeight) / 2 - OuterThickness / 2, radius = outer - OuterThickness / 2 - Gap - Thickness / 2;
        if (radius <= 0) return;
        context.DrawEllipse(null, new Pen(Track, Thickness), center, radius, radius);
        double turn = Math.Clamp((double)GetValue(ShownProperty), 0, 100) / 100;
        if (Segments is not { Count: > 0 } segments)
        {
            Arc(radius, 0, 360 * turn, new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            return;
        }
        foreach (var s in segments)
        {
            double r = s.Depth == 1 ? radius : outer, gap = Gap / r * 180 / Math.PI;
            Arc(r, s.Start * turn, s.Sweep * turn - gap, new Pen(Palette.Brush(s), s.Depth == 1 ? Thickness : OuterThickness));
        }

        void Arc(double r, double start, double sweep, Pen pen)
        {
            if (sweep < 0.5) return;
            if (sweep >= 359.9) { context.DrawEllipse(null, pen, center, r, r); return; }
            Point At(double degrees) => new(center.X + r * Math.Sin(degrees * Math.PI / 180), center.Y - r * Math.Cos(degrees * Math.PI / 180));
            var arc = new StreamGeometry();
            using (var g = arc.Open())
            {
                g.BeginFigure(At(start), false, false);
                g.ArcTo(At(start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            }
            context.DrawGeometry(null, pen, arc);
        }
    }
}
