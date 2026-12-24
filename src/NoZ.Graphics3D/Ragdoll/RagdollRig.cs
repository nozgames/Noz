//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A ragdoll run from a definition rather than from hardcoded bones:
//
//    RagdollData   (RagdollData.cs) what a mesh says about its ragdoll, in bind space and bone
//                  frames: bodies (capsules along their bones: bone, parent body, offset, length,
//                  radii, mass in kg), each body's joint to its parent (ball = swing cone around
//                  an axis + twist range, or hinge = an axis + an angle range), and per bone the
//                  body it follows. RagdollData.ForMesh: the mesh's own (SkinnedMesh.Ragdoll),
//                  else RagdollData.FromMixamo for a Mixamo rig without one.
//    RagdollRig    built from a def at load (allocates): the solver's particles and constraints.
//    Ragdoll       one body's state, a plain struct stepped without allocating.
//    RagdollSim    the solver (RagdollSim.cs); renderer-independent, collision through callbacks.
//
//  The solver is position-based (Verlet) particles, not rigid bodies. A body's capsule runs from
//  a particle at its head (the bone's origin) to one at its tail (the child body's head where the
//  child continues the chain, else a particle of its own); a child body whose head is off its
//  parent's axis (shoulders on the chest, hips on the pelvis) is an anchor: its head is held
//  rigidly to the parent's particles, so the parent is a cluster with a full frame. The pieces:
//
//    - masses: each body's kg spread evenly over its particles (head, tail, anchors), so a heavy
//      pelvis and chest carry the body and a hand or the head top is light;
//    - links: each body's particles at their rest distances (its bone, its cluster);
//    - joints: a body's rotation is its cluster's frame, or (a two-particle body) its parent's
//      rotation swung onto its current direction, times its twist about its bone: the pose's
//      at the capture, then carried step to step the way a limb turns (its rotation turned the
//      shortest way from its old direction to its new one) and kept in its joint's twist range
//      (RagdollSettings.CarryTwist; a capsule of two particles has no twist of its own to simulate).
//      A ball keeps the child's axis within its cone (the cone's centre in the parent's rotated
//      frame) and, for a cluster child, its twist within range; a hinge keeps the child's axis
//      within its angle range around the axis (and within HingeSlackDegrees of its plane);
//    - self collision: capsules of bodies that aren't parent and child and don't touch at rest
//      are kept apart (the arms out of the torso, the legs out of each other);
//    - the world (RagdollCollision): each particle (its radius) swept from where it was to where
//      it goes, sliding the rest of the way less Coulomb friction; the last step's contacts are
//      also planes the constraint solve keeps to, and the parts lose speed relative to the whole
//      as much as the share of mass touching something (GroundDamping): limits that can't be met
//      against a floor or wall otherwise fight the sweep every step and that fight becomes speed
//      (cartwheels, legs climbing walls). A part resting on a surface keeps touching it (its
//      plane, its friction) while the surface is within ContactSkin: a sweep along a surface
//      never hits it. A step never gains energy (EnergyGuard): what the solve adds, limits
//      levering the body off a floor or wall, comes off the parts' speeds;
//    - sleep: the body sleeps once its mass-weighted speed is under SleepSpeed (and no part over
//      SleepPartSpeed) while touching something for SleepSteps; asleep it costs nothing but a
//      probe of its contacts every SupportCheckSeconds, and wakes when one is gone or on Wake
//      (AddVelocities wakes it).
//
//  The skin: every joint follows its body (RagdollData.BoneBody, RagdollRig.JointBody). Capture
//  each joint's world transform relative to its body's frame (RagdollSim.Frame, InverseFrame) when
//  the ragdoll takes over from a pose, then draw it as that offset times the body's frame.
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

[InlineArray(RagdollRig.MaxPoints)]
public struct RagPoints { private Vector3 _e; }

[InlineArray(RagdollRig.MaxBodies)]
public struct RagRotations { private Quaternion _e; }

// A distance range between two particles, in mesh units (times the body's scale when used).
public struct RagLink
{
    public byte A, B;
    public float Min, Max;
}

public struct RagBody
{
    public int Head, Tail;          // particles
    public int AcrossA, AcrossB;    // a cluster's frame across: AcrossB - AcrossA (-1: a two-particle body)
    public int Parent;              // body, -1 root
    public Vector3 RestDir;         // unit, bind space: head -> tail
    public Quaternion RestFrameInverse;     // a cluster's frame at rest, inverted
    public float Radius;            // mesh units
    public float Reach;             // mesh units: half its length plus its radius (a bounding sphere about its middle)
    public float Mass;              // kg (change it, then RecomputeMasses)
}

public struct RagJoint
{
    public int Parent, Child;
    public RagdollJointType Type;
    public Vector3 ConeAxis;        // bind space, unit (the parent's rotation carries it)
    public float ConeCos, ConeSin;
    public float TwistMin, TwistMax;    // radians
    public Vector3 HingeAxis;       // bind space, unit
    public Vector3 HingeRest;       // bind space: the child's rest direction off the axis, unit
    public float HingeMin, HingeMax;    // radians
}

public struct RagPair
{
    public byte A, B;               // bodies kept apart
}

// One ragdoll's state (Verlet: the velocity is Pos - Prev, per step).
public struct Ragdoll
{
    public RagPoints Pos;
    public RagPoints Prev;
    public RagRotations Rot;        // every body's rotation at the end of the last step (CarryTwist's start; W 0: not yet)
    public RagRotations Twist;      // per two-particle body: its twist about its bone (from the capture, then carried; zero: none)
    public float Scale;             // world m per mesh unit
    public float Accum;             // s of simulation owed
    public int StillSteps;
    public int Steps;
    public int Contacts;            // the last step's
    public uint ContactMask;        // the particles that touched something last step
    public RagPoints ContactAt;     // where each of them touched (its centre)
    public RagPoints ContactNormal; // the surface's normal there
    public bool Sleeping;
    public float SleepClock;        // s asleep since its support was last probed
    public int Wakes;               // times woken (an impulse, its support gone)
}

public sealed class RagdollRig
{
    public const int MaxPoints = 32;
    public const int MaxBodies = 24;

    public SkinnedMesh? Mesh;           // the skinned mesh it was built on (null: ForProp's, on a joint of its own)
    public RagdollData Def = null!;
    public int JointCount;              // the skeleton's joints (ForProp's: 1)
    // ForProp's one joint: its frame in the prop's model space (Y along the prop's longest extent).
    // Everything of the prop (a static mesh, or every joint of a skinned one) follows its body.
    public Matrix4x4 StaticBind = Matrix4x4.Identity;
    public string Name = "";
    public string[] BodyNames = [];     // the bones' names, any "prefix:" dropped
    public Quaternion[] BoneBind = [];  // per body: its bone's bind rotation (the capture's twist)
    public int PointCount;
    public int BodyCount;
    public int[] PointJoint = [];       // the mesh joint each particle rides at the capture
    public Vector3[] PointLocal = [];   // in its joint's frame (bind space)
    public Vector3[] RestPoint = [];    // mesh space, the bind pose
    public float[] PointRadius = [];    // mesh units
    public float[] InverseMass = [];    // per particle, 1/kg
    public RagBody[] Bodies = [];
    public int[] Order = [];            // body indices, parents first
    public RagJoint[] Joints = [];
    public RagLink[] Links = [];
    public RagPair[] Pairs = [];
    public int[] JointBody = [];        // per mesh joint: the body it follows
    public float[] TwistMin = [], TwistMax = [];    // per two-particle body: its twist about its bone, relative to its parent's swing (radians)
    public int RootBody;
    public int TopPoint, BottomPoint;   // the highest and lowest particles at rest
    public float Height;                // mesh units, feet to the head top

    // The mesh's own ragdoll, else the built-in Mixamo default (RagdollData.ForMesh); null: none.
    public static RagdollRig? Build(SkinnedMesh mesh) => RagdollData.ForMesh(mesh) is { } def ? Build(mesh, def) : null;

    public static RagdollRig? Build(SkinnedMesh mesh, RagdollData def) =>
        Build(mesh.Name + (mesh.Ragdoll == def ? "" : " (default)"), mesh.JointNames, mesh.InverseBindMatrices, mesh.BoundsMax.Y - mesh.BoundsMin.Y, def, mesh);

    // The rig of a def on any skeleton (joint names and inverse binds; height: mesh units, the
    // body's feet to its top, or a prop's longest extent). mesh: the skinned mesh it is of, if any.
    public static RagdollRig? Build(string name, string[] jointNames, Matrix4x4[] inverseBind, float height, RagdollData def, SkinnedMesh? mesh = null)
        => BuildCore(name, jointNames, inverseBind, height, def, mesh, []);

    private static RagdollRig? BuildCore(string name, string[] jointNames, Matrix4x4[] inverseBind, float height, RagdollData def, SkinnedMesh? mesh, ReadOnlySpan<Vector3> contacts)
    {
        var bodies = def.Bodies;
        var n = bodies.Length;
        var jointCount = inverseBind.Length;
        if (n == 0 || n > MaxBodies || def.BoneBody.Length != jointCount || jointNames.Length != jointCount)
        {
            Log.Info($"Ragdoll '{name}': {n} bodies (1..{MaxBodies}); no ragdoll");
            return null;
        }
        var rig = new RagdollRig { Mesh = mesh, Def = def, Name = name, BodyCount = n, JointCount = jointCount };
        rig.JointBody = new int[jointCount];
        for (var j = 0; j < jointCount; j++)
            rig.JointBody[j] = def.BoneBody[j] >= 0 ? def.BoneBody[j] : 0;
        rig.BodyNames = new string[n];
        rig.BoneBind = new Quaternion[n];
        for (var b = 0; b < n; b++)
        {
            var bone = jointNames[bodies[b].Bone];
            rig.BodyNames[b] = bone[(bone.LastIndexOf(':') + 1)..];
        }
        rig.Height = height;
        var bind = new Matrix4x4[jointCount];
        for (var j = 0; j < jointCount; j++)
            Matrix4x4.Invert(inverseBind[j], out bind[j]);
        Vector3 BindDir(int bone, Vector3 local)
        {
            var v = Vector3.TransformNormal(local, bind[bone]);
            return v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitY;
        }

        // Parents first.
        var order = new List<int>();
        var placed = new bool[n];
        for (var pass = 0; pass < n && order.Count < n; pass++)
            for (var b = 0; b < n; b++)
                if (!placed[b] && (bodies[b].Parent < 0 || placed[bodies[b].Parent]))
                {
                    placed[b] = true;
                    order.Add(b);
                }
        var roots = 0;
        for (var b = 0; b < n; b++) if (bodies[b].Parent < 0) roots++;
        if (order.Count < n || roots != 1)
        {
            Log.Info($"Ragdoll '{name}': bodies don't form one tree; no ragdoll");
            return null;
        }
        rig.Order = order.ToArray();
        rig.RootBody = order[0];

        // Particles: every body's head, then the tails no child continues from.
        var points = new List<Vector3>();
        var pointJoint = new List<int>();
        var pointRadius = new List<float>();
        var rb = new RagBody[n];
        for (var b = 0; b < n; b++)
        {
            rb[b].Head = points.Count;
            rb[b].Parent = bodies[b].Parent;
            rb[b].Radius = MathF.Max(bodies[b].Radius, bodies[b].EndRadius);
            rb[b].Mass = MathF.Max(bodies[b].Mass, 0.05f);
            rb[b].AcrossA = rb[b].AcrossB = -1;
            points.Add(bodies[b].RestStart);
            pointJoint.Add(bodies[b].Bone);
            pointRadius.Add(bodies[b].Radius);
            Matrix4x4.Decompose(bind[bodies[b].Bone], out _, out rig.BoneBind[b], out _);
        }
        // A tail continues into a child's head within 2% of the height, or inside the tail's own
        // end cap (its end radius): a spine that bends back between two bones (the figure's: its
        // chest capsule runs along Spine1 and ends 2.6 cm in front of the neck, inside its 6.4 cm
        // cap) is still one chain, not a chest end loose beside the neck.
        var tolerance = rig.Height * 0.02f;
        for (var b = 0; b < n; b++)
        {
            var tail = bodies[b].RestEnd;
            rb[b].Tail = -1;
            var best = MathF.Max(tolerance, bodies[b].EndRadius);
            for (var c = 0; c < n; c++)
            {
                if (bodies[c].Parent != b) continue;
                var d = Vector3.Distance(points[rb[c].Head], tail);
                if (d <= best)
                {
                    best = d;
                    rb[b].Tail = rb[c].Head;
                }
            }
            if (rb[b].Tail < 0)
            {
                rb[b].Tail = points.Count;
                points.Add(tail);
                pointJoint.Add(bodies[b].Bone);
                pointRadius.Add(bodies[b].EndRadius);
            }
        }
        // Optional off-axis contacts of a single rigid prop. They form one
        // cluster with the centre line, so ground contact can roll the prop.
        foreach (var point in contacts)
        {
            points.Add(point);
            pointJoint.Add(0);
            pointRadius.Add(bodies[0].Radius);
        }
        if (points.Count > MaxPoints)
        {
            Log.Info($"Ragdoll '{name}': {points.Count} particles (max {MaxPoints}); no ragdoll");
            return null;
        }
        rig.PointCount = points.Count;
        rig.RestPoint = points.ToArray();
        rig.PointJoint = pointJoint.ToArray();
        rig.PointRadius = pointRadius.ToArray();
        rig.PointLocal = new Vector3[rig.PointCount];
        for (var i = 0; i < rig.PointCount; i++)
            rig.PointLocal[i] = Vector3.Transform(rig.RestPoint[i], inverseBind[rig.PointJoint[i]]);

        // Each body's particles: head, tail, the anchors (children whose head is off its tail).
        var members = new List<int>[n];
        for (var b = 0; b < n; b++)
            members[b] = [rb[b].Head, rb[b].Tail];
        for (var c = 0; c < n; c++)
        {
            var p = bodies[c].Parent;
            if (p >= 0 && rb[p].Tail != rb[c].Head)
                members[p].Add(rb[c].Head);
        }
        for (var i = points.Count - contacts.Length; i < points.Count; i++)
            members[0].Add(i);
        var links = new List<RagLink>();
        for (var b = 0; b < n; b++)
        {
            var m = members[b];
            for (var i = 0; i < m.Count; i++)
                for (var k = i + 1; k < m.Count; k++)
                {
                    var l = Vector3.Distance(rig.RestPoint[m[i]], rig.RestPoint[m[k]]);
                    links.Add(new RagLink { A = (byte)m[i], B = (byte)m[k], Min = l, Max = l });
                }
            var dir = rig.RestPoint[rb[b].Tail] - rig.RestPoint[rb[b].Head];
            rb[b].Reach = dir.Length() * 0.5f + rb[b].Radius;
            rb[b].RestDir = dir.LengthSquared() > 1e-12f ? Vector3.Normalize(dir) : Vector3.UnitY;
            if (m.Count >= 4) { rb[b].AcrossA = m[2]; rb[b].AcrossB = m[3]; }
            else if (m.Count == 3) { rb[b].AcrossA = rb[b].Head; rb[b].AcrossB = m[2]; }
            if (rb[b].AcrossA >= 0)
                rb[b].RestFrameInverse = Quaternion.Conjugate(RagdollSim.FrameOf(rig.RestPoint[rb[b].Head], rig.RestPoint[rb[b].Tail],
                    rig.RestPoint[rb[b].AcrossB] - rig.RestPoint[rb[b].AcrossA]));
        }
        rig.Links = links.ToArray();
        rig.Bodies = rb;
        rig.RecomputeMasses();

        // Joints in bind space.
        var joints = new List<RagJoint>();
        for (var c = 0; c < n; c++)
        {
            ref readonly var jd = ref def.Joints[c];
            var parent = bodies[c].Parent;
            if (parent < 0 || jd.Type == RagdollJointType.None)
                continue;
            var bone = bodies[c].Bone;
            var restDir = rb[c].RestDir;
            var j = new RagJoint { Parent = parent, Child = c, Type = jd.Type };
            if (jd.Type == RagdollJointType.Ball)
            {
                j.ConeAxis = BindDir(bone, jd.Axis);
                var swing = MathF.Min(jd.SwingAngle, MathF.PI);
                j.ConeCos = MathF.Cos(swing);
                j.ConeSin = MathF.Sin(swing);
                j.TwistMin = jd.MinAngle;
                j.TwistMax = jd.MaxAngle;
                if (swing >= MathF.PI - 1e-3f && j.TwistMin <= -MathF.PI && j.TwistMax >= MathF.PI)
                    continue;           // free
            }
            else
            {
                var h = BindDir(bone, jd.Axis);
                var r = restDir - h * Vector3.Dot(restDir, h);
                if (r.LengthSquared() < 1e-6f)
                    continue;           // an axis along the bone: no hinge
                j.HingeAxis = h;
                j.HingeRest = Vector3.Normalize(r);
                j.HingeMin = jd.MinAngle;
                j.HingeMax = jd.MaxAngle;
            }
            joints.Add(j);
        }
        rig.Joints = joints.ToArray();
        rig.TwistMin = new float[n];
        rig.TwistMax = new float[n];
        for (var b = 0; b < n; b++)
        {
            rig.TwistMin[b] = -MathF.PI;
            rig.TwistMax[b] = MathF.PI;
        }
        foreach (var j in rig.Joints)
        {
            rig.TwistMin[j.Child] = j.Type == RagdollJointType.Hinge ? 0f : j.TwistMin;
            rig.TwistMax[j.Child] = j.Type == RagdollJointType.Hinge ? 0f : j.TwistMax;
        }

        // Self collision: bodies not parent and child, sharing no particle, apart at rest.
        var pairs = new List<RagPair>();
        for (var a = 0; a < n; a++)
            for (var b = a + 1; b < n; b++)
            {
                if (rb[a].Parent == b || rb[b].Parent == a) continue;
                if (rb[a].Head == rb[b].Head || rb[a].Head == rb[b].Tail || rb[a].Tail == rb[b].Head || rb[a].Tail == rb[b].Tail) continue;
                var d = RagdollSim.SegmentDistance(rig.RestPoint[rb[a].Head], rig.RestPoint[rb[a].Tail], rig.RestPoint[rb[b].Head], rig.RestPoint[rb[b].Tail]);
                if (d < rb[a].Radius + rb[b].Radius) continue;
                pairs.Add(new RagPair { A = (byte)a, B = (byte)b });
            }
        rig.Pairs = pairs.ToArray();

        for (var i = 1; i < rig.PointCount; i++)
        {
            if (rig.RestPoint[i].Y > rig.RestPoint[rig.TopPoint].Y) rig.TopPoint = i;
            if (rig.RestPoint[i].Y < rig.RestPoint[rig.BottomPoint].Y) rig.BottomPoint = i;
        }
        return rig;
    }

    // A rigid prop aligned with local Y. The first two extra contacts define
    // its transverse axis. All contact positions are in the prop's own space.
    public static RagdollRig? ForRigidProp(string name, float bottom, float top, float radius, float mass,
        ReadOnlySpan<Vector3> contacts)
    {
        if (contacts.Length < 2 || contacts.Length > MaxPoints - 2 || top <= bottom ||
            radius <= 0 || mass <= 0 ||
            Vector3.Cross(contacts[1] - contacts[0], Vector3.UnitY).LengthSquared() < 1e-8f)
            return null;
        var body = new RagdollBody
        {
            Offset = new Vector3(0, bottom, 0), Length = top - bottom,
            Radius = radius, EndRadius = radius, Mass = mass
        };
        Matrix4x4[] inverse = [Matrix4x4.Identity];
        var def = new RagdollData([body], [default], [-1], inverse);
        return BuildCore(name, ["prop"], inverse, top - bottom + 2 * radius, def, null, contacts);
    }

    // A prop's ragdoll when its mesh has none of its own (a staff, a spear, a keg; RagdollData
    // when it has): one capsule along the longest extent of its points (its vertices in its own
    // model space, the bind pose), on a joint of its own (StaticBind: the capsule runs along its
    // Y from Offset), the radius at each end the widest of the points in the end's fifth, and
    // PropKgPerMeter a meter of it. Its user captures the prop's frames (a static mesh's, or each
    // joint of a skinned one) relative to the one body and draws them on it. Load time
    // (allocates); null without points.
    public const float PropKgPerMeter = 1.2f;
    public const float PropMinRadius = 0.01f;

    public static RagdollRig? ForProp(string name, ReadOnlySpan<Vector3> points, float kgPerMeter = PropKgPerMeter)
    {
        if (points.Length == 0) return null;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var size = max - min;
        // Y along the longest extent: the rotation taking Y there (a right-handed frame).
        var frame = size.Y >= size.X && size.Y >= size.Z ? Matrix4x4.Identity
            : size.X >= size.Z ? new Matrix4x4(0f, -1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f)
            : new Matrix4x4(1f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, -1f, 0f, 0f, 0f, 0f, 0f, 1f);
        var centre = (min + max) * 0.5f;
        frame.Translation = centre;
        Matrix4x4.Invert(frame, out var inverse);
        var low = float.MaxValue;
        var high = float.MinValue;
        foreach (var p in points)
        {
            var y = Vector3.Transform(p, inverse).Y;
            low = MathF.Min(low, y);
            high = MathF.Max(high, y);
        }
        var length = MathF.Max(high - low, 1e-3f);
        var r0 = PropMinRadius;
        var r1 = PropMinRadius;
        foreach (var p in points)
        {
            var q = Vector3.Transform(p, inverse);
            var r = MathF.Sqrt(q.X * q.X + q.Z * q.Z);
            var along = (q.Y - low) / length;
            if (along <= 0.2f) r0 = MathF.Max(r0, r);
            if (along >= 0.8f) r1 = MathF.Max(r1, r);
        }
        r0 = MathF.Min(r0, length * 0.5f);
        r1 = MathF.Min(r1, length * 0.5f);
        var mass = Math.Clamp(kgPerMeter * length, 0.2f, 20f);
        var bodies = new[] { new RagdollBody { Bone = 0, Radius = r0, EndRadius = r1, Length = length, Offset = new Vector3(0f, low, 0f), Mass = mass } };
        var joints = new RagdollJoint[1];
        RagdollData def;
        try { def = new RagdollData(bodies, joints, [-1], [inverse]); }
        catch (InvalidDataException) { return null; }
        var rig = Build(name + " (derived)", ["prop"], [inverse], MathF.Max(size.X, MathF.Max(size.Y, size.Z)), def);
        if (rig != null) rig.StaticBind = frame;
        return rig;
    }

    // Each body's kg spread evenly over its particles (head, tail, anchors). Load / tools.
    public void RecomputeMasses()
    {
        var mass = new float[PointCount];
        var n = Bodies.Length;
        Span<int> members = stackalloc int[MaxPoints];
        for (var b = 0; b < n; b++)
        {
            var count = 0;
            members[count++] = Bodies[b].Head;
            members[count++] = Bodies[b].Tail;
            if (n == 1)
                for (var i = 2; i < PointCount; i++)
                    members[count++] = i;
            for (var c = 0; c < n; c++)
                if (Bodies[c].Parent == b && Bodies[c].Head != Bodies[b].Tail)
                    members[count++] = Bodies[c].Head;
            for (var i = 0; i < count; i++)
                mass[members[i]] += Bodies[b].Mass / count;
        }
        var inverse = new float[PointCount];
        for (var i = 0; i < PointCount; i++)
            inverse[i] = 1f / MathF.Max(mass[i], 0.01f);
        InverseMass = inverse;
    }

    public float TotalMass
    {
        get
        {
            var m = 0f;
            foreach (ref readonly var b in Bodies.AsSpan()) m += b.Mass;
            return m;
        }
    }

    // The body index with this name (BodyNames), or -1.
    public int FindBody(string name) => Array.IndexOf(BodyNames, name);
}
