//
//  A rigged character GLB (a generator's rig, a Mesh2Motion or Mixamo export) to a rigged .mesh:
//
//    - placement: turned about Y so the left thigh (LeftUpLeg) is at +X of the right one (the
//      character faces +Z, as the existing characters, whose .meta turns them with yaw = 180),
//      scaled to --height, centred on X/Z with the feet at y = 0. A model without the Mixamo
//      thigh names is not turned (a note says so);
//    - bones: one per skin joint, parents first, each joint's frame at bind (its glTF world
//      rotation, as Blender's glTF import with its "Blender" bone heuristic: the bone along the
//      joint's +Y) after the placement, the bind scale taken out; length the distance to its
//      nearest child's head (a leaf: its parent's); every bone deforms;
//    - weights: the vertex's joints, the 4 strongest renormalised, rounded to 0.001;
//    - clips: every animation of the GLB, exact (Clips.Exact), at --fps (24), written as
//      <out folder>/<name>/<clip>.anim and listed as `clip <clip> "<name>/<clip>.anim"`;
//    - --strip-prefix drops `prefix:` from bone names (mixamorig:Hips -> Hips).
//

using System.Numerics;
using System.Text.Json.Nodes;
using NoZ;

namespace MeshConvert.Rig;

public sealed class CharacterRig
{
    public List<RigBone> Bones = [];
    public Matrix4x4 Place = Matrix4x4.Identity;
    public float[] Unscale = [];
    public string How = "";
}

public static class Character
{
    public const string Meta = "[mesh]\nyaw = 180\n\n" + Converter.Meta;

    public static string Rename(string name, bool strip)
    {
        var at = name.IndexOf(':');
        return strip && at >= 0 ? name[(at + 1)..] : name;
    }

    // The placement (yaw, scale to height, feet at 0, centred) applied to mesh; returns it.
    public static Matrix4x4 Place(PolyMesh mesh, GlbSkin? skin, double height, out string how)
    {
        var yaw = Matrix4x4.Identity;
        how = "not turned (no LeftUpLeg / RightUpLeg)";
        if (skin != null)
        {
            var left = Array.FindIndex(skin.Names, n => Clips.NormalizeJointName(n) == "leftupleg");
            var right = Array.FindIndex(skin.Names, n => Clips.NormalizeJointName(n) == "rightupleg");
            if (left >= 0 && right >= 0)
            {
                var across = skin.Bind[left].Translation - skin.Bind[right].Translation;
                var angle = MathF.Atan2(across.Z, across.X);
                foreach (var candidate in new[] { angle, -angle })
                {
                    var r = Matrix4x4.CreateRotationY(candidate);
                    var turned = Vector3.TransformNormal(across, r);
                    if (turned.X > 0 && MathF.Abs(turned.Z) < 1e-3f * MathF.Max(1e-6f, across.Length()))
                    {
                        yaw = r;
                        how = $"turned {candidate * 180 / MathF.PI:0.0} deg (left thigh to +X, facing +Z)";
                        break;
                    }
                }
            }
        }
        for (var i = 0; i < mesh.Positions.Count; i++) mesh.Positions[i] = Vector3.Transform(mesh.Positions[i], yaw);
        var (lo, hi) = mesh.Bounds();
        var scale = height > 0 && hi.Y > lo.Y ? (float)(height / (hi.Y - lo.Y)) : 1f;
        var offset = new Vector3(-(lo.X + hi.X) * 0.5f, -lo.Y, -(lo.Z + hi.Z) * 0.5f) * scale;
        var rest = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(offset);
        for (var i = 0; i < mesh.Positions.Count; i++) mesh.Positions[i] = Vector3.Transform(mesh.Positions[i], rest);
        how += $", scaled {scale:0.0000}";
        return yaw * rest;
    }

    // Bones from the skin's bind after the placement.
    public static CharacterRig Bones(GlbSkin skin, Matrix4x4 place, bool strip, List<string> notes)
    {
        var count = skin.Names.Length;
        var frames = new Matrix4x4[count];
        var unscale = new float[count];
        var nonUniform = 0;
        for (var j = 0; j < count; j++)
        {
            var placed = skin.Bind[j] * place;
            Matrix4x4.Decompose(placed, out var s, out _, out _);
            if (MathF.Max(s.X, MathF.Max(s.Y, s.Z)) - MathF.Min(s.X, MathF.Min(s.Y, s.Z)) > 1e-3f * s.X) nonUniform++;
            var k = (s.X + s.Y + s.Z) / 3f;
            unscale[j] = k > 0 ? 1f / k : 1f;
            frames[j] = Matrix4x4.CreateScale(unscale[j]) * placed;
        }
        if (nonUniform > 0) notes.Add($"{nonUniform} joints bind with a non-uniform scale; their mean scale is taken out");
        var lengths = new float[count];
        for (var j = 0; j < count; j++)
        {
            var head = frames[j].Translation;
            var nearest = float.MaxValue;
            for (var c = 0; c < count; c++)
                if (skin.Parents[c] == j && (frames[c].Translation - head).Length() is var d && d > 1e-6f)
                    nearest = MathF.Min(nearest, d);
            lengths[j] = nearest < float.MaxValue ? nearest : skin.Parents[j] >= 0 ? lengths[skin.Parents[j]] : 0.1f;
        }
        var names = skin.Names.Select(n => Rename(n, strip)).ToArray();
        var dup = names.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new InvalidDataException($"--strip-prefix makes two bones `{dup.Key}`");
        return new CharacterRig { Bones = RigMath.MakeBones(names, skin.Parents, frames, lengths), Place = place, Unscale = unscale };
    }

    // The 4 strongest weights of each vertex (the model's), renormalised and rounded, by bone name.
    public static (List<(string, float)[]?> Weights, JsonObject Stats) Weights(PolyMesh mesh, List<(int Joint, float Weight)[]?> weights, List<RigBone> bones)
    {
        var result = new List<(string, float)[]?>();
        int unweighted = 0, over = 0, dropped = 0;
        foreach (var source in mesh.Source)
        {
            var given = source < weights.Count ? weights[source] : null;
            if (given == null || given.Length == 0)
            {
                unweighted++;
                result.Add(null);
                continue;
            }
            if (given.Length > RigMath.MaxInfluences) over++;
            var strongest = given.OrderByDescending(w => w.Weight).ThenBy(w => w.Joint).Take(RigMath.MaxInfluences).ToArray();
            var total = strongest.Sum(w => (double)w.Weight);
            var rounded = strongest.Select(w => (bones[w.Joint].Name, RigMath.Round(w.Weight / total, RigMath.WeightDecimals))).Where(w => w.Item2 > 0).ToArray();
            dropped += strongest.Length - rounded.Length;
            result.Add(rounded.Length > 0 ? rounded : null);
            if (rounded.Length == 0) unweighted++;
        }
        return (result, new JsonObject { ["unweighted"] = unweighted, ["verticesOver4"] = over, ["droppedSmall"] = dropped });
    }

    // Every animation of the skin as a clip file beside the mesh; returns the clip list entries.
    public static List<(string Name, string Path, ClipResult Result)> OwnClips(GlbSkin skin, CharacterRig rig, string meshPath, string assetName, double fps)
    {
        var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(meshPath))!, assetName);
        var used = new HashSet<string>();
        var result = new List<(string, string, ClipResult)>();
        foreach (var clip in skin.Clips)
        {
            var name = RigMath.SanitizeClipName(clip.Name);
            for (var i = 2; !used.Add(name); i++) name = $"{RigMath.SanitizeClipName(clip.Name)}_{i}";
            var frames = Clips.Exact(rig.Bones, SourceClip.FromGlb(skin, clip), rig.Place, rig.Unscale, fps);
            var path = Path.Combine(dir, name + ".anim");
            var written = RigMath.WriteClip(path, name, rig.Bones, Clips.Bases(rig.Bones, frames), fps, 0, null);
            Log.Info($"[to_mesh] clip {name}: {written.Frames} frames at {fps:0.##} fps, {written.Mode}, max error {written.MaxErrorMm:0.###} mm, keys r {written.RKeys} t {written.TKeys} s {written.SKeys}");
            result.Add((name, $"{assetName}/{name}.anim", written));
        }
        return result;
    }

    public static JsonObject Report(ClipResult c) => new()
    {
        ["name"] = c.Name, ["file"] = c.File, ["frames"] = c.Frames, ["fps"] = c.Fps, ["end"] = c.End, ["root_speed"] = Math.Round(c.RootSpeed, 6),
        ["mode"] = c.Mode, ["tolerance_mm"] = c.ToleranceMm, ["tries"] = c.Tries, ["max_error_mm"] = c.MaxErrorMm, ["max_error_frame"] = c.MaxErrorFrame,
        ["keys"] = new JsonObject { ["r"] = c.RKeys, ["t"] = c.TKeys, ["s"] = c.SKeys }, ["bones_keyed"] = c.BonesKeyed,
        ["kept_edits_lines"] = c.KeptEditsLines, ["loop"] = c.Loop, ["loop_why"] = c.LoopWhy,
    };
}
