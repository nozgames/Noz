//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The knife's marker held steady (MeshKnifeSnapper): a point on an edge is never hidden by the
//  edge's own faces (the 0.1 mm rounding of the point once put it a hair behind them, so at a
//  grazing angle the marker skipped to another edge for a pixel), the point sits where the edge
//  shows under the cursor in perspective (the screen's nearest point, not the 3D nearest to the
//  cursor's ray), and the element found is held while the cursor wobbles between two (hold).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshKnifeSnapStabilityTests
{
    private static readonly Vector2 Pixels = new(800, 600);

    private static View3DTransformView View(Vector3 eye, Vector3 target)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, MathF.Abs(Vector3.Normalize(eye - target).Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, Pixels.X / Pixels.Y, 0.1f, 100f);
        return new View3DTransformView(view * projection, Pixels, eye, eye - target, true);
    }

    private static MeshFile Parse(string text) => MeshFile.Parse(text.Replace("\r\n", "\n"), "test.mesh");

    private static (MeshKnife Knife, MeshKnifeSnapper Snapper) Knife(MeshFile mesh)
    {
        var topology = MeshTopology.Build(mesh);
        var selection = new MeshSelection(topology);
        return (new MeshKnife(topology, selection), new MeshKnifeSnapper(topology, selection));
    }

    // A floor (y = 0, z 0..1) meeting a wall (z = 0, y 0..1) at a concave corner whose edge (0-1)
    // is off the 0.1 mm grid: a point on it rounds to 0.04 mm below the floor and behind the wall.
    private const string Corner = """
        version 1
        palette palette
        vertices {
            v 0 0.00004 0.00004
            v 1 0.00004 0.00004
            v 1 0 1
            v 0 0 1
            v 1 1 0
            v 0 1 0
        }
        faces {
            f 0 3 2 1 gradient=stone
            f 0 1 4 5 gradient=stone
        }

        """;

    [Fact]
    public void AnEdgeSeenAtAGrazingAngleIsntHiddenByItsOwnFaces()
    {
        var mesh = Parse(Corner);
        var (knife, snapper) = Knife(mesh);
        // Low over the floor, looking at the corner: the floor is seen at about 3 degrees.
        var view = View(new Vector3(0.5f, 0.15f, 3f), new Vector3(0.5f, 0f, 0f));
        for (var t = 0.2f; t <= 0.8f; t += 0.05f)
        {
            var exact = new Vector3(t, 0.00004f, 0.00004f);
            Assert.True(view.Project(exact, out var cursor));
            // The point as the cut will have it is a hair behind both faces: the plain ray test
            // (no faces passed) calls it hidden, which made the marker skip to another edge.
            var rounded = knife.Position(MeshKnifePoint.OnEdge(0, 1, t));
            var tree = MeshKnifeSnapper.SurfaceTree(knife.Topology, _ => true, out var eps, out var reach);
            Assert.False(MeshKnifeSnapper.IsShown(tree, rounded, view, eps, reach));
            Assert.True(MeshKnifeSnapper.IsShown(tree, rounded, view, eps, reach, knife.Topology.EdgeFaces(knife.Topology.FindEdge(0, 1))));

            var snap = snapper.Snap(knife, view, cursor, 10f, 75f, seeThrough: false)!.Value;
            Assert.True(snap.IsEdge);
            Assert.Equal((0, 1), (snap.Point.A, snap.Point.B));
            Assert.InRange(snap.Point.T, t - 0.01f, t + 0.01f);
        }
    }

    // One floor edge running away from the eye, 20 m long.
    private const string Runway = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 0 0 -20
            v 0.5 0 -20
            v 0.5 0 0
        }
        faces {
            f 0 1 2 3 gradient=stone
        }

        """;

    [Fact]
    public void TheMarkerSitsWhereTheEdgeShowsUnderTheCursor()
    {
        var mesh = Parse(Runway);
        var (knife, snapper) = Knife(mesh);
        var view = View(new Vector3(-1.5f, 1.2f, 2f), new Vector3(0f, 0f, -4f));
        Assert.True(view.Project(new Vector3(0, 0, 0), out var near));
        Assert.True(view.Project(new Vector3(0, 0, -20), out var far));
        var worstOld = 0f;
        foreach (var share in new[] { 0.1f, 0.2f, 0.35f, 0.5f })
        {
            // The cursor 40 px to the side of the edge as it shows, away from the other long edge.
            var on = Vector2.Lerp(near, far, share);
            var across = Vector2.Normalize(new Vector2(far.Y - near.Y, near.X - far.X));
            Assert.True(view.Project(new Vector3(0.5f, 0f, -20f * share), out var otherSide));
            if (Vector2.Dot(across, otherSide - on) > 0f) across = -across;
            var cursor = on + across * 40f;
            var screen = ClosestOnSegment(cursor, near, far);
            var snap = snapper.Snap(knife, view, cursor, 10f, 75f, seeThrough: true)!.Value;
            Assert.Equal((0, 1), (snap.Point.A, snap.Point.B));
            Assert.True(view.Project(snap.Position, out var marker));
            Assert.InRange(Vector2.Distance(marker, screen), 0f, 0.25f);

            // What the 3D nearest point to the cursor's ray gave: off along the edge.
            var (origin, direction) = view.Ray(cursor);
            Assert.True(View3DTransformMath.RayRay(Vector3.Zero, -Vector3.UnitZ, origin, direction, out var along));
            Assert.True(view.Project(new Vector3(0, 0, -Math.Clamp(along, 0f, 20f)), out var old));
            worstOld = MathF.Max(worstOld, Vector2.Distance(old, screen));
        }
        Assert.True(worstOld > 2f, $"the scene should tell the two apart (old way off by {worstOld:0.##} px)");
    }

    private static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        return a + ab * Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
    }

    // One long quad, 3 x 1 m, seen from straight above: its long edges (0-3 at z = 0, 1-2 at
    // z = 1) are equally near along its middle line.
    private const string Strip = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 0 0 1
            v 3 0 1
            v 3 0 0
        }
        faces {
            f 0 1 2 3 gradient=stone
        }

        """;

    [Fact]
    public void AWobbleBetweenTwoEdgesKeepsTheOneHeld()
    {
        var mesh = Parse(Strip);
        var view = View(new Vector3(1.5f, 4f, 0.5f), new Vector3(1.5f, 0f, 0.5f));
        Assert.True(view.Project(new Vector3(1.5f, 0f, 0.5f), out var middle));
        Assert.True(view.Project(new Vector3(1.5f, 0f, 0f), out var edgeA));
        var toA = Vector2.Normalize(edgeA - middle);

        // Without a hold the marker flips edge with every pixel across the middle line.
        var (knife, fresh) = Knife(mesh);
        var flips = 0;
        (int, int)? last = null;
        for (var i = 0; i < 20; i++)
        {
            var cursor = middle + toA * (i % 2 == 0 ? 0.5f : -0.5f);
            var snap = fresh.Snap(knife, view, cursor, 10f, 200f, seeThrough: false)!.Value;
            var edge = (snap.Point.A, snap.Point.B);
            if (last != null && last != edge) flips++;
            last = edge;
        }
        Assert.Equal(19, flips);

        // Held (3 px), it stays on the edge it found first ...
        var (knife2, held) = Knife(mesh);
        var first = held.Snap(knife2, view, middle + toA * 0.5f, 10f, 200f, false, holdPixels: 3f)!.Value;
        Assert.Equal((0, 3), (first.Point.A, first.Point.B));
        for (var i = 0; i < 20; i++)
        {
            var cursor = middle + toA * (i % 2 == 0 ? 1.4f : -1.4f);
            var snap = held.Snap(knife2, view, cursor, 10f, 200f, false, holdPixels: 3f)!.Value;
            Assert.Equal((0, 3), (snap.Point.A, snap.Point.B));
            // ... and still slides along it with the cursor.
            Assert.True(view.Project(snap.Position, out var marker));
            Assert.InRange(MathF.Abs(Vector2.Dot(marker - cursor, Vector2.Normalize(new Vector2(-toA.Y, toA.X)))), 0f, 0.25f);
        }
        // ... until the other is nearer by more than the hold.
        var other = held.Snap(knife2, view, middle - toA * 2f, 10f, 200f, false, holdPixels: 3f)!.Value;
        Assert.Equal((1, 2), (other.Point.A, other.Point.B));
        // Forget: afresh, the nearer one.
        held.Snap(knife2, view, middle + toA * 0.5f, 10f, 200f, false, holdPixels: 3f);
        held.Forget();
        var afresh = held.Snap(knife2, view, middle - toA * 0.5f, 10f, 200f, false, holdPixels: 3f)!.Value;
        Assert.Equal((1, 2), (afresh.Point.A, afresh.Point.B));
    }

    [Fact]
    public void AVertexHeldStaysALittlePastTheVertexDistance()
    {
        var mesh = Parse(Strip);
        var view = View(new Vector3(1.5f, 4f, 0.5f), new Vector3(1.5f, 0f, 0.5f));
        Assert.True(view.Project(new Vector3(0f, 0f, 0f), out var corner));
        Assert.True(view.Project(new Vector3(3f, 0f, 0f), out var along));
        var away = Vector2.Normalize(along - corner);
        var (knife, snapper) = Knife(mesh);

        Assert.Equal(MeshKnifePoint.OnVertex(0), snapper.Snap(knife, view, corner + away * 8f, 10f, 75f, false, holdPixels: 3f)!.Value.Point);
        // 12 px out: within 10 + 3 of the vertex held, so still it.
        Assert.Equal(MeshKnifePoint.OnVertex(0), snapper.Snap(knife, view, corner + away * 12f, 10f, 75f, false, holdPixels: 3f)!.Value.Point);
        // 14 px: let go, on the edge.
        var off = snapper.Snap(knife, view, corner + away * 14f, 10f, 75f, false, holdPixels: 3f)!.Value;
        Assert.True(off.IsEdge);
        // Coming back, the edge is held until the vertex is within its own distance (no hold
        // widens the vertex's reach from outside).
        Assert.True(snapper.Snap(knife, view, corner + away * 11f, 10f, 75f, false, holdPixels: 3f)!.Value.IsEdge);
        Assert.Equal(MeshKnifePoint.OnVertex(0), snapper.Snap(knife, view, corner + away * 9f, 10f, 75f, false, holdPixels: 3f)!.Value.Point);
        // Without a hold, 12 px is the edge.
        snapper.Forget();
        Assert.True(snapper.Snap(knife, view, corner + away * 12f, 10f, 75f, false)!.Value.IsEdge);
    }
}
