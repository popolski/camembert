using Camembert.App.Controls;
using Camembert.Core.Models;
using Camembert.Core.Services;

namespace Camembert.App.ViewModels;

/// <summary>Les plus gros fichiers de toute l'analyse, dans une seule liste.</summary>
public sealed class BigFilesViewModel(Action<int> choose) : ViewModelBase
{
    static readonly (string Label, long Size)[] Sizes = [("50 Mo", 50L << 20), ("100 Mo", 100L << 20), ("500 Mo", 500L << 20), ("1 Go", 1L << 30), ("5 Go", 5L << 30)];
    static readonly (string Label, int Months)[] Ages = [("Peu importe", 0), ("6 mois", 6), ("1 an", 12), ("2 ans", 24), ("5 ans", 60)];

    FileTree? _tree;
    TreeSearch? _search;
    CancellationTokenSource? _running;

    public string[] SizeChoices { get; } = [.. Sizes.Select(s => "Plus de " + s.Label)];
    public string[] CategoryChoices { get; } = ["Tous les types", .. Enum.GetValues<FileCategory>().Select(FileTypes.Label)];
    public string[] AgeChoices { get; } = [.. Ages.Select(a => a.Months == 0 ? a.Label : "Plus de " + a.Label)];

    int _size = 1, _category, _age;
    public int SizeIndex { get => _size; set { if (value >= 0 && Set(ref _size, value)) Refresh(); } }
    public int CategoryIndex { get => _category; set { if (value >= 0 && Set(ref _category, value)) Refresh(); } }
    public int AgeIndex { get => _age; set { if (value >= 0 && Set(ref _age, value)) Refresh(); } }

    string _summary = "";
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public EntryListViewModel List { get; } = new(ListKind.Search);

    /// <summary>Nouvel arbre analysé, ou null pendant une analyse.</summary>
    public void SetTree(FileTree? tree, TreeSearch? search)
    {
        (_tree, _search) = (tree, search);
        List.UserSelected = row => { if (row is not null) choose(row.Id); };
        Refresh();
    }

    /// <summary>Refait la liste : filtre changé, ou fichiers supprimés.</summary>
    public async void Refresh()
    {
        _running?.Cancel();
        if (_tree is not { } tree || _search is not { } search)
        {
            List.Load(null, [], null);
            Summary = "";
            return;
        }
        var running = _running = new CancellationTokenSource();
        var query = new SearchQuery(Category: _category == 0 ? null : (FileCategory)(_category - 1), MinSize: Sizes[_size].Size, Kind: EntryKind.Files,
            ModifiedBefore: Ages[_age].Months == 0 ? long.MaxValue : DateTime.UtcNow.AddMonths(-Ages[_age].Months).ToFileTimeUtc());
        var (key, descending) = (List.Key, List.Descending);
        try
        {
            var ids = await Task.Run(() =>
            {
                var found = search.Find(query, running.Token);
                TreeSearch.Sort(tree, found, key, descending);
                return found;
            });
            if (running.IsCancellationRequested) return;
            long total = Math.Max(tree.Size(FileTree.Root), 1), sum = ids.Sum(tree.Size);
            List.Load(tree, ids, id => new EntryRow(tree, id, total, Palette.SmallItemBrush, showLocation: true));
            Summary = ids.Length == 0
                ? "Aucun fichier ne correspond."
                : $"{SizeFormat.Count(ids.Length)} fichier{(ids.Length > 1 ? "s" : "")}, {SizeFormat.Format(sum)}, soit {EntryRow.Percent(sum, total)} de l'analyse. Double-clic : voir dans Explorer.";
        }
        catch (OperationCanceledException) { } // filtre changé entre-temps
    }
}
