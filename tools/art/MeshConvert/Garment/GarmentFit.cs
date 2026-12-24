//
//  Fitting a garment as it was modelled onto a rigged body at rest (`MeshConvert garment`,
//  the recipe's `place`, `fit` and `parts`). Vertices and faces stay as they are; only positions
//  change. In order:
//
//    place    the recipe's scale and offset.
//    coarse   per height, the garment's width and depth scaled and centred so the cloth that hugs
//             comes to the skin plus the gap (a fit of four numbers per height, smooth along the
//             height): a tunic deeper than the body and standing straight where the body leans
//             becomes the body's depth and lean. Below the hugging part the last numbers carry
//             on, so a skirt keeps its own flare.
//    wrap     where it hugs, each vertex is drawn toward the gap from the skin, the moves smoothed
//             over the cloth so a raised belt or a fold keeps its relief (detail finer than the
//             smoothing is not flattened onto the skin). Cloth standing farther than `reach` off
//             the skin is left standing (a collar, a flare).
//    push     everywhere, hugging or hanging: cloth nearer the skin than `min`, a cloth edge
//             through the skin or a skin edge through the cloth is pushed out, its neighbours
//             following, until nothing is left.
//    rigid    a part that keeps its shape (a pouch, a buckle, a stitch) takes the one turn and
//             shift that best follows the cloth it sits on, then is moved clear of the skin. Its
//             vertices keep their distances exactly.
//    pins     vertices the recipe says were moved by hand go back where they were put.
//

using System.Numerics;
using MeshConvert.AutoRig;

namespace MeshConvert.Garment;

public sealed class Fitted
{
    public GarmentMesh Garment = new();
    public Vector3[] Placed = [];           // per welded vertex
    public Vector3[] P = [];                // per welded vertex, fitted
    public bool[] Rigid = [];               // per part
    public float[] Hug = [];                // per welded vertex: 1 hugs, 0 hangs (a rigid part: 0)
    public bool Flipped;                    // the garment's faces look inward
    public List<int>[] Anchors = [];        // per part: the cloth a rigid part sits on
    public List<string> Notes = [];
    public Placement Placement = new();
    public HoldResult? Held;                // a held item: the scale and place it sits at
    public RopeReport? Ropes;               // rope parts laid (kind=rope), crossings
    // Parts that hang from another (`ride`): per welded vertex its nearest carrier vertex (-1: none)
    // and how much it follows it (1 at the top edge, 0 where it hangs free).
    public int[] RideNear = [];
    public float[] RideShare = [];
    public List<string> RideLines = [];

    public Vector3[] Source()
    {
        var weld = Garment.Mesh.Weld;
        var result = new Vector3[weld.Length];
        for (var v = 0; v < weld.Length; v++) result[v] = P[weld[v]];
        return result;
    }
}

// The coarse fit's numbers along a height (or a bone): per step a shift and scale across (x)
// and across the other way (z), read between steps.
public sealed class CoarseBins
{
    public readonly float Y0, Step;
    public readonly int Count;
    public readonly float[] Ax, Sx, Az, Sz;
    private readonly Action<List<int>, float, float[], float[], float[], float[], int> _fit;

    public CoarseBins(float y0, float step, int count, Action<List<int>, float, float[], float[], float[], float[], int> fit)
    {
        (Y0, Step, Count, _fit) = (y0, step, count, fit);
        Ax = new float[count]; Sx = new float[count]; Az = new float[count]; Sz = new float[count];
        Array.Fill(Sx, 1f);
        Array.Fill(Sz, 1f);
    }

    public void Fit(List<int> vertices)
    {
        for (var k = 0; k < Count; k++) _fit(vertices, Y0 + k * Step, Ax, Sx, Az, Sz, k);
    }

    public Vector3 Apply(Vector3 q)
    {
        var t = Math.Clamp((q.Y - Y0) / Step, 0, Count - 1);
        var k = Math.Min((int)t, Count - 2);
        var f = t - k;
        return new Vector3(Ax[k] + (Ax[k + 1] - Ax[k]) * f + (Sx[k] + (Sx[k + 1] - Sx[k]) * f) * q.X, q.Y, Az[k] + (Az[k + 1] - Az[k]) * f + (Sz[k] + (Sz[k + 1] - Sz[k]) * f) * q.Z);
    }
}

public static class GarmentFit
{
    public static float Smoothstep(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    // The vertices a selection holds, on the garment at `p`.
    public static bool[] Selected(GarmentMesh g, Vector3[] p, Rigged body, List<Select> where)
    {
        var selected = new bool[p.Length];
        Array.Fill(selected, true);
        float Height(Select s) => s.Name.Length > 0 ? body.Head[body.Need(s.Name)].Y : s.N[0];
        foreach (var s in where)
            for (var v = 0; v < p.Length; v++)
            {
                if (!selected[v]) continue;
                selected[v] = s.Kind switch
                {
                    "sphere" => (p[v] - new Vector3(s.N[0], s.N[1], s.N[2])).Length() <= s.N[3],
                    "box" => p[v].X >= MathF.Min(s.N[0], s.N[3]) && p[v].X <= MathF.Max(s.N[0], s.N[3]) && p[v].Y >= MathF.Min(s.N[1], s.N[4]) && p[v].Y <= MathF.Max(s.N[1], s.N[4])
                             && p[v].Z >= MathF.Min(s.N[2], s.N[5]) && p[v].Z <= MathF.Max(s.N[2], s.N[5]),
                    "above" => p[v].Y >= Height(s),
                    "below" => p[v].Y <= Height(s),
                    "side" => s.Name == "left" ? p[v].X >= body.Cx : s.Name == "right" ? p[v].X <= body.Cx : throw new ArgumentException("side left | right"),
                    "plane" => Vector3.Dot(p[v] - new Vector3(s.N[0], s.N[1], s.N[2]), new Vector3(s.N[3], s.N[4], s.N[5])) >= 0,
                    "part" => g.Part[v] == (int)s.N[0],
                    _ => true,
                };
            }
        return selected;
    }

    public static Vector3[] Normals(RigMesh mesh, Vector3[] p, bool flipped)
    {
        var normal = new Vector3[p.Length];
        foreach (var (a, b, c) in mesh.Tris)
        {
            var cross = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
            normal[a] += cross; normal[b] += cross; normal[c] += cross;
        }
        for (var i = 0; i < normal.Length; i++)
            normal[i] = normal[i].LengthSquared() > 1e-24f ? Vector3.Normalize(normal[i]) * (flipped ? -1 : 1) : Vector3.UnitY;
        return normal;
    }

    // Distance over the surface (along edges, at `p`) from the nearest source.
    public static float[] Distance(RigMesh mesh, Vector3[] p, IEnumerable<int> sources)
    {
        var d = new float[p.Length];
        Array.Fill(d, float.PositiveInfinity);
        var queue = new PriorityQueue<int, float>();
        foreach (var s in sources)
        {
            d[s] = 0;
            queue.Enqueue(s, 0);
        }
        while (queue.TryDequeue(out var v, out var dv))
        {
            if (dv > d[v]) continue;
            foreach (var w in mesh.Adj[v])
            {
                var nd = dv + (p[w] - p[v]).Length();
                if (nd >= d[w]) continue;
                d[w] = nd;
                queue.Enqueue(w, nd);
            }
        }
        return d;
    }

    // Each value moved halfway to its neighbours' mean, `passes` times, over the vertices `on` holds.
    public static void SmoothField(RigMesh mesh, Vector3[] field, bool[] on, int passes)
    {
        var next = new Vector3[field.Length];
        for (var pass = 0; pass < passes; pass++)
        {
            for (var v = 0; v < field.Length; v++)
            {
                next[v] = field[v];
                if (!on[v]) continue;
                var sum = Vector3.Zero;
                var count = 0;
                foreach (var w in mesh.Adj[v])
                    if (on[w]) { sum += field[w]; count++; }
                if (count > 0) next[v] = field[v] * 0.5f + sum / count * 0.5f;
            }
            Array.Copy(next, field, field.Length);
        }
    }

    // The body's triangles the fit is not drawn to (bones named in the recipe's `ignore`).
    public static bool[] Ignored(Rigged body, List<string> ignore)
    {
        var tris = new bool[body.Mesh.Tris.Length];
        if (ignore.Count == 0) return tris;
        bool Named(int bone) => bone >= 0 && ignore.Any(n => n.EndsWith('*') ? body.Short[bone].StartsWith(n[..^1], StringComparison.Ordinal) : body.Short[bone] == n);
        var vertex = new bool[body.Mesh.P.Length];
        for (var v = 0; v < vertex.Length; v++) vertex[v] = Named(body.Dominant(v));
        for (var t = 0; t < tris.Length; t++)
        {
            var (a, b, c) = body.Mesh.Tris[t];
            tris[t] = (vertex[a] ? 1 : 0) + (vertex[b] ? 1 : 0) + (vertex[c] ? 1 : 0) >= 2;
        }
        return tris;
    }

    // The skin the fit works against, the triangles it is not drawn to (`ignore` and `touch`), and
    // those of the bones the item may pass by (`touch`): a point whose nearest skin is one of them
    // is never pushed out. The whole skin is kept, so inside and outside are read right beside
    // such skin (an ear's root under a flap).
    public static (TriSurface Skin, bool[]? Ignored, bool[]? Touch) FitSkin(Rigged body, GarmentRecipe recipe)
    {
        // Skin an opening is cut for (`open`) is passed by in the fit as well: the item is fitted
        // as if it were not there, then opened where it passes.
        var passed = recipe.Touch.Concat(recipe.Openings.SelectMany(o => o.Bones)).Distinct().ToList();
        var touched = passed.Count > 0 ? Ignored(body, passed) : null;
        var ignore = recipe.Ignore.Count > 0 ? Ignored(body, recipe.Ignore) : null;
        if (touched != null)
        {
            ignore ??= new bool[touched.Length];
            for (var t = 0; t < touched.Length; t++) ignore[t] |= touched[t];
        }
        return (new TriSurface(body.Mesh.P, body.Mesh.Tris), ignore, touched);
    }

    // The skin point a cloth vertex belongs to: the nearest whose face looks the way the cloth
    // does (not the inside of an arm beside a tunic's flank), else simply the nearest.
    public static SurfaceHit SkinPoint(TriSurface skin, Vector3 p, Vector3 normal, bool[]? ignored, float max = float.MaxValue)
    {
        var hit = skin.Closest(p, max, t => (ignored == null || !ignored[t]) && Vector3.Dot(skin.FaceNormal[t], normal) > -0.2f);
        return hit.Found ? hit : skin.Closest(p, max, ignored == null ? null : t => !ignored[t]);
    }

    // Per vertex, on the garment as placed: 1 where the cloth hugs, 0 where it hangs (the recipe's
    // `hang` selections) and in a rigid part, easing between over `blend` metres of cloth.
    public static float[] Hug(GarmentMesh g, Vector3[] placed, Rigged body, GarmentRecipe recipe, bool[] rigid)
    {
        var n = placed.Length;
        var hang = new bool[n];
        foreach (var where in recipe.Hang)
        {
            var selected = Selected(g, placed, body, where);
            for (var v = 0; v < n; v++) hang[v] |= selected[v] && !rigid[g.Part[v]];
        }
        var fromHang = Distance(g.Mesh, placed, Enumerable.Range(0, n).Where(v => hang[v]));
        var hug = new float[n];
        for (var v = 0; v < n; v++)
            hug[v] = rigid[g.Part[v]] || hang[v] || recipe.Ropes.Contains(g.Part[v]) || recipe.PartRide.ContainsKey(g.Part[v]) ? 0
                : float.IsInfinity(fromHang[v]) ? 1 : Smoothstep(fromHang[v] / MathF.Max(1e-5f, recipe.Blend));
        return hug;
    }

    public static Fitted Run(GarmentMesh g, Rigged body, GarmentRecipe recipe, Action<string> log, string stop = "")
    {
        var mesh = g.Mesh;
        var n = mesh.P.Length;
        var fit = new Fitted { Garment = g, Rigid = g.RigidParts(recipe), Anchors = new List<int>[g.PartCount] };
        for (var part = 0; part < g.PartCount; part++) fit.Anchors[part] = [];
        fit.Placement = GarmentPlace.Run(g, recipe, body);
        fit.Placed = fit.Placement.P;
        fit.Notes.AddRange(fit.Placement.Notes);
        var cloth = new bool[n];
        for (var v = 0; v < n; v++) cloth[v] = !fit.Rigid[g.Part[v]];
        var p = (Vector3[])fit.Placed.Clone();
        var (skin, ignored, touched) = FitSkin(body, recipe);
        var h = body.Mesh.H;

        // ---- taken as it stands (`garment source`): where the source has it; nothing moves ----
        if (recipe.Adopted)
        {
            fit.Hug = new float[n];
            if (recipe.Hold == null)
            {
                var middle = Vector3.Zero;
                foreach (var q in p) middle += q / n;
                var normals = Normals(mesh, p, false);
                fit.Flipped = Enumerable.Range(0, n).Count(v => Vector3.Dot(normals[v], p[v] - middle) > 0) < 0.4f * n;
            }
            foreach (var (v, at) in recipe.Moved)
                if ((uint)v < (uint)mesh.Weld.Length) p[mesh.Weld[v]] = at;
            fit.P = p;
            fit.Notes.Add("taken as it stands (adopted): not fitted");
            return fit;
        }

        // ---- held by one bone: placed, or sat on the skin; nothing else ----
        if (recipe.Hold is { } hold)
        {
            fit.Hug = new float[n];
            GarmentRing.Seat? ring = null;
            GarmentFace.Seat? face = null;
            if (hold.Fit && hold.Seat is not ("cap" or "face"))
            {
                ring = GarmentRing.Solve(fit.Placed, g, body, body.Need(hold.Bone), skin, touched, recipe.Gap);
                if (!ring.IsRing)
                {
                    if (hold.Seat == "ring") fit.Notes.Add($"hold seat=ring: {ring.Why}; seated as a cap");
                    log($"hold: {ring.Why}");
                    ring = null;
                }
            }
            if (ring == null && hold.Fit && hold.Seat is "face" or "auto")
            {
                face = GarmentFace.Solve(fit.Placed, g, body, body.Need(hold.Bone), skin, touched, recipe.Gap, hold.Under, hold.Seat == "face");
                // Not a face plate: seated as before (seat=auto says nothing more than it did; seat=face's
                // own refusal is among the face's notes).
                if (!face.IsFace) face = null;
            }
            if (face != null)
            {
                for (var v = 0; v < n; v++) p[v] = face.P[v];
                if (hold.Rim != null) face.Notes.Add("face: the hold's rim is not used by a face plate (its height is where `place` puts it)");
                fit.Held = new HoldResult
                {
                    Seat = "face", Face = face, Scale = recipe.Scale * (face.Scale.X + face.Scale.Y + face.Scale.Z) / 3, Offset = recipe.Offset + new Vector3(0, 0, face.Push),
                    Rim = p.Min(q => q.Y), Clearance = face.Clearance, Notes = face.Notes,
                };
                fit.Notes.AddRange(face.Notes);
                log($"hold: on {hold.Bone}, seated as a face plate ({face.Why})");
            }
            else if (ring != null)
            {
                for (var v = 0; v < n; v++) p[v] = ring.P[v];
                fit.Held = new HoldResult
                {
                    Seat = "ring", Ring = ring, Scale = recipe.Scale * 0.5f * (ring.ScaleAcross + ring.ScaleDepth), Offset = recipe.Offset + ring.Shift,
                    Rim = p.Min(q => q.Y), Clearance = ring.Sides.Min(), Notes = ring.Notes,
                };
                fit.Notes.AddRange(ring.Notes);
                log($"hold: on {hold.Bone}, seated as a ring ({ring.Why})");
            }
            else if (hold.Fit)
            {
                // The item about its origin as `place` turns and reshapes it, before scale and offset.
                var unit = new Vector3[n];
                for (var v = 0; v < n; v++) unit[v] = (fit.Placed[v] - recipe.Offset) / MathF.Max(1e-6f, recipe.Scale);
                var held = GarmentHold.Solve(unit, skin, touched, recipe.Gap, recipe.Scale, recipe.Offset, hold.Rim, h);
                for (var v = 0; v < n; v++) p[v] = unit[v] * held.Scale + held.Offset;
                fit.Held = held;
                fit.Notes.AddRange(held.Notes);
                log($"hold: on {hold.Bone}, scale {held.Scale:0.####} (placed {recipe.Scale:0.####}), origin {held.Offset.X:0.####} {held.Offset.Y:0.####} {held.Offset.Z:0.####}; rim at {held.Rim:0.####} m{(hold.Rim is { } r ? $" (asked {r:0.####})" : "")}; nearest the skin {held.Clearance * 1000:0.0} mm (gap {recipe.Gap * 1000:0.0})");
            }
            foreach (var (v, at) in recipe.Moved)
                if ((uint)v < (uint)mesh.Weld.Length) p[mesh.Weld[v]] = at;
            fit.P = p;
            return fit;
        }

        // ---- which way the faces look ----
        var centre = Vector3.Zero;
        foreach (var q in p) centre += q / n;
        var plain = Normals(mesh, p, false);
        var outward = 0;
        for (var v = 0; v < n; v++)
            if (Vector3.Dot(plain[v], p[v] - centre) > 0) outward++;
        fit.Flipped = outward < 0.4f * n;
        if (fit.Flipped) fit.Notes.Add("the garment's faces look inward: read as if turned");

        if (stop == "place") return Stopped();
        // ---- where it hugs ----
        fit.Hug = Hug(g, p, body, recipe, fit.Rigid);
        var hugging = Enumerable.Range(0, n).Where(v => fit.Hug[v] > 0.5f).ToList();

        // ---- coarse: width, depth and centre per height (along its bone for a laid item) ----
        var frames = hugging.Select(v => fit.Placement.Frame[v]).Distinct().OrderBy(f => f).ToList();
        foreach (var group in frames)
        {
            var members = hugging.Where(v => fit.Placement.Frame[v] == group).ToList();
            if (members.Count < 8 || recipe.Coarse <= 0) continue;
            // The group's frame: across (x), along (y: the height, or up the bone), across (z).
            var lay = group >= 0 ? fit.Placement.Lays[group] : null;
            Vector3 Local(Vector3 q) => lay == null ? q : new Vector3(Vector3.Dot(q - lay.Origin, lay.U), Vector3.Dot(q - lay.Origin, lay.Up), Vector3.Dot(q - lay.Origin, lay.V));
            Vector3 World(Vector3 q) => lay == null ? q : lay.Origin + lay.U * q.X + lay.Up * q.Y + lay.V * q.Z;
            var placed = new Vector3[n];
            for (var v = 0; v < n; v++) placed[v] = fit.Placement.Frame[v] == group ? Local(fit.Placed[v]) : Vector3.Zero;
            var follow = recipe.Follow > 0 && lay == null ? Enumerable.Range(0, n).Where(v => cloth[v] && fit.Placement.Frame[v] == group && fit.Hug[v] < 1).ToList() : [];
            var fitted = follow.Count >= 8 ? members.Union(follow).OrderBy(v => v).ToList() : members;
            var sigma = 0.025f * h;
            var ridge = 0.25f * (0.01f * h) * (0.01f * h);
            var target = new Vector3[n];
            var along = new Vector3[n];
            var mine = Bins(members, v => fit.Hug[v]);
            var theirs = follow.Count >= 8 ? Bins(fitted, _ => 1f) : null;
            for (var round = 0; round < recipe.Coarse; round++)
            {
                var normals = Normals(mesh, p, fit.Flipped);
                Parallel.ForEach(fitted, v =>
                {
                    var hit = SkinPoint(skin, p[v], normals[v], ignored);
                    var dir = skin.Outward(p[v], hit);
                    target[v] = Local(hit.Point + dir * recipe.GapOf(g.Part[v]));
                    along[v] = lay == null ? dir : new Vector3(Vector3.Dot(dir, lay.U), Vector3.Dot(dir, lay.Up), Vector3.Dot(dir, lay.V));
                });
                mine.Fit(members);
                theirs?.Fit(fitted);
                for (var v = 0; v < n; v++)
                {
                    if (!cloth[v] || fit.Placement.Frame[v] != group) continue;
                    var q = mine.Apply(placed[v]);
                    if (theirs != null && fit.Hug[v] < 1) q = Vector3.Lerp(q, theirs.Apply(placed[v]), recipe.Follow * (1 - fit.Hug[v]));
                    p[v] = World(q);
                }
            }
            log($"coarse{(lay == null ? "" : $" along {body.Short[lay.Bone]}")}: width x{mine.Sx.Min():0.00}..{mine.Sx.Max():0.00}, depth x{mine.Sz.Min():0.00}..{mine.Sz.Max():0.00} with a shift of {mine.Az.Min() * 100:0.0}..{mine.Az.Max() * 100:0.0} cm, over {mine.Count} {(lay == null ? "heights" : "steps")}" +
                (theirs != null ? $"; the hang follows {recipe.Follow:0.##} of the way to the legs (width x{theirs.Sx.Min():0.00}..{theirs.Sx.Max():0.00})" : ""));

            CoarseBins Bins(List<int> over, Func<int, float> share)
            {
                float y0 = over.Min(v => placed[v].Y), y1 = over.Max(v => placed[v].Y);
                var step = 0.008f * h;
                var count = Math.Max(2, (int)MathF.Ceiling((y1 - y0) / step) + 1);
                step = (y1 - y0) / (count - 1);
                return new CoarseBins(y0, step, count, (vertices, y, ax, sx, az, sz, k) =>
                {
                    float Weight(int v)
                    {
                        var d = (placed[v].Y - y) / sigma;
                        return share(v) * MathF.Exp(-0.5f * d * d);
                    }
                    (ax[k], sx[k]) = Line(vertices, v => placed[v].X, v => target[v].X, v => Weight(v) * (0.1f + MathF.Abs(along[v].X)));
                    (az[k], sz[k]) = Line(vertices, v => placed[v].Z, v => target[v].Z, v => Weight(v) * (0.1f + MathF.Abs(along[v].Z)));
                });
            }

            (float A, float S) Line(List<int> vertices, Func<int, float> from, Func<int, float> to, Func<int, float> weight)
            {
                double s0 = 0, sa = 0, saa = 0, sb = 0, sab = 0;
                foreach (var v in vertices)
                {
                    double w = weight(v), a = from(v), b = to(v);
                    s0 += w; sa += w * a; saa += w * a * a; sb += w * b; sab += w * a * b;
                }
                if (s0 < 1e-9) return (0, 1);
                double ma = sa / s0, mb = sb / s0;
                var variance = saa / s0 - ma * ma;
                var covariance = sab / s0 - ma * mb;
                var scale = Math.Clamp((covariance + ridge) / (variance + ridge), 0.4, 1.6);
                return ((float)(mb - scale * ma), (float)scale);
            }
        }

        if (stop == "coarse") return Stopped();
        // ---- wrap: toward the gap where it hugs ----
        var anyHug = Enumerable.Range(0, n).Where(v => fit.Hug[v] > 0).ToList();
        for (var round = 0; round < recipe.Iterations && anyHug.Count > 0; round++)
        {
            var normals = Normals(mesh, p, fit.Flipped);
            var move = new Vector3[n];
            Parallel.ForEach(anyHug, v =>
            {
                var hit = SkinPoint(skin, p[v], normals[v], ignored);
                var d = Vector3.Dot(p[v] - hit.Point, skin.NormalAt(hit)) >= 0 ? hit.Distance : -hit.Distance;
                var gap = recipe.GapOf(g.Part[v]);
                var pull = d > gap ? 1 - Smoothstep((d - recipe.Reach) / MathF.Max(1e-5f, recipe.Reach)) : 1;
                move[v] = skin.Outward(p[v], hit) * ((gap - d) * pull * fit.Hug[v]);
            });
            SmoothField(mesh, move, cloth, recipe.Smooth);
            for (var v = 0; v < n; v++)
                if (cloth[v]) p[v] += move[v];
        }

        // ---- ropes, straps, belts: the centre line laid, the section carried whole ----
        if (recipe.Ropes.Count > 0)
        {
            fit.Ropes = GarmentRope.Lay(g, fit.Placed, p, skin, ignored, recipe, h);
            foreach (var line in fit.Ropes.Lines) log(line);
        }
        // ---- parts that hang from another: their top edge follows it ----
        var riders = recipe.PartRide.Keys.Where(q => q < g.PartCount && recipe.PartRide[q] < g.PartCount).ToList();
        var riderOnRigid = riders.Where(q => fit.Rigid[recipe.PartRide[q]]).ToList();
        GarmentRide.Follow(fit, recipe, p, h, riders.Except(riderOnRigid));

        if (stop == "wrap") return Stopped();
        // ---- push: nothing under the skin, nothing nearer than min ----
        var left = Push(mesh, p, cloth, skin, recipe.Min, 60, touched);
        if (left > 0) fit.Notes.Add($"{left} places still nearer the skin than min after the push");

        // ---- rigid parts follow the cloth they sit on ----
        var edge = MedianEdge(mesh, fit.Placed, cloth);
        var clothNormal = Normals(mesh, p, fit.Flipped);
        // A part carried by another (`part n on=m`: a button on a pouch) goes after it, by its move.
        var moves = new Dictionary<int, (Quaternion Turn, Vector3 From, Vector3 To, Vector3 Lift)>();
        foreach (var part in Enumerable.Range(0, g.PartCount).OrderBy(q => recipe.PartOn.ContainsKey(q) ? 1 : 0).ThenBy(q => q))
        {
            fit.Anchors[part] = [];
            if (!fit.Rigid[part]) continue;
            var own = Enumerable.Range(0, n).Where(v => g.Part[v] == part).ToList();
            if (recipe.PartOn.TryGetValue(part, out var carrier))
            {
                if (!moves.TryGetValue(carrier, out var carried))
                {
                    fit.Notes.Add($"part {part}: on part {carrier}, which is not a rigid part that moved: left where it was placed");
                    continue;
                }
                fit.Anchors[part] = fit.Anchors[carrier];
                foreach (var v in own) p[v] = Vector3.Transform(fit.Placed[v] - carried.From, carried.Turn) + carried.To + carried.Lift;
                log($"part {part}: carried by part {carrier} ({own.Count} vertices)");
                continue;
            }
            var reach = 1.5f * edge;
            var anchors = new List<int>();
            for (var grow = 0; grow < 12 && anchors.Count < 6; grow++, reach *= 1.5f)
                anchors = Enumerable.Range(0, n).Where(v => cloth[v] && own.Any(o => (fit.Placed[o] - fit.Placed[v]).LengthSquared() <= reach * reach)).ToList();
            fit.Anchors[part] = anchors;
            if (anchors.Count < 3)
            {
                fit.Notes.Add($"part {part}: no cloth near it to follow, left where it was placed");
                continue;
            }
            var (turn, from, to) = RigidMove(anchors.Select(v => fit.Placed[v]).ToList(), anchors.Select(v => p[v]).ToList());
            foreach (var v in own) p[v] = Vector3.Transform(fit.Placed[v] - from, turn) + to;
            var lifted = Vector3.Zero;
            // Clear of the skin, as one piece.
            for (var round = 0; round < 12; round++)
            {
                var worst = 0f;
                var way = Vector3.Zero;
                foreach (var v in own)
                {
                    var d = skin.Signed(p[v], out var hit);
                    if (d >= recipe.Min) continue;
                    worst = MathF.Max(worst, recipe.Min - d);
                    way += skin.Outward(p[v], hit);
                }
                if (worst <= 0) break;
                if (way.LengthSquared() < 1e-12f) way = clothNormal[anchors[0]];
                var shift = Vector3.Normalize(way) * (worst + 1e-4f);
                foreach (var v in own) p[v] += shift;
                lifted += shift;
            }
            moves[part] = (turn, from, to, lifted);
        }

        // ---- parts hanging from a rigid part: after it, then out of the skin ----
        if (riderOnRigid.Count > 0)
        {
            GarmentRide.Follow(fit, recipe, p, h, riderOnRigid);
            var mine = new bool[n];
            for (var v = 0; v < n; v++) mine[v] = riderOnRigid.Contains(g.Part[v]);
            Push(mesh, p, mine, skin, recipe.Min, 60, touched);
        }
        foreach (var line in fit.RideLines) log(line);

        // ---- vertices moved by hand ----
        foreach (var (v, at) in recipe.Moved)
            if ((uint)v < (uint)mesh.Weld.Length) p[mesh.Weld[v]] = at;

        fit.P = p;
        return fit;

        // A run stopped after a stage (--stop): the item as it is there, to look at.
        Fitted Stopped()
        {
            if (fit.Hug.Length != n) fit.Hug = new float[n];
            fit.Notes.Add($"stopped after {stop} (--stop): not the fitted item");
            fit.P = p;
            return fit;
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static float MedianEdge(RigMesh mesh, Vector3[] p, bool[] on)
    {
        var lengths = new List<float>();
        for (var v = 0; v < p.Length; v++)
            if (on[v])
                foreach (var w in mesh.Adj[v])
                    if (w > v && on[w]) lengths.Add((p[w] - p[v]).Length());
        if (lengths.Count == 0) return 0.01f;
        lengths.Sort();
        return lengths[lengths.Count / 2];
    }

    // Cloth out of the skin and no nearer than `min`: the vertices, the faces' middles, and every
    // place an edge of one goes through the other. Returns what is left after `rounds`.
    public static int Push(RigMesh mesh, Vector3[] p, bool[] cloth, TriSurface skin, float min, int rounds, bool[]? pass = null)
    {
        var n = p.Length;
        var clothTris = mesh.Tris.Where(t => cloth[t.A] && cloth[t.B] && cloth[t.C]).ToArray();
        var skinEdges = Edges(pass == null ? skin.Tris : skin.Tris.Where((_, t) => !pass[t]).ToArray());
        var clothEdges = Edges(clothTris);
        var left = 0;
        // A vertex asked to move out round after round is on something moving out cannot clear (a
        // cloth edge across a thin claw or a toe): after `Stuck` rounds it is left where it is, and
        // what crosses there stays for the check to report, instead of the cloth running away.
        var asked = new int[n];
        for (var round = 0; round < rounds; round++)
        {
            var need = new Vector3[n];
            var size = new float[n];
            var gate = new object();
            void Ask(int v, Vector3 by)
            {
                var length = by.Length();
                if (asked[v] >= Stuck) return;
                lock (gate)
                {
                    // The largest wins; of two as large, the same one whatever order the threads ask in.
                    if (length < size[v]) return;
                    if (length == size[v] && (length == 0 || (by.X, by.Y, by.Z).CompareTo((need[v].X, need[v].Y, need[v].Z)) <= 0)) return;
                    size[v] = length;
                    need[v] = by;
                }
            }
            Parallel.For(0, n, v =>
            {
                if (!cloth[v]) return;
                var d = skin.Signed(p[v], out var hit, 0.2f);
                if (hit.Found && (pass == null || !pass[hit.Tri]) && d < min) Ask(v, skin.Outward(p[v], hit) * (min - d + 2e-4f));
            });
            Parallel.For(0, clothTris.Length, t =>
            {
                var (a, b, c) = clothTris[t];
                var middle = (p[a] + p[b] + p[c]) / 3f;
                var d = skin.Signed(middle, out var hit, 0.2f);
                if (!hit.Found || d >= 0.5f * min || (pass != null && pass[hit.Tri])) return;
                var by = skin.Outward(middle, hit) * (0.5f * min - d + 2e-4f);
                Ask(a, by); Ask(b, by); Ask(c, by);
            });
            // A cloth edge through the skin: both ends out by min along the skin's normal there.
            Parallel.For(0, clothEdges.Length, e =>
            {
                var (a, b) = clothEdges[e];
                var tri = skin.Segment(p[a], p[b], pass == null ? null : t => !pass[t]);
                if (tri < 0) return;
                var by = skin.FaceNormal[tri] * (2 * min);
                Ask(a, by); Ask(b, by);
            });
            // A skin edge through the cloth: that cloth face out past the skin's outer end.
            if (clothTris.Length > 0)
            {
                var clothSurface = new TriSurface(p, clothTris);
                Parallel.For(0, skinEdges.Length, e =>
                {
                    var (a, b) = skinEdges[e];
                    var tri = clothSurface.Segment(skin.P[a], skin.P[b]);
                    if (tri < 0) return;
                    var (i, j, k) = clothTris[tri];
                    var middle = (p[i] + p[j] + p[k]) / 3f;
                    var d = skin.Signed(middle, out var hit, 0.2f);
                    var way = hit.Found ? skin.Outward(middle, hit) : clothSurface.FaceNormal[tri];
                    var depth = MathF.Max(0, MathF.Max(Vector3.Dot(skin.P[a] - middle, way), Vector3.Dot(skin.P[b] - middle, way)));
                    var by = way * (min + depth);
                    Ask(i, by); Ask(j, by); Ask(k, by);
                });
            }
            for (var v = 0; v < n; v++)
                if (size[v] > 0) asked[v]++;
            left = size.Count(s => s > 0);
            if (Environment.GetEnvironmentVariable("GARMENT_DEBUG") == "push")
            {
                var big = Enumerable.Range(0, n).OrderByDescending(v => size[v]).Take(4).Select(v => $"v{v} {size[v] * 1000:0.0} at {p[v].X:0.###} {p[v].Y:0.###} {p[v].Z:0.###}");
                NoZ.Log.Info($"push round {round}: {left} asked, largest {size.Max() * 1000:0.0} mm: {string.Join(", ", big)}");
            }
            if (left == 0) break;
            var spread = (Vector3[])need.Clone();
            SmoothField(mesh, spread, cloth, 2);
            for (var v = 0; v < n; v++)
                if (cloth[v]) p[v] += size[v] > 0 ? need[v] : spread[v];
        }
        return left;
    }

    public const int Stuck = 12;

    public static (int A, int B)[] Edges((int A, int B, int C)[] tris)
    {
        var edges = new HashSet<(int, int)>();
        foreach (var (a, b, c) in tris)
        {
            edges.Add(a < b ? (a, b) : (b, a));
            edges.Add(b < c ? (b, c) : (c, b));
            edges.Add(a < c ? (a, c) : (c, a));
        }
        return [.. edges.OrderBy(e => e.Item1).ThenBy(e => e.Item2)];
    }

    // The turn and shift that best carry `from` onto `to` with no change of size (Horn's
    // quaternion): to = turn(from - fromCentre) + toCentre.
    public static (Quaternion Turn, Vector3 From, Vector3 To) RigidMove(IReadOnlyList<Vector3> from, IReadOnlyList<Vector3> to)
    {
        Vector3 a = Vector3.Zero, b = Vector3.Zero;
        for (var i = 0; i < from.Count; i++)
        {
            a += from[i] / from.Count;
            b += to[i] / from.Count;
        }
        var s = new double[3, 3];
        for (var i = 0; i < from.Count; i++)
        {
            Vector3 x = from[i] - a, y = to[i] - b;
            s[0, 0] += x.X * y.X; s[0, 1] += x.X * y.Y; s[0, 2] += x.X * y.Z;
            s[1, 0] += x.Y * y.X; s[1, 1] += x.Y * y.Y; s[1, 2] += x.Y * y.Z;
            s[2, 0] += x.Z * y.X; s[2, 1] += x.Z * y.Y; s[2, 2] += x.Z * y.Z;
        }
        var m = new double[4, 4]
        {
            { s[0, 0] + s[1, 1] + s[2, 2], s[1, 2] - s[2, 1], s[2, 0] - s[0, 2], s[0, 1] - s[1, 0] },
            { s[1, 2] - s[2, 1], s[0, 0] - s[1, 1] - s[2, 2], s[0, 1] + s[1, 0], s[2, 0] + s[0, 2] },
            { s[2, 0] - s[0, 2], s[0, 1] + s[1, 0], -s[0, 0] + s[1, 1] - s[2, 2], s[1, 2] + s[2, 1] },
            { s[0, 1] - s[1, 0], s[2, 0] + s[0, 2], s[1, 2] + s[2, 1], -s[0, 0] - s[1, 1] + s[2, 2] },
        };
        // The eigenvector of the largest eigenvalue, by Jacobi turns.
        var vectors = new double[4, 4];
        for (var i = 0; i < 4; i++) vectors[i, i] = 1;
        for (var sweep = 0; sweep < 60; sweep++)
        {
            double off = 0;
            for (var i = 0; i < 4; i++)
                for (var j = i + 1; j < 4; j++) off += m[i, j] * m[i, j];
            if (off < 1e-30) break;
            for (var i = 0; i < 4; i++)
                for (var j = i + 1; j < 4; j++)
                {
                    if (Math.Abs(m[i, j]) < 1e-300) continue;
                    var theta = (m[j, j] - m[i, i]) / (2 * m[i, j]);
                    var t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    if (theta == 0) t = 1;
                    var c = 1 / Math.Sqrt(t * t + 1);
                    var sn = t * c;
                    for (var k = 0; k < 4; k++)
                    {
                        double mik = m[i, k], mjk = m[j, k];
                        m[i, k] = c * mik - sn * mjk;
                        m[j, k] = sn * mik + c * mjk;
                    }
                    for (var k = 0; k < 4; k++)
                    {
                        double mki = m[k, i], mkj = m[k, j];
                        m[k, i] = c * mki - sn * mkj;
                        m[k, j] = sn * mki + c * mkj;
                        double vki = vectors[k, i], vkj = vectors[k, j];
                        vectors[k, i] = c * vki - sn * vkj;
                        vectors[k, j] = sn * vki + c * vkj;
                    }
                }
        }
        var best = 0;
        for (var i = 1; i < 4; i++)
            if (m[i, i] > m[best, best]) best = i;
        var q = Quaternion.Normalize(new Quaternion((float)vectors[1, best], (float)vectors[2, best], (float)vectors[3, best], (float)vectors[0, best]));
        return (q, a, b);
    }
}
