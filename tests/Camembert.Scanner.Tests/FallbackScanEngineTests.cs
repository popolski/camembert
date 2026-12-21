using Camembert.Core.Interfaces;
using Camembert.Core.Models;

namespace Camembert.Scanner.Tests;

public class FallbackScanEngineTests
{
    sealed class Fake(string name, Func<ScanProgress, FileTree> scan) : IScanEngine
    {
        public string Name => name;
        public FileTree Scan(string rootPath, ScanProgress progress, CancellationToken cancellation) => scan(progress);
    }

    [Fact]
    public void Second_engine_takes_over_from_zero_and_says_so()
    {
        var progress = new ScanProgress();
        var expected = new FileTree(@"D:\");
        var engine = new FallbackScanEngine(
            new Fake("rapide", p => { p.Files = 42; throw new IOException("Not supported", unchecked((int)0x80070032)); }),
            new Fake("complet", p => { Assert.Equal(0, p.Files); p.Files = 7; return expected; }));
        Assert.Same(expected, engine.Scan(@"D:\", progress, CancellationToken.None));
        Assert.Equal((7L, "complet"), (progress.Files, progress.Engine));
        Assert.NotNull(progress.FallbackReason);
    }

    [Fact]
    public void Cancellation_never_starts_the_second_engine()
    {
        var engine = new FallbackScanEngine(new Fake("a", _ => throw new OperationCanceledException()), new Fake("b", _ => throw new InvalidOperationException()));
        Assert.Throws<OperationCanceledException>(() => engine.Scan(@"D:\", new ScanProgress(), CancellationToken.None));
    }
}
