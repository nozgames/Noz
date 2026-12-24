//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A kit's parts in object mode (MeshKitParts.cs, MeshEditor.KitParts.cs): the parts a kit has;
//  the hide set, one per kit and the same for every editor that asks for it (the kit's and the
//  ones nested in it), kept per user (`.noz/project.cfg`) and never in the kit's file; the faces
//  a hidden part leaves out; a click's part (hidden ones skipped); Blender's object-mode selection
//  (click, Shift, nothing, select all, hidden parts leave it); Tab into the selected part and back
//  with the part still selected, and out when nothing is selected.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshKitPartsTests
{
    private const string NoCover = "version 1\nparent \"body.mesh\"\npalette palette\nitems cover=#false {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n}\n";

    private static MeshFile Kit(out string path, bool cover = false)
    {
        path = MeshKitTests.KitFiles(out _, cover ? null : NoCover);
        var kit = MeshFile.LoadResolved(path);
        Assert.True(kit.IsResolvedKit);
        return kit;
    }

    private static string UniqueKit() => "kit_" + Guid.NewGuid().ToString("N");

    [Fact]
    public void AKitsPartsAreItsBodyItemsPropsAndEffects()
    {
        var kit = Kit(out _);
        Assert.Equal(["body", "item:tube", "item:badge"], MeshKitPart.Of(kit));
        Assert.Equal(["body", "item:tube", "item:badge", "effect:glow"], MeshKitPart.Of(kit, ["glow"]));
        Assert.True(MeshKitPart.Selectable("item:tube"));
        Assert.True(MeshKitPart.Selectable("prop:staff"));
        Assert.False(MeshKitPart.Selectable("effect:glow"));

        // A part as a person writes it: in full, or the bare name.
        var parts = MeshKitPart.Of(kit, ["glow"]);
        Assert.Equal("item:tube", MeshKitPart.Parse("tube", parts));
        Assert.Equal("item:badge", MeshKitPart.Parse("ITEM:BADGE", parts));
        Assert.Equal("effect:glow", MeshKitPart.Parse("glow", parts));
        Assert.Equal("body", MeshKitPart.Parse("body", parts));
        Assert.Null(MeshKitPart.Parse("cape", parts));
    }

    [Fact]
    public void AHiddenPartLeavesItsFacesOutAndNothingElse()
    {
        var kit = Kit(out _).Kit!;
        var hidden = new HashSet<string>();
        var ranges = new List<int>();

        MeshKitPart.Omits(kit, hidden.Contains, -1, false, ranges);
        Assert.Empty(ranges);

        hidden.Add("item:tube");
        MeshKitPart.Omits(kit, hidden.Contains, -1, false, ranges);
        Assert.Equal([kit.ItemFirstFace[0], kit.ItemFaceCounts[0]], ranges);

        // The item nested over the kit (it draws itself) and the body it asks the kit not to draw.
        hidden.Clear();
        hidden.Add("item:badge");
        MeshKitPart.Omits(kit, hidden.Contains, 0, true, ranges);
        Assert.Equal([0, kit.ParentFaceCount, kit.ItemFirstFace[0], kit.ItemFaceCounts[0], kit.ItemFirstFace[1], kit.ItemFaceCounts[1]], ranges);

        hidden.Add("body");
        MeshKitPart.Omits(kit, hidden.Contains, -1, false, ranges);
        Assert.Equal([0, kit.ParentFaceCount, kit.ItemFirstFace[1], kit.ItemFaceCounts[1]], ranges);
    }

    [Fact]
    public void AClickPicksTheNearestShownPart()
    {
        var source = Kit(out _);
        var kit = source.Kit!;
        var positions = source.Vertices.ToArray();
        var hidden = new HashSet<string>();
        // From the front at waist height: the tube around the box.
        var front = (Origin: new Vector3(0, 0.5f, 5), Direction: -Vector3.UnitZ);
        // From above, down the middle: the box's top (the tube is open at its ends).
        var above = (Origin: new Vector3(0, 5, 0), Direction: -Vector3.UnitY);
        // At the badge, far to the side.
        var badge = (Origin: new Vector3(2.07f, 0.02f, 5), Direction: -Vector3.UnitZ);

        Assert.Equal("item:tube", MeshKitPart.Pick(source, kit, positions, front.Origin, front.Direction, hidden.Contains, out var d));
        Assert.Equal(5 - 0.125f, d, 4);
        Assert.Equal("body", MeshKitPart.Pick(source, kit, positions, above.Origin, above.Direction, hidden.Contains, out _));
        Assert.Equal("item:badge", MeshKitPart.Pick(source, kit, positions, badge.Origin, badge.Direction, hidden.Contains, out _));
        Assert.Null(MeshKitPart.Pick(source, kit, positions, new Vector3(5, 5, 5), -Vector3.UnitZ, hidden.Contains, out _));

        // Hidden parts are not picked: through the tube to the box.
        hidden.Add("item:tube");
        Assert.Equal("body", MeshKitPart.Pick(source, kit, positions, front.Origin, front.Direction, hidden.Contains, out d));
        Assert.Equal(5 - 0.1f, d, 4);
        hidden.Add("body");
        Assert.Null(MeshKitPart.Pick(source, kit, positions, front.Origin, front.Direction, hidden.Contains, out _));

        // Where the surface is drawn decides (a pose): the tube moved away, the box is hit.
        hidden.Clear();
        var moved = (Vector3[])positions.Clone();
        for (var v = kit.ItemFirstVertex[0]; v < kit.ItemFirstVertex[0] + 8; v++) moved[v] += new Vector3(3, 0, 0);
        Assert.Equal("body", MeshKitPart.Pick(source, kit, moved, front.Origin, front.Direction, hidden.Contains, out _));
    }

    [Fact]
    public void APartsTrianglesAreItsOwnFaces()
    {
        var source = Kit(out _);
        var kit = source.Kit!;
        var triangles = new List<Vector3>();
        Assert.True(MeshKitPart.Triangles(source, kit, "item:tube", source.Vertices.ToArray(), triangles));
        Assert.Equal(4 * 2 * 3, triangles.Count);
        Assert.All(triangles, p => Assert.Equal(0.125f, MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Z)), 4));
        triangles.Clear();
        Assert.True(MeshKitPart.Triangles(source, kit, "item:badge", source.Vertices.ToArray(), triangles));
        Assert.Equal(3, triangles.Count);
        Assert.False(MeshKitPart.Triangles(source, kit, "prop:staff", source.Vertices.ToArray(), triangles));
    }

    [Fact]
    public void TheHideSetIsOnePerKitSharedByItsEditorsAndKeptPerUser()
    {
        var name = UniqueKit();
        var previous = MeshKitHidden.Changed;
        var changes = 0;
        MeshKitHidden.Changed = () => changes++;
        try
        {
            // The kit's editor and an item nested in it ask for the same set.
            var inKit = MeshKitHidden.For(name);
            var inItem = MeshKitHidden.For(name.ToUpperInvariant());
            Assert.Same(inKit, inItem);

            Assert.True(inItem.Set("item:pauldron", true));
            Assert.True(inKit.IsHidden("item:pauldron"));
            Assert.False(inItem.Set("item:pauldron", true));
            Assert.True(inKit.Toggle("item:scarf"));
            Assert.True(inKit.Hide(["body", "item:scarf"]));
            Assert.Equal(3, changes);
            Assert.Equal("body item:pauldron item:scarf", inKit.ToString());

            // The kit's own prop and effect eyes: those entries become exactly theirs.
            Assert.True(inKit.SetProps(["staff"]));
            Assert.True(inKit.SetEffects(["glow"]));
            Assert.False(inKit.SetProps(["staff"]));
            Assert.Equal(["staff"], inKit.Props());
            Assert.Equal(["glow"], inKit.Effects());
            Assert.True(inKit.SetProps([]));
            Assert.Empty(inKit.Props());

            // Kept per user: written to the settings, read back after a restart.
            var props = new PropertySet();
            MeshKitHidden.SaveSettings(props);
            Assert.Equal("body effect:glow item:pauldron item:scarf", props.GetString(MeshKitHidden.SettingsGroup, name, ""));
            var text = props.SaveToString();
            inKit.ShowAll();
            Assert.Equal(0, inKit.Count);
            MeshKitHidden.LoadSettings(PropertySet.Load(text)!);
            Assert.True(MeshKitHidden.For(name).IsHidden("item:scarf"));
            Assert.Equal(4, MeshKitHidden.For(name).Count);

            // Alt+H: everything shown, and nothing written for a kit with nothing hidden.
            var revision = inKit.Revision;
            Assert.True(inKit.ShowAll());
            Assert.True(inKit.Revision > revision);
            Assert.False(inKit.ShowAll());
            props = new PropertySet();
            MeshKitHidden.SaveSettings(props);
            Assert.False(props.HasKey(MeshKitHidden.SettingsGroup, name));
        }
        finally
        {
            MeshKitHidden.For(name).ShowAll();
            MeshKitHidden.Changed = previous;
        }
    }

    // A mesh that only holds props keeps their eyes in the same group, the nested ones' too, beside
    // the kits' lines as they were written before; a solo's own set never gets there.
    [Fact]
    public void AHoldersPropsAreKeptBesideTheKits()
    {
        var (kit, arms) = (UniqueKit(), "arms_" + Guid.NewGuid().ToString("N"));
        var (changed, propsChanged) = (MeshKitHidden.Changed, MeshKitHidden.PropsChanged);
        var told = new List<string>();
        (MeshKitHidden.Changed, MeshKitHidden.PropsChanged) = (null, told.Add);
        try
        {
            MeshKitHidden.LoadSettings(PropertySet.Load($"[mesh_kit_hidden]\n{kit} = item:giant_scarf body prop:keg\n")!);
            Assert.Equal(["body", "item:giant_scarf", "prop:keg"], MeshKitHidden.For(kit).Parts);
            Assert.Equal([kit], told);

            var tree = MeshOutlinerTree.Build(MeshFile.Resolve(MeshFile.Load(MeshPropTests.WriteFixture(MeshPropTests.NewFolder()))));
            var normal = new HashSet<string> { "shotgun", "gun/magazine" };
            Assert.True(MeshKitHidden.For(arms).SetProps(normal));
            Assert.Equal([kit, arms], told);
            Assert.NotEqual(normal, tree.SoloHidden(tree.FindProp("shotgun")!, normal));
            Assert.False(MeshKitHidden.For(arms).SetProps(normal));
            Assert.Equal([kit, arms], told);

            var props = new PropertySet();
            MeshKitHidden.SaveSettings(props);
            Assert.Equal("prop:gun/magazine prop:shotgun", props.GetString(MeshKitHidden.SettingsGroup, arms, ""));
            var text = props.SaveToString();
            MeshKitHidden.For(arms).ShowAll();
            MeshKitHidden.LoadSettings(PropertySet.Load(text)!);
            Assert.Equal(["gun/magazine", "shotgun"], MeshKitHidden.For(arms).Props());
            Assert.Equal(["body", "item:giant_scarf", "prop:keg"], MeshKitHidden.For(kit).Parts);
            Assert.Equal([kit, arms, arms, arms], told);
        }
        finally
        {
            MeshKitHidden.For(kit).ShowAll();
            MeshKitHidden.For(arms).ShowAll();
            (MeshKitHidden.Changed, MeshKitHidden.PropsChanged) = (changed, propsChanged);
        }
    }

    [Fact]
    public void TheKitsFileNeverCarriesTheHideSet()
    {
        Kit(out var path);
        var before = File.ReadAllBytes(path);
        var meta = path + ".meta";
        var name = Path.GetFileNameWithoutExtension(path) + "_" + Guid.NewGuid().ToString("N");
        var hidden = MeshKitHidden.For(name);
        hidden.Set("item:tube", true);
        hidden.Set("body", true);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(File.Exists(meta));
        // The kit's text as written by a save has no trace of it either.
        Assert.DoesNotContain("hidden", MeshFile.Load(path).Write());
        hidden.ShowAll();
    }

    [Fact]
    public void SelectionIsBlendersObjectMode()
    {
        var selection = new MeshKitSelection();
        Assert.Null(selection.Active);

        // A click: that part alone, active.
        selection.Click("item:wrap_left", extend: false);
        Assert.Equal(["item:wrap_left"], selection.Parts);
        Assert.Equal("item:wrap_left", selection.Active);

        // Shift adds and makes active; Shift on another selected one makes it active.
        selection.Click("item:scarf", extend: true);
        Assert.Equal(["item:wrap_left", "item:scarf"], selection.Parts);
        Assert.Equal("item:scarf", selection.Active);
        selection.Click("item:wrap_left", extend: true);
        Assert.Equal("item:wrap_left", selection.Active);
        Assert.Equal(2, selection.Count);
        // Shift on the active one takes it out.
        selection.Click("item:wrap_left", extend: true);
        Assert.Equal(["item:scarf"], selection.Parts);
        Assert.Equal("item:scarf", selection.Active);

        // Shift+click on nothing keeps it; a click on nothing clears it.
        selection.Click(null, extend: true);
        Assert.Equal(1, selection.Count);
        selection.Click(null, extend: false);
        Assert.Equal(0, selection.Count);
        Assert.Null(selection.Active);

        // Select all, then the hidden ones leave.
        selection.SelectAll(["body", "item:scarf", "item:pauldron"]);
        Assert.Equal(3, selection.Count);
        Assert.Equal("body", selection.Active);
        var hidden = new HashSet<string> { "body" };
        Assert.True(selection.Keep(p => !hidden.Contains(p)));
        Assert.Equal(["item:scarf", "item:pauldron"], selection.Parts);
        Assert.Equal("item:pauldron", selection.Active);
        Assert.False(selection.Keep(p => !hidden.Contains(p)));
    }

    [Fact]
    public void ASurfaceModeEditsTheActiveItemOrPropElseTheBodyAndTheKitsModesStayTheKits()
    {
        // 1 / 2 / 3, 4 and 5 are surface modes; View, Animate and Ragdoll are not.
        Assert.True(MeshEditorModes.EditsSurface(MeshEditorMode.Select));
        Assert.True(MeshEditorModes.EditsSurface(MeshEditorMode.UVPaint));
        Assert.True(MeshEditorModes.EditsSurface(MeshEditorMode.WeightPaint));
        Assert.False(MeshEditorModes.EditsSurface(MeshEditorMode.View));
        Assert.False(MeshEditorModes.EditsSurface(MeshEditorMode.Animate));
        Assert.False(MeshEditorModes.EditsSurface(MeshEditorMode.Ragdoll));

        // Asked of the kit: the active item or prop (Blender's edit the active object), else the body.
        var selection = new MeshKitSelection();
        Assert.Equal(MeshKitPart.Body, MeshKitPart.EditTarget(selection.Active));
        selection.Click(MeshKitPart.Body, extend: false);
        Assert.Equal(MeshKitPart.Body, MeshKitPart.EditTarget(selection.Active));
        selection.Click("item:pauldron", extend: false);
        Assert.Equal("item:pauldron", MeshKitPart.EditTarget(selection.Active));
        selection.Click("prop:spear", extend: true);
        Assert.Equal("prop:spear", MeshKitPart.EditTarget(selection.Active));
        Assert.Equal(MeshKitPart.Body, MeshKitPart.EditTarget("effect:glow"));

        // While the body is edited in the kit: 1 to 5 stay on the body; View, 6 and 7 go back to
        // the kit (its object mode, its clip layers, its ragdoll overrides).
        foreach (var mode in new[] { MeshEditorMode.Select, MeshEditorMode.UVPaint, MeshEditorMode.WeightPaint })
            Assert.Equal(MeshEditorModes.BodyEditAction.Stay, MeshEditorModes.FromBodyEdit(mode));
        foreach (var mode in new[] { MeshEditorMode.View, MeshEditorMode.Animate, MeshEditorMode.Ragdoll })
            Assert.Equal(MeshEditorModes.BodyEditAction.BackToKit, MeshEditorModes.FromBodyEdit(mode));
    }

    [Fact]
    public void TabGoesIntoTheSelectedPartAndBackWithItSelected()
    {
        var selection = new MeshKitSelection();
        // Nothing selected: Tab leaves as everywhere; not a kit: the same.
        Assert.Equal(MeshKitPart.TabAction.Leave, MeshKitPart.Tab(hasParts: true, selection.Active));
        selection.Click("item:wrap_left", extend: false);
        Assert.Equal(MeshKitPart.TabAction.Leave, MeshKitPart.Tab(hasParts: false, selection.Active));

        // Selected: in. Back (the nested editor closed): still selected, still active, so Tab
        // goes in again; again and again until the selection is cleared.
        for (var round = 0; round < 3; round++)
        {
            Assert.Equal(MeshKitPart.TabAction.OpenPart, MeshKitPart.Tab(hasParts: true, selection.Active));
            Assert.Equal("item:wrap_left", selection.Active);
            selection.Returned("item:wrap_left");
            Assert.Equal(["item:wrap_left"], selection.Parts);
            Assert.Equal("item:wrap_left", selection.Active);
        }
        selection.Click(null, extend: false);
        Assert.Equal(MeshKitPart.TabAction.Leave, MeshKitPart.Tab(hasParts: true, selection.Active));

        // Back from a part opened from its outliner row (not selected): it is selected then; one
        // in a larger selection becomes the active one, the rest kept.
        selection.Returned("item:scarf");
        Assert.Equal(["item:scarf"], selection.Parts);
        selection.Click("body", extend: true);
        selection.Returned("item:scarf");
        Assert.Equal(["item:scarf", "body"], selection.Parts);
        Assert.Equal("item:scarf", selection.Active);
    }
}
