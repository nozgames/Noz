//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The application's 3D effects: one VfxWorld3D, made at Init with fixed pools.
//
//      VfxSystem3D.Init(vfx3dShader);                       // after the shader asset loads
//      var h = VfxSystem3D.Play(effect, position, rotation); // a handle; Stop lets it play out
//      VfxSystem3D.SetTransform(h, matrix);                 // attached: move it every frame
//      VfxSystem3D.Update(dt);                              // once per frame
//      VfxSystem3D.Draw(VfxView3D.From(view, projection));  // after opaque geometry
//      VfxSystem3D.Shutdown();                              // before graphics shutdown
//

using System.Numerics;

namespace NoZ;

public static class VfxSystem3D
{
    private static VfxWorld3D? _world;
    private static Shader? _shader;

    public static bool IsInitialized => _world != null;
    public static VfxWorld3D? World => _world;

    public static void Init(Shader shader, int maxParticles = 16384, int maxRuns = 1024, int maxInstances = 256, int maxTrails = 1024)
    {
        Shutdown();
        _shader = shader;
        VfxWorld3D.PreparePipelines(shader);
        _world = new VfxWorld3D(maxParticles, maxRuns, maxInstances, maxTrails);
    }

    public static void Shutdown()
    {
        _world?.Dispose();
        _world = null;
        _shader = null;
    }

    // Each start counted for the frame profiler (FrameCounter.Vfx).
    public static VfxHandle3D Play(Vfx3D? effect, Vector3 position)
    {
        FrameProfiler.Count(FrameCounter.Vfx);
        return _world?.Play(effect, position) ?? default;
    }

    public static VfxHandle3D Play(Vfx3D? effect, Vector3 position, Quaternion rotation)
    {
        FrameProfiler.Count(FrameCounter.Vfx);
        return _world?.Play(effect, position, rotation) ?? default;
    }

    public static VfxHandle3D Play(Vfx3D? effect, in Matrix4x4 transform, Vector4 tint, float sizeScale = 1f, float strength = 1f)
    {
        FrameProfiler.Count(FrameCounter.Vfx);
        return _world != null ? _world.Play(effect, transform, tint, sizeScale, strength) : default;
    }

    // Shapes point along the effect's +Y: up = the direction it sprays (a surface normal).
    public static VfxHandle3D PlayFacing(Vfx3D? effect, Vector3 position, Vector3 up, float strength = 1f)
    {
        FrameProfiler.Count(FrameCounter.Vfx);
        return _world?.Play(effect, Matrix4x4.CreateFromQuaternion(VfxMath3D.FromUp(up)) * Matrix4x4.CreateTranslation(position), Vector4.One, 1f, strength) ?? default;
    }

    // One play for many small bursts (VfxWorld3D.Hold).
    public static VfxHandle3D Hold(Vfx3D? effect) => _world?.Hold(effect) ?? default;
    public static void Burst(VfxHandle3D handle, in Matrix4x4 transform, Vector4 tint, float strength = 1f) => _world?.Burst(handle, transform, tint, strength);

    public static bool IsPlaying(VfxHandle3D handle) => _world != null && _world.IsPlaying(handle);
    public static void SetTransform(VfxHandle3D handle, in Matrix4x4 transform) => _world?.SetTransform(handle, transform);
    public static void SetTransform(VfxHandle3D handle, Vector3 position, Quaternion rotation) => _world?.SetTransform(handle, position, rotation);
    public static int CountParticles(VfxHandle3D handle, int emitter) => _world?.CountParticles(handle, emitter) ?? 0;
    public static void SetTint(VfxHandle3D handle, Vector4 tint) => _world?.SetTint(handle, tint);
    public static void Stop(VfxHandle3D handle) => _world?.Stop(handle);
    public static void Kill(VfxHandle3D handle) => _world?.Kill(handle);
    public static int TrailStrip(VfxHandle3D handle, Span<System.Numerics.Vector4> strip) => _world?.TrailStrip(handle, strip) ?? 0;
    public static void Clear() => _world?.Clear();
    public static void Update(float seconds) => _world?.Update(seconds);

    // VfxWorld3D.KeepClear: every frame, before Draw.
    public static void KeepClear(ReadOnlySpan<Vector4> spheres) => _world?.KeepClear(spheres);

    // VfxWorld3D.Warm: the first Draw's one-off work, now (at load).
    public static void Warm() => _world?.Warm();

    public static void Draw(in VfxView3D view, ushort order = 15)
    {
        if (_world != null && _shader != null) _world.Draw(view, _shader, order);
    }

    // The particles that shine, into the glow's picture (Glow3D): after this frame's Draw.
    internal static void DrawGlow(in VfxView3D view, ushort order)
    {
        if (_world != null && _shader != null) _world.DrawGlow(view, _shader, order);
    }
}
