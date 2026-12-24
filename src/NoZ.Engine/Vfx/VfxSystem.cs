//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

public struct VfxHandle
{
    public uint Id;
    public uint Version;

    public static readonly VfxHandle Invalid = default;
}

public static class VfxSystem
{
    private const int MaxParticles = 4096;
    private const int MaxEmitters = 2024;
    private const int MaxInstances = 256;

    public static Vector2 GravityDirection = new Vector2(0f, 1f);

    private struct Particle
    {
        public Vector2 Position;
        public Vector2 Velocity;
        public Vector2 Direction;
        public Vector2 GravityVelocity;
        public float RotationSpeedStart;
        public float RotationSpeedEnd;
        public Color ColorStart;
        public Color ColorEnd;
        public float SizeStart;
        public float SizeEnd;
        public float OpacityStart;
        public float OpacityEnd;
        public float SpeedStart;
        public float SpeedEnd;
        public float Lifetime;
        public float Elapsed;
        public float Rotation;
        public float GravityStart;
        public float GravityEnd;
        public ushort EmitterIndex;
        public bool WorldSpace;
        public bool AlignToDirection;
        public float SpawnAngle;
        public VfxFrameMode FrameMode;
        public int FixedFrame;
    }

    private struct Emitter
    {
        public int DefIndex;
        public Vfx Vfx;
        public float RateStart;
        public float RateEnd;
        public float InvDuration;
        public float Elapsed;
        public float Duration;
        public float Accumulator;
        public ushort InstanceIndex;
        public int ParticleCount;
    }

    private struct Instance
    {
        public Vfx Vfx;
        public Matrix3x2 Transform;
        public float Depth;
        public ushort Layer;
        public int EmitterCount;
        public bool Loop;
        public uint Version;
        public Shader Shader;
        public Color OverlayColor;
    }

    private static Particle[] _particles = null!;
    private static bool[] _particleValid = null!;
    private static int _particleCount;

    private static Emitter[] _emitters = null!;
    private static bool[] _emitterValid = null!;
    private static int _emitterCount;

    private static Instance[] _instances = null!;
    private static bool[] _instanceValid = null!;
    private static int _instanceCount;

    public static Shader? Shader { get; set; }

    public static int ActiveInstanceCount => _instanceCount;

    public static void Init()
    {
        _particles = new Particle[MaxParticles];
        _particleValid = new bool[MaxParticles];
        _particleCount = 0;

        _emitters = new Emitter[MaxEmitters];
        _emitterValid = new bool[MaxEmitters];
        _emitterCount = 0;

        _instances = new Instance[MaxInstances];
        _instanceValid = new bool[MaxInstances];
        _instanceCount = 0;

        // Start versions at 1 so a default VfxHandle (all zeros) is always invalid
        for (int i = 0; i < MaxInstances; i++)
            _instances[i].Version = 1;
    }

    public static void Shutdown()
    {
        _particles = null!;
        _particleValid = null!;
        _emitters = null!;
        _emitterValid = null!;
        _instances = null!;
        _instanceValid = null!;
        Shader = null;
    }

    public static VfxHandle Play(Vfx? vfx, Vector2 position, float depth = 0f, int layer = 0, Shader? shader = null) =>
        Play(vfx, Matrix3x2.CreateTranslation(position), depth, layer, shader);

    public static VfxHandle Play(Vfx? vfx, Matrix3x2 transform, float depth = 0f, int layer = 0, Shader? shader = null)
    {
        var resolvedShader = shader ?? Shader;
        if (vfx == null || vfx.EmitterDefs.Length == 0 || resolvedShader == null)
            return VfxHandle.Invalid;

        var instanceIndex = AllocInstance();
        if (instanceIndex < 0)
            return VfxHandle.Invalid;

        ref var instance = ref _instances[instanceIndex];
        instance.Vfx = vfx;
        instance.Transform = transform;
        instance.Depth = depth;
        instance.Layer = (ushort)layer;
        instance.EmitterCount = 0;
        instance.Loop = vfx.Loop;
        instance.Shader = resolvedShader;

        for (var i = 0; i < vfx.EmitterDefs.Length; i++)
        {
            var emitterIndex = AllocEmitter();
            if (emitterIndex < 0)
                break;

            ref var emitter = ref _emitters[emitterIndex];
            ref var def = ref vfx.EmitterDefs[i];

            emitter.Vfx = vfx;
            emitter.DefIndex = i;
            emitter.Elapsed = 0f;
            emitter.Duration = GetRandom(def.Duration);
            emitter.Accumulator = 0f;
            emitter.InstanceIndex = (ushort)instanceIndex;
            emitter.ParticleCount = 0;

            InitEmitterRate(ref emitter, ref def);

            instance.EmitterCount++;

            // Burst particles
            var burstCount = Random.Shared.Next(def.Burst.Min, Math.Max(def.Burst.Min, def.Burst.Max) + 1);
            for (var b = 0; b < burstCount; b++)
                EmitParticle(emitterIndex);
        }

        return new VfxHandle { Id = (uint)instanceIndex, Version = instance.Version };
    }

    public static void Stop(ref VfxHandle handle)
    {
        Stop(handle);
        handle = VfxHandle.Invalid;
    }

    public static void Stop(VfxHandle handle)
    {
        var instance = GetInstance(handle);
        if (instance < 0)
            return;

        _instances[instance].Loop = false;

        // Stop all emitters but let existing particles live
        for (var i = 0; i < MaxEmitters; i++)
        {
            if (!_emitterValid[i])
                continue;

            if (_emitters[i].InstanceIndex == instance)
            {
                _emitters[i].RateStart = 0f;
                _emitters[i].RateEnd = 0f;
            }
        }
    }

    public static void Kill(VfxHandle handle)
    {
        var instance = GetInstance(handle);
        if (instance < 0)
            return;

        for (var i = 0; i < MaxParticles; i++)
        {
            if (!_particleValid[i])
                continue;

            if (!_emitterValid[_particles[i].EmitterIndex])
                continue;

            if (_emitters[_particles[i].EmitterIndex].InstanceIndex == instance)
                FreeParticle(i);
        }

        for (var i = 0; i < MaxEmitters; i++)
        {
            if (!_emitterValid[i])
                continue;

            if (_emitters[i].InstanceIndex == instance)
                FreeEmitter(i);
        }
    }

    public static bool IsPlaying(VfxHandle handle) =>
        GetInstance(handle) >= 0;

    public static void SetTransform(VfxHandle handle, Matrix3x2 transform)
    {
        var instance = GetInstance(handle);
        if (instance < 0)
            return;

        _instances[instance].Transform = transform;
    }

    public static void SetTransform(VfxHandle handle, Vector2 position)
    {
        SetTransform(handle, Matrix3x2.CreateTranslation(position));
    }

    public static void SetOverlayColor(VfxHandle handle, Color color)
    {
        var instance = GetInstance(handle);
        if (instance < 0)
            return;

        _instances[instance].OverlayColor = color;
    }

    public static void Clear()
    {
        for (var i = 0; i < MaxParticles; i++)
        {
            if (_particleValid[i])
                FreeParticle(i);
        }

        for (var i = 0; i < MaxEmitters; i++)
        {
            if (_emitterValid[i])
                FreeEmitter(i);
        }

        for (var i = 0; i < MaxInstances; i++)
        {
            if (_instanceValid[i])
                FreeInstance(i);
        }
    }

    public static void Update()
    {
        UpdateEmitters();
        SimulateParticles();
    }

    public static void Draw() => DrawInternal();

    private static void DrawInternal()
    {
        if (_particleCount == 0)
            return;

        using (Graphics.PushState())
        {
            Graphics.SetBlendMode(BlendMode.Alpha);

            for (var i = 0; i < MaxParticles; i++)
            {
                if (!_particleValid[i])
                    continue;

                ref var p = ref _particles[i];

                if (!_emitterValid[p.EmitterIndex])
                    continue;

                ref var e = ref _emitters[p.EmitterIndex];

                if (!_instanceValid[e.InstanceIndex])
                    continue;

                ref var instance = ref _instances[e.InstanceIndex];
                ref var pdef = ref e.Vfx.EmitterDefs[e.DefIndex].Particle;
                if (pdef.Sprite == null) continue;

                var t = p.Elapsed / p.Lifetime;
                var size = MathEx.Mix(p.SizeStart, p.SizeEnd, EvaluateCurve(ref pdef.Size.Lut, t));
                var opacity = MathEx.Mix(p.OpacityStart, p.OpacityEnd, EvaluateCurve(ref pdef.Opacity.Lut, t));
                var col = Color.Mix(p.ColorStart, p.ColorEnd, EvaluateCurve(ref pdef.Color.Lut, t));

                var drawRotation = p.Rotation;
                if (p.AlignToDirection)
                {
                    drawRotation += p.Velocity.LengthSquared() > 0.0001f
                        ? MathF.Atan2(p.Velocity.Y, p.Velocity.X)
                        : p.SpawnAngle;
                }

                var particleTransform =
                    Matrix3x2.CreateScale(size) *
                    Matrix3x2.CreateRotation(drawRotation) *
                    Matrix3x2.CreateTranslation(p.Position);

                if (!p.WorldSpace)
                    particleTransform *= instance.Transform;

                Graphics.SetShader(instance.Shader);
                Graphics.SetLayer(instance.Layer);
                Graphics.SetColor(col.WithAlpha(opacity));
                Graphics.SetOverlayColor(instance.OverlayColor);
                Graphics.SetSortGroup((int)instance.Depth);
                Graphics.SetTransform(particleTransform);
                var frame = p.FrameMode == VfxFrameMode.Random
                    ? Math.Min(p.FixedFrame, pdef.Sprite.FrameCount - 1)
                    : Math.Min((int)(t * pdef.Sprite.FrameCount), pdef.Sprite.FrameCount - 1);
                Graphics.Draw(pdef.Sprite, pdef.Sort, frame: frame);
            }
        }
    }

    private static void UpdateEmitters()
    {
        if (_emitterCount == 0)
            return;

        var dt = Time.DeltaTime;

        for (var i = 0; i < MaxEmitters; i++)
        {
            if (!_emitterValid[i])
                continue;

            ref var e = ref _emitters[i];

            e.Elapsed += dt;

            if (e.Elapsed >= e.Duration)
            {
                if (_instanceValid[e.InstanceIndex] && _instances[e.InstanceIndex].Loop)
                {
                    ref var def = ref e.Vfx.EmitterDefs[e.DefIndex];
                    e.Elapsed = 0f;
                    e.Accumulator = 0f;
                    e.Duration = GetRandom(def.Duration);
                    InitEmitterRate(ref e, ref def);

                    var burstCount = Random.Shared.Next(def.Burst.Min, Math.Max(def.Burst.Min, def.Burst.Max) + 1);
                    for (var b = 0; b < burstCount; b++)
                        EmitParticle(i);
                }
                else
                {
                    if (e.ParticleCount == 0)
                        FreeEmitter(i);
                }
                continue;
            }

            var t = e.Elapsed * e.InvDuration;
            ref var rateDef = ref e.Vfx.EmitterDefs[e.DefIndex].Rate;
            var timePerParticle = MathEx.Mix(e.RateStart, e.RateEnd, EvaluateCurve(ref rateDef.Lut, t));

            if (timePerParticle > 0.0000001f)
            {
                e.Accumulator += dt;
                while (e.Accumulator >= timePerParticle)
                {
                    EmitParticle(i);
                    e.Accumulator -= timePerParticle;
                }
            }
        }
    }

    private static void SimulateParticles()
    {
        if (_particleCount == 0)
            return;

        var dt = Time.DeltaTime;

        for (var i = 0; i < MaxParticles; i++)
        {
            if (!_particleValid[i])
                continue;

            ref var p = ref _particles[i];
            p.Elapsed += dt;

            if (p.Elapsed >= p.Lifetime)
            {
                FreeParticle(i);
                continue;
            }

            ref var e = ref _emitters[p.EmitterIndex];
            ref var pdef = ref e.Vfx.EmitterDefs[e.DefIndex].Particle;

            var t = p.Elapsed / p.Lifetime;

            var speedCurveT = EvaluateCurve(ref pdef.Speed.Lut, t);
            var gravityCurveT = EvaluateCurve(ref pdef.Gravity.Lut, t);
            var speedNow = MathEx.Mix(p.SpeedStart, p.SpeedEnd, speedCurveT);
            var gravityNow = MathEx.Mix(p.GravityStart, p.GravityEnd, gravityCurveT);

            p.GravityVelocity += GravityDirection * gravityNow * dt;
            var totalVel = p.Direction * speedNow + p.GravityVelocity;

            p.Position += totalVel * dt;
            p.Velocity = totalVel;

            var rotationSpeedT = EvaluateCurve(ref pdef.RotationSpeed.Lut, t);
            var rotationSpeed = MathEx.Mix(p.RotationSpeedStart, p.RotationSpeedEnd, rotationSpeedT);
            p.Rotation += rotationSpeed * dt;
        }
    }

    private static void EmitParticle(int emitterIndex)
    {
        if (_particleCount >= MaxParticles)
            return;

        var particleIndex = AllocParticle();
        if (particleIndex < 0)
            return;

        ref var e = ref _emitters[emitterIndex];
        ref var def = ref e.Vfx.EmitterDefs[e.DefIndex];
        ref var pdef = ref def.Particle;

        if (!_instanceValid[e.InstanceIndex])
            return;

        ref var inst = ref _instances[e.InstanceIndex];

        var spawnOffset = GetSpawnPosition(ref def.Spawn);

        var angle = MathEx.Radians(def.Direction + MathEx.Mix(-def.Spread, def.Spread, (float)Random.Shared.NextDouble()));
        var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

        if (def.Radial > 0.0001f)
        {
            var spawnLen = spawnOffset.Length();
            if (spawnLen > 0.0001f)
            {
                var radialDir = spawnOffset / spawnLen;
                dir = Vector2.Normalize(Vector2.Lerp(dir, radialDir, def.Radial));
            }
        }

        ref var p = ref _particles[particleIndex];
        p.WorldSpace = def.WorldSpace;
        if (def.WorldSpace)
        {
            dir = Vector2.TransformNormal(dir, inst.Transform);
            p.Position = Vector2.Transform(spawnOffset, inst.Transform);
        }
        else
        {
            p.Position = spawnOffset;
        }

        p.SpawnAngle = MathF.Atan2(dir.Y, dir.X);

        p.SizeStart = GetRandom(pdef.Size.Start);
        p.SizeEnd = GetRandom(pdef.Size.End);

        p.OpacityStart = GetRandom(pdef.Opacity.Start);
        p.OpacityEnd = GetRandom(pdef.Opacity.End);

        p.SpeedStart = GetRandom(pdef.Speed.Start);
        p.SpeedEnd = GetRandom(pdef.Speed.End);

        p.Direction = dir;
        p.Velocity = dir * p.SpeedStart;
        p.GravityVelocity = Vector2.Zero;

        p.ColorStart = GetRandom(pdef.Color.Start);
        p.ColorEnd = GetRandom(pdef.Color.End);

        p.Lifetime = GetRandom(pdef.Duration);
        p.Elapsed = 0;

        p.GravityStart = GetRandom(pdef.Gravity.Start);
        p.GravityEnd = GetRandom(pdef.Gravity.End);

        p.Rotation = MathEx.Radians(GetRandom(pdef.Rotation));
        p.RotationSpeedStart = MathEx.Radians(GetRandom(pdef.RotationSpeed.Start));
        p.RotationSpeedEnd = MathEx.Radians(GetRandom(pdef.RotationSpeed.End));
        p.AlignToDirection = pdef.AlignToDirection;

        p.FrameMode = pdef.FrameMode;
        p.FixedFrame = (pdef.FrameMode == VfxFrameMode.Random && pdef.Sprite != null && pdef.Sprite.FrameCount > 0)
            ? Random.Shared.Next(pdef.Sprite.FrameCount)
            : 0;

        p.EmitterIndex = (ushort)emitterIndex;

        e.ParticleCount++;
    }

    private static int GetInstance(VfxHandle handle)
    {
        if (handle.Version == 0)
            return -1;

        if (handle.Id >= MaxInstances)
            return -1;

        if (!_instanceValid[handle.Id])
            return -1;

        if (_instances[handle.Id].Version != handle.Version)
            return -1;

        return (int)handle.Id;
    }

    // --- Pool allocation ---

    private static int AllocParticle()
    {
        for (var i = 0; i < MaxParticles; i++)
        {
            if (!_particleValid[i])
            {
                _particleValid[i] = true;
                _particles[i] = default;
                _particleCount++;
                return i;
            }
        }
        return -1;
    }

    private static void FreeParticle(int index)
    {
        if (!_particleValid[index])
            return;

        ref var p = ref _particles[index];

        if (_emitterValid[p.EmitterIndex])
        {
            _emitters[p.EmitterIndex].ParticleCount--;
        }

        _particleValid[index] = false;
        _particleCount--;
    }

    private static int AllocEmitter()
    {
        for (var i = 0; i < MaxEmitters; i++)
        {
            if (!_emitterValid[i])
            {
                _emitterValid[i] = true;
                _emitters[i] = default;
                _emitterCount++;
                return i;
            }
        }
        return -1;
    }

    private static void FreeEmitter(int index)
    {
        if (!_emitterValid[index])
            return;

        ref var e = ref _emitters[index];

        if (_instanceValid[e.InstanceIndex])
        {
            _instances[e.InstanceIndex].EmitterCount--;

            if (_instances[e.InstanceIndex].EmitterCount == 0)
                FreeInstance(e.InstanceIndex);
        }

        _emitterValid[index] = false;
        _emitterCount--;
    }

    private static int AllocInstance()
    {
        for (var i = 0; i < MaxInstances; i++)
        {
            if (!_instanceValid[i])
            {
                _instanceValid[i] = true;
                ref var instance = ref _instances[i];
                var version = instance.Version;
                instance = default;
                instance.Version = version;
                _instanceCount++;
                return i;
            }
        }
        return -1;
    }

    private static void FreeInstance(int index)
    {
        if (!_instanceValid[index])
            return;

        _instances[index].Version++;
        _instanceValid[index] = false;
        _instanceCount--;
    }

    private static void InitEmitterRate(ref Emitter emitter, ref VfxEmitterDef def)
    {
        // Store as time-per-particle (inverse) so the hot loop avoids division
        var rateStart = GetRandom(def.Rate.Start);
        var rateEnd = GetRandom(def.Rate.End);
        emitter.RateStart = rateStart > 0.0001f ? 1f / rateStart : 0f;
        emitter.RateEnd = rateEnd > 0.0001f ? 1f / rateEnd : 0f;
        emitter.InvDuration = emitter.Duration > 0f ? 1f / emitter.Duration : 0f;
    }

    internal static float EvaluateCurve(ref VfxCurveLut lut, float t)
    {
        return VfxMath.Evaluate(in lut, t);
    }

    private static float GetRandom(VfxRange range)
    {
        if (MathF.Abs(range.Max - range.Min) < 0.0001f)
            return range.Min;
        return range.Min + (float)Random.Shared.NextDouble() * (range.Max - range.Min);
    }

    private static Vector2 GetRandom(VfxVec2Range range)
    {
        return new Vector2(
            MathEx.Mix(range.Min.X, range.Max.X, (float)Random.Shared.NextDouble()),
            MathEx.Mix(range.Min.Y, range.Max.Y, (float)Random.Shared.NextDouble()));
    }

    private static Vector2 GetSpawnPosition(ref VfxSpawnDef spawn)
    {
        return spawn.Shape switch
        {
            VfxSpawnShape.Point => spawn.Offset,
            VfxSpawnShape.Circle => GetSpawnCircle(ref spawn),
            VfxSpawnShape.Box => GetSpawnBox(ref spawn),
            _ => Vector2.Zero
        };
    }

    private static Vector2 GetSpawnCircle(ref VfxSpawnDef spawn)
    {
        var angle = (float)Random.Shared.NextDouble() * MathF.Tau;
        float r;
        if (MathF.Abs(spawn.Circle.InnerRadius - spawn.Circle.Radius) < 0.0001f)
        {
            r = spawn.Circle.Radius;
        }
        else
        {
            // sqrt for uniform area distribution
            var t = (float)Random.Shared.NextDouble();
            var inner2 = spawn.Circle.InnerRadius * spawn.Circle.InnerRadius;
            var outer2 = spawn.Circle.Radius * spawn.Circle.Radius;
            r = MathF.Sqrt(inner2 + t * (outer2 - inner2));
        }
        return spawn.Offset + new Vector2(MathF.Cos(angle) * r, MathF.Sin(angle) * r);
    }

    private static Vector2 GetSpawnBox(ref VfxSpawnDef spawn)
    {
        var halfSize = spawn.Box.Size * 0.5f;
        var halfInner = spawn.Box.InnerSize * 0.5f;

        Vector2 p;
        if (halfInner.X <= 0 && halfInner.Y <= 0)
        {
            // Filled box
            p = new Vector2(
                MathEx.Mix(-halfSize.X, halfSize.X, (float)Random.Shared.NextDouble()),
                MathEx.Mix(-halfSize.Y, halfSize.Y, (float)Random.Shared.NextDouble()));
        }
        else
        {
            // Hollow box — sample outer, reject if in inner
            do
            {
                p = new Vector2(
                    MathEx.Mix(-halfSize.X, halfSize.X, (float)Random.Shared.NextDouble()),
                    MathEx.Mix(-halfSize.Y, halfSize.Y, (float)Random.Shared.NextDouble()));
            }
            while (MathF.Abs(p.X) < halfInner.X && MathF.Abs(p.Y) < halfInner.Y);
        }

        if (MathF.Abs(spawn.Box.Rotation) > 0.0001f)
        {
            var rad = MathEx.Radians(spawn.Box.Rotation);
            var cos = MathF.Cos(rad);
            var sin = MathF.Sin(rad);
            p = new Vector2(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
        }

        return spawn.Offset + p;
    }

    private static Color GetRandom(VfxColorRange range)
    {
        return Color.Mix(range.Min, range.Max, (float)Random.Shared.NextDouble());
    }
}
