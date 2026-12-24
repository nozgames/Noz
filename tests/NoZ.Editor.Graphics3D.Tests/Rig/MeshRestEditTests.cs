//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The rig edited at rest (MeshRestEdit, docs/MeshFormat.md "Editing the rig at rest") and a
//  prop's placement offset (`prop ... { position; rotation }`): the offset reads and writes back,
//  is left out when it is none, moves the prop's bind (its PROP chunk Local, the runtime's
//  PropMatrix, its bones' rest frames) and composes through a nested prop; a bone moved at rest
//  takes its children, sockets and props along and leaves the vertices; a held prop's parts are
//  refused with the file to edit; props are added, bound and removed.
//
//  The fixture is fixtures/props (MeshPropTests): arms hold gun and shotgun on `weapon`
//  (head 0.5 1 0, its Y along the model's +X), the gun holds a magazine on its `mag` bone.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshRestEditTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(MeshPropTests.FixtureFolder, name)).Replace("\r\n", "\n");

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static Vector3 Head(Rig rig, string bone) => rig.RestModel[rig.FindJoint(bone)].Translation;

    private static Matrix4x4 Move(Vector3 by) => MeshRestEdit.Delta(Vector3.Zero, Quaternion.Identity, by);

    // The fixture with the arms' text changed (its path).
    private static string Arms(string folder, Func<string, string>? change = null)
    {
        var path = MeshPropTests.WriteFixture(folder);
        if (change != null) MeshPropTests.Write(folder, "arms.mesh", change(Fixture("arms.mesh")));
        return path;
    }

    [Fact]
    public void OffsetRoundTripsAndIsLeftOutWhenNone()
    {
        var text = Fixture("arms.mesh").Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { position 0 0.1 0; rotation 0 90 0 }");
        var mesh = MeshFile.Parse(text, "arms.mesh");
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(new Vector3(0, 0.1f, 0), mesh.Props[0].Position);
        Assert.Equal(new Vector3(0, 90, 0), mesh.Props[0].Rotation);
        Assert.True(mesh.Props[0].HasOffset);
        Assert.Equal(text, mesh.Write());

        // Only a position: the rotation isn't written.
        var moved = MeshFile.Parse(text.Replace("; rotation 0 90 0", ""), "arms.mesh");
        Assert.Contains("prop gun \"gun.mesh\" bone=weapon { position 0 0.1 0 }", moved.Write());

        // None: the prop's line as it was, no block.
        var none = MeshFile.Parse(Fixture("arms.mesh"), "arms.mesh");
        Assert.False(none.Props[0].HasOffset);
        Assert.Equal(Matrix4x4.Identity, none.Props[0].Offset);
        Assert.Equal(Fixture("arms.mesh"), none.Write());
    }

    [Fact]
    public void OffsetMovesTheBindPropMatrixAndPropBones()
    {
        var folder = MeshPropTests.NewFolder();
        // 0.1 along the weapon's Y (the model's +X).
        var arms = Arms(folder, t => t.Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { position 0 0.1 0 }"));
        var mesh = MeshFile.LoadResolved(arms);
        var rig = RigImporter.BuildRig(mesh, []);
        Near(new Vector3(0.6f, 1, 0), Head(rig, "gun/body"));
        Near(new Vector3(0.7f, 0.96f, 0), Head(rig, "gun/mag"));
        // The shotgun, without one, where it was.
        Near(new Vector3(0.5f, 1, 0), Head(rig, "shotgun/body"));

        var imported = RigImporter.Import(mesh, Palette, "arms", 10, []);
        var gun = imported.Props.First(p => p.Name == "gun");
        Near(new Vector3(0, 0.1f, 0), gun.Local.Translation);
        var holder = MeshSocketTests.Asset(imported, "arms");
        var local = new JointPose[holder.JointCount];
        holder.RestPose.CopyTo(local);
        var world = new Matrix4x4[holder.JointCount];
        holder.ComputeWorld(local, world);
        Near(new Vector3(0.6f, 1, 0), holder.PropMatrix(holder.FindProp("gun"), world).Translation);
        // The gun's muzzle (0 0.3 0 on its body) with it.
        Near(new Vector3(0.9f, 1, 0), holder.SocketMatrix(holder.FindSocket("gun/muzzle"), world).Translation);

        // A turn: 90 degrees about the weapon's Z swings the gun's Y from the model's +X to +Y.
        var turned = MeshFile.LoadResolved(MeshPropTests.Write(folder, "arms_turned.mesh",
            Fixture("arms.mesh").Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { rotation 0 0 90 }")));
        var turnedRig = RigImporter.BuildRig(turned, []);
        Near(new Vector3(0.5f, 1, 0), Head(turnedRig, "gun/body"));
        Near(new Vector3(0.5f, 1.3f, 0), Vector3.Transform(new Vector3(0, 0.3f, 0), turnedRig.RestModel[turnedRig.FindJoint("gun/body")]));
    }

    [Fact]
    public void NestedOffsetsCompose()
    {
        var folder = MeshPropTests.NewFolder();
        Arms(folder, t => t.Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { position 0 0.1 0 }"));
        // The magazine 0.02 along the mag's X (in the arms: the model's -Y).
        MeshPropTests.Write(folder, "gun.mesh", Fixture("gun.mesh").Replace("prop magazine \"magazine.mesh\" bone=mag", "prop magazine \"magazine.mesh\" bone=mag { position 0.02 0 0 }"));
        var mesh = MeshFile.LoadResolved(Path.Combine(folder, "arms.mesh"));
        var imported = RigImporter.Import(mesh, Palette, "arms", 10, []);
        var holder = MeshSocketTests.Asset(imported, "arms");
        var local = new JointPose[holder.JointCount];
        holder.RestPose.CopyTo(local);
        var world = new Matrix4x4[holder.JointCount];
        holder.ComputeWorld(local, world);
        // gun/mag at (0.7, 0.96, 0) (the gun's offset), the magazine 0.02 below it.
        Near(new Vector3(0.7f, 0.94f, 0), holder.PropMatrix(holder.FindProp("gun/magazine"), world).Translation);
        // Its socket feed (0.01 0 0 in the magazine) with it.
        Near(new Vector3(0.7f, 0.93f, 0), holder.SocketMatrix(holder.FindSocket("gun/magazine/feed"), world).Translation);
    }

    [Fact]
    public void ABoneMovedAtRestTakesItsPartsAndLeavesTheVertices()
    {
        var folder = MeshPropTests.NewFolder();
        MeshPropTests.WriteFixture(folder);
        var gun = MeshFile.LoadResolved(Path.Combine(folder, "gun.mesh"));
        var before = RigImporter.BuildRig(gun, []);
        var feedBefore = MeshRestEdit.SocketRest(gun, gun.Sockets.Find(s => s.Name == "magazine/feed")!).Translation;

        var moved = MeshRestEdit.MoveBone(gun, "mag", Move(new Vector3(0, 0.05f, 0)));
        Assert.Same(gun.Vertices, moved.Vertices);
        Near(new Vector3(0.04f, 0.15f, 0), moved.Bones[moved.FindBone("mag")].Head);
        var rig = RigImporter.BuildRig(moved, []);
        Near(new Vector3(0.04f, 0.15f, 0), Head(rig, "mag"));
        // The rest skin is still nothing (the inverse binds made again): the mesh stays.
        for (var j = 0; j < rig.JointCount; j++)
        {
            var skin = rig.InverseBind[j] * rig.RestModel[j];
            Near(new Vector3(0.1f, 0.2f, 0.3f), Vector3.Transform(new Vector3(0.1f, 0.2f, 0.3f), skin));
        }
        // The magazine prop and its socket with the bone; the body's muzzle and the model's grip not.
        Near(Head(before, "mag") + new Vector3(0, 0.05f, 0), Head(rig, "mag"));
        Near(feedBefore + new Vector3(0, 0.05f, 0), MeshRestEdit.SocketRest(moved, moved.Sockets.Find(s => s.Name == "magazine/feed")!).Translation);
        Near(new Vector3(0, 0.3f, 0), MeshRestEdit.SocketRest(moved, moved.Sockets.Find(s => s.Name == "muzzle")!).Translation);
        // Written: the bone's new head, the props as they were.
        var written = moved.Write();
        Assert.Contains("bone mag parent=body { head 0.04 0.15 0; length 0.08 }", written);
        Assert.Contains("prop magazine \"magazine.mesh\" bone=mag", written);
        Assert.DoesNotContain("magazine/", written);

        // The body turned 90 degrees about its head: the mag (its child) and the muzzle go round.
        var turned = MeshRestEdit.MoveBone(gun, "body", MeshRestEdit.Delta(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), Vector3.Zero));
        Near(new Vector3(-0.1f, 0.04f, 0), turned.Bones[turned.FindBone("mag")].Head);
        Near(new Vector3(-0.3f, 0, 0), MeshRestEdit.SocketRest(turned, turned.Sockets.Find(s => s.Name == "muzzle")!).Translation);
        Near(new Vector3(0.03f, 0.05f, 0), MeshRestEdit.SocketRest(turned, turned.Sockets.Find(s => s.Name == "grip")!).Translation);
        Assert.Same(gun.Vertices, turned.Vertices);
    }

    [Fact]
    public void AHeldPropsPartsAreRefusedWithItsFile()
    {
        var folder = MeshPropTests.NewFolder();
        var arms = MeshFile.LoadResolved(Arms(folder));
        Assert.Contains("gun.mesh", MeshRestEdit.BoneRefusal(arms, "gun/mag"));
        Assert.Contains("gun.mesh", MeshRestEdit.SocketRefusal(arms, "gun/muzzle"));
        Assert.Contains("gun.mesh", MeshRestEdit.PropRefusal(arms, "gun/magazine"));
        Assert.Null(MeshRestEdit.BoneRefusal(arms, "weapon"));
        Assert.Null(MeshRestEdit.PropRefusal(arms, "gun"));
        var e = Assert.Throws<RestEditException>(() => MeshRestEdit.MoveBone(arms, "gun/mag", Move(Vector3.UnitX)));
        Assert.Contains("edit it in gun.mesh", e.Message);

        // The holder's own prop moves: its offset, in the weapon's frame (the model's +Z is its Z).
        var moved = MeshRestEdit.MoveProp(arms, "gun", Move(new Vector3(0, 0, 0.1f)));
        Near(new Vector3(0, 0, 0.1f), moved.Props.Find(p => p.Name == "gun")!.Position);
        Assert.Equal(Vector3.Zero, moved.Props.Find(p => p.Name == "gun")!.Rotation);
        var rig = RigImporter.BuildRig(moved, []);
        Near(new Vector3(0.5f, 1, 0.1f), Head(rig, "gun/body"));
        Assert.Contains("prop gun \"gun.mesh\" bone=weapon { position 0 0 0.1 }", moved.Write());
        // The arms' own bones and the props' imports kept (the same prop meshes).
        Assert.Same(arms.PropBindings.Find(b => b.Name == "shotgun")!.Mesh, moved.PropBindings.Find(b => b.Name == "shotgun")!.Mesh);
    }

    // Local axes at the Bind Pose (View3DTransformLock on the prop's frame as placed): G Y 0.1
    // slides a turned prop along its own Y, its offset moving along its offset rotation's Y in the
    // bind's frame; R Y turns it about that axis, which stays where it was.
    [Fact]
    public void APropMovedAndTurnedOnItsOwnAxes()
    {
        var folder = MeshPropTests.NewFolder();
        var arms = MeshFile.LoadResolved(Arms(folder, text => text.Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { position 0 0.1 0; rotation 30 0 45 }")));
        var gun = arms.Props.Find(p => p.Name == "gun")!;
        var frame = MeshRestEdit.PropRest(arms, gun);
        Assert.True(Matrix4x4.Decompose(frame, out _, out var rotation, out var origin));
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(rotation, local: true);
        lockAxes.Press(1);

        var moved = MeshRestEdit.MoveProp(arms, "gun", MeshRestEdit.Delta(origin, Quaternion.Identity, lockAxes.TypedMove(0.1f)));
        var placed = moved.Props.Find(p => p.Name == "gun")!;
        var ownY = Vector3.Transform(Vector3.UnitY, MeshImporter.SocketRotation(gun.Rotation));
        Near(gun.Position + ownY * 0.1f, placed.Position);
        Assert.Equal(gun.Rotation, placed.Rotation);
        // In the model: the prop's origin went 0.1 along its own Y.
        Near(origin + Vector3.Transform(Vector3.UnitY, rotation) * 0.1f, MeshRestEdit.PropRest(moved, placed).Translation);

        var turned = MeshRestEdit.MoveProp(arms, "gun", MeshRestEdit.Delta(origin, lockAxes.Turn(40f), Vector3.Zero));
        var after = MeshRestEdit.PropRest(turned, turned.Props.Find(p => p.Name == "gun")!);
        Near(origin, after.Translation);
        Near(Vector3.TransformNormal(Vector3.UnitY, frame), Vector3.TransformNormal(Vector3.UnitY, after), 1e-3f);
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, frame), Vector3.TransformNormal(Vector3.UnitX, after)) > 0.5f);
    }

    // Alt+G / Alt+R at the Bind Pose (MeshRestEdit.ClearOffset): a prop's offset position, then
    // its rotation, back to 0 0 0, the other kept; both off: on its bind exactly and written as a
    // prop line without a block (as if it never had one), the same as 0 0 0 typed in its fields.
    [Fact]
    public void APropsOffsetIsClearedOnePartAtATime()
    {
        var folder = MeshPropTests.NewFolder();
        var arms = MeshFile.LoadResolved(Arms(folder, t => t.Replace("prop gun \"gun.mesh\" bone=weapon",
            "prop gun \"gun.mesh\" bone=weapon { position -0.50243 0.27591 0.00905; rotation 2.077 -21.8057 -113.1487 }")));
        Assert.False(MeshRestEdit.IsOffsetClear(arms, MeshRestKind.Prop, "gun", rotation: false));

        var placed = MeshRestEdit.ClearOffset(arms, MeshRestKind.Prop, "gun", rotation: false);
        var gun = placed.Props.Find(p => p.Name == "gun")!;
        Assert.Equal(Vector3.Zero, gun.Position);
        Assert.Equal(new Vector3(2.077f, -21.8057f, -113.1487f), gun.Rotation);
        Assert.Contains("prop gun \"gun.mesh\" bone=weapon { rotation 2.077 -21.8057 -113.1487 }", placed.Write());
        Assert.True(MeshRestEdit.IsOffsetClear(placed, MeshRestKind.Prop, "gun", rotation: false));

        var both = MeshRestEdit.ClearOffset(placed, MeshRestKind.Prop, "gun", rotation: true);
        Assert.True(MeshRestEdit.IsOffsetClear(both, MeshRestKind.Prop, "gun", rotation: true));
        Assert.Contains("prop gun \"gun.mesh\" bone=weapon\n", both.Write());
        // The same file 0 0 0 typed in the fields gives, and the gun's body on the weapon bone.
        Assert.Equal(MeshRestEdit.SetPropOffset(arms, "gun", Vector3.Zero, Vector3.Zero).Write(), both.Write());
        var rig = RigImporter.BuildRig(both, []);
        Near(Head(rig, "weapon"), Head(rig, "gun/body"));
        // The order doesn't matter.
        Assert.Equal(both.Write(), MeshRestEdit.ClearOffset(MeshRestEdit.ClearOffset(arms, MeshRestKind.Prop, "gun", rotation: true), MeshRestKind.Prop, "gun", rotation: false).Write());

        // A held prop's nested prop and a held prop's socket are their files'; a bone has no offset.
        Assert.Contains("gun.mesh", Assert.Throws<RestEditException>(() => MeshRestEdit.ClearOffset(arms, MeshRestKind.Prop, "gun/magazine", rotation: false)).Message);
        Assert.Contains("gun.mesh", Assert.Throws<RestEditException>(() => MeshRestEdit.ClearOffset(arms, MeshRestKind.Socket, "gun/muzzle", rotation: false)).Message);
        Assert.Throws<RestEditException>(() => MeshRestEdit.ClearOffset(arms, MeshRestKind.Bone, "weapon", rotation: false));
    }

    // A socket: its position in its bone's frame to 0 0 0 (on the bone's head), its rotation kept.
    [Fact]
    public void ASocketsOffsetIsClearedOnePartAtATime()
    {
        var folder = MeshPropTests.NewFolder();
        MeshPropTests.WriteFixture(folder);
        var gun = MeshRestEdit.SetSocket(MeshFile.LoadResolved(Path.Combine(folder, "gun.mesh")), "muzzle", new Vector3(0, 0.3f, 0), new Vector3(0, 0, 45));
        Assert.True(MeshRestEdit.IsOffsetClear(MeshFile.LoadResolved(Path.Combine(folder, "gun.mesh")), MeshRestKind.Socket, "muzzle", rotation: true));

        var placed = MeshRestEdit.ClearOffset(gun, MeshRestKind.Socket, "muzzle", rotation: false);
        var muzzle = placed.Sockets.Find(s => s.Name == "muzzle")!;
        Assert.Equal((Vector3.Zero, new Vector3(0, 0, 45)), (muzzle.Position, MeshRestEdit.SocketAngles(muzzle)));
        Near(placed.Bones[placed.FindBone("body")].Head, MeshRestEdit.SocketRest(placed, muzzle).Translation);
        var both = MeshRestEdit.ClearOffset(placed, MeshRestKind.Socket, "muzzle", rotation: true);
        Assert.Contains("socket muzzle bone=body { position 0 0 0 }\n", both.Write());
        Assert.Same(gun.Vertices, both.Vertices);
    }

    [Fact]
    public void PropsAreAddedBoundAndRemoved()
    {
        var folder = MeshPropTests.NewFolder();
        MeshPropTests.WriteFixture(folder);
        MeshPropTests.Write(folder, "gun_scope.mesh", Fixture("magazine.mesh"));
        var gun = MeshFile.LoadResolved(Path.Combine(folder, "gun.mesh"));
        var scopeFile = Path.Combine(folder, "gun_scope.mesh");
        Assert.Equal("scope", MeshRestEdit.DefaultPropName(gun, scopeFile));
        Assert.Equal("magazine2", MeshRestEdit.DefaultPropName(gun, Path.Combine(folder, "magazine.mesh")));
        Assert.Equal("gun_scope.mesh", MeshRestEdit.RelativePath(gun, scopeFile));

        var added = MeshRestEdit.AddProp(gun, "scope", "gun_scope.mesh", null, "muzzle");
        Assert.Equal(["magazine", "scope"], added.Props.Select(p => p.Name));
        var scope = added.PropBindings.Find(b => b.Name == "scope")!;
        Assert.Equal("body", scope.Bone);
        Assert.Equal("muzzle", scope.Socket);
        Near(new Vector3(0, 0.3f, 0), scope.Local.Translation);
        Assert.Contains(added.Sockets, s => s.Name == "scope/feed");
        Assert.Contains("prop scope \"gun_scope.mesh\" socket=muzzle", added.Write());

        Assert.Throws<RestEditException>(() => MeshRestEdit.AddProp(added, "scope", "gun_scope.mesh", "body", null));
        Assert.Throws<RestEditException>(() => MeshRestEdit.AddProp(added, "a/b", "gun_scope.mesh", "body", null));

        // Bound elsewhere, its offset kept.
        var offset = MeshRestEdit.SetPropOffset(added, "scope", new Vector3(0, 0.01f, 0), Vector3.Zero);
        var rebound = MeshRestEdit.BindProp(offset, "scope", "mag", null);
        var bound = rebound.PropBindings.Find(b => b.Name == "scope")!;
        Assert.Equal("mag", bound.Bone);
        Assert.Null(bound.Socket);
        Near(new Vector3(0, 0.01f, 0), rebound.Props.Find(p => p.Name == "scope")!.Position);
        Assert.Contains("prop scope \"gun_scope.mesh\" bone=mag { position 0 0.01 0 }", rebound.Write());
        Assert.Throws<RestEditException>(() => MeshRestEdit.BindProp(rebound, "magazine", null, "scope/feed"));

        var removed = MeshRestEdit.RemoveProp(rebound, "scope");
        Assert.Equal(["magazine"], removed.Props.Select(p => p.Name));
        Assert.DoesNotContain(removed.Sockets, s => s.Name.StartsWith("scope/", StringComparison.Ordinal));
        Assert.DoesNotContain(removed.Bones, b => b.Prop == "scope");
        Assert.DoesNotContain("scope", removed.Write());
    }
}
