//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Props (docs/MeshFormat.md, "Props"): the `props` node writes back byte for byte; the
//  import adds the prop's bones to the holder's skeleton (`<prop>/<bone>`, non-deform, rest
//  frames on the bind), its sockets (`<prop>/<socket>`) and the PROP chunk (asset, bind, joint
//  map), nested props by their full names; a clip keying a prop bone drives the prop's palette
//  (ComputePropSkin), one that doesn't leaves it at rest on the bind (two props on one bone);
//  keyed scale reaches the palette; errors carry file(line,col); variants inherit props; assets
//  without the chunk load as before; finding once and posing allocates nothing.
//
//  The fixture (fixtures/props, boxes on the project palette's gradients; the editor check
//  copies it into the project): arms (root, arm at y = 1 pointing +X, weapon at the arm's end,
//  its Y along +X too) hold a gun (body, mag) and a shotgun (body, shell) both on `weapon`; the
//  gun holds a static magazine on its `mag` bone, the magazine has a model-space socket `feed`.
//  Clips: `reload` keys gun/mag 0.15 along the gun's +X (the model's -Y: the magazine drops);
//  `pump` turns the arm 90 degrees about its Z and scales shotgun/shell to 0.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPropTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);

    // The fixture's files (fixtures/props, copied beside the tests).
    internal static readonly string FixtureFolder = Path.Combine(AppContext.BaseDirectory, "fixtures", "props");
    internal static readonly string[] FixtureFiles = ["arms.mesh", "gun.mesh", "shotgun.mesh", "magazine.mesh", "reload.anim", "pump.anim"];
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(FixtureFolder, name));
    private static string Arms => Fixture("arms.mesh");
    private static string Gun => Fixture("gun.mesh");
    private static string Magazine => Fixture("magazine.mesh");

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    internal static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_prop_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    internal static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(Lf(text)));
        return path;
    }

    // The fixture's files in a new folder; the holder's path.
    internal static string WriteFixture(string folder)
    {
        foreach (var file in FixtureFiles) Write(folder, file, Fixture(file));
        return Path.Combine(folder, "arms.mesh");
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    private static ImportedSkinnedMesh Import(string path, out List<MeshDiagnostic> diagnostics)
    {
        var mesh = MeshFile.Load(path);
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, Palette, Path.GetFileNameWithoutExtension(path), 10, diagnostics);
    }

    private static SkinnedMesh Holder(out SkinnedMesh gun, out SkinnedMesh shotgun)
    {
        var folder = NewFolder();
        var arms = WriteFixture(folder);
        gun = MeshSocketTests.Asset(Import(Path.Combine(folder, "gun.mesh"), out _), "gun");
        shotgun = MeshSocketTests.Asset(Import(Path.Combine(folder, "shotgun.mesh"), out _), "shotgun");
        return MeshSocketTests.Asset(Import(arms, out _), "arms");
    }

    private static Matrix4x4[] Pose(SkinnedMesh asset, string clip, float time = 0)
    {
        var local = new JointPose[asset.JointCount];
        if (clip == "rest") asset.RestPose.CopyTo(local);
        else asset.FindClip(clip)!.Sample(time, false, local);
        var world = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(local, world);
        return world;
    }

    [Fact]
    public void PropsRoundTrip()
    {
        var mesh = MeshFile.Parse(Lf(Arms), "arms.mesh");
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(Lf(Arms), mesh.Write());
        Assert.Equal(["gun", "shotgun"], mesh.Props.Select(p => p.Name));
        Assert.Equal("gun.mesh", mesh.Props[0].Path);
        Assert.Equal("weapon", mesh.Props[0].Bone);
        Assert.Null(mesh.Props[0].Socket);

        var bySocket = MeshFile.Parse(Lf(Arms).Replace("prop shotgun \"shotgun.mesh\" bone=weapon", "prop shotgun \"shotgun.mesh\" socket=palm"), "arms.mesh");
        Assert.Equal("palm", bySocket.Props[1].Socket);
        Assert.Contains("socket=palm", bySocket.Write());

        // Resolved, it writes the same text: the props' bones and sockets are never written.
        var folder = NewFolder();
        var resolved = MeshFile.LoadResolved(WriteFixture(folder));
        Assert.Contains(resolved.Bones, b => b.Name == "gun/mag");
        Assert.Equal(Lf(Arms), resolved.Write());
    }

    [Fact]
    public void ImportAddsThePropsBonesSocketsAndChunk()
    {
        var folder = NewFolder();
        var imported = Import(WriteFixture(folder), out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(["root", "arm", "weapon", "gun/body", "shotgun/body", "gun/mag", "shotgun/shell"], imported.JointNames);
        var weapon = Array.IndexOf(imported.JointNames, "weapon");
        Assert.Equal(weapon, imported.Parents[Array.IndexOf(imported.JointNames, "gun/body")]);
        Assert.Equal(Array.IndexOf(imported.JointNames, "gun/body"), imported.Parents[Array.IndexOf(imported.JointNames, "gun/mag")]);

        // Props, the nested one after its holder prop.
        Assert.Equal(["gun", "gun/magazine", "shotgun"], imported.Props.Select(p => p.Name));
        var gun = imported.Props[0];
        Assert.Equal("gun", gun.Asset);
        Assert.True(gun.Skinned);
        Assert.Equal(weapon, gun.Joint);
        Assert.Equal(-1, gun.Socket);
        Assert.Equal(-1, gun.Parent);
        Assert.Equal(Matrix4x4.Identity, gun.Local);
        Assert.Equal([Array.IndexOf(imported.JointNames, "gun/body"), Array.IndexOf(imported.JointNames, "gun/mag")], gun.JointMap);
        var magazine = imported.Props[1];
        Assert.Equal("magazine", magazine.Asset);
        Assert.False(magazine.Skinned);
        Assert.Equal(Array.IndexOf(imported.JointNames, "gun/mag"), magazine.Joint);
        Assert.Equal(0, magazine.Parent);
        Assert.Empty(magazine.JointMap);

        // Sockets: the holder's, then each prop's by its full name.
        Assert.Equal(["palm", "gun/muzzle", "gun/grip", "gun/magazine/feed"], imported.Sockets.Select(s => s.Name));

        var asset = MeshSocketTests.Asset(imported, "arms");
        Assert.Equal(3, asset.Props.Length);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(imported.Props[i].Name, asset.Props[i].Name);
            Assert.Equal(imported.Props[i].Asset, asset.Props[i].Asset);
            Assert.Equal(imported.Props[i].Skinned, asset.Props[i].Skinned);
            Assert.Equal(imported.Props[i].Joint, asset.Props[i].Joint);
            Assert.Equal(imported.Props[i].Local, asset.Props[i].Local);
            Assert.Equal(imported.Props[i].Parent, asset.Props[i].Parent);
            Assert.Equal(imported.Props[i].JointMap, asset.Props[i].JointMap);
        }
        Assert.Equal(1, asset.FindProp("gun/magazine"));
        Assert.Equal(-1, asset.FindProp("magazine"));
    }

    [Fact]
    public void PropRestFramesSitOnTheBind()
    {
        var folder = NewFolder();
        var mesh = MeshFile.LoadResolved(WriteFixture(folder));
        var rig = RigImporter.BuildRig(mesh, []);
        Vector3 Head(string bone) => rig.RestModel[rig.FindJoint(bone)].Translation;
        // weapon: head (0.5, 1, 0), rot 0 0 -90 turns its Y to the model's +X.
        // gun/body at the weapon's head, turned as it; gun/mag (0.04, 0.1, 0) in the gun's model
        // space is (0.1, -0.04, 0) turned: at (0.6, 0.96, 0).
        Near(new Vector3(0.5f, 1, 0), Head("gun/body"));
        Near(new Vector3(0.6f, 0.96f, 0), Head("gun/mag"));
        Near(new Vector3(0.65f, 1, 0.06f), Head("shotgun/shell"));
        Near(rig.RestModel[rig.FindJoint("weapon")], rig.RestModel[rig.FindJoint("gun/body")]);
        // Non-deform: no weights, out of the ragdoll's automatic bodies.
        Assert.False(mesh.Bones.Find(b => b.Name == "gun/mag")!.Deform);
        Assert.Equal("gun", mesh.Bones.Find(b => b.Name == "gun/mag")!.Prop);

        // A gun vertex at the bind is where the gun's model space puts it on the weapon bone.
        var holder = Holder(out var gunAsset, out _);
        var world = Pose(holder, "rest");
        var skin = new Matrix4x4[gunAsset.JointCount];
        holder.ComputePropSkin(holder.FindProp("gun"), world, gunAsset, skin);
        Near(new Vector3(0.8f, 1, 0), Vector3.Transform(new Vector3(0, 0.3f, 0), skin[0]));
        Near(new Vector3(0.6f, 0.96f, 0), Vector3.Transform(new Vector3(0.04f, 0.1f, 0), skin[1]));

        // By a socket: the bind is the socket's frame on its bone.
        var bySocket = Lf(Arms).Replace("prop shotgun \"shotgun.mesh\" bone=weapon", "prop shotgun \"shotgun.mesh\" socket=palm");
        var socketMesh = MeshFile.LoadResolved(Write(folder, "arms_socket.mesh", bySocket));
        var socketRig = RigImporter.BuildRig(socketMesh, []);
        // palm: 0.05 along the weapon's Y (+X): (0.55, 1, 0).
        Near(new Vector3(0.55f, 1, 0), socketRig.RestModel[socketRig.FindJoint("shotgun/body")].Translation);
        var imported = RigImporter.Import(socketMesh, Palette, "arms_socket", 10, []);
        var shotgun = imported.Props.First(p => p.Name == "shotgun");
        Assert.Equal(0, shotgun.Socket);
        Assert.Equal(Array.IndexOf(imported.JointNames, "weapon"), shotgun.Joint);
        Near(new Vector3(0, 0.05f, 0), shotgun.Local.Translation);
    }

    [Fact]
    public void AClipKeyingAPropBoneDrivesItsPalette()
    {
        var holder = Holder(out var gunAsset, out _);
        var world = Pose(holder, "reload");
        var gun = holder.FindProp("gun");
        var skin = new Matrix4x4[gunAsset.JointCount];
        holder.ComputePropSkin(gun, world, gunAsset, skin);
        // gun/mag 0.15 along its parent's X (the gun's +X: model -Y), the magazine dropping.
        Near(new Vector3(0.6f, 0.81f, 0), Vector3.Transform(new Vector3(0.04f, 0.1f, 0), skin[1]));
        // The body didn't move.
        Near(new Vector3(0.8f, 1, 0), Vector3.Transform(new Vector3(0, 0.3f, 0), skin[0]));

        // The magazine on gun/mag goes with it.
        var magazine = holder.FindProp("gun/magazine");
        Near(new Vector3(0.6f, 0.81f, 0), holder.PropMatrix(magazine, world).Translation);
        // And its socket: feed (0.01, 0, 0) in the magazine's model space, on the mag's frame.
        var feed = holder.SocketMatrix(holder.FindSocket("gun/magazine/feed"), world);
        Near(new Vector3(0.6f, 0.8f, 0), feed.Translation);
        // The prop's own sockets, from the prop's joints (ComputePropWorld).
        var propWorld = new Matrix4x4[gunAsset.JointCount];
        holder.ComputePropWorld(gun, world, propWorld);
        var muzzle = SkinnedMesh.SocketMatrix(gunAsset.Sockets[gunAsset.FindSocket("muzzle")], propWorld, holder.PropMatrix(gun, world));
        Near(holder.SocketMatrix(holder.FindSocket("gun/muzzle"), world), muzzle);
        var grip = SkinnedMesh.SocketMatrix(gunAsset.Sockets[gunAsset.FindSocket("grip")], propWorld, holder.PropMatrix(gun, world));
        Near(holder.SocketMatrix(holder.FindSocket("gun/grip"), world), grip);
    }

    [Fact]
    public void PropsSharingABindStayAtRestUnlessKeyed()
    {
        var holder = Holder(out var gunAsset, out var shotgunAsset);
        // pump keys the arm and the shell: the gun is at rest on the weapon however the arm turned.
        var world = Pose(holder, "pump");
        var weapon = Array.IndexOf(holder.JointNames, "weapon");
        var rest = Pose(holder, "rest");
        Matrix4x4.Invert(rest[weapon], out var restWeaponInverse);
        foreach (var bone in new[] { "gun/body", "gun/mag", "shotgun/body" })
        {
            var j = Array.IndexOf(holder.JointNames, bone);
            Near(rest[j] * restWeaponInverse * world[weapon], world[j]);
        }
        // The weapon itself moved (the arm turned).
        Assert.True(Vector3.Distance(rest[weapon].Translation, world[weapon].Translation) > 0.1f);

        // reload keys gun/mag only: the shotgun stays at rest on the weapon.
        world = Pose(holder, "reload");
        var skin = new Matrix4x4[shotgunAsset.JointCount];
        holder.ComputePropSkin(holder.FindProp("shotgun"), world, shotgunAsset, skin);
        var restSkin = new Matrix4x4[shotgunAsset.JointCount];
        holder.ComputePropSkin(holder.FindProp("shotgun"), rest, shotgunAsset, restSkin);
        for (var k = 0; k < skin.Length; k++) Near(restSkin[k], skin[k]);
    }

    [Fact]
    public void KeyedScaleReachesThePropPalette()
    {
        var holder = Holder(out _, out var shotgunAsset);
        // The bake keeps the key: the shell's local scale is 0.
        var shell = Array.IndexOf(holder.JointNames, "shotgun/shell");
        var local = new JointPose[holder.JointCount];
        holder.FindClip("pump")!.Sample(0, false, local);
        Near(Vector3.Zero, local[shell].Scale);

        var world = Pose(holder, "pump");
        var skin = new Matrix4x4[shotgunAsset.JointCount];
        holder.ComputePropSkin(holder.FindProp("shotgun"), world, shotgunAsset, skin);
        // Every shell vertex collapses onto the shell's head.
        var head = world[shell].Translation;
        Near(head, Vector3.Transform(new Vector3(0, 0.15f, 0.06f), skin[1]));
        Near(head, Vector3.Transform(new Vector3(0.01f, 0.16f, 0.065f), skin[1]));
        Assert.Equal(0f, skin[1].GetDeterminant(), 6);
        // The body keeps its size.
        Assert.Equal(1f, MathF.Abs(skin[0].GetDeterminant()), 4);
    }

    [Fact]
    public void ErrorsNameTheFileAndPosition()
    {
        var folder = NewFolder();
        WriteFixture(folder);
        string Error(string text, string name = "bad.mesh") =>
            Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(Write(folder, name, text))).Message;

        // Missing file (the prop node is at line 13, column 5).
        var error = Error(Lf(Arms).Replace("\"gun.mesh\"", "\"nope.mesh\""));
        Assert.Contains("bad.mesh(13,5): ", error);
        Assert.Contains("not found", error);
        // Unknown bone, unknown socket.
        error = Error(Lf(Arms).Replace("bone=weapon\n    prop shotgun", "bone=hand\n    prop shotgun"));
        Assert.Contains("bad.mesh(13,5)", error);
        Assert.Contains("`hand`", error);
        error = Error(Lf(Arms).Replace("\"shotgun.mesh\" bone=weapon", "\"shotgun.mesh\" socket=nope"));
        Assert.Contains("bad.mesh(14,5)", error);
        Assert.Contains("socket `nope`", error);
        // A name clash: a holder bone named as a prop bone would be.
        error = Error(Lf(Arms).Replace("bone weapon parent=arm", "bone \"gun/mag\" parent=root { head 0 0 0; length 0.1 }\n    bone weapon parent=arm"));
        Assert.Contains("bad.mesh(14,5)", error);
        Assert.Contains("`gun/mag`", error);
        // Two props of one name: at parse.
        Assert.Throws<KdlException>(() => MeshFile.Parse(Lf(Arms).Replace("prop shotgun", "prop gun"), "bad.mesh"));
        // A cycle: the gun holds the arms.
        Write(folder, "cycle_gun.mesh", Lf(Gun).Replace("\"magazine.mesh\" bone=mag", "\"cycle.mesh\" bone=mag"));
        error = Error(Lf(Arms).Replace("\"gun.mesh\"", "\"cycle_gun.mesh\""), "cycle.mesh");
        Assert.Contains("cycle.mesh(13,5)", error);
        Assert.Contains("cycle", error);
        Assert.Contains("cycle_gun.mesh(8,5)", error);
        // An error inside a prop file names that file's position too.
        Write(folder, "broken_gun.mesh", Lf(Gun).Replace("bone=mag", "bone=clip"));
        error = Error(Lf(Arms).Replace("\"gun.mesh\"", "\"broken_gun.mesh\""));
        Assert.Contains("bad.mesh(13,5)", error);
        Assert.Contains("broken_gun.mesh(8,5)", error);
        // More than 128 joints.
        var bones = new StringBuilder("version 1\nbones {\n    bone b0 { head 0 0 0; length 0.1 }\n");
        for (var i = 1; i < 127; i++) bones.Append($"    bone b{i} parent=b{i - 1} {{ head 0 {i} 0; length 1 }}\n");
        bones.Append("}\nvertices {\n    v 0 0 0 { w b0 1 }\n    v 1 0 0 { w b0 1 }\n    v 0 1 0 { w b0 1 }\n}\nfaces {\n    f 0 1 2\n}\n");
        Write(folder, "big.mesh", bones.ToString());
        error = Error(Lf(Arms).Replace("\"gun.mesh\"", "\"big.mesh\""));
        Assert.Contains("bad.mesh(13,5)", error);
        Assert.Contains("128", error);
        // Props on a mesh without bones.
        error = Error(Lf(Magazine) + "props {\n    prop gun \"gun.mesh\" bone=weapon\n}\n");
        Assert.Contains("rigged", error);
    }

    [Fact]
    public void AVariantInheritsItsParentsProps()
    {
        var folder = NewFolder();
        var arms = WriteFixture(folder);
        var variantPath = Write(folder, "variant.mesh", """
            version 1
            parent "arms.mesh"
            palette palette
            vertices {
                v 0 1 0 { w arm 1 }
                v 0.5 1 0 { w arm 1 }
                v 0.5 1.1 0 { w arm 1 }
            }
            faces {
                f 0 1 2 gradient=tan_flat_dark_earth
            }

            """);
        var variant = MeshFile.LoadResolved(variantPath);
        Assert.Equal(["gun", "gun/magazine", "shotgun"], variant.PropBindings.Select(p => p.Name));
        Assert.DoesNotContain("props", variant.Write());
        Assert.Contains(variant.PropFiles, f => MeshFile.SamePath(f, Path.Combine(folder, "gun.mesh")));
        Assert.Contains(variant.PropFiles, f => MeshFile.SamePath(f, Path.Combine(folder, "magazine.mesh")));

        var imported = RigImporter.Import(variant, Palette, "variant", 10, []);
        var parent = Import(arms, out _);
        Assert.Equal(parent.JointNames, imported.JointNames);
        Assert.Equal(parent.Props.Select(p => (p.Name, p.Asset, p.Joint, p.Parent, string.Join(",", p.JointMap))),
            imported.Props.Select(p => (p.Name, p.Asset, p.Joint, p.Parent, string.Join(",", p.JointMap))));

        // A variant may hold props of its own (MeshVariantPropTests), after the parent's.
        var own = MeshFile.ParseResolved(Lf(File.ReadAllText(variantPath)) + "props {\n    prop x \"gun.mesh\" bone=weapon\n}\n", variantPath);
        Assert.Equal(["gun", "gun/magazine", "shotgun", "x", "x/magazine"], own.PropBindings.Select(p => p.Name));
    }

    [Fact]
    public void ReresolvingTakesInAChangedPropFile()
    {
        var folder = NewFolder();
        var mesh = MeshFile.LoadResolved(WriteFixture(folder));
        Assert.DoesNotContain(mesh.Bones, b => b.Name == "gun/sight");
        Write(folder, "gun.mesh", Lf(Gun).Replace("    bone mag parent=body", "    bone sight parent=body { head 0 0.25 0.03; length 0.02 }\n    bone mag parent=body"));
        var again = mesh.ReresolveProps();
        Assert.Contains(again.Bones, b => b.Name == "gun/sight");
        Assert.Single(again.Bones, b => b.Name == "gun/mag");
        Assert.Equal(Lf(Arms), again.Write());
    }

    [Fact]
    public void AssetsWithoutTheChunkLoadAsBefore()
    {
        var folder = NewFolder();
        var imported = Import(WriteFixture(folder), out _);
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture,
            null, imported.Sockets);
        stream.Position = 0;
        var old = SkinnedMesh.Read(stream, "old");
        Assert.Empty(old.Props);
        Assert.Equal(-1, old.FindProp("gun"));
        Assert.Equal(imported.Sockets.Length, old.Sockets.Length);
    }

    // A holder's thumbnail: its own surface and every prop's, the nested one too, once each, where the
    // rest pose has them (what MeshFrameTarget frames), in one mesh a texture.
    [Fact]
    public void AThumbnailShowsThePropsAtRest()
    {
        var holder = MeshFile.Resolve(MeshFile.Load(WriteFixture(NewFolder())));
        var rig = RigImporter.BuildRig(holder, []);
        static MeshSourceImport Import(MeshFile mesh)
        {
            var sources = new List<int>();
            var imported = MeshImporter.Import(mesh, Palette, "mesh", [], sources);
            return new MeshSourceImport { Mesh = imported, Sources = [.. sources], Source = mesh };
        }
        var own = Import(holder).Mesh;
        MeshSourceImport?[] imports = [.. holder.PropBindings.Select(b => Import(b.Mesh))];
        var props = MeshPropPreview.AtRest(holder, rig, imports);
        Assert.Equal(["gun", "gun/magazine", "shotgun"], holder.PropBindings.Select(b => b.Name));
        Assert.Equal(imports.Select(i => i!.Mesh.Vertices.Length), props.Select(p => p.Vertices.Length));

        var one = MeshThumbnail.FromHolder(own, props[0].Texture, props, 0f, ThumbnailView.Character);
        Assert.Empty(one.Parts);
        Assert.Equal(own.Indices.Length + props.Sum(p => p.Indices.Length), one.Indices.Length);
        MeshThumbnail.Bounds(own.Vertices, own.Indices, out var min, out var max);
        var all = MeshFrameTarget.Union((min, max), MeshFrameTarget.Props(holder, rig)!.Value);
        Assert.True(Vector3.Distance(all.Min, one.BoundsMin) < 1e-4f && Vector3.Distance(all.Max, one.BoundsMax) < 1e-4f);

        // Its own texture apart: the props are a part of their own. A prop without an import is left out.
        imports[1] = null;
        props = MeshPropPreview.AtRest(holder, rig, imports);
        Assert.Equal(2, props.Count);
        var two = MeshThumbnail.FromHolder(own, "other", props, 0f, ThumbnailView.Character);
        Assert.Equal(("other", own.Indices.Length), (two.Texture, two.Indices.Length));
        Assert.Equal(props.Sum(p => p.Indices.Length), Assert.Single(two.Parts).Indices.Length);
    }

    // The outliner's eyes in the preview (MeshKitHidden, read when it is prepared): a hidden prop and
    // those nested in it left out, a nested one alone; framed by what is left; asked to draw again
    // when the props hidden change, and only then.
    [Fact]
    public async Task AThumbnailLeavesOutTheHiddenProps()
    {
        var palettes = MeshDocument.Palettes;
        var (changed, propsChanged) = (MeshKitHidden.Changed, MeshKitHidden.PropsChanged);
        var document = new SkinnedMeshDocument { Path = WriteFixture(NewFolder()), Name = "arms_" + Guid.NewGuid().ToString("N") };
        var eyes = MeshKitHidden.For(document.Name);
        try
        {
            MeshDocument.Palettes = _ => Palette;
            MeshKitHidden.Changed = null;
            MeshKitHidden.PropsChanged = name => { if (name == document.Name) document.InvalidatePreview(); };
            document.Load();
            var holder = document.Source;
            async Task<ThumbnailGeometry> Prepare() => (await document.Thumbnail.PrepareGeometryAsync())!;
            static int Triangles(ThumbnailGeometry g) => (g.Indices.Length + g.Parts.Sum(p => p.Indices.Length)) / 3;
            int Of(string prop) => MeshImporter.Import(holder.PropBindings.Single(b => b.Name == prop).Mesh, Palette, prop, []).Indices.Length / 3;
            async Task Shows(int triangles, params string[] hidden)
            {
                var geometry = await Prepare();
                Assert.Equal(triangles, Triangles(geometry));
                var box = MeshFrameTarget.Props(holder, document.Rig, hidden.ToHashSet());
                foreach (var v in holder.Vertices) box = box is { } b ? MeshFrameTarget.Union(b, (v, v)) : (v, v);
                Near(box!.Value.Min, geometry.BoundsMin, 1e-4f);
                Near(box.Value.Max, geometry.BoundsMax, 1e-4f);
            }

            var all = Triangles(await Prepare());
            var own = all - Of("gun") - Of("gun/magazine") - Of("shotgun");
            Assert.True(own > 0);
            await Shows(all);
            var whole = await Prepare();

            var asked = document.Thumbnail.Invalidations;
            eyes.Set(MeshKitPart.Prop("gun"), true);
            Assert.Equal(++asked, document.Thumbnail.Invalidations);
            await Shows(own + Of("shotgun"), "gun");
            eyes.SetProps(["gun/magazine"]);
            Assert.Equal(++asked, document.Thumbnail.Invalidations);
            await Shows(own + Of("gun") + Of("shotgun"), "gun/magazine");

            // Clothing, effects and a prop it no longer has leave the preview as it is.
            eyes.SetProps([]);
            asked++;
            eyes.Hide([MeshKitPart.Body, MeshKitPart.Item("hood"), MeshKitPart.Effect("glow")]);
            Assert.Equal(asked, document.Thumbnail.Invalidations);
            eyes.Set(MeshKitPart.Prop("bazooka"), true);
            await Shows(all);

            // Every prop hidden: its own surface.
            eyes.SetProps(["gun", "shotgun"]);
            await Shows(own, "gun", "shotgun");
            Assert.NotEqual(whole.BoundsMax, (await Prepare()).BoundsMax);
        }
        finally
        {
            eyes.ShowAll();
            (MeshKitHidden.Changed, MeshKitHidden.PropsChanged) = (changed, propsChanged);
            MeshDocument.Palettes = palettes;
        }
    }

    // A mesh with no surface of its own and every prop hidden: nothing to draw (the icon), no crash.
    [Fact]
    public void AThumbnailOfNothingIsEmpty()
    {
        var holder = MeshFile.Resolve(MeshFile.Load(WriteFixture(NewFolder())));
        var rig = RigImporter.BuildRig(holder, []);
        MeshSourceImport?[] imports = [.. holder.PropBindings.Select(b => new MeshSourceImport { Mesh = MeshImporter.Import(b.Mesh, Palette, "mesh", []), Source = b.Mesh })];
        var props = MeshPropPreview.AtRest(holder, rig, imports, new HashSet<string> { "gun", "shotgun" });
        Assert.Empty(props);
        Assert.Null(MeshFrameTarget.Props(holder, rig, new HashSet<string> { "gun", "shotgun" }));
        var empty = new ImportedMesh { Vertices = [], Indices = [], Primitives = [], BoundsMin = default, BoundsMax = default };
        Assert.Empty(MeshThumbnail.FromHolder(empty, "palette", props, 180f, ThumbnailView.Character).Indices);
    }

    [Fact]
    public void FindingOncePosingPropsAndSocketsAllocatesNothing()
    {
        var holder = Holder(out var gunAsset, out var shotgunAsset);
        // Load time: indices, buffers.
        var gun = holder.FindProp("gun");
        var shotgun = holder.FindProp("shotgun");
        var magazine = holder.FindProp("gun/magazine");
        var muzzle = holder.FindSocket("gun/muzzle");
        var palm = holder.FindSocket("palm");
        var gunMuzzle = gunAsset.FindSocket("muzzle");
        var reload = holder.FindClip("reload")!;
        var local = new JointPose[holder.JointCount];
        var world = new Matrix4x4[holder.JointCount];
        var gunSkin = new Matrix4x4[gunAsset.JointCount];
        var gunWorld = new Matrix4x4[gunAsset.JointCount];
        var shotgunSkin = new Matrix4x4[shotgunAsset.JointCount];
        var sum = Vector3.Zero;
        void Frame(float t)
        {
            reload.Sample(t, false, local);
            holder.ComputeWorld(local, world);
            holder.ComputePropSkin(gun, world, gunAsset, gunSkin);
            holder.ComputePropSkin(shotgun, world, shotgunAsset.InverseBindMatrices, shotgunSkin);
            holder.ComputePropWorld(gun, world, gunWorld);
            sum += holder.PropMatrix(magazine, world).Translation;
            // A loadout attachment on a socket: the socket's posed frame.
            sum += holder.SocketMatrix(muzzle, world).Translation + holder.SocketMatrix(palm, world).Translation;
            sum += SkinnedMesh.SocketMatrix(gunAsset.Sockets[gunMuzzle], gunWorld, holder.PropMatrix(gun, world)).Translation;
            sum += gunSkin[1].Translation + shotgunSkin[0].Translation;
        }
        Frame(0f);      // JIT
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var n = 0; n < 100; n++) Frame(n * 0.002f);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(float.IsFinite(sum.X));
    }
}
