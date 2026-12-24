//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ;

public class NullGraphicsDriver : IGraphicsDriver
{
    public bool SupportsInstancing => true;

    private nuint _nextHandle = 1;

    public void Init(GraphicsDriverConfig config) { }
    public void Shutdown() { }

    public bool BeginFrame() => true;
    public void EndFrame() { }

    public void SetViewport(in RectInt viewport) { }
    public void SetScissor(in RectInt scissor) { }
    public void ClearScissor() { }

    public nuint CreateMesh<T>(int maxVertices, int maxIndices, BufferUsage usage, string name = "", MeshIndexFormat indexFormat = MeshIndexFormat.UInt16) where T : IVertex => _nextHandle++;
    public void DestroyMesh(nuint handle) { }
    public void BindMesh(nuint handle) { }
    public void UpdateMesh(nuint handle, ReadOnlySpan<byte> vertexData, ReadOnlySpan<ushort> indexData) { }
    public void UpdateMesh(nuint handle, ReadOnlySpan<byte> vertexData, ReadOnlySpan<uint> indexData) { }
    public void UpdateMeshVertices(nuint handle, int byteOffset, ReadOnlySpan<byte> vertexData) { }
    public void UpdateMeshIndices(nuint handle, int byteOffset, ReadOnlySpan<byte> indexData) { }

    public nuint CreateUniformBuffer(int sizeInBytes, BufferUsage usage, string name = "") => _nextHandle++;
    public void DestroyBuffer(nuint handle) { }
    public void UpdateUniformBuffer(nuint buffer, int offsetBytes, ReadOnlySpan<byte> data) { }
    public void BindUniformBuffer(nuint buffer, int slot) { }

    public nuint CreateTexture(int width, int height, ReadOnlySpan<byte> data, TextureFormat format = TextureFormat.RGBA8, TextureFilter filter = TextureFilter.Linear, string? name = null) => _nextHandle++;
    public void UpdateTexture(nuint handle, in Vector2Int size, ReadOnlySpan<byte> data) { }
    public void UpdateTextureRegion(nuint handle, in RectInt region, ReadOnlySpan<byte> data, int srcWidth = -1) { }
    public void DestroyTexture(nuint handle) { }
    public void BindTexture(nuint handle, int slot, TextureFilter filter = TextureFilter.Point) { }

    public nuint CreateTextureArray(int width, int height, int layers) => _nextHandle++;
    public nuint CreateTextureArray(int width, int height, byte[][] layerData, TextureFormat format, TextureFilter filter, string? name = null) => _nextHandle++;
    public void UpdateTextureLayer(nuint handle, int layer, ReadOnlySpan<byte> data) { }

    public nuint CreateShader(string name, ReadOnlySpan<byte> code, List<ShaderBinding> bindings, ShaderFlags flags = ShaderFlags.None) => _nextHandle++;
    public void DestroyShader(nuint handle) { }
    public void BindShader(nuint handle) { }

    public void SetBlendMode(BlendMode mode) { }
    public void SetDepthMode(DepthMode mode, bool colorWrite) { }
    public void SetTextureFilter(TextureFilter filter) { }
    public void SetUniform(string name, ReadOnlySpan<byte> data) { }

    public void SetGlobalsCount(int count) { }
    public void SetGlobals(int index, ReadOnlySpan<byte> data) { }
    public void BindGlobals(int index) { }

    public void DrawElements(int firstIndex, int indexCount, int baseVertex = 0) { }
    public void UpdateInstanceData(nuint stream, int byteOffset, ReadOnlySpan<byte> data) { }
    public void BindInstanceStream(nuint stream) { }
    public void DrawElementsInstanced(int firstIndex, int indexCount, int instanceCount, int firstInstance) { }

    public nuint CreateFence() => _nextHandle++;
    public void WaitFence(nuint fence) { }
    public void DeleteFence(nuint fence) { }

    public void BeginScenePass(Color clearColor) { }
    public void ResumeScenePass() { }
    public void EndScenePass() { }

    public nuint CreateRenderTexture(int width, int height, TextureFormat format = TextureFormat.BGRA8, int sampleCount = 1, string? name = null, bool depth = false) => _nextHandle++;
    public nuint GetRenderTextureDepthTexture(nuint renderTexture) => nuint.Zero;
    public void DestroyRenderTexture(nuint handle) { }
    public void BeginRenderTexturePass(nuint renderTexture, Color clearColor) { }
    public void ResumeRenderTexturePass(nuint renderTexture) { }
    public void EndRenderTexturePass() { }
    public Task<byte[]> ReadRenderTexturePixelsAsync(nuint renderTexture) => Task.FromResult(Array.Empty<byte>());
    public Task<Color> ReadPixelAsync(nuint renderTexture, int x, int y) => Task.FromResult(Color.Transparent);
}
