//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What kills a body into a ragdoll, and how it pushes: hits and blasts recorded on the caller's
//  clock (RagdollImpact), then one rule turns the ones that go with the death into each
//  particle's starting velocity. Allocation-free; the caller keeps the impacts (a ring, a list)
//  and passes them as a span.
//
//    impacts   a point hit (a shot: its point on the body, its travel, N s) or a blast (its
//              centre, N s for the whole body, the reach its push falls off to nothing at).
//    stacking  the killing hit is the newest point hit at or after the death less HitKeep; it
//              and every point hit up to HitWindow before it push (a full-auto burst stacks).
//              Every blast from HitWindow before the death up to `until` (the release) whose
//              reach meets the body's bounds pushes. Point hits first, then blasts, each in the
//              span's order (the sums are float: the same order gives the same bits).
//    pushes    a point hit is RagdollSim.ImpulseAt at its point (Direction * Impulse, over the
//              settings' SpreadPoints nearest particles); a blast RagdollSim.BlastAt.
//    release   Place: the particles where a pose has them (PlaceFromPose), each pulled out of the
//              world from the root body's middle (itself first pulled clear from a safe point
//              when given), the twist captured. Release: Place, every particle given the
//              inherited velocity (what the body was doing), Push, SetVelocities.
//    spread    SpreadDirection lays a spread shot (buckshot) out round its aim: one pellet near
//              the middle, the rest round a ring at a seeded turn, each jittered; each pellet's
//              line is the caller's to cast (its hit is a point hit).
//

using System.Numerics;

namespace NoZ;

public enum RagdollImpactKind : byte { Point, Blast }

public struct RagdollImpact
{
    public RagdollImpactKind Kind;
    public float Time;              // s, the caller's clock
    public Vector3 Point;           // world: where it hit, or the blast's centre
    public Vector3 Direction;       // a point hit's travel: Direction * Impulse is the impulse (unit for a shot)
    public float Impulse;           // N s (a blast's: the whole body's at its centre)
    public float Reach;             // m, a blast's: its push falls off to nothing there

    public static RagdollImpact Hit(float time, in Vector3 point, in Vector3 direction, float impulse) =>
        new() { Kind = RagdollImpactKind.Point, Time = time, Point = point, Direction = direction, Impulse = impulse };

    public static RagdollImpact Blast(float time, in Vector3 centre, float impulse, float reach) =>
        new() { Kind = RagdollImpactKind.Blast, Time = time, Point = centre, Impulse = impulse, Reach = reach };
}

// What a Push applied.
public struct RagdollImpactResult
{
    public bool Killed;             // a point hit counted as the killing one
    public float KillTime;          // its time (when Killed)
    public int Hits;                // point hits that pushed (the killing one and those stacked with it)
    public int Blasts;              // blasts that pushed
}

public static class RagdollImpacts
{
    public const float CentreClearRadius = 0.08f;       // m: the root body's middle, pulled clear from the safe point

    // The impacts that go with a death at deathAt (released at `until`, at or after it), added
    // to v (m/s per particle; the caller fills v first with what the body inherits). r: the
    // body's particles where it starts.
    public static RagdollImpactResult Push(RagdollRig rig, in Ragdoll r, ReadOnlySpan<RagdollImpact> impacts, float deathAt, float until,
        in RagdollSettings s, Span<Vector3> v)
    {
        var result = new RagdollImpactResult();

        // The killing hit: the newest point hit, if it came near the death.
        var kill = 0f;
        for (var k = 0; k < impacts.Length; k++)
        {
            ref readonly var h = ref impacts[k];
            if (h.Kind != RagdollImpactKind.Point || h.Time < deathAt - s.HitKeep)
                continue;
            if (!result.Killed || h.Time > kill)
                kill = h.Time;
            result.Killed = true;
        }
        if (result.Killed)
        {
            result.KillTime = kill;
            for (var k = 0; k < impacts.Length; k++)
            {
                ref readonly var h = ref impacts[k];
                if (h.Kind != RagdollImpactKind.Point || h.Time < kill - s.HitWindow)
                    continue;
                RagdollSim.ImpulseAt(rig, r.Pos, r.Scale, h.Point, h.Direction * h.Impulse, v, s.SpreadPoints);
                result.Hits++;
            }
        }

        // Blasts that went off as it died.
        RagdollSim.Bounds(r, rig, out var min, out var max);
        for (var k = 0; k < impacts.Length; k++)
        {
            ref readonly var b = ref impacts[k];
            if (b.Kind != RagdollImpactKind.Blast || b.Time < deathAt - s.HitWindow || b.Time > until)
                continue;
            if (!Reaches(b, min, max))
                continue;
            RagdollSim.BlastAt(rig, r.Pos, b.Point, b.Reach, b.Impulse, v);
            result.Blasts++;
        }
        return result;
    }

    // One impact on a body already falling (no stacking), added to v; false: a blast that
    // doesn't reach it. Push's own rule for each.
    public static bool Apply(RagdollRig rig, in Ragdoll r, in RagdollImpact impact, in RagdollSettings s, Span<Vector3> v)
    {
        if (impact.Kind == RagdollImpactKind.Point)
        {
            RagdollSim.ImpulseAt(rig, r.Pos, r.Scale, impact.Point, impact.Direction * impact.Impulse, v, s.SpreadPoints);
            return true;
        }
        RagdollSim.Bounds(r, rig, out var min, out var max);
        if (!Reaches(impact, min, max))
            return false;
        RagdollSim.BlastAt(rig, r.Pos, impact.Point, impact.Reach, impact.Impulse, v);
        return true;
    }

    // A blast's reach meets the box (the body's bounds).
    public static bool Reaches(in RagdollImpact blast, in Vector3 min, in Vector3 max) =>
        Vector3.DistanceSquared(Vector3.Clamp(blast.Point, min, max), blast.Point) <= blast.Reach * blast.Reach;

    // The particles where the pose has them (jointWorld, model space, times place), each pulled
    // out of the world from the root body's middle (that first pulled clear from safe, when
    // given), and the twist captured. Velocities are the caller's (SetVelocities, or Release).
    public static void Place(ref Ragdoll r, RagdollRig rig, ReadOnlySpan<Matrix4x4> jointWorld, in Matrix4x4 place, in RagdollCollision world, Vector3? safe = null)
    {
        RagdollSim.PlaceFromPose(ref r, rig, jointWorld, place);
        ref readonly var root = ref rig.Bodies[rig.RootBody];
        var centre = (r.Pos[root.Head] + r.Pos[root.Tail]) * 0.5f;
        if (safe is { } from)
            centre = RagdollSim.Clear(world, from, centre, CentreClearRadius);
        for (var i = 0; i < rig.PointCount; i++)
            r.Pos[i] = RagdollSim.Clear(world, centre, r.Pos[i], RagdollSim.Radius(rig, r, i));
        RagdollSim.CaptureTwist(ref r, rig, jointWorld, place);
    }

    // A body leaving a pose at deathAt (released now, `until`): Place, every particle given the
    // inherited velocity (m/s), Push, then the velocities as its Verlet state. r: a fresh state
    // with its Scale set.
    public static RagdollImpactResult Release(ref Ragdoll r, RagdollRig rig, ReadOnlySpan<Matrix4x4> jointWorld, in Matrix4x4 place,
        in Vector3 inherited, ReadOnlySpan<RagdollImpact> impacts, float deathAt, float until, in RagdollSettings s, in RagdollCollision world,
        Vector3? safe = null)
    {
        Place(ref r, rig, jointWorld, place, world, safe);
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        for (var i = 0; i < v.Length; i++) v[i] = inherited;
        var result = Push(rig, r, impacts, deathAt, until, s, v);
        RagdollSim.SetVelocities(ref r, rig, v, s.StepSeconds);
        return result;
    }

    // Pellet k of a spread shot of count pellets (coneDegrees: the pattern's radius) round the
    // unit aim direction: one near the middle, the rest round a ring at a turn seeded per shot,
    // each jittered by its own hash. count 1 or no cone: the aim itself.
    public static Vector3 SpreadDirection(in Vector3 aim, float coneDegrees, int count, int k, uint seed)
    {
        if (coneDegrees <= 0f || count <= 1)
            return aim;
        var h = Mix(seed, (uint)k + 1u);
        var u = (h & 0xFFFF) / 65536f;
        var w = (h >> 16) / 65536f;
        float radius, angle;
        if (k == 0)
        {
            radius = coneDegrees * 0.25f * MathF.Sqrt(u);
            angle = w * MathF.Tau;
        }
        else
        {
            var ring = count - 1;
            var step = MathF.Tau / ring;
            var turn = (Mix(seed, 0xA5A5u) & 0xFFFF) / 65536f * MathF.Tau;
            angle = turn + (k - 1) * step + (w - 0.5f) * step * 0.5f;
            radius = coneDegrees * (0.55f + 0.45f * u);
        }
        // Across the aim: any two axes square to it and each other.
        var side = MathF.Abs(aim.Y) < 0.95f ? Vector3.Normalize(Vector3.Cross(aim, Vector3.UnitY)) : Vector3.UnitX;
        var up = Vector3.Cross(side, aim);
        const float d2r = MathF.PI / 180f;
        var right = radius * MathF.Cos(angle);
        var lift = radius * MathF.Sin(angle);
        return Vector3.Normalize(aim + side * MathF.Tan(right * d2r) + up * MathF.Tan(lift * d2r));
    }

    private static uint Mix(uint seed, uint k)
    {
        var h = seed ^ (k * 0x9E3779B1u);
        h ^= h >> 16;
        h *= 0x85EBCA6Bu;
        h ^= h >> 13;
        h *= 0xC2B2AE35u;
        h ^= h >> 16;
        return h;
    }
}
