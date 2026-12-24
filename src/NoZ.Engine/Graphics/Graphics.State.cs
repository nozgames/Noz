//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public static unsafe partial class Graphics
{
    private struct State
    {
        public Color Color;
        public Color ClearColor;
        public bool LoadPass;
        public Shader? Shader;
        public Matrix3x2 Transform;
        public fixed ulong Textures[MaxTextures];
        public fixed byte TextureFilters[MaxTextures];
        public ushort SortLayer;
        public ushort SortGroup;
        public ushort SortIndex;
        public ushort BoneIndex;
        public BlendMode BlendMode;
        public DepthMode DepthMode;
        public bool NoColorWrite;
        public RectInt Viewport;
        public bool ScissorEnabled;
        public RectInt Scissor;
        public RenderMesh Mesh;
        public nuint InstanceStream;
        public float Opacity;
        public Color OverlayColor;
        public int DrawParameterIndex;
        public ushort UniformOverride;     // Graphics.UniformOverrides
    }

    public struct AutoState(bool pop) : IDisposable
    {
        private readonly bool _pop = pop;
        readonly void IDisposable.Dispose() { if (_pop) PopState(); }
    }

    public static Color OverlayColor => CurrentState.OverlayColor;

    public static AutoState PushState()
    {
        if (_stateStackDepth >= MaxStateStack - 1)
            return new AutoState(false);

        ref var current = ref _stateStack[_stateStackDepth];
        ref var next = ref _stateStack[++_stateStackDepth];

        next = current;
        return new AutoState(true);
    }

    public static void PopState()
    {
        if (_stateStackDepth == 0)
            return;

        ref var current = ref _stateStack[_stateStackDepth];
        ref var prev = ref _stateStack[--_stateStackDepth];

        var shaderChanged = current.Shader != prev.Shader;
        var blendChanged = current.BlendMode != prev.BlendMode || current.DepthMode != prev.DepthMode ||
                           current.NoColorWrite != prev.NoColorWrite;
        var texturesChanged = false;
        for (var i = 0; i < MaxTextures && !texturesChanged; i++)
            texturesChanged = current.Textures[i] != prev.Textures[i] ||
                              current.TextureFilters[i] != prev.TextureFilters[i];
        var viewportChanged = current.Viewport != prev.Viewport;
        var scissorChanged = current.ScissorEnabled != prev.ScissorEnabled ||
                             current.Scissor != prev.Scissor;
        var meshChanged = current.Mesh != prev.Mesh || current.InstanceStream != prev.InstanceStream;

        if (shaderChanged || blendChanged || texturesChanged || viewportChanged || scissorChanged || meshChanged ||
            current.DrawParameterIndex != prev.DrawParameterIndex || current.UniformOverride != prev.UniformOverride)
            _batchStateDirty = true;
    }

    private static void ResetState()
    {
        if (_activeRenderTexture != null)
        {
            Log.Warning("Recovering from leaked render pass - previous frame threw between BeginPass and EndPass");
            _activeRenderTexture = null;
            PostProcess.ForceReset();
        }

        _stateStackDepth = 0;
        _batchStateDirty = true;
        _currentBatchState = 0;
        CurrentState.Transform = Matrix3x2.Identity;
        CurrentState.SortGroup = 0;
        CurrentState.SortLayer = 0;
        CurrentState.Color = Color.White;
        CurrentState.Opacity = 1.0f;
        CurrentState.OverlayColor = Color.Transparent;
        CurrentState.DrawParameterIndex = 0;
        CurrentState.UniformOverride = 0;
        CurrentState.Shader = null;
        CurrentState.BlendMode = default;
        CurrentState.DepthMode = default;
        CurrentState.NoColorWrite = false;
        CurrentState.BoneIndex = 0;
        for (var i = 0; i < MaxTextures; i++)
        {
            CurrentState.Textures[i] = 0;
            CurrentState.TextureFilters[i] = (byte)TextureFilter.Linear;
        }

        CurrentState.ScissorEnabled = false;
        CurrentState.Scissor = RectInt.Zero;
        CurrentState.Viewport = RectInt.Zero;
        CurrentState.Mesh = _mesh;
        CurrentState.InstanceStream = 0;

        _currentPass = RenderPass.Scene;
        _rtPassIndex = 0;
        _rtPassCount = 0;
        _boneRow = 1;
        Camera = null;

        // Reset all pass projections to identity to ensure clean state
        for (var i = 0; i < MaxRenderPasses; i++)
            _passProjections[i] = Matrix4x4.Identity;

        SetViewport(0, 0, RenderSize.X, RenderSize.Y);
    }

    public static void SetCamera(Camera? camera)
    {
        Camera = camera;

        _batchStateDirty = true;
        if (camera == null) return;

        var viewport = camera.Viewport;
        if (viewport is { Width: > 0, Height: > 0 })
            SetViewport((int)viewport.X, (int)viewport.Y, (int)viewport.Width, (int)viewport.Height);

        var view = camera.ViewMatrix;
        var projection = new Matrix4x4(
            view.M11, view.M21, 0, view.M31,
            -view.M12, -view.M22, 0, -view.M32,
            0, 0, 1, 0,
            0, 0, 0, 1
        );

        _passProjections[(int)_currentPass] = projection;
    }

    /// <summary>
    /// Sets a System.Numerics row-vector view-projection matrix for subsequent
    /// draw commands. The renderer stores projections in the column-vector form
    /// expected by its shaders.
    /// </summary>
    public static void SetViewProjection(in Matrix4x4 viewProjection)
    {
        Camera = null;
        var projection = Matrix4x4.Transpose(viewProjection);
        if (_passProjections[(int)_currentPass] == projection)
            return;

        _passProjections[(int)_currentPass] = projection;
        _batchStateDirty = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetMesh(RenderMesh mesh)
    {
        if (CurrentState.Mesh == mesh) return;
        CurrentState.Mesh = mesh;
        _batchStateDirty = true;
    }

    public static RenderMesh CreateMesh<T>(int maxVertices, int maxIndices, BufferUsage usage, string name = "", MeshIndexFormat indexFormat = MeshIndexFormat.UInt16) where T : unmanaged, IVertex
    {
        var handle = Driver.CreateMesh<T>(maxVertices, maxIndices, usage, name, indexFormat);
        var hash = VertexFormatHash.Compute(T.GetFormatDescriptor().Attributes);
        return new RenderMesh(handle, hash, indexFormat);
    }

    public static void UpdateMesh<T>(RenderMesh mesh, ReadOnlySpan<T> vertices, ReadOnlySpan<ushort> indices)
        where T : unmanaged, IVertex
    {
        if (mesh.IndexFormat != MeshIndexFormat.UInt16)
            throw new InvalidOperationException("Cannot upload 16-bit indices to a 32-bit mesh.");
        Driver.UpdateMesh(mesh.Handle, MemoryMarshal.AsBytes(vertices), indices);
    }

    public static void UpdateMesh<T>(RenderMesh mesh, ReadOnlySpan<T> vertices, ReadOnlySpan<uint> indices)
        where T : unmanaged, IVertex
    {
        if (mesh.IndexFormat != MeshIndexFormat.UInt32)
            throw new InvalidOperationException("Cannot upload 32-bit indices to a 16-bit mesh.");
        Driver.UpdateMesh(mesh.Handle, MemoryMarshal.AsBytes(vertices), indices);
    }

    // Vertices from firstVertex on, written over the mesh's own (same layout); the rest and the
    // indices stay.
    public static void UpdateMeshVertices<T>(RenderMesh mesh, int firstVertex, ReadOnlySpan<T> vertices)
        where T : unmanaged, IVertex
    {
        if (mesh.Handle == nuint.Zero || vertices.IsEmpty) return;
        Driver.UpdateMeshVertices(mesh.Handle, checked(firstVertex * Unsafe.SizeOf<T>()), MemoryMarshal.AsBytes(vertices));
    }

    // 32-bit indices from firstIndex on, written over the mesh's own; the rest and the vertices
    // stay. With UpdateMeshVertices: append to a dynamic mesh, sending only what is new.
    public static void UpdateMeshIndices(RenderMesh mesh, int firstIndex, ReadOnlySpan<uint> indices)
    {
        if (mesh.Handle == nuint.Zero || indices.IsEmpty) return;
        if (mesh.IndexFormat != MeshIndexFormat.UInt32)
            throw new InvalidOperationException("Cannot upload 32-bit indices to a 16-bit mesh.");
        Driver.UpdateMeshIndices(mesh.Handle, checked(firstIndex * 4), MemoryMarshal.AsBytes(indices));
    }

    public static void DestroyMesh(RenderMesh mesh)
    {
        if (mesh.Handle != nuint.Zero)
            Driver.DestroyMesh(mesh.Handle);
    }

    public static void MultiplyTransform(in Matrix3x2 transform)
    {
        CurrentState.Transform = transform * CurrentState.Transform;
    }

    public static void ScaleTransform(float scale)
    {
        CurrentState.Transform = Matrix3x2.CreateScale(scale) * CurrentState.Transform;
    }

    public static void SetTransform(in Matrix3x2 transform)
    {
        CurrentState.Transform = transform;
    }

    public static void SetColor(Color color)
    {
        CurrentState.Color = color;
    }

    public static float Opacity => CurrentState.Opacity;

    public static void SetOpacity(float opacity)
    {
        CurrentState.Opacity = opacity;
    }

    public static void SetShader(Shader shader)
    {
        if (shader == CurrentState.Shader) return;
        CurrentState.Shader = shader;
        _batchStateDirty = true;
    }

    public static void SetTexture(nuint texture, int slot = 0)
    {
        Debug.Assert(slot is >= 0 and < MaxTextures);
        if (CurrentState.Textures[slot] == texture) return;
        CurrentState.Textures[slot] = texture;
        _batchStateDirty = true;
    }

    public static void SetTexture(ITexture? texture, int slot = 0)
    {
        Debug.Assert(slot is >= 0 and < MaxTextures);
        var handle = texture?.Handle ?? nuint.Zero;
        if (CurrentState.Textures[slot] == handle) return;
        CurrentState.Textures[slot] = handle;
        _batchStateDirty = true;
    }

    public static void SetTexture(Atlas? atlas, int slot = 0)
    {
        Debug.Assert(slot is >= 0 and < MaxTextures);
        var handle = atlas?.Native ?? nuint.Zero;
        if (CurrentState.Textures[slot] == handle) return;
        CurrentState.Textures[slot] = handle;
        _batchStateDirty = true;
    }

    public static void SetSortGroup(int group)
    {
        Debug.Assert((group & 0xFFFF) == group);
        CurrentState.SortGroup = (ushort)group;
    }

    public const ushort MaxLayer = 0xFFF;

    public static void SetLayer(int layer)
    {
        Debug.Assert((layer & MaxLayer) == layer);
        CurrentState.SortLayer = (ushort)layer;
    }

    public static void SetTextureFilter(TextureFilter filter, int slot = 0)
    {
        Debug.Assert(slot is >= 0 and < MaxTextures);
        var filterByte = (byte)filter;
        if (CurrentState.TextureFilters[slot] == filterByte) return;
        CurrentState.TextureFilters[slot] = filterByte;
        _batchStateDirty = true;
    }

    public static void SetOverlayColor(Color color)
    {
        CurrentState.OverlayColor = color;
    }

    // Off: every pipeline is made at its first draw (--warmup off, to compare). Before the first Init.
    public static bool PipelinesAhead { get; set; } = true;

    // At a module's Init, beside its shader: a state it draws in, so the pipeline is made while the
    // game loads and not at the first draw that needs it, in the middle of a fight. Every state a
    // module can draw in is declared; a pipeline made at a draw is a miss the profiler names
    // (FrameCounter.Pso) and `first_fight` fails on.
    public static void PreparePipeline<TVertex>(Shader? shader, BlendMode blend, in PipelineTarget target, DepthMode depth = DepthMode.Shader, bool colorWrite = true)
        where TVertex : unmanaged, IVertex =>
        PreparePipeline(shader, blend, target, depth, colorWrite, TVertex.GetFormatDescriptor(), default);

    // The same for instanced draws.
    public static void PreparePipeline<TVertex, TInstance>(Shader? shader, BlendMode blend, in PipelineTarget target, DepthMode depth = DepthMode.Shader, bool colorWrite = true)
        where TVertex : unmanaged, IVertex where TInstance : unmanaged, IVertex =>
        PreparePipeline(shader, blend, target, depth, colorWrite, TVertex.GetFormatDescriptor(), TInstance.GetFormatDescriptor());

    private static void PreparePipeline(Shader? shader, BlendMode blend, in PipelineTarget target, DepthMode depth, bool colorWrite, in VertexFormatDescriptor vertex, in VertexFormatDescriptor instance)
    {
        if (!PipelinesAhead || shader == null || shader.Native == nuint.Zero) return;
        Driver.PreparePipeline(new PipelineDesc
        {
            Shader = shader.Native, Blend = blend, DepthMode = depth, NoColorWrite = !colorWrite,
            Vertex = vertex, Instance = instance, Target = target,
        });
    }

    public static void SetBlendMode(BlendMode blendMode)
    {
        CurrentState.BlendMode = blendMode;
        _batchStateDirty = true;
    }

    // The draws' depth over their shader's own (DepthMode.Shader: the shader's).
    public static void SetDepthMode(DepthMode depthMode)
    {
        CurrentState.DepthMode = depthMode;
        _batchStateDirty = true;
    }

    // Off: the draws write no colour, only depth (a depth prepass with a shader that draws colour).
    public static void SetColorWrite(bool write)
    {
        CurrentState.NoColorWrite = !write;
        _batchStateDirty = true;
    }

    public static void SetScissor(int x, int y, int width, int height) =>
        SetScissor(new RectInt(x, y, width, height));

    public static void SetScissor(in RectInt scissor)
    {
        if (CurrentState.ScissorEnabled && CurrentState.Scissor == scissor)
            return;

        CurrentState.ScissorEnabled = true;
        CurrentState.Scissor = scissor;
        _batchStateDirty = true;
    }

    public static void ClearScissor()
    {
        if (!CurrentState.ScissorEnabled)
            return;

        CurrentState.ScissorEnabled = false;
        _batchStateDirty = true;
    }

    public static void SetViewport(int x, int y, int width, int height) =>
        SetViewport(new RectInt(x, y, width, height));

    public static void SetViewport(in RectInt viewport)
    {
        if (CurrentState.Viewport == viewport)
            return;

        CurrentState.Viewport = viewport;
        _batchStateDirty = true;
    }

    public static void SetUniform(string name, ReadOnlySpan<byte> data)
    {
        Driver.SetUniform(name, data);
        RememberUniform(name, data);
        _batchStateDirty = true;
    }

    public static void SetUniform<T>(string name, in T data) where T : unmanaged
    {
        unsafe
        {
            fixed (T* ptr = &data)
            {
                Driver.SetUniform(name, new ReadOnlySpan<byte>(ptr, sizeof(T)));
                RememberUniform(name, new ReadOnlySpan<byte>(ptr, sizeof(T)));
            }
        }
        _batchStateDirty = true;
    }
}
