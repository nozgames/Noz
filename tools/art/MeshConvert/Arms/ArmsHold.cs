//
//  `arms check`'s hold rows: how each hand holds the gun in the gun's idles, aim and fire (README
//  "First-person arms", "The hold"). The hands' skin is sampled at a millimetre or finer and held
//  against the gun's surface, in the gun's own axes (x right, y up, z back, from its grip):
//
//    deep        each digit and the palm: how far its skin lies inside the gun (only skin the gun's
//                solids really enclose)
//    pad         the trigger hand's index: its last segment's nearest skin to the trigger
//    past        how far its tip reaches past the trigger's middle, toward the far side
//    guard       how far its first two segments reach into the guard's opening from the hand's side
//    through     how far any skin but the thumb's comes out of the opening on the far side
//    thumb far   the share of the thumb's end segment on the far side of the grip, and `thumb seen`
//                the share of it there that the gun doesn't hide from that side (its first phalanx
//                crosses the back of the grip)
//    gap         the support hand: the palm's and each digit's nearest skin to the gun or to the
//                other hand, whichever is nearer (two hands round one grip: its fingers lie on the
//                firing hand)
//    tip         either hand's middle, ring and little finger: how far the finger's last 6 mm stand off
//                what it holds. A finger that ends in the air touches with its middle and passes `gap`
//    thumb lies  the support hand: the share of the thumb's length, its middle joint to its end, that
//                lies on what it holds
//    hand across the support hand on the gun (not round the other hand): degrees between it, wrist to middle knuckle,
//                and the barrel, seen from above
//    wrist sideways   the same hand: the wrist's bend toward the thumb or the little finger, either way
//    light       the same hand: the largest hole of daylight the player sees between it and the gun (ArmsLight.cs; in every
//                clip, while the hand holds the gun as in its idle)
//    thumb end   the firing hand's thumb as the player sees it at rest: how wide its last third looks (ArmsThumb.cs)
//    outline     the same picture: how far the edge of that thumb and its web turns to and fro, in degrees
//    index       the same picture: how wide the hand is across the index's first bone
//    outline back    `outline` of the index, the back of the hand and the knuckles behind it
//    arm out     the support arm: how far the forearm leans out to its side, off the upright plane through
//                the barrel (steep below the gun is not out)
//    arm picture the angle between that forearm and the barrel in the player's picture, in the idles and the aim
//    palm carries, wrist back, wrist aside   a pump gun's support hand alone (a gun with a `pump` part; the rifle's
//                handguard may be held flat): the share of the palm, with the thumb's root, that lies on what it
//                holds; the wrist's bend, + with the back of the hand toward the forearm; how far the wrist stands
//                out to its side of the barrel instead of under it
//
//  The trigger is found from the mesh: of the gun's own pieces (faces joined by their edges, of one
//  gradient), the thin one standing in its middle below the bore, in front of the grip and nearest
//  it. A gun whose mesh can't tell names it: `socket trigger { position x y z }` in its `sockets`,
//  a point on the trigger. Vertex numbers are never used: an edited mesh is numbered anew.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert.Arms;

public sealed class HoldRow
{
    public string Clip = "", Side = "", What = "", Level = "pass", Where = "";
    public float Value, Limit;
    public int Frame;
}

public static class ArmsHold
{
    // Millimetres, but the shares. A row fails past its limit: there is no warning line, a hold is
    // either good or not.
    public const float Deep = 4, Pad = 3, Past = 4, Guard = 3, Through = 0, Gap = 3;
    public const float ThumbFar = 0.9f, ThumbSeen = 0.5f;
    public const float Tip = 6, ThumbLies = 0.68f, Lies = 4;    // Lies: skin at most this far off lies on it
    public const float HandAcross = 45, WristSideways = 12.5f;     // degrees
    public const float ArmOut = 30, ArmPicture = 65, ArmPictureAimed = 45;     // degrees
    public const float PalmCarries = 0.22f, TubeCarries = 0.15f, WristBack = 20, WristAside = 40, Air = 24, TubeAir = 45;   // a pump gun's: shares (the pump, the bare tube of its `_auto` clips), degrees, mm, mm
    private const float Stride = 0.004f;            // a digit's stretches along it, for the air under it
    private const int Stretches = 32;
    private const float TipEnd = 0.006f, Slice = 0.0025f;       // a finger's end, and the thumb's slices, along the bone
    public const float Spacing = 0.001f;            // the skin's samples, at most this far apart
    private const float FarMargin = 0.006f;         // skin further off the gun than this is only told as far
    private const float PalmFaces = 0.45f;          // skin looks the way the palm does: the cosine at least
    private const int Tries = 1500;                 // the inside test (a winding number over every face of the gun) at most about this often

    // The clips a hold is judged in: the gun's idles, its aim and its fire.
    public static bool Judged(string clip, string gun) =>
        clip == gun + "_idle" || clip.StartsWith(gun + "_idle_", StringComparison.Ordinal) || clip == gun + "_aim" || clip == gun + "_fire" || clip.StartsWith(gun + "_fire_", StringComparison.Ordinal);

    // ---- the trigger and its guard, at rest in the gun's axes ----
    public sealed class Trigger
    {
        public HashSet<int> Tris = [];              // the scene's triangles
        public Vector3 Lo, Hi;                      // its box
        public float Middle;                        // its middle across (x)
        public float Near, Far;                     // the guard's outer sides from the middle: the right hand's side, the left's
        public string Found = "";                   // how: "mesh" or "socket"
        public TriSurface Gun = null!;              // the gun's own file at rest, in its axes
        public Vector3 WindowLo, WindowHi;          // where the opening is looked for (y, z)
    }

    public static Matrix4x4 GunInverse(Matrix4x4[] world, int weapon)
    {
        Matrix4x4.Invert(world[weapon], out var inverse);
        return inverse;
    }

    public static Trigger? FindTrigger(ArmsScene scene)
    {
        Matrix4x4.Invert(scene.Bones[scene.Weapon].Model, out var toGun);
        var rest = scene.Rest.Select(p => Vector3.Transform(p, toGun)).ToArray();
        var tris = Enumerable.Range(scene.ArmTris, scene.GunTris - scene.ArmTris).ToArray();

        // Pieces: triangles joined by an edge, of one gradient.
        var parent = tris.ToDictionary(t => t, t => t);
        int Find(int t) { while (parent[t] != t) t = parent[t] = parent[parent[t]]; return t; }
        var edges = new Dictionary<(int, int), int>();
        foreach (var t in tris)
        {
            var (a, b, c, face) = scene.Tris[t];
            foreach (var (i, j) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = i < j ? (i, j) : (j, i);
                if (!edges.TryGetValue(key, out var other)) { edges[key] = t; continue; }
                if (scene.FaceGradient[scene.Tris[other].Face] == scene.FaceGradient[face]) parent[Find(t)] = Find(other);
            }
        }
        var pieces = tris.GroupBy(Find).Select(g => g.ToArray()).ToList();
        (Vector3 Lo, Vector3 Hi) Box(int[] piece)
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var t in piece)
                foreach (var v in new[] { scene.Tris[t].A, scene.Tris[t].B, scene.Tris[t].C }) { lo = Vector3.Min(lo, rest[v]); hi = Vector3.Max(hi, rest[v]); }
            return (lo, hi);
        }
        var gunPath = Garment.GarmentFiles.Resolve(scene.Path, $"../weapon/{scene.Gun}/{scene.Gun}.mesh");
        var text = File.ReadAllText(gunPath);
        Vector3? Socket(string name)
        {
            if (Garment.GarmentFiles.Node(text, gunPath, "sockets") is not { } sockets) return null;
            var node = sockets.ChildrenNamed("socket").FirstOrDefault(s => s.GetString(0) == name);
            return node?.Child("position") is { } p && p.Args.Count >= 3 ? new Vector3(p.GetFloat(0), p.GetFloat(1), p.GetFloat(2)) : null;
        }
        var grip = Socket("grip") ?? Vector3.Zero;
        var muzzle = Socket("muzzle");
        int[]? chosen = null;
        var found = "mesh";
        if (Socket("trigger") is { } named)
        {
            // The piece with a face nearest the named point.
            var surface = new TriSurface(rest, [.. tris.Select(t => (scene.Tris[t].A, scene.Tris[t].B, scene.Tris[t].C))]);
            var hit = surface.Closest(named);
            if (hit.Found) chosen = pieces.First(p => p.Contains(tris[hit.Tri]));
            found = "socket";
        }
        else
        {
            var best = float.MaxValue;
            foreach (var piece in pieces)
            {
                var (lo, hi) = Box(piece);
                var size = hi - lo;
                var middle = (lo + hi) / 2;
                if (size.X > 0.016f || MathF.Abs(middle.X - grip.X) > 0.003f || size.Y < 0.010f || size.Z > 0.045f) continue;
                if (muzzle is { } m && middle.Y > m.Y - 0.010f) continue;          // below the bore
                if (middle.Z > grip.Z || middle.Z < grip.Z - 0.16f) continue;       // in front of the grip, within a hand
                var d = Vector3.Distance(middle, grip);
                if (d < best) (best, chosen) = (d, piece);
            }
        }
        if (chosen == null) return null;
        var (tlo, thi) = Box(chosen);
        var trigger = new Trigger { Tris = [.. chosen], Lo = tlo, Hi = thi, Middle = (tlo.X + thi.X) / 2, Found = found };
        trigger.Gun = new TriSurface(rest, [.. tris.Select(t => (scene.Tris[t].A, scene.Tris[t].B, scene.Tris[t].C))]);
        var trig = new HashSet<int>(chosen.Select(t => t - scene.ArmTris));
        trigger.Tris = trig;
        const float grow = 0.012f;
        trigger.WindowLo = new Vector3(0, tlo.Y - grow, tlo.Z - grow);
        trigger.WindowHi = new Vector3(0, thi.Y + grow, thi.Z + grow);

        // The guard's sides: across the window's rim (where a line across the gun meets something but the
        // trigger, beside a line that meets nothing), the outermost of the gun on each side.
        var step = 0.002f;
        var near = new List<float>();
        var far = new List<float>();
        var ny = (int)((trigger.WindowHi.Y - trigger.WindowLo.Y) / step) + 1;
        var nz = (int)((trigger.WindowHi.Z - trigger.WindowLo.Z) / step) + 1;
        var open = new bool[ny, nz];
        for (var i = 0; i < ny; i++)
            for (var k = 0; k < nz; k++)
                open[i, k] = Open(trigger, trigger.WindowLo.Y + i * step, trigger.WindowLo.Z + k * step);
        for (var i = 0; i < ny; i++)
            for (var k = 0; k < nz; k++)
            {
                if (open[i, k]) continue;
                var rim = false;
                for (var di = -2; di <= 2 && !rim; di++)
                    for (var dk = -2; dk <= 2 && !rim; dk++)
                        rim = i + di >= 0 && i + di < ny && k + dk >= 0 && k + dk < nz && open[i + di, k + dk];
                if (!rim) continue;
                float y = trigger.WindowLo.Y + i * step, z = trigger.WindowLo.Z + k * step;
                if (Outermost(trigger, y, z, +1) is { } a) near.Add(a);
                if (Outermost(trigger, y, z, -1) is { } b) far.Add(b);
            }
        trigger.Near = near.Count == 0 ? thi.X - trigger.Middle : Median(near);
        trigger.Far = far.Count == 0 ? trigger.Middle - tlo.X : Median(far);
        return trigger;
    }

    private static float Median(List<float> values)
    {
        values.Sort();
        return values[values.Count / 2];
    }

    private const float Across = 0.06f;             // how far out a line across the gun starts

    // Does a line straight across the gun at (y, z) meet nothing but the trigger.
    private static bool Open(Trigger trigger, float y, float z) =>
        trigger.Gun.Segment(new Vector3(trigger.Middle + Across, y, z), new Vector3(trigger.Middle - Across, y, z), t => !trigger.Tris.Contains(t)) < 0;

    // From a side (+1 the right, -1 the left) in toward the middle: how far out the gun's first face is.
    private static float? Outermost(Trigger trigger, float y, float z, int side)
    {
        var from = new Vector3(trigger.Middle + side * Across, y, z);
        var to = new Vector3(trigger.Middle, y, z);
        bool Hit(Vector3 end) => trigger.Gun.Segment(from, end, t => !trigger.Tris.Contains(t)) >= 0;
        if (!Hit(to)) return null;
        float lo = 0, hi = 1;           // along from..to: the first hit lies between
        for (var n = 0; n < 16; n++)
        {
            var mid = (lo + hi) / 2;
            if (Hit(Vector3.Lerp(from, to, mid))) hi = mid; else lo = mid;
        }
        return Across * (1 - hi);
    }

    // In the guard's opening: within the window, on a line across the gun that meets nothing but the trigger.
    public static bool InWindow(Trigger trigger, Vector3 p) =>
        p.Y >= trigger.WindowLo.Y && p.Y <= trigger.WindowHi.Y && p.Z >= trigger.WindowLo.Z && p.Z <= trigger.WindowHi.Z && Open(trigger, p.Y, p.Z);

    // ---- the hand's skin, sampled ----
    // Parts: 0 the palm (the hand's bone), 1 + finger * 4 + joint for each finger's bones (thumb first).
    public sealed class Samples
    {
        public (int A, int B, int C)[] Corners = [];
        public Vector3[] Weights = [];              // barycentric
        public int[] Part = [];
        public int[] Tri = [];                      // which of Tris a sample lies on
        public (int A, int B, int C, float Longest)[] Tris = [];
        public int[] Verts = [];                    // the corners of Tris
        // -1, or what a sample counts for: 0..3 the end of the index .. little, 4 + k the thumb's k-th slice from its middle joint.
        public int[] Slot = [];
        public int Slots;
        // -1, or the stretch of a digit a sample goes round, from its root to its middle joint's end (the thumb's: to its tip): digit * Stretches + k.
        public int[] Stretch = [];
        public float[] Palm = [];                   // mm2 of the palm's own face, the thumb's root with it, a sample stands for (0 elsewhere)
    }

    // A frame's work is spread over a quarter of the cores at most (somebody works on the machine).
    private static readonly ParallelOptions Cores = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) };

    public static readonly string[] Digits = ["thumb", "index", "middle", "ring", "little"];

    public static Samples Sample(ArmsScene scene, ArmsScene.Limb limb, float spacing = Spacing)
    {
        var bones = new Dictionary<int, int> { [limb.Hand] = 0 };
        for (var f = 0; f < 5; f++)
            for (var j = 0; j < 4; j++) bones[limb.Fingers[f][j]] = 1 + f * 4 + j;
        var hand = scene.HandVertices(limb).ToHashSet();
        int PartOf(int v) => bones.GetValueOrDefault(scene.Weights[v].MaxBy(w => w.W).Bone, -1);
        var corners = new List<(int, int, int)>();
        var weights = new List<Vector3>();
        var parts = new List<int>();
        var on = new List<int>();
        var tris = new List<(int, int, int, float)>();
        foreach (var (a, b, c, _) in scene.Tris.Take(scene.ArmTris))
        {
            if (!hand.Contains(a) || !hand.Contains(b) || !hand.Contains(c)) continue;
            var longest = MathF.Max((scene.Rest[a] - scene.Rest[b]).Length(), MathF.Max((scene.Rest[b] - scene.Rest[c]).Length(), (scene.Rest[c] - scene.Rest[a]).Length()));
            var n = Math.Max(1, (int)MathF.Ceiling(longest / spacing));
            tris.Add((a, b, c, longest));
            for (var i = 0; i <= n; i++)
                for (var j = 0; j <= n - i; j++)
                {
                    var k = n - i - j;
                    var part = PartOf(i >= j && i >= k ? a : j >= k ? b : c);
                    if (part < 0) continue;
                    corners.Add((a, b, c));
                    weights.Add(new Vector3(i, j, k) / n);
                    parts.Add(part);
                    on.Add(tris.Count - 1);
                }
        }
        var samples = new Samples { Corners = [.. corners], Weights = [.. weights], Part = [.. parts], Tri = [.. on], Tris = [.. tris], Verts = [.. tris.SelectMany(t => new[] { t.Item1, t.Item2, t.Item3 }).Distinct()] };
        SetSlots(scene, limb, samples);
        // The palm's own face: the skin of the hand and of the thumb's root that looks the way the palm does, at rest.
        var faces = Vector3.Normalize(Vector3.TransformNormal(limb.HandPalm, scene.Bones[limb.Hand].Model));
        var count = new int[samples.Tris.Length];
        foreach (var t in samples.Tri) count[t]++;
        samples.Palm = new float[samples.Part.Length];
        for (var s = 0; s < samples.Palm.Length; s++)
        {
            if (samples.Part[s] > 1) continue;
            var (a, b, c) = samples.Corners[s];
            var cross = Vector3.Cross(scene.Rest[b] - scene.Rest[a], scene.Rest[c] - scene.Rest[a]);
            if (cross.LengthSquared() > 0 && Vector3.Dot(Vector3.Normalize(cross), faces) > PalmFaces) samples.Palm[s] = cross.Length() / 2 * 1e6f / count[samples.Tri[s]];
        }
        return samples;
    }

    // The slots, from the hand at rest: a sample's place along its finger doesn't change with the pose.
    private static void SetSlots(ArmsScene scene, ArmsScene.Limb limb, Samples samples)
    {
        Vector3 Joint(int f, int j) => scene.Bones[limb.Fingers[f][j]].Model.Translation;
        Vector3 At(int s)
        {
            var (a, b, c) = samples.Corners[s];
            var w = samples.Weights[s];
            return scene.Rest[a] * w.X + scene.Rest[b] * w.Y + scene.Rest[c] * w.Z;
        }
        float Along(Vector3 p, int f, int j) => Vector3.Dot(p - Joint(f, j), Vector3.Normalize(Joint(f, j + 1) - Joint(f, j)));
        samples.Slot = new int[samples.Part.Length];
        Array.Fill(samples.Slot, -1);
        var top = new float[5];
        for (var s = 0; s < samples.Slot.Length; s++)
            if (Digit(samples.Part[s]) >= 2 && Bone(samples.Part[s]) >= 2) top[Digit(samples.Part[s]) - 1] = MathF.Max(top[Digit(samples.Part[s]) - 1], Along(At(s), Digit(samples.Part[s]) - 1, 2));
        var first = Vector3.Distance(Joint(0, 1), Joint(0, 2));
        for (var s = 0; s < samples.Slot.Length; s++)
        {
            int digit = Digit(samples.Part[s]), bone = Bone(samples.Part[s]);
            if (digit >= 2 && bone >= 2 && Along(At(s), digit - 1, 2) > top[digit - 1] - TipEnd) samples.Slot[s] = digit - 2;
            else if (digit == 1 && bone >= 1) samples.Slot[s] = 4 + (int)(MathF.Max(0, bone == 1 ? Along(At(s), 0, 1) : first + Along(At(s), 0, 2)) / Slice);
        }
        samples.Slots = samples.Slot.Max() + 1;
        // Of a finger the two segments the hand closes with, of the thumb all of it: what stands off the gun there is an arch.
        samples.Stretch = new int[samples.Part.Length];
        Array.Fill(samples.Stretch, -1);
        for (var s = 0; s < samples.Stretch.Length; s++)
        {
            int digit = Digit(samples.Part[s]), bone = Bone(samples.Part[s]);
            if (digit == 0 || bone > (digit == 1 ? 2 : 1)) continue;
            var before = 0f;
            for (var j = 0; j < bone; j++) before += Vector3.Distance(Joint(digit - 1, j), Joint(digit - 1, j + 1));
            var k = (int)((before + MathF.Max(0, Along(At(s), digit - 1, bone))) / Stride);
            if (k < Stretches) samples.Stretch[s] = (digit - 1) * Stretches + k;
        }
    }

    // The digit (0 the palm, 1 thumb .. 5 little) and bone (0..3: a long finger's proximal, middle and end phalanx and its
    // tip's end; the thumb's metacarpal, its two phalanges and the tip's end) of a part.
    public static int Digit(int part) => part == 0 ? 0 : 1 + (part - 1) / 4;
    public static int Bone(int part) => part == 0 ? -1 : (part - 1) % 4;

    // ---- one frame ----
    public sealed class Frame
    {
        public float[] Deep = new float[6];         // mm: the palm, then thumb .. little
        public Vector3[] DeepAt = new Vector3[6];
        public int[] DeepPart = new int[6], GapPart = new int[6];   // the joint each is at (Samples.Part)
        public float[] Gap = new float[6];          // mm, the nearest skin's distance off the gun (negative in it)
        public float Pad = float.NaN, Past = float.NaN, Guard = float.NaN, Through = float.NaN, ThumbFar = float.NaN, ThumbSeen = float.NaN;
        public Vector3 PadAt, PastAt, GuardAt, ThroughAt;
        public float[] Slot = [];                   // mm, the nearest skin's of each slot (Samples.Slot)
        public float[] Air = [];                    // mm, of thumb .. little: how far the skin nearest the gun stands off it where that is most (the arch under it)
        public float Carries;                       // the share of the palm's face within `Lies` of the gun
    }

    // The share of the thumb's slices that lie on what the hand holds.
    public static float Lying(float[] slots)
    {
        var thumb = slots.Skip(4).Where(d => d < float.MaxValue).ToArray();
        return thumb.Length == 0 ? 0 : thumb.Count(d => d <= Lies) / (float)thumb.Length;
    }

    // ---- the support arm against the barrel ----
    // Degrees its forearm leans out to its own side, off the upright plane through the barrel (in, below 0).
    public static float Out(ArmsScene scene, ArmsScene.Limb limb, Matrix4x4[] world)
    {
        var inverse = GunInverse(world, scene.Weapon);
        var arm = Vector3.Normalize(Vector3.Transform(world[limb.Fore].Translation, inverse) - Vector3.Transform(world[limb.Hand].Translation, inverse));
        return MathF.Asin(Math.Clamp(limb.Left ? -arm.X : arm.X, -1, 1)) * 180 / MathF.PI;
    }

    // A gun with a pump: its support hand hauls, so the palm is under it and the wrist bent back.
    public static bool Pumped(ArmsScene scene) => scene.Bones.Any(b => b.Name == scene.Gun + "/pump");

    // Degrees between the hand, its wrist to its middle knuckle, and the barrel, seen from above: 0 points along the
    // gun, 90 lies square across under it.
    public static float HandLine(ArmsScene scene, ArmsScene.Limb limb, Matrix4x4[] world)
    {
        var toGun = GunInverse(world, scene.Weapon);
        var along = Vector3.TransformNormal(world[limb.Fingers[2][0]].Translation - world[limb.Hand].Translation, toGun);
        return MathF.Atan2(MathF.Abs(along.X), -along.Z) * 180 / MathF.PI;
    }

    // Millimetres the wrist stands out to its own side of the upright plane through the barrel.
    public static float Aside(ArmsScene scene, ArmsScene.Limb limb, Matrix4x4[] world)
    {
        var wrist = Vector3.Transform(world[limb.Hand].Translation, GunInverse(world, scene.Weapon));
        return (limb.Left ? -wrist.X : wrist.X) * 1000;
    }

    // Degrees between the forearm, as far as it is in the player's picture, and the barrel's line there; NaN with the wrist out of it.
    public static float Picture(ArmsScene scene, ArmsScene.Limb limb, Matrix4x4[] world)
    {
        var tall = MathF.Tan(scene.FovY * MathF.PI / 360);
        Vector2? On(Vector3 p)
        {
            var q = Vector3.Transform(p, scene.View);
            return q.Z > -0.05f ? null : new Vector2(q.X, q.Y) / (-q.Z * tall);
        }
        bool In(Vector2? p) => p is { } q && MathF.Abs(q.Y) <= 1 && MathF.Abs(q.X) <= 16f / 9;
        Vector3 wrist = world[limb.Hand].Translation, elbow = world[limb.Fore].Translation;
        var from = On(wrist);
        if (!In(from)) return float.NaN;
        var last = from;
        for (var t = 0.02f; t <= 1; t += 0.02f)
        {
            if (On(Vector3.Lerp(wrist, elbow, t)) is not { } q) break;
            last = q;
            if (!In(q)) break;
        }
        var back = On(Vector3.Transform(new Vector3(0, 0.05f, -0.10f), world[scene.Weapon]));
        var front = On(Vector3.Transform(new Vector3(0, 0.05f, -0.45f), world[scene.Weapon]));
        if (back == null || front == null || last == from) return float.NaN;
        var arm = Vector2.Normalize(from!.Value - last!.Value);
        var barrel = Vector2.Normalize(front.Value - back.Value);
        return MathF.Acos(Math.Clamp(Vector2.Dot(arm, barrel), -1, 1)) * 180 / MathF.PI;
    }

    // `part`: a part of the gun alone (ArmsCarry), in its own axes, instead of the whole gun in the gun's.
    public static Frame Measure(ArmsScene scene, ArmsScene.Limb limb, Samples samples, Trigger? trigger, Matrix4x4[] world, bool triggerHand, ArmsCarry.Part? part = null)
    {
        var pose = scene.Skin(world);
        var inverse = GunInverse(world, part?.Bone ?? scene.Weapon);
        for (var v = 0; v < pose.P.Length; v++) pose.P[v] = Vector3.Transform(pose.P[v], inverse);
        var gun = part == null ? scene.GunSurface(pose) : new TriSurface(pose.P, part.Corners);
        var frame = new Frame();
        Array.Fill(frame.Gap, float.MaxValue);
        frame.Slot = new float[samples.Slots];
        Array.Fill(frame.Slot, float.MaxValue);
        var side = limb.Left ? -1 : 1;
        var points = new Vector3[samples.Part.Length];
        var signed = new float[points.Length];
        var off = new float[points.Length];
        var candidates = new List<int>[6];
        for (var d = 0; d < 6; d++) candidates[d] = [];
        // A triangle whose corners all lie further out than its longest edge, and a margin, has no skin near the gun.
        var far = new bool[samples.Tris.Length];
        var farOff = new float[samples.Tris.Length];       // no nearer than this
        var corner = new float[pose.P.Length];
        Parallel.ForEach(samples.Verts, Cores, v => corner[v] = gun.Signed(pose.P[v], out _));
        for (var t = 0; t < far.Length; t++)
        {
            var (a, b, c, longest) = samples.Tris[t];
            var nearest = MathF.Min(corner[a], MathF.Min(corner[b], corner[c]));
            far[t] = nearest > longest + FarMargin;
            if (far[t]) farOff[t] = nearest - longest;
        }
        Parallel.For(0, points.Length, Cores, s =>
        {
            var (a, b, c) = samples.Corners[s];
            var w = samples.Weights[s];
            points[s] = pose.P[a] * w.X + pose.P[b] * w.Y + pose.P[c] * w.Z;
            var told = far[samples.Tri[s]] && samples.Slot[s] is not (>= 0 and <= 3);
            signed[s] = told ? 1000 * farOff[samples.Tri[s]] : gun.Signed(points[s], out _) * 1000;
            // The arch wants its true height; every other row keeps what is only told as far.
            if (samples.Stretch[s] >= 0) off[s] = told ? gun.Signed(points[s], out _) * 1000 : signed[s];
        });
        for (var s = 0; s < points.Length; s++)
        {
            var digit = Digit(samples.Part[s]);
            if (signed[s] < frame.Gap[digit]) (frame.Gap[digit], frame.GapPart[digit]) = (signed[s], samples.Part[s]);
            if (signed[s] < -1) candidates[digit].Add(s);
            if (samples.Slot[s] is >= 0 and var slot) frame.Slot[slot] = MathF.Min(frame.Slot[slot], signed[s]);
            if (signed[s] <= Lies) frame.Carries += samples.Palm[s];
        }
        frame.Carries /= samples.Palm.Sum();
        var stretch = new float[5 * Stretches];
        Array.Fill(stretch, float.MaxValue);
        for (var s = 0; s < points.Length; s++) if (samples.Stretch[s] is >= 0 and var k) stretch[k] = MathF.Min(stretch[k], off[s]);
        frame.Air = [.. Enumerable.Range(0, 5).Select(d => MathF.Max(0, stretch.Skip(d * Stretches).Take(Stretches).Where(x => x < float.MaxValue).DefaultIfEmpty(0).Max()))];
        // Deep: the deepest sample the gun's solids really enclose (the nearest face alone takes skin between two
        // plates, or through a stock's hole, for skin inside).
        // Many: every k-th from the deepest, then the ones between the first found and the one before it.
        Parallel.For(0, 6, Cores, d =>
        {
            var order = candidates[d].OrderBy(s => signed[s]).ToArray();
            var k = Math.Max(1, (order.Length + Tries - 1) / Tries);
            for (var i = 0; i < order.Length; i += k)
            {
                if (Winding(gun, points[order[i]]) <= 0.5f) continue;
                var found = i;
                for (var j = Math.Max(0, i - k + 1); j < i; j++)
                    if (Winding(gun, points[order[j]]) > 0.5f) { found = j; break; }
                frame.Deep[d] = -signed[order[found]];
                frame.DeepAt[d] = points[order[found]];
                frame.DeepPart[d] = samples.Part[order[found]];
                break;
            }
        });
        if (!triggerHand || trigger == null) return frame;

        // The trigger hand's index and thumb against the trigger and its guard.
        frame.Past = frame.Guard = frame.Through = float.NegativeInfinity;
        frame.Pad = float.MaxValue;
        var triggerSurface = new TriSurface(pose.P, [.. trigger.Tris.Select(t => (scene.Tris[scene.ArmTris + t].A, scene.Tris[scene.ArmTris + t].B, scene.Tris[scene.ArmTris + t].C))]);
        int thumbFar = 0, thumbAll = 0, thumbSeen = 0;
        for (var s = 0; s < points.Length; s++)
        {
            var p = points[s];
            var digit = Digit(samples.Part[s]);
            var bone = Bone(samples.Part[s]);
            var out_ = side * (p.X - trigger.Middle);        // + the hand's own side, - the far side
            if (digit == 2)
            {
                if (bone >= 2)
                {
                    var d = triggerSurface.Closest(p).Distance * 1000;
                    if (d < frame.Pad) (frame.Pad, frame.PadAt) = (d, p);
                }
                if (p.Y > trigger.WindowLo.Y && p.Y < trigger.WindowHi.Y && p.Z > trigger.WindowLo.Z && p.Z < trigger.WindowHi.Z && -out_ * 1000 > frame.Past)
                    (frame.Past, frame.PastAt) = (-out_ * 1000, p);
                if (bone <= 1)
                {
                    var into = (trigger.Near - out_) * 1000;
                    if (into > frame.Guard && InWindow(trigger, p)) (frame.Guard, frame.GuardAt) = (into, p);
                }
            }
            if (digit != 1)
            {
                var beyond = (-out_ - trigger.Far) * 1000;
                if (beyond > frame.Through && beyond > 0 && InWindow(trigger, p)) (frame.Through, frame.ThroughAt) = (beyond, p);
            }
            else if (bone >= 2)
            {
                thumbAll++;
                if (out_ < 0)
                {
                    thumbFar++;
                    // Seen from the far side: nothing of the gun between it and there.
                    if (signed[s] > -1 && gun.Segment(p, new Vector3(trigger.Middle - side * 0.15f, p.Y, p.Z)) < 0) thumbSeen++;
                }
            }
        }
        frame.Guard = MathF.Max(frame.Guard, 0);
        frame.Through = MathF.Max(frame.Through, 0);
        frame.Past = MathF.Max(frame.Past, -99);
        frame.ThumbFar = thumbAll == 0 ? 0 : thumbFar / (float)thumbAll;
        frame.ThumbSeen = thumbFar == 0 ? 0 : thumbSeen / (float)thumbFar;
        return frame;
    }

    // The support hand's gaps with the other hand counted as the gun is: `gaps` (Frame.Gap, mm off the gun), each
    // the distance to the other hand's skin where that is nearer, and which those are. The skin is open at the wrist,
    // so this is a plain distance: never negative, and how deep one hand lies in the other isn't told.
    // `slots` (Frame.Slot) the same way.
    public static (float[] Gap, bool[] OnHand, float[] Slot) Support(ArmsScene scene, ArmsScene.Limb limb, Samples samples, Matrix4x4[] world, float[] gaps, float[] slots)
    {
        var points = scene.Skin(world).P;
        var other = SamplesOf(scene, limb.Left ? scene.Right : scene.Left);
        var skin = new TriSurface(points, [.. other.Tris.Select(t => (t.A, t.B, t.C))]);
        var corner = new float[points.Length];
        Parallel.ForEach(samples.Verts, Cores, v => corner[v] = skin.Closest(points[v]).Distance);
        var off = new float[samples.Part.Length];
        Parallel.For(0, off.Length, Cores, s =>
        {
            // No skin of a triangle is nearer than its nearest corner less its longest edge.
            var (a, b, c) = samples.Corners[s];
            off[s] = 1000 * (MathF.Min(corner[a], MathF.Min(corner[b], corner[c])) - samples.Tris[samples.Tri[s]].Longest);
            if (off[s] >= gaps[Digit(samples.Part[s])] && (samples.Slot[s] < 0 || off[s] >= slots[samples.Slot[s]])) return;
            var w = samples.Weights[s];
            off[s] = 1000 * skin.Closest(points[a] * w.X + points[b] * w.Y + points[c] * w.Z).Distance;
        });
        var gap = gaps.ToArray();
        var onHand = new bool[gap.Length];
        var slot = slots.ToArray();
        for (var s = 0; s < off.Length; s++)
        {
            if (samples.Slot[s] is >= 0 and var k) slot[k] = MathF.Min(slot[k], off[s]);
            var digit = Digit(samples.Part[s]);
            if (off[s] < gap[digit]) (gap[digit], onHand[digit]) = (off[s], true);
        }
        return (gap, onHand, slot);
    }

    // How many times the surface's faces close round a point.
    public static float Winding(TriSurface surface, Vector3 p)
    {
        var sum = 0f;
        foreach (var (i, j, k) in surface.Tris)
        {
            Vector3 a = surface.P[i] - p, b = surface.P[j] - p, c = surface.P[k] - p;
            float la = a.Length(), lb = b.Length(), lc = c.Length();
            sum += MathF.Atan2(Vector3.Dot(a, Vector3.Cross(b, c)), la * lb * lc + Vector3.Dot(a, b) * lc + Vector3.Dot(b, c) * la + Vector3.Dot(c, a) * lb);
        }
        return sum / (2 * MathF.PI);
    }

    // ---- a clip ----
    // `first`: its first frame alone (the tests, where the hold is all it holds).
    public static List<HoldRow> Clip(ArmsScene scene, string name, GameClip clip, Trigger? trigger, Action<string>? trace = null, bool first = false)
    {
        var rows = new List<HoldRow>();
        var end = first ? 0 : (int)Math.Round(clip.Anim.End ?? 0);
        var worlds = Enumerable.Range(0, end + 1).Select(f => clip.World(f)).ToArray();
        foreach (var limb in new[] { scene.Right, scene.Left })
        {
            var triggerHand = !limb.Left;
            var samples = SamplesOf(scene, limb);
            // A frame whose hand sits on the gun as an earlier one's (an aim or a fire laid over the idle's hold) is that one.
            int[] Same(params ArmsScene.Limb[] hands)
            {
                var bones = hands.SelectMany(h => h.Fingers.SelectMany(f => f).Prepend(h.Hand)).ToArray();
                var same = new int[worlds.Length];
                var held = worlds.Select(w => bones.Select(b => w[b] * GunInverse(w, scene.Weapon)).ToArray()).ToArray();
                for (var f = 0; f < worlds.Length; f++)
                {
                    same[f] = f;
                    for (var g = 0; g < f && same[f] == f; g++)
                        if (same[g] == g && Enumerable.Range(0, bones.Length).All(i => Alike(held[f][i], held[g][i]))) same[f] = g;
                }
                return same;
            }
            var same = Same(limb);
            var frames = new Frame[worlds.Length];
            var own = Enumerable.Range(0, worlds.Length).Where(f => same[f] == f).ToArray();
            foreach (var f in own) frames[f] = Measure(scene, limb, samples, trigger, worlds[f], triggerHand);
            for (var f = 0; f < worlds.Length; f++) frames[f] = frames[same[f]];
            // The support hand's gaps, to the gun or the other hand: that one moves too (its finger pulls the trigger).
            var support = new (float[] Gap, bool[] OnHand, float[] Slot)[worlds.Length];
            if (!triggerHand)
            {
                var both = Same(scene.Left, scene.Right);
                for (var f = 0; f < worlds.Length; f++) support[f] = both[f] == f ? Support(scene, limb, samples, worlds[f], frames[f].Gap, frames[f].Slot) : support[both[f]];
            }
            var side = limb.Left ? "left" : "right";
            void Add(string what, float limit, Func<Frame, float> of, Func<Frame, Vector3>? at = null, bool under = false)
            {
                var worst = 0;
                for (var f = 1; f < frames.Length; f++)
                    if (under ? of(frames[f]) < of(frames[worst]) : of(frames[f]) > of(frames[worst])) worst = f;
                var value = of(frames[worst]);
                var fail = float.IsNaN(value) || (under ? value < limit : value > limit);
                var where = at == null ? "" : Mm(at(frames[worst]));
                rows.Add(new HoldRow { Clip = name, Side = side, What = what, Value = value, Limit = limit, Frame = worst, Level = fail ? "fail" : "pass", Where = where });
            }
            Add("deep palm", Deep, f => f.Deep[0], f => f.DeepAt[0]);
            for (var d = 0; d < 5; d++)
            {
                var digit = d;
                Add($"deep {Digits[d]}", Deep, f => f.Deep[digit + 1], f => f.DeepAt[digit + 1]);
            }
            void Of(string what, float limit, Func<int, float> of, bool under = false)
            {
                var told = Enumerable.Range(0, worlds.Length).Where(f => !float.IsNaN(of(f))).ToArray();
                if (told.Length == 0) return;
                var worst = under ? told.MinBy(of) : told.MaxBy(of);
                var value = of(worst);
                rows.Add(new HoldRow { Clip = name, Side = side, What = what, Value = value, Limit = limit, Frame = worst, Level = (under ? value < limit : value > limit) ? "fail" : "pass" });
            }
            for (var d = 2; d < 5; d++)
            {
                var finger = d - 1;
                Of($"tip {Digits[d]}", Tip, f => triggerHand ? frames[f].Slot[finger] : support[f].Slot[finger]);
            }
            if (!triggerHand)
            {
                Of("thumb lies", ThumbLies, f => Lying(support[f].Slot), under: true);
                Of("hand across", HandAcross, f => support[f].OnHand[0] ? float.NaN : HandLine(scene, limb, worlds[f]));
                Of("wrist sideways", WristSideways, f => support[f].OnHand[0] ? float.NaN : MathF.Abs(ArmScan.Read(scene, limb, worlds[f]).Dev));
                Of("arm out", ArmOut, f => Out(scene, limb, worlds[f]));
                if (Pumped(scene))
                {
                    // Both sides of the pump: the thumb on the near one, the fingers on the far one. A bare tube
                    // (art.cfg's tube_hold names those clips) is thinner than a hand's arch.
                    var tube = Project.Current.Gun(scene.Gun).Tube is { Length: > 0 } ending && name.EndsWith(ending, StringComparison.Ordinal);
                    Of("air near", tube ? TubeAir : Air, f => frames[f].Air[0]);
                    Of("air far", tube ? TubeAir : Air, f => frames[f].Air.Skip(1).Max());
                    Of("palm carries", tube ? TubeCarries : PalmCarries, f => frames[f].Carries, under: true);
                    Of("wrist back", WristBack, f => -ArmScan.Read(scene, limb, worlds[f]).Flex, under: true);
                    Of("wrist aside", WristAside, f => Aside(scene, limb, worlds[f]));
                }
                var aimed = name.EndsWith("_aim", StringComparison.Ordinal);
                if (aimed || name.Contains("_idle", StringComparison.Ordinal)) Of("arm picture", aimed ? ArmPictureAimed : ArmPicture, f => Picture(scene, limb, worlds[f]));
            }
            if (triggerHand)
            {
                if (trigger == null)
                {
                    rows.Add(new HoldRow { Clip = name, Side = side, What = "trigger", Value = float.NaN, Level = "fail", Where = "no trigger found: name it, `socket trigger { position x y z }` in the gun's sockets" });
                    continue;
                }
                Add("pad", Pad, f => f.Pad, f => f.PadAt);
                Add("past", Past, f => f.Past, f => f.PastAt);
                Add("guard", Guard, f => f.Guard, f => f.GuardAt);
                Add("through", Through, f => f.Through, f => f.ThroughAt);
                Add("thumb far", ThumbFar, f => f.ThumbFar, under: true);
                Add("thumb seen", ThumbSeen, f => f.ThumbSeen, under: true);
            }
            else
            {
                for (var d = 0; d < 6; d++)
                {
                    var worst = 0;
                    for (var f = 1; f < support.Length; f++)
                        if (support[f].Gap[d] > support[worst].Gap[d]) worst = f;
                    var value = support[worst].Gap[d];
                    rows.Add(new HoldRow { Clip = name, Side = side, What = $"gap {(d == 0 ? "palm" : Digits[d - 1])}", Value = value, Limit = Gap, Frame = worst, Level = value > Gap ? "fail" : "pass", Where = support[worst].OnHand[d] ? "off the other hand" : "" });
                }
            }
            if (trace == null) continue;
            trace($"{name} {side}: frame  deep mm (palm thumb index middle ring little)  {(triggerHand ? "pad  past  guard  through  thumb far  seen" : "gap mm, * to the other hand (palm thumb index middle ring little)")}");
            for (var f = 0; f < frames.Length; f++)
            {
                var x = frames[f];
                var tail = triggerHand ? $"{x.Pad,5:0.0}{x.Past,6:0.0}{x.Guard,7:0.0}{x.Through,9:0.0}{x.ThumbFar * 100,10:0}%{x.ThumbSeen * 100,5:0}%" : string.Join(' ', support[f].Gap.Select((g, d) => $"{g,5:0.0}{(support[f].OnHand[d] ? '*' : ' ')}"));
                trace($"{f,4}  {string.Join(' ', x.Deep.Select(d => $"{d,5:0.0}"))}   {tail}{(triggerHand ? "" : $"   air under it {string.Join(' ', x.Air.Select(d => $"{d,5:0.0}"))}")}");
            }
        }
        return rows;
    }

    // Within a twentieth of a millimetre (or `off` metres), and as little turned.
    public static bool Alike(Matrix4x4 a, Matrix4x4 b, float off = 5e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                if (MathF.Abs(a[r, c] - b[r, c]) > off) return false;
        return true;
    }

    private static readonly Dictionary<(ArmsScene, bool, float), Samples> _samples = [];

    public static Samples SamplesOf(ArmsScene scene, ArmsScene.Limb limb, float spacing = Spacing)
    {
        lock (_samples)
        {
            if (!_samples.TryGetValue((scene, limb.Left, spacing), out var samples)) _samples[(scene, limb.Left, spacing)] = samples = Sample(scene, limb, spacing);
            return samples;
        }
    }

    private static string Mm(Vector3 p) => FormattableString.Invariant($"at {p.X * 1000:0} {p.Y * 1000:0} {p.Z * 1000:0} mm");

    public static string Unit(string what) => Share(what) ? "%" : what.StartsWith("arm", StringComparison.Ordinal) || what is "wrist back" or "wrist sideways" or "hand across" or "outline" or "outline back" ? "deg" : what == "light" ? "mm2" : "mm";

    private static bool Share(string what) => (what.StartsWith("thumb", StringComparison.Ordinal) && what != "thumb end") || what == "palm carries";

    public static string Show(HoldRow r) => float.IsNaN(r.Value) ? "-" : Share(r.What) ? $"{r.Value * 100:0}%" : $"{r.Value:0.0}";

    // A clip and hand a line: each row's value, a fail marked `!` with its frame.
    public static string Table(IReadOnlyList<HoldRow> rows)
    {
        var sb = new StringBuilder();
        foreach (var group in rows.GroupBy(r => (r.Clip, r.Side)))
        {
            sb.Append($"{group.Key.Clip,-24}{group.Key.Side,-6}");
            foreach (var r in group) sb.Append($"  {r.What} {(r.Level == "fail" ? "!" : "")}{Show(r)}{(r.Level == "fail" && r.Frame > 0 ? $"@{r.Frame}" : "")}");
            sb.AppendLine();
        }
        sb.Append($"{rows.Count(r => r.Level == "fail")} fail of {rows.Count} (limits: deep {Deep} mm, pad {Pad}, past {Past}, guard {Guard}, through {Through}, thumb far {ThumbFar * 100:0}%, seen {ThumbSeen * 100:0}%, support gap {Gap} mm, tip {Tip}, thumb lies {ThumbLies * 100:0}%, hand across {HandAcross} degrees, wrist sideways {WristSideways}, light {ArmsLight.Light} mm2, thumb end {ArmsThumb.End} mm, outline {ArmsThumb.Outline} degrees, index {ArmsThumb.IndexWide} mm, outline back {ArmsThumb.OutlineBack} degrees, arm out {ArmOut} degrees, in the picture {ArmPicture}, aimed {ArmPictureAimed}; a pump gun's palm carries {PalmCarries * 100:0}%, on the bare tube {TubeCarries * 100:0}%, wrist back {WristBack} degrees, aside {WristAside} mm, the arch under its thumb and its fingers {Air} mm, on the tube {TubeAir})");
        return sb.ToString();
    }

    public static JsonArray Json(IEnumerable<HoldRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["clip"] = r.Clip, ["arm"] = r.Side, ["what"] = r.What, ["value"] = float.IsNaN(r.Value) ? null : MathF.Round(r.Value, 2), ["limit"] = r.Limit, ["frame"] = r.Frame, ["level"] = r.Level, ["where"] = r.Where,
    })]);
}
