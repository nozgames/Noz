//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  weights joint=LeftForeArm rows=.07,.25,.5,.75,.93: how much of the rows of edges round a hinge hangs on its bone, a share a row,
//  the rows before the joint as well as those after it. The rows are looked for (LimbRow) and told with their distance; what lies
//  between two of them, or over them, takes the share of its place.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float Halfway = 0.5f;                 // so far along each of the two bones rows are looked for
    private const float Clear = 0.005f;                 // m: another layer's row lies past the last one, not beside it

    private void WeighJoint(Words words)
    {
        foreach (var other in words.Options.Keys) if (!new[] { "joint", "rows", "both" }.Contains(other, StringComparer.OrdinalIgnoreCase)) throw new ArtException($"`{words.Text}`: {other}= does not go with joint=, which takes rows= and both=");
        if (Bones.Count == 0) throw new ArtException($"`{words.Text}`: it has no bones");
        var shares = (words["rows"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => Text.Number(s, out var n) && n is >= 0f and <= 1f ? n : throw new ArtException($"`{words.Text}`: rows= is a share a row, 0 to 1, how much of it hangs on the joint's bone: rows=.07,.25,.5,.75,.93")).ToArray();
        if (shares.Length is 0 or > 12 || shares.Zip(shares.Skip(1)).Any(s => s.Second <= s.First)) throw new ArtException($"`{words.Text}`: rows= is one to twelve shares, each more than the one before it: rows=.07,.25,.5,.75,.93");
        HashSet<int>? only = null;
        if (words.What.Count > 0) { Faces(words, out var vertices); only = [.. vertices]; }

        var bone = Given(words, words["joint"]!)[0].Bone;
        string[] joints = [bone];
        if (words.On("both")) joints = Opposite(bone) is var other && other != bone ? [bone, other] : throw new ArtException($"`{words.Text}`: {MeshWhole.LastOf(bone)} has no pair on the other side, so not both");
        var at = new List<List<int>>();
        var place = Blame.Weld(Mesh, at);
        var (changed, told) = (new Dictionary<int, MeshWeight[]?>(), new List<string>());
        // Two hips reach over the middle into one another's leg: each has its own side, and both what lies on the middle.
        var middle = MeshMiddle.Of(Mesh.Vertices);
        foreach (var joint in joints)
        {
            var side = Bones.Find(b => b.Name == joint)!.Head.X - middle;
            told.Add(Across(words, joint, shares, place, at, joint == bone ? only : null, words.On("both") && MathF.Abs(side) > OnMiddle ? v => (Mesh.Vertices[v].X - middle) * MathF.Sign(side) >= -OnMiddle : _ => true, changed));
        }
        if (words.On("both")) foreach (var p in changed.Keys.Where(p => MathF.Abs(Mesh.Vertices[at[p][0]].X - middle) <= OnMiddle).ToArray()) changed[p] = Halved(changed[p]);
        Mesh = Mesh.WithWeights(changed.SelectMany(c => at[c.Key].Select(v => (v, c.Value))).ToDictionary(c => c.v, c => c.Value));
        var its = changed.Keys.SelectMany(p => at[p]).ToHashSet();
        _last = Numbers([.. Mesh.Faces.Select(f => f.Vertices.Any(its.Contains))]);
        Said.Add(string.Join("; ", told));
    }

    private string Across(Words words, string joint, float[] shares, int[] place, List<List<int>> at, HashSet<int>? only, Func<int, bool> beside, Dictionary<int, MeshWeight[]?> changed)
    {
        var bone = Bones.Find(b => b.Name == joint)!;
        var name = MeshWhole.LastOf(joint);
        var up = Bones.Find(b => b.Name == bone.Parent) ?? throw new ArtException($"`{words.Text}`: {name} hangs on no bone, so there is no joint");
        static Vector3 Way(MeshBone b) => Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(b));
        // Where the bone before it runs elsewhere (a hip), its own way goes on backwards.
        var (after, before) = (Way(bone), Way(up));
        if (Vector3.Distance(up.Head + before * up.Length, bone.Head) > 0.2f * up.Length || Vector3.Dot(before, after) < 0.2f) before = after;
        var across = Vector3.Normalize(before + after);
        float Along(Vector3 p) => Vector3.Dot(p - bone.Head, across);

        // Every row there is, the flattest first: what shares a corner with one that is taken is a way between two rows.
        var mesh = Named();
        var (back, on) = (Halfway * up.Length, Halfway * bone.Length);
        var step = MathF.Max((back + on) / 60f, 0.002f);
        var found = new List<LimbRow>();
        for (var d = -back; d <= on; d += step) found.AddRange(LimbRow.Cut(mesh, bone, bone.Head + (d < 0f ? before : after) * d, d < 0f ? before : after));
        var (rows, used) = (new List<(LimbRow Row, float At)>(), new HashSet<int>());
        foreach (var row in found.OrderBy(r => r.Off))
        {
            int[] places = [.. row.Vertices.Select(v => place[v]).Distinct()];
            if (places.Any(used.Contains)) continue;
            used.UnionWith(places);
            rows.Add((row, row.Vertices.Take(row.Count).Average(v => Along(Mesh.Vertices[v]))));
        }

        // The layer with the most of them gives the measure; what lies over it, or between two rows, has the share of its place there.
        var piece = Pieces(place, at.Count);
        var main = rows.GroupBy(r => piece[place[r.Row.Vertices[0]]]).OrderByDescending(g => g.Count()).FirstOrDefault()?.OrderBy(r => r.At).ToArray() ?? [];
        // An arm that ends under its glove: past its last row the glove's go on.
        if (main.Length > 0) main = [.. rows.Where(r => r.At < main[0].At - Clear || r.At > main[^1].At + Clear).Concat(main).OrderBy(r => r.At)];
        string Listed(IEnumerable<(LimbRow Row, float At)> of) => string.Join(", ", of.Select(r => FormattableString.Invariant($"{r.At * 100f:0.0}")));
        var nearest = main.Length == 0 ? -1 : Enumerable.Range(0, main.Length).MinBy(i => MathF.Abs(main[i].At));
        var first = shares.Length % 2 == 1 ? nearest - shares.Length / 2 : main.Count(r => r.At < 0f) - shares.Length / 2;
        if (nearest < 0 || first < 0 || first + shares.Length > main.Length)
            throw new ArtException($"`{words.Text}`: {shares.Length} rows round {name}'s joint are wanted, as many before it as after it, and there are {main.Length}{(main.Length > 0 ? $", at {Listed(main)} cm from it" : "")}: fewer shares, or a row more with `cut bone:{name} across=x at=..`");
        var taken = main[first..(first + shares.Length)];
        if (shares.Length % 2 == 1 && shares.Length > 1 && MathF.Abs(main[nearest].At) > 0.25f * (taken[^1].At - taken[0].At) / (shares.Length - 1))
            Doubts.Add(FormattableString.Invariant($"no row lies on {name}'s joint, the middle one is {main[nearest].At * 100f:0.0} cm from it: the bend sits there. An even number of shares lies round the joint alike"));

        var exact = new Dictionary<int, float>();
        for (var i = 0; i < taken.Length; i++) foreach (var v in taken[i].Row.Vertices) exact[place[v]] = shares[i];
        float Of(float d)
        {
            if (d <= taken[0].At) return shares[0];
            for (var i = 1; i < taken.Length; i++) if (d <= taken[i].At) return float.Lerp(shares[i - 1], shares[i], (d - taken[i - 1].At) / MathF.Max(taken[i].At - taken[i - 1].At, 1e-6f));
            return shares[^1];
        }
        // How far a place is from the limb's middle line, bent at the joint.
        float Aside(Vector3 p)
        {
            var off = p - bone.Head;
            return MathF.Min((off - after * MathF.Max(Vector3.Dot(off, after), 0f)).Length(), (off - before * MathF.Min(Vector3.Dot(off, before), 0f)).Length());
        }
        var wide = 1.8f * taken.Max(r => r.Row.Vertices.Max(v => Aside(Mesh.Vertices[v])));
        var (set, evened, others) = (0, 0, 0);
        for (var p = 0; p < at.Count; p++)
        {
            var here = Mesh.Vertices[at[p][0]];
            var own = Mesh.WeightsOf(at[p][0]) ?? [];
            if (only != null && !at[p].Exists(only.Contains) || own.Length == 0 || !beside(at[p][0])) continue;
            var (its, d) = (own.Where(w => w.Bone == joint).Sum(w => w.Weight), Along(here));
            var both = its + own.Where(w => w.Bone == up.Name).Sum(w => w.Weight);
            var row = exact.TryGetValue(p, out var share);
            if (!row && (both < 0.5f || d < -back || d > on || Aside(here) > wide) || both <= 0f) continue;
            if (!row) share = Of(d);
            // Past the rows only what would go back again: nothing there hangs more on the far bone than the row beside it.
            var outside = !row && (d < taken[0].At || d > taken[^1].At);
            if (outside && (d < taken[0].At ? its <= share * both + 0.001f : its >= share * both - 0.001f)) continue;
            if (outside) evened++; else set++;
            if (both < 0.95f) others++;
            changed[p] = MeshFile.NormaliseWeights([.. own.Where(w => w.Bone != joint && w.Bone != up.Name), .. new MeshWeight[] { new(up.Name, both * (1f - share)), new(joint, both * share) }.Where(w => w.Weight > 0f)]);
        }
        return $"{name}: rows at {Listed(taken)} cm from the joint hold {string.Join(", ", shares.Select(s => FormattableString.Invariant($"{s:0.##}")))} of it, the rest {MeshWhole.LastOf(up.Name)}, {Steps.Of(set, "vertices")}"
            + (evened > 0 ? $"; {evened} beyond them held more of the other bone than the last row and are as that" : "") + (others > 0 ? $"; {others} keep what they have of other bones" : "");
    }

    // Which places hang together by faces.
    private int[] Pieces(int[] place, int count)
    {
        int[] up = [.. Enumerable.Range(0, count)];
        int Root(int p) { while (up[p] != p) p = up[p] = up[up[p]]; return p; }
        foreach (var face in Mesh.Faces.Where(f => MeshFile.IsFaceUsable(f, place.Length)))
            foreach (var v in face.Vertices) up[Root(place[v])] = Root(place[face.Vertices[0]]);
        return [.. Enumerable.Range(0, count).Select(Root)];
    }
}
