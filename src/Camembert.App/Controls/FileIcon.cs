using Camembert.Core.Services;

namespace Camembert.App.Controls;

/// <summary>Symbole (Segoe Fluent Icons) et teinte (0..1, négative = ardoise) d'une pastille.</summary>
public readonly record struct TileIcon(string Glyph, float Hue)
{
    public static TileIcon Of(string name, bool isDirectory) => isDirectory ? new("\uE8B7", 0.115f) : FileTypes.Category(name) switch
    {
        FileCategory.Images => new("\uE8B9", 0.92f),
        FileCategory.Videos => new("\uE714", 0.74f),
        FileCategory.Audio => new("\uE8D6", 0.03f),
        FileCategory.Documents => new("\uE8A5", 0.59f),
        FileCategory.Archives => new("\uE7B8", 0.08f),
        FileCategory.Code => new("\uE943", 0.43f),
        FileCategory.Programs => new("\uE737", 0.52f),
        _ => new("\uE7C3", -1),
    };
}
