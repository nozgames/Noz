using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// What the strips and the sheets draw (Held.cs, Render.TriangleColours): the spear in the hand until it
// is thrown, a kit's own list of clips, each face in its palette colour.
public class HeldPictureTests
{
    private static string Kit(string name) => TestProject.Character(name);

    [Fact]
    public void TheThrownSpearIsDrawnUntilItLeavesTheHand()
    {
        var kit = Kit("captain");
        var rig = Rigged.Load(kit);
        Assert.Contains(Held.Drawn(kit, rig, "idle", [], 0, 20), p => p.Name == "spear");
        Assert.Contains(Held.Drawn(kit, rig, "throw", [("release", 21)], 21, 21), p => p.Name == "spear");
        Assert.DoesNotContain(Held.Drawn(kit, rig, "recover", [], 0, 15), p => p.Name == "spear");
        var held = Held.With(rig, Held.Of(kit, rig));
        Assert.True(held.Mesh.P.Length > rig.Mesh.P.Length);
    }

    // An axe or a staff in many pieces is a tool, a chain a rope of which only the fist's link is placed.
    [Theory]
    [InlineData("captain", "spear", false)]
    [InlineData("captain", "chain", true)]
    public void OnlyAChainIsARope(string kit, string name, bool rope)
    {
        var path = Kit(kit);
        var rig = Rigged.Load(path);
        var props = Held.Of(path, rig);
        Held.With(rig, props);
        var prop = props.Single(p => p.Name == name);
        Assert.Equal(rope, prop.Rope);
        Assert.Equal(!rope, prop.Faces.Count == RigFile.Read(prop.Path).Faces.Count);
    }

    [Fact]
    public void AKitsHiddenClipIsNotItsOwn()
    {
        var names = Rig.MeshClip.Of(Kit("captain")).Select(c => c.Name).ToList();
        Assert.Contains("throw", names);
        Assert.DoesNotContain("strike", names);
    }

    [Fact]
    public void AFaceIsDrawnInItsOwnPaletteColour()
    {
        var rig = Rigged.Load(Kit("captain"));
        var colours = Render.TriangleColours(rig, TestPaths.Palette);
        Assert.Equal(rig.Mesh.Tris.Length, colours.Length);
        Assert.Equal(3, colours.Distinct().Count());        // skin, leather, steel
    }

    // The captain's raise is played over his own idle, not over the bare file of that name.
    [Fact]
    public void AnAdditiveClipIsPosedOverTheKitsOwnIdle()
    {
        var kit = Kit("captain");
        var listed = Rig.MeshClip.Of(kit);
        var under = listed.Find(c => c.Name == "raise")!.Played(listed).Under;
        Assert.NotNull(under);
        Assert.Equal(listed.Find(c => c.Name == "idle")!.Layer, under.Layer);
    }
}
