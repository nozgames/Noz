//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh that was looked at before is looked at again only where it changed (MeshBacks.Again): what is found is, to the last bit,
//  what a look at all of it finds, after a run of edits of every kind.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class MeshBacksAgainTests
{
    private sealed class Body
    {
        public List<(Vector3 A, Vector3 B, Vector3 C, int Face)> Triangles = [];

        public MeshBacks Now => new([.. Triangles.SelectMany(t => new[] { t.A, t.B, t.C })], [.. Enumerable.Range(0, Triangles.Count * 3)], [.. Triangles.Select(t => t.Face)]);
        public int Faces => Triangles.Max(t => t.Face) + 1;

        // An open pipe of quads.
        public void Pipe(Vector3 from, Vector3 to, float radius, int sides, int rows)
        {
            var way = Vector3.Normalize(to - from);
            var x = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
            var y = Vector3.Cross(way, x);
            Vector3 At(int row, int side) => Vector3.Lerp(from, to, row / (float)rows) + radius * (x * MathF.Cos(side * MathF.Tau / sides) + y * MathF.Sin(side * MathF.Tau / sides));
            for (var row = 0; row < rows; row++)
                for (var side = 0; side < sides; side++)
                {
                    var face = Triangles.Count == 0 ? 0 : Faces;
                    var (a, b, c, d) = (At(row, side), At(row, side + 1), At(row + 1, side + 1), At(row + 1, side));
                    Triangles.Add((a, b, c, face));
                    Triangles.Add((a, c, d, face));
                }
        }

        public void Move(Func<Vector3, bool> which, Vector3 by)
        {
            Vector3 To(Vector3 p) => which(p) ? p + by : p;
            Triangles = [.. Triangles.Select(t => (To(t.A), To(t.B), To(t.C), t.Face))];
        }

        // Without them the numbers after them go down.
        public void Delete(int from, int to) => Triangles = [.. Triangles.Where(t => t.Face < from || t.Face > to).Select(t => (t.A, t.B, t.C, t.Face > to ? t.Face - (to - from + 1) : t.Face))];
    }

    private static readonly MeshBacks.Sight[] Sights = [.. Enumerable.Range(0, 7).Select(i => new MeshBacks.Sight(Vector3.Normalize(new Vector3(MathF.Sin(i * 0.9f), 0.3f, MathF.Cos(i * 0.9f))), 0.4f))];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterARunOfEditsTheSameIsFound(bool sights)
    {
        var body = new Body();
        body.Pipe(new(0, 0, 0), new(0, 1.8f, 0), 0.2f, 16, 24);
        body.Pipe(new(0.25f, 1.3f, 0.03f), new(0.9f, 1.25f, 0.1f), 0.06f, 10, 12);
        body.Pipe(new(-0.25f, 1.3f, 0.03f), new(-0.9f, 1.2f, 0.1f), 0.06f, 10, 12);
        List<Vector3> old = [];

        // whole: how many views may be drawn whole, -1: all are.
        (string What, Action Do, int Whole)[] edits =
        [
            ("nothing", () => { }, 0),
            ("moved", () => body.Move(p => p.Y > 0.7f && p.Y < 0.95f && p.Z > 0.05f, new(0.01f, 0.02f, -0.03f)), 0),
            ("deleted", () => body.Delete(100, 103), 0),
            ("turned", () => { for (var i = 300; i < 306; i++) body.Triangles[i] = (body.Triangles[i].A, body.Triangles[i].C, body.Triangles[i].B, body.Triangles[i].Face); }, 0),
            ("one of two in one place turned", () => { var t = body.Triangles[400]; body.Triangles.Add((t.A, t.C, t.B, body.Faces)); }, 0),
            ("doubled", () => { var t = body.Triangles[250]; body.Triangles.Insert(10, (t.A, t.B, t.C, body.Faces)); }, 0),
            ("a face made two", () => { var t = body.Triangles[201]; body.Triangles[201] = (t.A, t.B, t.C, body.Faces); }, 0),
            ("two made one", () => { var t = body.Triangles[201]; body.Triangles[201] = (t.A, t.B, t.C, body.Triangles[200].Face); }, 0),
            ("in another order", () => { var some = body.Triangles.GetRange(60, 20); body.Triangles.RemoveRange(60, 20); body.Triangles.InsertRange(500, some); }, 0),
            ("both arms moved", () => body.Move(p => MathF.Abs(p.X) is > 0.4f and < 0.7f, new(0.004f, 0.01f, 0.03f)), 20),
            ("both arms moved back", () => body.Move(p => MathF.Abs(p.X) is > 0.42f and < 0.72f, new(-0.004f, -0.01f, -0.03f)), 20),
            ("some all over", () => { for (var i = 7; i < body.Triangles.Count; i += 97) body.Triangles[i] = (body.Triangles[i].A, body.Triangles[i].C, body.Triangles[i].B, body.Triangles[i].Face); }, 0),
            ("an arm a little longer", () => body.Move(p => p.X > 0.85f, new(0.002f, 0, 0)), 20),
            ("an arm longer", () => body.Move(p => p.X > 0.85f, new(0.05f, 0, 0)), -1),
            ("an arm shorter", () => body.Move(p => p.X > 0.85f, new(-0.05f, 0, 0)), -1),
            ("more of it", () => body.Pipe(new(0.35f, 0.9f, -0.1f), new(0.35f, 0.9f, 0.1f), 0.05f, 8, 3), 40),
            ("all moved", () => body.Move(_ => true, new(0.001f, 0.002f, 0f)), -1),
            ("deleted at the end", () => body.Delete(body.Faces - 6, body.Faces - 1), 40),
        ];

        MeshBacks.Seeing? before = null;
        var (found, eyes) = (new HashSet<int>(), MeshBacks.Views.Length + (sights ? Sights.Length : 0));
        foreach (var (what, act, whole) in edits)
        {
            act();
            var (kept, anew) = (body.Now, body.Now);
            var (a, b) = (kept.Find(1e-4f, 4, sights ? Sights : null, before), anew.Find(1e-4f, 4, sights ? Sights : null));
            Assert.Equal(b.Count, a.Count);
            foreach (var (x, y) in a.Zip(b))
            {
                Assert.True((x.Kind, x.At, x.Area, x.Share, x.Hidden, x.From, x.OnlyFromBelow, x.Views) == (y.Kind, y.At, y.Area, y.Share, y.Hidden, y.From, y.OnlyFromBelow, y.Views), what);
                Assert.Equal(y.Faces, x.Faces);
            }
            Assert.Equal(anew.Shown, kept.Shown);
            Assert.Equal(eyes, anew.Saw!.Whole);
            // What it is for: that it is not drawn whole again.
            if (before != null && whole >= 0) Assert.True(kept.Saw!.Whole <= whole, $"{what}: {kept.Saw.Whole} views drawn whole");
            // By way of a file, every other time.
            before = found.Count % 2 == 0 ? kept.Saw : MeshBacks.Seeing.FromNumbers(kept.Saw!.ToNumbers(), sights ? Sights : []);
            found.Add(a.Count);
        }
        Assert.True(found.Count >= 3, "the edits change nothing that is found");
    }

    // When the outline grows elsewhere, a hole stays as large as it was seen.
    [Fact]
    public void AnOutlineThatGrowsALittleLeavesTheRestAsItWasSeen()
    {
        var body = new Body();
        body.Pipe(new(0, 0, 0), new(0, 1.8f, 0), 0.2f, 16, 24);
        var trunk = body.Faces;
        body.Pipe(new(0.25f, 1.3f, 0.03f), new(0.9f, 1.25f, 0.1f), 0.06f, 10, 12);
        // Low in the trunk, where no view through its ends comes to.
        body.Triangles.RemoveAt(2 * (16 * 12 + 3));
        (float Area, int Views)[] Seen() => [.. body.Now.Find(1e-4f, 4).Where(p => p.Faces.TrueForAll(f => f < trunk)).Select(p => (p.Area, p.Views))];
        var was = Seen();
        Assert.NotEmpty(was);
        for (var i = 0; i < 5; i++)
        {
            body.Move(p => p.X > 0.85f, new(0.0013f, 0, 0));
            var now = Seen();
            Assert.Equal(was.Length, now.Length);
            foreach (var (a, b) in was.Zip(now)) Assert.InRange(b.Area, a.Area * 0.99f, a.Area * 1.01f);
        }
    }
}
