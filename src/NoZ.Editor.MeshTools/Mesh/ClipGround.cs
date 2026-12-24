//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How fast and which way a clip played in place travels, measured from its planted feet: a
//  walk, run, backpedal or strafe made in place has its feet ride a belt backward while they are
//  down, and the belt's speed is the ground speed the clip was made for (its `root_speed`, the
//  speed the game times its playback to). The mesh editor's Ground row shows it and its Measure
//  sets root_speed to it (MeshEditor.Ground.cs); the grid scrolls the measured way.
//
//  The contacts are the joints named like feet (foot, toe, paw, hoof; not the `_End` tips), the
//  last of each chain (the ball of the foot, a paw's toe). The clip is sampled at Rate a second (with the edits as shown); a contact is down where it is
//  within Down x the rig's height of its own lowest point over the clip (each its own, so a clip
//  whose feet hover still has plants). The belt's way is the sum of the down steps (two samples
//  in a row both down), its speed their median along that way, so a toe-off or a slip is an
//  outlier and a strafe's crossing feet are measured as well as a walk's. Travel is the belt's
//  opposite. The way the clip travels is not measured: it is the clip's `direction=` (AxisOf),
//  set by hand; the speed is read along it, and how far the feet drift off it is said. Too few down steps, or less than MinSpeed: not measured (an idle, an attack, a clip
//  with its root's travel left in).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public readonly record struct ClipGroundMeasure(Vector2 Velocity, Vector2 Axis, int Steps, int Contacts)
{
    // Velocity: the feet's travel in model X / Z (m/s), +Z the way the character faces, +X its
    // left. Axis: the way the clip travels, its header's `direction=` (AxisOf), set by hand, never
    // measured; Speed is the feet's travel along it, Drift how far their own way is off it
    // (degrees, toward the character's left positive).
    public bool Valid => Steps >= ClipGround.MinSteps && Vector2.Dot(Velocity, Axis) >= ClipGround.MinSpeed;
    public float Speed => Valid ? Vector2.Dot(Velocity, Axis) : 0f;

    public float Drift => Valid
        ? MathF.Atan2(Axis.Y * Velocity.X - Axis.X * Velocity.Y, Vector2.Dot(Axis, Velocity)) * 180f / MathF.PI
        : 0f;

    public string DirectionName => ClipGround.AxisName(Axis);
}

public static class ClipGround
{
    public const float Rate = 60f;          // samples a second
    public const float Down = 0.015f;       // of the rig's height above a contact's lowest point
    public const int MinSteps = 6;
    public const float MinSpeed = 0.05f;    // m/s
    public const float Drift = 3f;          // degrees off its way the Ground row mentions

    // The way a clip travels as its header says (`direction=`; not said: forward), model space,
    // +X the character's left. Set by hand, never measured.
    public static Vector2 AxisOf(AnimDirection? direction) => direction switch
    {
        AnimDirection.Back => -Vector2.UnitY,
        AnimDirection.Left => Vector2.UnitX,
        AnimDirection.Right => -Vector2.UnitX,
        _ => Vector2.UnitY,
    };

    public static string AxisName(Vector2 axis) =>
        axis.Y > 0f ? "forward" : axis.Y < 0f ? "back" : axis.X > 0f ? "left" : "right";

    public static bool IsContact(string bone)
    {
        var name = bone[(bone.LastIndexOf(':') + 1)..].ToLowerInvariant();
        if (name.Contains("end")) return false;
        return name.Contains("foot") || name.Contains("toe") || name.Contains("paw") || name.Contains("hoof");
    }

    public static ClipGroundMeasure Measure(Rig rig, AnimSampler sampler, AnimEdits? edits, float endFrame, float fps, bool loops, Vector2 axis)
    {
        // The last contact of each chain (the ball of the foot, a paw's toe): the point that stays
        // planted longest. A heel rising about it would read as a slip.
        var contacts = new List<int>();
        for (var j = 0; j < rig.JointCount; j++)
        {
            if (!IsContact(rig.BoneNames[j])) continue;
            var last = true;
            for (var k = j + 1; k < rig.JointCount && last; k++)
                if (rig.Parents[k] == j && IsContact(rig.BoneNames[k])) last = false;
            if (last) contacts.Add(j);
        }
        if (contacts.Count == 0 || !(endFrame > 0f) || !(fps > 0f)) return new(Vector2.Zero, axis, 0, contacts.Count);

        float low = float.MaxValue, high = float.MinValue;
        foreach (var rest in rig.RestModel)
        {
            low = MathF.Min(low, rest.Translation.Y);
            high = MathF.Max(high, rest.Translation.Y);
        }
        var down = Down * MathF.Max(high - low, 0.3f);

        var duration = endFrame / fps;
        var samples = Math.Max(8, (int)MathF.Ceiling(duration * Rate));
        // samples + 1 points: a loop's last is its first again, so the step across the seam counts.
        var count = samples + 1;
        var local = new JointPose[rig.JointCount];
        var model = new JointPose[rig.JointCount];
        var at = new Vector3[contacts.Count, count];
        for (var i = 0; i < count; i++)
        {
            var frame = endFrame * i / samples;
            sampler.Evaluate(frame, edits, local, loops);
            AnimSampler.ModelPoses(rig.Parents, local, model);
            for (var c = 0; c < contacts.Count; c++) at[c, i] = model[contacts[c]].Translation;
        }

        var steps = new List<Vector2>();
        var sum = Vector2.Zero;
        var perSecond = samples / duration;
        for (var c = 0; c < contacts.Count; c++)
        {
            var lowest = float.MaxValue;
            for (var i = 0; i < count; i++) lowest = MathF.Min(lowest, at[c, i].Y);
            for (var i = 0; i + 1 < count; i++)
            {
                if (at[c, i].Y > lowest + down || at[c, i + 1].Y > lowest + down) continue;
                var step = at[c, i + 1] - at[c, i];
                var flat = new Vector2(step.X, step.Z) * perSecond;
                steps.Add(flat);
                sum += flat;
            }
        }
        if (steps.Count < MinSteps || sum.Length() < 1e-6f) return new(Vector2.Zero, axis, steps.Count, contacts.Count);
        var way = Vector2.Normalize(sum);
        var along = steps.Select(s => Vector2.Dot(s, way)).OrderBy(s => s).ToArray();
        var speed = along[along.Length / 2];
        // The feet ride backward: the travel is the other way.
        return new(-way * speed, axis, steps.Count, contacts.Count);
    }
}
