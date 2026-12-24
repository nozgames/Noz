//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The ragdoll solver (RagdollRig.cs explains the model): steps a Ragdoll by a RagdollRig with a
//  RagdollSettings against whatever world a RagdollCollision describes. Allocation-free and
//  renderer-independent (no Graphics or Shapes calls), so a game and an editor preview run the
//  same code.
//
//  The world: a caller-supplied struct of function pointers and a context pointer. Sweep moves a
//  particle (a radius) from one point to another and says where it stopped (and the surface's
//  normal); Gather, optional, is told once per Advance the region the frame's steps may sweep
//  through (a broadphase can collect the shapes there). RagdollCollision.None hits nothing;
//  RagdollCollision.Plane is a ready-made infinite floor (or any plane).
//
//  Pushes: ImpulseAt spreads an impulse (N s) at a world point over the nearest few particles by
//  distance (each gains J w / m); BlastAt spreads one over every particle by its size, along the
//  particle's direction from the centre, falling off with distance. Both add to a velocity span
//  (m/s); SetVelocities turns velocities into the Verlet state, AddVelocities adds them to it
//  (and wakes the body).
//
//  Sleep: a body touching something whose mass-weighted speed stays under SleepSpeed (no part
//  over SleepPartSpeed) for SleepSteps sleeps: Advance then steps nothing, only probes its
//  contacts every SupportCheckSeconds and wakes it when one is gone. Wake wakes it.
//

using System.Numerics;

namespace NoZ;

public struct RagdollHit
{
    public bool Hit;
    public bool StartSolid;         // started inside something: the particle is left free (its links pull it out)
    public Vector3 EndPos;          // where the particle stopped (the target when nothing was hit)
    public Vector3 Normal;          // the surface's, when Hit
}

public unsafe struct RagdollCollision
{
    public void* User;
    // Optional: the box (min, max) every sweep of the coming steps stays inside.
    public delegate*<void*, in Vector3, in Vector3, void> Gather;
    // A particle of this radius (m) swept from, to; null: nothing to hit.
    public delegate*<void*, in Vector3, in Vector3, float, out RagdollHit, void> Sweep;

    public static RagdollCollision None => default;

    // An infinite plane, solid behind it. plane must outlive the steps that use it.
    public static RagdollCollision Plane(RagdollPlane* plane) => new() { User = plane, Sweep = &RagdollPlane.Sweep };
}

// A plane: Dot(Normal, p) = Distance, solid on the side the normal points away from (a floor at
// height y: Normal = UnitY, Distance = y).
public struct RagdollPlane
{
    public Vector3 Normal;
    public float Distance;

    private const float Epsilon = 1e-4f;    // m: a stopped particle is left this far off the plane

    public RagdollPlane(Vector3 normal, float distance)
    {
        Normal = Vector3.Normalize(normal);
        Distance = distance;
    }

    public static RagdollPlane Floor(float height = 0f) => new(Vector3.UnitY, height);

    internal static unsafe void Sweep(void* user, in Vector3 from, in Vector3 to, float radius, out RagdollHit hit)
    {
        var plane = (RagdollPlane*)user;
        var n = plane->Normal;
        var d0 = Vector3.Dot(n, from) - plane->Distance - radius;
        var d1 = Vector3.Dot(n, to) - plane->Distance - radius;
        hit = new RagdollHit { EndPos = to, Normal = n };
        if (d0 < -radius)
        {
            hit.StartSolid = true;          // deep inside
            hit.EndPos = from;
            return;
        }
        if (d1 >= 0f)
            return;
        hit.Hit = true;
        if (d0 <= 0f)
        {
            hit.EndPos = from - n * (d0 - Epsilon);     // touching at the start: out onto the surface
            return;
        }
        var t = (d0 - Epsilon) / (d0 - d1);
        hit.EndPos = from + (to - from) * MathF.Max(t, 0f);
    }
}

public static unsafe class RagdollSim
{
    private const float GatherMargin = 0.6f;     // m around the body for Gather, beyond its fastest travel

    public static float Radius(RagdollRig rig, in Ragdoll r, int point) => rig.PointRadius[point] * r.Scale;

    // Simulates dt seconds in fixed steps (s.StepSeconds, at most s.MaxSteps a call); the steps
    // it took. Settings with no step (`default` rather than `new()`) step nothing.
    public static int Advance(ref Ragdoll r, RagdollRig rig, float dt, in RagdollSettings s, in RagdollCollision world)
    {
        if (dt <= 0f || !(s.StepSeconds > 0f) || s.MaxSteps <= 0)
            return 0;
        if (r.Sleeping)
        {
            // Asleep: now and then, is what it lies on still there?
            if (s.SupportCheckSeconds > 0f && world.Sweep != null)
            {
                r.SleepClock += dt;
                if (r.SleepClock >= s.SupportCheckSeconds)
                {
                    r.SleepClock = 0f;
                    if (!Supported(r, rig, s, world))
                        Wake(ref r);
                }
            }
            if (r.Sleeping)
                return 0;
        }
        r.Accum = MathF.Min(r.Accum + dt, s.StepSeconds * s.MaxSteps);
        var steps = 0;
        if (r.Accum < s.StepSeconds)
            return 0;

        // The world near the body, once for the frame's steps.
        if (world.Gather != null && world.Sweep != null)
        {
            Bounds(r, rig, out var min, out var max);
            var pad = new Vector3(GatherMargin + s.MaxSpeed * s.StepSeconds * s.MaxSteps);
            world.Gather(world.User, min - pad, max + pad);
        }
        while (r.Accum >= s.StepSeconds && !r.Sleeping)
        {
            r.Accum -= s.StepSeconds;
            Step(ref r, rig, s.StepSeconds, s, world);
            steps++;
            FrameProfiler.Count(FrameCounter.RagdollSteps);
        }
        return steps;
    }

    public static void Bounds(in Ragdoll r, RagdollRig rig, out Vector3 min, out Vector3 max)
    {
        min = max = r.Pos[0];
        for (var i = 1; i < rig.PointCount; i++)
        {
            min = Vector3.Min(min, r.Pos[i]);
            max = Vector3.Max(max, r.Pos[i]);
        }
    }

    // One step of h seconds (no Gather: Advance's job).
    public static void Step(ref Ragdoll r, RagdollRig rig, float h, in RagdollSettings s, in RagdollCollision world)
    {
        r.Steps++;
        var count = rig.PointCount;
        if (r.Rot[rig.RootBody].W == 0f && r.Rot[rig.RootBody].X == 0f && r.Rot[rig.RootBody].Y == 0f && r.Rot[rig.RootBody].Z == 0f)
            Rotations(rig, r, ref r.Rot);
        var before = r.Rot;
        var touched = r.ContactMask;
        var contacts = s.ContactPlanes ? touched : 0u;
        Span<float> load = stackalloc float[RagdollRig.MaxPoints];     // m: how far each contact plane pushed its part out this step
        load.Clear();
        var fall = new Vector3(0f, -s.Gravity * h * h, 0f);
        var keep = 1f - s.Damping;
        var maxMove = s.MaxSpeed * h;
        var g = s.Gravity * h * h;
        var w = rig.InverseMass;
        var energyBefore = 0f;      // kg m^2 per step^2: kinetic (a step's move) plus potential
        for (var i = 0; i < count; i++)
        {
            var v = (r.Pos[i] - r.Prev[i]) * keep;
            var l = v.Length();
            if (l > maxMove) v *= maxMove / l;
            energyBefore += (0.5f * v.LengthSquared() + g * r.Pos[i].Y) / w[i];
            r.Prev[i] = r.Pos[i];
            r.Pos[i] += v + fall;
        }

        var scale = r.Scale;
        RagRotations rot = default;
        var links = rig.Links;
        var joints = rig.Joints;
        var pairs = s.SelfCollision ? rig.Pairs : [];
        // The limits and self collision first (it's soft: every other iteration), the bones last
        // (what each iteration ends on).
        for (var it = 0; it < s.Iterations; it++)
        {
            Rotations(rig, r, ref rot);
            for (var k = 0; k < joints.Length; k++)
                SolveJoint(ref r, rig, joints[k], rot, s);
            if ((it & 1) == 1 || it == 0)
                for (var k = 0; k < pairs.Length; k++)
                    SolvePair(ref r, rig, pairs[k].A, pairs[k].B, s.PairStiffness);
            for (var k = 0; k < links.Length; k++)
            {
                ref readonly var link = ref links[k];
                SolveDistance(ref r.Pos[link.A], ref r.Pos[link.B], w[link.A], w[link.B], link.Min * scale, link.Max * scale);
            }
            // Last step's contacts as planes the solve keeps to: limits and bones that can't be
            // met against a floor or wall then settle on what can, rather than pushing a part into
            // the surface every step (the sweep after puts it back) and turning that fight into
            // speed that flings the body.
            if (contacts != 0)
                ContactPlanes(ref r, count, contacts, load);
        }

        Collide(ref r, rig, h, s, world, touched, load);
        if (s.CarryTwist)
            CarryTwist(ref r, rig, before, s.TwistStiffness);

        // On the ground the body's parts lose their speed relative to the whole, as much as the
        // share of its mass touching something (a body lying against a floor or wall, its limits
        // and contacts fighting each step, would otherwise pump itself into cartwheels and flick
        // its head off walls; a body standing on its feet keeps nearly all of a hit). After the
        // sweep, which runs from Prev: only the speeds change.
        if (r.ContactMask != 0 && s.GroundDamping > 0f)
        {
            var sum = Vector3.Zero;
            var mass = 0f;
            var touching = 0f;
            for (var i = 0; i < count; i++)
            {
                var m = 1f / w[i];
                sum += (r.Pos[i] - r.Prev[i]) * m;
                mass += m;
                if ((r.ContactMask & (1u << i)) != 0) touching += m;
            }
            var mean = sum / mass;
            var keepPart = 1f - s.GroundDamping * touching / mass;
            for (var i = 0; i < count; i++)
                r.Prev[i] = r.Pos[i] - (mean + (r.Pos[i] - r.Prev[i] - mean) * keepPart);
        }

        if (s.EnergyGuard)
            KeepEnergy(ref r, rig, g, energyBefore);

        // Sleep: the body's speed (mass-weighted RMS) slow, no part fast, and it lies on something.
        var still = s.SleepSpeed * h;
        var part = s.SleepPartSpeed * h;
        var energy = 0f;
        var total = 0f;
        var fastest = 0f;
        for (var i = 0; i < count; i++)
        {
            var d2 = (r.Pos[i] - r.Prev[i]).LengthSquared();
            var m = 1f / w[i];
            energy += m * d2;
            total += m;
            fastest = MathF.Max(fastest, d2);
        }
        var quiet = r.ContactMask != 0 && energy <= still * still * total && fastest <= part * part;
        r.StillSteps = quiet ? r.StillSteps + 1 : 0;
        if (r.StillSteps >= s.SleepSteps)
        {
            r.Sleeping = true;
            r.SleepClock = 0f;
            r.Prev = r.Pos;         // woken, it starts from rest
        }
    }

    // A step never gains energy: gravity and the surfaces only take it, and the constraint solve
    // can't make it (in theory). What it does gain (limits that can't be met against a floor
    // or wall lever the body off it, the fight growing step on step into a fling) comes off the
    // parts' speeds relative to the whole first, then off the whole's.
    private static void KeepEnergy(ref Ragdoll r, RagdollRig rig, float g, float before)
    {
        var count = rig.PointCount;
        var w = rig.InverseMass;
        var after = 0f;
        var mass = 0f;
        var momentum = Vector3.Zero;
        for (var i = 0; i < count; i++)
        {
            var m = 1f / w[i];
            var d = r.Pos[i] - r.Prev[i];
            after += (0.5f * d.LengthSquared() + g * r.Pos[i].Y) * m;
            mass += m;
            momentum += d * m;
        }
        var excess = after - before;
        if (excess <= 0f)
            return;
        var mean = momentum / mass;
        var whole = 0.5f * mass * mean.LengthSquared();
        var relative = 0f;
        for (var i = 0; i < count; i++)
            relative += 0.5f * (r.Pos[i] - r.Prev[i] - mean).LengthSquared() / w[i];
        var keepRelative = relative > excess ? MathF.Sqrt((relative - excess) / relative) : 0f;
        excess = MathF.Max(0f, excess - relative);
        var keepWhole = whole > excess ? MathF.Sqrt((whole - excess) / whole) : 0f;
        for (var i = 0; i < count; i++)
            r.Prev[i] = r.Pos[i] - (mean * keepWhole + (r.Pos[i] - r.Prev[i] - mean) * keepRelative);
    }

    // Awake again (its support gone, a push): it steps from the next Advance.
    public static void Wake(ref Ragdoll r)
    {
        if (r.Sleeping)
            r.Wakes++;
        r.Sleeping = false;
        r.StillSteps = 0;
        r.SleepClock = 0f;
        r.Accum = 0f;
    }

    // Is every part it lay on still there? (A probe ContactSkin deep from each contact.)
    public static bool Supported(in Ragdoll r, RagdollRig rig, in RagdollSettings s, in RagdollCollision world)
    {
        if (world.Sweep == null || r.ContactMask == 0)
            return true;
        if (world.Gather != null)
        {
            Bounds(r, rig, out var min, out var max);
            var pad = new Vector3(GatherMargin);
            world.Gather(world.User, min - pad, max + pad);
        }
        var skin = MathF.Max(s.ContactSkin, 1e-3f);
        for (var i = 0; i < rig.PointCount; i++)
        {
            if ((r.ContactMask & (1u << i)) == 0)
                continue;
            var p = r.Pos[i];
            world.Sweep(world.User, p, p - r.ContactNormal[i] * skin, Radius(rig, r, i), out var probe);
            if (!probe.Hit && !probe.StartSolid)
                return false;
        }
        return true;
    }

    // Each contact particle kept on its plane's side; load: how far the plane pushed it out this
    // step (its share of the push into the surface its friction works against).
    private static void ContactPlanes(ref Ragdoll r, int count, uint contacts, Span<float> load)
    {
        for (var i = 0; i < count; i++)
        {
            if ((contacts & (1u << i)) == 0)
                continue;
            var n = r.ContactNormal[i];
            var depth = Vector3.Dot(r.Pos[i] - r.ContactAt[i], n);
            if (depth < 0f)
            {
                r.Pos[i] -= n * depth;
                load[i] -= depth;
            }
        }
    }

    private static void SolveDistance(ref Vector3 a, ref Vector3 b, float wa, float wb, float min, float max)
    {
        var d = b - a;
        var len = d.Length();
        if (len < 1e-6f)
            return;
        var target = len < min ? min : len > max ? max : len;
        if (target == len)
            return;
        var k = (len - target) / (len * (wa + wb));
        a += d * (wa * k);
        b -= d * (wb * k);
    }

    // ------------------------------------------------------------------ state

    // Every particle where a pose has it: jointWorld (model space, one per mesh joint) times place
    // (model to world). Pos only: set Prev with SetVelocities, then CaptureTwist.
    public static void PlaceFromPose(ref Ragdoll r, RagdollRig rig, ReadOnlySpan<Matrix4x4> jointWorld, in Matrix4x4 place)
    {
        for (var i = 0; i < rig.PointCount; i++)
            r.Pos[i] = Vector3.Transform(Vector3.Transform(rig.PointLocal[i], jointWorld[rig.PointJoint[i]]), place);
    }

    // Each particle's velocity (m/s) as the Verlet state, for steps of stepSeconds.
    public static void SetVelocities(ref Ragdoll r, RagdollRig rig, ReadOnlySpan<Vector3> v, float stepSeconds)
    {
        for (var i = 0; i < rig.PointCount; i++)
            r.Prev[i] = r.Pos[i] - v[i] * stepSeconds;
    }

    // Each particle's velocity gains v (m/s; ImpulseAt, BlastAt), for steps of stepSeconds; it wakes.
    public static void AddVelocities(ref Ragdoll r, RagdollRig rig, ReadOnlySpan<Vector3> v, float stepSeconds)
    {
        for (var i = 0; i < rig.PointCount; i++)
            r.Prev[i] -= v[i] * stepSeconds;
        Wake(ref r);
    }

    // ------------------------------------------------------------------ rotations

    // An orthonormal frame (x along head -> tail, z across x and the given across) as a rotation.
    public static Quaternion FrameOf(in Vector3 head, in Vector3 tail, in Vector3 across)
    {
        var x = tail - head;
        if (!Normalize(ref x)) x = Vector3.UnitY;
        var z = Vector3.Cross(x, across);
        if (!Normalize(ref z))
        {
            z = Vector3.Cross(x, MathF.Abs(x.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
            Normalize(ref z);
        }
        var y = Vector3.Cross(z, x);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    // The shortest rotation taking unit a onto unit b.
    public static Quaternion FromTo(in Vector3 a, in Vector3 b)
    {
        var d = Vector3.Dot(a, b);
        if (d < -0.99999f)
        {
            var axis = Vector3.Cross(a, MathF.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            Normalize(ref axis);
            return new Quaternion(axis, 0f);
        }
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(a, b), 1f + d));
    }

    // Every body's rotation from the bind pose: a cluster's from its frame, a two-particle body's
    // its parent's swung onto its direction, then its twist from the capture (it has no twist of
    // its own to simulate, so it keeps the pose's). Parents first.
    public static void Rotations(RagdollRig rig, in Ragdoll r, ref RagRotations rot)
    {
        var bodies = rig.Bodies;
        foreach (var b in rig.Order)
        {
            ref readonly var body = ref bodies[b];
            if (body.AcrossA >= 0)
            {
                rot[b] = Quaternion.Normalize(FrameOf(r.Pos[body.Head], r.Pos[body.Tail], r.Pos[body.AcrossB] - r.Pos[body.AcrossA]) * body.RestFrameInverse);
                continue;
            }
            var swung = Swung(rig, b, r.Pos, rot);
            var twist = r.Twist[b];
            rot[b] = twist.W == 0f && twist.X == 0f && twist.Y == 0f && twist.Z == 0f ? swung : Quaternion.Normalize(swung * twist);
        }
    }

    // A two-particle body's twist about its bone has nothing in the particles to carry it, so it
    // is carried here: each step the body's rotation turns the shortest way from its old direction
    // to its new one (as a limb's does), and whatever that leaves about the bone relative to its
    // parent's swing is its twist, kept in its joint's twist range (none for a hinge's child: a
    // shin turns with its thigh). Without it a thigh's frame would be its pelvis's swung (no
    // twist of its own): swung far forward and out it reads twisted where the leg isn't, its knee
    // hinge fights the shin every step and the fight flings the legs.
    private static void CarryTwist(ref Ragdoll r, RagdollRig rig, in RagRotations before, float stiffness)
    {
        RagRotations now = default;
        var bodies = rig.Bodies;
        foreach (var b in rig.Order)
        {
            ref readonly var body = ref bodies[b];
            if (body.AcrossA >= 0)
            {
                now[b] = Quaternion.Normalize(FrameOf(r.Pos[body.Head], r.Pos[body.Tail], r.Pos[body.AcrossB] - r.Pos[body.AcrossA]) * body.RestFrameInverse);
                continue;
            }
            var swung = Swung(rig, b, r.Pos, now);
            var dir = r.Pos[body.Tail] - r.Pos[body.Head];
            if (!Normalize(ref dir))
            {
                now[b] = before[b];
                continue;
            }
            var old = Vector3.Transform(body.RestDir, before[b]);
            var carried = Quaternion.Normalize(FromTo(old, dir) * before[b]);
            var d = Quaternion.Conjugate(swung) * carried;
            var a = body.RestDir;
            var t = d.X * a.X + d.Y * a.Y + d.Z * a.Z;
            var angle = 2f * MathF.Atan2(t, d.W);
            angle = Wrap(angle);
            var clamped = ClampAngle(angle, rig.TwistMin[b], rig.TwistMax[b]);
            angle += (clamped - angle) * stiffness;
            var twist = Quaternion.CreateFromAxisAngle(a, angle);
            r.Twist[b] = twist;
            now[b] = Quaternion.Normalize(swung * twist);
        }
        r.Rot = now;
    }

    // A two-particle body's parent rotation swung onto its direction.
    private static Quaternion Swung(RagdollRig rig, int b, in RagPoints p, in RagRotations rot)
    {
        ref readonly var body = ref rig.Bodies[b];
        var parent = body.Parent >= 0 ? rot[body.Parent] : Quaternion.Identity;
        var dir = p[body.Tail] - p[body.Head];
        if (!Normalize(ref dir))
            return parent;
        return Quaternion.Normalize(FromTo(Vector3.Transform(body.RestDir, parent), dir) * parent);
    }

    // At the capture: each two-particle body's twist about its bone, from the pose (jointWorld,
    // model space, times place), so its frame starts where its bone is and its hinge and cone sit
    // where the pose has them.
    public static void CaptureTwist(ref Ragdoll r, RagdollRig rig, ReadOnlySpan<Matrix4x4> jointWorld, in Matrix4x4 place)
    {
        RagRotations rot = default;
        r.Twist = default;
        var bodies = rig.Bodies;
        foreach (var b in rig.Order)
        {
            ref readonly var body = ref bodies[b];
            if (body.AcrossA >= 0)
            {
                rot[b] = Quaternion.Normalize(FrameOf(r.Pos[body.Head], r.Pos[body.Tail], r.Pos[body.AcrossB] - r.Pos[body.AcrossA]) * body.RestFrameInverse);
                continue;
            }
            var swung = Swung(rig, b, r.Pos, rot);
            rot[b] = swung;
            if (!Matrix4x4.Decompose(jointWorld[rig.Def.Bodies[b].Bone] * place, out _, out var world, out _))
                continue;
            var actual = Quaternion.Normalize(world * Quaternion.Conjugate(rig.BoneBind[b]));
            var d = Quaternion.Conjugate(swung) * actual;
            var a = body.RestDir;
            var t = d.X * a.X + d.Y * a.Y + d.Z * a.Z;
            var twist = new Quaternion(a * t, d.W);
            if (twist.LengthSquared() < 1e-8f)
                continue;
            twist = Quaternion.Normalize(twist);
            r.Twist[b] = twist;
            rot[b] = Quaternion.Normalize(swung * twist);
        }
        r.Rot = rot;
    }

    // ------------------------------------------------------------------ joints

    private static void SolveJoint(ref Ragdoll r, RagdollRig rig, in RagJoint j, in RagRotations rot, in RagdollSettings s)
    {
        ref readonly var child = ref rig.Bodies[j.Child];
        if (j.Type == RagdollJointType.Ball && child.AcrossA >= 0)
            Twist(ref r, rig, j, rot, s.TwistStiffness);
        ref var pivot = ref r.Pos[child.Head];
        ref var tail = ref r.Pos[child.Tail];
        var d = tail - pivot;
        var len = d.Length();
        if (len < 1e-6f)
            return;
        var u = d / len;
        var parent = rot[j.Parent];
        Vector3 target;
        if (j.Type == RagdollJointType.Hinge)
        {
            var h = Vector3.Transform(j.HingeAxis, parent);
            var rest = Vector3.Transform(j.HingeRest, parent);
            var off = Vector3.Dot(u, h);
            var planar = u - h * off;
            var angle = planar.LengthSquared() > 1e-10f ? MathF.Atan2(Vector3.Dot(Vector3.Cross(rest, planar), h), Vector3.Dot(rest, planar)) : 0f;
            var lean = MathF.Asin(Math.Clamp(off, -1f, 1f));
            var slack = s.HingeSlackDegrees * (MathF.PI / 180f);
            var a = ClampAngle(angle, j.HingeMin, j.HingeMax);
            var l = Math.Clamp(lean, -slack, slack);
            if (a == angle && l == lean)
                return;
            var inPlane = rest * MathF.Cos(a) + Vector3.Cross(h, rest) * MathF.Sin(a);
            target = inPlane * MathF.Cos(l) + h * MathF.Sin(l);
        }
        else
        {
            var axis = Vector3.Transform(j.ConeAxis, parent);
            var c = Vector3.Dot(u, axis);
            if (c >= j.ConeCos)
                return;
            var perp = u - axis * c;
            if (!Normalize(ref perp))
            {
                perp = Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
                Normalize(ref perp);
            }
            target = axis * j.ConeCos + perp * j.ConeSin;
        }
        var fix = (pivot + target * len - tail) * s.JointStiffness;
        var wt = rig.InverseMass[child.Tail];
        var wp = rig.InverseMass[child.Head];
        var share = wt / (wt + wp);
        tail += fix * share;
        pivot -= fix * (1f - share);
    }

    // An angle (-pi..pi) kept in min..max, to the nearer limit around the circle: a knee folded
    // past its stop goes back to the stop, not across to the other end (which flings the shin).
    private static float ClampAngle(float angle, float min, float max)
    {
        if (angle >= min && angle <= max)
            return angle;
        var toMin = MathF.Abs(Wrap(angle - min));
        var toMax = MathF.Abs(Wrap(angle - max));
        return toMin < toMax ? min : max;
    }

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= MathF.Tau;
        while (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    // A cluster child's twist around its axis, relative to its parent, kept in range: its anchors
    // turned back around the axis.
    private static void Twist(ref Ragdoll r, RagdollRig rig, in RagJoint j, in RagRotations rot, float stiffness)
    {
        ref readonly var child = ref rig.Bodies[j.Child];
        var rel = Quaternion.Conjugate(rot[j.Parent]) * rot[j.Child];
        var a = child.RestDir;
        var t = rel.X * a.X + rel.Y * a.Y + rel.Z * a.Z;
        var angle = 2f * MathF.Atan2(t, rel.W);
        if (angle > MathF.PI) angle -= MathF.Tau;
        if (angle < -MathF.PI) angle += MathF.Tau;
        var clamped = ClampAngle(angle, j.TwistMin, j.TwistMax);
        if (clamped == angle)
            return;
        var pivot = r.Pos[child.Head];
        var axis = r.Pos[child.Tail] - pivot;
        if (!Normalize(ref axis))
            return;
        var turn = Quaternion.CreateFromAxisAngle(axis, (clamped - angle) * stiffness);
        if (child.AcrossA != child.Head) r.Pos[child.AcrossA] = pivot + Vector3.Transform(r.Pos[child.AcrossA] - pivot, turn);
        r.Pos[child.AcrossB] = pivot + Vector3.Transform(r.Pos[child.AcrossB] - pivot, turn);
    }

    // Two capsules kept apart.
    private static void SolvePair(ref Ragdoll r, RagdollRig rig, int a, int b, float stiffness)
    {
        ref readonly var ba = ref rig.Bodies[a];
        ref readonly var bb = ref rig.Bodies[b];
        var p0 = r.Pos[ba.Head];
        var p1 = r.Pos[ba.Tail];
        var q0 = r.Pos[bb.Head];
        var q1 = r.Pos[bb.Tail];
        var reach = (ba.Reach + bb.Reach) * r.Scale;
        if (Vector3.DistanceSquared(p0 + p1, q0 + q1) >= 4f * reach * reach)
            return;         // their bounding spheres apart
        ClosestOnSegments(p0, p1, q0, q1, out var s, out var t);
        var d = Vector3.Lerp(q0, q1, t) - Vector3.Lerp(p0, p1, s);
        var min = (ba.Radius + bb.Radius) * r.Scale;
        var l2 = d.LengthSquared();
        if (l2 >= min * min || l2 < 1e-12f)
            return;
        var l = MathF.Sqrt(l2);
        var n = d / l;
        var w = rig.InverseMass;
        var wa0 = w[ba.Head] * (1f - s);
        var wa1 = w[ba.Tail] * s;
        var wb0 = w[bb.Head] * (1f - t);
        var wb1 = w[bb.Tail] * t;
        var total = wa0 * (1f - s) + wa1 * s + wb0 * (1f - t) + wb1 * t;
        if (total < 1e-8f)
            return;
        var lambda = (min - l) * stiffness / total;
        r.Pos[ba.Head] -= n * (lambda * wa0);
        r.Pos[ba.Tail] -= n * (lambda * wa1);
        r.Pos[bb.Head] += n * (lambda * wb0);
        r.Pos[bb.Tail] += n * (lambda * wb1);
    }

    public static float SegmentDistance(in Vector3 p0, in Vector3 p1, in Vector3 q0, in Vector3 q1)
    {
        ClosestOnSegments(p0, p1, q0, q1, out var s, out var t);
        return Vector3.Distance(Vector3.Lerp(p0, p1, s), Vector3.Lerp(q0, q1, t));
    }

    private static void ClosestOnSegments(in Vector3 p0, in Vector3 p1, in Vector3 q0, in Vector3 q1, out float s, out float t)
    {
        var d1 = p1 - p0;
        var d2 = q1 - q0;
        var r = p0 - q0;
        var a = d1.LengthSquared();
        var e = d2.LengthSquared();
        var f = Vector3.Dot(d2, r);
        if (a < 1e-10f && e < 1e-10f) { s = t = 0f; return; }
        if (a < 1e-10f) { s = 0f; t = Math.Clamp(f / e, 0f, 1f); return; }
        var c = Vector3.Dot(d1, r);
        if (e < 1e-10f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); return; }
        var b = Vector3.Dot(d1, d2);
        var denom = a * e - b * b;
        s = denom > 1e-10f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
        t = (b * s + f) / e;
        if (t < 0f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
        else if (t > 1f) { t = 1f; s = Math.Clamp((b - c) / a, 0f, 1f); }
    }

    // ------------------------------------------------------------------ pushes

    // An impulse j (N s) at a world point: spread over the spread (1..4; RagdollSettings.
    // SpreadPoints) nearest particles, weighted by inverse squared distance, each gaining j w / m.
    // v: velocities, m/s, added to.
    public static void ImpulseAt(RagdollRig rig, in RagPoints pos, float scale, in Vector3 point, in Vector3 j, Span<Vector3> v, int spread = 3)
    {
        const int Most = 4;
        Span<int> best = stackalloc int[Most];
        Span<float> bestD = stackalloc float[Most];
        var n = Math.Clamp(spread, 1, Most);
        for (var k = 0; k < n; k++) { best[k] = -1; bestD[k] = float.MaxValue; }
        for (var i = 0; i < rig.PointCount; i++)
        {
            var d = Vector3.DistanceSquared(pos[i], point);
            for (var k = 0; k < n; k++)
            {
                if (d >= bestD[k]) continue;
                for (var m = n - 1; m > k; m--) { best[m] = best[m - 1]; bestD[m] = bestD[m - 1]; }
                best[k] = i;
                bestD[k] = d;
                break;
            }
        }
        var floor = 0.02f * scale * rig.Height;     // a hit right on a particle doesn't give it all
        floor *= floor;
        var sum = 0f;
        Span<float> weight = stackalloc float[Most];
        for (var k = 0; k < n; k++)
        {
            weight[k] = best[k] >= 0 ? 1f / (bestD[k] + floor) : 0f;
            sum += weight[k];
        }
        if (sum <= 0f)
            return;
        for (var k = 0; k < n; k++)
            if (best[k] >= 0)
                v[best[k]] += j * (weight[k] / sum * rig.InverseMass[best[k]]);
    }

    // A blast of impulse j (N s, the whole body's at its centre): every particle gets its share
    // by its cross-section (radius squared), along its direction from the centre, falling off
    // linearly to nothing at reach (m). v: velocities, m/s, added to.
    public static void BlastAt(RagdollRig rig, in RagPoints pos, in Vector3 centre, float reach, float j, Span<Vector3> v)
    {
        var area = 0f;
        for (var i = 0; i < rig.PointCount; i++) area += rig.PointRadius[i] * rig.PointRadius[i];
        if (area <= 0f || reach <= 0f)
            return;
        for (var i = 0; i < rig.PointCount; i++)
        {
            var d = pos[i] - centre;
            var dist = d.Length();
            var f = 1f - dist / reach;
            if (f <= 0f)
                continue;
            var dir = dist > 1e-4f ? d / dist : Vector3.UnitY;
            v[i] += dir * (j * f * (rig.PointRadius[i] * rig.PointRadius[i] / area) * rig.InverseMass[i]);
        }
    }

    // ------------------------------------------------------------------ the world

    // Each point swept from where it was (Prev) to where it is now; what it hits stops it, it
    // slides along the rest of the way less friction, and its velocity loses the push into the
    // surface (a bounce, on a hard hit) and some of its slide. A point that touched something
    // last step and isn't swept into it (resting on it, sliding along it: a sweep stops short of
    // a surface and never hits one it moves along) touches it still while it is within
    // ContactSkin: before, such a point lost its contact every other step, and with it its
    // contact plane and its friction, so a lying body never stopped creeping. Friction works
    // against the whole push into the surface: the sweep's and the contact plane's (`load`; a
    // resting point's sweep pushes nothing, its plane holds it up).
    private static void Collide(ref Ragdoll r, RagdollRig rig, float h, in RagdollSettings s, in RagdollCollision world, uint touched, ReadOnlySpan<float> load)
    {
        r.Contacts = 0;
        r.ContactMask = 0;
        if (world.Sweep == null)
            return;
        var stopSlide = s.StaticSlide * h;
        var bounce = s.BounceSpeed * h;
        for (var i = 0; i < rig.PointCount; i++)
        {
            var bit = 1u << i;
            var from = r.Prev[i];
            var to = r.Pos[i];
            var move = to - from;
            var radius = Radius(rig, r, i);
            var tr = default(RagdollHit);
            if (move.LengthSquared() >= 1e-12f)
            {
                world.Sweep(world.User, from, to, radius, out tr);
                if (tr.StartSolid)
                    continue;            // started inside something: free until it is out (the links pull it)
            }
            var held = false;
            if (!tr.Hit)
            {
                if ((touched & bit) == 0 || s.ContactSkin <= 0f)
                    continue;
                // Still on it: within a skin of it (a probe, not last step's plane: a surface
                // that has gone, a door or a dropped floor, lets it go at once).
                world.Sweep(world.User, to, to - r.ContactNormal[i] * s.ContactSkin, radius, out tr);
                if (tr.StartSolid || !tr.Hit)
                    continue;
                held = true;
            }
            r.Contacts++;
            r.ContactMask |= bit;
            var n = tr.Normal;
            r.ContactAt[i] = tr.EndPos;
            r.ContactNormal[i] = n;
            var into = Vector3.Dot(move, n);
            var push = MathF.Max(0f, -into) + load[i];
            var at = held ? to : tr.EndPos;

            // Slide the rest of the way along the surface, less friction.
            if (!held)
            {
                var rest = to - at;
                rest -= n * Vector3.Dot(rest, n);
                var restLength = rest.Length();
                if (restLength > 1e-5f)
                {
                    rest *= MathF.Max(0f, 1f - s.Friction * push / restLength);
                    if (rest.LengthSquared() > 1e-10f)
                    {
                        world.Sweep(world.User, at, at + rest, radius, out var slide);
                        if (!slide.StartSolid)
                            at = slide.EndPos;
                    }
                }
            }

            r.Pos[i] = at;

            // The velocity the next step starts with: what it really moved along the surface
            // (a point held still by the surface and a limit keeps no velocity), less friction;
            // into the surface: a hard hit bounces a little, a soft one stops, a held point keeps
            // falling toward its surface.
            var moved = at - from;
            var tangent = moved - n * Vector3.Dot(moved, n);
            var tl = tangent.Length();
            tangent *= tl > 1e-6f ? MathF.Max(0f, 1f - s.Friction * push / tl) : 0f;
            if (tangent.LengthSquared() < stopSlide * stopSlide)
                tangent = Vector3.Zero;
            var normal = held || into >= 0f ? n * into : into < -bounce ? n * (-into * s.Restitution) : Vector3.Zero;
            r.Prev[i] = at - (tangent + normal);
        }
    }

    // Where a point may start: swept from a point known to be clear (the body's centre) out to
    // it, stopping short of what is in the way.
    public static Vector3 Clear(in RagdollCollision world, in Vector3 from, in Vector3 to, float radius)
    {
        if (world.Sweep == null)
            return to;
        world.Sweep(world.User, from, to, radius, out var tr);
        if (tr.StartSolid)
            return to;
        return tr.Hit ? tr.EndPos : to;
    }

    // ------------------------------------------------------------------ the skin

    // A body's frame (its rotation, its head as the origin): what its joints follow.
    public static Matrix4x4 Frame(RagdollRig rig, int body, in RagPoints p, in RagRotations rot)
    {
        var m = Matrix4x4.CreateFromQuaternion(rot[body]);
        m.Translation = p[rig.Bodies[body].Head];
        return m;
    }

    // The inverse of a Frame (rotation and translation only).
    public static Matrix4x4 InverseFrame(in Matrix4x4 f)
    {
        var t = new Vector3(f.M41, f.M42, f.M43);
        var x = new Vector3(f.M11, f.M12, f.M13);
        var y = new Vector3(f.M21, f.M22, f.M23);
        var z = new Vector3(f.M31, f.M32, f.M33);
        return new Matrix4x4(
            x.X, y.X, z.X, 0f,
            x.Y, y.Y, z.Y, 0f,
            x.Z, y.Z, z.Z, 0f,
            -Vector3.Dot(t, x), -Vector3.Dot(t, y), -Vector3.Dot(t, z), 1f);
    }

    private static bool Normalize(ref Vector3 v)
    {
        var l = v.Length();
        if (l < 1e-6f)
            return false;
        v /= l;
        return true;
    }
}
