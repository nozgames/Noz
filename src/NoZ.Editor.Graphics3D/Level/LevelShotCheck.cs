//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a shot stops and nothing is drawn (`level shots`, docs/LevelFormat.md): a level's shot
//  geometry against its drawn surfaces, as samples along an axis or through a camera. Advice, not
//  a verdict: a recessed fireplace or an arched top can be meant.
//
//  The geometry is the import's: LevelAssembly's world nodes. A drawn part that stops shots is its
//  own shot surface, so it can't differ from what is drawn; the solids looked at are the
//  shot-only parts (`role=shot`), each connected piece of one by itself. What the game adds at run
//  time (entities' boxes) isn't in it. Both sides of a triangle are drawn and stop shots, as in
//  the game.
//
//    gap       the shot stops, and over the solid's whole depth there (and Reach to either side)
//              nothing is drawn
//    inset     something is drawn, but Inset or more behind where the shot stops
//    passes    (camera only) something is drawn, and a shot flies through it
//
//  Along an axis a solid is projected alone and every sample is a shot arriving in the open: one
//  that starts inside another solid or under a floor, or with less than Clear of open space before it, is left out.
//  A solid seen from where the level has nothing behind the viewer either (the back of an outer
//  wall), or with nothing under the shot, is marked `outside` and comes last. Through a camera only what the eye meets first counts.
//
//  A fault is reported as its largest rectangle with both sides of MinSize or more: strips along a
//  bevel are narrower than that and only add to the solid's area.
//
//  On a walk (Walk) the eye stands all over the walkable floor and looks down and around, and the
//  collision says which drawn surfaces count: a floor or wall that holds a player and is drawn must
//  stop the shot there. A banner in the air or a tuft of grass has no collision of its own, so what
//  is drawn to be shot through stays out of the list. `air` there is a shot that stops with nothing
//  drawn near.
//
//  Holes looks the other way: from the walkable floor, standing and in a jump, a look that goes out through
//  the last solid there is (the room's wall, its floor) and meets nothing drawn up to its far side sees the
//  sky and the hills through a wall. So does a level or falling look of one who stands
//  and meets no solid at all. Over the top of a wall is no hole. (ch1_cloister_grey without its north wall, 2026-12-24.)
//
//  A wide view has few samples on what is far off, and a strip a little too narrow can read as a gap
//  (a cell more on each side). Recheck looks again from the same eye with the gap in the middle of a
//  narrow picture, and tells that gap from others of the same solid by where it is.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum ShotFault
{
    Gap,
    Inset,
    Passes,
    Air,        // on a walk only
}

// A place where the look leaves the room and a wall or a floor belongs (Holes). Part: the solid nothing is
// drawn on ("" where there is no solid either). At: the point of it nearest its middle, Eye: seen from there,
// Min and Max: how far it reaches, Area: at least this much of it (as ShotWalkFinding's).
public readonly record struct HoleFinding(string Part, int Rays, float Area, Vector3 At, Vector3 Eye, Vector3 Min, Vector3 Max);

// A walk's fault on one drawn part (Air: one shot surface): Rays: how many met it, Area: at least
// this much of it (cells of WalkCell their hits lie in), At: the hit nearest their middle, Eye: where
// that shot came from, Depth: how far past it the shots fly (Air: before what is drawn they stop), at
// least (infinite: all to nothing).
public readonly record struct ShotWalkFinding(ShotFault Fault, string Part, int Rays, float Area, float Depth, Vector3 At, Vector3 Eye, Vector3 Min, Vector3 Max);

// At: where the shot stops (passes: the drawn surface) in the rectangle's middle. Depth: how far behind it
// something is drawn, at least, over the rectangle (passes: how far the shot flies on; infinite: to
// nothing). Area: all of the solid's samples with the fault.
public readonly record struct ShotFinding(ShotFault Fault, string Solid, string From, float Width, float Height, float Depth, float Area, Vector3 At, bool Outside)
{
    // The world box of the rectangle's samples, a sample's size larger all round.
    public Vector3 Min { get; init; }
    public Vector3 Max { get; init; }

    public bool Holds(Vector3 p) => Vector3.Min(Min, p) == Min && Vector3.Max(Max, p) == Max;
    public bool Meets(in ShotFinding other) => Vector3.Min(Min, other.Max) == Min && Vector3.Max(Max, other.Min) == Max;
}

// A gap looked at again. Now: the same solid's largest gap where it was; null: none there. Inset: gone,
// but something is drawn behind it there. Others: the picture's other gaps, the same solid's elsewhere too.
public sealed record ShotRecheck(ShotFinding? Now, ShotFinding? Inset, IReadOnlyList<ShotFinding> Others);

public sealed class ShotCheckSettings
{
    public float Step = 0.05f;          // between samples along an axis
    public float MinSize = 0.15f;       // the shortest side of a rectangle worth a line
    public float Inset = 0.25f;
    public float Reach = 0.05f;         // a surface this near the solid still covers it
    public float Clear = 0.5f;
    public Vector3 Min = new(float.NegativeInfinity);   // only where the shot stops in this box
    public Vector3 Max = new(float.PositiveInfinity);
}

public sealed class LevelShotCheck
{
    public const int MaxSamples = 4_000_000;    // a solid from one side
    private const float Skin = 0.001f;

    private sealed class Solid
    {
        public required string Name;        // <part>@<placement>
        public required MeshRayTree Tree;
        public Vector3 Min, Max;
    }

    private readonly List<Solid> _solids = [];
    private readonly List<string> _shotNames = [];      // by the shot tree's face
    private readonly List<string> _drawnNames = [];
    private readonly MeshRayTree _shot;
    private readonly MeshRayTree _drawn;
    private readonly MeshRayTree _collision;            // what holds a player: `solid`
    private readonly List<string> _collisionNames = [];

    public int SolidCount => _solids.Count;
    public int ShotTriangles => _shot.TriangleCount;
    public int DrawnTriangles => _drawn.TriangleCount;

    // nodes: LevelAssembly's; drawn: what else is drawn, in world space (placed entities).
    public LevelShotCheck(IReadOnlyList<ImportedSceneNode> nodes, IEnumerable<(string Name, Vector3[] Positions, uint[] Indices)>? drawn = null)
    {
        var shot = new Triangles();
        var seen = new Triangles();
        var solids = new Triangles();
        foreach (var node in nodes)
        {
            if (node.Vertices == null || node.Indices is not { Length: > 0 }) continue;
            var positions = node.Vertices.Select(v => v.Position).ToArray();
            if (node.Extras.TryGetValue("noz_collision", out var kind))
            {
                if (LevelBuilder.ParseCollisionKind(kind, node.Name) == LevelCollisionKind.Solid) Append(solids, _collisionNames, node.Name, positions, node.Indices);
                continue;
            }
            var standIn = node.Extras.ContainsKey("noz_shot");
            if (!standIn) Append(seen, _drawnNames, node.Name, positions, node.Indices);
            if (!standIn && LevelBuilder.StopsNoShots(node.Name, node.Extras)) continue;
            // As the import writes it: welded, without the triangles too small to matter.
            var mesh = new LevelShotMesh();
            mesh.Add(positions, node.Indices);
            if (!standIn)
            {
                Append(shot, _shotNames, node.Name, mesh.Positions, mesh.Indices);
                continue;
            }
            foreach (var piece in Pieces(mesh))
            {
                var part = new Triangles();
                foreach (var corner in piece) part.Add(mesh.Positions[(int)corner]);
                var solid = new Solid { Name = node.Name, Tree = part.Tree() };
                (solid.Min, solid.Max) = part.Bounds();
                _solids.Add(solid);
                Append(shot, _shotNames, node.Name, mesh.Positions, piece);
            }
        }
        foreach (var (name, positions, indices) in drawn ?? [])
            Append(seen, _drawnNames, name, positions, indices);
        _shot = shot.Tree();
        _drawn = seen.Tree();
        _collision = solids.Tree();
    }

    private sealed class Triangles
    {
        private readonly List<Vector3> _corners = [];

        public void Add(Vector3 corner) => _corners.Add(corner);
        public int Count => _corners.Count / 3;
        public MeshRayTree Tree() => new(_corners, Enumerable.Range(0, _corners.Count).ToArray(), Enumerable.Range(0, Count).ToArray());
        public (Vector3 Min, Vector3 Max) Bounds() => (_corners.Aggregate(Vector3.Min), _corners.Aggregate(Vector3.Max));
    }

    private static void Append(Triangles to, List<string> names, string name, IReadOnlyList<Vector3> positions, IReadOnlyList<uint> indices)
    {
        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            for (var k = 0; k < 3; k++) to.Add(positions[(int)indices[i + k]]);
            names.Add(name);
        }
    }

    // The triangles of each connected piece, in their first corner's order.
    private static IEnumerable<List<uint>> Pieces(LevelShotMesh mesh)
    {
        var parent = Enumerable.Range(0, mesh.Positions.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        for (var i = 0; i < mesh.Indices.Count; i++)
            parent[Root((int)mesh.Indices[i])] = Root((int)mesh.Indices[i - i % 3]);
        var pieces = new Dictionary<int, List<uint>>();
        for (var i = 0; i < mesh.Indices.Count; i++)
        {
            var root = Root((int)mesh.Indices[i - i % 3]);
            if (!pieces.TryGetValue(root, out var piece)) pieces[root] = piece = [];
            piece.Add(mesh.Indices[i]);
        }
        return pieces.Values;
    }

    // `<part>@<placement>` is meant by either name.
    public static bool Named(string solid, string name)
    {
        var at = solid.LastIndexOf('@');
        return at < 0 ? solid == name : solid.AsSpan(0, at).SequenceEqual(name) || solid.AsSpan(at + 1).SequenceEqual(name);
    }

    public bool Has(string name) => _solids.Exists(s => Named(s.Name, name)) || _drawnNames.Exists(n => Named(n, name));

    // ---- along an axis ----

    // Shots flying along `direction` (a unit axis) at each solid that is meant, as
    // findings, gaps first and the largest first.
    public List<ShotFinding> Along(Vector3 direction, string from, ShotCheckSettings settings, Func<string, bool>? meant = null)
    {
        var found = new List<ShotFinding>();
        var axis = MathF.Abs(direction.X) > 0.5f ? 0 : MathF.Abs(direction.Y) > 0.5f ? 1 : 2;
        // Across and up in the picture, so a width is horizontal and a height vertical.
        var up = axis == 1 ? Vector3.UnitZ : Vector3.UnitY;
        var across = axis == 0 ? Vector3.UnitZ : Vector3.UnitX;
        foreach (var solid in _solids)
        {
            if (meant != null && !meant(solid.Name)) continue;
            var size = solid.Max - solid.Min;
            var step = settings.Step;
            var w = Cells(Vector3.Dot(size, across), step);
            var h = Cells(Vector3.Dot(size, up), step);
            while ((long)w * h > MaxSamples)
            {
                step *= 2f;
                w = Cells(Vector3.Dot(size, across), step);
                h = Cells(Vector3.Dot(size, up), step);
            }
            // The samples cover the solid's bounds, centred on them.
            var middle = (solid.Min + solid.Max) * 0.5f;
            var depth = MathF.Abs(Vector3.Dot(size, direction)) + 2f;
            var corner = middle - direction * (depth * 0.5f) - across * ((w - 1) * 0.5f * step) - up * ((h - 1) * 0.5f * step);
            var samples = new Sample[w * h];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    samples[y * w + x] = Judge(solid, corner + across * (x * step) + up * (y * step), direction, depth, axis != 1, settings);
            foreach (var fault in new[] { ShotFault.Gap, ShotFault.Inset })
                foreach (var outside in new[] { false, true })
                    Report(found, samples, w, h, (_, _, cells) => cells * step, fault, outside, solid.Name, from, step * step, settings);
        }
        return Sorted(found);
    }

    private static int Cells(float size, float step) => Math.Max(1, (int)MathF.Ceiling(size / step - 0.001f));

    private struct Sample
    {
        public bool Faulty;
        public bool Outside;
        public ShotFault Fault;
        public float Depth;
        public Vector3 At;
        public int Name;        // through a camera: the shot or drawn face it belongs to
    }

    private Sample Judge(Solid solid, Vector3 origin, Vector3 direction, float depth, bool level, ShotCheckSettings settings)
    {
        if (!solid.Tree.Raycast(origin, direction, depth, out var enter, out _)) return default;
        var at = origin + direction * enter;
        if (!Within(at, settings)) return default;
        // The far side, met from behind.
        var thickness = solid.Tree.Raycast(origin + direction * depth, -direction, depth, out var rest, out _) ? depth - rest - enter : 0f;
        var sample = Behind(at, direction, thickness, settings);
        if (!sample.Faulty) return default;
        // Into the open: a back face met first means the shot would have started in a solid.
        var back = at - direction * Skin;
        var shot = _shot.Raycast(back, -direction, float.MaxValue, out var open, out _, out var front);
        if (shot && (!front || open < settings.Clear)) return default;
        // Drawn just before the solid, or all round it: the shot goes into a surface in plain sight.
        var drawn = _drawn.Raycast(back, -direction, float.MaxValue, out var before, out _, out var facing);
        if (drawn && (!facing || before < settings.Clear)) return default;
        // Against another solid or under a floor: what is above is met from inside. Each solid by
        // itself, since the look back ends on either's face where two beyond it touch.
        foreach (var other in _solids)
            if (Vector3.Min(other.Min, back) == other.Min && Vector3.Max(other.Max, back) == other.Max && Buried(other.Tree, back)) return default;
        if (!level) return sample;
        if (Buried(_shot, back) || Buried(_drawn, back)) return default;
        sample.Outside = !shot && !drawn ||
            !_shot.Raycast(back, -Vector3.UnitY, float.MaxValue, out _, out _) && !_drawn.Raycast(back, -Vector3.UnitY, float.MaxValue, out _, out _);
        return sample;
    }

    private static bool Buried(MeshRayTree tree, Vector3 point) =>
        tree.Raycast(point, Vector3.UnitY, float.MaxValue, out _, out _, out var front) && !front;

    private Sample Behind(Vector3 at, Vector3 direction, float thickness, ShotCheckSettings settings)
    {
        var hit = _drawn.Raycast(at - direction * settings.Reach, direction, thickness + 2f * settings.Reach, out var inset, out _);
        inset -= settings.Reach;
        if (hit && inset < settings.Inset) return default;
        return new Sample { Faulty = true, Fault = hit ? ShotFault.Inset : ShotFault.Gap, Depth = hit ? inset : float.PositiveInfinity, At = at };
    }

    private static bool Within(Vector3 p, ShotCheckSettings s) =>
        p.X >= s.Min.X && p.Y >= s.Min.Y && p.Z >= s.Min.Z && p.X <= s.Max.X && p.Y <= s.Max.Y && p.Z <= s.Max.Z;

    // ---- through a camera ----

    // What an eye meets: forward and up unit vectors, fieldOfView the vertical angle in radians, a 16:9
    // picture `rows` samples high.
    public List<ShotFinding> Through(Vector3 eye, Vector3 forward, Vector3 up, float fieldOfView, string from, ShotCheckSettings settings,
        Func<string, bool>? meant = null, int rows = 270)
    {
        var look = Look(eye, forward, up, fieldOfView, settings, meant, rows);
        var found = new List<ShotFinding>();
        foreach (var name in look.Names.Keys)
        {
            var one = Alone(look, name);
            foreach (var fault in Enum.GetValues<ShotFault>())
                Report(found, look, one, fault, from, settings);
        }
        return Sorted(found);
    }

    public List<ShotFinding> Through(in LevelReviewCamera camera, ShotCheckSettings settings, Func<string, bool>? meant = null) =>
        Through(camera.Eye, camera.Forward, Up(camera), camera.FieldOfView * MathF.PI / 180f, camera.Name, settings, meant);

    private static Vector3 Up(in LevelReviewCamera camera) => MathF.Abs(camera.Forward.Y) > 0.9999f ? Vector3.UnitZ : Vector3.UnitY;

    // `gap` (found through the same eye) once more through `close`, which has it in the middle. What is
    // there now is the same gap when it is on the same solid and in the same place: it covers the point in
    // the middle of the picture, or its own middle is in the box the gap had. The solid's largest gap
    // counts too when it only reaches into that box: in doubt it is still there.
    public ShotRecheck Recheck(ShotFinding gap, in LevelReviewCamera close, ShotCheckSettings settings, Func<string, bool>? meant = null)
    {
        var look = Look(close.Eye, close.Forward, Up(close), close.FieldOfView * MathF.PI / 180f, settings, meant, 270);
        ShotFinding? now = null, inset = null;
        var from = close.Name;
        var others = new List<ShotFinding>();
        foreach (var name in look.Names.Keys)
        {
            var one = Alone(look, name);
            ShotFinding? Largest(ShotFault fault, ShotFinding? at)
            {
                var found = new List<ShotFinding>(1);
                Report(found, look, one, fault, from, settings, at);
                return found.Count > 0 ? found[0] : null;
            }
            if (name == gap.Solid)
            {
                now = Largest(ShotFault.Gap, gap);
                if (now == null && Largest(ShotFault.Gap, null) is { } near && near.Meets(gap)) now = near;
                if (now == null) inset = Largest(ShotFault.Inset, gap);
            }
            if (Largest(ShotFault.Gap, null) is { } other && !(name == gap.Solid && now is { } same && other.Meets(same)))
                others.Add(other);
        }
        return new ShotRecheck(now, inset, Sorted(others));
    }

    private sealed record Picture(Vector3 Eye, Vector3 Forward, float Cell, int Columns, int Rows, Sample[] Samples, Dictionary<string, int> Names);

    private Picture Look(Vector3 eye, Vector3 forward, Vector3 up, float fieldOfView, ShotCheckSettings settings, Func<string, bool>? meant, int rows)
    {
        var right = Vector3.Normalize(Vector3.Cross(forward, up));
        up = Vector3.Cross(right, forward);
        var columns = rows * 16 / 9;
        var cell = 2f * MathF.Tan(fieldOfView * 0.5f) / rows;       // at 1 m
        var samples = new Sample[rows * columns];
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < columns; x++)
            {
                var ray = Vector3.Normalize(forward + right * ((x - (columns - 1) * 0.5f) * cell) + up * ((y - (rows - 1) * 0.5f) * cell));
                var shot = _shot.Raycast(eye, ray, float.MaxValue, out var stops, out var stopFace);
                var drawn = _drawn.Raycast(eye, ray, float.MaxValue, out var seen, out var seenFace);
                var sample = default(Sample);
                string? name = null;
                if (drawn && (!shot || stops - seen >= settings.Inset))
                {
                    sample = new Sample { Faulty = true, Fault = ShotFault.Passes, At = eye + ray * seen, Depth = shot ? stops - seen : float.PositiveInfinity };
                    name = _drawnNames[seenFace];
                }
                else if (shot && (!drawn || seen - stops >= settings.Inset))
                {
                    name = _shotNames[stopFace];
                    sample = Behind(eye + ray * stops, ray, Thickness(eye, ray, stops, name), settings);
                }
                if (!sample.Faulty || !Within(sample.At, settings) || meant != null && !meant(name!)) continue;
                if (!names.TryGetValue(name!, out sample.Name)) names[name!] = sample.Name = names.Count;
                samples[y * columns + x] = sample;
            }
        return new Picture(eye, forward, cell, columns, rows, samples, names);
    }

    // One solid's samples in a picture. Distance: theirs along the view, on average.
    private sealed record Part(string Name, Sample[] Samples, float Distance);

    private static Part Alone(Picture look, string name)
    {
        var (samples, id) = (look.Samples, look.Names[name]);
        var one = new Sample[samples.Length];
        var distance = 0f;
        var count = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            if (!samples[i].Faulty || samples[i].Name != id) continue;
            one[i] = samples[i];
            distance += Vector3.Dot(one[i].At - look.Eye, look.Forward);
            count++;
        }
        return new Part(name, one, distance / count);
    }

    // `at`: only where that one was.
    private static void Report(List<ShotFinding> found, Picture look, Part part, ShotFault fault, string from, ShotCheckSettings settings, ShotFinding? at = null)
    {
        var (one, w, h) = (part.Samples, look.Columns, look.Rows);
        Func<int, int, int, int, bool>? there = null;
        if (at is { } was)
        {
            var (mx, my) = ((w - 1) / 2, (h - 1) / 2);
            var middle = one[my * w + mx] is { Faulty: true } m && m.Fault == fault && was.Holds(m.At);
            there = (left, top, width, height) =>
                was.Holds(one[(top + (height - 1) / 2) * w + left + (width - 1) / 2].At) ||
                middle && mx >= left && mx < left + width && my >= top && my < top + height;
        }
        Report(found, one, w, h, (x, y, cells) => cells * look.Cell * Vector3.Dot(one[y * w + x].At - look.Eye, look.Forward),
            fault, false, part.Name, from, look.Cell * look.Cell * part.Distance * part.Distance, settings, there);
    }

    // From where the shot stops to the far side of the solid it stops on.
    private float Thickness(Vector3 eye, Vector3 ray, float stops, string name)
    {
        foreach (var solid in _solids)
        {
            if (solid.Name != name || !solid.Tree.Raycast(eye, ray, stops + Skin, out var at, out _) || at < stops - Skin) continue;
            var past = stops + Vector3.Distance(solid.Min, solid.Max) + 1f;
            return solid.Tree.Raycast(eye + ray * past, -ray, past - stops, out var rest, out _) ? past - rest - stops : 0f;
        }
        return 0f;
    }

    // ---- on a walk ----

    public const float WalkCell = 0.25f;
    private const float WalkRange = 40f;
    private const int WalkYaws = 16;
    private const int WalkRays = 3;         // fewer slipped past an edge
    private static readonly float[] WalkPitches = [-90f, -65f, -45f, -30f, -15f, 0f, 15f];

    private sealed class Met
    {
        public readonly List<(Vector3 At, Vector3 Eye)> Hits = [];
        public float Depth = float.PositiveInfinity;
    }

    // Shots from an eye `eyeHeight` above each of `feet`, straight down and all round. Largest first.
    public List<ShotWalkFinding> Walk(IReadOnlyList<Vector3> feet, float eyeHeight, ShotCheckSettings settings, Func<string, bool>? meant = null)
    {
        var met = new Dictionary<(ShotFault, string), Met>();
        foreach (var p in feet)
        {
            var eye = p + Vector3.UnitY * eyeHeight;
            for (var i = 0; i < WalkPitches.Length; i++)
                for (var k = 0; k < (i == 0 ? 1 : WalkYaws); k++)
                {
                    var (sin, cos) = MathF.SinCos(WalkPitches[i] * MathF.PI / 180f);
                    // Every other ring half a step round.
                    var (x, z) = MathF.SinCos((k + (i & 1) * 0.5f) * MathF.Tau / WalkYaws);
                    var ray = i == 0 ? -Vector3.UnitY : new Vector3(x * cos, sin, z * cos);
                    if (Meet(eye, ray, settings) is not { } fault || !Within(fault.At, settings) || meant != null && !meant(fault.Part)) continue;
                    var key = (fault.Fault, fault.Part);
                    if (!met.TryGetValue(key, out var one)) met[key] = one = new Met();
                    one.Hits.Add((fault.At, eye));
                    one.Depth = MathF.Min(one.Depth, fault.Depth);
                }
        }
        var found = new List<ShotWalkFinding>();
        foreach (var ((fault, part), one) in met)
        {
            if (one.Hits.Count < WalkRays) continue;
            var middle = one.Hits.Aggregate(Vector3.Zero, (sum, h) => sum + h.At) / one.Hits.Count;
            var nearest = one.Hits.MinBy(h => Vector3.DistanceSquared(h.At, middle));
            var cells = one.Hits.Select(h => Vector3.Round(h.At / WalkCell)).Distinct().Count();
            found.Add(new ShotWalkFinding(fault, part, one.Hits.Count, cells * WalkCell * WalkCell, one.Depth, nearest.At, nearest.Eye,
                one.Hits.Select(h => h.At).Aggregate(Vector3.Min), one.Hits.Select(h => h.At).Aggregate(Vector3.Max)));
        }
        return [.. found.OrderBy(f => f.Fault == ShotFault.Air).ThenByDescending(f => f.Area).ThenBy(f => f.Part, StringComparer.Ordinal)];
    }

    // Distances to a surface are square to it, so a glancing shot is judged as a straight one.
    private (ShotFault Fault, string Part, Vector3 At, float Depth)? Meet(Vector3 eye, Vector3 ray, ShotCheckSettings settings)
    {
        var shot = _shot.Raycast(eye, ray, WalkRange, out var stops, out var stopFace);
        if (_collision.Raycast(eye, ray, WalkRange, out var holds, out _, out var front) && front)
        {
            var reach = settings.Inset / MathF.Max(Slant(_collision, eye, ray, holds), 0.1f);
            if (shot && stops <= holds + reach)
                goto stopped;
            // The drawn surface nearest the collision, before it or behind: the floor, not a line painted on it.
            var at = eye + ray * holds;
            var behind = _drawn.Raycast(at - ray * Skin, ray, reach, out var past, out var pastFace);
            var before = _drawn.Raycast(at + ray * Skin, -ray, MathF.Min(reach, holds), out var ahead, out var shortFace);
            if (behind || before)
            {
                var nearer = before && (!behind || ahead < past);
                var seen = nearer ? holds + Skin - ahead : holds - Skin + past;
                return (ShotFault.Passes, _drawnNames[nearer ? shortFace : pastFace], eye + ray * seen, shot ? stops - seen : float.PositiveInfinity);
            }
        }
    stopped:
        if (!shot) return null;
        var near = settings.Inset / MathF.Max(Slant(_shot, eye, ray, stops), 0.1f);
        var back = MathF.Max(0f, stops - near);
        if (_drawn.Raycast(eye + ray * back, ray, stops + near - back, out _, out _)) return null;
        return (ShotFault.Air, _shotNames[stopFace], eye + ray * stops,
            _drawn.Raycast(eye + ray * stops, ray, WalkRange, out var on, out _) ? on : float.PositiveInfinity);
    }

    // ---- holes ----

    private const int HoleYaws = 64;
    private static readonly float[] HolePitches = [-60f, -45f, -32f, -22f, -15f, -10f, -6f, -3f, 0f, 3f, 6f, 10f, 15f, 22f, 32f];
    private static readonly float[] HoleRises = [0f, 1.3f, 2.5f];      // standing, in a jump, in the double jump
    private const float HoleCell = 0.5f;                               // hits this near each other are one hole

    // Where a look from the walkable floor leaves the room through a wall that isn't drawn, largest first.
    public List<HoleFinding> Holes(IReadOnlyList<Vector3> feet, float eyeHeight, ShotCheckSettings settings, Func<string, bool>? meant = null)
    {
        var hits = new List<(string Part, Vector3 At, Vector3 Eye)>[feet.Count];
        Parallel.For(0, feet.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, n =>
        {
            var mine = hits[n] = [];
            foreach (var rise in HoleRises)
            {
                var eye = feet[n] + Vector3.UnitY * (eyeHeight + rise);
                if (rise > 0f && _collision.Raycast(feet[n] + Vector3.UnitY * eyeHeight, Vector3.UnitY, rise + 0.2f, out _, out _)) break;
                for (var i = 0; i < HolePitches.Length; i++)
                    for (var k = 0; k < HoleYaws; k++)
                    {
                        var (sin, cos) = MathF.SinCos(HolePitches[i] * MathF.PI / 180f);
                        var (x, z) = MathF.SinCos((k + (i & 1) * 0.5f) * MathF.Tau / HoleYaws);
                        if (Leaves(eye, new Vector3(x * cos, sin, z * cos), settings) is { } hole && (hole.Part != "" || rise == 0f) && Within(hole.At, settings) && (meant == null || meant(hole.Part)))
                            mine.Add((hole.Part, hole.At, eye));
                    }
            }
        });
        var cells = hits.SelectMany(h => h).GroupBy(h => (h.Part, Cell: Vector3.Round(h.At / HoleCell))).ToDictionary(g => g.Key, g => g.ToList());
        var found = new List<HoleFinding>();
        while (cells.Count > 0)
        {
            var first = cells.Keys.First();
            var queue = new Queue<(string Part, Vector3 Cell)>([first]);
            var all = new List<(string Part, Vector3 At, Vector3 Eye)>(cells[first]);
            cells.Remove(first);
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                for (var d = 0; d < 27; d++)
                {
                    var next = (at.Part, at.Cell + new Vector3(d % 3 - 1, d / 3 % 3 - 1, d / 9 - 1));
                    if (!cells.Remove(next, out var more)) continue;
                    all.AddRange(more);
                    queue.Enqueue(next);
                }
            }
            if (all.Count < WalkRays) continue;
            var middle = all.Aggregate(Vector3.Zero, (sum, h) => sum + h.At) / all.Count;
            var nearest = all.MinBy(h => Vector3.DistanceSquared(h.At, middle));
            var area = all.Select(h => Vector3.Round(h.At / WalkCell)).Distinct().Count() * WalkCell * WalkCell;
            found.Add(new HoleFinding(first.Part, all.Count, area, nearest.At, nearest.Eye, all.Select(h => h.At).Aggregate(Vector3.Min), all.Select(h => h.At).Aggregate(Vector3.Max)));
        }
        return [.. found.OrderByDescending(f => f.Area).ThenBy(f => f.Part, StringComparer.Ordinal)];
    }

    // Where the look goes into the last solid on its way, if nothing is drawn before it comes out of it.
    private (string Part, Vector3 At)? Leaves(Vector3 eye, Vector3 ray, ShotCheckSettings settings)
    {
        const float Far = 200f;
        float into = -1f, last = 0f;
        var face = -1;
        // The faces lie in order; a wall's two faces at one place (solids that touch) are stepped over by a skin.
        for (var from = 0f; from < Far && _collision.Raycast(eye + ray * from, ray, Far - from, out var on, out var hit, out var front); from = last + Skin)
        {
            last = from + on;
            if (front || into < 0f) (into, face) = (last, hit);
        }
        if (into < 0f)
        {
            if (ray.Y > 0f || _drawn.Raycast(eye, ray, Far, out _, out _)) return null;
            return ("", eye + ray * WalkRange);
        }
        if (_drawn.Raycast(eye, ray, last + settings.Inset, out _, out _)) return null;
        // Past a piece of cover and over the wall: there is floor under where it comes out.
        if (_collision.Raycast(eye + ray * (last + settings.Inset), -Vector3.UnitY, WalkRange, out _, out _)) return null;
        return (_collisionNames[face], eye + ray * into);
    }

    // The cosine between a ray and the surface it meets at `distance`, from two more rays beside it.
    private static float Slant(MeshRayTree tree, Vector3 eye, Vector3 ray, float distance)
    {
        const float Beside = 0.002f;
        var right = Vector3.Normalize(Vector3.Cross(ray, MathF.Abs(ray.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
        var up = Vector3.Cross(right, ray);
        if (!tree.Raycast(eye + right * Beside, ray, distance * 2f, out var a, out _) || !tree.Raycast(eye + up * Beside, ray, distance * 2f, out var b, out _)) return 1f;
        var (x, y) = ((a - distance) / Beside, (b - distance) / Beside);
        return 1f / MathF.Sqrt(1f + x * x + y * y);
    }

    // ---- findings ----

    public static List<ShotFinding> Sorted(List<ShotFinding> found)
    {
        found.Sort((a, b) => a.Outside != b.Outside ? a.Outside.CompareTo(b.Outside)
            : a.Fault != b.Fault ? a.Fault.CompareTo(b.Fault) : (b.Width * b.Height).CompareTo(a.Width * a.Height));
        return found;
    }

    // The largest rectangle of one fault with both sides at least MinSize, if there is one.
    // metres: a number of cells as a length where the rectangle's middle is. there: which rectangles
    // count (left, top, width, height in cells).
    private static void Report(List<ShotFinding> found, Sample[] samples, int w, int h, Func<int, int, int, float> metres,
        ShotFault fault, bool outside, string solid, string from, float area, ShotCheckSettings settings,
        Func<int, int, int, int, bool>? there = null)
    {
        bool Has(int x, int y) => samples[y * w + x] is { Faulty: true } s && s.Fault == fault && s.Outside == outside;
        var best = 0f;
        var (bx, by, bw, bh) = (0, 0, 0, 0);
        var heights = new int[w + 1];
        var starts = new Stack<(int X, int Height)>();
        var count = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var has = Has(x, y);
                heights[x] = has ? heights[x] + 1 : 0;
                if (has) count++;
            }
            // Every rectangle that can't grow and ends on this row (heights[w] is 0: the row's end).
            for (var x = 0; x <= w; x++)
            {
                var start = x;
                while (starts.Count > 0 && starts.Peek().Height >= heights[x])
                {
                    var (left, height) = starts.Pop();
                    start = left;
                    if (height == 0 || height == heights[x]) continue;
                    var (cx, cy) = ((left + x - 1) / 2, y - height / 2);
                    var (width, tall) = (metres(cx, cy, x - left), metres(cx, cy, height));
                    if (MathF.Min(width, tall) < settings.MinSize - 1e-4f || width * tall <= best) continue;
                    if (there != null && !there(left, y - height + 1, x - left, height)) continue;
                    best = width * tall;
                    (bx, by, bw, bh) = (left, y - height + 1, x - left, height);
                }
                starts.Push((start, heights[x]));
            }
            starts.Clear();
        }
        if (best == 0f) return;
        var depth = float.PositiveInfinity;
        var (min, max) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
        for (var y = by; y < by + bh; y++)
            for (var x = bx; x < bx + bw; x++)
            {
                depth = MathF.Min(depth, samples[y * w + x].Depth);
                min = Vector3.Min(min, samples[y * w + x].At);
                max = Vector3.Max(max, samples[y * w + x].At);
            }
        var (mx, my) = (bx + (bw - 1) / 2, by + (bh - 1) / 2);
        found.Add(new ShotFinding(fault, solid, from, metres(mx, my, bw), metres(mx, my, bh), depth, count * area, samples[my * w + mx].At, outside)
            { Min = min - new Vector3(metres(mx, my, 1)), Max = max + new Vector3(metres(mx, my, 1)) });
    }
}
