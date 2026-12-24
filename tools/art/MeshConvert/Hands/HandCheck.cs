//
//  Where hands come from for `hand check`: the first-person arms with each gun (ArmsScene, the gun's
//  surface for `pad`), a rigged character's clips as the engine plays them (ScoreClips), a fist
//  made by curling every finger about its own hinge (Fist: what a game closes on a weapon), a
//  body's third-person holds taken from the first-person arms (HeldAsArms), a clip frame as a pose.
//  And the calls other tools make: `arms check` and `rig ready`.
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert.Hands;

public static class HandCheck
{
    private static readonly Dictionary<ArmsScene, HandRig> ArmsRigs = new(ReferenceEqualityComparer.Instance);

    public static HandRig RigOf(ArmsScene scene)
    {
        lock (ArmsRigs)
        {
            if (!ArmsRigs.TryGetValue(scene, out var rig)) ArmsRigs[scene] = rig = HandRig.Find(scene.Bones);
            return rig;
        }
    }

    private static readonly Dictionary<ArmsScene, HandSkin?> ArmsSkins = new(ReferenceEqualityComparer.Instance);

    // The arms' skin at the finger joints (HandSkin), built once a scene.
    public static HandSkin? SkinOf(ArmsScene scene)
    {
        lock (ArmsSkins)
        {
            if (ArmsSkins.TryGetValue(scene, out var skin)) return skin;
            var rig = RigOf(scene);
            skin = rig.Hands.Count == 0 ? null : HandSkin.Of(scene);
            skin?.Build(rig);
            return ArmsSkins[scene] = skin;
        }
    }

    // On the screen: in front of the arms' camera and within its view, a tenth wider.
    public static Func<Vector3, bool> OnScreen(ArmsScene scene)
    {
        var tan = MathF.Tan(scene.FovY * MathF.PI / 360) * 1.1f;
        var view = scene.View;
        return p =>
        {
            var v = Vector3.Transform(p, view);
            return v.Z < -0.05f && MathF.Abs(v.Y / v.Z) <= tan && MathF.Abs(v.X / v.Z) <= tan * 16 / 9;
        };
    }

    // A first-person clip with the skin rows: on the screen only.
    public static HandClip WithSkin(ArmsScene scene, HandClip clip)
    {
        clip.Skin = SkinOf(scene);
        clip.Seen = OnScreen(scene);
        return clip;
    }

    // One first-person clip with its gun (arms check calls this per clip).
    public static List<HandRow> Arms(ArmsScene scene, string name, GameClip clip)
    {
        var rig = RigOf(scene);
        return HandScan.Clip(rig, WithSkin(scene, ArmsClip(scene, name, clip)), r => ShowArms(scene.Path, r));
    }

    // The arms' skin at rest and each joint bent alone (`skin.loops`, `bend 45`, `bend far`): once a mesh.
    public static List<HandRow> ArmsRest(ArmsScene scene) => SkinOf(scene) is { } skin ? skin.RestRows(RigOf(scene), scene.Path) : [];

    // The finger FAILs that make `arms check` fail (exit 2).
    public static int ArmsFails(IEnumerable<HandRow> rows) => rows.Count(r => r.Status == "FAIL");


    public static HandClip ArmsClip(ArmsScene scene, string name, GameClip clip)
    {
        var end = (int)Math.Round(clip.Anim.End ?? 0);
        var world = new Matrix4x4[end + 1][];
        for (var f = 0; f <= end; f++) world[f] = clip.World(f);
        return new HandClip
        {
            Name = name, Gun = scene.Gun, Owner = scene.Path, Fps = clip.Anim.Fps > 0 ? clip.Anim.Fps : 30, Loop = clip.Anim.Loop == true, World = world,
            Held = f => scene.GunSurface(scene.Skin(world[f], all: false)),
        };
    }

    public static string ShowArms(string mesh, HandRow r) =>
        $"MeshConvert hand check {Q(mesh)} --clips {r.Clip} --sheet {r.Clip}_{r.Frame}.png --top 4";

    public static string ShowMesh(string mesh, HandRow r) =>
        r.Clip == "rest" ? $"MeshConvert hand check {Q(mesh)} --pose rest" : $"MeshConvert hand check {Q(mesh)} --clips {r.Clip.Split(' ')[0]} --sheet {r.Clip.Split(' ')[0]}_{r.Frame}.png --top 4";

    private static string Q(string path) => path.Contains(' ') ? $"\"{path}\"" : path;

    // A rigged character's clips (all, or `only`), as the game plays them.
    public static List<HandClip> Clips(Rigged rig, string? only)
    {
        var clips = new List<HandClip>();
        foreach (var c in ScoreClips.Load(rig, only))
            clips.Add(new HandClip { Name = c.Name, Owner = rig.Path, Fps = c.Fps, Loop = c.Loops, World = c.Play.World });
        return clips;
    }

    // The rig ready rows of one clip: one row, `clip.<clip>.hands`, its worst finger.
    public static (string Status, string Text, string Show) Ready(Rigged rig, ScoreClip clip, string mesh)
    {
        var hands = HandRig.Find(rig.Bones);
        if (hands.Hands.Count == 0) return ("PASS", $"no fingers to judge ({hands.Why})", "");
        var rows = HandScan.Clip(hands, new HandClip { Name = clip.Name, Owner = rig.Path, Fps = clip.Fps, Loop = clip.Loops, World = clip.Play.World });
        var faults = HandScan.Faults(HandScan.Rank(rows));
        var show = $"MeshConvert hand check {Q(mesh)} --clips {clip.Name} --sheet hands_{clip.Name}.png";
        if (faults.Count == 0) return ("PASS", "every finger within what a hand can do", show);
        var worst = faults[0].Worst;
        var fails = faults.Count(f => f.Worst.Status == "FAIL");
        var looks = faults.Count(f => f.Worst.Status == "LOOK");
        return (worst.Status, $"{worst.Place} @{worst.Frame}: {worst.Text} ({fails} FAIL, {looks} LOOK faults)", show);
    }

    // Poses that are not a clip: `rest`, `gamefist` (Fist), a curl or a named shape, `<clip>@<frame>`.
    public static HandClip Pose(Rigged rig, string pose)
    {
        var bones = rig.Bones;
        var rest = bones.Select(b => b.RestLocal).ToArray();
        if (pose == "rest") return new HandClip { Name = "rest pose", Owner = rig.Path, World = [ClipFix.World(rig, rest)] };
        if (pose == "gamefist") return new HandClip { Name = "gamefist (the game's melee fist)", Owner = rig.Path, World = [Fist(rig)] };
        if (pose.StartsWith("curl:", StringComparison.Ordinal) || HandShapes.Names.Contains(pose))
        {
            var world = ClipFix.World(rig, rest);
            var hands = HandRig.Find(bones);
            foreach (var hand in hands.Hands)
            {
                if (pose.StartsWith("curl:", StringComparison.Ordinal))
                {
                    var by = float.Parse(pose[5..], System.Globalization.CultureInfo.InvariantCulture);
                    var start = HandMeasure.Read(hands, hand, world);
                    HandPose.Shape(hands, hand, world, (f, k) => f.Thumb ? null : (start.Joints[hand.Fingers.IndexOf(f)][k].Flex + by, start.Joints[hand.Fingers.IndexOf(f)][k].Side, 0));
                }
                else HandPose.Shape(hands, hand, world, HandShapes.Of(pose));
            }
            return new HandClip { Name = pose, Owner = rig.Path, World = [world] };
        }
        if (pose.Contains('@'))
        {
            var name = pose[..pose.IndexOf('@')];
            var frame = int.Parse(pose[(pose.IndexOf('@') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            var clip = ScoreClips.Load(rig, name)[0];
            return new HandClip { Name = $"{name}@{frame}", Owner = rig.Path, Fps = clip.Fps, World = [clip.Play.World[Math.Clamp(frame, 0, clip.Play.Frames - 1)]] };
        }
        throw new ArgumentException($"--pose {pose}: rest, gamefist (the game's melee fist), curl:<degrees>, {string.Join(", ", HandShapes.Names)} or <clip>@<frame>");
    }

    // A fist as a game makes it in code: each finger but the thumb curled about its own hinge (its first
    // bone's rest direction crossed with the palm's normal, toward the palm), the knuckle and the middle
    // joint 72 degrees, the end joint 48.
    public const float GameFistDegrees = 72;

    public static Matrix4x4[] Fist(Rigged rig)
    {
        var bones = rig.Bones;
        var count = bones.Count;
        var restWorld = bones.Select(b => b.Model).ToArray();
        var local = bones.Select(b => b.RestLocal).ToArray();
        foreach (var side in new[] { "Left", "Right" })
        {
            int Find(string n) => Array.FindIndex(rig.Short, s => s == side + n);
            int hand = Find("Hand"), index = Find("HandIndex1"), middle = Find("HandMiddle1"), pinky = Find("HandPinky1"), thumb = Find("HandThumb2");
            if (hand < 0 || index < 0 || middle < 0 || pinky < 0 || thumb < 0) continue;
            Vector3 h = restWorld[hand].Translation, i = restWorld[index].Translation, m = restWorld[middle].Translation, pk = restWorld[pinky].Translation, t = restWorld[thumb].Translation;
            var up = Vector3.Normalize(i - pk);
            var knuckles = m - h;
            knuckles = Vector3.Normalize(knuckles - up * Vector3.Dot(knuckles, up));
            var x = Vector3.Cross(up, -knuckles);
            var palm = Vector3.Dot(t - h, x) >= 0f ? x : -x;
            Quaternion Curl(int j)
            {
                var name = rig.Short[j];
                var degrees = name[^1] switch { '1' or '2' => GameFistDegrees, '3' => GameFistDegrees * (2f / 3f), _ => 0f };
                int first = Array.FindIndex(rig.Short, s => s == name[..^1] + "1"), second = Array.FindIndex(rig.Short, s => s == name[..^1] + "2");
                if (degrees == 0 || first < 0 || second < 0) return Quaternion.Identity;
                var along = restWorld[second].Translation - restWorld[first].Translation;
                var axis = Vector3.Cross(along, palm);
                if (axis.LengthSquared() < 1e-12f) return Quaternion.Identity;
                var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180f);
                return Vector3.Dot(Vector3.Transform(along, turn) - along, palm) >= 0f ? turn : Quaternion.Inverse(turn);
            }
            // w = local * parentWorld, then for a finger joint w = w * turn.
            var curled = new Quaternion[count];
            for (var j = 0; j < count; j++)
            {
                var parent = bones[j].ParentIndex;
                var parentWorld = parent < 0 ? Quaternion.Identity : curled[parent];
                var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(local[j]));
                var w = Quaternion.Concatenate(q, parentWorld);
                var digit = j != hand && Below(bones, j, hand);
                if (digit && !rig.Short[j].Contains("Thumb", StringComparison.Ordinal))
                {
                    w = Quaternion.Concatenate(w, Curl(j));
                    var l = Quaternion.Normalize(Quaternion.Concatenate(w, Quaternion.Inverse(parentWorld)));
                    local[j] = Matrix4x4.CreateFromQuaternion(l) * Matrix4x4.CreateTranslation(local[j].Translation);
                }
                curled[j] = w;
            }
        }
        return ClipFix.World(rig, local);
    }

    private static bool Below(IReadOnlyList<RigBone> bones, int j, int ancestor)
    {
        for (var p = bones[j].ParentIndex; p >= 0; p = bones[p].ParentIndex) if (p == ancestor) return true;
        return false;
    }

    // A body's third-person holds: its rest pose with the hands' and fingers' rotations of the
    // first-person arms' `<gun>_idle` first frame.
    public static List<HandClip> HeldAsArms(Rigged rig, string arms, IEnumerable<string> guns)
    {
        var clips = new List<HandClip>();
        var armsRig = Rigged.Load(arms);
        foreach (var gun in guns)
        {
            var file = ArmsScene.ClipFile(arms, $"{gun}_idle");
            if (!File.Exists(file)) continue;
            var clip = new GameClip(armsRig.Bones, file);
            var world = clip.World(0);
            var armsLocal = new Matrix4x4[armsRig.Bones.Count];
            for (var j = 0; j < armsLocal.Length; j++)
            {
                var p = armsRig.Bones[j].ParentIndex;
                armsLocal[j] = p >= 0 && Matrix4x4.Invert(world[p], out var inv) ? world[j] * inv : world[j];
            }
            var local = rig.Bones.Select(b => b.RestLocal).ToArray();
            for (var j = 0; j < armsRig.Bones.Count; j++)
            {
                var name = armsRig.Short[j];
                if (!name.Contains("Hand", StringComparison.Ordinal)) continue;
                var k = Array.IndexOf(rig.Short, name);
                if (k < 0) continue;
                // The rotation alone, the body's own offset kept.
                Matrix4x4.Decompose(armsLocal[j], out _, out var q, out _);
                local[k] = Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(local[k].Translation);
            }
            clips.Add(new HandClip { Name = $"hold {gun} (third person)", Gun = gun, Owner = rig.Path, World = [ClipFix.World(rig, local)] });
        }
        return clips;
    }
}
