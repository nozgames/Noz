//
//  A fitted garment's weights on the body's bones (`MeshConvert garment`, the recipe's `skin`):
//
//    transfer  each cloth vertex takes the weights of the skin point it lies over (SkinPoint: the
//              nearest whose face looks the way the cloth does), mixed across that skin triangle.
//    drape     open cloth over an arm (`drape`, GarmentDrape.cs): each arm's share fixed where the
//              cloth lies on that arm or on the body and spread smoothly over the cloth between,
//              so the cloth between an arm and the body takes the arm's move over its whole width.
//    skirt     below the recipe's line the cloth is not trousers: a rule of its own on top of the
//              transfer. The two leg bones together get at least what the skin under the vertex
//              gives them, and at least `share` from `full` metres below the line on (none asked
//              at the line: the hip end hangs from the waist; the hem has to clear a swinging
//              thigh). What the legs get is split left and right by where the vertex is across the
//              body: half and half at the centre line, one leg alone `middle` metres to its side.
//              Between the legs the cloth so follows their mean and stays put in a stride. The
//              rest stays with the bones the transfer gave (the root bone when it gave none).
//    smooth    along the garment, so neighbours move together.
//    rigid     a part that keeps its shape takes one weight set and moves as one piece. The set is
//              the garment's own where the part is attached to it, never the skin's under the part:
//              the mean of the cloth under all of it (a buckle, a plate, a patch), or of the cloth
//              beside its upper third (`from=top`: a pouch hangs from the belt it is tied to, not
//              from the skirt behind it), cut to the `rigid` largest bones; or exactly the weights
//              the recipe gives the part.
//    edits     the recipe's `edit assign|smooth` over selections, in order.
//    limit     the 4 largest per vertex, in thousandths that sum to 1; bones that move vertices only.
//    painted   vertices the recipe holds weights for (set by hand) get exactly those.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Garment;

public static class GarmentSkin
{
    public static (int Bone, float W)[][] Run(Fitted fit, Rigged body, GarmentRecipe recipe, Action<string> log)
    {
        var g = fit.Garment;
        var mesh = g.Mesh;
        var p = fit.P;
        var n = p.Length;
        var bones = body.Bones.Count;
        var cloth = new bool[n];
        for (var v = 0; v < n; v++) cloth[v] = !fit.Rigid[g.Part[v]];
        var (skin, skip, _) = GarmentFit.FitSkin(body, recipe);
        var normals = GarmentFit.Normals(mesh, p, fit.Flipped);
        var dense = new float[n][];
        for (var v = 0; v < n; v++) dense[v] = new float[bones];

        // ---- held by one bone: that bone alone, everywhere (then what was painted) ----
        if (recipe.Hold is { } hold)
        {
            var bone = body.Need(hold.Bone);
            if (!body.Bones[bone].Deform) throw new ArgumentException($"hold: {hold.Bone} does not move vertices");
            var held = new (int Bone, float W)[n][];
            for (var v = 0; v < n; v++) held[v] = [(bone, 1f)];
            ApplyPainted(held);
            return held;
        }

        // ---- transfer ----
        Parallel.For(0, n, v =>
        {
            if (!cloth[v]) return;
            var hit = GarmentFit.SkinPoint(skin, p[v], normals[v], skip);
            var (a, b, c) = skin.Tris[hit.Tri];
            foreach (var (bone, w) in body.W[a]) dense[v][bone] += w * hit.U;
            foreach (var (bone, w) in body.W[b]) dense[v][bone] += w * hit.V;
            foreach (var (bone, w) in body.W[c]) dense[v][bone] += w * hit.W;
            for (var k = 0; k < bones; k++)
                if (!body.Bones[k].Deform) dense[v][k] = 0;
            Normalise(dense[v]);
        });

        // ---- open cloth over an arm (GarmentDrape.cs) ----
        if (recipe.Drape is { } drape)
            log(string.Join("\n", GarmentDrape.Apply(fit, body, drape, skin, skip, normals, cloth, dense).Lines));

        // ---- skirt ----
        if (recipe.Skirt is { } skirt)
        {
            var line = float.TryParse(skirt.Below, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) ? y : body.Head[body.Need(skirt.Below)].Y;
            int root = body.Need(skirt.Root), left = body.Need(skirt.Legs[0]), right = body.Need(skirt.Legs[1]);
            // A leg is its bone and everything below it: a hem near the knee must not take the shin's turn.
            var leg = new bool[bones];
            for (var b = 0; b < bones; b++)
                for (var up = b; up >= 0; up = body.Bones[up].ParentIndex)
                    if (up == left || up == right) { leg[b] = true; break; }
            var ruled = 0;
            for (var v = 0; v < n; v++)
            {
                if (!cloth[v]) continue;
                var k = GarmentFit.Smoothstep((line + 0.5f * skirt.Blend - p[v].Y) / MathF.Max(1e-5f, skirt.Blend));
                if (k <= 0) continue;
                ruled++;
                var legs = 0f;
                for (var b = 0; b < bones; b++)
                    if (leg[b]) legs += dense[v][b];
                var want = MathF.Max(legs, skirt.Share * GarmentFit.Smoothstep((line - p[v].Y) / MathF.Max(1e-5f, skirt.Full)));
                var toLeft = GarmentFit.Smoothstep(0.5f + 0.5f * (p[v].X - body.Cx) / MathF.Max(1e-5f, skirt.Middle));
                var rule = (float[])dense[v].Clone();
                for (var b = 0; b < bones; b++)
                    if (leg[b]) rule[b] = 0;
                var others = rule.Sum();
                if (others > 1e-6f)
                    for (var b = 0; b < bones; b++) rule[b] *= (1 - want) / others;
                else rule[root] = 1 - want;
                rule[left] = want * toLeft;
                rule[right] = want * (1 - toLeft);
                for (var b = 0; b < bones; b++) dense[v][b] = dense[v][b] * (1 - k) + rule[b] * k;
            }
            log($"skirt: {ruled} vertices below {line:0.###} by the rule (at least {skirt.Share:0.##} to {skirt.Legs[0]}/{skirt.Legs[1]} from {skirt.Full:0.###} m down, split over {skirt.Middle:0.###} m each side of the middle)");
        }

        // ---- smooth along the garment ----
        Smooth(mesh, p, dense, cloth, recipe.SkinSmooth);

        // ---- rigid parts: one set each ----
        for (var part = 0; part < g.PartCount; part++)
        {
            if (!fit.Rigid[part]) continue;
            var set = new float[bones];
            var own = Enumerable.Range(0, n).Where(v => g.Part[v] == part).ToList();
            var attached = recipe.RigidFromTop.Contains(part) ? Attachment(p, own, cloth, fit.Anchors[part]) : fit.Anchors[part];
            foreach (var a in attached)
                for (var b = 0; b < bones; b++) set[b] += dense[a][b];
            if (attached.Count == 0)
            {
                // Nothing to sit on: the skin under its middle.
                var middle = Vector3.Zero;
                foreach (var v in own) middle += p[v] / own.Count;
                var hit = skin.Closest(middle);
                var (a, b, c) = skin.Tris[hit.Tri];
                foreach (var (bone, w) in body.W[a]) set[bone] += w * hit.U;
                foreach (var (bone, w) in body.W[b]) set[bone] += w * hit.V;
                foreach (var (bone, w) in body.W[c]) set[bone] += w * hit.W;
            }
            Keep(set, recipe.RigidBones);
            for (var v = 0; v < n; v++)
                if (g.Part[v] == part) dense[v] = (float[])set.Clone();
        }

        // ---- the recipe's edits ----
        var all = new bool[n];
        Array.Fill(all, true);
        foreach (var edit in recipe.Edits)
        {
            var selected = GarmentFit.Selected(g, p, body, edit.Where);
            switch (edit.Op)
            {
                case "assign":
                    var bone = body.Need(edit.Bone);
                    if (!body.Bones[bone].Deform) throw new ArgumentException($"edit assign: {edit.Bone} does not move vertices");
                    for (var v = 0; v < n; v++)
                    {
                        if (!selected[v]) continue;
                        var w = Math.Clamp(edit.Weight, 0, 1);
                        if (edit.Mode == "add") w = Math.Clamp(dense[v][bone] + w, 0, 1);
                        var others = 1 - dense[v][bone];
                        for (var b = 0; b < bones; b++)
                            if (b != bone) dense[v][b] = others > 1e-6f ? dense[v][b] * (1 - w) / others : 0;
                        dense[v][bone] = w;
                        Normalise(dense[v]);
                    }
                    break;
                case "smooth":
                    Smooth(mesh, p, dense, selected, edit.Iterations);
                    break;
            }
        }
        if (recipe.Edits.Count > 0)
            for (var part = 0; part < g.PartCount; part++)
            {
                if (!fit.Rigid[part]) continue;
                var own = Enumerable.Range(0, n).Where(v => g.Part[v] == part).ToList();
                var set = new float[bones];
                foreach (var v in own)
                    for (var b = 0; b < bones; b++) set[b] += dense[v][b];
                Keep(set, recipe.RigidBones);
                foreach (var v in own) dense[v] = (float[])set.Clone();
            }

        // ---- parts the recipe gives weights ----
        foreach (var (part, given) in recipe.RigidWeights)
        {
            if ((uint)part >= (uint)g.PartCount || !fit.Rigid[part]) continue;
            var set = new float[bones];
            foreach (var (name, w) in given)
            {
                var bone = body.Need(name);
                if (!body.Bones[bone].Deform) throw new ArgumentException($"part {part} weights: {name} does not move vertices");
                set[bone] += w;
            }
            Normalise(set);
            for (var v = 0; v < n; v++)
                if (g.Part[v] == part) dense[v] = (float[])set.Clone();
        }

        // ---- parts carried by another: its set ----
        foreach (var (part, carrier) in recipe.PartOn)
        {
            var from = Array.FindIndex(g.Part, q => q == carrier);
            if (from < 0 || (uint)part >= (uint)g.PartCount) continue;
            for (var v = 0; v < n; v++)
                if (g.Part[v] == part) dense[v] = (float[])dense[from].Clone();
        }

        // ---- parts that hang from another (`ride`): the top edge takes the carrier's weights there,
        // easing into the part's own (the hang and the skirt rule) below ----
        if (fit.RideNear.Length == n)
            for (var v = 0; v < n; v++)
            {
                if (fit.RideNear[v] < 0 || fit.RideShare[v] <= 0) continue;
                var from = dense[fit.RideNear[v]];
                var share = fit.RideShare[v];
                for (var b = 0; b < bones; b++) dense[v][b] = dense[v][b] * (1 - share) + from[b] * share;
                Normalise(dense[v]);
            }

        // ---- limit, in thousandths ----
        var result = new (int Bone, float W)[n][];
        for (var v = 0; v < n; v++) result[v] = Thousandths(dense[v], RigMath.MaxInfluences);

        // ---- painted by hand ----
        ApplyPainted(result);
        return result;

        void ApplyPainted((int Bone, float W)[][] into)
        {
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var b = 0; b < bones; b++) index[body.Bones[b].Name] = b;
            foreach (var (v, weights) in recipe.Painted)
            {
                if ((uint)v >= (uint)mesh.Weld.Length) continue;
                var known = weights.Where(w => index.ContainsKey(w.Bone)).Select(w => (index[w.Bone], w.W)).OrderByDescending(w => w.W).ToArray();
                if (known.Length > 0) into[mesh.Weld[v]] = known;
            }
        }
    }

    // Where a rigid part is attached to the garment: the cloth it sits on that lies beside its
    // upper third; the nearest of that cloth to its top when none does.
    public const float TopShare = 1f / 3;
    private static List<int> Attachment(Vector3[] p, List<int> own, bool[] cloth, List<int> anchors)
    {
        if (anchors.Count == 0 || own.Count == 0) return anchors;
        float low = float.MaxValue, high = float.MinValue;
        foreach (var v in own) { low = MathF.Min(low, p[v].Y); high = MathF.Max(high, p[v].Y); }
        var line = high - (high - low) * TopShare;
        var top = anchors.Where(a => p[a].Y >= line).ToList();
        if (top.Count >= 3) return top;
        // Too little cloth at that height: the three anchors nearest the part's top vertices.
        var upper = own.Where(v => p[v].Y >= line).ToList();
        return anchors.OrderBy(a => upper.Min(v => (p[v] - p[a]).LengthSquared())).ThenBy(a => a).Take(3).ToList();
    }

    private static void Normalise(float[] weights)
    {
        var total = 0f;
        foreach (var w in weights) total += w;
        if (total <= 1e-9f) return;
        for (var b = 0; b < weights.Length; b++) weights[b] /= total;
    }

    // The `count` largest, the rest dropped, summing to 1.
    private static void Keep(float[] weights, int count)
    {
        var order = Enumerable.Range(0, weights.Length).OrderByDescending(b => weights[b]).ThenBy(b => b).Take(count).ToHashSet();
        for (var b = 0; b < weights.Length; b++)
            if (!order.Contains(b)) weights[b] = 0;
        Normalise(weights);
    }

    // Each vertex half its own, half its neighbours', a neighbour counting by how near it is: two
    // vertices a couple of millimetres apart (a sliver at a hem's tip) stay together whatever the
    // long edges to either side of them pull.
    public static void Smooth(RigMesh mesh, Vector3[] p, float[][] dense, bool[] on, int passes)
    {
        var n = dense.Length;
        if (n == 0) return;
        var bones = dense[0].Length;
        var floor = 0.1f * GarmentFit.MedianEdge(mesh, p, on);
        for (var pass = 0; pass < passes; pass++)
        {
            var next = new float[n][];
            for (var v = 0; v < n; v++)
            {
                next[v] = dense[v];
                if (!on[v]) continue;
                var total = 0f;
                var sum = new float[bones];
                foreach (var w in mesh.Adj[v])
                {
                    if (!on[w]) continue;
                    var near = 1 / MathF.Max(floor, Vector3.Distance(p[v], p[w]));
                    total += near;
                    for (var b = 0; b < bones; b++) sum[b] += dense[w][b] * near;
                }
                if (total <= 0) continue;
                for (var b = 0; b < bones; b++) sum[b] = 0.5f * dense[v][b] + 0.5f * sum[b] / total;
                next[v] = sum;
            }
            for (var v = 0; v < n; v++) dense[v] = next[v];
        }
    }

    // The `count` largest as thousandths that sum to exactly 1 (the largest takes the rounding).
    public static (int Bone, float W)[] Thousandths(float[] weights, int count)
    {
        var top = Enumerable.Range(0, weights.Length).Where(b => weights[b] > 0).OrderByDescending(b => weights[b]).ThenBy(b => b).Take(count).ToList();
        if (top.Count == 0) return [];
        var total = top.Sum(b => weights[b]);
        var units = top.Select(b => (int)MathF.Round(weights[b] / total * 1000)).ToArray();
        units[0] += 1000 - units.Sum();
        var result = new List<(int, float)>();
        for (var k = 0; k < top.Count; k++)
            if (units[k] > 0) result.Add((top[k], units[k] / 1000f));
        return [.. result.OrderByDescending(w => w.Item2).ThenBy(w => w.Item1)];
    }
}
