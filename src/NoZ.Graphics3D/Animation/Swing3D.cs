//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Bones that follow by physics: a bun of hair, the open hem of a jacket, a hood's strings. They are bones of
//  the character's own beyond the skeleton its clips are made for; the clips leave them at rest, and Step
//  turns them last of all, when the rest of the pose is done.
//
//      rig = SwingRig.Of(mesh);  rig.Add(bone), rig.AddBody(body);     once, for a mesh
//      rig = SwingRig.Authored(mesh);                                  or all of that as the .mesh says it (SwingData)
//      Swing3D.Step(rig, ref state, pose, place, turn, dt, drawn);     every frame, for each body
//
//  Each bone is a weight on the end of a stick that hangs on its parent. What it feels is only how the place
//  where it would rest speeds up, slows down and turns: at an even speed, however fast, it rests. A damped
//  spring draws it back to rest; its weight pulls it down as far as the body is tipped from upright, so that
//  upright it is where it was modelled. It turns by no more than Most, and stays out of the bodies in Past: it
//  comes no nearer to one than its rest is in that pose, or, with Firm, than it was modelled. A leg that swings
//  into the place where a cloak rests takes a firm one along; a lock modelled against a neck needs none.
//  One with a Hinge is a jaw or a lid: it turns about that alone, one way from its rest.
//  What isn't left to chance is drawn: as far as Step's `drawn` says (0 to 1) its rest itself is turned to Drawn, and it
//  swings about that, with its lag and its overshoot.
//
//  Time goes in steps of 1 / StepsPerSecond, whatever the frames are: where the body was at a step is between
//  its last two frames, what is left of a frame is kept for the next, and what is shown is between the last
//  two steps. So it is the same at 30 and at 1000 frames a second and in slow motion. A body that is suddenly
//  elsewhere takes its bones along (Jump), and so does one that is held still because nobody sees it; after a
//  long gap they begin again from rest.
//
//  Plain data, no allocation. A rig is made once.
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

public struct SwingBone
{
    public int Joint;
    public float Rate;              // swings to and fro a second
    public float Damp;              // 0 swings on for ever, 1 comes back without passing its rest
    public float Weight;            // how much of it hangs down when the body tips: 0..1
    public float Follows;           // how much of the body's movement it feels: 1 all
    public float Most;              // radians off its rest
    public float Thick;             // m, its own radius for the bodies
    public uint Past;               // a bit for each of the rig's bodies it doesn't go through
    public bool Firm;               // it is kept off them also where a pose takes its rest into one
    public Vector3 Drawn;           // radians its rest is turned when it is drawn: X up in front, Y in before the body, Z up and in over it; Y and Z to its own side
    public Vector3 Hinge;           // in the model's axes at rest: it turns about this only, from its rest up to Most; 0: any way
}

// A ball or a capsule on a joint.
public struct SwingBody
{
    public int Joint;
    public Vector3 From, To;        // m from the joint, in the model's axes at rest
    public float Radius;
    public bool Pushes;             // a limb that comes to where a bone rests, an arm beside the head: the bone gives way to it
}

public struct SwingBoneState
{
    public Vector3 Off, Speed;      // of its end from where that rests, world axes, as long as a stick of 1 m
    public Vector3 Before;          // Off a step ago
    public Vector3 Rests;           // where its end rests, world, at the last step...
    public Vector3 Goes;            // ...and how that moved then, m/s
    public Vector3 Owed;            // of a change of that which it hasn't felt yet
}

[InlineArray(SwingRig.MostBones)]
public struct SwingBoneStates { private SwingBoneState _first; }

public struct SwingFrame
{
    public Vector3 At;
    public Quaternion Turn;
}

[InlineArray(SwingRig.MostHolds)]
public struct SwingFrames { private SwingFrame _first; }

public struct SwingState
{
    public bool Started;
    public float Left;              // s since the last step
    public float Drawn;             // at the last frame
    public Vector3 Pace;            // m/s, how the first of Was moved to it
    public SwingFrames Was;         // the joints they hang on and the bodies are on, at the last frame
    public SwingBoneStates Bones;
}

public sealed class SwingRig
{
    public const int MostBones = 12, MostHolds = 12, MostBodies = 16;

    private readonly int[] _parents;
    private readonly JointPose[] _rest;
    private readonly Matrix4x4 _root;
    private readonly Vector3[] _tips;           // a joint's: the middle of what it carries, from it, in its own axes
    private readonly SwingFrame[] _restWorld;

    public readonly SwingBone[] Bones = new SwingBone[MostBones];
    public readonly SwingBody[] Bodies = new SwingBody[MostBodies];
    public int BoneCount { get; private set; }
    public int BodyCount { get; private set; }

    // The shared joints it needs, parents first, and which of them are kept from frame to frame.
    internal readonly int[] Path = new int[SkinnedMesh.MaxJoints];
    internal readonly int[] PathParent = new int[SkinnedMesh.MaxJoints];       // in Path, -1 the root
    internal int PathCount;
    internal readonly int[] Holds = new int[MostHolds];                        // in Path
    internal readonly Quaternion[] HoldRest = new Quaternion[MostHolds];       // from upright to its rest, turned back
    internal int HoldCount;
    internal readonly int[] BoneHold = new int[MostBones];         // in Holds, -1: it hangs on...
    internal readonly int[] BoneOn = new int[MostBones];           // ...the bone before it, in Bones
    internal readonly int[] BoneFirst = new int[MostBones];        // in Holds: what its chain hangs on
    internal readonly int[] BodyHold = new int[MostBodies];
    internal readonly Vector3[] Along = new Vector3[MostBones];    // from its joint to its end, 1 long, in its parent's axes at rest
    internal readonly float[] Length = new float[MostBones];       // m
    private readonly Vector3[] _modelled = new Vector3[MostBones]; // its end as it was modelled, in the model
    internal readonly Vector3[] Hung = new Vector3[MostBones];     // its joint in its parent's axes
    private readonly Quaternion[] _boneUp = new Quaternion[MostBones];     // its parent's rest, in the model
    internal readonly Vector3[] Hinge = new Vector3[MostBones];    // in its parent's axes; 0: none
    internal readonly Quaternion[] BoneRest = new Quaternion[MostBones];       // on its parent
    internal readonly Vector3[] BodyFrom = new Vector3[MostBodies], BodyTo = new Vector3[MostBodies];           // in the joint's axes
    internal readonly Quaternion RootTurn;

    public SwingRig(int[] parents, JointPose[] rest, in Matrix4x4 root, Vector3[] tips)
    {
        (_parents, _rest, _root, _tips) = (parents, rest, root, tips);
        RootTurn = PoseLayers3D.RotationOf(root);
        var world = new Matrix4x4[parents.Length];
        SkinnedMesh.ComputeWorld(parents, root, rest, world);
        _restWorld = new SwingFrame[parents.Length];
        for (var j = 0; j < parents.Length; j++)
            _restWorld[j] = new SwingFrame { At = world[j].Translation, Turn = PoseLayers3D.RotationOf(world[j]) };
    }

    public static SwingRig Of(SkinnedMesh mesh) => new(mesh.Parents, mesh.RestPose, mesh.RootTransform, TipsOf(mesh.Vertices, mesh.InverseBindMatrices));

    // With the bones and bodies its .mesh names (`swing`), each body's bit its place in SkinnedMesh.Swing; null: it names none. Set
    // changes a row's numbers, as on any.
    public static SwingRig? Authored(SkinnedMesh mesh)
    {
        if (mesh.Swing is not { } swing) return null;
        var rig = Of(mesh);
        swing.Into(rig, out _, out _);
        return rig;
    }

    public static Vector3[] TipsOf(ReadOnlySpan<SkinnedVertex3D> vertices, Matrix4x4[] inverseBind)
    {
        var tips = new Vector3[inverseBind.Length];
        var weight = new float[inverseBind.Length];
        foreach (ref readonly var v in vertices)
            for (var i = 0; i < 4; i++)
            {
                var (j, w) = (v.GetJoint(i), i switch { 0 => v.Weights.X, 1 => v.Weights.Y, 2 => v.Weights.Z, _ => v.Weights.W });
                if (w <= 0f) continue;
                tips[j] += Vector3.Transform(v.Position, inverseBind[j]) * w;
                weight[j] += w;
            }
        for (var j = 0; j < tips.Length; j++)
            if (weight[j] > 0f) tips[j] /= weight[j];
        return tips;
    }

    // Parents before children. False: no room, or nothing hangs on it.
    public bool Add(in SwingBone bone)
    {
        var parent = _parents[bone.Joint];
        if (BoneCount >= MostBones || parent < 0) return false;
        var on = -1;
        for (var i = 0; i < BoneCount; i++)
            if (Bones[i].Joint == parent) on = i;
        // Its end: the next one of a chain, else the middle of what it carries.
        var tip = _tips[bone.Joint];
        for (var j = bone.Joint + 1; j < _parents.Length; j++)
            if (_parents[j] == bone.Joint) { tip = _rest[j].Translation; break; }
        if (tip.Length() < 1e-3f) return false;
        var hold = on < 0 ? HoldOf(parent) : -1;
        if (on < 0 && hold < 0) return false;
        var n = BoneCount++;
        Bones[n] = bone;
        (BoneHold[n], BoneOn[n], BoneFirst[n]) = (hold, on, on < 0 ? hold : BoneFirst[on]);
        _boneUp[n] = _restWorld[parent].Turn;
        (BoneRest[n], Hung[n]) = (_rest[bone.Joint].Rotation, _rest[bone.Joint].Translation);
        if (bone.Hinge != Vector3.Zero) Hinge[n] = Vector3.Transform(Vector3.Normalize(bone.Hinge), Quaternion.Conjugate(_restWorld[parent].Turn));
        (Along[n], Length[n]) = (Vector3.Transform(Vector3.Normalize(tip), BoneRest[n]), tip.Length());
        _modelled[n] = _restWorld[bone.Joint].At + Vector3.Transform(tip, _restWorld[bone.Joint].Turn);
        return true;
    }

    public bool AddBody(in SwingBody body)
    {
        var hold = BodyCount < MostBodies ? HoldOf(body.Joint) : -1;
        if (hold < 0) return false;
        var n = BodyCount++;
        Bodies[n] = body;
        BodyHold[n] = hold;
        var back = Quaternion.Conjugate(_restWorld[body.Joint].Turn);
        (BodyFrom[n], BodyTo[n]) = (Vector3.Transform(body.From, back), Vector3.Transform(body.To, back));
        return true;
    }

    // How far a bone's end was modelled from a body's middle line.
    internal float Modelled(int bone, int body)
    {
        ref readonly var b = ref Bodies[body];
        var at = _restWorld[b.Joint].At;
        return Swing3D.Distance(at + b.From, at + b.To, _modelled[bone], out _);
    }

    // The same rig with other numbers.
    public void Set(int bone, in SwingBone to) => Bones[bone] = to with { Joint = Bones[bone].Joint, Hinge = Bones[bone].Hinge };

    // How far its rest is turned when it is drawn by a part, in its parent's axes.
    internal Quaternion DrawnBy(int bone, float part)
    {
        var by = Bones[bone].Drawn * part;
        if (part <= 0f || by == Vector3.Zero) return Quaternion.Identity;
        var side = _restWorld[Bones[bone].Joint].At.X < 0f ? -1f : 1f;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, by.X);
        turn = Quaternion.Concatenate(turn, Quaternion.CreateFromAxisAngle(Vector3.UnitY, by.Y * side));
        turn = Quaternion.Concatenate(turn, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, by.Z * side));
        return Quaternion.Concatenate(Quaternion.Concatenate(_boneUp[bone], turn), Quaternion.Conjugate(_boneUp[bone]));
    }

    private int HoldOf(int joint)
    {
        var at = PathOf(joint);
        for (var i = 0; i < HoldCount; i++)
            if (Holds[i] == at) return i;
        if (HoldCount >= MostHolds) return -1;
        Holds[HoldCount] = at;
        HoldRest[HoldCount] = Quaternion.Conjugate(_restWorld[joint].Turn);
        return HoldCount++;
    }

    private int PathOf(int joint)
    {
        for (var i = 0; i < PathCount; i++)
            if (Path[i] == joint) return i;
        var parent = _parents[joint] >= 0 ? PathOf(_parents[joint]) : -1;
        (Path[PathCount], PathParent[PathCount]) = (joint, parent);
        return PathCount++;
    }

    internal void RootFrame(in Vector3 place, in Quaternion turn, out SwingFrame root) => root = new SwingFrame
    {
        At = place + Vector3.Transform(_root.Translation, turn),
        Turn = Quaternion.Concatenate(RootTurn, turn),
    };
}

public static class Swing3D
{
    public const int StepsPerSecond = 120;
    private const float H = 1f / StepsPerSecond;
    private const float Gravity = 9.81f;
    private const float MostGap = 0.25f;            // s: after more he begins again
    private const float Stiffer = 0.5f;            // of its rate, at Most
    private const float Held = 1.6f;                 // of its rate, when it is wholly drawn: a fall or a run doesn't blow it from there
    private const float Jump = 60f;                 // m/s: faster than this he was put there
    private const float MostSpeed = 20f;            // radians a second a bone turns at the most: it takes some frames to its limit, never one

    // pose: the finished one, on the parents, every joint; its swinging bones are turned here. place, turn: where
    // the model stands. still: they hang as they do and go on from there later.
    public static void Step(SwingRig rig, ref SwingState s, Span<JointPose> pose, in Vector3 place, in Quaternion turn, float dt, bool still = false, float drawn = 0f)
    {
        if (rig.BoneCount == 0) return;
        Span<SwingFrame> path = stackalloc SwingFrame[rig.PathCount];
        rig.RootFrame(place, turn, out var root);
        for (var i = 0; i < path.Length; i++)
        {
            ref readonly var above = ref rig.PathParent[i] < 0 ? ref root : ref path[rig.PathParent[i]];
            ref readonly var local = ref pose[rig.Path[i]];
            path[i] = new SwingFrame { At = above.At + Vector3.Transform(local.Translation, above.Turn), Turn = Quaternion.Normalize(Quaternion.Concatenate(local.Rotation, above.Turn)) };
        }
        var holds = rig.HoldCount;
        Span<SwingFrame> now = stackalloc SwingFrame[holds];
        for (var i = 0; i < holds; i++) now[i] = path[rig.Holds[i]];

        if (!s.Started || dt is < 0f or > MostGap)
        {
            Rest(rig, ref s, now, drawn);
            s.Started = true;
        }
        else if (still || dt == 0f)
            Shift(ref s, holds, now, 0f);
        else
        {
            if (Vector3.Distance(s.Was[0].At, now[0].At) > Jump * dt + 0.3f)
                Shift(ref s, holds, now, dt);
            s.Pace = (now[0].At - s.Was[0].At) / dt;
            s.Left += dt;
            Span<SwingFrame> between = stackalloc SwingFrame[holds];
            while (s.Left >= H)
            {
                s.Left -= H;
                var f = Math.Clamp(1f - s.Left / dt, 0f, 1f);
                for (var i = 0; i < holds; i++)
                    between[i] = new SwingFrame { At = Vector3.Lerp(s.Was[i].At, now[i].At, f), Turn = Quaternion.Slerp(s.Was[i].Turn, now[i].Turn, f) };
                Tick(rig, ref s, between, 1f / (1f + MathF.Floor(s.Left / H)), s.Drawn + (drawn - s.Drawn) * f);
            }
        }
        for (var i = 0; i < holds; i++) s.Was[i] = now[i];
        s.Drawn = drawn;
        Show(rig, s, now, pose);
    }

    private static void Rest(SwingRig rig, ref SwingState s, ReadOnlySpan<SwingFrame> holds, float drawn)
    {
        s = default;
        Span<SwingFrame> bones = stackalloc SwingFrame[rig.BoneCount];
        for (var i = 0; i < rig.BoneCount; i++)
        {
            ref var b = ref s.Bones[i];
            Hangs(rig, i, holds, bones, drawn, out var joint, out var parent, out var rests);
            b.Rests = joint + rests * rig.Length[i];
            bones[i] = Turned(rig, i, joint, parent, drawn, rests, rests);
        }
    }

    // Put elsewhere between two frames: what was before goes along, as if he had come here at his pace.
    private static void Shift(ref SwingState s, int holds, ReadOnlySpan<SwingFrame> now, float dt)
    {
        var was = s.Was[0];
        var turn = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Conjugate(was.Turn), now[0].Turn));
        s.Pace = Vector3.Transform(s.Pace, turn);
        var back = s.Pace * dt;
        for (var i = 0; i < holds; i++) s.Was[i] = now[i] with { At = now[i].At - back };
        for (var i = 0; i < SwingRig.MostBones; i++)
        {
            ref var b = ref s.Bones[i];
            b.Rests = s.Was[0].At + Vector3.Transform(b.Rests - was.At, turn);
            (b.Off, b.Before, b.Speed) = (Vector3.Transform(b.Off, turn), Vector3.Transform(b.Before, turn), Vector3.Transform(b.Speed, turn));
            (b.Goes, b.Owed) = (Vector3.Transform(b.Goes, turn), Vector3.Transform(b.Owed, turn));
        }
    }

    // Where a bone's joint is, what it hangs on, and which way it points at rest there.
    private static void Hangs(SwingRig rig, int i, ReadOnlySpan<SwingFrame> holds, ReadOnlySpan<SwingFrame> bones, float drawn, out Vector3 joint, out Quaternion parent, out Vector3 rests)
    {
        ref readonly var on = ref rig.BoneHold[i] >= 0 ? ref holds[rig.BoneHold[i]] : ref bones[rig.BoneOn[i]];
        parent = on.Turn;
        joint = on.At + Vector3.Transform(rig.Hung[i], parent);
        rests = Vector3.Transform(Vector3.Transform(rig.Along[i], rig.DrawnBy(i, drawn)), parent);
    }

    private static SwingFrame Turned(SwingRig rig, int i, in Vector3 joint, in Quaternion parent, float drawn, in Vector3 rests, in Vector3 points) =>
        new() { At = joint, Turn = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Concatenate(Quaternion.Concatenate(rig.BoneRest[i], rig.DrawnBy(i, drawn)), parent), PoseLayers3D.FromTo(rests, points))) };

    // part: of what changed since the last frame that is felt in this step. All of a frame's change would come in its
    // first step, since between two frames everything goes evenly; so it is spread over the steps the frame has.
    private static void Tick(SwingRig rig, ref SwingState s, ReadOnlySpan<SwingFrame> holds, float part, float drawn)
    {
        Span<SwingFrame> bones = stackalloc SwingFrame[rig.BoneCount];
        for (var i = 0; i < rig.BoneCount; i++)
        {
            ref readonly var row = ref rig.Bones[i];
            ref var b = ref s.Bones[i];
            var length = rig.Length[i];
            Hangs(rig, i, holds, bones, drawn, out var joint, out var parent, out var rests);

            var end = joint + rests * length;
            var goes = (end - b.Rests) / H;
            // All in units of its length: a short stick swings as a long one of the same rate.
            b.Owed += goes - b.Goes;
            var felt = b.Owed * part;
            var speed = b.Speed - felt * (row.Follows / length);
            (b.Rests, b.Goes, b.Owed) = (end, goes, b.Owed - felt);
            if (row.Weight > 0f)
            {
                // What it hangs on, tipped from upright: down is another way for it now.
                var first = rig.BoneFirst[i];
                var up = Vector3.Transform(Vector3.Transform(Vector3.UnitY, rig.HoldRest[first]), holds[first].Turn);
                speed += (up - Vector3.UnitY) * (row.Weight * Gravity / length * H);
            }
            // The spring, solved for the step's end (backward Euler): it can't gain by itself. It is stiffer towards
            // Most, so that he seldom sees it stop there; a jaw may clap.
            var far = rig.Hinge[i] != Vector3.Zero ? 0f : b.Off.Length() / MathF.Max(row.Most, 0.01f);
            var held = row.Drawn == Vector3.Zero ? 0f : Held * drawn;
            var rate = MathF.Tau * row.Rate * (1f + held + Stiffer * far * far);
            speed = (speed - b.Off * (rate * rate * H)) / (1f + 2f * row.Damp * rate * H + rate * rate * H * H);
            speed = Spring3D.Limit(speed, MostSpeed);
            var points = Vector3.Normalize(rests + b.Off + speed * H);

            // No further than Most, and out of the bodies; what goes on into them ends.
            points = Within(rig, i, parent, points, rests);
            for (var pass = 0; pass < 2 && row.Past != 0; pass++)
                for (var k = 0; k < rig.BodyCount; k++)
                    if ((row.Past & 1u << k) != 0)
                        Out(rig, i, k, holds, joint, rests, ref points);
            var off = points - rests;
            b.Speed = Spring3D.Limit((off - b.Off) / H, MostSpeed);
            (b.Before, b.Off) = (b.Off, off);
            bones[i] = Turned(rig, i, joint, parent, drawn, rests, points);
        }
    }

    private static Vector3 Within(SwingRig rig, int i, in Quaternion parent, in Vector3 points, in Vector3 rests)
    {
        var most = rig.Bones[i].Most;
        if (rig.Hinge[i] != Vector3.Zero)
        {
            var hinge = Vector3.Transform(rig.Hinge[i], parent);
            var flat = rests - hinge * Vector3.Dot(rests, hinge);
            var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(flat, points), hinge), Vector3.Dot(flat, points));
            return Vector3.Transform(rests, Quaternion.CreateFromAxisAngle(hinge, Math.Clamp(angle, 0f, most)));
        }
        var cos = Vector3.Dot(points, rests);
        if (cos >= MathF.Cos(most)) return points;
        var aside = points - rests * cos;
        var far = aside.Length();
        if (far < 1e-5f) return rests;
        var (sin, to) = MathF.SinCos(most);
        return rests * to + aside * (sin / far);
    }

    // At rest it may touch a body it is modelled against: only what is deeper than that is too deep. Firm: than it was
    // modelled, whatever the pose. A body that Pushes was elsewhere when it was modelled: out of it all the way.
    private static void Out(SwingRig rig, int i, int k, ReadOnlySpan<SwingFrame> holds, in Vector3 joint, in Vector3 rests, ref Vector3 points)
    {
        ref readonly var row = ref rig.Bones[i];
        var length = rig.Length[i];
        ref readonly var hold = ref holds[rig.BodyHold[k]];
        var from = hold.At + Vector3.Transform(rig.BodyFrom[k], hold.Turn);
        var to = hold.At + Vector3.Transform(rig.BodyTo[k], hold.Turn);
        var least = rig.Bodies[k].Radius + row.Thick;
        if (!rig.Bodies[k].Pushes) least = MathF.Min(least, row.Firm ? rig.Modelled(i, k) : Distance(from, to, joint + rests * length, out _));
        var end = joint + points * length;
        var far = Distance(from, to, end, out var away);
        if (far >= least) return;
        points = Vector3.Normalize(end + away * (least - far) - joint);
    }

    internal static float Distance(in Vector3 from, in Vector3 to, in Vector3 at, out Vector3 away)
    {
        var line = to - from;
        var t = line.LengthSquared() is > 1e-8f and var l ? Math.Clamp(Vector3.Dot(at - from, line) / l, 0f, 1f) : 0f;
        away = at - (from + line * t);
        var far = away.Length();
        away = far > 1e-5f ? away / far : Vector3.UnitY;
        return far;
    }

    private static void Show(SwingRig rig, in SwingState s, ReadOnlySpan<SwingFrame> holds, Span<JointPose> pose)
    {
        Span<SwingFrame> bones = stackalloc SwingFrame[rig.BoneCount];
        var f = Math.Clamp(s.Left / H, 0f, 1f);
        for (var i = 0; i < rig.BoneCount; i++)
        {
            Hangs(rig, i, holds, bones, s.Drawn, out var joint, out var parent, out var rests);
            var off = Vector3.Lerp(s.Bones[i].Before, s.Bones[i].Off, f);
            var points = Within(rig, i, parent, Vector3.Normalize(rests + off), rests);
            bones[i] = Turned(rig, i, joint, parent, s.Drawn, rests, points);
            pose[rig.Bones[i].Joint].Rotation = Quaternion.Normalize(Quaternion.Concatenate(bones[i].Turn, Quaternion.Conjugate(parent)));
        }
    }
}
