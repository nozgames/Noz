//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra bend=LeftEar:30: a bone turned about its joint in the picture, nothing written: whether a new part
//  swings well, what opens at its root and what it goes into. The mesh at rest first, then with the bone's end 30
//  degrees ahead, back, to its left and to its right; one way alone with LeftEar:30:back, several bones at once with
//  commas between them.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Bend
{
    public static readonly Param Param = new("bend", ParamKind.Text, "a bone turned by so many degrees, LeftEar:30: at rest, then its end ahead, back, to the left and to the right; LeftEar:30:back that way alone (ahead, back, left, right, up, down, turn: about itself); more bones with commas, all in one pose; LeftArm:45,90,120,160 one bone farther and farther, `along=` the one above it with it");

    public readonly record struct Turn(string Bone, float Degrees, string Way);

    public static readonly string[] Ways = ["ahead", "back", "left", "right", "up", "down", "turn"];

    public static Turn[] Of(string text) => [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(one =>
    {
        // A bone's own name may have a colon in it.
        var words = one.Split(':').ToList();
        var way = words.Count > 2 && Ways.Contains(words[^1].ToLowerInvariant()) ? words[^1].ToLowerInvariant() : "";
        if (way.Length > 0) words.RemoveAt(words.Count - 1);
        if (words.Count < 2 || !Text.Number(words[^1], out var degrees)) throw new ArtException($"bend: `{one}` is a bone and degrees, LeftEar:30, and a way after them if one is meant: {string.Join(", ", Ways)}");
        if (MathF.Abs(degrees) > 180f) throw new ArtException($"bend: {degrees:0} degrees are more than a half turn");
        return new Turn(string.Join(':', words[..^1]), degrees, way);
    })];

    // The poses a call asks for, the first at rest.
    public static (string Label, Turn[] Turns)[] Poses(string text)
    {
        var turns = Of(text);
        if (turns.Length == 0) throw new ArtException("bend: which bone? LeftEar:30");
        if (turns.Length == 1 && turns[0].Way.Length == 0)
            return [("at rest", []), .. new[] { "ahead", "back", "left", "right" }.Select(w => ($"{turns[0].Degrees:0.#} {w}", new[] { turns[0] with { Way = w } }))];
        return [("at rest", []), (string.Join(", ", turns.Select(t => $"{t.Bone} {t.Degrees:0.#} {(t.Way.Length == 0 ? "ahead" : t.Way)}")), [.. turns.Select(t => t.Way.Length == 0 ? t with { Way = "ahead" } : t)])];
    }

    // The rest pose with these bones turned, one after the other: a later one goes along with an earlier one it hangs from.
    public static JointPose[] Pose(Model model, Turn[] turns)
    {
        var mesh = model.Skeleton;
        var pose = (JointPose[])mesh.RestPose.Clone();
        for (var i = 0; i < mesh.Props.Length; i++) mesh.SamplePropClip(i, -1, 0f, pose);
        foreach (var turn in turns)
        {
            var bones = Enumerable.Range(0, mesh.JointCount).Where(j => MeshWhole.Fits(mesh.JointNames[j], turn.Bone) || MeshWhole.Fits(MeshWhole.LastOf(mesh.JointNames[j]), turn.Bone)).ToArray();
            if (bones.Length == 0) throw new ArtException($"bend: `{model.Name}` has no bone `{turn.Bone}`; it has {Look.Few([.. mesh.JointNames.Select(MeshWhole.LastOf)], 60)}");
            foreach (var bone in bones)
            {
                var world = new Matrix4x4[pose.Length];
                var skin = new Matrix4x4[pose.Length];
                mesh.ComputeSkin(pose, world, skin);
                var axis = Axis(model, Along(model, mesh, world, skin, bone), turn.Way);
                if (axis == Vector3.Zero) continue;     // it points that way already
                var parent = mesh.Parents[bone] is >= 0 and var up ? RotationOf(world[up]) : Quaternion.Identity;
                var its = Quaternion.Concatenate(RotationOf(world[bone]), Quaternion.CreateFromAxisAngle(axis, turn.Degrees * (MathF.PI / 180f)));
                pose[bone].Rotation = Quaternion.Normalize(Quaternion.Concatenate(its, Quaternion.Inverse(parent)));
            }
        }
        return pose;
    }

    public static Quaternion RotationOf(in Matrix4x4 m) => Matrix4x4.Decompose(m, out _, out var rotation, out _) ? rotation : Quaternion.Identity;

    // Where the bone's end is from its joint: the middle of all that moves with it says.
    public static Vector3 Along(Model model, SkinnedMesh mesh, Matrix4x4[] world, Matrix4x4[] skin, int bone)
    {
        var along = Vector3.Zero;
        var root = world[bone].Translation;
        var with = new bool[mesh.JointCount];
        for (var j = 0; j < with.Length; j++) for (var up = j; up >= 0; up = mesh.Parents[up]) if (up == bone) { with[j] = true; break; }
        foreach (ref readonly var v in mesh.Vertices.AsSpan())
            for (var k = 0; k < 4; k++)
                if (v.Weights[k] > 0f && with[v.GetJoint(k)]) along += (Vector3.Transform(v.Position, skin[v.GetJoint(k)]) - root) * v.Weights[k];
        if (along.LengthSquared() < 1e-10f) throw new ArtException($"bend: nothing of `{model.Name}` moves with `{mesh.JointNames[bone]}`");
        return Vector3.Normalize(along);
    }

    public static Vector3 Toward(Model model, string way) => Vector3.Transform(way switch { "ahead" => Vector3.UnitZ, "back" => -Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX, "up" => Vector3.UnitY, _ => -Vector3.UnitY }, Matrix4x4.CreateRotationY(model.Yaw * (MathF.PI / 180f)));

    // About which a bone that points along goes that way; none: it points there already.
    public static Vector3 Axis(Model model, Vector3 along, string way)
    {
        if (way == "turn") return along;
        var axis = Vector3.Cross(along, Toward(model, way));
        return axis.Length() < 0.1f ? Vector3.Zero : Vector3.Normalize(axis);
    }

    // One shot of it: a way that isn't said is ahead.
    public static Moment MomentOf(Model model, string text, string close, Args args)
    {
        var turns = Of(text);
        if (turns.Length == 0) throw new ArtException("bend: which bone? LeftEar:30");
        var surfaces = model.Pose(Pose(model, [.. turns.Select(t => t.Way.Length == 0 ? t with { Way = "ahead" } : t)]), !args.Has("props") || args.Flag("props"));
        var its = close.Length > 0 ? new Choice(model.Whole, close) : null;
        var points = its == null ? Stage.PointsOf(surfaces) : Stage.PointsOf(surfaces, its);
        return new Moment("", its != null && args.Flag("alone") ? Stage.Only(surfaces, its) : surfaces, points);
    }

    public static Lane LaneOf(Model model, string text, Args args, bool[]? marked) => LaneOf(model, [.. Poses(text).Select(p => (p.Label, Pose(model, p.Turns)))], args, marked);

    public static Lane LaneOf(Model model, List<(string Label, JointPose[] Pose)> poses, Args args, bool[]? marked)
    {
        var close = args.Text("close") is { Length: > 0 } named ? new Choice(model.Whole, named) : null;
        return new Lane("", model.Yaw, [.. poses.Select(p =>
        {
            var surfaces = model.Pose(p.Pose, !args.Has("props") || args.Flag("props"));
            var points = close == null ? Stage.PointsOf(surfaces) : Stage.PointsOf(surfaces, close);
            return new Moment(p.Label, close != null && args.Flag("alone") ? Stage.Only(surfaces, close) : surfaces, points);
        })], marked);
    }
}
