//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a strap's end hangs on: a stiff piece near it, all of one bone, a pack or a buckle, that is not what the strap lies on. There the end takes that bone, or
//  it would slide out of the pack with the skin; and one that stops a little before it is laid on till it reaches it.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // Bone: of the whole piece. To: how the end has to go on to be in it, null where it is there. Gap: metres it is short of it and doesn't point that way.
    private readonly record struct HangsOn(string Bone, string Name, Vector3? To, float Gap);

    private HangsOn?[] Hangs(MeshFace[] all, bool[] own, Vector3 middle, params (Vector3 At, Vector3 Way)[] ends)
    {
        const float Near = 0.05f, There = 0.002f, Into = 0.01f, Ahead = 0.3f, Whole = 0.95f;
        // Faces that share a corner's place are one piece.
        var place = Blame.Weld(Mesh, []);
        var root = Enumerable.Range(0, Mesh.Vertices.Count).ToArray();
        int Root(int v) { while (root[v] != v) v = root[v] = root[root[v]]; return v; }
        for (var f = 0; f < all.Length; f++)
            if (!own[f] && MeshFile.IsFaceUsable(all[f], root.Length))
                foreach (var v in all[f].Vertices) root[Root(place[v])] = Root(place[all[f].Vertices[0]]);
        int Piece(int f) => Root(place[all[f].Vertices[0]]);
        // The one bone a piece hangs on; "" where it is several.
        var bones = new Dictionary<int, string>();
        for (var f = 0; f < all.Length; f++)
        {
            if (own[f] || !MeshFile.IsFaceUsable(all[f], root.Length)) continue;
            foreach (var v in all[f].Vertices)
            {
                var bone = Mesh.WeightsOf(v) is { Length: > 0 } held && held.MaxBy(w => w.Weight) is { Weight: >= Whole } most ? most.Bone : "";
                bones[Piece(f)] = !bones.TryGetValue(Piece(f), out var its) || its == bone ? bone : "";
            }
        }
        bool Usable(int f) => !own[f] && MeshFile.IsFaceUsable(all[f], root.Length);
        var under = Choice.Nearest(Mesh, all, middle, Usable) is { Face: >= 0 } lies ? Piece(lies.Face) : -1;
        return [.. ends.Select(end =>
        {
            var near = Choice.Nearest(Mesh, all, end.At, f => Usable(f) && Piece(f) != under && bones[Piece(f)].Length > 0);
            if (near.Face < 0 || near.Distance > Near) return (HangsOn?)null;
            var on = Choice.OnFace(Mesh, all[near.Face], end.At);
            var part = Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ElementAt(near.Face);
            var name = part.Length > 0 ? part : all[near.Face].Plane;
            var bone = bones[Piece(near.Face)];
            if (near.Distance < There || Vector3.Dot(end.At - on, Choice.Normal(Mesh, all[near.Face])) < 0f) return new HangsOn(bone, name, null, 0f);
            var way = (on - end.At) / near.Distance;
            return Vector3.Dot(way, end.Way) > Ahead ? new HangsOn(bone, name, on + way * Into, 0f) : new HangsOn(bone, name, null, near.Distance);
        })];
    }
}
