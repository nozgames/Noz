//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two skinned meshes compared by what a game sees (e.g. a rigged .mesh against a copy of it
//  re-converted or edited): joints and parents by name,
//  rest local poses, weights and rest positions of matching vertices, bounds, texture, and per
//  clip its frames, duration, markers, root speed and, every frame, the skinned vertices and
//  joint heads. Vertices are matched by rest position (within MatchDistance) and, among those
//  there, the closest weights: the two may split vertices differently (UV seams, normals).
//
//  Editor verb (scripts, agents): `skinnedcompare <srcA> <srcB> [report.json]` exports both
//  sources (a name or a path ending) to temporary files with their .meta, reads them back and
//  logs the numbers; the step fails when a tolerance does.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Editor.Graphics3D;

public sealed record SkinnedCompareTolerances
{
    public float RestTranslation { get; init; } = 0.0002f;    // m
    public float RestRotation { get; init; } = 1e-4f;         // quaternion component
    public float RestScale { get; init; } = 1e-4f;
    public float Weight { get; init; } = 0.002f;
    public float Bounds { get; init; } = 0.001f;              // m
    public float Vertex { get; init; } = 0.001f;              // m, skinned, every frame
    public float JointHead { get; init; } = 0.0006f;          // m, every frame
    public float MatchDistance { get; init; } = 0.00015f;     // m, rest positions taken as one vertex
    public float Time { get; init; } = 1e-4f;                 // s (duration, markers)
    public float RootSpeed { get; init; } = 1e-4f;            // m/s
}

public sealed class SkinnedCompareClip
{
    public string Name { get; init; } = "";
    public int FramesA { get; init; }
    public int FramesB { get; init; }
    public float DurationA { get; init; }
    public float DurationB { get; init; }
    public float RootSpeedA { get; init; }
    public float RootSpeedB { get; init; }
    public string MarkersA { get; init; } = "";
    public string MarkersB { get; init; } = "";
    public float MaxVertexError { get; set; }
    public int MaxVertexFrame { get; set; }
    public float MaxJointHeadError { get; set; }
    public string MaxJointHeadJoint { get; set; } = "";
}

public sealed class SkinnedCompareReport
{
    public int JointsA { get; set; }
    public int JointsB { get; set; }
    public int VerticesA { get; set; }
    public int VerticesB { get; set; }
    public int UnmatchedA { get; set; }
    public int UnmatchedB { get; set; }
    public float MaxRestTranslation { get; set; }
    public string MaxRestTranslationJoint { get; set; } = "";
    public float MaxRestRotation { get; set; }
    public string MaxRestRotationJoint { get; set; } = "";
    public float MaxRestScale { get; set; }
    public float MaxWeight { get; set; }
    public float MaxMatchDistance { get; set; }
    public float MaxBounds { get; set; }
    public string TextureA { get; set; } = "";
    public string TextureB { get; set; } = "";
    public List<SkinnedCompareClip> Clips { get; } = [];
    public List<string> Failures { get; } = [];
    public bool Passed => Failures.Count == 0;

    public string Summary()
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine(Inv($"joints {JointsA} / {JointsB}; vertices {VerticesA} / {VerticesB} (unmatched {UnmatchedA} / {UnmatchedB}, match within {MaxMatchDistance * 1000:0.###} mm)"));
        text.AppendLine(Inv($"rest: translation {MaxRestTranslation * 1000:0.####} mm ({MaxRestTranslationJoint}), rotation {MaxRestRotation:0.######} ({MaxRestRotationJoint}), scale {MaxRestScale:0.######}; weights {MaxWeight:0.####}; bounds {MaxBounds * 1000:0.###} mm; texture {TextureA} / {TextureB}"));
        foreach (var c in Clips)
            text.AppendLine(Inv($"clip {c.Name}: frames {c.FramesA} / {c.FramesB}, duration {c.DurationA:0.####} / {c.DurationB:0.####} s, root speed {c.RootSpeedA:0.####} / {c.RootSpeedB:0.####}, markers [{c.MarkersA}] / [{c.MarkersB}]; vertices {c.MaxVertexError * 1000:0.###} mm (frame {c.MaxVertexFrame}), joint heads {c.MaxJointHeadError * 1000:0.###} mm ({c.MaxJointHeadJoint})"));
        text.Append(Passed ? "PASS" : "FAIL: " + string.Join("; ", Failures));
        return text.ToString();
    }

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

public static class SkinnedCompare
{
    public static SkinnedCompareReport Compare(SkinnedMesh a, SkinnedMesh b, SkinnedCompareTolerances? tolerances = null)
    {
        var tol = tolerances ?? new SkinnedCompareTolerances();
        var report = new SkinnedCompareReport
        {
            JointsA = a.JointCount, JointsB = b.JointCount,
            VerticesA = a.Vertices.Length, VerticesB = b.Vertices.Length,
            TextureA = a.Texture, TextureB = b.Texture,
        };
        var fail = report.Failures;

        // Joints by name (A's order), and their parents.
        var toB = new int[a.JointCount];
        for (var j = 0; j < a.JointCount; j++)
        {
            toB[j] = b.FindJoint(a.JointNames[j]);
            if (toB[j] < 0) fail.Add($"joint {a.JointNames[j]} is only in A");
        }
        foreach (var name in b.JointNames)
            if (a.FindJoint(name) < 0) fail.Add($"joint {name} is only in B");
        for (var j = 0; j < a.JointCount; j++)
        {
            if (toB[j] < 0) continue;
            var parentA = a.Parents[j] < 0 ? "" : a.JointNames[a.Parents[j]];
            var parentB = b.Parents[toB[j]] < 0 ? "" : b.JointNames[b.Parents[toB[j]]];
            if (parentA != parentB) fail.Add($"joint {a.JointNames[j]}: parent {parentA} / {parentB}");

            var ra = a.RestPose[j];
            var rb = b.RestPose[toB[j]];
            var dt = Vector3.Distance(ra.Translation, rb.Translation);
            if (dt > report.MaxRestTranslation) { report.MaxRestTranslation = dt; report.MaxRestTranslationJoint = a.JointNames[j]; }
            var qb = Quaternion.Dot(ra.Rotation, rb.Rotation) < 0 ? -rb.Rotation : rb.Rotation;
            var dq = MathF.Max(MathF.Max(MathF.Abs(ra.Rotation.X - qb.X), MathF.Abs(ra.Rotation.Y - qb.Y)),
                MathF.Max(MathF.Abs(ra.Rotation.Z - qb.Z), MathF.Abs(ra.Rotation.W - qb.W)));
            if (dq > report.MaxRestRotation) { report.MaxRestRotation = dq; report.MaxRestRotationJoint = a.JointNames[j]; }
            report.MaxRestScale = MathF.Max(report.MaxRestScale, MaxAbs(ra.Scale - rb.Scale));
        }
        if (fail.Count > 0) return report;      // the rest needs the same skeleton
        if (report.MaxRestTranslation > tol.RestTranslation) fail.Add($"rest translation {report.MaxRestTranslation * 1000:0.####} mm ({report.MaxRestTranslationJoint})");
        if (report.MaxRestRotation > tol.RestRotation) fail.Add($"rest rotation {report.MaxRestRotation:0.######} ({report.MaxRestRotationJoint})");
        if (report.MaxRestScale > tol.RestScale) fail.Add($"rest scale {report.MaxRestScale:0.######}");

        // Rest positions and vertex matches.
        var restA = Skin(a, a.RestPose);
        var restB = Skin(b, b.RestPose);
        var grid = new Dictionary<(int, int, int), List<int>>();
        var cell = MathF.Max(tol.MatchDistance * 4, 1e-4f);
        for (var i = 0; i < restA.Length; i++)
        {
            var key = Cell(restA[i], cell);
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = [];
            list.Add(i);
        }
        var pairs = new List<(int A, int B)>();
        var matchedA = new bool[restA.Length];
        for (var i = 0; i < restB.Length; i++)
        {
            var (cx, cy, cz) = Cell(restB[i], cell);
            var best = -1;
            var bestWeight = float.MaxValue;
            var bestDistance = 0f;
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
                        foreach (var ia in list)
                        {
                            var distance = Vector3.Distance(restA[ia], restB[i]);
                            if (distance > tol.MatchDistance) continue;
                            matchedA[ia] = true;
                            var weight = WeightDifference(a, a.Vertices[ia], b, b.Vertices[i]);
                            if (weight < bestWeight) { best = ia; bestWeight = weight; bestDistance = distance; }
                        }
                    }
            if (best < 0) { report.UnmatchedB++; continue; }
            pairs.Add((best, i));
            report.MaxWeight = MathF.Max(report.MaxWeight, bestWeight);
            report.MaxMatchDistance = MathF.Max(report.MaxMatchDistance, bestDistance);
        }
        report.UnmatchedA = matchedA.Count(m => !m);
        if (report.UnmatchedA > 0 || report.UnmatchedB > 0) fail.Add($"unmatched vertices {report.UnmatchedA} / {report.UnmatchedB}");
        if (report.MaxWeight > tol.Weight) fail.Add($"weights differ by {report.MaxWeight:0.####}");
        report.MaxBounds = MathF.Max(MaxAbs(a.BoundsMin - b.BoundsMin), MaxAbs(a.BoundsMax - b.BoundsMax));
        if (report.MaxBounds > tol.Bounds) fail.Add($"bounds differ by {report.MaxBounds * 1000:0.###} mm");
        if (a.Texture != b.Texture) fail.Add($"texture {a.Texture} / {b.Texture}");

        // Clips.
        foreach (var clipA in a.Clips)
        {
            var clipB = b.FindClip(clipA.Name);
            if (clipB == null) { fail.Add($"clip {clipA.Name} is only in A"); continue; }
            var clip = new SkinnedCompareClip
            {
                Name = clipA.Name,
                FramesA = clipA.FrameCount, FramesB = clipB.FrameCount,
                DurationA = clipA.Duration, DurationB = clipB.Duration,
                RootSpeedA = clipA.RootSpeed, RootSpeedB = clipB.RootSpeed,
                MarkersA = Markers(clipA), MarkersB = Markers(clipB),
            };
            report.Clips.Add(clip);
            if (clipA.FrameCount != clipB.FrameCount) fail.Add($"clip {clipA.Name}: {clipA.FrameCount} / {clipB.FrameCount} frames");
            if (MathF.Abs(clipA.Duration - clipB.Duration) > tol.Time) fail.Add($"clip {clipA.Name}: duration {clipA.Duration} / {clipB.Duration}");
            if (MathF.Abs(clipA.RootSpeed - clipB.RootSpeed) > tol.RootSpeed) fail.Add($"clip {clipA.Name}: root speed {clipA.RootSpeed} / {clipB.RootSpeed}");
            if (clipA.Markers.Length != clipB.Markers.Length ||
                clipA.Markers.Where((m, k) => m.Name != clipB.Markers[k].Name || MathF.Abs(m.Time - clipB.Markers[k].Time) > tol.Time).Any())
                fail.Add($"clip {clipA.Name}: markers [{clip.MarkersA}] / [{clip.MarkersB}]");

            var frames = Math.Min(clipA.FrameCount, clipB.FrameCount);
            var worldA = new Matrix4x4[a.JointCount];
            var worldB = new Matrix4x4[b.JointCount];
            var skinA = new Matrix4x4[a.JointCount];
            var skinB = new Matrix4x4[b.JointCount];
            for (var f = 0; f < frames; f++)
            {
                a.ComputeSkin(clipA.GetFrame(f), worldA, skinA);
                b.ComputeSkin(clipB.GetFrame(f), worldB, skinB);
                for (var j = 0; j < a.JointCount; j++)
                {
                    var d = Vector3.Distance(worldA[j].Translation, worldB[toB[j]].Translation);
                    if (d > clip.MaxJointHeadError) { clip.MaxJointHeadError = d; clip.MaxJointHeadJoint = a.JointNames[j]; }
                }
                foreach (var (ia, ib) in pairs)
                {
                    var d = Vector3.Distance(SkinnedMesh.SkinPosition(a.Vertices[ia], skinA), SkinnedMesh.SkinPosition(b.Vertices[ib], skinB));
                    if (d > clip.MaxVertexError) { clip.MaxVertexError = d; clip.MaxVertexFrame = f; }
                }
            }
            if (clip.MaxVertexError > tol.Vertex) fail.Add($"clip {clip.Name}: vertices {clip.MaxVertexError * 1000:0.###} mm off (frame {clip.MaxVertexFrame})");
            if (clip.MaxJointHeadError > tol.JointHead) fail.Add($"clip {clip.Name}: joint heads {clip.MaxJointHeadError * 1000:0.###} mm off ({clip.MaxJointHeadJoint})");
        }
        foreach (var clipB in b.Clips)
            if (a.FindClip(clipB.Name) == null) fail.Add($"clip {clipB.Name} is only in B");
        return report;
    }

    private static Vector3[] Skin(SkinnedMesh mesh, ReadOnlySpan<JointPose> pose)
    {
        var world = new Matrix4x4[mesh.JointCount];
        var skin = new Matrix4x4[mesh.JointCount];
        mesh.ComputeSkin(pose, world, skin);
        var result = new Vector3[mesh.Vertices.Length];
        for (var i = 0; i < result.Length; i++) result[i] = SkinnedMesh.SkinPosition(mesh.Vertices[i], skin);
        return result;
    }

    private static (int, int, int) Cell(Vector3 p, float size) =>
        ((int)MathF.Floor(p.X / size), (int)MathF.Floor(p.Y / size), (int)MathF.Floor(p.Z / size));

    private static float MaxAbs(Vector3 v) => MathF.Max(MathF.Abs(v.X), MathF.Max(MathF.Abs(v.Y), MathF.Abs(v.Z)));

    // The largest difference of a joint's weight (by name) between two vertices.
    private static float WeightDifference(SkinnedMesh a, in SkinnedVertex3D va, SkinnedMesh b, in SkinnedVertex3D vb)
    {
        var names = new Dictionary<string, float>(8, StringComparer.Ordinal);
        for (var k = 0; k < 4; k++)
        {
            if (va.Weights[k] > 0) names[a.JointNames[va.GetJoint(k)]] = names.GetValueOrDefault(a.JointNames[va.GetJoint(k)]) + va.Weights[k];
            if (vb.Weights[k] > 0) names[b.JointNames[vb.GetJoint(k)]] = names.GetValueOrDefault(b.JointNames[vb.GetJoint(k)]) - vb.Weights[k];
        }
        var worst = 0f;
        foreach (var value in names.Values) worst = MathF.Max(worst, MathF.Abs(value));
        return worst;
    }

    private static string Markers(AnimationClip3D clip) =>
        string.Join(", ", clip.Markers.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.Name} {m.Time:0.####}")));

    // ---------------------------------------------------------------- script verb

    public static void RegisterVerb() => EditorAutomation.RegisterVerb("skinnedcompare", RunVerb);

    private static string? RunVerb(string[] args)
    {
        if (args.Length < 3) return "skinnedcompare <srcA> <srcB> [report.json]";
        var docA = Find(args[1]);
        var docB = Find(args[2]);
        if (docA == null) return $"skinnedcompare: no skinned mesh source {args[1]}";
        if (docB == null) return $"skinnedcompare: no skinned mesh source {args[2]}";
        var folder = Path.Combine(Path.GetTempPath(), "noz_skinnedcompare");
        Directory.CreateDirectory(folder);
        SkinnedMesh a, b;
        try
        {
            a = ExportAndRead(docA, Path.Combine(folder, "a_" + docA.Name));
            b = ExportAndRead(docB, Path.Combine(folder, "b_" + docB.Name));
        }
        catch (Exception e)
        {
            return $"skinnedcompare: {e.Message}";
        }
        var report = Compare(a, b);
        foreach (var line in report.Summary().Split('\n'))
            Log.Info($"skinnedcompare {docA.Name} / {docB.Name}: {line.TrimEnd()}");
        if (args.Length >= 4)
        {
            var path = Path.IsPathRooted(args[3]) ? args[3] : Path.Combine(Project.Path, args[3]);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            // Built as nodes: JsonSerializer's reflection is off in the editor (PublishAot), so an
            // anonymous object can't be serialized. The same keys as before.
            var json = new JsonObject
            {
                ["a"] = docA.Path, ["b"] = docB.Path, ["passed"] = report.Passed, ["failures"] = new JsonArray([.. report.Failures.Select(f => (JsonNode)f)]),
                ["JointsA"] = report.JointsA, ["JointsB"] = report.JointsB, ["VerticesA"] = report.VerticesA, ["VerticesB"] = report.VerticesB,
                ["UnmatchedA"] = report.UnmatchedA, ["UnmatchedB"] = report.UnmatchedB,
                ["restTranslationMm"] = report.MaxRestTranslation * 1000, ["MaxRestTranslationJoint"] = report.MaxRestTranslationJoint,
                ["restRotation"] = report.MaxRestRotation, ["MaxRestRotationJoint"] = report.MaxRestRotationJoint, ["restScale"] = report.MaxRestScale,
                ["weight"] = report.MaxWeight, ["matchDistanceMm"] = report.MaxMatchDistance * 1000, ["boundsMm"] = report.MaxBounds * 1000,
                ["TextureA"] = report.TextureA, ["TextureB"] = report.TextureB,
                ["clips"] = new JsonArray([.. report.Clips.Select(c => (JsonNode)new JsonObject
                {
                    ["Name"] = c.Name, ["FramesA"] = c.FramesA, ["FramesB"] = c.FramesB, ["DurationA"] = c.DurationA, ["DurationB"] = c.DurationB,
                    ["RootSpeedA"] = c.RootSpeedA, ["RootSpeedB"] = c.RootSpeedB, ["MarkersA"] = c.MarkersA, ["MarkersB"] = c.MarkersB,
                    ["vertexMm"] = c.MaxVertexError * 1000, ["MaxVertexFrame"] = c.MaxVertexFrame, ["jointHeadMm"] = c.MaxJointHeadError * 1000, ["MaxJointHeadJoint"] = c.MaxJointHeadJoint,
                })]),
            };
            File.WriteAllText(path, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        return report.Passed ? null : "skinnedcompare: " + string.Join("; ", report.Failures);
    }

    private static Document? Find(string source)
    {
        var wanted = source.Replace('\\', '/');
        foreach (var document in Project.Documents)
        {
            if (document is not SkinnedMeshDocument) continue;
            if (document.Path.EndsWith(wanted, StringComparison.OrdinalIgnoreCase) &&
                (document.Path.Length == wanted.Length || document.Path[^(wanted.Length + 1)] == '/'))
                return document;
        }
        foreach (var document in Project.Documents)
            if (document is SkinnedMeshDocument && document.Name == source)
                return document;
        return null;
    }

    private static SkinnedMesh ExportAndRead(Document document, string path)
    {
        document.Export(path, PropertySet.LoadFile(document.Path + ".meta") ?? new PropertySet());
        using var stream = File.OpenRead(path);
        return SkinnedMesh.Read(stream, document.Name);
    }
}
