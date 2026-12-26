//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A pool of playing 3D effects: every particle, emitter run, instance and trail lives in a
//  fixed array sized at construction, so playing, simulating and drawing never allocate.
//
//  An instance is one Play of an effect. Each of the effect's root emitters becomes a run (its
//  emission state and transform); sub-emitters start more runs, at a particle's birth (the run
//  follows the particle) or death (the run stays where it died). Particles keep their slot for
//  life (birth runs and trails follow them by slot + id) and live in their run's simulation
//  space: the run's local space (they move with the effect) or world space.
//
//  VfxSystem3D is the static, game-wide world; the editor preview and tests make their own.
//

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ;

public readonly struct VfxHandle3D
{
    internal readonly int Index;
    internal readonly uint Version;
    internal VfxHandle3D(int index, uint version) { Index = index; Version = version; }
    public bool IsValid => Version != 0;
    public static readonly VfxHandle3D Invalid = default;
}

public readonly record struct VfxParticleState3D(Vector3 Position, Vector3 Velocity, float Age, float Lifetime, int Emitter, float Size = 0f);

// One playing effect as a tool sees it: how many of its particles are drawn now, their quads'
// area together (m², without what `hollow` leaves open), its trails, and where it plays.
public readonly record struct VfxInstanceState3D(Vfx3D Effect, VfxHandle3D Handle, int Drawn, float Area, int Trails, Vector3 At);

public sealed partial class VfxWorld3D : IDisposable
{
    // Nothing of any world is drawn, nor what Shapes3D is told is an effect (Shapes3D.Effect); all of it goes on
    // (tools: the film's pictures without effects). Set between frames.
    public static bool Undrawn;
    public bool Blank;              // the same, this world alone

    public const int MaxTrailPoints = 32;
    private const int MaxSubDepth = 3;
    private const float MaxStep = 0.1f;

    private struct Particle
    {
        public Vector3 Position, Velocity, Total;   // simulation space; Total: last step's whole velocity
        public Vector3 Rotation;                    // radians; Z is a billboard's roll
        public Vector3 StartSize;
        public Vector4 StartColor;
        public float Age, Lifetime, NoiseSize;      // Age below 0: waits to be born (particleDelay), so long yet
        public float Strength;                      // its play's or burst's, 0..1
        public uint Seed, Id, Birth;
        public int Run;                             // -1: free
        public int Trail;                           // -1: none
        public Vector4 Contact;                     // collision (world): the surface ahead, centers' plane (n, d) in world space
        public float NextQuery;                     // collision (world): age of the next look ahead
        public bool HasContact;
    }

    [InlineArray(Vfx3D.MaxBursts)] private struct BurstClock { private float _element; }
    [InlineArray(Vfx3D.MaxBursts)] private struct BurstCount { private int _element; }
    [InlineArray(Vfx3D.MaxPlanes)] private struct RunPlanes { private Vector4 _element; }

    private struct Run
    {
        public int Instance;                        // -1: free
        public int Emitter;
        public int Depth;
        public VfxSpace3D Space;
        public int ParentSlot;                      // birth sub-emitters: the particle they follow
        public uint ParentId;
        public Matrix4x4 Local;                     // run space relative to its parent frame
        public Matrix4x4 World, Inverse;
        public Vector3 Origin, PreviousOrigin, Velocity;
        public Vector3 GravityInSpace;              // world gravity (per unit modifier) in simulation space
        public float Time, Delay;
        public double RateCredit, DistanceCredit;
        public BurstClock BurstNext;
        public BurstCount BurstDone;
        public int Particles, Trails;
        public int Waiting;                         // of its particles, those not born yet
        public float Strength;                      // what `byStrength` picks by: the play's, the last burst's, its parent particle's
        public bool Emitting, Moved;
        public bool Started;                        // has emitted (its first frame's time-0 bursts are born at age 0)
        public uint Random;
        // What a sub-emitter's particles take from the particle that started it.
        public Vector4 InheritColor;
        public float InheritSize, InheritLifetime;
        public Vector3 InheritRotation;
        public RunPlanes Planes;                    // collision (planes): (n, d) in simulation space
        public int PlaneCount;
        // A held play's run: the burst it stands for (Hold, Burst). A played one's are its instance's.
        public Matrix4x4 BurstTransform;
        public Vector4 BurstTint;
    }

    private struct Instance
    {
        public Vfx3D? Effect;
        public int Revision;
        public Matrix4x4 Transform;
        public Vector4 Tint;
        public float SizeScale;                     // every particle's start size times this (Play's sizeScale)
        public uint Version;
        public int Runs;
        public uint HiddenEmitters;                 // bit i: emitter i not drawn (SetHiddenEmitters)
        public bool Active;
        public bool Held;                           // Hold: emits only what Burst asks for
    }

    private struct Trail
    {
        public int Run;                             // -1: free
        public int Particle;                        // -1: orphaned (its particle died; points fade out)
        public uint ParticleId;
        public int Head, Count;                     // ring of MaxTrailPoints
        public float Life;                          // seconds a point lives
        public Vector4 Color;                       // the particle's last color and size (orphans)
        public float Size, Strength;
        public bool World;                          // points in world space (else the run's space)
    }

    // The burst's axes, as a particle of a held play keeps them that lies in its emitter's own plane (Aligned).
    private struct Axes { public Vector3 X, Y, Z; }

    private readonly Particle[] _particles;
    private readonly Axes[] _axes;                  // by particle
    private readonly int[] _freeParticles;
    private int _freeParticleCount, _particleHigh;
    private readonly Run[] _runs;
    private int _runHigh;
    private readonly Instance[] _instances;
    private readonly Trail[] _trails;
    private readonly Vector3[] _trailPoints;
    private readonly float[] _trailTimes;
    private int _trailHigh;
    private uint _random;
    private uint _nextId, _nextBirth;
    private float _time;
    private int _filterInstance = -1;
    private int _checkedRevision;
    private bool _disposed;

    public int MaxParticles => _particles.Length;
    public int MaxRuns => _runs.Length;
    public int MaxInstances => _instances.Length;
    public int MaxTrails => _trails.Length;
    public int ParticleCount { get; private set; }
    public int RunCount { get; private set; }
    public int InstanceCount { get; private set; }
    public int TrailCount { get; private set; }
    public int PeakParticles { get; private set; }
    public long DroppedParticles { get; private set; }     // births refused: pool or maxParticles full
    public long DroppedPlays { get; private set; }         // plays refused: no free instance or run
    public long DroppedTrails { get; private set; }        // particles that went without a trail: the pool full of live trails
    public long RecycledTrails { get; private set; }       // fading trails (their particle dead) whose slot a new trail took
    public double LastUpdateMs { get; private set; }
    public double LastDrawMs { get; private set; }
    public float Time => _time;

    public VfxWorld3D(int maxParticles = 16384, int maxRuns = 1024, int maxInstances = 256, int maxTrails = 1024, uint seed = 0x2545F491u)
    {
        if (maxParticles is < 1 or > 1_000_000 || maxRuns is < 1 or > 65536 || maxInstances is < 1 or > 65536 || maxTrails is < 0 or > 65536)
            throw new ArgumentOutOfRangeException(nameof(maxParticles));
        _particles = new Particle[maxParticles];
        _axes = new Axes[maxParticles];
        _freeParticles = new int[maxParticles];
        _runs = new Run[maxRuns];
        _instances = new Instance[maxInstances];
        _trails = new Trail[maxTrails];
        _trailPoints = new Vector3[maxTrails * MaxTrailPoints];
        _trailTimes = new float[maxTrails * MaxTrailPoints];
        _sort = new SortItem[maxParticles];
        _order = new int[maxParticles];
        _runStart = new int[maxRuns + 1];
        _runOrder = new RunOrder[maxRuns];
        _drawInstances = new VfxParticleInstance3D[maxParticles];
        // Every trail of the pool at its longest, and room for ribbons.
        MaxTrailVertices = maxTrails == 0 ? 0 : Math.Min(maxTrails * (MaxTrailPoints + 1) * 2 + 4096, 1 << 20);
        for (var i = 0; i < _particles.Length; i++) _particles[i].Run = -1;
        for (var i = 0; i < _runs.Length; i++) _runs[i].Instance = -1;
        for (var i = 0; i < _trails.Length; i++) _trails[i].Run = -1;
        for (var i = 0; i < _instances.Length; i++) _instances[i].Version = 1;
        _random = seed != 0 ? seed : 1u;
        WarmSorts();
    }

    // ---- playing ----

    public VfxHandle3D Play(Vfx3D? effect, Vector3 position) => Play(effect, Matrix4x4.CreateTranslation(position), Vector4.One);
    public VfxHandle3D Play(Vfx3D? effect, Vector3 position, Quaternion rotation) =>
        Play(effect, Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position), Vector4.One);

    // transform: the effect's frame (row vectors, translation last); its emitters' shapes point
    // along its +Y. tint multiplies every particle's color. A scale in the transform spreads the
    // shapes and the speeds, never the particles (Unity's Shape scaling); sizeScale scales every
    // particle's size too, so transform scale s with sizeScale s is the whole effect at s.
    // strength, 0 to 1: what the file's `byStrength` values pick by, each in its own way.
    public VfxHandle3D Play(Vfx3D? effect, in Matrix4x4 transform, Vector4 tint, float sizeScale = 1f, float strength = 1f) => Start(effect, transform, tint, held: false, sizeScale, strength);

    private static float Share(float strength) => float.IsNaN(strength) ? 1f : Math.Clamp(strength, 0f, 1f);

    private VfxHandle3D Start(Vfx3D? effect, in Matrix4x4 transform, Vector4 tint, bool held, float sizeScale = 1f, float strength = 1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RetireReloadedEffects();
        if (effect == null || effect.Emitters.Length == 0 || !Finite(transform)) return default;
        var index = -1;
        for (var i = 0; i < _instances.Length; i++)
            if (!_instances[i].Active) { index = i; break; }
        if (index < 0) { DroppedPlays++; return default; }

        ref var instance = ref _instances[index];
        instance.Active = true;
        instance.Effect = effect;
        instance.Revision = effect.Revision;
        instance.Transform = transform;
        instance.Tint = tint;
        instance.SizeScale = float.IsFinite(sizeScale) && sizeScale > 0f ? sizeScale : 1f;
        instance.Runs = 0;
        instance.HiddenEmitters = 0;
        instance.Held = held;
        InstanceCount++;

        var prewarm = false;
        for (var e = 0; e < effect.Emitters.Length; e++)
        {
            ref readonly var def = ref effect.Emitters[e];
            if (def.IsSubEmitter != 0) continue;
            var run = StartRun(index, e, 0, Matrix4x4.CreateFromQuaternion(def.Rotation) * Matrix4x4.CreateTranslation(def.Position), Share(strength));
            if (run < 0) continue;
            UpdateRunFrame(ref _runs[run], 0f);
            prewarm |= !held && def.Prewarm != 0 && def.Looping != 0;
        }
        if (instance.Runs == 0)
        {
            FreeInstance(index);
            DroppedPlays++;
            return default;
        }
        if (prewarm) Prewarm(index);
        return new VfxHandle3D(index, instance.Version);
    }

    // One play for many small bursts (Unity's ParticleSystem.Emit): it emits nothing by itself and lives
    // until Stop or Kill. Each Burst throws out its root emitters' bursts once, as if the effect were
    // played there in that tint, without a run, a draw and a place in the pool for each. Only
    // emitters that simulate in the world: their particles stay where they were born.
    // All bursts of an emitter share its run, so what a particle asks of the emitter's place later on
    // (orbits, radial speed, speeds and forces in local space, collision planes) is the last burst's. The way
    // it is turned (alignment local) stays its own burst's.
    // An emitter with sub-emitters has a run for each burst instead, while its particles live: what
    // they start has the place and the tint of the burst they came from.
    public VfxHandle3D Hold(Vfx3D? effect) => Start(effect, Matrix4x4.Identity, Vector4.One, held: true);

    public void Burst(VfxHandle3D handle, in Matrix4x4 transform, Vector4 tint, float strength = 1f)
    {
        if (!IsPlaying(handle) || !_instances[handle.Index].Held || !Finite(transform)) return;
        var effect = _instances[handle.Index].Effect!;
        var runHigh = _runHigh;
        for (var h = 0; h < runHigh; h++)
        {
            // Those that emit at the root are the held ones; a burst's own never do, they only wait for their particles.
            if (_runs[h].Instance != handle.Index || _runs[h].Depth != 0 || !_runs[h].Emitting || _runs[h].Space != VfxSpace3D.World) continue;
            ref readonly var e = ref effect.Emitters[_runs[h].Emitter];
            var r = h;
            if (e.Has(VfxModules3D.SubEmitters))
            {
                r = StartRun(handle.Index, _runs[h].Emitter, 0, _runs[h].Local, Share(strength));
                if (r < 0) { DroppedPlays++; continue; }
                _runs[r].Emitting = false;
            }
            ref var run = ref _runs[r];
            run.BurstTransform = transform;
            run.BurstTint = tint;
            run.InheritColor = tint;
            run.Strength = Share(strength);
            run.Moved = false;          // it is put there, it doesn't move there: no velocity
            UpdateRunFrame(ref run, 0f);
            for (var b = 0; b < e.BurstCount; b++)
            {
                ref readonly var burst = ref e.Bursts[b];
                if (burst.Probability < 1f && VfxMath3D.NextFloat(ref run.Random) >= burst.Probability) continue;
                SpawnBurst(r, burst.Count(VfxMath3D.NextFloat(ref run.Random), run.Strength), 0f);
            }
        }
    }

    public bool IsPlaying(VfxHandle3D handle)
    {
        if (!Valid(handle)) return false;
        ref readonly var instance = ref _instances[handle.Index];
        return instance.Effect?.Revision == instance.Revision;
    }

    public void SetTransform(VfxHandle3D handle, in Matrix4x4 transform)
    {
        if (Valid(handle) && Finite(transform)) _instances[handle.Index].Transform = transform;
    }

    public void SetTransform(VfxHandle3D handle, Vector3 position, Quaternion rotation) =>
        SetTransform(handle, Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position));

    // A vector shape (silhouette) never fades: the tint's alpha sizes it instead (Draw).
    public void SetTint(VfxHandle3D handle, Vector4 tint)
    {
        if (Valid(handle)) _instances[handle.Index].Tint = tint;
    }

    // Emitters of one play left out of Draw (bit i: the effect's emitter i, Vfx3D.MaxEmitters
    // fit). They simulate as ever: their particles live, collide and start their sub-emitters on
    // time (which keep their own bits); only their particles and trails aren't drawn. An editor's
    // preview hides emitters this way. Play starts with none hidden.
    public void SetHiddenEmitters(VfxHandle3D handle, uint mask)
    {
        if (Valid(handle)) _instances[handle.Index].HiddenEmitters = mask;
    }

    public uint GetHiddenEmitters(VfxHandle3D handle) => Valid(handle) ? _instances[handle.Index].HiddenEmitters : 0u;

    // Stops emitting; what is alive plays out (Unity's StopEmitting), but for the held particles,
    // which end now: a particle of a looping emitter that only bursts (no rate over time or
    // distance) and lives the whole loop or longer is a glow kept on while the effect plays, one
    // burst a loop. It has nothing to play out; left alone it would hang where the effect stopped
    // for its whole lifetime. What still waits to be born (particleDelay) never is. The handle ends once the last particle and trail are gone.
    public void Stop(VfxHandle3D handle)
    {
        if (!Valid(handle)) return;
        for (var r = 0; r < _runHigh; r++)
            if (_runs[r].Instance == handle.Index) _runs[r].Emitting = false;
        var effect = _instances[handle.Index].Effect;
        if (effect == null) return;
        for (var i = 0; i < _particleHigh; i++)
        {
            ref var p = ref _particles[i];
            if (p.Run < 0 || _runs[p.Run].Instance != handle.Index) continue;
            if (p.Age < 0f || Held(effect.Emitters[_runs[p.Run].Emitter], p.Lifetime)) KillParticle(i, died: false);
        }
    }

    private static bool Held(in VfxEmitter3D e, float lifetime) =>
        e.Looping != 0 && lifetime >= e.Duration &&
        Zero(e.Curves[(int)VfxCurveId3D.RateOverTime]) && Zero(e.Curves[(int)VfxCurveId3D.RateOverDistance]);

    // A MinMaxCurve that is 0 everywhere (a curve mode is its multiplier A times the curve).
    private static bool Zero(in VfxCurve3D c) => c.A == 0f && (c.Mode != VfxValueMode3D.TwoConstants || c.B == 0f);

    // Removes the instance and everything it has alive now.
    public void Kill(VfxHandle3D handle)
    {
        if (Valid(handle)) KillInstance(handle.Index);
    }

    public void Clear()
    {
        for (var i = 0; i < _instances.Length; i++)
            if (_instances[i].Active) KillInstance(i);
    }

    // A repeatable preview starts with the same slot order, noise clock and random stream.
    // Keep instance versions so handles from an earlier play stay invalid.
    public void Reset(uint seed)
    {
        Clear();
        _freeParticleCount = _particleHigh = _runHigh = _trailHigh = 0;
        _time = 0f;
        _nextBirth = _nextId = 0;
        BeginCollisionUpdate();
        EndCollisionUpdate();
        _random = seed != 0 ? seed : 1u;
        ResetStats();
    }

    // Peak and dropped counts from now on (an editor preview counts each play of its own).
    public void ResetStats()
    {
        PeakParticles = ParticleCount;
        DroppedParticles = 0;
        DroppedPlays = 0;
        DroppedTrails = 0;
        RecycledTrails = 0;
        DroppedTrailStrips = 0;
        Collisions = 0;
    }

    // Live particles (tests and diagnostics): world position and velocity, and size (its x) now.
    public int CopyParticles(Span<VfxParticleState3D> into)
    {
        var n = 0;
        for (var i = 0; i < _particleHigh && n < into.Length; i++)
        {
            ref var p = ref _particles[i];
            if (p.Run < 0 || p.Age < 0f) continue;
            ref var run = ref _runs[p.Run];
            var world = Space(run) == VfxSpace3D.World;
            into[n++] = new VfxParticleState3D(
                world ? p.Position : Vector3.Transform(p.Position, run.World),
                world ? p.Total : Vector3.TransformNormal(p.Total, run.World), p.Age, p.Lifetime, run.Emitter,
                ParticleSize(ref p, ref run, run.Instance >= 0 ? _instances[run.Instance].Effect! : null!).X);
        }
        return n;
    }

    // Its particles alive; those that wait to be born (particleDelay) are none yet, in all counts of a play.
    public int CountParticles(VfxHandle3D handle)
    {
        if (!Valid(handle)) return 0;
        var n = 0;
        for (var r = 0; r < _runHigh; r++)
            if (_runs[r].Instance == handle.Index) n += _runs[r].Particles - _runs[r].Waiting;
        return n;
    }

    // One emitter's of the play: a host that does something with an effect's own moments (a sound as a burst comes).
    public int CountParticles(VfxHandle3D handle, int emitter)
    {
        if (!Valid(handle)) return 0;
        var n = 0;
        for (var r = 0; r < _runHigh; r++)
            if (_runs[r].Instance == handle.Index && _runs[r].Emitter == emitter) n += _runs[r].Particles - _runs[r].Waiting;
        return n;
    }

    // The play's particles Draw would draw: those of its emitters that aren't hidden and draw more than trails (tests, diagnostics).
    public int CountDrawnParticles(VfxHandle3D handle)
    {
        if (!Valid(handle)) return 0;
        var n = 0;
        for (var r = 0; r < _runHigh; r++)
            if (_runs[r].Instance == handle.Index && !Hidden(_runs[r]) && _instances[handle.Index].Effect!.Emitters[_runs[r].Emitter].RenderMode != VfxRenderMode3D.None) n += _runs[r].Particles - _runs[r].Waiting;
        return n;
    }

    // Every playing effect (tools: the VFX film counts what an event throws).
    public int CopyInstances(Span<VfxInstanceState3D> into)
    {
        var n = 0;
        for (var i = 0; i < _instances.Length && n < into.Length; i++)
        {
            ref readonly var instance = ref _instances[i];
            if (!instance.Active || instance.Effect == null) continue;
            var drawn = 0;
            for (var r = 0; r < _runHigh; r++)
                if (_runs[r].Instance == i && !Hidden(_runs[r]) && instance.Effect.Emitters[_runs[r].Emitter].RenderMode != VfxRenderMode3D.None) drawn += _runs[r].Particles - _runs[r].Waiting;
            var area = 0f;
            for (var p = 0; p < _particleHigh; p++)
            {
                ref var particle = ref _particles[p];
                if (particle.Run < 0 || particle.Age < 0f || _runs[particle.Run].Instance != i || Hidden(_runs[particle.Run]) || instance.Effect.Emitters[_runs[particle.Run].Emitter].RenderMode == VfxRenderMode3D.None) continue;
                var size = ParticleSize(ref particle, ref _runs[particle.Run], instance.Effect);
                var hollow = Hollow(ref particle, instance.Effect.Emitters[_runs[particle.Run].Emitter], instance.Effect);
                area += size.X * size.Y * (1f - hollow * hollow);
            }
            var trails = 0;
            for (var t = 0; t < _trails.Length; t++)
                if (_trails[t].Run >= 0 && _runs[_trails[t].Run].Instance == i) trails++;
            into[n++] = new VfxInstanceState3D(instance.Effect, new VfxHandle3D(i, instance.Version), drawn, area, trails, instance.Transform.Translation);
        }
        return n;
    }

    private bool Hidden(in Run run) => (_instances[run.Instance].HiddenEmitters & (1u << run.Emitter)) != 0;

    // ---- simulation ----

    public void Update(float seconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RetireReloadedEffects();
        if (!float.IsFinite(seconds) || seconds <= 0f) return;
        var start = Stopwatch.GetTimestamp();
        seconds = MathF.Min(seconds, 0.25f);
        BeginCollisionUpdate();
        while (seconds > 0f)
        {
            var step = MathF.Min(seconds, MaxStep);
            Step(step);
            seconds -= step;
        }
        EndCollisionUpdate();
        LastUpdateMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private void Prewarm(int instance)
    {
        // One whole cycle of the longest looping root emitter, at 30 Hz, this instance alone.
        var effect = _instances[instance].Effect!;
        var duration = 0f;
        foreach (ref readonly var e in effect.Emitters.AsSpan())
            if (e.IsSubEmitter == 0 && e.Looping != 0 && e.Prewarm != 0) duration = MathF.Max(duration, e.Duration);
        var steps = Math.Min(300, (int)MathF.Ceiling(duration * 30f));
        _filterInstance = instance;
        for (var i = 0; i < steps; i++) Step(duration / steps);
        _filterInstance = -1;
    }

    // A paused preview can draw or replace an effect without ever stepping. An old run
    // indexes the previous emitter array, which may be longer than the reimported one.
    // Only scan the instance pool when an asset has actually loaded.
    private void RetireReloadedEffects()
    {
        var revision = Vfx3D.LatestRevision;
        if (revision == _checkedRevision) return;
        _checkedRevision = revision;
        for (var i = 0; i < _instances.Length; i++)
        {
            ref var instance = ref _instances[i];
            if (instance.Active && (instance.Effect == null || instance.Effect.Revision != instance.Revision))
                KillInstance(i);
        }
    }

    private void Step(float dt)
    {
        if (_filterInstance < 0) _time += dt;

        for (var r = 0; r < _runHigh; r++)
        {
            ref var run = ref _runs[r];
            if (run.Instance < 0 || !Included(run.Instance)) continue;
            UpdateRunFrame(ref run, dt);
        }

        for (var i = 0; i < _particleHigh; i++)
        {
            ref var p = ref _particles[i];
            if (p.Run < 0 || !Included(_runs[p.Run].Instance)) continue;
            var waited = p.Age < 0f;
            if (!StepParticle(ref p, dt)) KillParticle(i, true);
            else if (waited) { if (p.Age >= 0f) Awake(i, ref p); }
            else if (p.Trail >= 0) RecordTrail(ref p);
        }

        for (var t = 0; t < _trailHigh; t++)
        {
            ref var trail = ref _trails[t];
            if (trail.Run < 0 || !Included(_runs[trail.Run].Instance)) continue;
            ExpireTrail(ref trail);
            if (trail.Particle < 0 && trail.Count == 0) FreeTrail(t);
        }

        var runHigh = _runHigh;     // runs started this step emit next step
        for (var r = 0; r < runHigh; r++)
        {
            ref var run = ref _runs[r];
            if (run.Instance < 0 || !Included(run.Instance)) continue;
            Emit(r, dt);
        }

        for (var r = 0; r < _runHigh; r++)
        {
            ref var run = ref _runs[r];
            if (run.Instance < 0 || !Included(run.Instance)) continue;
            if (!run.Emitting && run.Particles == 0 && run.Trails == 0) FreeRun(r);
        }
        while (_runHigh > 0 && _runs[_runHigh - 1].Instance < 0) _runHigh--;
        while (_particleHigh > 0 && _particles[_particleHigh - 1].Run < 0) _particleHigh--;
        while (_trailHigh > 0 && _trails[_trailHigh - 1].Run < 0) _trailHigh--;
        if (ParticleCount > PeakParticles) PeakParticles = ParticleCount;
    }

    private bool Included(int instance) => _filterInstance < 0 || instance == _filterInstance;

    private static VfxSpace3D Space(in Run run) => run.Space;

    // ---- runs ----

    private int StartRun(int instance, int emitter, int depth, in Matrix4x4 local, float strength)
    {
        var index = -1;
        for (var i = 0; i < _runs.Length; i++)
            if (_runs[i].Instance < 0) { index = i; break; }
        if (index < 0) return -1;
        ref readonly var def = ref _instances[instance].Effect!.Emitters[emitter];
        ref var run = ref _runs[index];
        run = default;
        run.Instance = instance;
        run.Emitter = emitter;
        run.Depth = depth;
        run.Space = def.SimulationSpace;
        run.ParentSlot = -1;
        run.Local = local;
        run.Emitting = true;
        run.Random = MathF3Seed(ref _random);
        run.InheritColor = Vector4.One;
        run.InheritSize = 1f;
        run.InheritLifetime = 1f;
        run.Strength = strength;
        run.BurstTransform = Matrix4x4.Identity;
        run.BurstTint = Vector4.One;
        var effect = _instances[instance].Effect!;
        run.Delay = VfxMath3D.Evaluate(def.Curves[(int)VfxCurveId3D.StartDelay], effect.Curves, 0f, VfxMath3D.NextFloat(ref run.Random), run.Strength);
        for (var b = 0; b < def.BurstCount; b++) run.BurstNext[b] = def.Bursts[b].Time;
        _instances[instance].Runs++;
        RunCount++;
        if (index >= _runHigh) _runHigh = index + 1;
        return index;
    }

    private static uint MathF3Seed(ref uint state)
    {
        var s = VfxMath3D.Next(ref state);
        return s != 0 ? s : 1u;
    }

    private void FreeRun(int index)
    {
        ref var run = ref _runs[index];
        var instance = run.Instance;
        run.Instance = -1;
        RunCount--;
        if (--_instances[instance].Runs <= 0) FreeInstance(instance);
    }

    private void FreeInstance(int index)
    {
        if (index < 0) return;
        ref var instance = ref _instances[index];
        if (!instance.Active) return;
        instance.Active = false;
        instance.Effect = null;
        instance.Runs = 0;
        if (++instance.Version == 0) instance.Version = 1;
        InstanceCount--;
    }

    private void KillInstance(int index)
    {
        for (var i = 0; i < _particleHigh; i++)
        {
            ref var p = ref _particles[i];
            if (p.Run >= 0 && _runs[p.Run].Instance == index) KillParticle(i, false);
        }
        for (var t = 0; t < _trailHigh; t++)
            if (_trails[t].Run >= 0 && _runs[_trails[t].Run].Instance == index) FreeTrail(t);
        for (var r = 0; r < _runHigh; r++)
            if (_runs[r].Instance == index) { _runs[r].Instance = -1; RunCount--; }
        FreeInstance(index);
    }

    private bool Valid(VfxHandle3D handle) =>
        !_disposed && handle.Version != 0 && (uint)handle.Index < (uint)_instances.Length &&
        _instances[handle.Index].Active && _instances[handle.Index].Version == handle.Version;

    // The effect's frame a run is under: where it plays, or where its burst was.
    private Matrix4x4 EffectTransform(in Run run)
    {
        ref readonly var instance = ref _instances[run.Instance];
        return instance.Held ? run.BurstTransform : instance.Transform;
    }

    private void UpdateRunFrame(ref Run run, float dt)
    {
        ref var instance = ref _instances[run.Instance];
        var transform = EffectTransform(run);
        if (run.ParentSlot >= 0)
        {
            ref var parent = ref _particles[run.ParentSlot];
            if (parent.Run >= 0 && parent.Id == run.ParentId)
                run.World = run.Local * Matrix4x4.CreateTranslation(ParticleWorld(ref parent));
            else
            {
                run.ParentSlot = -1;
                run.Emitting = false;       // Unity: a birth sub-emitter stops with its particle
            }
        }
        else if (run.Depth == 0)
            run.World = run.Local * transform;
        if (!Matrix4x4.Invert(run.World, out run.Inverse)) run.Inverse = Matrix4x4.Identity;

        run.PreviousOrigin = run.Moved ? run.Origin : run.World.Translation;
        run.Origin = run.World.Translation;
        run.Velocity = dt > 0f && run.Moved ? (run.Origin - run.PreviousOrigin) / dt : Vector3.Zero;
        run.Moved = true;
        var gravity = new Vector3(0f, -VfxMath3D.Gravity, 0f);
        run.GravityInSpace = run.Space == VfxSpace3D.World ? gravity : Vector3.TransformNormal(gravity, run.Inverse);

        // Collision planes: given in the effect's space, kept in the run's simulation space.
        ref readonly var e = ref instance.Effect!.Emitters[run.Emitter];
        run.PlaneCount = 0;
        if (e.Has(VfxModules3D.Collision) && e.CollisionType == VfxCollisionType3D.Planes)
        {
            for (var k = 0; k < e.PlaneCount; k++)
            {
                var point = Vector3.Transform(e.Planes[k].Point, transform);
                var normal = Vector3.TransformNormal(e.Planes[k].Normal, transform);
                if (run.Space == VfxSpace3D.Local)
                {
                    point = Vector3.Transform(point, run.Inverse);
                    normal = Vector3.TransformNormal(normal, run.Inverse);
                }
                if (normal.LengthSquared() < 1e-12f) continue;
                normal = Vector3.Normalize(normal);
                run.Planes[run.PlaneCount++] = new Vector4(normal, Vector3.Dot(normal, point));
            }
        }
    }

    // Its particles stay where a burst left them while the run goes on to the next: each keeps its burst's axes.
    private bool Aligned(in Run run, in VfxEmitter3D e) =>
        run.Depth == 0 && run.Space == VfxSpace3D.World && e.Alignment == VfxAlignment3D.Local && _instances[run.Instance].Held;

    private Vector3 ParticleWorld(ref Particle p)
    {
        ref var run = ref _runs[p.Run];
        return run.Space == VfxSpace3D.World ? p.Position : Vector3.Transform(p.Position, run.World);
    }

    private static bool Finite(in Matrix4x4 m)
    {
        var values = MemoryMarshal.CreateReadOnlySpan(in m.M11, 16);
        foreach (var v in values) if (!float.IsFinite(v)) return false;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Clear();
        DisposeGraphics();
        _disposed = true;
    }
}
