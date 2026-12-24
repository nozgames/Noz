//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The marker kinds a project describes, so the level editor can offer them by name, show each at a
//  glance and choose its properties from a list, and the import can check them, without the engine
//  knowing what they mean. editor.cfg, a line a kind, in the order they are offered:
//
//    [markers]
//    <id> = <marker> [<key>=<value> ...] [shape axes|box|uparrow|wall] [size <w> <h> <d>]
//           [color <#rrggbb>] [navmesh <m>] [ahead <m>]
//
//    high_ground = place kind=high_ground shape uparrow size 0.7 1.8 0.7 color #36d9f0 navmesh 0.5
//
//    <id>       its name: `high_ground` reads "High ground" in the add list and the outliner
//    <marker>   what a new one is called (`place`, then `place_2`, ...); a marker belongs to it by
//               the name's start, as games tell theirs: the end or a non-letter follows
//    key=value  its properties. Lines with the same <marker> are the kinds of one thing: a key's
//               choices are all their values, and changing it makes one kind into another. A key can
//               list its choices on one line too: zone=front|rear, the first a new one's
//    shape      how it is drawn at its position (LevelMarkerShapes), its size (m) and colour; what
//               isn't described is drawn by the marker's own type and size
//    navmesh    an enemy has to stand there: the import warns when no navigation mesh is within m of
//               it, or only a piece cut off from the rest
//    ahead      something solid has to be within m the way it faces, looked for at half its height
//               and across half its width: the import warns when nothing is; a new one turns to what
//               is nearest
//
//  A line that doesn't read is left out and said why (Problems). Without the section nothing here
//  does anything: markers are the plain ones of docs/LevelFormat.md.
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum LevelMarkerShape : byte
{
    Axes,           // by the marker's own type (axes, a cube) and size
    Box,
    UpArrow,        // a standing arrow: no facing
    Wall,           // the spot to stand on and a curved panel the way it faces
}

public sealed class LevelMarkerKind
{
    public required string Id { get; init; }
    public required string Marker { get; init; }
    public List<(string Key, string[] Values)> Props { get; } = [];
    public LevelMarkerShape Shape { get; internal set; }
    public Vector3 Size { get; internal set; } = Vector3.One;
    public Color Color { get; internal set; } = LevelMarkerKinds.DefaultColor;
    public float Navmesh { get; internal set; }     // m; 0: not asked for
    public float Ahead { get; internal set; }       // m; 0: not asked for

    public string Label => LevelMarkerKinds.Label(Id);
    public bool HasFacing => Shape != LevelMarkerShape.UpArrow;
    public bool HasOwnSize => Shape == LevelMarkerShape.Axes;       // drawn by the marker's, not the kind's

    // A new marker of this kind, at the origin, named after it.
    public LevelObject NewMarker()
    {
        var marker = new LevelObject { Kind = LevelObjectKind.Marker, Name = Marker, Size = Vector3.One };
        foreach (var (key, values) in Props) LevelMarkerKinds.SetProperty(marker, key, values[0]);
        return marker;
    }

    // Whether the properties are this kind's: every key it gives one value has that value.
    public bool Fits(Func<string, string?> property)
    {
        foreach (var (key, values) in Props)
            if (values.Length == 1 && !string.Equals(property(key), values[0], StringComparison.OrdinalIgnoreCase))
                return false;
        return true;
    }
}

public sealed class LevelMarkerKinds
{
    public const string Section = "markers";
    public static readonly Color DefaultColor = new(0.92f, 0.86f, 0.5f, 0.95f);

    public List<LevelMarkerKind> Kinds { get; } = [];
    public List<string> Problems { get; } = [];

    // ---- the project's ----

    private static EditorConfig? _loadedFrom;
    private static LevelMarkerKinds _loaded = new();

    // The open project's, read once (a line that doesn't read is logged then).
    public static LevelMarkerKinds Project
    {
        get
        {
            var config = EditorApplication.Config;
            if (ReferenceEquals(config, _loadedFrom)) return _loaded;
            _loadedFrom = config;
            _loaded = Of(config);
            foreach (var problem in _loaded.Problems) Log.Warning($"editor.cfg [{Section}] {problem}");
            return _loaded;
        }
    }

    public static LevelMarkerKinds Of(EditorConfig? config) =>
        config == null ? new() : Parse(config.GetKeys(Section).Select(k => new KeyValuePair<string, string>(k, config.GetString(Section, k, ""))));

    public static LevelMarkerKinds Parse(PropertySet props) =>
        Parse(props.GetKeys(Section).Select(k => new KeyValuePair<string, string>(k, props.GetString(Section, k, ""))));

    public static LevelMarkerKinds Parse(IEnumerable<KeyValuePair<string, string>> lines)
    {
        var kinds = new LevelMarkerKinds();
        foreach (var (key, value) in lines)
        {
            var id = key.Trim();
            if (id.Length == 0 || id[0] == '#') continue;
            if (Read(id, value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries), out var problem) is { } kind) kinds.Kinds.Add(kind);
            else kinds.Problems.Add($"{id} `{value}`: {problem}");
        }
        return kinds;
    }

    private static LevelMarkerKind? Read(string id, string[] words, out string? problem)
    {
        problem = null;
        if (words.Length == 0 || words[0].Contains('=') || !char.IsLetter(words[0][0]))
        {
            problem = "starts with the marker's name";
            return null;
        }
        var kind = new LevelMarkerKind { Id = id, Marker = words[0] };
        for (var i = 1; i < words.Length; i++)
        {
            var word = words[i];
            var eq = word.IndexOf('=');
            if (eq > 0)
            {
                var values = word[(eq + 1)..].Split('|', StringSplitOptions.RemoveEmptyEntries);
                if (values.Length == 0) { problem = $"`{word}` has no value"; return null; }
                kind.Props.Add((word[..eq], values));
                continue;
            }
            switch (word)
            {
                case "shape" when i + 1 < words.Length && Enum.TryParse<LevelMarkerShape>(words[i + 1], ignoreCase: true, out var shape) && !char.IsDigit(words[i + 1][0]):
                    kind.Shape = shape;
                    i++;
                    break;
                case "size" when i + 3 < words.Length && Number(words[i + 1], out var w) && Number(words[i + 2], out var h) && Number(words[i + 3], out var d):
                    kind.Size = new Vector3(w, h, d);
                    i += 3;
                    break;
                case "color" when i + 1 < words.Length && Hex(words[i + 1], out var color):
                    kind.Color = color;
                    i++;
                    break;
                case "navmesh" when i + 1 < words.Length && Number(words[i + 1], out var near):
                    kind.Navmesh = near;
                    i++;
                    break;
                case "ahead" when i + 1 < words.Length && Number(words[i + 1], out var reach):
                    kind.Ahead = reach;
                    i++;
                    break;
                default:
                    problem = $"`{word}`: key=value, shape axes|box|uparrow|wall, size <w> <h> <d>, color <#rrggbb>, navmesh <m> or ahead <m>";
                    return null;
            }
        }
        return kind;
    }

    private static bool Number(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value) && value > 0f;

    private static bool Hex(string text, out Color color)
    {
        var ok = uint.TryParse(text.AsSpan(text.StartsWith('#') ? 1 : 0), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb) && text.Length is 6 or 7;
        color = Color.FromRgb(rgb);
        return ok;
    }

    // ---- what a marker is ----

    public static string Label(string id)
    {
        var text = id.Replace('_', ' ');
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    public LevelMarkerKind? Find(string id) => Kinds.Find(k => string.Equals(k.Id, id, StringComparison.OrdinalIgnoreCase));

    private static bool Named(string name, string marker) =>
        name.StartsWith(marker, StringComparison.OrdinalIgnoreCase) && (name.Length == marker.Length || !char.IsLetter(name[marker.Length]));

    // The described marker a name belongs to (its <marker> word), null for a plain one.
    public string? Family(string name)
    {
        string? best = null;
        foreach (var kind in Kinds)
            if (Named(name, kind.Marker) && kind.Marker.Length > (best?.Length ?? 0)) best = kind.Marker;
        return best;
    }

    private IEnumerable<LevelMarkerKind> OfFamily(string family) => Kinds.Where(k => k.Marker == family);

    // Its kind; null for a plain marker, and for a described one whose properties are no kind's.
    public LevelMarkerKind? KindOf(string name, Func<string, string?> property) =>
        Family(name) is { } family ? OfFamily(family).FirstOrDefault(k => k.Fits(property)) : null;

    public LevelMarkerKind? KindOf(LevelObject obj) =>
        obj.Kind == LevelObjectKind.Marker && Kinds.Count > 0 ? KindOf(obj.Name, key => Property(obj, key)) : null;

    public string? Family(LevelObject obj) => obj.Kind == LevelObjectKind.Marker && Kinds.Count > 0 ? Family(obj.Name) : null;

    public static string? Property(LevelObject obj, string key)
    {
        foreach (var prop in obj.Props)
            if (prop.Name == key) return LevelFile.ValueText(prop.Value);
        return null;
    }

    // In the property's place, else after the others.
    public static void SetProperty(LevelObject obj, string key, string value)
    {
        var prop = new KdlProperty(key, LevelEditor.ParseValue(value));
        var at = obj.Props.FindIndex(p => p.Name == key);
        if (at >= 0) obj.Props[at] = prop;
        else obj.Props.Add(prop);
    }

    // The described properties of a family and each one's choices, in the lines' order.
    public List<(string Key, List<string> Choices)> Properties(string family)
    {
        var all = new List<(string Key, List<string> Choices)>();
        foreach (var kind in OfFamily(family))
            foreach (var (key, values) in kind.Props)
            {
                var at = all.FindIndex(p => p.Key == key);
                if (at < 0) { at = all.Count; all.Add((key, [])); }
                foreach (var value in values)
                    if (!all[at].Choices.Contains(value, StringComparer.OrdinalIgnoreCase)) all[at].Choices.Add(value);
            }
        return all;
    }

    // ---- the import's check ----

    // What is wrong with a level's described markers, a line each by name.
    public List<string> Check(IReadOnlyList<LevelMarker> markers, in NavMesh? nav,
        IReadOnlyList<(IReadOnlyList<Vector3> Positions, IReadOnlyList<uint> Indices)> solids, IReadOnlyList<LevelEntity>? entities = null)
    {
        var problems = new List<string>();
        (Vector3[] Positions, uint[] Indices)[]? meshes = null;
        var main = -1;
        foreach (var marker in markers)
        {
            if (Family(marker.Name) is not { } family) continue;
            var props = marker.Properties;
            var wrong = false;
            foreach (var (key, choices) in Properties(family))
            {
                var value = LevelMarker.GetProperty(props, key);
                if (value != null && choices.Contains(value, StringComparer.OrdinalIgnoreCase)) continue;
                problems.Add($"{marker.Name} {(string.IsNullOrEmpty(value) ? $"has no {key}" : $"has {key}={value}, which isn't one")} ({string.Join(", ", choices)})");
                wrong = true;
            }
            if (wrong || KindOf(marker.Name, key => LevelMarker.GetProperty(props, key)) is not { } kind) continue;
            var what = string.Create(CultureInfo.InvariantCulture, $"{marker.Name} ({kind.Id}) at ({marker.Position.X:0.##}, {marker.Position.Y:0.##}, {marker.Position.Z:0.##})");
            if (kind.Navmesh > 0f && nav is { } mesh)
            {
                var poly = Nav.FindNearestPoly(ref mesh, marker.Position, new Vector3(0.001f, kind.Navmesh, 0.001f), out _);
                if (poly < 0) poly = Nav.FindNearestPoly(ref mesh, marker.Position, new Vector3(kind.Navmesh), out _);
                if (main < 0) main = MainIsland(mesh);
                if (poly < 0)
                {
                    problems.Add($"{what} is off the navmesh: nothing can stand within {Text(kind.Navmesh)} m of it");
                    continue;
                }
                unsafe
                {
                    if (mesh.Polys[poly].Island != main)
                    {
                        problems.Add($"{what} is cut off from the rest of the navmesh: nothing can walk to it");
                        continue;
                    }
                }
            }
            if (kind.Ahead > 0f)
            {
                meshes ??= [.. solids.Select(s => (s.Positions.ToArray(), s.Indices.ToArray()))];
                // marker.Yaw is filled when a level is read: here only its rotation is known.
                var yaw = LevelMarker.YawFromRotation(marker.Rotation);
                if (!SolidAhead(kind, marker.Position, Vector3.TransformNormal(-Vector3.UnitZ, LevelFile.RotationMatrix(yaw, null)), meshes, entities))
                    problems.Add($"{what} has nothing solid within {Text(kind.Ahead)} m the way it faces");
            }
        }
        return problems;
    }

    private static string Text(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    // Where what is ahead is looked for: at half the height, at the middle and either side of it.
    public static IEnumerable<Vector3> Feelers(LevelMarkerKind kind, Vector3 position, Vector3 facing)
    {
        var side = new Vector3(-facing.Z, 0f, facing.X) * kind.Size.X * 0.25f;
        var from = position + new Vector3(0f, kind.Size.Y * 0.5f, 0f);
        yield return from;
        yield return from - side;
        yield return from + side;
    }

    private static bool SolidAhead(LevelMarkerKind kind, Vector3 position, Vector3 facing, (Vector3[] Positions, uint[] Indices)[] meshes, IReadOnlyList<LevelEntity>? entities)
    {
        foreach (var from in Feelers(kind, position, facing))
        {
            foreach (var (positions, indices) in meshes)
                if (LevelEdit.RayTriangles(from, facing, positions, indices, out var distance, out _) && distance <= kind.Ahead) return true;
            foreach (var entity in entities ?? [])
                foreach (var box in entity.Boxes ?? [])
                {
                    var matrix = Matrix4x4.CreateScale(entity.Scale) * Matrix4x4.CreateFromQuaternion(entity.Rotation) * Matrix4x4.CreateTranslation(entity.Position);
                    var (min, max) = LevelEdit.Bounds(box.Min, box.Max, matrix);
                    if (LevelEdit.RayBox(from, facing, min, max, out var enter) && enter <= kind.Ahead) return true;
                }
        }
        return false;
    }

    // The mesh's largest piece.
    private static unsafe int MainIsland(in NavMesh mesh)
    {
        var area = new float[Math.Max(1, mesh.IslandCount)];
        for (var p = 0; p < mesh.PolyCount; p++) area[mesh.Polys[p].Island] += mesh.Polys[p].Area;
        return Array.IndexOf(area, area.Max());
    }
}
