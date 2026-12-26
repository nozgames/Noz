//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a mesh's joints lie, in numbers: what `tube along=`, `near:` and a cut take, without a look.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class JointPlaces
{
    public static readonly Param Param = new("joints", ParamKind.List, "of these joints alone, by name (`*` at the end) or `all`, where they lie at rest; without it all but fingers and what swings");

    private const float Alike = 0.002f;

    // At rest, in the numbers of its file. A right one that mirrors its left is not said again.
    public static string Said(Model model, string[] asked)
    {
        var bones = model.Whole.Holder.Bones;
        var all = asked.Contains("all", StringComparer.OrdinalIgnoreCase);
        var byName = bones.DistinctBy(b => b.Name).ToDictionary(b => b.Name, StringComparer.Ordinal);
        bool Asked(MeshBone b) => all || asked.Any(a => MeshWhole.Fits(b.Name, a) || MeshWhole.Fits(MeshWhole.LastOf(b.Name), a));
        bool Small(MeshBone b) => MeshWhole.LastOf(b.Name) is var last && (last.StartsWith("Swing", StringComparison.OrdinalIgnoreCase) || Where.Said(b.Name) is var said && (said.EndsWith("finger", StringComparison.Ordinal) || said.EndsWith("thumb", StringComparison.Ordinal)));
        MeshBone[] its = [.. bones.Where(b => asked.Length > 0 ? Asked(b) : !Small(b))];
        if (its.Length == 0) throw new ArtException($"joints: `{model.Name}` has no `{string.Join(", ", asked)}`; it has {Look.Few([.. bones.Select(b => MeshWhole.LastOf(b.Name))], 60)}");

        var there = its.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        // A skeleton may stand a little beside its file's middle.
        float[] middles = [.. its.Where(b => b.Name.Contains("Left", StringComparison.Ordinal)).Select(b => byName.TryGetValue(b.Name.Replace("Left", "Right", StringComparison.Ordinal), out var o) ? (b.Head.X + o.Head.X) * 0.5f : float.NaN).Where(x => !float.IsNaN(x)).Order()];
        var middle = middles.Length > 0 ? middles[middles.Length / 2] : 0f;
        bool Mirrors(MeshBone b, MeshBone of) => Vector3.Distance(b.Head with { X = 2f * middle - b.Head.X }, of.Head) <= Alike;
        MeshBone? Twin(MeshBone b, string side, string other) => b.Name.Contains(side, StringComparison.Ordinal) && byName.TryGetValue(b.Name.Replace(side, other, StringComparison.Ordinal), out var twin) && there.Contains(twin.Name) && Mirrors(b, twin) ? twin : null;
        var mirrored = 0;
        var words = new List<string>();
        foreach (var b in its)
        {
            if (Twin(b, "Right", "Left") != null) { mirrored++; continue; }
            words.Add(FormattableString.Invariant($"{MeshWhole.LastOf(b.Name)} {b.Head.X:0.###},{b.Head.Y:0.###},{b.Head.Z:0.###}"));
        }
        var rest = asked.Length > 0 ? 0 : bones.Count - its.Length;
        return $"joints at rest, in its file's metres: {string.Join("  ", words)}{(mirrored > 0 ? FormattableString.Invariant($"; {mirrored} of the right side not named here mirror the left ones, about x = {middle:0.####}") : "")}{(rest > 0 ? $"; and {rest} of fingers or what swings: joints=all, or by name" : "")}";
    }
}
