//
//  A model put somewhere without changing its file: `<model>@x,y,z[,yaw]` or `<model>@<box.json>`
//  (picture-box's JSON: its `offset`), wherever `render` and `measure` take a model, and
//  `--place` / `--other-place` for the same. The model is turned `yaw` degrees about y (+z toward
//  +x) about its own origin, then its origin moved to x, y, z: what `render <a.mesh>@x,y,z` did, and
//  where picture-box says the converted item's origin goes.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace MeshConvert;

public readonly record struct Placement(Vector3 Offset, float Yaw, string? From = null)
{
    public static readonly Placement None = new(Vector3.Zero, 0);

    public bool IsNone => Offset == Vector3.Zero && Yaw == 0;

    public Vector3 Apply(Vector3 p)
    {
        if (Yaw != 0) p = Vector3.Transform(p, Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw * MathF.PI / 180));
        return p + Offset;
    }

    public void ApplyAll(Vector3[] points)
    {
        for (var i = 0; i < points.Length; i++) points[i] = Apply(points[i]);
    }

    public JsonObject Json()
    {
        var o = new JsonObject { ["offset"] = Measures.J(Offset), ["yaw"] = Math.Round(Yaw, 3) };
        if (From != null) o["from"] = From;
        return o;
    }

    public override string ToString() =>
        FormattableString.Invariant($"{Offset.X:0.####},{Offset.Y:0.####},{Offset.Z:0.####}") + (Yaw != 0 ? FormattableString.Invariant($",{Yaw:0.###}") : "");

    // "x,y,z", "x,y,z,yaw", or "<box.json>" (with or without a leading @): null when it is none of them.
    public static Placement? TryParse(string text)
    {
        var t = text.StartsWith('@') ? text[1..] : text;
        if (t.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(t)) throw new ArgumentException($"no placement file {t}");
            var node = JsonNode.Parse(File.ReadAllText(t)) ?? throw new ArgumentException($"{t}: not JSON");
            var offset = node["offset"] as JsonArray ?? throw new ArgumentException($"{t}: no `offset` (picture-box's JSON has it)");
            if (offset.Count != 3) throw new ArgumentException($"{t}: `offset` is not x, y, z");
            var yaw = node["yaw"] is { } y ? (float)y : 0;
            return new Placement(new Vector3((float)offset[0]!, (float)offset[1]!, (float)offset[2]!), yaw, Path.GetFullPath(t));
        }
        var words = t.Split(',');
        if (words.Length is not (3 or 4)) return null;
        var n = new float[words.Length];
        for (var i = 0; i < words.Length; i++)
            if (!float.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) return null;
        return new Placement(new Vector3(n[0], n[1], n[2]), words.Length == 4 ? n[3] : 0);
    }

    public static Placement Parse(string text, string what) =>
        TryParse(text) ?? throw new ArgumentException($"{what} {text}: x,y,z[,yaw] or @<box.json> (picture-box's)");

    // "<model>@<placement>": the file and where it goes (null: the spec names a file as it is).
    public static (string Path, Placement? Place) Split(string spec)
    {
        var at = spec.LastIndexOf('@');
        if (at <= 0) return (spec, null);
        // A box file's name could hold an @: try the last @ first, then the first.
        foreach (var cut in new[] { at, spec.IndexOf('@') }.Distinct())
        {
            if (cut <= 0) continue;
            var rest = spec[(cut + 1)..];
            if (rest.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !File.Exists(rest.TrimStart('@'))) continue;
            if (TryParse(rest) is { } place) return (spec[..cut], place);
        }
        return (spec, null);
    }
}
