//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Emission (rate over time and distance, bursts, sub-emitters), the particle step (Unity's
//  modules in its order: gravity and forces into the velocity, drag and limits, then the
//  animated velocities, noise and rotation) and trails.
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

public sealed partial class VfxWorld3D
{
    // Salts of the per-particle randoms (one fixed random per value, Unity's "random between
    // two" picks per particle).
    private const uint SaltLifetime = 1, SaltSpeed = 2, SaltSizeX = 3, SaltSizeY = 4, SaltSizeZ = 5, SaltRotX = 6, SaltRotY = 7, SaltRotZ = 8,
        SaltFlip = 9, SaltColor = 10, SaltGravity = 11, SaltForce = 12, SaltLinear = 13, SaltOrbital = 14, SaltLimit = 15, SaltDrag = 16,
        SaltSize = 17, SaltAngular = 18, SaltNoise = 19, SaltColorLife = 20, SaltFrame = 21, SaltStartFrame = 22, SaltRow = 23,
        SaltTrail = 24, SaltTrailLife = 25, SaltSub = 26, SaltInherit = 27, SaltSpeedMod = 28, SaltRadial = 29, SaltSpeedSize = 30,
        SaltColorSpeed = 31, SaltTrailWidth = 32,
        SaltChip = 36, SaltHollow = 37, SaltArcStart = 38, SaltDelay = 39;       // 33 to 35: the collision's (VfxWorld3D.Collision.cs)

    private void Emit(int runIndex, float dt)
    {
        ref var run = ref _runs[runIndex];
        if (!run.Emitting || run.Depth == 0 && _instances[run.Instance].Held) return;       // held: only what Burst asks for
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        var sdt = dt * e.SimulationSpeed;
        // The run's first emission without a start delay: its bursts at time 0 are born at age 0,
        // not aged by the whole frame it was played in (it started now, at the frame's end). On a
        // slow frame a flash shorter than it (a 31 ms muzzle brake on a 33 ms frame) would
        // otherwise never be drawn, and a short one starts dimmer than authored.
        var first = !run.Started && run.Delay <= 0f;
        run.Started = true;
        if (run.Delay > 0f)
        {
            run.Delay -= sdt;
            if (run.Delay > 0f) return;
            sdt = -run.Delay;
            run.Delay = 0f;
        }

        var emission = e.Has(VfxModules3D.Emission);
        var remaining = sdt;
        var cycles = 0;
        while (remaining > 0f && run.Emitting)
        {
            var step = MathF.Min(remaining, e.Duration - run.Time);
            if (step < 0f) step = 0f;
            var end = run.Time + step;
            if (emission)
            {
                var rate = MathF.Max(0f, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.RateOverTime], effect.Curves,
                    (run.Time + step * 0.5f) / e.Duration, VfxMath3D.Random(run.Random, 1), run.Strength));
                run.RateCredit += rate * step;
                var births = (int)Math.Min(Math.Floor(run.RateCredit), _particles.Length);
                run.RateCredit -= births;
                for (var n = 0; n < births; n++)
                {
                    // Spread over the step: the earliest birth has aged the most by the step's end.
                    var age = (remaining - step) + step * (1f - (n + 0.5f) / births);
                    Spawn(runIndex, age, (n + 0.5f) / births);
                }
                for (var b = 0; b < e.BurstCount; b++)
                {
                    ref readonly var burst = ref e.Bursts[b];
                    while (run.BurstNext[b] <= end && (burst.Cycles == 0 || run.BurstDone[b] < burst.Cycles))
                    {
                        var age = first && cycles == 0 && run.BurstNext[b] <= 0f ? 0f : (remaining - step) + (end - run.BurstNext[b]);
                        run.BurstDone[b]++;
                        run.BurstNext[b] += MathF.Max(burst.Interval, 0.001f);
                        if (burst.Probability < 1f && VfxMath3D.NextFloat(ref run.Random) >= burst.Probability) continue;
                        SpawnBurst(runIndex, burst.Count(VfxMath3D.NextFloat(ref run.Random), run.Strength), age);
                    }
                }
            }
            run.Time = end;
            remaining -= step;
            if (run.Time >= e.Duration)
            {
                if (e.Looping == 0) { run.Emitting = false; break; }
                run.Time = 0f;
                for (var b = 0; b < e.BurstCount; b++) { run.BurstNext[b] = e.Bursts[b].Time; run.BurstDone[b] = 0; }
                if (++cycles >= 64) break;
            }
        }

        // Rate over distance: births along the path the emitter moved this frame (world).
        if (emission && run.Emitting)
        {
            var rateOverDistance = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.RateOverDistance], effect.Curves,
                run.Time / e.Duration, VfxMath3D.Random(run.Random, 2), run.Strength);
            if (rateOverDistance > 0f)
            {
                var distance = Vector3.Distance(run.Origin, run.PreviousOrigin);
                run.DistanceCredit += distance * rateOverDistance;
                var births = (int)Math.Min(Math.Floor(run.DistanceCredit), _particles.Length);
                run.DistanceCredit -= births;
                for (var n = 0; n < births; n++)
                {
                    var along = (n + 1f) / births;
                    Spawn(runIndex, sdt * (1f - along), along);
                }
            }
        }
    }

    // A burst's particles, each told its order, and its place among them where the shape spreads them.
    private void SpawnBurst(int runIndex, int count, float age)
    {
        ref var run = ref _runs[runIndex];
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        var place = default(VfxMath3D.BurstPlace);
        var born = Math.Min(count, e.MaxParticles - run.Particles);      // those beyond are dropped: they leave no gap
        if (e.ArcMode == VfxArcMode3D.BurstSpread)
        {
            place.Count = born;
            place.Start = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.ArcStart], effect.Curves, Math.Clamp(run.Time / e.Duration, 0f, 1f),
                VfxMath3D.Random(run.Random, SaltArcStart), run.Strength) * (MathF.PI / 180f);
        }
        for (; place.Index < count; place.Index++) Spawn(runIndex, age, 1f, place, born > 1 ? MathF.Min(place.Index / (born - 1f), 1f) : 0f);
    }

    // along: where in this frame's emitter movement the birth happens (0: last frame's origin,
    // 1: now), so fast emitters lay their particles along their path. order: 0 the first of its burst, 1 the last; below 0:
    // of no burst, its order is the moment of the cycle.
    private int Spawn(int runIndex, float age, float along, in VfxMath3D.BurstPlace place = default, float order = -1f)
    {
        ref var run = ref _runs[runIndex];
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        if (run.Particles >= e.MaxParticles || _freeParticleCount == 0 && _particleHigh >= _particles.Length)
        {
            DroppedParticles++;
            return -1;
        }

        var seed = VfxMath3D.Next(ref _random);
        var tn = Math.Clamp(run.Time / e.Duration, 0f, 1f);
        var curves = effect.Curves;
        // Where it is born first, if the start values go by that.
        var (position, direction) = (Vector3.Zero, Vector3.UnitY);
        var placed = e.StartAlong != VfxStartAlong3D.Cycle;
        if (placed)
        {
            VfxMath3D.Shape(e, place, ref _random, out position, out direction);
            tn = VfxMath3D.Along(e, position, tn, order < 0f ? tn : order);
        }
        var delay = MathF.Max(VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.ParticleDelay], curves, tn, VfxMath3D.Random(seed, SaltDelay), run.Strength), 0f);
        var lifetime = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartLifetime], curves, tn, VfxMath3D.Random(seed, SaltLifetime), run.Strength) * run.InheritLifetime;
        if (lifetime <= 1e-4f || age - delay >= lifetime) return -1;

        // A freed slot may lie above the high-water mark (it shrinks past dead slots): raise it.
        var slot = _freeParticleCount > 0 ? _freeParticles[--_freeParticleCount] : _particleHigh++;
        if (slot >= _particleHigh) _particleHigh = slot + 1;
        ref var p = ref _particles[slot];
        p = default;
        p.Run = runIndex;
        p.Trail = -1;
        p.Seed = seed;
        p.Id = ++_nextId;
        p.Birth = ++_nextBirth;
        p.Lifetime = lifetime;
        p.NoiseSize = 1f;
        p.Strength = run.Strength;

        if (!placed) VfxMath3D.Shape(e, place, ref _random, out position, out direction);
        var speed = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartSpeed], curves, tn, VfxMath3D.Random(seed, SaltSpeed), run.Strength);
        var sizeX = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartSizeX], curves, tn, VfxMath3D.Random(seed, SaltSizeX), run.Strength);
        p.StartSize = e.StartSize3D != 0
            ? new Vector3(sizeX,
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartSizeY], curves, tn, VfxMath3D.Random(seed, SaltSizeY), run.Strength),
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartSizeZ], curves, tn, VfxMath3D.Random(seed, SaltSizeZ), run.Strength))
            : new Vector3(sizeX);
        p.StartSize *= run.InheritSize * _instances[run.Instance].SizeScale;
        // A local mesh particle is drawn at the transform's scale already.
        if (e.ScalingMode == VfxScalingMode3D.Hierarchy && !(e.RenderMode == VfxRenderMode3D.Mesh && run.Space == VfxSpace3D.Local))
            p.StartSize *= MathF.Cbrt(MathF.Abs(run.World.GetDeterminant()));
        var rotation = new Vector3(0f, 0f, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartRotationZ], curves, tn, VfxMath3D.Random(seed, SaltRotZ), run.Strength));
        if (e.StartRotation3D != 0)
        {
            rotation.X = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartRotationX], curves, tn, VfxMath3D.Random(seed, SaltRotX), run.Strength);
            rotation.Y = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartRotationY], curves, tn, VfxMath3D.Random(seed, SaltRotY), run.Strength);
        }
        if (e.FlipRotation > 0f && VfxMath3D.Random(seed, SaltFlip) < e.FlipRotation) rotation = -rotation;
        p.Rotation = rotation * (MathF.PI / 180f) + run.InheritRotation;
        p.StartColor = VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.StartColor], effect.Gradients, tn, VfxMath3D.Random(seed, SaltColor), run.Strength) * (e.OwnColor != 0 && run.Depth == 0 ? Vector4.One : run.InheritColor);

        var velocity = direction * speed;
        if (run.Space == VfxSpace3D.World)
        {
            p.Position = Vector3.Transform(position, run.World) + (run.PreviousOrigin - run.Origin) * (1f - along);
            p.Velocity = Vector3.TransformNormal(velocity, run.World);
        }
        else
        {
            p.Position = position;
            p.Velocity = velocity;
        }
        if (e.Has(VfxModules3D.InheritVelocity) && e.InheritMode == VfxInheritMode3D.Initial)
        {
            var inherit = run.Velocity * VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.InheritMultiplier], curves, 0f, VfxMath3D.Random(seed, SaltInherit), run.Strength);
            p.Velocity += run.Space == VfxSpace3D.World ? inherit : Vector3.TransformNormal(inherit, run.Inverse);
        }
        p.Total = p.Velocity;
        if (Aligned(run, e))
            _axes[slot] = new Axes { X = new Vector3(run.World.M11, run.World.M12, run.World.M13), Y = new Vector3(run.World.M21, run.World.M22, run.World.M23), Z = new Vector3(run.World.M31, run.World.M32, run.World.M33) };

        run.Particles++;
        ParticleCount++;
        var waits = delay > 0f;
        if (waits)
        {
            p.Age = -delay;
            run.Waiting++;
        }

        if ((e.Ground.X > 0f || e.Ground.Y > 0f) && !StandOnGround(ref p, ref run, e.Ground))
        {
            KillParticle(slot, false);
            return -1;
        }

        if (!waits) TrailBehind(slot, ref p, ref run, e, curves);

        if (age > 0f && !StepParticle(ref p, age))
        {
            KillParticle(slot, false);
            return -1;
        }
        if (waits)
        {
            if (p.Age >= 0f) Awake(slot, ref p);
            return slot;
        }
        if (p.Trail >= 0) RecordTrail(ref p);
        StartBirthRuns(slot, ref p, ref run, e);
        return slot;
    }

    // Its delay is over (StepParticle): what begins with a particle's birth.
    private void Awake(int slot, ref Particle p)
    {
        ref var run = ref _runs[p.Run];
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        TrailBehind(slot, ref p, ref run, e, effect.Curves);
        if (p.Trail >= 0) RecordTrail(ref p);
        StartBirthRuns(slot, ref p, ref run, e);
    }

    private void TrailBehind(int slot, ref Particle p, ref Run run, in VfxEmitter3D e, float[] curves)
    {
        if (e.Has(VfxModules3D.Trails) && e.TrailMode == VfxTrailMode3D.Particles && VfxMath3D.Random(p.Seed, SaltTrail) < e.TrailRatio)
            StartTrail(slot, ref p, ref run, e, curves);
    }

    private void StartBirthRuns(int slot, ref Particle p, ref Run run, in VfxEmitter3D e)
    {
        if (e.Has(VfxModules3D.SubEmitters) && run.Depth < MaxSubDepth)
            for (var s = 0; s < e.SubEmitterCount; s++)
                if (e.SubEmitters[s].Type == VfxSubEmitterType3D.Birth)
                    StartSubRun(slot, ref p, e.SubEmitters[s], s);
    }

    private bool StepParticle(ref Particle p, float dt)
    {
        ref var run = ref _runs[p.Run];
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        dt *= e.SimulationSpeed;
        var waited = p.Age < 0f;
        p.Age += dt;
        if (waited)
        {
            if (p.Age < 0f) return true;        // where it will be born, and nothing of it yet
            run.Waiting--;
            dt = p.Age;
        }
        if (p.Age >= p.Lifetime) return false;
        if (dt <= 0f) return true;

        var curves = effect.Curves;
        var t = p.Age / p.Lifetime;
        var seed = p.Seed;
        var world = run.Space == VfxSpace3D.World;
        var from = p.Position;

        var gravity = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.GravityModifier], curves, run.Time / e.Duration, VfxMath3D.Random(seed, SaltGravity), p.Strength);
        if (gravity != 0f) p.Velocity += run.GravityInSpace * (gravity * dt);

        if (e.Has(VfxModules3D.ForceOverLifetime))
        {
            var r = e.ForceRandomize != 0 ? VfxMath3D.NextFloat(ref _random) : VfxMath3D.Random(seed, SaltForce);
            var force = new Vector3(
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.ForceX], curves, t, r, p.Strength),
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.ForceY], curves, t, r, p.Strength),
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.ForceZ], curves, t, r, p.Strength));
            p.Velocity += ToSpace(force, e.ForceSpace, run) * dt;
        }

        if (e.Has(VfxModules3D.LimitVelocityOverLifetime))
        {
            var r = VfxMath3D.Random(seed, SaltLimit);
            var drag = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.Drag], curves, t, VfxMath3D.Random(seed, SaltDrag), p.Strength);
            if (drag > 0f)
            {
                if (e.MultiplyBySize != 0) drag *= p.StartSize.X * p.StartSize.X;
                if (e.MultiplyByVelocity != 0) drag *= p.Velocity.Length();
                p.Velocity *= MathF.Max(0f, 1f - drag * dt);
            }
            var keep = 1f - MathF.Pow(1f - Math.Clamp(e.Dampen, 0f, 1f), dt * 30f);
            if (e.LimitSeparateAxes != 0)
            {
                var v = FromSpaceToLimit(p.Velocity, e.LimitSpace, run);
                v.X = Limit(v.X, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.LimitX], curves, t, r, p.Strength), keep);
                v.Y = Limit(v.Y, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.LimitY], curves, t, r, p.Strength), keep);
                v.Z = Limit(v.Z, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.LimitZ], curves, t, r, p.Strength), keep);
                p.Velocity = ToSpace(v, e.LimitSpace, run);
            }
            else
            {
                var limit = MathF.Max(0f, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.LimitSpeed], curves, t, r, p.Strength));
                var speed = p.Velocity.Length();
                if (speed > limit && speed > 0f)
                    p.Velocity *= 1f + (limit / speed - 1f) * keep;
            }
        }

        var animated = Vector3.Zero;
        var speedModifier = 1f;
        if (e.Has(VfxModules3D.VelocityOverLifetime))
        {
            var r = VfxMath3D.Random(seed, SaltLinear);
            var linear = new Vector3(
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.LinearX], curves, t, r, p.Strength),
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.LinearY], curves, t, r, p.Strength),
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.LinearZ], curves, t, r, p.Strength));
            animated += ToSpace(linear, e.VelocitySpace, run);

            var ro = VfxMath3D.Random(seed, SaltOrbital);
            var orbital = new Vector3(
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.OrbitalX], curves, t, ro, p.Strength),
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.OrbitalY], curves, t, ro, p.Strength),
                VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.OrbitalZ], curves, t, ro, p.Strength));
            var radial = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.Radial], curves, t, VfxMath3D.Random(seed, SaltRadial), p.Strength);
            if (orbital != Vector3.Zero || radial != 0f)
            {
                // Orbits and radial speed are about the emitter's origin (+ offset), in its axes.
                var offset = new Vector3(
                    VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.OffsetX], curves, t, ro, p.Strength),
                    VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.OffsetY], curves, t, ro, p.Strength),
                    VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.OffsetZ], curves, t, ro, p.Strength));
                var local = (world ? Vector3.Transform(p.Position, run.Inverse) : p.Position) - offset;
                if (orbital != Vector3.Zero)
                {
                    var a = orbital * dt;
                    local = Vector3.Transform(local, Quaternion.CreateFromYawPitchRoll(a.Y, a.X, a.Z));
                }
                var position = local + offset;
                p.Position = world ? Vector3.Transform(position, run.World) : position;
                if (radial != 0f && local.LengthSquared() > 1e-12f)
                {
                    var outward = Vector3.Normalize(local) * radial;
                    animated += world ? Vector3.TransformNormal(outward, run.World) : outward;
                }
            }
            speedModifier = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SpeedModifier], curves, t, VfxMath3D.Random(seed, SaltSpeedMod), p.Strength);
        }

        var total = (p.Velocity + animated) * speedModifier;

        if (e.Has(VfxModules3D.Noise))
        {
            var r = VfxMath3D.Random(seed, SaltNoise);
            var scroll = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.NoiseScrollSpeed], curves, t, r, p.Strength) * _time;
            var frequency = MathF.Max(e.NoiseFrequency, 1e-4f);
            var n = VfxMath3D.Noise3(p.Position * frequency + new Vector3(scroll), e.NoiseOctaves, e.NoiseOctaveMultiplier, e.NoiseOctaveScale);
            var sx = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.NoiseStrengthX], curves, t, r, p.Strength);
            var strength = e.NoiseSeparateAxes != 0
                ? new Vector3(sx, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.NoiseStrengthY], curves, t, r, p.Strength),
                    VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.NoiseStrengthZ], curves, t, r, p.Strength))
                : new Vector3(sx);
            if (e.NoiseDamping != 0) strength /= frequency;
            var amount = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.NoisePositionAmount], curves, t, r, p.Strength);
            total += n * strength * amount;
            var rotationAmount = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.NoiseRotationAmount], curves, t, r, p.Strength);
            if (rotationAmount != 0f) p.Rotation.Z += n.X * strength.X * rotationAmount * (MathF.PI / 180f) * 90f * dt;
            var sizeAmount = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.NoiseSizeAmount], curves, t, r, p.Strength);
            p.NoiseSize = MathF.Max(0f, 1f + n.Y * strength.Y * sizeAmount);
        }

        p.Position += total * dt;
        if (e.Has(VfxModules3D.InheritVelocity) && e.InheritMode == VfxInheritMode3D.Current && world)
            p.Position += run.Velocity * (VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.InheritMultiplier], curves, t, VfxMath3D.Random(seed, SaltInherit), p.Strength) * dt);
        if (e.Has(VfxModules3D.Collision) && !Collide(ref p, ref run, e, effect, from, ref total, dt))
        {
            p.Total = total;
            return false;
        }
        p.Total = total;

        if (e.Has(VfxModules3D.RotationOverLifetime))
        {
            var r = VfxMath3D.Random(seed, SaltAngular);
            var z = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.AngularZ], curves, t, r, p.Strength);
            var angular = e.RotationSeparateAxes != 0
                ? new Vector3(VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.AngularX], curves, t, r, p.Strength),
                    VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.AngularY], curves, t, r, p.Strength), z)
                : new Vector3(0f, 0f, z);
            if (e.FlipRotation > 0f && VfxMath3D.Random(seed, SaltFlip) < e.FlipRotation) angular = -angular;
            p.Rotation += angular * (MathF.PI / 180f * dt);
        }
        return true;
    }

    private static float Limit(float v, float limit, float keep)
    {
        limit = MathF.Abs(limit);
        var a = MathF.Abs(v);
        return a > limit ? v + (MathF.CopySign(limit, v) - v) * keep : v;
    }

    // A vector given in `space` into the run's simulation space.
    private static Vector3 ToSpace(Vector3 v, VfxSpace3D space, in Run run)
    {
        if (space == run.Space) return v;
        return space == VfxSpace3D.Local ? Vector3.TransformNormal(v, run.World) : Vector3.TransformNormal(v, run.Inverse);
    }

    private static Vector3 FromSpaceToLimit(Vector3 v, VfxSpace3D space, in Run run)
    {
        if (space == run.Space) return v;
        return space == VfxSpace3D.Local ? Vector3.TransformNormal(v, run.Inverse) : Vector3.TransformNormal(v, run.World);
    }

    private void KillParticle(int slot, bool died)
    {
        ref var p = ref _particles[slot];
        ref var run = ref _runs[p.Run];
        var effect = _instances[run.Instance].Effect;
        if (died && effect != null)
        {
            ref readonly var e = ref effect.Emitters[run.Emitter];
            if (e.Has(VfxModules3D.SubEmitters) && run.Depth < MaxSubDepth)
                for (var s = 0; s < e.SubEmitterCount; s++)
                    if (e.SubEmitters[s].Type == VfxSubEmitterType3D.Death)
                        StartSubRun(slot, ref p, e.SubEmitters[s], s);
        }
        if (p.Trail >= 0)
        {
            ref var trail = ref _trails[p.Trail];
            if (!died || effect == null || effect.Emitters[run.Emitter].TrailDieWithParticles != 0) FreeTrail(p.Trail);
            else
            {
                // Its last point where it died; the trail fades out on its own.
                AddTrailPoint(ref trail, TrailPoint(ref p, trail.World));
                trail.Particle = -1;
            }
        }
        if (p.Age < 0f) run.Waiting--;
        p.Run = -1;
        p.Trail = -1;
        run.Particles--;
        ParticleCount--;
        _freeParticles[_freeParticleCount++] = slot;
    }

    private void StartSubRun(int slot, ref Particle parent, in VfxSubEmitter3D sub, int index)
    {
        if (sub.Probability < 1f && VfxMath3D.Random(parent.Seed, SaltSub + (uint)index * 7u) >= sub.Probability) return;
        ref var parentRun = ref _runs[parent.Run];
        var instance = parentRun.Instance;
        var effect = _instances[instance].Effect!;
        ref readonly var def = ref effect.Emitters[sub.Emitter];
        // Its own position and rotation, under the effect's rotation, at the particle.
        var rotation = EffectTransform(parentRun);
        rotation.Translation = Vector3.Zero;
        var local = Matrix4x4.CreateFromQuaternion(def.Rotation) * Matrix4x4.CreateTranslation(def.Position) * rotation;
        var r = StartRun(instance, sub.Emitter, parentRun.Depth + 1, local, parent.Strength);
        if (r < 0) return;
        ref var run = ref _runs[r];
        var world = ParticleWorld(ref parent);
        if (sub.Type == VfxSubEmitterType3D.Birth)
        {
            run.ParentSlot = slot;
            run.ParentId = parent.Id;
        }
        run.World = local * Matrix4x4.CreateTranslation(world);
        (run.BurstTransform, run.BurstTint) = (parentRun.BurstTransform, parentRun.BurstTint);
        UpdateRunFrame(ref run, 0f);
        if ((sub.Inherit & VfxInherit3D.Color) != 0) run.InheritColor = ParticleColor(ref parent, ref parentRun, effect);
        run.InheritColor *= run.BurstTint;      // as the play's tint is on all it starts (white in a played one)
        if ((sub.Inherit & VfxInherit3D.Size) != 0) run.InheritSize = ParticleSize(ref parent, ref parentRun, effect).X / _instances[run.Instance].SizeScale;     // the parent's has it already
        if ((sub.Inherit & VfxInherit3D.Rotation) != 0) run.InheritRotation = parent.Rotation;
        if ((sub.Inherit & VfxInherit3D.Lifetime) != 0) run.InheritLifetime = MathF.Max(0f, 1f - parent.Age / parent.Lifetime);
    }

    // ---- what a particle looks like now (draw, sub-emitter inheritance) ----

    private Vector3 ParticleSize(ref Particle p, ref Run run, Vfx3D effect)
    {
        ref readonly var e = ref effect.Emitters[run.Emitter];
        var size = p.StartSize * p.NoiseSize;
        var t = p.Age / p.Lifetime;
        if (e.Has(VfxModules3D.SizeOverLifetime))
        {
            var r = VfxMath3D.Random(p.Seed, SaltSize);
            var x = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SizeX], effect.Curves, t, r, p.Strength);
            size *= e.SizeSeparateAxes != 0
                ? new Vector3(x, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SizeY], effect.Curves, t, r, p.Strength), VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SizeZ], effect.Curves, t, r, p.Strength))
                : new Vector3(x);
        }
        if (e.Has(VfxModules3D.SizeBySpeed))
        {
            var s = SpeedT(p, run, e.SizeSpeedRange);
            var r = VfxMath3D.Random(p.Seed, SaltSpeedSize);
            var x = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SpeedSizeX], effect.Curves, s, r, p.Strength);
            size *= e.SpeedSizeSeparateAxes != 0
                ? new Vector3(x, VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SpeedSizeY], effect.Curves, s, r, p.Strength), VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SpeedSizeZ], effect.Curves, s, r, p.Strength))
                : new Vector3(x);
        }
        return Vector3.Max(size, Vector3.Zero);
    }

    private Vector4 ParticleColor(ref Particle p, ref Run run, Vfx3D effect)
    {
        ref readonly var e = ref effect.Emitters[run.Emitter];
        var color = p.StartColor;
        if (e.Has(VfxModules3D.ColorOverLifetime))
            color *= VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.ColorOverLifetime], effect.Gradients, p.Age / p.Lifetime, VfxMath3D.Random(p.Seed, SaltColorLife), p.Strength);
        if (e.Has(VfxModules3D.ColorBySpeed))
            color *= VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.ColorBySpeed], effect.Gradients, SpeedT(p, run, e.ColorSpeedRange), VfxMath3D.Random(p.Seed, SaltColorSpeed), p.Strength);
        return e.OwnColor != 0 ? color : color * _instances[run.Instance].Tint;
    }

    private static float SpeedT(in Particle p, in Run run, Vector2 range)
    {
        var speed = p.Total.Length();
        var span = range.Y - range.X;
        return MathF.Abs(span) > 1e-6f ? Math.Clamp((speed - range.X) / span, 0f, 1f) : 0f;
    }

    // ---- trails ----

    private void StartTrail(int slot, ref Particle p, ref Run run, in VfxEmitter3D e, float[] curves)
    {
        // A free slot; the pool full, the oldest trail already fading out (its particle died)
        // gives its slot up; none: this particle goes without (counted).
        var index = -1;
        var orphan = -1;
        var orphanTime = float.MaxValue;
        for (var t = 0; t < _trails.Length; t++)
        {
            ref var candidate = ref _trails[t];
            if (candidate.Run < 0) { index = t; break; }
            if (candidate.Particle >= 0) continue;
            var newest = candidate.Count > 0 ? _trailTimes[NewestTrailPoint(t, candidate)] : float.MinValue;
            if (newest < orphanTime) { orphanTime = newest; orphan = t; }
        }
        if (index < 0 && orphan >= 0)
        {
            FreeTrail(orphan);
            RecycledTrails++;
            index = orphan;
        }
        if (index < 0) { DroppedTrails++; return; }
        ref var trail = ref _trails[index];
        trail = default;
        trail.Run = p.Run;
        trail.Particle = slot;
        trail.ParticleId = p.Id;
        trail.Strength = p.Strength;
        trail.World = run.Space == VfxSpace3D.World || e.TrailWorldSpace != 0;
        var life = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.TrailLifetime], curves, 0f, VfxMath3D.Random(p.Seed, SaltTrailLife), p.Strength) * p.Lifetime;
        if (e.TrailSizeAffectsLifetime != 0) life *= p.StartSize.X;
        trail.Life = MathF.Max(life, 0.01f);
        p.Trail = index;
        run.Trails++;
        TrailCount++;
        if (index >= _trailHigh) _trailHigh = index + 1;
        AddTrailPoint(ref trail, TrailPoint(ref p, trail.World));
    }

    private void FreeTrail(int index)
    {
        ref var trail = ref _trails[index];
        if (trail.Run < 0) return;
        if (trail.Particle >= 0 && _particles[trail.Particle].Trail == index) _particles[trail.Particle].Trail = -1;
        _runs[trail.Run].Trails--;
        trail.Run = -1;
        TrailCount--;
    }

    private Vector3 TrailPoint(ref Particle p, bool world)
    {
        ref var run = ref _runs[p.Run];
        return world && run.Space == VfxSpace3D.Local ? Vector3.Transform(p.Position, run.World) : p.Position;
    }

    private void RecordTrail(ref Particle p)
    {
        ref var trail = ref _trails[p.Trail];
        ref var run = ref _runs[p.Run];
        var effect = _instances[run.Instance].Effect!;
        var point = TrailPoint(ref p, trail.World);
        trail.Color = ParticleColor(ref p, ref run, effect);
        trail.Size = ParticleSize(ref p, ref run, effect).X;
        // A live trail whose points have all expired (its particle slower than its spacing for
        // longer than a point lives) starts again here; it has no newest point to measure from.
        if (trail.Count == 0)
        {
            AddTrailPoint(ref trail, point);
            return;
        }
        var last = _trailPoints[NewestTrailPoint(p.Trail, trail)];
        var spacing = MathF.Max(effect.Emitters[run.Emitter].TrailMinVertexDistance, 1e-4f);
        if (Vector3.DistanceSquared(point, last) >= spacing * spacing)
            AddTrailPoint(ref trail, point);
    }

    // Index of a trail's newest point in _trailPoints / _trailTimes. Only for a trail with points:
    // empty, Head + Count - 1 is -1 at Head 0 (C#'s % keeps the sign), the slot before the trail's own.
    private static int NewestTrailPoint(int index, in Trail trail)
    {
        System.Diagnostics.Debug.Assert(trail.Count > 0);
        return index * MaxTrailPoints + (trail.Head + trail.Count - 1) % MaxTrailPoints;
    }

    // Points a live trail holds now (0..MaxTrailPoints), -1 for a free slot: for tests and diagnostics.
    public int TrailPoints(int index) => (uint)index < (uint)_trails.Length && _trails[index].Run >= 0 ? _trails[index].Count : -1;

    private void AddTrailPoint(ref Trail trail, Vector3 point)
    {
        var index = (int)Unsafe.ByteOffset(ref _trails[0], ref trail) / Unsafe.SizeOf<Trail>();
        if (trail.Count == MaxTrailPoints)
        {
            trail.Head = (trail.Head + 1) % MaxTrailPoints;
            trail.Count--;
        }
        var at = index * MaxTrailPoints + (trail.Head + trail.Count) % MaxTrailPoints;
        _trailPoints[at] = point;
        _trailTimes[at] = _time;
        trail.Count++;
    }

    private void ExpireTrail(ref Trail trail)
    {
        var index = (int)Unsafe.ByteOffset(ref _trails[0], ref trail) / Unsafe.SizeOf<Trail>();
        while (trail.Count > 0 && _time - _trailTimes[index * MaxTrailPoints + trail.Head] > trail.Life)
        {
            trail.Head = (trail.Head + 1) % MaxTrailPoints;
            trail.Count--;
        }
    }
}
