//
//  Skin weights for a mesh and its bones.
//
//  The body: bone heat (Baran and Popovic, "Automatic Rigging and Animation of 3D Characters",
//  2007; what Blender's automatic weights do). Each vertex takes heat from the bone nearest to
//  it that it can see (the line to the bone crosses no surface), and the heat spreads over the
//  surface: per bone, (L + H) w = H p, L the cotangent Laplacian (a quad: the mean of its two
//  splits), H = 1 / d^2 at a vertex that sees a bone, solved by conjugate gradients. A vertex
//  that sees no bone (an ear tip, the inside of a mouth) takes what flows to it. This replaces
//  Mesh2Motion's solver (nearest bone midpoint, then smoothed across the boundary), which weighs
//  by distance through the air: a thigh to the other leg, an ear lobe to the shoulder under it.
//
//  Then, in this order: the recipe's per-bone settings (reach scales a bone's distance before
//  the heat; falloff is a power on its weights; smooth relaxes them; priority wins a near tie),
//  extra chains (each takes over its part: 1 beyond its base, blended into the body's weights
//  across the base, shared between its bones along its length), region rules (the selected
//  vertices keep only the listed bones), mirror symmetry on a symmetric mesh, and the recipe's
//  scripted edits. Last, each vertex keeps its 4 strongest, renormalised and rounded to 0.001.
//

using System.Numerics;

using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class WeightSet
{
    public List<SkeletonBone> Bones = [];
    public float[][] W = [];                // [welded vertex][bone]
    public int Unseen;                      // vertices that saw no bone
    public int Cold;                        // vertices of parts where none saw a bone (nearest bone instead)
    public (int Bone, float W)[][] Kept = [];   // per welded vertex, strongest first
}

public static class RigWeights
{
    public static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b, out Vector3 closest)
    {
        var ab = b - a;
        var t = ab.LengthSquared() > 1e-12f ? Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
        closest = a + ab * t;
        return (p - closest).Length();
    }

    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3 - 2 * x);
    }

    public static WeightSet Solve(RigMesh mesh, List<SkeletonBone> bones, Recipe recipe, int[]? mirror, float cx, Action<string> log)
    {
        var n = mesh.P.Length;
        var count = bones.Count;
        var set = new WeightSet { Bones = bones, W = new float[n][] };
        for (var i = 0; i < n; i++) set.W[i] = new float[count];
        var setting = new BoneSetting[count];
        for (var b = 0; b < count; b++) setting[b] = recipe.Bones.Find(s => s.Bone == bones[b].Short) ?? new BoneSetting();
        var heat = Enumerable.Range(0, count).Where(b => bones[b].Deform && bones[b].Chain.Length == 0).ToArray();
        if (heat.Length == 0) throw new InvalidDataException("no bone that moves vertices");

        // ---- which bone heats each vertex ----
        var parent = new int[count];
        for (var b = 0; b < count; b++) parent[b] = bones[b].Parent;
        var source = new int[n][];
        var h = new float[n];
        Parallel.For(0, n, i =>
        {
            var p = mesh.P[i];
            var near = new (float D, int Bone, Vector3 At)[heat.Length];
            for (var k = 0; k < heat.Length; k++)
            {
                var bone = bones[heat[k]];
                var d = SegmentDistance(p, bone.Head, bone.Tail, out var at) / MathF.Max(0.05f, setting[heat[k]].Reach);
                near[k] = (d, heat[k], at);
            }
            Array.Sort(near, (x, y) => x.D.CompareTo(y.D));
            var seen = new List<(float D, int Bone)>();
            for (var k = 0; k < Math.Min(near.Length, 8); k++)
            {
                // Only a bone about as near as the nearest: a vertex whose own bone is hidden from
                // it takes what flows to it over the surface, not the heat of a bone farther off.
                if (near[k].D > near[0].D * 1.15f) break;
                if (!mesh.Blocked(p, near[k].At, i)) seen.Add((near[k].D, near[k].Bone));
            }
            if (seen.Count == 0) { source[i] = []; return; }
            var top = seen.Max(s => setting[s.Bone].Priority);
            var first = seen[0];
            if (setting[first.Bone].Priority < top) first = seen.First(s => setting[s.Bone].Priority == top);
            var tied = seen.Where(s => s.D <= first.D * 1.0001f && setting[s.Bone].Priority == setting[first.Bone].Priority).Select(s => s.Bone).ToList();
            // A tie between a bone and its child is a vertex nearest the joint between them (the
            // outside of the bend: an elbow's point, a heel). The plane that halves the bend
            // decides: a heel is the foot's, not half the shin's.
            foreach (var child in tied.ToArray())
            {
                var above = parent[child];
                if (above < 0 || !tied.Contains(above) || !tied.Contains(child)) continue;
                var joint = bones[child].Head;
                if ((bones[above].Tail - joint).Length() > 1e-4f * mesh.H) continue;
                Vector3 into = bones[above].Tail - bones[above].Head, on = bones[child].Tail - joint;
                if (into.Length() < 1e-6f || on.Length() < 1e-6f) continue;
                tied.Remove(Vector3.Dot(p - joint, Vector3.Normalize(into) + Vector3.Normalize(on)) > 0 ? above : child);
            }
            source[i] = tied.Count > 0 ? [.. tied] : [first.Bone];
            var distance = MathF.Max(first.D, 1e-4f * mesh.H);
            h[i] = 1f / (distance * distance);
        });
        set.Unseen = source.Count(s => s.Length == 0);

        // A part of the mesh where no vertex sees a bone (a shell inside another, an eye): the
        // nearest bone, seen or not.
        var part = Parts(mesh);
        var warm = new HashSet<int>();
        for (var i = 0; i < n; i++)
            if (source[i].Length > 0) warm.Add(part[i]);
        for (var i = 0; i < n; i++)
        {
            if (warm.Contains(part[i])) continue;
            var best = (D: float.MaxValue, Bone: heat[0]);
            foreach (var b in heat)
            {
                var d = SegmentDistance(mesh.P[i], bones[b].Head, bones[b].Tail, out _);
                if (d < best.D) best = (d, b);
            }
            source[i] = [best.Bone];
            var distance = MathF.Max(best.D, 1e-4f * mesh.H);
            h[i] = 1f / (distance * distance);
            set.Cold++;
        }

        // ---- the Laplacian ----
        var edge = new Dictionary<(int, int), float>();
        void Corner(int a, int b, int c, float share)
        {
            Vector3 u = mesh.P[b] - mesh.P[a], v = mesh.P[c] - mesh.P[a];
            var cross = Vector3.Cross(u, v).Length();
            if (cross < 1e-12f) return;
            var key = b < c ? (b, c) : (c, b);
            edge[key] = edge.GetValueOrDefault(key) + 0.5f * share * Vector3.Dot(u, v) / cross;
        }
        void Triangle(int a, int b, int c, float share)
        {
            Corner(a, b, c, share);
            Corner(b, c, a, share);
            Corner(c, a, b, share);
        }
        foreach (var poly in mesh.Faces)
        {
            if (poly.Length == 4)
            {
                Triangle(poly[0], poly[1], poly[2], 0.5f);
                Triangle(poly[0], poly[2], poly[3], 0.5f);
                Triangle(poly[0], poly[1], poly[3], 0.5f);
                Triangle(poly[1], poly[2], poly[3], 0.5f);
            }
            else
                for (var k = 1; k + 1 < poly.Length; k++) Triangle(poly[0], poly[k], poly[k + 1], 1f);
        }
        var rows = new List<(int J, float W)>[n];
        for (var i = 0; i < n; i++) rows[i] = [];
        foreach (var ((a, b), w) in edge)
        {
            var weight = MathF.Max(w, 1e-4f);
            rows[a].Add((b, weight));
            rows[b].Add((a, weight));
        }
        var diagonal = new float[n];
        var heatTerm = new float[n];
        for (var i = 0; i < n; i++)
        {
            heatTerm[i] = 2 * mesh.Area[i] * h[i];
            diagonal[i] = rows[i].Sum(r => r.W) + heatTerm[i];
            if (diagonal[i] <= 0) diagonal[i] = 1;
        }

        // ---- one solve a bone ----
        Parallel.ForEach(heat, b =>
        {
            var rhs = new float[n];
            var any = false;
            for (var i = 0; i < n; i++)
            {
                if (Array.IndexOf(source[i], b) < 0) continue;
                rhs[i] = heatTerm[i] / source[i].Length;
                any = true;
            }
            if (!any) return;
            var x = Conjugate(rows, diagonal, rhs);
            for (var i = 0; i < n; i++) set.W[i][b] = Math.Clamp(x[i], 0f, 1f);
        });
        Normalise(set, mesh, heat);

        // ---- per-bone settings ----
        foreach (var b in heat)
        {
            var s = setting[b];
            if (s.Falloff != 1 && s.Falloff > 0)
                for (var i = 0; i < n; i++) set.W[i][b] = MathF.Pow(set.W[i][b], s.Falloff);
            for (var pass = 0; pass < s.Smooth; pass++) Relax(mesh, set, b, null);
        }
        Normalise(set, mesh, heat);

        WeightCopy.Apply(mesh, set, recipe, cx, log);
        foreach (var chain in recipe.Extras) Extra(mesh, set, chain);
        foreach (var rule in recipe.Regions) Region(mesh, set, rule, cx);
        if (mirror != null)
        {
            Symmetrise(set, mirror);
            var sides = SidesOf(set);
            if (sides.Lone(Enumerable.Range(0, count).Where(b => bones[b].Deform)) is { Length: > 0 } lone)
                log($"no pair on the other side is known for {string.Join(", ", lone)}: what hangs on them is not made even with its twin");
        }
        foreach (var edit in recipe.Edits) Edit(mesh, set, edit, cx);
        Keep(set, mirror, mesh, cx);
        log($"weights: {heat.Length} bones by heat, {set.Unseen} of {n} vertices saw no bone{(set.Cold > 0 ? $", {set.Cold} in parts where none did (nearest bone)" : "")}, {recipe.Extras.Count} extra chains, {recipe.Regions.Count} region rules, {recipe.Edits.Count} edits{(mirror != null ? ", symmetric" : "")}");
        return set;
    }

    private static int[] Parts(RigMesh mesh)
    {
        var part = new int[mesh.P.Length];
        Array.Fill(part, -1);
        var stack = new Stack<int>();
        var next = 0;
        for (var i = 0; i < part.Length; i++)
        {
            if (part[i] >= 0) continue;
            part[i] = next;
            stack.Push(i);
            while (stack.TryPop(out var v))
                foreach (var w in mesh.Adj[v])
                    if (part[w] < 0) { part[w] = next; stack.Push(w); }
            next++;
        }
        return part;
    }

    private static float[] Conjugate(List<(int J, float W)>[] rows, float[] diagonal, float[] rhs)
    {
        var n = rhs.Length;
        float[] x = new float[n], r = (float[])rhs.Clone(), z = new float[n], p = new float[n], q = new float[n];
        double rz = 0, norm = 0;
        for (var i = 0; i < n; i++)
        {
            z[i] = r[i] / diagonal[i];
            p[i] = z[i];
            rz += (double)r[i] * z[i];
            norm += (double)rhs[i] * rhs[i];
        }
        if (norm == 0) return x;
        for (var iteration = 0; iteration < 3000; iteration++)
        {
            double pq = 0;
            for (var i = 0; i < n; i++)
            {
                var sum = diagonal[i] * p[i];
                foreach (var (j, w) in rows[i]) sum -= w * p[j];
                q[i] = sum;
                pq += (double)p[i] * sum;
            }
            if (pq <= 0) break;
            var alpha = (float)(rz / pq);
            double rr = 0, next = 0;
            for (var i = 0; i < n; i++)
            {
                x[i] += alpha * p[i];
                r[i] -= alpha * q[i];
                z[i] = r[i] / diagonal[i];
                rr += (double)r[i] * r[i];
                next += (double)r[i] * z[i];
            }
            if (rr < 1e-12 * norm) break;
            var beta = (float)(next / rz);
            rz = next;
            for (var i = 0; i < n; i++) p[i] = z[i] + beta * p[i];
        }
        return x;
    }

    private static void Normalise(WeightSet set, RigMesh mesh, int[] fallback)
    {
        for (var i = 0; i < set.W.Length; i++)
        {
            var w = set.W[i];
            var sum = 0f;
            foreach (var v in w) sum += v;
            if (sum > 1e-6f)
            {
                for (var b = 0; b < w.Length; b++) w[b] /= sum;
                continue;
            }
            var best = (D: float.MaxValue, Bone: fallback[0]);
            foreach (var b in fallback)
            {
                var d = SegmentDistance(mesh.P[i], set.Bones[b].Head, set.Bones[b].Tail, out _);
                if (d < best.D) best = (d, b);
            }
            Array.Clear(w);
            w[best.Bone] = 1;
        }
    }

    // One pass of each vertex toward the mean of its neighbours, for one bone (-1: every bone).
    public static void Relax(RigMesh mesh, WeightSet set, int bone, bool[]? selected)
    {
        var n = set.W.Length;
        var from = bone >= 0 ? bone : 0;
        var to = bone >= 0 ? bone + 1 : set.Bones.Count;
        for (var b = from; b < to; b++)
        {
            var next = new float[n];
            for (var i = 0; i < n; i++)
            {
                next[i] = set.W[i][b];
                if ((selected != null && !selected[i]) || mesh.Adj[i].Count == 0) continue;
                var sum = 0f;
                foreach (var j in mesh.Adj[i]) sum += set.W[j][b];
                next[i] = 0.5f * set.W[i][b] + 0.5f * sum / mesh.Adj[i].Count;
            }
            for (var i = 0; i < n; i++) set.W[i][b] = next[i];
        }
    }

    // ---- extra chains ----

    // How much of each vertex an extra chain takes (0..1) and where along the chain it lies.
    public static (float[] Mask, float[] At) ChainMask(RigMesh mesh, ExtraChain chain)
    {
        var n = mesh.P.Length;
        var points = chain.Points;
        var start = points[0];
        var first = (points[1] - points[0]).Length();
        var blend = MathF.Max(1e-4f, chain.Blend * first);
        // The part is what lies nearer its tip, over the surface, than its base does: a vertex
        // on the body beside the base is farther from the tip than the base's own ring.
        var tip = mesh.Nearest(points[^1]);
        var reach = mesh.Geodesic([tip]);
        var ring = Enumerable.Range(0, n).Where(v => !float.IsInfinity(reach[v])).OrderBy(v => (mesh.P[v] - start).LengthSquared()).Take(8).ToList();
        var mask = new float[n];
        var at = new float[n];
        if (ring.Count == 0) return (mask, at);
        var baseAt = ring.Average(v => reach[v]);
        for (var v = 0; v < n; v++)
        {
            if (float.IsInfinity(reach[v]) || reach[v] > baseAt + 0.5f * blend) continue;
            mask[v] = Smooth((baseAt + 0.5f * blend - reach[v]) / blend);
            var best = float.MaxValue;
            var run = 0f;
            for (var k = 0; k + 1 < points.Count; k++)
            {
                var d = SegmentDistance(mesh.P[v], points[k], points[k + 1], out var closest);
                if (d < best) { best = d; at[v] = run + (closest - points[k]).Length(); }
                run += (points[k + 1] - points[k]).Length();
            }
        }
        return (mask, at);
    }

    private static void Extra(RigMesh mesh, WeightSet set, ExtraChain chain)
    {
        var chainBones = Enumerable.Range(0, set.Bones.Count).Where(b => set.Bones[b].Chain == chain.Name).OrderBy(b => set.Bones[b].ChainIndex).ToArray();
        if (chainBones.Length == 0) return;
        var (mask, at) = ChainMask(mesh, chain);
        var starts = new float[chainBones.Length];
        var lengths = chainBones.Select(b => set.Bones[b].Length).ToArray();
        for (var k = 1; k < chainBones.Length; k++) starts[k] = starts[k - 1] + lengths[k - 1];
        for (var v = 0; v < mask.Length; v++)
        {
            if (mask[v] <= 0) continue;
            var w = set.W[v];
            for (var b = 0; b < w.Length; b++) w[b] *= 1 - mask[v];
            // Bone k from its joint on: 1 past the joint, shared with the bone before across it.
            var from = new float[chainBones.Length + 1];
            from[0] = 1;
            for (var k = 1; k < chainBones.Length; k++)
            {
                var half = 0.25f * MathF.Min(lengths[k - 1], lengths[k]);
                from[k] = Smooth((at[v] - (starts[k] - half)) / (2 * half));
            }
            for (var k = 0; k < chainBones.Length; k++) w[chainBones[k]] += mask[v] * (from[k] - from[k + 1]);
        }
    }

    // ---- selections, regions, edits ----

    public static bool[] Selected(RigMesh mesh, WeightSet set, List<Select> where, float cx)
    {
        var selected = new bool[mesh.P.Length];
        Array.Fill(selected, true);
        float Height(Select s) => s.Name.Length > 0
            ? (set.Bones.Find(b => b.Short == s.Name) ?? throw new InvalidDataException($"selection {s.Kind} {s.Name}: no such bone")).Head.Y + (s.N.Length > 0 ? s.N[0] : 0)
            : s.N.Length > 0 ? s.N[0] : throw new InvalidDataException($"selection {s.Kind}: a bone name or a height");
        foreach (var s in where)
        {
            Func<int, bool> test;
            switch (s.Kind)
            {
                case "all": continue;
                case "sphere":
                    var centre = new Vector3(s.N[0], s.N[1], s.N[2]);
                    test = v => (mesh.P[v] - centre).Length() <= s.N[3];
                    break;
                case "box":
                    Vector3 lo = Vector3.Min(new(s.N[0], s.N[1], s.N[2]), new(s.N[3], s.N[4], s.N[5])), hi = Vector3.Max(new(s.N[0], s.N[1], s.N[2]), new(s.N[3], s.N[4], s.N[5]));
                    test = v => mesh.P[v].X >= lo.X && mesh.P[v].Y >= lo.Y && mesh.P[v].Z >= lo.Z && mesh.P[v].X <= hi.X && mesh.P[v].Y <= hi.Y && mesh.P[v].Z <= hi.Z;
                    break;
                case "above":
                    var floor = Height(s);
                    test = v => mesh.P[v].Y >= floor;
                    break;
                case "below":
                    var ceiling = Height(s);
                    test = v => mesh.P[v].Y <= ceiling;
                    break;
                case "bone":
                    var bone = set.Bones.FindIndex(b => b.Short == s.Name);
                    if (bone < 0) throw new InvalidDataException($"selection bone {s.Name}: no such bone");
                    var least = s.N.Length > 0 ? s.N[0] : 0.5f;
                    test = v => set.W[v][bone] >= least;
                    break;
                case "side":
                    var sign = s.Name == "left" ? 1f : s.Name == "right" ? -1f : throw new InvalidDataException("selection side left|right");
                    test = v => (mesh.P[v].X - cx) * sign > 0;
                    break;
                default:
                    throw new InvalidDataException($"selection {s.Kind}: sphere | box | above | below | bone | side | all");
            }
            for (var v = 0; v < selected.Length; v++) selected[v] = selected[v] && test(v);
        }
        return selected;
    }

    private static bool Matches(string pattern, string name) =>
        pattern.EndsWith('*') ? name.StartsWith(pattern[..^1], StringComparison.Ordinal) : pattern == name;

    private static void Region(RigMesh mesh, WeightSet set, RegionRule rule, float cx)
    {
        var selected = Selected(mesh, set, rule.Where, cx);
        var allowed = Enumerable.Range(0, set.Bones.Count).Where(b => set.Bones[b].Deform && rule.Only.Any(p => Matches(p, set.Bones[b].Short))).ToArray();
        if (allowed.Length == 0) throw new InvalidDataException($"region only=\"{string.Join(' ', rule.Only)}\": none of the mesh's bones");
        var keep = new bool[set.Bones.Count];
        foreach (var b in allowed) keep[b] = true;
        for (var v = 0; v < selected.Length; v++)
        {
            if (!selected[v]) continue;
            for (var b = 0; b < keep.Length; b++)
                if (!keep[b]) set.W[v][b] = 0;
        }
        Normalise(set, mesh, allowed);
    }

    // `selected`: where it acts (null: the edit's own selection).
    public static void Edit(RigMesh mesh, WeightSet set, WeightEdit edit, float cx, bool[]? selected = null)
    {
        selected ??= Selected(mesh, set, edit.Where, cx);
        switch (edit.Op)
        {
            case "assign":
                var bone = set.Bones.FindIndex(b => b.Short == edit.Bone);
                if (bone < 0) throw new InvalidDataException($"edit assign: no bone {edit.Bone}");
                for (var v = 0; v < selected.Length; v++)
                {
                    if (!selected[v]) continue;
                    var w = set.W[v];
                    if (edit.Mode == "add") w[bone] += edit.Weight;
                    else
                    {
                        var target = Math.Clamp(edit.Weight, 0f, 1f);
                        var rest = 1 - w[bone];
                        for (var b = 0; b < w.Length; b++)
                            if (b != bone) w[b] = rest > 1e-6f ? w[b] * (1 - target) / rest : 0;
                        w[bone] = rest > 1e-6f || target >= 1 ? target : 1;
                    }
                    var sum = w.Sum();
                    if (sum > 0)
                        for (var b = 0; b < w.Length; b++) w[b] /= sum;
                }
                break;
            case "smooth":
                var only = edit.Bone.Length > 0 ? set.Bones.FindIndex(b => b.Short == edit.Bone) : -1;
                if (edit.Bone.Length > 0 && only < 0) throw new InvalidDataException($"edit smooth: no bone {edit.Bone}");
                for (var pass = 0; pass < edit.Iterations; pass++) Relax(mesh, set, only, selected);
                Normalise(set, mesh, [0]);
                break;
            case "mirror":
                var twin = mesh.Mirror(cx, 0.01f * mesh.H, 1f)!;
                var sides = SidesOf(set);
                var sign = edit.From == "right" ? -1f : 1f;
                for (var v = 0; v < selected.Length; v++)
                {
                    if (!selected[v] || (mesh.P[v].X - cx) * sign >= 0 || twin[v] < 0) continue;
                    // Over another, not averaged: of a bone whose pair cannot be told the one it hangs on answers.
                    var there = new float[set.Bones.Count];
                    for (var b = 0; b < there.Length; b++)
                        if (set.W[twin[v]][b] > 0f && sides.Turn(b) is >= 0 and var o) there[o] += set.W[twin[v]][b];
                    set.W[v] = there;
                }
                break;
            case "blend":
            {
                // What the bone and the bone above hold between them, shared again by place: all
                // the upper bone's on its side of the joint, all the bone's on its own, handed
                // over smoothly across `width` centred on the plane that halves the bend.
                var child = set.Bones.FindIndex(b => b.Short == edit.Bone);
                if (child < 0) throw new InvalidDataException($"edit blend: no bone {edit.Bone}");
                var above = set.Bones[child].Parent;
                if (above < 0) throw new InvalidDataException($"edit blend: {edit.Bone} has no bone above it");
                if (edit.Width <= 0) throw new InvalidDataException("edit blend: width=<metres> must be over 0");
                var joint = set.Bones[child].Head;
                Vector3 into = joint - set.Bones[above].Head, on = set.Bones[child].Tail - joint;
                if (into.Length() < 1e-6f || on.Length() < 1e-6f) throw new InvalidDataException($"edit blend: {edit.Bone} or the bone above it has no length");
                var across = Vector3.Normalize(into) + Vector3.Normalize(on);
                across = across.Length() > 1e-4f ? Vector3.Normalize(across) : Vector3.Normalize(on);
                for (var v = 0; v < selected.Length; v++)
                {
                    if (!selected[v]) continue;
                    var w = set.W[v];
                    var both = w[above] + w[child];
                    if (both <= 1e-6f) continue;
                    var t = Math.Clamp(Vector3.Dot(mesh.P[v] - joint, across) / edit.Width + 0.5f, 0f, 1f);
                    var share = t * t * (3 - 2 * t);
                    w[child] = both * share;
                    w[above] = both * (1 - share);
                }
                break;
            }
            default:
                throw new InvalidDataException($"edit {edit.Op}: assign | smooth | mirror | blend");
        }
    }

    private static BoneSides SidesOf(WeightSet set) => new([.. set.Bones.Select(b => b.Short)], [.. set.Bones.Select(b => b.Head)], [.. set.Bones.Select(b => b.Parent)]);

    // Whether it hangs on a bone whose pair cannot be told: it and its twin each keep their own.
    private static bool Lone(BoneSides sides, float[] weights)
    {
        for (var b = 0; b < weights.Length; b++) if (weights[b] > 1e-4f && sides[b] == BoneSides.Untold) return true;
        return false;
    }

    private static void Symmetrise(WeightSet set, int[] mirror)
    {
        var sides = SidesOf(set);
        var result = new float[set.W.Length][];
        for (var v = 0; v < result.Length; v++)
        {
            result[v] = (float[])set.W[v].Clone();
            var twin = mirror[v];
            if (twin < 0 || Lone(sides, set.W[v]) || Lone(sides, set.W[twin])) continue;
            for (var b = 0; b < result[v].Length; b++) result[v][b] = sides[b] is >= 0 and var o ? (set.W[v][b] + set.W[twin][o]) * 0.5f : 0f;
        }
        set.W = result;
    }

    // Each vertex's 4 strongest, renormalised, rounded to 0.001 (the strongest takes the rounding's rest).
    public static void Keep(WeightSet set, int[]? mirror, RigMesh mesh, float cx)
    {
        var n = set.W.Length;
        set.Kept = new (int, float)[n][];
        for (var v = 0; v < n; v++)
        {
            var w = set.W[v];
            var order = Enumerable.Range(0, w.Length).Where(b => w[b] > 0).OrderByDescending(b => w[b]).ThenBy(b => b).ToList();
            var take = Math.Min(RigMath.MaxInfluences, order.Count);
            // A tie across the cut would keep one side of a pair: drop the tied ones.
            while (take > 0 && take < order.Count && MathF.Abs(w[order[take - 1]] - w[order[take]]) < 1e-6f) take--;
            if (take == 0) take = Math.Min(1, order.Count);
            var sum = 0f;
            for (var k = 0; k < take; k++) sum += w[order[k]];
            var kept = new List<(int Bone, float W)>();
            var total = 0;
            for (var k = 0; k < take; k++)
            {
                var thousandths = (int)MathF.Round(w[order[k]] / sum * 1000);
                if (thousandths <= 0) continue;
                kept.Add((order[k], thousandths));
                total += thousandths;
            }
            if (kept.Count == 0) kept.Add((order.Count > 0 ? order[0] : 0, 1000));
            else kept[0] = (kept[0].Bone, kept[0].W + (1000 - total));
            set.Kept[v] = kept.Select(k => (k.Bone, k.W / 1000f)).ToArray();
        }
        if (mirror == null) return;
        var sides = SidesOf(set);
        for (var v = 0; v < n; v++)
        {
            var twin = mirror[v];
            if (twin < 0 || twin == v || mirror[twin] != v || mesh.P[v].X <= cx || Lone(sides, set.W[v]) || Lone(sides, set.W[twin])) continue;
            set.Kept[twin] = set.Kept[v].Select(k => (sides[k.Bone], k.W)).ToArray();
        }
    }
}
