using System.Text.RegularExpressions;

namespace Camembert.Core.Services;

/// <summary>
/// Titre lisible d'un film ou d'une série dont le nom porte des mentions techniques :
/// « Six.Feet.Under.S05.MULTi.1080p.BluRay » devient « Six Feet Under S05 ». Affichage dans le dessin seulement ;
/// un nom sans mention technique n'est jamais modifié.
/// </summary>
public static partial class ShortName
{
    [GeneratedRegex(@"(?<=[\w)\]][\s._\-(\[]+)(\d{3,4}p|[24]K|UHD|x26[45]|[hx]\.?26[45]|HEVC|AVC|AV1|XviD|DivX|Blu-?Ray|BDRip|BRRip|DVDRip|HDTV|HDRip|WEB(-?(DL|Rip))?|REMUX|MULTi|TRUEFRENCH|FRENCH|VOSTFR|VFF|VFQ|iNTEGRALE)(?=$|[\s._\-)\]])", RegexOptions.IgnoreCase)]
    private static partial Regex Technical();

    // Année après le titre, avec tout ce qui la suit ; un nom qui commence par une année (« 2001 … ») la garde.
    [GeneratedRegex(@"(?<=\w)[\s(\[]+(19\d\d|20[0-3]\d)\b.*$")]
    private static partial Regex Year();

    public static string Of(string name)
    {
        var tag = Technical().Match(name);
        if (!tag.Success) return name;
        string title = name[..tag.Index].Replace('.', ' ').Replace('_', ' ');
        title = Year().Replace(title, "").Trim(' ', '-', '(', '[');
        return title.Length >= 2 ? title : name;
    }
}
