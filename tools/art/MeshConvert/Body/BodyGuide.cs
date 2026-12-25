//
//  A reference's movement as a clip for our body (README "Body keys", `clip guide`).
//
//  The reference, already on our rig (an .anim that plays on our mesh, or a GLB, FBX or other
//  rig's .anim retargeted by the clip importer without writing anything), is read frame by frame
//  as BodyFrames. Each output frame takes the reference at its warped time (--time pairs, or the
//  same seconds at our fps) and keeps of it the movement about its mean: the hips' travel, drop
//  and turn, the chest's and the head's turns (the head damped), the hands' paths round the hips,
//  the feet's steps (their length scaled to our speed), each times a gain, laid over our posture
//  (a base clip's means, or the reference's own). The body solved from those frames is then
//  keyed as a person would key it (BodyClip.ToKeys) and written as a clip.
//
//  What it can't carry is said: fingers and toes (the base's or the reference's first frame),
//  bones outside the body, the reference's own timing where it is warped, the swing leg's path
//  where the stride is scaled, and a hand's hold on a weapon the reference doesn't have.
//

using System.Numerics;

namespace MeshConvert.Body;

public sealed class GuideOptions
{
    public int End = -1;                    // our last frame; -1: the reference's seconds at our fps
    public double Fps;                      // 0: the base's, else the reference's
    public List<(float Ref, float Ours)> Time = [];
    public float Gain = 1, HeadGain = 0.5f;
    public Dictionary<string, float> Gains = new(StringComparer.Ordinal);   // hips, hips_x|y|z, chest, head, hands, lift: over Gain

    public static readonly string[] Parts = ["hips", "hips_x", "hips_y", "hips_z", "chest", "head", "hands", "lift"];

    public float Of(string part) => Gains.TryGetValue(part, out var g) ? g
        : part.StartsWith("hips_", StringComparison.Ordinal) ? Of("hips") : part == "head" ? Gain * HeadGain : part == "lift" ? 1 : Gain;
    public double Speed = -1;               // our root speed, m/s; -1: the base's, else the reference's
    public bool? Loop;
    public List<(string Name, double Frame)> Markers = [];
    public (float From, float To)?[] Contacts = new (float, float)?[2];   // a foot's plant on the reference, frames (else found)
}

public sealed class GuideResult
{
    public BodyClip Clip = null!;
    public List<(string What, string Reference, string Ours)> Measures = [];
    public List<string> Order = [], OrderRef = [];
    public List<string> NotCarried = [];
    public float Stride = 1;
    public BodyLimits Limits = new();
    public (float From, float Length)[] Contacts = new (float, float)[2];   // each foot's plant on the reference, frames
}

public static class BodyGuide
{
    public static GuideResult Make(BodyRig rig, BodyClip reference, BodyClip? baseClip, GuideOptions o)
    {
        var refN = reference.World.Count;
        // A reference read as a cycle when it is a loop, or when ours is to be one.
        if (o.Loop == true && reference.Loop != true) reference.Loop = true;
        var refLoop = reference.Loop == true;
        var fps = o.Fps > 0 ? o.Fps : baseClip?.Fps ?? reference.Fps;
        var end = o.End >= 0 ? o.End : (int)Math.Round((refN - 1) / reference.Fps * fps);
        if (end < 1) throw new ArgumentException($"--end {end}: at least two frames");
        var loop = o.Loop ?? reference.Loop;
        var speed = o.Speed >= 0 ? o.Speed : baseClip != null && baseClip.RootSpeed > 0 ? baseClip.RootSpeed : reference.RootSpeed;

        // The time warp: our frame to the reference's (pairs ref:ours, straight between them).
        var pairs = o.Time.Count > 0 ? o.Time.OrderBy(p => p.Ours).ToList() : [(0f, 0f), (refN - 1f, (float)end)];
        if (pairs[0].Ours > 0) pairs.Insert(0, (0, 0));
        if (pairs[^1].Ours < end) pairs.Add((refN - 1, end));
        foreach (var (r, o2) in pairs)
            if (r < 0 || r > refN - 1 || o2 < 0 || o2 > end) throw new ArgumentException($"--time {r}:{o2}: the reference has frames 0..{refN - 1}, ours 0..{end}");
        float RefAt(int f)
        {
            for (var i = 1; i < pairs.Count; i++)
                if (f <= pairs[i].Ours)
                {
                    var (a, b) = (pairs[i - 1], pairs[i]);
                    var t = b.Ours > a.Ours ? (f - a.Ours) / (b.Ours - a.Ours) : 0;
                    return a.Ref + t * (b.Ref - a.Ref);
                }
            return pairs[^1].Ref;
        }

        // Both read as body frames (fingers and toes on their first frame's shapes).
        var refShapes = BodyShapes.From(rig, reference.World[0]);
        var refFrames = ReadAll(rig, reference, refShapes);
        var baseShapes = baseClip != null ? BodyShapes.From(rig, baseClip.World[0]) : refShapes;
        var baseFrames = baseClip != null ? ReadAll(rig, baseClip, baseShapes) : refFrames;
        var refLast = refLoop ? refN - 1 : refN;       // a loop's last frame is its first

        // The reference's means and our posture's (the base's, or the reference's own).
        var refM = Means(refFrames.Take(refLast).ToList());
        var baseM = baseClip != null ? Means(baseFrames.Take(baseClip.Loop == true ? baseFrames.Count - 1 : baseFrames.Count).ToList()) : refM;
        var refGround = new float[2];
        var baseGround = new float[2];
        for (var s = 0; s < 2; s++)
        {
            refGround[s] = refFrames.Min(f => f.Legs[s].End.Y);
            baseGround[s] = baseFrames.Min(f => f.Legs[s].End.Y);
        }

        // The step's length: the ground our feet cover in a cycle against the reference's.
        var result = new GuideResult();
        var refTravel = reference.RootSpeed * (refN - 1) / reference.Fps;
        var ourTravel = speed * end / fps;
        result.Stride = reference.RootSpeed > 0.05 && speed > 0.05 ? (float)(ourTravel / refTravel) : 1;    // a clip that stands still keeps its steps
        var ahead = BodyClip.Ahead(reference.Direction);

        var world = new List<Matrix4x4[]>();
        var g = o.Gain;
        var spine = SpineShares(rig, reference);
        // The arms by their reach: each wrist's direction from its shoulder in the chest's frame and
        // its share of the arm's length, so a swing made larger still stays within the arm.
        (Vector3 Dir, float Reach) ArmOf(BodyFrame bf, Matrix4x4[] w, int side)
        {
            var arm = rig.Arms[side];
            var d = bf.Arms[side].End - w[arm.Root].Translation;
            return (Vector3.Normalize(Vector3.Transform(d, Quaternion.Inverse(bf.Chest))), d.Length() / (arm.Upper + arm.Lower));
        }
        var refArm = new (Vector3 Dir, float Reach)[2];
        var baseArm = new (Vector3 Dir, float Reach)[2];
        var baseN = baseClip != null && baseClip.Loop == true ? baseFrames.Count - 1 : baseFrames.Count;
        for (var s = 0; s < 2; s++)
        {
            var k = s;
            var rs = Enumerable.Range(0, refLast).Select(f => ArmOf(refFrames[f], reference.World[f], k)).ToList();
            refArm[s] = (Vector3.Normalize(rs.Aggregate(Vector3.Zero, (a, x) => a + x.Dir)), rs.Average(x => x.Reach));
            var bs = Enumerable.Range(0, baseN).Select(f => ArmOf(baseFrames[f], (baseClip ?? reference).World[f], k)).ToList();
            baseArm[s] = (Vector3.Normalize(bs.Aggregate(Vector3.Zero, (a, x) => a + x.Dir)), bs.Average(x => x.Reach));
        }
        var side0 = Vector3.Cross(Vector3.UnitY, ahead);
        var hipsGain = new Vector3(o.Of("hips_x"), o.Of("hips_y"), o.Of("hips_z"));

        // A loop's steps laid again on the ground at our speed (the reference's contacts and lift):
        // planted, the foot runs back with the ground; swinging, it comes forward on a cubic.
        var steps = new List<(float From, float Length)>[2];
        var relay = refLoop && speed > 1e-4;
        for (var s = 0; s < 2 && relay; s++)
        {
            // The foot's longest plant a cycle (a plant broken by a tremor counts as its longest part).
            if (o.Contacts[s] is { } given)
            {
                steps[s] = [(given.From, ((given.To - given.From) % (refN - 1) + (refN - 1)) % (refN - 1))];
                result.Contacts[s] = steps[s][0];
                continue;
            }
            steps[s] = BodyClip.Plants(reference, s).Select(p => ((float)p.From, (float)(((p.To - p.From) % (refN - 1) + (refN - 1)) % (refN - 1)))).OrderByDescending(p => p.Item2).Take(1).ToList();
            if (steps[s].Count == 0) relay = false;      // no plant: the stride is scaled instead
            else result.Contacts[s] = steps[s][0];
        }
        var cycle = (float)(speed * end / fps);
        var neck = 0.45f;
        for (var f = 0; f <= end; f++)
        {
            var r = RefAt(f);
            var rf = Sample(refFrames, r, refLoop ? refN - 1 : 0);
            var bf = new BodyFrame { Other = new Quaternion[rig.Bones.Count], OtherT = new Vector3[rig.Bones.Count] };
            var dh = rf.HipsAt - refM.HipsAt;
            bf.HipsAt = baseM.HipsAt + side0 * (hipsGain.X * Vector3.Dot(dh, side0)) + Vector3.UnitY * (hipsGain.Y * dh.Y) + ahead * (hipsGain.Z * Vector3.Dot(dh, ahead));
            bf.Hips = Over(rf.Hips, refM.Hips, baseM.Hips, o.Of("hips"));
            bf.Chest = Over(rf.Chest, refM.Chest, baseM.Chest, o.Of("chest"));
            var headMean = baseClip != null ? baseM.Head : NoYaw(refM.Head);
            bf.Head = Over(rf.Head, refM.Head, headMean, o.Of("head"));
            var gh = o.Of("hands");
            for (var s = 0; s < 2; s++)
            {
                var (ra, ba, ma) = (rf.Arms[s], bf.Arms[s], refM.Arms[s]);
                ba.Clavicle = Over(ra.Clavicle, ma.Clavicle, baseM.Arms[s].Clavicle, gh);
                var rel = ra.End - rf.HipsAt - (ma.End - refM.HipsAt);
                ba.End = bf.HipsAt + (baseM.Arms[s].End - baseM.HipsAt) + gh * rel;
                ba.Turn = Over(ra.Turn, ma.Turn, baseM.Arms[s].Turn, gh);
                ba.Pole = ra.Pole;
                ba.Roll = baseM.Arms[s].Roll + gh * (ra.Roll - ma.Roll);
                ba.Twist = baseM.Arms[s].Twist + gh * (ra.Twist - ma.Twist);
                ba.Fingers = (float[])baseFrames[0].Arms[s].Fingers.Clone();
                var (rl, bl, ml) = (rf.Legs[s], bf.Legs[s], refM.Legs[s]);
                var d = rl.End - ml.End;
                var along = Vector3.Dot(d, ahead) * ahead;
                var side = d - along - new Vector3(0, d.Y, 0);
                var lift = o.Of("lift") * (rl.End.Y - refGround[s]);
                if (relay)
                {
                    var (a, du) = (steps[s][0].From / (refN - 1), steps[s][0].Length / (refN - 1));
                    var ph = ((r / (refN - 1) - a) % 1 + 1) % 1;
                    var zf = cycle * du / 2;
                    float z;
                    if (ph <= du) z = zf - cycle * ph;
                    else
                    {
                        var t = (ph - du) / (1 - du);
                        var m = -cycle * (1 - du);
                        z = (1 + 2 * t) * (1 - t) * (1 - t) * -zf + t * (1 - t) * (1 - t) * m + t * t * (3 - 2 * t) * zf + t * t * (t - 1) * m;
                    }
                    var meanAlong = Vector3.Dot(baseM.Legs[s].End, ahead);
                    bl.End = new Vector3(baseM.Legs[s].End.X, baseGround[s] + lift, baseM.Legs[s].End.Z) - ahead * meanAlong + side + ahead * (meanAlong + z);
                }
                else bl.End = new Vector3(baseM.Legs[s].End.X, baseGround[s] + lift, baseM.Legs[s].End.Z) + side + result.Stride * along;
                bl.Turn = Over(rl.Turn, ml.Turn, baseM.Legs[s].Turn, 1);
                bl.Pole = rl.Pole;
                bl.Roll = baseM.Legs[s].Roll + (rl.Roll - ml.Roll);
                bl.Twist = baseM.Legs[s].Twist + (rl.Twist - ml.Twist);
                bl.Toe = rl.Toe;
            }
            // The chest where this frame puts it, then the hands by their reach from the shoulders.
            var first = BodyPose.Solve(rig, bf, spine, neck, baseShapes);
            var a0 = Math.Clamp((int)MathF.Floor(r), 0, refN - 1);
            var a1 = Math.Clamp(a0 + 1, 0, refN - 1);
            var turn = Quaternion.Normalize(bf.Chest * Quaternion.Inverse(rf.Chest));
            for (var s = 0; s < 2; s++)
            {
                var arm = rig.Arms[s];
                var rootAt = Vector3.Lerp(reference.World[a0][arm.Root].Translation, reference.World[a1][arm.Root].Translation, r - MathF.Floor(r));
                var d = rf.Arms[s].End - rootAt;
                var dir = Vector3.Normalize(Vector3.Transform(d, Quaternion.Inverse(rf.Chest)));
                var reach = d.Length() / (arm.Upper + arm.Lower);
                var swing = BodyMath.Part(BodyMath.Swing(refArm[s].Dir, dir), gh);
                var aim = Vector3.Transform(Vector3.Transform(baseArm[s].Dir, swing), bf.Chest);
                var share = Math.Clamp(baseArm[s].Reach + gh * (reach - refArm[s].Reach), 0.2f, 0.995f);
                bf.Arms[s].End = first[arm.Root].Translation + aim * share * (arm.Upper + arm.Lower);
                bf.Arms[s].Pole = Vector3.Normalize(Vector3.Transform(rf.Arms[s].Pole, turn));
            }
            world.Add(BodyPose.Solve(rig, bf, spine, neck, baseShapes, result.Limits, $"frame {f}"));
        }

        var markers = new List<(string Name, double Frame)>();
        foreach (var (name, frame) in reference.Markers)
        {
            // The reference's marker at our frame whose warped time is nearest it.
            var best = Enumerable.Range(0, end + 1).OrderBy(x => Math.Abs(RefAt(x) - frame)).First();
            markers.Add((name, best));
        }
        foreach (var (name, frame) in o.Markers)
        {
            if (frame < 0 || frame > end) throw new ArgumentException($"--markers {name}={frame}: ours has frames 0..{end}");
            markers.RemoveAll(m => m.Name == name);
            markers.Add((name, frame));
        }
        result.Clip = new BodyClip
        {
            Rig = rig, World = world, Fps = fps, RootSpeed = speed, Loop = loop, Direction = reference.Direction,
            Markers = markers.OrderBy(m => m.Frame).ToList(), Path = reference.Path,
        };

        // What carried over, measured on both.
        var ours = ReadAll(rig, result.Clip, baseShapes);
        void Measure(string what, Func<BodyFrame, float> of, string unit, float scale)
        {
            float Range(List<BodyFrame> fs) => (fs.Max(of) - fs.Min(of)) * scale;
            result.Measures.Add((what, $"{Range(refFrames):0.#} {unit}", $"{Range(ours):0.#} {unit}"));
        }
        Measure("weight shift (hips side to side)", f => Vector3.Dot(f.HipsAt, side0), "cm", 100);
        Measure("hip drop (hips up and down)", f => f.HipsAt.Y, "cm", 100);
        Measure("hips turn (yaw)", f => BodyMath.ToYpr(f.Hips).X, "deg", 1);
        Measure("shoulder turn (chest yaw)", f => BodyMath.ToYpr(f.Chest).X, "deg", 1);
        Measure("chest lean (pitch)", f => BodyMath.ToYpr(f.Chest).Y, "deg", 1);
        Measure("head turn (yaw)", f => BodyMath.ToYpr(f.Head).X, "deg", 1);
        for (var s = 0; s < 2; s++)
        {
            var k = s;
            Measure($"{(s == 0 ? "left" : "right")} foot's step (along the way)", f => Vector3.Dot(f.Legs[k].End, ahead), "cm", 100);
            Measure($"{(s == 0 ? "left" : "right")} hand's swing (along the way)", f => Vector3.Dot(f.Arms[k].End - f.HipsAt, ahead), "cm", 100);
        }
        result.OrderRef = Order(refFrames, reference.Fps, x => x);
        result.Order = Order(ours, fps, x => x);
        result.NotCarried.Add("fingers and toes: held as the " + (baseClip != null ? "base's" : "reference's") + " first frame (curls and shapes)");
        result.NotCarried.Add("bones outside the body (ears, chains, a jaw): at rest");
        if (o.Time.Count > 0 || Math.Abs(end / fps - (refN - 1) / reference.Fps) > 1e-3) result.NotCarried.Add($"the reference's own timing: {(refN - 1) / reference.Fps:0.00} s made {end / fps:0.00} s" + (o.Time.Count > 0 ? ", warped at " + string.Join(", ", o.Time.Select(p => $"{p.Ref:0}:{p.Ours:0}")) : ""));
        if (relay) result.NotCarried.Add($"the feet's ground speed: their steps laid again at {speed:0.###} m/s ({cycle:0.00} m a cycle; the reference's contacts (left {result.Contacts[0].From:0}+{result.Contacts[0].Length:0}, right {result.Contacts[1].From:0}+{result.Contacts[1].Length:0} frames{(o.Contacts.Any(c => c != null) ? ", given" : ", found")}) and lift kept, its swing path not)");
        else if (Math.Abs(result.Stride - 1) > 0.02f) result.NotCarried.Add($"the step's length: scaled x{result.Stride:0.00} for {speed:0.###} m/s (the swing foot's path is the reference's, stretched)");
        var gains = GuideOptions.Parts.Where(p => Math.Abs(o.Of(p) - 1) > 1e-3).Select(p => $"{p} x{o.Of(p):0.##}").ToList();
        if (gains.Count > 0) result.NotCarried.Add("the size of the movement about the means: " + string.Join(", ", gains) + (o.Gains.ContainsKey("head") ? "" : " (the head damped by default)"));
        result.NotCarried.Add($"the head's hold: about {(baseClip != null ? "the base's" : "straight ahead")}");
        result.NotCarried.Add("a hand's hold on a weapon: the hands follow the reference's arms (their direction and reach from the shoulders); the art tool's `clip` puts them on it (do=\"pose <file>\": hand_l on <prop>)");
        return result;
    }

    private static List<BodyFrame> ReadAll(BodyRig rig, BodyClip clip, BodyShapes shapes)
    {
        var frames = new List<BodyFrame>();
        foreach (var w in clip.World) frames.Add(BodyPose.Read(rig, w, frames.Count > 0 ? frames[^1] : null, shapes));
        return frames;
    }

    // The spine's shares measured on the reference (as BodyClip.ToKeys measures them).
    private static float[] SpineShares(BodyRig rig, BodyClip clip)
    {
        var shares = new float[rig.Spine.Length - 1];
        for (var i = 0; i < shares.Length; i++)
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
            shares[i] = den > 25 * clip.World.Count ? (float)Math.Clamp(num / den, 0, 1.5) : (i + 1f) / rig.Spine.Length;
        }
        return shares;
    }

    // A turn's movement about its mean, times the gain, over another mean.
    private static Quaternion Over(Quaternion q, Quaternion mean, Quaternion onto, float gain) =>
        Quaternion.Normalize(BodyMath.Part(Quaternion.Normalize(q * Quaternion.Inverse(mean)), gain) * onto);

    private static Quaternion NoYaw(Quaternion q)
    {
        var ypr = BodyMath.ToYpr(q);
        return BodyMath.Ypr(0, ypr.Y, ypr.Z);
    }

    private static Quaternion Mean(IEnumerable<Quaternion> qs)
    {
        var first = qs.First();
        var sum = new Quaternion(0, 0, 0, 0);
        foreach (var q in qs)
        {
            var a = Quaternion.Dot(q, first) < 0 ? Quaternion.Negate(q) : q;
            sum = new Quaternion(sum.X + a.X, sum.Y + a.Y, sum.Z + a.Z, sum.W + a.W);
        }
        return Quaternion.Normalize(sum);
    }

    private static BodyFrame Means(List<BodyFrame> fs)
    {
        var m = new BodyFrame
        {
            HipsAt = fs.Aggregate(Vector3.Zero, (a, f) => a + f.HipsAt) / fs.Count,
            Hips = Mean(fs.Select(f => f.Hips)), Chest = Mean(fs.Select(f => f.Chest)), Head = Mean(fs.Select(f => f.Head)),
        };
        for (var s = 0; s < 2; s++)
        {
            var k = s;
            foreach (var (limbs, of) in new[] { (m.Arms, (Func<BodyFrame, LimbFrame>)(f => f.Arms[k])), (m.Legs, f => f.Legs[k]) })
            {
                var l = limbs[s];
                l.End = fs.Aggregate(Vector3.Zero, (a, f) => a + of(f).End) / fs.Count;
                l.Turn = Mean(fs.Select(f => of(f).Turn));
                l.Clavicle = Mean(fs.Select(f => of(f).Clavicle));
                l.Roll = fs.Average(f => of(f).Roll);
                l.Twist = fs.Average(f => of(f).Twist);
            }
        }
        return m;
    }

    // The reference between two of its frames (a loop's across its seam).
    private static BodyFrame Sample(List<BodyFrame> fs, float at, int period)
    {
        var a = (int)MathF.Floor(at);
        var t = at - a;
        var i = period > 0 ? ((a % period) + period) % period : Math.Clamp(a, 0, fs.Count - 1);
        var j = period > 0 ? (a + 1) % period : Math.Min(a + 1, fs.Count - 1);
        if (t < 1e-4f || i == j) return fs[i];
        var (x, y) = (fs[i], fs[j]);
        var o = new BodyFrame
        {
            HipsAt = Vector3.Lerp(x.HipsAt, y.HipsAt, t), Hips = Quaternion.Slerp(x.Hips, y.Hips, t),
            Chest = Quaternion.Slerp(x.Chest, y.Chest, t), Head = Quaternion.Slerp(x.Head, y.Head, t),
            Other = x.Other, OtherT = x.OtherT,
        };
        for (var s = 0; s < 2; s++)
        {
            o.Arms[s] = Lerp(x.Arms[s], y.Arms[s], t);
            o.Legs[s] = Lerp(x.Legs[s], y.Legs[s], t);
        }
        return o;
    }

    private static LimbFrame Lerp(LimbFrame a, LimbFrame b, float t)
    {
        var pole = Vector3.Lerp(a.Pole, b.Pole, t);
        return new LimbFrame
        {
            End = Vector3.Lerp(a.End, b.End, t), Turn = Quaternion.Slerp(a.Turn, b.Turn, t),
            Pole = pole.LengthSquared() > 1e-8f ? Vector3.Normalize(pole) : a.Pole,
            Roll = a.Roll + t * (b.Roll - a.Roll), Twist = a.Twist + t * (b.Twist - a.Twist),
            Clavicle = Quaternion.Slerp(a.Clavicle, b.Clavicle, t), Toe = a.Toe + t * (b.Toe - a.Toe),
            Fingers = a.Fingers.Select((v, k) => v + t * (b.Fingers[k] - v)).ToArray(),
        };
    }

    // The order of movement: the frame each part moves fastest, earliest first.
    private static List<string> Order(List<BodyFrame> fs, double fps, Func<int, int> frame)
    {
        var parts = new List<(string Name, int Frame, float Speed)>();
        void Peak(string name, Func<BodyFrame, BodyFrame, float> step)
        {
            var best = (-1, 0f);
            for (var f = 1; f < fs.Count; f++)
            {
                var v = step(fs[f - 1], fs[f]);
                if (v > best.Item2) best = (f, v);
            }
            if (best.Item1 >= 0) parts.Add((name, frame(best.Item1), best.Item2));
        }
        Peak("hips", (a, b) => (b.HipsAt - a.HipsAt).Length());
        Peak("chest", (a, b) => BodyMath.Angle(a.Chest, b.Chest) / 100);
        Peak("head", (a, b) => BodyMath.Angle(a.Head, b.Head) / 100);
        Peak("left hand", (a, b) => (b.Arms[0].End - a.Arms[0].End).Length());
        Peak("right hand", (a, b) => (b.Arms[1].End - a.Arms[1].End).Length());
        Peak("left foot", (a, b) => (b.Legs[0].End - a.Legs[0].End).Length());
        Peak("right foot", (a, b) => (b.Legs[1].End - a.Legs[1].End).Length());
        return parts.OrderBy(p => p.Frame).Select(p => $"{p.Name} {p.Frame} ({p.Frame / fps:0.00} s)").ToList();
    }
}
