//
//  Reads a glTF 2.0 model (.glb, or .gltf with its buffers) into one triangle soup: every mesh
//  primitive (triangles) under the default scene's nodes, node transforms applied, positions in
//  glTF's space (metres, Y up, which is the .mesh's), TEXCOORD_0, and per triangle the material it
//  uses with its base colour (factor and decoded baseColorTexture). What the converter needs and
//  no more: no normals, skins or animations.
//
//  EXT_meshopt_compression is read (MeshoptDecoder.cs). KHR_mesh_quantization's
//  normalized integer attributes read as floats; Draco and KHR_meshopt_compression are refused.
//

using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert;

public sealed class GlbModel
{
    public List<Vector3> Positions = [];
    public List<Vector2> Uvs = [];                // glTF convention: v = 0 at the image's top
    public List<int> Triangles = [];              // 3 vertex indices a triangle
    public List<int> TriangleMaterial = [];       // per triangle: index into Materials, -1 none
    public List<ModelMaterial> Materials = [];
    public int Meshes, Primitives;
    public List<string> Notes = [];
    // A skinned model (Glb.Skin.cs): the skin's joints and clips, and per vertex its joints (into
    // Skin.Names) and weights as the file has them; null where a vertex has none.
    public GlbSkin? Skin;
    public List<(int Joint, float Weight)[]?> Weights = [];

    public int TriangleCount => Triangles.Count / 3;
}

public static partial class Glb
{
    private const uint GlbMagic = 0x46546C67;
    private const uint JsonChunkType = 0x4E4F534A;
    private const uint BinChunkType = 0x004E4942;
    private const int ComponentByte = 5120;
    private const int ComponentUnsignedByte = 5121;
    private const int ComponentShort = 5122;
    private const int ComponentUnsignedShort = 5123;
    private const int ComponentUnsignedInt = 5125;
    private const int ComponentFloat = 5126;
    private const int ModeTriangles = 4;

    public static GlbModel Load(string path)
    {
        var (document, glbBuffer) = ReadDocument(path);
        using var _ = document;
        var root = document.RootElement;
        ValidateAsset(root);
        var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var buffers = LoadBuffers(root, baseDirectory, glbBuffer);
        var model = new GlbModel();

        if (root.TryGetProperty("materials", out var materials) && materials.ValueKind == JsonValueKind.Array)
        {
            var images = new Dictionary<int, Image<Rgba32>>();
            var index = 0;
            foreach (var material in materials.EnumerateArray())
                model.Materials.Add(ReadMaterial(root, buffers, baseDirectory, material, index++, images, model.Notes));
        }

        if (!root.TryGetProperty("meshes", out var meshes) || meshes.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("glTF has no meshes.");
        var transforms = GetMeshNodeTransforms(root, model.Notes);
        model.Skin = ReadSkin(root, buffers, model.Notes);
        var meshIndex = 0;
        foreach (var mesh in meshes.EnumerateArray())
        {
            // The meshes the default scene's nodes place, with their transforms (as Blender's glTF
            // import, which leaves out a mesh no node uses); a file without nodes: every mesh as is.
            var placed = transforms.TryGetValue(meshIndex, out var world);
            var skinned = model.Skin != null && model.Skin.SkinnedMeshes.Contains(meshIndex);
            var rigid = model.Skin != null && model.Skin.RigidMeshes.TryGetValue(meshIndex, out var j) ? j : -1;
            meshIndex++;
            if (transforms.Count > 0 && !placed) continue;
            if (!placed) world = Matrix4x4.Identity;
            // A skinned mesh is where its joints bind it (glTF ignores its node's transform).
            if (skinned) world = model.Skin!.MeshBind;
            model.Meshes++;
            foreach (var primitive in mesh.GetProperty("primitives").EnumerateArray())
            {
                var before = model.Positions.Count;
                ReadPrimitive(root, buffers, primitive, world, model);
                if (model.Skin != null) AddWeights(root, buffers, primitive, model, before, skinned, rigid);
            }
        }
        if (model.TriangleCount == 0)
            throw new InvalidDataException("glTF has no triangles.");
        return model;
    }

    private static ModelMaterial ReadMaterial(JsonElement root, BufferSet buffers, string baseDirectory, JsonElement material,
        int index, Dictionary<int, Image<Rgba32>> images, List<string> notes)
    {
        var result = new ModelMaterial { Name = GetString(material, "name", $"material_{index}") };
        if (!material.TryGetProperty("pbrMetallicRoughness", out var pbr)) return result;
        if (pbr.TryGetProperty("baseColorFactor", out var factor) && factor.ValueKind == JsonValueKind.Array && factor.GetArrayLength() == 4)
            result.BaseColorFactor = new Vector4(factor[0].GetSingle(), factor[1].GetSingle(), factor[2].GetSingle(), factor[3].GetSingle());
        if (!pbr.TryGetProperty("baseColorTexture", out var textureInfo)) return result;
        if (GetInt32(textureInfo, "texCoord", 0) != 0)
            notes.Add($"material {result.Name}: baseColorTexture uses TEXCOORD_{GetInt32(textureInfo, "texCoord", 0)}; sampled with TEXCOORD_0");
        var texture = GetArrayElement(root, "textures", GetRequiredInt32(textureInfo, "index"));
        if (!texture.TryGetProperty("source", out var sourceElement))
            throw new NotSupportedException($"material {result.Name}: baseColorTexture has no 'source' image (texture extensions are not supported).");
        var imageIndex = sourceElement.GetInt32();
        if (!images.TryGetValue(imageIndex, out var image))
        {
            image = Image.Load<Rgba32>(ReadImage(root, buffers, baseDirectory, imageIndex));
            images.Add(imageIndex, image);
        }
        result.BaseColor = image;
        return result;
    }

    private static void ReadPrimitive(JsonElement root, BufferSet buffers, JsonElement primitive, Matrix4x4 world, GlbModel model)
    {
        model.Primitives++;
        var mode = GetInt32(primitive, "mode", ModeTriangles);
        if (mode != ModeTriangles)
        {
            model.Notes.Add($"a primitive with mode {mode} (not triangles) is left out");
            return;
        }
        if (primitive.TryGetProperty("extensions", out var ext) && ext.TryGetProperty("KHR_draco_mesh_compression", out _))
            throw new NotSupportedException("Draco-compressed primitives (KHR_draco_mesh_compression) are not supported.");
        var attributes = primitive.GetProperty("attributes");
        var positions = CreateAccessor(root, buffers, GetRequiredInt32(attributes, "POSITION"));
        positions.RequireComponents(3, "POSITION");
        Accessor? uvs = null;
        if (attributes.TryGetProperty("TEXCOORD_0", out var uvElement))
        {
            uvs = CreateAccessor(root, buffers, uvElement.GetInt32());
            uvs.RequireComponents(2, "TEXCOORD_0");
        }
        var material = primitive.TryGetProperty("material", out var materialElement) ? materialElement.GetInt32() : -1;
        if (material >= model.Materials.Count) throw new InvalidDataException($"glTF material index {material} is out of range.");

        var baseVertex = model.Positions.Count;
        for (var i = 0; i < positions.Count; i++)
        {
            var p = Vector3.Transform(positions.ReadVector3(i), world);
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                throw new InvalidDataException("glTF POSITION has a non-finite value.");
            model.Positions.Add(p);
            model.Uvs.Add(uvs != null ? uvs.ReadVector2(i) : Vector2.Zero);
        }

        // A transform that mirrors (negative determinant) turns the winding: swap two corners back.
        var flip = world.GetDeterminant() < 0;
        if (primitive.TryGetProperty("indices", out var indicesElement))
        {
            var indices = CreateAccessor(root, buffers, indicesElement.GetInt32());
            for (var i = 0; i + 2 < indices.Count; i += 3)
            {
                var a = (int)indices.ReadIndex(i);
                var b = (int)indices.ReadIndex(i + 1);
                var c = (int)indices.ReadIndex(i + 2);
                if (a >= positions.Count || b >= positions.Count || c >= positions.Count)
                    throw new InvalidDataException("glTF index is out of range.");
                AddTriangle(model, baseVertex, a, b, c, flip, material);
            }
        }
        else
        {
            for (var i = 0; i + 2 < positions.Count; i += 3)
                AddTriangle(model, baseVertex, i, i + 1, i + 2, flip, material);
        }
    }

    private static void AddTriangle(GlbModel model, int baseVertex, int a, int b, int c, bool flip, int material)
    {
        model.Triangles.Add(baseVertex + a);
        model.Triangles.Add(baseVertex + (flip ? c : b));
        model.Triangles.Add(baseVertex + (flip ? b : c));
        model.TriangleMaterial.Add(material);
    }

    // ---- nodes ----

    private static Dictionary<int, Matrix4x4> GetMeshNodeTransforms(JsonElement root, List<string> notes)
    {
        var result = new Dictionary<int, Matrix4x4>();
        if (!root.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
            return result;
        var nodeCount = nodes.GetArrayLength();
        var roots = new List<int>();
        if (root.TryGetProperty("scenes", out var scenes) && scenes.ValueKind == JsonValueKind.Array && scenes.GetArrayLength() > 0)
        {
            var scene = GetArrayElement(root, "scenes", GetInt32(root, "scene", 0));
            if (scene.TryGetProperty("nodes", out var sceneNodes) && sceneNodes.ValueKind == JsonValueKind.Array)
                foreach (var node in sceneNodes.EnumerateArray())
                    roots.Add(node.GetInt32());
        }
        else
        {
            var isChild = new bool[nodeCount];
            foreach (var node in nodes.EnumerateArray())
                if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                    foreach (var child in children.EnumerateArray())
                        if ((uint)child.GetInt32() < (uint)nodeCount)
                            isChild[child.GetInt32()] = true;
            for (var i = 0; i < nodeCount; i++)
                if (!isChild[i]) roots.Add(i);
        }
        var visited = new bool[nodeCount];
        foreach (var node in roots)
            Visit(node, Matrix4x4.Identity);
        return result;

        void Visit(int nodeIndex, Matrix4x4 parent)
        {
            if ((uint)nodeIndex >= (uint)nodeCount)
                throw new InvalidDataException($"glTF node index {nodeIndex} is out of range.");
            if (visited[nodeIndex]) return;
            visited[nodeIndex] = true;
            var node = nodes[nodeIndex];
            var world = GetLocalTransform(node) * parent;
            if (node.TryGetProperty("mesh", out var meshElement))
            {
                var mesh = meshElement.GetInt32();
                if (!result.TryGetValue(mesh, out var existing))
                    result.Add(mesh, world);
                else if (existing != world)
                    notes.Add($"mesh {mesh} is instanced by several nodes; the first node's transform is used");
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray())
                    Visit(child.GetInt32(), world);
        }
    }

    // glTF matrices are column-major for column vectors; read in order they are the row-vector
    // matrix System.Numerics uses. TRS composes as scale, then rotation, then translation.
    private static Matrix4x4 GetLocalTransform(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var matrix) && matrix.ValueKind == JsonValueKind.Array)
        {
            if (matrix.GetArrayLength() != 16)
                throw new InvalidDataException("glTF node matrix must have 16 elements.");
            var m = new float[16];
            for (var i = 0; i < 16; i++) m[i] = matrix[i].GetSingle();
            return new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        }
        var scale = ReadVector3(node, "scale", Vector3.One);
        var translation = ReadVector3(node, "translation", Vector3.Zero);
        var rotation = Quaternion.Identity;
        if (node.TryGetProperty("rotation", out var r) && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() == 4)
            rotation = new Quaternion(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle(), r[3].GetSingle());
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }

    private static Vector3 ReadVector3(JsonElement element, string propertyName, Vector3 defaultValue)
    {
        if (!element.TryGetProperty(propertyName, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 3)
            return defaultValue;
        return new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
    }

    // ---- document and buffers ----

    private static (JsonDocument Document, byte[]? GlbBuffer) ReadDocument(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (!path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            return (JsonDocument.Parse(bytes), null);
        if (bytes.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4)) != GlbMagic)
            throw new InvalidDataException("Invalid GLB header.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4)) != 2)
            throw new NotSupportedException("Only glTF/GLB version 2 is supported.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8, 4)) != bytes.Length)
            throw new InvalidDataException("GLB declared length does not match the file length.");
        byte[]? jsonBytes = null;
        byte[]? binBytes = null;
        var offset = 12;
        while (offset < bytes.Length)
        {
            if (offset > bytes.Length - 8)
                throw new InvalidDataException("GLB contains a truncated chunk header.");
            var chunkLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4)));
            var chunkType = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4, 4));
            offset += 8;
            if (chunkLength < 0 || offset > bytes.Length - chunkLength)
                throw new InvalidDataException("GLB contains a truncated chunk.");
            if (chunkType == JsonChunkType && jsonBytes == null)
                jsonBytes = bytes.AsSpan(offset, chunkLength).ToArray();
            else if (chunkType == BinChunkType && binBytes == null)
                binBytes = bytes.AsSpan(offset, chunkLength).ToArray();
            offset += chunkLength;
        }
        if (jsonBytes == null)
            throw new InvalidDataException("GLB does not contain a JSON chunk.");
        return (JsonDocument.Parse(jsonBytes), binBytes);
    }

    private static void ValidateAsset(JsonElement root)
    {
        if (!root.TryGetProperty("asset", out var asset) || !asset.TryGetProperty("version", out var versionElement))
            throw new InvalidDataException("glTF asset metadata is missing.");
        var version = versionElement.GetString();
        if (version == null || !version.StartsWith("2.", StringComparison.Ordinal))
            throw new NotSupportedException($"Only glTF 2.x is supported (found '{version ?? "unknown"}').");
        if (!root.TryGetProperty("extensionsRequired", out var required) || required.ValueKind != JsonValueKind.Array)
            return;
        foreach (var extension in required.EnumerateArray())
        {
            var name = extension.GetString();
            if (name is "KHR_draco_mesh_compression" or "KHR_meshopt_compression")
                throw new NotSupportedException($"Required glTF extension '{name}' is not supported.");
        }
    }

    // Buffers by index; null for an EXT_meshopt_compression fallback buffer (a placeholder only
    // compressed buffer views reference), which is never loaded.
    private static BufferSet LoadBuffers(JsonElement root, string baseDirectory, byte[]? glbBuffer)
    {
        if (!root.TryGetProperty("buffers", out var buffersElement) || buffersElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("glTF does not contain a buffers array.");
        var buffers = new byte[]?[buffersElement.GetArrayLength()];
        var index = 0;
        foreach (var bufferElement in buffersElement.EnumerateArray())
        {
            var fallback = bufferElement.TryGetProperty("extensions", out var bufferExtensions) &&
                           bufferExtensions.TryGetProperty("EXT_meshopt_compression", out var bufferMeshopt) &&
                           GetBoolean(bufferMeshopt, "fallback", false);
            var hasUri = bufferElement.TryGetProperty("uri", out var uriElement);
            if (fallback || (!hasUri && !(index == 0 && glbBuffer != null)))
            {
                buffers[index++] = null;
                continue;
            }
            var data = hasUri
                ? ReadBufferUri(uriElement.GetString() ?? throw new InvalidDataException("glTF buffer URI is null."), baseDirectory)
                : glbBuffer!;
            var declaredLength = GetRequiredInt32(bufferElement, "byteLength");
            if (declaredLength < 0 || data.Length < declaredLength)
                throw new InvalidDataException($"glTF buffer {index} is {data.Length} bytes but declares {declaredLength} bytes.");
            buffers[index++] = data;
        }
        return new BufferSet(root, buffers);
    }

    private readonly record struct ViewData(byte[] Data, int Offset, int Length);

    // Resolves buffer views to bytes, decoding EXT_meshopt_compression views once each.
    private sealed class BufferSet(JsonElement root, byte[]?[] buffers)
    {
        private readonly Dictionary<int, byte[]> _decoded = [];

        public ViewData GetView(int viewIndex)
        {
            var view = GetArrayElement(root, "bufferViews", viewIndex);
            var viewLength = GetRequiredInt32(view, "byteLength");
            if (viewLength < 0)
                throw new InvalidDataException($"glTF bufferView {viewIndex} has a negative length.");
            if (view.TryGetProperty("extensions", out var extensions) && extensions.TryGetProperty("EXT_meshopt_compression", out var meshopt))
            {
                if (!_decoded.TryGetValue(viewIndex, out var decoded))
                {
                    decoded = DecodeMeshopt(meshopt, viewIndex, viewLength);
                    _decoded.Add(viewIndex, decoded);
                }
                return new ViewData(decoded, 0, decoded.Length);
            }
            var data = GetBuffer(GetRequiredInt32(view, "buffer"), viewIndex);
            var offset = GetInt32(view, "byteOffset", 0);
            if (offset < 0 || (long)offset + viewLength > data.Length)
                throw new InvalidDataException($"glTF bufferView {viewIndex} extends beyond its buffer.");
            return new ViewData(data, offset, viewLength);
        }

        private byte[] GetBuffer(int bufferIndex, int viewIndex)
        {
            if ((uint)bufferIndex >= (uint)buffers.Length)
                throw new InvalidDataException($"glTF buffer index {bufferIndex} is out of range.");
            return buffers[bufferIndex] ?? throw new InvalidDataException(
                $"glTF bufferView {viewIndex} reads buffer {bufferIndex}, which has no data (an EXT_meshopt_compression fallback buffer).");
        }

        private byte[] DecodeMeshopt(JsonElement meshopt, int viewIndex, int viewLength)
        {
            var source = GetBuffer(GetRequiredInt32(meshopt, "buffer"), viewIndex);
            var offset = GetInt32(meshopt, "byteOffset", 0);
            var length = GetRequiredInt32(meshopt, "byteLength");
            var stride = GetRequiredInt32(meshopt, "byteStride");
            var count = GetRequiredInt32(meshopt, "count");
            if (offset < 0 || length < 0 || (long)offset + length > source.Length)
                throw new InvalidDataException($"glTF bufferView {viewIndex}: compressed data extends beyond its buffer.");
            if (stride <= 0 || count < 0)
                throw new InvalidDataException($"glTF bufferView {viewIndex}: invalid EXT_meshopt_compression byteStride or count.");
            var mode = MeshoptDecoder.ParseMode(GetString(meshopt, "mode", ""));
            var filter = MeshoptDecoder.ParseFilter(GetString(meshopt, "filter", "NONE"));
            var decoded = new byte[Math.Max(checked(count * stride), viewLength)];
            try
            {
                MeshoptDecoder.Decode(decoded, count, stride, source.AsSpan(offset, length), mode, filter);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
            {
                throw new InvalidDataException($"glTF bufferView {viewIndex}: {ex.Message}", ex);
            }
            return decoded;
        }
    }

    private static byte[] ReadImage(JsonElement root, BufferSet buffers, string baseDirectory, int imageIndex)
    {
        var image = GetArrayElement(root, "images", imageIndex);
        if (image.TryGetProperty("uri", out var uriElement))
            return ReadBufferUri(uriElement.GetString() ?? throw new InvalidDataException("glTF image URI is null."), baseDirectory);
        var view = buffers.GetView(GetRequiredInt32(image, "bufferView"));
        return view.Data.AsSpan(view.Offset, view.Length).ToArray();
    }

    private static byte[] ReadBufferUri(string uri, string baseDirectory)
    {
        if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var comma = uri.IndexOf(',');
            if (comma < 0 || !uri[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("Only base64-encoded glTF data URIs are supported.");
            try { return Convert.FromBase64String(uri[(comma + 1)..]); }
            catch (FormatException ex) { throw new InvalidDataException("glTF buffer contains an invalid base64 data URI.", ex); }
        }
        if (Uri.TryCreate(uri, UriKind.Absolute, out var absoluteUri))
        {
            if (!absoluteUri.IsFile)
                throw new NotSupportedException($"Remote glTF buffer URI '{uri}' is not supported.");
            return File.ReadAllBytes(absoluteUri.LocalPath);
        }
        var relativePath = Uri.UnescapeDataString(uri).Replace('/', Path.DirectorySeparatorChar);
        return File.ReadAllBytes(Path.GetFullPath(Path.Combine(baseDirectory, relativePath)));
    }

    private static Accessor CreateAccessor(JsonElement root, BufferSet buffers, int accessorIndex)
    {
        var accessorElement = GetArrayElement(root, "accessors", accessorIndex);
        if (accessorElement.TryGetProperty("sparse", out var sparse) && GetInt32(sparse, "count", 0) > 0)
            throw new NotSupportedException("Sparse glTF accessors are not supported.");
        var componentType = GetRequiredInt32(accessorElement, "componentType");
        var componentSize = GetComponentSize(componentType);
        var componentCount = GetComponentCount(GetRequiredString(accessorElement, "type"));
        var count = GetRequiredInt32(accessorElement, "count");
        if (count < 0)
            throw new InvalidDataException("glTF accessor count cannot be negative.");
        var normalized = GetBoolean(accessorElement, "normalized", false);
        if (!accessorElement.TryGetProperty("bufferView", out var bufferViewIndexElement))
            return new Accessor(null, 0, 0, componentType, componentCount, count, normalized);
        var bufferViewIndex = bufferViewIndexElement.GetInt32();
        var bufferViewElement = GetArrayElement(root, "bufferViews", bufferViewIndex);
        var view = buffers.GetView(bufferViewIndex);
        var accessorOffset = GetInt32(accessorElement, "byteOffset", 0);
        var elementSize = checked(componentSize * componentCount);
        var stride = GetInt32(bufferViewElement, "byteStride", elementSize);
        if (accessorOffset < 0 || stride < elementSize)
            throw new InvalidDataException("glTF accessor contains an invalid offset, length, or stride.");
        var start = checked(view.Offset + accessorOffset);
        var requiredLength = count == 0 ? 0L : checked((long)(count - 1) * stride + elementSize);
        var end = checked((long)start + requiredLength);
        if (end > (long)view.Offset + view.Length || end > view.Data.Length)
            throw new InvalidDataException("glTF accessor extends beyond its buffer view.");
        return new Accessor(view.Data, start, stride, componentType, componentCount, count, normalized);
    }

    private static JsonElement GetArrayElement(JsonElement root, string propertyName, int index)
    {
        if (index < 0 || !root.TryGetProperty(propertyName, out var array) ||
            array.ValueKind != JsonValueKind.Array || index >= array.GetArrayLength())
            throw new InvalidDataException($"glTF {propertyName} index {index} is out of range.");
        return array[index];
    }

    private static string GetRequiredString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new InvalidDataException($"glTF property '{propertyName}' is missing or invalid.");

    private static int GetRequiredInt32(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.TryGetInt32(out var result)
            ? result
            : throw new InvalidDataException($"glTF property '{propertyName}' is missing or invalid.");

    private static int GetInt32(JsonElement element, string propertyName, int defaultValue) =>
        element.TryGetProperty(propertyName, out var value) && value.TryGetInt32(out var result) ? result : defaultValue;

    private static bool GetBoolean(JsonElement element, string propertyName, bool defaultValue) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : defaultValue;

    private static string GetString(JsonElement element, string propertyName, string defaultValue) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? defaultValue : defaultValue;

    private static int GetComponentCount(string accessorType) => accessorType switch
    {
        "SCALAR" => 1,
        "VEC2" => 2,
        "VEC3" => 3,
        "VEC4" => 4,
        "MAT4" => 16,
        _ => throw new NotSupportedException($"glTF accessor type '{accessorType}' is not supported for mesh data."),
    };

    private static int GetComponentSize(int componentType) => componentType switch
    {
        ComponentByte or ComponentUnsignedByte => 1,
        ComponentShort or ComponentUnsignedShort => 2,
        ComponentUnsignedInt or ComponentFloat => 4,
        _ => throw new NotSupportedException($"glTF component type {componentType} is not supported."),
    };

    private sealed class Accessor(byte[]? data, int start, int stride, int componentType, int componentCount, int count, bool normalized)
    {
        public int Count => count;

        public void RequireComponents(int expected, string semantic)
        {
            if (componentCount != expected)
                throw new InvalidDataException($"glTF {semantic} accessor must have {expected} components.");
        }

        public Vector2 ReadVector2(int index) => new(ReadFloat(index, 0), ReadFloat(index, 1));

        public Vector3 ReadVector3(int index) => new(ReadFloat(index, 0), ReadFloat(index, 1), ReadFloat(index, 2));

        public int Components => componentCount;

        public float Read(int index, int component) => ReadFloat(index, component);

        public uint ReadIndex(int index)
        {
            if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index));
            if (data == null) return 0;
            var offset = checked(start + index * stride);
            return componentType switch
            {
                ComponentUnsignedByte => data[offset],
                ComponentUnsignedShort => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2)),
                ComponentUnsignedInt => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4)),
                _ => throw new InvalidDataException($"Component type {componentType} cannot be used for indices."),
            };
        }

        private float ReadFloat(int index, int component)
        {
            if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index));
            if (data == null) return 0;
            var offset = checked(start + index * stride + component * GetComponentSize(componentType));
            return componentType switch
            {
                ComponentFloat => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4))),
                ComponentByte => Normalize(unchecked((sbyte)data[offset])),
                ComponentUnsignedByte => Normalize(data[offset]),
                ComponentShort => Normalize(BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(offset, 2))),
                ComponentUnsignedShort => Normalize(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2))),
                ComponentUnsignedInt => Normalize(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4))),
                _ => throw new NotSupportedException($"glTF component type {componentType} is not supported."),
            };
        }

        private float Normalize(sbyte value) => normalized ? MathF.Max(value / 127f, -1f) : value;
        private float Normalize(byte value) => normalized ? value / 255f : value;
        private float Normalize(short value) => normalized ? MathF.Max(value / 32767f, -1f) : value;
        private float Normalize(ushort value) => normalized ? value / 65535f : value;
        private float Normalize(uint value) => normalized ? value / (float)uint.MaxValue : value;
    }
}
