//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game needs of a mesh to use it (art.cfg [needs zebra*]): bones it looks up, sockets, clips, colours it replaces, the
//  files that belong to it. A new character can look finished and still lack one of these; `check` says which.
//

using System.IO.Enumeration;
using System.Numerics;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Needs
{
    private const string Section = "needs ";
    private static readonly string[] Lists = ["parts", "bones", "sockets", "props", "clips", "gradients", "planes", "corners", "meshes"], Ranges = ["triangles", "height"];
    private const string Mix = "mix", Reach = "reach";  // where bones may share a corner; how far from its joint one may hold any

    // The meshes that belong to it and are there: `meshes = {name}_calm` ...
    public static string[] Meshes(Game game, string name) =>
        Of(game, name) is { } section ? [.. game.Art.GetString(section, "meshes", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => n.Replace("{name}", name)).Where(n => game.Source(n, MeshFile.Extension) != null)] : [];

    private static string? Of(Game game, string name) =>
        game.Art.GetGroups().LastOrDefault(g => g.StartsWith(Section, StringComparison.OrdinalIgnoreCase) && g[Section.Length..].Split(',', StringSplitOptions.TrimEntries).Any(p => FileSystemName.MatchesSimpleExpression(p, name)));

    // In words, one an entry; empty: nothing is missing, or the game says nothing of such a name. The last section that fits holds.
    public static List<string> Lacks(Studio studio, Model model)
    {
        var (game, lacks) = (studio.Game, new List<string>());
        var name = model.Judged;
        if (Of(game, name) is not { } section) return lacks;
        if (game.Art.GetKeys(section).Except([.. Lists, .. Ranges, Mix, Reach], StringComparer.OrdinalIgnoreCase).ToArray() is { Length: > 0 } unknown)
            throw new ArtException($"art.cfg [{section}]: `{unknown[0]}` is none of {string.Join(", ", [.. Lists, .. Ranges, Mix, Reach])}");
        var (source, whole) = (model.Source, model.Whole.Mesh);
        foreach (var key in Lists)
        {
            if (game.Art.GetString(section, key, "") is not { Length: > 0 } text) continue;
            string[] there = key switch
            {
                "parts" => [.. whole.Groups.Where(g => g.Faces.Count > 0).Select(g => g.Part ?? "")],
                "bones" => [.. source.Bones.SelectMany(b => new[] { b.Name, MeshWhole.LastOf(b.Name) })],
                "sockets" => [.. source.Sockets.Select(s => s.Name)],
                "props" => [.. model.Props],
                "clips" => [.. model.Clips],
                "gradients" => [.. whole.Faces.Select(f => f.Gradient).Distinct()],
                "planes" => [.. whole.Faces.Select(f => f.Plane).Distinct()],
                "corners" => [.. whole.VertexNames],
                _ => [],
            };
            string[] missing = [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => n.Replace("{name}", name)).Where(n => key == "meshes" ? game.Source(n, MeshFile.Extension) == null : !there.Any(t => FileSystemName.MatchesSimpleExpression(n, t)))];
            if (missing.Length > 0) lacks.Add($"{(missing.Length > 1 ? key : key == "meshes" ? "mesh" : key[..^1])} {string.Join(", ", missing)}");
        }
        foreach (var key in Ranges)
        {
            if (game.Art.GetString(section, key, "") is not { Length: > 0 } text) continue;
            var ends = text.Split("..");
            if (ends.Length != 2 || !Text.Number(ends[0], out var least) || !Text.Number(ends[1], out var most)) throw new ArtException($"art.cfg [{section}] {key}: `{text}` is no range, as {(key == "height" ? "1.7..2.0" : "4000..24000")}");
            var measure = Measures.Of(model);
            var has = key == "height" ? measure.Height : measure.Triangles;
            if (has < least || has > most) lacks.Add(FormattableString.Invariant($"{key} {has:0.##} is not {text}"));
        }
        foreach (var rule in game.Art.GetString(section, Mix, "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) lacks.AddRange(Mixed(source, rule, section));
        foreach (var rule in game.Art.GetString(section, Reach, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) lacks.AddRange(Reached(source, rule, section));
        return lacks;
    }

    // What an edit broke of it: a rule the older one kept, or broke at fewer places. In words, one an entry.
    public static string[] Newly(Studio studio, Model before, Model after)
    {
        // A rule stands before its colon, what lies wrong by it after; a list of names has none.
        static (string Rule, int Many) Of(string said) => said.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at ? (said[..at], Regex.Match(said[at..], @"(\d+) vertices") is { Success: true } many ? int.Parse(many.Groups[1].Value) : 0) : (said, 0);
        if (Lacks(studio, after) is not { Count: > 0 } now) return [];
        var was = Lacks(studio, before).Select(Of).ToArray();
        return [.. now.Where(l => Of(l) is var its && !Array.Exists(was, w => w.Rule == its.Rule && w.Many >= its.Many))];
    }

    // `LeftArm.. | Spine* within 0.17 of LeftArm`: a corner that hangs on bones of both lies so near that joint, or is named.
    // A game that shows an arm without its body cuts there. `LeftArm..`: it and all under it; `*`: every other bone. Any share counts: what holds a hundredth tears as well.
    private static IEnumerable<string> Mixed(MeshFile mesh, string rule, string section)
    {
        if (Regex.Match(rule, @"^(.+?)\s*\|\s*(.+?)\s+within\s+([0-9.]+)\s+of\s+(\S+)$", RegexOptions.CultureInvariant) is not { Success: true } its || !Text.Number(its.Groups[3].Value, out var within))
            throw new ArtException($"art.cfg [{section}] mix: `{rule}` is no rule, as LeftArm.. | Spine* within 0.17 of LeftArm");
        var (one, other) = (Bones(mesh, its.Groups[1].Value), Bones(mesh, its.Groups[2].Value));
        other.ExceptWith(one);
        var joint = mesh.Bones.Find(b => Is(b, its.Groups[4].Value));
        if (joint == null || one.Count == 0 || other.Count == 0) { yield return $"mix {rule}: it has no such bones"; yield break; }
        var wrong = new List<(int Vertex, float Off, bool Other)>();
        for (var v = 0; v < mesh.Vertices.Count; v++)
            if (mesh.WeightsOf(v) is { } weights && weights.Where(w => one.Contains(w.Bone)).Sum(w => w.Weight) is var much && much > 0f && weights.Where(w => other.Contains(w.Bone)).Sum(w => w.Weight) > 0f
                && Vector3.Distance(mesh.Vertices[v], joint.Head) is var off && off > within) wrong.Add((v, off, much < 0.5f));
        if (wrong.Count > 0) yield return FormattableString.Invariant($"mix {rule}: {wrong.Count} vertices hang on both and lie up to {wrong.Max(w => w.Off):0.###} from it. Each to what it hangs on most: `{string.Join("; ", wrong.GroupBy(w => w.Other).OrderBy(g => g.Key).Select(g => Off([.. g.Select(w => w.Vertex)], g.Key ? one : other)))}`");

        // Only the bones that hold any of them: a hand has twenty.
        string Off(int[] its, HashSet<string> bones) =>
            $"weights vertices:{string.Join(',', its)} without={string.Join(',', its.SelectMany(v => mesh.WeightsOf(v)!).Where(w => bones.Contains(w.Bone)).Select(w => MeshWhole.LastOf(w.Bone)).Distinct().Order(StringComparer.Ordinal))}";
    }

    // `*Shoulder 0.17`: such a bone holds nothing, however little of it, farther from its joint than that.
    private static IEnumerable<string> Reached(MeshFile mesh, string rule, string section)
    {
        if (Regex.Match(rule, @"^(\S+)\s+([0-9.]+)$", RegexOptions.CultureInvariant) is not { Success: true } its || !Text.Number(its.Groups[2].Value, out var most))
            throw new ArtException($"art.cfg [{section}] reach: `{rule}` is no rule, as LeftShoulder 0.17, RightShoulder 0.17");
        var bones = Bones(mesh, its.Groups[1].Value);
        if (bones.Count == 0) { yield return $"reach {rule}: it has no such bone"; yield break; }
        foreach (var bone in mesh.Bones.Where(b => bones.Contains(b.Name)))
        {
            var far = new List<(int Vertex, float Off, float Share)>();
            for (var v = 0; v < mesh.Vertices.Count; v++)
                if ((mesh.WeightsOf(v) ?? []).Where(w => w.Bone == bone.Name).Sum(w => w.Weight) is var share && share > 0f && Vector3.Distance(mesh.Vertices[v], bone.Head) is var off && off > most) far.Add((v, off, share));
            if (far.Count == 0) continue;
            var name = MeshWhole.LastOf(bone.Name);
            // What hangs on it alone has nothing else to go to: the bone it hangs from.
            var steps = far.GroupBy(f => f.Share > 0.999f).OrderBy(g => g.Key).Select(g => $"weights vertices:{string.Join(',', g.Select(f => f.Vertex))} {(g.Key ? $"to={(bone.Parent is { Length: > 0 } parent ? MeshWhole.LastOf(parent) : "<bone>")}" : $"without={name}")}");
            yield return FormattableString.Invariant($"reach {name} {most:0.###}: it holds {far.Min(f => f.Share) * 100f:0.#} to {far.Max(f => f.Share) * 100f:0.#} % of {far.Count} vertices farther from its joint, up to {far.Max(f => f.Off):0.###}. To the others there: `{string.Join("; ", steps)}`");
        }
    }

    private static bool Is(MeshBone bone, string name) => FileSystemName.MatchesSimpleExpression(name, bone.Name) || FileSystemName.MatchesSimpleExpression(name, MeshWhole.LastOf(bone.Name));

    private static HashSet<string> Bones(MeshFile mesh, string names)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var all = name.EndsWith("..", StringComparison.Ordinal);
            foreach (var bone in mesh.Bones.Where(b => Is(b, all ? name[..^2] : name))) found.Add(bone.Name);
            // A bone stands before those under it only as a rule: until nothing more comes.
            for (var more = all; more;)
            {
                more = false;
                foreach (var bone in mesh.Bones) if (bone.Parent != null && found.Contains(bone.Parent)) more |= found.Add(bone.Name);
            }
        }
        return found;
    }
}
