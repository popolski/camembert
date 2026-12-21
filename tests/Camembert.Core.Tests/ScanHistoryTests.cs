using Camembert.Core.Models;
using Camembert.Core.Services;

namespace Camembert.Core.Tests;

public sealed class ScanHistoryTests : IDisposable
{
    readonly string _directory = Directory.CreateTempSubdirectory("CamembertTests_").FullName;
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Summaries_are_read_back_last_one_wins_and_damaged_lines_are_skipped()
    {
        var tree = new FileTree(@"D:\");
        var batch = new ChildBatch();
        batch.Add("[FILMS] été", 0, true);
        batch.Add("a.iso", 40, false);
        int films = tree.AddChildren(FileTree.Root, batch);
        batch.Clear();
        batch.Add("x.mkv", 60, false);
        tree.AddChildren(films, batch);
        tree.Aggregate();

        var history = new ScanHistory(_directory);
        Assert.Empty(history.Load());
        var old = new DateTime(2026, 12, 1);
        Assert.Null(history.Add(ScanRecord.From(tree, old, @"D:\", used: 100, free: 50, files: 2, refused: 288)));
        File.AppendAllText(Path.Combine(_directory, "Camembert.historique.jsonl"), "{ligne coupée\nnull\n{}\n");
        Assert.Null(history.Add(ScanRecord.From(tree, old.AddDays(20), @"d:\", 130, 20, 2, 0)));

        var records = history.Load();
        Assert.Equal(2, records.Count);
        Assert.Equal(60, records[0].Folders["[FILMS] été"]);
        Assert.Equal(130, ScanHistory.Last(records, @"D:\")!.Used);
        Assert.Null(ScanHistory.Last(records, @"C:\"));
    }

    [Theory]
    [InlineData(288, 509, true)]
    [InlineData(2, 0, false)]   // dossiers que Windows garde toujours pour lui
    [InlineData(0, 30, false)]  // écart sans refus : métadonnées, réservations
    public void A_disk_is_partial_only_when_refusals_hide_a_notable_share(long refused, long missingGigabytes, bool expected) =>
        Assert.Equal(expected, new ScanRecord(DateTime.Now, @"D:\", missingGigabytes << 30, 0, 0, 1, refused, []).IsPartial);

    [Fact]
    public void Unwritable_folder_is_reported() =>
        Assert.NotNull(new ScanHistory(Path.Combine(_directory, "absent")).Add(ScanRecord.From(new FileTree(@"C:\"), DateTime.Now, @"C:\", 1, 1, 0, 0)));
}
