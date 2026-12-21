namespace Camembert.Core.Services;

/// <summary>Un dossier (ou fichier à la racine) dont la taille a changé entre deux analyses.</summary>
public sealed record FolderChange(string Path, long Before, long After)
{
    public long Delta => After - Before;
}

/// <summary>Ce que disent plusieurs analyses d'un même disque : ce qui a changé, et où ça mène.</summary>
public static class Evolution
{
    /// <summary>En dessous, un changement n'est pas signalé.</summary>
    public const long MinDelta = 512L << 20;

    /// <summary>
    /// Changements notables, du plus grand au plus petit, sans rien dire deux fois : un dossier n'est cité que si aucun
    /// de ses sous-dossiers n'explique l'essentiel de son changement ; sinon c'est ce sous-dossier qui l'est.
    /// </summary>
    public static List<FolderChange> Compare(ScanRecord before, ScanRecord after)
    {
        var changes = new Dictionary<string, FolderChange>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in before.Folders.Keys.Union(after.Folders.Keys, StringComparer.OrdinalIgnoreCase))
        {
            bool known = before.Folders.TryGetValue(path, out long old), present = after.Folders.TryGetValue(path, out long now);
            // Sous-dossier absent d'un résumé : disparu, nouveau, ou simplement trop petit pour y figurer.
            if (path.Contains('\\') && !(known && present) && Math.Max(old, now) < 2 * ScanRecord.DetailedFrom) continue;
            if (Math.Abs(now - old) >= MinDelta) changes[path] = new FolderChange(path, old, now);
        }
        var children = changes.Values.Where(c => c.Path.Contains('\\')).ToLookup(c => c.Path[..c.Path.LastIndexOf('\\')], StringComparer.OrdinalIgnoreCase);
        var result = new List<FolderChange>();
        // Points de départ : les changements dont aucun dossier parent n'a lui-même notablement changé.
        foreach (var change in changes.Values.Where(c => !Parents(c.Path).Any(changes.ContainsKey))) Visit(change);
        return result.OrderByDescending(c => Math.Abs(c.Delta)).ToList();

        void Visit(FolderChange change)
        {
            var main = children[change.Path].Where(c => Math.Sign(c.Delta) == Math.Sign(change.Delta)).MaxBy(c => Math.Abs(c.Delta));
            if (main is not null && Math.Abs(main.Delta) >= 0.9 * Math.Abs(change.Delta)) Visit(main);
            else result.Add(change);
        }

        static IEnumerable<string> Parents(string path)
        {
            for (int i = path.LastIndexOf('\\'); i > 0; i = path.LastIndexOf('\\', i - 1)) yield return path[..i];
        }
    }

    /// <summary>
    /// Date estimée de saturation, en prolongeant la tendance (moindres carrés). Null si l'historique est trop court
    /// (moins de trois analyses ou de sept jours), si le disque ne se remplit pas, ou si c'est à plus de trois ans.
    /// </summary>
    public static DateTime? FullOn(IReadOnlyList<ScanRecord> records, long capacity)
    {
        if (records.Count < 3) return null;
        var last = records.MaxBy(r => r.Date)!;
        var start = records.Min(r => r.Date);
        if ((last.Date - start).TotalDays < 7) return null;
        double meanDay = records.Average(r => (r.Date - start).TotalDays), meanUsed = records.Average(r => (double)r.Used);
        double slope = records.Sum(r => ((r.Date - start).TotalDays - meanDay) * (r.Used - meanUsed)) /
                       records.Sum(r => Math.Pow((r.Date - start).TotalDays - meanDay, 2));
        if (!(slope > 0)) return null;
        double days = (capacity - last.Used) / slope;
        return days <= 3 * 365 ? last.Date.AddDays(Math.Max(days, 0)) : null;
    }
}
