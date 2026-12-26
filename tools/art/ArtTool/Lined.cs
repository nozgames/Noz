//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  weights <garment> from=<body>: its outside is weighted as that body is, its lining as its own outside. A lining looks inward, and finds on a body
//  only what looks inward there: weighted by itself it goes another way than its cloth, and the one comes through the other.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // Whether these were cloth and lining, and are weighted now: each side a step of its own.
    private bool WeighLined(Words words, bool[] faces)
    {
        if (words["from"] == null || words["lining"] != null && !words.On("lining") || words.What.Exists(IsPoints)) return false;
        var inside = LiningOf(faces, words["from"]!);
        int[] outside = [.. Enumerable.Range(0, faces.Length).Where(f => faces[f] && !inside.Contains(f))];
        if (inside.Count == 0 || outside.Length == 0) return false;
        Words Of(IEnumerable<int> its, params (string Name, string? Is)[] options)
        {
            var one = new Words { Text = words.Text, Verb = words.Verb };
            one.What.Add("faces:" + string.Join(',', its));
            foreach (var (name, value) in options) if (value != null) one.Options[name] = value;
            return one;
        }
        Weigh(Of(outside, [.. words.Options.Where(o => o.Key != "lining").Select(o => (o.Key, (string?)o.Value)), ("lining", "off")]));
        // Its cloth lies right on it: no other limb's is nearer.
        Weigh(Of(inside.Order(), ("like", "faces:" + string.Join(',', outside)), ("limb", "off"), ("fade", words["fade"]), ("share", words["share"]), ("both", words["both"])));
        Said[^1] = $"{Said[^1].Split(" weighted as ")[0]} of its lining as its outside is there (lining=off: as {words["from"]} too)";
        _last = Numbers(faces);
        return true;
    }

    // Of these faces those that look inward, to the nearest bone, and have another of them right behind them that looks out.
    private HashSet<int> LiningOf(bool[] faces, string from)
    {
        const float Thick = 0.03f;                      // m: a coat's tail with what it is stuffed with
        MeshFace[] all = [.. Mesh.Faces];
        int[] its = [.. Enumerable.Range(0, all.Length).Where(f => faces[f] && MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count))];
        var ways = its.ToDictionary(f => f, f => Choice.Normal(Mesh, all[f]));
        // A swinging tail lies in the cloth itself, and tells no inside: those that body has too.
        var theirs = other?.Invoke(from).Bones.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        MeshBone[] inmost = [.. Bones.Where(b => theirs == null || theirs.Contains(b.Name))];
        var rods = inmost.Select(b => (From: b.Head, Way: Vector3.Transform(Vector3.UnitY * b.Length, MeshFile.BoneRestRotation(b))))
            .Concat(inmost.Where(b => b.Parent != null).Select(b => Bones.Find(o => o.Name == b.Parent) is { } of ? (From: of.Head, Way: b.Head - of.Head) : (From: b.Head, Way: Vector3.Zero))).ToArray();
        Vector3 Inmost(Vector3 at) => rods.Select(r => r.From + r.Way * Math.Clamp(Vector3.Dot(at - r.From, r.Way) / MathF.Max(r.Way.LengthSquared(), 1e-12f), 0f, 1f)).MinBy(p => Vector3.DistanceSquared(p, at));
        int[] inward = [.. its.Where(f => Choice.Middle(Mesh, all[f]) is var at && Vector3.Dot(ways[f], at - Inmost(at)) < 0f)];
        var outward = its.Except(inward).ToHashSet();
        if (outward.Count == 0) return [];
        return [.. inward.Where(f => Choice.Middle(Mesh, all[f]) is var at && Choice.Nearest(Mesh, all, at, o => outward.Contains(o) && Vector3.Dot(ways[o], ways[f]) < -0.5f) is { Face: >= 0 } near && near.Distance < Thick)];
    }
}
