using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Camembert.App.Controls;
using Camembert.Core.Interfaces;
using Camembert.Core.Models;
using Camembert.Core.Services;
using Camembert.Scanner;
using Camembert.Scanner.Ntfs;
using Camembert.Scanner.Standard;
using Camembert.Windows.Elevation;
using Camembert.Windows.Shell;
using Camembert.App.Themes;
using Microsoft.Win32;
using Serilog;

namespace Camembert.App.ViewModels;

public enum Page { Home, Explore, BigFiles, Duplicates, Cleanup, Evolution, Settings }

/// <summary>Ligne de l'onglet « Types ».</summary>
public sealed record TypeRow(int Rank, string Extension, string Category, long Size, string SizeText, string PercentText, string CountText, System.Windows.Media.Brush Color)
{
    public string Label => Extension.Length > 0 ? Extension : "(sans extension)";
    public override string ToString() => $"{Label}, {SizeText}"; // nom lu par les lecteurs d'écran
}

public sealed record Crumb(int Id, string Name)
{
    public override string ToString() => Name; // nom lu par les lecteurs d'écran
}

public sealed class MainViewModel : ViewModelBase
{
    enum ExploreState { Idle, Scanning, Result }

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly Stopwatch _clock = new();
    CancellationTokenSource? _cancellation, _searchCancellation;
    ScanProgress _progress = new();
    VolumeInfo? _volume;       // volume contenant la racine analysée
    bool _wholeVolume;         // la racine analysée est la racine du volume
    bool _fastRequested;       // dernier choix de moteur, repris par « Actualiser »
    string _rootPath = "";
    TreeSearch? _search;
    Basket? _basket;
    readonly DeletionRules _rules = DeletionRules.FromEnvironment();
    // Mode portable : réglages à côté de l'exécutable.
    readonly SettingsStore _settingsStore = new(AppContext.BaseDirectory);
    readonly ScanHistory _history = new(AppContext.BaseDirectory);
    AppSettings _settings;

    public MainViewModel()
    {
        _settings = _settingsStore.Load();
        ThemeService.Apply(_settings.Theme);
        _settingsLocation = "Réglages enregistrés dans " + _settingsStore.FilePath;
        Cleanup = new CleanupViewModel(path => _ = ScanAsync(path, fast: false), _rules);
        Home = new HomeViewModel(_history, Cleanup, root => _ = ScanAsync(root, fast: true), () => Page = Page.Cleanup);
        BigFiles = new BigFilesViewModel(SetFocus);
        Duplicates = new DuplicatesViewModel(_rules, ids => DeleteAsync(ids, fromList: false));
        EvolutionPage = new EvolutionViewModel(_history);
        AnalyzeHereCommand = new RelayCommand(root => _ = ScanAsync((string)root!, fast: true, stay: true));
        ThemeService.Changed += Home.OnThemeChanged;
        GoCommand = new RelayCommand(page => Page = Enum.Parse<Page>((string)page!));
        CompleteScanCommand = new RelayCommand(_ => _ = ScanAsync(_rootPath, fast: true));
        ScanCommand = new RelayCommand(path => _ = ScanAsync((string)path!, fast: true));
        StandardScanCommand = new RelayCommand(path => _ = ScanAsync((string)path!, fast: false));
        ChooseFolderCommand = new RelayCommand(_ => ChooseFolder());
        CancelCommand = new RelayCommand(_ => _cancellation?.Cancel());
        RefreshCommand = new RelayCommand(_ => _ = ScanAsync(_rootPath, _fastRequested), () => _cancellation is null);
        EnterCommand = new RelayCommand(target => { if (Single(target) is int id && Tree!.IsDirectory(id)) Navigate(id); });
        EnterSelectedCommand = new RelayCommand(_ => Navigate(_selectedNode),
            () => Tree is not null && _selectedNode != SunburstControl.NoNode && Tree.IsDirectory(_selectedNode));
        UpCommand = new RelayCommand(_ => Navigate(Tree!.Parent(Current)), () => CanGoUp);
        LocateCommand = new RelayCommand(target => { if (Single(target) is int id) Locate(id); });
        RevealCommand = new RelayCommand(target => { if (Single(target) is int id) Reveal(id); });
        CopyPathCommand = new RelayCommand(CopyPaths);
        ClearSearchCommand = new RelayCommand(_ => ClearSearch());
        PreviewCommand = new RelayCommand(ShowPreview, () => HasFocus);
        // Résultat partiel : tailles et contenu incomplets, donc ni suppression ni liste à supprimer avant la fin.
        AddToBasketCommand = new RelayCommand(AddToBasket, () => HasFocus && !IsDeleting && !IsPartial);
        RemoveFromBasketCommand = new RelayCommand(RemoveFromBasket, () => !IsDeleting);
        ClearBasketCommand = new RelayCommand(_ => { _basket?.Clear(); RefreshBasket(""); }, () => HasBasketItems && !IsDeleting);
        DeleteBasketCommand = new RelayCommand(_ => _ = DeleteAsync(_basket!.Items.ToArray(), fromList: true), () => HasBasketItems && !IsDeleting);
        DeleteCommand = new RelayCommand(target => _ = DeleteAsync(Targets(target), fromList: false), () => Page is Page.Explore or Page.BigFiles && HasFocus && !IsDeleting && !IsPartial);
        RevealFocusCommand = new RelayCommand(_ => Reveal(_focusNode), () => HasFocus);
        ShowGroupCommand = new RelayCommand(folder => ShowGroup((int)folder!));
        ShowTabCommand = new RelayCommand(tab => SelectedTab = int.Parse((string)tab!));
        SearchTypeCommand = new RelayCommand(row => SearchType((TypeRow)row!), () => SelectedType is { Extension.Length: > 0 } && !IsPartial);

        ContentList.UserSelected = row => { if (row is not null) SelectedNode = row.Id; };
        SearchList.UserSelected = row => { if (row is not null && Tree is not null) { SetFocus(row.Id); ShowInfo(row.Id); } };
        BasketList.UserSelected = row => { if (row is not null && Tree is not null) { SetFocus(row.Id); ShowInfo(row.Id); } };
        _timer.Tick += (_, _) => UpdateProgress();
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); RunSearch(); };
        Entered(Page.Home);
    }

    public ICommand ScanCommand { get; }
    public ICommand StandardScanCommand { get; }
    public ICommand ChooseFolderCommand { get; }
    public ICommand CancelCommand { get; }
    /// <summary>Changer de page. Paramètre : nom de <see cref="ViewModels.Page"/>.</summary>
    public ICommand GoCommand { get; }
    /// <summary>Relancer l'analyse du disque avec les droits d'administrateur.</summary>
    public ICommand CompleteScanCommand { get; }
    /// <summary>Analyser un disque sans quitter la page qui a besoin du résultat. Paramètre : racine.</summary>
    public ICommand AnalyzeHereCommand { get; }
    public ICommand RefreshCommand { get; }
    /// <summary>Entrer dans un dossier. Paramètre : identifiant, ou rien pour l'élément sélectionné.</summary>
    public ICommand EnterCommand { get; }
    public ICommand EnterSelectedCommand { get; }
    public ICommand UpCommand { get; }
    /// <summary>Afficher un élément dans son dossier, côté diagramme et liste.</summary>
    public ICommand LocateCommand { get; }
    public ICommand RevealCommand { get; }
    /// <summary>Copier le chemin. Paramètre : tableau d'identifiants, ou rien pour l'élément sélectionné.</summary>
    public ICommand CopyPathCommand { get; }
    public ICommand ClearSearchCommand { get; }
    /// <summary>Aperçu. Paramètre : identifiant, ou rien pour l'élément choisi.</summary>
    public ICommand PreviewCommand { get; }
    /// <summary>Envoyer à la Corbeille, après confirmation. Paramètre : tableau d'identifiants, ou rien pour l'élément choisi.</summary>
    public ICommand DeleteCommand { get; }
    /// <summary>Ajouter à la liste à supprimer (ne supprime rien). Paramètre : tableau d'identifiants, ou rien pour l'élément choisi.</summary>
    public ICommand AddToBasketCommand { get; }
    public ICommand RemoveFromBasketCommand { get; }
    public ICommand ClearBasketCommand { get; }
    /// <summary>Envoyer toute la liste à supprimer à la Corbeille Windows, après confirmation.</summary>
    public ICommand DeleteBasketCommand { get; }
    public ICommand RevealFocusCommand { get; }
    /// <summary>Changer le contenu du panneau à droite du dessin. Paramètre : voir <see cref="SelectedTab"/>.</summary>
    public ICommand ShowTabCommand { get; }
    /// <summary>Montrer dans la liste les petits éléments regroupés. Paramètre : leur dossier.</summary>
    public ICommand ShowGroupCommand { get; }
    /// <summary>Lister dans l'onglet Recherche tous les fichiers du type choisi.</summary>
    public ICommand SearchTypeCommand { get; }

    // ---------------------------------------------------------------- pages

    Page _page;
    /// <summary>Page affichée. Changer de page n'interrompt pas une analyse en cours.</summary>
    public Page Page { get => _page; set { if (Set(ref _page, value)) Entered(value); } }

    void Entered(Page page)
    {
        CommandManager.InvalidateRequerySuggested();
        Raise(nameof(ShowsBasket));
        // Les actions portent sur l'élément choisi dans la page visible, jamais sur celui d'une autre page.
        BigFiles?.List.Select(null);
        SetFocus(page == Page.Explore ? _selectedNode : SunburstControl.NoNode);
        if (page == Page.Home) Home.Refresh();
        if (page == Page.Evolution) EvolutionPage.Refresh();
        // Mesure du nettoyage : pas pendant une analyse, qu'elle ralentirait.
        if (page is Page.Home or Page.Cleanup && _cancellation is null) Cleanup.Refresh();
    }

    ExploreState _state;
    public bool IsIdle => _state == ExploreState.Idle;
    public bool IsScanning => _state == ExploreState.Scanning;
    public bool IsResult => _state == ExploreState.Result;

    void Show(ExploreState state)
    {
        _state = state;
        Raise(nameof(IsIdle));
        Raise(nameof(IsScanning));
        Raise(nameof(IsResult));
        RaiseTreeState();
    }

    /// <summary>L'analyse affichée est terminée : les pages qui travaillent dessus peuvent s'ouvrir.</summary>
    public bool HasFinalTree => IsResult && !IsPartial;
    public bool NeedsAnalysis => !HasFinalTree;
    public bool IsAnalyzing => IsScanning || IsPartial;
    /// <summary>Zone « à supprimer ». Sur Doublons, qui a ses propres cases à cocher, seulement si elle a quelque chose à dire.</summary>
    public bool ShowsBasket => HasFinalTree && (Page is Page.Explore or Page.BigFiles || Page == Page.Duplicates && (HasBasketItems || BasketMessage.Length > 0));

    void RaiseTreeState()
    {
        Raise(nameof(HasFinalTree));
        Raise(nameof(NeedsAnalysis));
        Raise(nameof(IsAnalyzing));
        Raise(nameof(ShowsBasket));
    }

    /// <summary>Analyse annulée ou en échec : retour à l'accueil avec un mot d'explication.</summary>
    void ShowHome(string message)
    {
        HomeMessage = message;
        Show(ExploreState.Idle);
        Page = Page.Home;
    }

    public HomeViewModel Home { get; }
    public BigFilesViewModel BigFiles { get; }
    public DuplicatesViewModel Duplicates { get; }
    public EvolutionViewModel EvolutionPage { get; }

    /// <summary>Nettoyage recommandé.</summary>
    public CleanupViewModel Cleanup { get; }

    string _homeMessage = "";
    public string HomeMessage { get => _homeMessage; private set => Set(ref _homeMessage, value); }

    void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choisir un dossier à analyser" };
        if (dialog.ShowDialog() == true) _ = ScanAsync(dialog.FolderName, fast: false);
    }

    // ---------------------------------------------------------------- analyse

    string _scanTitle = "", _scanCounters = "", _scanPath = "";
    double _scanPercent;
    bool _scanIndeterminate;
    public string ScanTitle { get => _scanTitle; private set => Set(ref _scanTitle, value); }
    public string ScanCounters { get => _scanCounters; private set => Set(ref _scanCounters, value); }
    public string ScanPath { get => _scanPath; private set => Set(ref _scanPath, value); }
    public double ScanPercent { get => _scanPercent; private set => Set(ref _scanPercent, value); }
    public bool ScanIndeterminate { get => _scanIndeterminate; private set => Set(ref _scanIndeterminate, value); }

    /// <summary>
    /// Moteurs à essayer dans l'ordre. L'analyse rapide ne concerne qu'un volume NTFS entier ; sans privilèges,
    /// elle passe par un second processus élevé pour que l'interface reste non privilégiée.
    /// </summary>
    List<IScanEngine> EnginesFor(bool fast)
    {
        var engines = new List<IScanEngine>();
        if (fast && _wholeVolume && NtfsScanEngine.Supports(_rootPath))
        {
            var ntfs = new NtfsScanEngine();
            engines.Add(Environment.IsPrivilegedProcess ? new FallbackScanEngine(ntfs, new CompleteScanEngine()) : new ElevatedScan.Client(Environment.ProcessPath!, ntfs.Name));
        }
        engines.Add(new StandardScanEngine());
        return engines;
    }

    /// <param name="stay">Garder la page courante au lieu d'ouvrir Explorer.</param>
    async Task ScanAsync(string path, bool fast, bool stay = false)
    {
        if (_cancellation is not null) return; // une analyse tourne déjà (écran de progression ou résultat partiel)
        IsPartial = false;
        // Libère l'arbre précédent avant d'en construire un nouveau.
        Tree = null;
        Segments = null;
        _search = null;
        _basket = null;
        _typesComputing?.Cancel();
        TypeStats = null;
        TypeRows = [];
        SelectedType = null;
        BigFiles.SetTree(null, null);
        Duplicates.SetTree(null);
        _searchCancellation?.Cancel();
        ContentList.Load(null, [], null);
        SearchList.Load(null, [], null);
        RefreshBasket("");
        SetFocus(SunburstControl.NoNode);

        Cleanup.Cancel(); // la mesure du nettoyage ne doit pas concurrencer l'analyse
        _rootPath = Path.GetFullPath(path);
        _fastRequested = fast;
        _cancellation = new CancellationTokenSource();
        ScanTitle = $"Analyse de {_rootPath} en cours…";
        ScanCounters = ScanPath = "";
        ScanIndeterminate = true;
        HomeMessage = "";
        SetAccessNotice(null, false);
        Show(ExploreState.Scanning);
        if (!stay) Page = Page.Explore;
        _volume = await Task.Run(() => VolumeService.Find(_rootPath));
        _wholeVolume = _volume is not null && string.Equals(_volume.Root, _rootPath, StringComparison.OrdinalIgnoreCase);
        _timer.Start();

        var token = _cancellation.Token;
        string fallbackNote = "";
        try
        {
            foreach (var engine in EnginesFor(fast))
            {
                _progress = new ScanProgress();
                ScanIndeterminate = !_wholeVolume;
                ScanPercent = 0;
                _clock.Restart();
                UpdateProgress();
                var progress = _progress;
                FileTree tree;
                try
                {
                    var scan = Task.Factory.StartNew(() => engine.Scan(_rootPath, progress, token),
                        token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    await ShowPartialResultsAsync(scan, progress);
                    tree = await scan;
                }
                catch (Exception e) when (engine is not StandardScanEngine && e is UnauthorizedAccessException or NotSupportedException
                                              or InvalidOperationException or InvalidDataException or IOException or Win32Exception)
                {
                    Log.Warning(e, "{Engine} indisponible pour {Root}, repli sur l'analyse standard", engine.Name, _rootPath);
                    // Transparence : l'analyse standard n'est jamais présentée comme une analyse rapide.
                    fallbackNote = $" — analyse rapide indisponible ({ErrorText.Describe(e)})";
                    continue;
                }
                _clock.Stop();
                string engineName = progress.Engine ?? engine.Name;
                if (progress.FallbackReason is { } reason) Log.Warning("Lecture directe de {Root} impossible : {Reason}", _rootPath, reason);
                Log.Information("{Engine} de {Root} : {Files} fichiers, {Directories} dossiers, {Bytes} octets, {Errors} dossiers inaccessibles, {Seconds:0.0} s",
                    engineName, _rootPath, progress.Files, progress.Directories, tree.Size(FileTree.Root), progress.Errors, _clock.Elapsed.TotalSeconds);
                // La construction a laissé des centaines de Mo de tableaux intermédiaires : les rendre tout de suite.
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                _search = new TreeSearch(tree);
                _basket = new Basket(tree);
                ShowTree(tree, partial: false);
                RefreshBasket("");
                BigFiles.SetTree(tree, _search);
                Duplicates.SetTree(tree);
                StatusText = BuildStatus(tree, progress, engineName) + fallbackNote;
                StatusShort = $"{SizeFormat.Count(progress.Files)} fichiers — {engineName}{fallbackNote}";
                ReportAccess(tree, progress, engine is StandardScanEngine);
                Remember(tree, progress);
                if (Page == Page.Home) Home.Refresh();
                ComputeTypes();
                ScheduleSearch();
                return;
            }
        }
        catch (OperationCanceledException)
        {
            Log.Information("Analyse de {Root} annulée", _rootPath);
            ShowHome("Analyse annulée.");
        }
        catch (Exception e)
        {
            Log.Error(e, "Échec de l'analyse de {Root}", _rootPath);
            ShowHome($"L'analyse de {_rootPath} a échoué : {ErrorText.Describe(e)}.");
        }
        finally
        {
            _timer.Stop();
            _cancellation.Dispose();
            _cancellation = null;
            IsPartial = false; // annulation ou échec pendant un résultat partiel : on est revenu à l'accueil
            CommandManager.InvalidateRequerySuggested();
        }
    }

    string _accessNotice = "";
    /// <summary>Ce que l'analyse n'a pas pu lire, dit en clair au-dessus du résultat.</summary>
    public string AccessNotice { get => _accessNotice; private set { if (Set(ref _accessNotice, value)) Raise(nameof(HasAccessNotice)); } }
    public bool HasAccessNotice => _accessNotice.Length > 0;
    bool _canCompleteScan;
    public bool CanCompleteScan { get => _canCompleteScan; private set => Set(ref _canCompleteScan, value); }

    void SetAccessNotice(string? text, bool canComplete)
    {
        AccessNotice = text ?? "";
        CanCompleteScan = canComplete;
    }

    void ReportAccess(FileTree tree, ScanProgress progress, bool withoutRights)
    {
        if (progress.Errors == 0) return;
        long missing = _wholeVolume ? _volume!.Used - tree.Size(FileTree.Root) : 0;
        if (_wholeVolume && missing <= ScanRecord.NegligibleGap) return; // la barre d'état donne déjà le nombre
        string text = progress.Errors > 1 ? $"{SizeFormat.Count(progress.Errors)} dossiers ont refusé l'accès" : "1 dossier a refusé l'accès";
        text += _wholeVolume ? $" : il manque environ {SizeFormat.Format(missing)} dans ce résultat." : " : leur contenu n'est pas compté.";
        SetAccessNotice(text, withoutRights && _wholeVolume && NtfsScanEngine.Supports(_rootPath));
    }

    /// <summary>Garde un résumé des analyses de disque entier, pour montrer plus tard ce qui a grossi.</summary>
    void Remember(FileTree tree, ScanProgress progress)
    {
        if (!_wholeVolume) return;
        if (_history.Add(ScanRecord.From(tree, DateTime.Now, _volume!.Root, _volume.Used, _volume.Free, progress.Files, progress.Errors)) is { } error)
            Log.Warning("Historique non enregistré : {Error}", error);
    }

    bool _isPartial;
    /// <summary>Le résultat affiché est une copie prise pendant l'analyse, qui continue.</summary>
    public bool IsPartial
    {
        get => _isPartial;
        private set { if (Set(ref _isPartial, value)) { RaiseTreeState(); CommandManager.InvalidateRequerySuggested(); } }
    }

    /// <summary>
    /// Tant que l'analyse tourne, affiche à intervalles réguliers une copie de l'arbre déjà construit (moteurs qui
    /// le publient dans <see cref="ScanProgress.Tree"/>). Rend la main dès la fin, l'annulation ou l'échec de l'analyse.
    /// </summary>
    async Task ShowPartialResultsAsync(Task scan, ScanProgress progress)
    {
        var delay = TimeSpan.FromSeconds(1.5); // une petite analyse finit avant : pas d'affichage intermédiaire
        while (await Task.WhenAny(scan, Task.Delay(delay)) != scan)
        {
            if (progress.Tree is not { } building) continue;
            var clock = Stopwatch.StartNew();
            var snapshot = await Task.Run(building.Snapshot);
            if (scan.IsCompleted) return;
            ShowTree(snapshot, partial: true);
            UpdateProgress();
            // Sur un très gros arbre, copier et redessiner coûte : espacer pour ne pas ralentir l'analyse ni l'interface.
            delay = TimeSpan.FromMilliseconds(Math.Clamp(clock.ElapsedMilliseconds * 20, 1500, 5000));
        }
    }

    /// <summary>
    /// Affiche un arbre, partiel ou final. Après un résultat partiel, on reste dans le même dossier avec le même élément
    /// sélectionné : les identifiants sont les mêmes d'une copie à l'autre et dans l'arbre final.
    /// </summary>
    void ShowTree(FileTree tree, bool partial)
    {
        bool wasPartial = IsPartial;
        int current = wasPartial ? Current : FileTree.Root, selected = wasPartial ? _selectedNode : SunburstControl.NoNode;
        Tree = tree;
        IsPartial = partial;
        Navigate(current);
        if (selected != SunburstControl.NoNode) SelectedNode = selected;
        if (partial)
        {
            SearchSummary = "La recherche sera disponible à la fin de l'analyse.";
            TypesHeader = "La répartition par type sera calculée à la fin de l'analyse.";
        }
        Show(ExploreState.Result);
    }

    void UpdateProgress()
    {
        long files = Interlocked.Read(ref _progress.Files), bytes = Interlocked.Read(ref _progress.Bytes);
        ScanCounters = $"{SizeFormat.Count(files)} fichiers — {SizeFormat.Format(bytes)} — {_clock.Elapsed.TotalSeconds:0} s";
        ScanPath = _progress.CurrentPath;
        if (_wholeVolume && _volume!.Used > 0) ScanPercent = Math.Min(100.0 * bytes / _volume.Used, 100);
        if (IsPartial)
            StatusShort = StatusText = $"Analyse en cours : {ScanCounters}. Résultat partiel, complété au fil de l'analyse ; " +
                         "suppression, recherche et types disponibles à la fin.";
    }

    string BuildStatus(FileTree tree, ScanProgress progress, string engineName)
    {
        long analysed = tree.Size(FileTree.Root);
        string status = $"{SizeFormat.Count(progress.Files)} fichiers, {SizeFormat.Count(progress.Directories)} dossiers — " +
                        $"{SizeFormat.Format(analysed)} analysés en {_clock.Elapsed.TotalSeconds:0.0} s ({engineName})";
        if (progress.Errors > 0)
            status += $" — {SizeFormat.Count(progress.Errors)} dossiers inaccessibles";
        if (_volume is not null)
        {
            status += $" — {_volume.Root.TrimEnd('\\')} : {SizeFormat.Format(_volume.Used)} utilisés, {SizeFormat.Format(_volume.Free)} libres";
            if (_wholeVolume)
            {
                long gap = _volume.Used - analysed;
                status += $" — écart avec Windows : {(gap < 0 ? "−" : "")}{SizeFormat.Format(Math.Abs(gap))}";
            }
        }
        return status;
    }

    // ---------------------------------------------------------------- résultat et navigation

    FileTree? _tree;
    public FileTree? Tree { get => _tree; private set => Set(ref _tree, value); }

    IReadOnlyList<SunburstSegment>? _segments;
    public IReadOnlyList<SunburstSegment>? Segments { get => _segments; private set => Set(ref _segments, value); }

    /// <summary>Contenu du dossier courant.</summary>
    public EntryListViewModel ContentList { get; } = new(ListKind.Content);
    public EntryListViewModel SearchList { get; } = new(ListKind.Search);
    public EntryListViewModel BasketList { get; } = new(ListKind.Basket);
    public PreviewViewModel Preview { get; } = new();

    List<Crumb> _crumbs = [];
    public List<Crumb> Crumbs { get => _crumbs; private set => Set(ref _crumbs, value); }

    string _statusText = "", _statusShort = "", _currentName = "", _listHeader = "", _infoTitle = "", _infoPath = "";
    /// <summary>Une ligne sous le dessin ; <see cref="StatusText"/> donne tout le détail au survol.</summary>
    public string StatusShort { get => _statusShort; private set { if (Set(ref _statusShort, value)) Raise(nameof(Footer)); } }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string CurrentName { get => _currentName; private set => Set(ref _currentName, value); }
    public string ListHeader { get => _listHeader; private set => Set(ref _listHeader, value); }
    public string InfoTitle { get => _infoTitle; private set => Set(ref _infoTitle, value); }
    public string InfoPath { get => _infoPath; private set { if (Set(ref _infoPath, value)) Raise(nameof(Footer)); } }
    /// <summary>L'unique ligne sous le dessin : chemin de l'élément survolé ou choisi, sinon résumé de l'analyse et mode d'emploi.</summary>
    public string Footer => _infoPath.Length > 0 ? _infoPath
        : _statusShort + (IsPartial ? "" : IsTreemap ? " · Double-clic : entrer, molette arrière : remonter" : " · Clic : entrer, au centre : remonter");

    int _selectedTab;
    /// <summary>0 = contenu du dossier, 1 = recherche, 2 = aperçu, 3 = types.</summary>
    public int SelectedTab { get => _selectedTab; set => Set(ref _selectedTab, value); }

    /// <summary>Dossier affiché au centre du diagramme et dans la liste.</summary>
    public int Current { get => _current; private set => Set(ref _current, value); }
    int _current;
    public bool CanGoUp => Page == Page.Explore && IsResult && Tree is not null && Current != FileTree.Root;

    int _selectedNode = SunburstControl.NoNode, _hoveredNode = SunburstControl.NoNode;
    Func<int, EntryRow>? _createContentRow;

    public int SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (!Set(ref _selectedNode, value)) return;
            if (value != SunburstControl.NoNode) SetFocus(value);
            SyncListSelection();
            ShowInfo(_hoveredNode != SunburstControl.NoNode ? _hoveredNode : value);
        }
    }

    public int HoveredNode
    {
        get => _hoveredNode;
        set { if (Set(ref _hoveredNode, value)) ShowInfo(value != SunburstControl.NoNode ? value : _selectedNode); }
    }

    /// <summary>Sélectionne dans la liste l'élément choisi dans le diagramme, ou son ancêtre affiché dans la liste.</summary>
    void SyncListSelection()
    {
        if (Tree is null || _createContentRow is null) return;
        int node = _selectedNode;
        while (node > FileTree.Root && Tree.Parent(node) != Current) node = Tree.Parent(node);
        var row = ContentList.IndexOf(node) >= 0 ? _createContentRow(node) : null;
        if (!Equals(row, ContentList.SelectedRow)) ContentList.Select(row);
    }

    void Navigate(int node)
    {
        var tree = Tree!;
        Current = node;
        long total = tree.Size(node);

        var segments = SunburstLayout.Build(tree, node);
        var hues = new Dictionary<int, float>();
        foreach (var s in segments)
            if (s.Depth == 1 && s.Node != SunburstControl.NoNode) hues[s.Node] = s.Hue;

        var children = tree.ChildrenBySize(node);
        long hidden = 0;
        if (node == FileTree.Root && _wholeVolume)
        {
            hidden = children.Where(id => NtfsMetafiles.Contains(tree.Name(id))).Sum(tree.Size);
            children = [.. children.Where(id => !NtfsMetafiles.Contains(tree.Name(id)))];
        }
        TreeSearch.Sort(tree, children, ContentList.Key, ContentList.Descending);
        _createContentRow = id => new EntryRow(tree, id, total,
            hues.TryGetValue(id, out float hue) ? Palette.Brush(hue, tree.IsDirectory(id)) : Palette.SmallItemBrush, showLocation: false);

        var crumbs = new List<Crumb>();
        for (int i = node; i >= FileTree.Root; i = tree.Parent(i)) crumbs.Insert(0, new Crumb(i, tree.Name(i)));

        _selectedNode = _hoveredNode = _hoveredGroup = SunburstControl.NoNode;
        SetFocus(SunburstControl.NoNode);
        Raise(nameof(SelectedNode));
        Raise(nameof(HoveredNode));
        Raise(nameof(HoveredGroup));
        Segments = segments;
        TopHues = hues;
        ContentList.Load(tree, children, _createContentRow);
        Crumbs = crumbs;
        CurrentName = node == FileTree.Root ? _rootPath : tree.Name(node);
        ListHeader = $"{SizeFormat.Count(children.Length)} élément{(children.Length > 1 ? "s" : "")}{(hidden > 0 ? $", et {SizeFormat.Format(hidden)} de fichiers internes de Windows" : "")}";
        ShowInfo(SunburstControl.NoNode);
        Raise(nameof(CanGoUp));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Ouvre le dossier parent de l'élément et le sélectionne dans le diagramme et la liste.</summary>
    void Locate(int node)
    {
        if (Tree is null || node <= FileTree.Root) return;
        Page = Page.Explore;
        Navigate(Tree.Parent(node));
        SelectedTab = 0;
        SelectedNode = node;
    }

    void ShowInfo(int node)
    {
        ShowCenter();
        if (_hoveredGroup != SunburstControl.NoNode) return; // déjà décrit par ShowCenter
        if (Tree is null || node == SunburstControl.NoNode)
        {
            InfoTitle = "";
            InfoPath = "";
            return;
        }
        long size = Tree.Size(node);
        InfoTitle = $"{Tree.Name(node)} — {SizeFormat.Format(size)} — {EntryRow.Percent(size, Tree.Size(Current))} de {CurrentName}";
        InfoPath = Tree.GetPath(node);
    }

    /// <summary>Centre des anneaux : l'élément survolé, sinon le dossier affiché.</summary>
    void ShowCenter()
    {
        if (Tree is not { } tree) return;
        CurrentSize = SizeFormat.Format(tree.Size(Current));
        if (_hoveredGroup != SunburstControl.NoNode && GroupIn(_hoveredGroup) is { } group)
        {
            long size = group.Sum(tree.Size);
            CenterName = SunburstLayout.GroupName(tree, _hoveredGroup, group.Length);
            CenterSize = SizeFormat.Format(size);
            CenterNote = "voir la liste";
            InfoPath = $"{Plural(group.Length, "petit élément", "petits éléments")} de {tree.GetPath(_hoveredGroup)}, {EntryRow.Percent(size, tree.Size(Current))} de {CurrentName}";
            HighlightedRow = RowOf(_hoveredGroup);
            return;
        }
        bool over = _hoveredNode != SunburstControl.NoNode;
        CenterName = over ? ShortName.Of(tree.Name(_hoveredNode)) : Path.GetFileName(CurrentName.TrimEnd('\\')) is { Length: > 0 } leaf ? leaf : CurrentName;
        CenterSize = SizeFormat.Format(tree.Size(over ? _hoveredNode : Current));
        CenterNote = over ? EntryRow.Percent(tree.Size(_hoveredNode), tree.Size(Current)) : CanGoUp ? "remonter" : "";
        HighlightedRow = RowOf(_hoveredNode);

        int RowOf(int node)
        {
            while (node > FileTree.Root && tree.Parent(node) != Current) node = tree.Parent(node);
            return node > FileTree.Root ? node : SunburstControl.NoNode;
        }
    }

    int _hoveredGroup = SunburstControl.NoNode;
    /// <summary>Dossier dont les petits éléments regroupés sont survolés dans le dessin.</summary>
    public int HoveredGroup
    {
        get => _hoveredGroup;
        set { if (Set(ref _hoveredGroup, value)) ShowInfo(_hoveredNode != SunburstControl.NoNode ? _hoveredNode : _selectedNode); }
    }

    /// <summary>Petits éléments regroupés d'un dossier, du plus gros au plus petit.</summary>
    int[]? GroupIn(int folder)
    {
        int count = Segments?.FirstOrDefault(s => s.GroupParent == folder).GroupCount ?? 0;
        return count > 0 ? Tree!.ChildrenBySize(folder)[^count..] : null;
    }

    /// <summary>Montre dans la liste les petits éléments regroupés d'un dossier, après y être entré si besoin.</summary>
    void ShowGroup(int folder)
    {
        if (Tree is null || GroupIn(folder) is not { } group) return;
        if (folder != Current) Navigate(folder);
        SelectedTab = 0;
        int first = group.Select(ContentList.IndexOf).FirstOrDefault(i => i >= 0, -1); // le premier du groupe peut être absent de la liste ($MFT)
        if (first >= 0 && ContentList.Key == SortKey.Size && ContentList.Descending) ContentList.ShowFrom?.Invoke(first);
    }

    string _currentSize = "";
    public string CurrentSize { get => _currentSize; private set => Set(ref _currentSize, value); }

    string _centerName = "", _centerSize = "", _centerNote = "";
    public string CenterName { get => _centerName; private set => Set(ref _centerName, value); }
    public string CenterSize { get => _centerSize; private set => Set(ref _centerSize, value); }
    public string CenterNote { get => _centerNote; private set => Set(ref _centerNote, value); }
    int _highlightedRow = SunburstControl.NoNode;
    /// <summary>Ligne de la liste qui contient l'élément survolé dans le dessin.</summary>
    public int HighlightedRow { get => _highlightedRow; private set => Set(ref _highlightedRow, value); }

    // ---------------------------------------------------------------- actions sur les éléments

    // Élément « choisi » : le dernier sélectionné par l'utilisateur, dans le diagramme ou dans une des listes.
    // C'est la cible des boutons Aperçu, Supprimer, Ajouter à la liste à supprimer et Ouvrir dans l'Explorateur.
    int _focusNode = SunburstControl.NoNode;
    string _focusText = NothingChosen;
    public bool HasFocus => Tree is not null && _focusNode != SunburstControl.NoNode && !Tree.IsRemoved(_focusNode);
    const string NothingChosen = "Choisissez un fichier pour le voir, l'ouvrir ou le supprimer.";
    public string FocusText { get => _focusText; private set => Set(ref _focusText, value); }

    void SetFocus(int node)
    {
        _focusNode = node;
        Raise(nameof(HasFocus));
        FocusText = HasFocus ? $"{Tree!.Name(node)} — {SizeFormat.Format(Tree.Size(node))}" : NothingChosen;
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Paramètre de commande : un identifiant, un tableau d'identifiants, ou rien (élément choisi).</summary>
    int[] Targets(object? parameter) => parameter switch
    {
        _ when Tree is null => [],
        int id => [id],
        int[] ids => ids,
        _ => HasFocus ? [_focusNode] : [],
    };

    int? Single(object? parameter) => Targets(parameter) is [var id, ..] ? id : null;

    void Reveal(int node)
    {
        try
        {
            ShellActions.RevealInExplorer(Tree!.GetPath(node));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show("Impossible d'ouvrir l'Explorateur : " + ErrorText.Describe(e) + ".", "Camembert", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void CopyPaths(object? parameter)
    {
        var targets = Targets(parameter);
        if (targets.Length == 0) return;
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, targets.Select(Tree!.GetPath)));
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show("Le presse-papiers est occupé par une autre application. Réessayez.", "Camembert", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------------------------------------------------------------- vue rectangles et types de fichiers

    IReadOnlyDictionary<int, float>? _topHues;
    /// <summary>Teintes des éléments de premier niveau (diagramme, liste et vue rectangles en couleurs par dossier).</summary>
    public IReadOnlyDictionary<int, float>? TopHues { get => _topHues; private set => Set(ref _topHues, value); }

    public bool IsTreemap
    {
        get => _settings.Treemap;
        set
        {
            if (value == _settings.Treemap) return;
            SaveSettings(_settings with { Treemap = value });
            Raise(nameof(IsTreemap));
            Raise(nameof(IsSunburst));
            ShowInfo(_selectedNode);
        }
    }
    public bool IsSunburst { get => !IsTreemap; set => IsTreemap = !value; }

    public bool ColorByType
    {
        get => _settings.ColorByType;
        set
        {
            if (value == _settings.ColorByType) return;
            SaveSettings(_settings with { ColorByType = value });
            Raise(nameof(ColorByType));
        }
    }

    FileTypeStats? _typeStats;
    public FileTypeStats? TypeStats { get => _typeStats; private set => Set(ref _typeStats, value); }

    List<TypeRow> _typeRows = [];
    public List<TypeRow> TypeRows { get => _typeRows; private set => Set(ref _typeRows, value); }

    string _typesHeader = "";
    public string TypesHeader { get => _typesHeader; private set => Set(ref _typesHeader, value); }

    TypeRow? _selectedType;
    /// <summary>Type choisi dans l'onglet « Types » : mis en évidence dans la vue rectangles.</summary>
    public TypeRow? SelectedType
    {
        get => _selectedType;
        set
        {
            if (!Set(ref _selectedType, value)) return;
            Raise(nameof(HighlightRank));
            if (value is not null) IsTreemap = true; // la mise en évidence se voit dans la vue rectangles
            CommandManager.InvalidateRequerySuggested();
        }
    }
    public int HighlightRank => _selectedType?.Rank ?? -1;

    CancellationTokenSource? _typesComputing;

    /// <summary>Répartition par type sur toute l'analyse, en arrière-plan (après l'analyse et après chaque suppression).</summary>
    async void ComputeTypes()
    {
        _typesComputing?.Cancel();
        if (Tree is not { } tree) return;
        var computing = _typesComputing = new CancellationTokenSource();
        TypesHeader = "Calcul de la répartition par type…";
        try
        {
            var stats = await Task.Run(() => FileTypeStats.Compute(tree, computing.Token), computing.Token);
            if (computing.IsCancellationRequested || !ReferenceEquals(tree, Tree)) return;
            long total = Math.Max(stats.Totals.Sum(t => t.Size), 1);
            string? previous = _selectedType?.Extension;
            TypeStats = stats;
            TypeRows = stats.Totals.Take(500).Select((t, rank) => new TypeRow(rank, t.Extension, FileTypes.CategoryOf(t.Extension), t.Size,
                SizeFormat.Format(t.Size), EntryRow.Percent(t.Size, total), SizeFormat.Count(t.Count), Palette.TypeBrush(rank))).ToList();
            _selectedType = TypeRows.FirstOrDefault(r => r.Extension == previous);
            Raise(nameof(SelectedType));
            Raise(nameof(HighlightRank));
            TypesHeader = $"{SizeFormat.Count(stats.Totals.Count)} types de fichiers sur toute l'analyse" +
                          (stats.Totals.Count > TypeRows.Count ? $" ({TypeRows.Count} premiers affichés)" : "") +
                          ". Clic : mettre en évidence dans la vue rectangles. Double-clic ou Entrée : lister ces fichiers.";
        }
        catch (OperationCanceledException)
        {
            // Nouvelle analyse ou nouvelle suppression entre-temps.
        }
    }

    void SearchType(TypeRow row)
    {
        if (row.Extension.Length == 0) return;
        SearchName = SearchMinSize = SearchMaxSize = "";
        SearchCategory = 0;
        SearchKind = 0;
        SearchExtensions = row.Extension;
        SelectedTab = 1;
    }

    // ---------------------------------------------------------------- réglages

    public string[] ThemeChoices { get; } = ["Selon Windows", "Clair", "Sombre"];

    public int ThemeIndex
    {
        get => (int)_settings.Theme;
        set
        {
            if (value < 0 || value == (int)_settings.Theme) return;
            SaveSettings(_settings with { Theme = (AppTheme)value });
            ThemeService.Apply(_settings.Theme);
        }
    }

    public bool AnimationsEnabled
    {
        get => _settings.Animations;
        set { if (value != _settings.Animations) SaveSettings(_settings with { Animations = value }); }
    }

    string _settingsLocation, _settingsWarning = "";
    public string SettingsLocation { get => _settingsLocation; private set => Set(ref _settingsLocation, value); }
    public string SettingsWarning { get => _settingsWarning; private set => Set(ref _settingsWarning, value); }

    void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        Raise(nameof(ThemeIndex));
        Raise(nameof(AnimationsEnabled));
        // Le réglage s'applique quoi qu'il arrive ; seul son enregistrement peut échouer, et c'est dit.
        SettingsWarning = _settingsStore.Save(settings) is { } error
            ? $"Le dossier de Camembert n'est pas inscriptible ({error}) : ce réglage vaut pour cette session seulement."
            : "";
        if (SettingsWarning.Length > 0) Log.Warning("Réglages non enregistrés : {Error}", SettingsWarning);
    }

    // ---------------------------------------------------------------- aperçu

    void ShowPreview(object? parameter)
    {
        if (Single(parameter) is not int id) return;
        Page = Page.Explore; // l'aperçu s'y affiche
        SetFocus(id);
        Preview.Show(Tree!.GetPath(id));
        SelectedTab = 2;
    }

    // ---------------------------------------------------------------- suppression et liste à supprimer
    // Suppression directe (élément choisi ou sélection) ; la « liste à supprimer » (classe Basket) sert à rassembler
    // des éléments de dossiers différents avant de les supprimer en une fois.

    string _basketSummary = "", _basketMessage = "";
    bool _isDeleting;
    public string BasketSummary { get => _basketSummary; private set => Set(ref _basketSummary, value); }
    /// <summary>Compte rendu de la dernière suppression ou du dernier ajout à la liste.</summary>
    public string BasketMessage { get => _basketMessage; private set { if (Set(ref _basketMessage, value)) Raise(nameof(ShowsBasket)); } }
    public bool HasBasketItems => _basket is { Items.Count: > 0 };
    public bool IsDeleting { get => _isDeleting; private set { if (Set(ref _isDeleting, value)) CommandManager.InvalidateRequerySuggested(); } }

    static string Plural(int n, string singular, string plural) => $"{SizeFormat.Count(n)} {(n > 1 ? plural : singular)}";

    void RefreshBasket(string message)
    {
        BasketMessage = message;
        // Éléments disparus avec un dossier supprimé entre-temps.
        if (Tree is { } current && _basket is { } list)
            foreach (int id in list.Items.Where(current.IsRemoved).ToList()) list.Remove(id);
        if (Tree is not { } tree || _basket is not { } basket)
        {
            BasketList.Load(null, [], null);
            BasketSummary = "";
        }
        else
        {
            var ids = basket.Items.ToArray();
            TreeSearch.Sort(tree, ids, BasketList.Key, BasketList.Descending);
            long total = tree.Size(FileTree.Root);
            BasketList.Load(tree, ids, id => new EntryRow(tree, id, total, color: null, showLocation: true));
            BasketSummary = ids.Length == 0
                ? "Glissez ici ce qui doit partir à la Corbeille. Rien n'est supprimé avant votre confirmation."
                : $"Liste à supprimer : {Plural(ids.Length, "élément", "éléments")}, {SizeFormat.Format(basket.TotalSize)}, récupérables une fois la Corbeille vidée.";
        }
        Raise(nameof(HasBasketItems));
        Raise(nameof(ShowsBasket));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Éléments lâchés sur la zone « à supprimer ».</summary>
    public void Collect(int[] nodes)
    {
        if (!IsDeleting && !IsPartial) AddToBasket(nodes);
    }

    /// <summary>Raison pour laquelle rien de ce qui est glissé ne peut partir ; null si au moins un élément le peut.</summary>
    public string? DropProblem(int[] nodes)
    {
        if (Tree is not { } tree) return "Aucune analyse.";
        if (IsDeleting || IsPartial) return "Attendez la fin de l'opération en cours.";
        var reasons = nodes.Select(id => _rules.BlockReason(tree.GetPath(id))).ToList();
        return reasons.Contains(null) ? null : reasons[0];
    }

    void AddToBasket(object? parameter)
    {
        if (Tree is not { } tree || _basket is not { } basket) return;
        int added = 0, already = 0;
        var refused = new List<string>();
        foreach (int id in Targets(parameter))
        {
            if (tree.IsRemoved(id)) continue;
            if (_rules.BlockReason(tree.GetPath(id)) is { } reason) refused.Add($"{tree.Name(id)} : {reason}");
            else if (basket.Add(id)) added++;
            else already++;
        }
        var parts = new List<string>();
        if (added > 0) parts.Add(Plural(added, "élément ajouté à la liste à supprimer.", "éléments ajoutés à la liste à supprimer."));
        if (already > 0) parts.Add(Plural(already, "élément déjà dans la liste (lui-même ou son dossier).", "éléments déjà dans la liste (eux-mêmes ou leur dossier)."));
        if (refused.Count > 0) parts.Add("Emplacement protégé, non ajouté — " + string.Join(" ; ", refused.Take(3)) + (refused.Count > 3 ? $" ; et {refused.Count - 3} autres" : ""));
        RefreshBasket(string.Join(" ", parts));
    }

    void RemoveFromBasket(object? parameter)
    {
        if (_basket is not { } basket) return;
        foreach (int id in Targets(parameter)) basket.Remove(id);
        RefreshBasket("");
    }

    /// <param name="fromList">Suppression de la liste à supprimer (sinon : suppression directe).</param>
    async Task DeleteAsync(int[] targets, bool fromList)
    {
        if (Tree is not { } tree || _basket is not { } basket || targets.Length == 0) return;
        var window = Application.Current.MainWindow;

        // Emplacements protégés écartés ; un élément contenu dans un dossier aussi visé n'est compté qu'une fois.
        var refused = new List<string>();
        var selection = new Basket(tree);
        foreach (int id in targets.Where(id => !tree.IsRemoved(id)))
        {
            if (_rules.BlockReason(tree.GetPath(id)) is { } reason) refused.Add($"{tree.Name(id)} : {reason}");
            else selection.Add(id);
        }
        string refusedText = refused.Count == 0 ? "" :
            "Emplacements protégés, non supprimés :\n" + string.Join("\n", refused.Take(5).Select(r => "   " + r)) +
            (refused.Count > 5 ? $"\n   … et {refused.Count - 5} autres" : "");
        if (selection.Items.Count == 0)
        {
            if (refused.Count > 0) MessageBox.Show(window, refusedText, "Camembert — suppression refusée", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var ids = selection.Items.ToArray();
        var requests = ids.Select(id => new DeleteRequest(id, tree.GetPath(id), tree.IsDirectory(id), tree.Size(id), tree.ModifiedTicks(id))).ToList();

        // Confirmation explicite, « Non » par défaut.
        var lines = requests.Take(8).Select(r => "   " + r.Path).ToList();
        if (requests.Count > 8) lines.Add($"   … et {requests.Count - 8} autres");
        string question = $"Supprimer {Plural(ids.Length, "élément", "éléments")} ({SizeFormat.Format(selection.TotalSize)}) ?\n\n" +
                          string.Join("\n", lines) +
                          (ids.Length > 1 ? "\n\nIls iront dans la Corbeille Windows, d'où vous pourrez les restaurer."
                                          : "\n\nIl ira dans la Corbeille Windows, d'où vous pourrez le restaurer.") +
                          " Rien n'est supprimé définitivement par Camembert." +
                          (refusedText.Length > 0 ? "\n\n" + refusedText : "");
        if (MessageBox.Show(window, question, "Camembert — confirmer la suppression", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        // Dossiers parents encore identiques à l'analyse : après notre propre suppression, leur nouvelle date sera
        // mémorisée, sinon ils passeraient pour « modifiés depuis l'analyse » et ne pourraient plus être supprimés.
        var unchangedParents = new HashSet<int>();
        foreach (int id in ids)
        {
            int parent = tree.Parent(id);
            if (DiskModifiedTicks(tree.GetPath(parent)) is long ticks && ticks == tree.ModifiedTicks(parent)) unchangedParents.Add(parent);
        }

        IsDeleting = true;
        BasketMessage = "Envoi à la Corbeille en cours…";
        List<DeleteResult> results;
        try
        {
            results = await SafeDelete.SendToRecycleBinAsync(requests, _rules, new System.Windows.Interop.WindowInteropHelper(window).Handle,
                new Progress<int>(done => { if (IsDeleting && done < requests.Count) BasketMessage = $"Envoi à la Corbeille : {done} / {requests.Count}…"; }));
        }
        catch (Exception e)
        {
            IsDeleting = false;
            Log.Error(e, "Échec de l'envoi à la Corbeille");
            RefreshBasket("La suppression a échoué : " + ErrorText.Describe(e) + ".");
            return;
        }
        IsDeleting = false;
        if (!ReferenceEquals(tree, Tree)) return; // une nouvelle analyse a remplacé l'arbre entre-temps

        long freed = 0;
        int deleted = 0;
        foreach (var result in results.Where(r => r.Deleted))
        {
            int id = result.Request.Id, parent = tree.Parent(id);
            freed += tree.Size(id);
            deleted++;
            tree.Remove(id);
            basket.Remove(id);
            if (unchangedParents.Contains(parent) && DiskModifiedTicks(tree.GetPath(parent)) is long ticks) tree.SetModifiedTicks(parent, ticks);
        }

        // Tailles à jour partout, sans nouvelle analyse.
        int current = Current;
        while (current > FileTree.Root && tree.IsRemoved(current)) current = tree.Parent(current);
        Navigate(current);
        ScheduleSearch();
        ComputeTypes();
        BigFiles.Refresh();
        Duplicates.Prune();
        foreach (var result in results)
        {
            if (result.Deleted) Log.Information("Envoyé à la Corbeille : {Path}", result.Request.Path);
            else Log.Warning("Non supprimé : {Path} — {Problem}", result.Request.Path, result.Problem);
        }
        var failures = results.Where(r => !r.Deleted).ToList();
        string report = deleted > 0
            ? $"{Plural(deleted, "élément envoyé", "éléments envoyés")} à la Corbeille ({SizeFormat.Format(freed)}). La Corbeille est sur le même disque : l'espace sera libéré quand vous la viderez."
            : "Rien n'a été supprimé.";
        if (failures.Count > 0)
            report += " " + (fromList ? Plural(failures.Count, "élément non supprimé, resté dans la liste.", "éléments non supprimés, restés dans la liste.")
                                      : Plural(failures.Count, "élément non supprimé.", "éléments non supprimés."));
        RefreshBasket(report);
        if (failures.Count > 0)
        {
            var details = failures.Take(12).Select(f => $"{f.Request.Path}\n   {f.Problem}").ToList();
            if (failures.Count > 12) details.Add($"… et {failures.Count - 12} autres");
            MessageBox.Show(window, report + "\n\n" + string.Join("\n\n", details), "Camembert — éléments non supprimés", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    static long? DiskModifiedTicks(string directory)
    {
        try { return Directory.Exists(directory) ? Directory.GetLastWriteTimeUtc(directory).ToFileTimeUtc() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---------------------------------------------------------------- recherche

    public string[] CategoryChoices { get; } =
        ["Toutes les catégories", .. Enum.GetValues<FileCategory>().Select(FileTypes.Label)];
    public string[] KindChoices { get; } = ["Fichiers et dossiers", "Fichiers", "Dossiers"];

    string _searchName = "", _searchExtensions = "", _searchMinSize = "", _searchMaxSize = "", _searchSummary = "";
    int _searchCategory, _searchKind;

    public string SearchName
    {
        get => _searchName;
        set
        {
            if (!Set(ref _searchName, value)) return;
            if (value.Length > 0) SelectedTab = 1; // saisie depuis la barre supérieure : montrer les résultats
            ScheduleSearch();
        }
    }
    public string SearchExtensions { get => _searchExtensions; set { if (Set(ref _searchExtensions, value)) ScheduleSearch(); } }
    public string SearchMinSize { get => _searchMinSize; set { if (Set(ref _searchMinSize, value)) ScheduleSearch(); } }
    public string SearchMaxSize { get => _searchMaxSize; set { if (Set(ref _searchMaxSize, value)) ScheduleSearch(); } }
    public int SearchCategory { get => _searchCategory; set { if (Set(ref _searchCategory, value)) ScheduleSearch(); } }
    public int SearchKind { get => _searchKind; set { if (Set(ref _searchKind, value)) ScheduleSearch(); } }
    public string SearchSummary { get => _searchSummary; private set => Set(ref _searchSummary, value); }

    void ClearSearch()
    {
        SearchName = SearchExtensions = SearchMinSize = SearchMaxSize = "";
        SearchCategory = SearchKind = 0;
    }

    /// <summary>Relance la recherche un instant après la dernière frappe.</summary>
    void ScheduleSearch()
    {
        _searchDelay.Stop();
        _searchDelay.Start();
    }

    async void RunSearch()
    {
        _searchCancellation?.Cancel();
        if (Tree is not { } tree || _search is not { } search) return;

        long minSize = 0, maxSize = long.MaxValue;
        foreach (var (text, isMin) in new[] { (SearchMinSize, true), (SearchMaxSize, false) })
        {
            if (text.Trim().Length == 0) continue;
            if (!SizeFormat.TryParse(text, out long bytes))
            {
                SearchList.Load(null, [], null);
                SearchSummary = $"Taille non reconnue : « {text.Trim()} ». Exemples : 500 Mo, 1,5 Go, 200 Ko.";
                return;
            }
            if (isMin) minSize = bytes; else maxSize = bytes;
        }
        var query = new SearchQuery(SearchName, SearchExtensions,
            SearchCategory == 0 ? null : (FileCategory)(SearchCategory - 1), minSize, maxSize, (EntryKind)SearchKind);
        if (query.IsEmpty)
        {
            SearchList.Load(null, [], null);
            SearchSummary = "Saisissez un nom, une extension ou une taille : la recherche porte sur toute l'analyse, sans relire le disque.";
            return;
        }

        var cancellation = _searchCancellation = new CancellationTokenSource();
        var (key, descending) = (SearchList.Key, SearchList.Descending);
        var clock = Stopwatch.StartNew();
        try
        {
            var ids = await Task.Run(() =>
            {
                var found = search.Find(query, cancellation.Token);
                TreeSearch.Sort(tree, found, key, descending);
                return found;
            });
            if (cancellation.IsCancellationRequested || !ReferenceEquals(tree, Tree)) return;
            long total = tree.Size(FileTree.Root);
            SearchList.Load(tree, ids, id => new EntryRow(tree, id, total, color: null, showLocation: true));
            SearchSummary = $"{SizeFormat.Count(ids.Length)} {(ids.Length > 1 ? "résultats" : "résultat")} en {clock.ElapsedMilliseconds} ms. Double-clic : afficher l'élément dans son dossier.";
        }
        catch (OperationCanceledException)
        {
            // Remplacée par une recherche plus récente.
        }
    }
}
