//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh without bones that a body wears: a head, one of its moods, a helmet. By itself it is open where the body
//  goes on, and that is no fault when the body covers it. Who wears it: the one named, else one that holds it as a
//  prop, else one that holds another of its name up to the last _ (okapi_glad on the okapi that holds okapi_calm),
//  else one that holds an approved one of its kind.
//

using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial record Worn(Model Body, MeshWhole.Piece Piece)
{
    public static readonly Param Param = new("on", ParamKind.Text, "of a head or another mesh without bones: the body that wears it; an opening it covers is no fault (default: the one that holds it, or its like, in the game)");

    [GeneratedRegex(@"^\s*prop\s+""?([^""\s]+)""?\s+""([^""]+)""")]
    private static partial Regex Prop();

    // Null: nobody does.
    public static Worn? By(Studio studio, Model model, string? on, string from, IReadOnlyList<string> alike)
    {
        var stem = Stem(model.Name);
        if (on != null)
        {
            var body = studio.Model(on, from);
            var props = body.Source.PropBindings;
            var its = props.FirstOrDefault(p => Called(p.File) == model.Name) ?? props.FirstOrDefault(p => Stem(Called(p.File)) == stem) ?? props.FirstOrDefault(p => alike.Contains(Called(p.File), StringComparer.OrdinalIgnoreCase))
                ?? (props.Count == 1 ? props[0] : throw new ArtException($"on={on}: {(props.Count == 0 ? "it holds nothing, so nothing can be in a prop's place" : $"which of {string.Join(", ", props.Select(p => $"{p.Name} ({Called(p.File)})"))} is it to be in the place of? None is called like {model.Name}")}"));
            return Holding(body, its.Name);
        }
        var best = (Rank: 3, File: "", Prop: "");
        foreach (var file in studio.Game.Meshes().Order(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var (prop, held) in Held(studio, file))
            {
                var rank = held.Equals(model.Name, StringComparison.OrdinalIgnoreCase) ? 0 : Stem(held).Equals(stem, StringComparison.OrdinalIgnoreCase) ? 1 : alike.Contains(held, StringComparer.OrdinalIgnoreCase) ? 2 : 3;
                if (rank < best.Rank) best = (rank, file, prop);
            }
            if (best.Rank == 0) break;
        }
        return best.File.Length == 0 ? null : Holding(studio.Model(best.File, from), best.Prop);

        Worn? Holding(Model body, string prop)
        {
            var binding = body.Source.PropBindings.First(p => p.Name == prop);
            if (!MeshFile.SamePath(binding.File, model.File)) body = studio.Holding(body, binding, model.File);
            return body.Whole.Props.Where(p => p.Name == prop && p.Count == model.Source.FaceCount).Select(p => new Worn(body, p)).FirstOrDefault();
        }
    }

    // What a mesh holds, by the lines before its vertices: hundreds of files are asked.
    private static IEnumerable<(string Prop, string Mesh)> Held(Studio studio, string file)
    {
        using var lines = new StreamReader(studio.Drafts.Of(file).Current);
        while (lines.ReadLine() is { } line && !line.StartsWith("vertices", StringComparison.Ordinal))
            if (Prop().Match(line) is { Success: true } its) yield return (its.Groups[1].Value, Called(its.Groups[2].Value));
    }

    private static string Called(string file) => file.EndsWith(MeshFile.Extension, StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(file) : Path.GetFileName(file);
    private static string Stem(string name) => name.LastIndexOf('_') is > 0 and var at ? name[..at] : name;
}
