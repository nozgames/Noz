//
//  An FBX model (quads and polygons, which a GLB cannot hold) read as a
//  SourceModel, its polygons kept. Only the reading is here; what the converter does with a
//  model (weld, placement, palette) is the same for a GLB and an FBX (Converter.cs).
//
//    - every Model of kind Mesh with a Geometry: its control points (Vertices) and polygons
//      (PolygonVertexIndex, where a negative index is the polygon's last corner, written as
//      -(index + 1)); polygons of fewer than 3 corners (loose edges) are left out;
//    - UVs from the geometry's first LayerElementUV: mapped ByPolygonVertex (one per corner),
//      ByVertice (one per control point) or AllSame, referenced Direct or IndexToDirect
//      (UVIndex); v flipped to glTF's convention (0 at the image's top), which the rest of the
//      tool reads;
//    - materials: the ones connected to the model, in the file's order; LayerElementMaterial
//      says which a polygon uses (AllSame, ByPolygon). A material's base colour is the Texture
//      connected to its DiffuseColor: the picture embedded in the file (the Texture's Video,
//      Content: bytes in a binary file, base64 text in an ASCII one), else a file by the
//      Texture's or Video's RelativeFilename / FileName, looked for from the FBX's folder; with
//      no picture, its DiffuseColor;
//    - where it stands: a control point through its node's geometric transform, the node's own
//      transform (FbxClips.PlaceOf: Lcl Translation, Rotation, Scaling, pre and post rotation,
//      pivots) under its parents', then the file's axes and unit (GlobalSettings: UpAxis ->
//      +Y, FrontAxis -> +Z, CoordAxis -> +X, UnitScaleFactor centimetres a unit) into .mesh
//      space: metres, Y up, the front toward +Z, which is where glTF puts the same model. A
//      transform that mirrors turns the polygons' winding back.
//
//  A file Blender wrote: Y up in the settings, the geometry itself Z up under a
//  node turned -90 degrees about X, and either UnitScaleFactor 1 with the node scaled 100 or
//  UnitScaleFactor 100 with no scale; both come out in metres here.
//
//  Normals, smoothing groups and edge creases are not read (the converter smooths by angle, as
//  it does a GLB).
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Fbx;

public static class FbxModel
{
    public static SourceModel Load(string path)
    {
        var scene = FbxClips.Load(path);
        var file = scene.File;
        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var model = new SourceModel { Format = "fbx" };
        var mesh = model.Mesh;
        var materialIndex = new Dictionary<long, int>();
        var images = new Dictionary<long, Image<Rgba32>?>();
        int meshes = 0, loose = 0, withoutUv = 0;
        var corners = new List<int>();
        var uvs = new List<Vector2>();

        foreach (var node in scene.Models)
        {
            if (node.Kind != "Mesh") continue;
            var under = file.Under(node.Id);
            var geometry = under.Where(l => l.Property.Length == 0).Select(l => file.Object(l.Child)).FirstOrDefault(o => o is { Name: "Geometry" });
            if (geometry == null) continue;
            if (geometry.Child("Vertices")?.Numbers() is not { } vertices || geometry.Child("PolygonVertexIndex")?.Wholes() is not { } index)
            {
                model.Notes.Add($"mesh '{node.ObjectName}' has no Vertices or PolygonVertexIndex (kind {geometry.Kind}); left out");
                continue;
            }
            meshes++;

            // The node's materials, in the order the file connects them.
            var nodeMaterials = new List<int>();
            foreach (var link in under)
            {
                if (link.Property.Length > 0 || file.Object(link.Child) is not { Name: "Material" } material) continue;
                if (!materialIndex.TryGetValue(material.Id, out var at))
                {
                    materialIndex[material.Id] = at = model.Materials.Count;
                    model.Materials.Add(ReadMaterial(file, material, path, folder, images, model.Notes));
                }
                nodeMaterials.Add(at);
            }

            // Geometry -> node -> scene -> .mesh space.
            var geometric = Matrix4x4.CreateScale(FbxClips.Vector(file, node, "GeometricScaling", Vector3.One)) *
                            Matrix4x4.CreateFromQuaternion(FbxClips.Euler(FbxClips.Vector(file, node, "GeometricRotation", Vector3.Zero), 0)) *
                            Matrix4x4.CreateTranslation(FbxClips.Vector(file, node, "GeometricTranslation", Vector3.Zero));
            var world = geometric * Matrix4x4.CreateTranslation(FbxClips.WithinOf(scene, node.Id)) * FbxClips.RestWorld(scene, node.Id) * scene.ToOurs;
            var flip = world.GetDeterminant() < 0;

            var baseVertex = mesh.Positions.Count;
            var count = vertices.Length / 3;
            for (var i = 0; i < count; i++)
            {
                var p = Vector3.Transform(new Vector3((float)vertices[i * 3], (float)vertices[i * 3 + 1], (float)vertices[i * 3 + 2]), world);
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                    throw new InvalidDataException($"FBX mesh '{node.ObjectName}' has a vertex that is not a number.");
                mesh.Positions.Add(p);
                mesh.Source.Add(baseVertex + i);
            }

            var uvLayer = Layer(geometry, "LayerElementUV");
            var uvValues = uvLayer?.Child("UV")?.Numbers();
            var uvIndex = uvLayer?.Child("UVIndex")?.Wholes();
            var uvMapping = uvLayer?.Child("MappingInformationType")?.Text(0) ?? "";
            var uvDirect = (uvLayer?.Child("ReferenceInformationType")?.Text(0) ?? "Direct") == "Direct" || uvIndex == null;
            if (uvValues == null) model.Notes.Add($"mesh '{node.ObjectName}' has no UVs: its faces take their material's colour");
            else if (uvMapping is not ("ByPolygonVertex" or "ByVertice" or "ByVertex" or "ByControlPoint" or "AllSame"))
            {
                model.Notes.Add($"mesh '{node.ObjectName}': UVs mapped {uvMapping} are not read");
                uvValues = null;
            }

            var materialLayer = Layer(geometry, "LayerElementMaterial");
            var materialOf = materialLayer?.Child("Materials")?.Wholes();
            var byPolygon = materialLayer?.Child("MappingInformationType")?.Text(0) == "ByPolygon";

            var polygon = 0;
            corners.Clear();
            uvs.Clear();
            for (var i = 0; i < index.Length; i++)
            {
                var last = index[i] < 0;
                var v = last ? -index[i] - 1 : index[i];
                if (v >= count) throw new InvalidDataException($"FBX mesh '{node.ObjectName}': polygon vertex {v} is outside its {count} vertices.");
                corners.Add(baseVertex + v);
                var uv = Vector2.Zero;
                if (uvValues != null)
                {
                    var at = uvMapping switch { "ByPolygonVertex" => i, "AllSame" => 0, _ => v };
                    if (!uvDirect) at = at < uvIndex!.Length ? uvIndex[at] : -1;
                    if (at >= 0 && at * 2 + 1 < uvValues.Length) uv = new Vector2((float)uvValues[at * 2], 1f - (float)uvValues[at * 2 + 1]);
                    else withoutUv++;
                }
                uvs.Add(uv);
                if (!last) continue;

                if (corners.Count >= 3)
                {
                    var slot = materialOf == null || materialOf.Length == 0 ? 0 : byPolygon && polygon < materialOf.Length ? materialOf[polygon] : materialOf[0];
                    var material = slot >= 0 && slot < nodeMaterials.Count ? nodeMaterials[slot] : -1;
                    if (flip)
                    {
                        corners.Reverse(1, corners.Count - 1);
                        uvs.Reverse(1, uvs.Count - 1);
                    }
                    mesh.AddFace(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(corners), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(uvs), material);
                }
                else loose++;
                polygon++;
                corners.Clear();
                uvs.Clear();
            }
            if (corners.Count > 0) model.Notes.Add($"mesh '{node.ObjectName}': its last polygon is not closed; left out");
        }

        if (meshes == 0 || mesh.FaceCount == 0) throw new InvalidDataException("FBX has no mesh with polygons.");
        if (meshes > 1) model.Notes.Add($"{meshes} meshes, read as one");
        if (loose > 0) model.Notes.Add($"{loose} polygon(s) of fewer than 3 corners (loose edges) left out");
        if (withoutUv > 0) model.Notes.Add($"{withoutUv} polygon corners have no UV; read at the texture's corner");
        var skins = file.Objects.Count(o => o is { Name: "Deformer", Kind: "Skin" });
        if (skins > 0) model.Notes.Add($"the FBX has a skin ({file.Objects.Count(o => o is { Name: "Deformer", Kind: "Cluster" })} clusters), which is not read: the mesh comes out static");
        model.Meshes = meshes;
        (model.SourceTriangles, model.SourceQuads, model.SourceNgons) = mesh.FaceSizes();
        Compact(mesh);
        return model;
    }

    // The geometry's first layer element of a kind (the one layer 0 uses, in every file seen).
    private static FbxRecord? Layer(FbxRecord geometry, string name) =>
        geometry.All(name).OrderBy(l => l.Whole(0)).FirstOrDefault();

    // Only the vertices a polygon uses, in their order (as a GLB's are kept).
    private static void Compact(PolyMesh mesh)
    {
        var remap = new int[mesh.Positions.Count];
        Array.Fill(remap, -1);
        foreach (var v in mesh.Corners) remap[v] = 0;
        var positions = new List<Vector3>();
        var sources = new List<int>();
        for (var i = 0; i < remap.Length; i++)
        {
            if (remap[i] < 0) continue;
            remap[i] = positions.Count;
            positions.Add(mesh.Positions[i]);
            sources.Add(mesh.Source[i]);
        }
        for (var i = 0; i < mesh.Corners.Count; i++) mesh.Corners[i] = remap[mesh.Corners[i]];
        mesh.Positions = positions;
        mesh.Source = sources;
    }

    private static ModelMaterial ReadMaterial(FbxFile file, FbxRecord material, string path, string folder, Dictionary<long, Image<Rgba32>?> images, List<string> notes)
    {
        var colour = file.Vector(material, "DiffuseColor", 0.8, 0.8, 0.8);
        var result = new ModelMaterial { Name = material.ObjectName, BaseColorFactor = new Vector4((float)colour[0], (float)colour[1], (float)colour[2], 1f) };
        // The texture on the base colour: DiffuseColor (Blender, Maya's Lambert and Phong), else
        // whatever property names a diffuse or base colour.
        var links = file.Under(material.Id).Where(l => file.Object(l.Child) is { Name: "Texture" }).ToList();
        var link = links.FirstOrDefault(l => l.Property == "DiffuseColor");
        if (link.Child == 0)
            link = links.FirstOrDefault(l => l.Property.Contains("diffuse", StringComparison.OrdinalIgnoreCase) || l.Property.Contains("base", StringComparison.OrdinalIgnoreCase));
        if (link.Child == 0)
        {
            if (links.Count > 0) notes.Add($"material {result.Name}: no texture on its DiffuseColor ({string.Join(", ", links.Select(l => l.Property))}); its colour is used");
            return result;
        }
        var texture = file.Object(link.Child)!;
        if (!images.TryGetValue(texture.Id, out var image))
        {
            image = ReadImage(file, texture, path, folder, notes, result.Name);
            images[texture.Id] = image;
        }
        result.BaseColor = image;
        return result;
    }

    private static Image<Rgba32>? ReadImage(FbxFile file, FbxRecord texture, string path, string folder, List<string> notes, string material)
    {
        var videos = file.Under(texture.Id).Select(l => file.Object(l.Child)).Where(o => o is { Name: "Video" }).Select(o => o!).ToList();
        foreach (var video in videos)
        {
            var bytes = video.Child("Content")?.Values.FirstOrDefault(v => v is byte[] or string) switch
            {
                byte[] raw => raw,
                string text when text.Length > 0 => Base64(video.Child("Content")!),
                _ => null,
            };
            if (bytes is not { Length: > 0 }) continue;
            try
            {
                var image = Image.Load<Rgba32>(bytes);
                notes.Add($"material {material}: base colour {image.Width}x{image.Height} embedded in the FBX ({Path.GetFileName(Name(video, "RelativeFilename", "Filename", "FileName"))}, {bytes.Length} bytes)");
                return image;
            }
            catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException or NotSupportedException)
            {
                notes.Add($"material {material}: the picture embedded in the FBX does not read ({e.Message})");
            }
        }

        // A file: as the FBX names it from its own folder, by its name alone there, in the
        // folder an FBX's embedded media unpack to (<name>.fbm), or where the absolute path says.
        var named = new List<string>();
        foreach (var record in videos.Prepend(texture))
        {
            if (Name(record, "RelativeFilename") is { Length: > 0 } relative) named.Add(relative);
            if (Name(record, "FileName", "Filename") is { Length: > 0 } absolute) named.Add(absolute);
        }
        var tried = new List<string>();
        foreach (var name in named)
        {
            var clean = name.Replace('\\', '/');
            var leaf = clean[(clean.LastIndexOf('/') + 1)..];
            string[] candidates =
            [
                Path.IsPathRooted(clean) ? clean : Path.Combine(folder, clean),
                Path.Combine(folder, leaf),
                Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".fbm", leaf),
            ];
            foreach (var candidate in candidates)
            {
                if (tried.Contains(candidate)) continue;
                tried.Add(candidate);
                if (!File.Exists(candidate)) continue;
                try
                {
                    var image = Image.Load<Rgba32>(candidate);
                    notes.Add($"material {material}: base colour {image.Width}x{image.Height} from {candidate}");
                    return image;
                }
                catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException or NotSupportedException)
                {
                    notes.Add($"material {material}: {candidate} does not read as a picture ({e.Message})");
                }
            }
        }
        notes.Add($"material {material}: its base colour texture is not in the FBX and no file was found ({(named.Count > 0 ? string.Join(", ", named.Distinct()) : "no file name")}); its colour is used");
        return null;
    }

    private static string Name(FbxRecord record, params string[] names)
    {
        foreach (var name in names)
            if (record.Child(name)?.Text(0) is { Length: > 0 } text) return text;
        return "";
    }

    // An ASCII file's Content: base64 text, in one piece or several.
    private static byte[]? Base64(FbxRecord content)
    {
        try { return Convert.FromBase64String(string.Concat(content.Values.OfType<string>())); }
        catch (FormatException) { return null; }
    }
}
