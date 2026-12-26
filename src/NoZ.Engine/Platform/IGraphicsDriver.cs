//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Platform;

/// <summary>Vertex layout by value. Drivers copy the attributes when creating a mesh.</summary>
public struct VertexFormatDescriptor : IEquatable<VertexFormatDescriptor>
{
    public VertexAttribute[] Attributes;
    public int Stride;

    public readonly bool Equals(VertexFormatDescriptor other)
    {
        if (Stride != other.Stride) return false;
        if (ReferenceEquals(Attributes, other.Attributes)) return true;
        var count = Attributes?.Length ?? 0;
        if (count != (other.Attributes?.Length ?? 0)) return false;
        for (var i = 0; i < count; i++)
        {
            var a = Attributes![i]; var b = other.Attributes![i];
            if (a.Location != b.Location || a.Components != b.Components || a.Type != b.Type ||
                a.Offset != b.Offset || a.Normalized != b.Normalized) return false;
        }
        return true;
    }
    public override readonly bool Equals(object? obj) => obj is VertexFormatDescriptor other && Equals(other);
    public override readonly int GetHashCode()
    {
        var hash = new HashCode(); hash.Add(Stride);
        if (Attributes != null)
            foreach (var a in Attributes)
            {
                hash.Add(a.Location); hash.Add(a.Components); hash.Add(a.Type);
                hash.Add(a.Offset); hash.Add(a.Normalized);
            }
        return hash.ToHashCode();
    }
}

public enum BufferUsage
{
    Static,     // Data set once
    Dynamic,    // Data updated frequently
    Stream      // Data updated every frame
}

public enum MeshIndexFormat : byte
{
    UInt16,
    UInt32
}

// Which of a shader asset's codes a driver is given (Shader.Load): the editor's DXIL container
// (Direct3D 12) or the Metal Shading Language source stored beside it (Metal compiles it at load).
public enum ShaderCodeFormat : byte
{
    Dxil,
    MetalSource,
}

public class GraphicsDriverConfig
{
    public required IPlatform Platform { get; set; }
    public bool VSync { get; set; } = true;
    public int MaxGlobalSnapshots { get; set; } = GraphicsConfig.DefaultMaxGlobalSnapshots;
    public int MaxMeshes { get; set; } = GraphicsConfig.DefaultMaxMeshes;
    public int SceneSampleCount { get; set; } = 1;
}

// What a draw is made into, as far as its pipeline is concerned (PipelineDesc).
public struct PipelineTarget
{
    public bool IsScene;            // the scene pass and what is made like it: the scene's samples, whatever they are now
    public int Samples;
    public TextureFormat Format;    // Depth32F: a depth-only target (a shadow map)
    public bool Depth;

    public static PipelineTarget Scene => new() { IsScene = true, Format = TextureFormat.BGRA8, Depth = true };
    public static PipelineTarget DepthOnly => new() { Samples = 1, Format = TextureFormat.Depth32F, Depth = true };
    // A render texture's, as CreateRenderTexture is given them.
    public static PipelineTarget Of(TextureFormat format, int samples = 1, bool depth = false) => new() { Samples = samples, Format = format, Depth = depth };
}

// Everything a pipeline is made from: a draw's state and its target.
public struct PipelineDesc
{
    public nuint Shader;
    public BlendMode Blend;
    public DepthMode DepthMode;
    public bool NoColorWrite;
    public VertexFormatDescriptor Vertex;
    public VertexFormatDescriptor Instance;     // default: not instanced
    public PipelineTarget Target;
}

public interface IGraphicsDriver
{
    // Before the window exists (Application.Init): what Init needs that the window doesn't (the
    // device), started on a worker, so it is made while the window is; Init waits for it.
    void BeginInit() { }
    void Init(GraphicsDriverConfig config);
    void Shutdown();

    bool BeginFrame();
    void EndFrame();

    void SetViewport(in RectInt viewport);
    void SetScissor(in RectInt scissor);
    void ClearScissor();

    nuint CreateMesh<T>(int maxVertices, int maxIndices, BufferUsage usage, string name = "", MeshIndexFormat indexFormat = MeshIndexFormat.UInt16) where T : IVertex;
    void DestroyMesh(nuint handle);
    void BindMesh(nuint handle);
    void UpdateMesh(nuint handle, ReadOnlySpan<byte> vertexData, ReadOnlySpan<ushort> indexData);
    void UpdateMesh(nuint handle, ReadOnlySpan<byte> vertexData, ReadOnlySpan<uint> indexData);
    // A four-byte-aligned range of a mesh's vertex buffer, byteOffset from its start; the rest of
    // it and the indices stay as they are (an editor's live attribute change).
    void UpdateMeshVertices(nuint handle, int byteOffset, ReadOnlySpan<byte> vertexData);
    // The same for the index buffer (indices in the mesh's own format): a range added to a
    // dynamic mesh without sending again what is already there.
    void UpdateMeshIndices(nuint handle, int byteOffset, ReadOnlySpan<byte> indexData);

    nuint CreateUniformBuffer(int sizeInBytes, BufferUsage usage, string name = "");
    void DestroyBuffer(nuint handle);
    void UpdateUniformBuffer(nuint buffer, int offsetBytes, ReadOnlySpan<byte> data);
    void BindUniformBuffer(nuint buffer, int slot);

    nuint CreateTexture(int width, int height, ReadOnlySpan<byte> data, TextureFormat format = TextureFormat.RGBA8, TextureFilter filter = TextureFilter.Linear, string? name=null);
    void UpdateTexture(nuint handle, in Vector2Int size, ReadOnlySpan<byte> data);
    void UpdateTextureRegion(nuint handle, in RectInt region, ReadOnlySpan<byte> data, int srcWidth = -1);
    void DestroyTexture(nuint handle);
    void BindTexture(nuint handle, int slot, TextureFilter filter = TextureFilter.Point);

    nuint CreateTextureArray(int width, int height, int layers);
    nuint CreateTextureArray(int width, int height, byte[][] layerData, TextureFormat format, TextureFilter filter, string? name=null);
    void UpdateTextureLayer(nuint handle, int layer, ReadOnlySpan<byte> data);

    ShaderCodeFormat ShaderCodeFormat => ShaderCodeFormat.Dxil;

    // The shader asset's code for this driver (ShaderCodeFormat): Direct3D 12 gets the
    // editor's "NZDX" DXIL container (see NoZ.Editor's Dxc), Metal the UTF-8 Metal Shading
    // Language source.
    nuint CreateShader(string name, ReadOnlySpan<byte> code, List<ShaderBinding> bindings, ShaderFlags flags = ShaderFlags.None);
    void DestroyShader(nuint handle);
    void BindShader(nuint handle);

    // The pipeline a coming draw will need, made on another thread (Graphics.PreparePipeline). The
    // driver keeps the description: a changed scene sample count or a new device makes it again.
    void PreparePipeline(in PipelineDesc desc) { }

    void SetBlendMode(BlendMode mode);
    // The draw's depth over its shader's flags, and whether it writes colour (Graphics.SetDepthMode
    // / SetColorWrite).
    void SetDepthMode(DepthMode mode, bool colorWrite);
    void SetTextureFilter(TextureFilter filter);
    void SetUniform(string name, ReadOnlySpan<byte> data);

    void SetGlobalsCount(int count);
    // A snapshot's slot reads zero past `data` (a shader's globals may be longer than the draw
    // parameters given).
    void SetGlobals(int index, ReadOnlySpan<byte> data);
    void BindGlobals(int index);

    void DrawElements(int firstIndex, int indexCount, int baseVertex = 0);
    /// <summary>Whether this driver supports slot-1 instance streams and indexed instancing.</summary>
    bool SupportsInstancing => false;
    /// <summary>Upload a four-byte-aligned range into a vertex-only mesh (zero indices).</summary>
    void UpdateInstanceData(nuint stream, int byteOffset, ReadOnlySpan<byte> data) =>
        throw new NotSupportedException("This graphics driver does not support instancing.");
    /// <summary>Bind slot 1, or disable instancing with zero. Zero remains valid on older drivers.</summary>
    void BindInstanceStream(nuint stream)
    {
        if (stream != 0) throw new NotSupportedException("This graphics driver does not support instancing.");
    }
    void DrawElementsInstanced(int firstIndex, int indexCount, int instanceCount, int firstInstance) =>
        throw new NotSupportedException("This graphics driver does not support instancing.");

    void SetVSync(bool vsync) { }

    // MSAA samples of the scene pass (the window). Depth everywhere is reversed-Z: near is 1,
    // far is 0, cleared to 0, nearer passes Greater (Graphics3D.ReverseZ). A changed count is
    // taken at the next BeginFrame; the driver may give fewer than asked for.
    int SceneSampleCount => 1;
    void SetSceneSampleCount(int samples) { }

    // How many times the driver replaced its GPU device (D3D12: device-lost recovery). Handles
    // stay valid and textures and meshes come back with their contents, but every render
    // texture is made again empty. Read from any thread; 0 for a driver that never replaces
    // its device (Metal, the null driver).
    int DeviceGeneration => 0;

    nuint CreateFence();
    void WaitFence(nuint fence);
    void DeleteFence(nuint fence);

    // A single-sample copy of the depth drawn so far in the current pass, made by
    // CopyPassDepth (Graphics.CopyPassDepth records it between draws): R32F, the nearest
    // sample (the largest, reversed-Z) when multisampled, sized like the pass. One handle for
    // the whole run; zero when the driver can't copy depth.
    nuint PassDepthCopyTexture => nuint.Zero;
    void CopyPassDepth() { }

    // GPU timing (FrameProfiler): a timestamp in the frame's commands from which its GPU time goes
    // to section (Graphics.GpuMark records them where they sort among the draws). Drivers that
    // read timestamps back set FrameProfiler.GpuTiming and report each frame with ReportGpu.
    void GpuMark(int section) { }

    // The frame begun on this thread is handed to the render thread, which calls TakeFrame before it
    // draws and ends it (GraphicsConfig.RenderThread). For what belongs to one thread.
    void HandOverFrame() { }
    void TakeFrame() { }

    // After the last pass of a replay of the frame's batches: the scene (or internal render texture)
    // pass is not resumed from here on, so its multisampled samples and depth are not needed
    // past its resolve.
    void EndPasses() { }

    void BeginScenePass(Color clearColor);
    void ResumeScenePass();
    void EndScenePass();

    // Render Texture support (BGRA8 default matches swap chain format for pipeline compatibility)
    nuint CreateRenderTexture(int width, int height, TextureFormat format = TextureFormat.BGRA8, int sampleCount = 1, string? name = null, bool depth = false);
    // Borrowed single-sample depth; MSAA resolves the nearest (reversed-Z: maximum 0..1)
    // sample at EndRenderTexturePass. Zero when depth sampling is unsupported.
    nuint GetRenderTextureDepthTexture(nuint renderTexture) => nuint.Zero;
    void DestroyRenderTexture(nuint handle);
    void BeginRenderTexturePass(nuint renderTexture, Color clearColor);
    void ResumeRenderTexturePass(nuint renderTexture);
    void EndRenderTexturePass();
    Task<byte[]> ReadRenderTexturePixelsAsync(nuint renderTexture);
    Task<Color> ReadPixelAsync(nuint renderTexture, int x, int y);
#if NOZ_DIAGNOSTICS
    // Between frames: waits for the GPU and answers every readback asked for so far.
    void FinishReadbacks() { }
#endif
}
