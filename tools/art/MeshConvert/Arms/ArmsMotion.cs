//
//  `arms check`'s motion rows: does the gun shake or stop in its own motion (README "First-person
//  arms", "The gun's motion"). Two points of the gun are followed in the view's axes, its grip and
//  its muzzle, a step each 1/60 s:
//
//    shake       every clip, as the game plays it: baked at BakeRate samples a second and sampled by
//                the engine's own code (AnimationClip3D.Sample, the gun held steady):
//                each joint blended alone between two samples, but the gun itself where it moves in the
//                hand. A gun turned fast by a long arm that holds it leaves its path between the samples
//                and comes back at each, a zigzag nobody keyed.
//                The change of the step from one frame to the next (cm), where it goes back, forth and
//                back again: the least of the three. A blow, a shove or a turn changes the step once or
//                twice and reads about 0; so does a zigzag small beside the gun's own travel (ShakeShare: a
//                draw swinging in). Only a point on the screen counts
//    stop        a shot's clip (`_fire*`), as it is keyed: on the way home from its furthest the gun
//                slows to under StopShare of its speed before and after, and goes on
//    turns       the same clip: how often it turns back on the way home (once is an overshoot settling)
//    halt        a shot's clip and the pump's, as the game plays them: the fastest step (cm) of the last HaltMs before the
//                gun stands still. A gun that settles has next to none left; one that is stopped dead has all of it
//
//  The first shove of a shot is sudden on purpose and fails nothing.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.Arms;

public sealed class MotionRow
{
    public string Clip = "", What = "", Point = "", Level = "pass", Why = "";
    public float Value, Limit, Ms;
}

public static class ArmsMotion
{
    // The limits lie between clips that read as smooth and one that read as jerky (README "The gun's motion").
    public const float BakeRate = 30;                       // samples a second: the `.meta`'s animation_rate, its default
    public const float Shake = 0.5f;                        // cm
    public const float ShakeShare = 0.6f;               // of the gun's own travel a frame: under it the gun only sweeps past unevenly
    public const float StopShare = 0.5f, StopFloor = 0.2f;  // of the slower side's speed; cm a step: slower than this is settling
    public const int Turns = 1;
    public const float Halt = 0.5f, HaltMs = 60;            // cm a step, in the last ms before it stands still
    private const float Still = 0.01f;                      // cm a step: under it the gun stands
    public const float Swing = 0.1f;                        // cm: a turn back smaller than this is none
    private const float Hz = 60;

    public static bool Shot(string clip) => clip.EndsWith("_fire", StringComparison.Ordinal) || clip.Contains("_fire_", StringComparison.Ordinal);

    public static List<MotionRow> Clip(ArmsScene scene, string name, GameClip clip, Action<string>? trace = null, bool steady = true)
    {
        var seconds = (float)((clip.Anim.End ?? 0) / clip.Anim.Fps);
        var count = (int)MathF.Round(seconds * Hz);
        if (count < 4) return [];                           // a pose
        var chain = new List<int>();
        for (var b = scene.Weapon; b >= 0; b = scene.Bones[b].ParentIndex) chain.Add(b);
        var muzzle = scene.Sockets.TryGetValue("muzzle", out var socket) ? socket.Local.Translation : -0.3f * Vector3.UnitZ;
        var local = new JointPose[scene.Bones.Count];
        JointPose[] Keyed(float t)
        {
            clip.Local(MathF.Min(t, seconds) * clip.Anim.Fps, local);
            return [.. chain.Select(b => local[b])];
        }
        (Vector3 Grip, Vector3 Muzzle) Points(Func<int, JointPose> joint)
        {
            var world = Matrix4x4.Identity;
            for (var i = 0; i < chain.Count; i++) world *= joint(i).ToMatrix();
            return (world.Translation, Vector3.Transform(muzzle, world));
        }
        var baked = Baked(scene, clip, steady);
        var played = Enumerable.Range(0, count + 1).Select(i => { baked.Sample(i / Hz, loop: false, local); return Points(j => local[chain[j]]); }).ToArray();

        var rows = new List<MotionRow>();
        Vector3[] grip = [.. played.Select(p => p.Grip)], end = [.. played.Select(p => p.Muzzle)];
        var shakes = new[] { ("grip", Zigzag(grip)), ("muzzle", Zigzag(end)) };
        var worst = new MotionRow { Clip = name, What = "shake", Point = "grip", Limit = Shake };
        foreach (var (point, zigzag) in shakes)
            for (var i = 0; i < zigzag.Length; i++)
                if (zigzag[i] > worst.Value && ArmScan.OnScreen(scene, (point == "grip" ? grip : end)[i]))
                    (worst.Value, worst.Ms, worst.Point) = (zigzag[i], i * 1000 / Hz, point);
        Judge(worst, worst.Value > Shake, $"zigzags {worst.Value:0.0} cm a frame between the game's samples");
        rows.Add(worst);
        if (trace != null)
        {
            trace($"{name}, the gun: ms  its grip from rest (cm, model axes)  step cm  zigzag cm  muzzle's");
            for (var i = 0; i <= count; i++)
                trace(FormattableString.Invariant($"  {i * 1000 / Hz,6:0}{(grip[i].X - grip[0].X) * 100,8:0.00}{(grip[i].Y - grip[0].Y) * 100,7:0.00}{(grip[i].Z - grip[0].Z) * 100,7:0.00}{(i == 0 ? 0 : (grip[i] - grip[i - 1]).Length() * 100),9:0.00}{shakes[0].Item2[i],9:0.00}{shakes[1].Item2[i],9:0.00}"));
        }
        if (!Shot(name) && !name.EndsWith("_pump", StringComparison.Ordinal)) return rows;
        var halt = new MotionRow { Clip = name, What = "halt", Point = "grip", Limit = Halt };
        foreach (var (point, path) in new[] { ("grip", grip), ("muzzle", end) })
        {
            var (speed, at) = Halted(path);
            if (speed > halt.Value) (halt.Value, halt.Ms, halt.Point) = (speed, at * 1000 / Hz, point);
        }
        Judge(halt, halt.Value > Halt, $"stopped dead: {halt.Value:0.00} cm a step within {HaltMs} ms of standing still");
        rows.Add(halt);
        if (!Shot(name)) return rows;

        var keyed = Enumerable.Range(0, count + 1).Select(i => { var pose = Keyed(i / Hz); return Points(j => pose[j]); }).ToArray();
        var stop = new MotionRow { Clip = name, What = "stop", Point = "grip", Limit = StopShare, Value = 1 };
        var turns = new MotionRow { Clip = name, What = "turns", Point = "grip", Limit = Turns };
        foreach (var (point, path) in new[] { ("grip", keyed.Select(p => p.Grip).ToArray()), ("muzzle", keyed.Select(p => p.Muzzle).ToArray()) })
        {
            var (share, at) = Stop(path);
            if (share < stop.Value) (stop.Value, stop.Ms, stop.Point) = (share, at * 1000 / Hz, point);
            var (back, last) = TurnsBack(path);
            if (back > turns.Value) (turns.Value, turns.Ms, turns.Point) = (back, last * 1000 / Hz, point);
        }
        Judge(stop, stop.Value < StopShare, $"on its way home slows to {stop.Value * 100:0}% of its speed and goes on");
        Judge(turns, turns.Value > Turns, $"turns back {turns.Value:0} times on its way home");
        rows.Add(stop);
        rows.Add(turns);
        return rows;
    }

    // The clip as the game loads it: the importer's samples (RigImporter.BakeClip: a loop's rate is fitted to end on
    // its last frame), the gun steady between them (`steady` false: each joint blended alone, for the
    // tests). An additive clip is posed over its idle here.
    public static AnimationClip3D Baked(ArmsScene scene, GameClip clip, bool steady = true)
    {
        var seconds = (float)((clip.Anim.End ?? 0) / clip.Anim.Fps);
        var count = Math.Max(1, (int)MathF.Round(seconds * BakeRate) + 1);
        var rate = clip.Anim.Loop == true && count > 1 ? (count - 1) / seconds : BakeRate;
        var joints = scene.Bones.Count;
        var samples = new JointPose[count * joints];
        for (var s = 0; s < count; s++) clip.Local(Math.Min(s / rate * clip.Anim.Fps, clip.Anim.End ?? 0), samples.AsSpan(s * joints, joints));
        var baked = new AnimationClip3D(System.IO.Path.GetFileNameWithoutExtension(clip.Path), rate, count, joints, 0, samples);
        if (steady) baked.Steady(scene.Weapon, [.. scene.Bones.Select(b => b.ParentIndex)]);
        return baked;
    }

    // Every joint at a frame of the clip as the game plays it, between its two samples (`arms strip --played 1`).
    public static Matrix4x4[] Played(ArmsScene scene, GameClip clip, double frame)
    {
        var pose = new JointPose[scene.Bones.Count];
        Baked(scene, clip).Sample((float)(frame / clip.Anim.Fps), loop: false, pose);
        var world = new Matrix4x4[pose.Length];
        for (var j = 0; j < pose.Length; j++)
        {
            var local = (j == clip.Gone ? Matrix4x4.CreateScale(0) : Matrix4x4.Identity) * pose[j].ToMatrix();
            world[j] = scene.Bones[j].ParentIndex >= 0 ? local * world[scene.Bones[j].ParentIndex] : local;
        }
        return world;
    }

    private static void Judge(MotionRow row, bool fails, string why)
    {
        if (fails) (row.Level, row.Why) = ("fail", why);
    }

    // Per frame: how far (cm) the step goes back, forth and back again round it, the least of the three changes.
    public static float[] Zigzag(IReadOnlyList<Vector3> path)
    {
        var result = new float[path.Count];
        Vector3 Change(int i) => (path[i + 1] - 2 * path[i] + path[i - 1]) * 100;
        for (var i = 2; i + 2 < path.Count; i++)
        {
            var middle = Change(i);
            var size = middle.Length();
            if (size < 1e-4f) continue;
            var way = middle / size;
            var least = MathF.Max(0, MathF.Min(size, MathF.Min(-Vector3.Dot(Change(i - 1), way), -Vector3.Dot(Change(i + 1), way))));
            var travel = Vector3.Distance(path[i + 2], path[i - 2]) * 25;       // a frame, the zigzag evened out
            if (least > ShakeShare * travel) result[i] = least;
        }
        return result;
    }

    // The fastest step (cm) of the last HaltMs before the path stands still for good, and where that is.
    public static (float Speed, int At) Halted(IReadOnlyList<Vector3> path)
    {
        var last = path.Count - 1;
        while (last > 0 && Vector3.Distance(path[last], path[last - 1]) * 100 < Still) last--;
        var speed = 0f;
        for (var i = last; i > Math.Max(0, last - (int)MathF.Round(HaltMs * Hz / 1000)); i--) speed = MathF.Max(speed, Vector3.Distance(path[i], path[i - 1]) * 100);
        return (speed, last);
    }

    private static int Furthest(IReadOnlyList<Vector3> path)
    {
        var far = 0;
        for (var i = 1; i < path.Count; i++) if (Vector3.Distance(path[i], path[0]) > Vector3.Distance(path[far], path[0])) far = i;
        return far;
    }

    // From the furthest on: the slowest step against the fastest before it and after it, whichever is slower (1: never slows
    // between), and the step it is at.
    public static (float Share, int At) Stop(IReadOnlyList<Vector3> path)
    {
        var far = Furthest(path);
        var steps = Enumerable.Range(1, path.Count - 1).Select(i => Vector3.Distance(path[i], path[i - 1]) * 100).ToArray();
        var (share, at) = (1f, 0);
        for (var i = far + 1; i + 1 < steps.Length; i++)
        {
            var beside = MathF.Min(steps[far..i].Max(), steps[(i + 1)..].Max());
            if (beside > StopFloor && steps[i] / beside < share) (share, at) = (steps[i] / beside, i + 1);
        }
        return (share, at);
    }

    // From the furthest on: how often the path turns back along the kick's own line, and where last.
    public static (int Count, int At) TurnsBack(IReadOnlyList<Vector3> path)
    {
        var far = Furthest(path);
        var way = path[far] - path[0];
        if (way.Length() < 1e-5f) return (0, 0);
        way = Vector3.Normalize(way) * 100;
        var (count, at, toward) = (0, far, -1);
        float reach = Vector3.Dot(path[far], way);
        var from = far;
        for (var i = far + 1; i < path.Count; i++)
        {
            var x = Vector3.Dot(path[i], way);
            if ((x - reach) * toward >= 0) (reach, from) = (x, i);
            else if (MathF.Abs(x - reach) > Swing) (count, at, toward, reach, from) = (count + 1, from, -toward, x, i);
        }
        return (count, at);
    }

    private static string Show(MotionRow r) => r.What switch { "shake" or "halt" => $"{r.Value:0.00} cm", "stop" => $"{r.Value * 100:0}%", _ => $"{r.Value:0}" };

    // A clip a line, a fail told beside it.
    public static string Table(IReadOnlyList<MotionRow> rows)
    {
        var sb = new StringBuilder();
        foreach (var group in rows.GroupBy(r => r.Clip))
        {
            sb.Append($"{group.Key,-26}");
            foreach (var r in group) sb.Append(FormattableString.Invariant($"  {r.What} {(r.Level == "fail" ? "!" : "")}{Show(r)}"));
            foreach (var r in group.Where(r => r.Level == "fail")) sb.Append(FormattableString.Invariant($"  ! {r.Ms:0} ms, the {r.Point}: {r.Why}"));
            sb.AppendLine();
        }
        sb.Append(FormattableString.Invariant($"{rows.Count(r => r.Level == "fail")} fail of {rows.Count} (limits: shake {Shake} cm a frame, where it is over {ShakeShare * 100:0}% of the gun's travel; a shot's way home never under {StopShare * 100:0}% of its speed before and after, turning back {Turns} time, halting from {Halt} cm a step)"));
        return sb.ToString();
    }

    public static JsonArray Json(IEnumerable<MotionRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["clip"] = r.Clip, ["what"] = r.What, ["point"] = r.Point, ["ms"] = MathF.Round(r.Ms), ["value"] = MathF.Round(r.Value, 2), ["limit"] = r.Limit, ["level"] = r.Level, ["why"] = r.Why,
    })]);
}
