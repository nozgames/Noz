//
//  A body keys file (README "Body keys"): a clip as a person would key it, short enough to read and
//  edit. KDL, one `body` node:
//
//    body "<mesh>" fps=24 end=56 [loop=#true] [root_speed=1.057] [direction=forward] {
//        markers { marker contact 12 }
//        hips { k <frame>  x y z  yaw pitch roll }
//        chest [share="0.3 0.68"] { k <frame>  yaw pitch roll }
//        head [share=0.45] { k <frame>  yaw pitch roll }
//        shoulder_l { k <frame>  yaw pitch roll }                 on the chest
//        hand_l { k <frame>  x y z  yaw pitch roll }              the wrist, the hand's turn
//        elbow_l { k <frame>  x y z  roll twist }                 where it points; the bones' roll and twist
//        fingers_l { shape <joint> x y z; k <frame>  thumb index middle ring pinky }   curls, degrees,
//                                                                   added to each joint's shape
//        foot_l [toe_shape="yaw pitch roll"] { plant <from> <to>; k <frame>  x y z  yaw pitch roll  toe }
//        knee_l { k <frame>  x y z  roll twist }
//        weapon "<prop>" hand=right { grip left at="x y z" turn="yaw pitch roll"; k <frame>  x y z  yaw pitch roll }
//        bone "<joint>" { k <frame>  x y z [tx ty tz] }           any other joint: its own turn, the .anim's
//    }
//
//  Metres and degrees in the body's model space (x his left, y up, z forward); turns from rest.
//  Between keys each number follows a monotone cubic (a loop's across its seam). A track with a
//  weapon in that hand has no hand track: the hand is where the weapon's grip puts it.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using NoZ;

namespace MeshConvert.Body;

public sealed class BodyTrack
{
    public string Name = "", Arg = "";
    public string Kinds = "";               // per number: p position (m), a angle, d direction, f finger curl, b bone turn, t bone offset
    public Dictionary<string, string> Props = new(StringComparer.Ordinal);
    public List<int> Frames = [];
    public List<float[]> Values = [];
    public List<(int From, int To)> Plants = [];
    public List<(string Side, Vector3 At, Vector3 Turn)> Grips = [];
    public List<(string Joint, Vector3 Turn)> Shapes = [];      // fingers: each joint's own turn before its curl (x y z, as the .anim)
    public int Line;

    public float[] At(float frame, float period)
    {
        var n = Kinds.Length;
        var o = new float[n];
        var xs = Frames.Select(f => (float)f).ToList();
        for (var c = 0; c < n; c++)
        {
            var ys = Values.Select(v => v[c]).ToList();
            o[c] = BodyMath.Curve(xs, ys, frame, period);
        }
        return o;
    }

    public static string KindsOf(string name, int bones = 3) => name switch
    {
        "hips" => "pppaaa",
        "chest" or "head" or "shoulder_l" or "shoulder_r" => "aaa",
        "hand_l" or "hand_r" or "weapon" => "pppaaa",
        "elbow_l" or "elbow_r" or "knee_l" or "knee_r" => "dddaa",
        "fingers_l" or "fingers_r" => "fffff",
        "foot_l" or "foot_r" => "pppaaaa",
        "bone" => bones == 6 ? "bbbttt" : "bbb",
        _ => throw new ArgumentException($"no track `{name}` (hips, chest, head, shoulder_l|r, hand_l|r, elbow_l|r, fingers_l|r, foot_l|r, knee_l|r, weapon, bone)"),
    };
}

public sealed class BodyKeys
{
    public string Mesh = "", Clip = "";
    public double Fps = 24;
    public int End;
    public bool? Loop;
    public bool Open;                       // a loop whose last frame isn't its first: its curves don't wrap (seam=open)
    public double RootSpeed;
    public string? Direction;
    public List<(string Name, double Frame)> Markers = [];
    public List<BodyTrack> Tracks = [];
    public List<string> Notes = [];         // the file's head comment

    public BodyTrack? Track(string name, string arg = "") => Tracks.Find(t => t.Name == name && t.Arg == arg);

    // Frames of a loop: the curves wrap at `End` (frame End is frame 0 again).
    public float Period => Loop == true && !Open ? End : 0;

    // ---- writing ----

    private static string N(float v, int decimals)
    {
        var s = Math.Round(v, decimals).ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);
        return s == "-0" ? "0" : s;
    }

    public static int Decimals(char kind) => kind switch { 'p' or 't' => 4, 'd' => 3, _ => 2 };

    public string Text()
    {
        var sb = new StringBuilder("version 1\n");
        foreach (var note in Notes) sb.Append("// ").Append(note).Append('\n');
        sb.Append($"body {RigText(Mesh)}");
        if (Clip.Length > 0) sb.Append($" clip={RigText(Clip)}");
        sb.Append($" fps={N((float)Fps, 4)} end={End}");
        if (Loop is { } l) sb.Append(l ? " loop=#true" : " loop=#false");
        if (Open) sb.Append(" seam=open");
        if (Math.Abs(RootSpeed) > 1e-9) sb.Append($" root_speed={N((float)RootSpeed, 6)}");
        if (Direction != null) sb.Append($" direction={RigText(Direction)}");
        sb.Append(" {\n");
        if (Markers.Count > 0)
        {
            sb.Append("    markers {\n");
            foreach (var (name, frame) in Markers) sb.Append($"        marker {RigText(name)} {N((float)frame, 3)}\n");
            sb.Append("    }\n");
        }
        foreach (var t in Tracks)
        {
            sb.Append("    ").Append(t.Name);
            if (t.Arg.Length > 0) sb.Append(' ').Append(RigText(t.Arg));
            foreach (var (k, v) in t.Props) sb.Append($" {k}={RigText(v)}");
            sb.Append(" {\n");
            foreach (var (side, at, turn) in t.Grips)
                sb.Append($"        grip {side} at=\"{N(at.X, 4)} {N(at.Y, 4)} {N(at.Z, 4)}\" turn=\"{N(turn.X, 2)} {N(turn.Y, 2)} {N(turn.Z, 2)}\"\n");
            foreach (var (joint, turn) in t.Shapes) sb.Append($"        shape {RigText(joint)} {N(turn.X, 2)} {N(turn.Y, 2)} {N(turn.Z, 2)}\n");
            foreach (var (a, b) in t.Plants) sb.Append($"        plant {a} {b}\n");
            for (var i = 0; i < t.Frames.Count; i++)
            {
                sb.Append($"        k {t.Frames[i],-4}");
                var v = t.Values[i];
                for (var c = 0; c < v.Length; c++)
                {
                    if (c > 0 && t.Kinds[c] != t.Kinds[c - 1]) sb.Append(' ');
                    sb.Append(' ').Append(N(v[c], Decimals(t.Kinds[c])));
                }
                sb.Append('\n');
            }
            sb.Append("    }\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    private static string RigText(string s) => Rig.RigMath.KdlString(s);

    // ---- reading ----

    public static BodyKeys Read(string path)
    {
        var text = File.ReadAllText(path);
        var doc = KdlDocument.Parse(text, path);
        var body = doc.Nodes.Find(n => n.Name == "body") ?? throw new InvalidDataException($"{path}: no `body \"<mesh>\" fps=.. end=.. {{ }}` node (a first-person `gun` keys file goes to `arms key`)");
        var keys = new BodyKeys
        {
            Mesh = body.GetString(0), Clip = body.PropString("clip", ""), Fps = body.PropFloat("fps", 24), End = (int)body.PropFloat("end", -1),
            RootSpeed = body.PropFloat("root_speed", 0), Direction = body.HasProp("direction") ? body.PropString("direction", "") : null,
        };
        if (body.HasProp("loop")) keys.Loop = body.PropBool("loop", false);
        keys.Open = body.HasProp("seam") && body.PropString("seam", "") == "open";
        if (keys.End <= 0) throw new InvalidDataException($"{path}: body needs end=<last frame>");
        foreach (var node in body.Children ?? [])
        {
            if (node.Name == "markers")
            {
                foreach (var m in node.ChildrenNamed("marker")) keys.Markers.Add((m.GetString(0), m.GetFloat(1)));
                continue;
            }
            var track = new BodyTrack { Name = node.Name, Line = node.Line };
            if (node.Args.Count > 0) track.Arg = node.GetString(0);
            if (node.Name is "bone" or "weapon" && track.Arg.Length == 0) throw node.Error($"{node.Name} \"<name>\" {{ ... }}");
            foreach (var (k, v) in node.Props) track.Props[k] = v.Text;
            int? width = null;
            foreach (var c in node.Children ?? [])
                switch (c.Name)
                {
                    case "k":
                        var frame = (int)Math.Round(c.GetFloat(0));
                        var values = new float[c.Args.Count - 1];
                        for (var i = 0; i < values.Length; i++) values[i] = c.GetFloat(i + 1);
                        width ??= values.Length;
                        if (values.Length != width) throw c.Error($"{track.Name}: every k has {width} numbers");
                        if (track.Frames.Count > 0 && frame <= track.Frames[^1]) throw c.Error($"{track.Name}: k {frame} after k {track.Frames[^1]}: keys in order, one a frame");
                        if (frame < 0 || frame > keys.End) throw c.Error($"{track.Name}: k {frame} outside 0..{keys.End}");
                        track.Frames.Add(frame);
                        track.Values.Add(values);
                        break;
                    case "plant":
                        track.Plants.Add(((int)c.GetFloat(0), (int)c.GetFloat(1)));
                        break;
                    case "grip":
                        track.Grips.Add((c.GetString(0), Triple(c, "at"), Triple(c, "turn")));
                        break;
                    case "shape":
                        track.Shapes.Add((c.GetString(0), new Vector3(c.GetFloat(1), c.GetFloat(2), c.GetFloat(3))));
                        break;
                    default:
                        throw c.Error($"{track.Name}: k, plant, grip or shape, not {c.Name}");
                }
            track.Kinds = BodyTrack.KindsOf(track.Name, width ?? 3);
            if (track.Frames.Count == 0) throw node.Error($"{track.Name}: no k");
            if (width != track.Kinds.Length) throw node.Error($"{track.Name}: k <frame> and {track.Kinds.Length} numbers ({Describe(track.Name)})");
            keys.Tracks.Add(track);
        }
        if (keys.Track("hips") == null) throw new InvalidDataException($"{path}: no hips track");
        return keys;
    }

    private static Vector3 Triple(KdlNode node, string prop)
    {
        var parts = node.PropString(prop, "0 0 0").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) throw node.Error($"{prop}=\"x y z\"");
        return new Vector3(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture), float.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    public static string Describe(string track) => track switch
    {
        "hips" => "x y z yaw pitch roll",
        "chest" or "head" or "shoulder_l" or "shoulder_r" => "yaw pitch roll",
        "hand_l" or "hand_r" or "weapon" => "x y z yaw pitch roll",
        "elbow_l" or "elbow_r" or "knee_l" or "knee_r" => "x y z (where it points) roll twist",
        "fingers_l" or "fingers_r" => "thumb index middle ring pinky",
        "foot_l" or "foot_r" => "x y z yaw pitch roll toe",
        "bone" => "x y z turns, or with tx ty tz offsets",
        _ => "",
    };

    // ---- choosing keys ----

    public static float Round(float v, char kind) => (float)Math.Round(v, Decimals(kind));

    public static float Tolerance(char kind) => kind switch
    {
        'p' => 0.003f, 't' => 0.002f, 'd' => 0.012f, 'f' => 2.5f, 'b' => 1f, _ => 0.8f,
    };

    // The fewest frames whose curve stays within each number's tolerance of every frame: the
    // first, the last and `forced` always, then the worst frame added until none is off.
    public static List<int> Reduce(float[][] values, string kinds, ICollection<int> forced, float period, float scale = 1)
    {
        var n = values.Length;
        var keys = new SortedSet<int> { 0, n - 1 };
        foreach (var f in forced) if (f >= 0 && f < n) keys.Add(f);
        var still = true;
        for (var c = 0; c < kinds.Length && still; c++)
            for (var f = 1; f < n && still; f++)
                if (MathF.Abs(values[f][c] - values[0][c]) > Tolerance(kinds[c]) * scale) still = false;
        if (still && forced.Count == 0) return period > 0 ? [0] : [0];
        while (keys.Count < n)
        {
            var xs = keys.Select(k => (float)k).ToList();
            float worst = 1;
            var at = -1;
            for (var c = 0; c < kinds.Length; c++)
            {
                var ys = keys.Select(k => values[k][c]).ToList();
                var tol = Tolerance(kinds[c]) * scale;
                for (var f = 0; f < n; f++)
                {
                    if (keys.Contains(f)) continue;
                    var e = MathF.Abs(BodyMath.Curve(xs, ys, f, period) - values[f][c]) / tol;
                    if (e > worst) { worst = e; at = f; }
                }
            }
            if (at < 0) break;
            keys.Add(at);
        }
        return [.. keys];
    }
}
