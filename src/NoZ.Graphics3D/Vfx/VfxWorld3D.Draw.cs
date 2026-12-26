//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Drawing: runs back to front (by their origin's depth plus the renderer's sorting fudge),
//  each run's trails then its particles. Particles are one instanced draw per run of a quad
//  (billboard modes) or the renderer's mesh, with the run's particles in its sort mode's order;
//  trails are camera-facing strips in one dynamic mesh uploaded once per frame. The vfx3d
//  shader (assets/graphics3d/shader) lights and fogs them with lighting3d.hlsli.
//
//  Draw after opaque geometry, once per frame per world.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

// Where the effects are seen from: a perspective view, or an orthographic one (an editor's
// numpad views), whose rays all run along Forward and whose screen is OrthographicHeight tall at
// any depth. Position is the eye either way (camera fade, sorting).
public struct VfxView3D
{
    public Matrix4x4 ViewProjection;
    public Vector3 Position, Right, Up, Forward;
    public float TanHalfFovY;
    // An orthographic view's height in metres; 0: perspective.
    public float OrthographicHeight;

    public readonly bool Orthographic => OrthographicHeight > 0f;

    // From a point toward the viewer: toward the eye in perspective, back along the view's rays in
    // orthographic (where the eye's direction would turn off-centre particles away from the view).
    public readonly Vector3 ToCamera(in Vector3 point) => Orthographic ? -Forward : Position - point;

    // The screen's height in metres at a depth along Forward.
    public readonly float ScreenHeight(float depth) => Orthographic ? OrthographicHeight : 2f * depth * TanHalfFovY;

    // projection: perspective, or orthographic (no w from depth: M34 0, M44 1), reversed-Z or not.
    public static VfxView3D From(in Matrix4x4 view, in Matrix4x4 projection)
    {
        Matrix4x4.Invert(view, out var inverse);
        var orthographic = projection.M34 == 0f && projection.M44 == 1f && MathF.Abs(projection.M22) > 1e-9f;
        return new VfxView3D
        {
            ViewProjection = view * projection,
            Position = inverse.Translation,
            Right = Vector3.Normalize(new Vector3(inverse.M11, inverse.M12, inverse.M13)),
            Up = Vector3.Normalize(new Vector3(inverse.M21, inverse.M22, inverse.M23)),
            Forward = -Vector3.Normalize(new Vector3(inverse.M31, inverse.M32, inverse.M33)),
            TanHalfFovY = !orthographic && projection.M22 > 1e-6f ? 1f / projection.M22 : 1f,
            OrthographicHeight = orthographic ? 2f / MathF.Abs(projection.M22) : 0f,
        };
    }
}

// One particle for the vfx3d shader's vs_instanced (instance slot, locations 5..10): the
// quad's or mesh's local x/y/z axes (scaled by size) about Position.
[StructLayout(LayoutKind.Sequential)]
public struct VfxParticleInstance3D : IVertex
{
    public Vector3 Position, AxisX, AxisY, AxisZ;
    public Vector4 Color, Uv;

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<VfxParticleInstance3D>(),
        Attributes =
        [
            new(5, 3, VertexAttribType.Float, 0), new(6, 3, VertexAttribType.Float, 12), new(7, 3, VertexAttribType.Float, 24),
            new(8, 3, VertexAttribType.Float, 36), new(9, 4, VertexAttribType.Float, 48), new(10, 4, VertexAttribType.Float, 64),
        ]
    };
}

// The vfx3d shader's draw parameters (after the 80-byte globals prefix).
[StructLayout(LayoutKind.Sequential)]
internal struct VfxDrawParams3D
{
    public Vector4 Settings;    // x: lit, y: blend (0 alpha, 1 additive, 2 premultiply), z/w: camera fade near/far
    public Vector4 Shape;       // x: 1 textured (else the soft round particle), y: 1 trail strip, z: 1 mesh, w: a vector shape (VfxSilhouette3D; 6 a flat strip)
    public Vector4 Camera;      // xyz: camera position, w: the sides of a round vector shape
    public Matrix4x4 InverseViewProjection;     // soft particles: clip -> world
    public Vector4 Soft;        // x/y: soft particles near/far (m), 0 0: off
    public Vector4 Forward;     // xyz: the view's forward (soft particles: which side of a fragment the scene is), w: 1 orthographic
    public Vector4 ProbeXp, ProbeXn, ProbeYp, ProbeYn, ProbeZp, ProbeZn;    // lit: the baked light round the particles' middle, from each side (BakedLight3D); Xp.w: 1 = there is any
    public Vector4 ProbeLamps;  // ... how much of each lamp channel reaches it
}

public sealed partial class VfxWorld3D
{
    // Trail strip vertices a frame (sized from the trail pool at construction); a strip that
    // doesn't fit is not drawn that frame (LastDroppedTrailStrips, DroppedTrailStrips).
    public int MaxTrailVertices { get; }
    public int LastDroppedTrailStrips { get; private set; }
    public long DroppedTrailStrips { get; private set; }

    private struct SortItem
    {
        public int Slot;
        public float Key;
    }

    private struct RunOrder
    {
        public int Run;
        public float Depth;
        public int TrailFirst, TrailCount;      // index range in the trail mesh
    }

    // Cached comparisons, made with the type (a lambda per call would allocate).
    private static readonly Comparison<SortItem> SortDescending = static (a, b) => b.Key.CompareTo(a.Key);
    private static readonly Comparison<RunOrder> BackToFront = static (a, b) => b.Depth.CompareTo(a.Depth);

    // The sorts' first use allocates their helpers: done once here, not on the first busy frame.
    private void WarmSorts()
    {
        _sort.AsSpan(0, Math.Min(2, _sort.Length)).Sort(SortDescending);
        _runOrder.AsSpan(0, Math.Min(2, _runOrder.Length)).Sort(BackToFront);
    }

    private readonly SortItem[] _sort;
    private readonly int[] _order;
    private readonly int[] _runStart;
    private readonly RunOrder[] _runOrder;
    private readonly VfxParticleInstance3D[] _drawInstances;
    private MeshVertex3D[]? _trailVertices;
    private uint[]? _trailIndices;
    private int _trailVertexCount, _trailIndexCount;
    private long _drawFrame = -1;
    private RenderMesh _quad, _trailMesh;
    private bool _graphicsReady;
    private Shader? _lightShader;
    private int _lightSlot = -1, _depthSlot = -1;
    private nuint _softDepth;                   // this frame's depth copy (soft particles), 0: none
    private Matrix4x4 _inverseViewProjection;

    public int LastDrawCalls { get; private set; }

    // Soft particles on (renderer softParticles): off draws every emitter hard, as without them
    // (comparisons, diagnostics). They need a driver that copies depth (Graphics.CopyPassDepth).
    public bool SoftParticlesEnabled { get; set; } = true;

    // Whether the last Draw copied the depth for soft particles (one copy a frame, when an
    // emitter drawn has them).
    public bool LastDrawSoft { get; private set; }

    // Graphics resources and the instance stream's room for every particle, made once (Warm, or
    // the first Draw) so later frames never allocate however many particles are alive.
    private void EnsureGraphics()
    {
        if (_graphicsReady) return;
        _graphicsReady = true;
        Graphics.ReserveInstances<VfxParticleInstance3D>(Math.Min(_drawInstances.Length, 65536));
        _quad = Graphics.CreateMesh<MeshVertex3D>(4, 6, BufferUsage.Static, "VFX3D quad");
        MeshVertex3D[] vertices =
        [
            new(new(-.5f, .5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(0, 0), Vector4.One),
            new(new(.5f, .5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(1, 0), Vector4.One),
            new(new(.5f, -.5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(1, 1), Vector4.One),
            new(new(-.5f, -.5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(0, 1), Vector4.One),
        ];
        Graphics.UpdateMesh<MeshVertex3D>(_quad, vertices, new ushort[] { 0, 2, 1, 0, 3, 2 });
        if (_trails.Length > 0)
        {
            _trailVertices = new MeshVertex3D[MaxTrailVertices];
            _trailIndices = new uint[MaxTrailVertices * 3];
            _trailMesh = Graphics.CreateMesh<MeshVertex3D>(MaxTrailVertices, MaxTrailVertices * 3, BufferUsage.Stream, "VFX3D trails", MeshIndexFormat.UInt32);
        }
    }

    // Every effect's: the blends by quads and meshes (instanced) and by trails, in the scene and (what
    // shines: Alpha and Additive, Shines) in the glow's picture, whose samples are its own. A world's
    // own shader other than VfxSystem3D's is given here at its load.
    public static void PreparePipelines(Shader shader)
    {
        ReadOnlySpan<BlendMode> blends = [BlendMode.Alpha, BlendMode.Additive, BlendMode.Premultiplied];
        foreach (var blend in blends)
        {
            Graphics.PreparePipeline<MeshVertex3D, VfxParticleInstance3D>(shader, blend, PipelineTarget.Scene);
            Graphics.PreparePipeline<MeshVertex3D>(shader, blend, PipelineTarget.Scene);
            if (blend == BlendMode.Premultiplied) continue;
            Graphics.PreparePipeline<MeshVertex3D, VfxParticleInstance3D>(shader, blend, Glow3D.SourceTarget);
            Graphics.PreparePipeline<MeshVertex3D>(shader, blend, Glow3D.SourceTarget);
        }
    }

    private void DisposeGraphics()
    {
        if (_quad.Handle != 0) Graphics.DestroyMesh(_quad);
        if (_trailMesh.Handle != 0) Graphics.DestroyMesh(_trailMesh);
        _quad = default;
        _trailMesh = default;
        _graphicsReady = false;
    }

    // The first Draw's one-off work (the quad, the trail buffers, the instance stream's room)
    // done now, at load: the first frame that draws effects then allocates nothing. Needs the
    // graphics driver, not a frame. Draw does it by itself when this was never called.
    public void Warm()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureGraphics();
    }

    public void Draw(in VfxView3D view, Shader shader, ushort order = 15)
    {
        if (Undrawn || Blank) return;
        ObjectDisposedException.ThrowIf(_disposed, this);
        RetireReloadedEffects();
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        EnsureGraphics();
        if (_drawFrame != Graphics.FrameRevision)
        {
            _drawFrame = Graphics.FrameRevision;
            _trailVertexCount = 0;
            _trailIndexCount = 0;
            LastDroppedTrailStrips = 0;
        }
        LastDrawCalls = 0;
        _drawnRuns = 0;
        if (ParticleCount == 0 && TrailCount == 0)
        {
            LastDrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return;
        }

        // Particles grouped by run (counting sort over slots), without those that wait to be born.
        Array.Clear(_runStart, 0, _runHigh + 1);
        for (var i = 0; i < _particleHigh; i++)
            if (_particles[i].Run >= 0 && _particles[i].Age >= 0f) _runStart[_particles[i].Run + 1]++;
        for (var r = 0; r < _runHigh; r++) _runStart[r + 1] += _runStart[r];
        for (var i = 0; i < _particleHigh; i++)
        {
            var run = _particles[i].Run;
            if (run < 0 || _particles[i].Age < 0f) continue;
            _order[_runStart[run]++] = i;
        }
        for (var r = _runHigh; r > 0; r--) _runStart[r] = _runStart[r - 1];
        _runStart[0] = 0;

        var runs = 0;
        for (var r = 0; r < _runHigh; r++)
        {
            ref var run = ref _runs[r];
            if (run.Instance < 0 || run.Particles == 0 && run.Trails == 0 || Hidden(run)) continue;
            ref readonly var e = ref _instances[run.Instance].Effect!.Emitters[run.Emitter];
            _runOrder[runs++] = new RunOrder { Run = r, Depth = Vector3.Dot(run.Origin - view.Position, view.Forward) + e.SortingFudge };
        }
        _runOrder.AsSpan(0, runs).Sort(BackToFront);
        _drawnRuns = runs;

        // Every trail of the frame into the strip mesh first: one upload, then the draws.
        if (_trailVertices != null)
        {
            var firstIndex = _trailIndexCount;
            for (var i = 0; i < runs; i++)
            {
                ref var ro = ref _runOrder[i];
                ro.TrailFirst = _trailIndexCount;
                BuildTrails(ro.Run, view);
                ro.TrailCount = _trailIndexCount - ro.TrailFirst;
            }
            if (_trailIndexCount > firstIndex)
                Graphics.UpdateMesh<MeshVertex3D>(_trailMesh, _trailVertices.AsSpan(0, _trailVertexCount), _trailIndices.AsSpan(0, _trailIndexCount));
        }

        // AO and water compositing may have replaced the scene with a color-only target:
        // restore its opaque depth before the transparent draws.
        PostProcess3D.RestoreSceneDepth();
        using (Graphics.PushState())
        {
            // Soft particles: one copy of the depth drawn so far, sorted just before these draws.
            _softDepth = 0;
            LastDrawSoft = false;
            if (SoftParticlesEnabled && WantsSoftParticles(runs) && Matrix4x4.Invert(view.ViewProjection, out _inverseViewProjection))
            {
                _softDepth = Graphics.CopyPassDepth(order);
                LastDrawSoft = _softDepth != 0;
            }
            Graphics.SetShader(shader);
            Graphics.SetViewProjection(view.ViewProjection);
            BindLights(shader);
            BindDepth(shader);
            DrawRuns(runs, view, order, glow: false, 1f);
        }
        LastDrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // Whether an unlit emitter's particles give light: they add to the picture, or are painted
    // over it in a colour brighter than 1 (a solid flame; smoke and cards are not).
    private static bool Shines(in VfxEmitter3D e, Vfx3D effect)
    {
        if (e.Blend == VfxBlend3D.Additive) return true;
        if (e.Blend != VfxBlend3D.Alpha) return false;
        var c = VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.StartColor], effect.Gradients, 0f, 0.5f, 1f);
        return MathF.Max(c.X, MathF.Max(c.Y, c.Z)) > 1f;
    }

    // glow: only what shines, for the glow's picture, its particles' alpha times glowStrength.
    private void DrawRuns(int runs, in VfxView3D view, ushort order, bool glow, float glowStrength)
    {
        for (var i = 0; i < runs; i++)
        {
            ref readonly var ro = ref _runOrder[i];
            ref var run = ref _runs[ro.Run];
            var effect = _instances[run.Instance].Effect!;
            if (!effect.Resolved) effect.ResolveAssets();
            ref readonly var e = ref effect.Emitters[run.Emitter];
            if (glow && e.Lit != 0) continue;
            if (ro.TrailCount > 0 && (!glow || e.TrailBlend == VfxBlend3D.Additive))
            {
                var texture = e.TrailTexture >= 0 ? effect.ResolvedTextures[e.TrailTexture] : null;
                SetDrawState(e, e.TrailBlend, texture, trail: true, view, soft: false);
                Graphics.SetMesh(_trailMesh);
                Graphics.DrawElements(ro.TrailCount, ro.TrailFirst, order);
                if (!glow) LastDrawCalls++;
            }
            if (e.RenderMode == VfxRenderMode3D.None || run.Particles == 0 || glow && !Shines(e, effect)) continue;
            var count = BuildParticles(ro.Run, view);
            if (count == 0) continue;
            if (glow && glowStrength != 1f)
                for (var k = 0; k < count; k++)
                    _drawInstances[k].Color.W *= glowStrength;     // the alpha: a colour over 1 would only clamp in the glow's 8-bit picture
            var mesh = e.RenderMode == VfxRenderMode3D.Mesh && e.Mesh >= 0 ? effect.ResolvedMeshes[e.Mesh] : null;
            if (e.RenderMode == VfxRenderMode3D.Mesh && (mesh == null || mesh.RenderMesh.Handle == 0)) continue;
            var tex = e.Texture >= 0 ? effect.ResolvedTextures[e.Texture] : null;
            SetDrawState(e, e.Blend, tex, trail: false, view, soft: !glow && _softDepth != 0, meshMode: mesh != null, count);
            if (mesh != null)
            {
                Graphics.SetMesh(mesh.RenderMesh);
                Graphics.DrawElementsInstanced<VfxParticleInstance3D>(mesh.Indices.Length, _drawInstances.AsSpan(0, count), order: order);
            }
            else
            {
                Graphics.SetMesh(_quad);
                Graphics.DrawElementsInstanced<VfxParticleInstance3D>(6, _drawInstances.AsSpan(0, count), order: order);
            }
            if (!glow) LastDrawCalls++;
        }
    }

    private Shapes3D.ShadowSlots _shadowSlots = Shapes3D.ShadowSlots.None;
    private int _drawnRuns;     // the last Draw's, in _runOrder

    // The last Draw's shining particles again, into the open pass (Glow3D), their alpha times
    // strength (a share of the glow, 0..1).
    internal void DrawGlow(in VfxView3D view, Shader shader, ushort order, float strength = 1f)
    {
        if (Undrawn || Blank) return;
        if (_drawnRuns == 0 || _drawFrame != Graphics.FrameRevision) return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetViewProjection(view.ViewProjection);
            BindLights(shader);
            if (_depthSlot >= 0) Graphics.SetTexture(((ITexture)Graphics.WhiteTexture).Handle, _depthSlot);
            DrawRuns(_drawnRuns, view, order, glow: true, strength);
        }
    }

    private bool WantsSoftParticles(int runs)
    {
        for (var i = 0; i < runs; i++)
        {
            ref var run = ref _runs[_runOrder[i].Run];
            if (run.Particles == run.Waiting) continue;
            ref readonly var e = ref _instances[run.Instance].Effect!.Emitters[run.Emitter];
            if (e.SoftParticles.Y > 0f && e.RenderMode != VfxRenderMode3D.None) return true;
        }
        return false;
    }

    // The soft particles' depth (or white: a valid texture the shader doesn't read when off).
    private void BindDepth(Shader shader)
    {
        if (_lightShader != shader) BindLights(shader);
        if (_depthSlot < 0) return;
        Graphics.SetTexture(_softDepth != 0 ? _softDepth : ((ITexture)Graphics.WhiteTexture).Handle, _depthSlot);
        Graphics.SetTextureFilter(TextureFilter.Point, _depthSlot);
    }

    private void BindLights(Shader shader)
    {
        if (_lightShader != shader)
        {
            _lightShader = shader;
            _lightSlot = Shapes3D.FindTextureSlot(shader, "light_data");
            _depthSlot = Shapes3D.FindTextureSlot(shader, "scene_depth");
            _shadowSlots = new Shapes3D.ShadowSlots(shader);
        }
        Shapes3D.BindShadows(_shadowSlots);     // lit particles in a level with baked light
        if (_lightSlot < 0) return;
        var texture = Lights3D.Texture;
        Graphics.SetTexture(texture != nuint.Zero ? texture : ((ITexture)Graphics.WhiteTexture).Handle, _lightSlot);
        Graphics.SetTextureFilter(TextureFilter.Point, _lightSlot);
    }

    private void SetDrawState(in VfxEmitter3D e, VfxBlend3D blend, Texture? texture, bool trail, in VfxView3D view, bool soft, bool meshMode = false, int count = 0)
    {
        Graphics.SetTexture(texture ?? Graphics.WhiteTexture);
        Graphics.SetTextureFilter(texture?.Filter ?? TextureFilter.Linear);
        Graphics.SetBlendMode(blend switch
        {
            VfxBlend3D.Additive => BlendMode.Additive,
            VfxBlend3D.Premultiply => BlendMode.Premultiplied,
            _ => BlendMode.Alpha,
        });
        var lit = e.Lit != 0 && !trail;
        var vector = IsVector(e);
        var p = new VfxDrawParams3D
        {
            Settings = new Vector4(lit ? 1f : 0f, (float)blend, vector && !trail ? 0f : e.CameraFade.X, vector && !trail ? 0f : e.CameraFade.Y),
            Shape = new Vector4(texture != null || meshMode ? 1f : 0f, trail ? 1f : 0f, meshMode ? 1f : 0f,
                texture != null || meshMode ? 0f : trail ? (e.TrailFlat != 0 ? 6f : 0f) : (float)e.Silhouette),
            Camera = new Vector4(view.Position, e.Sides),
            InverseViewProjection = _inverseViewProjection,
            Soft = soft && e.SoftParticles.Y > 0f ? new Vector4(MathF.Max(e.SoftParticles.X, 0f), MathF.Max(e.SoftParticles.Y, e.SoftParticles.X + 1e-3f), 0f, 0f) : Vector4.Zero,
            Forward = new Vector4(view.Forward, view.Orthographic ? 1f : 0f),
        };
        if (lit && count > 0) ApplyBaked(ref p, count);
        Graphics.SetDrawParameters(p);
    }

    // The baked light where the run's particles are (their middle: a puff is small beside the probes' step).
    private void ApplyBaked(ref VfxDrawParams3D p, int count)
    {
        if (!BakedLight3D.Active) return;
        var middle = Vector3.Zero;
        for (var i = 0; i < count; i++) middle += _drawInstances[i].Position;
        Span<Vector3> cube = stackalloc Vector3[6];
        if (!BakedLight3D.TrySample(middle / count, cube, out var lamps)) return;
        p.ProbeXp = new Vector4(cube[0], 1f);
        p.ProbeXn = new Vector4(cube[1], 0f);
        p.ProbeYp = new Vector4(cube[2], 0f);
        p.ProbeYn = new Vector4(cube[3], 0f);
        p.ProbeZp = new Vector4(cube[4], 0f);
        p.ProbeZn = new Vector4(cube[5], 0f);
        p.ProbeLamps = lamps;
    }

    // ---- making room ----

    public const int MaxKeepClear = 16;

    private readonly Vector4[] _keepClear = new Vector4[MaxKeepClear];
    private int _keepClearCount;

    // What the picture is about, until the next call: spheres (centre, radius). A particle whose emitter says `yields` and that
    // stands between the eye and one of them is drawn no larger than what leaves it free, and at its size again once it has drifted off.
    public void KeepClear(ReadOnlySpan<Vector4> spheres)
    {
        _keepClearCount = Math.Min(spheres.Length, MaxKeepClear);
        spheres[.._keepClearCount].CopyTo(_keepClear);
    }

    // With what a file leaves unsaid.
    public static float Room(in Vector3 position, float radius, float age, in Vector4 sphere, in VfxView3D view) =>
        Room(position, radius, age, sphere, view, Vfx3D.UnsaidYieldLeast, Vfx3D.UnsaidYieldAge);

    // How much of its radius a particle keeps before one sphere: at least `least` of it, and all of it until it is ages.X
    // seconds old (a burst has its first pictures whole), giving way fully from ages.Y on.
    public static float Room(in Vector3 position, float radius, float age, in Vector4 sphere, in VfxView3D view, float least, Vector2 ages)
    {
        if (age < ages.Y && age <= ages.X || radius <= 0f) return 1f;
        var ray = new Vector3(sphere.X, sphere.Y, sphere.Z) - view.Position;
        var far = view.Orthographic ? Vector3.Dot(ray, view.Forward) : ray.Length();
        if (far <= 0.01f) return 1f;
        var way = view.Orthographic ? view.Forward : ray / far;
        var from = position - view.Position;
        var along = Vector3.Dot(from, way);
        if (along <= 0.01f || along >= far + sphere.W) return 1f;
        // As far to the side, and as large, as it looks at the sphere's distance.
        var nearer = view.Orthographic ? 1f : far / along;
        var aside = view.Orthographic ? (from - ray - way * (along - far)).Length() : (from - way * along).Length() * nearer;
        var room = Math.Clamp((aside - sphere.W) / (radius * nearer), least, 1f);
        var much = Aged(age, ages) * MathF.Min((far + sphere.W - along) / sphere.W, 1f);
        return 1f + (room - 1f) * much;
    }

    private static float Aged(float age, Vector2 ages) => age >= ages.Y ? 1f : age <= ages.X ? 0f : MathF.Min((age - ages.X) / (ages.Y - ages.X), 1f);

    // The same for a body that fits in a ball of this radius, reckoned exactly: with `least` 0 no part of it is before any
    // part of the sphere, however near the eye and however it is turned.
    public static float RoomAround(in Vector3 position, float radius, float age, in Vector4 sphere, in VfxView3D view, float least, Vector2 ages)
    {
        if (radius <= 0f || sphere.W <= 0f) return 1f;
        var ray = new Vector3(sphere.X, sphere.Y, sphere.Z) - view.Position;
        var from = position - view.Position;
        float along, far, free;
        if (view.Orthographic)
        {
            far = Vector3.Dot(ray, view.Forward);
            along = Vector3.Dot(from, view.Forward);
            free = (from - ray - view.Forward * (along - far)).Length() - sphere.W;
        }
        else
        {
            far = ray.Length();
            if (far <= sphere.W) return 1f;     // the eye is in it
            along = Vector3.Dot(from, ray / far);
            // How far it is from the cone that the eye sees the sphere in.
            var side = (from - ray / far * along).Length();
            var (sin, cos) = (sphere.W / far, MathF.Sqrt(1f - sphere.W * sphere.W / (far * far)));
            free = along * cos + side * sin <= 0f ? from.Length() : side * cos - along * sin;
        }
        // Behind the sphere's middle nothing that reaches no farther than itself stands before it; from there on it grows again.
        var much = Aged(age, ages) * Math.Clamp((far + radius + sphere.W - along) / sphere.W, 0f, 1f);
        return 1f + (Math.Clamp(free / radius, least, 1f) - 1f) * much;
    }

    // From a mesh's middle to the farthest corner of its bounds, as it is drawn: turned, stretched and set off by its pivot.
    private static float CornerRadius(Mesh? mesh, Vector3 pivot, Vector3 ax, Vector3 ay, Vector3 az)
    {
        var (min, max) = mesh != null ? (mesh.BoundsMin + pivot, mesh.BoundsMax + pivot) : (pivot - new Vector3(0.5f), pivot + new Vector3(0.5f));
        var most = 0f;
        for (var c = 0; c < 8; c++)
            most = MathF.Max(most, (ax * ((c & 1) == 0 ? min.X : max.X) + ay * ((c & 2) == 0 ? min.Y : max.Y) + az * ((c & 4) == 0 ? min.Z : max.Z)).LengthSquared());
        return MathF.Sqrt(most);
    }

    // From corner to corner of a mesh's bounds, the longest way, as it is drawn: what it can take up from any side.
    private static float MeshSpan(Mesh? mesh, Vector3 ax, Vector3 ay, Vector3 az)
    {
        var size = mesh != null ? mesh.BoundsMax - mesh.BoundsMin : Vector3.One;
        var (x, y, z) = (ax * size.X, ay * size.Y, az * size.Z);
        return MathF.Sqrt(MathF.Max(MathF.Max((x + y + z).LengthSquared(), (x + y - z).LengthSquared()), MathF.Max((x - y + z).LengthSquared(), (x - y - z).LengthSquared())));
    }

    // The run's particles as instances, in its sort mode's order; returns how many.
    private int BuildParticles(int runIndex, in VfxView3D view)
    {
        ref var run = ref _runs[runIndex];
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        var first = _runStart[runIndex];
        var count = _runStart[runIndex + 1] - first;
        for (var i = 0; i < count; i++)
        {
            var slot = _order[first + i];
            ref var p = ref _particles[slot];
            var key = e.SortMode switch
            {
                VfxSortMode3D.Distance => Vector3.Dot(ParticleWorld(ref p) - view.Position, view.Forward),
                VfxSortMode3D.OldestInFront => p.Birth,
                _ => -(float)p.Birth,
            };
            _sort[i] = new SortItem { Slot = slot, Key = key };
        }
        _sort.AsSpan(0, count).Sort(SortDescending);

        var world = run.Space == VfxSpace3D.World;
        var rotation = run.World;
        rotation.Translation = Vector3.Zero;
        var aligned = Aligned(run, e);
        var vector = IsVector(e);
        var nearFade = vector && e.CameraFade.Y > e.CameraFade.X;
        var built = 0;
        for (var i = 0; i < count; i++)
        {
            ref var p = ref _particles[_sort[i].Slot];
            if (aligned)
            {
                ref readonly var a = ref _axes[_sort[i].Slot];
                rotation = new Matrix4x4(a.X.X, a.X.Y, a.X.Z, 0f, a.Y.X, a.Y.Y, a.Y.Z, 0f, a.Z.X, a.Z.Y, a.Z.Z, 0f, 0f, 0f, 0f, 1f);
            }
            var position = world ? p.Position : Vector3.Transform(p.Position, run.World);
            var velocity = world ? p.Total : Vector3.TransformNormal(p.Total, run.World);
            var size = ParticleSize(ref p, ref run, effect);
            var color = ParticleColor(ref p, ref run, effect);
            // A vector shape is never half seen: near the eye it shrinks where another would fade.
            if (nearFade) size *= Math.Clamp((Vector3.Distance(position, view.Position) - e.CameraFade.X) / (e.CameraFade.Y - e.CameraFade.X), 0f, 1f);
            // The same for a play faded out by its tint: its alpha is how much of the shape's size is left.
            var left = vector ? MathF.Max(_instances[run.Instance].Tint.W, 0f) : 1f;
            if (vector && e.OwnColor == 0 && left > 0f) color.W /= left;
            if (color.W <= 0f && e.Blend != VfxBlend3D.Premultiply || size.X <= 0f && size.Y <= 0f || left <= 0f) continue;

            if (e.RenderMode != VfxRenderMode3D.Mesh && (e.MaxParticleSize > 0f || e.MinParticleSize > 0f))
            {
                var depth = MathF.Max(Vector3.Dot(position - view.Position, view.Forward), 0.01f);
                var screen = view.ScreenHeight(depth);
                var biggest = MathF.Max(size.X, size.Y);
                // A vector shape's least size holds what it starts at, so it still opens and shrinks away.
                if (vector && e.MinParticleSize > 0f && MathF.Max(p.StartSize.X, p.StartSize.Y) is > 0f and var full && full < e.MinParticleSize * screen)
                {
                    size *= e.MinParticleSize * screen / full;
                    biggest *= e.MinParticleSize * screen / full;
                }
                var clamped = Math.Clamp(biggest, vector ? 0f : e.MinParticleSize * screen, e.MaxParticleSize > 0f ? e.MaxParticleSize * screen : float.MaxValue);
                if (biggest > 0f && clamped != biggest) size *= clamped / biggest;
            }
            size *= left;
            var corners = e.YieldCorners != 0 && e.RenderMode == VfxRenderMode3D.Mesh;
            if (e.Yields != 0 && _keepClearCount > 0 && !corners)
            {
                var room = 1f;
                for (var k = 0; k < _keepClearCount; k++) room = MathF.Min(room, Room(position, MathF.Max(size.X, size.Y) * 0.5f, p.Age, _keepClear[k], view, e.YieldLeast, e.YieldAge));
                size *= room;
            }

            Vector3 ax, ay, az;
            var roll = p.Rotation.Z;
            switch (e.RenderMode)
            {
                case VfxRenderMode3D.StretchedBillboard:
                {
                    var speed = velocity.Length();
                    var dir = speed > 1e-5f ? velocity / speed : view.Up;
                    var toCamera = Vector3.Normalize(view.ToCamera(position));
                    var side = Vector3.Cross(dir, toCamera);
                    side = side.LengthSquared() > 1e-10f ? Vector3.Normalize(side) : view.Right;
                    var length = size.Y * e.LengthScale + speed * e.VelocityScale;
                    ax = side * size.X;
                    ay = dir * length;
                    az = Vector3.Normalize(Vector3.Cross(ax, ay));
                    position -= dir * (length * 0.5f);   // the head at the particle, the tail behind it
                    break;
                }
                case VfxRenderMode3D.HorizontalBillboard:
                {
                    var c = MathF.Cos(roll); var s = MathF.Sin(roll);
                    ax = new Vector3(c, 0f, -s) * size.X;
                    ay = new Vector3(s, 0f, c) * size.Y;
                    az = Vector3.UnitY;
                    break;
                }
                case VfxRenderMode3D.VerticalBillboard:
                {
                    var toView = view.ToCamera(position);
                    var flat = new Vector3(toView.X, 0f, toView.Z);
                    az = flat.LengthSquared() > 1e-8f ? Vector3.Normalize(flat) : -view.Forward;
                    var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, az));
                    Roll(right, Vector3.UnitY, roll, size, out ax, out ay);
                    break;
                }
                case VfxRenderMode3D.Mesh:
                {
                    var m = Matrix4x4.CreateFromYawPitchRoll(p.Rotation.Y, p.Rotation.X, p.Rotation.Z);
                    if (!world || e.Alignment == VfxAlignment3D.Local) m *= rotation;
                    ax = new Vector3(m.M11, m.M12, m.M13) * size.X;
                    ay = new Vector3(m.M21, m.M22, m.M23) * size.Y;
                    az = new Vector3(m.M31, m.M32, m.M33) * size.Z;
                    break;
                }
                default:
                    Billboard(e.Alignment, position, velocity, rotation, view, out var right0, out var up0, out az);
                    Roll(right0, up0, roll, size, out ax, out ay);
                    break;
            }
            if (e.MaxMeshSize > 0f && e.RenderMode == VfxRenderMode3D.Mesh)
            {
                var most = e.MaxMeshSize * view.ScreenHeight(MathF.Max(Vector3.Dot(position - view.Position, view.Forward), 0.01f));
                var span = MeshSpan(e.Mesh >= 0 ? effect.ResolvedMeshes[e.Mesh] : null, ax, ay, az);
                if (span > most)
                {
                    var held = most / span;
                    (ax, ay, az) = (ax * held, ay * held, az * held);
                }
            }
            if (e.Yields != 0 && _keepClearCount > 0 && corners)
            {
                var radius = CornerRadius(e.Mesh >= 0 ? effect.ResolvedMeshes[e.Mesh] : null, e.Pivot, ax, ay, az);
                var room = 1f;
                for (var k = 0; k < _keepClearCount; k++) room = MathF.Min(room, RoomAround(position, radius, p.Age, _keepClear[k], view, e.YieldLeast, e.YieldAge));
                if (room <= 0f) continue;
                (ax, ay, az) = (ax * room, ay * room, az * room);
            }
            position += ax * e.Pivot.X + ay * e.Pivot.Y + (e.RenderMode == VfxRenderMode3D.Mesh ? az * e.Pivot.Z : Vector3.Zero);

            _drawInstances[built++] = new VfxParticleInstance3D
            {
                Position = position, AxisX = ax, AxisY = ay, AxisZ = az,
                Color = color, Uv = vector ? new Vector4(VfxMath3D.Random(p.Seed, SaltChip), Hollow(ref p, e, effect), 0f, 0f) : SheetUv(ref p, e, effect),
            };
        }
        return built;
    }

    private static void Roll(Vector3 right, Vector3 up, float roll, Vector3 size, out Vector3 ax, out Vector3 ay)
    {
        var c = MathF.Cos(roll); var s = MathF.Sin(roll);
        ax = (right * c + up * s) * size.X;
        ay = (up * c - right * s) * size.Y;
    }

    private static void Billboard(VfxAlignment3D alignment, Vector3 position, Vector3 velocity, in Matrix4x4 rotation, in VfxView3D view,
        out Vector3 right, out Vector3 up, out Vector3 normal)
    {
        switch (alignment)
        {
            case VfxAlignment3D.World:
                right = Vector3.UnitX; up = Vector3.UnitY; normal = Vector3.UnitZ;
                return;
            case VfxAlignment3D.Local:
                right = Vector3.Normalize(new Vector3(rotation.M11, rotation.M12, rotation.M13));
                up = Vector3.Normalize(new Vector3(rotation.M21, rotation.M22, rotation.M23));
                normal = Vector3.Normalize(new Vector3(rotation.M31, rotation.M32, rotation.M33));
                return;
            case VfxAlignment3D.Facing:
            {
                var toCamera = view.ToCamera(position);
                normal = toCamera.LengthSquared() > 1e-10f ? Vector3.Normalize(toCamera) : -view.Forward;
                var r = Vector3.Cross(view.Up, normal);
                right = r.LengthSquared() > 1e-10f ? Vector3.Normalize(r) : view.Right;
                up = Vector3.Cross(normal, right);
                return;
            }
            case VfxAlignment3D.Velocity when velocity.LengthSquared() > 1e-10f:
            {
                up = Vector3.Normalize(velocity);
                var r = Vector3.Cross(up, view.ToCamera(position));
                right = r.LengthSquared() > 1e-10f ? Vector3.Normalize(r) : view.Right;
                normal = Vector3.Cross(right, up);
                return;
            }
            default:
                right = view.Right; up = view.Up; normal = -view.Forward;
                return;
        }
    }

    private static bool IsVector(in VfxEmitter3D e) => e.Silhouette != VfxSilhouette3D.Soft && e.Texture < 0 && e.RenderMode != VfxRenderMode3D.Mesh;

    // How much of a vector shape's middle is gone, along its radius (renderer hollow, over the particle's life).
    private static float Hollow(ref Particle p, in VfxEmitter3D e, Vfx3D effect) => HollowAt(effect, e, p.Age / p.Lifetime, VfxMath3D.Random(p.Seed, SaltHollow), p.Strength);

    // The same at `t` of a life (0 to 1) for a particle that picks `pick`. 0 for what is never opened: a cross
    // (vfx3d.hlsl), a texture, a mesh, the soft spot. Of the shape's area 1 - hollow² is left.
    public static float HollowAt(Vfx3D effect, in VfxEmitter3D e, float t, float pick, float strength = 1f) => !IsVector(e) || e.Silhouette == VfxSilhouette3D.Cross ? 0f
        : Math.Clamp(VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.Hollow], effect.Curves, t, pick, strength), 0f, 1f);

    // Texture Sheet Animation: the particle's frame as a uv rect (x, y, width, height).
    private static Vector4 SheetUv(ref Particle p, in VfxEmitter3D e, Vfx3D effect)
    {
        if (!e.Has(VfxModules3D.TextureSheetAnimation) || e.TilesX * e.TilesY <= 1) return new Vector4(0f, 0f, 1f, 1f);
        var row = 0;
        int frames;
        if (e.SheetAnimation == VfxSheetAnimation3D.SingleRow)
        {
            frames = e.TilesX;
            row = e.SheetRandomRow != 0 ? Math.Min((int)(VfxMath3D.Random(p.Seed, SaltRow) * e.TilesY), e.TilesY - 1) : Math.Min(e.SheetRow, e.TilesY - 1);
        }
        else frames = e.TilesX * e.TilesY;

        var startFrame = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.StartFrame], effect.Curves, 0f, VfxMath3D.Random(p.Seed, SaltStartFrame), p.Strength);
        float frame;
        switch (e.SheetTimeMode)
        {
            case VfxSheetTimeMode3D.Fps:
                frame = p.Age * e.SheetFps + startFrame;
                break;
            case VfxSheetTimeMode3D.Speed:
            {
                var span = e.SheetSpeedRange.Y - e.SheetSpeedRange.X;
                var t = MathF.Abs(span) > 1e-6f ? Math.Clamp((p.Total.Length() - e.SheetSpeedRange.X) / span, 0f, 1f) : 0f;
                frame = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.FrameOverTime], effect.Curves, t, VfxMath3D.Random(p.Seed, SaltFrame), p.Strength) * frames + startFrame;
                break;
            }
            default:
            {
                var t = p.Age / p.Lifetime * MathF.Max(e.SheetCycles, 0f);
                t -= MathF.Floor(t);
                frame = VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.FrameOverTime], effect.Curves, t, VfxMath3D.Random(p.Seed, SaltFrame), p.Strength) * frames + startFrame;
                break;
            }
        }
        var f = (int)MathF.Floor(frame) % frames;
        if (f < 0) f += frames;
        var column = e.SheetAnimation == VfxSheetAnimation3D.SingleRow ? f : f % e.TilesX;
        if (e.SheetAnimation != VfxSheetAnimation3D.SingleRow) row = f / e.TilesX;
        return new Vector4(column / (float)e.TilesX, row / (float)e.TilesY, 1f / e.TilesX, 1f / e.TilesY);
    }

    // ---- trail strips ----

    [System.Runtime.CompilerServices.InlineArray(MaxTrailPoints + 1)] private struct PointBuffer { private Vector3 _element; }
    [System.Runtime.CompilerServices.InlineArray(MaxTrailPoints + 1)] private struct AgeBuffer { private float _element; }

    private void BuildTrails(int runIndex, in VfxView3D view)
    {
        ref var run = ref _runs[runIndex];
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        if (!e.Has(VfxModules3D.Trails)) return;

        if (e.TrailMode == VfxTrailMode3D.Ribbon)
        {
            BuildRibbon(runIndex, view);
            return;
        }
        if (run.Trails == 0) return;
        var points = new PointBuffer();
        var along = new AgeBuffer();
        for (var t = 0; t < _trailHigh; t++)
        {
            ref var trail = ref _trails[t];
            if (trail.Run != runIndex || trail.Count == 0 && trail.Particle < 0) continue;
            var n = 0;
            // Newest first: the particle itself, then its points back to the oldest.
            var color = trail.Color;
            var size = trail.Size;
            if (trail.Particle >= 0)
            {
                ref var p = ref _particles[trail.Particle];
                points[n++] = ParticleWorld(ref p);
            }
            for (var k = trail.Count - 1; k >= 0; k--)
            {
                var at = t * MaxTrailPoints + (trail.Head + k) % MaxTrailPoints;
                var point = _trailPoints[at];
                if (!trail.World && run.Space == VfxSpace3D.Local) point = Vector3.Transform(point, run.World);
                points[n++] = point;
            }
            if (n < 2) continue;
            // 0 at the particle, 1 at the oldest point there is, by the way between them: a trail still
            // growing, or one whose points ran out, tapers to its end like a long one (by age it was cut off blunt).
            var total = 0f;
            for (var i = 1; i < n; i++) along[i] = total += Vector3.Distance(points[i - 1], points[i]);
            if (total <= 1e-5f) continue;
            for (var i = 1; i < n; i++) along[i] /= total;
            if (e.TrailInheritParticleColor == 0) color = Vector4.One;
            if (e.TrailSizeAffectsWidth == 0) size = 1f;
            AddStrip(points, along, n, color, size, trail.Strength, e, effect, view, 0);
        }
    }

    // An instance's first particle trail as it is drawn, newest first, W its width there: for tests and diagnostics.
    public int TrailStrip(VfxHandle3D handle, Span<Vector4> strip)
    {
        if (!IsPlaying(handle)) return 0;
        for (var t = 0; t < _trailHigh; t++)
        {
            ref var trail = ref _trails[t];
            if (trail.Run < 0 || _runs[trail.Run].Instance != handle.Index) continue;
            ref var run = ref _runs[trail.Run];
            var effect = _instances[run.Instance].Effect!;
            ref readonly var e = ref effect.Emitters[run.Emitter];
            var n = 0;
            if (trail.Particle >= 0) strip[n++] = new Vector4(ParticleWorld(ref _particles[trail.Particle]), 0f);
            for (var k = trail.Count - 1; k >= 0 && n < strip.Length; k--)
            {
                var point = _trailPoints[t * MaxTrailPoints + (trail.Head + k) % MaxTrailPoints];
                strip[n++] = new Vector4(!trail.World && run.Space == VfxSpace3D.Local ? Vector3.Transform(point, run.World) : point, 0f);
            }
            var total = 0f;
            for (var i = 1; i < n; i++) strip[i].W = total += Vector3.Distance(strip[i - 1].AsVector3(), strip[i].AsVector3());
            if (n < 2 || total <= 1e-5f) return 0;
            var size = e.TrailSizeAffectsWidth != 0 ? trail.Size : 1f;
            for (var i = 0; i < n; i++) strip[i].W = size * VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.TrailWidth], effect.Curves, strip[i].W / total, 0.5f, trail.Strength);
            return n;
        }
        return 0;
    }

    private void BuildRibbon(int runIndex, in VfxView3D view)
    {
        ref var run = ref _runs[runIndex];
        var effect = _instances[run.Instance].Effect!;
        ref readonly var e = ref effect.Emitters[run.Emitter];
        var first = _runStart[runIndex];
        var count = _runStart[runIndex + 1] - first;
        if (count < 2) return;
        // Youngest first (the ribbon's head), along birth order.
        for (var i = 0; i < count; i++)
        {
            var slot = _order[first + i];
            _sort[i] = new SortItem { Slot = slot, Key = _particles[slot].Birth };
        }
        _sort.AsSpan(0, count).Sort(SortDescending);
        var start = 0;
        while (start < count - 1)
        {
            // One strip per MaxTrailPoints + 1 particles, the next one overlapping by one.
            var n = Math.Min(count - start, MaxTrailPoints + 1);
            var points = new PointBuffer();
            var ages = new AgeBuffer();
            for (var k = 0; k < n; k++)
            {
                ref var p = ref _particles[_sort[start + k].Slot];
                points[k] = ParticleWorld(ref p);
                ages[k] = (start + k) / (float)(count - 1);
            }
            AddStrip(points, ages, n, Vector4.One, 1f, 1f, e, effect, view, start, runIndex);
            start += n - 1;
        }
    }

    // A camera-facing strip through points (newest first); u: 0..1 along the trail.
    private void AddStrip(in PointBuffer points, in AgeBuffer u, int n, Vector4 color, float size, float strength, in VfxEmitter3D e, Vfx3D effect, in VfxView3D view,
        int ribbonStart, int ribbonRun = -1)
    {
        if (_trailVertexCount + n * 2 > MaxTrailVertices || _trailIndexCount + (n - 1) * 6 > _trailIndices!.Length)
        {
            LastDroppedTrailStrips++;
            DroppedTrailStrips++;
            return;
        }
        var total = 0f;
        for (var i = 1; i < n; i++) total += Vector3.Distance(points[i - 1], points[i]);
        if (total <= 1e-5f) return;
        var baseVertex = (uint)_trailVertexCount;
        var along = 0f;
        for (var i = 0; i < n; i++)
        {
            if (i > 0) along += Vector3.Distance(points[i - 1], points[i]);
            var tangent = points[Math.Min(i + 1, n - 1)] - points[Math.Max(i - 1, 0)];
            var toCamera = view.ToCamera(points[i]);
            var side = Vector3.Cross(tangent, toCamera);
            side = side.LengthSquared() > 1e-12f ? Vector3.Normalize(side) : view.Right;
            var t = Math.Clamp(u[i], 0f, 1f);
            var pointColor = color;
            var pointSize = size;
            if (ribbonRun >= 0)
            {
                ref var p = ref _particles[_sort[ribbonStart + i].Slot];
                ref var run = ref _runs[ribbonRun];
                strength = p.Strength;
                pointColor = e.TrailInheritParticleColor != 0 ? ParticleColor(ref p, ref run, effect) : Vector4.One;
                pointSize = e.TrailSizeAffectsWidth != 0 ? ParticleSize(ref p, ref run, effect).X : 1f;
            }
            var width = pointSize * VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.TrailWidth], effect.Curves, t, 0.5f, strength);
            var c = pointColor * VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.TrailColorOverTrail], effect.Gradients, t, 0.5f, strength)
                    * VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.TrailColorOverLifetime], effect.Gradients, t, 0.5f, strength);
            var uCoord = e.TrailTextureMode == VfxTrailTextureMode3D.Tile ? along : along / total;
            var normal = toCamera.LengthSquared() > 1e-12f ? Vector3.Normalize(toCamera) : -view.Forward;
            var offset = side * (width * 0.5f);
            _trailVertices![_trailVertexCount++] = new MeshVertex3D(points[i] - offset, normal, default, new Vector2(uCoord, 1f), c);
            _trailVertices[_trailVertexCount++] = new MeshVertex3D(points[i] + offset, normal, default, new Vector2(uCoord, 0f), c);
        }
        for (var i = 0; i < n - 1; i++)
        {
            var v = baseVertex + (uint)i * 2;
            _trailIndices![_trailIndexCount++] = v;
            _trailIndices[_trailIndexCount++] = v + 1;
            _trailIndices[_trailIndexCount++] = v + 3;
            _trailIndices[_trailIndexCount++] = v;
            _trailIndices[_trailIndexCount++] = v + 3;
            _trailIndices[_trailIndexCount++] = v + 2;
        }
    }
}
