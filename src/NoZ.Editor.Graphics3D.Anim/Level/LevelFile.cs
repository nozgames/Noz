//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The native text level (`.level`, KDL v2; docs/LevelFormat.md): placed kit pieces and
//  props (`mesh`), entity assets (`entity`), collision boxes (`clip`), point lights (`light`),
//  named markers (`marker`), organising `group`s and the level's `environment`. Engine
//  coordinates: metres, Y up; `yaw` in degrees counter-clockwise seen from above (0 faces -Z);
//  `rotation x y z` (XYZ Euler degrees) only when tilted. LevelDocument builds the runtime
//  Level3D from it (the pieces converted by ScenePieceLibrary, the build LevelBuilder's).
//
//  Parse throws a KdlException (file(line,col)) only when the text is not KDL or an object is
//  missing what it must have (a name, an asset, a clip's kind) or a value has the wrong count;
//  anything an import can carry on past (an unknown node, property or environment key, a second
//  object with a name already used, an unknown clip kind) is a Diagnostic and the item is skipped.
//  Write is the canonical form, one object per line (a game's converter writes the same form): a file read and written again unchanged is the same bytes. Comments are not kept yet
//  (KdlDocument keeps no trivia), so a save drops them.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public readonly record struct LevelDiagnostic(string File, int Line, int Column, string Message)
{
    public override string ToString() => Line > 0 ? $"{File}({Line},{Column}): {Message}" : $"{File}: {Message}";
}

public enum LevelObjectKind
{
    Group,
    Mesh,
    Entity,
    Clip,
    Light,
    Marker,
}

public sealed class LevelObject
{
    public LevelObjectKind Kind;
    public string Name = "";
    public string Asset = "";                   // mesh, entity: the asset's name
    public bool Collide = true;                 // mesh: false leaves the piece's collision out (render only)
    public LevelCollisionKind ClipKind;         // clip
    public string MarkerType = LevelFile.DefaultMarkerType;  // marker: the empty's display type, lower case
    public Vector3 Position;
    public float Yaw;                           // degrees; used when Rotation is null
    public Vector3? Rotation;                   // XYZ Euler degrees (engine axes), when tilted
    public Vector3 Scale = Vector3.One;
    public Vector3 Size = Vector3.One;          // clip: the box's edges; marker: half extents
    public Vector3 Color = Vector3.One;         // light
    public float Radius = LevelFile.DefaultLightRadius;
    public float Intensity = 1f;
    public float Flicker;
    public List<KdlProperty> Props = [];        // mesh, marker: custom properties; entity: overrides of its .meta's
    public bool Locked;                         // group
    public List<LevelObject>? Children;   // group
    public int Line;
    public int Column;

    public bool IsGroup => Kind == LevelObjectKind.Group;

    public Quaternion Orientation => LevelFile.Orientation(Yaw, Rotation);

    // Scale, then rotation, then translation (System.Numerics row vectors); quarter turns exact.
    public Matrix4x4 Matrix => LevelFile.Compose(Position, Yaw, Rotation, Scale);

    // Props as "key=value" text: numbers as the importer has always written them (invariant,
    // shortest double), strings as they are, booleans true/false.
    public IEnumerable<KeyValuePair<string, string>> PropertyText()
    {
        foreach (var prop in Props)
            yield return new(prop.Name, LevelFile.ValueText(prop.Value));
    }
}

public sealed class LevelFile
{
    public const int FormatVersion = 1;
    public const string Extension = ".level";
    public const string DefaultMarkerType = "plain_axes";
    public const float DefaultLightRadius = 6f;

    public string File = "";
    public string NewLine = "\n";
    public List<KdlNode>? Environment;          // null: the level has no environment
    public List<LevelObject> Objects = [];
    public List<LevelDiagnostic> Diagnostics = [];

    // Every object, groups' children included (groups themselves too), in file order.
    public IEnumerable<LevelObject> All
    {
        get
        {
            var stack = new Stack<IEnumerator<LevelObject>>();
            stack.Push(Objects.GetEnumerator());
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                if (!top.MoveNext()) { stack.Pop(); continue; }
                yield return top.Current;
                if (top.Current.Children is { } children)
                    stack.Push(children.GetEnumerator());
            }
        }
    }

    public LevelObject? Find(string name) => All.FirstOrDefault(o => o.Name == name);

    public static LevelFile Load(string path) => Parse(System.IO.File.ReadAllText(path), path);

    // ---- reading ----

    public static LevelFile Parse(string text, string file)
    {
        var document = KdlDocument.Parse(text, file);
        document.ReadVersion(FormatVersion);
        var level = new LevelFile { File = file, NewLine = document.NewLine };
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in document.Nodes)
        {
            if (node.Name == "environment")
            {
                if (level.Environment != null)
                    level.Warn(node, "a second `environment` is ignored");
                else
                    level.ReadEnvironment(node);
                continue;
            }
            level.ReadObject(node, level.Objects, names);
        }
        return level;
    }

    private void Warn(KdlNode node, string message) => Diagnostics.Add(new LevelDiagnostic(File, node.Line, node.Column, message));

    private void ReadEnvironment(KdlNode node)
    {
        Environment = [];
        foreach (var prop in node.Props)
            Warn(node, $"environment property `{prop.Name}` is ignored (its values are children: `fog_start 22`)");
        foreach (var child in node.Children ?? [])
        {
            var key = LevelEnvironmentKeys.EnvironmentKey(child.Name);
            if (key == null)
            {
                Warn(child, $"unknown environment key `{child.Name}` is ignored");
                continue;
            }
            var ok = key switch
            {
                LevelEnvironmentKeys.EnvironmentValue.Number => child.ArgCount == 1 && (child.Arg(0).IsNumber || child.Arg(0).Kind == KdlValueKind.Bool),
                LevelEnvironmentKeys.EnvironmentValue.Color => child.ArgCount is 1 or 3 or 4 && child.Args.All(a => a.IsNumber),
                LevelEnvironmentKeys.EnvironmentValue.Direction => child.ArgCount == 3 && child.Args.All(a => a.IsNumber),
                _ => child.ArgCount == 1 && (child.Arg(0).IsString || child.Arg(0).IsNumber),
            };
            if (!ok)
            {
                Warn(child, $"`{child.Name}` takes {key switch
                {
                    LevelEnvironmentKeys.EnvironmentValue.Number => "one number",
                    LevelEnvironmentKeys.EnvironmentValue.Color => "a color (r g b, or one gray number)",
                    LevelEnvironmentKeys.EnvironmentValue.Direction => "a direction (x y z)",
                    _ => "a name",
                }}; it is ignored");
                continue;
            }
            if (Environment.Any(n => n.Name == child.Name))
            {
                Warn(child, $"`{child.Name}` again: the first one counts");
                continue;
            }
            Environment.Add(child);
        }
    }

    private void ReadObject(KdlNode node, List<LevelObject> into, HashSet<string> names)
    {
        LevelObjectKind kind;
        switch (node.Name)
        {
            case "group": kind = LevelObjectKind.Group; break;
            case "mesh": kind = LevelObjectKind.Mesh; break;
            case "entity": kind = LevelObjectKind.Entity; break;
            case "clip": kind = LevelObjectKind.Clip; break;
            case "light": kind = LevelObjectKind.Light; break;
            case "marker": kind = LevelObjectKind.Marker; break;
            default:
                Warn(node, $"unknown node `{node.Name}` is ignored (expected environment, group, mesh, entity, clip, light or marker)");
                return;
        }
        if (node.ArgCount != 1 || !node.Arg(0).IsString)
            throw node.Error($"`{node.Name}` needs a name: `{node.Name} <name> ...`");
        var obj = new LevelObject { Kind = kind, Name = node.GetString(0), Line = node.Line, Column = node.Column };
        if (obj.Name.Length == 0)
            throw node.Error($"`{node.Name}` needs a name");
        if (!names.Add(obj.Name))
        {
            Warn(node, $"the name `{obj.Name}` is already used; this {node.Name} is skipped (names are unique)");
            return;
        }

        foreach (var prop in node.Props)
        {
            switch (kind, prop.Name)
            {
                case (LevelObjectKind.Group, "locked"): obj.Locked = prop.Value.AsBool(); break;
                case (LevelObjectKind.Mesh or LevelObjectKind.Entity, "asset"): obj.Asset = prop.Value.AsString(); break;
                case (LevelObjectKind.Mesh, "collide"): obj.Collide = prop.Value.AsBool(); break;
                case (LevelObjectKind.Marker, "type"): obj.MarkerType = prop.Value.AsString().ToLowerInvariant(); break;
                case (LevelObjectKind.Clip, "kind"):
                    var clipKind = ParseClipKind(prop.Value.AsString());
                    if (clipKind == null)
                    {
                        Warn(node, $"clip `{obj.Name}`: unknown kind `{prop.Value.AsString()}` (expected solid, clip, playerclip, monsterclip or slideclip); skipped");
                        names.Remove(obj.Name);
                        return;
                    }
                    obj.ClipKind = clipKind.Value;
                    break;
                default:
                    Warn(node, $"{node.Name} property `{prop.Name}` is ignored");
                    break;
            }
        }
        if (kind is LevelObjectKind.Mesh or LevelObjectKind.Entity && obj.Asset.Length == 0)
            throw node.Error($"{node.Name} `{obj.Name}` needs `asset=<name>`");
        if (kind == LevelObjectKind.Clip && node.Prop("kind") == null)
            throw node.Error($"clip `{obj.Name}` needs `kind=solid|clip|playerclip|monsterclip|slideclip`");

        if (kind == LevelObjectKind.Group)
        {
            obj.Children = [];
            foreach (var child in node.Children ?? [])
                ReadObject(child, obj.Children, names);
            into.Add(obj);
            return;
        }

        foreach (var child in node.Children ?? [])
        {
            switch (child.Name)
            {
                case "position": obj.Position = Vector(child, "position x y z"); break;
                case "yaw" when kind != LevelObjectKind.Light:
                    if (child.ArgCount != 1) throw child.Error("a yaw is `yaw <degrees>`");
                    obj.Yaw = Finite(child, child.GetFloat(0));
                    break;
                case "rotation" when kind != LevelObjectKind.Light:
                    obj.Rotation = Vector(child, "rotation x y z (degrees, XYZ Euler)");
                    break;
                case "scale" when kind is LevelObjectKind.Mesh or LevelObjectKind.Entity:
                    if (child.ArgCount == 1) obj.Scale = new Vector3(Finite(child, child.GetFloat(0)));
                    else obj.Scale = Vector(child, "scale s, or scale x y z");
                    break;
                case "size" when kind is LevelObjectKind.Clip or LevelObjectKind.Marker:
                    obj.Size = Vector(child, "size x y z");
                    break;
                case "color" when kind == LevelObjectKind.Light: obj.Color = Vector(child, "color r g b"); break;
                case "radius" when kind == LevelObjectKind.Light: obj.Radius = Scalar(child, "radius <metres>"); break;
                case "intensity" when kind == LevelObjectKind.Light: obj.Intensity = Scalar(child, "intensity <x>"); break;
                case "flicker" when kind == LevelObjectKind.Light: obj.Flicker = Scalar(child, "flicker <0..1>"); break;
                case "props" when kind is LevelObjectKind.Mesh or LevelObjectKind.Entity or LevelObjectKind.Marker:
                    if (child.ArgCount > 0) Warn(child, "props takes key=value pairs; its values are ignored");
                    foreach (var prop in child.Props)
                    {
                        obj.Props.RemoveAll(p => p.Name == prop.Name);
                        obj.Props.Add(prop);
                    }
                    break;
                default:
                    Warn(child, $"`{child.Name}` in a {node.Name} is ignored");
                    break;
            }
        }
        if (obj.Rotation != null && node.Children!.Any(c => c.Name == "yaw"))
            Warn(node, $"{obj.Name} has both yaw and rotation: rotation counts");
        if (kind == LevelObjectKind.Clip && (obj.Size.X <= 0 || obj.Size.Y <= 0 || obj.Size.Z <= 0))
        {
            Warn(node, $"clip `{obj.Name}` has a size that isn't positive; skipped");
            names.Remove(obj.Name);
            return;
        }
        into.Add(obj);
    }

    public static LevelCollisionKind? ParseClipKind(string text) => text.ToLowerInvariant() switch
    {
        "solid" => LevelCollisionKind.Solid,
        "clip" => LevelCollisionKind.Clip,
        "playerclip" => LevelCollisionKind.PlayerClip,
        "monsterclip" => LevelCollisionKind.MonsterClip,
        "slideclip" => LevelCollisionKind.SlideClip,
        _ => null,
    };

    public static string ClipKindName(LevelCollisionKind kind) => kind switch
    {
        LevelCollisionKind.Clip => "clip",
        LevelCollisionKind.PlayerClip => "playerclip",
        LevelCollisionKind.MonsterClip => "monsterclip",
        LevelCollisionKind.SlideClip => "slideclip",
        _ => "solid",
    };

    private static Vector3 Vector(KdlNode node, string form)
    {
        if (node.ArgCount != 3) throw node.Error($"expected `{form}`");
        return new Vector3(Finite(node, node.GetFloat(0)), Finite(node, node.GetFloat(1)), Finite(node, node.GetFloat(2)));
    }

    private static float Scalar(KdlNode node, string form)
    {
        if (node.ArgCount != 1) throw node.Error($"expected `{form}`");
        return Finite(node, node.GetFloat(0));
    }

    private static float Finite(KdlNode node, float value) =>
        float.IsFinite(value) ? value : throw node.Error("the value must be finite");

    // A property value as the level importer writes properties ("key=value" lines): strings as
    // they are, numbers invariant, booleans true/false.
    public static string ValueText(KdlValue value) => value.Kind switch
    {
        KdlValueKind.String => value.Text,
        KdlValueKind.Bool => value.Bool ? "true" : "false",
        KdlValueKind.Null => "null",
        _ => value.TryGetDouble(out var d) ? d.ToString(System.Globalization.CultureInfo.InvariantCulture) : value.Text,
    };

    // ---- transforms ----

    public static Quaternion Orientation(float yaw, Vector3? rotation) =>
        Quaternion.CreateFromRotationMatrix(RotationMatrix(yaw, rotation));

    // The rotation (row vectors): a yaw about +Y, or XYZ Euler (X first, then Y, then Z);
    // multiples of 90 degrees give exact 0 / ±1 entries.
    public static Matrix4x4 RotationMatrix(float yaw, Vector3? rotation)
    {
        if (rotation is not { } r)
            return AxisRotation(1, yaw);
        return AxisRotation(0, r.X) * AxisRotation(1, r.Y) * AxisRotation(2, r.Z);
    }

    public static Matrix4x4 Compose(Vector3 position, float yaw, Vector3? rotation, Vector3 scale)
    {
        var m = RotationMatrix(yaw, rotation);
        if (scale != Vector3.One)
            m = Matrix4x4.CreateScale(scale) * m;
        m.Translation = position;
        return m;
    }

    private static Matrix4x4 AxisRotation(int axis, float degrees)
    {
        var (sin, cos) = SinCos(degrees);
        return axis switch
        {
            0 => new Matrix4x4(1, 0, 0, 0, 0, cos, sin, 0, 0, -sin, cos, 0, 0, 0, 0, 1),
            1 => new Matrix4x4(cos, 0, -sin, 0, 0, 1, 0, 0, sin, 0, cos, 0, 0, 0, 0, 1),
            _ => new Matrix4x4(cos, sin, 0, 0, -sin, cos, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1),
        };
    }

    // Sine and cosine of an angle in degrees, exact at multiples of 90.
    public static (float Sin, float Cos) SinCos(float degrees)
    {
        var turns = degrees / 90.0;
        var quarter = Math.Round(turns);
        if (Math.Abs(turns - quarter) < 1e-9)
        {
            return (((long)quarter % 4 + 4) % 4) switch
            {
                0 => (0f, 1f),
                1 => (1f, 0f),
                2 => (0f, -1f),
                _ => (-1f, 0f),
            };
        }
        var radians = degrees * (Math.PI / 180.0);
        return ((float)Math.Sin(radians), (float)Math.Cos(radians));
    }

    // ---- writing ----

    public string Write()
    {
        var document = new KdlDocument { Version = FormatVersion, NewLine = NewLine };
        if (Environment != null)
        {
            var environment = document.Add(new KdlNode("environment") { Children = [] });
            foreach (var key in Environment)
                environment.AddChild(key);
        }
        foreach (var obj in Objects)
            document.Add(WriteObject(obj));
        return KdlWriter.Write(document);
    }

    private static KdlNode WriteObject(LevelObject obj)
    {
        var node = new KdlNode(obj.Kind switch
        {
            LevelObjectKind.Group => "group",
            LevelObjectKind.Mesh => "mesh",
            LevelObjectKind.Entity => "entity",
            LevelObjectKind.Clip => "clip",
            LevelObjectKind.Light => "light",
            _ => "marker",
        }, KdlValue.FromString(obj.Name));

        if (obj.IsGroup)
        {
            if (obj.Locked) node.SetProp("locked", KdlValue.FromBool(true));
            node.Children = [];
            foreach (var child in obj.Children ?? [])
                node.AddChild(WriteObject(child));
            return node;
        }

        switch (obj.Kind)
        {
            case LevelObjectKind.Mesh:
                node.SetProp("asset", obj.Asset);
                if (!obj.Collide) node.SetProp("collide", KdlValue.FromBool(false));
                break;
            case LevelObjectKind.Entity:
                node.SetProp("asset", obj.Asset);
                break;
            case LevelObjectKind.Clip:
                node.SetProp("kind", ClipKindName(obj.ClipKind));
                break;
            case LevelObjectKind.Marker:
                if (obj.MarkerType != DefaultMarkerType) node.SetProp("type", obj.MarkerType);
                break;
        }

        node.InlineChildren = true;
        node.Children = [];
        node.AddChild(Vector3Node("position", obj.Position));
        if (obj.Kind != LevelObjectKind.Light)
        {
            if (obj.Rotation is { } rotation)
                node.AddChild(Vector3Node("rotation", rotation));
            else if (obj.Yaw != 0)
                node.AddChild(new KdlNode("yaw", Number(obj.Yaw)));
        }
        if (obj.Kind is LevelObjectKind.Mesh or LevelObjectKind.Entity && obj.Scale != Vector3.One)
            node.AddChild(obj.Scale.X == obj.Scale.Y && obj.Scale.Y == obj.Scale.Z
                ? new KdlNode("scale", Number(obj.Scale.X))
                : Vector3Node("scale", obj.Scale));
        if (obj.Kind == LevelObjectKind.Clip || obj.Kind == LevelObjectKind.Marker && obj.Size != Vector3.One)
            node.AddChild(Vector3Node("size", obj.Size));
        if (obj.Kind == LevelObjectKind.Light)
        {
            if (obj.Color != Vector3.One) node.AddChild(Vector3Node("color", obj.Color));
            node.AddChild(new KdlNode("radius", Number(obj.Radius)));
            if (obj.Intensity != 1f) node.AddChild(new KdlNode("intensity", Number(obj.Intensity)));
            if (obj.Flicker != 0f) node.AddChild(new KdlNode("flicker", Number(obj.Flicker)));
        }
        if (obj.Props.Count > 0)
        {
            var props = new KdlNode("props");
            foreach (var prop in obj.Props) props.SetProp(prop.Name, prop.Value);
            node.AddChild(props);
        }
        return node;
    }

    private static KdlNode Vector3Node(string name, Vector3 v) => new(name, Number(v.X), Number(v.Y), Number(v.Z));

    // The shortest text that reads back to the same float; the editor rounds what it computes
    // (positions to 0.1 mm, angles to 0.001 degrees: RoundPosition, RoundAngle).
    private static KdlValue Number(float value) => KdlValue.FromNumber(value == 0 ? 0f : value);

    // To 0.1 mm, as MeshFile.RoundPosition (this file compiles without it: ../anim).
    public static float RoundPosition(float value)
    {
        var rounded = (float)(Math.Round((double)value * 10000.0, MidpointRounding.AwayFromZero) / 10000.0);
        return rounded == 0 ? 0f : rounded;
    }

    public static float RoundAngle(float value)
    {
        var rounded = (float)(Math.Round((double)value * 1000.0, MidpointRounding.AwayFromZero) / 1000.0);
        return rounded == 0 ? 0f : rounded;
    }
}
