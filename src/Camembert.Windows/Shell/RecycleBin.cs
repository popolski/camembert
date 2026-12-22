using System.Runtime.InteropServices;
using System.Security.Principal;
using Camembert.Core.Services;

namespace Camembert.Windows.Shell;

/// <summary>Corbeille de l'utilisateur, sur tous les disques fixes.</summary>
public static class RecycleBin
{
    /// <summary>
    /// Taille et nombre d'éléments, en lisant directement les dossiers <c>$Recycle.Bin\&lt;SID&gt;</c> : rapide, quand
    /// l'API Windows équivalente (SHQueryRecycleBin) peut mettre plusieurs minutes. Chaque élément supprimé y est
    /// une paire « $I… » (sa fiche) et « $R… » (son contenu).
    /// </summary>
    public static (long Size, int Count) Measure()
    {
        long size = 0;
        int count = 0;
        foreach (var bin in Folders())
        {
            try
            {
                foreach (var entry in bin.EnumerateFileSystemInfos("$R*"))
                {
                    count++;
                    size += entry is FileInfo file ? file.Length : CleanupCatalog.DirectorySize((DirectoryInfo)entry);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return (size, count);
    }

    /// <summary>Dossier de la Corbeille de l'utilisateur sur chaque disque fixe qui en a un.</summary>
    static List<DirectoryInfo> Folders()
    {
        string sid = WindowsIdentity.GetCurrent().User!.Value;
        return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new DirectoryInfo(Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin", sid))).Where(b => b.Exists).ToList();
    }

    /// <summary>
    /// Vide la Corbeille de tous les disques. Définitif. À n'appeler qu'après une confirmation explicite.
    /// Renvoie null en cas de succès, sinon la raison de l'échec.
    /// </summary>
    public static Task<string?> EmptyAsync(IntPtr owner)
    {
        var completion = new TaskCompletionSource<string?>();
        // API Shell : thread STA, hors du thread d'interface (peut durer longtemps).
        var thread = new Thread(() =>
        {
            foreach (var bin in Folders()) Erase(bin);
            // Windows termine : ce qui resterait, et l'icône du bureau.
            int hr = SHEmptyRecycleBinW(owner, null, NoConfirmation | NoProgressUi | NoSound);
            SHUpdateRecycleBinIcon();
            // S_OK, ou « vide » (0x8000FFFF) quand il n'y avait rien.
            completion.SetResult(hr >= 0 || unchecked((uint)hr) == 0x8000FFFF ? null : $"Windows n'a pas pu vider la Corbeille (code 0x{hr:X8}).");
        }) { IsBackground = true, Name = "Camembert vider la Corbeille" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    /// <summary>
    /// Supprime pour de bon les éléments présents dans <paramref name="bin"/>. Windows seul est environ dix fois plus lent
    /// (mesuré : 7,2 s contre 0,7 s pour 16 740 fichiers) et ignore les contenus « $R… » privés de leur fiche « $I… »,
    /// restes d'un vidage interrompu. Une fiche ne part qu'après son contenu : un élément verrouillé reste visible et
    /// restaurable. Les liens et jonctions sont supprimés sans être suivis.
    /// </summary>
    internal static void Erase(DirectoryInfo bin)
    {
        try
        {
            Parallel.ForEach(bin.GetFileSystemInfos("$R*"), new ParallelOptions { MaxDegreeOfParallelism = 8 }, Delete);
            foreach (var info in bin.GetFiles("$I*"))
            {
                string content = Path.Combine(bin.FullName, "$R" + info.Name[2..]);
                if (!File.Exists(content) && !Directory.Exists(content)) Delete(info);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        static void Delete(FileSystemInfo entry)
        {
            try
            {
                try { Remove(entry); }
                catch (UnauthorizedAccessException)
                {
                    // Fichiers en lecture seule (dépôts Git…) : lever l'attribut, puis recommencer.
                    if (entry is DirectoryInfo { LinkTarget: null } folder)
                        foreach (var file in folder.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                            file.Attributes = FileAttributes.Normal;
                    else if (entry is FileInfo { LinkTarget: null }) entry.Attributes = FileAttributes.Normal;
                    Remove(entry);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // verrouillé : reste dans la Corbeille
        }

        static void Remove(FileSystemInfo entry)
        {
            if (entry is DirectoryInfo folder) folder.Delete(recursive: true);
            else entry.Delete();
        }
    }

    const uint NoConfirmation = 0x1, NoProgressUi = 0x2, NoSound = 0x4;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHEmptyRecycleBinW(IntPtr owner, string? rootPath, uint flags);

    [DllImport("shell32.dll")]
    static extern int SHUpdateRecycleBinIcon();
}
