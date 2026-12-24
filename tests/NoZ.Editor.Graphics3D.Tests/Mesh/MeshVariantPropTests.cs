//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A variant's (and a kit's) own props and a prop's uniform scale (docs/MeshFormat.md,
//  "Props", "Variants", "Kits"): a variant's `props` node reads and writes back (after its
//  ragdoll and a kit's items, before a surface), resolves after the parent's props (its bones,
//  sockets, bindings, files), clashes with an inherited prop, bone or socket at the prop node,
//  imports into the PROP chunk after the inherited ones; `scale s` reads, writes, refuses 0, puts
//  a static prop at a scaled Local and a skinned one's palette and joints at its scaled size
//  (bones rigid, heads scaled, nested props in the scale); the rest edits add, place, scale,
//  bind and remove a variant's own props and refuse its inherited ones and its rig; a save of a
//  prop edit rewrites the props block only; the outliner tells inherited props from own ones.
//
//  The fixture is fixtures/props (MeshPropTests): arms hold gun and shotgun on `weapon`
//  (head 0.5 1 0, its Y along the model's +X), the gun holds a magazine on its `mag` bone.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshVariantPropTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);

    private const string Variant = """
        version 1
        parent "arms.mesh"
        palette palette
        props {
            prop pistol "gun.mesh" bone=weapon
            prop stick "magazine.mesh" bone=arm { position 0 0.1 0; scale 2 }
        }
        vertices {
            v 0 1 0 { w arm 1 }
            v 0.5 1 0 { w arm 1 }
            v 0.5 1.1 0 { w arm 1 }
        }
        faces {
            f 0 1 2 gradient=tan_flat_dark_earth
        }

        """;

    private const string Item = """
        version 1
        parent "arms.mesh"
        palette palette
        vertices {
            v 0 1.2 0 { w arm 1 }
            v 0.5 1.2 0 { w arm 1 }
            v 0.5 1.3 0 { w arm 1 }
        }
        faces {
            f 0 1 2 gradient=tan_flat_dark_earth
        }

        """;

    private const string Kit = """
        version 1
        parent "arms.mesh"
        palette palette
        items {
            item "item.mesh"
        }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-4f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    private static string Folder(out string arms)
    {
        var folder = MeshPropTests.NewFolder();
        arms = MeshPropTests.WriteFixture(folder);
        MeshPropTests.Write(folder, "item.mesh", Item);
        return folder;
    }

    private static SkinnedMesh AssetOf(string path, string name)
    {
        var mesh = MeshFile.Load(path);
        var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
        return MeshSocketTests.Asset(RigImporter.Import(mesh, Palette, name, 10, diagnostics), name);
    }

    private static Matrix4x4[] Pose(SkinnedMesh asset, string clip)
    {
        var local = new JointPose[asset.JointCount];
        if (clip == "rest") asset.RestPose.CopyTo(local);
        else asset.FindClip(clip)!.Sample(0, false, local);
        var world = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(local, world);
        return world;
    }

    // ---- the format ----

    [Fact]
    public void AVariantsPropsAndScaleRoundTrip()
    {
        var mesh = MeshFile.Parse(Lf(Variant), "variant.mesh");
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(["pistol", "stick"], mesh.Props.Select(p => p.Name));
        Assert.Equal(2f, mesh.Props[1].Scale);
        Assert.True(mesh.Props[1].HasScale);
        Assert.False(mesh.Props[0].HasScale);
        Assert.Equal(Lf(Variant), mesh.Write());

        // A kit: after its items.
        var kitText = Lf(Kit) + "props {\n    prop stick \"magazine.mesh\" bone=arm { scale 0.62 }\n}\n";
        var kit = MeshFile.Parse(kitText, "kit.mesh");
        Assert.Empty(kit.Diagnostics);
        Assert.Equal(kitText, kit.Write());
        // Written after the items wherever the file had it.
        var first = MeshFile.Parse(Lf(Kit).Replace("items {", "props {\n    prop stick \"magazine.mesh\" bone=arm { scale 0.62 }\n}\nitems {"), "kit.mesh");
        Assert.Equal(kitText, first.Write());

        // A plain rigged mesh's prop takes a scale too, and `scale 1` is the same as none.
        var arms = Lf(File.ReadAllText(Path.Combine(MeshPropTests.FixtureFolder, "arms.mesh")));
        var scaled = arms.Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { scale 0.5 }");
        Assert.Equal(scaled, MeshFile.Parse(scaled, "arms.mesh").Write());
        Assert.Equal(arms, MeshFile.Parse(arms.Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { scale 1 }"), "arms.mesh").Write());

        // Resolved, the variant writes the same text: what it inherits is never written.
        var folder = Folder(out _);
        var resolved = MeshFile.LoadResolved(MeshPropTests.Write(folder, "variant.mesh", Variant));
        Assert.Equal(Lf(Variant), resolved.Write());
        Assert.Equal(Lf(Variant), resolved.Own().Write());
    }

    [Fact]
    public void ScaleAndVariantErrorsNameTheirPlace()
    {
        // scale 0, a negative one, two numbers: at the scale node (line 6, column 61).
        var zero = Assert.Throws<KdlException>(() => MeshFile.Parse(Lf(Variant).Replace("scale 2", "scale 0"), "variant.mesh"));
        Assert.Contains("variant.mesh(6,", zero.Message);
        Assert.Contains("above 0", zero.Message);
        Assert.Throws<KdlException>(() => MeshFile.Parse(Lf(Variant).Replace("scale 2", "scale -1"), "variant.mesh"));
        Assert.Throws<KdlException>(() => MeshFile.Parse(Lf(Variant).Replace("scale 2", "scale 1 2 1"), "variant.mesh"));
        // A variant still has no sockets or cameras of its own.
        Assert.Throws<KdlException>(() => MeshFile.Parse(Lf(Variant) + "sockets {\n    socket s { position 0 0 0 }\n}\n", "variant.mesh"));

        var folder = Folder(out _);
        string Error(string text) =>
            Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(MeshPropTests.Write(folder, "bad.mesh", text))).Message;
        // A clash with an inherited prop, bone, socket: at the prop node (line 5, column 5).
        var error = Error(Lf(Variant).Replace("prop pistol", "prop gun"));
        Assert.Contains("bad.mesh(5,5)", error);
        Assert.Contains("the parent `arms.mesh` has a prop `gun` already", error);
        error = Error(Lf(Variant).Replace("prop pistol", "prop arm"));
        Assert.Contains("bad.mesh(5,5)", error);
        Assert.Contains("a bone `arm`", error);
        error = Error(Lf(Variant).Replace("prop pistol", "prop palm"));
        Assert.Contains("bad.mesh(5,5)", error);
        Assert.Contains("a socket `palm`", error);
        // An unknown bone: the parent's bones are the ones there are.
        error = Error(Lf(Variant).Replace("bone=arm {", "bone=hand {"));
        Assert.Contains("bad.mesh(6,5)", error);
        Assert.Contains("bone `hand`, which the parent `arms.mesh` doesn't have", error);
        // A kit's own props are checked the same way.
        error = Error(Lf(Kit) + "props {\n    prop shotgun \"magazine.mesh\" bone=arm\n}\n");
        Assert.Contains("bad.mesh(8,5)", error);
        Assert.Contains("prop `shotgun` already", error);
    }

    // ---- resolving and importing ----

    [Fact]
    public void AVariantsOwnPropsComeAfterItsParents()
    {
        var folder = Folder(out var arms);
        var variant = MeshFile.LoadResolved(MeshPropTests.Write(folder, "variant.mesh", Variant));
        Assert.Equal(["gun", "gun/magazine", "shotgun", "pistol", "pistol/magazine", "stick"], variant.PropBindings.Select(b => b.Name));
        Assert.Equal(3, variant.InheritedPropCount);
        Assert.True(variant.IsInheritedProp("gun/magazine"));
        Assert.False(variant.IsInheritedProp("pistol"));
        Assert.False(variant.IsInheritedProp("pistol/magazine"));
        Assert.Contains(variant.Bones, b => b.Name == "pistol/mag" && b.Prop == "pistol");
        Assert.Contains(variant.Sockets, s => s.Name == "pistol/muzzle");
        Assert.True(MeshFile.SamePath(variant.PropBindings[3].DeclaredIn, Path.Combine(folder, "variant.mesh")));
        Assert.Contains(variant.PropFiles, f => MeshFile.SamePath(f, Path.Combine(folder, "magazine.mesh")));
        // Its parent is left as it is.
        Assert.Equal(["gun", "gun/magazine", "shotgun"], variant.ParentMesh!.PropBindings.Select(b => b.Name));
        Assert.DoesNotContain(variant.ParentMesh.Bones, b => b.Name.StartsWith("pistol/", StringComparison.Ordinal));

        // The import: the parent's joints, then the own props'; the PROP chunk with the inherited
        // props first.
        var asset = AssetOf(Path.Combine(folder, "variant.mesh"), "variant");
        var parent = AssetOf(arms, "arms");
        Assert.Equal(["gun", "gun/magazine", "shotgun", "pistol", "pistol/magazine", "stick"], asset.Props.Select(p => p.Name));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(parent.Props[i].Local, asset.Props[i].Local);
            Assert.Equal(parent.Props[i].JointMap.Select(j => parent.JointNames[j]), asset.Props[i].JointMap.Select(j => asset.JointNames[j]));
        }
        var pistol = asset.FindProp("pistol");
        Assert.Equal(Array.IndexOf(asset.JointNames, "weapon"), asset.Props[pistol].Joint);
        Assert.Equal(["pistol/body", "pistol/mag"], asset.Props[pistol].JointMap.Select(j => asset.JointNames[j]));
        // The variant's own surface on the parent's joints.
        Assert.Equal(3, asset.Vertices.Length);
        // The parent's clips play the own props' bones too: reload keys gun/mag only, the pistol stays.
        var rest = Pose(asset, "rest");
        var reload = Pose(asset, "reload");
        var gunMag = Array.IndexOf(asset.JointNames, "gun/mag");
        var pistolMag = Array.IndexOf(asset.JointNames, "pistol/mag");
        Assert.True(Vector3.Distance(rest[gunMag].Translation, reload[gunMag].Translation) > 0.1f);
        Near(rest[pistolMag], reload[pistolMag]);
    }

    [Fact]
    public void AKitsJointsStartWithItsParentsAndItsSurfaceKeepsTheirIndices()
    {
        var folder = Folder(out var arms);
        var bare = AssetOf(MeshPropTests.Write(folder, "bare.mesh", Kit), "bare");
        var path = MeshPropTests.Write(folder, "kit.mesh", Lf(Kit) + "props {\n    prop pistol \"gun.mesh\" bone=weapon\n}\n");
        var kit = AssetOf(path, "kit");
        var parent = AssetOf(arms, "arms");
        // The parent's joints first, at the same indices (by depth alone pistol/body, depth 3,
        // would come before the parent's gun/mag, depth 4), then the kit's own props' bones.
        Assert.Equal(parent.JointNames, kit.JointNames[..parent.JointCount]);
        Assert.Equal(parent.Parents, kit.Parents[..parent.JointCount]);
        Assert.Equal(parent.InverseBindMatrices, kit.InverseBindMatrices[..parent.JointCount]);
        Assert.Equal(["pistol/body", "pistol/mag"], kit.JointNames[parent.JointCount..]);
        Assert.Equal(Array.IndexOf(kit.JointNames, "weapon"), kit.Parents[Array.IndexOf(kit.JointNames, "pistol/body")]);
        Assert.Equal(Array.IndexOf(kit.JointNames, "pistol/body"), kit.Parents[Array.IndexOf(kit.JointNames, "pistol/mag")]);
        // The surface names the same joints with the prop as without it, all of them the parent's.
        Assert.Equal(bare.Vertices.Select(v => (v.Joint0, v.Joint1, v.Joint2, v.Joint3)), kit.Vertices.Select(v => (v.Joint0, v.Joint1, v.Joint2, v.Joint3)));
        Assert.True(kit.SkinJointCount <= parent.JointCount);
        // The clips carry every joint; the parent's joints sample as the parent's do.
        var local = new JointPose[kit.JointCount];
        var parentLocal = new JointPose[parent.JointCount];
        kit.FindClip("reload")!.Sample(0.1f, false, local);
        parent.FindClip("reload")!.Sample(0.1f, false, parentLocal);
        for (var j = 0; j < parent.JointCount; j++) Assert.Equal(parentLocal[j], local[j]);
        // A variant without props of its own is ordered as before: the parent's joints exactly.
        Assert.Equal(parent.JointNames, bare.JointNames);
    }

    [Fact]
    public void AKitsOwnPropsResolveOnTheComposedKit()
    {
        var folder = Folder(out _);
        var path = MeshPropTests.Write(folder, "kit.mesh", Lf(Kit) + "props {\n    prop pistol \"gun.mesh\" bone=weapon { scale 0.5 }\n}\n");
        var kit = MeshFile.LoadResolved(path);
        Assert.True(kit.IsResolvedKit);
        Assert.Equal(["gun", "gun/magazine", "shotgun", "pistol", "pistol/magazine"], kit.PropBindings.Select(b => b.Name));
        Assert.Equal(0.5f, kit.PropBindings[3].Scale);
        Assert.Equal(0.5f, kit.PropBindings[4].Scale);
        var asset = AssetOf(path, "kit");
        Assert.Equal(0.5f, asset.Props[asset.FindProp("pistol")].Scale);
        Assert.Equal(1f, asset.Props[asset.FindProp("gun")].Scale);
        // Saved: the kit's own parts and its props, nothing composed.
        Assert.Equal(Lf(File.ReadAllText(path)), kit.Write());
        // Its own prop files are its source dependencies (a change exports it again).
        Assert.Contains(kit.PropFiles, f => MeshFile.SamePath(f, Path.Combine(folder, "gun.mesh")));
    }

    [Fact]
    public void AChangedOwnPropFileIsTakenIn()
    {
        var folder = Folder(out var arms);
        var stick = MeshPropTests.Write(folder, "stick.mesh", File.ReadAllText(Path.Combine(MeshPropTests.FixtureFolder, "magazine.mesh")));
        var variant = MeshFile.LoadResolved(MeshPropTests.Write(folder, "variant.mesh", Lf(Variant).Replace("\"magazine.mesh\" bone=arm", "\"stick.mesh\" bone=arm")));
        Assert.Contains(variant.PropFiles, f => MeshFile.SamePath(f, stick));
        Assert.Contains(variant.Sockets, s => s.Name == "stick/feed");
        MeshPropTests.Write(folder, "stick.mesh", Lf(File.ReadAllText(stick)).Replace("socket feed", "socket tip"));
        var again = variant.Rebase(MeshFile.Load(arms));
        Assert.Contains(again.Sockets, s => s.Name == "stick/tip");
        Assert.DoesNotContain(again.Sockets, s => s.Name == "stick/feed");
        var reread = variant.ReresolveProps();
        Assert.Contains(reread.Sockets, s => s.Name == "stick/tip");
        Assert.Equal(variant.Write(), reread.Write());
    }

    // ---- scale ----

    [Fact]
    public void AScaledPropIsDrawnAtItsSize()
    {
        var folder = Folder(out _);
        var text = Lf(File.ReadAllText(Path.Combine(MeshPropTests.FixtureFolder, "arms.mesh")))
            .Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { scale 0.5 }");
        var path = MeshPropTests.Write(folder, "scaled.mesh", text);
        var mesh = MeshFile.LoadResolved(path);
        var rig = RigImporter.BuildRig(mesh, []);
        // The gun's bones stay rigid frames, their heads where the half-size gun has them:
        // gun/mag (0.04, 0.1, 0) in the gun is (0.02, 0.05, 0), on weapon (its Y along +X).
        Near(new Vector3(0.55f, 0.98f, 0), rig.RestModel[rig.FindJoint("gun/mag")].Translation);
        Assert.Equal(1f, rig.RestModel[rig.FindJoint("gun/mag")].GetDeterminant(), 4);

        var holder = AssetOf(path, "scaled");
        var gunAsset = AssetOf(Path.Combine(folder, "gun.mesh"), "gun");
        var gun = holder.FindProp("gun");
        Assert.Equal(0.5f, holder.Props[gun].Scale, 5);
        Assert.True(holder.Props[gun].Scaled);
        Assert.False(holder.Props[holder.FindProp("shotgun")].Scaled);
        var world = Pose(holder, "rest");
        var skin = new Matrix4x4[gunAsset.JointCount];
        holder.ComputePropSkin(gun, world, gunAsset, skin);
        // The gun's tip (0, 0.3, 0) half as far along the weapon; the mag where its bone is.
        Near(new Vector3(0.65f, 1, 0), Vector3.Transform(new Vector3(0, 0.3f, 0), skin[0]));
        Near(new Vector3(0.55f, 0.98f, 0), Vector3.Transform(new Vector3(0.04f, 0.1f, 0), skin[1]));
        Assert.Equal(0.125f, MathF.Abs(skin[0].GetDeterminant()), 4);

        // Its sockets: the holder's copies where the half-size gun has them, and the gun's own
        // from ComputePropWorld agree.
        Near(new Vector3(0.65f, 1, 0), holder.SocketMatrix(holder.FindSocket("gun/muzzle"), world).Translation);
        Near(new Vector3(0.525f, 0.985f, 0), holder.SocketMatrix(holder.FindSocket("gun/grip"), world).Translation);
        var propWorld = new Matrix4x4[gunAsset.JointCount];
        holder.ComputePropWorld(gun, world, propWorld);
        var muzzle = SkinnedMesh.SocketMatrix(gunAsset.Sockets[gunAsset.FindSocket("muzzle")], propWorld, holder.PropMatrix(gun, world));
        Near(new Vector3(0.65f, 1, 0), muzzle.Translation);
        var grip = SkinnedMesh.SocketMatrix(gunAsset.Sockets[gunAsset.FindSocket("grip")], propWorld, holder.PropMatrix(gun, world));
        Near(new Vector3(0.525f, 0.985f, 0), grip.Translation);

        // The magazine nested in the gun is in the gun's scale: (0.08, 0, 0) on the mag.
        var magazine = holder.FindProp("gun/magazine");
        Assert.Equal(0.5f, holder.Props[magazine].Scale, 5);
        Near(new Vector3(0.55f, 0.94f, 0), Vector3.Transform(new Vector3(0.08f, 0, 0), holder.PropMatrix(magazine, world)));

        // reload's key moves the mag as it moves it on a whole-size gun (clips key the holder's frames).
        var reload = Pose(holder, "reload");
        holder.ComputePropSkin(gun, reload, gunAsset, skin);
        Near(new Vector3(0.55f, 0.83f, 0), Vector3.Transform(new Vector3(0.04f, 0.1f, 0), skin[1]));
        Near(new Vector3(0.65f, 1, 0), Vector3.Transform(new Vector3(0, 0.3f, 0), skin[0]));

        // A static prop scaled about its origin: the variant's stick (scale 2, 0.1 up the arm).
        var variant = AssetOf(MeshPropTests.Write(folder, "variant.mesh", Variant), "variant");
        var stick = variant.FindProp("stick");
        var variantWorld = Pose(variant, "rest");
        // arm: head (0, 1, 0), its Y along +X; the stick's (0.08, 0, 0) twice as far: 0.16 down -Y.
        Near(new Vector3(0.1f, 0.84f, 0), Vector3.Transform(new Vector3(0.08f, 0, 0), variant.PropMatrix(stick, variantWorld)));
        Assert.Equal(2f, variant.Props[stick].Scale, 5);
    }

    [Fact]
    public void ScaledPropsPoseWithoutAllocating()
    {
        var folder = Folder(out _);
        var text = Lf(File.ReadAllText(Path.Combine(MeshPropTests.FixtureFolder, "arms.mesh")))
            .Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { scale 0.5 }");
        var holder = AssetOf(MeshPropTests.Write(folder, "scaled.mesh", text), "scaled");
        var gunAsset = AssetOf(Path.Combine(folder, "gun.mesh"), "gun");
        var gun = holder.FindProp("gun");
        var local = new JointPose[holder.JointCount];
        var world = new Matrix4x4[holder.JointCount];
        var skin = new Matrix4x4[gunAsset.JointCount];
        var propWorld = new Matrix4x4[gunAsset.JointCount];
        var clip = holder.FindClip("reload")!;
        var sum = Vector3.Zero;
        void Frame(float t)
        {
            clip.Sample(t, false, local);
            holder.ComputeWorld(local, world);
            holder.ComputePropSkin(gun, world, gunAsset.InverseBindMatrices, skin);
            holder.ComputePropWorld(gun, world, propWorld);
            sum += skin[1].Translation + propWorld[0].Translation + holder.PropMatrix(gun, world).Translation;
        }
        Frame(0f);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var n = 0; n < 100; n++) Frame(n * 0.002f);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(float.IsFinite(sum.X));
    }

    [Fact]
    public void ScaleOfARigidFrameIsExactlyOne()
    {
        var turned = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new Quaternion(0.1f, 0.7f, -0.3f, 0.6f))) * Matrix4x4.CreateTranslation(0.3f, -1, 2);
        Assert.Equal(1f, SkinnedMeshProp.ScaleOf(turned));
        Assert.Equal(1f, SkinnedMeshProp.ScaleOf(Matrix4x4.Identity));
        Assert.Equal(0.62f, SkinnedMeshProp.ScaleOf(Matrix4x4.CreateScale(0.62f) * turned), 5);
        var prop = new SkinnedMeshProp("p", "a", false, -1, -1, turned, -1, []);
        Assert.False(prop.Scaled);
    }

    // ---- the rest edits on a variant ----

    [Fact]
    public void RestEditsPlaceAVariantsOwnPropsOnly()
    {
        var folder = Folder(out _);
        var bare = Lf(Variant).Replace("props {\n    prop pistol \"gun.mesh\" bone=weapon\n    prop stick \"magazine.mesh\" bone=arm { position 0 0.1 0; scale 2 }\n}\n", "");
        var path = MeshPropTests.Write(folder, "variant.mesh", bare);
        var variant = MeshFile.LoadResolved(path);
        Assert.Empty(variant.Props);
        Assert.Null(MeshRestEdit.PropsRefusal(variant));
        Assert.NotNull(MeshRestEdit.Refusal(variant));

        // Added on an inherited bone, by the path the variant writes.
        var added = MeshRestEdit.AddProp(variant, "pistol", "gun.mesh", "weapon", null);
        Assert.Equal(["gun", "gun/magazine", "shotgun", "pistol", "pistol/magazine"], added.PropBindings.Select(b => b.Name));
        Assert.Same(variant.ParentMesh, added.ParentMesh);
        Assert.Same(variant.Vertices, added.Vertices);
        // Not on an inherited prop's bone, not by an inherited prop's name.
        Assert.Contains("prop `gun`'s", Assert.Throws<RestEditException>(() => MeshRestEdit.AddProp(variant, "x", "gun.mesh", "gun/mag", null)).Message);
        Assert.Contains("the parent has a prop `gun` already", Assert.Throws<RestEditException>(() => MeshRestEdit.AddProp(variant, "gun", "gun.mesh", "weapon", null)).Message);

        // Moved, turned, scaled, rebound: one prop of its own.
        var moved = MeshRestEdit.MoveProp(added, "pistol", MeshRestEdit.Delta(Vector3.Zero, Quaternion.Identity, new Vector3(0, 0.1f, 0)));
        // weapon's Y is +X, so a model +Y move is -X in its frame.
        Near(new Vector3(-0.1f, 0, 0), moved.Props[0].Position);
        var scaled = MeshRestEdit.SetPropScale(moved, "pistol", 0.62f);
        Assert.Equal(0.62f, scaled.Props[0].Scale);
        Assert.Equal(0.62f, scaled.PropBindings.Find(b => b.Name == "pistol")!.Scale);
        Assert.Equal(1.24f, MeshRestEdit.ScaleProp(scaled, "pistol", 2).Props[0].Scale, 4);
        Assert.Contains("above 0", Assert.Throws<RestEditException>(() => MeshRestEdit.SetPropScale(scaled, "pistol", 0)).Message);
        var rebound = MeshRestEdit.BindProp(scaled, "pistol", null, "palm");
        Assert.Equal("palm", rebound.Props[0].Socket);
        Assert.Equal(0.62f, rebound.Props[0].Scale);
        Near(new Vector3(-0.1f, 0, 0), rebound.Props[0].Position);

        // Its inherited props and its rig are the parent's: refused, naming the file.
        Assert.Contains("arms.mesh", Assert.Throws<RestEditException>(() => MeshRestEdit.SetPropOffset(rebound, "gun", Vector3.One, Vector3.Zero)).Message);
        Assert.Contains("arms.mesh", Assert.Throws<RestEditException>(() => MeshRestEdit.SetPropScale(rebound, "shotgun", 2)).Message);
        Assert.Contains("arms.mesh", Assert.Throws<RestEditException>(() => MeshRestEdit.RemoveProp(rebound, "gun")).Message);
        Assert.Contains("parent", Assert.Throws<RestEditException>(() => MeshRestEdit.MoveBone(rebound, "arm", Matrix4x4.Identity)).Message);
        Assert.Contains("parent", Assert.Throws<RestEditException>(() => MeshRestEdit.SetSocket(rebound, "palm", Vector3.Zero, Vector3.Zero)).Message);

        // Written: the props block in the variant's file, before its surface.
        var written = rebound.Write();
        Assert.Contains("props {\n    prop pistol \"gun.mesh\" socket=palm { position -0.1 0 0; scale 0.62 }\n}\nvertices {", written);
        Assert.Equal(MeshFile.WithPropsText(bare, rebound.Props), written);

        // Removed: the file as it was.
        var removed = MeshRestEdit.RemoveProp(rebound, "pistol");
        Assert.Equal(["gun", "gun/magazine", "shotgun"], removed.PropBindings.Select(b => b.Name));
        Assert.Equal(bare, removed.Write());
        Assert.Equal(variant.Bones.Count, removed.Bones.Count);
    }

    [Fact]
    public void ASaveOfAPropEditRewritesThePropsBlockOnly()
    {
        var props = new List<MeshProp> { new() { Name = "keg", Path = "../prop/keg.mesh", Bone = "Spine2", Position = new Vector3(0, 0.1f, -0.2f), Scale = 0.62f } };
        // A kit with a comment and odd spacing: the props go at its end, every other byte kept.
        var kit = "version 1\nparent \"figure.mesh\"  // the body\npalette palette\nitems margin=0.05 {\n    item \"figure/items/a.mesh\"\n}\n";
        var with = MeshFile.WithPropsText(kit, props);
        Assert.Equal(kit + "props {\n    prop keg \"../prop/keg.mesh\" bone=Spine2 { position 0 0.1 -0.2; scale 0.62 }\n}\n", with);
        // Replaced in place, then removed.
        props[0].Scale = 0.5f;
        Assert.Equal(kit + "props {\n    prop keg \"../prop/keg.mesh\" bone=Spine2 { position 0 0.1 -0.2; scale 0.5 }\n}\n", MeshFile.WithPropsText(with, props));
        Assert.Equal(kit, MeshFile.WithPropsText(with, []));
        // Between a block before and the items after, when the file has it there.
        var early = "version 1\nparent \"figure.mesh\"\nprops {\n    prop old \"x.mesh\" bone=Head\n}\nitems {\n    item \"a.mesh\"\n}\n";
        Assert.Equal("version 1\nparent \"figure.mesh\"\nprops {\n    prop keg \"../prop/keg.mesh\" bone=Spine2 { position 0 0.1 -0.2; scale 0.5 }\n}\nitems {\n    item \"a.mesh\"\n}\n",
            MeshFile.WithPropsText(early, props));
    }

    [Fact]
    public void TheOutlinerTellsInheritedPropsFromOwnOnes()
    {
        var folder = Folder(out _);
        var variant = MeshFile.LoadResolved(MeshPropTests.Write(folder, "variant.mesh", Variant));
        var tree = MeshOutlinerTree.Build(variant);
        Assert.Equal(["gun", "shotgun", "pistol", "stick"], tree.Props.Select(p => p.Name));
        Assert.True(tree.Props[0].Inherited);
        Assert.Null(tree.Props[0].Tag);      // whose it is: the tooltip's
        Assert.True(tree.Props[0].Children.Single(c => c.Kind == MeshOutlinerKind.Prop).Inherited);
        Assert.False(tree.Props[2].Inherited);
        Assert.Null(tree.Props[2].Tag);
        Assert.False(tree.Props[2].Children.Single(c => c.Kind == MeshOutlinerKind.Prop).Inherited);
    }
}
