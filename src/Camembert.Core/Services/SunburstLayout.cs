using Camembert.Core.Models;

namespace Camembert.Core.Services;

/// <summary>
/// Segment d'anneau. Angles en degrés, 0 = haut, sens horaire. <see cref="Hue"/> (0..1) : une teinte par élément de premier
/// niveau, que tout son contenu garde ; négative = gris. <see cref="Node"/> vaut -1 pour le regroupement des
/// <see cref="GroupCount"/> plus petits éléments du dossier <see cref="GroupParent"/> (-1 pour un élément ordinaire).
/// </summary>
public readonly record struct SunburstSegment(int Node, int Depth, float Start, float Sweep, float Hue, int GroupParent = -1, int GroupCount = 0);

/// <summary>Petit camembert d'une analyse passée. <see cref="SunburstSegment.Node"/> est ici un rang, valable aussi dans <see cref="Top"/> au premier anneau.</summary>
public sealed record DiskOutline(List<SunburstSegment> Segments, List<(string Name, long Size)> Top);

/// <summary>Modèle graphique du sunburst, calculé une fois par navigation puis mis en cache par l'appelant.</summary>
public static class SunburstLayout
{
    public const int MaxDepth = 5;     // les derniers anneaux sont dessinés plus fins (voir SunburstControl)
    public const float MinSweep = 3f; // en dessous, les éléments sont regroupés : pas de lamelles illisibles

    // Dégradé continu autour du cercle, à partir du bleu : deux voisins se ressemblent, deux gros éléments se distinguent.
    const float FirstHue = 170, WholeCircle = 330;

    public static List<SunburstSegment> Build(FileTree tree, int root)
    {
        var segments = new List<SunburstSegment>();
        if (tree.Size(root) > 0) AddChildren(tree, root, 1, 0f, 360f, -1f, segments);
        return segments;
    }

    /// <summary>Deux anneaux d'après le résumé d'une analyse (<see cref="ScanRecord.Folders"/>), aux mêmes teintes que le diagramme complet.</summary>
    public static DiskOutline Outline(Dictionary<string, long> folders)
    {
        var inside = folders.ToLookup(f => f.Key.LastIndexOf('\\') is >= 0 and var i ? f.Key[..i] : "", StringComparer.OrdinalIgnoreCase);
        var items = inside[""].OrderByDescending(f => f.Value).ToList();
        var outline = new DiskOutline([], []);
        double total = items.Sum(f => (double)f.Value);
        float angle = 0;
        foreach (var (name, size) in items)
        {
            float sweep = total > 0 ? (float)(360 * (size / total)) : 0;
            int rank = outline.Top.Count;
            if (sweep < MinSweep)
            {
                if (total > 0 && 360 - angle >= MinSweep / 2) outline.Segments.Add(new(-1, 1, angle, 360 - angle, -1, GroupCount: items.Count - rank));
                break;
            }
            float hue = TopHue(angle, sweep), at = angle;
            outline.Top.Add((name, size));
            outline.Segments.Add(new(rank, 1, angle, sweep, hue));
            foreach (var child in inside[name].OrderByDescending(f => f.Value))
            {
                float childSweep = (float)(sweep * ((double)child.Value / size));
                if (childSweep < 2 * MinSweep) break; // anneau minuscule : pas de traits d'un pixel
                outline.Segments.Add(new(0, 2, at, childSweep, sweep > WholeCircle ? TopHue(at, childSweep) : ChildHue(hue, angle, sweep, at, childSweep)));
                at += childSweep;
            }
            // Le reste du dossier, en sourdine. Aucun sous-dossier connu : un fichier, ou rien de notable.
            if (inside[name].Any() && angle + sweep - at >= MinSweep) outline.Segments.Add(new(-1, 2, at, angle + sweep - at, hue));
            angle += sweep;
        }
        return outline;
    }

    static float TopHue(float angle, float sweep) => (FirstHue + angle + sweep / 2) / 360 % 1;

    /// <summary>Même famille de teintes que le parent, à peine décalée d'un frère à l'autre.</summary>
    static float ChildHue(float hue, float start, float sweep, float angle, float childSweep) => (hue + ((angle + childSweep / 2 - start) / sweep - 0.5f) * 0.05f + 1) % 1;

    /// <summary>« 58 autres », ou « 13 éléments » si tout le contenu du dossier est regroupé.</summary>
    public static string GroupName(FileTree tree, int folder, int count) =>
        SizeFormat.Count(count) + (count == tree.ChildrenBySize(folder).Length ? " élément" : " autre") + (count > 1 ? "s" : "");

    /// <param name="hue">Teinte du parent ; négative : chaque enfant reçoit la sienne.</param>
    static void AddChildren(FileTree tree, int node, int depth, float start, float sweep, float hue, List<SunburstSegment> segments)
    {
        long total = tree.Size(node);
        if (total <= 0) return;
        float angle = start, end = start + sweep;
        int rank = 0;
        int[] children = tree.ChildrenBySize(node);
        foreach (int child in children)
        {
            float childSweep = (float)(sweep * ((double)tree.Size(child) / total));
            if (childSweep < MinSweep)
            {
                // Triés par taille : tous les suivants sont plus petits encore.
                if (end - angle >= MinSweep / 2) segments.Add(new(-1, depth, angle, end - angle, hue, node, children.Length - rank));
                return;
            }
            float childHue = hue < 0 ? TopHue(angle, childSweep) : ChildHue(hue, start, sweep, angle, childSweep);
            segments.Add(new(child, depth, angle, childSweep, childHue));
            if (depth < MaxDepth && tree.IsDirectory(child))
                // Un dossier qui occupe presque tout le cercle laisse les teintes à son contenu : sinon tout serait d'une seule couleur.
                AddChildren(tree, child, depth + 1, angle, childSweep, hue < 0 && childSweep > WholeCircle ? -1 : childHue, segments);
            angle += childSweep;
            rank++;
        }
    }
}
