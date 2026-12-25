//
//  `rig carry`: the bones and the weights of one rigged .mesh into another file that holds the
//  same vertices (a copy that went on to get its palette, clips, ragdoll, props or sockets).
//  Everything else in the target stays as it is. Vertices are paired by index when they sit in
//  the same place and by place otherwise; a vertex without a partner stops the command.
//
//  A clip's keys are written against the rest pose of the rig they were made for, so when a joint
//  moved the target's clips have to be made again (the art tool's `clip <mesh>:* from=<source mesh>`).
//

using System.Numerics;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class CarryResult
{
    public string Text = "";
    public int Vertices, ByIndex, ByPlace;
    public List<string> Dropped = [];       // bones the target had and the source has not
    public List<string> Added = [];
    public float Moved;                     // the farthest a joint both have moved, metres
    public string MovedBone = "";
    public int Clips;
}

public static class RigCarry
{
    public static CarryResult Run(string fromPath, string intoPath, float tolerance = 0.0005f, bool force = false)
    {
        var from = RigFile.Read(fromPath);
        var into = RigFile.Read(intoPath);
        if (!from.HasBones) throw new ArgumentException($"{fromPath} has no bones to carry");
        var result = new CarryResult { Vertices = into.Vertices.Count };
        if (from.Vertices.Count != into.Vertices.Count)
            throw new ArgumentException($"{Path.GetFileName(fromPath)} has {from.Vertices.Count} vertices, {Path.GetFileName(intoPath)} has {into.Vertices.Count}: not the same mesh (weights for a different mesh: `rig weight copy`)");

        // ---- pair the vertices ----
        var cell = MathF.Max(tolerance, 1e-6f);
        (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
        Dictionary<(int, int, int), List<int>>? grid = null;
        var partner = new int[into.Vertices.Count];
        var taken = new bool[from.Vertices.Count];
        var unpaired = new List<int>();
        for (var v = 0; v < partner.Length; v++)
        {
            partner[v] = -1;
            if ((from.Vertices[v] - into.Vertices[v]).Length() <= tolerance) { partner[v] = v; taken[v] = true; result.ByIndex++; }
        }
        for (var v = 0; v < partner.Length; v++)
        {
            if (partner[v] >= 0) continue;
            if (grid == null)
            {
                grid = [];
                for (var k = 0; k < from.Vertices.Count; k++)
                {
                    if (!grid.TryGetValue(Key(from.Vertices[k]), out var list)) grid[Key(from.Vertices[k])] = list = [];
                    list.Add(k);
                }
            }
            var p = into.Vertices[v];
            var (cx, cy, cz) = Key(p);
            var best = -1;
            var bestDistance = tolerance;
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
                        foreach (var k in list)
                        {
                            var d = (from.Vertices[k] - p).Length();
                            if (d <= bestDistance && (!taken[k] || best < 0)) { best = k; bestDistance = d; }
                        }
                    }
            if (best < 0) { unpaired.Add(v); continue; }
            partner[v] = best;
            taken[best] = true;
            result.ByPlace++;
        }
        if (unpaired.Count > 0)
        {
            var first = into.Vertices[unpaired[0]];
            throw new ArgumentException($"{unpaired.Count} of {partner.Length} vertices of {Path.GetFileName(intoPath)} have no vertex of {Path.GetFileName(fromPath)} within {tolerance * 1000:0.##} mm " +
                                        $"(the first: vertex {unpaired[0]} at {first.X:0.####} {first.Y:0.####} {first.Z:0.####}): not the same vertices (--tolerance <m> for a mesh that was rounded; weights for a different mesh: `rig weight copy`)");
        }

        // ---- the bones ----
        var bones = RigMath.ReadBones(fromPath);
        if (into.HasBones)
        {
            var old = RigMath.ReadBones(intoPath);
            result.Dropped = old.Select(b => b.Name).Except(bones.Select(b => b.Name)).ToList();
            result.Added = bones.Select(b => b.Name).Except(old.Select(b => b.Name)).ToList();
            foreach (var b in bones)
            {
                if (old.Find(o => o.Name == b.Name) is not { } was) continue;
                var moved = (was.Head - b.Head).Length();
                if (moved > result.Moved) { result.Moved = moved; result.MovedBone = b.Name; }
            }
            if (result.Dropped.Count > 0 && !force)
                throw new ArgumentException($"{Path.GetFileName(intoPath)} has bones {Path.GetFileName(fromPath)} has not ({string.Join(", ", result.Dropped)}): they would be lost (--force 1 to drop them)");
        }
        result.Clips = RigDoctor.ClipsOf(intoPath).Count;

        var weights = from.Weights();
        var carried = new (string Bone, float W)[partner.Length][];
        for (var v = 0; v < partner.Length; v++) carried[v] = weights[partner[v]];
        result.Text = into.Write(from.Node("bones")!, carried, null);
        return result;
    }
}
