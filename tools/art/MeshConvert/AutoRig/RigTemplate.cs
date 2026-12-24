//
//  A skeleton template (rigs/<name>.rig, KDL; embedded in the tool): the joints
//  a rigged character gets, each with its rest frame in the template's own model space, the name
//  the game looks it up by (`game=`; a joint without one is left out of the rigged mesh), the
//  child its bone points at (`aim=`), and the numbers measured once on the template's reference
//  mesh that the fit places joints by (`measures`).
//
//  human.rig is Mesh2Motion's human skeleton (https://github.com/scottpetrovic/mesh2motion-app,
//  assets CC0 1.0); `MeshConvert rig template` writes the file again from the app's skeleton.glb
//  and model.glb.
//
//  The template's joint names and their game names are also the name table a clip of the
//  template's library is read through (RigNames).
//

using System.Globalization;
using System.Numerics;
using System.Text;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class TemplateJoint
{
    public string Name = "";
    public int Parent = -1;
    public Vector3 Head;
    public Quaternion Rot = Quaternion.Identity;    // rest orientation in model space (the bone along +Y)
    public string Game = "";                        // "" = not written
    public string Aim = "";                         // the child the bone points at ("" = none: a leaf)
    public bool Leaf;                               // moves no vertex
}

public sealed class RigTemplate
{
    public string Name = "";
    public string Prefix = "";
    public string Source = "";
    public List<TemplateJoint> Joints = [];
    public Dictionary<string, double> Measures = new(StringComparer.Ordinal);
    public Dictionary<string, Vector3> Points = new(StringComparer.Ordinal);

    public int Find(string name) => Joints.FindIndex(j => j.Name == name);
    public TemplateJoint this[string name] => Joints[Find(name) is var i and >= 0 ? i : throw new InvalidDataException($"template {Name} has no joint {name}")];
    public Vector3 Head(string name) => this[name].Head;
    public double M(string name) => Measures.TryGetValue(name, out var v) ? v : throw new InvalidDataException($"template {Name} has no measure {name}");
    public Vector3 Point(string name) => Points.TryGetValue(name, out var v) ? v : throw new InvalidDataException($"template {Name} has no point {name}");

    // By name (an embedded rigs/<name>.rig) or by path.
    public static RigTemplate Load(string nameOrPath)
    {
        if (File.Exists(nameOrPath)) return Parse(File.ReadAllText(nameOrPath), nameOrPath);
        var text = Embedded(nameOrPath) ?? throw new ArgumentException($"no skeleton template `{nameOrPath}` ({string.Join(", ", EmbeddedNames())})");
        return Parse(text, nameOrPath + ".rig");
    }

    public static IEnumerable<string> EmbeddedNames()
    {
        foreach (var resource in typeof(RigTemplate).Assembly.GetManifestResourceNames())
            if (resource.EndsWith(".rig", StringComparison.Ordinal))
            {
                var name = resource[..^4];
                yield return name[(name.LastIndexOf('.') + 1)..];
            }
    }

    private static string? Embedded(string name)
    {
        var assembly = typeof(RigTemplate).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames())
            if (resource.EndsWith("." + name + ".rig", StringComparison.Ordinal))
            {
                using var stream = assembly.GetManifestResourceStream(resource)!;
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
        return null;
    }

    public static RigTemplate Parse(string text, string file)
    {
        var document = KdlDocument.Parse(text, file);
        var header = document.Node("template") ?? throw new InvalidDataException($"{file}: no `template` node");
        var template = new RigTemplate { Name = header.GetString(0), Prefix = header.PropString("prefix", ""), Source = header.PropString("source", "") };
        var parents = new List<string?>();
        foreach (var node in document.Node("joints")?.Children ?? [])
        {
            if (node.Name != "joint") continue;
            var joint = new TemplateJoint
            {
                Name = node.GetString(0), Game = node.PropString("game", ""), Aim = node.PropString("aim", ""), Leaf = node.PropBool("leaf", false),
            };
            parents.Add(node.Prop("parent")?.AsString());
            if (node.Child("head") is { } h) joint.Head = new Vector3(h.GetFloat(0), h.GetFloat(1), h.GetFloat(2));
            if (node.Child("quat") is { } q) joint.Rot = Quaternion.Normalize(new Quaternion(q.GetFloat(0), q.GetFloat(1), q.GetFloat(2), q.GetFloat(3)));
            template.Joints.Add(joint);
        }
        for (var j = 0; j < template.Joints.Count; j++)
        {
            if (parents[j] == null) continue;
            var p = template.Find(parents[j]!);
            if (p < 0 || p >= j) throw new InvalidDataException($"{file}: joint {template.Joints[j].Name}'s parent {parents[j]} must come before it");
            template.Joints[j].Parent = p;
        }
        foreach (var node in document.Node("measures")?.Children ?? [])
        {
            if (node.ArgCount >= 3) template.Points[node.Name] = new Vector3(node.GetFloat(0), node.GetFloat(1), node.GetFloat(2));
            else template.Measures[node.Name] = node.GetDouble(0);
        }
        if (template.Joints.Count == 0) throw new InvalidDataException($"{file}: no joints");
        return template;
    }

    public string Write()
    {
        static string N(double v, int decimals) => Math.Round(v, decimals).ToString("0.#######", CultureInfo.InvariantCulture) is var s && s == "-0" ? "0" : Math.Round(v, decimals).ToString("0.#######", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append("// A skeleton template for `MeshConvert rig` (AutoRig/RigTemplate.cs).\n");
        if (Source.Length > 0) sb.Append($"// {Source}\n");
        sb.Append("// Written by `MeshConvert rig template`; metres, Y up, the left at +X, facing +Z.\n");
        sb.Append("version 1\n");
        sb.Append($"template {Name} prefix=\"{Prefix}\" source=\"{Source.Replace("\"", "'")}\"\n");
        sb.Append("joints {\n");
        foreach (var j in Joints)
        {
            sb.Append($"    joint {j.Name}");
            if (j.Parent >= 0) sb.Append($" parent={Joints[j.Parent].Name}");
            if (j.Game.Length > 0) sb.Append($" game={j.Game}");
            if (j.Aim.Length > 0) sb.Append($" aim={j.Aim}");
            if (j.Leaf) sb.Append(" leaf=#true");
            sb.Append($" {{ head {N(j.Head.X, 5)} {N(j.Head.Y, 5)} {N(j.Head.Z, 5)}; quat {N(j.Rot.X, 7)} {N(j.Rot.Y, 7)} {N(j.Rot.Z, 7)} {N(j.Rot.W, 7)} }}\n");
        }
        sb.Append("}\nmeasures {\n");
        foreach (var (name, value) in Measures.OrderBy(m => m.Key, StringComparer.Ordinal)) sb.Append($"    {name} {N(value, 5)}\n");
        foreach (var (name, p) in Points.OrderBy(m => m.Key, StringComparer.Ordinal)) sb.Append($"    {name} {N(p.X, 5)} {N(p.Y, 5)} {N(p.Z, 5)}\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    // ---- the tables of the human template (Mesh2Motion's names to Mixamo's) ----

    private static readonly (string Finger, string Game)[] Fingers = [("thumb", "Thumb"), ("index", "Index"), ("middle", "Middle"), ("ring", "Ring"), ("pinky", "Pinky")];

    public static string HumanGameName(string name)
    {
        switch (name)
        {
            case "pelvis": return "Hips";
            case "spine_01": return "Spine";
            case "spine_02": return "Spine1";
            case "spine_03": return "Spine2";
            case "neck_01": return "Neck";
            case "head": return "Head";
            case "head_leaf": return "HeadTop_End";
        }
        if (name.Length < 3 || name[^2] != '_' || name[^1] is not ('l' or 'r')) return "";
        var side = name[^1] == 'l' ? "Left" : "Right";
        var stem = name[..^2];
        switch (stem)
        {
            case "clavicle": return side + "Shoulder";
            case "upperarm": return side + "Arm";
            case "lowerarm": return side + "ForeArm";
            case "hand": return side + "Hand";
            case "thigh": return side + "UpLeg";
            case "calf": return side + "Leg";
            case "foot": return side + "Foot";
            case "ball": return side + "ToeBase";
            case "ball_leaf": return side + "Toe_End";
        }
        foreach (var (finger, game) in Fingers)
            if (stem.StartsWith(finger + "_", StringComparison.Ordinal))
            {
                var k = stem[(finger.Length + 1)..] switch { "01" => "1", "02" => "2", "03" => "3", "04_leaf" => "4", _ => "" };
                if (k.Length > 0) return $"{side}Hand{game}{k}";
            }
        return "";
    }

    public static string HumanAim(string name, IReadOnlyList<string> children) => name switch
    {
        "root" => "",
        "pelvis" => "spine_01",
        "spine_03" => "neck_01",
        "hand_l" => "middle_01_l",
        "hand_r" => "middle_01_r",
        _ => children.Count == 1 ? children[0] : "",
    };
}

// Template joint names to the names the rigged mesh's bones have: a clip of a template's library
// finds the character's bones through it (Clips.Retarget).
public static class RigNames
{
    private static Dictionary<string, string>? _aliases;

    // lower-case template name -> lower-case game name, over every embedded template.
    public static IReadOnlyDictionary<string, string> Aliases
    {
        get
        {
            if (_aliases != null) return _aliases;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in RigTemplate.EmbeddedNames())
                foreach (var joint in RigTemplate.Load(name).Joints)
                    if (joint.Game.Length > 0) map.TryAdd(joint.Name.ToLowerInvariant(), joint.Game.ToLowerInvariant());
            return _aliases = map;
        }
    }
}
