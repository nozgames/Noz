//
//  One rule for a clip from any humanoid skeleton onto a character's bones.
//
//    names   a clip's joints and the character's bones are matched by canonical name
//            (ClipNames: no "namespace:" prefix, lower case, no separators, then rigs/names.kdl
//            and the templates' own names: pelvis, upperarm_l and mixamorig:LeftArm all meet);
//    facing  the source is turned about Y so its rest faces as the character's does
//            (Clips.Facing), and mirrored left for right when asked;
//    rests   bone by bone, the smallest swing A that takes the character's rest bone direction
//            (joint to the child it aims at) onto the source's: an A-pose arm onto a T-pose arm.
//            Bones of the character's build keep theirs (A = 1; names.kdl `keep`, --align);
//            a bone with no matched child takes its parent's A;
//    frames  the source joint's turn from its rest in model space, D(t) = R_source(t) *
//            R_source_rest^-1, on top: R_bone(t) = D(t) * A * R_bone_rest. Bones the clip has no
//            joint for hold their rest under their parent;
//    root    the hips move as the source's do from where it stands, scaled by leg height (hips
//            above the ankles, the character's with its legs swung as the source's stand):
//            y = own ankle height + (source hips - source ankles at rest) * unit.
//
//    feet    proportions differ (a longer foot on a shorter leg digs its toes in at toe-off), so
//            each leg is then solved onto its foot (--feet ik, the default; fk leaves the leg as
//            the rule put it): the ball of the foot goes where the source's is from its own hip
//            joint, scaled as the root is, and neither the ankle nor the ball goes lower over its
//            standing height than the source's does over its own. The foot keeps its turn; thigh
//            and calf are swung to reach it, the knee in the plane it was in. A body lying
//            down has its feet only kept out of the ground.
//
//    lying   a body lies on the ground whatever its thickness: with the character's skin at hand,
//            the trunk (hips, spine, head, thighs) never goes under the ground, and while the
//            source is down (hips and chest both under a third of the hips' standing height)
//            rests on it.
//
//  Bone lengths never change: only rotations and the root's position are written.
//

using System.Numerics;
using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.AutoRig;

public static class ClipNames
{
    private static Dictionary<string, string>? _aliases;
    private static HashSet<string>? _keep;

    public static string Key(string name)
    {
        var at = name.LastIndexOf(':');
        if (at >= 0) name = name[(at + 1)..];
        Span<char> buffer = stackalloc char[name.Length];
        var n = 0;
        foreach (var c in name)
            if (c is not (' ' or '.' or '_' or '-')) buffer[n++] = char.ToLowerInvariant(c);
        return new string(buffer[..n]);
    }

    private static void Load()
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (template, game) in RigNames.Aliases) aliases.TryAdd(Key(template), Key(game));
        var assembly = typeof(ClipNames).Assembly;
        var resource = assembly.GetManifestResourceNames().First(n => n.EndsWith(".names.kdl", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        static IEnumerable<string> Sides(string word)
        {
            if (!word.Contains('*') && !word.Contains('?')) { yield return word; yield break; }
            yield return word.Replace("*", "left").Replace("?", "l");
            yield return word.Replace("*", "right").Replace("?", "r");
        }
        foreach (var node in KdlDocument.Parse(reader.ReadToEnd(), "names.kdl").Nodes)
        {
            if (node.Name is not ("alias" or "keep")) continue;
            var words = Enumerable.Range(0, node.ArgCount).Select(k => node.GetString(k)).ToList();
            if (node.Name == "keep")
                foreach (var word in words)
                    foreach (var name in Sides(word)) keep.Add(name);
            if (node.Name != "alias" || words.Count < 2) continue;
            var canonical = Sides(words[0]).ToList();
            foreach (var word in words.Skip(1))
            {
                var names = Sides(word).ToList();
                for (var k = 0; k < names.Count; k++) aliases.TryAdd(names[k], canonical[Math.Min(k, canonical.Count - 1)]);
            }
        }
        _aliases = aliases;
        _keep = keep;
    }

    public static string Canonical(string name)
    {
        if (_aliases == null) Load();
        var key = Key(name);
        return _aliases!.GetValueOrDefault(key, key);
    }

    public static bool Keeps(string canonical)
    {
        if (_keep == null) Load();
        return _keep!.Contains(canonical);
    }

    public static string Other(string canonical) =>
        canonical.StartsWith("left", StringComparison.Ordinal) ? "right" + canonical[4..] : canonical.StartsWith("right", StringComparison.Ordinal) ? "left" + canonical[5..] : canonical;
}

public sealed class ClipRuleOptions
{
    public double Fps = Clips.DefaultFps;
    public int Frames;                      // above 0: exactly this many (an .anim source: its own)
    public string Align = "build";          // build | all | none
    public List<string> Keep = [];          // more bones that keep their rest (names as in the mesh or canonical)
    public List<string> Aim = [];           // bones swung though the table keeps them
    public bool Mirror;
    public string Feet = "ik";              // ik | fk
    public string FeetPin = "ball";         // where a solved foot is put sideways: ball | ankle | none
    public bool Loop;                       // the clip is a cycle: a stance across its seam is one stance (a clip that ends as it starts is taken as one anyway)
    public List<SkinPoint>? Skin;           // the character's soles and trunk (ClipRule.Skin), for the ground under them
}

// A vertex of the character: its group (left, right: a sole; trunk), where it is at rest and the bones that carry it.
public sealed record SkinPoint(string Group, Vector3 Rest, (int Bone, float W)[] Weights);

public sealed class ClipRun
{
    public List<RigBone> Bones = [];
    public SourceClip Clip = new();
    public int[] Source = [];               // per bone: the clip's joint, -1 none
    public string[] Canonical = [];
    public string[] Mode = [];              // aim | keep | follow (its parent's swing) | rest (no joint in the clip)
    public int[] AimChild = [];             // per bone: the child its direction is taken to, -1 none
    public Quaternion[] Align = [];
    public float FacingDegrees;
    public float Unit = 1;
    public int Matched;
    public List<string> Missing = [];
    public List<string> Unused = [];        // the clip's joints no bone took
    public Pose[][] Frames = [];            // [frame][bone]: local poses
    public double Fps;
    public Vector3[][] SourcePos = [];      // [frame][clip joint], turned (and mirrored), the clip's own size
    public Vector3[] SourceRest = [];
    public float[] RestSwingDegrees = [];   // per bone: how far A turns it
    public bool[] Solved = [];              // per bone: a thigh or calf solved onto its foot
    public float FootReachMiss;             // the farthest a foot's place was out of the leg's reach (m)
}

public static class ClipRule
{
    private static Quaternion RotationOf(Matrix4x4 m) =>
        Matrix4x4.Decompose(m, out _, out var r, out _) ? Quaternion.Normalize(r) : Quaternion.Identity;

    // Per foot and frame, 0 to 1: the source's foot is low and stands.
    private static float[][] Still(ClipRun run, (int Ball, int Foot)[] feet, Vector3[] rest, float height)
    {
        static float Smooth(float t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);
        var frames = run.SourcePos.Length;
        var still = feet.Select(_ => new float[frames]).ToArray();
        if (frames < 3) return still;
        float Up((int Ball, int Foot) foot, int f) => MathF.Min(run.SourcePos[f][foot.Ball].Y - rest[foot.Ball].Y, run.SourcePos[f][foot.Foot].Y - rest[foot.Foot].Y) * run.Unit;
        Vector3 Speed(int ball, int f)
        {
            int a = Math.Max(f - 1, 0), b = Math.Min(f + 1, frames - 1);
            var way = (run.SourcePos[b][ball] - run.SourcePos[a][ball]) * (run.Unit * (float)run.Fps / (b - a));
            return way with { Y = 0 };
        }
        // The ground of a clip made in place goes with the feet that are down.
        var low = feet.SelectMany(foot => Enumerable.Range(0, frames).Where(f => Up(foot, f) < 0.01f * height).Select(f => Speed(foot.Ball, f))).ToArray();
        var ground = low.Length == 0 ? Vector3.Zero : low.Aggregate(Vector3.Zero, (a, b) => a + b) / low.Length;
        if (low.Length > 0 && low.Average(v => (v - ground).Length()) > 0.5f * ground.Length()) ground = Vector3.Zero;
        for (var i = 0; i < feet.Length; i++)
            for (var f = 0; f < frames; f++)
            {
                var way = Speed(feet[i].Ball, f);
                still[i][f] = (1 - Smooth((MathF.Min(way.Length(), (way - ground).Length()) / height - 0.12f) / 0.25f)) * (1 - Smooth((Up(feet[i], f) / height - 0.02f) / 0.01f));
            }
        return still;
    }

    public static ClipRun Run(List<RigBone> bones, SourceClip clip, ClipRuleOptions o)
    {
        if (o.Align is not ("build" or "all" or "none")) throw new ArgumentException($"--align {o.Align}: build, all or none");
        if (o.Feet is not ("ik" or "fk")) throw new ArgumentException($"--feet {o.Feet}: ik or fk");
        var count = bones.Count;
        var n = clip.Names.Length;
        var run = new ClipRun { Bones = bones, Clip = clip, Fps = o.Fps, Source = new int[count], Canonical = new string[count], Mode = new string[count], AimChild = new int[count], Align = new Quaternion[count], RestSwingDegrees = new float[count], Solved = new bool[count] };

        // ---- names ----
        var byCanonical = new Dictionary<string, int>(StringComparer.Ordinal);
        var sourceCanonical = clip.Names.Select(ClipNames.Canonical).ToArray();
        for (var i = 0; i < n; i++) byCanonical.TryAdd(sourceCanonical[i], i);
        var taken = new bool[n];
        for (var j = 0; j < count; j++)
        {
            run.Canonical[j] = ClipNames.Canonical(bones[j].Name);
            run.Source[j] = byCanonical.GetValueOrDefault(run.Canonical[j], -1);
            if (run.Source[j] >= 0) { run.Matched++; taken[run.Source[j]] = true; }
            else run.Missing.Add(bones[j].Name);
        }
        if (run.Matched == 0) throw new InvalidDataException($"clip '{clip.Name}' shares no joint with the skeleton by name ({clip.Names.FirstOrDefault()}, ... against {bones[0].Name}, ...)");
        // A joint of the clip that moves something (it has children or is a limb's end) and found no bone.
        run.Unused = Enumerable.Range(0, n).Where(i => !taken[i] && clip.Parents[i] >= 0 && byCanonical.ContainsValue(i)).Select(i => clip.Names[i]).ToList();

        // ---- facing, mirror ----
        var facing = Clips.Facing(bones, clip, run.Source, out var degrees);
        run.FacingDegrees = degrees;
        var turn = Matrix4x4.CreateRotationY(facing);
        var other = new int[n];
        for (var i = 0; i < n; i++) other[i] = o.Mirror ? byCanonical.GetValueOrDefault(ClipNames.Other(sourceCanonical[i]), i) : i;
        var root = bones.FindIndex(b => b.ParentIndex < 0 && run.Source[bones.IndexOf(b)] >= 0);
        if (root < 0) root = Enumerable.Range(0, count).First(j => run.Source[j] >= 0);
        var middle = (clip.Rest[run.Source[root]] * turn).Translation.X;
        var worlds = new Matrix4x4[n];
        void Sample(Matrix4x4[] from, Quaternion[] rotation, Vector3[] position)
        {
            for (var i = 0; i < n; i++)
            {
                var m = from[other[i]] * turn;
                var q = RotationOf(m);
                var p = m.Translation;
                if (o.Mirror)
                {
                    q = new Quaternion(q.X, -q.Y, -q.Z, q.W);
                    p.X = 2 * middle - p.X;
                }
                rotation[i] = q;
                position[i] = p;
            }
        }
        var restRotation = new Quaternion[n];
        var restPosition = new Vector3[n];
        Sample(clip.Rest, restRotation, restPosition);
        run.SourceRest = restPosition;

        // ---- rests, bone by bone ----
        var children = new List<int>[count];
        for (var j = 0; j < count; j++) children[j] = [];
        for (var j = 0; j < count; j++)
            if (bones[j].ParentIndex >= 0) children[bones[j].ParentIndex].Add(j);
        var keepMore = o.Keep.Select(ClipNames.Canonical).ToHashSet();
        var aimMore = o.Aim.Select(ClipNames.Canonical).ToHashSet();
        for (var j = 0; j < count; j++)
        {
            run.Align[j] = Quaternion.Identity;
            run.AimChild[j] = -1;
            if (run.Source[j] < 0) { run.Mode[j] = "rest"; continue; }
            // The child the bone aims at: of those the clip has too, the one nearest the bone's own tail.
            var head = bones[j].Model.Translation;
            var tail = head + Vector3.TransformNormal(Vector3.UnitY, bones[j].Model) * bones[j].Length;
            var best = -1;
            foreach (var c in children[j])
            {
                if (run.Source[c] < 0 || (restPosition[run.Source[c]] - restPosition[run.Source[j]]).Length() < 1e-6f) continue;
                if ((bones[c].Model.Translation - head).Length() < 1e-6f) continue;
                if (best < 0 || (bones[c].Model.Translation - tail).Length() < (bones[best].Model.Translation - tail).Length()) best = c;
            }
            run.AimChild[j] = best;
            var keeps = o.Align == "none" || keepMore.Contains(run.Canonical[j]) || (o.Align == "build" && ClipNames.Keeps(run.Canonical[j]) && !aimMore.Contains(run.Canonical[j]));
            if (keeps) { run.Mode[j] = "keep"; continue; }
            if (best < 0)
            {
                var up = bones[j].ParentIndex;
                run.Mode[j] = "follow";
                run.Align[j] = up >= 0 && run.Mode[up] is "aim" or "follow" ? run.Align[up] : Quaternion.Identity;
                continue;
            }
            run.Mode[j] = "aim";
            var own = Vector3.Normalize(bones[best].Model.Translation - head);
            var theirs = Vector3.Normalize(restPosition[run.Source[best]] - restPosition[run.Source[j]]);
            run.Align[j] = RigSkeleton.Swing(own, theirs);
            run.RestSwingDegrees[j] = MathF.Acos(Math.Clamp(Vector3.Dot(own, theirs), -1f, 1f)) * 180 / MathF.PI;
        }

        // ---- the root's scale: hips above the ankles, the character's with its legs as the source stands ----
        var restRot = bones.Select(b => RotationOf(b.Model)).ToArray();
        var restLocal = bones.Select(b => Pose.Of(b.RestLocal)).ToArray();
        var stand = new Matrix4x4[count];
        for (var j = 0; j < count; j++)
        {
            var parentWorld = bones[j].ParentIndex < 0 ? Matrix4x4.Identity : stand[bones[j].ParentIndex];
            var pose = restLocal[j];
            if (run.Source[j] >= 0) pose = pose with { R = Quaternion.Normalize(Quaternion.Inverse(RotationOf(parentWorld)) * run.Align[j] * restRot[j]) };
            stand[j] = pose.Matrix * parentWorld;
        }
        int Bone(string canonical) => Array.IndexOf(run.Canonical, canonical);
        int hips = Bone("hips"), leftFoot = Bone("leftfoot"), rightFoot = Bone("rightfoot");
        var legs = hips >= 0 && leftFoot >= 0 && rightFoot >= 0 && run.Source[hips] >= 0 && run.Source[leftFoot] >= 0 && run.Source[rightFoot] >= 0;
        float ownAnkle = 0, sourceAnkle = 0;
        if (legs)
        {
            var own = stand[hips].Translation.Y - (stand[leftFoot].Translation.Y + stand[rightFoot].Translation.Y) * 0.5f;
            sourceAnkle = (restPosition[run.Source[leftFoot]].Y + restPosition[run.Source[rightFoot]].Y) * 0.5f;
            var theirs = restPosition[run.Source[hips]].Y - sourceAnkle;
            ownAnkle = (bones[leftFoot].Model.Translation.Y + bones[rightFoot].Model.Translation.Y) * 0.5f;
            legs = own > 1e-4f && theirs > 1e-4f;
            if (legs) run.Unit = own / theirs;
        }
        if (!legs) run.Unit = Clips.Unit(bones, clip, run.Source);

        // ---- the legs to solve onto their feet ----
        var legChains = new List<(int Thigh, int Calf, int Foot, int Ball)>();
        if (legs && o.Feet == "ik")
            foreach (var side in new[] { "left", "right" })
            {
                int thigh = Bone(side + "upleg"), calf = Bone(side + "leg"), foot = Bone(side + "foot"), ball = Bone(side + "toebase");
                if (thigh < 0 || calf < 0 || foot < 0 || run.Source[thigh] < 0 || run.Source[calf] < 0 || run.Source[foot] < 0) continue;
                if (bones[calf].ParentIndex != thigh || bones[foot].ParentIndex != calf) continue;
                if (ball >= 0 && (run.Source[ball] < 0 || bones[ball].ParentIndex != foot)) ball = -1;
                legChains.Add((thigh, calf, foot, ball));
                run.Solved[thigh] = run.Solved[calf] = true;
            }

        Dictionary<string, List<SkinPoint>>? soles = null;
        var soleGround = 0f;
        var height = 1f;
        var inverseRest = new Matrix4x4[count];
        for (var j = 0; j < count; j++) inverseRest[j] = Matrix4x4.Invert(bones[j].Model, out var inverse) ? inverse : Matrix4x4.Identity;
        if (o.Skin is { Count: > 0 })
        {
            soles = o.Skin.GroupBy(p => p.Group).ToDictionary(g => g.Key, g => g.ToList());
            soleGround = o.Skin.Min(p => p.Rest.Y);
            height = bones.Max(b => b.Model.Translation.Y) - soleGround;
        }
        var trunk = soles != null && hips >= 0 && run.Source[hips] >= 0 && bones[root].ParentIndex < 0 ? soles.GetValueOrDefault("trunk") : null;
        var sourceFloor = restPosition.Min(p => p.Y);
        var chest = new[] { "spine2", "spine1", "spine" }.Select(Bone).FirstOrDefault(b => b >= 0 && run.Source[b] >= 0, -1);
        static float Smooth(float t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);
        // A knee's hinge at rest: across the character, from its right hip joint to its left (up x
        // forward), so that along x hinge is the way a knee bends: forward.
        var restHinge = Vector3.UnitX;
        if (legChains.Count == 2)
        {
            var across = bones[legChains[0].Thigh].Model.Translation - bones[legChains[1].Thigh].Model.Translation;
            across.Y = 0;
            if (across.Length() > 1e-5f) restHinge = Vector3.Normalize(across);
        }

        // ---- frames ----
        var frames = o.Frames > 0 ? o.Frames : Clips.FrameCount(clip.Duration, o.Fps);
        run.Frames = new Pose[frames][];
        run.SourcePos = new Vector3[frames][];
        var rotations = new Quaternion[frames][];
        var world = new Matrix4x4[count];
        for (var f = 0; f < frames; f++)
        {
            clip.WorldsAt(Clips.TimeOf(f, o.Fps, clip.Duration), worlds);
            rotations[f] = new Quaternion[n];
            run.SourcePos[f] = new Vector3[n];
            Sample(worlds, rotations[f], run.SourcePos[f]);
        }
        var worldsOf = new Matrix4x4[frames][];
        var lyingOf = new float[frames];
        for (var f = 0; f < frames; f++)
        {
            var rotation = rotations[f];
            var position = run.SourcePos[f];
            run.Frames[f] = new Pose[count];
            for (var j = 0; j < count; j++)
            {
                var parentWorld = bones[j].ParentIndex < 0 ? Matrix4x4.Identity : world[bones[j].ParentIndex];
                var pose = restLocal[j];
                var i = run.Source[j];
                if (i >= 0)
                {
                    var turned = Quaternion.Normalize(rotation[i] * Quaternion.Inverse(restRotation[i]));
                    pose = pose with { R = Quaternion.Normalize(Quaternion.Inverse(RotationOf(parentWorld)) * turned * run.Align[j] * restRot[j]) };
                    if (j == root)
                    {
                        var rest = bones[j].Model.Translation;
                        var moved = (position[i] - restPosition[i]) * run.Unit;
                        var at = rest + moved;
                        if (legs && j == hips) at.Y = ownAnkle + (position[i].Y - sourceAnkle) * run.Unit;
                        pose = pose with { T = bones[j].ParentIndex < 0 ? at : Vector3.Transform(at, Matrix4x4.Invert(parentWorld, out var inverse) ? inverse : Matrix4x4.Identity) };
                    }
                }
                run.Frames[f][j] = pose;
                world[j] = pose.Matrix * parentWorld;
            }
            // Down: the source's hips and chest both under a third of the hips' standing height.
            var lying = 0f;
            if (hips >= 0 && run.Source[hips] >= 0 && restPosition[run.Source[hips]].Y - sourceFloor is var stands and > 1e-4f)
            {
                var high = position[run.Source[hips]].Y;
                if (chest >= 0) high = MathF.Max(high, position[run.Source[chest]].Y);
                lying = 1 - Smooth(((high - sourceFloor) / stands - 0.35f) / 0.15f);
            }
            if (trunk != null)
            {
                // The trunk on the ground: never under it, and on it while the source is down.
                var lowest = float.MaxValue;
                foreach (var point in trunk)
                {
                    var y = 0f;
                    foreach (var (bone, w) in point.Weights) y += Vector3.Transform(point.Rest, inverseRest[bone] * world[bone]).Y * w;
                    lowest = MathF.Min(lowest, y);
                }
                var over = lowest - soleGround;
                var drop = over < 0 ? -over : -over * lying;
                if (MathF.Abs(drop) > 1e-6f)
                {
                    run.Frames[f][root] = run.Frames[f][root] with { T = run.Frames[f][root].T + new Vector3(0, drop, 0) };
                    for (var j = 0; j < count; j++) world[j].M42 += drop;
                }
            }
            worldsOf[f] = (Matrix4x4[])world.Clone();
            lyingOf[f] = lying;
        }
        if (legChains.Count == 0) return run;

        // ---- the feet on the ground ----
        // A foot that is down stands on its ball: where the source's ball is, scaled, plus an offset
        // that holds for the whole stance, so that a foot on the ground is as still as the source's
        // whatever the hips above it do. The offset is the stance's mean of where the hip joint sits
        // beside the source's and of what this foot is longer by, the way it heads (standing, that
        // is the ankle under the source's; through toe-off the foot turns about its ball as the
        // source's does, however long it is).
        //   onBallOf   1 while the source's ball is on its ground, 0 once it is 2 % of the height up,
        //              eased over 0.1 s before it lands and after it leaves, so that a foot leaving
        //              the ground in one frame does not hand over in one;
        //   stillOf    1 while the source's foot, low, stays where it is on the ground (or goes with the
        //              ground of a clip made in place): it stands, though its ball rests a finger over
        //              where it does at rest. A foot that goes low over the ground makes a step and is
        //              not pressed onto it;
        //   levelOf    how level the foot's side axis is (a foot rolled onto its side has no heading);
        //   anchorOf   the offset: the nearest stance's, giving way to the frame's own away from one.
        var onBallOf = new float[legChains.Count][];
        var stillOf = Still(run, [.. legChains.Select(c => (run.Source[c.Ball >= 0 ? c.Ball : c.Foot], run.Source[c.Foot]))], restPosition, height);
        var levelOf = new float[legChains.Count][];
        var anchorOf = new Vector3[legChains.Count][];
        // A clip that ends as it starts (each joint where it was beside the root, the root as high)
        // comes round: its last frame is its first. A loop that does not is one frame short of it.
        var span = 0;
        if (frames > 2)
        {
            var sourceRoot = run.Source[root] >= 0 ? run.Source[root] : 0;
            var sourceHeight = restPosition.Max(p => p.Y) - sourceFloor;
            var apart = 0f;
            for (var j = 0; j < count; j++)
            {
                var i = run.Source[j];
                if (i < 0) continue;
                var first = run.SourcePos[0][i] - run.SourcePos[0][sourceRoot];
                var last = run.SourcePos[frames - 1][i] - run.SourcePos[frames - 1][sourceRoot];
                apart = MathF.Max(apart, (last - first).Length());
            }
            apart = MathF.Max(apart, MathF.Abs(run.SourcePos[frames - 1][sourceRoot].Y - run.SourcePos[0][sourceRoot].Y));
            span = apart < 0.01f * sourceHeight ? frames - 1 : o.Loop ? frames : 0;
        }
        int Frame(int f) => span > 0 ? (f % span + span) % span : Math.Clamp(f, 0, frames - 1);
        var ease = Math.Max(1, (int)MathF.Round(0.1f * (float)o.Fps));
        for (var leg = 0; leg < legChains.Count; leg++)
        {
            var (thigh, _, foot, ball) = legChains[leg];
            onBallOf[leg] = new float[frames];
            levelOf[leg] = new float[frames];
            anchorOf[leg] = new Vector3[frames];
            if (ball < 0 || o.FeetPin != "ball") continue;
            int sThigh = run.Source[thigh], sFoot = run.Source[foot], sBall = run.Source[ball];
            var rest = bones[ball].Model.Translation - bones[foot].Model.Translation;
            rest.Y = 0;
            var sourceRest = restPosition[sBall] - restPosition[sFoot];
            sourceRest.Y = 0;
            if (rest.Length() <= 1e-5f) continue;
            var longer = rest.Length() - sourceRest.Length() * run.Unit;
            var raw = new float[frames];
            var own = new Vector3[frames];
            for (var f = 0; f < frames; f++)
            {
                raw[f] = 1 - Smooth(((run.SourcePos[f][sBall].Y - restPosition[sBall].Y) * run.Unit - 0.004f * height) / (0.016f * height));
                raw[f] = MathF.Max(raw[f], stillOf[leg][f]);
                // The foot's heading from its side axis, which a pitch leaves alone.
                var across = Vector3.Cross(Vector3.UnitY, Vector3.Normalize(rest));
                across = Vector3.Transform(across, Quaternion.Normalize(RotationOf(worldsOf[f][foot]) * Quaternion.Inverse(restRot[foot])));
                across.Y = 0;
                var level = across.Length();
                levelOf[leg][f] = Smooth((level - 0.2f) / 0.3f);
                var heading = level > 1e-4f ? Vector3.Cross(across / level, Vector3.UnitY) : Vector3.Zero;
                var beside = worldsOf[f][thigh].Translation - run.SourcePos[f][sThigh] * run.Unit + heading * longer;
                own[f] = new Vector3(beside.X, 0, beside.Z);
            }
            for (var f = 0; f < frames; f++)
                for (var k = -ease; k <= ease; k++)
                    onBallOf[leg][f] = MathF.Max(onBallOf[leg][f], raw[Frame(f + k)] * (1 - MathF.Abs(k) / (ease + 1f)));
            // Stances: the runs of frames with the ball down (one run across a loop's seam).
            var stance = new int[frames];
            var stances = 0;
            for (var f = 0; f < frames; f++) stance[f] = raw[f] < 0.5f ? -1 : f > 0 && stance[f - 1] >= 0 ? stance[f - 1] : stances++;
            if (span > 0 && stances > 1 && stance[0] >= 0 && stance[frames - 1] >= 0)
            {
                var last = stance[frames - 1];
                for (var f = 0; f < frames; f++)
                    if (stance[f] == last) stance[f] = stance[0];
            }
            var sum = new Vector3[stances];
            var weight = new float[stances];
            for (var f = 0; f < frames; f++)
                if (stance[f] >= 0)
                {
                    var w = levelOf[leg][f] + 1e-3f;
                    sum[stance[f]] += own[f] * w;
                    weight[stance[f]] += w;
                }
            for (var f = 0; f < frames; f++)
            {
                anchorOf[leg][f] = own[f];
                for (var away = 0; away <= 2 * ease + 1; away++)
                {
                    var near = stance[Frame(f - away)] >= 0 ? stance[Frame(f - away)] : stance[Frame(f + away)];
                    if (near < 0) continue;
                    anchorOf[leg][f] = Vector3.Lerp(sum[near] / weight[near], own[f], Smooth((away - ease) / (ease + 1f)));
                    break;
                }
            }
        }

        for (var f = 0; f < frames; f++)
        {
            world = worldsOf[f];
            var position = run.SourcePos[f];
            var lying = lyingOf[f];
            for (var leg = 0; leg < legChains.Count; leg++)
            {
                var (thigh, calf, foot, ball) = legChains[leg];
                Vector3 hip = world[thigh].Translation, knee = world[calf].Translation, ankle = world[foot].Translation;
                int sThigh = run.Source[thigh], sFoot = run.Source[foot];
                int sBall = ball >= 0 ? run.Source[ball] : -1;
                // How far the source's foot is off its ground (the lower of its ankle and ball over their standing heights).
                var sourceUp = (position[sFoot].Y - restPosition[sFoot].Y) * run.Unit;
                if (sBall >= 0) sourceUp = MathF.Min(sourceUp, (position[sBall].Y - restPosition[sBall].Y) * run.Unit);
                float lift;
                var side = run.Canonical[foot].StartsWith("left", StringComparison.Ordinal) ? "left" : "right";
                if (soles != null && soles.TryGetValue(side, out var points))
                {
                    // The sole itself: never under the ground, and on it while the source's foot is down.
                    var lowest = float.MaxValue;
                    foreach (var point in points)
                    {
                        var at = Vector3.Zero;
                        foreach (var (bone, w) in point.Weights) at += Vector3.Transform(point.Rest, inverseRest[bone] * world[bone]) * w;
                        lowest = MathF.Min(lowest, at.Y);
                    }
                    var needed = soleGround - lowest;
                    var down = (1 - Smooth((sourceUp - 0.004f * height) / (0.02f * height))) * (1 - lying);
                    lift = needed > 0 ? needed : MathF.Min(needed + MathF.Max(sourceUp, 0) * (1 - stillOf[leg][f]), 0) * down;
                }
                else
                {
                    // Joints only: neither the ankle nor the ball lower over its standing height than the source's.
                    lift = bones[foot].Model.Translation.Y + (position[sFoot].Y - restPosition[sFoot].Y) * run.Unit - ankle.Y;
                    if (ball >= 0) lift = MathF.Max(lift, bones[ball].Model.Translation.Y + (position[sBall].Y - restPosition[sBall].Y) * run.Unit - world[ball].Translation.Y);
                }
                // Sideways: the ankle where the source's is from the hip joint, scaled; a foot that is
                // down, on its ball instead (above).
                var shift = Vector3.Zero;
                if (o.FeetPin != "none")
                {
                    var place = hip + (position[sFoot] - position[sThigh]) * run.Unit;
                    shift = new Vector3(place.X - ankle.X, 0, place.Z - ankle.Z);
                }
                if (ball >= 0 && onBallOf[leg][f] > 0)
                {
                    var place = position[sBall] * run.Unit + anchorOf[leg][f];
                    var onBall = new Vector3(place.X - world[ball].Translation.X, 0, place.Z - world[ball].Translation.Z);
                    shift = Vector3.Lerp(shift, onBall, onBallOf[leg][f] * levelOf[leg][f]);
                }
                // A body that lies down carries no weight on its feet: they are only kept out of the ground.
                shift *= 1 - lying;
                var target = ankle + shift + new Vector3(0, lift, 0);
                float upper = (knee - hip).Length(), lower = (ankle - knee).Length();
                var reach = target - hip;
                var distance = reach.Length();
                if (upper < 1e-6f || lower < 1e-6f || distance < 1e-6f) continue;
                var along = reach / distance;
                var clamped = Math.Clamp(distance, MathF.Abs(upper - lower) + 1e-4f, (upper + lower) * 0.9995f);
                run.FootReachMiss = MathF.Max(run.FootReachMiss, MathF.Abs(distance - clamped));
                // The knee's hinge: the side axis the thigh carries (a knee bends forward), and where the
                // leg as the rule left it is clearly bent, the axis it is bent about. A straight leg then
                // keeps a steady knee.
                var hinge = Vector3.Transform(restHinge, Quaternion.Normalize(RotationOf(world[thigh]) * Quaternion.Inverse(restRot[thigh])));
                var bentAbout = Vector3.Cross(Vector3.Normalize(knee - hip), Vector3.Normalize(ankle - knee));
                var bentBy = bentAbout.Length();
                if (bentBy > 1e-4f)
                {
                    bentAbout /= bentBy;
                    if (Vector3.Dot(bentAbout, hinge) < 0) bentAbout = -bentAbout;
                    hinge = Vector3.Normalize(Vector3.Lerp(hinge, bentAbout, Smooth((bentBy - 0.1f) / 0.3f)));
                }
                var bend = Vector3.Cross(along, hinge);
                if (bend.Length() < 1e-5f) continue;
                bend = Vector3.Normalize(bend);
                var x = (upper * upper - lower * lower + clamped * clamped) / (2 * clamped);
                var newKnee = hip + along * x + bend * MathF.Sqrt(MathF.Max(0, upper * upper - x * x));
                var newAnkle = hip + along * clamped;
                Quaternion footTurn = RotationOf(world[foot]);
                var thighTurn = Quaternion.Normalize(RigSkeleton.Swing(Vector3.Normalize(knee - hip), Vector3.Normalize(newKnee - hip)) * RotationOf(world[thigh]));
                var calfTurn = Quaternion.Normalize(RigSkeleton.Swing(Vector3.Normalize(ankle - knee), Vector3.Normalize(newAnkle - newKnee)) * RotationOf(world[calf]));
                var above = bones[thigh].ParentIndex < 0 ? Quaternion.Identity : RotationOf(world[bones[thigh].ParentIndex]);
                run.Frames[f][thigh] = run.Frames[f][thigh] with { R = Quaternion.Normalize(Quaternion.Inverse(above) * thighTurn) };
                run.Frames[f][calf] = run.Frames[f][calf] with { R = Quaternion.Normalize(Quaternion.Inverse(thighTurn) * calfTurn) };
                run.Frames[f][foot] = run.Frames[f][foot] with { R = Quaternion.Normalize(Quaternion.Inverse(calfTurn) * footTurn) };
            }
        }
        return run;
    }

    // What the rule needs of a skinned character: its soles by side (the vertices its foot and toe
    // bones carry that lie low at rest: the bottom third under the ankle), and its trunk (the
    // vertices of hips, spine, neck, head, collar bones and thighs).
    public static List<SkinPoint> Skin(Rigged rig)
    {
        var points = new List<SkinPoint>();
        var canonical = rig.Bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        foreach (var side in new[] { "left", "right" })
        {
            var foot = Array.IndexOf(canonical, side + "foot");
            if (foot < 0) continue;
            var own = new HashSet<int> { foot };
            for (var j = 0; j < rig.Bones.Count; j++)
                if (rig.Bones[j].ParentIndex >= 0 && own.Contains(rig.Bones[j].ParentIndex)) own.Add(j);
            var carried = Enumerable.Range(0, rig.Mesh.P.Length).Where(v => rig.W[v].Where(w => own.Contains(w.Bone)).Sum(w => w.W) >= 0.9f).ToList();
            if (carried.Count == 0) continue;
            var ground = carried.Min(v => rig.Mesh.P[v].Y);
            var band = (rig.Head[foot].Y - ground) / 3;
            foreach (var v in carried)
                if (rig.Mesh.P[v].Y <= ground + band)
                    points.Add(new SkinPoint(side, rig.Mesh.P[v], rig.W[v].Where(w => own.Contains(w.Bone)).Select(w => (w.Bone, w.W / rig.W[v].Where(x => own.Contains(x.Bone)).Sum(x => x.W))).ToArray()));
        }
        var trunk = new HashSet<string> { "hips", "spine", "spine1", "spine2", "neck", "head", "leftshoulder", "rightshoulder", "leftupleg", "rightupleg" };
        for (var v = 0; v < rig.Mesh.P.Length; v++)
            if (rig.Dominant(v) is var bone and >= 0 && trunk.Contains(canonical[bone]))
                points.Add(new SkinPoint("trunk", rig.Mesh.P[v], rig.W[v]));
        return points;
    }

    // The speed the source's feet travel at while they are down (m/s, at the character's size): the
    // median step of the low feet along the way they go. A clip made in place has no travel in its
    // root to read its speed from; its feet on the ground still ride the belt. 0 when no foot is
    // down for two frames together.
    public static double FootSpeed(ClipRun run)
    {
        var frames = run.SourcePos.Length;
        var hips = Array.IndexOf(run.Canonical, "hips");
        if (frames < 2 || hips < 0) return 0;
        var low = 0.025f * (run.Bones[hips].Model.Translation.Y - run.Bones.Min(b => b.Model.Translation.Y));
        var steps = new List<Vector3>();
        foreach (var side in new[] { "left", "right" })
        {
            var ball = Array.IndexOf(run.Canonical, side + "toebase") is var toe and >= 0 && run.Source[toe] >= 0 ? toe : Array.IndexOf(run.Canonical, side + "foot");
            if (ball < 0 || run.Source[ball] < 0) continue;
            var joint = run.Source[ball];
            bool Down(int f) => (run.SourcePos[f][joint].Y - run.SourceRest[joint].Y) * run.Unit <= low;
            for (var f = 0; f + 1 < frames; f++)
                if (Down(f) && Down(f + 1))
                {
                    var step = (run.SourcePos[f + 1][joint] - run.SourcePos[f][joint]) * run.Unit;
                    steps.Add(new Vector3(step.X, 0, step.Z));
                }
        }
        if (steps.Count == 0) return 0;
        var sum = steps.Aggregate(Vector3.Zero, (a, b) => a + b);
        if (sum.Length() < 1e-6f) return 0;
        var way = Vector3.Normalize(sum);
        var along = steps.Select(step => Vector3.Dot(step, way)).OrderBy(v => v).ToList();
        return Math.Max(0, along[along.Count / 2]) * run.Fps;
    }

    // Each bone's world per frame, from local poses.
    public static Matrix4x4[] Worlds(List<RigBone> bones, Pose[] frame)
    {
        var world = new Matrix4x4[bones.Count];
        for (var j = 0; j < world.Length; j++)
            world[j] = bones[j].ParentIndex < 0 ? frame[j].Matrix : frame[j].Matrix * world[bones[j].ParentIndex];
        return world;
    }
}
