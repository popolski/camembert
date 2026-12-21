using Camembert.Core.Services;
using Camembert.Windows.Shell;

namespace Camembert.App.ViewModels;

public sealed record ChangeRow(FolderChange Change)
{
    public string Path => Change.Path;
    public bool Grew => Change.Delta > 0;
    public string DeltaText => (Grew ? "+ " : "− ") + SizeFormat.Format(Math.Abs(Change.Delta));
    public string Detail => Change.Before == 0 ? "nouveau" : Change.After == 0 ? "disparu" : $"{SizeFormat.Format(Change.Before)} → {SizeFormat.Format(Change.After)}";
}

public sealed record AnalysisRow(ScanRecord Record)
{
    public string DateText => Record.Date.ToString("dd/MM/yyyy HH:mm");
    public string UsedText => SizeFormat.Format(Record.Used);
    public string FreeText => SizeFormat.Format(Record.Free);
    public string FilesText => SizeFormat.Count(Record.Files);
    public string Note => Record.IsPartial ? "vue en partie" : "";
}

/// <summary>Ce qui a changé d'une analyse à l'autre, disque par disque.</summary>
public sealed class EvolutionViewModel(ScanHistory history) : ViewModelBase
{
    List<ScanRecord> _all = [];
    List<VolumeInfo> _volumes = [];
    List<ScanRecord> _comparable = []; // analyses complètes plus anciennes que la dernière, de la plus récente à la plus ancienne

    List<string> _disks = [];
    public List<string> Disks { get => _disks; private set { if (Set(ref _disks, value)) Raise(nameof(HasHistory)); } }
    public bool HasHistory => _disks.Count > 0;

    string? _disk;
    public string? Disk { get => _disk; set { if (value is not null && Set(ref _disk, value)) ShowDisk(); } }

    List<ScanRecord> _records = [];
    public List<ScanRecord> Records { get => _records; private set => Set(ref _records, value); }
    long _capacity;
    public long Capacity { get => _capacity; private set => Set(ref _capacity, value); }
    List<AnalysisRow> _analyses = [];
    public List<AnalysisRow> Analyses { get => _analyses; private set => Set(ref _analyses, value); }

    string _forecast = "", _changesText = "";
    public string Forecast { get => _forecast; private set => Set(ref _forecast, value); }
    public string ChangesText { get => _changesText; private set => Set(ref _changesText, value); }

    List<string> _references = [];
    public List<string> References { get => _references; private set { if (Set(ref _references, value)) Raise(nameof(CanCompare)); } }
    public bool CanCompare => _references.Count > 0;
    int _reference;
    public int ReferenceIndex { get => _reference; set { if (value >= 0) { Set(ref _reference, value); Compare(); } } }
    List<ChangeRow> _changes = [];
    public List<ChangeRow> Changes { get => _changes; private set => Set(ref _changes, value); }

    public async void Refresh()
    {
        (_all, _volumes) = await Task.Run(() => (history.Load().OrderBy(r => r.Date).ToList(), VolumeService.GetLocalVolumes()));
        string? previous = _disk;
        Disks = _all.Select(r => r.Root.ToUpperInvariant()).Distinct().Order().ToList();
        _disk = previous is not null && Disks.Contains(previous) ? previous : _all.Count > 0 ? _all[^1].Root.ToUpperInvariant() : null;
        Raise(nameof(Disk));
        ShowDisk();
    }

    void ShowDisk()
    {
        var records = _all.Where(r => string.Equals(r.Root, _disk, StringComparison.OrdinalIgnoreCase)).ToList();
        Records = records;
        if (records.Count == 0) return;
        var last = records[^1];
        Capacity = _volumes.FirstOrDefault(v => string.Equals(v.Root, _disk, StringComparison.OrdinalIgnoreCase))?.Capacity ?? last.Used + last.Free;
        Analyses = records.AsEnumerable().Reverse().Select(r => new AnalysisRow(r)).ToList();
        Forecast = Evolution.FullOn(records, Capacity) is { } full
            ? (full <= DateTime.Now ? "À ce rythme, le disque est plein d'un jour à l'autre." : $"À ce rythme, le disque sera plein vers le {full:d MMMM yyyy}.")
            : records.Count < 3 || (last.Date - records[0].Date).TotalDays < 7
                ? "Une prévision apparaîtra après trois analyses étalées sur au moins une semaine."
                : "Le disque ne se remplit pas à un rythme inquiétant.";
        // Une analyse incomplète fausserait la comparaison : des dossiers sembleraient apparaître ou disparaître.
        _comparable = last.IsPartial ? [] : records[..^1].Where(r => !r.IsPartial).Reverse().ToList();
        References = _comparable.Select(r => r.Date.ToString("d MMMM yyyy à HH:mm")).ToList();
        _reference = 0;
        Raise(nameof(ReferenceIndex));
        Compare();
    }

    void Compare()
    {
        if (_reference >= _comparable.Count)
        {
            Changes = [];
            ChangesText = _records[^1].IsPartial ? "La dernière analyse n'a pas vu tout le disque : relancez une analyse complète pour comparer."
                : "Analysez ce disque une autre fois pour voir ce qui a changé.";
            return;
        }
        var (before, after) = (_comparable[_reference], _records[^1]);
        Changes = Evolution.Compare(before, after).Take(100).Select(c => new ChangeRow(c)).ToList();
        long delta = after.Used - before.Used;
        string total = Math.Abs(delta) < 100L << 20 ? "Occupation stable" : $"{SizeFormat.Format(Math.Abs(delta))} de {(delta > 0 ? "plus" : "moins")}";
        ChangesText = total + (Changes.Count == 0 ? ", aucun dossier n'a changé de plus de 512 Mo." : ". Dossiers qui ont le plus changé :");
    }
}
