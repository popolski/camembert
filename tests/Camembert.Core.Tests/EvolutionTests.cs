using Camembert.Core.Models;
using Camembert.Core.Services;

namespace Camembert.Core.Tests;

public class EvolutionTests
{
    const long G = 1L << 30;
    static readonly DateTime Day = new(2026, 12, 1);

    static ScanRecord Record(int day, long used, params (string Path, long Size)[] folders) =>
        new(Day.AddDays(day), @"D:\", used * G, 0, used * G, 1, 0, folders.ToDictionary(f => f.Path, f => f.Size * G));

    [Fact]
    public void Summary_details_large_folders_at_any_depth_and_every_root_item()
    {
        var tree = new FileTree(@"D:\");
        var batch = new ChildBatch();
        batch.Add("films", 0, true);
        batch.Add("petit.txt", 5, false);
        int films = tree.AddChildren(FileTree.Root, batch);
        batch.Clear();
        batch.Add("gros", 0, true);
        batch.Add("maigre", 0, true);
        int gros = tree.AddChildren(films, batch);
        batch.Clear();
        batch.Add("a.mkv", 3 * G, false);
        tree.AddChildren(gros, batch);
        batch.Clear();
        batch.Add("b.mkv", 10, false);
        tree.AddChildren(gros + 1, batch);
        tree.Aggregate();
        Assert.Equal(["films", @"films\gros", "petit.txt"], ScanRecord.From(tree, Day, @"D:\", 1, 1, 1, 0).Folders.Keys.Order());
    }

    [Fact]
    public void A_change_is_reported_once_at_the_folder_that_explains_it()
    {
        var before = Record(0, 100, ("Users", 50), (@"Users\moi", 48), ("Jeux", 30), (@"Jeux\A", 20), ("Vide", 10), ("Fixe", 5));
        var after = Record(9, 130, ("Users", 80), (@"Users\moi", 78), (@"Users\moi\Videos", 30), ("Jeux", 40), (@"Jeux\A", 25), (@"Jeux\B", 5), ("Fixe", 5));
        Assert.Equal([(@"Users\moi\Videos", 30 * G), ("Jeux", 10 * G), ("Vide", -10 * G)],
            Evolution.Compare(before, after).OrderByDescending(c => c.Delta).Select(c => (c.Path, c.Delta)));
    }

    [Fact]
    public void Opposite_changes_inside_a_stable_folder_are_both_reported()
    {
        var changes = Evolution.Compare(Record(0, 100, ("D", 60), (@"D\ancien", 40)), Record(9, 100, ("D", 60), (@"D\nouveau", 40)));
        Assert.Equal([@"D\ancien", @"D\nouveau"], changes.Select(c => c.Path).Order());
    }

    [Fact]
    public void Full_date_extends_the_trend_and_stays_silent_when_history_is_too_short()
    {
        var steady = new[] { Record(0, 100), Record(10, 110), Record(20, 120) };
        Assert.Equal(Day.AddDays(50), Evolution.FullOn(steady, 150 * G)!.Value, TimeSpan.FromMinutes(1));
        Assert.Null(Evolution.FullOn(steady[..2], 150 * G));                                    // deux analyses
        Assert.Null(Evolution.FullOn([Record(0, 100), Record(1, 101), Record(2, 102)], 150 * G)); // deux jours
        Assert.Null(Evolution.FullOn([Record(0, 120), Record(10, 110), Record(20, 100)], 150 * G)); // se vide
        Assert.Null(Evolution.FullOn([Record(0, 100), Record(10, 100), Record(20, 100)], 150 * G)); // stable
        Assert.Null(Evolution.FullOn(steady, 100_000 * G));                                     // trop loin
    }
}
