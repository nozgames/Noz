//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A place of a mesh as one would say it: "left ear, lower back". By the bone most of it goes with, else by
//  its part, and by where in that it lies.
//

using System.Numerics;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Where
{
    public static string Of(MeshFile mesh, IReadOnlyCollection<int> vertices)
    {
        if (vertices.Count == 0) return "";
        var used = new bool[mesh.Vertices.Count];
        foreach (var face in mesh.Faces) foreach (var v in face.Vertices) if ((uint)v < (uint)used.Length) used[v] = true;
        if (vertices.Count > 2 && vertices.Count > used.Count(u => u) * 0.6f) return "nearly all of it";

        var bones = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var v in vertices) foreach (var w in mesh.WeightsOf(v) ?? []) bones[Said(w.Bone)] = bones.GetValueOrDefault(Said(w.Bone)) + w.Weight;
        var most = bones.OrderByDescending(b => b.Value).ThenBy(b => b.Key, StringComparer.Ordinal).ToArray();
        string name;
        Func<int, bool> with;
        if (most.Length > 0)
        {
            name = most[0].Key;
            var sum = most.Sum(b => b.Value);
            if (most[0].Value < sum * 0.35f) return "over " + string.Join(", ", most.Take(3).Select(b => b.Key));
            if (most.Length > 1 && most[1].Value > sum * 0.35f) return $"between {most[0].Key} and {most[1].Key}";
            with = v => mesh.WeightsOf(v) is { Length: > 0 } w && Said(w.MaxBy(x => x.Weight).Bone) == name;
        }
        else
        {
            var its = vertices.ToHashSet();
            name = mesh.Groups.Select(g => (Part: g.Part ?? "", Count: g.Faces.Count(f => f.Vertices.Any(its.Contains)))).MaxBy(g => g.Count).Part;
            var of = mesh.Groups.Where(g => (g.Part ?? "") == name).SelectMany(g => g.Faces).SelectMany(f => f.Vertices).ToHashSet();
            with = of.Contains;
        }

        // Seen with its front ahead, whatever way it stands in its file.
        var turn = Matrix4x4.CreateRotationY(-Model.Front * (MathF.PI / 180f));
        var (region, here) = (Box.Empty, Box.Empty);
        for (var v = 0; v < used.Length; v++) if (used[v] && with(v)) region = region.With(Vector3.Transform(mesh.Vertices[v], turn));
        foreach (var v in vertices) here = here.With(Vector3.Transform(mesh.Vertices[v], turn));
        region = region.With(here);
        var words = new List<string>();
        Add(1, "upper", "lower");
        Add(2, "front", "back");
        var (left, right) = name.StartsWith("left ", StringComparison.Ordinal) ? ("outer", "inner") : name.StartsWith("right ", StringComparison.Ordinal) ? ("inner", "outer") : ("left", "right");
        Add(0, left, right);
        return string.Join(", ", new[] { name, string.Join(' ', words) }.Where(t => t.Length > 0));

        void Add(int axis, string high, string low)
        {
            var size = region.Size[axis];
            if (size < 1e-4f || here.Size[axis] > size * 0.7f) return;
            var at = (here.Middle[axis] - region.Min[axis]) / size;
            if (at > 0.67f) words.Add(high);
            else if (at < 0.33f) words.Add(low);
        }
    }

    public static string OfFaces(MeshFile mesh, IEnumerable<int> faces)
    {
        var all = mesh.Faces.ToArray();
        return Of(mesh, [.. faces.SelectMany(f => all[f].Vertices).Distinct()]);
    }

    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")]
    private static partial Regex Words();

    // LeftForeArm, forearm_l, mixamorig:LeftHandIndex2 as one says them.
    // Asked for every corner of a mesh, and there are few bones.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Names = new(StringComparer.Ordinal);
    public static string Said(string bone) => Names.GetOrAdd(bone, Spoken);

    private static string Spoken(string bone)
    {
        var (side, name, number) = ("", new List<string>(), "");
        foreach (var word in Words().Matches(MeshWhole.LastOf(bone)).Select(m => m.Value.ToLowerInvariant()))
        {
            if (word is "left" or "l") side = "left ";
            else if (word is "right" or "r") side = "right ";
            else if (char.IsAsciiDigit(word[0])) number = word;
            else name.Add(word);
        }
        var said = string.Join(' ', name);
        foreach (var finger in Fingers) if (said.StartsWith("hand ", StringComparison.Ordinal) && said.EndsWith(finger, StringComparison.Ordinal)) return side + finger + (finger == "thumb" ? "" : " finger");
        return side + said switch
        {
            "spine" => number is "" or "0" ? "belly" : "chest", "up leg" => "thigh", "leg" => "shin", "arm" => "upper arm", "fore arm" => "forearm", "toe base" => "toes", "" => bone, _ => said,
        };
    }

    private static readonly string[] Fingers = ["thumb", "index", "middle", "ring", "pinky"];
}
