using System.Diagnostics;
using Camembert.Core.Interfaces;
using Camembert.Core.Models;
using Camembert.Scanner.Duplicates;
using Camembert.Scanner.Standard;

namespace Camembert.Scanner.Tests;

public sealed class DuplicateFinderTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("CamembertTests_").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>300 Ko : plus grand que les échantillons de début et de fin (2 × 64 Ko).</summary>
    void Make(string name, byte seed, int changedAt = -1)
    {
        var bytes = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7 + seed)).ToArray();
        if (changedAt >= 0) bytes[changedAt] ^= 0xFF;
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    (List<string[]> Groups, DuplicateProgress Progress) Find(Action? afterScan = null, Func<string, bool>? excluded = null)
    {
        var tree = new StandardScanEngine().Scan(_root, new ScanProgress(), CancellationToken.None);
        afterScan?.Invoke();
        var progress = new DuplicateProgress();
        var groups = DuplicateFinder.Find(tree, 1000, excluded ?? (_ => false), progress, CancellationToken.None);
        return (groups.Select(g => g.Nodes.Select(tree.Name).Order(StringComparer.Ordinal).ToArray()).ToList(), progress);
    }

    [Fact]
    public void Only_files_with_the_same_whole_content_are_grouped()
    {
        Make("a.bin", 1);
        Make(@"sous\b.bin", 1);
        Make("milieu.bin", 1, changedAt: 150_000); // même taille, même début, même fin
        Make("autre.bin", 2);
        File.WriteAllBytes(Path.Combine(_root, "petit1"), new byte[10]);
        File.WriteAllBytes(Path.Combine(_root, "petit2"), new byte[10]); // sous la taille minimale
        var (groups, progress) = Find();
        Assert.Equal(["a.bin", "b.bin"], Assert.Single(groups));
        Assert.Equal(progress.BytesToRead, progress.BytesRead);
        Assert.Equal(0, progress.Skipped);
    }

    [Fact]
    public void Two_names_of_one_file_are_not_duplicates()
    {
        Make("a.bin", 1);
        using (var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{Path.Combine(_root, "lien.bin")}\" \"{Path.Combine(_root, "a.bin")}\"") { CreateNoWindow = true })!)
            link.WaitForExit();
        Assert.Empty(Find().Groups);
    }

    [Fact]
    public void Changed_locked_and_excluded_files_are_left_out()
    {
        foreach (string name in new[] { "a", "b", "modifié", "verrouillé", "protégé" }) Make(name, 1);
        FileStream? locked = null;
        var (groups, progress) = Find(() =>
        {
            File.SetLastWriteTimeUtc(Path.Combine(_root, "modifié"), DateTime.UtcNow.AddHours(1));
            locked = new FileStream(Path.Combine(_root, "verrouillé"), FileMode.Open, FileAccess.Read, FileShare.None);
        }, path => path.EndsWith("protégé"));
        locked!.Dispose();
        Assert.Equal(["a", "b"], Assert.Single(groups));
        Assert.Equal(2, progress.Skipped);
    }

    [Fact]
    public void Search_can_be_cancelled()
    {
        Make("a", 1);
        Make("b", 1);
        var tree = new StandardScanEngine().Scan(_root, new ScanProgress(), CancellationToken.None);
        Assert.Throws<OperationCanceledException>(() => DuplicateFinder.Find(tree, 1000, _ => false, new DuplicateProgress(), new CancellationToken(true)));
    }
}
