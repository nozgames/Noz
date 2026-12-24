//
//  `arms check`: do the first-person arms move as arms can? Read from the drawn joints alone, so a
//  clip made in any way is judged the same. Per arm and frame:
//
//    flex, dev   the wrist's bend off straight: toward the palm (+) or the back of the hand (-),
//                toward the thumb (+) or the little finger (-)
//    wring       how far the hand is rolled on the forearm's bone about its length: what the mesh
//                must wring at the wrist (a real one turns the whole forearm)
//    elbow       the bend at the elbow (0 straight), and `roll` the forearm's roll on the upper arm's
//    turn        the hand's roll against the elbow's own plane: + palm up (supination), - palm down;
//                counted where the elbow is on the screen (off it, nobody sees which way it points)
//    hand cm, deg a frame's step of the hand, and `kink`: how far a step is off the steps round it
//    blend cm    the game eases between poses joint by joint (into the aim, out of a cut reload):
//                how far the gun (right) and the hand (left) leave the straight way from this frame
//                to the gun's idle in such a blend. A pose whose arm was solved another way round
//                looks right by itself and throws the gun across the screen in the blend. An aim
//                pose is laid over as it is; any other fade is led by the gun (ViewModelClipFade), so
//                and the left hand on the gun's near side;
//                what is left is the swing it goes out by
//    gap         the hand's nearest skin to the gun (mm; only told, a hand may be on its way)
//
//  A limit is one a person's arm has (Limits); a clip fails past Fail, warns past Warn.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ;

namespace MeshConvert.Arms;

public sealed class ArmFrame
{
    public float Flex, Dev, Wring, Elbow, Roll, Turn, HandCm, HandDeg, KinkCm, KinkDeg, BlendCm, Gap = -1, Curl;
    public float[] Tips = [];               // each finger's end off the gun, mm (thumb first)
    public bool Seen, ElbowSeen;            // the wrist, the elbow is on the screen
}

public sealed class ArmRow
{
    public string Clip = "", Side = "", What = "", Level = "pass";
    public float Value;
    public int Frame;
    public int Frames;                      // how many of the clip's frames are past the warning
    public bool Seen;
}

public static class ArmScan
{
    // Warn, fail: degrees, but for the steps (cm).
    public static readonly Dictionary<string, (float Warn, float Fail)> Limits = new()
    {
        ["flex+"] = (55, 75), ["flex-"] = (50, 70), ["dev+"] = (22, 32), ["dev-"] = (32, 45),
        ["wring"] = (30, 50), ["roll"] = (35, 60), ["elbow"] = (115, 135), ["turn+"] = (85, 105), ["turn-"] = (80, 100),
        ["kink cm"] = (4, 8), ["kink deg"] = (25, 45), ["blend cm"] = (5, 10),
    };

    public static ArmFrame Read(ArmsScene scene, ArmsScene.Limb limb, Matrix4x4[] world)
    {
        var f = new ArmFrame();
        Vector3 shoulder = world[limb.Arm].Translation, elbow = world[limb.Fore].Translation, wrist = world[limb.Hand].Translation;
        var upper = Vector3.Normalize(elbow - shoulder);
        var fore = Vector3.Normalize(wrist - elbow);
        Vector3 Hand(Vector3 v) => Vector3.Normalize(Vector3.TransformNormal(v, world[limb.Hand]));
        Vector3 along = Hand(limb.HandAlong), thumb = Hand(limb.HandThumb), palm = Hand(limb.HandPalm);
        // The bend, in the hand's own planes: which way the hand leans off the forearm's line.
        f.Flex = -MathF.Atan2(Vector3.Dot(fore, palm), Vector3.Dot(fore, along)) * Degrees;
        f.Dev = -MathF.Asin(Math.Clamp(Vector3.Dot(fore, thumb), -1, 1)) * Degrees;
        f.Elbow = Angle(upper, fore);
        // Rolls the mesh sees: against the bone above, the straight rest between them.
        var hand = Rotation(world[limb.Hand]);
        var foreQ = Rotation(world[limb.Fore]);
        f.Wring = Twist(Quaternion.Conjugate(foreQ) * hand, limb.Straight, limb.ForeAlong);
        var armQ = Rotation(world[limb.Arm]);
        var rest = Quaternion.Conjugate(Rotation(scene.Bones[limb.Arm].Model)) * Rotation(scene.Bones[limb.Fore].Model);
        f.Roll = Twist(Quaternion.Conjugate(armQ) * foreQ, rest, limb.ArmAlong);
        // The turn: the thumb's side against the way to the shoulder, about the forearm.
        if (f.Elbow > 12)
        {
            var toShoulder = -upper - fore * Vector3.Dot(-upper, fore);
            var side = thumb - fore * Vector3.Dot(thumb, fore);
            if (toShoulder.LengthSquared() > 1e-6f && side.LengthSquared() > 1e-6f)
            {
                toShoulder = Vector3.Normalize(toShoulder);
                side = Vector3.Normalize(side);
                var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(toShoulder, side), fore), Vector3.Dot(toShoulder, side)) * Degrees;
                f.Turn = limb.Left ? -angle : angle;
            }
        }
        for (var finger = 1; finger < 5; finger++)
            f.Curl += Angle(world[limb.Fingers[finger][1]].Translation - world[limb.Fingers[finger][0]].Translation, world[limb.Fingers[finger][3]].Translation - world[limb.Fingers[finger][2]].Translation) / 4;
        f.Seen = OnScreen(scene, wrist);
        f.ElbowSeen = OnScreen(scene, elbow);
        return f;
    }

    // A point of the model on the arms' camera's screen (a 16:9 one, a little wider).
    public static bool OnScreen(ArmsScene scene, Vector3 p)
    {
        var tan = MathF.Tan(scene.FovY * MathF.PI / 360);
        var seen = Vector3.Transform(p, scene.View);
        return seen.Z < -0.05f && MathF.Abs(seen.Y / seen.Z) < tan * 1.05f && MathF.Abs(seen.X / seen.Z) < tan * 1.8f;
    }

    private const float Degrees = 180 / MathF.PI;
    public static Quaternion Rotation(in Matrix4x4 m) => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    public static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * Degrees;

    // The roll about `axis` (in the parent bone's frame) of a child's rotation on its parent against
    // the straight one.
    private static float Twist(Quaternion on, Quaternion straight, Vector3 axis)
    {
        var q = on * Quaternion.Conjugate(straight);
        return ScoreClips.Wrap(2 * MathF.Atan2(q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z, q.W) * Degrees);
    }

    // Every frame of a clip, both arms. The gap to the gun when asked (slower).
    public static (ArmFrame[] Left, ArmFrame[] Right) Clip(ArmsScene scene, Rig.GameClip clip, Rig.GameClip? idle, bool gaps = true)
    {
        var end = (int)Math.Round(clip.Anim.End ?? 0);
        var worlds = Enumerable.Range(0, end + 1).Select(f => clip.World(f)).ToArray();
        ArmFrame[] One(ArmsScene.Limb limb)
        {
            var frames = worlds.Select(w => Read(scene, limb, w)).ToArray();
            var hands = worlds.Select(w => (P: (w[limb.Hand].Translation + w[limb.Fingers[2][0]].Translation) / 2, Q: Rotation(w[limb.Hand]))).ToArray();
            for (var f = 1; f < frames.Length; f++)
            {
                frames[f].HandCm = (hands[f].P - hands[f - 1].P).Length() * 100;
                frames[f].HandDeg = ScoreClips.Between(hands[f].Q, hands[f - 1].Q);
            }
            // A kink: a step unlike both its neighbours, at 30 frames a second.
            var rate = (float)(clip.Anim.Fps / 30);
            for (var f = 1; f + 1 < frames.Length; f++)
            {
                var steady = (hands[f - 1].P + hands[f + 1].P) / 2;
                frames[f].KinkCm = (hands[f].P - steady).Length() * 100 * rate;
                frames[f].KinkDeg = ScoreClips.Between(hands[f].Q, Quaternion.Slerp(hands[f - 1].Q, hands[f + 1].Q, 0.5f)) * rate;
            }
            return frames;
        }
        var (left, right) = (One(scene.Left), One(scene.Right));
        if (idle != null)
        {
            var bones = scene.Bones;
            JointPose[] still = new JointPose[bones.Count], posed = new JointPose[bones.Count];
            idle.Local(0, still);
            var rest = idle.World(0);
            var world = new Matrix4x4[bones.Count];
            var aim = System.IO.Path.GetFileNameWithoutExtension(clip.Path).Contains("_aim");
            Vector3 Middle(Matrix4x4[] w, ArmsScene.Limb limb) => (w[limb.Hand].Translation + w[limb.Fingers[2][0]].Translation) / 2;
            static float Off(Vector3 p, Vector3 a, Vector3 b)
            {
                var ab = b - a;
                var t = ab.LengthSquared() < 1e-9f ? 0 : Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
                return (p - a - ab * t).Length() * 100;
            }
            for (var f = 0; f <= end; f++)
            {
                clip.Local(f, posed);
                foreach (var u in (float[])[0.25f, 0.5f, 0.75f])
                {
                    for (var j = 0; j < world.Length; j++)
                    {
                        var local = JointPose.Lerp(posed[j], still[j], u).ToMatrix();
                        world[j] = bones[j].ParentIndex >= 0 ? local * world[bones[j].ParentIndex] : local;
                    }
                    Matrix4x4 a = worlds[f][scene.Weapon], b = rest[scene.Weapon], drawn = world[scene.Weapon];
                    var led = Matrix4x4.Identity;
                    if (aim) right[f].BlendCm = MathF.Max(right[f].BlendCm, Off(drawn.Translation, a.Translation, b.Translation));
                    else
                    {
                        Matrix4x4.Invert(ArmsSolve.At(Rotation(drawn), drawn.Translation), out var inverse);
                        led = inverse * ArmsSolve.At(Quaternion.Slerp(Rotation(a), Rotation(b), u), Vector3.Lerp(a.Translation, b.Translation, u));
                    }
                    if (aim) left[f].BlendCm = MathF.Max(left[f].BlendCm, Off(Middle(world, scene.Left), Middle(worlds[f], scene.Left), Middle(rest, scene.Left)));
                    else
                    {
                        // As the game leads it (ViewModelClipFade.Lead): the wrist goes straight on the gun, so
                        // the knuckles stray by the hand's own turn alone.
                        Vector3 OnGun(Vector3 p, Matrix4x4 g) => Vector3.Transform(p - g.Translation, Quaternion.Conjugate(Rotation(g)));
                        var now = drawn * led;
                        Vector3 from = OnGun(worlds[f][scene.Left.Hand].Translation, a), to = OnGun(rest[scene.Left.Hand].Translation, b);
                        var wrist = Vector3.Lerp(from, to, u);
                        var knuckles = wrist + OnGun(Vector3.Transform(Middle(world, scene.Left), led), now) - OnGun(Vector3.Transform(world[scene.Left.Hand].Translation, led), now);
                        left[f].BlendCm = MathF.Max(left[f].BlendCm, Off(knuckles, OnGun(Middle(worlds[f], scene.Left), a), OnGun(Middle(rest, scene.Left), b)));
                    }
                }
            }
        }
        if (gaps)
            Parallel.For(0, worlds.Length, new ParallelOptions { MaxDegreeOfParallelism = 10 }, f =>
            {
                var pose = scene.Skin(worlds[f]);
                var gun = scene.GunSurface(pose);
                left[f].Gap = Gap(scene, scene.Left, pose, gun);
                right[f].Gap = Gap(scene, scene.Right, pose, gun);
                left[f].Tips = Tips(scene, scene.Left, pose, gun);
                right[f].Tips = Tips(scene, scene.Right, pose, gun);
            });
        return (left, right);
    }

    // Per finger (thumb first): the last two joints' skin, its nearest to the gun in mm (negative: in it).
    public static float[] Tips(ArmsScene scene, ArmsScene.Limb limb, ArmsPose pose, TriSurface gun) =>
        [.. limb.Fingers.Select(finger =>
        {
            var best = float.MaxValue;
            foreach (var v in scene.HandVertices(limb))
                if (scene.Weights[v].Sum(w => w.Bone == finger[2] || w.Bone == finger[3] ? w.W : 0) > 0.6f) best = MathF.Min(best, gun.Signed(pose.P[v], out _));
            return best * 1000;
        })];

    private static float Gap(ArmsScene scene, ArmsScene.Limb limb, ArmsPose pose, TriSurface gun)
    {
        var best = float.MaxValue;
        foreach (var v in scene.HandVertices(limb)) best = MathF.Min(best, gun.Signed(pose.P[v], out _));
        return best * 1000;
    }

    public static List<ArmRow> Rows(string clip, string side, ArmFrame[] frames)
    {
        var rows = new List<ArmRow>();
        void Add(string what, Func<ArmFrame, float> of)
        {
            var (warn, fail) = Limits[what];
            var at = 0;
            for (var f = 0; f < frames.Length; f++) if (of(frames[f]) > of(frames[at])) at = f;
            var value = of(frames[at]);
            rows.Add(new ArmRow { Clip = clip, Side = side, What = what, Value = value, Frame = at, Seen = frames[at].Seen, Frames = frames.Count(f => of(f) > warn), Level = value > fail ? "fail" : value > warn ? "warn" : "pass" });
        }
        Add("flex+", f => f.Flex);
        Add("flex-", f => -f.Flex);
        Add("dev+", f => f.Dev);
        Add("dev-", f => -f.Dev);
        Add("wring", f => MathF.Abs(f.Wring));
        Add("roll", f => MathF.Abs(f.Roll));
        Add("elbow", f => f.Elbow);
        Add("turn+", f => f.ElbowSeen ? f.Turn : 0);
        Add("turn-", f => f.ElbowSeen ? -f.Turn : 0);
        Add("kink cm", f => f.KinkCm);
        Add("kink deg", f => f.KinkDeg);
        Add("blend cm", f => f.BlendCm);
        return rows;
    }

    // A clip a line, each arm: the worst of each and its frame; fails marked `!`, warnings `~`.
    public static string Table(List<ArmRow> rows)
    {
        var sb = new StringBuilder();
        string[] whats = [.. Limits.Keys];
        sb.Append($"{"clip",-26}{"arm",-6}");
        foreach (var w in whats) sb.Append($"{w,13}");
        sb.AppendLine();
        foreach (var group in rows.GroupBy(r => (r.Clip, r.Side)))
        {
            sb.Append($"{group.Key.Clip,-26}{group.Key.Side,-6}");
            foreach (var w in whats)
            {
                var r = group.First(x => x.What == w);
                var text = r.Level == "pass" ? $"{r.Value:0}" : $"{(r.Level == "fail" ? "!" : "~")}{r.Value:0}@{r.Frame}{(r.Seen ? "" : "-")}";
                sb.Append($"{text,13}");
            }
            sb.AppendLine();
        }
        sb.AppendLine($"{rows.Count(r => r.Level == "fail")} fail, {rows.Count(r => r.Level == "warn")} warn (! fail, ~ warn, @ frame, a trailing - : the wrist is off the screen there)");
        return sb.ToString();
    }

    public static JsonArray Json(List<ArmRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["clip"] = r.Clip, ["arm"] = r.Side, ["what"] = r.What, ["value"] = MathF.Round(r.Value, 1), ["frame"] = r.Frame, ["frames"] = r.Frames, ["seen"] = r.Seen, ["level"] = r.Level,
    })]);
}
