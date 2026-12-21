using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Camembert.App.Controls;

/// <summary>Anneau de 0 à 100 : part occupée d'un disque.</summary>
public sealed class DiskRing : FrameworkElement
{
    const double Thickness = 11;

    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), 0.0, (d, e) => ((DiskRing)d).Animate((double)e.NewValue));
    public static readonly DependencyProperty StrokeProperty = Register<Brush?>(nameof(Stroke), null);
    public static readonly DependencyProperty TrackProperty = Register<Brush?>(nameof(Track), null);
    public static readonly DependencyProperty AnimatedProperty = Register(nameof(Animated), true);
    static readonly DependencyProperty ShownProperty = Register("Shown", 0.0);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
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
        double radius = Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2;
        if (radius <= 0) return;
        context.DrawEllipse(null, new Pen(Track, Thickness), center, radius, radius);
        double sweep = Math.Clamp((double)GetValue(ShownProperty), 0, 100) * 3.6;
        if (sweep < 0.5) return;
        var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (sweep >= 359.9) { context.DrawEllipse(null, pen, center, radius, radius); return; }
        Point At(double degrees) => new(center.X + radius * Math.Sin(degrees * Math.PI / 180), center.Y - radius * Math.Cos(degrees * Math.PI / 180));
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(At(0), false, false);
            g.ArcTo(At(sweep), new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        context.DrawGeometry(null, pen, arc);
    }
}
