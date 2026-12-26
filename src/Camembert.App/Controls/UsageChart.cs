using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Camembert.App.Themes;
using Camembert.Core.Services;

namespace Camembert.App.Controls;

/// <summary>
/// Espace occupé d'un disque au fil des analyses : une courbe, la capacité en pointillés, le détail au survol.
/// L'axe vertical ne part pas de zéro (il est gradué) : un disque presque plein varie peu en proportion.
/// </summary>
public sealed class UsageChart : FrameworkElement
{
    public static readonly DependencyProperty RecordsProperty = DependencyProperty.Register(nameof(Records), typeof(IReadOnlyList<ScanRecord>), typeof(UsageChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((UsageChart)d)._hovered = -1));
    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(nameof(Capacity), typeof(long), typeof(UsageChart),
        new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));
    public IReadOnlyList<ScanRecord>? Records { get => (IReadOnlyList<ScanRecord>?)GetValue(RecordsProperty); set => SetValue(RecordsProperty, value); }
    public long Capacity { get => (long)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }

    const double Left = 74, Right = 24, Top = 26, Bottom = 28;
    int _hovered = -1;

    public UsageChart() => ThemeService.Changed += InvalidateVisual;

    Rect Plot => new(Left, Top, Math.Max(ActualWidth - Left - Right, 1), Math.Max(ActualHeight - Top - Bottom, 1));

    double X(DateTime date)
    {
        var r = Records!;
        double span = (r[^1].Date - r[0].Date).TotalSeconds;
        return span <= 0 ? Plot.Left + Plot.Width / 2 : Plot.Left + Plot.Width * (date - r[0].Date).TotalSeconds / span;
    }

    protected override void OnRender(DrawingContext g)
    {
        g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // toute la surface réagit au survol
        if (Records is not { Count: > 0 } records || Capacity <= 0 || ActualWidth < 200) return;
        Brush Theme(string key) => (Brush)FindResource(key);
        Brush ink = Theme("Ink"), muted = Theme("SecondaryText"), accent = Theme("Accent"), grid = Theme("Track"), card = Theme("Canvas");
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Text(string s, Brush brush, double size = 12) =>
            new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, scale);

        double max = Math.Max(Capacity, records.Max(r => r.Used)), min = records.Min(r => r.Used); // partition réduite depuis : la courbe reste visible
        min = Math.Max(0, min - (max - min) * 0.25);
        double Y(double value) => Plot.Bottom - Plot.Height * (value - min) / Math.Max(max - min, 1);

        for (int i = 0; i <= 2; i++)
        {
            double value = min + (max - min) * i / 2, y = Y(value);
            var dash = i == 2 ? new Pen(muted, 1) { DashStyle = DashStyles.Dash } : new Pen(grid, 1);
            g.DrawLine(dash, new Point(Plot.Left, y), new Point(Plot.Right, y));
            var label = Text(SizeFormat.Format((long)value), muted);
            g.DrawText(label, new Point(Plot.Left - label.Width - 10, y - label.Height / 2));
        }
        var capacity = Text("Capacité", muted);
        g.DrawText(capacity, new Point(Plot.Right - capacity.Width, Y(max) - capacity.Height - 3));

        var points = records.Select(r => new Point(X(r.Date), Y(r.Used))).ToArray();
        if (points.Length > 1)
        {
            var line = new StreamGeometry();
            using (var path = line.Open()) { path.BeginFigure(points[0], false, false); path.PolyLineTo(points.Skip(1).ToList(), true, true); }
            g.DrawGeometry(null, new Pen(accent, 2) { LineJoin = PenLineJoin.Round }, line);
        }
        // Peu de mesures : chacune se voit. Beaucoup : seulement la dernière.
        for (int i = points.Length > 24 ? points.Length - 1 : 0; i < points.Length; i++) g.DrawEllipse(accent, new Pen(card, 2), points[i], 5, 5);

        var first = Text(records[0].Date.ToString("dd/MM/yyyy"), muted);
        g.DrawText(first, new Point(points.Length > 1 ? Plot.Left : points[0].X - first.Width / 2, Plot.Bottom + 8));
        if (points.Length > 1)
        {
            var end = Text(records[^1].Date.ToString("dd/MM/yyyy"), muted);
            g.DrawText(end, new Point(Plot.Right - end.Width, Plot.Bottom + 8));
        }

        if (_hovered < 0 || _hovered >= points.Length) return;
        var at = points[_hovered];
        g.DrawLine(new Pen(muted, 1), new Point(at.X, Plot.Top), new Point(at.X, Plot.Bottom));
        g.DrawEllipse(accent, new Pen(card, 2), at, 6, 6);
        var used = Text(SizeFormat.Format(records[_hovered].Used) + " occupés", ink, 13);
        used.SetFontWeight(FontWeights.SemiBold);
        var when = Text(records[_hovered].Date.ToString("dd/MM/yyyy HH:mm"), muted);
        double width = Math.Max(used.Width, when.Width) + 24, height = used.Height + when.Height + 18;
        double left = at.X + 12 + width > ActualWidth ? at.X - 12 - width : at.X + 12, top = Math.Clamp(at.Y - height / 2, 0, Math.Max(ActualHeight - height, 0));
        g.DrawRoundedRectangle(Theme("Canvas"), new Pen(Theme("PanelBorder"), 1), new Rect(left, top, width, height), 8, 8);
        g.DrawText(used, new Point(left + 12, top + 8));
        g.DrawText(when, new Point(left + 12, top + 10 + used.Height));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Records is not { Count: > 0 } records) return;
        double x = e.GetPosition(this).X;
        int nearest = Enumerable.Range(0, records.Count).MinBy(i => Math.Abs(X(records[i].Date) - x));
        if (nearest == _hovered) return;
        _hovered = nearest;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = -1;
        InvalidateVisual();
    }
}
