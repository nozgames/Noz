//
//  The pose test: the rigged mesh put through a list of poses (rigs/poses.kdl, data), skinned as
//  the game skins it (each vertex its weighted bones' transforms, linear), and measured:
//
//    stretch / squash   each edge's length against its rest length: the worst, with its vertices
//                       and their bones, the 99th / 1st percentile, how many pass x1.5, x2, /1.5, /2;
//    volume             per body segment (the faces its bones hold most of), posed against rest;
//    penetration        vertices that, posed, lie inside another part of the surface (the first
//                       surface met going out along the vertex's normal is met from behind) and at rest
//                       did not (a ray inward from the vertex meets a surface from its outside),
//                       with the deepest and the pairs of segments;
//    score              100 less 25 per x1 the 99th percentile stretch is over x1.5, 25 per the
//                       1st percentile squash's share under 0.6, 50 per 1.0 of the worst
//                       segment's volume change over 10%, 200 per 1.0 share of penetrating vertices.
//                       The run's score is the mean over its poses, the hard cases (hard=#true:
//                       what no clip asks for, kept to see the limit) left out.
//
//  `compare` reads two runs' JSON and says what got better and worse.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class PoseDef
{
    public string Name = "";
    public bool Ground;
    public bool Hard;       // a case a clip does not ask for: measured and shown, not in the score
    public List<(string Kind, string Bone, Vector3 Axis, float Degrees)> Ops = [];
    // A pose taken from the running game (`move`): each bone's whole move from rest, in the
    // mesh's own space. With any, the pose is these and no step above is read.
    public Dictionary<string, Matrix4x4> Moves = new(StringComparer.Ordinal);
}

public static class PoseSet
{
    public static List<PoseDef> Load(string? path)
    {
        string text;
        if (path != null) text = File.ReadAllText(path);
        else
        {
            var assembly = typeof(PoseSet).Assembly;
            var resource = assembly.GetManifestResourceNames().First(n => n.EndsWith(".poses.kdl", StringComparison.Ordinal));
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            text = reader.ReadToEnd();
        }
        var poses = new List<PoseDef>();
        var document = KdlDocument.Parse(text, path ?? "poses.kdl");
        // `default` in a file of one's own: the built-in poses first, then the file's.
        if (path != null && document.NodesNamed("default").Any()) poses.AddRange(Load(null));
        foreach (var node in document.NodesNamed("pose"))
        {
            var pose = new PoseDef { Name = node.GetString(0), Ground = node.PropBool("ground", false), Hard = node.PropBool("hard", false) };
            foreach (var op in node.Children ?? [])
            {
                switch (op.Name)
                {
                    case "turn":
                        pose.Ops.Add(("turn", op.GetString(0), Vector3.Normalize(new Vector3(op.GetFloat(1), op.GetFloat(2), op.GetFloat(3))), op.GetFloat(4)));
                        break;
                    case "aim":
                        pose.Ops.Add(("aim", op.GetString(0), Vector3.Normalize(new Vector3(op.GetFloat(1), op.GetFloat(2), op.GetFloat(3))), 0));
                        break;
                    case "keep":
                        pose.Ops.Add(("keep", op.GetString(0), Vector3.UnitY, 0));
                        break;
                    case "curl":
                        pose.Ops.Add(("curl", op.GetString(0), Vector3.UnitY, op.GetFloat(1)));
                        break;
                    case "move":
                    {
                        var m = new float[16];
                        for (var k = 0; k < 16; k++) m[k] = op.GetFloat(1 + k);
                        pose.Moves[op.GetString(0)] = new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
                        break;
                    }
                    default:
                        throw op.Error($"pose {pose.Name}: {op.Name} (turn <Bone> <x> <y> <z> <degrees> | aim <Bone> <x> <y> <z> | keep <Bone> | curl <Bone> <degrees> | move <Bone> <16 numbers>)");
                }
            }
            poses.RemoveAll(p => p.Name == pose.Name);      // a file's pose replaces a built-in one of its name
            poses.Add(pose);
        }
        return poses;
    }
}

public sealed class Posed
{
    public Vector3[] P = [];
    public Vector3[] Heads = [], Tails = [];
    public Matrix4x4[] Move = [];           // each bone's rest -> posed, in model space
}

public sealed class PoseMetrics
{
    public float[] VertexRatio = [];
    public int Edges;
    public float StretchMax = 1, StretchP99 = 1, SquashMin = 1, SquashP01 = 1;
    public (int A, int B) StretchEdge, SquashEdge;
    public int Over15, Over2, Under15, Under2;
    public SortedDictionary<string, float> Volume = new(StringComparer.Ordinal);
    public float VolumeAll = 1;
    public int Penetrating;
    public float PenetrationDepth;
    public List<(string A, string B, int Count)> Pairs = [];
    public int DeepVertex = -1;             // the vertex deepest inside another part
    public List<JointRead> Joints = [];     // every joint the pose bends, read in its own zone (JointScan)
    public JointRead? WorstJoint;           // the one whose volume is farthest from rest
    public float Score;
}

public static class PoseTest
{
    public static Posed Apply(Rigged rig, PoseDef pose)
    {
        var count = rig.Bones.Count;
        if (pose.Moves.Count > 0)
        {
            // As the game drew it: a bone the capture lacks goes with its parent.
            var moves = new Matrix4x4[count];
            for (var b = 0; b < count; b++)
            {
                var above = rig.Bones[b].ParentIndex;
                moves[b] = pose.Moves.TryGetValue(rig.Short[b], out var m) ? m : above >= 0 ? moves[above] : Matrix4x4.Identity;
            }
            return Skin(rig, moves, pose.Ground);
        }
        var turned = new Quaternion[count];     // each bone's whole turn from rest, in model space
        var own = new Quaternion[count];
        for (var b = 0; b < count; b++)
        {
            var parent = rig.Bones[b].ParentIndex;
            var above = parent >= 0 ? turned[parent] : Quaternion.Identity;
            var q = Quaternion.Identity;
            var along = rig.Tail[b] - rig.Head[b];
            foreach (var op in pose.Ops)
            {
                var match = op.Bone.EndsWith('*') ? rig.Short[b].StartsWith(op.Bone[..^1], StringComparison.Ordinal) : rig.Short[b] == op.Bone;
                if (!match) continue;
                switch (op.Kind)
                {
                    case "turn":
                        q = Quaternion.CreateFromAxisAngle(op.Axis, op.Degrees * MathF.PI / 180) * q;
                        break;
                    case "aim" when along.Length() > 1e-6f:
                        // The smallest turn that points the bone along the given direction, whatever its parents did.
                        var now = Vector3.Normalize(Vector3.Transform(along, above * q));
                        q = Quaternion.Inverse(above) * RigSkeleton.Swing(now, op.Axis) * above * q;
                        break;
                    case "keep":
                        q = Quaternion.Inverse(above);     // as at rest in model space, whatever its parents did
                        break;
                    case "curl" when along.Length() > 1e-6f && CurlAxis(rig, b) is { } axis:
                        q = Quaternion.CreateFromAxisAngle(axis, op.Degrees * MathF.PI / 180) * q;
                        break;
                }
            }
            own[b] = Quaternion.Normalize(q);
            turned[b] = Quaternion.Normalize(above * own[b]);
        }
        return Apply(rig, b => own[b], pose.Ground);
    }

    // The axis a finger bone curls about, at rest: across the finger, signed so the fingertip
    // goes toward the palm (the side of the hand the thumb is on).
    private static Vector3? CurlAxis(Rigged rig, int bone)
    {
        var side = rig.Short[bone].StartsWith("Left", StringComparison.Ordinal) ? "Left" : "Right";
        int hand = rig.Find(side + "Hand"), index = rig.Find(side + "HandIndex1"), pinky = rig.Find(side + "HandPinky1"), thumb = rig.Find(side + "HandThumb3");
        if (hand < 0 || index < 0 || pinky < 0 || thumb < 0) return null;
        var palm = Vector3.Cross(rig.Head[index] - rig.Head[hand], rig.Head[pinky] - rig.Head[hand]);
        var along = Vector3.Normalize(rig.Tail[bone] - rig.Head[bone]);
        var axis = Vector3.Cross(along, palm);
        if (axis.Length() < 1e-9f) return null;
        axis = Vector3.Normalize(axis);
        var toward = Vector3.Cross(axis, along);       // where the tip goes for a positive turn
        var knuckles = (rig.Head[index] + rig.Head[pinky]) * 0.5f;
        return Vector3.Dot(toward, rig.Tail[thumb] - knuckles) >= 0 ? axis : -axis;
    }

    // Each bone turned by turn(bone) (model axes) about its own joint, its children following.
    public static Posed Apply(Rigged rig, Func<int, Quaternion> turn, bool ground)
    {
        var count = rig.Bones.Count;
        var move = new Matrix4x4[count];
        for (var b = 0; b < count; b++)
        {
            var parent = rig.Bones[b].ParentIndex;
            var own = Matrix4x4.CreateTranslation(-rig.Head[b]) * Matrix4x4.CreateFromQuaternion(turn(b)) * Matrix4x4.CreateTranslation(rig.Head[b]);
            move[b] = parent >= 0 ? own * move[parent] : own;
        }
        return Skin(rig, move, ground);
    }

    public static Posed Skin(Rigged rig, Matrix4x4[] move, bool ground)
    {
        var count = rig.Bones.Count;
        if (ground)
        {
            var drop = float.MaxValue;
            foreach (var foot in new[] { "LeftFoot", "RightFoot", "LeftToeBase", "RightToeBase" })
                if (rig.Find(foot) is var b and >= 0) drop = MathF.Min(drop, Vector3.Transform(rig.Head[b], move[b]).Y - rig.Head[b].Y);
            if (drop != float.MaxValue)
                for (var b = 0; b < count; b++) move[b] *= Matrix4x4.CreateTranslation(0, -drop, 0);
        }
        var posed = new Posed { Move = move, Heads = new Vector3[count], Tails = new Vector3[count], P = new Vector3[rig.Mesh.P.Length] };
        for (var b = 0; b < count; b++)
        {
            posed.Heads[b] = Vector3.Transform(rig.Head[b], move[b]);
            posed.Tails[b] = Vector3.Transform(rig.Tail[b], move[b]);
        }
        for (var v = 0; v < posed.P.Length; v++)
        {
            var p = Vector3.Zero;
            var total = 0f;
            foreach (var (bone, w) in rig.W[v])
            {
                p += Vector3.Transform(rig.Mesh.P[v], move[bone]) * w;
                total += w;
            }
            posed.P[v] = total > 0 ? p / total : rig.Mesh.P[v];
        }
        return posed;
    }

    public static string Segment(Rigged rig, int bone)
    {
        var name = rig.Short[bone];
        if (rig.Extra[bone]) return name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (name == "Hips" || name.StartsWith("Spine", StringComparison.Ordinal)) return "torso";
        if (name == "Neck" || name.StartsWith("Head", StringComparison.Ordinal)) return "head";
        var side = name.StartsWith("Left", StringComparison.Ordinal) ? "_l" : name.StartsWith("Right", StringComparison.Ordinal) ? "_r" : "";
        if (side.Length == 0) return name;
        var rest = name[(side == "_l" ? 4 : 5)..];
        return rest switch
        {
            "Shoulder" => "torso",
            "Arm" => "upperarm" + side,
            "ForeArm" => "forearm" + side,
            "UpLeg" => "thigh" + side,
            "Leg" => "calf" + side,
            _ => (rest.StartsWith("Hand", StringComparison.Ordinal) ? "hand" : "foot") + side,
        };
    }

    private static float Volume(RigMesh mesh, Vector3[] p, List<int> tris)
    {
        var centre = Vector3.Zero;
        foreach (var t in tris) centre += p[mesh.Tris[t].A] + p[mesh.Tris[t].B] + p[mesh.Tris[t].C];
        centre /= Math.Max(1, tris.Count * 3);
        double volume = 0;
        foreach (var t in tris)
        {
            var (a, b, c) = mesh.Tris[t];
            volume += Vector3.Dot(p[a] - centre, Vector3.Cross(p[b] - centre, p[c] - centre)) / 6.0;
        }
        return (float)volume;
    }

    // Vertices lying inside another part of the surface: per vertex, how deep (0 = not), and the
    // triangle it would leave through. A vertex is inside when the first surface met going out
    // along its own normal is met from behind; its depth is the shortest way out over the
    // directions around that normal.
    public static float[] InsideDepth(RigMesh mesh) => InsideDepth(mesh, out _);

    public static float[] InsideDepth(RigMesh mesh, out int[] through)
    {
        var depth = new float[mesh.P.Length];
        var exit = through = new int[mesh.P.Length];
        var far = 0.5f * mesh.H;
        mesh.Prepare();
        Parallel.For(0, depth.Length, v =>
        {
            exit[v] = -1;
            var n = mesh.Normal[v];
            if (n.LengthSquared() < 0.5f) return;
            var from = mesh.P[v] + n * 1e-4f * mesh.H;
            var (t, tri) = mesh.CastHit(from, n, far);
            if (tri < 0 || Vector3.Dot(mesh.TriNormal(tri), n) < 0.05f) return;
            var (a, b) = RigProbe.Basis(n);
            for (var k = 0; k < 8; k++)
            {
                var angle = k * MathF.PI / 4;
                var d = Vector3.Normalize(0.5f * n + 0.866f * (a * MathF.Cos(angle) + b * MathF.Sin(angle)));
                var (t2, tri2) = mesh.CastHit(from, d, t);
                if (tri2 >= 0 && t2 < t && Vector3.Dot(mesh.TriNormal(tri2), d) > 0.05f) (t, tri) = (t2, tri2);
            }
            depth[v] = t;
            exit[v] = tri;
        });
        return depth;
    }

    public static PoseMetrics Measure(Rigged rig, PoseDef pose, Posed posed, List<JointZone>? zones = null)
    {
        var mesh = rig.Mesh;
        var m = new PoseMetrics { VertexRatio = new float[mesh.P.Length] };
        Array.Fill(m.VertexRatio, 1f);
        var ratios = new List<float>();
        for (var a = 0; a < mesh.P.Length; a++)
            foreach (var b in mesh.Adj[a])
            {
                if (b <= a) continue;
                var rest = (mesh.P[a] - mesh.P[b]).Length();
                if (rest < 1e-6f) continue;
                var ratio = (posed.P[a] - posed.P[b]).Length() / rest;
                ratios.Add(ratio);
                if (ratio > m.StretchMax) { m.StretchMax = ratio; m.StretchEdge = (a, b); }
                if (ratio < m.SquashMin) { m.SquashMin = ratio; m.SquashEdge = (a, b); }
                if (ratio > 1.5f) m.Over15++;
                if (ratio > 2f) m.Over2++;
                if (ratio < 1 / 1.5f) m.Under15++;
                if (ratio < 0.5f) m.Under2++;
                var log = MathF.Abs(MathF.Log(MathF.Max(ratio, 1e-4f)));
                if (log > MathF.Abs(MathF.Log(MathF.Max(m.VertexRatio[a], 1e-4f)))) m.VertexRatio[a] = ratio;
                if (log > MathF.Abs(MathF.Log(MathF.Max(m.VertexRatio[b], 1e-4f)))) m.VertexRatio[b] = ratio;
            }
        ratios.Sort();
        m.Edges = ratios.Count;
        if (ratios.Count > 0)
        {
            m.StretchP99 = ratios[Math.Min(ratios.Count - 1, (int)(ratios.Count * 0.99f))];
            m.SquashP01 = ratios[(int)(ratios.Count * 0.01f)];
        }

        // ---- volume by segment ----
        var segments = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var all = new List<int>();
        var triSegment = new string[mesh.Tris.Length];
        var share = new Dictionary<int, float>();
        for (var t = 0; t < mesh.Tris.Length; t++)
        {
            share.Clear();
            var (a, b, c) = mesh.Tris[t];
            foreach (var v in new[] { a, b, c })
                foreach (var (bone, w) in rig.W[v]) share[bone] = share.GetValueOrDefault(bone) + w;
            triSegment[t] = share.Count > 0 ? Segment(rig, share.MaxBy(s => s.Value).Key) : "none";
            if (!segments.TryGetValue(triSegment[t], out var list)) segments[triSegment[t]] = list = [];
            list.Add(t);
            all.Add(t);
        }
        var thin = rig.Short.Where((_, b) => rig.Extra[b]).Select(s => s.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')).ToHashSet();
        foreach (var (name, tris) in segments)
        {
            if (thin.Contains(name)) continue;       // a thin part's volume says little
            var rest = Volume(mesh, mesh.P, tris);
            if (MathF.Abs(rest) > 1e-9f) m.Volume[name] = Volume(mesh, posed.P, tris) / rest;
        }
        var whole = Volume(mesh, mesh.P, all);
        m.VolumeAll = MathF.Abs(whole) > 1e-9f ? Volume(mesh, posed.P, all) / whole : 1;

        // ---- penetration ----
        var before = InsideDepth(mesh);
        var moved = mesh.Moved(posed.P);
        var after = InsideDepth(moved, out var through);
        var pairs = new Dictionary<(string, string), int>();
        for (var v = 0; v < after.Length; v++)
        {
            if (after[v] <= 0 || before[v] > 0) continue;
            m.Penetrating++;
            if (after[v] > m.PenetrationDepth) { m.PenetrationDepth = after[v]; m.DeepVertex = v; }
            var tri = through[v];
            var own = rig.Dominant(v) >= 0 ? Segment(rig, rig.Dominant(v)) : "none";
            var key = (own, tri >= 0 ? triSegment[tri] : "none");
            pairs[key] = pairs.GetValueOrDefault(key) + 1;
        }
        m.Pairs = pairs.OrderByDescending(p => p.Value).Take(6).Select(p => (p.Key.Item1, p.Key.Item2, p.Value)).ToList();

        // ---- the joints the pose bends, each by its own worst case ----
        foreach (var zone in zones ?? JointScan.Zones(rig))
        {
            var read = JointScan.Read(rig, zone, posed);
            if (read.Bend >= JointScan.MinBend) m.Joints.Add(read);
        }
        // The worst of the body's joints: a finger's or an ear's (a thin part holds little) is listed and not scored.
        m.WorstJoint = m.Joints.Where(j => !j.Zone.Minor).MaxBy(j => MathF.Abs(j.Volume));
        var worstVolume = m.WorstJoint is { } worst ? MathF.Abs(worst.Volume) : 0;
        var penalty = 25 * MathF.Max(0, m.StretchP99 - 1.5f) + 25 * MathF.Max(0, 0.6f - m.SquashP01) / 0.6f + 150 * MathF.Max(0, worstVolume - JointScan.VolumeFree)
                      + 200 * m.Penetrating / (float)Math.Max(1, mesh.P.Length);
        m.Score = MathF.Max(0, 100 - penalty);
        return m;
    }

    private static double R(double v, int decimals = 3) => Math.Round(v, decimals);

    private static JsonObject EdgeJson(Rigged rig, Posed posed, float ratio, (int A, int B) edge)
    {
        var at = (posed.P[edge.A] + posed.P[edge.B]) * 0.5f;
        var rest = (rig.Mesh.P[edge.A] + rig.Mesh.P[edge.B]) * 0.5f;
        var bones = new JsonArray();
        foreach (var v in new[] { edge.A, edge.B })
            bones.Add(string.Join(" ", rig.W[v].Select(w => $"{rig.Short[w.Bone]}:{w.W:0.##}")));
        return new JsonObject
        {
            ["ratio"] = R(ratio), ["vertices"] = new JsonArray(edge.A, edge.B), ["bones"] = bones,
            ["rest"] = new JsonArray(R(rest.X), R(rest.Y), R(rest.Z)), ["posed"] = new JsonArray(R(at.X), R(at.Y), R(at.Z)),
        };
    }

    public static JsonObject Run(Rigged rig, List<PoseDef> poses)
    {
        var list = new JsonArray();
        double total = 0;
        var zones = JointScan.Zones(rig);
        var overlayEdges = EditorStretch.Edges(rig.File);
        var weights = rig.File.Weights();
        foreach (var pose in poses)
        {
            var posed = Apply(rig, pose);
            var m = Measure(rig, pose, posed, zones);
            var volume = new JsonObject();
            foreach (var (name, ratio) in m.Volume) volume[name] = R(ratio);
            var joints = new JsonObject();
            foreach (var j in m.Joints)
                joints[j.Zone.Name] = new JsonObject
                {
                    ["bend"] = R(j.Bend, 0), ["volume"] = R(j.Volume), ["gain"] = R(j.Gain), ["loss"] = R(j.Loss), ["stretch"] = R(j.Stretch), ["squash"] = R(j.Squash),
                    ["crease"] = R(j.CreaseLength, 2),
                };
            list.Add(new JsonObject
            {
                ["name"] = pose.Name, ["score"] = R(m.Score, 1), ["hard"] = pose.Hard,
                ["stretch"] = new JsonObject { ["max"] = R(m.StretchMax), ["p99"] = R(m.StretchP99), ["over1.5"] = m.Over15, ["over2"] = m.Over2, ["worst"] = EdgeJson(rig, posed, m.StretchMax, m.StretchEdge) },
                ["squash"] = new JsonObject { ["min"] = R(m.SquashMin), ["p01"] = R(m.SquashP01), ["under0.67"] = m.Under15, ["under0.5"] = m.Under2, ["worst"] = EdgeJson(rig, posed, m.SquashMin, m.SquashEdge) },
                ["volume"] = volume, ["volumeAll"] = R(m.VolumeAll),
                // The editor's stretch overlay on this pose (its vertices and polygon edges, not the welded triangles above: EditorStretch.cs).
                ["overlay"] = EditorStretch.Count(rig, posed, overlayEdges, weights).Json(),
                ["joints"] = joints,
                ["jointWorst"] = m.WorstJoint is { } w ? new JsonObject { ["joint"] = w.Zone.Name, ["volume"] = R(w.Volume) } : null,
                ["penetration"] = new JsonObject
                {
                    ["vertices"] = m.Penetrating, ["share"] = R(m.Penetrating / (double)rig.Mesh.P.Length, 4), ["deepest"] = R(m.PenetrationDepth, 4),
                    ["pairs"] = new JsonArray(m.Pairs.Select(p => (JsonNode)new JsonObject { ["of"] = p.A, ["in"] = p.B, ["vertices"] = p.Count }).ToArray()),
                },
            });
            if (!pose.Hard) total += m.Score;
        }
        var counted = poses.Count(p => !p.Hard);
        return new JsonObject { ["mesh"] = rig.Path, ["edges"] = rig.Mesh.Adj.Sum(a => a.Count) / 2, ["score"] = R(counted > 0 ? total / counted : 100, 1), ["poses"] = list };
    }

    public static string Table(JsonObject run)
    {
        var sb = new StringBuilder();
        sb.Append($"pose test: score {run["score"]}\n");
        sb.Append($"{"pose",-15} {"score",6} {"stretch max",11} {"p99",6} {">x2",5} {"squash min",10} {"p01",6} {"<x0.5",6} {"worst joint's volume",26} {"inside",7} {"deepest",8} {"overlay sq/st",13}\n");
        foreach (var pose in run["poses"]!.AsArray())
        {
            var worst = pose!["jointWorst"];
            var overlay = pose["overlay"];
            sb.Append($"{pose["name"],-15} {pose["score"],6} {pose["stretch"]!["max"],11} {pose["stretch"]!["p99"],6} {pose["stretch"]!["over2"],5} {pose["squash"]!["min"],10} {pose["squash"]!["p01"],6} {pose["squash"]!["under0.5"],6} " +
                      $"{(worst != null ? $"{worst["joint"]} {worst["volume"]!.GetValue<double>():+0.00;-0.00}" : "-"),26} {pose["penetration"]!["vertices"],7} {pose["penetration"]!["deepest"],8} {(overlay != null ? $"{overlay["squashed"]}/{overlay["stretched"]}" : "-"),13}\n");
        }
        sb.Append($"  a joint's volume: the solid between the joint and the surface around it against rest (-0.61 = 61 % lost); past {JointScan.VolumeFree:0.##} either way it costs the pose's score\n");
        sb.Append($"  overlay sq/st: the vertices the editor's stretch overlay marks on that pose (weight paint, T), squashed under {EditorStretch.SquashMark} / stretched over {EditorStretch.StretchMark}, by its rule (the file's vertices and polygon edges)\n");
        var hard = run["poses"]!.AsArray().Where(p => p!["hard"]?.GetValue<bool>() == true).Select(p => p!["name"]!.GetValue<string>()).ToList();
        if (hard.Count > 0) sb.Append($"  hard cases, measured and not in the score: {string.Join(", ", hard)}\n");
        foreach (var pose in run["poses"]!.AsArray())
        {
            var s = pose!["stretch"]!["worst"]!;
            if (pose["stretch"]!["max"]!.GetValue<double>() > 1.5)
                sb.Append($"  {pose["name"]}: worst stretch x{s["ratio"]} at rest ({string.Join(" ", s["rest"]!.AsArray())}), vertices {string.Join("/", s["vertices"]!.AsArray())}: {string.Join(" | ", s["bones"]!.AsArray())}\n");
            var pairs = pose["penetration"]!["pairs"]!.AsArray();
            if (pairs.Count > 0) sb.Append($"  {pose["name"]}: inside: {string.Join(", ", pairs.Select(p => $"{p!["of"]} in {p["in"]} {p["vertices"]}"))}\n");
        }
        return sb.ToString();
    }

    // What changed between two runs, each line marked better, worse or same.
    public static string Compare(JsonNode a, JsonNode b)
    {
        var sb = new StringBuilder();
        static string Mark(double before, double after, bool lowerIsBetter, double tolerance)
        {
            if (Math.Abs(after - before) <= tolerance) return "same";
            return after < before == lowerIsBetter ? "better" : "worse";
        }
        void Line(string label, double before, double after, bool lowerIsBetter, double tolerance)
        {
            var mark = Mark(before, after, lowerIsBetter, tolerance);
            if (mark != "same") sb.Append($"  {label,-34} {before,8:0.###} -> {after,8:0.###}  {mark}\n");
        }
        double sa = a["score"]!.GetValue<double>(), sb2 = b["score"]!.GetValue<double>();
        sb.Append($"score {sa} -> {sb2}  {Mark(sa, sb2, false, 0.05)}\n");
        foreach (var poseB in b["poses"]!.AsArray())
        {
            var name = poseB!["name"]!.GetValue<string>();
            var poseA = a["poses"]!.AsArray().FirstOrDefault(p => p!["name"]!.GetValue<string>() == name);
            if (poseA == null) { sb.Append($"{name}: new\n"); continue; }
            var at = sb.Length;
            double V(JsonNode pose, params string[] path) => path.Aggregate(pose, (n, key) => n[key]!).GetValue<double>();
            Line("score", V(poseA, "score"), V(poseB, "score"), false, 0.05);
            Line("stretch max", V(poseA, "stretch", "max"), V(poseB, "stretch", "max"), true, 0.005);
            Line("stretch p99", V(poseA, "stretch", "p99"), V(poseB, "stretch", "p99"), true, 0.005);
            Line("edges over x2", V(poseA, "stretch", "over2"), V(poseB, "stretch", "over2"), true, 0);
            Line("squash min", V(poseA, "squash", "min"), V(poseB, "squash", "min"), false, 0.005);
            Line("squash p01", V(poseA, "squash", "p01"), V(poseB, "squash", "p01"), false, 0.005);
            Line("edges under x0.5", V(poseA, "squash", "under0.5"), V(poseB, "squash", "under0.5"), true, 0);
            Line("vertices inside another part", V(poseA, "penetration", "vertices"), V(poseB, "penetration", "vertices"), true, 0);
            if (poseA["joints"] is JsonObject jointsA && poseB["joints"] is JsonObject jointsB)
            {
                // Each joint in its own zone: its volume, and its longest and shortest edge.
                foreach (var (joint, value) in jointsB)
                {
                    if (jointsA[joint] is not { } old) continue;
                    Line($"{joint} volume (off rest)", Math.Abs(V(old, "volume")), Math.Abs(V(value!, "volume")), true, 0.02);
                    Line($"{joint} stretch", V(old, "stretch"), V(value!, "stretch"), true, 0.05);
                    Line($"{joint} squash", V(old, "squash"), V(value!, "squash"), false, 0.05);
                }
            }
            else
                foreach (var (segment, value) in poseB["volume"]!.AsObject())
                {
                    if (poseA["volume"]![segment] is not { } old) continue;
                    Line($"volume {segment} (off 1)", Math.Abs(old.GetValue<double>() - 1), Math.Abs(value!.GetValue<double>() - 1), true, 0.01);
                }
            if (sb.Length > at) sb.Insert(at, name + ":\n");
        }
        return sb.ToString();
    }
}

// The sheets a person or an agent looks at.
public static class RigSheets
{
    public static readonly string[] ShoulderPoses = ["t_pose", "arms_forward", "arms_overhead", "overhead_hard"];
    public static readonly string[] ShoulderViews = ["shoulder_l", "shoulder_l_back", "shoulder_l_side", "shoulder_l_top"];

    // The left shoulder from four sides, at rest and in each pose that raises the arm; with
    // `against`, that rig's row over this one's, pose by pose (labels: its name, then this one's).
    public static Canvas Shoulders(Rigged rig, List<PoseDef> poses, Rigged? against, string[] labels)
    {
        var tiles = new List<Canvas>();
        var rows = new List<PoseDef?> { null };
        rows.AddRange(ShoulderPoses.Select(n => poses.Find(p => p.Name == n)).Where(p => p != null));
        foreach (var pose in rows)
        {
            // Both rows from the same place: where this rig's shoulder is in the pose.
            var own = pose != null ? PoseTest.Apply(rig, pose) : null;
            foreach (var (which, label) in against != null ? new[] { (against, labels[0]), (rig, labels[1]) } : [(rig, "")])
            {
                var posed = pose != null ? PoseTest.Apply(which, pose) : null;
                foreach (var view in ShoulderViews)
                {
                    var o = new ShotOptions
                    {
                        Width = 400, Height = 400, Positions = posed?.P, Heads = posed?.Heads, Tails = posed?.Tails, Bones = false,
                        Caption = $"{(label.Length > 0 ? label + ": " : "")}{pose?.Name ?? "rest"} {view["shoulder_l".Length..].TrimStart('_') switch { "" => "front", var v => v }}",
                    };
                    tiles.Add(RigRender.Shot(which, RigRender.NamedView(rig, view, own?.Heads, own?.Tails), o));
                }
            }
        }
        var name = System.IO.Path.GetFileNameWithoutExtension(rig.Path);
        return RigRender.Sheet($"{name}: the left shoulder at rest and with the arm raised, from the front, the back, the side and above" + (against != null ? $" ({labels[0]} over {labels[1]})" : ""), tiles, ShoulderViews.Length);
    }

    // A clip's frames from one named view, the view following the posed joints.
    public static Canvas Clip(Rigged rig, ClipPlayback play, string view, int count, int first, int last)
    {
        first = Math.Clamp(first, 0, play.Frames - 1);
        last = Math.Clamp(last, first, play.Frames - 1);
        count = Math.Clamp(count, 1, last - first + 1);
        var tiles = new List<Canvas>();
        var close = !RigRender.BodyViews.Contains(view);
        foreach (var f in Enumerable.Range(0, count).Select(k => count == 1 ? first : first + (int)Math.Round(k * (last - first) / (double)(count - 1))).Distinct())
        {
            var posed = play.Skin(f);
            var o = new ShotOptions { Width = close ? 400 : 340, Height = close ? 400 : 440, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Bones = false, Wire = close, Caption = $"frame {f}" };
            tiles.Add(RigRender.Shot(rig, RigRender.NamedView(rig, view, o.Heads, o.Tails), o));
        }
        return RigRender.Sheet($"{System.IO.Path.GetFileNameWithoutExtension(rig.Path)}: {System.IO.Path.GetFileNameWithoutExtension(play.Path)}, {view}", tiles, Math.Min(tiles.Count, 8));
    }

    public static Canvas Make(Rigged rig, string kind, List<PoseDef> poses)
    {
        var tiles = new List<Canvas>();
        var name = System.IO.Path.GetFileNameWithoutExtension(rig.Path);
        if (kind == "shoulders") return Shoulders(rig, poses, null, []);
        Canvas Tile(string view, ShotOptions o)
        {
            o.Caption = o.Caption.Length > 0 ? o.Caption : view;
            return RigRender.Shot(rig, RigRender.NamedView(rig, view, o.Heads, o.Tails), o);
        }
        void TryTile(string view, Func<ShotOptions> o)
        {
            try { tiles.Add(Tile(view, o())); }
            catch (ArgumentException) { }
        }
        switch (kind)
        {
            case "rest":
                foreach (var view in new[] { "front", "left", "back" }) tiles.Add(Tile(view, new ShotOptions { Width = 760, Height = 900, Labels = "main" }));
                return RigRender.Sheet($"{name}: rest pose, bones through the surface (white: moves vertices, blue: leaf, orange: extra)", tiles, 3);
            case "weights":
                foreach (var view in new[] { "front", "back" }) tiles.Add(Tile(view, new ShotOptions { Width = 620, Height = 620, Mode = "weights", Bones = false, Wire = true }));
                foreach (var view in new[] { "hand_l", "armpit_l", "crotch", "ear_l", "hand_r", "armpit_l_back", "crotch_back", "ear_l_back" })
                    TryTile(view, () => new ShotOptions { Width = 620, Height = 620, Mode = "weights", Wire = true, Labels = "all" });
                return RigRender.Sheet($"{name}: weights (each vertex its bones' colours mixed by weight)", tiles, 4);
            case "closeups":
                foreach (var view in RigRender.CloseUps) TryTile(view, () => new ShotOptions { Width = 560, Height = 560, Wire = true, Labels = "all" });
                return RigRender.Sheet($"{name}: close-ups placed from the joints", tiles, 5);
            case "pose":
            case "stretch":
                foreach (var view in new[] { "front", "threequarter" })
                    foreach (var pose in poses)
                    {
                        var posed = PoseTest.Apply(rig, pose);
                        var o = new ShotOptions { Width = 430, Height = 560, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Caption = pose.Hard ? pose.Name + " (hard case)" : pose.Name };
                        if (kind == "stretch")
                        {
                            var m = PoseTest.Measure(rig, pose, posed);
                            o.Mode = "stretch";
                            o.Scalar = m.VertexRatio;
                            o.Bones = false;
                            o.Caption = $"{pose.Name}{(pose.Hard ? " (hard case)" : "")} max x{m.StretchMax:0.00} min x{m.SquashMin:0.00}";
                        }
                        tiles.Add(Tile(view, o));
                    }
                return RigRender.Sheet(kind == "pose" ? $"{name}: pose test, front and three-quarter" : $"{name}: edge stretch (red) and squash (blue) against rest", tiles, poses.Count);
            default:
                throw new ArgumentException($"--kind {kind}: rest | pose | weights | closeups | stretch | shoulders");
        }
    }
}
