using Camembert.Core.Models;

namespace Camembert.Core.Services;

/// <summary>
/// Segment d'anneau. Angles en degrés, 0 = haut, sens horaire. <see cref="Node"/> vaut -1 pour le regroupement des
/// petits éléments d'un dossier. <see cref="Hue"/> (0..1) : une teinte par élément de premier niveau, que tout son contenu garde.
/// </summary>
public readonly record struct SunburstSegment(int Node, int Depth, float Start, float Sweep, float Hue);

/// <summary>Modèle graphique du sunburst, calculé une fois par navigation puis mis en cache par l'appelant.</summary>
public static class SunburstLayout
{
    public const int MaxDepth = 4;       // peu d'anneaux, assez épais pour porter des noms
    public const float MinSweep = 1.5f;  // en dessous, les éléments sont regroupés : pas de lamelles illisibles

    /// <summary>Teintes données du plus gros au plus petit. Au-delà, elles reprennent : c'est le nom, pas la couleur, qui identifie.</summary>
    static readonly float[] Hues = [.. new[] { 194f, 262, 168, 32, 330, 222, 48, 292 }.Select(h => h / 360)];

    public static List<SunburstSegment> Build(FileTree tree, int root)
    {
        var segments = new List<SunburstSegment>();
        if (tree.Size(root) > 0) AddChildren(tree, root, 1, 0f, 360f, -1f, segments);
        return segments;
    }

    /// <param name="hue">Teinte du parent ; négative : chaque enfant reçoit la sienne.</param>
    static void AddChildren(FileTree tree, int node, int depth, float start, float sweep, float hue, List<SunburstSegment> segments)
    {
        long total = tree.Size(node);
        if (total <= 0) return;
        float angle = start, end = start + sweep;
        int rank = 0;
        foreach (int child in tree.ChildrenBySize(node))
        {
            float childSweep = (float)(sweep * ((double)tree.Size(child) / total));
            if (childSweep < MinSweep)
            {
                // Triés par taille : tous les suivants sont plus petits encore.
                if (end - angle >= MinSweep / 2) segments.Add(new(-1, depth, angle, end - angle, -1));
                return;
            }
            // Même famille de teintes que le parent, à peine décalée d'un frère à l'autre.
            float childHue = hue < 0 ? Hues[rank % Hues.Length] : (hue + ((angle + childSweep / 2 - start) / sweep - 0.5f) * 0.05f + 1) % 1;
            segments.Add(new(child, depth, angle, childSweep, childHue));
            if (depth < MaxDepth && tree.IsDirectory(child))
                // Un dossier qui occupe presque tout le cercle laisse les teintes à son contenu : sinon tout serait d'une seule couleur.
                AddChildren(tree, child, depth + 1, angle, childSweep, hue < 0 && childSweep > 330 ? -1 : childHue, segments);
            angle += childSweep;
            rank++;
        }
    }
}
