//
//  One .mesh's drawn surface as `surface` judges it (README "Every model's
//  surface checked"): its faces joined over the places of their corners (twins count as one, so an
//  unwelded model reads as the surface it shows), and what is wrong with it whatever is looking:
//
//    Shell     faces joined over edges; closed when every edge is met from both sides
//    Patch     faces of a shell wound the same way round; two patches meet at a Wound edge
//    Ring      a shell's open edges that hang together: a hole, or a back meant to be open
//    Crowded   an edge (two vertices) with more than two faces
//    Flat      faces without area: the importer leaves them out
//    Doubled   faces on the same corners: SameWay (one is not seen at all) or back to back (a
//              sheet with two sides; drawn without culling the two fight over every pixel)
//
//  Which of two patches is the turned one the edges alone don't say: a closed shell's volume does
//  (Settle), an open one's by what is seen of it (SurfaceSight).
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace MeshConvert.Surface;

public sealed class SurfaceShell
{
    public List<int> Faces = [];
    public List<SurfaceRing> Rings = [];
    public bool Closed => Rings.Count == 0;
    public bool Twisted;                    // no way to wind it (a Moebius band)
    public bool Wound;                      // has patches wound against each other
    public bool? Lean;                      // what Flip would be by the volume of a shell with a hole
    public double Volume;                   // of the faces as Parity turns them
    public bool? Flip;                      // the faces with Parity == Flip are the turned ones; null: not known yet
}

public sealed class SurfaceRing
{
    public int Index, Shell;
    public Vector3 At, Size;                // the middle and the box of its corners
    public float Radius, Length;
    public List<(int A, int B, int Face)> Edges = [];   // places, as the face goes round
    public Vector3[] Points = [];
}

public sealed class SurfaceMesh
{
    public string Path = "", Name = "";
    public WeldFile File = new();
    public MeshWeldPlan Weld = new();
    public int[] Place = [];                // per vertex: its place
    public Vector3[] At = [];               // per place
    public bool[] Good = [];                // per face: drawn, and the importer takes it
    public int[] ShellOf = [];              // per face, -1 when not Good
    public int[] PatchOf = [];
    public bool[] Parity = [];              // per face: wound against its shell's first face
    public Vector3[] Centre = [], Normal = [];
    public float[] Area = [];
    public string[] Gradient = [];
    public List<SurfaceShell> Shells = [];
    public List<SurfaceRing> Rings = [];
    public List<(int Face, int Other, Vector3 At)> Wound = [];
    public List<(int A, int B, int Faces)> Crowded = [];
    public List<int> Flat = [];
    public List<(int Face, int Other, bool SameWay)> Doubled = [];
    public bool[] Paired = [];              // per face: another lies back to back on it, so it has two right sides
    public int DrawnFaces;
    public Vector3 Min = new(float.MaxValue), Max = new(float.MinValue);

    public static SurfaceMesh Read(string path) => Of(WeldFile.Read(path));

    public static SurfaceMesh Of(WeldFile file)
    {
        var mesh = new SurfaceMesh { Path = file.Path, Name = System.IO.Path.GetFileNameWithoutExtension(file.Path), File = file, Weld = file.Plan() };
        mesh.Build();
        return mesh;
    }

    // The importer's rule for a face it takes (DrawnSurface.Triangles).
    private static bool Takes(WeldFile file, int[] face, out Vector3 normal)
    {
        normal = Geometry.Newell(Array.ConvertAll(face, v => file.Positions[v]));
        return face.Distinct().Count() == face.Length && normal.LengthSquared() >= 1e-20f;
    }

    private void Build()
    {
        var places = new Dictionary<Vector3, int>();
        var at = new List<Vector3>();
        Place = new int[File.Positions.Count];
        for (var v = 0; v < Place.Length; v++)
        {
            var p = File.Positions[v] + Vector3.Zero;           // -0 is 0
            if (!places.TryGetValue(p, out var k))
            {
                places[p] = k = at.Count;
                at.Add(p);
            }
            Place[v] = k;
        }
        At = [.. at];
        var n = File.Faces.Count;
        Good = new bool[n];
        ShellOf = new int[n];
        PatchOf = new int[n];
        Parity = new bool[n];
        Centre = new Vector3[n];
        Normal = new Vector3[n];
        Area = new float[n];
        Gradient = [.. File.FaceNodes.Select(f => f.PropString("gradient", ""))];
        Paired = new bool[n];
        Array.Fill(ShellOf, -1);
        Array.Fill(PatchOf, -1);

        var pairs = new Dictionary<(int, int), List<(int Face, bool Forward)>>();
        var same = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var f = 0; f < n; f++)
        {
            if (!File.Drawn[f]) continue;
            DrawnFaces++;
            var face = File.Faces[f];
            Good[f] = Takes(File, face, out var normal);
            Area[f] = normal.Length() * 0.5f;
            foreach (var v in face)
            {
                Centre[f] += File.Positions[v] / face.Length;
                Min = Vector3.Min(Min, File.Positions[v]);
                Max = Vector3.Max(Max, File.Positions[v]);
            }
            if (!Good[f]) { Flat.Add(f); continue; }
            Normal[f] = Vector3.Normalize(normal);
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                var key = a < b ? (a, b) : (b, a);
                if (!pairs.TryGetValue(key, out var list)) pairs[key] = list = [];
                list.Add((f, a < b));
            }
            var corners = string.Join(' ', face.Select(v => Place[v]).Order());
            if (!same.TryGetValue(corners, out var twins)) same[corners] = twins = [];
            twins.Add(f);
        }
        foreach (var twins in same.Values)
            for (var k = 1; k < twins.Count; k++)
            {
                var sameWay = Vector3.Dot(Normal[twins[0]], Normal[twins[k]]) > 0;
                Doubled.Add((twins[0], twins[k], sameWay));
                if (!sameWay) Paired[twins[0]] = Paired[twins[k]] = true;
            }

        var root = new int[n];
        for (var f = 0; f < n; f++) root[f] = f;
        int Find(int f)
        {
            while (root[f] != f) f = root[f] = root[root[f]];
            return f;
        }
        var beside = new List<(int Face, bool Against)>?[n];
        void Join(int a, int b, bool against)
        {
            root[Find(a)] = Find(b);
            (beside[a] ??= []).Add((b, against));
            (beside[b] ??= []).Add((a, against));
        }
        // Edges by their vertices first (what the file joins), then what is left open by place.
        var left = new Dictionary<(int, int), List<(int Face, bool Forward)>>();
        foreach (var ((a, b), faces) in pairs)
        {
            if (faces.Count > 2) Crowded.Add((a, b, faces.Count));
            if (faces.Count == 2)
            {
                var against = faces[0].Forward == faces[1].Forward;
                Join(faces[0].Face, faces[1].Face, against);
                if (against) Wound.Add((faces[0].Face, faces[1].Face, (File.Positions[a] + File.Positions[b]) / 2));
                continue;
            }
            int pa = Place[a], pb = Place[b];
            if (pa == pb) continue;
            var key = pa < pb ? (pa, pb) : (pb, pa);
            if (!left.TryGetValue(key, out var list)) left[key] = list = [];
            foreach (var (face, forward) in faces) list.Add((face, forward == pa < pb));
        }
        var open = new List<(int A, int B, int Face)>();
        foreach (var ((a, b), faces) in left)
        {
            if (faces.Count == 2)
            {
                var against = faces[0].Forward == faces[1].Forward;
                Join(faces[0].Face, faces[1].Face, against);
                if (against) Wound.Add((faces[0].Face, faces[1].Face, (At[a] + At[b]) / 2));
                continue;
            }
            // More than two: one surface where they balance, with no saying which goes with which.
            for (var k = 1; k < faces.Count; k++) root[Find(faces[0].Face)] = Find(faces[k].Face);
            var excess = faces.Sum(x => x.Forward ? 1 : -1);
            foreach (var (face, forward) in faces)
            {
                if (excess == 0 || forward != excess > 0) continue;
                open.Add(forward ? (a, b, face) : (b, a, face));
                excess += forward ? -1 : 1;
            }
        }

        var shells = new Dictionary<int, int>();
        for (var f = 0; f < n; f++)
        {
            if (!Good[f]) continue;
            var r = Find(f);
            if (!shells.TryGetValue(r, out var s))
            {
                shells[r] = s = Shells.Count;
                Shells.Add(new SurfaceShell());
            }
            ShellOf[f] = s;
            Shells[s].Faces.Add(f);
        }
        // Patches, and each face's side against its shell's first.
        var patches = 0;
        var seen = new bool[n];
        var walk = new Stack<int>();
        foreach (var shell in Shells)
            foreach (var first in shell.Faces)
            {
                if (seen[first]) continue;
                seen[first] = true;
                walk.Push(first);
                while (walk.Count > 0)
                {
                    var f = walk.Pop();
                    foreach (var (g, against) in beside[f] ?? [])
                    {
                        if (against) shell.Wound = true;
                        if (seen[g])
                        {
                            if (Parity[g] != (Parity[f] ^ against)) shell.Twisted = true;
                            continue;
                        }
                        seen[g] = true;
                        Parity[g] = Parity[f] ^ against;
                        walk.Push(g);
                    }
                }
            }
        for (var f = 0; f < n; f++)
        {
            if (!Good[f] || PatchOf[f] >= 0) continue;
            PatchOf[f] = patches;
            walk.Push(f);
            while (walk.Count > 0)
                foreach (var (g, against) in beside[walk.Pop()] ?? [])
                    if (!against && PatchOf[g] < 0) { PatchOf[g] = patches; walk.Push(g); }
            patches++;
        }
        MakeRings(open);
        Settle();
    }

    private void MakeRings(List<(int A, int B, int Face)> open)
    {
        // Within a shell, over shared places.
        var at = new Dictionary<(int Shell, int Place), SurfaceRing>();
        var into = new Dictionary<SurfaceRing, SurfaceRing>(ReferenceEqualityComparer.Instance);
        SurfaceRing Last(SurfaceRing r)
        {
            while (into.TryGetValue(r, out var next)) r = next;
            return r;
        }
        foreach (var edge in open)
        {
            var s = ShellOf[edge.Face];
            at.TryGetValue((s, edge.A), out var a);
            at.TryGetValue((s, edge.B), out var b);
            a = a == null ? null : Last(a);
            b = b == null ? null : Last(b);
            var ring = a ?? b ?? new SurfaceRing { Shell = s };
            if (b != null && b != ring)
            {
                ring.Edges.AddRange(b.Edges);
                into[b] = ring;
            }
            ring.Edges.Add(edge);
            at[(s, edge.A)] = at[(s, edge.B)] = ring;
        }
        foreach (var ring in at.Values.Select(Last).Distinct(ReferenceEqualityComparer.Instance).Cast<SurfaceRing>().OrderBy(r => r.Shell).ThenBy(r => r.Edges.Min(e => e.Face)))
        {
            ring.Index = Rings.Count;
            ring.Points = [.. ring.Edges.SelectMany(e => new[] { e.A, e.B }).Distinct().Select(p => At[p])];
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in ring.Points) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            ring.At = (lo + hi) / 2;
            ring.Size = hi - lo;
            ring.Radius = ring.Points.Max(p => Vector3.Distance(p, ring.At));
            ring.Length = ring.Edges.Sum(e => Vector3.Distance(At[e.A], At[e.B]));
            Rings.Add(ring);
            Shells[ring.Shell].Rings.Add(ring);
        }
    }

    // A closed shell encloses what its faces look away from: that says which way is out. One with a hole,
    // measured to the hole's middle, only leans: a block with an open back one way, a niche the other.
    private const double Clear = 0.01;

    private void Settle()
    {
        foreach (var shell in Shells)
        {
            var origin = shell.Closed ? Centre[shell.Faces[0]] : shell.Rings.SelectMany(r => r.Points).Aggregate(Vector3.Zero, (a, p) => a + p) / shell.Rings.Sum(r => r.Points.Length);
            foreach (var f in shell.Faces)
            {
                var face = File.Faces[f];
                var v = 0d;
                for (var k = 1; k + 1 < face.Length; k++)
                    v += Vector3.Dot(File.Positions[face[0]] - origin, Vector3.Cross(File.Positions[face[k]] - origin, File.Positions[face[k + 1]] - origin)) / 6;
                shell.Volume += Parity[f] ? -v : v;
            }
            // A sheet closed on its own back has none to speak of.
            var size = shell.Faces.Sum(f => (double)Area[f]);
            if (shell.Twisted || Math.Abs(shell.Volume) <= (shell.Closed ? 1e-4 : Clear) * Math.Pow(size, 1.5)) continue;
            if (shell.Closed) shell.Flip = shell.Volume > 0;
            else shell.Lean = shell.Volume > 0;
        }
    }

    // Does what its faces look at not balance out: a sheet, not something round with a hole in it.
    public bool IsSheet(int shell)
    {
        var sum = Vector3.Zero;
        var area = 0f;
        foreach (var f in Shells[shell].Faces)
        {
            sum += Normal[f] * Area[f] * (Parity[f] ? -1 : 1);
            area += Area[f];
        }
        return sum.Length() > SheetShare * area;
    }

    private const float SheetShare = 0.7f;

    // Is this face turned the wrong way (null: an open shell nothing has looked at yet)?
    public bool? Turned(int face) => ShellOf[face] < 0 || Paired[face] || Shells[ShellOf[face]].Twisted ? false : Shells[ShellOf[face]].Flip is { } flip ? Parity[face] == flip : null;

    // Can the inside of this face be seen from outside at all: not when its shell is closed and all wound outward.
    public bool ShowsBack(int face) => ShellOf[face] is var s and >= 0 && !Paired[face] && !(Shells[s] is { Closed: true, Wound: false, Flip: true });

    public string Colour(SurfaceRing ring) => ring.Edges.GroupBy(e => Gradient[e.Face]).MaxBy(g => g.Count())!.Key;

    public static string P(Vector3 p) => FormattableString.Invariant($"({p.X:0.###} {p.Y:0.###} {p.Z:0.###})");
}
