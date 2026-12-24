//
//  A clip to body keys and back (README "Body keys"; `clip keys`, `clip build`).
//
//  Keys: every frame read as a BodyFrame (BodyPose.Read), each track's numbers kept continuous,
//  then the fewest frames that hold each number within its tolerance (BodyKeys.Reduce): markers,
//  and a foot's plant starts and ends, are always keys. A foot is planted where its ball (the toe
//  joint) is on the clip's lowest ground and still against the ground (in a clip played in place,
//  the ground runs back at root_speed). A held prop on a hand, given as the weapon, replaces that
//  hand's track; the other hand, when it stays on the weapon, becomes a grip.
//
//  Build: each frame's numbers from the curves; a planted foot's ball locked where it came down,
//  carried back at root_speed, and the step after it eased back onto its keys; then BodyPose.Solve,
//  and the .anim written as `clip` writes one (RigMath.WriteClip: reduced keys, checked to 0.5 mm).
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Body;

public sealed record BodyWeapon(string Name, int Hand, Matrix4x4 Local);

public sealed class BodyClip
{
    public BodyRig Rig = null!;
    public List<Matrix4x4[]> World = [];
    public double Fps = 24, RootSpeed;
    public int End => World.Count - 1;
    public bool? Loop;
    public string? Direction;
    public List<(string Name, double Frame)> Markers = [];
    public string Path = "";

    public static BodyClip Load(BodyRig rig, ClipFile clip)
    {
        var game = new GameClip(rig.Bones, clip.Path, clip.Layer);
        var anim = RigMath.ReadAnim(clip.Path);
        var o = new BodyClip { Rig = rig, Fps = anim.Fps, RootSpeed = anim.RootSpeed, Loop = anim.Loop, Path = clip.Path, Markers = ClipSource.ReadMarkers(clip.Path) };
        var header = NoZ.KdlDocument.Parse(File.ReadAllText(clip.Path), clip.Path).Node("anim");
        if (header != null && header.HasProp("direction")) o.Direction = header.PropString("direction", "");
        for (var f = 0; f <= anim.End; f++) o.World.Add(game.World(f));
        return o;
    }

    public static Vector3 Ahead(string? direction) => direction switch
    {
        null or "" or "forward" => Vector3.UnitZ, "back" => -Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX,
        _ => throw new ArgumentException($"direction={direction}: forward, back, left or right"),
    };

    // ---- the clip to keys ----

    public sealed class KeysResult
    {
        public BodyKeys Keys = new();
        public List<string> Notes = [];
        public bool Closed;                 // a loop whose last frame is its first
        public int Refined;                 // keys added where the body built from them strayed
        public int Overrides;               // fingers and toes keyed as bones, over their curls
    }

    public static KeysResult ToKeys(BodyClip clip, string meshLabel, string clipLabel, BodyWeapon? weapon, bool plants = true, float tolerance = 1)
    {
        var rig = clip.Rig;
        var n = clip.World.Count;
        var result = new KeysResult();
        var keys = result.Keys;
        keys.Mesh = meshLabel;
        keys.Clip = clipLabel;
        keys.Fps = clip.Fps;
        keys.End = n - 1;
        keys.Loop = clip.Loop;
        keys.RootSpeed = clip.RootSpeed;
        keys.Direction = clip.Direction;
        keys.Markers = [.. clip.Markers];
        result.Closed = clip.Loop == true && n > 2 && Compare(rig, [clip.World[0]], [clip.World[^1]]).BodyCm < 1.0f;
        if (clip.Loop == true && !result.Closed)
        {
            keys.Open = true;
            result.Notes.Add("the loop's last frame is not its first: its curves are not wrapped (seam=open: the seam stays as the clip has it)");
        }
        var period = keys.Period;
        var forced = new HashSet<int>(clip.Markers.Select(m => (int)Math.Round(m.Frame)).Where(f => f >= 0 && f < n));

        // What the hands and toes hold throughout, as written (rounded), then every frame read on it.
        var shapes = BodyShapes.From(rig, clip.World[0]);
        var shapeLines = new List<(string Joint, Vector3 Turn)>[2];
        for (var s = 0; s < 2; s++)
        {
            shapeLines[s] = [];
            foreach (var j in rig.Arms[s].Fingers.SelectMany(x => x))
            {
                var e = RigMath.ToEulerXyz(shapes.Finger[j]);
                e = new Vector3(BodyKeys.Round(e.X, 'b'), BodyKeys.Round(e.Y, 'b'), BodyKeys.Round(e.Z, 'b'));
                shapes.Finger[j] = RigMath.EulerXyz(e);
                if (e.Length() > 0.05f) shapeLines[s].Add((rig.Short[j], e));
            }
        }
        var toeShape = new Vector3[2];
        for (var s = 0; s < 2; s++)
        {
            var e = BodyMath.ToYpr(shapes.Toe[s]);
            toeShape[s] = new Vector3(BodyKeys.Round(e.X, 'a'), BodyKeys.Round(e.Y, 'a'), BodyKeys.Round(e.Z, 'a'));
            shapes.Toe[s] = BodyMath.Ypr(toeShape[s]);
        }
        var frames = new List<BodyFrame>();
        foreach (var w in clip.World) frames.Add(BodyPose.Read(rig, w, frames.Count > 0 ? frames[^1] : null, shapes));

        // Shares of the spine and the neck, from the clip.
        var spineShare = new float[rig.Spine.Length - 1];
        for (var i = 0; i < spineShare.Length; i++)
        {
            double num = 0, den = 0;
            foreach (var w in clip.World)
            {
                var (q, _) = BodyPose.Split(w);
                var dh = q[rig.Hips] * Quaternion.Inverse(rig.RestQ[rig.Hips]);
                var rel = BodyMath.Log(Quaternion.Inverse(dh) * q[rig.Spine[^1]] * Quaternion.Inverse(rig.RestQ[rig.Spine[^1]]));
                var mid = BodyMath.Log(Quaternion.Inverse(dh) * q[rig.Spine[i]] * Quaternion.Inverse(rig.RestQ[rig.Spine[i]]));
                num += Vector3.Dot(mid, rel);
                den += rel.LengthSquared();
            }
            spineShare[i] = (float)Math.Round(den > 25 * n ? Math.Clamp(num / den, 0, 1.5) : (i + 1.0) / rig.Spine.Length, 3);
        }
        var neckShare = 0.45f;
        if (rig.Neck >= 0)
        {
            double num = 0, den = 0;
            foreach (var w in clip.World)
            {
                var (q, _) = BodyPose.Split(w);
                var dc = q[rig.Spine[^1]] * Quaternion.Inverse(rig.RestQ[rig.Spine[^1]]);
                var rel = BodyMath.Log(Quaternion.Inverse(dc) * q[rig.Head] * Quaternion.Inverse(rig.RestQ[rig.Head]));
                var mid = BodyMath.Log(Quaternion.Inverse(dc) * q[rig.Neck] * Quaternion.Inverse(rig.RestQ[rig.Neck]));
                num += Vector3.Dot(mid, rel);
                den += rel.LengthSquared();
            }
            if (den > 25 * n) neckShare = (float)Math.Round(Math.Clamp(num / den, 0, 1.5), 3);
        }

        // The weapon: its frame each frame; the other hand's grip on it when it stays on.
        float[][]? weaponValues = null;
        var gripped = -1;
        (Vector3 At, Vector3 Turn)? grip = null;
        if (weapon != null)
        {
            var hand = weapon.Hand == 0 ? rig.Arms[0].End : rig.Arms[1].End;
            var other = weapon.Hand == 0 ? rig.Arms[1].End : rig.Arms[0].End;
            weaponValues = new float[n][];
            Vector3? near = null;
            var gs = new List<(Vector3 P, Quaternion Q)>();
            for (var f = 0; f < n; f++)
            {
                var ww = weapon.Local * clip.World[f][hand];
                var ypr = BodyMath.ToYpr(BodyMath.Rotation(ww), near);
                near = ypr;
                weaponValues[f] = [ww.M41, ww.M42, ww.M43, ypr.X, ypr.Y, ypr.Z];
                Matrix4x4.Invert(ww, out var inv);
                var g = clip.World[f][other] * inv;
                gs.Add((g.Translation, BodyMath.Rotation(g)));
            }
            var meanP = gs.Aggregate(Vector3.Zero, (a, g) => a + g.P) / n;
            var sum = new Quaternion(0, 0, 0, 0);
            foreach (var g in gs)
            {
                var q = Quaternion.Dot(g.Q, gs[0].Q) < 0 ? Quaternion.Negate(g.Q) : g.Q;
                sum = new Quaternion(sum.X + q.X, sum.Y + q.Y, sum.Z + q.Z, sum.W + q.W);
            }
            var meanQ = Quaternion.Normalize(sum);
            var offCm = gs.Max(g => (g.P - meanP).Length()) * 100;
            var offDeg = gs.Max(g => BodyMath.Angle(g.Q, meanQ));
            if (offCm <= 1.5f && offDeg <= 5)
            {
                gripped = weapon.Hand == 0 ? 1 : 0;
                var t = BodyMath.ToYpr(meanQ);
                grip = (new Vector3(BodyKeys.Round(meanP.X, 'p'), BodyKeys.Round(meanP.Y, 'p'), BodyKeys.Round(meanP.Z, 'p')), new Vector3(BodyKeys.Round(t.X, 'a'), BodyKeys.Round(t.Y, 'a'), BodyKeys.Round(t.Z, 'a')));
                result.Notes.Add($"the {(gripped == 0 ? "left" : "right")} hand stays on the weapon (within {offCm:0.0} cm, {offDeg:0.0} degrees): a grip");
            }
            else result.Notes.Add($"the {(weapon.Hand == 0 ? "right" : "left")} hand leaves the weapon ({offCm:0.0} cm, {offDeg:0.0} degrees off its mean hold): its own track");
        }

        // Every track's numbers at every frame (rounded as written), and its first choice of keys.
        var full = new Dictionary<BodyTrack, float[][]>();
        void Add(string name, float[][] values, string arg = "", Dictionary<string, string>? props = null, List<(int, int)>? plantList = null)
        {
            var kinds = BodyTrack.KindsOf(name, values[0].Length);
            values = values.Select(v => v.Select((x, c) => BodyKeys.Round(x, kinds[c])).ToArray()).ToArray();
            var force = new HashSet<int>(forced);
            if (plantList != null) foreach (var (a, b) in plantList) { force.Add(a); force.Add(b); }
            var at = BodyKeys.Reduce(values, kinds, force, period, tolerance);
            if (period > 0) at.Remove(n - 1);
            var t = new BodyTrack { Name = name, Arg = arg, Kinds = kinds, Props = props ?? new(StringComparer.Ordinal) };
            foreach (var f in at)
            {
                t.Frames.Add(f);
                t.Values.Add(values[f]);
            }
            if (plantList != null) t.Plants.AddRange(plantList);
            keys.Tracks.Add(t);
            full[t] = values;
        }

        float[][] Each(Func<int, float[]> of) => Enumerable.Range(0, n).Select(of).ToArray();
        float[][] Turns(Func<BodyFrame, Quaternion> of)
        {
            var o = new float[n][];
            Vector3? near = null;
            for (var f = 0; f < n; f++)
            {
                var v = BodyMath.ToYpr(of(frames[f]), near);
                near = v;
                o[f] = [v.X, v.Y, v.Z];
            }
            return o;
        }
        static float[] Cat(params float[][] parts) => parts.SelectMany(p => p).ToArray();
        static float[] V(Vector3 v) => [v.X, v.Y, v.Z];
        static bool Moves(float[][] values, float limit) => values.Any(v => v.Any(x => MathF.Abs(x) > limit));

        var hipsTurns = Turns(f => f.Hips);
        Add("hips", Each(f => Cat(V(frames[f].HipsAt), hipsTurns[f])));
        var chestProps = new Dictionary<string, string>(StringComparer.Ordinal);
        if (spineShare.Length > 0) chestProps["share"] = string.Join(' ', spineShare.Select(s => BodyNum(s)));
        Add("chest", Turns(f => f.Chest), props: chestProps);
        var headProps = new Dictionary<string, string>(StringComparer.Ordinal);
        if (rig.Neck >= 0) headProps["share"] = BodyNum(neckShare);
        Add("head", Turns(f => f.Head), props: headProps);
        if (weaponValues != null)
        {
            var props = new Dictionary<string, string>(StringComparer.Ordinal) { ["hand"] = weapon!.Hand == 0 ? "left" : "right" };
            Add("weapon", weaponValues, weapon.Name, props);
            if (grip is { } g) keys.Tracks[^1].Grips.Add((gripped == 0 ? "left" : "right", g.At, g.Turn));
        }
        for (var s = 0; s < 2; s++)
        {
            var side = s == 0 ? "l" : "r";
            var arm = rig.Arms[s];
            var sh = Turns(f => f.Arms[s].Clavicle);
            if (arm.Clavicle >= 0 && Moves(sh, 0.4f)) Add("shoulder_" + side, sh);
            var held = weapon != null && (weapon.Hand == s || gripped == s);
            if (!held)
            {
                var turns = Turns(f => f.Arms[s].Turn);
                Add("hand_" + side, Each(f => Cat(V(frames[f].Arms[s].End), turns[f])));
            }
            Add("elbow_" + side, Each(f => Cat(V(frames[f].Arms[s].Pole), [frames[f].Arms[s].Roll, frames[f].Arms[s].Twist])));
            if (arm.Fingers.Any(x => x.Length > 0))
            {
                var fingers = Each(f => (float[])frames[f].Arms[s].Fingers.Clone());
                if (Moves(fingers, 1) || shapeLines[s].Count > 0)
                {
                    Add("fingers_" + side, fingers);
                    keys.Tracks[^1].Shapes.AddRange(shapeLines[s]);
                }
            }
        }
        for (var s = 0; s < 2; s++)
        {
            var side = s == 0 ? "l" : "r";
            var turns = Turns(f => f.Legs[s].Turn);
            var spans = plants ? Plants(clip, s, period > 0) : [];
            var props = new Dictionary<string, string>(StringComparer.Ordinal);
            if (toeShape[s].Length() > 0.05f) props["toe_shape"] = $"{BodyNum(toeShape[s].X)} {BodyNum(toeShape[s].Y)} {BodyNum(toeShape[s].Z)}";
            Add("foot_" + side, Each(f => Cat(V(frames[f].Legs[s].End), turns[f], [frames[f].Legs[s].Toe])), props: props, plantList: spans);
            Add("knee_" + side, Each(f => Cat(V(frames[f].Legs[s].Pole), [frames[f].Legs[s].Roll, frames[f].Legs[s].Twist])));
        }
        for (var j = 0; j < rig.Bones.Count; j++)
        {
            if (rig.Driven[j]) continue;
            var values = new float[n][];
            Vector3? near = null;
            var moved = false;
            var offset = false;
            for (var f = 0; f < n; f++)
            {
                var e = RigMath.ToEulerXyz(frames[f].Other[j], near);
                near = e;
                var t = frames[f].OtherT[j];
                values[f] = [e.X, e.Y, e.Z, t.X, t.Y, t.Z];
                if (BodyMath.Angle(frames[f].Other[j], Quaternion.Identity) > 0.4f) moved = true;
                if (t.Length() > 0.001f) offset = true;
            }
            if (!moved && !offset) continue;
            if (!offset) values = values.Select(v => v[..3]).ToArray();
            Add("bone", values, rig.Bones[j].Name);
        }

        // A finger or toe whose turn its curl can't carry (it turns about more than its curl axis),
        // or a spine or neck joint not turning as its share: its own `bone` track over the rule,
        // the first of a chain each pass.
        for (var pass = 0; pass < 5; pass++)
        {
            var every = BuildEvery(rig, keys, full, weapon);
            var over = new List<int>();
            // Small misses of the shares carried up into a straight arm can still put an elbow off:
            // then the whole spine and neck are keyed as bones.
            if (pass == 4)
            {
                var fingerJoints = new HashSet<int>(rig.Arms.SelectMany(a => a.Fingers.SelectMany(x => x)));
                var off = 0f;
                for (var f = 0; f < n; f++)
                    for (var j = 0; j < rig.Bones.Count; j++)
                        if (rig.Driven[j] && !fingerJoints.Contains(j)) off = MathF.Max(off, (every[f][j].Translation - clip.World[f][j].Translation).Length() * 100);
                if (off <= AimCm * tolerance) break;
                over = rig.Spine[..^1].Append(rig.Neck).Where(j => j >= 0 && keys.Track("bone", rig.Bones[j].Name) == null).ToList();
                goto Keyed;
            }
            for (var j = 0; j < rig.Bones.Count; j++)
            {
                if (!rig.Overridable(j) || keys.Track("bone", rig.Bones[j].Name) != null) continue;
                var finger = rig.Arms.Any(a => a.Fingers.Any(x => x.Contains(j)));
                var worst = 0f;
                for (var f = 0; f < n; f++)
                {
                    var deg = BodyMath.Angle(BodyMath.Rotation(every[f][j]), BodyMath.Rotation(clip.World[f][j]));
                    // A spine or neck joint's turn moves the chest or head above it: its children's places count.
                    var cm = 0f;
                    if (!finger) foreach (var c in Children(rig, j)) cm = MathF.Max(cm, (every[f][c].Translation - clip.World[f][c].Translation).Length() * 100);
                    worst = MathF.Max(worst, finger ? deg / AimFingerDegrees : MathF.Max(deg / AimDegrees, cm / AimCm));
                }
                if (worst > tolerance) over.Add(j);
            }
            // Only the first of a chain each pass: its children move with it.
            over = over.Where(j => !over.Contains(rig.Bones[j].ParentIndex)).ToList();
            if (over.Count == 0) { pass = 3; continue; }
        Keyed:
            if (over.Count == 0) break;
            foreach (var j in over)
            {
                var values = new float[n][];
                Vector3? near = null;
                for (var f = 0; f < n; f++)
                {
                    var e = RigMath.ToEulerXyz(frames[f].Other[j], near);
                    near = e;
                    values[f] = [e.X, e.Y, e.Z];
                }
                Add("bone", values, rig.Bones[j].Name);
            }
            result.Overrides += over.Count;
        }

        // Then keys where the body built from them still strays: the worst joint's frame added to
        // the tracks that move it, until every joint is within the aim (or no track can take more).
        result.Refined = Refine(rig, keys, full, weapon, tolerance);
        keys.Notes.Add($"Body keys of {clipLabel} on {meshLabel} (MeshConvert clip keys; README \"Body keys\"). Metres and degrees, his model space:");
        keys.Notes.Add("x his left, y up, z forward; turns yaw pitch roll from rest. `clip build <mesh> <this file>` makes the .anim.");
        return result;
    }

    private static IEnumerable<int> Children(BodyRig rig, int j)
    {
        for (var c = 0; c < rig.Bones.Count; c++) if (rig.Bones[c].ParentIndex == j) yield return c;
    }

    // What the keys aim at, joint by joint, against the clip read on every frame.
    public const float AimCm = 0.6f, AimDegrees = 2f, AimFingerDegrees = 5f;

    private static int Refine(BodyRig rig, BodyKeys keys, Dictionary<BodyTrack, float[][]> full, BodyWeapon? weapon, float tolerance)
    {
        var n = keys.End + 1;
        var period = keys.Period;
        var added = 0;
        var blocked = new HashSet<(int, int)>();
        var fingers = new HashSet<int>(rig.Arms.SelectMany(a => a.Fingers.SelectMany(x => x)));
        var truth = BuildEvery(rig, keys, full, weapon);
        for (var round = 0; round < 4 * n; round++)
        {
            var built = Build(rig, keys, weapon, lockFeet: false).World;
            float worst = 1;
            (int F, int J) at = (-1, -1);
            for (var f = 0; f < n; f++)
                for (var j = 0; j < rig.Bones.Count; j++)
                {
                    if (blocked.Contains((f, j))) continue;
                    var cm = (built[f][j].Translation - truth[f][j].Translation).Length() * 100;
                    var deg = BodyMath.Angle(BodyMath.Rotation(built[f][j]), BodyMath.Rotation(truth[f][j]));
                    var e = fingers.Contains(j) ? deg / (AimFingerDegrees * tolerance) : MathF.Max(cm / (AimCm * tolerance), deg / (AimDegrees * tolerance));
                    if (e > worst) { worst = e; at = (f, j); }
                }
            if (at.F < 0) break;
            var changed = false;
            var frame = period > 0 && at.F == n - 1 ? 0 : at.F;
            foreach (var t in TracksMoving(rig, keys, at.J))
            {
                if (t.Frames.Contains(frame)) continue;
                var i = t.Frames.FindIndex(x => x > frame);
                if (i < 0) i = t.Frames.Count;
                t.Frames.Insert(i, frame);
                t.Values.Insert(i, full[t][frame]);
                changed = true;
                added++;
            }
            if (!changed) blocked.Add(at);
        }
        return added;
    }

    // The body when every frame is a key: what the keys aim at (the shapes, shares and roundings
    // already in it, so only the curves between keys are measured).
    private static List<Matrix4x4[]> BuildEvery(BodyRig rig, BodyKeys keys, Dictionary<BodyTrack, float[][]> full, BodyWeapon? weapon)
    {
        var copy = new BodyKeys { Mesh = keys.Mesh, Fps = keys.Fps, End = keys.End, Loop = keys.Loop, Open = keys.Open, RootSpeed = keys.RootSpeed, Direction = keys.Direction, Markers = keys.Markers };
        foreach (var t in keys.Tracks)
        {
            var c = new BodyTrack { Name = t.Name, Arg = t.Arg, Kinds = t.Kinds, Props = t.Props, Grips = t.Grips, Shapes = t.Shapes, Plants = t.Plants };
            var values = full[t];
            for (var f = 0; f < values.Length; f++)
            {
                if (keys.Period > 0 && f == values.Length - 1) continue;
                c.Frames.Add(f);
                c.Values.Add(values[f]);
            }
            copy.Tracks.Add(c);
        }
        return Build(rig, copy, weapon, lockFeet: false).World;
    }

    // The tracks whose numbers move a joint: those of the first joint at or above it the body
    // drives, and the `bone` tracks on the way.
    private static List<BodyTrack> TracksMoving(BodyRig rig, BodyKeys keys, int joint)
    {
        var names = new List<(string Name, string Arg)>();
        for (var b = joint; b >= 0; b = rig.Bones[b].ParentIndex) names.Add(("bone", rig.Bones[b].Name));
        var j = joint;
        while (j >= 0 && !rig.Driven[j]) j = rig.Bones[j].ParentIndex;
        if (j >= 0 && rig.Overridable(j) && keys.Track("bone", rig.Bones[j].Name) != null) return keys.Tracks.Where(t => t.Name == "bone" && names.Contains(("bone", t.Arg))).ToList();
        void Add(string name) => names.Add((name, ""));
        Add("hips");        // everything hangs from the hips
        if (rig.Spine.Contains(j)) { Add("hips"); Add("chest"); }
        if (j >= 0 && (j == rig.Neck || j == rig.Head)) { Add("chest"); Add("head"); }
        for (var s = 0; s < 2; s++)
        {
            var side = s == 0 ? "_l" : "_r";
            var arm = rig.Arms[s];
            var leg = rig.Legs[s];
            if (j >= 0 && j == arm.Clavicle) { Add("chest"); Add("shoulder" + side); }
            if (j == arm.Root || j == arm.Mid || j == arm.End) { Add("chest"); Add("shoulder" + side); Add("hand" + side); Add("elbow" + side); Add("weapon"); }
            if (arm.Fingers.Any(x => x.Contains(j))) { Add("fingers" + side); Add("hand" + side); Add("weapon"); }
            if (j == leg.Root || j == leg.Mid || j == leg.End) { Add("hips"); Add("foot" + side); Add("knee" + side); }
            if (j >= 0 && j == leg.Toe) Add("foot" + side);
        }
        return keys.Tracks.Where(t => names.Any(x => x.Name == t.Name && (t.Name != "bone" || x.Arg == t.Arg))).ToList();
    }

    private static string BodyNum(float v) => Math.Round(v, 3).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    // ---- plants ----

    // Where a foot's ball is down: on the clip's lowest ground and still against the ground.
    public static List<(int From, int To)> Plants(BodyClip clip, int side, bool? wrap = null)
    {
        var rig = clip.Rig;
        var leg = rig.Legs[side];
        var ball = leg.Toe >= 0 ? leg.Toe : leg.End;
        var n = clip.World.Count;
        var loop = wrap ?? clip.Loop == true;
        var last = loop ? n - 1 : n;        // a loop's last frame is its first again
        var y = new float[last];
        var at = new Vector3[last];
        for (var f = 0; f < last; f++) { at[f] = clip.World[f][ball].Translation; y[f] = at[f].Y; }
        var ground = y.Min();
        var ahead = Ahead(clip.Direction) * (float)clip.RootSpeed;
        var down = new bool[last];
        for (var f = 0; f < last; f++)
        {
            int a = loop ? (f - 1 + last) % last : Math.Max(0, f - 1), b = loop ? (f + 1) % last : Math.Min(last - 1, f + 1);
            var v = (at[b] - at[a]) * (float)clip.Fps / Math.Max(1, b - a < 0 ? b - a + last : b - a) + ahead;
            down[f] = y[f] < ground + 0.015f * rig.Height && new Vector2(v.X, v.Z).Length() < 0.15f * rig.Height;
        }
        var shortest = Math.Max(2, (int)Math.Round(0.08 * clip.Fps));
        var spans = new List<(int, int)>();
        if (down.All(d => d)) return [(0, last - 1)];
        // Start at a frame that is up, so a run across a loop's seam is one run.
        var start = loop ? Array.IndexOf(down, false) : 0;
        var run = -1;
        for (var k = 0; k <= last; k++)
        {
            var f = (start + k) % last;
            var isDown = k < last && down[f];
            if (!loop && k == last) isDown = false;
            if (isDown && run < 0) run = k;
            if (!isDown && run >= 0)
            {
                if (k - run >= shortest) spans.Add(((start + run) % last, (start + k - 1) % last));
                run = -1;
            }
            if (!loop && k == last - 1 && run >= 0 && down[f])
            {
                if (last - run >= shortest) spans.Add((run, last - 1));
                run = -1;
                break;
            }
        }
        return spans;
    }

    // ---- keys to a clip ----

    public sealed class BuildResult
    {
        public List<Matrix4x4[]> World = [];
        public BodyLimits Limits = new();
        public float LockMovedCm;           // the most a plant's lock moved a foot off its keys
        public string LockAt = "";
        public float SlideCm;               // a planted ball's travel against the ground after the solve
        public string SlideAt = "";
        public List<string> Notes = [];
    }

    public static BuildResult Build(BodyRig rig, BodyKeys keys, BodyWeapon? weapon, bool lockFeet = true)
    {
        var result = new BuildResult();
        var n = keys.End + 1;
        var period = keys.Period;
        var frames = new BodyFrame[n];
        var spine = keys.Track("chest") is { } chest && chest.Props.TryGetValue("share", out var sh)
            ? sh.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray() : [];
        var neck = keys.Track("head") is { } head && head.Props.TryGetValue("share", out var ns) ? float.Parse(ns, System.Globalization.CultureInfo.InvariantCulture) : 0.45f;
        var weaponTrack = keys.Tracks.Find(t => t.Name == "weapon");
        if (weaponTrack != null && weapon == null) throw new ArgumentException($"the keys have a weapon \"{weaponTrack.Arg}\": the mesh lists no prop of that name on a hand (a kit that holds it)");
        var weaponHand = weaponTrack == null ? -1 : weaponTrack.Props.GetValueOrDefault("hand", "right") == "left" ? 0 : 1;
        for (var s = 0; s < 2; s++)
        {
            var side = s == 0 ? "l" : "r";
            var led = weaponHand == s || weaponTrack?.Grips.Any(g => g.Side == (s == 0 ? "left" : "right")) == true;
            if (!led && keys.Track("hand_" + side) == null) throw new ArgumentException($"no hand_{side} track and no weapon in that hand");
            if (keys.Track("foot_" + side) == null) throw new ArgumentException($"no foot_{side} track");
        }
        var others = keys.Tracks.Where(t => t.Name == "bone").Select(t => (Track: t, Bone: rig.Bones.FindIndex(b => b.Name == t.Arg || BodyRig.Bare(b.Name) == BodyRig.Bare(t.Arg)))).ToList();
        foreach (var (t, bone) in others)
            if (bone < 0) throw new ArgumentException($"bone \"{t.Arg}\": no such joint in the mesh");
            else if (rig.Driven[bone] && !rig.Overridable(bone)) throw new ArgumentException($"bone \"{t.Arg}\" is one the body's tracks drive (hips, spine, neck, head, limbs; a finger or toe may have one over its curl)");

        for (var f = 0; f < n; f++)
        {
            var bf = new BodyFrame { Other = new Quaternion[rig.Bones.Count], OtherT = new Vector3[rig.Bones.Count] };
            float[] Get(string name, float[] fallback) => keys.Track(name) is { } t ? t.At(f, period) : fallback;
            var hips = Get("hips", [0, 0, 0, 0, 0, 0]);
            bf.HipsAt = new Vector3(hips[0], hips[1], hips[2]);
            bf.Hips = BodyMath.Ypr(hips[3], hips[4], hips[5]);
            bf.Chest = Turn(Get("chest", [0, 0, 0]));
            bf.Head = Turn(Get("head", [0, 0, 0]));
            Matrix4x4? weaponWorld = null;
            if (weaponTrack != null)
            {
                var w = weaponTrack.At(f, period);
                weaponWorld = BodyMath.World(Turn(w[3..6]), new Vector3(w[0], w[1], w[2]));
            }
            for (var s = 0; s < 2; s++)
            {
                var side = s == 0 ? "l" : "r";
                var arm = bf.Arms[s];
                var limb = rig.Arms[s];
                arm.Clavicle = Turn(Get("shoulder_" + side, [0, 0, 0]));
                var gripLine = weaponTrack?.Grips.Find(g => g.Side == (s == 0 ? "left" : "right"));
                if (weaponWorld is { } ww && weaponHand == s)
                {
                    Matrix4x4.Invert(weapon!.Local, out var inv);
                    var hw = inv * ww;
                    arm.End = hw.Translation;
                    arm.Turn = Quaternion.Normalize(BodyMath.Rotation(hw) * Quaternion.Inverse(rig.RestQ[limb.End]));
                }
                else if (weaponWorld is { } gw && gripLine is { } g && !string.IsNullOrEmpty(g.Side))
                {
                    var hw = BodyMath.World(Turn([g.Turn.X, g.Turn.Y, g.Turn.Z]), g.At) * gw;
                    arm.End = hw.Translation;
                    arm.Turn = Quaternion.Normalize(BodyMath.Rotation(hw) * Quaternion.Inverse(rig.RestQ[limb.End]));
                }
                else
                {
                    var h = Get("hand_" + side, [0, 0, 0, 0, 0, 0]);
                    arm.End = new Vector3(h[0], h[1], h[2]);
                    arm.Turn = Turn(h[3..6]);
                }
                var e = Get("elbow_" + side, [0, 0, 0, 0, 0]);
                arm.Pole = keys.Track("elbow_" + side) != null ? new Vector3(e[0], e[1], e[2]) : Vector3.Transform(limb.Bend, bf.Chest);
                arm.Roll = e[3];
                arm.Twist = e[4];
                arm.Fingers = Get("fingers_" + side, [0, 0, 0, 0, 0]);
                var leg = bf.Legs[s];
                var foot = Get("foot_" + side, [0, 0, 0, 0, 0, 0, 0]);
                leg.End = new Vector3(foot[0], foot[1], foot[2]);
                leg.Turn = Turn(foot[3..6]);
                leg.Toe = foot[6];
                var k = Get("knee_" + side, [0, 0, 0, 0, 0]);
                leg.Pole = keys.Track("knee_" + side) != null ? new Vector3(k[0], k[1], k[2]) : Vector3.Transform(rig.Legs[s].Bend, bf.Hips);
                leg.Roll = k[3];
                leg.Twist = k[4];
            }
            foreach (var (t, bone) in others)
            {
                var v = t.At(f, period);
                bf.Other[bone] = RigMath.EulerXyz(new Vector3(v[0], v[1], v[2]));
                if (v.Length >= 6) bf.OtherT[bone] = new Vector3(v[3], v[4], v[5]);
            }
            frames[f] = bf;
        }

        // Planted feet: the ball locked where it came down, carried back with the ground.
        var ahead = BodyClip.Ahead(keys.Direction) * (float)keys.RootSpeed;
        for (var s = 0; s < 2 && lockFeet; s++)
        {
            var track = keys.Track(s == 0 ? "foot_l" : "foot_r")!;
            if (track.Plants.Count == 0) continue;
            var leg = rig.Legs[s];
            var ballOffset = leg.Toe >= 0 ? rig.RestHead[leg.Toe] - rig.RestHead[leg.End] : Vector3.Zero;
            var last = period > 0 ? n - 1 : n;
            var locked = new Vector3?[last];
            foreach (var (a, b) in track.Plants)
            {
                if (a < 0 || a >= last || b < 0 || b >= last) throw new ArgumentException($"{track.Name}: plant {a} {b} outside 0..{last - 1}");
                if (b < a && period <= 0) throw new ArgumentException($"{track.Name}: plant {a} {b}: only a loop's plant wraps");
                var len = b >= a ? b - a : b + last - a;
                var start = frames[a].Legs[s].End + Vector3.Transform(ballOffset, frames[a].Legs[s].Turn);
                for (var k = 0; k <= len; k++)
                {
                    var f = (a + k) % last;
                    var ball = start - ahead * (float)(k / keys.Fps);
                    locked[f] = ball - Vector3.Transform(ballOffset, frames[f].Legs[s].Turn);
                }
            }
            // Each frame: locked, or eased from the last plant's end error back to its keys by the next plant.
            var error = new Vector3[last];
            for (var f = 0; f < last; f++)
                if (locked[f] is { } l) error[f] = l - frames[f].Legs[s].End;
            var moved = 0f;
            var movedAt = "";
            var adjusted = new Vector3[last];
            for (var f = 0; f < last; f++)
            {
                if (locked[f] is { } l) { adjusted[f] = l; continue; }
                // The plant before and after this frame (a loop's wrap round).
                int back = -1, ahead2 = -1;
                for (var k = 1; k < last && back < 0; k++)
                {
                    var g = f - k;
                    if (g < 0) { if (period <= 0) break; g += last; }
                    if (locked[g] != null) back = k;
                }
                for (var k = 1; k < last && ahead2 < 0; k++)
                {
                    var g = f + k;
                    if (g >= last) { if (period <= 0) break; g -= last; }
                    if (locked[g] != null) ahead2 = k;
                }
                // A plant starts on its keys (no error) and ends off them by what the keys slid: the
                // step after it takes that back, eased, by the next plant (or the clip's end).
                if (back < 0) { adjusted[f] = frames[f].Legs[s].End; continue; }
                var from = error[(f - back + last) % last];
                var rest = ahead2 > 0 ? ahead2 : last - f;
                var t = back / (float)(back + rest);
                var ease = t * t * (3 - 2 * t);
                adjusted[f] = frames[f].Legs[s].End + from * (1 - ease);
            }
            for (var f = 0; f < last; f++)
            {
                var d = (adjusted[f] - frames[f].Legs[s].End).Length() * 100;
                if (d > moved) { moved = d; movedAt = $"{track.Name} frame {f}"; }
                frames[f].Legs[s].End = adjusted[f];
            }
            if (period > 0) frames[n - 1].Legs[s].End = adjusted[0];
            if (moved > result.LockMovedCm) { result.LockMovedCm = moved; result.LockAt = movedAt; }
        }

        var shapes = ShapesOf(rig, keys);
        for (var f = 0; f < n; f++) result.World.Add(BodyPose.Solve(rig, frames[f], spine, neck, shapes, result.Limits, $"frame {f}"));

        // What a planted ball still travels against the ground after the solve (reach clamped).
        for (var s = 0; s < 2; s++)
        {
            var track = keys.Track(s == 0 ? "foot_l" : "foot_r")!;
            var leg = rig.Legs[s];
            var ball = leg.Toe >= 0 ? leg.Toe : leg.End;
            var last = period > 0 ? n - 1 : n;
            foreach (var (a, b) in track.Plants)
            {
                var len = b >= a ? b - a : b + last - a;
                var start = result.World[a][ball].Translation;
                for (var k = 1; k <= len; k++)
                {
                    var f = (a + k) % last;
                    var expect = start - ahead * (float)(k / keys.Fps);
                    var d = new Vector2(result.World[f][ball].Translation.X - expect.X, result.World[f][ball].Translation.Z - expect.Z).Length() * 100;
                    if (d > result.SlideCm) { result.SlideCm = d; result.SlideAt = $"{track.Name} plant {a}-{b} frame {f}"; }
                }
            }
        }
        return result;
    }

    private static Quaternion Turn(float[] ypr) => BodyMath.Ypr(ypr[0], ypr[1], ypr[2]);

    // The hands' and toes' shapes the keys hold (the fingers' `shape` lines, the feet's `toe_shape`).
    public static BodyShapes ShapesOf(BodyRig rig, BodyKeys keys)
    {
        var shapes = BodyShapes.None(rig);
        for (var s = 0; s < 2; s++)
        {
            var side = s == 0 ? "_l" : "_r";
            if (keys.Track("fingers" + side) is { } fingers)
                foreach (var (joint, turn) in fingers.Shapes)
                {
                    var j = rig.Bones.FindIndex(b => BodyRig.Bare(b.Name) == BodyRig.Bare(joint));
                    if (j < 0 || !rig.Arms[s].Fingers.Any(x => x.Contains(j))) throw new ArgumentException($"fingers{side}: shape {joint} is no finger joint of that hand");
                    shapes.Finger[j] = RigMath.EulerXyz(turn);
                }
            if (keys.Track("foot" + side) is { } foot && foot.Props.TryGetValue("toe_shape", out var toe))
            {
                var v = toe.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                if (v.Length != 3) throw new ArgumentException($"foot{side}: toe_shape=\"yaw pitch roll\"");
                shapes.Toe[s] = BodyMath.Ypr(v[0], v[1], v[2]);
            }
        }
        return shapes;
    }

    // ---- writing ----

    public static ClipResult Write(string path, BodyRig rig, BodyKeys keys, List<Matrix4x4[]> world)
    {
        var bones = rig.Bones;
        var samples = new BasisSample[bones.Count][];
        for (var j = 0; j < bones.Count; j++)
        {
            samples[j] = new BasisSample[world.Count];
            for (var f = 0; f < world.Count; f++)
            {
                var parent = bones[j].ParentIndex;
                var local = world[f][j];
                if (parent >= 0 && Matrix4x4.Invert(world[f][parent], out var inv)) local = world[f][j] * inv;
                samples[j][f] = RigMath.Basis(bones[j], Pose.Of(local));
            }
        }
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        var written = RigMath.WriteClip(path, name, bones, samples, keys.Fps, keys.RootSpeed, keys.Loop, markers: keys.Markers);
        if (keys.Direction != null)
        {
            var lines = File.ReadAllText(path).Split('\n').ToList();
            var at = lines.FindIndex(l => l.StartsWith("anim ", StringComparison.Ordinal));
            if (at >= 0 && !lines[at].Contains("direction=")) lines[at] += $" direction={keys.Direction}";
            File.WriteAllText(path, string.Join('\n', lines));
        }
        return written;
    }

    // ---- comparing two clips on one rig ----

    public sealed class Distance
    {
        public float BodyCm, BodyDeg, FingerDeg, OtherDeg, MeanCm, MeanDeg;
        public string BodyCmAt = "", BodyDegAt = "", FingerAt = "", OtherAt = "";
        public float[] JointCm = [], JointDeg = [];

        public JsonObject Json() => new()
        {
            ["cm"] = Math.Round(BodyCm, 2), ["cmAt"] = BodyCmAt, ["degrees"] = Math.Round(BodyDeg, 2), ["degreesAt"] = BodyDegAt,
            ["meanCm"] = Math.Round(MeanCm, 3), ["meanDegrees"] = Math.Round(MeanDeg, 3),
            ["fingerDegrees"] = Math.Round(FingerDeg, 2), ["fingerAt"] = FingerAt, ["otherDegrees"] = Math.Round(OtherDeg, 2), ["otherAt"] = OtherAt,
        };

        public string Line() => $"{BodyCm:0.00} cm ({BodyCmAt}), {BodyDeg:0.0} degrees ({BodyDegAt}); mean {MeanCm:0.000} cm, {MeanDeg:0.00} degrees" +
            (FingerAt.Length > 0 ? $"; fingers {FingerDeg:0.0} degrees ({FingerAt})" : "") + (OtherAt.Length > 0 ? $"; other joints {OtherDeg:0.0} degrees ({OtherAt})" : "");
    }

    // Every joint's head (cm) and turn (degrees) between two takes of a clip, frame by frame: the
    // body's joints (hips, spine, head, limbs), the fingers and the rest each on their own.
    public static Distance Compare(BodyRig rig, List<Matrix4x4[]> a, List<Matrix4x4[]> b)
    {
        var d = new Distance();
        var fingers = new HashSet<int>(rig.Arms.SelectMany(arm => arm.Fingers.SelectMany(x => x)));
        for (var j = 0; j < rig.Bones.Count; j++)          // a finger's tip joints count with it
            if (!rig.Driven[j] && rig.Bones[j].ParentIndex >= 0 && fingers.Contains(rig.Bones[j].ParentIndex)) fingers.Add(j);
        double sumCm = 0, sumDeg = 0;
        var count = 0;
        var frames = Math.Min(a.Count, b.Count);
        d.JointCm = new float[rig.Bones.Count];
        d.JointDeg = new float[rig.Bones.Count];
        for (var f = 0; f < frames; f++)
            for (var j = 0; j < rig.Bones.Count; j++)
            {
                var cm = (a[f][j].Translation - b[f][j].Translation).Length() * 100;
                var deg = BodyMath.Angle(BodyMath.Rotation(a[f][j]), BodyMath.Rotation(b[f][j]));
                var where = $"{rig.Short[j]} frame {f}";
                d.JointCm[j] = MathF.Max(d.JointCm[j], cm);
                d.JointDeg[j] = MathF.Max(d.JointDeg[j], deg);
                if (fingers.Contains(j)) { if (deg > d.FingerDeg) { d.FingerDeg = deg; d.FingerAt = where; } continue; }
                if (!rig.Driven[j]) { if (deg > d.OtherDeg) { d.OtherDeg = deg; d.OtherAt = where; } continue; }
                if (cm > d.BodyCm) { d.BodyCm = cm; d.BodyCmAt = where; }
                if (deg > d.BodyDeg) { d.BodyDeg = deg; d.BodyDegAt = where; }
                sumCm += cm;
                sumDeg += deg;
                count++;
            }
        d.MeanCm = (float)(sumCm / Math.Max(1, count));
        d.MeanDeg = (float)(sumDeg / Math.Max(1, count));
        return d;
    }
}
