using Camembert.Core.Services;

namespace Camembert.Core.Tests;

public class SunburstOutlineTests
{
    [Fact]
    public void A_past_scan_gives_two_rings_with_the_hues_of_the_full_diagram()
    {
        var outline = SunburstLayout.Outline(new() { ["Jeux"] = 500, ["Films"] = 300, ["Films\\A"] = 200, ["Films\\B"] = 1, ["Jeux\\X"] = 500, ["a"] = 199, ["b"] = 1 });

        Assert.Equal(["Jeux", "Films", "a"], outline.Top.Select(t => t.Name));
        var first = outline.Segments.Where(s => s.Depth == 1).ToList();
        Assert.Equal([0, 1, 2], first.Select(s => s.Node)); // « b », trop petit et sous la moitié du seuil, n'est pas dessiné
        Assert.Equal([180, 108, 71.64f], first.Select(s => s.Sweep), (a, b) => Math.Abs(a - b) < 0.01);
        Assert.Equal((170 + 90) / 360f, first[0].Hue, 3);
        // Sous-dossiers de Films : A, puis le reste en sourdine ; « a » n'a pas de détail connu.
        Assert.Equal([(0, 180f, 72f), (-1, 252f, 36f)], outline.Segments.Where(s => s.Depth == 2 && s.Start >= 180).Select(s => (s.Node, s.Start, MathF.Round(s.Sweep, 2))));
        Assert.All(outline.Segments, s => Assert.True(s.Start + s.Sweep <= 360.01));
    }

    [Fact]
    public void The_smallest_folders_share_one_grey_segment_and_an_empty_scan_draws_nothing()
    {
        var folders = Enumerable.Range(0, 200).ToDictionary(i => $"petit {i}", _ => 1L);
        folders["gros"] = 1000;
        var group = SunburstLayout.Outline(folders).Segments[^1];
        Assert.Equal((-1, 200), (group.Node, group.GroupCount));
        Assert.True(group.Hue < 0);
        Assert.Equal(360, group.Start + group.Sweep, 2);

        Assert.Empty(SunburstLayout.Outline([]).Segments);
        Assert.Empty(SunburstLayout.Outline(new() { ["vide"] = 0 }).Segments);
    }
}
