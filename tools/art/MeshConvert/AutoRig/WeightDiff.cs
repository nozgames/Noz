//
//  Two sets of weights on the same mesh and bones, compared (`rig weight <mesh> diff`): per
//  vertex the share of its weight that sits on other bones (half the sum of the differences),
//  per bone the mean and the worst difference over the vertices either set gives it, and where.
//  It is the check of a weight copy that needs no judge: copy onto a character that has weights
//  of its own and see how far the copy is from them, beside how far the solver's are.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public sealed class BoneDiff
{
    public string Name = "";
    public int Vertices;                    // either set gives the bone 0.02 or more
    public float Mean, Max;
    public Vector3 At;                      // where the worst is
    public float A, B;                      // the two weights there
}

public sealed class WeightDiff
{
    public int Vertices, Compared;
    public float Mean, P95, Max;
    public int Over25;
    public float SameStrongest;             // share of the compared vertices whose strongest bone is the same
    public float[] PerVertex = [];          // NaN: not compared
    public List<BoneDiff> Bones = [];

    // a, b: a vertex's weights over the same bones (null: leave the vertex out).
    public static WeightDiff Compare(RigMesh mesh, string[] names, Func<int, float[]?> a, Func<int, float[]?> b)
    {
        var n = mesh.P.Length;
        var diff = new WeightDiff { Vertices = n, PerVertex = new float[n] };
        var bones = names.Select(name => new BoneDiff { Name = name }).ToArray();
        var sums = new double[names.Length];
        var all = new List<float>();
        var same = 0;
        for (var v = 0; v < n; v++)
        {
            diff.PerVertex[v] = float.NaN;
            float[]? wa = a(v), wb = b(v);
            if (wa == null || wb == null) continue;
            var d = 0f;
            int topA = 0, topB = 0;
            for (var k = 0; k < names.Length; k++)
            {
                var delta = MathF.Abs(wa[k] - wb[k]);
                d += delta;
                if (wa[k] > wa[topA]) topA = k;
                if (wb[k] > wb[topB]) topB = k;
                if (wa[k] < 0.02f && wb[k] < 0.02f) continue;
                bones[k].Vertices++;
                sums[k] += delta;
                if (delta > bones[k].Max) { bones[k].Max = delta; bones[k].At = mesh.P[v]; bones[k].A = wa[k]; bones[k].B = wb[k]; }
            }
            d *= 0.5f;
            diff.PerVertex[v] = d;
            all.Add(d);
            if (topA == topB) same++;
            if (d > 0.25f) diff.Over25++;
        }
        diff.Compared = all.Count;
        if (all.Count == 0) return diff;
        all.Sort();
        diff.Mean = all.Average();
        diff.P95 = all[Math.Min(all.Count - 1, (int)(all.Count * 0.95f))];
        diff.Max = all[^1];
        diff.SameStrongest = same / (float)all.Count;
        for (var k = 0; k < names.Length; k++)
        {
            if (bones[k].Vertices == 0) continue;
            bones[k].Mean = (float)(sums[k] / bones[k].Vertices);
            diff.Bones.Add(bones[k]);
        }
        return diff;
    }

    public string Line(string what) =>
        $"{what}: {Compared} of {Vertices} vertices compared; weight on other bones: mean {Mean:0.000}, 95 % under {P95:0.000}, worst {Max:0.000}, {Over25} vertices over 0.25; same strongest bone on {SameStrongest * 100:0.0} %";

    // One table of the bones, a column pair per diff (the same bones in each).
    public static string Table(IReadOnlyList<(string Label, WeightDiff Diff)> columns)
    {
        var sb = new StringBuilder();
        sb.Append($"{"bone",-20} {"vertices",8}");
        foreach (var (label, _) in columns) sb.Append($" {label + " mean",14} {"worst",6}");
        sb.Append("  worst at (first column), its two weights\n");
        var names = columns.SelectMany(c => c.Diff.Bones.Select(x => x.Name)).Distinct().ToList();
        foreach (var name in names)
        {
            var first = columns[0].Diff.Bones.Find(x => x.Name == name);
            sb.Append($"{name,-20} {first?.Vertices ?? columns.Max(c => c.Diff.Bones.Find(x => x.Name == name)?.Vertices ?? 0),8}");
            foreach (var (_, diff) in columns)
            {
                var bone = diff.Bones.Find(x => x.Name == name);
                sb.Append(bone != null ? $" {bone.Mean,14:0.000} {bone.Max,6:0.00}" : $" {"-",14} {"-",6}");
            }
            if (first != null) sb.Append($"  ({first.At.X:0.###} {first.At.Y:0.###} {first.At.Z:0.###}) {first.A:0.00} / {first.B:0.00}");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public JsonObject Json()
    {
        var bones = new JsonArray();
        foreach (var b in Bones)
            bones.Add(new JsonObject
            {
                ["bone"] = b.Name, ["vertices"] = b.Vertices, ["mean"] = Math.Round(b.Mean, 4), ["worst"] = Math.Round(b.Max, 3),
                ["at"] = new JsonArray(Math.Round(b.At.X, 4), Math.Round(b.At.Y, 4), Math.Round(b.At.Z, 4)), ["a"] = Math.Round(b.A, 3), ["b"] = Math.Round(b.B, 3),
            });
        return new JsonObject
        {
            ["vertices"] = Vertices, ["compared"] = Compared, ["mean"] = Math.Round(Mean, 4), ["p95"] = Math.Round(P95, 4), ["worst"] = Math.Round(Max, 3), ["over0.25"] = Over25,
            ["sameStrongest"] = Math.Round(SameStrongest, 4), ["bones"] = bones,
        };
    }

    // A rigged mesh's weights, each vertex over all its bones.
    public static float[][] Dense(Rigged rig)
    {
        var dense = new float[rig.W.Length][];
        for (var v = 0; v < dense.Length; v++)
        {
            dense[v] = new float[rig.Bones.Count];
            foreach (var (bone, w) in rig.W[v]) dense[v][bone] += w;
        }
        return dense;
    }

    // The solver's weights on a rigged mesh's own skeleton (no recipe): the yardstick a copy is read against.
    public static float[][] Solver(Rigged rig)
    {
        var names = rig.Short.Select(ClipNames.Canonical).ToArray();
        var weighs = new bool[names.Length];
        var parent = new bool[names.Length];
        foreach (var list in rig.W)
            foreach (var (bone, w) in list)
                if (w > 0.05f) weighs[bone] = true;
        foreach (var bone in rig.Bones)
            if (bone.ParentIndex >= 0) parent[bone.ParentIndex] = true;
        var bones = new List<SkeletonBone>();
        for (var b = 0; b < names.Length; b++)
        {
            var tail = WeightCopy.Aim(names[b]) is { } aim && Array.IndexOf(names, aim) is var child and >= 0 ? rig.Head[child] : rig.Tail[b];
            if ((tail - rig.Head[b]).Length() < 1e-5f) tail = rig.Tail[b];
            bones.Add(new SkeletonBone { Name = rig.Bones[b].Name, Short = rig.Short[b], Parent = rig.Bones[b].ParentIndex, Head = rig.Head[b], Tail = tail, Deform = rig.Bones[b].Deform && (weighs[b] || parent[b]) });
        }
        var set = RigWeights.Solve(rig.Mesh, bones, new Recipe(), null, rig.Cx, _ => { });
        var dense = new float[set.Kept.Length][];
        for (var v = 0; v < dense.Length; v++)
        {
            dense[v] = new float[names.Length];
            foreach (var (bone, w) in set.Kept[v]) dense[v][bone] += w;
        }
        return dense;
    }
}
