using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Camembert.Core.Models;
using Camembert.Core.Services;
using Camembert.Scanner.Duplicates;
using Serilog;

namespace Camembert.App.ViewModels;

/// <summary>Une copie. La cocher la destine à la Corbeille ; la dernière copie d'un groupe ne peut pas être cochée.</summary>
public sealed class DuplicateCopy(DuplicateSet set, int id, string path, DateTime? modified, Action changed) : ViewModelBase
{
    bool _checked;
    public int Id => id;
    public string Path => path;
    public DateTime? Modified => modified;
    public string ModifiedText => modified?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "";
    public bool IsChecked
    {
        get => _checked;
        set
        {
            // Toujours garder une copie : la dernière non cochée refuse.
            if (value && set.Copies.All(c => c == this || c._checked)) { Raise(); set.WarnLast(); return; }
            if (Set(ref _checked, value)) changed();
        }
    }
}

/// <summary>Un groupe de fichiers identiques.</summary>
public sealed class DuplicateSet(long size, Action warnLast)
{
    public long Size => size;
    public List<DuplicateCopy> Copies { get; } = [];
    public void WarnLast() => warnLast();
    public string Title => $"{Copies.Count} copies de {SizeFormat.Format(size)}";
    public string WastedText => SizeFormat.Format(size * (Copies.Count - 1)) + " en trop";
}

/// <summary>Recherche de doublons dans l'arbre analysé. Lit les fichiers, n'en modifie aucun.</summary>
public sealed class DuplicatesViewModel : ViewModelBase
{
    static readonly (string Label, long Size)[] Sizes = [("1 Mo", 1L << 20), ("10 Mo", 10L << 20), ("100 Mo", 100L << 20), ("1 Go", 1L << 30)];

    readonly DeletionRules _rules;
    readonly Func<int[], Task> _delete;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    FileTree? _tree;
    DuplicateProgress _progress = new();
    CancellationTokenSource? _running;

    public DuplicatesViewModel(DeletionRules rules, Func<int[], Task> delete)
    {
        (_rules, _delete) = (rules, delete);
        SearchCommand = new RelayCommand(_ => Search(), () => _tree is not null && !IsSearching);
        CancelCommand = new RelayCommand(_ => _running?.Cancel());
        CheckCopiesCommand = new RelayCommand(_ => CheckCopies(), () => HasResults);
        UncheckCommand = new RelayCommand(_ => { foreach (var copy in Checked().ToList()) copy.IsChecked = false; }, () => Checked().Any());
        DeleteCommand = new RelayCommand(_ => _ = DeleteChecked(), () => Checked().Any());
        _timer.Tick += (_, _) => UpdateProgress();
    }

    public ICommand SearchCommand { get; }
    public ICommand CancelCommand { get; }
    /// <summary>Coche toutes les copies sauf la plus ancienne de chaque groupe.</summary>
    public ICommand CheckCopiesCommand { get; }
    public ICommand UncheckCommand { get; }
    public ICommand DeleteCommand { get; }

    public string[] SizeChoices { get; } = [.. Sizes.Select(s => "Plus de " + s.Label)];
    int _size = 1;
    public int SizeIndex { get => _size; set { if (value >= 0) Set(ref _size, value); } }

    List<DuplicateSet> _sets = [];
    public List<DuplicateSet> Sets { get => _sets; private set { if (Set(ref _sets, value)) { Raise(nameof(HasResults)); Raise(nameof(IsIdle)); } } }
    public bool HasResults => _sets.Count > 0;

    bool _isSearching;
    public bool IsSearching { get => _isSearching; private set { if (Set(ref _isSearching, value)) { Raise(nameof(IsIdle)); CommandManager.InvalidateRequerySuggested(); } } }
    /// <summary>Ni recherche en cours, ni résultat à montrer.</summary>
    public bool IsIdle => !HasResults && !IsSearching;

    string _summary = "", _progressText = "", _selectionText = "";
    double _percent;
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string SelectionText { get => _selectionText; private set => Set(ref _selectionText, value); }

    IEnumerable<DuplicateCopy> Checked() => _sets.SelectMany(s => s.Copies).Where(c => c.IsChecked);

    /// <summary>Nouvel arbre analysé, ou null pendant une analyse : les résultats précédents ne valent plus.</summary>
    public void SetTree(FileTree? tree)
    {
        _running?.Cancel();
        _tree = tree;
        Sets = [];
        UpdateSelection();
        Summary = "Compare le contenu entier des fichiers de même taille. Rien n'est modifié ; les dossiers de Windows et des programmes sont ignorés.";
        CommandManager.InvalidateRequerySuggested();
    }

    async void Search()
    {
        if (_tree is not { } tree) return;
        var running = _running = new CancellationTokenSource();
        var progress = _progress = new DuplicateProgress();
        Sets = [];
        UpdateSelection();
        Summary = "";
        IsSearching = true;
        UpdateProgress();
        _timer.Start();
        try
        {
            var groups = await Task.Factory.StartNew(() => DuplicateFinder.Find(tree, Sizes[_size].Size, path => _rules.BlockReason(path) is not null, progress, running.Token),
                running.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            if (!ReferenceEquals(tree, _tree)) return;
            Sets = groups.Select(g =>
            {
                var set = new DuplicateSet(g.Size, () => SelectionText = "Gardez au moins une copie de chaque fichier.");
                set.Copies.AddRange(g.Nodes.Select(n => new DuplicateCopy(set, n, tree.GetPath(n), tree.Modified(n), UpdateSelection))
                    .OrderBy(c => c.Modified ?? DateTime.MaxValue).ThenBy(c => c.Path.Length));
                return set;
            }).ToList();
            Summarize(progress.Skipped);
            Log.Information("Doublons : {Groups} groupes, {Bytes} octets en trop, {Skipped} fichiers écartés", groups.Count, groups.Sum(g => g.Wasted), progress.Skipped);
        }
        catch (OperationCanceledException) { if (ReferenceEquals(tree, _tree)) Summary = "Recherche arrêtée."; }
        catch (Exception e)
        {
            Log.Error(e, "Échec de la recherche de doublons");
            Summary = "La recherche a échoué : " + ErrorText.Describe(e) + ".";
        }
        finally
        {
            if (_running == running) { _timer.Stop(); IsSearching = false; }
        }
    }

    void UpdateProgress()
    {
        long total = Interlocked.Read(ref _progress.BytesToRead), read = Interlocked.Read(ref _progress.BytesRead);
        Percent = total > 0 ? 100.0 * read / total : 0;
        ProgressText = total > 0 ? $"Lecture de {SizeFormat.Format(read)} sur {SizeFormat.Format(total)} — {_progress.CurrentPath}" : "Tri par taille puis par échantillon — " + _progress.CurrentPath;
    }

    void Summarize(int skipped)
    {
        string text = _sets.Count == 0 ? "Aucun doublon." :
            $"{SizeFormat.Count(_sets.Count)} fichier{(_sets.Count > 1 ? "s" : "")} en plusieurs copies : {SizeFormat.Format(_sets.Sum(s => s.Size * (s.Copies.Count - 1)))} en trop.";
        if (skipped > 0) text += $" {SizeFormat.Count(skipped)} écarté{(skipped > 1 ? "s" : "")} : illisible{(skipped > 1 ? "s" : "")} avec votre compte ou modifié{(skipped > 1 ? "s" : "")} depuis l'analyse.";
        Summary = text;
    }

    void CheckCopies()
    {
        foreach (var set in _sets)
        {
            set.Copies[0].IsChecked = false; // la plus ancienne
            foreach (var copy in set.Copies.Skip(1)) copy.IsChecked = true;
        }
    }

    void UpdateSelection()
    {
        var chosen = _sets.SelectMany(s => s.Copies.Where(c => c.IsChecked).Select(_ => s.Size)).ToList();
        SelectionText = chosen.Count == 0 ? "" : $"{SizeFormat.Count(chosen.Count)} copie{(chosen.Count > 1 ? "s" : "")} cochée{(chosen.Count > 1 ? "s" : "")}, {SizeFormat.Format(chosen.Sum())}";
        CommandManager.InvalidateRequerySuggested();
    }

    async Task DeleteChecked()
    {
        if (_tree is not { } tree) return;
        // La copie gardée doit encore exister, inchangée : sinon supprimer les autres perdrait le fichier.
        var lost = _sets.Where(s => s.Copies.Any(c => c.IsChecked) && !s.Copies.Any(c => !c.IsChecked && Unchanged(tree, c, s.Size))).ToList();
        if (lost.Count > 0)
        {
            MessageBox.Show(Application.Current.MainWindow, "La copie à garder a disparu ou changé depuis la recherche :\n\n" +
                string.Join("\n", lost.Take(5).Select(s => "   " + s.Copies.First(c => !c.IsChecked).Path)) + "\n\nRien n'a été supprimé. Relancez l'analyse, puis la recherche.",
                "Camembert — doublons", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await _delete([.. Checked().Select(c => c.Id)]);
    }

    static bool Unchanged(FileTree tree, DuplicateCopy copy, long size)
    {
        try
        {
            var info = new FileInfo(copy.Path);
            return info.Exists && info.Length == size && info.LastWriteTimeUtc.ToFileTimeUtc() == tree.ModifiedTicks(copy.Id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Après une suppression, d'ici ou d'ailleurs : retire les copies disparues et les groupes qui n'en sont plus.</summary>
    public void Prune()
    {
        if (_tree is not { } tree || _sets.Count == 0) return;
        foreach (var set in _sets) set.Copies.RemoveAll(c => tree.IsRemoved(c.Id));
        Sets = _sets.Where(s => s.Copies.Count > 1).ToList();
        Summarize(0);
        UpdateSelection();
    }
}
