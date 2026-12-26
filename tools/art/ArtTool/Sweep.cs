//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra bend=LeftArm:45,90,120,160:left along=LeftShoulder: one joint bent farther and farther, side by side, and the bone above it
//  turned with it as far as the clips turn that when the first is there. A shoulder looked at with a collar bone that stands
//  still shows faults no clip has, and hides those it has.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Sweep
{
    public static readonly Param Param = new("along", ParamKind.Text, "with `bend=LeftArm:45,90,120,160`: another bone, the one above it, turned with it at each step as far as the clips turn it when the first is there: along=LeftShoulder");

    private const int Most = 8, Stride = 3;
    private const float Close = 35f * (MathF.PI / 180f), Bent = 30f * (MathF.PI / 180f);

    [GeneratedRegex(@"^(?<bone>.+?):(?<by>-?\d+(\.\d+)?(,-?\d+(\.\d+)?)*)(:(?<way>[a-z]+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Asked();

    // More than one angle of one bone, or a bone that goes along.
    public static bool Is(string bend, Args args) => args.Has(Param.Name) || Asked().Match(bend) is { Success: true } its && its.Groups["by"].Value.Contains(',');

    // A frame of a clip, seen from what both bones hang on: where the first points, how the other is turned in its joint.
    private readonly record struct Seen(Vector3 Way, Quaternion Turned);

    public static Lane LaneOf(Model model, string bend, Args args, bool[]? marked, StringBuilder told)
    {
        if (Asked().Match(bend) is not { Success: true } asked) throw new ArtException($"bend: `{bend}` is no bone and angles, LeftArm:45,90,120,160, and a way after them if one is meant: {string.Join(", ", Bend.Ways)}");
        float[] angles = [.. asked.Groups["by"].Value.Split(',').Select(a => float.Parse(a, CultureInfo.InvariantCulture))];
        if (angles.Length > Most) throw new ArtException($"bend: {angles.Length} angles are too many to see, {Most} at most");
        if (angles.Any(a => MathF.Abs(a) > 180f)) throw new ArtException("bend: more than 180 degrees are more than a half turn");
        var way = asked.Groups["way"].Value.ToLowerInvariant();
        if (way.Length > 0 && !Bend.Ways.Contains(way)) throw new ArtException($"bend: `{way}` is no way: {string.Join(", ", Bend.Ways)}");
        var mesh = model.Skeleton;
        var bone = JointOf(model, asked.Groups["bone"].Value);
        var other = args.Text(Param.Name) is { Length: > 0 } named ? JointOf(model, named) : -1;
        if (other == bone) throw new ArtException("along: another bone than the one that is bent, the one above it");
        if (other >= 0) for (var up = mesh.Parents[bone]; up != other; up = mesh.Parents[up]) if (up < 0) throw new ArtException($"along: {Name(mesh, bone)} does not hang from {Name(mesh, other)}");
        var trunk = mesh.Parents[other >= 0 ? other : bone];

        var rest = Bend.Pose(model, []);
        var (world, skin) = (new Matrix4x4[rest.Length], new Matrix4x4[rest.Length]);
        mesh.ComputeSkin(rest, world, skin);
        var ahead = Bend.Along(model, mesh, world, skin, bone);
        var inBone = Vector3.Transform(ahead, Quaternion.Inverse(Bend.RotationOf(world[bone])));
        var chest = trunk >= 0 ? Bend.RotationOf(world[trunk]) : Quaternion.Identity;
        var seen = Frames(model, bone, other, trunk, chest, inBone, out var clips);
        if (way.Length == 0)
        {
            // Where its clips bring it when they bend it.
            var bent = seen.Where(s => Angle(s.Way, ahead) > Bent).Aggregate(Vector3.Zero, (sum, s) => sum + s.Way);
            way = bent == Vector3.Zero ? "ahead" : Bend.Ways.Where(w => w != "turn").MaxBy(w => Vector3.Dot(Bend.Toward(model, w), Vector3.Normalize(bent - ahead * Vector3.Dot(bent, ahead))))!;
            told.Append($"\n{Name(mesh, bone)} goes {way}{(bent == Vector3.Zero ? "" : ", as in its clips")}: another way behind the angles, bend={asked.Groups["bone"].Value}:{asked.Groups["by"].Value}:left");
        }
        var axis = Bend.Axis(model, ahead, way);
        if (axis == Vector3.Zero) throw new ArtException($"bend: {Name(mesh, bone)} points {way} already at rest: another way of {string.Join(", ", Bend.Ways)}");

        var moments = new List<(string Label, JointPose[] Pose)> { ("at rest", rest) };
        foreach (var angle in angles)
        {
            var turn = Quaternion.CreateFromAxisAngle(axis, angle * (MathF.PI / 180f));
            var pose = (JointPose[])rest.Clone();
            var label = FormattableString.Invariant($"{angle:0.#} {way}");
            if (other >= 0)
            {
                var to = Vector3.Transform(ahead, turn);
                var near = seen.Where(s => Angle(s.Way, to) < Close).ToArray();
                var turned = near.Length > 0 ? Mean(near.Select(s => (s.Turned, 1f - Angle(s.Way, to) / Close + 0.01f))) : seen.Count > 0 ? seen.MinBy(s => Angle(s.Way, to)).Turned : rest[other].Rotation;
                pose[other].Rotation = turned;
                var by = 2f * MathF.Acos(MathF.Min(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(turned), Quaternion.Normalize(rest[other].Rotation))), 1f)) * (180f / MathF.PI);
                label += FormattableString.Invariant($", {Name(mesh, other)} {by:0}");
                told.Append(FormattableString.Invariant($"\n{angle:0.#} degrees: {Name(mesh, other)} turned {by:0}")).Append(near.Length > 0 ? $", as in {near.Length} frames of its clips"
                    : seen.Count > 0 ? FormattableString.Invariant($"; NO CLIP brings {Name(mesh, bone)} there, the nearest is {seen.Min(s => Angle(s.Way, to)) * (180f / MathF.PI):0} degrees off: as that one") : "; not known, it has no clips: left as at rest");
            }
            // The bone itself so far from rest as asked, whatever the other one did of it.
            mesh.ComputeSkin(pose, world, skin);
            var above = mesh.Parents[bone] is >= 0 and var parent ? Bend.RotationOf(world[parent]) : Quaternion.Identity;
            mesh.ComputeSkin(rest, world, skin);
            pose[bone].Rotation = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Concatenate(Bend.RotationOf(world[bone]), turn), Quaternion.Inverse(above)));
            moments.Add((label, pose));
        }
        if (clips.Failed > 0) told.Append($"\nNOT LOOKED AT: {clips.Failed} of {clips.All} clips could not be played (`rig` says why)");
        return Bend.LaneOf(model, moments, args, marked);
    }

    private static string Name(SkinnedMesh mesh, int joint) => MeshWhole.LastOf(mesh.JointNames[joint]);

    private static int JointOf(Model model, string name)
    {
        var mesh = model.Skeleton;
        var at = Enumerable.Range(0, mesh.JointCount).Where(j => MeshWhole.LastOf(mesh.JointNames[j]).Equals(name, StringComparison.OrdinalIgnoreCase) || mesh.JointNames[j].Equals(name, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(-1).First();
        return at >= 0 ? at : throw new ArtException($"bend: `{model.Name}` has no bone `{name}`; it has {Look.Few([.. mesh.JointNames.Select(MeshWhole.LastOf)], 60)}");
    }

    private static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f));

    private static List<Seen> Frames(Model model, int bone, int other, int trunk, Quaternion chest, Vector3 inBone, out (int All, int Failed) clips)
    {
        var names = model.Played.ToArray();
        model.Bake(names);
        var each = new List<Seen>?[names.Length];
        Parallel.For(0, names.Length, Skin.Quarter, c =>
        {
            Take take;
            try { take = model.Take(names[c]); }
            catch (ArtException) { return; }
            var its = each[c] = [];
            var count = take.Mesh.JointCount;
            var (pose, offsets, world, skin) = (new JointPose[count], new JointPose[count], new Matrix4x4[count], new Matrix4x4[count]);
            for (var f = 0; f < take.Clip.FrameCount; f += Stride)
            {
                take.Sample(f / take.Clip.SampleRate, pose, offsets);
                take.Mesh.ComputeSkin(pose, world, skin);
                var back = trunk >= 0 ? Quaternion.Concatenate(Quaternion.Inverse(Bend.RotationOf(world[trunk])), chest) : Quaternion.Identity;
                its.Add(new Seen(Vector3.Normalize(Vector3.Transform(inBone, Quaternion.Concatenate(Bend.RotationOf(world[bone]), back))), other >= 0 ? pose[other].Rotation : Quaternion.Identity));
            }
        });
        clips = (names.Length, each.Count(e => e == null));
        return [.. each.SelectMany(e => e ?? [])];
    }

    // Of turns that lie near each other.
    private static Quaternion Mean(IEnumerable<(Quaternion Turn, float Weight)> turns)
    {
        var (sum, first) = (Vector4.Zero, default(Quaternion?));
        foreach (var (turn, weight) in turns)
        {
            first ??= turn;
            sum += new Vector4(turn.X, turn.Y, turn.Z, turn.W) * (Quaternion.Dot(turn, first.Value) < 0f ? -weight : weight);
        }
        return Quaternion.Normalize(new Quaternion(sum.X, sum.Y, sum.Z, sum.W));
    }
}
