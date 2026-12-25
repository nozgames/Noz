//
//  What the tools that look at a posed character read (`rig arms`, `rig outline`, `hand check`, `pose check`): the rigged mesh and its
//  clips posed as the game plays them (ClipPlayback over GameClip: keys and edits, a layer on its
//  parent clip), loaded once. A clip is named as the mesh lists it (MeshClip: a kit's or a
//  variant's own, its parent's, its body's), --clips picks some by name.
//

using System.Numerics;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class ScoreClip
{
    public string Name = "";
    public ClipPlayback Play = new();
    public double Fps => Play.Anim.Fps > 0 ? Play.Anim.Fps : 24;
    public bool Loops => Play.Anim.Loop == true;
}

public static class ScoreClips
{
    // The clips the mesh lists (all, or the names in `only`, comma separated), posed.
    public static List<ScoreClip> Load(Rigged rig, string? only = null)
    {
        var wanted = only?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var clips = new List<ScoreClip>();
        List<MeshClip> listed;
        try { listed = MeshClip.Of(rig.Path); }
        catch (Exception e) when (e is InvalidDataException or NoZ.KdlException or IOException) { listed = []; }
        // A worn item plays its body's clips.
        if (listed.Count == 0 && Garment.Worn.Read(rig.Path)?.BodyPath is { } body) listed = MeshClip.Of(body);
        foreach (var clip in listed)
        {
            if (wanted != null && !wanted.Contains(clip.Name)) continue;
            if (!File.Exists(clip.Path)) continue;
            clips.Add(new ScoreClip { Name = clip.Name, Play = ClipPlayback.Load(rig, clip.Played(listed)) });
        }
        if (wanted != null)
            foreach (var name in wanted)
                if (clips.All(c => c.Name != name)) throw new ArgumentException($"--clips {name}: {Path.GetFileName(rig.Path)} has {string.Join(", ", listed.Select(c => c.Name))}");
        return clips;
    }

    // A joint's local rotation against its rest, in its own frame (Y along the bone): local = basis * rest.
    public static Quaternion Basis(Rigged rig, Matrix4x4[] world, int bone)
    {
        var parent = rig.Bones[bone].ParentIndex;
        var local = world[bone];
        if (parent >= 0 && Matrix4x4.Invert(world[parent], out var inverse)) local *= inverse;
        if (!Matrix4x4.Invert(rig.Bones[bone].RestLocal, out var restInverse)) return Quaternion.Identity;
        var basis = local * restInverse;
        return Matrix4x4.Decompose(basis, out _, out var q, out _) ? Quaternion.Normalize(q) : Quaternion.Identity;
    }

    // The signed roll (degrees, -180..180) about the bone's own length in a basis: the twist of a
    // swing-twist split, the twist taken first (the bone's own Y).
    public static float Roll(Quaternion basis)
    {
        var angle = 2 * MathF.Atan2(basis.Y, basis.W) * 180 / MathF.PI;
        return Wrap(angle);
    }

    // The swing (degrees) of a basis: its turn with the roll about Y taken out.
    public static float Swing(Quaternion basis)
    {
        var len = MathF.Sqrt(basis.Y * basis.Y + basis.W * basis.W);
        if (len < 1e-6f) return 180;
        var twist = new Quaternion(0, basis.Y / len, 0, basis.W / len);
        var swing = basis * Quaternion.Conjugate(twist);
        return 2 * MathF.Acos(Math.Clamp(MathF.Abs(swing.W), 0f, 1f)) * 180 / MathF.PI;
    }

    public static float Wrap(float degrees)
    {
        degrees %= 360;
        if (degrees > 180) degrees -= 360;
        if (degrees <= -180) degrees += 360;
        return degrees;
    }

    // The angle between two rotations, degrees.
    public static float Between(Quaternion a, Quaternion b)
    {
        var d = MathF.Abs(Quaternion.Dot(a, b));
        return 2 * MathF.Acos(Math.Clamp(d, 0f, 1f)) * 180 / MathF.PI;
    }

    // Per vertex, the weight on a bone and the bones below it.
    public static float[] Own(Rigged rig, int bone)
    {
        var below = new bool[rig.Bones.Count];
        below[bone] = true;
        for (var b = 0; b < rig.Bones.Count; b++)
            if (rig.Bones[b].ParentIndex is var p and >= 0 && p < b && below[p]) below[b] = true;
        var own = new float[rig.Mesh.P.Length];
        for (var v = 0; v < own.Length; v++)
            foreach (var (b, w) in rig.W[v])
                if (below[b]) own[v] += w;
        return own;
    }

    // Every edge once (welded vertices), with its length.
    public static (int A, int B, float Length)[] Edges(RigMesh mesh)
    {
        var seen = new HashSet<(int, int)>();
        var edges = new List<(int, int, float)>();
        foreach (var (a, b, c) in mesh.Tris)
            foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = u < v ? (u, v) : (v, u);
                if (seen.Add(key)) edges.Add((key.Item1, key.Item2, (mesh.P[u] - mesh.P[v]).Length()));
            }
        return [.. edges];
    }

    public static string P(Vector3 p) => FormattableString.Invariant($"{p.X:0.###} {p.Y:0.###} {p.Z:0.###}");
}
