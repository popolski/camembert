namespace Camembert.Core.Services;

/// <summary>
/// Fichiers internes de NTFS, à la racine d'un volume lu par la MFT. Ils occupent vraiment le disque, mais personne ne
/// peut les ouvrir ni les supprimer : la liste d'Explorer n'en donne que le total.
/// </summary>
public static class NtfsMetafiles
{
    static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
        { "$MFT", "$MFTMirr", "$LogFile", "$Volume", "$AttrDef", "$Bitmap", "$Boot", "$BadClus", "$Secure", "$UpCase", "$Extend" };

    /// <param name="name">Nom d'un élément à la racine du volume. « $Recycle.Bin » est un dossier ordinaire.</param>
    public static bool Contains(string name) => Names.Contains(name);
}
