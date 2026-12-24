using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

// rig flicker: faces whose normal swings far more than the surface round them (README "Facet
// flicker"). In the flat faceted style each face is one tone, its light read from its normal: a
// face that tumbles back and forth against its neighbours flashes from frame to frame, where a
// joint bending turns a whole stretch of faces together (a gradient, no flash). Every drawn
// triangle in every clip frame: the angle between its normal and its neighbours' (the faces
// sharing a corner, by area), and how fast that angle changes, in degrees a second. A flick is
// that angle changing at FlickRate or more and coming back within Window (its path over the window
// at least Back times its net change), by Swing degrees or more. Flicking triangles of one part in
// one clip joined over the surface are a patch, ranked by their area at the drawn size times the
// frames that show it; the bone named is the one carrying most of its worst face.
public sealed class FlickerPatch
{
    public string Clip = "", Part = "", Where = "", Bone = "";
    public List<int> Tris = [];
    public int Frames;                          // frames with a flick in it
    public float Swing;                         // its worst back and forth (degrees)
    public float Rate;                          // its fastest turn against its bone (degrees a second)
    public float AreaCm2, Score;
    public string Level = "pass";
    public int[] Vertices = [];
    public float[] Series = [];                 // its worst face's angle to the faces round it, every frame of the clip
}

public sealed class FlickerReport
{
    public List<FlickerPatch> Patches = [];
    public int Tris, Frames;
    public int Fails => Patches.Count(p => p.Level == "fail");
    public int Warns => Patches.Count(p => p.Level == "warn");
}

public static class FlickerLimits
{
    // A flick: turning against its bone at FlickRate degrees a second or more, by Swing degrees or
    // more out and back within Window seconds (the path at least Back times the net turn).
    public const float FlickRate = 300f, Swing = 30f, Window = 0.1f, Back = 2f;
    // A patch's score: its area as on a figure Man metres tall (cm2 at the drawn size over the
    // square of his height against a man's), times 0.25 + 0.75 x the share of its clip's frames
    // that flick; Fail / Warn or more.
    public const float Man = 1.8f, Fail = 500f, Warn = 150f;
    public const float Quality = 0.05f;         // thinner triangles have no normal worth reading
    public const float Facing = 0.3f;           // a neighbour faces within about 70 degrees of it at rest
    // A face turned Folded degrees or more from the faces round it is folded over (`rig faces`'
    // fold and inversion): those frames are not read here.
    public const float Folded = 75f;
}

public static class FlickerScan
{
    public static FlickerReport Run(Rigged rig, List<ScoreClip> clips, float scale = 1)
    {
        var mesh = rig.Mesh;
        var (triList, _) = DrawnSurface.Triangles(mesh, rig.File.Faces);
        var tris = triList.ToArray();
        var n = tris.Length;
        var report = new FlickerReport { Tris = n, Frames = clips.Sum(c => c.Play.Frames) };
        var carrier = new int[n];
        var readable = new bool[n];
        var restArea = new float[n];
        for (var t = 0; t < n; t++)
        {
            var (a, b, c) = tris[t];
            var cross = Vector3.Cross(mesh.P[b] - mesh.P[a], mesh.P[c] - mesh.P[a]);
            restArea[t] = cross.Length() * 0.5f;
            var e = MathF.Max((mesh.P[b] - mesh.P[a]).LengthSquared(), MathF.Max((mesh.P[c] - mesh.P[b]).LengthSquared(), (mesh.P[a] - mesh.P[c]).LengthSquared()));
            readable[t] = e > 0 && restArea[t] * 2 / e >= FlickerLimits.Quality;
            var weight = new Dictionary<int, float>();
            foreach (var v in (int[])[a, b, c])
                foreach (var (bone, w) in rig.W[v]) weight[bone] = weight.GetValueOrDefault(bone) + w;
            carrier[t] = weight.Count > 0 ? weight.MaxBy(kv => kv.Value).Key : -1;
        }
        var trisOf = new List<int>[mesh.P.Length];
        for (var v = 0; v < trisOf.Length; v++) trisOf[v] = [];
        for (var t = 0; t < n; t++) { trisOf[tris[t].A].Add(t); trisOf[tris[t].B].Add(t); trisOf[tris[t].C].Add(t); }
        // Each triangle's neighbours: the others sharing a corner with it and facing its way at rest
        // (a thin shell's other side, a fold of cloth, is no neighbour).
        var restNormal = new Vector3[n];
        for (var t = 0; t < n; t++)
        {
            var (a, b, c) = tris[t];
            var cross = Vector3.Cross(mesh.P[b] - mesh.P[a], mesh.P[c] - mesh.P[a]);
            restNormal[t] = cross.LengthSquared() > 1e-24f ? Vector3.Normalize(cross) : Vector3.Zero;
        }
        var ring = new int[n][];
        for (var t = 0; t < n; t++)
            ring[t] = new[] { tris[t].A, tris[t].B, tris[t].C }.SelectMany(v => trisOf[v]).Where(u => u != t && Vector3.Dot(restNormal[t], restNormal[u]) > FlickerLimits.Facing).Distinct().ToArray();
        var first = new int[mesh.P.Length];
        Array.Fill(first, -1);
        for (var s = mesh.Weld.Length - 1; s >= 0; s--) first[mesh.Weld[s]] = s;

        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        var found = new List<FlickerPatch>[clips.Count];
        Parallel.For(0, clips.Count, options, ci =>
        {
            var clip = clips[ci];
            var play = clip.Play;
            var frames = play.Frames;
            var fps = clip.Fps;
            // Per frame and triangle: the angle between its normal and its neighbours'.
            var dev = new float[frames][];
            var area = new float[n];
            var cross = new Vector3[n];
            for (var f = 0; f < frames; f++)
            {
                var posed = play.Skin(f);
                dev[f] = new float[n];
                for (var t = 0; t < n; t++)
                {
                    var (a, b, c) = tris[t];
                    cross[t] = Vector3.Cross(posed.P[b] - posed.P[a], posed.P[c] - posed.P[a]);
                    area[t] = MathF.Max(area[t], cross[t].Length() * 0.5f);
                }
                for (var t = 0; t < n; t++)
                {
                    if (!readable[t] || carrier[t] < 0 || cross[t].LengthSquared() < 1e-24f) { dev[f][t] = float.NaN; continue; }
                    var around = Vector3.Zero;
                    foreach (var u in ring[t]) around += cross[u];
                    dev[f][t] = around.LengthSquared() < 1e-24f ? float.NaN : Angle(Vector3.Normalize(cross[t]), Vector3.Normalize(around));
                }
            }
            var window = Math.Max(2, (int)Math.Round(FlickerLimits.Window * fps));
            var flicks = new int[n];
            var swing = new float[n];
            var rate = new float[n];
            var at = new int[n];
            for (var t = 0; t < n; t++)
            {
                if (!readable[t] || carrier[t] < 0) continue;
                for (var f = 1; f < frames; f++)
                {
                    if (Unread(dev[f][t]) || Unread(dev[f - 1][t])) continue;
                    var step = MathF.Abs(dev[f][t] - dev[f - 1][t]);
                    var r = step * (float)fps;
                    if (r < FlickerLimits.FlickRate) continue;
                    // Out and back: the path over the window round it against its net turn.
                    int a0 = Math.Max(0, f - window), a1 = Math.Min(frames - 1, f + window);
                    float path = 0;
                    var ok = true;
                    for (var q = a0 + 1; q <= a1 && ok; q++)
                        if (Unread(dev[q][t]) || Unread(dev[q - 1][t])) ok = false;
                        else path += MathF.Abs(dev[q][t] - dev[q - 1][t]);
                    if (!ok) continue;
                    var net = MathF.Abs(dev[a1][t] - dev[a0][t]);
                    var back = path - net;
                    if (path < FlickerLimits.Back * net || back < FlickerLimits.Swing) continue;
                    flicks[t]++;
                    if (back > swing[t]) { swing[t] = back; at[t] = f; }
                    rate[t] = MathF.Max(rate[t], r);
                }
            }
            // Patches: flicking triangles of one part joined over shared corners.
            var list = new List<FlickerPatch>();
            var taken = new bool[n];
            for (var start = 0; start < n; start++)
            {
                if (taken[start] || flicks[start] == 0) continue;
                var part = PoseTest.Segment(rig, carrier[start]);
                var patch = new FlickerPatch { Clip = clip.Name, Part = part };
                var queue = new Queue<int>([start]);
                taken[start] = true;
                while (queue.Count > 0)
                {
                    var t = queue.Dequeue();
                    patch.Tris.Add(t);
                    var (a, b, c) = tris[t];
                    foreach (var v in (int[])[a, b, c])
                        foreach (var u in trisOf[v])
                            if (!taken[u] && flicks[u] > 0 && PoseTest.Segment(rig, carrier[u]) == part) { taken[u] = true; queue.Enqueue(u); }
                }
                var lead = patch.Tris.MaxBy(t => swing[t]);
                patch.Swing = swing[lead];
                patch.Rate = patch.Tris.Max(t => rate[t]);
                patch.Frames = patch.Tris.Max(t => flicks[t]);
                patch.Where = $"{clip.Name}:{at[lead]}";
                patch.Bone = rig.Bones[carrier[lead]].Name;
                patch.Series = Enumerable.Range(0, frames).Select(f => dev[f][lead]).ToArray();
                patch.AreaCm2 = patch.Tris.Sum(t => area[t]) * scale * scale * 1e4f;
                var size = mesh.H * scale / FlickerLimits.Man;
                patch.Score = patch.AreaCm2 / (size * size) * (0.25f + 0.75f * patch.Frames / MathF.Max(1, frames - 1));
                patch.Level = patch.Score >= FlickerLimits.Fail ? "fail" : patch.Score >= FlickerLimits.Warn ? "warn" : "pass";
                patch.Vertices = patch.Tris.SelectMany(t => new[] { tris[t].A, tris[t].B, tris[t].C }).Distinct().Select(v => first[v]).Where(v => v >= 0).OrderBy(v => v).ToArray();
                list.Add(patch);
            }
            found[ci] = list;
        });
        report.Patches = found.SelectMany(l => l).OrderByDescending(p => p.Score).ToList();
        return report;
    }

    private static bool Unread(float dev) => float.IsNaN(dev) || dev >= FlickerLimits.Folded;

    private static float Angle(Vector3 a, Vector3 b) =>
        a == Vector3.Zero || b == Vector3.Zero ? 0 : MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI;

    public static string Table(FlickerReport report, int top = 12)
    {
        var sb = new StringBuilder($"flicker: {report.Tris} triangles over {report.Frames} frames; {report.Fails} fail, {report.Warns} warn\n");
        foreach (var p in report.Patches.Where(p => p.Level != "pass").Take(top))
            sb.AppendLine($"  {p.Level.ToUpperInvariant(),-4} {p.Where,-20} {p.Part,-14} {p.Tris.Count,3} tris {p.AreaCm2,6:0} cm2  {p.Frames,3} frames  swings {p.Swing,3:0} deg out and back against the faces round it, on {p.Bone} (up to {p.Rate:0} deg/s): smooth the weights of vertices {string.Join(" ", p.Vertices.Take(6))}{(p.Vertices.Length > 6 ? " ..." : "")} between their bones, or ease the pose there");
        return sb.ToString();
    }

    public static JsonObject Json(FlickerReport report, int top = 40) => new()
    {
        ["tris"] = report.Tris, ["frames"] = report.Frames, ["fails"] = report.Fails, ["warns"] = report.Warns,
        ["patches"] = new JsonArray(report.Patches.Take(top).Select(p => (JsonNode)new JsonObject
        {
            ["level"] = p.Level, ["where"] = p.Where, ["part"] = p.Part, ["bone"] = p.Bone, ["tris"] = p.Tris.Count, ["areaCm2"] = Math.Round(p.AreaCm2, 1),
            ["frames"] = p.Frames, ["swing"] = Math.Round(p.Swing, 1), ["rate"] = Math.Round(p.Rate), ["score"] = Math.Round(p.Score, 1),
            ["vertices"] = new JsonArray(p.Vertices.Select(v => (JsonNode)v).ToArray()),
            ["series"] = new JsonArray(p.Series.Select(v => (JsonNode?)(float.IsNaN(v) ? null : Math.Round(v, 1))).ToArray()),
        }).ToArray()),
    };
}
