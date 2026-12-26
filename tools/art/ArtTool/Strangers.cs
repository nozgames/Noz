//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check <mesh> since=<another mesh>: for a body that was made out of another. Two that have next to nothing in common did not come out of each
//  other, and a list of what "changed" from the one to the other says nothing of either: each is told by itself then.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Strangers
{
    private const float Points = 0.1f, Planes = 0.34f;  // less than so much of both in common: strangers. A body made out of another and moved all over keeps its planes' names

    // null: they have to do with each other, or no other mesh is asked for.
    public static Answer? Told(Studio studio, Args args, string[] names)
    {
        if (args.Text("since") is not { Length: > 0 } since || since == "whole" || since.Contains('@') || !Since.IsMesh(studio, since)) return null;
        var other = studio.Model(since, args.From);
        var strange = names.Where(n => !n.Contains('@') && studio.Model(n, args.From, args) is var model && model.File != other.File && Apart(model.Source, other.Source)).ToArray();
        if (strange.Length == 0) return null;
        var (text, answers, rest) = (new StringBuilder(), new List<Answer>(), names.Except(strange).ToArray());
        if (rest.Length > 0) answers.Add(Check.Run(studio, args.With("mesh", rest)));
        text.Append($"{Look.Few(strange)} and {since} are meshes of their own, neither made out of the other: next to none of their points and planes are the same. So nothing is held against the other, each by itself:\n");
        foreach (var one in strange.Append(since)) answers.Add(Check.Run(studio, args.Without("since").With("mesh", one)));
        var all = new Answer { Text = text + string.Join('\n', answers.Select(a => a.Text)), Failed = answers.TrueForAll(a => a.Failed), Code = answers.Max(a => a.Code) };
        all.Pictures.AddRange(answers.SelectMany(a => a.Pictures));
        return all;
    }

    public static bool Apart(MeshFile mesh, MeshFile other)
    {
        if (mesh.Vertices.Count == 0 || other.Vertices.Count == 0) return false;
        var there = other.Vertices.Select(Key).ToHashSet();
        if (mesh.Vertices.Count(v => there.Contains(Key(v))) >= Points * mesh.Vertices.Count) return false;
        var planes = other.Faces.Select(f => f.Plane).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
        string[] its = [.. mesh.Faces.Select(f => f.Plane).Where(p => p.Length > 0).Distinct()];
        return its.Count(planes.Contains) < Planes * Math.Max(its.Length, 1);
    }

    private static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 1e3f), (int)MathF.Round(p.Y * 1e3f), (int)MathF.Round(p.Z * 1e3f));
}
