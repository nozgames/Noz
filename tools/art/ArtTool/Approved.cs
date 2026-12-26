//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The finished ones a new one has to fit beside: art.cfg's
//
//      [approved]
//      characters = zebra, lion        a kind of thing, and those of it the user accepted
//      runs = zebra:run, lion:run@1a2b3c4, lion:trot*      the same for clips; @ the commit it was accepted in
//
//  A mesh is of the kind that has it, else of the one that has another from its folder, a mesh with bones of one with
//  bones; a head without any is held against the heads that the approved ones wear. What is unlike
//  them is told with both numbers and is no fault: limits are the game's own accepted work, never a
//  book's.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed record Measures(float Height, int Triangles, float Edge, float Smooth, Dictionary<string, float> Colours)
{
    public static Measures Of(Model model)
    {
        var box = Box.Empty;
        foreach (var p in model.BodyPoints()) box = box.With(p);
        var mesh = model.Body;
        var (triangles, smooth, whole) = (0, 0f, 0f);
        var edges = new List<float>();
        var colours = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var group in mesh.Groups)
        {
            if (group.Role is MeshRole.Collision or MeshRole.Shot) continue;
            foreach (var face in group.Faces)
            {
                if (!MeshFile.IsFaceUsable(face, mesh.Vertices.Count)) continue;
                triangles += face.Vertices.Length - 2;
                var area = Choice.Area(mesh, face).Length() * 0.5f;
                whole += area;
                if (mesh.DrawnSmooth(group, face)) smooth += area;
                colours[face.Gradient] = colours.GetValueOrDefault(face.Gradient) + area;
                for (var i = 0; i < face.Vertices.Length; i++) edges.Add(Vector3.Distance(mesh.Vertices[face.Vertices[i]], mesh.Vertices[face.Vertices[(i + 1) % face.Vertices.Length]]));
            }
        }
        foreach (var name in colours.Keys.ToArray()) colours[name] /= MathF.Max(whole, 1e-9f);
        edges.Sort();
        return new Measures(box.Size.Y, triangles, edges.Count > 0 ? edges[edges.Count / 2] : 0f, smooth / MathF.Max(whole, 1e-9f), colours);
    }
}

public static class Approved
{
    private const float Aside = 1.25f;                  // this far past the least and the most of them is still like them

    // The kinds of art.cfg with the names of each.
    public static Dictionary<string, string[]> Kinds(Game game)
    {
        var kinds = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in game.Art.GetKeys("approved"))
            kinds[kind] = [.. game.Art.GetString("approved", kind, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        return kinds;
    }

    // Of the clips, as `mesh:clip`: `*` stands for any part of a name, @revision for the one that was accepted.
    public static bool Has(Game game, string clip) => Kinds(game).Values.SelectMany(k => k).Any(n => n.Contains(':') && Fits(n, clip));

    public static bool Fits(string entry, string clip) => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(Split(entry).Clip, clip);

    public static (string Clip, string Revision) Split(string entry) => entry.LastIndexOf('@') is > 0 and var at ? (entry[..at], entry[at..]) : (entry, "");

    // Those a mesh is held against: `beside` names a kind or meshes; without it the mesh's own kind.
    // Itself is never one of them.
    public static string[] For(Studio studio, string file, string[] beside)
    {
        var kinds = Kinds(studio.Game);
        var names = beside.SelectMany(b => kinds.TryGetValue(b, out var of) ? of : [b]).ToArray();
        if (names.Length == 0)
        {
            var own = Path.GetFileNameWithoutExtension(file);
            var folder = Path.GetDirectoryName(Path.GetFullPath(file));
            names = kinds.Values.FirstOrDefault(k => k.Contains(own, StringComparer.OrdinalIgnoreCase)) ?? Alike();

            string[] Alike()
            {
                var there = kinds.Values.Select(k => k.Where(n => !n.Contains(':') && Here(studio.Game.Source(n, MeshFile.Extension))).Select(n => studio.Model(n, studio.Game.Root)).ToArray()).Where(k => k.Length > 0).ToArray();
                if (there.Length == 0) return [];
                var bones = studio.Model(file, studio.Game.Root).Rigged;
                if (there.Select(k => k.Where(m => m.Rigged == bones).Select(m => m.Name).ToArray()).FirstOrDefault(k => k.Length > 0) is { } same) return same;
                return bones ? [] : [.. there.SelectMany(k => k).SelectMany(m => m.Source.PropBindings).Where(p => !p.Mesh.IsRigged && Here(p.File)).Select(p => Path.GetFileNameWithoutExtension(p.File)).Distinct(StringComparer.OrdinalIgnoreCase)];
            }
            bool Here(string? f) => f != null && string.Equals(Path.GetDirectoryName(Path.GetFullPath(f)), folder, StringComparison.OrdinalIgnoreCase);
        }
        return [.. names.Where(n => !n.Contains(':') && !Path.GetFullPath(studio.Game.Mesh(n)).Equals(Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    // What is unlike them, each with both numbers.
    // One that is shaded round where the approved ones are lit by their planes looks clean only because nobody asks of its planes. "": it isn't so.
    public static string Round(Studio studio, Model model, string[] near, string from)
    {
        if (ByPlanes(model) || model.Source.OwnShading || model.Source.FaceCount == 0) return "";
        var those = near.Select(n => studio.Model(n, from)).Where(m => m.File != model.File).ToArray();
        return those.Length > 0 && those.Count(ByPlanes) * 2 > those.Length ? "its planes were not judged: it has no `island_normals`, which the approved ones have" : "";

        static bool ByPlanes(Model m) => m.Source.IslandNormals > 0f || m.Source.Groups.Any(g => g.IslandNormals > 0f);
    }

    public static List<string> Unlike(Measures it, IReadOnlyList<Measures> them)
    {
        var said = new List<string>();
        if (them.Count == 0) return said;
        Hold("height", m => m.Height, v => FormattableString.Invariant($"{v:0.00} m"), 0f);
        Hold("triangles", m => m.Triangles, v => FormattableString.Invariant($"{v:0}"), 0f);
        Hold("a middling edge", m => m.Edge * 100f, v => FormattableString.Invariant($"{v:0.#} cm"), 0.1f);
        Hold("shaded smooth", m => m.Smooth * 100f, v => FormattableString.Invariant($"{v:0} %"), 15f);
        Hold("colours", m => m.Colours.Count, v => FormattableString.Invariant($"{v:0}"), 1f);
        var foreign = it.Colours.Where(c => !them.Any(m => m.Colours.ContainsKey(c.Key))).OrderByDescending(c => c.Value).ToArray();
        if (foreign.Length > 0) said.Add($"gradients none of them has: {string.Join(", ", foreign.Take(4).Select(c => FormattableString.Invariant($"{c.Key} {c.Value * 100f:0} %")))}{(foreign.Length > 4 ? $" and {foreign.Length - 4} more" : "")}");
        return said;

        void Hold(string what, Func<Measures, float> of, Func<float, string> text, float slack)
        {
            var (least, most) = (them.Min(of), them.Max(of));
            var value = of(it);
            if (value >= least / Aside - slack && value <= most * Aside + slack) return;
            said.Add($"{what} {text(value)}, they {(text(least) == text(most) ? text(least) : $"{text(least)} to {text(most)}")}");
        }
    }
}
