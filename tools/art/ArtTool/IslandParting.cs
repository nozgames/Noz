//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An island that fell apart. That is no fault while each part is even at rest, none runs further in the clips than the one did
//  there, nothing is open between them, and they are no more than its form has planes. Where the older mesh was told to have it
//  parted (LeakRows: several planes in one), those are the planes that were told, and along their lines.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class IslandChange
{
    public sealed class Parting
    {
        public required int Was;
        public required int[] Are;
        public required float Area, Angle;              // Angle: degrees between the ways its parts look
        public bool Asked;                              // the older mesh was told to have it parted
        public string Wrong = "";                       // why it is a fault, "": it is none
        public bool Fault => Wrong.Length > 0;
    }

    // Parts whose light runs no further than the one island's did in the same place.
    public readonly HashSet<int> NoFurther = [];

    private const float Along = 0.8f;                   // so much of a plane that was told lies in one part

    // were, clips: those looked through of each, null for all it plays.
    internal void Judge(LeakRows old, LeakRows now, string[]? were, string[]? clips)
    {
        if (Parted.Count == 0) return;
        var parts = Parted.SelectMany(p => p.Are).ToArray();
        var then = old.Furthest([.. parts.Select(i => _after.Islands[i].Select(f => _was[f]).Where(f => f >= 0).ToHashSet())], were);
        var runs = now.Furthest([.. parts.Select(i => _after.Islands[i].ToHashSet())], clips);
        var at = 0;                                     // its first part's among all
        foreach (var one in Parted)
        {
            var asked = old.Asked(one.Was);
            one.Asked = asked != null;
            var wrong = new List<string>();

            // Along the lines that were told. None was where only a cut or a border down the middle does it: there the three below say it.
            var to = Later(one);
            if (asked is not { Length: > 0 } && one.Angle >= Shown && Planes(one) is var form && one.Are.Length > form) wrong.Add($"its form has {Steps.Of(form, "planes")}");
            if (asked is { Length: > 0 })
            {
                var planes = asked.GroupBy(a => a.Part).ToArray();
                if (one.Are.Length > planes.Length) wrong.Add($"it was asked for {planes.Length} planes");
                else if (planes.Any(p => Largest(p) < Along)) wrong.Add("it was asked for along other lines");
                float Largest(IEnumerable<(int Face, int Part)> plane)
                {
                    var its = plane.Where(a => to.ContainsKey(a.Face)).GroupBy(a => to[a.Face]).Select(g => g.Sum(a => Area(_before.Mesh, _before.Faces[a.Face]).Length())).ToArray();
                    return its.Length == 0 ? 1f : its.Max() / MathF.Max(its.Sum(), 1e-12f);
                }
            }

            foreach (var part in one.Are) if (now.Rest.Exists(l => l.Island == part)) wrong.Add($"{Name(_after, part)} is not even at rest");

            foreach (var part in one.Are)
            {
                var (its, was) = (runs[at], then[at++]);
                if (!LeakRows.Further(its.Degrees, its.Area, was.Degrees, was.Area)) NoFurther.Add(part);
                else if (its.Degrees > 0f) wrong.Add(FormattableString.Invariant($"the light runs further in {Name(_after, part)}, {its.Degrees:0} degrees over {its.Area * 1e4f:0} cm2 (worst in {its.Clip} frame {its.Frame:0}), where it ran {was.Degrees:0} over {was.Area * 1e4f:0}"));
            }

            foreach (var (part, p) in Open(one, to)) wrong.Add(FormattableString.Invariant($"{Name(_after, part)} has a hole or slit at its border, near:{p.X:0.###},{p.Y:0.###},{p.Z:0.###},0.05"));
            one.Wrong = string.Join("; ", wrong);
        }
    }

    // How many planes the form of its parts has: two that look one way are one, but where they have names of their own.
    private int Planes(Parting one)
    {
        var planes = new List<(string Plane, Vector3 Way)>();
        foreach (var part in one.Are)
        {
            var its = _after.Islands[part];
            var plane = its.Select(f => _after.Faces[f].Plane).GroupBy(p => p).MaxBy(g => g.Count())!.Key;
            var way = MeshIslands.Normal((its.Aggregate(Vector3.Zero, (s, f) => s + Area(_after.Mesh, _after.Faces[f])), its.Sum(f => Area(_after.Mesh, _after.Faces[f]).Length())));
            if (!planes.Exists(p => p.Plane == plane && Leaks.Angle(p.Way, way) < Shown)) planes.Add((plane, way));
        }
        return planes.Count;
    }

    // The part most of each earlier face is in.
    private Dictionary<int, int> Later(Parting one) =>
        Enumerable.Range(0, _was.Length).Where(f => _was[f] >= 0 && _after.Of[f] >= 0 && _before.Of[_was[f]] == one.Was).GroupBy(f => _was[f])
            .ToDictionary(g => g.Key, g => g.GroupBy(f => _after.Of[f]).MaxBy(i => i.Sum(f => Area(_after.Mesh, _after.Faces[f]).Length()))!.Key);

    // Of each part the first open edge where the one island was whole: nothing lies against it, or what does goes with other joints.
    private List<(int Part, Vector3 At)> Open(Parting one, Dictionary<int, int> to)
    {
        var (before, after) = (_before.Mesh, _after.Mesh);
        var lines = _before.Edges.Where(e => e.Value.Count == 2 && e.Value.All(f => _before.Of[f] == one.Was) && to.GetValueOrDefault(e.Value[0], -1) is var a && to.GetValueOrDefault(e.Value[1], -1) is var b && (a != b || a < 0)).Select(e => (A: before.Vertices[e.Key.A], B: before.Vertices[e.Key.B])).ToArray();
        var found = new List<(int, Vector3)>();
        if (lines.Length == 0) return found;
        var rims = _before.Edges.Where(e => e.Value.Count == 1).Select(e => (A: before.Vertices[e.Key.A], B: before.Vertices[e.Key.B])).ToArray();
        var open = _after.Edges.Where(e => e.Value.Count == 1).Select(e => (e.Key.A, e.Key.B, Face: e.Value[0])).ToArray();
        foreach (var part in one.Are)
            foreach (var (a, b, face) in open.Where(e => _after.Of[e.Face] == part))
            {
                var (from, end) = (after.Vertices[a], after.Vertices[b]);
                var (at, near) = ((from + end) * 0.5f, Vector3.Distance(from, end) * 0.4f);
                if (!lines.Any(l => On(at, l.A, l.B, out _) < near) || rims.Any(r => On(at, r.A, r.B, out _) < 1e-3f) || Against(from, a, a) && Against(end, b, b) && Against(at, a, b)) continue;
                found.Add((part, at));
                break;

                bool Against(Vector3 p, int u, int v) => open.Any(o => o.Face != face && On(p, after.Vertices[o.A], after.Vertices[o.B], out var t) < 1e-4f && Alike(u, v, 0.5f, o.A, o.B, t));
            }
        return found;

        bool Alike(int a, int b, float s, int c, int d, float t)
        {
            var off = new Dictionary<string, float>(StringComparer.Ordinal);
            void Add(int v, float share) { foreach (var w in after.WeightsOf(v) ?? []) off[w.Bone] = off.GetValueOrDefault(w.Bone) + w.Weight * share; }
            Add(a, 1f - s); Add(b, s); Add(c, t - 1f); Add(d, -t);
            return off.Values.All(o => MathF.Abs(o) < 0.02f);
        }
    }

    // How far a point is from an edge, and where along it.
    private static float On(Vector3 p, Vector3 a, Vector3 b, out float t)
    {
        t = Math.Clamp(Vector3.Dot(p - a, b - a) / MathF.Max((b - a).LengthSquared(), 1e-12f), 0f, 1f);
        return Vector3.Distance(p, Vector3.Lerp(a, b, t));
    }

    public Vector3 At(Parting one) => _after.Islands[one.Are[0]].Aggregate(Vector3.Zero, (s, f) => s + Choice.Middle(_after.Mesh, _after.Faces[f])) / _after.Islands[one.Are[0]].Length;

    public string Says(Parting one)
    {
        var name = Name(_before, one.Was);
        if (!one.Fault) return $"parted{(one.Asked ? " as asked" : "")}: {name}, now {one.Are.Length} planes, each even";
        return $"fell apart, no longer lit as one: {name}, now {one.Are.Length} islands: {And([.. one.Are.Take(4).Select(i => $"{Name(_after, i)} ({Steps.Of(_after.Islands[i].Length, "faces")})")])}{(one.Wrong.Length > 0 ? $". {(one.Asked ? "It was to be parted, but " : "")}{one.Wrong}" : "")}";
    }
}
