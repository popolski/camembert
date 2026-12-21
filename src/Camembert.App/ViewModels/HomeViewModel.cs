using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Camembert.Core.Services;
using Camembert.Windows.Shell;

namespace Camembert.App.ViewModels;

/// <summary>Un disque sur l'accueil.</summary>
public sealed record DiskCard(VolumeInfo Volume, ScanRecord? Last)
{
    public string Root => Volume.Root;
    public string Letter => Volume.Root.TrimEnd('\\');
    public string Name => Volume.Label.Length > 0 ? Volume.Label : "Disque local";
    public string Title => $"{Name} ({Letter})";
    public double UsedPercent => Volume.Capacity > 0 ? 100.0 * Volume.Used / Volume.Capacity : 0;
    public string PercentText => $"{UsedPercent:0} %";
    public string FreeText => SizeFormat.Format(Volume.Free) + " libres";
    public string CapacityText => "sur " + SizeFormat.Format(Volume.Capacity);
    /// <summary>L'analyse avec droits d'administrateur n'existe que pour NTFS.</summary>
    public bool IsNtfs => Volume.FileSystem == "NTFS";
    public Brush Brush => (Brush)Application.Current.FindResource(UsedPercent >= 95 ? "Bad" : UsedPercent >= 85 ? "Warn" : "Accent");

    public string LastText
    {
        get
        {
            if (Last is null) return "Jamais analysé";
            int days = (DateTime.Today - Last.Date.Date).Days;
            string when = days switch { <= 0 => "aujourd'hui", 1 => "hier", < 31 => $"il y a {days} jours", _ => "le " + Last.Date.ToString("dd/MM/yyyy") };
            long delta = Volume.Used - Last.Used;
            string change = Math.Abs(delta) < 100L << 20 ? "stable depuis" : $"{(delta > 0 ? "+" : "−")} {SizeFormat.Format(Math.Abs(delta))} depuis";
            return $"Analysé {when}, {change}";
        }
    }
}

/// <summary>Une ligne de « À traiter » : un constat et le bouton qui permet d'agir.</summary>
public sealed record HomeAlert(string Title, string Detail, bool Serious, string ActionLabel, ICommand Command)
{
    public string ActionName => $"{ActionLabel} — {Title}"; // nom distinct pour les lecteurs d'écran
    public Brush Brush => (Brush)Application.Current.FindResource(Serious ? "Bad" : "Warn");
}

/// <summary>Accueil : l'état des disques et ce qui mérite une action.</summary>
public sealed class HomeViewModel : ViewModelBase
{
    const long BinWorthMentioning = 1L << 30, CleanupWorthMentioning = 500L << 20;

    readonly ScanHistory _history;
    readonly CleanupViewModel _cleanup;
    readonly Action<string> _analyze;
    readonly Action _openCleanup;

    public HomeViewModel(ScanHistory history, CleanupViewModel cleanup, Action<string> analyze, Action openCleanup)
    {
        (_history, _cleanup, _analyze, _openCleanup) = (history, cleanup, analyze, openCleanup);
        cleanup.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CleanupViewModel.Cards)) UpdateAlerts(); };
    }

    List<DiskCard> _disks = [];
    public List<DiskCard> Disks { get => _disks; private set => Set(ref _disks, value); }

    List<HomeAlert> _alerts = [];
    public List<HomeAlert> Alerts { get => _alerts; private set { if (Set(ref _alerts, value)) Raise(nameof(NothingToDo)); } }
    public bool NothingToDo => _alerts.Count == 0 && _disks.Count > 0;

    public async void Refresh()
    {
        // Hors du thread d'interface : un disque dur en veille met plusieurs secondes à répondre.
        var disks = await Task.Run(() =>
        {
            var history = _history.Load();
            return VolumeService.GetLocalVolumes().Select(v => new DiskCard(v, ScanHistory.Last(history, v.Root))).ToList();
        });
        Disks = disks;
        UpdateAlerts();
    }

    /// <summary>Les couleurs des cartes dépendent du thème : les recréer quand il change.</summary>
    public void OnThemeChanged()
    {
        Disks = [.. _disks];
        UpdateAlerts();
    }

    void UpdateAlerts()
    {
        var alerts = new List<HomeAlert>();
        foreach (var disk in _disks.Where(d => d.UsedPercent >= 90).OrderByDescending(d => d.UsedPercent))
            alerts.Add(new($"{disk.Letter} presque plein", $"{disk.FreeText} {disk.CapacityText}", disk.UsedPercent >= 95, "Explorer",
                new RelayCommand(_ => _analyze(disk.Root))));
        foreach (var disk in _disks.Where(d => d.Last is { IsPartial: true }))
            alerts.Add(new($"{disk.Letter} vu en partie", $"{SizeFormat.Count(disk.Last!.Refused)} dossier(s) refusé(s) à la dernière analyse", false, "Analyse complète",
                new RelayCommand(_ => _analyze(disk.Root))));
        if (_cleanup.Cards.FirstOrDefault(c => c.Kind == CleanupKind.RecycleBin) is { } bin && bin.Size >= BinWorthMentioning)
            alerts.Add(new($"Corbeille : {bin.SizeText}", "Cette place n'est libérée qu'en la vidant", false, "Vider…",
                new RelayCommand(_ => { _openCleanup(); bin.Command?.Execute(bin); })));
        long cleanable = _cleanup.Cards.Where(c => c.Kind == CleanupKind.Cleanable).Sum(c => c.Size);
        if (cleanable >= CleanupWorthMentioning)
            alerts.Add(new($"{SizeFormat.Format(cleanable)} de fichiers inutiles", "Fichiers temporaires et caches, recréés au besoin", false, "Voir",
                new RelayCommand(_ => _openCleanup())));
        Alerts = alerts;
    }
}
