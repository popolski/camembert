using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Camembert.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace Camembert.Scanner.Duplicates;

/// <summary>Fichiers au contenu strictement identique.</summary>
public sealed record DuplicateGroup(long Size, int[] Nodes)
{
    /// <summary>Place récupérée en ne gardant qu'une copie.</summary>
    public long Wasted => Size * (Nodes.Length - 1);
}

public sealed class DuplicateProgress
{
    public long BytesToRead, BytesRead;
    /// <summary>Fichiers écartés : illisibles avec ce compte, modifiés depuis l'analyse, ou restés dans le cloud.</summary>
    public int Skipped;
    public volatile string CurrentPath = "";
}

/// <summary>
/// Recherche de doublons en trois tris, du moins cher au plus cher : même taille (déjà connue), même début et même fin,
/// puis contenu entier (SHA-256). Lecture seule. Deux noms d'un même fichier (lien physique) ne sont pas des doublons.
/// </summary>
public static class DuplicateFinder
{
    const int Sample = 64 << 10, Buffer = 1 << 20;
    const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000;

    /// <param name="isExcluded">Vrai pour un chemin à ne pas examiner (emplacements système protégés).</param>
    // ponytail: un fichier à la fois, le bon choix sur un disque dur ; lire en parallèle si un SSD devient le cas courant.
    public static List<DuplicateGroup> Find(FileTree tree, long minSize, Func<string, bool> isExcluded, DuplicateProgress progress, CancellationToken cancellation)
    {
        var bySize = new Dictionary<long, List<int>>();
        for (int id = 1; id < tree.Count; id++)
        {
            if (tree.IsDirectory(id) || tree.IsRemoved(id) || tree.Size(id) < minSize) continue;
            if (!bySize.TryGetValue(tree.Size(id), out var list)) bySize[tree.Size(id)] = list = [];
            list.Add(id);
        }

        var candidates = new List<(long Size, List<int> Nodes)>();
        foreach (var (size, nodes) in bySize.Where(g => g.Value.Count > 1))
        {
            cancellation.ThrowIfCancellationRequested();
            var seen = new HashSet<(uint, ulong)>();
            foreach (var similar in Split(nodes.Where(n => !isExcluded(tree.GetPath(n))).ToList(), n => SampleKey(n, size, seen)))
                candidates.Add((size, similar));
        }

        progress.BytesToRead = candidates.Sum(c => c.Size * c.Nodes.Count);
        var groups = new List<DuplicateGroup>();
        foreach (var (size, nodes) in candidates.OrderByDescending(c => c.Size * (c.Nodes.Count - 1)))
            foreach (var identical in Split(nodes, n => ContentKey(n, size)))
                groups.Add(new DuplicateGroup(size, [.. identical]));
        return groups.OrderByDescending(g => g.Wasted).ToList();

        List<List<int>> Split(List<int> nodes, Func<int, string?> key)
        {
            if (nodes.Count < 2) return [];
            return nodes.Select(n => (Node: n, Key: key(n))).Where(x => x.Key is not null)
                .GroupBy(x => x.Key).Where(g => g.Count() > 1).Select(g => g.Select(x => x.Node).ToList()).ToList();
        }

        string? SampleKey(int node, long size, HashSet<(uint, ulong)> seen) => Read(node, size, stream =>
        {
            if (Identity(stream.SafeFileHandle) is { } identity && !seen.Add(identity)) return null; // autre nom du même fichier
            var sample = new byte[Sample * 2];
            int read = stream.ReadAtLeast(sample.AsSpan(0, Sample), Sample, throwOnEndOfStream: false);
            if (size > Sample)
            {
                stream.Position = Math.Max(size - Sample, Sample);
                read += stream.ReadAtLeast(sample.AsSpan(Sample), Sample, throwOnEndOfStream: false);
            }
            return Convert.ToHexString(SHA256.HashData(sample));
        });

        string? ContentKey(int node, long size)
        {
            long done = 0;
            string? key = Read(node, size, stream =>
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[Buffer];
                int read;
                while ((read = stream.Read(buffer)) > 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    hash.AppendData(buffer, 0, read);
                    done += read;
                    Interlocked.Add(ref progress.BytesRead, read);
                }
                return done == size ? Convert.ToHexString(hash.GetHashAndReset()) : null;
            });
            Interlocked.Add(ref progress.BytesRead, size - done); // fichier écarté : son travail n'est plus à faire
            return key;
        }

        string? Read(int node, long size, Func<FileStream, string?> use)
        {
            cancellation.ThrowIfCancellationRequested();
            string path = tree.GetPath(node);
            progress.CurrentPath = path;
            try
            {
                var info = new FileInfo(path);
                // Identique à ce que l'analyse a vu ; un fichier resté dans le cloud n'est pas téléchargé pour ça.
                if (info.Exists && info.Length == size && (info.Attributes & CloudOnly) == 0 &&
                    (tree.ModifiedTicks(node) == 0 || info.LastWriteTimeUtc.ToFileTimeUtc() == tree.ModifiedTicks(node)))
                {
                    using var stream = new FileStream(path, new FileStreamOptions
                    { Share = FileShare.ReadWrite | FileShare.Delete, Options = FileOptions.SequentialScan, BufferSize = 0 });
                    return use(stream);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Interlocked.Increment(ref progress.Skipped);
            return null;
        }
    }

    static (uint Volume, ulong File)? Identity(SafeFileHandle handle) =>
        GetFileInformationByHandle(handle, out var info) ? (info.VolumeSerialNumber, (ulong)info.FileIndexHigh << 32 | info.FileIndexLow) : null;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct FileInformation
    {
        public uint FileAttributes;
        public long CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
}
