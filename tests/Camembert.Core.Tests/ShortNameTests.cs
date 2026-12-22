using Camembert.Core.Services;

namespace Camembert.Core.Tests;

public class ShortNameTests
{
    [Theory]
    [InlineData("Six.Feet.Under.S05.MULTi.1080p.BluRay.x264", "Six Feet Under S05")]
    [InlineData("Happy.Valley.iNTEGRALE.MULTi.1080p.BluRay.x264-NoNE", "Happy Valley")]
    [InlineData("La Chute du faucon noir (2001) 2160p AC3.mkv", "La Chute du faucon noir")]
    [InlineData("2001 A Space Odyssey (1968) 2160p.mkv", "2001 A Space Odyssey")]
    [InlineData("Blade.Runner.2049.2017.1080p.WEB-DL", "Blade Runner 2049")]
    // Sans mention technique, rien ne change : année d'un dossier personnel, extension, points.
    [InlineData("Photos 2023", "Photos 2023")]
    [InlineData("Camembert.App.dll", "Camembert.App.dll")]
    [InlineData("[4K]", "[4K]")]
    [InlineData("1080p", "1080p")]
    [InlineData("pagefile.sys", "pagefile.sys")]
    public void Technical_mentions_are_dropped_and_other_names_kept(string name, string expected) => Assert.Equal(expected, ShortName.Of(name));
}
