//
//  Open cloth draped over an arm (a poncho, a cape, a wide sleeve): the recipe's
//  `skin { drape arms="LeftArm RightArm" on=0.03 }`, on top of the weights' transfer.
//
//  The transfer gives each cloth vertex the weights of the skin it lies over: over the arm the
//  arm's, beside it the flank's. On a garment that hangs open over the arms both meet in one row
//  of edges (where the sleeve meets the panel), and every move of the arm against the body is
//  taken by that row: the cloth stretches there many times over and the arm comes through the
//  trunk-weighted cloth beside it. Smoothing the weights only widens the row and leaves the cloth
//  beside the arm behind.
//
//  The rule: each arm chain (the bone named and everything below it) gets a share per vertex.
//  It is 1 where the cloth lies on that arm (within `on` of its skin, nearer it than any other
//  skin), 0 where the cloth lies on the body or on the other arm or is farther than `reach` from
//  every arm (a front panel hanging off the chest), and between them as smooth as the
//  cloth allows: a harmonic field over the cloth (each free vertex the mean of its neighbours,
//  nearer neighbours counting more). The cloth between an arm and the body so takes the arm's move
//  evenly over all its width. A vertex's weights are the arm's (from that chain's nearest skin) by
//  its share and the body's (the nearest skin that is not an arm) by the rest. Cloth not joined to
//  any cloth that lies on an arm or the body keeps the transfer's weights.
//
//  What it cannot do: cloth is skinned, not simulated. Cloth beside an arm that moves into the
//  body is carried into it by the share it has (the front panel when an arm swings back), and a
//  forearm folded into the chest by a clip passes through any cloth that lies between them.
//

using System.Numerics;
using MeshConvert.AutoRig;

namespace MeshConvert.Garment;

public sealed class DrapeRule
{
    public List<string> Arms = ["LeftArm", "RightArm"];   // each chain: the bone and everything below it
    public float On = 0.03f;                               // cloth this near a chain's (or the body's) skin lies on it
    public float Reach = 0.16f;                            // cloth farther than this from every arm's skin belongs to the body
}

public sealed class DrapeReport
{
    public int OnArms, OnBody, Between, Kept;
    public float[][] Share = [];            // per chain, per welded vertex
    public List<string> Lines = [];
}

public static class GarmentDrape
{
    // Each chain's bones (the bone and everything below it).
    public static bool[][] Chains(Rigged body, DrapeRule rule)
    {
        var chains = new bool[rule.Arms.Count][];
        for (var c = 0; c < rule.Arms.Count; c++)
        {
            var root = body.Need(rule.Arms[c]);
            chains[c] = new bool[body.Bones.Count];
            for (var b = 0; b < body.Bones.Count; b++)
                for (var up = b; up >= 0; up = body.Bones[up].ParentIndex)
                    if (up == root) { chains[c][b] = true; break; }
        }
        return chains;
    }

    // The body triangle's chain (-1: the body's own skin, not an arm): by the bone that moves it most.
    public static int[] TriChain(Rigged body, (int A, int B, int C)[] tris, bool[][] chains)
    {
        var result = new int[tris.Length];
        var sum = new float[body.Bones.Count];
        for (var t = 0; t < tris.Length; t++)
        {
            Array.Clear(sum);
            var (a, b, c) = tris[t];
            foreach (var v in new[] { a, b, c })
                foreach (var (bone, w) in body.W[v]) sum[bone] += w;
            var top = 0;
            for (var k = 1; k < sum.Length; k++)
                if (sum[k] > sum[top]) top = k;
            result[t] = -1;
            for (var c2 = 0; c2 < chains.Length; c2++)
                if (chains[c2][top]) { result[t] = c2; break; }
        }
        return result;
    }

    public static DrapeReport Apply(Fitted fit, Rigged body, DrapeRule rule, TriSurface skin, bool[]? skip, Vector3[] normals, bool[] cloth, float[][] dense)
    {
        var g = fit.Garment;
        var mesh = g.Mesh;
        var p = fit.P;
        var n = p.Length;
        var bones = body.Bones.Count;
        var chains = Chains(body, rule);
        var count = chains.Length;
        var triChain = TriChain(body, skin.Tris, chains);
        var report = new DrapeReport { Share = new float[count][] };
        for (var c = 0; c < count; c++) report.Share[c] = new float[n];

        // Per vertex: the nearest skin of each chain and of the body, each one's weights there.
        var armW = new float[count][][];
        var armD = new float[count][];
        for (var c = 0; c < count; c++) { armW[c] = new float[n][]; armD[c] = new float[n]; }
        var bodyW = new float[n][];
        var bodyD = new float[n];
        float[] Mix(SurfaceHit hit)
        {
            var w = new float[bones];
            var (a, b, c) = skin.Tris[hit.Tri];
            foreach (var (bone, x) in body.W[a]) w[bone] += x * hit.U;
            foreach (var (bone, x) in body.W[b]) w[bone] += x * hit.V;
            foreach (var (bone, x) in body.W[c]) w[bone] += x * hit.W;
            for (var k = 0; k < bones; k++)
                if (!body.Bones[k].Deform) w[k] = 0;
            var total = w.Sum();
            if (total > 1e-9f)
                for (var k = 0; k < bones; k++) w[k] /= total;
            return w;
        }
        Parallel.For(0, n, v =>
        {
            if (!cloth[v]) return;
            bool Free(int t) => skip == null || !skip[t];
            var own = skin.Closest(p[v], float.MaxValue, t => Free(t) && triChain[t] < 0 && Vector3.Dot(skin.FaceNormal[t], normals[v]) > -0.2f);
            if (!own.Found) own = skin.Closest(p[v], float.MaxValue, t => Free(t) && triChain[t] < 0);
            bodyD[v] = own.Found ? own.Distance : float.MaxValue;
            bodyW[v] = own.Found ? Mix(own) : dense[v];
            for (var c = 0; c < count; c++)
            {
                var chain = c;
                var hit = skin.Closest(p[v], float.MaxValue, t => Free(t) && triChain[t] == chain);
                armD[c][v] = hit.Found ? hit.Distance : float.MaxValue;
                armW[c][v] = hit.Found ? Mix(hit) : dense[v];
            }
        });

        // Where the cloth lies: on an arm (its chain), on the body (-1), or free (-2).
        var lies = new int[n];
        for (var v = 0; v < n; v++)
        {
            lies[v] = -2;
            if (!cloth[v]) continue;
            var nearest = -1;
            var d = bodyD[v];
            for (var c = 0; c < count; c++)
                if (armD[c][v] < d) { d = armD[c][v]; nearest = c; }
            if (d <= rule.On) lies[v] = nearest;
            else if (armD.All(a => a[v] > rule.Reach)) lies[v] = -1;
        }

        // The cloth's pieces that lie on something at all: only those are draped.
        var piece = new int[n];
        Array.Fill(piece, -1);
        var anchored = new List<bool>();
        for (var v = 0; v < n; v++)
        {
            if (!cloth[v] || piece[v] >= 0) continue;
            var id = anchored.Count;
            var any = false;
            var stack = new Stack<int>();
            stack.Push(v);
            piece[v] = id;
            while (stack.Count > 0)
            {
                var x = stack.Pop();
                any |= lies[x] != -2;
                foreach (var y in mesh.Adj[x])
                    if (cloth[y] && piece[y] < 0) { piece[y] = id; stack.Push(y); }
            }
            anchored.Add(any);
        }
        var draped = new bool[n];
        for (var v = 0; v < n; v++) draped[v] = cloth[v] && anchored[piece[v]];

        // Each chain's share: fixed where the cloth lies on something, harmonic between.
        var floor = 0.1f * GarmentFit.MedianEdge(mesh, p, cloth);
        var near = new float[n][];
        for (var v = 0; v < n; v++)
        {
            near[v] = new float[mesh.Adj[v].Count];
            var k = 0;
            foreach (var w in mesh.Adj[v]) near[v][k++] = draped[w] ? 1 / MathF.Max(floor, Vector3.Distance(p[v], p[w])) : 0;
        }
        for (var c = 0; c < count; c++)
        {
            var s = report.Share[c];
            for (var v = 0; v < n; v++)
            {
                if (!draped[v]) continue;
                // Free vertices start from the transfer's share of the chain: fewer passes to the field.
                if (lies[v] != -2) s[v] = lies[v] == c ? 1 : 0;
                else
                {
                    var share = 0f;
                    for (var b = 0; b < bones; b++)
                        if (chains[c][b]) share += dense[v][b];
                    s[v] = share;
                }
            }
            for (var pass = 0; pass < 20000; pass++)
            {
                var change = 0f;
                for (var v = 0; v < n; v++)
                {
                    if (!draped[v] || lies[v] != -2) continue;
                    float total = 0, sum = 0;
                    var k = 0;
                    foreach (var w in mesh.Adj[v])
                    {
                        var x = near[v][k++];
                        total += x;
                        sum += x * s[w];
                    }
                    if (total <= 0) continue;
                    var next = sum / total;
                    change = MathF.Max(change, MathF.Abs(next - s[v]));
                    s[v] = next;
                }
                if (change < 1e-6f) break;
            }
        }

        // The weights: each arm's by its share, the body's by the rest.
        for (var v = 0; v < n; v++)
        {
            if (!cloth[v]) continue;
            if (!draped[v]) { report.Kept++; continue; }
            if (lies[v] == -1) report.OnBody++;
            else if (lies[v] >= 0) report.OnArms++;
            else report.Between++;
            var rest = 1f;
            var w = new float[bones];
            for (var c = 0; c < count; c++)
            {
                var s = Math.Clamp(report.Share[c][v], 0, 1);
                rest -= s;
                for (var b = 0; b < bones; b++) w[b] += s * armW[c][v][b];
            }
            rest = MathF.Max(0, rest);
            for (var b = 0; b < bones; b++) w[b] += rest * bodyW[v][b];
            var total = w.Sum();
            if (total > 1e-9f)
                for (var b = 0; b < bones; b++) w[b] /= total;
            dense[v] = w;
        }
        var spread = Enumerable.Range(0, n).Where(v => draped[v] && lies[v] == -2).Select(v => report.Share.Max(s => s[v])).ToList();
        report.Lines.Add($"drape: {string.Join(" ", rule.Arms)}: {report.OnArms} vertices lie on an arm, {report.OnBody} on the body (within {rule.On * 1000:0.#} mm, or farther than {rule.Reach * 1000:0.#} mm from every arm), " +
                         $"{report.Between} between take the arm's move by a share spread over the cloth" +
                         (spread.Count > 0 ? $" ({spread.Count(x => x >= 0.1f && x <= 0.9f)} of them between 0.1 and 0.9)" : "") +
                         (report.Kept > 0 ? $"; {report.Kept} vertices on cloth that lies on nothing keep the transfer's weights" : ""));
        return report;
    }
}
