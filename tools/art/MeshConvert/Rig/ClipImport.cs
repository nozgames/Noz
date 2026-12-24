//
//  `MeshConvert clip <clip.fbx|clip.glb> <character.mesh>`: one clip file (a Mixamo "without
//  skin" FBX, any skinned GLB with an animation) onto the character's
//  bones (Clips.Retarget), written as <mesh folder>/<mesh name>/<name>.anim and listed in the
//  .mesh's `clips` section (a clip of that name is replaced; the rest of the .mesh is left as it
//  is, byte for byte). The name defaults to the clip file's name (lower case, `_` for anything
//  else). An existing .anim keeps its `edits` and, unless --loop is given, its loop flag.
//

using System.Text.Json.Nodes;
using NoZ;

namespace MeshConvert.Rig;

public static class ClipImport
{
    public static JsonObject Run(string clipPath, string meshPath, string? name, double fps, bool inPlace, bool close, bool? loop, string mode = "local", bool replace = true)
    {
        if (!(fps > 0)) throw new ArgumentException("--fps must be above 0");
        var bones = RigMath.ReadBones(meshPath);
        var clip = SourceClip.Load(clipPath);
        name = RigMath.SanitizeClipName(name ?? Path.GetFileNameWithoutExtension(clipPath));
        var frames = Clips.Retarget(bones, clip, fps, mode, out var matched, out var missing, out var turned, out var scale);
        var rootSpeed = inPlace ? Clips.InPlace(bones, frames, fps) : 0;
        if (close) Clips.Close(frames);
        var assetName = Path.GetFileNameWithoutExtension(meshPath);
        var animPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(meshPath))!, assetName, name + ".anim");
        if (!replace) Master.Exists(animPath, "clip", false, "--replace 1 (the clip made again from its source; its `edits` block is kept)");
        var written = RigMath.WriteClip(animPath, name, bones, Clips.Bases(bones, frames), fps, rootSpeed, loop);
        var text = File.ReadAllText(meshPath);
        var updated = RigMath.SetClip(text.Replace("\r\n", "\n"), name, $"{assetName}/{name}.anim");
        if (updated != text) File.WriteAllText(meshPath, updated);
        Log.Info($"clip {name}: '{clip.Name}' ({clip.Duration:0.###} s) onto {matched} of {bones.Count} bones of {assetName} (turned {turned:0.#} deg); " +
                 $"{written.Frames} frames at {fps:0.##} fps, {written.Mode}, max error {written.MaxErrorMm:0.###} mm" +
                 (inPlace ? $", in place (root_speed {rootSpeed:0.###} m/s)" : ""));
        if (missing.Count > 0) Log.Info($"note: {missing.Count} bone(s) not in the clip hold their rest: {string.Join(", ", missing.Take(8))}{(missing.Count > 8 ? ", ..." : "")}");
        var report = Character.Report(written);
        report["source"] = clip.Name;
        report["matched"] = matched;
        report["turned_deg"] = turned;
        report["retarget"] = mode;
        report["unit"] = Math.Round(scale, 5);
        report["bones"] = bones.Count;
        report["missing"] = new JsonArray([.. missing.Select(m => (JsonNode)m)]);
        report["mesh"] = Path.GetFullPath(meshPath);
        report["mesh_changed"] = updated != text;
        return report;
    }
}
