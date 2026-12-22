using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Camembert.Core.Models;
using Camembert.Core.Services;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using Camembert.App.Themes;

namespace Camembert.App.Controls;

/// <summary>
/// Diagramme sunburst. Le disque central est le dossier courant ; chaque anneau est un niveau.
/// Souris : clic sur un dossier = y entrer, sur des petits éléments regroupés = les voir dans la liste,
/// sur un fichier = le choisir, au centre = remonter ; glisser = emporter vers la
/// zone « à supprimer » ; clic droit = sélection puis menu contextuel. Molette : vers l'avant = entrer dans le dossier survolé,
/// vers l'arrière = remonter (la molette navigue, elle ne zoome pas).
/// Au repos, les segments sont dessinés une fois dans un SKPicture ; survol et sélection ne redessinent que
/// leur surbrillance. Un changement de dossier est animé pendant 250 ms, sauf si l'utilisateur ou Windows a coupé les animations.
/// </summary>
public sealed class SunburstControl : SKElement
{
    public const int NoNode = -1;
    const int CenterHit = -2;
    const double AnimationMilliseconds = 250;

    public static readonly DependencyProperty TreeProperty = Register<FileTree?>(nameof(Tree), null, (c, _) => c.DropPicture());
    public static readonly DependencyProperty SegmentsProperty = Register<IReadOnlyList<SunburstSegment>?>(nameof(Segments), null,
        (c, e) => c.OnSegmentsChanged((IReadOnlyList<SunburstSegment>?)e.OldValue));
    public static readonly DependencyProperty SelectedNodeProperty = Register(nameof(SelectedNode), NoNode, twoWay: true);
    public static readonly DependencyProperty HoveredNodeProperty = Register(nameof(HoveredNode), NoNode, twoWay: true);
    public static readonly DependencyProperty HoveredGroupProperty = Register(nameof(HoveredGroup), NoNode, twoWay: true);
    public static readonly DependencyProperty GroupCommandProperty = Register<ICommand?>(nameof(GroupCommand), null);
    public static readonly DependencyProperty EnterCommandProperty = Register<ICommand?>(nameof(EnterCommand), null);
    public static readonly DependencyProperty UpCommandProperty = Register<ICommand?>(nameof(UpCommand), null);
    public static readonly DependencyProperty AnimationsEnabledProperty = Register(nameof(AnimationsEnabled), true);

    public FileTree? Tree { get => (FileTree?)GetValue(TreeProperty); set => SetValue(TreeProperty, value); }
    public IReadOnlyList<SunburstSegment>? Segments { get => (IReadOnlyList<SunburstSegment>?)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public int SelectedNode { get => (int)GetValue(SelectedNodeProperty); set => SetValue(SelectedNodeProperty, value); }
    public int HoveredNode { get => (int)GetValue(HoveredNodeProperty); set => SetValue(HoveredNodeProperty, value); }
    /// <summary>Dossier dont les petits éléments regroupés sont survolés.</summary>
    public int HoveredGroup { get => (int)GetValue(HoveredGroupProperty); set => SetValue(HoveredGroupProperty, value); }
    /// <summary>Clic sur des petits éléments regroupés. Paramètre : leur dossier.</summary>
    public ICommand? GroupCommand { get => (ICommand?)GetValue(GroupCommandProperty); set => SetValue(GroupCommandProperty, value); }
    public ICommand? EnterCommand { get => (ICommand?)GetValue(EnterCommandProperty); set => SetValue(EnterCommandProperty, value); }
    public ICommand? UpCommand { get => (ICommand?)GetValue(UpCommandProperty); set => SetValue(UpCommandProperty, value); }
    /// <summary>Réglage de l'application ; les animations restent coupées si Windows a désactivé les siennes.</summary>
    public bool AnimationsEnabled { get => (bool)GetValue(AnimationsEnabledProperty); set => SetValue(AnimationsEnabledProperty, value); }

    public SunburstControl()
    {
        // Les surbrillances (blanches sur fond sombre, noires sur fond clair) dépendent du thème.
        ThemeService.Changed += () =>
        {
            DropPicture();
            InvalidateVisual();
        };
    }

    /// <summary>Couleur des surbrillances : blanc sur fond sombre, noir sur fond clair.</summary>
    static SKColor Ink(byte alpha) => ThemeService.IsDark ? new SKColor(255, 255, 255, alpha) : new SKColor(0, 0, 0, alpha);

    SKPicture? _picture;
    SKSizeI _pictureSize;
    bool _centerHovered;
    // Géométrie en pixels du dernier rendu, et facteur pixels / unités WPF.
    float _centerX, _centerY, _innerRadius, _outerRadius, _scale = 1;
    // Animation : position de départ de chaque élément déjà visible avant le changement de dossier.
    Dictionary<int, SunburstSegment>? _from;
    readonly Stopwatch _animationClock = new();

    static DependencyProperty Register<T>(string name, T defaultValue,
        Action<SunburstControl, DependencyPropertyChangedEventArgs>? changed = null, bool twoWay = false) =>
        DependencyProperty.Register(name, typeof(T), typeof(SunburstControl),
            new FrameworkPropertyMetadata(defaultValue,
                twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : FrameworkPropertyMetadataOptions.None,
                (d, e) =>
                {
                    var control = (SunburstControl)d;
                    changed?.Invoke(control, e);
                    control.InvalidateVisual();
                }));

    void DropPicture()
    {
        _picture?.Dispose();
        _picture = null;
    }

    void OnSegmentsChanged(IReadOnlyList<SunburstSegment>? old)
    {
        DropPicture();
        StopAnimation();
        _fromSpan = _span;
        _span = SpanNeeded();
        // Respecte le réglage Windows « Afficher les animations ».
        if (!AnimationsEnabled || !SystemParameters.ClientAreaAnimation || !IsVisible || old is not { Count: > 0 } || Segments is not { Count: > 0 }) return;
        _from = [];
        foreach (var segment in old)
            if (segment.Node != NoNode) _from[segment.Node] = segment;
        _animationClock.Restart();
        CompositionTarget.Rendering += OnAnimationFrame;
    }

    void OnAnimationFrame(object? sender, EventArgs e) => InvalidateVisual();

    void StopAnimation()
    {
        if (_from is null) return;
        _from = null;
        CompositionTarget.Rendering -= OnAnimationFrame;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var segments = Segments;
        var tree = Tree;
        if (tree is null || segments is null || ActualWidth <= 0) return;

        _scale = (float)(e.Info.Width / ActualWidth);
        _centerX = e.Info.Width / 2f;
        _centerY = e.Info.Height / 2f;
        float radius = Math.Min(e.Info.Width, e.Info.Height) / 2f - 6 * _scale;
        if (radius <= 20) return;
        _innerRadius = radius * 0.28f;
        _outerRadius = radius;

        if (_from is not null)
        {
            double progress = _animationClock.Elapsed.TotalMilliseconds / AnimationMilliseconds;
            if (progress < 1)
            {
                float t = (float)(1 - Math.Pow(1 - progress, 3)); // décélération
                _span = _fromSpan + (SpanNeeded() - _fromSpan) * t;
                DrawSegments(canvas, tree, segments, _from, t);
                return;
            }
            StopAnimation();
            _span = SpanNeeded();
        }

        if (_picture is null || _pictureSize != e.Info.Size)
        {
            DropPicture();
            using var recorder = new SKPictureRecorder();
            DrawSegments(recorder.BeginRecording(new SKRect(0, 0, e.Info.Width, e.Info.Height)), tree, segments, null, 1);
            DrawLabels(recorder.RecordingCanvas, tree, segments);
            _picture = recorder.EndRecording();
            _pictureSize = e.Info.Size;
        }
        canvas.DrawPicture(_picture);

        using var paint = new SKPaint { IsAntialias = true };
        if (_centerHovered && UpCommand?.CanExecute(null) == true)
        {
            paint.Color = Ink(28);
            canvas.DrawCircle(_centerX, _centerY, _innerRadius - 2 * _scale, paint);
        }
        int hovered = HoveredNode, selected = SelectedNode, group = HoveredGroup;
        if (hovered == NoNode && selected == NoNode && group == NoNode) return;
        foreach (var segment in segments)
        {
            bool lit = segment.Node == NoNode ? segment.GroupParent == group : segment.Node == hovered;
            if (!lit && (segment.Node == NoNode || segment.Node != selected)) continue;
            using var path = SegmentPath(segment.Start, segment.Sweep, segment.Depth);
            if (lit)
            {
                paint.Style = SKPaintStyle.Fill;
                paint.Color = Ink(ThemeService.IsDark ? (byte)60 : (byte)40);
                canvas.DrawPath(path, paint);
            }
            if (segment.Node != NoNode && segment.Node == selected)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 2 * _scale;
                paint.Color = Ink(255);
                canvas.DrawPath(path, paint);
            }
        }
    }

    /// <summary>
    /// Dessine tous les segments. Pendant une animation (<paramref name="from"/> non nul), un élément déjà visible
    /// glisse de son ancienne position vers la nouvelle ; un élément nouveau apparaît en fondu.
    /// </summary>
    void DrawSegments(SKCanvas canvas, FileTree tree, IReadOnlyList<SunburstSegment> segments, Dictionary<int, SunburstSegment>? from, float t)
    {
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        // Séparateurs « gommés » : laissent voir le fond de la fenêtre entre les segments.
        using var separator = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * _scale, BlendMode = SKBlendMode.Clear };

        fill.Color = Ink(ThemeService.IsDark ? (byte)18 : (byte)12);
        canvas.DrawCircle(_centerX, _centerY, _innerRadius - 2 * _scale, fill);
        foreach (var segment in segments)
        {
            bool isGroup = segment.Node == NoNode;
            var color = isGroup ? Palette.GroupColor(segment.Hue) : Palette.Color(segment.Hue, segment.Depth, tree.IsDirectory(segment.Node));
            float start = segment.Start, sweep = segment.Sweep, depth = segment.Depth;
            if (from is not null)
            {
                if (!isGroup && from.TryGetValue(segment.Node, out var old))
                {
                    start = old.Start + (start - old.Start) * t;
                    sweep = old.Sweep + (sweep - old.Sweep) * t;
                    depth = old.Depth + (depth - old.Depth) * t;
                }
                else
                    color = color.WithAlpha((byte)(color.Alpha * t));
            }
            fill.Color = color;
            separator.StrokeWidth = (segment.Depth > 2 ? 1 : 1.5f) * _scale;
            using var path = SegmentPath(start, sweep, depth);
            canvas.DrawPath(path, fill);
            canvas.DrawPath(path, separator);
        }
    }

    /// <summary>Nom, sur trois lignes au plus, puis taille, le long des arcs assez grands. Le reste se lit au survol et dans la liste.</summary>
    void DrawLabels(SKCanvas canvas, FileTree tree, IReadOnlyList<SunburstSegment> segments)
    {
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, 11.5f * _scale) { Subpixel = true, Hinting = SKFontHinting.None }; // sinon les lettres se chevauchent sur un arc
        using var paint = new SKPaint { IsAntialias = true };
        float line = 15 * _scale;
        foreach (var s in segments)
        {
            if (s.Node == NoNode && s.Depth > 1) continue; // nommé au survol seulement
            float inner = Radius(s.Depth - 1), outer = Radius(s.Depth), middle = (inner + outer) / 2;
            int capacity = (int)((outer - inner - 4 * _scale) / line);
            if (capacity < 1) continue;
            // Place disponible sur la ligne la plus proche du centre, donc valable pour toutes.
            float Room(int lines) => (middle - (lines - 1) * line / 2) * s.Sweep * MathF.PI / 180 - 9 * _scale;

            bool isGroup = s.Node == NoNode;
            string name = isGroup ? SunburstLayout.GroupName(tree, s.GroupParent, s.GroupCount) : ShortName.Of(tree.Name(s.Node));
            List<string>? lines = null;
            for (int count = 1; lines is null && count <= Math.Min(3, capacity); count++) lines = Wrap(name, count, Room(count), font);
            if (lines is null)
            {
                string cut = name;
                while (cut.Length > 1 && font.MeasureText(cut) > Room(1)) cut = cut[..^2].TrimEnd() + "…";
                if (cut.Length < 9) continue; // trop coupé pour dire quelque chose
                lines = [cut];
            }
            string size = SizeFormat.Format(isGroup ? tree.ChildrenBySize(s.GroupParent)[^s.GroupCount..].Sum(tree.Size) : tree.Size(s.Node));
            if (lines.Count < capacity && font.MeasureText(size) <= Room(lines.Count + 1)) lines.Add(size);

            // Encre sombre ou blanche selon la clarté de l'arc ; celle du thème sur un regroupement, presque transparent.
            var arc = isGroup ? default : Palette.Color(s.Hue, s.Depth, tree.IsDirectory(s.Node));
            paint.Color = isGroup ? Ink(170) : 0.299 * arc.Red + 0.587 * arc.Green + 0.114 * arc.Blue > 125 ? new SKColor(0x0A, 0x0F, 0x1C) : SKColors.White;

            // Moitié basse : texte tracé dans l'autre sens, pour ne pas être à l'envers ; sa première ligne est alors côté centre.
            bool flip = (s.Start + s.Sweep / 2) is > 90 and < 270;
            float sweep = Math.Min(s.Sweep, 359);
            for (int i = 0; i < lines.Count; i++)
            {
                float baseline = middle + (flip ? -1 : 1) * ((lines.Count - 1) / 2f - i) * line + (flip ? 1 : -1) * 4 * _scale;
                using var builder = new SKPathBuilder();
                builder.AddArc(Square(baseline), flip ? s.Start - 90 + sweep : s.Start - 90, flip ? -sweep : sweep);
                using var path = builder.Detach();
                canvas.DrawTextOnPath(lines[i], path, SKPoint.Empty, false, SKTextAlign.Center, font, paint);
            }
        }
    }

    /// <summary>Répartit les mots d'un nom sur <paramref name="count"/> lignes au plus ; null si ça ne tient pas en entier.</summary>
    static List<string>? Wrap(string name, int count, float room, SKFont font)
    {
        List<string> lines = [""];
        foreach (string word in name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string longer = lines[^1].Length == 0 ? word : lines[^1] + " " + word;
            if (font.MeasureText(longer) <= room) lines[^1] = longer;
            else if (lines[^1].Length > 0 && lines.Count < count && font.MeasureText(word) <= room) lines.Add(word);
            else return null;
        }
        return lines;
    }

    // Épaisseur relative des anneaux : les premiers portent les noms, les derniers ne donnent plus qu'un aperçu.
    static readonly float[] RingWeights = [1f, 0.8f, 0.55f, 0.32f, 0.22f];

    /// <summary>Rayon extérieur de l'anneau <paramref name="depth"/> (0 = disque central) ; fractionnaire pendant une animation.</summary>
    float Radius(float depth)
    {
        return _innerRadius + (_outerRadius - _innerRadius) * Weight(depth) / _span;
    }

    static float Weight(float depth)
    {
        float sum = 0;
        for (int i = 0; i < RingWeights.Length; i++) sum += RingWeights[i] * Math.Clamp(depth - i, 0, 1);
        return sum;
    }

    // Poids total des anneaux présents : un dossier peu profond remplit quand même la place. Au moins trois, sinon ils seraient énormes.
    float _span = Weight(3), _fromSpan;
    float SpanNeeded() => Weight(Math.Max(3, Segments is { Count: > 0 } segments ? segments.Max(s => s.Depth) : 0));

    /// <param name="depth">Niveau de l'anneau, 1 = contre le disque central ; fractionnaire pendant une animation.</param>
    SKPath SegmentPath(float startAngle, float sweep, float depth)
    {
        float inner = Radius(depth - 1), outer = Radius(depth);
        using var path = new SKPathBuilder();
        if (sweep >= 359.9f)
        {
            path.FillType = SKPathFillType.EvenOdd;
            path.AddCircle(_centerX, _centerY, outer);
            path.AddCircle(_centerX, _centerY, inner);
            return path.Detach();
        }
        float start = startAngle - 90; // Skia : 0° à droite ; le diagramme commence en haut
        path.ArcTo(Square(outer), start, sweep, true);
        path.ArcTo(Square(inner), start + sweep, -sweep, false);
        path.Close();
        return path.Detach();
    }

    SKRect Square(float radius) => new(_centerX - radius, _centerY - radius, _centerX + radius, _centerY + radius);

    /// <summary>Indice du segment sous le pointeur, <see cref="CenterHit"/> pour le disque central, sinon -1.</summary>
    int HitTest(Point position)
    {
        var segments = Segments;
        if (segments is null || _outerRadius <= 0) return -1;
        double dx = position.X * _scale - _centerX, dy = position.Y * _scale - _centerY;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance < _innerRadius) return CenterHit;
        int depth = 1;
        while (depth <= SunburstLayout.MaxDepth && distance >= Radius(depth)) depth++;
        double angle = Math.Atan2(dx, -dy) * 180 / Math.PI; // 0 = haut, sens horaire
        if (angle < 0) angle += 360;
        for (int i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            if (s.Depth == depth && angle >= s.Start && angle < s.Start + s.Sweep) return i;
        }
        return -1;
    }

    int GroupAt(Point position) => HitTest(position) is >= 0 and var hit ? Segments![hit].GroupParent : NoNode;
    int NodeAt(Point position) => HitTest(position) is >= 0 and var hit ? Segments![hit].Node : NoNode;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed != NoNode && e.LeftButton == MouseButtonState.Pressed && NodeDrag.Started(_pressedAt, e.GetPosition(this)))
        {
            int node = _pressed;
            _pressed = NoNode;
            SetCurrentValue(SelectedNodeProperty, node);
            NodeDrag.Start(this, [node], Tree!);
            return;
        }
        int hit = HitTest(e.GetPosition(this));
        bool center = hit == CenterHit;
        if (center != _centerHovered)
        {
            _centerHovered = center;
            InvalidateVisual();
        }
        int over = hit >= 0 ? Segments![hit].Node : NoNode, group = hit >= 0 ? Segments![hit].GroupParent : NoNode;
        Cursor = center && UpCommand?.CanExecute(null) == true || group != NoNode || over != NoNode && Tree?.IsDirectory(over) == true ? Cursors.Hand : null;
        SetCurrentValue(HoveredGroupProperty, group);
        SetCurrentValue(HoveredNodeProperty, over);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _centerHovered = false;
        SetCurrentValue(HoveredGroupProperty, NoNode);
        SetCurrentValue(HoveredNodeProperty, NoNode);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = _pressedGroup = NoNode;
        if (e.ClickCount > 1) return; // double-clic par habitude : le premier clic est déjà entré, ne pas descendre deux fois
        if (HitTest(e.GetPosition(this)) == CenterHit)
        {
            GoUp();
            return;
        }
        _pressed = NodeAt(e.GetPosition(this));
        _pressedGroup = GroupAt(e.GetPosition(this));
        _pressedAt = e.GetPosition(this);
        if (_pressed == NoNode) SetCurrentValue(SelectedNodeProperty, NoNode);
    }

    // Élément sous le bouton gauche enfoncé : clic s'il est relâché sur place, sinon glisser.
    int _pressed = NoNode, _pressedGroup = NoNode;
    Point _pressedAt;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        int node = _pressed, group = _pressedGroup;
        _pressed = _pressedGroup = NoNode;
        if (group != NoNode && group == GroupAt(e.GetPosition(this))) GroupCommand?.Execute(group);
        if (node == NoNode || node != NodeAt(e.GetPosition(this))) return;
        if (Tree?.IsDirectory(node) == true) EnterCommand?.Execute(node);
        else SetCurrentValue(SelectedNodeProperty, node);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        SetCurrentValue(SelectedNodeProperty, NodeAt(e.GetPosition(this))); // le menu contextuel agit sur la sélection
    }

    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
        base.OnContextMenuOpening(e);
        if (SelectedNode == NoNode) e.Handled = true; // clic droit dans le vide : pas de menu
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        if (e.Delta < 0)
        {
            GoUp();
            return;
        }
        int node = NodeAt(e.GetPosition(this));
        if (node != NoNode && Tree?.IsDirectory(node) == true) EnterCommand?.Execute(node);
    }

    void GoUp()
    {
        if (UpCommand?.CanExecute(null) == true) UpCommand.Execute(null);
    }
}
