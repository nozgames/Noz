//
//  An FBX clip file (a Mixamo "without skin" download, a retargeted clip) read as a
//  SourceClip: every model node's world at rest and at each frame of the file's first take, in
//  metres, Y up, right-handed. The editor has no FBX importer: it reads only our own formats.
//
//    - the scene is converted to our space: GlobalSettings' UnitScaleFactor and the axis
//      settings give a change of basis C, and every transform X of the file becomes C^-1 X C;
//    - a node's transform is the FBX SDK's T * Roff * Rp * Rpre * R * Rpost^-1 * Rp^-1 * Soff *
//      Sp * S * Sp^-1, its rest its bind pose where the file has one (BindPose), else its Lcl
//      properties under its parent's;
//    - a take (AnimationStack, first AnimationLayer) moves each model's Lcl Translation,
//      Rotation and Scaling by curves (constant, linear or cubic keys) from LocalStart to
//      LocalStop (else its first key to its last).
//

using System.Numerics;
using NoZ;

namespace MeshConvert.Fbx;

public static class FbxClips
{
    public const double TicksPerSecond = 46186158000.0;

    internal sealed class Scene
    {
        public required FbxFile File;
        public Matrix4x4 ToOurs = Matrix4x4.Identity;
        public Matrix4x4 FromOurs = Matrix4x4.Identity;
        public readonly Dictionary<long, long> ParentOf = [];
        public readonly List<FbxRecord> Models = [];
        public readonly Dictionary<long, Matrix4x4> Bind = [];
        public readonly Dictionary<long, Matrix4x4> BindCache = [];
        public readonly Dictionary<long, Matrix4x4> RestCache = [];

        public Matrix4x4 Convert(Matrix4x4 file) => FromOurs * file * ToOurs;
        public FbxRecord? Model(long id) => id == 0 ? null : File.Object(id);
    }

    internal static Scene Load(string path)
    {
        var file = FbxFile.Read(path);
        var scene = new Scene { File = file };
        var unit = 0.01f;
        if (file.Settings is { } global)
        {
            unit = (float)(file.Number(global, "UnitScaleFactor", 1.0) / 100.0);
            int up = (int)file.Whole(global, "UpAxis", 1), front = (int)file.Whole(global, "FrontAxis", 2), coord = (int)file.Whole(global, "CoordAxis", 0);
            float upSign = file.Whole(global, "UpAxisSign", 1) < 0 ? -1 : 1;
            float frontSign = file.Whole(global, "FrontAxisSign", 1) < 0 ? -1 : 1;
            float coordSign = file.Whole(global, "CoordAxisSign", 1) < 0 ? -1 : 1;
            if (up is >= 0 and <= 2 && front is >= 0 and <= 2 && coord is >= 0 and <= 2 && up != front && up != coord && front != coord)
            {
                var a = new float[3, 3];
                a[0, coord] = coordSign;
                a[1, up] = upSign;
                a[2, front] = frontSign;
                var basis = new Matrix4x4(
                    a[0, 0], a[1, 0], a[2, 0], 0,
                    a[0, 1], a[1, 1], a[2, 1], 0,
                    a[0, 2], a[1, 2], a[2, 2], 0,
                    0, 0, 0, 1);
                if (basis.GetDeterminant() < 0) Log.Warning($"FBX '{path}': left-handed axis system; read without axis conversion.");
                else scene.ToOurs = basis;
            }
        }
        if (!(unit > 0) || !float.IsFinite(unit)) unit = 0.01f;
        scene.ToOurs = Matrix4x4.CreateScale(unit) * scene.ToOurs;
        Matrix4x4.Invert(scene.ToOurs, out scene.FromOurs);

        foreach (var made in file.Objects)
            if (made.Name == "Model")
                scene.Models.Add(made);
        foreach (var link in file.Links)
            if (link.Property.Length == 0 && file.Object(link.Child) is { Name: "Model" } child &&
                (link.Parent == 0 || file.Object(link.Parent) is { Name: "Model" }))
                scene.ParentOf.TryAdd(child.Id, link.Parent);
        foreach (var pose in file.Objects)
        {
            if (pose.Name != "Pose" || pose.Kind != "BindPose") continue;
            foreach (var node in pose.All("PoseNode"))
                if (node.Child("Node") is { } target && node.Child("Matrix") is { } matrix)
                    scene.Bind.TryAdd(target.Whole(0), FileMatrix(matrix));
        }
        return scene;
    }

    internal static Matrix4x4 FileMatrix(FbxRecord? record) =>
        record?.Numbers() is { Length: 16 } m
            ? new Matrix4x4(
                (float)m[0], (float)m[1], (float)m[2], (float)m[3],
                (float)m[4], (float)m[5], (float)m[6], (float)m[7],
                (float)m[8], (float)m[9], (float)m[10], (float)m[11],
                (float)m[12], (float)m[13], (float)m[14], (float)m[15])
            : Matrix4x4.Identity;

    private static Matrix4x4 BindWorld(Scene scene, long id)
    {
        if (id == 0 || scene.Model(id) is not { } made) return Matrix4x4.Identity;
        if (scene.Bind.TryGetValue(id, out var bound)) return bound;
        if (scene.BindCache.TryGetValue(id, out var cached)) return cached;
        var world = PlaceOf(scene, made).Matrix * BindWorld(scene, scene.ParentOf.GetValueOrDefault(id));
        scene.BindCache[id] = world;
        return world;
    }

    internal readonly record struct Placed(Vector3 Translation, Quaternion Rotation, Vector3 Scale, Vector3 Within)
    {
        public Matrix4x4 Matrix => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Translation);
    }

    internal static Vector3 Vector(FbxFile file, FbxRecord made, string name, Vector3 otherwise)
    {
        var v = file.Vector(made, name, otherwise.X, otherwise.Y, otherwise.Z);
        return new Vector3((float)v[0], (float)v[1], (float)v[2]);
    }

    // Euler angles in degrees in the file's rotation order: 0 is x then y then z, 1 xzy, 2 yzx,
    // 3 yxz, 4 zxy, 5 zyx.
    internal static Quaternion Euler(Vector3 degrees, int order)
    {
        const float ToRadians = MathF.PI / 180f;
        var x = Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees.X * ToRadians);
        var y = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees.Y * ToRadians);
        var z = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees.Z * ToRadians);
        return order switch
        {
            1 => y * z * x,
            2 => x * z * y,
            3 => z * x * y,
            4 => y * x * z,
            5 => x * y * z,
            _ => z * y * x,
        };
    }

    private static Placed Place(FbxFile file, FbxRecord made, Vector3 parentWithin, Vector3? translation = null, Vector3? angles = null, Vector3? scale = null)
    {
        var t = translation ?? Vector(file, made, "Lcl Translation", Vector3.Zero);
        var r = angles ?? Vector(file, made, "Lcl Rotation", Vector3.Zero);
        var s = scale ?? Vector(file, made, "Lcl Scaling", Vector3.One);
        var rotationOffset = Vector(file, made, "RotationOffset", Vector3.Zero);
        var rotationPivot = Vector(file, made, "RotationPivot", Vector3.Zero);
        var scalingOffset = Vector(file, made, "ScalingOffset", Vector3.Zero);
        var scalingPivot = Vector(file, made, "ScalingPivot", Vector3.Zero);
        var active = file.Whole(made, "RotationActive", 0) != 0;
        var order = active ? (int)file.Whole(made, "RotationOrder", 0) : 0;
        if (order is < 0 or > 5) order = 0;
        var rotation = Euler(r, order);
        if (active)
        {
            var pre = Euler(Vector(file, made, "PreRotation", Vector3.Zero), 0);
            var post = Euler(Vector(file, made, "PostRotation", Vector3.Zero), 0);
            rotation = pre * rotation * Quaternion.Inverse(post);
        }
        var toPivot = scalingOffset + scalingPivot - rotationPivot;
        var within = new Vector3(Over(toPivot.X, s.X), Over(toPivot.Y, s.Y), Over(toPivot.Z, s.Z)) - scalingPivot;
        return new Placed(t + rotationOffset + rotationPivot + parentWithin, Quaternion.Normalize(rotation), s, within);

        static float Over(float value, float by) => by == 0 ? 0 : value / by;
    }

    internal static Vector3 WithinOf(Scene scene, long id) =>
        scene.Model(id) is { } made ? Place(scene.File, made, Vector3.Zero).Within : Vector3.Zero;

    internal static Placed PlaceOf(Scene scene, FbxRecord made) =>
        Place(scene.File, made, WithinOf(scene, scene.ParentOf.GetValueOrDefault(made.Id)));

    // A node's world as its Lcl properties place it under its parents (no bind pose, no take), in
    // the file's space: what a static model's mesh stands at. A point of the node's own geometry
    // is first moved by the node's Within (its pivots).
    internal static Matrix4x4 RestWorld(Scene scene, long id)
    {
        if (id == 0 || scene.Model(id) is not { } made) return Matrix4x4.Identity;
        if (scene.RestCache.TryGetValue(id, out var cached)) return cached;
        scene.RestCache[id] = Matrix4x4.Identity;       // a node above itself: no endless walk
        var world = PlaceOf(scene, made).Matrix * RestWorld(scene, scene.ParentOf.GetValueOrDefault(id));
        scene.RestCache[id] = world;
        return world;
    }

    // ---- takes ----

    private sealed class Curve
    {
        public long[] Times = [];
        public float[] Values = [];
        public int[] Flags = [];
        public float[] Data = [];

        public float At(long time)
        {
            if (Times.Length == 0) return 0;
            if (time <= Times[0]) return Values[0];
            if (time >= Times[^1]) return Values[^1];
            var next = Array.BinarySearch(Times, time);
            if (next >= 0) return Values[next];
            next = ~next;
            var key = next - 1;
            var flags = Flags[key];
            if ((flags & 0x2) != 0) return Values[key];
            var span = (Times[next] - Times[key]) / TicksPerSecond;
            var u = (time - Times[key]) / TicksPerSecond / span;
            if ((flags & 0x8) == 0 || Data.Length < (key + 1) * 4)
                return (float)(Values[key] + (Values[next] - Values[key]) * u);
            double leave = Data[key * 4] * span, arrive = Data[key * 4 + 1] * span;
            double h00 = 2 * u * u * u - 3 * u * u + 1, h10 = u * u * u - 2 * u * u + u, h01 = -2 * u * u * u + 3 * u * u, h11 = u * u * u - u * u;
            return (float)(h00 * Values[key] + h10 * leave + h01 * Values[next] + h11 * arrive);
        }
    }

    private static Curve? ReadCurve(FbxRecord record)
    {
        if (record.Child("KeyTime")?.Values is not { Count: > 0 } timeValues || record.Child("KeyValueFloat")?.Numbers() is not { } values) return null;
        var times = timeValues[0] switch
        {
            long[] longs => longs,
            double[] doubles => Array.ConvertAll(doubles, d => (long)d),
            _ => null,
        };
        if (times == null || times.Length == 0 || values.Length < times.Length) return null;
        var flags = record.Child("KeyAttrFlags")?.Wholes() ?? [];
        var data = record.Child("KeyAttrDataFloat")?.Numbers() ?? [];
        var runs = record.Child("KeyAttrRefCount")?.Wholes() ?? [];
        var curve = new Curve { Times = times, Values = Array.ConvertAll(values, v => (float)v), Flags = new int[times.Length], Data = new float[times.Length * 4] };
        var at = 0;
        for (var run = 0; run < runs.Length && run < flags.Length; run++)
            for (var i = 0; i < runs[run] && at < times.Length; i++, at++)
            {
                curve.Flags[at] = flags[run];
                for (var k = 0; k < 4 && run * 4 + k < data.Length; k++) curve.Data[at * 4 + k] = (float)data[run * 4 + k];
            }
        for (; at < times.Length; at++) curve.Flags[at] = 0x4;
        return curve;
    }

    private sealed class Take
    {
        public required string Name;
        public long Start, Stop;
        public readonly Dictionary<long, Curve?[]> Translation = [], Rotation = [], Scaling = [];

        public Vector3? Sample(Dictionary<long, Curve?[]> curves, long id, Vector3 still, long time) =>
            curves.TryGetValue(id, out var parts)
                ? new Vector3(parts[0]?.At(time) ?? still.X, parts[1]?.At(time) ?? still.Y, parts[2]?.At(time) ?? still.Z)
                : null;
    }

    private static List<Take> ReadTakeCurves(Scene scene)
    {
        var file = scene.File;
        var takes = new List<Take>();
        foreach (var stack in file.Objects)
        {
            if (stack.Name != "AnimationStack") continue;
            var take = new Take { Name = stack.ObjectName };
            var layer = file.Under(stack.Id).Select(l => file.Object(l.Child)).FirstOrDefault(o => o is { Name: "AnimationLayer" });
            if (layer == null) continue;
            long first = long.MaxValue, last = long.MinValue;
            foreach (var link in file.Under(layer.Id))
            {
                if (file.Object(link.Child) is not { Name: "AnimationCurveNode" } node) continue;
                foreach (var owner in file.Over(node.Id))
                {
                    var target = owner.Property switch
                    {
                        "Lcl Translation" => take.Translation,
                        "Lcl Rotation" => take.Rotation,
                        "Lcl Scaling" => take.Scaling,
                        _ => null,
                    };
                    if (target == null) continue;
                    var parts = new Curve?[3];
                    foreach (var part in file.Under(node.Id))
                        if (part.Property is "d|X" or "d|Y" or "d|Z" && file.Object(part.Child) is { Name: "AnimationCurve" } curveRecord &&
                            ReadCurve(curveRecord) is { } curve)
                        {
                            parts[part.Property[2] - 'X'] = curve;
                            first = Math.Min(first, curve.Times[0]);
                            last = Math.Max(last, curve.Times[^1]);
                        }
                    target[owner.Parent] = parts;
                }
            }
            if (first > last) continue;
            var start = stack.Property("LocalStart");
            var stop = stack.Property("LocalStop");
            (take.Start, take.Stop) = start != null && stop != null && stop.Whole(4) > start.Whole(4) ? (start.Whole(4), stop.Whole(4)) : (first, last);
            takes.Add(take);
        }
        return takes;
    }

    private static Placed PlaceAt(Scene scene, Take take, FbxRecord made, long time)
    {
        var file = scene.File;
        var parentWithin = WithinOf(scene, scene.ParentOf.GetValueOrDefault(made.Id));
        return Place(file, made, parentWithin,
            take.Sample(take.Translation, made.Id, Vector(file, made, "Lcl Translation", Vector3.Zero), time),
            take.Sample(take.Rotation, made.Id, Vector(file, made, "Lcl Rotation", Vector3.Zero), time),
            take.Sample(take.Scaling, made.Id, Vector(file, made, "Lcl Scaling", Vector3.One), time));
    }

    private static Matrix4x4 WorldAt(Scene scene, Take take, long id, long time, Dictionary<long, Matrix4x4> cache)
    {
        if (id == 0 || scene.Model(id) is not { } made) return Matrix4x4.Identity;
        if (cache.TryGetValue(id, out var cached)) return cached;
        var world = PlaceAt(scene, take, made, time).Matrix * WorldAt(scene, take, scene.ParentOf.GetValueOrDefault(id), time, cache);
        cache[id] = world;
        return world;
    }

    // The file's first take as a clip of every model node.
    public static Rig.SourceClip Read(string path)
    {
        var scene = Load(path);
        var take = ReadTakeCurves(scene).FirstOrDefault() ?? throw new InvalidDataException($"FBX clip '{path}' has no animation.");
        var models = scene.Models;
        var rest = models.Select(m => scene.Convert(BindWorld(scene, m.Id))).ToArray();
        var seconds = (take.Stop - take.Start) / TicksPerSecond;
        return new Rig.SourceClip
        {
            Name = take.Name,
            Names = models.Select(m => m.ObjectName).ToArray(),
            Parents = models.Select(m => models.FindIndex(x => x.Id == scene.ParentOf.GetValueOrDefault(m.Id))).ToArray(),
            Rest = rest,
            Duration = seconds,
            WorldsAt = (time, into) =>
            {
                var ticks = Math.Min(take.Start + (long)Math.Round(time * TicksPerSecond), take.Stop);
                var cache = new Dictionary<long, Matrix4x4>();
                for (var i = 0; i < models.Count; i++) into[i] = scene.Convert(WorldAt(scene, take, models[i].Id, ticks, cache));
            },
        };
    }
}
