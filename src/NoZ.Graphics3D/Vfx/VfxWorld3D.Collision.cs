//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Collision (Unity's Collision module): particles bounce off planes given in the effect's
//  space (type planes) or off whatever the host's raycast reports (type world).
//
//  A collision moves the particle back to the surface (its radius off it: half its size times
//  radiusScale), turns the velocity's part into the surface around times bounce, takes dampen
//  of the whole speed, ages it by lifetimeLoss of its lifetime, and kills it below minKillSpeed
//  or above maxKillSpeed (a death: death sub-emitters play).
//
//  World collision asks the host (CollisionRaycast, a function pointer: no allocation). Each
//  particle looks ahead along its path: at High quality every step along the step's movement,
//  at Medium every MediumInterval and Low every LowInterval s along the path to its next look
//  (gravity included). What it finds (a plane through the hit, or nothing) is kept and tested
//  every step in between, so a floor once found costs nothing more. CollisionRayBudget caps the
//  rays a frame; a look that finds the budget spent waits for the next frame (counted).
//
//  The same raycast puts an emitter's particles on the ground as they are born (shape `ground`).
//

using System.Numerics;

namespace NoZ;

// What a world raycast found: how far along start -> end (0..1) a sphere of the radius stops,
// and the surface's normal there.
public struct VfxCollisionHit3D
{
    public float Fraction;
    public Vector3 Normal;
}

public sealed unsafe partial class VfxWorld3D
{
    public const float MediumInterval = 1f / 30f;
    public const float LowInterval = 0.1f;
    private const float GroundNormal = 0.5f;    // ground no steeper than 60 degrees
    private const uint SaltDampen = 33, SaltBounce = 34, SaltLifetimeLoss = 35;

    // The world for type world: a sphere of radius swept from start to end (world space) against
    // the level; true and the hit when it stops short. Null: type world collides with nothing.
    public delegate*<in Vector3, in Vector3, float, out VfxCollisionHit3D, bool> CollisionRaycast { get; set; }

    // Rays a frame at most (every emitter of the world together).
    public int CollisionRayBudget { get; set; } = 1024;

    public int LastCollisionRays { get; private set; }         // rays the last Update cast
    public int LastCollisionDeferred { get; private set; }     // looks the last Update put off (budget spent)
    public long Collisions { get; private set; }               // bounces since ResetStats

    private int _raysThisUpdate, _deferredThisUpdate;

    private void BeginCollisionUpdate()
    {
        _raysThisUpdate = 0;
        _deferredThisUpdate = 0;
    }

    private void EndCollisionUpdate()
    {
        LastCollisionRays = _raysThisUpdate;
        LastCollisionDeferred = _deferredThisUpdate;
    }

    // Shape `ground`: a particle being born is put on the ground straight under or over it, as high
    // over that as it was over the effect, so a fire laid out on a circle climbs the stairs it lands
    // on. Looked for from reach.X above the effect's own height to reach.Y below, whatever its scale;
    // false: none there, too steep, or the look starts inside something. No raycast (an effect with no
    // world round it): left as it is.
    private bool StandOnGround(ref Particle p, ref Run run, Vector2 reach)
    {
        var raycast = CollisionRaycast;
        if (raycast == null) return true;
        if (_raysThisUpdate >= CollisionRayBudget)
        {
            _deferredThisUpdate++;
            return false;
        }
        _raysThisUpdate++;
        var world = run.Space == VfxSpace3D.World;
        var at = world ? p.Position : Vector3.Transform(p.Position, run.World);
        var height = EffectTransform(run).M42;
        var from = at with { Y = height + reach.X };
        var to = at with { Y = height - reach.Y };
        if (!raycast(from, to, 0f, out var hit) || hit.Fraction >= 1f || hit.Normal.Y < GroundNormal) return false;
        at.Y += from.Y + (to.Y - from.Y) * hit.Fraction - height;
        p.Position = world ? at : Vector3.Transform(at, run.Inverse);
        return true;
    }

    // After a step moved p from `from` (simulation space): false when the collision killed it.
    private bool Collide(ref Particle p, ref Run run, in VfxEmitter3D e, Vfx3D effect, Vector3 from, ref Vector3 total, float dt)
    {
        var radius = ParticleSize(ref p, ref run, effect).X * 0.5f * MathF.Max(e.CollisionRadiusScale, 0f);
        Vector3 normal;
        if (e.CollisionType == VfxCollisionType3D.Planes)
        {
            if (!CollidePlanes(ref run, from, ref p.Position, radius, out normal)) return true;
        }
        else
        {
            var world = run.Space == VfxSpace3D.World;
            var a = world ? from : Vector3.Transform(from, run.World);
            var b = world ? p.Position : Vector3.Transform(p.Position, run.World);
            var velocity = world ? total : Vector3.TransformNormal(total, run.World);
            var gravity = world ? run.GravityInSpace : Vector3.TransformNormal(run.GravityInSpace, run.World);
            if (!CollideWorld(ref p, e, a, ref b, velocity, gravity, radius, dt, out normal)) return true;
            p.Position = world ? b : Vector3.Transform(b, run.Inverse);
            if (!world) normal = Vector3.Normalize(Vector3.TransformNormal(normal, run.Inverse));
        }

        var t = p.Age / p.Lifetime;
        var curves = effect.Curves;
        var bounce = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.CollisionBounce], curves, t, VfxMath3D.Random(p.Seed, SaltBounce), p.Strength);
        var dampen = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.CollisionDampen], curves, t, VfxMath3D.Random(p.Seed, SaltDampen), p.Strength);
        var loss = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.CollisionLifetimeLoss], curves, t, VfxMath3D.Random(p.Seed, SaltLifetimeLoss), p.Strength);
        p.Velocity = Bounce(p.Velocity, normal, bounce, dampen);
        total = Bounce(total, normal, bounce, dampen);
        Collisions++;
        if (loss > 0f)
        {
            p.Age += loss * p.Lifetime;
            if (p.Age >= p.Lifetime) return false;
        }
        var speed = total.Length();
        return speed >= e.MinKillSpeed && speed <= e.MaxKillSpeed;
    }

    // Unity's response: the part into the surface turned around times bounce, then the whole
    // speed less dampen (0..1). Moving away from the surface already: only dampen.
    public static Vector3 Bounce(Vector3 velocity, Vector3 normal, float bounce, float dampen)
    {
        var into = Vector3.Dot(velocity, normal);
        if (into < 0f) velocity -= normal * (into * (1f + MathF.Max(bounce, 0f)));
        return velocity * (1f - Math.Clamp(dampen, 0f, 1f));
    }

    // The planes in front of which the particle was at `from`: the first it went behind moves it
    // back onto it (its radius off). Particles born behind a plane (their center deeper than
    // their radius) pass through it; one born on it (an effect on its ground) is pushed out.
    private static bool CollidePlanes(ref Run run, Vector3 from, ref Vector3 to, float radius, out Vector3 normal)
    {
        normal = default;
        var hit = false;
        for (var k = 0; k < run.PlaneCount; k++)
        {
            var plane = run.Planes[k];
            if (PlaneContact(new Vector3(plane.X, plane.Y, plane.Z), plane.W + radius, from, ref to, 2f * radius))
            {
                normal = new Vector3(plane.X, plane.Y, plane.Z);
                hit = true;
            }
        }
        return hit;
    }

    // A point going from `from` to `to` against the plane n.x = d: crossing it from the front (or
    // ending behind it within the step's reach and slack) puts `to` back on it. Tests use it.
    public static bool PlaneContact(Vector3 n, float d, Vector3 from, ref Vector3 to, float slack = 0f)
    {
        var d1 = Vector3.Dot(n, to) - d;
        if (d1 >= 0f) return false;
        var d0 = Vector3.Dot(n, from) - d;
        // Started behind it by more than this step's movement into it and the slack: born
        // behind (pass).
        if (d0 < -MathF.Max(d0 - d1, 1e-4f) - 1e-3f - slack) return false;
        to -= n * d1;
        return true;
    }

    private bool CollideWorld(ref Particle p, in VfxEmitter3D e, Vector3 from, ref Vector3 to, Vector3 velocity, Vector3 gravity, float radius, float dt, out Vector3 normal)
    {
        normal = default;
        var raycast = CollisionRaycast;
        if (raycast == null) return false;

        var interval = e.CollisionQuality switch
        {
            VfxCollisionQuality3D.Medium => MediumInterval,
            VfxCollisionQuality3D.Low => LowInterval,
            _ => 0f,
        };
        var due = e.CollisionQuality == VfxCollisionQuality3D.High || p.Age >= p.NextQuery || !p.HasContact && p.NextQuery <= 0f;
        if (due && _raysThisUpdate >= CollisionRayBudget)
        {
            _deferredThisUpdate++;
            due = false;
        }
        if (due)
        {
            _raysThisUpdate++;
            Vector3 end;
            if (interval <= 0f) end = to;
            else
            {
                // Along the path to the next look and a step beyond (gravity bends it).
                var ahead = interval + dt;
                end = from + velocity * ahead + gravity * (0.5f * ahead * ahead);
                if (Vector3.DistanceSquared(from, end) < Vector3.DistanceSquared(from, to)) end = to;
            }
            p.NextQuery = p.Age + interval;
            if (raycast(from, end, radius, out var hit) && hit.Fraction < 1f && hit.Normal.LengthSquared() > 1e-8f)
            {
                var n = Vector3.Normalize(hit.Normal);
                var at = Vector3.Lerp(from, end, Math.Clamp(hit.Fraction, 0f, 1f));
                p.Contact = new Vector4(n, Vector3.Dot(n, at));
                p.HasContact = true;
            }
            else p.HasContact = false;
        }
        if (!p.HasContact) return false;
        var contact = new Vector3(p.Contact.X, p.Contact.Y, p.Contact.Z);
        if (!PlaneContact(contact, p.Contact.W, from, ref to, 2f * radius)) return false;
        normal = contact;
        return true;
    }
}
