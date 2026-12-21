using System.Text.Json;
using Camembert.Core.Models;

namespace Camembert.Core.Services;

/// <summary>Résumé d'une analyse de disque entier : ce qu'il faut pour dire plus tard ce qui a grossi.</summary>
/// <param name="Refused">Dossiers que l'analyse n'a pas pu lire.</param>
/// <param name="Folders">Taille des éléments à la racine, et de tous les dossiers d'au moins <see cref="DetailedFrom"/> (chemins sans la racine).</param>
public sealed record ScanRecord(DateTime Date, string Root, long Used, long Free, long Analysed, long Files, long Refused, Dictionary<string, long> Folders)
{
    /// <summary>En dessous, un disque est considéré comme vu en entier : Windows garde toujours quelques dossiers pour lui.</summary>
    public const long NegligibleGap = 1L << 30;

    /// <summary>Taille à partir de laquelle un sous-dossier figure dans le résumé.</summary>
    public const long DetailedFrom = 1L << 30;

    /// <summary>Des dossiers ont refusé l'accès et il manque une part notable du disque.</summary>
    public bool IsPartial => Refused > 0 && Used - Analysed > NegligibleGap;

    public static ScanRecord From(FileTree tree, DateTime date, string root, long used, long free, long files, long refused)
    {
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        Collect(FileTree.Root, "");
        return new ScanRecord(date, root, used, free, tree.Size(FileTree.Root), files, refused, folders);

        void Collect(int parent, string prefix)
        {
            foreach (int id in tree.ChildrenBySize(parent))
            {
                bool large = tree.IsDirectory(id) && tree.Size(id) >= DetailedFrom;
                if (parent != FileTree.Root && !large) continue;
                string path = prefix + tree.Name(id);
                folders[path] = tree.Size(id);
                if (large) Collect(id, path + "\\");
            }
        }
    }
}

/// <summary>Historique des analyses, une ligne JSON par analyse, à côté de l'exécutable. Une ligne abîmée est ignorée.</summary>
public sealed class ScanHistory(string directory)
{
    readonly string _path = Path.Combine(directory, "Camembert.historique.jsonl");

    public List<ScanRecord> Load()
    {
        var records = new List<ScanRecord>();
        try
        {
            foreach (string line in File.ReadLines(_path))
                try
                {
                    if (JsonSerializer.Deserialize<ScanRecord>(line) is { Root: not null, Folders: not null } record) records.Add(record);
                }
                catch (JsonException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return records;
    }

    /// <summary>Dernière analyse de ce disque, ou null.</summary>
    public static ScanRecord? Last(IEnumerable<ScanRecord> records, string root) =>
        records.Where(r => string.Equals(r.Root, root, StringComparison.OrdinalIgnoreCase)).MaxBy(r => r.Date);

    /// <summary>Renvoie null en cas de succès, sinon la raison de l'échec.</summary>
    public string? Add(ScanRecord record)
    {
        try
        {
            File.AppendAllText(_path, JsonSerializer.Serialize(record) + Environment.NewLine);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ErrorText.Describe(e); }
    }
}
