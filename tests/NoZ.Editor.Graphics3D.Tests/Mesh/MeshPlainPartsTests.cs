//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A static mesh's parts in object mode (MeshKitParts.cs, MeshEditor.PartEdit.cs), as the base
//  portal's shell, monitor, cradle, recess and backing: its drawn face groups are parts
//  (`part:<name>`; a collision part isn't drawn, so isn't one), picked by a click (the nearest,
//  hidden ones skipped), outlined by their triangles, hidden by their eyes; and editing one part
//  leaves every other out of the edit (MeshSelection.SetExcluded) while it is drawn. Tab: with a
//  part active in View it edits that part, editing it Tab goes back to View with it still
//  selected, a prop opens nested, nothing selected leaves.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPlainPartsTests
{
    // A shell of two faces at z = 0, a monitor in front of it at z = 1, and a collision box face.
    private const string Portal = """
        version 1
        vertices {
            v 0 0 0
            v 2 0 0
            v 2 2 0
            v 0 2 0
            v 4 0 0
            v 4 2 0
            v 0 0 1
            v 2 0 1
            v 2 2 1
            v 0 2 1
        }
        faces part=shell {
            f 0 1 2 3
            f 1 4 5 2
        }
        faces part=monitor {
            f 6 7 8 9
        }
        faces part=blocker role=collision {
            f 3 2 1 0
        }

        """;

    private static MeshFile Mesh() => MeshFile.Parse(Portal.Replace("\r\n", "\n"), "portal.mesh");

    private static ReadOnlySpan<Vector3> Positions(MeshFile mesh) => mesh.Vertices.ToArray();

    [Fact]
    public void ItsPartsAreItsDrawnFaceGroups()
    {
        var mesh = Mesh();
        Assert.Equal(4, mesh.FaceCount);
        Assert.Equal(["part:shell", "part:monitor"], MeshKitPart.OfPlain(mesh, "portal"));
        Assert.Equal(["part:shell", "part:monitor", "effect:glow"], MeshKitPart.OfPlain(mesh, "portal", ["glow"]));
        Assert.True(MeshKitPart.Selectable("part:shell"));
        Assert.True(MeshKitPart.IsPart("part:monitor", out var label) && label == "monitor");

        // Written by a person or a script: the bare name finds the part.
        var parts = MeshKitPart.OfPlain(mesh, "portal");
        Assert.Equal("part:monitor", MeshKitPart.Parse("monitor", parts));
        Assert.Equal("part:shell", MeshKitPart.Parse("part:shell", parts));
        Assert.Null(MeshKitPart.Parse("blocker", parts));

        // A mesh of one unnamed group: the part is the mesh.
        var one = MeshFile.Parse("version 1\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n}\nfaces {\n    f 0 1 2\n}\n", "keg.mesh");
        Assert.Equal(["part:keg"], MeshKitPart.OfPlain(one, "keg"));
    }

    [Fact]
    public void AClickPicksTheNearestPartShownNeverACollisionPart()
    {
        var mesh = Mesh();
        var positions = Positions(mesh);
        var nothing = (Func<string, bool>)(_ => false);
        var origin = new Vector3(1f, 1f, 5f);
        var down = -Vector3.UnitZ;

        Assert.Equal("part:monitor", MeshKitPart.PickPlain(mesh, "portal", positions, origin, down, nothing, out var d));
        Assert.Equal(4f, d, 3);
        // The monitor hidden: the shell behind it.
        Assert.Equal("part:shell", MeshKitPart.PickPlain(mesh, "portal", positions, origin, down, p => p == "part:monitor", out _));
        // Both hidden: nothing (the collision face under them is never picked).
        Assert.Null(MeshKitPart.PickPlain(mesh, "portal", positions, origin, down, p => p != "part:blocker", out _));
        // The shell's second face, where there is no monitor.
        Assert.Equal("part:shell", MeshKitPart.PickPlain(mesh, "portal", positions, new Vector3(3f, 1f, 5f), down, nothing, out _));
        Assert.Null(MeshKitPart.PickPlain(mesh, "portal", positions, new Vector3(9f, 1f, 5f), down, nothing, out _));
    }

    [Fact]
    public void APartsTrianglesAreWhereItsFacesAre()
    {
        var mesh = Mesh();
        var triangles = new List<Vector3>();
        Assert.True(MeshKitPart.PlainTriangles(mesh, "portal", "part:shell", Positions(mesh), triangles));
        Assert.Equal(12, triangles.Count);               // two quads, two triangles each
        triangles.Clear();
        Assert.True(MeshKitPart.PlainTriangles(mesh, "portal", "part:monitor", Positions(mesh), triangles));
        Assert.All(triangles, p => Assert.Equal(1f, p.Z));
        Assert.False(MeshKitPart.PlainTriangles(mesh, "portal", "part:blocker", Positions(mesh), triangles));
        Assert.False(MeshKitPart.PlainTriangles(mesh, "portal", "part:none", Positions(mesh), triangles));

        var runs = new List<int>();
        MeshKitPart.GroupFaces(mesh, "portal", (_, part) => part != "part:monitor", runs);
        Assert.Equal([0, 2, 3, 1], runs);
        MeshKitPart.GroupFaces(mesh, "portal", (_, part) => part == "part:shell" || part == "part:monitor", runs);
        Assert.Equal([0, 3], runs);
    }

    [Fact]
    public void EditingAPartLeavesTheOthersOutOfTheEdit()
    {
        var mesh = Mesh();
        var nothing = (Func<string, bool>)(_ => false);
        // The whole mesh, the collision view off: only the collision part is left out.
        Assert.Equal([false, false, false, true], MeshKitPart.Excluded(mesh, "portal", showCollision: false, nothing, editing: null));
        Assert.Equal([false, false, false, false], MeshKitPart.Excluded(mesh, "portal", showCollision: true, nothing, editing: null));
        // Editing the shell: the monitor and the collision part are out.
        Assert.Equal([false, false, true, true], MeshKitPart.Excluded(mesh, "portal", showCollision: false, nothing, "part:shell"));
        Assert.Equal([true, true, false, true], MeshKitPart.Excluded(mesh, "portal", showCollision: true, nothing, "part:monitor"));
        // A part hidden by its eye is out of every edit.
        Assert.Equal([false, false, true, true], MeshKitPart.Excluded(mesh, "portal", showCollision: false, p => p == "part:monitor", editing: null));
        // Applied to the selection: the others can't be picked or selected.
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetExcluded(MeshKitPart.Excluded(mesh, "portal", showCollision: false, nothing, "part:shell"));
        Assert.False(selection.IsFaceHidden(0));
        Assert.True(selection.IsFaceHidden(2));
        Assert.False(selection.IsFaceHiddenByUser(2));
        Assert.False(selection.IsPickable(new MeshElement(MeshElementKind.Face, 2)));
    }

    [Fact]
    public void TabEditsTheActivePartAndComesBackWithItSelected()
    {
        var selection = new MeshKitSelection();
        Assert.Equal(MeshKitPart.TabAction.Leave, MeshKitPart.Tab(hasParts: true, selection.Active));

        selection.Click("part:shell", extend: false);
        for (var round = 0; round < 3; round++)
        {
            // View: in, editing the shell.
            Assert.Equal(MeshKitPart.TabAction.EditPart, MeshKitPart.Tab(hasParts: true, selection.Active));
            // Editing it: back to View, the shell still selected and active.
            Assert.Equal(MeshKitPart.TabAction.BackToView, MeshKitPart.Tab(hasParts: true, selection.Active, editingPart: true));
            Assert.Equal(["part:shell"], selection.Parts);
            Assert.Equal("part:shell", selection.Active);
        }

        // A prop of the mesh opens nested, as in a kit.
        selection.Click("prop:suppressor", extend: false);
        Assert.Equal(MeshKitPart.TabAction.OpenPart, MeshKitPart.Tab(hasParts: true, selection.Active));
        selection.Click(null, extend: false);
        Assert.Equal(MeshKitPart.TabAction.Leave, MeshKitPart.Tab(hasParts: true, selection.Active));
    }

    [Fact]
    public void APartsEyeIsViewStateOnTheMeshsHideSet()
    {
        var name = "portal_" + Guid.NewGuid().ToString("N");
        var hide = MeshKitHidden.For(name);
        Assert.True(hide.Toggle("part:monitor"));
        Assert.True(MeshKitHidden.For(name).IsHidden("part:monitor"));
        var props = new PropertySet();
        MeshKitHidden.SaveSettings(props);
        Assert.Equal("part:monitor", props.GetString(MeshKitHidden.SettingsGroup, name, ""));
        Assert.True(hide.ShowAll());
        Assert.False(hide.IsHidden("part:monitor"));
    }
}
