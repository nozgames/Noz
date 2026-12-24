//
//  `MeshConvert fbx-info <in.fbx>`: what an FBX file holds, as far as a model conversion reads it
//  (a diagnostic): the version, the axis and unit settings, every object with what it is connected
//  to, and per geometry its vertices, its polygons by size and its layers.
//

using System.Globalization;
using System.Text;

namespace MeshConvert.Fbx;

public static class FbxInfo
{
    public static string Describe(string path)
    {
        var file = FbxFile.Read(path);
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)}: FBX {file.Version / 1000}.{file.Version % 1000 / 100}, {new FileInfo(path).Length} bytes\n");
        if (file.Root.Child("FBXHeaderExtension") is { } header)
            text.Append(CultureInfo.InvariantCulture, $"  creator: {header.Child("Creator")?.Text(0)}\n");
        if (file.Settings is { } settings)
        {
            text.Append("  settings:");
            foreach (var name in new[] { "UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign", "CoordAxis", "CoordAxisSign", "OriginalUpAxis", "OriginalUpAxisSign" })
                text.Append(CultureInfo.InvariantCulture, $" {name}={file.Whole(settings, name, -99)}");
            text.Append(CultureInfo.InvariantCulture, $" UnitScaleFactor={file.Number(settings, "UnitScaleFactor", -1)} OriginalUnitScaleFactor={file.Number(settings, "OriginalUnitScaleFactor", -1)}\n");
        }
        else text.Append("  no GlobalSettings\n");

        foreach (var made in file.Objects)
        {
            text.Append(CultureInfo.InvariantCulture, $"  {made.Name} {made.Id} '{made.ObjectName}' ({made.ObjectClass}, {made.Kind})");
            var over = file.Over(made.Id);
            if (over.Count > 0)
                text.Append(" -> " + string.Join(", ", over.Select(l => (l.Parent == 0 ? "scene" : $"{file.Object(l.Parent)?.Name} '{file.Object(l.Parent)?.ObjectName}'") + (l.Property.Length > 0 ? $" [{l.Property}]" : ""))));
            text.Append('\n');
            switch (made.Name)
            {
                case "Model":
                    foreach (var name in new[] { "Lcl Translation", "Lcl Rotation", "Lcl Scaling", "PreRotation", "PostRotation", "RotationPivot", "ScalingPivot", "RotationOffset", "ScalingOffset",
                                 "GeometricTranslation", "GeometricRotation", "GeometricScaling" })
                        if (made.Property(name) is { Values.Count: >= 7 } p)
                            text.Append(CultureInfo.InvariantCulture, $"      {name} = {p.Number(4):0.######}, {p.Number(5):0.######}, {p.Number(6):0.######}\n");
                    foreach (var name in new[] { "RotationActive", "RotationOrder", "InheritType" })
                        if (made.Property(name) is { Values.Count: >= 5 } p)
                            text.Append(CultureInfo.InvariantCulture, $"      {name} = {p.Whole(4)}\n");
                    break;
                case "Geometry":
                    Geometry(made, text);
                    break;
                case "Material":
                    foreach (var name in new[] { "DiffuseColor", "Diffuse", "BaseColor" })
                        if (made.Property(name) is { Values.Count: >= 7 } p)
                            text.Append(CultureInfo.InvariantCulture, $"      {name} = {p.Number(4):0.###}, {p.Number(5):0.###}, {p.Number(6):0.###}\n");
                    break;
                case "Texture" or "Video":
                    foreach (var name in new[] { "FileName", "Filename", "RelativeFilename", "Type" })
                        if (made.Child(name) is { } f) text.Append(CultureInfo.InvariantCulture, $"      {name}: {f.Text(0)}\n");
                    if (made.Child("Content") is { } content)
                        text.Append(CultureInfo.InvariantCulture, $"      Content: {content.Values.FirstOrDefault() switch { byte[] b => $"{b.Length} bytes", string s => $"text of {s.Length} characters", null => "empty", var o => o.GetType().Name }}\n");
                    break;
                case "Deformer" or "Pose" or "NodeAttribute":
                    text.Append(CultureInfo.InvariantCulture, $"      records: {string.Join(", ", made.Children.Select(c => c.Name).Distinct())}\n");
                    break;
            }
        }
        return text.ToString();
    }

    private static void Geometry(FbxRecord geometry, StringBuilder text)
    {
        var vertices = geometry.Child("Vertices")?.Numbers() ?? [];
        var index = geometry.Child("PolygonVertexIndex")?.Wholes() ?? [];
        var sizes = new SortedDictionary<int, int>();
        var run = 0;
        foreach (var i in index)
        {
            run++;
            if (i >= 0) continue;
            sizes[run] = sizes.GetValueOrDefault(run) + 1;
            run = 0;
        }
        text.Append(CultureInfo.InvariantCulture, $"      {vertices.Length / 3} vertices, {index.Length} polygon vertices, polygons by size: {string.Join(", ", sizes.Select(kv => $"{kv.Key}: {kv.Value}"))}\n");
        if (vertices.Length >= 3)
        {
            double[] lo = [double.MaxValue, double.MaxValue, double.MaxValue], hi = [double.MinValue, double.MinValue, double.MinValue];
            for (var i = 0; i + 2 < vertices.Length; i += 3)
                for (var k = 0; k < 3; k++)
                {
                    lo[k] = Math.Min(lo[k], vertices[i + k]);
                    hi[k] = Math.Max(hi[k], vertices[i + k]);
                }
            text.Append(CultureInfo.InvariantCulture, $"      bounds ({lo[0]:0.####}, {lo[1]:0.####}, {lo[2]:0.####}) .. ({hi[0]:0.####}, {hi[1]:0.####}, {hi[2]:0.####})\n");
        }
        foreach (var layer in geometry.Children.Where(c => c.Name.StartsWith("LayerElement", StringComparison.Ordinal)))
        {
            var arrays = layer.Children.Where(c => c.Values.Count == 1 && c.Values[0] is Array).Select(c => $"{c.Name}[{((Array)c.Values[0]).Length}]");
            text.Append(CultureInfo.InvariantCulture, $"      {layer.Name} {layer.Whole(0)} '{layer.Child("Name")?.Text(0)}': {layer.Child("MappingInformationType")?.Text(0)} / {layer.Child("ReferenceInformationType")?.Text(0)} {string.Join(" ", arrays)}\n");
        }
    }
}
