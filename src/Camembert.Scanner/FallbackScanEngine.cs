using Camembert.Core.Interfaces;
using Camembert.Core.Models;
using Camembert.Core.Services;

namespace Camembert.Scanner;

/// <summary>
/// Essaie un moteur, puis un second si le premier échoue. Sert dans le processus élevé : certains disques refusent la
/// lecture directe de la MFT ; le parcours des dossiers prend alors le relais avec les mêmes droits.
/// <see cref="ScanProgress.Engine"/> dit lequel a réellement travaillé.
/// </summary>
public sealed class FallbackScanEngine(IScanEngine first, IScanEngine second) : IScanEngine
{
    public string Name => first.Name;

    public FileTree Scan(string rootPath, ScanProgress progress, CancellationToken cancellation)
    {
        progress.Engine = first.Name;
        try
        {
            return first.Scan(rootPath, progress, cancellation);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            progress.Reset();
            progress.FallbackReason = ErrorText.Describe(e);
            progress.Engine = second.Name;
            return second.Scan(rootPath, progress, cancellation);
        }
    }
}
