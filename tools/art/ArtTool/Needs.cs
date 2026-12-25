//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game needs of a mesh to use it (art.cfg [needs zebra*]): bones it looks up, sockets, clips, colours it replaces, the
//  files that belong to it. A new character can look finished and still lack one of these; `check` says which.
//

using System.IO.Enumeration;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Needs
{
    private const string Section = "needs ";
    private static readonly string[] Lists = ["parts", "bones", "sockets", "props", "clips", "gradients", "planes", "corners", "meshes"], Ranges = ["triangles", "height"];

    // In words, one an entry; empty: nothing is missing, or the game says nothing of such a name. The last section that fits holds.
    public static List<string> Lacks(Studio studio, Model model)
    {
        var (game, lacks) = (studio.Game, new List<string>());
        var name = model.Name;
        if (game.Art.GetGroups().LastOrDefault(g => g.StartsWith(Section, StringComparison.OrdinalIgnoreCase) && g[Section.Length..].Split(',', StringSplitOptions.TrimEntries).Any(p => FileSystemName.MatchesSimpleExpression(p, name))) is not { } section) return lacks;
        if (game.Art.GetKeys(section).Except(Lists.Concat(Ranges), StringComparer.OrdinalIgnoreCase).ToArray() is { Length: > 0 } unknown)
            throw new ArtException($"art.cfg [{section}]: `{unknown[0]}` is none of {string.Join(", ", Lists.Concat(Ranges))}");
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
        return lacks;
    }
}
