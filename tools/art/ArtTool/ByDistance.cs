//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  weights <what> to=LeftShoulder at=LeftArm by=8:.5,14:.28,17:0: a bone's share by the distance from a joint, in centimetres, eased from
//  one to the next and exactly nothing past the last. Set, not added: the same step again changes nothing.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private string ByDistance(Words words, string to, int[] taken, List<List<int>> at, Dictionary<int, MeshWeight[]?> changed)
    {
        const string Like = "to=LeftShoulder at=LeftArm by=8:.5,14:.28,17:0";
        if (words["at"] is not { } from) throw new ArtException($"`{words.Text}`: by= needs at=, the bone whose joint the distance is from, or a place x,y,z: {Like}");
        if (words["share"] != null) throw new ArtException($"`{words.Text}`: by= says the shares itself, so no share=");
        var set = Given(words, to);
        if (set.Length != 1) throw new ArtException($"`{words.Text}`: by= is for one bone: {Like}");
        var steps = words["by"]!.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(one => one.Split(':') is [var far, var much] && Text.Number(far, out var cm) && Text.Number(much, out var share) && cm >= 0f && share is >= 0f and <= 1f
            ? (Far: cm * 0.01f, Share: share) : throw new ArtException($"`{words.Text}`: `{one}` is no distance in centimetres and share, 8:.5")).ToArray();
        if (steps.Length == 0 || steps.Zip(steps.Skip(1)).Any(s => s.Second.Far <= s.First.Far)) throw new ArtException($"`{words.Text}`: by= goes outward, each distance more than the one before it: {Like}");
        var (joint, where) = Three(from) is { } spot ? (spot, from) : (Bones.Find(b => b.Name == Given(words, from)[0].Bone)!.Head, $"{MeshWhole.LastOf(Given(words, from)[0].Bone)}'s joint");
        var (bone, name) = (set[0].Bone, MeshWhole.LastOf(set[0].Bone));
        var up = Bones.Find(b => b.Name == bone)!.Parent;
        float Share(float far)
        {
            if (far <= steps[0].Far) return steps[0].Share;
            for (var i = 1; i < steps.Length; i++)
                if (far <= steps[i].Far) return (far - steps[i - 1].Far) / (steps[i].Far - steps[i - 1].Far) is var t ? float.Lerp(steps[i - 1].Share, steps[i].Share, t * t * (3f - 2f * t)) : 0f;
            return 0f;
        }
        var (within, freed, lone) = (0, 0, new List<int>());
        foreach (var p in taken)
        {
            var own = Mesh.WeightsOf(at[p][0]) ?? [];
            var share = Share(Vector3.Distance(Mesh.Vertices[at[p][0]], joint));
            var had = own.Where(w => w.Bone == bone).Sum(w => w.Weight);
            if (MathF.Abs(had - share) < 1e-4f) { if (share > 0f) within++; continue; }
            // What hangs on nothing else goes back to the bone before it.
            var rest = MeshFile.NormaliseWeights([.. own.Where(w => w.Bone != bone && w.Weight > 0f).OrderByDescending(w => w.Weight).Take(RigImporter.MaxInfluences - 1)]) ?? (up != null ? [new MeshWeight(up, 1f)] : null);
            if (rest == null) { lone.Add(at[p][0]); continue; }
            if (share > 0f) within++; else freed++;
            changed[p] = share <= 0f ? rest : MeshFile.LerpWeights(rest, set, share);
        }
        if (within + freed == 0) throw new ArtException(FormattableString.Invariant($"`{words.Text}`: none of them lies within {steps[^1].Far * 100f:0.#} cm of {where}, the nearest is {taken.Min(p => Vector3.Distance(Mesh.Vertices[at[p][0]], joint)) * 100f:0.#} cm from it"));
        if (lone.Count > 0) Doubts.Add($"{Steps.Of(lone.Count, "vertices")} hang on {name} alone, which hangs on no bone, and stay: {Near(lone)}");
        return FormattableString.Invariant($"hold of {name} by their distance from {where}: {string.Join(", ", steps.Select(s => FormattableString.Invariant($"{s.Share:0.##} at {s.Far * 100f:0.#} cm")))}, {within} of them within that{(freed > 0 ? $"; {freed} farther off held some and hold nothing of it now" : "")}");
    }
}
