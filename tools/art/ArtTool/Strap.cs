//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A band laid flat on a body along a drawn path: a backpack's strap, a sash, a holster's belt.
//
//      band along=0.06,1.42,-0.12:0.08,1.52,-0.04:0.09,1.48,0.09 wide=0.034 [off=0.012] [step=0.03] [over=<faces>] [ends=closed|open] [hang=on|off] [fade=0.1] to=strap gradient=cloth [both=on]
//
//  The places are only where it goes by: each is laid on the surface, and between two it follows that by itself. Flat across, its outside lies `off` over
//  what is under its two edges and is lifted where that stands out between them; its edges go down into the skin. Each corner is weighted as the skin right
//  under it. A plane ends where the path turns, so each is one even tone. It is closed underneath, for a pose lifts it off the skin. An end that hangs on a stiff piece
//  takes that one's bone and fades from it over `fade` (StrapEnds.cs).
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private void Strap(Words words)
    {
        const float Above = 0.03f, Reach = 0.08f, Turns = 30f;  // m: a ray begins so far out and looks so deep; degrees: a plane bends no more
        if (words.What.Count > 0) throw new ArtException($"`{words.Text}`: a band goes round a bone, `band LeftForeArm@0.85`, or along= places, not both");
        var name = words["to"] is { Length: > 0 } to ? to : throw new ArtException($"`{words.Text}`: band needs to=name, what its planes are called");
        var gradient = words["gradient"] ?? throw new ArtException($"`{words.Text}`: band needs gradient=");
        CheckGradient(words, gradient);
        var tone = words.Number("tone") ?? 0.5f;
        if (tone is < 0f or > 1f) throw new ArtException($"`{words.Text}`: tone={words["tone"]} is 0 to 1");
        if ((words["turns"] ?? words["sides"]) != null) throw new ArtException($"`{words.Text}`: turns= and sides= are a band's round a bone; along= takes step=, metres from row to row");
        var wide = words.Number("wide") ?? throw new ArtException($"`{words.Text}`: band needs wide=, in metres across it: wide=0.034");
        var (off, step) = (words.Number("off") ?? 0.01f, words.Number("step") ?? 0.03f);
        if (wide is < 0.002f or > 1f || off is < 0.0005f or > 0.2f) throw new ArtException($"`{words.Text}`: wide= and off= are in metres, 0.034 and 0.012 for a strap");
        if (step is < 0.003f or > 0.5f) throw new ArtException($"`{words.Text}`: step= is metres from row to row, 0.03");
        var closed = OneOf(words, "ends", "closed", "open") != "open";
        var fade = words.Number("fade") ?? 0.1f;
        if (fade is < 0f or > 1f) throw new ArtException($"`{words.Text}`: fade={words["fade"]} is metres from the end that hangs on a part, 0.1");
        var hangs = words["hang"] == null || words.On("hang");
        var given = words["along"]!.Split(':').Select(p => Three(p) ?? throw new ArtException($"`{words.Text}`: along={p} is not x,y,z")).ToArray();
        if (given.Length < 2) throw new ArtException($"`{words.Text}`: a path has two places at least, along=x,y,z:x,y,z");

        MeshFace[] all = [.. Mesh.Faces];
        // Not the strap that is made anew.
        var own = all.Select(f => f.Plane == name || f.Plane.StartsWith(name + "_", StringComparison.Ordinal)).ToArray();
        var ground = own.Select(o => !o).ToArray();
        if (words["over"] is { } over)
        {
            var on_ = new Words { Text = words.Text, Verb = words.Verb };
            on_.What.AddRange(Choice.Terms(over).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var named = Faces(on_);
            for (var f = 0; f < all.Length; f++) ground[f] &= named[f];
        }
        if (!ground.Contains(true)) throw new ArtException($"`{words.Text}`: there is nothing it could lie on");
        var tree = Tree(all, ground);

        // The skin as seen from outside: what faces that way, the farthest out within reach.
        (Vector3 At, int Face)? Under(Vector3 from, Vector3 way, float above = Above)
        {
            var (start, d) = (from + way * above, 0f);
            for (var n = 0; n < 16 && d < above + Reach && tree.Raycast(start - way * d, -way, above + Reach - d, out var hit, out var face, out var front); n++)
            {
                d += hit;
                if (front) return (start - way * d, face);
                d += 1e-4f;
            }
            return null;
        }
        Vector3 Normal(int f) => Choice.Normal(Mesh, all[f]);

        // On the skin: the places told, then half way between two, again and again.
        var path = new List<(Vector3 At, Vector3 Way, bool Told)>();
        foreach (var place in given)
        {
            var near = Choice.Nearest(Mesh, all, place, f => ground[f]);
            if (near.Distance > 0.05f) throw new ArtException(FormattableString.Invariant($"`{words.Text}`: {place.X:0.###},{place.Y:0.###},{place.Z:0.###} is {near.Distance * 100f:0.#} cm off {(words["over"] == null ? "the surface" : words["over"])}: a path lies on it; `look what=x,y,z` says what is where"));
            var way = Normal(near.Face);
            path.Add(Under(place, way) is { } on ? (on.At, Normal(on.Face), true) : (place, way, true));
        }
        for (var again = 0; again < 10; again++)
        {
            var next = new List<(Vector3 At, Vector3 Way, bool Told)> { path[0] };
            for (var i = 1; i < path.Count; i++)
            {
                var (a, b) = (path[i - 1], path[i]);
                if (Vector3.Distance(a.At, b.At) > step * 1.4f)
                {
                    var middle = (a.At + b.At) * 0.5f;
                    var way = a.Way + b.Way;
                    way = way.LengthSquared() > 0.05f ? Vector3.Normalize(way) : a.Way;
                    // The straight line goes through what lies between: from as far out as that may be.
                    next.Add(Under(middle, way, MathF.Max(Above, Vector3.Distance(a.At, b.At) * 0.5f)) is { } on ? (on.At, Normal(on.Face), false) : (middle, way, false));
                }
                next.Add(b);
            }
            if (next.Count == path.Count) break;
            path = next;
        }

        // Eased: no corner where a place was told, no wobble over an edge of the skin.
        var count = path.Count;
        var (at, out_) = (path.Select(p => p.At).ToArray(), path.Select(p => p.Way).ToArray());
        void Ease()
        {
            for (var pass = 0; pass < 3; pass++)
                out_ = [.. Enumerable.Range(0, count).Select(i => Vector3.Normalize(out_[Math.Max(i - 1, 0)] + out_[i] * 2f + out_[Math.Min(i + 1, count - 1)] is var sum && sum.LengthSquared() > 1e-4f ? sum : out_[i]))];
        }
        Ease();
        for (var pass = 0; pass < 4; pass++)
        {
            at = [.. Enumerable.Range(0, count).Select(i => i == 0 || i == count - 1 ? at[i] : Vector3.Lerp(at[i], (at[i - 1] + at[i + 1]) * 0.5f, path[i].Told ? 0.25f : 0.5f) is var p && Under(p, out_[i]) is { } on ? on.At : at[i])];
        }
        // An end that stops before the piece it runs at goes on into it.
        var ends = hangs ? Hangs(all, own, at[count / 2], (at[0], Vector3.Normalize(at[0] - at[1])), (at[^1], Vector3.Normalize(at[^1] - at[^2]))) : new HangsOn?[2];
        var (first, last) = (ends[0]?.To, ends[1]?.To);
        if (first is { } before) (at, out_, count) = ([before, .. at], [out_[0], .. out_], count + 1);
        if (last is { } after) (at, out_, count) = ([.. at, after], [.. out_, out_[^1]], count + 1);
        // The row past an end, and the one it goes on from.
        (int Row, int From)[] past = [.. first != null ? [(0, 1)] : Array.Empty<(int, int)>(), .. last != null ? [(count - 1, count - 2)] : Array.Empty<(int, int)>()];
        var (along, side) = (new Vector3[count], new Vector3[count]);
        for (var i = 0; i < count; i++)
        {
            along[i] = Vector3.Normalize(at[Math.Min(i + 1, count - 1)] - at[Math.Max(i - 1, 0)]);
            out_[i] = Vector3.Normalize(out_[i] - along[i] * Vector3.Dot(out_[i], along[i]));
            side[i] = Vector3.Cross(along[i], out_[i]);
        }

        // How high the skin stands under a place of it, over its path; none where there is none.
        float? High(Vector3 flat, Vector3 way) => Under(flat, way) is { } on ? Vector3.Dot(on.At - flat, way) : null;
        var (skin, top) = (new float[count, 2], new float[count, 2]);
        var middles = Enumerable.Range(0, count).Select(i => High(at[i], out_[i]) ?? 0f).ToArray();
        float? Edge(Vector3 flat, Vector3 way, float middle) => High(flat, way) is { } high && high < middle + 0.025f ? high : null;
        for (var i = 0; i < count; i++)
            for (var e = 0; e < 2; e++)
            {
                // Past the edge of what it lies on it hangs down no farther than it is wide.
                skin[i, e] = MathF.Max(Edge(at[i] + side[i] * (wide * (e - 0.5f)), out_[i], middles[i]) ?? middles[i], middles[i] - wide * 0.5f);
                top[i, e] = skin[i, e] + off;
            }
        // What stands up higher than it can lie over is a wall: it runs into that, as a strap into its pack.
        const int Fine = 5;
        const float Wall = 0.025f;
        var into = new HashSet<int>();
        for (var again = 0; again < 4; again++)
            for (var i = 0; i + 1 < count; i++)
            {
                if (past.Any(p => p.Row == i || p.Row == i + 1)) continue;
                var less = 0f;
                for (var u = 0; u < Fine; u++)
                    for (var v = 0; v < Fine; v++)
                    {
                        var (s, t) = (u / (Fine - 1f), v / (Fine - 1f));
                        var way = Vector3.Normalize(Vector3.Lerp(out_[i], out_[i + 1], s));
                        var here = Vector3.Lerp(Top(i, 0) * (1f - t) + Top(i, 1) * t, Top(i + 1, 0) * (1f - t) + Top(i + 1, 1) * t, s);
                        if (High(here, way) is not { } high) continue;
                        if (Vector3.Dot(here - Vector3.Lerp(at[i], at[i + 1], s), way) + high > off + Wall) into.Add(i); else less = MathF.Max(less, high + MathF.Min(off * 0.5f, 0.004f));
                    }
                if (less < 1e-5f) continue;
                for (var e = 0; e < 2; e++) { top[i, e] += less; top[i + 1, e] += less; }
            }
        foreach (var (row, of) in past) for (var e = 0; e < 2; e++) (skin[row, e], top[row, e]) = (skin[of, e], top[of, e]);
        Vector3 Top(int i, int e) => at[i] + side[i] * (wide * (e - 0.5f)) + out_[i] * top[i, e];

        var rows = Enumerable.Range(0, count).Select(i => Enumerable.Range(0, 2).Select(e =>
        {
            var low = at[i] + side[i] * (wide * (e - 0.5f)) + out_[i] * (skin[i, e] - Sunken);
            var held = Under(low, out_[i]) is { } on && Vector3.Distance(on.At, low) < Wall ? WeightsAt(all[on.Face], on.At) : Choice.Nearest(Mesh, all, low, f => ground[f]) is { Face: >= 0 } near ? WeightsAt(all[near.Face], low) : null;
            return (Low: low, High: Top(i, e), Held: held);
        }).ToArray()).ToArray();

        // At an end that hangs on another piece its bone alone, and evenly less of it along the strap.
        for (var n = 0; n < 2; n++)
        {
            if (ends[n] is not { } hung) continue;
            var far = 0f;
            for (var k = 0; k < count; k++)
            {
                var i = n == 0 ? k : count - 1 - k;
                if (k > 0) far += Vector3.Distance(at[i], at[n == 0 ? i - 1 : i + 1]);
                if (k > 0 && far >= fade) break;
                var t = fade > 0f ? 1f - far / fade : 1f;
                for (var e = 0; e < 2; e++) rows[i][e].Held = MeshFile.LerpWeights(rows[i][e].Held, [new MeshWeight(hung.Bone, 1f)], t * t * (3f - 2f * t));
            }
        }

        // Where it has turned so far, a new plane begins.
        var plane = new int[count - 1];
        var from = Vector3.Zero;
        for (var i = 0; i + 1 < count; i++)
        {
            var way = Vector3.Normalize(Vector3.Cross(rows[i][1].High - rows[i + 1][0].High, rows[i + 1][1].High - rows[i][0].High));
            if (Vector3.Dot(way, out_[i]) < 0f) way = -way;
            if (i == 0) { from = way; continue; }
            var turned = MathF.Acos(Math.Clamp(Vector3.Dot(way, from), -1f, 1f)) * (180f / MathF.PI) > Turns;
            plane[i] = plane[i - 1] + (turned ? 1 : 0);
            if (turned) from = way;
        }

        var part = words["part"];
        var like = part == null ? -1 : Array.LastIndexOf([.. Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? ""))], part);
        var edit = Begin();
        var middleX = MeshMiddle.Of(Mesh.Vertices);
        var faces = new List<int>(Make(p => p, w => w));
        if (words.On("both")) faces.AddRange(Make(p => p with { X = 2f * middleX - p.X }, Turned));
        var length = Enumerable.Range(1, count - 1).Sum(i => Vector3.Distance(at[i - 1], at[i]));
        var most = Enumerable.Range(0, count).Max(i => MathF.Max(top[i, 0] - skin[i, 0], top[i, 1] - skin[i, 1]));
        string End(int n) => ends[n] is not { } hung ? "" : FormattableString.Invariant($"; its {(n == 0 ? "start" : "end")} hangs on {hung.Name}, so there on {MeshWhole.LastOf(hung.Bone)} and less of it over {fade * 100f:0.#} cm (fade=, hang=off){(hung.To != null ? ", and was laid on till it is in it" : hung.Gap > 0f ? $", {hung.Gap * 100f:0.#} cm short of it and beside it: a place more in along=" : "")}");
        Commit(edit, faces, FormattableString.Invariant($"a band of {Of(count, "rows")} along {length * 100f:0.#} cm on the surface{(words.On("both") ? ", and its twin" : "")}: {Of(faces.Count, "faces")}, {off * 1000f:0.#} mm over what is under its edges{(into.Count > 0 ? $"; into what stands there near {string.Join(" and ", into.Order().Where(i => !into.Contains(i - 1)).Take(3).Select(i => FormattableString.Invariant($"{at[i].X:0.###},{at[i].Y:0.###},{at[i].Z:0.###}")))} (over=not:part:pack: only on the body)" : "")}{(most > off + 0.001f ? $", up to {most * 1000f:0.#} where that stands out between them" : "")}{End(0)}{End(1)}{(closed ? "" : "; open at its ends and underneath, which a pose may show")}; planes {Look.Few([.. faces.Select(edit.FacePlane).Distinct()], 8)}"));
        if (part != null && like < 0) IntoPart(words, part, faces.Count);

        int[] Make(Func<Vector3, Vector3> set, Func<MeshWeight[]?, MeshWeight[]?> held)
        {
            // Of each row: low and high of the one edge, high and low of the other.
            var at = rows.Select(r => new[] { New(r[0].Low, r[0].Held), New(r[0].High, r[0].Held), New(r[1].High, r[1].Held), New(r[1].Low, r[1].Held) }).ToArray();
            var planes = new Dictionary<string, List<int>>();
            // Its edges are called by whether they look to the body's middle.
            var inner = rows.Sum(r => MathF.Abs(r[0].High.X - middleX) - MathF.Abs(r[1].High.X - middleX)) < 0f ? 0 : 1;
            for (var i = 0; i + 1 < count; i++)
            {
                var (a, b, n) = (at[i], at[i + 1], plane[i] + 1);
                var up = set(at_(i) + out_[i]) - set(at_(i));
                var across = set(at_(i) + side[i]) - set(at_(i));
                Quad($"{name}_{n}", a[1], b[1], b[2], a[2], up);
                Quad($"{name}_{n}_{(inner == 0 ? "in" : "out")}", a[0], b[0], b[1], a[1], -across);
                Quad($"{name}_{n}_{(inner == 0 ? "out" : "in")}", a[2], b[2], b[3], a[3], across);
                if (closed) Quad($"{name}_{n}_under", a[3], b[3], b[0], a[0], -up);
            }
            if (closed)
            {
                Quad($"{name}_start", at[0][0], at[0][1], at[0][2], at[0][3], set(at_(0) - along[0]) - set(at_(0)));
                Quad($"{name}_end", at[^1][0], at[^1][1], at[^1][2], at[^1][3], set(at_(count - 1) + along[^1]) - set(at_(count - 1)));
            }
            foreach (var (its, those) in planes) MeshPlanes.Assign(edit, those, its, gradient, tone);
            return [.. planes.Values.SelectMany(p => p)];

            Vector3 at_(int i) => (rows[i][0].High + rows[i][1].High) * 0.5f;

            int New(Vector3 place, MeshWeight[]? weights)
            {
                var v = edit.AddVertex(Rounded(set(place)));
                edit.SetWeights(v, held(weights));
                return v;
            }

            // Bent, it is two, over the diagonal that lies farther out.
            void Quad(string plane, int a, int b, int c, int d, Vector3 way)
            {
                var (pa, pb, pc, pd) = (edit.Position(a), edit.Position(b), edit.Position(c), edit.Position(d));
                var normal = Vector3.Cross(pc - pa, pd - pb);
                if (Vector3.Dot(normal, way) < 0f) { (a, b, c, d) = (d, c, b, a); (pa, pb, pc, pd) = (pd, pc, pb, pa); normal = -normal; }
                normal = Vector3.Normalize(normal);
                var bent = Vector3.Dot(pa + pc - pb - pd, normal) * 0.5f;
                if (MathF.Abs(bent) < 0.0005f) { Face(plane, [a, b, c, d]); return; }
                if (bent > 0f) { Face(plane, [a, b, c]); Face(plane, [a, c, d]); }
                else { Face(plane, [a, b, d]); Face(plane, [b, c, d]); }
            }

            void Face(string plane, int[] corners)
            {
                var f = edit.AddFace(like, corners, [.. corners.Select(_ => tone)], after: false);
                edit.SetFacePlane(f, "");
                (planes.TryGetValue(plane, out var its) ? its : planes[plane] = []).Add(f);
            }
        }
    }
}
