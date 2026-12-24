//
//  `arms style`: do the first-person arms look like the game's characters? The arms' forearm, hand and
//  fingers measured as the bodies the player meets are, and held against them:
//
//    facet       a face's size (the median's square root) over the part's own width: how broad the
//                cuts are. A limb made of many small faces looks smooth and busy beside a coarse body
//    build       a forearm's and a finger's thickness over the forearm's length, against the
//                player's own body: what he sees of himself is one man
//    tones       how many tones each colour comes in, and faces shaded across their corners (the
//                style is one tone a face)
//    fold        through every clip: the share of a joint's edges whose two faces have folded onto
//                each other, and the share of its faces crushed to nothing, wrist and fingers
//    inside      through every clip, from the player's eye: the inside of the skin in view (the game
//                draws a hole there)
//    seat        how deep the hand's skin lies in the gun in each hold, and how many fingers touch it
//
//  The characters set the range, so a change of the style moves the limits with it.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Arms;

public sealed class StyleRow
{
    public string What = "", Where = "", Value = "", Limit = "", Level = "pass";
}

public static class ArmsStyle
{
    public static readonly string[] Parts = ["forearm", "hand", "fingers"];

    // Of the characters' own smallest and largest: under Fail of the smallest is another style.
    public const float FacetWarn = 0.8f, FacetFail = 0.6f, FacetCoarse = 1.7f;
    public const float BuildWarn = 0.15f, BuildFail = 0.25f;        // off the player's body, a share
    public const int TonesWarn = 3, TonesFail = 5;                  // a colour
    public const float FoldWarn = 0.04f, FoldFail = 0.08f;          // of a joint's edges, in its worst frame
    public const float CrushWarn = 0.06f, CrushFail = 0.12f;
    public const float SunkWarn = 8, SunkFail = 14;                 // mm
    public const int InsideWarn = 4, InsideFail = 20;               // pixels of 320x180
    public const int TouchWarn = 4, TouchFail = 3;                  // fingers on the gun, of five

    public sealed class Size
    {
        public string Name = "";
        public float ForeLength, ForeWide, FingerWide;
        public int Faces;
        public Dictionary<string, (float Facet, int Faces)> Part = [];
    }

    public static Size Measure(string path)
    {
        var rig = Rigged.Load(path);
        var file = rig.File;
        var names = rig.Bones.Select(b => b.Name).ToArray();
        string Short(string bone) => bone[(bone.LastIndexOf(':') + 1)..];
        var top = file.Weights().Select(w => w.Length == 0 ? "" : Short(w.MaxBy(x => x.W).Bone)).ToArray();
        Vector3 Head(string bone) => rig.Bones[Array.FindIndex(names, n => Short(n) == bone)].Model.Translation;
        bool Has(string bone) => names.Any(n => Short(n) == bone);
        var size = new Size { Name = Path.GetFileNameWithoutExtension(path), Faces = file.Faces.Count };

        Vector3 elbow = Head("LeftForeArm"), wrist = Head("LeftHand");
        size.ForeLength = (wrist - elbow).Length();
        // Twice the mean distance from the bone's line, over the middle of its length.
        float Wide(Vector3 a, Vector3 b, Func<int, bool> of, float from, float to)
        {
            var length = (b - a).Length();
            var way = (b - a) / length;
            var off = Enumerable.Range(0, top.Length).Where(of).Select(v => file.Vertices[v] - a).Select(p => (T: Vector3.Dot(p, way) / length, Off: (p - way * Vector3.Dot(p, way)).Length())).Where(x => x.T > from && x.T < to).ToArray();
            return off.Length == 0 ? 0 : 2 * off.Average(x => x.Off);
        }
        size.ForeWide = Wide(elbow, wrist, v => top[v] == "LeftForeArm", 0.3f, 0.75f);
        size.FingerWide = Wide(Head("LeftHandMiddle2"), Head("LeftHandMiddle3"), v => top[v] == "LeftHandMiddle2", -0.3f, 1.3f);
        var knuckles = (Head("LeftHandIndex1") - Head(Has("LeftHandPinky1") ? "LeftHandPinky1" : "LeftHandRing1")).Length() + size.FingerWide;
        foreach (var part in Parts)
        {
            bool In(int v) => part switch { "forearm" => top[v] == "LeftForeArm", "hand" => top[v] == "LeftHand", _ => top[v].StartsWith("LeftHand", StringComparison.Ordinal) && top[v].Length > 8 };
            var areas = file.Faces.Where(f => f.All(In)).Select(f => Area(file.Vertices, f)).Order().ToArray();
            var width = part switch { "forearm" => size.ForeWide, "hand" => knuckles, _ => size.FingerWide };
            size.Part[part] = (areas.Length == 0 || width <= 0 ? 0 : MathF.Sqrt(areas[areas.Length / 2]) / width, areas.Length);
        }
        return size;
    }

    private static float Area(IReadOnlyList<Vector3> p, int[] face)
    {
        var sum = Vector3.Zero;
        for (var k = 1; k + 1 < face.Length; k++) sum += Vector3.Cross(p[face[k]] - p[face[0]], p[face[k + 1]] - p[face[0]]);
        return sum.Length() / 2;
    }

    // `body` is the player's own; the others only widen the range of facets.
    public static List<StyleRow> Run(string arms, string body, IReadOnlyList<string> others, IReadOnlyList<string> guns, Action<string> log)
    {
        var rows = new List<StyleRow>();
        void Add(string what, string where, string value, string limit, bool fail, bool warn) =>
            rows.Add(new StyleRow { What = what, Where = where, Value = value, Limit = limit, Level = fail ? "fail" : warn ? "warn" : "pass" });
        var mine = Measure(arms);
        var self = Measure(body);
        List<Size> cast = [self, .. others.Select(Measure)];
        log($"{"",-14}{"faces",7}{"forearm cm",14}{"finger cm",11}   facet over width: {string.Join("  ", Parts)}");
        foreach (var s in cast.Prepend(mine))
            log($"{s.Name,-14}{s.Faces,7}{s.ForeWide * 100,8:0.0} x {s.ForeLength * 100:0}{s.FingerWide * 100,10:0.0}   {string.Join("  ", Parts.Select(p => $"{p} {s.Part[p].Facet:0.00} ({s.Part[p].Faces})"))}");

        foreach (var part in Parts)
        {
            var range = cast.Select(c => c.Part[part].Facet).Where(f => f > 0).ToArray();
            float low = range.Min(), high = range.Max(), at = mine.Part[part].Facet;
            Add("facet", part, $"{at:0.00}", $"{low * FacetFail:0.00}..{high * FacetCoarse:0.00}", at < low * FacetFail || at > high * FacetCoarse, at < low * FacetWarn);
        }
        void Build(string where, float at, float want)
        {
            var off = at / want - 1;
            Add("build", where, $"{at:0.000} ({off * 100:+0;-0}%)", $"{want:0.000} +-{BuildFail * 100:0}%", MathF.Abs(off) > BuildFail, MathF.Abs(off) > BuildWarn);
        }
        Build("forearm", mine.ForeWide / mine.ForeLength, self.ForeWide / self.ForeLength);
        Build("finger", mine.FingerWide / mine.ForeLength, self.FingerWide / self.ForeLength);

        var (tones, mixed) = Tones(File.ReadAllText(arms));
        foreach (var (colour, count) in tones.OrderByDescending(t => t.Value))
            Add("tones", colour, $"{count}", $"{TonesFail}", count > TonesFail, count > TonesWarn);
        Add("tones", "faces with several", $"{mixed}", "0", mixed > 0, false);

        foreach (var gun in guns)
        {
            var scene = ArmsScene.Load(arms, gun);
            var clips = scene.Clips();
            foreach (var limb in new[] { scene.Left, scene.Right })
            {
                var side = limb.Left ? "left" : "right";
                foreach (var (joint, bones) in new[] { ("wrist", new HashSet<int> { limb.Fore, limb.Hand }), ("fingers", [.. limb.Fingers.SelectMany(f => f)]) })
                {
                    var worst = (Fold: 0f, FoldAt: "-", Crush: 0f, CrushAt: "-");
                    var bend = new Bend(scene, limb, bones, joint == "wrist");
                    foreach (var name in clips)
                    {
                        var clip = scene.Clip(scene.ClipFile(name));
                        for (var f = 0; f <= (int)(clip.Anim.End ?? 0); f += 2)
                        {
                            var world = clip.World(f);
                            var wrist = Vector3.Transform(world[limb.Hand].Translation, scene.View);
                            if (wrist.Z > -0.05f || MathF.Abs(wrist.Y / wrist.Z) > 0.6f || MathF.Abs(wrist.X / wrist.Z) > 1f) continue;    // off the screen
                            var (fold, crush) = bend.At(world);
                            if (fold > worst.Fold) (worst.Fold, worst.FoldAt) = (fold, $"{name}@{f}");
                            if (crush > worst.Crush) (worst.Crush, worst.CrushAt) = (crush, $"{name}@{f}");
                        }
                    }
                    Add("fold", $"{gun} {side} {joint} {worst.FoldAt}", $"{worst.Fold * 100:0.0}%", $"{FoldFail * 100:0}%", worst.Fold > FoldFail, worst.Fold > FoldWarn);
                    Add("crush", $"{gun} {side} {joint} {worst.CrushAt}", $"{worst.Crush * 100:0.0}%", $"{CrushFail * 100:0}%", worst.Crush > CrushFail, worst.Crush > CrushWarn);
                }
            }
            foreach (var name in clips)
            {
                var clip = scene.Clip(scene.ClipFile(name));
                var holes = new int[(int)(clip.Anim.End ?? 0) / 2 + 1];
                Parallel.For(0, holes.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
                {
                    GameClip mine;
                    lock (scene) mine = scene.Clip(clip.Path);
                    holes[k] = ArmsView.Inside(scene, scene.Skin(mine.World(k * 2)));
                });
                var most = holes.Max();
                Add("inside", $"{name}@{Array.IndexOf(holes, most) * 2}", $"{most} px", $"{InsideFail} px", most > InsideFail, most > InsideWarn);
            }
            foreach (var hold in clips.Where(c => c == gun + "_idle" || c.StartsWith(gun + "_idle_", StringComparison.Ordinal)))
            {
                var pose = scene.Skin(scene.Clip(scene.ClipFile(hold)).World(0));
                var surface = scene.GunSurface(pose);
                foreach (var limb in new[] { scene.Left, scene.Right })
                {
                    var side = limb.Left ? "left" : "right";
                    // Only skin the gun's solids really enclose: the nearest face alone takes a hand between
                    // two plates, or through a stock's hole, for one inside.
                    var deep = scene.HandVertices(limb).Select(v => (V: v, Mm: -1000 * surface.Signed(pose.P[v], out _))).Where(x => x.Mm > SunkWarn / 2).OrderByDescending(x => x.Mm)
                        .FirstOrDefault(x => Winding(scene, pose, pose.P[x.V]) > 0.5f).Mm;
                    var touch = ArmScan.Tips(scene, limb, pose, surface).Count(t => t < 6);
                    Add("seat", $"{hold} {side} sunk", $"{MathF.Max(deep, 0):0} mm", $"{SunkFail:0} mm", deep > SunkFail, deep > SunkWarn);
                    Add("seat", $"{hold} {side} fingers on", $"{touch}", $"{TouchFail}", touch < TouchFail, touch < TouchWarn);
                }
            }
        }
        return rows;
    }

    // How many times the gun's faces close round a point.
    private static float Winding(ArmsScene scene, ArmsPose pose, Vector3 p)
    {
        var sum = 0f;
        for (var t = scene.ArmTris; t < scene.Tris.Count; t++)
        {
            Vector3 a = pose.P[scene.Tris[t].A] - p, b = pose.P[scene.Tris[t].B] - p, c = pose.P[scene.Tris[t].C] - p;
            float la = a.Length(), lb = b.Length(), lc = c.Length();
            sum += MathF.Atan2(Vector3.Dot(a, Vector3.Cross(b, c)), la * lb * lc + Vector3.Dot(a, b) * lc + Vector3.Dot(b, c) * la + Vector3.Dot(c, a) * lb);
        }
        return sum / (2 * MathF.PI);
    }

    // Per colour its distinct tones, and how many faces are shaded across their corners.
    public static (Dictionary<string, int> Tones, int Mixed) Tones(string text)
    {
        var tones = new Dictionary<string, HashSet<string>>();
        var mixed = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("f ", StringComparison.Ordinal) || line.IndexOf("gradient=", StringComparison.Ordinal) is not (>= 0 and var g)) continue;
            var colour = line[(g + 9)..].Split(' ', 2)[0].Trim('"');
            if (!tones.TryGetValue(colour, out var seen)) tones[colour] = seen = [];
            if (line.IndexOf("{ tone ", StringComparison.Ordinal) is >= 0 and var several)
            {
                var corners = line[(several + 7)..].TrimEnd('}', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
                if (corners.Length > 1) mixed++;
                seen.UnionWith(corners);
            }
            else seen.Add(line.IndexOf("tone=", StringComparison.Ordinal) is >= 0 and var t ? line[(t + 5)..].Split(' ', 2)[0] : "-");
        }
        return (tones.ToDictionary(t => t.Key, t => t.Value.Count), mixed);
    }

    // The faces round a joint and the edges between them, skinned by a frame's bones alone.
    private sealed class Bend
    {
        private readonly ArmsScene _scene;
        private readonly int[] _points;
        private readonly (int A, int B, int C, float Area)[] _tris;
        private readonly (int One, int Two)[] _edges;
        private readonly Vector3[] _posed;
        private readonly Vector3[] _normals;

        public Bend(ArmsScene scene, ArmsScene.Limb limb, HashSet<int> bones, bool wrist)
        {
            _scene = scene;
            var joint = scene.Bones[limb.Hand].Model.Translation;
            bool In(int v) => scene.Weights[v].Sum(w => bones.Contains(w.Bone) ? w.W : 0) > 0.6f && (!wrist || Vector3.Distance(scene.Rest[v], joint) < 0.07f);
            var points = new Dictionary<int, int>();
            int Of(int v) => points.TryGetValue(v, out var at) ? at : points[v] = points.Count;
            var tris = new List<(int, int, int, float)>();
            var edges = new Dictionary<(Vector3, Vector3), int>();
            var pairs = new List<(int, int)>();
            var normals = new List<Vector3>();
            foreach (var (a, b, c, _) in scene.Tris.Take(scene.ArmTris))
            {
                if (!In(a) || !In(b) || !In(c)) continue;
                var cross = Vector3.Cross(scene.Rest[b] - scene.Rest[a], scene.Rest[c] - scene.Rest[a]);
                if (cross.Length() < 1e-8f) continue;
                var at = tris.Count;
                tris.Add((Of(a), Of(b), Of(c), cross.Length()));
                normals.Add(Vector3.Normalize(cross));
                foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                {
                    Vector3 from = scene.Rest[p], to = scene.Rest[q];       // by place: a seam's two sides are one edge
                    if (edges.Remove((to, from), out var other)) { if (Vector3.Dot(normals[other], normals[at]) > -0.2f) pairs.Add((other, at)); }
                    else edges[(from, to)] = at;
                }
            }
            (_tris, _edges) = ([.. tris], [.. pairs]);
            _points = [.. points.OrderBy(p => p.Value).Select(p => p.Key)];
            (_posed, _normals) = (new Vector3[_points.Length], new Vector3[_tris.Length]);
        }

        public (float Fold, float Crush) At(Matrix4x4[] world)
        {
            for (var i = 0; i < _points.Length; i++)
            {
                Vector3 sum = default;
                var total = 0f;
                foreach (var (bone, w) in _scene.Weights[_points[i]]) { sum += Vector3.Transform(_scene.Rest[_points[i]], _scene.RestInverse(bone) * world[bone]) * w; total += w; }
                _posed[i] = sum / total;
            }
            var crushed = 0;
            for (var t = 0; t < _tris.Length; t++)
            {
                var (a, b, c, area) = _tris[t];
                var cross = Vector3.Cross(_posed[b] - _posed[a], _posed[c] - _posed[a]);
                if (cross.Length() < area * 0.12f) crushed++;
                _normals[t] = cross.LengthSquared() > 1e-16f ? Vector3.Normalize(cross) : Vector3.Zero;
            }
            var folded = _edges.Count(e => Vector3.Dot(_normals[e.One], _normals[e.Two]) < -0.5f);
            return (folded / (float)Math.Max(_edges.Length, 1), crushed / (float)Math.Max(_tris.Length, 1));
        }
    }

    public static string Table(IReadOnlyList<StyleRow> rows, bool all)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{"",-6}{"what",-8}{"value",-16}{"limit",-16}where");
        foreach (var r in rows.Where(r => all || r.Level != "pass" || r.What is "facet" or "build" or "tones").OrderBy(r => r.Level == "fail" ? 0 : r.Level == "warn" ? 1 : 2))
            sb.AppendLine($"{r.Level,-6}{r.What,-8}{r.Value,-16}{r.Limit,-16}{r.Where}");
        sb.Append($"{rows.Count(r => r.Level == "fail")} fail, {rows.Count(r => r.Level == "warn")} warn of {rows.Count}");
        return sb.ToString();
    }

    public static JsonArray Json(IEnumerable<StyleRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["what"] = r.What, ["where"] = r.Where, ["value"] = r.Value, ["limit"] = r.Limit, ["level"] = r.Level,
    })]);
}
