//
//  `MeshConvert measure <mesh> [what] ...`: numbers of any .mesh as JSON (Measure.cs).
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string MeasureUsage =
        "MeshConvert measure <mesh> [bounds] [--by none|part|bone]                    bounds of the whole, or of --select, or one row a part or a bone\n" +
        "MeshConvert measure <mesh> bands [--axis y|x|z|height|width|depth|<Bone>] [--step 0.02] [--from a] [--to b]   extents in bands along an axis\n" +
        "          (height y, width x, depth z: front to back) or along a bone\n" +
        "MeshConvert measure <item> standoff [<body.mesh>] [--bones \"Head LeftEar*\"] [--by box|bone]   the item's distance off the skin (mm) by region, where it rests\n" +
        "MeshConvert measure <mesh> weights [--near \"x y z\"] [--count 8] [--list 20]   the selection's (or the nearest vertices') weights, each bone's share\n" +
        "MeshConvert measure <mesh> distance <other.mesh> [--other-select \"...\"]      the least distance between two meshes (or selections), crossings\n" +
        "MeshConvert measure <body> inside <item>@<place> [--select \"bone Head\"] [--other-select \"...\"] [--margin 0.003] [--step 0.01] [--axis y|x|z]\n" +
        "                                                                             does the body part fit inside the item, band by band along each axis: each side's reach (an\n" +
        "                                                                             inner wall's where it has one), the body beyond it (mm), open sides told apart; per axis the\n" +
        "                                                                             scale about the item's centre (its vertices' mean) that brings it inside with the margin: part 0 scale=\"x y z\"\n" +
        "MeshConvert measure <body> landmarks                                        named points of a biped (Mixamo's bones): shoulders, elbows, wrists, knees, ear roots and\n" +
        "                                                                             tips (bones); head top, eye centres (glow_eye*), chin, nose tip, nose root, brow, upper lip\n" +
        "                                                                             (the head's centre line); each with how it was found, the ones a rule cannot place as missing\n" +
        "MeshConvert measure <mesh> joints [Bone Bone* ...]                            joints' heads, tails, lengths\n" +
        "MeshConvert measure <mesh> faces                                             corners, gradients, parts, edge use, planarity, duplicate faces, collapsed and thin fan triangles\n" +
        "                                                                             Includes indexed examples. Angles under 4 degrees are advisory.\n" +
        "MeshConvert measure <mesh> contacts [--margin 0.002]                         visible parts in contact groups, to find detached pieces (margin in metres)\n" +
        "MeshConvert measure <mesh> overlaps [--margin 0.0001] [--list 12]             near-coplanar, same-facing triangle overlaps (possible z-fighting)\n" +
        "             add --opposing to report only opposite-facing overlaps (hidden caps or intentional contacts)\n" +
        "MeshConvert measure <mesh> section [--against <other.mesh>] [--radius m]     a tube's or channel's section along its length, by part: height, across, girth;\n" +
        "                                                                             --against: the same vertices in another file (the source), ratios this / that\n" +
        "MeshConvert measure <item> edges [<body.mesh>] [--over 0.006]               open edges' distance off the body's skin, by part and by place (bone, which way the skin faces)\n" +
        "    a model placed: <mesh>@x,y,z[,yaw] or <mesh>@<box.json> (picture-box's offset), the measured one or the other (standoff's body, distance's other); or --place / --other-place x,y,z[,yaw]|@<box.json>;\n" +
        "         turned yaw degrees about y (+z toward +x) about its origin, then moved; its selections are read on the file as it is, the numbers are of it placed\n" +
        "    all: [--select \"<selection>\"] [--pose <name> | --clip <name>@<frame>] [--poses file] [--json file]; selection: all | sphere x y z r | box x0 y0 z0 x1 y1 z1 | above <y|Joint>\n" +
        "         | below <y|Joint> | side left|right | plane x y z nx ny nz | part <n> | bone <Bone,Bone*> | weight <Bone> <least> | gradient <name>, joined by ; (read at rest)\n";

    private static int MeasureCommand(string[] args)
    {
        var words = args.ToList();
        var opposing = words.Remove("--opposing");
        var (positional, opts) = Parse([.. words]);
        if (positional.Count == 0) throw new ArgumentException("measure:\n" + MeasureUsage);
        var what = positional.Count > 1 ? positional[1] : "bounds";
        if (opposing && (what != "overlaps" || positional.Count != 2))
            throw new ArgumentException("Use --opposing without a value with measure <mesh> overlaps.");
        var select = Take(opts, "select");
        var pose = Take(opts, "pose");
        var clip = Take(opts, "clip");
        var posesFile = Take(opts, "poses");
        var json = Take(opts, "json");
        var placeOpt = Take(opts, "place") is { } placeText ? Placement.Parse(placeText, "--place") : (Placement?)null;
        var otherPlace = Take(opts, "other-place") is { } otherText ? Placement.Parse(otherText, "--other-place") : (Placement?)null;
        var m = MeasureMesh.Load(positional[0], pose, clip, posesFile, placeOpt, drawnOnly: what is "contacts" or "overlaps");
        var sel = m.Select(select);
        var which = Enumerable.Range(0, sel.Length).Where(v => sel[v]).ToList();
        var result = new JsonObject
        {
            ["mesh"] = m.Path, ["what"] = what, ["stance"] = m.Stance, ["select"] = select ?? "all", ["selected"] = which.Count, ["unit"] = "metres (distances named ...Mm: millimetres)",
        };
        JsonNode body;
        string text;
        switch (what)
        {
            case "bounds":
            {
                var bounds = Measures.Bounds(m, sel, Take(opts, "by") ?? "none");
                body = bounds;
                var all = bounds["all"]!;
                text = (int)all["n"]! == 0 ? "nothing selected" : $"{all["n"]} vertices: min {all["min"]!.ToJsonString()} max {all["max"]!.ToJsonString()} size {all["size"]!.ToJsonString()}";
                break;
            }
            case "bands":
            {
                var step = (float)Num(opts, "step", 0.02);
                float? from = opts.ContainsKey("from") ? (float)Num(opts, "from", 0) : null;
                float? to = opts.ContainsKey("to") ? (float)Num(opts, "to", 0) : null;
                var bands = Measures.Bands(m, sel, Take(opts, "axis") ?? "y", step, from, to);
                body = bands;
                text = $"{bands["bands"]!.AsArray().Count} bands of {step} m along {bands["axis"]}";
                break;
            }
            case "standoff":
            {
                var bodyPath = positional.Count > 2 ? positional[2] : Worn.Read(m.Path) is { IsKit: false } worn ? worn.BodyPath
                    : throw new ArgumentException("measure <item> standoff <body.mesh>: the body (an item's own is its parent)");
                var skinBody = MeasureMesh.Load(bodyPath, null, null, null, otherPlace);
                if (skinBody.Rig == null) throw new ArgumentException($"{bodyPath} has no bones: the skin's regions come from its weights");
                if (pose != null || clip != null) skinBody = MeasureMesh.Load(bodyPath, pose, clip, posesFile, otherPlace);
                var skinRig = skinBody.Rig!;     // the same file posed: Load refuses a pose on a mesh without bones
                var bones = Take(opts, "bones") is { } b ? b.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).ToList() : null;
                var s = Measures.Standoff(m.P, which, skinRig, skinBody.P, Measures.SkinTris(skinRig, bones), Take(opts, "by") ?? "box");
                s["body"] = skinBody.Path;
                s["bones"] = bones == null ? "all" : string.Join(' ', bones);
                body = s;
                text = $"standoff: all {s["all"]!["nearestMm"]}..{s["all"]!["medianMm"]}..{s["all"]!["mostMm"]} mm (nearest, median, most), {s["all"]!["under"]} under; " + Measures.StandoffText(s);
                break;
            }
            case "weights":
            {
                var list = (int)Num(opts, "list", 20);
                List<int> vs = which;
                if (Take(opts, "near") is { } near)
                {
                    var at = Vec(near, "--near");
                    var count = (int)Num(opts, "count", 8);
                    vs = which.OrderBy(v => (m.P[v] - at).LengthSquared()).Take(count).ToList();
                }
                var w = Measures.Weights(m, vs, list);
                body = w;
                text = $"{w["n"]} vertices: " + string.Join(", ", w["bones"]!.AsObject().Take(6).Select(kv => $"{kv.Key} {kv.Value}"));
                break;
            }
            case "distance":
            {
                if (positional.Count < 3) throw new ArgumentException("measure <mesh> distance <other.mesh> [--other-select \"...\"]");
                var other = MeasureMesh.Load(positional[2], pose, clip, posesFile, otherPlace);
                var d = Measures.Distance(m, sel, other, other.Select(Take(opts, "other-select")));
                d["other"] = other.Path;
                body = d;
                text = $"nearest {d["nearestMm"]} mm, {d["crossings"]} crossings, {d["underB"]} vertices on its inner side";
                break;
            }
            case "inside":
            {
                if (positional.Count < 3) throw new ArgumentException("measure <body> inside <item>@x,y,z[,yaw]|@<box.json> [--select \"bone Head\"] [--other-select ...] [--margin 0.003] [--step 0.01] [--axis y|x|z]");
                var item = MeasureMesh.Load(positional[2], null, null, null, otherPlace);
                var axisText = Take(opts, "axis");
                int[] axes = axisText switch { null or "all" => [1, 0, 2], "x" => [0], "y" => [1], "z" => [2], _ => throw new ArgumentException("--axis y | x | z | all") };
                var (inside, insideText) = InsideMeasure.Run(m, sel, item, item.Select(Take(opts, "other-select")), (float)Num(opts, "step", 0.01), (float)Num(opts, "margin", 0.003), axes);
                body = inside;
                var bandLines = axes.SelectMany(a => InsideMeasure.BandLines(inside, new[] { "x", "y", "z" }[a])).ToList();
                text = insideText + (bandLines.Count > 0 ? "\nbands (across each axis: the item's size inside and outside, the body's within it, mm; then each side: the body beyond the item, below 0 room, * counts toward the scale, open: no face of the item there):\n" + string.Join("\n", bandLines) : "");
                break;
            }
            case "landmarks":
            {
                var (marks, marksText) = Landmarks.Run(m);
                body = marks;
                text = marksText;
                break;
            }
            case "joints":
            {
                var joints = Measures.Joints(m, positional.Skip(2).ToList());
                body = new JsonObject { ["joints"] = joints };
                text = $"{joints.Count} joints";
                break;
            }
            case "section":
            {
                var radius = (float)Num(opts, "radius", 0);
                var after = m.P;
                var before = m.P;
                string? against = Take(opts, "against");
                if (against != null)
                {
                    var other = RigFile.Read(against);
                    before = (Vector3[])m.P.Clone();
                    var count = Math.Min(other.Vertices.Count, m.File.Vertices.Count);
                    for (var v = count - 1; v >= 0; v--) before[m.Mesh.Weld[v]] = other.Vertices[v];
                    if (other.Vertices.Count != m.File.Vertices.Count)
                        result["note"] = $"{Path.GetFileName(against)} has {other.Vertices.Count} vertices, this {m.File.Vertices.Count}: the first {count} compared (an opened item's new vertices are not in its source)";
                    result["against"] = Path.GetFullPath(against);
                }
                var rows = new JsonArray();
                var lines = new List<string>();
                foreach (var group in which.GroupBy(v => m.Parts.Part[v]).OrderBy(g => g.Key))
                {
                    var members = group.ToList();
                    if (members.Count < 8) continue;
                    var sec = GarmentRope.Section(before, after, members, m.Mesh, radius);
                    var row = new JsonObject { ["part"] = group.Key };
                    foreach (var (k, v) in sec) row[k] = v?.DeepClone();
                    rows.Add(row);
                    if (sec["text"] is { } t) lines.Add($"part {group.Key}: {t}");
                }
                body = new JsonObject { ["parts"] = rows, ["unit"] = "sizes in mm (3.46 sigma of each vertex's cloud: an even spread's extent); ratios after / before" };
                text = string.Join("\n", lines);
                break;
            }
            case "edges":
            {
                var bodyPath = positional.Count > 2 ? positional[2] : Worn.Read(m.Path) is { IsKit: false } worn ? worn.BodyPath
                    : throw new ArgumentException("measure <item> edges <body.mesh>: the body (an item's own is its parent)");
                var skinBody = MeasureMesh.Load(bodyPath, pose, clip, posesFile, otherPlace);
                var skin = new TriSurface(skinBody.P, skinBody.Mesh.Tris);
                var border = GarmentRope.Border(m.Mesh);
                var over = (float)Num(opts, "over", 0.006);
                string Bone(int v) => m.Rig != null && m.Rig.Dominant(v) is var b and >= 0 ? m.Rig.Short[b] : "-";
                var rows = new JsonArray();
                var lines = new List<string>();
                foreach (var group in which.GroupBy(v => m.Parts.Part[v]).OrderBy(g => g.Key))
                {
                    var e = GarmentRope.OpenEdges(m.P, group.ToList(), border, skin, Bone, over);
                    if ((int)e["openVertices"]! == 0) continue;
                    var row = new JsonObject { ["part"] = group.Key };
                    foreach (var (k, v) in e) row[k] = v?.DeepClone();
                    rows.Add(row);
                    lines.Add($"part {group.Key}: {e["text"]}");
                    foreach (var place in e["places"]!.AsArray().Take(4))
                        lines.Add($"    {place!["place"],-28} n {place["n"],3}  median {place["medianMm"],5}  90% {place["p90Mm"],5}  most {place["mostMm"],5} at {place["mostAt"]!.ToJsonString()}  over: {place["over"]}");
                }
                body = new JsonObject { ["body"] = skinBody.Path, ["parts"] = rows, ["unit"] = "mm off the body's skin (below 0: under it)" };
                text = lines.Count == 0 ? "no open edges" : string.Join("\n", lines);
                break;
            }
            case "overlaps":
            {
                var report = MeasureOverlaps.Find(m, sel, (float)Num(opts, "margin", 0.0001), (int)Num(opts, "list", 12), opposing);
                if (opposing) report["opposing"] = true;
                body = report;
                var rows = report["pairs"]!.AsArray();
                text = (opposing ? "Opposing faces only (contacts can be intentional). " : "") +
                    $"{report["count"]} overlapping triangle pairs within {report["marginMm"]} mm. " +
                    string.Join(" ", rows.Take(4).Select(p => $"Check {string.Join(" and ", p!["faces"]!.AsArray().Select(f => DrawnFace.Text(f!)))} near {p["at"]!.ToJsonString()} ({p["areaMm2"]} mm²)."));
                break;
            }
            case "contacts":
            {
                var report = MeasureContacts.Find(m, sel, (float)Num(opts, "margin", 0.002));
                body = report;
                var groups = report["groups"]!.AsArray();
                text = $"{report["partCount"]} parts in {groups.Count} contact groups at {report["marginMm"]} mm. " +
                    string.Join(" ", groups.Skip(1).Take(8).Select(g =>
                        $"Check parts {g!["parts"]!.ToJsonString()}{(g["names"]!.AsArray().Count > 0 ? " of " + string.Join(", ", g["names"]!.AsArray().Take(4)) : "")} near {g["centre"]!.ToJsonString()}."));
                break;
            }
            case "faces":
            {
                var f = Measures.Faces(m);
                body = f;
                text = $"{f["faces"]} faces ({string.Join(", ", f["byCorners"]!.AsObject().Select(kv => $"{kv.Value} of {kv.Key}"))} corners), " +
                    $"{f["parts"]!.AsArray().Count} parts, {f["openEdges"]} open edges, {f["edgesOver2Faces"]} edges shared by more than two faces, " +
                    $"{f["notPlanar"]!["count"]} not planar, {f["duplicateFaces"]!["count"]} duplicate faces. " +
                    $"Of {f["fanTriangles"]} fan triangles, {f["collapsedTriangles"]!["count"]} collapsed and " +
                    $"{f["thinTriangles"]!["count"]} others have an angle under {f["thinTriangles"]!["belowDegrees"]} degrees (advisory).";
                break;
            }
            default: throw new ArgumentException($"measure: {what}?\n" + MeasureUsage);
        }
        NoMore(opts);
        foreach (var (k, v) in body.AsObject().ToList())
        {
            body.AsObject().Remove(k);
            result[k] = v;
        }
        if (!m.Place.IsNone || m.Place.From != null) result["place"] = m.Place.Json();
        result["text"] = text;
        Log.Info(text);
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        else Log.Info(result.ToJsonString(Indented));
        return 0;
    }
}
