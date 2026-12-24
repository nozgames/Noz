using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Garment;

namespace MeshConvert.AutoRig;

// rig heft: how heavy a body moves, per clip, from the clip alone (README "How heavy it moves").
// Mass from the mesh at its drawn size: the body's volume (voxels inside its surface, each given
// to the dominant bone of the vertex nearest it) at the density of water, each held prop's at its
// own (wood, stone, iron by its name); worn cloth weighs nothing. From that the centre of mass of
// him with what he holds, every frame, and the measures below, each a row: what it found, where,
// and what to change. Judged against other bodies of a game, never as newtons against a real
// animal: a game's timings are the design's.
public sealed class HeftRow
{
    public string Level = "info";               // fail | warn | info
    public string Clip = "", Measure = "", Where = "", Text = "";
    public float Score;                         // for the order: how far past its limit
}

public sealed class HeftClip
{
    public string Clip = "";
    public int Frames;
    public double Fps;
    public Vector3[] Com = [];                  // the centre of mass, drawn metres, model space
    public float[] Push = [];                   // the ground's push over the weight: 1 + a_y / g
    public bool[][] Down = [];                  // per frame: [left, right] standing
    public float[] Outside = [];                // per frame: how far the centre is past what he stands on (m; 0 inside, NaN with nothing down)
    public float? PushRange, DropPct, DropMs, LikeHeight, Froude, CycleS;
    public float? GameCycleS, GameLike;        // the cycle the game plays it at, at his run speed, and the body that pace is for
    public string Lead = "";
}

public sealed class HeftReport
{
    public float Kg, Height, Leg;
    public List<(string Part, float Kg, string Density)> Parts = [];
    public List<HeftRow> Rows = [];
    public List<HeftClip> Clips = [];
    public int Fails => Rows.Count(r => r.Level == "fail");
    public int Warns => Rows.Count(r => r.Level == "warn");
}

public static class HeftLimits
{
    public const float G = 9.81f;
    public const float Water = 1000, Wood = 700, Stone = 2600, Iron = 7800;     // kg/m³
    // A shield is drawn as one thick closed body and is thin boards inside a rim; an axe is mostly
    // haft. As solid iron a shield as tall as its bearer weighs 600 kg, and every step is a fall.
    public const float Planks = 350, Hafted = 2000;
    public const int Voxels = 90;               // cells up the body's height
    // Balance: past what he stands on by more than Margin of the height while nothing pulls him over
    // (his centre's acceleration away from the feet under Pull of what a falling body would have:
    // g times how far past over how high), for HangMs or more.
    public const float Margin = 0.03f, Pull = 0.25f;
    public const int HangMs = 200;
    // What else he stands on: skin of a hand, a knee or a shin on the ground, still (slower than this many
    // heights a second over it). A hand clawing the ground as he runs goes with it and holds nothing here.
    public const float Rests = 0.05f;
    // The push: while a foot is down, under PulledDown the ground would have to pull him; airborne
    // for AirMs or more, over Floats he falls slower than gravity.
    public const float PulledDown = -0.25f, PulledHard = -1f, Floats = 0.5f;
    public const int AirMs = 100;
    // Pace for size: a human of HumanHeight walks a cycle in WalkCycle s, runs one in RunCycle s;
    // the time of a cycle goes with the square root of the size.
    public const float HumanHeight = 1.8f, WalkCycle = 1.1f, RunCycle = 0.7f;
    // A game plays a run at its ground speed over its stride, within these of its authored cadence.
    public const float MinRate = 0.5f, MaxRate = 2.5f;
    // The weight rows (pace, footfall) judge a big body only, Big times a human's height or more:
    // a smaller one may be as quick and light as it likes, and is only shown. A run in the game
    // pacing like a body under Small of his size is light (warn), under Tiny weightless (fail).
    public const float Big = 1.5f, Small = 0.6f, Tiny = 0.4f;
    // The footfall: the hips going down after a foot lands in a walk or run, under Give of the
    // leg's length is light (warn), under Stiff of it no weight comes onto the foot (fail).
    public const float Give = 0.02f, Stiff = 0.01f;
    // Who leads: a strike is a hand or what it holds faster than StrikeSpeed heights a second; its
    // chain's peaks looked for over LeadWindow s before the hand's.
    public const float StrikeSpeed = 1.5f, LeadWindow = 0.7f;
    // The club has mass: from StopFrom of its top speed to under StopTo in one frame, with no
    // contact marker within two frames, is a dead stop; slower than Top of its top speed for
    // TopMs or more in the wind-up's last LeadWindow is a dead top.
    public const float StopFrom = 0.6f, StopTo = 0.15f, Top = 0.05f;
    public const int TopMs = 150;
    // A dead hold: nothing (hips, chest, head, hands) faster than Still heights a second for HoldMs.
    public const float Still = 0.03f;
    public const int HoldMs = 200;
}

public static class HeftScan
{
    // The mass: per lump (a bone's share of the body, or a prop), its bone, kg and rest centre.
    public sealed class Mass
    {
        public int[] Bone = [];
        public float[] Kg = [];
        public Vector3[] Rest = [];
        public float Total;
        public List<(string Part, float Kg, string Density)> Parts = [];
        public Dictionary<string, int> PropLump = [];   // a prop's lump, by its name
    }

    // The characters a mesh is: its own, or for a bare body all that are drawn on it.
    private static List<ProjectCharacter> Drawn(string path, string body) =>
        Project.Current.Of(path) is { } own ? [own] : [.. Project.Current.OnBody(body)];

    public static (float Kg, string Name) Density(string prop)
    {
        var n = prop.ToLowerInvariant();
        if (n.Contains("crystal") || n.Contains("growth") || n.Contains("rock") || n.Contains("stone") || n.Contains("boulder")) return (HeftLimits.Stone, "stone");
        if (n.Contains("shield")) return (HeftLimits.Planks, "planks");
        if (n.Contains("axe")) return (HeftLimits.Hafted, "iron on a haft");
        if (n.Contains("iron") || n.Contains("sword") || n.Contains("blade") || n.Contains("chain")) return (HeftLimits.Iron, "iron");
        return (HeftLimits.Wood, "wood");
    }

    public static Mass Weigh(ThroughScan.Scene scene, float scale)
    {
        var rig = scene.Rig;
        var mesh = rig.Mesh;
        var weld = mesh.Weld;
        var h = mesh.H;
        var cell = h / HeftLimits.Voxels;
        var lumps = new Dictionary<int, (double Kg, Vector3 Sum)>();
        var mass = new Mass();
        var cellKg = (float)Math.Pow(cell * scale, 3);

        // The body: its faces (those a kit leaves out under its items too: still him).
        var bodyTris = Tris(scene.Body.File.Faces, 0, weld);
        var bodyVerts = Enumerable.Range(0, scene.BodyVertices).Select(v => weld[v]).Distinct().ToArray();
        var grid = new VertexGrid(mesh.P, bodyVerts, cell * 4);
        var inside = Inside(mesh.P, bodyTris, cell);
        double bodyKg = 0;
        foreach (var at in inside)
        {
            var v = grid.Nearest(at);
            if (v < 0) continue;
            var bone = rig.Dominant(v);
            if (bone < 0) continue;
            var kg = HeftLimits.Water * cellKg;
            lumps[bone] = lumps.TryGetValue(bone, out var l) ? (l.Kg + kg, l.Sum + at * kg) : (kg, at * kg);
            bodyKg += kg;
        }
        mass.Parts.Add(("body", (float)bodyKg, "water"));
        var bones = new List<int>();
        var kgs = new List<float>();
        var rests = new List<Vector3>();
        foreach (var (bone, l) in lumps)
        {
            bones.Add(bone);
            kgs.Add((float)l.Kg);
            rests.Add(l.Sum / (float)l.Kg);
        }
        // Each prop: its own volume at its density, rigid on its joint (not one drawn only in a
        // stage of the fight: `staged` in art.cfg).
        var drawn = Drawn(scene.Rig.Path, scene.Body.Path);
        foreach (var prop in scene.Props)
        {
            if (drawn.SelectMany(c => c.Staged).Any(u => prop.Name.Contains(u, StringComparison.OrdinalIgnoreCase))) { mass.Parts.Add((prop.Name, 0, "left out: drawn in one stage")); continue; }
            var file = RigFile.Read(prop.Path);
            var tris = Tris(file.Faces, prop.Start, weld);
            var (density, name) = Density(prop.Name);
            double kg = 0;
            var sum = Vector3.Zero;
            foreach (var at in Inside(mesh.P, tris, MathF.Min(cell, Extent(mesh.P, tris) / 30f)))
            {
                kg += 1;
                sum += at;
            }
            if (kg == 0) continue;
            var propCell = MathF.Min(cell, Extent(mesh.P, tris) / 30f);
            var total = (float)(kg * density * Math.Pow(propCell * scale, 3));
            mass.PropLump[prop.Name] = bones.Count;
            bones.Add(prop.Joint);
            kgs.Add(total);
            rests.Add(sum / (float)kg);
            mass.Parts.Add((prop.Name, total, name));
        }
        // What the game draws in a fist that no kit holds (`weapon` in art.cfg): its volume at its
        // density, its centre on the hand as the hand's own frame carries it.
        foreach (var weapon in drawn.Where(c => c.Weapon != null && c.Weighed).Select(c => c.Weapon!).Take(1))
        {
            var (name, file, bone) = (weapon.Name, Project.Current.At(weapon.Mesh), weapon.Bone);
            var joint = rig.Find(bone);
            if (joint < 0 || !File.Exists(file)) { mass.Parts.Add((name, 0, $"not found: {file}")); continue; }
            var mesh2 = RigFile.Read(file);
            var p2 = mesh2.Vertices.ToArray();
            var tris = Tris(mesh2.Faces, 0, Enumerable.Range(0, p2.Length).ToArray());
            var c2 = MathF.Min(cell, Extent(p2, tris) / 30f);
            var cells = Inside(p2, tris, c2);
            if (cells.Count == 0) continue;
            var (density, dname) = Density(name);
            var centre = cells.Aggregate(Vector3.Zero, (a, b) => a + b) / cells.Count;
            var model = rig.Bones[joint].Model;
            var at = Vector3.Transform(centre, Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(model)))) + model.Translation;
            var kg = cells.Count * density * (float)Math.Pow(c2 * scale, 3);
            mass.PropLump[name] = bones.Count;
            bones.Add(joint);
            kgs.Add(kg);
            rests.Add(at);
            mass.Parts.Add((name, kg, dname + ", in the fist as the game draws it"));
        }
        mass.Bone = [.. bones];
        mass.Kg = [.. kgs];
        mass.Rest = [.. rests];
        mass.Total = kgs.Sum();
        return mass;
    }

    private static float Extent(Vector3[] p, (int A, int B, int C)[] tris)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var (a, b, c) in tris)
            foreach (var v in new[] { a, b, c }) { lo = Vector3.Min(lo, p[v]); hi = Vector3.Max(hi, p[v]); }
        var d = hi - lo;
        return MathF.Max(1e-4f, MathF.Max(d.X, MathF.Max(d.Y, d.Z)));
    }

    private static (int A, int B, int C)[] Tris(IReadOnlyList<int[]> faces, int start, int[] weld)
    {
        var list = new List<(int, int, int)>();
        foreach (var f in faces)
            for (var k = 1; k + 1 < f.Length; k++)
            {
                int a = weld[f[0] + start], b = weld[f[k] + start], c = weld[f[k + 1] + start];
                if (a != b && b != c && a != c) list.Add((a, b, c));
            }
        return [.. list];
    }

    // The cells inside the surface: by the parity of its crossings along each of the three axes,
    // two of three agreeing (a hole or an open seam spoils one axis, seldom two).
    public static List<Vector3> Inside(Vector3[] p, (int A, int B, int C)[] tris, float cell)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var (a, b, c) in tris)
            foreach (var v in new[] { a, b, c }) { lo = Vector3.Min(lo, p[v]); hi = Vector3.Max(hi, p[v]); }
        var result = new List<Vector3>();
        if (tris.Length == 0) return result;
        int nx = Math.Max(1, (int)MathF.Ceiling((hi.X - lo.X) / cell)), ny = Math.Max(1, (int)MathF.Ceiling((hi.Y - lo.Y) / cell)), nz = Math.Max(1, (int)MathF.Ceiling((hi.Z - lo.Z) / cell));
        if ((long)nx * ny * nz > 8_000_000) throw new InvalidOperationException("too many cells");
        var votes = new byte[nx * ny * nz];
        int Index(int x, int y, int z) => (x * ny + y) * nz + z;
        Vector3 Centre(int x, int y, int z) => lo + new Vector3((x + 0.5f) * cell, (y + 0.5f) * cell, (z + 0.5f) * cell);
        for (var axis = 0; axis < 3; axis++)
        {
            // The plane across the axis: u, v; along it: w.
            int ua = axis == 0 ? 1 : 0, va = axis == 2 ? 1 : 2;
            int[] n = [nx, ny, nz];
            int nu = n[ua], nv = n[va], nw = n[axis];
            float Get(Vector3 q, int k) => k == 0 ? q.X : k == 1 ? q.Y : q.Z;
            var bins = new List<int>[nu * nv];
            for (var t = 0; t < tris.Length; t++)
            {
                var (a, b, c) = tris[t];
                float u0 = MathF.Min(Get(p[a], ua), MathF.Min(Get(p[b], ua), Get(p[c], ua))), u1 = MathF.Max(Get(p[a], ua), MathF.Max(Get(p[b], ua), Get(p[c], ua)));
                float v0 = MathF.Min(Get(p[a], va), MathF.Min(Get(p[b], va), Get(p[c], va))), v1 = MathF.Max(Get(p[a], va), MathF.Max(Get(p[b], va), Get(p[c], va)));
                int i0 = Math.Max(0, (int)MathF.Floor((u0 - Get(lo, ua)) / cell - 0.5f)), i1 = Math.Min(nu - 1, (int)MathF.Ceiling((u1 - Get(lo, ua)) / cell - 0.5f));
                int k0 = Math.Max(0, (int)MathF.Floor((v0 - Get(lo, va)) / cell - 0.5f)), k1 = Math.Min(nv - 1, (int)MathF.Ceiling((v1 - Get(lo, va)) / cell - 0.5f));
                for (var i = i0; i <= i1; i++)
                    for (var k = k0; k <= k1; k++)
                        (bins[i * nv + k] ??= []).Add(t);
            }
            var hits = new List<float>();
            for (var i = 0; i < nu; i++)
                for (var k = 0; k < nv; k++)
                {
                    if (bins[i * nv + k] is not { } list) continue;
                    var cu = Get(lo, ua) + (i + 0.5f) * cell;
                    var cv = Get(lo, va) + (k + 0.5f) * cell;
                    hits.Clear();
                    foreach (var t in list)
                    {
                        var (a, b, c) = tris[t];
                        Vector2 A = new(Get(p[a], ua), Get(p[a], va)), B = new(Get(p[b], ua), Get(p[b], va)), C = new(Get(p[c], ua), Get(p[c], va));
                        var d = (B.X - A.X) * (C.Y - A.Y) - (C.X - A.X) * (B.Y - A.Y);
                        if (MathF.Abs(d) < 1e-12f) continue;
                        var l1 = ((B.X - cu) * (C.Y - cv) - (C.X - cu) * (B.Y - cv)) / d;
                        var l2 = ((C.X - cu) * (A.Y - cv) - (A.X - cu) * (C.Y - cv)) / d;
                        var l3 = 1 - l1 - l2;
                        if (l1 < 0 || l2 < 0 || l3 < 0) continue;
                        hits.Add(l1 * Get(p[a], axis) + l2 * Get(p[b], axis) + l3 * Get(p[c], axis));
                    }
                    if (hits.Count < 2) continue;
                    hits.Sort();
                    // Crossings closer than a hair are one (a shared edge counted twice).
                    var w0 = Get(lo, axis);
                    var merged = new List<float>();
                    foreach (var x in hits)
                        if (merged.Count == 0 || x - merged[^1] > 1e-5f) merged.Add(x);
                    for (var m = 0; m + 1 < merged.Count; m += 2)
                    {
                        var from = Math.Max(0, (int)MathF.Ceiling((merged[m] - w0) / cell - 0.5f));
                        var to = Math.Min(nw - 1, (int)MathF.Floor((merged[m + 1] - w0) / cell - 0.5f));
                        for (var w = from; w <= to; w++)
                        {
                            int[] xyz = new int[3];
                            xyz[ua] = i;
                            xyz[va] = k;
                            xyz[axis] = w;
                            votes[Index(xyz[0], xyz[1], xyz[2])]++;
                        }
                    }
                }
        }
        for (var x = 0; x < nx; x++)
            for (var y = 0; y < ny; y++)
                for (var z = 0; z < nz; z++)
                    if (votes[Index(x, y, z)] >= 2) result.Add(Centre(x, y, z));
        return result;
    }

    private sealed class VertexGrid
    {
        private readonly Dictionary<(int, int, int), List<int>> _cells = [];
        private readonly Vector3[] _p;
        private readonly float _size;

        public VertexGrid(Vector3[] p, int[] vertices, float size)
        {
            _p = p;
            _size = size;
            foreach (var v in vertices)
            {
                var key = Key(p[v]);
                if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = [];
                list.Add(v);
            }
        }

        private (int, int, int) Key(Vector3 q) => ((int)MathF.Floor(q.X / _size), (int)MathF.Floor(q.Y / _size), (int)MathF.Floor(q.Z / _size));

        public int Nearest(Vector3 q)
        {
            var (x, y, z) = Key(q);
            var best = -1;
            var bestD = float.MaxValue;
            for (var r = 0; r < 64; r++)
            {
                for (var i = -r; i <= r; i++)
                    for (var j = -r; j <= r; j++)
                        for (var k = -r; k <= r; k++)
                        {
                            if (Math.Max(Math.Abs(i), Math.Max(Math.Abs(j), Math.Abs(k))) != r) continue;
                            if (!_cells.TryGetValue((x + i, y + j, z + k), out var list)) continue;
                            foreach (var v in list)
                            {
                                var d = Vector3.DistanceSquared(_p[v], q);
                                if (d < bestD) { bestD = d; best = v; }
                            }
                        }
                if (best >= 0 && MathF.Sqrt(bestD) < r * _size) break;
            }
            return best;
        }
    }

    // ------------------------------------------------------------------ the clip

    private static Matrix4x4[] Moves(Rigged rig, ClipPlayback play, int f)
    {
        var count = rig.Bones.Count;
        var move = new Matrix4x4[count];
        for (var j = 0; j < count; j++)
            move[j] = Matrix4x4.Invert(rig.Bones[j].Model, out var inverse) ? inverse * play.World[f][j] : Matrix4x4.Identity;
        return move;
    }

    private static Vector3 Centre(Mass mass, Matrix4x4[] move, float scale)
    {
        var sum = Vector3.Zero;
        for (var i = 0; i < mass.Bone.Length; i++)
            sum += Vector3.Transform(mass.Rest[i], move[mass.Bone[i]]) * mass.Kg[i];
        return sum / MathF.Max(mass.Total, 1e-6f) * scale;
    }

    // Derivatives are taken over Span s either side (a keyed clip's frame-to-frame jitter is not
    // a force): k frames at the clip's rate.
    public const float Span = 0.05f;
    private static int Step(double fps) => Math.Max(1, (int)Math.Round(Span * fps));

    // A series' second difference (per s²) at frame f over k frames either side: wrapped round a
    // loop (its last frame is its first), clamped at a one-shot's ends.
    private static Vector3 Accel(Vector3[] x, int f, double fps, bool loop)
    {
        var n = x.Length;
        if (n < 3) return Vector3.Zero;
        var k = Math.Min(Step(fps), (n - 1) / 2);
        int a, b;
        if (loop) { var m = n - 1; a = ((f - k) % m + m) % m; b = (f + k) % m; f %= m; }
        else { f = Math.Clamp(f, k, n - 1 - k); a = f - k; b = f + k; }
        return (x[a] - 2 * x[f] + x[b]) * (float)(fps * fps / (k * k));
    }

    private static float Speed(Vector3[] x, int f, double fps) =>
        f <= 0 ? (x.Length > 1 ? (x[1] - x[0]).Length() * (float)fps : 0) : (x[f] - x[f - 1]).Length() * (float)fps;

    private static float TurnSpeed(Matrix4x4[][] world, int bone, int f, double fps)
    {
        var k = Step(fps);
        int a = Math.Max(0, f - k), b = Math.Min(world.Length - 1, f + k);
        if (b <= a) return 0;
        var qa = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(world[a][bone]));
        var qb = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(world[b][bone]));
        return ScoreClips.Between(qa, qb) * (float)(fps / (b - a));
    }

    // The farthest a point is past the hull of points (XZ), 0 inside.
    private static (float Out, Vector2 Toward) Past(Vector2 q, List<Vector2> pts)
    {
        if (pts.Count == 0) return (float.NaN, Vector2.Zero);
        var hull = Hull(pts);
        if (hull.Count == 1) { var d = q - hull[0]; return (d.Length(), d.Length() > 0 ? Vector2.Normalize(d) : Vector2.Zero); }
        var inside = hull.Count >= 3;
        var best = float.MaxValue;
        var toward = Vector2.Zero;
        for (var i = 0; i < hull.Count; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % hull.Count];
            var e = b - a;
            var cross = e.X * (q.Y - a.Y) - e.Y * (q.X - a.X);
            if (cross < 0) inside = false;
            var t = Math.Clamp(Vector2.Dot(q - a, e) / MathF.Max(e.LengthSquared(), 1e-9f), 0, 1);
            var near = a + e * t;
            var d = (q - near).Length();
            if (d < best) { best = d; toward = d > 1e-6f ? (q - near) / d : Vector2.Zero; }
        }
        return inside ? (0, Vector2.Zero) : (best, toward);
    }

    private static List<Vector2> Hull(List<Vector2> pts)
    {
        var p = pts.Distinct().OrderBy(v => v.X).ThenBy(v => v.Y).ToList();
        if (p.Count < 3) return p;
        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<Vector2>();
        foreach (var pass in new[] { p, Enumerable.Reverse(p).ToList() })
        {
            var start = hull.Count;
            foreach (var v in pass)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], v) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(v);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    private static bool IsLocomotion(string clip) => clip is "walk" or "run" or "charge" or "sprint" || clip.StartsWith("walk", StringComparison.Ordinal) || clip.StartsWith("run", StringComparison.Ordinal);
    private static bool OnPurposeStill(string clip) => clip.Contains("stuck") || clip.Contains("stagger") || clip.Contains("idle") || clip.Contains("hold") || clip.Contains("stun") || FootScan.IsDeath(clip);
    private static bool IsContact(string marker) => marker is "impact" or "hit" or "contact" or "land" or "strike" or "release" or "slam";

    public static HeftReport Run(ThroughScan.Scene scene, List<ScoreClip> clips, float scale, Mass? weighed = null, float runSpeed = 0)
    {
        var rig = scene.Rig;
        var mass = weighed ?? Weigh(scene, scale);
        var report = new HeftReport { Kg = mass.Total, Parts = mass.Parts };
        var canonical = rig.Bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        int Bone(string name) => Array.IndexOf(canonical, name);
        var h = rig.Mesh.H * scale;
        report.Height = h;
        var hips = Bone("hips");
        var ground = rig.Mesh.Min.Y * scale;
        var leg = hips >= 0 ? rig.Head[hips].Y * scale - ground : 0.5f * h;
        report.Leg = leg;
        var soles = FootScan.Soles(rig);
        var g = HeftLimits.G;

        foreach (var clip in clips)
        {
            var play = clip.Play;
            var n = play.Frames;
            if (n < 3) continue;
            var fps = clip.Fps;
            var loop = clip.Loops;
            var hc = new HeftClip { Clip = clip.Name, Frames = n, Fps = fps };
            report.Clips.Add(hc);
            var moves = new Matrix4x4[n][];
            hc.Com = new Vector3[n];
            for (var f = 0; f < n; f++)
            {
                moves[f] = Moves(rig, play, f);
                hc.Com[f] = Centre(mass, moves[f], scale);
            }
            // The feet down (rig feet's contacts), and with a hand or a knee on the ground the support they make.
            var contacts = FootScan.Contacts(rig, clip.Name, play, scale, soles, null, ClipTurns.Of(rig.Path, clip.Name));
            hc.Down = new bool[n][];
            for (var f = 0; f < n; f++)
                hc.Down[f] = [contacts.Any(c => c.Side == "left" && f >= c.Down && f <= c.Up), contacts.Any(c => c.Side == "right" && f >= c.Down && f <= c.Up)];
            var props = new int[]?[] { Limb("left", false), Limb("right", false), Limb("left", true), Limb("right", true) };
            hc.Outside = new float[n];
            hc.Push = new float[n];
            var toward = new Vector2[n];
            for (var f = 0; f < n; f++)
            {
                var pts = new List<Vector2>();
                var posed = play.Skin(f).P;
                for (var s = 0; s < 2; s++)
                    if (hc.Down[f][s] && soles.TryGetValue(s == 0 ? "left" : "right", out var sole))
                    {
                        var low = sole.Min(v => posed[v].Y);
                        foreach (var v in sole)
                            if (posed[v].Y - low <= FootLimits.Touch * rig.Mesh.H) pts.Add(new Vector2(posed[v].X, posed[v].Z) * scale);
                    }
                foreach (var limb in props)
                    if (limb != null) pts.AddRange(Resting(limb, f));
                (hc.Outside[f], toward[f]) = Past(new Vector2(hc.Com[f].X, hc.Com[f].Z), pts);
                hc.Push[f] = 1 + Accel(hc.Com, f, fps, loop).Y / g;
            }
            string Ms(int frames) => $"{frames * 1000 / fps:0} ms";

            // The skin of a hand with its fingers, or of a shin with its knee.
            int[]? Limb(string side, bool hand)
            {
                var bones = Enumerable.Range(0, canonical.Length).Where(b => hand ? canonical[b].StartsWith(side + "hand", StringComparison.Ordinal) : canonical[b] == side + "leg").ToHashSet();
                return bones.Count == 0 ? null : [.. Enumerable.Range(0, rig.Mesh.P.Length).Where(v => bones.Contains(rig.Dominant(v)))];
            }

            // Its points on the ground and still at f.
            IEnumerable<Vector2> Resting(int[] limb, int f)
            {
                var here = play.Skin(f).P;
                var next = play.Skin(f + 1 < n ? f + 1 : f - 1).P;
                foreach (var v in limb)
                {
                    if (here[v].Y - rig.Mesh.Min.Y > FootLimits.Touch * rig.Mesh.H) continue;
                    var step = new Vector2(next[v].X - here[v].X, next[v].Z - here[v].Z);
                    if (step.Length() * fps <= HeftLimits.Rests * rig.Mesh.H) yield return new Vector2(here[v].X, here[v].Z) * scale;
                }
            }

            // 1. Balance: past what he stands on while nothing pulls him over.
            {
                int? start = null;
                float worst = 0, worstNeed = 0, worstHas = 0;
                void Close(int end)
                {
                    if (start is not { } s) return;
                    if ((end - s) * 1000 / fps >= HeftLimits.HangMs)
                        report.Rows.Add(new HeftRow
                        {
                            Level = worst > 2 * HeftLimits.Margin * h ? "fail" : "warn", Clip = clip.Name, Measure = "balance", Where = $"{clip.Name}:{s}-{end - 1}",
                            Score = worst / (HeftLimits.Margin * h),
                            Text = $"hangs {worst * 100:0} cm past what he stands on for {Ms(end - s)} with nothing pulling him over (a body that far past needs {worstNeed:0.0} m/s/s toward it, he has {worstHas:0.0}): bring the hips over the feet, or let him fall into the step",
                        });
                    start = null;
                    worst = 0;
                }
                for (var f = 0; f < n && !FootScan.IsDeath(clip.Name); f++)
                {
                    var o = hc.Outside[f];
                    var height = MathF.Max(0.1f, hc.Com[f].Y - ground);
                    var need = g * (float.IsNaN(o) ? 0 : o) / height;
                    var a = Accel(hc.Com, f, fps, loop);
                    var has = Vector2.Dot(new Vector2(a.X, a.Z), toward[f]);
                    var hangs = !float.IsNaN(o) && o > HeftLimits.Margin * h && has < HeftLimits.Pull * need;
                    if (hangs)
                    {
                        start ??= f;
                        if (o > worst) { worst = o; worstNeed = need; worstHas = has; }
                    }
                    else Close(f);
                }
                Close(n);
            }

            // 2. The push from the ground.
            {
                // A one-shot's first and last frames are blended in and out by the game, and a
                // death is not standing: neither is judged.
                var dead = FootScan.IsDeath(clip.Name);
                // The ground pulling him down is judged in the clips whose pace is the animator's
                // (walks, runs, turns); a strike's drop is timed by the game, faster than a fall.
                var paced = IsLocomotion(clip.Name) || clip.Name.StartsWith("turn", StringComparison.Ordinal);
                var edge = loop ? 0 : 2 * Step(fps);
                float minDown = float.MaxValue;
                var minAt = -1;
                for (var f = edge; f < n - edge && !dead && paced; f++)
                    if ((hc.Down[f][0] || hc.Down[f][1]) && hc.Push[f] < minDown) { minDown = hc.Push[f]; minAt = f; }
                if (minAt >= 0 && minDown < HeftLimits.PulledDown)
                    report.Rows.Add(new HeftRow
                    {
                        Level = minDown < HeftLimits.PulledHard ? "fail" : "warn", Clip = clip.Name, Measure = "push", Where = $"{clip.Name}:{minAt}",
                        Score = minDown / HeftLimits.PulledDown,
                        Text = $"his centre drops faster than he could fall ({minDown:0.00} of his weight on the ground) with a foot down: the ground would have to pull him; ease the drop of the hips there",
                    });
                // Airborne spans: he falls at gravity (push 0).
                // Only between footfalls found: a clip with none (a contact the feet scan missed,
                // a death) says nothing about the air.
                int? air = null;
                for (var f = 0; f <= n && contacts.Count > 0 && !dead; f++)
                {
                    var up = f < n && !hc.Down[f][0] && !hc.Down[f][1];
                    if (up) { air ??= f; continue; }
                    if (air is { } s && (f - s) * 1000 / fps >= HeftLimits.AirMs)
                    {
                        var mean = Enumerable.Range(s, f - s).Average(k => hc.Push[k]);
                        if (mean > HeftLimits.Floats)
                            report.Rows.Add(new HeftRow
                            {
                                Level = mean > 2 * HeftLimits.Floats ? "fail" : "warn", Clip = clip.Name, Measure = "floats", Where = $"{clip.Name}:{s}-{f - 1}",
                                Score = (float)mean / HeftLimits.Floats,
                                Text = $"off the ground for {Ms(f - s)} his centre falls at {1 - mean:0.00} g (a body in the air falls at 1): he floats; shorten the hang or drop him faster",
                            });
                    }
                    air = null;
                }
                if (IsLocomotion(clip.Name))
                    hc.PushRange = hc.Push.Max() - hc.Push.Min();
            }

            // 3. The footfall: how far and how long the hips go down after each touch-down.
            if (hips >= 0 && contacts.Count > 0)
            {
                var drops = new List<(float Drop, float Ms)>();
                foreach (var c in contacts)
                {
                    var h0 = play.Heads[c.Down][hips].Y * scale;
                    var low = h0;
                    var lowAt = c.Down;
                    var window = (int)Math.Ceiling(0.5 * fps);
                    for (var k = 1; k <= window; k++)
                    {
                        var f = loop ? (c.Down + k) % (n - 1) : c.Down + k;
                        if (f >= n) break;
                        var y = play.Heads[f][hips].Y * scale;
                        if (y < low) { low = y; lowAt = c.Down + k; }
                    }
                    drops.Add((h0 - low, (float)((lowAt - c.Down) * 1000 / fps)));
                }
                hc.DropPct = drops.Average(d => d.Drop) / leg * 100;
                hc.DropMs = drops.Average(d => d.Ms);
                if (IsLocomotion(clip.Name) && loop && h >= HeftLimits.Big * HeftLimits.HumanHeight && hc.DropPct < HeftLimits.Give * 100)
                {
                    var least = drops.Select((d, i) => (d.Drop, i)).MinBy(d => d.Drop).i;
                    report.Rows.Add(new HeftRow
                    {
                        Level = hc.DropPct < HeftLimits.Stiff * 100 ? "fail" : "warn", Clip = clip.Name, Measure = "footfall", Where = $"{clip.Name}:{contacts[least].Down}",
                        Score = HeftLimits.Give * 100 / MathF.Max(hc.DropPct.Value, 0.05f),
                        Text = $"the hips go down {hc.DropPct:0.0}% of his leg after a foot lands (a heavy body gives {HeftLimits.Give * 100:0}% or more): no weight comes onto the foot; lower the hips over the frames after each touch-down (frame {contacts[least].Down}) and bend that knee",
                    });
                }
            }

            // 4. Pace for size: a loop's cycle as the size of a body that walks or runs it.
            if (IsLocomotion(clip.Name) && loop)
            {
                var cycle = (float)((n - 1) / fps);
                var running = clip.Name.Contains("run") || clip.Name.Contains("charge") || clip.Name.Contains("sprint");
                var reference = running ? HeftLimits.RunCycle : HeftLimits.WalkCycle;
                hc.CycleS = cycle;
                hc.LikeHeight = HeftLimits.HumanHeight * (cycle / reference) * (cycle / reference);
                var speed = play.Anim.RootSpeed * scale;
                if (speed > 0) hc.Froude = (float)(speed * speed / (g * leg));
                // In the game a run plays at his ground speed over its stride (the clip's root
                // speed times its length), within the rate limits: that pace is what is seen.
                var game = clip.Name == "run" && runSpeed > 0 && speed > 0;
                if (game)
                {
                    var stride = speed * cycle;
                    hc.GameCycleS = (float)Math.Clamp(stride / runSpeed, cycle / HeftLimits.MaxRate, cycle / HeftLimits.MinRate);
                    hc.GameLike = HeftLimits.HumanHeight * (hc.GameCycleS / HeftLimits.RunCycle) * (hc.GameCycleS / HeftLimits.RunCycle);
                }
                var like = game ? hc.GameLike!.Value : hc.LikeHeight.Value;
                var seen = game ? hc.GameCycleS!.Value : cycle;
                // A walk's game speed is not in the tables: its authored pace is only shown.
                if ((game || runSpeed <= 0) && h >= HeftLimits.Big * HeftLimits.HumanHeight && like < HeftLimits.Small * h)
                    report.Rows.Add(new HeftRow
                    {
                        Level = like < HeftLimits.Tiny * h ? "fail" : "warn", Clip = clip.Name, Measure = "pace", Where = clip.Name,
                        Score = h / like,
                        Text = $"a cycle of {seen:0.00} s{(game ? $" (in the game at {runSpeed:0.0} m/s)" : " (as authored)")} {(running ? "runs" : "walks")} like a body {like:0.0} m tall; he is {h:0.0} m (his size wants about {reference * MathF.Sqrt(h / HeftLimits.HumanHeight):0.00} s: a longer stride, or a slower cycle)",
                    });
            }

            // 5 and 7. A strike: who leads, and does what he swings have mass.
            {
                // The striking end: the faster hand, or a prop held in it.
                var ends = new List<(string Name, Vector3[] Path, int Side)>();
                foreach (var side in new[] { "left", "right" })
                {
                    var hand = Bone(side + "hand");
                    if (hand < 0) continue;
                    ends.Add((side + " hand", Enumerable.Range(0, n).Select(f => play.Heads[f][hand] * scale).ToArray(), side == "left" ? 0 : 1));
                    foreach (var prop in scene.Props.Where(p => p.Hand && !p.Rope))
                    {
                        if (!mass.PropLump.TryGetValue(prop.Name, out var k) || !Chain(rig, prop.Joint, hand)) continue;
                        var rest = mass.Rest[k];
                        ends.Add((prop.Name, Enumerable.Range(0, n).Select(f => Vector3.Transform(rest, moves[f][prop.Joint]) * scale).ToArray(), side == "left" ? 0 : 1));
                    }
                }
                var speeds = ends.Select(e => Enumerable.Range(0, n).Select(f => Speed(e.Path, f, fps)).ToArray()).ToList();
                var best = -1;
                for (var e = 0; e < ends.Count; e++)
                    if (best < 0 || speeds[e].Max() > speeds[best].Max()) best = e;
                if (best >= 0 && speeds[best].Max() > HeftLimits.StrikeSpeed * h && !IsLocomotion(clip.Name))
                {
                    var sp = speeds[best];
                    var top = sp.Max();
                    var strike = Array.IndexOf(sp, top);
                    var sideName = ends[best].Side == 0 ? "left" : "right";
                    var chain = new[] { ("hips", "hips"), ("chest", "spine2"), ("upper arm", sideName + "arm"), ("forearm", sideName + "forearm"), ("hand", sideName + "hand") }
                        .Select(c => (c.Item1, Bone: Bone(c.Item2))).Where(c => c.Bone >= 0).ToList();
                    var from = Math.Max(1, strike - (int)Math.Round(HeftLimits.LeadWindow * fps));
                    var peaks = chain.Select(c =>
                    {
                        var at = from;
                        var peak = 0f;
                        for (var f = from; f <= strike; f++)
                        {
                            var w = TurnSpeed(play.World, c.Bone, f, fps);
                            if (w > peak) { peak = w; at = f; }
                        }
                        return (c.Item1, At: at, Peak: peak);
                    }).ToList();
                    hc.Lead = string.Join(", ", peaks.Select(p => $"{p.Item1} {(p.At - strike) * 1000 / fps:0}"));
                    // Who leads is shown, not judged: in good clips the peaks come together or out
                    // of order alike.

                    // 7. Mass in what he swings: a dead stop, a dead top.
                    var markers = play.Markers.Where(m => IsContact(m.Name)).Select(m => (int)Math.Round(m.Frame)).ToList();
                    for (var f = 1; f < n; f++)
                        if (sp[f - 1] >= HeftLimits.StopFrom * top && sp[f] <= HeftLimits.StopTo * top && !markers.Any(m => Math.Abs(m - f) <= 2))
                            report.Rows.Add(new HeftRow
                            {
                                Level = "fail", Clip = clip.Name, Measure = "stop", Where = $"{clip.Name}:{f - 1}-{f}",
                                Score = sp[f - 1] / MathF.Max(sp[f], 0.01f * top),
                                Text = $"the {ends[best].Name} stops dead from {sp[f - 1]:0.0} to {sp[f]:0.0} m/s in one frame with nothing hit: let it run on and slow over a few frames",
                            });
                    var still = 0;
                    for (var f = from; f < strike; f++)
                    {
                        still = sp[f] < HeftLimits.Top * top ? still + 1 : 0;
                        if (still * 1000 / fps >= HeftLimits.TopMs)
                        {
                            report.Rows.Add(new HeftRow
                            {
                                Level = "warn", Clip = clip.Name, Measure = "top", Where = $"{clip.Name}:{f - still + 1}-{f}",
                                Score = (float)(still * 1000 / fps / HeftLimits.TopMs),
                                Text = $"the {ends[best].Name} hangs still at the top of the wind-up for {Ms(still)}: keep it drifting (a heavy thing never quite stops before it comes down)",
                            });
                            break;
                        }
                    }
                }
            }

            // 8. A dead hold: nothing moving for a while, while awake.
            if (!OnPurposeStill(clip.Name))
            {
                var parts = new[] { "hips", "spine2", "head", "lefthand", "righthand" }.Select(Bone).Where(b => b >= 0).ToArray();
                var run = 0;
                for (var f = 1; f <= n; f++)
                {
                    var moving = f == n || parts.Any(b => (play.Heads[f][b] - play.Heads[f - 1][b]).Length() * scale * fps > HeftLimits.Still * h);
                    if (!moving) { run++; continue; }
                    if (run * 1000 / fps >= HeftLimits.HoldMs)
                        report.Rows.Add(new HeftRow
                        {
                            Level = "warn", Clip = clip.Name, Measure = "hold", Where = $"{clip.Name}:{f - run}-{f - 1}",
                            Score = (float)(run * 1000 / fps / HeftLimits.HoldMs),
                            Text = $"nothing moves for {Ms(run)}: a body holding still still breathes and settles; let the belly, head or arms drift",
                        });
                    run = 0;
                }
            }
        }
        report.Rows.Sort((a, b) => (Rank(b.Level), b.Score).CompareTo((Rank(a.Level), a.Score)));
        return report;
    }

    private static int Rank(string level) => level switch { "fail" => 2, "warn" => 1, _ => 0 };

    private static bool Chain(Rigged rig, int joint, int ancestor)
    {
        for (var j = joint; j >= 0; j = rig.Bones[j].ParentIndex)
            if (j == ancestor) return true;
        return false;
    }

    public static string Table(HeftReport report, int top)
    {
        var sb = new StringBuilder();
        sb.Insert(0, $"heft: {report.Kg:0} kg ({string.Join(", ", report.Parts.Select(p => $"{p.Part} {p.Kg:0} kg {p.Density}"))}), {report.Height:0.00} m tall, legs {report.Leg:0.00} m; {report.Fails} fail, {report.Warns} warn\n");
        foreach (var r in report.Rows.Take(top))
            sb.AppendLine($"  {r.Level.ToUpperInvariant(),-4} {r.Measure,-8} {r.Where,-22} {r.Text}");
        sb.AppendLine("  clip            push range  hips drop (of leg, ms)  cycle -> like a body   in the game -> like     Froude   who leads (ms before the strike; shown)");
        foreach (var c in report.Clips)
        {
            if (c.PushRange == null && c.DropPct == null && c.LikeHeight == null && c.Lead.Length == 0) continue;
            sb.AppendLine($"  {c.Clip,-15} {(c.PushRange is { } p ? $"{p:0.00}" : "-"),10}  {(c.DropPct is { } d ? $"{d:0.0}% {c.DropMs:0}" : "-"),22}  {(c.LikeHeight is { } l ? $"{c.CycleS:0.00} s -> {l:0.0} m" : "-"),20}  {(c.GameLike is { } gl ? $"{c.GameCycleS:0.00} s -> {gl:0.0} m" : "-"),20}  {(c.Froude is { } fr ? $"{fr:0.00}" : "-"),7}   {c.Lead}");
        }
        return sb.ToString();
    }

    public static JsonObject Json(HeftReport report)
    {
        static JsonNode? N(float? v) => v is { } x ? Math.Round(x, 3) : null;
        return new JsonObject
        {
            ["kg"] = Math.Round(report.Kg, 1), ["height"] = Math.Round(report.Height, 3), ["leg"] = Math.Round(report.Leg, 3),
            ["fails"] = report.Fails, ["warns"] = report.Warns,
            ["parts"] = new JsonArray(report.Parts.Select(p => (JsonNode)new JsonObject { ["part"] = p.Part, ["kg"] = Math.Round(p.Kg, 1), ["density"] = p.Density }).ToArray()),
            ["rows"] = new JsonArray(report.Rows.Select(r => (JsonNode)new JsonObject { ["level"] = r.Level, ["measure"] = r.Measure, ["where"] = r.Where, ["text"] = r.Text, ["score"] = Math.Round(r.Score, 2) }).ToArray()),
            ["clips"] = new JsonArray(report.Clips.Select(c => (JsonNode)new JsonObject
            {
                ["clip"] = c.Clip, ["frames"] = c.Frames, ["pushRange"] = N(c.PushRange), ["dropPct"] = N(c.DropPct), ["dropMs"] = N(c.DropMs),
                ["cycle"] = N(c.CycleS), ["likeHeight"] = N(c.LikeHeight), ["froude"] = N(c.Froude), ["gameCycle"] = N(c.GameCycleS), ["gameLike"] = N(c.GameLike), ["lead"] = c.Lead,
                ["com"] = new JsonArray(c.Com.Select(v => (JsonNode)new JsonArray((JsonNode)Math.Round(v.X, 3), (JsonNode)Math.Round(v.Y, 3), (JsonNode)Math.Round(v.Z, 3))).ToArray()),
                ["push"] = new JsonArray(c.Push.Select(v => (JsonNode)Math.Round(v, 2)).ToArray()),
                ["down"] = new JsonArray(c.Down.Select(d => (JsonNode)((d[0] ? 1 : 0) + (d[1] ? 2 : 0))).ToArray()),
                ["outside"] = new JsonArray(c.Outside.Select(v => (JsonNode?)(float.IsNaN(v) ? null : Math.Round(v, 3))).ToArray()),
            }).ToArray()),
        };
    }
}
