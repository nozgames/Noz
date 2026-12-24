//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The native level editor's edits on the model (LevelFile), without the view: what the editor
//  (LevelEditor), its `level` script verb and the tests share.
//
//    tree        an object's list (the level's, or its group's children), its parent group,
//                Roots (a selection without what a selected group already holds) and Leaves
//                (the placed objects under them: what moves).
//    names       unique in the file; a copy takes the next free `_N` suffix from 2 (`tower` ->
//                `tower_2`, `wall_n_05` -> `wall_n_05_2`); a name already numbered from 2 (no
//                leading zero) goes on counting (`lamp_2` -> `lamp_3`), its children too.
//    edits       Duplicate (copies after their sources), Remove, Group, Copy (the objects as
//                .level text) and Paste (that text, renamed, moved so an anchor object lands on
//                a point: the layout kept).
//    transform   ObjectPose (what a transform changes) and ApplyDelta: the view's delta
//                (View3DTransformDelta: about the median point) on an object's origin and its
//                orientation (delta * orientation), scale uniform or along the local axis nearest
//                the world axis; quarter turns about a world axis are exact (sines of 0 / +-1),
//                positions rounded to 0.1 mm and angles to 0.001 degrees, a yaw kept as a yaw
//                when the result only turns about +Y, else XYZ Euler degrees (EulerDegrees).
//    picking     Ray hits on placed triangles (Moller-Trumbore), the placement snap.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public struct LevelObjectPose
{
    public Vector3 Position;
    public float Yaw;
    public Vector3? Rotation;
    public Vector3 Scale;
    public Vector3 Size;
    public float Radius;

    public static LevelObjectPose Of(LevelObject obj) => new()
    {
        Position = obj.Position,
        Yaw = obj.Yaw,
        Rotation = obj.Rotation,
        Scale = obj.Scale,
        Size = obj.Size,
        Radius = obj.Radius,
    };

    public readonly void ApplyTo(LevelObject obj)
    {
        obj.Position = Position;
        obj.Yaw = Yaw;
        obj.Rotation = Rotation;
        obj.Scale = Scale;
        obj.Size = Size;
        obj.Radius = Radius;
    }

    public readonly bool SameAs(in LevelObjectPose other) =>
        Position == other.Position && Yaw == other.Yaw && Rotation == other.Rotation && Scale == other.Scale &&
        Size == other.Size && Radius == other.Radius;
}

public static class LevelEdit
{
    // ---- copies ----

    public static LevelFile Clone(LevelFile level)
    {
        var copy = new LevelFile
        {
            File = level.File,
            NewLine = level.NewLine,
            Environment = level.Environment?.Select(CloneNode).ToList(),
            Diagnostics = [.. level.Diagnostics],
        };
        foreach (var obj in level.Objects) copy.Objects.Add(CloneObject(obj));
        return copy;
    }

    public static LevelObject CloneObject(LevelObject obj)
    {
        var copy = new LevelObject
        {
            Kind = obj.Kind,
            Name = obj.Name,
            Asset = obj.Asset,
            Collide = obj.Collide,
            ClipKind = obj.ClipKind,
            MarkerType = obj.MarkerType,
            Position = obj.Position,
            Yaw = obj.Yaw,
            Rotation = obj.Rotation,
            Scale = obj.Scale,
            Size = obj.Size,
            Color = obj.Color,
            Radius = obj.Radius,
            Intensity = obj.Intensity,
            Flicker = obj.Flicker,
            Props = [.. obj.Props],
            Locked = obj.Locked,
            Line = obj.Line,
            Column = obj.Column,
        };
        if (obj.Children != null)
            copy.Children = obj.Children.Select(CloneObject).ToList();
        return copy;
    }

    private static KdlNode CloneNode(KdlNode node)
    {
        var copy = new KdlNode(node.Name, [.. node.Args]) { Type = node.Type, InlineChildren = node.InlineChildren };
        foreach (var prop in node.Props) copy.SetProp(prop.Name, prop.Value);
        if (node.Children != null)
        {
            copy.Children = [];
            foreach (var child in node.Children) copy.AddChild(CloneNode(child));
        }
        return copy;
    }

    // ---- the tree ----

    // The list an object is in (the level's or its group's), or null.
    public static List<LevelObject>? ListOf(LevelFile level, LevelObject obj)
    {
        if (level.Objects.Contains(obj)) return level.Objects;
        foreach (var group in level.All)
            if (group.Children != null && group.Children.Contains(obj)) return group.Children;
        return null;
    }

    public static LevelObject? ParentOf(LevelFile level, LevelObject obj)
    {
        foreach (var group in level.All)
            if (group.Children != null && group.Children.Contains(obj)) return group;
        return null;
    }

    public static bool IsInside(LevelObject group, LevelObject obj)
    {
        if (group.Children == null) return false;
        foreach (var child in group.Children)
            if (child == obj || IsInside(child, obj)) return true;
        return false;
    }

    // The selected objects without those a selected group already holds, in file order.
    public static List<LevelObject> Roots(LevelFile level, ICollection<string> selected)
    {
        var roots = new List<LevelObject>();
        void Walk(List<LevelObject> list)
        {
            foreach (var obj in list)
            {
                if (selected.Contains(obj.Name)) roots.Add(obj);
                else if (obj.Children != null) Walk(obj.Children);
            }
        }
        Walk(level.Objects);
        return roots;
    }

    // The placed objects (not groups) of roots and the groups among them.
    public static List<LevelObject> Leaves(IEnumerable<LevelObject> roots)
    {
        var leaves = new List<LevelObject>();
        void Add(LevelObject obj)
        {
            if (obj.IsGroup) { foreach (var child in obj.Children ?? []) Add(child); }
            else if (!leaves.Contains(obj)) leaves.Add(obj);
        }
        foreach (var root in roots) Add(root);
        return leaves;
    }

    // ---- names ----

    public static HashSet<string> Names(LevelFile level) => new(level.All.Select(o => o.Name), StringComparer.Ordinal);

    // `wanted` when free, else its stem with the next free `_N` (from 2): `wall_5` -> `wall_5_2`,
    // `wall_5_2` -> `wall_5_3`. A suffix of a leading zero or below 2 (`_05`, `_1`) is part of the
    // name. The name is added to `used`.
    public static string UniqueName(string wanted, ISet<string> used)
    {
        if (wanted.Length == 0) wanted = "object";
        if (used.Add(wanted)) return wanted;
        var stem = wanted;
        var next = 2;
        var underscore = wanted.LastIndexOf('_');
        if (underscore > 0 && underscore < wanted.Length - 1)
        {
            var digits = wanted[(underscore + 1)..];
            if (digits.All(char.IsAsciiDigit) && digits[0] != '0' && int.TryParse(digits, out var n) && n >= 2)
            {
                stem = wanted[..underscore];
                next = n + 1;
            }
        }
        for (var i = next; ; i++)
        {
            var name = $"{stem}_{i}";
            if (used.Add(name)) return name;
        }
    }

    // The object and its children renamed to free names.
    private static void Rename(LevelObject obj, ISet<string> used)
    {
        obj.Name = UniqueName(obj.Name, used);
        foreach (var child in obj.Children ?? []) Rename(child, used);
    }

    // ---- edits ----

    // Copies of roots, each right after its source in the same list, with free names (the
    // caller records the undo step). The copies, in the roots' order.
    public static List<LevelObject> Duplicate(LevelFile level, IReadOnlyList<LevelObject> roots)
    {
        var used = Names(level);
        var copies = new List<LevelObject>();
        foreach (var root in roots)
        {
            var list = ListOf(level, root);
            if (list == null) continue;
            var copy = CloneObject(root);
            Rename(copy, used);
            // After the source and the copies already made of the ones before it in this list.
            var at = list.IndexOf(root) + 1;
            while (at < list.Count && copies.Contains(list[at])) at++;
            list.Insert(at, copy);
            copies.Add(copy);
        }
        return copies;
    }

    public static void Remove(LevelFile level, IEnumerable<LevelObject> roots)
    {
        foreach (var root in roots.ToList())
            ListOf(level, root)?.Remove(root);
    }

    // A new group in the first root's place holding the roots, in file order.
    public static LevelObject Group(LevelFile level, IReadOnlyList<LevelObject> roots, string name = "group")
    {
        var group = new LevelObject { Kind = LevelObjectKind.Group, Name = UniqueName(name, Names(level)), Children = [] };
        var list = roots.Count > 0 ? ListOf(level, roots[0]) ?? level.Objects : level.Objects;
        var at = roots.Count > 0 ? Math.Max(list.IndexOf(roots[0]), 0) : list.Count;
        list.Insert(at, group);
        foreach (var root in roots)
        {
            ListOf(level, root)?.Remove(root);
            group.Children!.Add(root);
        }
        return group;
    }

    // Objects moved into a list at an index (the outliner's drag): out of their lists, then in,
    // in the order given. A group never goes inside itself.
    public static bool Move(LevelFile level, IReadOnlyList<LevelObject> objects, List<LevelObject> into, LevelObject? before)
    {
        foreach (var obj in objects)
            if (obj.Children != null && (obj.Children == into || IsInside(obj, ListOwner(level, into))))
                return false;
        foreach (var obj in objects) ListOf(level, obj)?.Remove(obj);
        var at = before != null ? into.IndexOf(before) : -1;
        if (at < 0) at = into.Count;
        foreach (var obj in objects) into.Insert(at++, obj);
        return true;
    }

    private static LevelObject ListOwner(LevelFile level, List<LevelObject> list) =>
        level.All.FirstOrDefault(g => g.Children == list) ?? new LevelObject();

    // The objects as .level text (no environment): what Ctrl+C copies.
    public static string CopyText(IEnumerable<LevelObject> roots, string newLine = "\n")
    {
        var copy = new LevelFile { NewLine = newLine };
        foreach (var root in roots) copy.Objects.Add(CloneObject(root));
        return copy.Write();
    }

    // Copied text's objects added to `into` (renamed to free names), moved by `offset`; the added
    // roots, and the object named `anchor` in the text as it was added. Throws a KdlException
    // when the text isn't level text.
    public static List<LevelObject> Paste(LevelFile level, string text, List<LevelObject> into, Vector3 offset,
        string? anchor, out LevelObject? pastedAnchor)
    {
        var pasted = LevelFile.Parse(text, "clipboard");
        pastedAnchor = anchor != null ? pasted.All.FirstOrDefault(o => o.Name == anchor) : null;
        var used = Names(level);
        foreach (var obj in pasted.Objects)
        {
            Rename(obj, used);
            if (offset != Vector3.Zero)
                foreach (var leaf in Leaves([obj]))
                    leaf.Position = RoundPosition(leaf.Position + offset);
            into.Add(obj);
        }
        return pasted.Objects;
    }

    // The anchor of copied text: the object named `anchor`, else its first placed object.
    public static LevelObject? PasteAnchor(string text, string? anchor)
    {
        try
        {
            var level = LevelFile.Parse(text, "clipboard");
            return (anchor != null ? level.All.FirstOrDefault(o => o.Name == anchor && !o.IsGroup) : null) ??
                   level.All.FirstOrDefault(o => !o.IsGroup);
        }
        catch (KdlException)
        {
            return null;
        }
    }

    // ---- transforms ----

    public static Vector3 RoundPosition(Vector3 p) =>
        new(LevelFile.RoundPosition(p.X), LevelFile.RoundPosition(p.Y), LevelFile.RoundPosition(p.Z));

    // An angle in degrees in (-180, 180], rounded to 0.001.
    public static float NormalizeDegrees(float degrees)
    {
        var d = Math.IEEERemainder(degrees, 360.0);
        if (d <= -180.0) d += 360.0;
        return LevelFile.RoundAngle((float)d);
    }

    // A rotation as a matrix (row vectors), exact when it is a quarter turn (a multiple of 90
    // degrees to 0.001) about a world axis.
    public static Matrix4x4 ExactRotation(Quaternion q)
    {
        if (TryAxisAngle(q, out var axis, out var degrees))
            return AxisMatrix(axis, degrees);
        return Matrix4x4.CreateFromQuaternion(q);
    }

    // A rotation about a world axis (0 X, 1 Y, 2 Z; the angle about +axis, degrees rounded to
    // 0.001); false for any other.
    public static bool TryAxisAngle(Quaternion q, out int axis, out float degrees)
    {
        axis = -1;
        degrees = 0f;
        q = Quaternion.Normalize(q);
        if (q.W < 0) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
        var v = new Vector3(q.X, q.Y, q.Z);
        var s = v.Length();
        if (s < 1e-7f)
        {
            axis = 1;
            return true;
        }
        var n = v / s;
        for (var i = 0; i < 3; i++)
        {
            var c = View3DTransform.Component(n, i);
            if (MathF.Abs(MathF.Abs(c) - 1f) > 1e-5f) continue;
            axis = i;
            var radians = 2.0 * Math.Atan2(s, q.W) * Math.Sign(c);
            degrees = LevelFile.RoundAngle((float)(radians * 180.0 / Math.PI));
            return true;
        }
        return false;
    }

    private static Matrix4x4 AxisMatrix(int axis, float degrees) => axis switch
    {
        0 => LevelFile.RotationMatrix(0f, new Vector3(degrees, 0f, 0f)),
        1 => LevelFile.RotationMatrix(degrees, null),
        _ => LevelFile.RotationMatrix(0f, new Vector3(0f, 0f, degrees)),
    };

    // The delta's move of a point (View3DTransformDelta.Apply with exact quarter turns).
    public static Vector3 ApplyDelta(in View3DTransformDelta delta, Vector3 point, in Matrix4x4 rotation)
    {
        var local = point - delta.Pivot;
        if (delta.Scale != Vector3.One)
        {
            var scaled = local;
            for (var i = 0; i < 3; i++)
            {
                var axis = View3DControls.Axis(i);
                scaled += axis * (Vector3.Dot(local, axis) * (View3DTransform.Component(delta.Scale, i) - 1f));
            }
            local = scaled;
        }
        return delta.Pivot + Vector3.Transform(local, rotation) + delta.Translation;
    }

    // An object's pose moved from `start` by the delta (positions to 0.1 mm, angles to 0.001
    // degrees); its orientation and size only where the delta turns or scales.
    public static LevelObjectPose Apply(LevelObjectKind kind, in LevelObjectPose start, in View3DTransformDelta delta)
    {
        var rotation = ExactRotation(delta.Rotation);
        var pose = start;
        pose.Position = RoundPosition(ApplyDelta(delta, start.Position, rotation));

        var turns = !delta.Rotation.IsIdentity;
        if (turns && kind != LevelObjectKind.Light)
        {
            if (start.Rotation == null && TryAxisAngle(delta.Rotation, out var axis, out var degrees) && (axis == 1 || degrees == 0f))
            {
                pose.Yaw = NormalizeDegrees(start.Yaw + degrees);
            }
            else
            {
                var m = LevelFile.RotationMatrix(start.Yaw, start.Rotation) * rotation;
                SetOrientation(ref pose, m);
            }
        }

        if (delta.Scale != Vector3.One)
        {
            var uniform = delta.Scale.X == delta.Scale.Y && delta.Scale.Y == delta.Scale.Z;
            var factor = Vector3.One;
            if (uniform) factor = new Vector3(delta.Scale.X);
            else
            {
                // Along the world axis scaled: the object's local axis nearest it.
                var local = LevelFile.RotationMatrix(start.Yaw, start.Rotation);
                for (var i = 0; i < 3; i++)
                {
                    var k = View3DTransform.Component(delta.Scale, i);
                    if (k == 1f) continue;
                    var world = View3DControls.Axis(i);
                    var best = 0;
                    var bestDot = -1f;
                    for (var j = 0; j < 3; j++)
                    {
                        var row = j switch { 0 => new Vector3(local.M11, local.M12, local.M13), 1 => new Vector3(local.M21, local.M22, local.M23), _ => new Vector3(local.M31, local.M32, local.M33) };
                        var d = MathF.Abs(Vector3.Dot(row, world));
                        if (d > bestDot) { bestDot = d; best = j; }
                    }
                    factor = best switch { 0 => factor with { X = factor.X * k }, 1 => factor with { Y = factor.Y * k }, _ => factor with { Z = factor.Z * k } };
                }
            }
            switch (kind)
            {
                case LevelObjectKind.Mesh or LevelObjectKind.Entity:
                    pose.Scale = RoundScale(start.Scale * factor);
                    break;
                case LevelObjectKind.Clip or LevelObjectKind.Marker:
                    pose.Size = RoundScale(Vector3.Abs(start.Size * factor));
                    break;
                case LevelObjectKind.Light when uniform:
                    pose.Radius = LevelFile.RoundPosition(MathF.Abs(start.Radius * factor.X));
                    break;
            }
        }
        return pose;
    }

    private static Vector3 RoundScale(Vector3 s) => RoundPosition(s);

    // A rotation matrix (row vectors) as the pose's orientation: a yaw when it only turns about
    // +Y, else XYZ Euler degrees.
    public static void SetOrientation(ref LevelObjectPose pose, Matrix4x4 m)
    {
        if (MathF.Abs(m.M22 - 1f) < 1e-6f && MathF.Abs(m.M12) < 1e-6f && MathF.Abs(m.M21) < 1e-6f && MathF.Abs(m.M23) < 1e-6f && MathF.Abs(m.M32) < 1e-6f)
        {
            // Row 0 is (cos, 0, -sin) of the yaw.
            pose.Yaw = NormalizeDegrees(MathF.Atan2(-m.M13, m.M11) * 180f / MathF.PI);
            pose.Rotation = null;
            return;
        }
        var e = EulerDegrees(m);
        pose.Rotation = new Vector3(NormalizeDegrees(e.X), NormalizeDegrees(e.Y), NormalizeDegrees(e.Z));
        pose.Yaw = 0f;
    }

    // The XYZ Euler angles (degrees) of a rotation matrix made by LevelFile.RotationMatrix
    // (Rx * Ry * Rz, row vectors): M13 = -sin y, M23 = sin x cos y, M33 = cos x cos y,
    // M12 = cos y sin z, M11 = cos y cos z.
    public static Vector3 EulerDegrees(Matrix4x4 m)
    {
        const double toDegrees = 180.0 / Math.PI;
        var sy = Math.Clamp(-(double)m.M13, -1.0, 1.0);
        var y = Math.Asin(sy);
        double x, z;
        if (Math.Abs(sy) < 0.999999)
        {
            x = Math.Atan2(m.M23, m.M33);
            z = Math.Atan2(m.M12, m.M11);
        }
        else
        {
            // Gimbal lock: X folded into Z (row 1 is (-sin z, cos z, 0) with x = 0).
            x = 0;
            z = Math.Atan2(-m.M21, m.M22);
        }
        return new Vector3((float)(x * toDegrees), (float)(y * toDegrees), (float)(z * toDegrees));
    }

    // ---- picking ----

    // The placements a check names: comma-separated names, each of which must exist, and
    // `<prefix>*`, every placement of that prefix that draws. A prefix leaves out what draws nothing
    // (a group of the same prefix as its members, a lamp's light) and must match something drawn.
    // `all` alone is every placement that draws. Null, or what doesn't resolve.
    public static string? SelectPlacements(IReadOnlyList<LevelObject> objects, string selector,
        Func<LevelObject, bool> drawsNothing, out List<LevelObject> placements)
    {
        var found = new List<LevelObject>();
        placements = found;
        if (selector == "all")
        {
            found.AddRange(objects.Where(o => !drawsNothing(o)));
            return found.Count == 0 ? "nothing drawn in the level" : null;
        }
        foreach (var name in selector.Split(',', StringSplitOptions.TrimEntries))
        {
            var prefix = name.EndsWith('*') ? name[..^1] : null;
            if (prefix == "") return "give a placement prefix before *";
            var matched = false;
            var drawn = false;
            foreach (var obj in objects)
            {
                if (prefix == null ? obj.Name != name : !obj.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                matched = true;
                if (prefix != null && drawsNothing(obj)) continue;
                drawn = true;
                if (!found.Contains(obj)) found.Add(obj);
            }
            if (!matched) return prefix == null ? $"missing placement {name}" : $"no placements match {name}";
            if (!drawn) return $"nothing drawn matches {name}";
        }
        return null;
    }

    // A world-space square perpendicular to the requested bearing direction.
    // For an upward normal this gives the original world X, Z footprint.
    public static bool TrySupportFrame(Vector3 direction, out Vector3 normal, out Vector3 x, out Vector3 z)
    {
        normal = x = z = default;
        // Scale before normalizing so squaring large or tiny inputs stays in range.
        var abs = Vector3.Abs(direction);
        var scale = MathF.Max(abs.X, MathF.Max(abs.Y, abs.Z));
        if (!float.IsFinite(scale) || scale == 0) return false;
        normal = Vector3.Normalize(direction / scale);
        x = Vector3.Normalize(MathF.Abs(normal.Z) < 0.9f
            ? Vector3.Cross(normal, Vector3.UnitZ)
            : Vector3.Cross(Vector3.UnitY, normal));
        z = Vector3.Cross(x, normal);
        return true;
    }

    // Project along the unit support normal. A back face (e.g. the bottom of
    // the foot being tested) cannot support its own contact, even in one mesh.
    public static bool Supports(in SurfaceTriangle face, Vector3 point, float tolerance, Vector3? normal = null)
    {
        const float epsilon = 1e-6f;
        var direction = normal ?? Vector3.UnitY;
        var facing = Vector3.Dot(face.Normal, direction);
        if (facing < 0.5f) return false;
        var offset = Vector3.Dot(face.Normal, face.A - point) / facing;
        if (MathF.Abs(offset) > tolerance) return false;
        var p = point + direction * offset;
        if (p.X < face.Min.X - epsilon || p.X > face.Max.X + epsilon ||
            p.Y < face.Min.Y - epsilon || p.Y > face.Max.Y + epsilon ||
            p.Z < face.Min.Z - epsilon || p.Z > face.Max.Z + epsilon) return false;
        // The cross product measures area. Scale the slack by edge length
        // so a tiny bevel cannot satisfy a sample outside its footprint.
        var faceNormal = face.Normal;
        bool Inside(Vector3 a, Vector3 b) =>
            Vector3.Dot(Vector3.Cross(b - a, p - a), faceNormal) >= -epsilon * (b - a).Length();
        return Inside(face.A, face.B) && Inside(face.B, face.C) && Inside(face.C, face.A);
    }

    // Clip a triangle against six box faces. Checking only vertices misses a
    // large wall or branch spanning a narrow doorway. Return an actual point
    // on the interfering surface so the caller can aim a camera at it.
    public static bool TriangleInBox(Vector3 a, Vector3 b, Vector3 c, Vector3 min, Vector3 max, out Vector3 point)
    {
        point = default;
        var lo = Vector3.Min(a, Vector3.Min(b, c));
        var hi = Vector3.Max(a, Vector3.Max(b, c));
        if (lo.X > max.X || lo.Y > max.Y || lo.Z > max.Z || hi.X < min.X || hi.Y < min.Y || hi.Z < min.Z)
            return false;

        // A plane adds at most one vertex to the convex polygon.
        Span<Vector3> input = stackalloc Vector3[9];
        Span<Vector3> output = stackalloc Vector3[9];
        input[0] = a;
        input[1] = b;
        input[2] = c;
        var count = 3;
        for (var side = 0; side < 6; side++)
        {
            var axis = side / 2;
            var lower = (side & 1) == 0;
            var edge = lower ? min[axis] : max[axis];
            var previous = input[count - 1];
            var inside = lower ? previous[axis] >= edge : previous[axis] <= edge;
            var kept = 0;
            for (var i = 0; i < count; i++)
            {
                var next = input[i];
                var keep = lower ? next[axis] >= edge : next[axis] <= edge;
                if (keep != inside)
                    output[kept++] = Vector3.Lerp(previous, next, (edge - previous[axis]) / (next[axis] - previous[axis]));
                if (keep) output[kept++] = next;
                previous = next;
                inside = keep;
            }
            if (kept == 0) return false;
            count = kept;
            var swap = input;
            input = output;
            output = swap;
        }
        point = input[0];
        return true;
    }

    // The nearest hit of a ray on triangles (Moller-Trumbore, both sides): its distance along
    // the (unit) direction, or false.
    public static bool RayTriangles(Vector3 origin, Vector3 direction, ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices,
        out float distance, out Vector3 normal)
    {
        distance = float.MaxValue;
        normal = Vector3.UnitY;
        var hit = false;
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            var a = positions[(int)indices[t]];
            var b = positions[(int)indices[t + 1]];
            var c = positions[(int)indices[t + 2]];
            var e1 = b - a;
            var e2 = c - a;
            var p = Vector3.Cross(direction, e2);
            var det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-12f) continue;
            var inv = 1f / det;
            var s = origin - a;
            var u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) continue;
            var q = Vector3.Cross(s, e1);
            var v = Vector3.Dot(direction, q) * inv;
            if (v < 0f || u + v > 1f) continue;
            var d = Vector3.Dot(e2, q) * inv;
            if (d <= 1e-5f || d >= distance) continue;
            distance = d;
            normal = Vector3.Cross(e1, e2);
            hit = true;
        }
        if (hit)
        {
            normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitY;
            if (Vector3.Dot(normal, direction) > 0) normal = -normal;
        }
        return hit;
    }

    // Whether a ray meets a box (slabs), and where it enters (0 from inside).
    public static bool RayBox(Vector3 origin, Vector3 direction, Vector3 min, Vector3 max, out float enter)
    {
        enter = 0f;
        var exit = float.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var o = View3DTransform.Component(origin, i);
            var d = View3DTransform.Component(direction, i);
            var lo = View3DTransform.Component(min, i);
            var hi = View3DTransform.Component(max, i);
            if (MathF.Abs(d) < 1e-12f)
            {
                if (o < lo || o > hi) return false;
                continue;
            }
            var t0 = (lo - o) / d;
            var t1 = (hi - o) / d;
            if (t0 > t1) (t0, t1) = (t1, t0);
            enter = MathF.Max(enter, t0);
            exit = MathF.Min(exit, t1);
            if (enter > exit) return false;
        }
        return true;
    }

    // Where a placement lands: the hit snapped to the grid across (X, Z), its height kept on a
    // floor (an upward face) and snapped on anything else; step 0 doesn't snap.
    public static Vector3 SnapPlacement(Vector3 hit, Vector3 normal, float step)
    {
        if (step <= 0f) return RoundPosition(hit);
        var x = View3DTransformMath.Snap(hit.X, step);
        var z = View3DTransformMath.Snap(hit.Z, step);
        var y = normal.Y > 0.7f ? hit.Y : View3DTransformMath.Snap(hit.Y, step);
        return RoundPosition(new Vector3(x, y, z));
    }

    // The world box of a local box placed by a matrix.
    public static (Vector3 Min, Vector3 Max) Bounds(Vector3 min, Vector3 max, in Matrix4x4 matrix)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var i = 0; i < 8; i++)
        {
            var p = Vector3.Transform(new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z), matrix);
            lo = Vector3.Min(lo, p);
            hi = Vector3.Max(hi, p);
        }
        return (lo, hi);
    }
}
