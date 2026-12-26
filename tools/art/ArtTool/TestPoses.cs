//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The poses every rig is bent into before its game's clips are looked at, so that one with three calm clips is held to the same as
//  one with sixty, and one without any is judged at all. A person's are made here, for its own proportions, from directions
//  (PoseKit) and by its bones' names: nothing of a game's in them. Any other rig has its own from its game, a clip a
//  skeleton (art.cfg [skeleton horse*] poses =), of which Draft writes a first one; until it has any, and where no clip of its mesh bends it
//  either, each joint whose limits are known goes to both ends of them. Each is the clip `poses` to every call: `look zebra clip=poses`,
//  a pose each Step frames, held by nobody and played by nobody.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MeshConvert;
using MeshConvert.AutoRig;
using MeshConvert.Joints;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;
using AnimFile = NoZ.Editor.Graphics3D.AnimFile;

namespace NoZ.Art;

public static class TestPoses
{
    public const string Called = "poses";
    public const int Step = 3;                          // frames from one pose to the next: every one of them is looked at (Breaks)
    private const float Further = 15f, Unknown = 30f;   // degrees past what the game's clips do; where they do nothing

    private static readonly ConditionalWeakTable<Model, Kept> Known = [];
    private sealed record Kept(string Key, Take? Take, string[] Names, bool Limits = false);

    // Null: nobody has any for this skeleton.
    public static Take? Of(Game game, Model model) => For(game, model).Take;

    // Whether it has none of its own, and what it is bent into are its joints' limits.
    public static bool ByLimits(Game game, Model model) => For(game, model).Limits;

    // What the pose at a frame is called.
    public static string Name(Game game, Model model, float frame) =>
        For(game, model).Names.ElementAtOrDefault((int)MathF.Round(frame / Step)) is { Length: > 0 } name ? name : FormattableString.Invariant($"frame {frame:0.#}");

    // All of them in their order, Step frames apart.
    public static string[] Names(Game game, Model model) => For(game, model).Names;

    // Every one of them, each bone's way from rest into it. None: nobody has any for this skeleton.
    public static IReadOnlyList<(string Name, Dictionary<string, Matrix4x4> Bones)> All(Game game, Model model)
    {
        if (Of(game, model) is not { } take) return [];
        return Together.Of((int)MathF.Round(take.Last / Step) + 1, i =>
        {
            var (pose, world, skin) = (new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount]);
            take.Sample(i * Step / take.Fps, pose, new JointPose[pose.Length]);
            take.Mesh.ComputeSkin(pose, world, skin);
            var bones = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
            for (var j = 0; j < skin.Length; j++) bones.TryAdd(take.Mesh.JointNames[j], skin[j]);
            return (Name(game, model, i * Step), bones);
        });
    }

    private static Kept For(Game game, Model model)
    {
        if (!model.Rigged) return new("", null, []);
        var its = Skeleton.Of(game, model);
        var key = its.Poses.Length > 0 ? $"{its.Poses} {FileMark.Of(Path.GetFullPath(Path.Combine(game.Root, its.Poses)))}" : its.Person ? "" : $"limits {its.Stiff || model.Played.Any()} " + string.Join(' ', Enumerable.Range(0, model.Skeleton.JointCount).Select(its.LimitOf));
        lock (Known)
        {
            if (Known.TryGetValue(model, out var known) && known.Key == key) return known;
            var made = Make(game, model, its, key);
            Known.AddOrUpdate(model, made);
            return made;
        }
    }

    private static Kept Make(Game game, Model m, Skeleton its, string key)
    {
        if (its.Poses.Length > 0)
        {
            var path = Path.GetFullPath(Path.Combine(game.Root, its.Poses));
            if (!File.Exists(path)) throw new ArtException($"art.cfg [{its.Named}] poses: there is no {its.Poses}");
            var take = m.Take(new MeshClipRef { Name = Called, Path = path });
            var names = new string[(int)(take.Last / Step) + 1];
            foreach (var marker in take.File.Markers) if ((int)MathF.Round(marker.Frame / Step) is >= 0 and var at && at < names.Length) names[at] = marker.Name.Replace('_', ' ');
            return new(key, take, names);
        }
        if (!its.Person)
        {
            if (its.Stiff || m.Played.Any() || Bends(game, m, limits: true) is not { Poses.Count: > 1 } bends) return new(key, null, []);
            return new(key, Written(game, m, Text(m.Skeleton, bends)), [.. bends.Poses.Select(p => p.Name)], Limits: true);
        }
        var poses = Person(m.Skeleton);
        return new(key, Written(game, m, Text(m.Skeleton, poses)), [.. poses.Select(p => p.Name)]);
    }

    public static Take Written(Game game, Model m, string text, string called = Called)
    {
        var file = Path.Combine(game.Work, "poses", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16] + AnimFile.Extension);
        if (!File.Exists(file)) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); }
        return m.Take(new MeshClipRef { Name = called, Path = file });
    }

    // One of those, and no clip: nothing of it moves from one to the next.
    public static bool Is(Game game, MeshClipRef clip) => Path.GetDirectoryName(clip.Path) == Path.Combine(game.Work, "poses");

    // ---- a person's ----

    private static List<(string Name, Matrix4x4[] World)> Person(SkinnedMesh mesh)
    {
        var (rest, skin) = (new Matrix4x4[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        mesh.ComputeSkin(mesh.RestPose, rest, skin);
        var rig = BodyRig.Find([.. Enumerable.Range(0, mesh.JointCount).Select(j => new RigBone { Name = mesh.JointNames[j], ParentIndex = mesh.Parents[j], Model = rest[j] })]);
        var all = new List<(string, Matrix4x4[])> { ("at rest", PoseKit.Rest(rig)) };
        if (rig.Why.Length > 0) return all;
        Vector3 U = rig.Up, R = rig.RightAxis, F = rig.Forward;
        Vector3 Arm(Limb l, float ahead, float aside) => PoseKit.Way(rig, l, ahead, aside);
        Vector3 Leg(Limb l, float ahead, float aside) => PoseKit.LegWay(rig, l, ahead, aside);

        void Add(string name, Action<Matrix4x4[]> pose)
        {
            var world = PoseKit.Rest(rig);
            pose(world);
            all.Add((name, world));
        }
        void Both(string name, Action<Matrix4x4[], Limb> pose) => Add(name, w => { foreach (var l in rig.Limbs) pose(w, l); });
        // The collarbone goes along with an arm above the shoulder, a third of the way.
        void Raise(Matrix4x4[] w, Limb l, float degrees)
        {
            if (l.Collar >= 0 && l.Upper >= 0) PoseKit.Turn(rig, w, l.Collar, Vector3.Cross(Vector3.Normalize(w[l.Upper].Translation - w[l.Collar].Translation), U), degrees);
        }
        void Hang(Matrix4x4[] w, Limb l) => PoseKit.Arm(rig, w, l, Arm(l, 0f, 8f), Arm(l, 15f, 4f));

        if (rig.Arms)
        {
            Both("elbows bent 90", (w, l) => PoseKit.Arm(rig, w, l, Arm(l, 0f, 8f), Arm(l, 90f, 4f)));
            Both("elbows bent 140", (w, l) => PoseKit.Arm(rig, w, l, Arm(l, 10f, 8f), Arm(l, 150f, 4f)));
            Both("arms up", (w, l) => { Raise(w, l, 28f); PoseKit.Arm(rig, w, l, Arm(l, 150f, 14f), Arm(l, 162f, 8f)); });
            Both("arms ahead", (w, l) => PoseKit.Arm(rig, w, l, Arm(l, 88f, 0f), Arm(l, 98f, 0f)));
            Both("arms aside", (w, l) => { Raise(w, l, 8f); PoseKit.Arm(rig, w, l, Arm(l, 0f, 90f), Vector3.Normalize(Arm(l, 0f, 90f) + F * 0.15f)); });
            Both("arms back", (w, l) => PoseKit.Arm(rig, w, l, Arm(l, -45f, 10f), Arm(l, -30f, 8f)));
            foreach (var l in rig.Limbs)
                Add($"{l.Side} arm across", w => { Hang(w, l == rig.Left ? rig.Right : rig.Left); PoseKit.Arm(rig, w, l, Arm(l, 75f, -35f), Vector3.Normalize(-R * l.Out + F * 0.3f)); });
            Both("arms aside, forearms up", (w, l) => { Raise(w, l, 10f); PoseKit.Arm(rig, w, l, Arm(l, 0f, 88f), Vector3.Normalize(U + F * 0.15f)); });
            Both("arms aside, forearms down", (w, l) => PoseKit.Arm(rig, w, l, Arm(l, 0f, 75f), Vector3.Normalize(-U + F * 0.25f)));
            foreach (var (name, degrees) in new[] { ("wrists bent", 60f), ("wrists back", -55f) })
                Both(name, (w, l) =>
                {
                    Hang(w, l);
                    if (l.Hand < 0 || l.Fore < 0) return;
                    var along = Vector3.Normalize(w[l.Hand].Translation - w[l.Fore].Translation);
                    var palm = l.Fingers is { } hand ? Vector3.Normalize(Vector3.TransformNormal(hand.Volar, w[l.Hand])) : -R * l.Out;
                    if (Vector3.Cross(along, palm) is var axis && axis.LengthSquared() > 1e-4f) PoseKit.Turn(rig, w, l.Hand, axis, degrees);
                });
            if (rig.Hands.Hands.Count > 0)
                Both("fists", (w, l) =>
                {
                    Hang(w, l);
                    foreach (var finger in l.Fingers?.Fingers ?? [])
                        for (var k = 0; k < finger.Bones.Length; k++)
                            PoseKit.Turn(rig, w, finger.Bones[k], Vector3.TransformNormal(finger.Hinge[k], w[finger.Bones[k]]), finger.Thumb ? 25f : 75f);
                });
        }
        if (rig.Legs)
        {
            foreach (var l in rig.Limbs)
            {
                var other = l == rig.Left ? rig.Right : rig.Left;
                Add($"{l.Side} thigh up, the other back", w => { PoseKit.Leg(rig, w, l, Leg(l, 95f, 4f), Leg(l, 5f, 3f)); PoseKit.Leg(rig, w, other, Leg(other, -25f, 3f), Leg(other, -45f, 3f)); });
            }
            Both("knees bent 90", (w, l) => PoseKit.Leg(rig, w, l, Leg(l, 0f, 3f), Leg(l, -90f, 3f)));
            Both("a deep crouch", (w, l) => { PoseKit.Leg(rig, w, l, Leg(l, 115f, 12f), Leg(l, -25f, 4f)); PoseKit.FootFlat(rig, w, l); });
            Both("legs apart", (w, l) => PoseKit.Leg(rig, w, l, Leg(l, 0f, 42f), Leg(l, 0f, 42f)));
            Both("feet down", (w, l) => PoseKit.Turn(rig, w, l.Foot, R, -40f));
            Both("feet up", (w, l) => PoseKit.Turn(rig, w, l.Foot, R, 25f));
        }
        // Each joint of the back and the neck has its share.
        void Share(Matrix4x4[] w, int[] chain, Vector3 axis, float degrees) { foreach (var b in chain.Skip(1)) PoseKit.Turn(rig, w, b, axis, degrees / Math.Max(chain.Length - 1, 1)); }
        if (rig.SpineChain.Length > 1)
        {
            Add("trunk ahead", w => Share(w, rig.SpineChain, R, -45f));
            Add("trunk back", w => Share(w, rig.SpineChain, R, 22f));
            Add("trunk turned", w => Share(w, rig.SpineChain, U, 38f));
            Add("trunk aside", w => Share(w, rig.SpineChain, F, 25f));
        }
        if (rig.NeckChain.Length > 1)
        {
            Add("head ahead", w => Share(w, rig.NeckChain, R, -42f));
            Add("head back", w => Share(w, rig.NeckChain, R, 38f));
            Add("head turned", w => Share(w, rig.NeckChain, U, 62f));
        }
        foreach (var name in PoseKit.Names.Where(n => n != "stand")) all.Add((name, PoseKit.Make(rig, name)));

        // What swings hangs on none of these: each to and fro, both ways of its own.
        var swung = Enumerable.Range(0, mesh.JointCount).Where(j => mesh.JointNames[j].Contains("swing", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (swung.Length > 0)
            foreach (var (name, axis, degrees) in new[] { ("what swings, ahead", R, 25f), ("what swings, back", R, -25f), ("what swings, aside", F, 25f) })
                Add(name, w => { foreach (var j in swung) PoseKit.Turn(rig, w, j, axis, degrees); });
        return all;
    }

    // ---- as a clip ----

    private static string Text(SkinnedMesh mesh, List<(string Name, Matrix4x4[] World)> poses)
    {
        var turns = poses.Select(p => p.World.Select(m => BodyRig.Turn(m)).ToArray()).ToArray();
        var rest = turns[0];
        Quaternion Local(Quaternion[] world, int j) => mesh.Parents[j] is >= 0 and var up ? Quaternion.Conjugate(world[up]) * world[j] : world[j];
        return Text(mesh, poses.Count, poses.Select(p => p.Name), (i, j) => Quaternion.Conjugate(Local(rest, j)) * Local(turns[i], j));
    }

    // turn: a joint's in a pose, from its rest and in its own frame.
    public static string Text(SkinnedMesh mesh, int count, IEnumerable<string> names, Func<int, int, Quaternion> turn)
    {
        var text = new StringBuilder(FormattableString.Invariant($"version 1\nanim fps=30 end={(count - 1) * Step}\nmarkers {{\n"));
        foreach (var (name, i) in names.Select((n, i) => (n, i))) text.Append($"    marker {new string([.. name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '.' ? c : '_')]).Replace("__", "_")} {i * Step}\n");
        text.Append("}\n");
        for (var j = 0; j < mesh.JointCount; j++)
        {
            if (mesh.JointNames[j].Contains('/')) continue;             // a prop's own
            Quaternion[] its = [.. Enumerable.Range(0, count).Select(i => turn(i, j))];
            if (its.All(q => MathF.Abs(q.W) > 0.999999f)) continue;
            text.Append($"bone {mesh.JointNames[j]} {{\n");
            Vector3? near = null;
            for (var i = 0; i < its.Length; i++)
            {
                near = RigImporter.ToEulerXyz(its[i], near);
                text.Append(FormattableString.Invariant($"    r {i * Step} {near.Value.X:0.##} {near.Value.Y:0.##} {near.Value.Z:0.##}\n"));
            }
            text.Append("}\n");
        }
        return text.ToString();
    }

    // ---- the first draft of another rig's ----

    // Every joint alone, both sides at once, both ways about the axis it bends in: as far as its limits, else as the game's clips go and
    // somewhat further; then each limb as a chain.
    public static (string Text, string Said) Draft(Game game, Model model)
    {
        var its = Bends(game, model, limits: false);
        return (Text(model.Skeleton, its), $"{its.Poses.Count} poses of {its.Axes.Count} joints, {(its.Limited > 0 ? $"{its.Limited} as far as their limits, the rest " : "")}as far as {(its.Clips > 0 ? $"its {its.Clips} clips go and {Further:0} degrees further" : $"{Unknown:0} degrees, for it has no clips")}");
    }

    private sealed record Bent(List<(string Name, Dictionary<int, float> Turns)> Poses, Dictionary<int, Vector3> Axes, int Limited, int Clips);

    private static string Text(SkinnedMesh mesh, Bent its) =>
        Text(mesh, its.Poses.Count, its.Poses.Select(p => p.Name), (i, j) => its.Poses[i].Turns.TryGetValue(j, out var degrees) ? Quaternion.CreateFromAxisAngle(its.Axes[j], degrees * (MathF.PI / 180f)) : Quaternion.Identity);

    // limits: only the joints whose limits are known, a ragdoll's that goes right round is none.
    private static Bent Bends(Game game, Model model, bool limits)
    {
        var (mesh, its) = (model.Skeleton, Skeleton.Of(game, model));
        var own = mesh.JointNames.Select(n => !n.Contains('/')).ToArray();
        var moves = Skinned(mesh);
        int[] joints = [.. Enumerable.Range(0, mesh.JointCount).Where(j => own[j] && mesh.Parents[j] >= 0 && moves[j] && (!limits || its.LimitOf(j) is { } l && (l.Axis != Vector3.Zero ? l.Max - l.Min < 360f : l.Swing < 180f)))];
        var axes = joints.ToDictionary(j => j, j => its.LimitOf(j) is { } limit && limit.Axis != Vector3.Zero ? limit.Axis : Skeleton.HingeOf(mesh, j));
        var (range, clips) = (joints.ToDictionary(j => j, _ => (Min: 0f, Max: 0f)), 0);
        foreach (var clip in model.Played)
        {
            Take take;
            try { take = model.Take(clip); }
            catch (ArtException) { continue; }
            clips++;
            var (pose, offsets) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount]);
            for (var f = 0; f < take.Clip.FrameCount; f += Step)
            {
                take.Sample(f / take.Clip.SampleRate, pose, offsets);
                foreach (var j in joints)
                {
                    var angle = About(Quaternion.Conjugate(mesh.RestPose[j].Rotation) * pose[j].Rotation, axes[j]);
                    range[j] = (MathF.Min(range[j].Min, angle), MathF.Max(range[j].Max, angle));
                }
            }
        }
        (float Min, float Max) Far(int j)
        {
            if (its.LimitOf(j) is { } limit) return limit.Axis != Vector3.Zero ? (limit.Min, limit.Max) : (-MathF.Min(limit.Swing, 90f), MathF.Min(limit.Swing, 90f));
            var (min, max) = range[j];
            return max - min < 3f ? (-Unknown, Unknown) : (MathF.Max(min - Further, -150f), MathF.Min(max + Further, 150f));
        }

        var poses = new List<(string Name, Dictionary<int, float> Turns)> { ("at rest", []) };
        string Plain(int j) => System.Text.RegularExpressions.Regex.Replace(MeshWhole.LastOf(mesh.JointNames[j]), @"([._][lLrR]|(?<=[a-z])[LR])$|^(Left|Right)", "");
        var pairs = joints.GroupBy(Plain).Select(g => g.ToArray()).ToArray();
        foreach (var pair in pairs)
        {
            if (!limits || pair.Any(j => Far(j).Min < 0f)) poses.Add(($"{Plain(pair[0])} back", pair.ToDictionary(j => j, j => Far(j).Min)));
            if (!limits || pair.Any(j => Far(j).Max > 0f)) poses.Add(($"{Plain(pair[0])} ahead", pair.ToDictionary(j => j, j => Far(j).Max)));
        }
        // A chain: joints with one below them, one after the other.
        foreach (var root in joints.Where(j => Skeleton.Children(mesh, own, mesh.Parents[j]).Length != 1))
        {
            var chain = new List<int>();
            for (var j = root; ; j = Skeleton.Children(mesh, own, j)[0]) { if (axes.ContainsKey(j)) chain.Add(j); if (Skeleton.Children(mesh, own, j).Length != 1) break; }
            // Its other side goes with the first.
            if (chain.Count < 2 || BoneSides.Side(mesh.JointNames[root]) < 0) continue;
            int[] all = [.. chain, .. joints.Where(j => BoneSides.Side(mesh.JointNames[j]) < 0 && chain.Any(c => Plain(c) == Plain(j)))];
            poses.Add(($"{Plain(root)} chain back", all.ToDictionary(j => j, j => Far(j).Min * 0.7f)));
            poses.Add(($"{Plain(root)} chain ahead", all.ToDictionary(j => j, j => Far(j).Max * 0.7f)));
        }
        return new(poses, axes, joints.Count(j => its.LimitOf(j) != null), clips);
    }

    // The joints some skin really hangs on.
    public static bool[] Skinned(SkinnedMesh mesh)
    {
        var moves = new bool[mesh.JointCount];
        foreach (ref readonly var v in mesh.Vertices.AsSpan()) for (var k = 0; k < 4; k++) if (v.Weights[k] > 0.2f) moves[v.GetJoint(k)] = true;
        return moves;
    }

    // How far a turn goes about an axis, degrees with its sign.
    public static float About(Quaternion q, Vector3 axis)
    {
        if (q.W < 0f) q = -q;
        return 2f * MathF.Atan2(Vector3.Dot(new Vector3(q.X, q.Y, q.Z), axis), q.W) * (180f / MathF.PI);
    }
}
