//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  weights <what> even=on: the same shares for all of a ring, so that a border or a hem round a limb bends in one line and not in teeth.
//  Of `ring:` each row has what most of it has; of anything else a place has what most of all that lie as far along the limb as it does have, each way round
//  counted alike. Beside what wasn't named it runs out, or a new step would stand where the old one was.
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private string Evened(Words words, int[] taken, int[] place, List<List<int>> at, float share, Dictionary<int, MeshWeight[]?> changed)
    {
        const int Ways = 12;                            // round the limb
        const float High = 0.015f, Out = 0.03f;         // m: what lies so near along the limb is one ring; so far it runs out
        MeshWeight[]? Own(int p) => Mesh.WeightsOf(at[p][0]);
        static MeshWeight[]? Mean(IEnumerable<(MeshWeight[]? Of, float Much)> all) =>
            MeshFile.NormaliseWeights([.. all.Where(a => a.Of != null).SelectMany(a => a.Of!.Select(w => w with { Weight = w.Weight * a.Much })).GroupBy(w => w.Bone).Select(g => new MeshWeight(g.Key, g.Sum(w => w.Weight))).OrderByDescending(w => w.Weight).Take(RigImporter.MaxInfluences)]);

        // What most of them have: a few that hang quite otherwise are what is to be mended, and don't draw the rest along.
        static MeshWeight[]? Common(MeshWeight[]?[] all)
        {
            var mean = Mean(all.Select(a => (a, 1f)));
            for (var n = 0; n < 12 && mean != null; n++) { var now = mean; mean = Mean(all.Select(a => (a, 1f / (1.02f - InCommon(a ?? [], now))))); }
            return mean;
        }

        if (_rows.Count > 0)
        {
            foreach (var row in _rows)
            {
                int[] its = [.. row.Vertices.Select(v => place[v]).Distinct()];
                var mean = Common([.. its.Select(Own)]);
                foreach (var p in its) changed[p] = MeshFile.LerpWeights(Own(p), mean, share);
            }
            return $"each of {Of(_rows.Count, "rings")} with the same shares all round";
        }

        var (near, middle, left) = (Blame.Near(Mesh, place, at.Count), MeshMiddle.Of(Mesh.Vertices), 0);
        var named = taken.ToHashSet();
        var limbs = new List<string>();
        foreach (var side in new[] { 1, -1 })
        {
            int[] its = [.. taken.Where(p => side > 0 ? Mesh.Vertices[at[p][0]].X >= middle : Mesh.Vertices[at[p][0]].X < middle)];
            if (its.Length == 0) continue;
            var round = LimbRound(words, its.SelectMany(p => at[p]));
            int[] on = [.. its.Where(p => (Own(p) ?? []).MaxBy(w => w.Weight) is { Bone: { } bone } && round.Limb.Contains(bone))];
            left += its.Length - on.Length;
            if (on.Length == 0) continue;
            limbs.Add(MeshWhole.LastOf(round.Chain[0]));
            var lies = on.Select(p => round.Line.Of(Mesh.Vertices[at[p][0]]) is var l ? (P: p, l.S, Way: (int)((MathF.Atan2(l.Y, l.X) / MathF.Tau + 1f) * Ways) % Ways) : default).OrderBy(l => l.S).ToArray();
            var rim = on.Where(p => near[p].Any(o => !named.Contains(o))).Select(p => Mesh.Vertices[at[p][0]]).ToArray();
            var much = lies.Select(l => rim.Length == 0 ? 1f : MathF.Min(rim.Min(r => Vector3.Distance(r, Mesh.Vertices[at[l.P][0]])) / Out, 1f)).ToArray();
            // A single ring by its points is all rim: whole.
            if (much.Max() < 0.5f) Array.Fill(much, 1f);
            var first = 0;
            for (var i = 0; i < lies.Length; i++)
            {
                while (lies[i].S - lies[first].S > High) first++;
                var ways = new List<(MeshWeight[]?, float)>[Ways];
                for (var j = first; j < lies.Length && lies[j].S - lies[i].S <= High; j++) (ways[lies[j].Way] ??= []).Add((Own(lies[j].P), 1.001f - MathF.Abs(lies[j].S - lies[i].S) / High));
                changed[lies[i].P] = MeshFile.LerpWeights(Own(lies[i].P), Common([.. ways.Where(w => w != null).Select(w => Mean(w))]), much[i] * much[i] * (3f - 2f * much[i]) * share);
            }
        }
        if (changed.Count == 0) throw Idle(words, "none of these hangs on the limb it lies round", null);
        return $"all that lies as far along {string.Join(" and ", limbs)} with the same shares{(left > 0 ? $"; {left} that hang elsewhere left as they are" : "")}";
    }

    // The limb these hang on: the line through its joints, its bones from the trunk outward, and all that hangs from the first of them.
    private (LimbLine Line, string[] Chain, HashSet<string> Limb) LimbRound(Words words, IEnumerable<int> vertices)
    {
        var bones = Bones;
        MeshBone Bone(string name) => bones.Find(b => b.Name == name)!;
        var sums = vertices.SelectMany(v => Mesh.WeightsOf(v) ?? []).GroupBy(w => w.Bone).Select(g => (Bone: g.Key, Sum: g.Sum(w => w.Weight))).OrderByDescending(g => g.Sum).ToArray();
        if (sums.Length == 0) throw new ArtException($"`{words.Text}`: these hang on no bone, so there is no limb: `weights` first");
        // From the bone most of it hangs on up to the trunk, a collar bone is of the trunk, and from there out.
        int Sided(MeshBone b) => Pairs.Side(Pairs.Find(b.Name));
        bool Collar(MeshBone b) => ClipNames.Canonical(b.Name).EndsWith("shoulder", StringComparison.Ordinal);
        if (Array.Find(sums, s => Sided(Bone(s.Bone)) != 0).Bone is not { } most) throw new ArtException($"`{words.Text}`: these hang most on {MeshWhole.LastOf(sums[0].Bone)}, which is of no limb: name what lies round an arm or a leg");
        var root = Bone(most);
        while (bones.Find(b => b.Name == root.Parent) is { } up && Sided(up) == Sided(root) && !Collar(up)) root = up;
        int Deep(MeshBone b, int n = 0) => n > 60 ? 0 : bones.Where(c => c.Parent == b.Name).Select(c => Deep(c, n + 1)).DefaultIfEmpty(0).Max() + 1;
        var its = new List<MeshBone> { root };
        while (its.Count < 8 && !HemCloth.Ends(ClipNames.Canonical(its[^1].Name)) && bones.Where(c => c.Parent == its[^1].Name && Sided(c) == Sided(root)).MaxBy(c => Deep(c)) is { } next && Vector3.Distance(next.Head, its[^1].Head) > 0.02f) its.Add(next);
        var limb = new HashSet<string>(StringComparer.Ordinal) { root.Name };
        for (var more = true; more;) { more = false; foreach (var b in bones) if (b.Parent != null && limb.Contains(b.Parent) && limb.Add(b.Name)) more = true; }
        var end = its[^1].Head + Vector3.Transform(Vector3.UnitY * its[^1].Length, MeshFile.BoneRestRotation(its[^1]));
        return (new LimbLine([.. its.Select(b => (b.Name, b.Head))], end), [.. its.Select(b => b.Name)], limb);
    }
}
