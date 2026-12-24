//
//  The bench: the auto-rig run from nothing (no recipe, no hand corrections) on a set of meshes,
//  one row of numbers each, so a change to the fit or the weights is judged on more than the mesh
//  it was made for.
//
//    biped             the generated figure (BipedGen): its joints are known;
//    a rigged .mesh    stripped to its vertices and polygons and rigged again: the joints of the
//                      rig it had are the reference (joints matched by name through ClipNames);
//    a static .mesh    rigged as it is: no reference.
//
//  Per row: the run's time, the rig check's score and the rules that fail, the pose test's score
//  and its worst pose, and how far the core joints (hips to head, collar bones, arms to the wrist,
//  legs to the ball of the foot) lie from the reference, as a share of the height.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

using MeshConvert.Rig;

using NoZ;

namespace MeshConvert.AutoRig;

public static class RigBench
{
    private static readonly string[] Core =
    [
        "hips", "spine", "spine1", "spine2", "neck", "head",
        "leftshoulder", "leftarm", "leftforearm", "lefthand", "leftupleg", "leftleg", "leftfoot", "lefttoebase",
        "rightshoulder", "rightarm", "rightforearm", "righthand", "rightupleg", "rightleg", "rightfoot", "righttoebase",
    ];

    // A static .mesh: these vertices and polygons, each polygon's gradient kept.
    public static string StaticText(IReadOnlyList<Vector3> vertices, IReadOnlyList<int[]> faces, IReadOnlyList<string>? gradients = null)
    {
        // MeshFile.Write's numbers: 0.1 mm, never "-0".
        static string N(float v) => KdlValue.FormatFloat(MeshText.RoundPosition(v));
        var sb = new StringBuilder("version 1\npalette palette\nvertices {\n");
        foreach (var v in vertices) sb.Append("    v ").Append(N(v.X)).Append(' ').Append(N(v.Y)).Append(' ').Append(N(v.Z)).Append('\n');
        sb.Append("}\nfaces smooth=#true {\n");
        for (var f = 0; f < faces.Count; f++)
        {
            var gradient = gradients != null && f < gradients.Count && gradients[f].Length > 0 ? gradients[f] : "stone_grey";
            sb.Append("    f ").Append(string.Join(' ', faces[f])).Append(" gradient=").Append(gradient).Append('\n');
        }
        return sb.Append("}\n").ToString();
    }

    // One row. `source` is "biped" or a .mesh; the work is done in `dir` (the row's files stay there).
    public static JsonObject Run(string name, string source, string dir, List<PoseDef> poses, Action<string> log)
    {
        var row = new JsonObject { ["name"] = name, ["source"] = source };
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name + ".mesh");
            foreach (var old in new[] { path, AutoRigger.RecipePathFor(path), path + ".meta" })
                if (File.Exists(old)) File.Delete(old);
            var reference = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            var kind = "";
            if (source == "biped")
            {
                var biped = BipedGen.Make();
                File.WriteAllText(path, biped.MeshText());
                foreach (var (joint, p) in biped.Joints) reference[ClipNames.Canonical(joint)] = p;
                kind = "the joints it was built on";
            }
            else
            {
                var file = RigFile.Read(source);
                var vertices = file.Vertices;
                if (file.HasBones)
                {
                    // The rig it had, moved with the mesh if the mesh has to be stood up first.
                    var bones = RigMath.ReadBones(source);
                    var all = vertices.Concat(bones.Select(b => b.Model.Translation)).ToList();
                    var placed = AutoRigger.Place(all, 0, out _) ?? all;
                    vertices = placed.Take(vertices.Count).ToList();
                    for (var b = 0; b < bones.Count; b++) reference.TryAdd(ClipNames.Canonical(bones[b].Name), placed[vertices.Count + b]);
                    kind = "the rig it had";
                }
                File.WriteAllText(path, StaticText(vertices, file.Faces, file.FaceGradients));
            }

            var result = AutoRigger.Run(new RigOptions { In = path, Out = path, Log = log });
            var rig = Rigged.Load(path);
            row["vertices"] = rig.Mesh.P.Length;
            row["faces"] = rig.Mesh.Faces.Length;
            row["quads"] = rig.Mesh.Faces.Count(f => f.Length == 4);
            row["height"] = Math.Round(rig.Mesh.H, 4);
            row["seconds"] = Math.Round(result.Seconds, 2);
            row["placement"] = result.Placed;
            row["symmetric"] = result.Report["symmetric"]?.GetValue<bool>() ?? false;
            row["digits"] = result.Recipe.Digits;
            row["hands"] = result.Fit?.Hands ?? "";
            row["notes"] = new JsonArray(result.Notes.Select(n => (JsonNode)n).ToArray());

            var rules = RigCheck.Run(rig);
            row["check"] = new JsonObject
            {
                ["score"] = RigCheck.Score(rules), ["pass"] = rules.Count(r => r.Status == "pass"), ["warn"] = rules.Count(r => r.Status == "warn"), ["fail"] = rules.Count(r => r.Status == "fail"),
                ["failed"] = new JsonArray(rules.Where(r => r.Status == "fail").Select(r => (JsonNode)r.Name).ToArray()),
                ["warned"] = new JsonArray(rules.Where(r => r.Status == "warn").Select(r => (JsonNode)r.Name).ToArray()),
            };
            var pose = PoseTest.Run(rig, poses);
            var worst = pose["poses"]!.AsArray().Where(p => p!["hard"]?.GetValue<bool>() != true).MinBy(p => p!["score"]!.GetValue<double>());
            row["pose"] = new JsonObject { ["score"] = pose["score"]!.GetValue<double>(), ["worst"] = worst?["name"]?.GetValue<string>() ?? "", ["worstScore"] = worst?["score"]?.GetValue<double>() ?? 100 };

            if (reference.Count > 0)
            {
                var offs = new JsonObject();
                double sum = 0, max = 0;
                var count = 0;
                var farthest = "";
                for (var b = 0; b < rig.Bones.Count; b++)
                {
                    var canonical = ClipNames.Canonical(rig.Bones[b].Name);
                    if (!Core.Contains(canonical) || !reference.TryGetValue(canonical, out var at)) continue;
                    var off = (rig.Head[b] - at).Length() / rig.Mesh.H * 100;
                    offs[rig.Short[b]] = Math.Round(off, 2);
                    sum += off;
                    count++;
                    if (off > max) { max = off; farthest = rig.Short[b]; }
                }
                row["reference"] = new JsonObject
                {
                    ["kind"] = kind, ["joints"] = count, ["meanPct"] = count > 0 ? Math.Round(sum / count, 2) : 0, ["maxPct"] = Math.Round(max, 2), ["farthest"] = farthest, ["offPct"] = offs,
                };
            }
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or InvalidOperationException or IOException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            row["error"] = e.Message;
        }
        return row;
    }

    public static string Table(JsonArray rows)
    {
        var sb = new StringBuilder();
        sb.Append($"{"mesh",-16} {"vertices",8} {"quads",6} {"s",5} {"check",6} {"pose",6} {"worst pose",-18} {"joints off: mean",16} {"max",6}  {"farthest",-14} fails\n");
        foreach (var row in rows)
        {
            var name = row!["name"]!.GetValue<string>();
            if (row["error"] is { } error)
            {
                sb.Append($"{name,-16} failed: {error.GetValue<string>()}\n");
                continue;
            }
            var faces = row["faces"]!.GetValue<int>();
            var reference = row["reference"];
            var check = row["check"]!;
            sb.Append($"{name,-16} {row["vertices"],8} {(faces > 0 ? 100 * row["quads"]!.GetValue<int>() / faces : 0),5}% {row["seconds"],5} {check["score"],6} {row["pose"]!["score"],6} " +
                      $"{row["pose"]!["worst"] + " " + row["pose"]!["worstScore"],-18} " +
                      $"{(reference != null ? reference["meanPct"] + " %" : "-"),16} {(reference != null ? reference["maxPct"] + " %" : "-"),6}  {(reference != null ? reference["farthest"]!.GetValue<string>() : "-"),-14} " +
                      $"{string.Join(", ", check["failed"]!.AsArray().Select(f => f!.GetValue<string>()))}\n");
        }
        sb.Append("joints off: the core joints' distance from the reference (the generated figure's own joints, or the rig the mesh had), as a share of the height\n");
        return sb.ToString();
    }
}
