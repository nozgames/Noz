//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `weights <faces> spread=LeftArm reach=0.16`: a bone's share goes over evenly instead of within a narrow ring. It is
//  settled over the surface itself, each place the mean of those round it (harmonic), so that it neither rises on the way
//  nor jumps a gap: an armpit is narrow in space and long over the skin. Layers that lie on each other count as one place.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float LayerMost = 0.012f;             // m: a lining or a shirt so near under a cloth goes with it
    private const float EdgeLeast = 0.002f;             // m: a shorter edge counts as so long

    // Over which bones, and how much of them where they are whole; NaN: what each place has.
    private string Spread(Words words, string text, int[] taken, int[] place, List<List<int>> at, float share, int[] twins, Dictionary<int, MeshWeight[]?> changed)
    {
        var (named, much) = (new List<string>(), new List<float>());
        foreach (var one in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = one.LastIndexOf(':');
            var said = colon > 0 && Text.Number(one[(colon + 1)..], out var n) ? n : float.NaN;
            if (said is <= 0f or > 1f) throw new ArtException($"`{words.Text}`: `{one}`: a share is more than 0 and 1 at most");
            named.Add(Given(words, float.IsNaN(said) ? one : one[..colon])[0].Bone);
            much.Add(said);
        }
        var set = !float.IsNaN(much[0]);
        if (much.Any(m => float.IsNaN(m) == set)) throw new ArtException($"`{words.Text}`: a number for each of these bones or for none");
        if (much.Sum() > 1.001f) throw new ArtException($"`{words.Text}`: these are more than a whole together");
        // What hangs from a bone goes with it, or an elbow would be a border too. With numbers it is these alone.
        var group = named.ToHashSet(StringComparer.Ordinal);
        if (!set) for (var more = true; more;) { more = false; foreach (var b in Bones) if (b.Parent != null && group.Contains(b.Parent) && group.Add(b.Name)) more = true; }
        var gives = words["gives"] is { } some ? Given(words, some).Select(w => w.Bone).ToHashSet(StringComparer.Ordinal) : null;
        if (gives?.Overlaps(group) == true) throw new ArtException($"`{words.Text}`: a bone gives or is spread, not both");
        var (reach, ways) = Reach(words);
        var wholly = words["whole"];
        var back = reach / 3f;
        var byFaces = wholly != null && !Text.Number(wholly, out back);
        if (!byFaces && back is <= 0f or > 5f) throw new ArtException($"`{words.Text}`: whole= is metres back from where it goes over today, or the faces where it is whole");
        if (set && !byFaces) throw new ArtException($"`{words.Text}`: a bone with a number needs whole=<faces>, where it has as much");

        var weights = at.Select(p => MeshFile.MergeWeights(p.Select(Mesh.WeightsOf)) ?? []).ToArray();
        var has = weights.Select(w => w.Where(x => group.Contains(x.Bone)).Sum(x => x.Weight)).ToArray();
        var links = Layered(place, at);
        var mine = new bool[at.Count];
        foreach (var p in taken) mine[p] = true;

        // How far each place is over the surface from where it goes over, on either side of it.
        var far = new float[at.Count];
        Array.Fill(far, float.MaxValue);
        var open = new PriorityQueue<int, float>();
        void Start(int p, float d) { if (d < far[p]) { far[p] = d; open.Enqueue(p, d); } }
        var inside = new bool[at.Count];
        var (centre, count) = (Vector3.Zero, 0);
        if (byFaces)
        {
            var its = Only(words, wholly!);
            var f = 0;
            foreach (var face in Mesh.Faces) if (its[f++]) foreach (var v in face.Vertices) inside[place[v]] = true;
        }
        else for (var p = 0; p < inside.Length; p++) inside[p] = has[p] >= 0.5f;
        for (var p = 0; p < links.Length; p++)
        {
            if (!inside[p]) continue;
            foreach (var (q, along, _) in links[p])
            {
                if (inside[q] || !mine[p] && !mine[q]) continue;
                var t = byFaces ? 0f : Math.Clamp((has[p] - 0.5f) / MathF.Max(has[p] - has[q], 1e-6f), 0f, 1f);
                Start(p, t * along);
                Start(q, (1f - t) * along);
                (centre, count) = (centre + Mesh.Vertices[at[p][0]], count + 1);
            }
        }
        if (count == 0) throw new ArtException($"`{words.Text}`: {(byFaces ? $"whole={wholly} borders none of these faces" : $"none of these faces is where {text} goes over to another bone")}");
        centre /= count;
        while (open.TryDequeue(out var p, out var d))
            if (d <= far[p]) foreach (var (q, along, _) in links[p]) if (inside[q] == inside[p]) Start(q, d + along);

        bool Free(int p)
        {
            if (!mine[p] || byFaces && inside[p]) return false;
            if (inside[p]) return far[p] < back;
            var way = Mesh.Vertices[at[p][0]] - centre;
            return far[p] < ReachOf(way);
        }
        float ReachOf(Vector3 way)
        {
            if (ways.Count == 0 || way.LengthSquared() < 1e-10f) return reach;
            way = Vector3.Normalize(way);
            var (sum, left) = (0f, 1f);
            foreach (var (to, much) in ways) { var s = MathF.Max(0f, Vector3.Dot(way, to)); s *= s; sum += s * much; left -= s; }
            return sum + MathF.Max(left, 0f) * reach;
        }
        var free = new int[at.Count];
        var list = new List<int>();
        for (var p = 0; p < free.Length; p++) if (Free(p)) { free[p] = list.Count; list.Add(p); } else free[p] = -1;
        if (list.Count == 0) throw new ArtException($"`{words.Text}`: no corner lies between: reach= and whole= are metres over the surface");

        // What stays: whole on its own side, what it has where nothing was named, nothing beyond the reach.
        float Held(int p, string bone) => byFaces && inside[p] && set ? much[named.IndexOf(bone)]
            : inside[p] || !mine[p] ? weights[p].FirstOrDefault(w => w.Bone == bone).Weight : 0f;
        bool Ends(int p) => links[p].Any(l => free[l.To] >= 0);
        int[] rim = [.. Enumerable.Range(0, at.Count).Where(p => free[p] < 0 && Ends(p))];
        if (!rim.Any(p => !inside[p])) throw new ArtException($"`{words.Text}`: it would reach over all there is and end nowhere: a smaller reach=, or name more faces");
        string[] bones = [.. group.Where(b => set || rim.Any(p => Held(p, b) > 0f))];
        var now = new Dictionary<int, float[]>();
        foreach (var p in list) now[p] = new float[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            var solved = Settle(links, free, list, p => Held(p, bones[b]));
            for (var i = 0; i < list.Count; i++) now[list[i]][b] = Math.Clamp((float)solved[i], 0f, 1f);
        }
        // The places it is taken from altogether, and those it is given anew.
        for (var p = 0; p < at.Count; p++)
            if (mine[p] && !now.ContainsKey(p) && (byFaces && set && inside[p] || !inside[p] && has[p] > 0f)) now[p] = [.. bones.Select(b => Held(p, b))];

        // The rest: in the proportion it has there, or, where the bone had all of it, as it is round about.
        bool Gives(string bone) => !group.Contains(bone) && (gives == null || gives.Contains(bone));
        var rest = weights.Select(w => w.Where(x => Gives(x.Bone)).Sum(x => x.Weight)).ToArray();
        const float Told = 0.1f;
        var blank = new int[at.Count];
        Array.Fill(blank, -1);
        var blanks = new List<int>();
        foreach (var p in now.Keys.Order()) if (rest[p] < Told) { blank[p] = blanks.Count; blanks.Add(p); }
        var round = new Dictionary<int, List<MeshWeight>>();
        foreach (var p in blanks) round[p] = [];
        foreach (var bone in blanks.SelectMany(p => links[p]).Where(l => blank[l.To] < 0).SelectMany(l => weights[l.To]).Select(w => w.Bone).Where(Gives).Distinct().ToArray())
        {
            var solved = Settle(links, blank, blanks, p => rest[p] < Told ? 0f : weights[p].FirstOrDefault(w => w.Bone == bone).Weight / rest[p]);
            for (var i = 0; i < blanks.Count; i++) if (solved[i] > Trace) round[blanks[i]].Add(new MeshWeight(bone, (float)solved[i]));
        }

        // Both sides at once: they may meet over the breastbone.
        var other = new Dictionary<int, (int Of, float[] Shares)>();
        if (words.On("both"))
        {
            Alone(words, [.. now.Keys.Where(p => twins[at[p][0]] < 0).Select(p => at[p][0])], now.Count);
            foreach (var (p, its) in now) if (twins[at[p][0]] is >= 0 and var twin) other[place[twin]] = (p, its);
        }
        var there = other.Count > 0 ? bones.Select(Opposite).ToArray() : [];
        var (most, steep, spot, cut) = (0f, 0f, -1, 0);
        foreach (var p in now.Keys.Union(other.Keys).ToArray())
        {
            var (here, over) = (now.GetValueOrDefault(p), other.TryGetValue(p, out var o) ? o.Shares : null);
            var goes = new List<MeshWeight>();
            if (here != null) for (var b = 0; b < bones.Length; b++) if (here[b] > Trace) goes.Add(new(bones[b], here[b]));
            if (over != null) for (var b = 0; b < there.Length; b++)
                if (over[b] > Trace) { var i = goes.FindIndex(w => w.Bone == there[b]); if (i < 0) goes.Add(new(there[b], over[b])); else goes[i] = goes[i] with { Weight = MathF.Max(goes[i].Weight, over[b]) }; }
            bool Ours(string bone) => here != null && group.Contains(bone) || over != null && group.Contains(Opposite(bone));
            var own = weights[p].Where(w => !Ours(w.Bone)).ToArray();
            var held = gives == null ? [] : own.Where(w => !gives.Contains(w.Bone) && !(over != null && gives.Contains(Opposite(w.Bone)))).ToArray();
            MeshWeight[] takes = [.. own.Except(held)];
            if (takes.Sum(w => w.Weight) < Told)
                takes = here != null && round.TryGetValue(p, out var some1) && some1.Count > 0 ? [.. some1]
                    : over != null && round.TryGetValue(o.Of, out var some2) && some2.Count > 0 ? Turned([.. some2])! : takes;
            takes = [.. takes.Where(w => !Ours(w.Bone))];
            var room = MathF.Max(0f, 1f - held.Sum(w => w.Weight));
            var sum = goes.Sum(w => w.Weight);
            if (sum > room || takes.Length == 0 && sum > 0f) { var by = room / MathF.Max(sum, 1e-6f); goes = [.. goes.Select(w => w with { Weight = w.Weight * by })]; sum = room; }
            if (sum <= 0f && takes.Length == 0) continue;
            var left = takes.Sum(w => w.Weight);
            List<MeshWeight> all = [.. goes, .. held, .. takes.Select(w => w with { Weight = w.Weight / MathF.Max(left, 1e-6f) * (room - sum) })];
            // Four at most: what is dropped goes to its own kind, so that the share spread stays what it is.
            while (all.Count(w => w.Weight > 0f) > RigImporter.MaxInfluences)
            {
                var least = all.Where(w => w.Weight > 0f).MinBy(w => w.Weight);
                all.Remove(least);
                var kind = all.FindAll(w => w.Weight > 0f && Ours(w.Bone) == Ours(least.Bone));
                if (kind.Count == 0) kind = all;
                var size = kind.Sum(w => w.Weight);
                foreach (var w in kind.ToArray()) all[all.IndexOf(w)] = w with { Weight = w.Weight * (size + least.Weight) / size };
                cut++;
            }
            changed[p] = MeshFile.LerpWeights(weights[p], MeshFile.NormaliseWeights([.. all.Where(w => w.Weight > 0f)]), share);
        }
        foreach (var p in list)
            foreach (var (q, along, layer) in links[p])
                if (!layer && MathF.Abs(now[p].Sum() - (now.TryGetValue(q, out var its) ? its.Sum() : bones.Sum(b => Held(q, b)))) / MathF.Max(along, EdgeLeast) is var fall && fall > steep) (steep, spot) = (fall, at[p][0]);
        foreach (var p in list) if (!inside[p] && now[p].Sum() > Trace) most = MathF.Max(most, far[p]);
        var tells = $"{string.Join(", ", named.Select(MeshWhole.LastOf))} spread over {Of(list.Count, "places")}{(words.On("both") ? " on each side" : "")}, as far as {most * 100f:0.#} cm over the surface";
        if (spot >= 0) tells += FormattableString.Invariant($"; steepest {steep:0.#} % a centimetre, {Near([spot])}");
        if (list.Count(p => links[p].Exists(l => l.Layer)) is > 0 and var layers) tells += $"; {layers} of a layer go as the one on them";
        return tells;
    }

    // reach=0.16,down:0.02,front:0.2: so far, and another way another reach; between them a mean.
    private static (float All, List<(Vector3 To, float Much)> Ways) Reach(Words words)
    {
        var (all, ways) = (float.NaN, new List<(Vector3, float)>());
        foreach (var one in (words["reach"] ?? throw new ArtException($"`{words.Text}`: spread= needs reach=0.15: how far from where it goes over today, metres over the surface")).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = one.IndexOf(':');
            if (!Text.Number(one[(colon + 1)..], out var much) || much is < 0f or > 5f) throw new ArtException($"`{words.Text}`: `{one}`: reach= is metres, reach=0.16 or reach=0.16,down:0.02,front:0.2");
            if (colon < 0) all = much;
            else ways.Add((Choice.Direction(words.Text, one[..colon]), much));
        }
        return all > 0f ? (all, ways) : throw new ArtException($"`{words.Text}`: reach= begins with how far it goes where no way is named: reach=0.16,down:0.02");
    }

    // Who lies beside whom: along edges and across a face, and through a thin wall or a layer to what lies there. Not over a gap:
    // of an armpit's two sides each lies in front of the other, of a wall's behind it.
    private List<(int To, float Along, bool Layer)>[] Layered(int[] place, List<List<int>> at)
    {
        var links = new List<(int To, float Along, bool Layer)>[at.Count];
        for (var p = 0; p < links.Length; p++) links[p] = [];
        var known = new HashSet<(int, int)>();
        void Link(int p, int q, float along, bool layer)
        {
            if (p == q || !known.Add(MeshTopology.Key(p, q))) return;
            links[p].Add((q, along, layer));
            links[q].Add((p, along, layer));
        }
        MeshFace[] faces = [.. Mesh.Faces];
        var normals = new Vector3[at.Count];
        var cells = new Dictionary<(int, int, int), List<int>>();
        static int Cell(float x) => (int)MathF.Floor(x / 0.03f);
        for (var f = 0; f < faces.Length; f++)
        {
            if (!MeshFile.IsFaceUsable(faces[f], Mesh.Vertices.Count)) continue;
            var (v, area, box) = (faces[f].Vertices, Choice.Area(Mesh, faces[f]), Box.Empty);
            for (var i = 0; i < v.Length; i++)
            {
                normals[place[v[i]]] += area;
                box = box.With(Mesh.Vertices[v[i]]);
                for (var k = i + 1; k < v.Length; k++) Link(place[v[i]], place[v[k]], Vector3.Distance(Mesh.Vertices[v[i]], Mesh.Vertices[v[k]]), false);
            }
            for (var x = Cell(box.Min.X - LayerMost); x <= Cell(box.Max.X + LayerMost); x++)
                for (var y = Cell(box.Min.Y - LayerMost); y <= Cell(box.Max.Y + LayerMost); y++)
                    for (var z = Cell(box.Min.Z - LayerMost); z <= Cell(box.Max.Z + LayerMost); z++)
                        if (cells.TryGetValue((x, y, z), out var there)) there.Add(f); else cells[(x, y, z)] = [f];
        }
        for (var p = 0; p < at.Count; p++)
        {
            if (normals[p].LengthSquared() < 1e-20f) continue;
            var (here, way) = (Mesh.Vertices[at[p][0]], Vector3.Normalize(normals[p]));
            if (!cells.TryGetValue((Cell(here.X), Cell(here.Y), Cell(here.Z)), out var near)) continue;
            var (best, least, on) = (-1, LayerMost, Vector3.Zero);
            var beside = links[p].Where(l => !l.Layer).Select(l => l.To).ToHashSet();
            foreach (var f in near)
            {
                var v = faces[f].Vertices;
                if (v.Any(c => place[c] == p || beside.Contains(place[c]))) continue;
                var normal = Choice.Normal(Mesh, faces[f]);
                var alike = Vector3.Dot(normal, way);
                if (MathF.Abs(alike) < 0.5f) continue;
                foreach (var (i, j, k) in MeshImporter.Triangulate(Mesh.Vertices, v, normal))
                {
                    var q = Choice.OnTriangle(here, Mesh.Vertices[v[i]], Mesh.Vertices[v[j]], Mesh.Vertices[v[k]]);
                    var d = q - here;
                    if (d.Length() is var size && size >= least) continue;
                    // Straight over or under it, and with cloth between, not air.
                    if (size > 1e-4f && (MathF.Abs(Vector3.Dot(d, way)) < size * 0.8f || alike < 0f && Vector3.Dot(d, way) > 0f)) continue;
                    (best, least, on) = (f, size, q);
                }
            }
            if (best < 0) continue;
            // To the corner it lies nearest to: with the whole face it would even out what falls along it.
            Link(p, place[faces[best].Vertices.MinBy(v => Vector3.DistanceSquared(Mesh.Vertices[v], on))], least, true);
        }
        return links;
    }

    // Each free place the mean of those round it, nearer ones more, the others held: conjugate gradients.
    private static double[] Settle(List<(int To, float Along, bool Layer)>[] links, int[] free, List<int> list, Func<int, float> held)
    {
        var n = list.Count;
        var (x, r, d, m, a) = (new double[n], new double[n], new double[n], new double[n], new double[n]);
        static double Much((int To, float Along, bool Layer) l) => 1.0 / Math.Max(l.Along, EdgeLeast) * (l.Layer ? 4.0 : 1.0);
        for (var i = 0; i < n; i++)
            foreach (var l in links[list[i]]) { var c = Much(l); m[i] += c; if (free[l.To] < 0) r[i] += c * held(l.To); }
        double now = 0, first = 0;
        for (var i = 0; i < n; i++) { if (m[i] <= 0) m[i] = 1; d[i] = r[i] / m[i]; now += r[i] * d[i]; }
        first = now;
        for (var round = 0; round < 4 * n + 50 && now > first * 1e-14 && now > 1e-24; round++)
        {
            double along = 0;
            for (var i = 0; i < n; i++)
            {
                a[i] = m[i] * d[i];
                foreach (var l in links[list[i]]) if (free[l.To] is >= 0 and var k) a[i] -= Much(l) * d[k];
                along += d[i] * a[i];
            }
            if (along <= 0) break;
            var (step, next) = (now / along, 0.0);
            for (var i = 0; i < n; i++) { x[i] += step * d[i]; r[i] -= step * a[i]; next += r[i] * r[i] / m[i]; }
            for (var i = 0; i < n; i++) d[i] = r[i] / m[i] + next / now * d[i];
            now = next;
        }
        return x;
    }
}
