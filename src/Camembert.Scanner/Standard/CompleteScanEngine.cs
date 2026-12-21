using System.ComponentModel;
using System.Runtime.InteropServices;
using Camembert.Core.Interfaces;
using Camembert.Core.Models;

namespace Camembert.Scanner.Standard;

/// <summary>
/// Analyse standard avec le privilège de sauvegarde de Windows (SeBackupPrivilege) : lit la liste de tous les dossiers,
/// même ceux dont les droits excluent l'utilisateur. Lecture seule. Exige un processus administrateur.
/// </summary>
public sealed class CompleteScanEngine : IScanEngine
{
    public string Name => "analyse complète en administrateur";

    public FileTree Scan(string rootPath, ScanProgress progress, CancellationToken cancellation)
    {
        SetBackupPrivilege(true);
        try { return new StandardScanEngine().Scan(rootPath, progress, cancellation); }
        finally { SetBackupPrivilege(false); } // pas plus longtemps que nécessaire
    }

    /// <summary>Active ou rend le privilège, pour tout le processus. FindFirstFile ouvre déjà les dossiers en mode sauvegarde : rien d'autre à changer.</summary>
    static void SetBackupPrivilege(bool enabled)
    {
        const uint adjust = 0x20, query = 0x8;
        if (!OpenProcessToken(GetCurrentProcess(), adjust | query, out var token)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var privilege = new TokenPrivilege { Count = 1, Attributes = enabled ? 2u : 0u /* SE_PRIVILEGE_ENABLED */ };
            if (!LookupPrivilegeValueW(null, "SeBackupPrivilege", out privilege.Luid) ||
                !AdjustTokenPrivileges(token, false, ref privilege, 0, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            // Réussit même si le compte ne possède pas le privilège : c'est le code d'erreur qui le dit.
            if (Marshal.GetLastPInvokeError() != 0)
                throw new UnauthorizedAccessException("Le privilège de sauvegarde exige des droits d'administrateur.");
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct TokenPrivilege
    {
        public uint Count;
        public long Luid;
        public uint Attributes;
    }

    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivilege state, int length, IntPtr previous, IntPtr returnLength);
}
