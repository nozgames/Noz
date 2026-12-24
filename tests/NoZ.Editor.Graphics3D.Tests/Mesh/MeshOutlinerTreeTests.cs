//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's outliner rows (MeshOutlinerTree) from a resolved `.mesh`: the mesh's own
//  bones as their hierarchy, a held prop's bones under the prop (named as in the prop), its
//  sockets and the props nested in it; the mesh's own sockets; Rest then the clips with their
//  loop and edited flags; paths found by labels or names; a namespace most bones share left out
//  of the labels. On the props fixture (fixtures/props, MeshPropTests).
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshOutlinerTreeTests
{
    private static MeshOutlinerTree Arms(out string folder, Func<string, string>? edit = null)
    {
        folder = MeshPropTests.NewFolder();
        var path = MeshPropTests.WriteFixture(folder);
        if (edit != null) File.WriteAllText(path, edit(File.ReadAllText(path).Replace("\r\n", "\n")));
        return MeshOutlinerTree.Build(MeshFile.LoadResolved(path));
    }

    private static string[] Labels(IEnumerable<MeshOutlinerNode> rows) => [.. rows.Select(r => r.Label)];

    [Fact]
    public void BonesNestAsTheirHierarchy()
    {
        var tree = Arms(out _);
        // Only the mesh's own bones: root > arm > weapon.
        var root = Assert.Single(tree.Bones);
        Assert.Equal("root", root.Label);
        var arm = Assert.Single(root.Children);
        Assert.Equal("arm", arm.Label);
        var weapon = Assert.Single(arm.Children);
        Assert.Equal("weapon", weapon.Label);
        Assert.Equal("skeleton/root/arm/weapon", weapon.Path);
        Assert.Equal(2, weapon.Depth);
        Assert.Same(arm, weapon.Parent);
        Assert.Equal([arm, root], MeshOutlinerTree.Ancestors(weapon));
        Assert.Equal(3, tree.BoneCount);
        Assert.DoesNotContain(MeshOutlinerTree.Walk(root), n => n.Prop != null);
    }

    [Fact]
    public void IsolatingAPropKeepsItsChildrenAndLeavesRegularVisibilityIntact()
    {
        var tree = Arms(out _);
        var normal = new HashSet<string> { "gun", "gun/magazine" };
        var hidden = tree.SoloHidden(tree.FindProp("gun")!, normal);
        Assert.True(hidden.SetEquals(["shotgun", "gun/magazine"]));
        hidden.Remove("gun/magazine");     // a manual eye change during solo
        hidden.Add("gun");
        Assert.True(normal.SetEquals(["gun", "gun/magazine"]));
    }

    [Fact]
    public void IsolatingANestedPropRevealsItsHoldersAndHidesSiblingsAtEveryLevel()
    {
        var tree = Arms(out _);
        var gun = tree.FindProp("gun")!;
        gun.Children.Add(new MeshOutlinerNode { Name = "gun/other", Label = "other", Path = "props/gun/other",
            Kind = MeshOutlinerKind.Prop, Parent = gun });
        var hidden = tree.SoloHidden(tree.FindProp("gun/magazine")!, ["gun", "gun/magazine"]);
        Assert.True(hidden.SetEquals(["shotgun", "gun/other"]));
    }

    [Fact]
    public void PropBonesSocketsAndNestedPropsSitUnderTheirProp()
    {
        var tree = Arms(out _);
        Assert.Equal(["gun", "shotgun"], Labels(tree.Props));
        var gun = tree.Props[0];
        Assert.Equal(MeshOutlinerKind.Prop, gun.Kind);
        Assert.Equal("on weapon", gun.Bind);
        Assert.Null(gun.Tag);
        Assert.Null(gun.Prop);

        // The gun's bones (body > mag) by their names in the gun, its sockets, then the magazine.
        var body = gun.Children.Single(n => n.Kind == MeshOutlinerKind.Bone);
        Assert.Equal("body", body.Label);
        Assert.Equal("gun/body", body.Name);
        Assert.Equal("gun", body.Prop);
        var mag = Assert.Single(body.Children);
        Assert.Equal(("mag", "gun/mag", "props/gun/body/mag"), (mag.Label, mag.Name, mag.Path));
        Assert.Equal(["muzzle", "grip"], Labels(gun.Children.Where(n => n.Kind == MeshOutlinerKind.Socket)));
        var muzzle = gun.Children.Single(n => n.Label == "muzzle");
        Assert.Equal(("on body", null), (muzzle.Bind, muzzle.Tag));      // a socket's bone: no tag, the tooltip and inspector

        var magazine = gun.Children.Single(n => n.Kind == MeshOutlinerKind.Prop);
        Assert.Equal(("magazine", "gun/magazine", "props/gun/magazine"), (magazine.Label, magazine.Name, magazine.Path));
        Assert.Equal("on mag", magazine.Bind);
        Assert.Equal("gun", magazine.Prop);
        Assert.Same(gun, magazine.Parent);
        var feed = Assert.Single(magazine.Children);
        Assert.Equal((MeshOutlinerKind.Socket, "feed", "gun/magazine/feed"), (feed.Kind, feed.Label, feed.Name));

        // The mesh's own sockets only (the props' are under them).
        Assert.Equal(["palm"], Labels(tree.Sockets));
        Assert.Equal(("on weapon", null), (tree.Sockets[0].Bind, tree.Sockets[0].Tag));

        Assert.Equal(["gun", "gun/magazine", "shotgun"], tree.All().Where(n => n.Kind == MeshOutlinerKind.Prop).Select(n => n.Name));
        Assert.Same(magazine, tree.MatchProp("magazine"));
        Assert.Same(magazine, tree.MatchProp("GUN/MAGAZINE"));
    }

    [Fact]
    public void ClipsComeAfterRestWithTheirFlags()
    {
        var tree = Arms(out _);
        Assert.Equal(["Bind Pose"], Labels(tree.Clips));     // no clips given, a rig: Bind Pose alone
        tree.SetClips([new("reload", 1.5f, Loops: false, Edited: true), new("pump", 0.5f, Loops: true, Edited: false)]);
        Assert.Equal(["Bind Pose", "reload", "pump"], Labels(tree.Clips));
        Assert.Equal(MeshOutlinerKind.Rest, tree.Clips[0].Kind);
        var reload = tree.Clips[1];
        Assert.Equal((MeshOutlinerKind.Clip, false, true, 1.5f, (string?)null), (reload.Kind, reload.Loops, reload.Edited, reload.Duration, reload.Tag));      // no tag: the length is the timeline's
        var pump = tree.Clips[2];
        Assert.Equal((true, false, (string?)null), (pump.Loops, pump.Edited, pump.Tag));
        Assert.Same(pump, tree.Find("animations/pump"));
        Assert.Same(tree.Clips[0], tree.Find("Animations/bind pose"));
        tree.SetClips([new("take_001", 2f, Loops: false, Edited: false, Take: true)]);
        Assert.Equal("take", tree.Clips[1].Tag);      // a take still says so
        Assert.Same(tree.Clips[0], tree.Find("animations/bind"));
        Assert.Same(tree.Clips[0], tree.Find("animations/rest"));      // the old name
    }

    [Fact]
    public void PathsFindRowsByLabelOrName()
    {
        var tree = Arms(out _);
        Assert.Same(tree.Bones[0].Children[0], tree.Find("skeleton/root/arm"));
        Assert.Same(tree.Bones[0].Children[0], tree.Find("SKELETON/Root/ARM"));
        var mag = tree.FindBone("gun/mag")!;
        Assert.Same(mag, tree.Find("props/gun/body/mag"));
        // A nested prop by its full name too (the name's `/` spans two parts).
        Assert.Same(tree.FindProp("gun/magazine"), tree.Find("props/gun/gun/magazine"));
        Assert.Same(tree.FindSocket("gun/magazine/feed"), tree.Find("props/gun/magazine/feed"));
        Assert.Same(tree.FindSocket("palm"), tree.Find("sockets/palm"));
        Assert.Null(tree.Find("skeleton/arm"));
        Assert.Null(tree.Find("nothing/root"));
        Assert.Null(tree.Find("skeleton"));
        Assert.Empty(tree.Mesh);      // no row for the mesh itself: its name is the tab's, its counts DETAILS'
    }

    [Fact]
    public void ANamespaceMostBonesShareIsLeftOutOfTheLabels()
    {
        // root and arm as `rig:` (Mixamo's `mixamorig:`), weapon added by hand without it.
        var tree = Arms(out _, text => text.Replace(" root", " rig:root").Replace("=root", "=rig:root").Replace(" arm", " rig:arm").Replace("=arm", "=rig:arm"));
        Assert.Equal("rig:", tree.BoneNamespace);
        var root = Assert.Single(tree.Bones);
        Assert.Equal(("root", "rig:root"), (root.Label, root.Name));
        var weapon = root.Children[0].Children[0];
        Assert.Equal(("weapon", "skeleton/root/arm/weapon"), (weapon.Label, weapon.Path));
        Assert.Same(weapon, tree.Find("skeleton/rig:root/rig:arm/weapon"));
        Assert.Equal("on weapon", tree.Props[0].Bind);
    }
}
