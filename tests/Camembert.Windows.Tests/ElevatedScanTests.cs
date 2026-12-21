using System.IO.Pipes;
using Camembert.Core.Interfaces;
using Camembert.Core.Models;
using Camembert.Windows.Elevation;

namespace Camembert.Windows.Tests;

/// <summary>Protocole du processus élevé, joué dans le même processus (aucun droit particulier).</summary>
public class ElevatedScanTests
{
    sealed class SlowEngine : IScanEngine
    {
        public string Name => "lent";
        public FileTree Scan(string rootPath, ScanProgress progress, CancellationToken cancellation)
        {
            var tree = new FileTree(rootPath);
            var batch = new ChildBatch();
            batch.Add("déjà lu.bin", 700, false);
            batch.Add("pas encore", 0, true);
            tree.AddChildren(FileTree.Root, batch);
            progress.Tree = tree;
            progress.Engine = "complet";
            progress.FallbackReason = "refusé";
            progress.Errors = 3;
            Thread.Sleep(5000); // une copie partielle part au bout de 4 s
            batch.Clear();
            batch.Add("suite.bin", 300, false);
            tree.AddChildren(2, batch);
            tree.Aggregate();
            return tree;
        }
    }

    [Fact]
    public async Task Partial_trees_engine_name_and_errors_cross_the_pipe_before_the_final_tree()
    {
        string name = "Camembert-test-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var host = Task.Run(() => ElevatedScan.RunHost(new SlowEngine(), @"X:\", name));
        await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var progress = new ScanProgress();
        var tree = await Task.Run(() => ElevatedScan.Receive(pipe, progress)).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(1000, tree.Size(FileTree.Root));
        Assert.NotNull(progress.Tree);
        Assert.Equal(700, progress.Tree.Size(FileTree.Root)); // copie prise en cours de route
        Assert.Equal(("complet", "refusé", 3L), (progress.Engine, progress.FallbackReason, progress.Errors));
        Assert.Equal(0, await host);
    }
}
