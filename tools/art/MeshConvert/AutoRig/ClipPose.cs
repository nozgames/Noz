//
//  `MeshConvert clip <source> <character.mesh> --retarget pose`: a clip from any source
//  (ClipSource) through the one rule (ClipRule) onto the character's bones, written as
//  <mesh folder>/<mesh name>/<name>.anim and listed in the .mesh's `clips` (as ClipImport does).
//  An .anim source keeps its frames: same fps, same frame count, its markers at their frames,
//  its loop flag, its root_speed scaled by the legs. --marker name=frame adds or moves markers;
//  --mirror swaps left and right; --close as before; --in-place takes the root's travel out and
//  keeps its speed as root_speed (read off the feet on the ground when the source was already
//  made in place).
//

using System.Text.Json.Nodes;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class ClipImportOptions
{
    public string Source = "", Mesh = "";
    public string? SourceMesh, ClipName, Name;
    public double Fps;                      // 0: an .anim's own, else 24
    public bool InPlace, Close, Mirror;
    public bool? Loop;
    public string Align = "build", Feet = "ik", FeetPin = "ball";
    public Rigged? Rig;                     // the character with its skin, when the caller has it loaded
    public List<string> Keep = [], Aim = [];
    public List<(string Name, double Frame)> Markers = [];
    public bool Write = true;
    public bool Replace = true;             // false: an .anim that exists is refused (the command line's default: --replace 1 to make it again)
}

public sealed class ClipImported
{
    public ClipRun Run = new();
    public ClipSource Source = new();
    public string Name = "", AnimPath = "";
    public List<(string Name, double Frame)> Markers = [];
    public bool? Loop;
    public double Fps, RootSpeed;
    public ClipResult? Written;
    public JsonObject Report = new();
}

public static class ClipPose
{
    public static string AnimPathFor(string meshPath, string name) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(meshPath))!, Path.GetFileNameWithoutExtension(meshPath), name + ".anim");

    // The mesh with its skin (null: bones only, or no vertex weighted).
    public static Rigged? Skinned(string mesh)
    {
        try
        {
            var rig = Rigged.Load(mesh);
            return rig.W.Any(w => w.Length > 0) ? rig : null;
        }
        catch (InvalidDataException) { return null; }
    }

    public static ClipImported Import(ClipImportOptions o)
    {
        var bones = RigMath.ReadBones(o.Mesh);
        // Made again over its own file (which keeps its edits): the source's keys alone.
        var sameFile = string.Equals(Path.GetFullPath(o.Source), Path.GetFullPath(AnimPathFor(o.Mesh, RigMath.SanitizeClipName(o.Name ?? Path.GetFileNameWithoutExtension(o.Source)))), StringComparison.OrdinalIgnoreCase);
        var source = ClipSource.Load(o.Source, o.SourceMesh, o.ClipName, edits: !sameFile);
        var skinned = o.Feet == "ik" ? o.Rig ?? Skinned(o.Mesh) : null;
        var fps = o.Fps > 0 ? o.Fps : source.Fps > 0 ? source.Fps : Clips.DefaultFps;
        var own = source.Fps > 0 && Math.Abs(fps - source.Fps) < 1e-9;      // frame for frame
        var run = ClipRule.Run(bones, source.Clip, new ClipRuleOptions { Fps = fps, Frames = own ? source.Frames : 0, Align = o.Align, Keep = o.Keep, Aim = o.Aim, Mirror = o.Mirror, Feet = o.Feet, FeetPin = o.FeetPin, Loop = (o.Loop ?? source.Loop) == true || o.InPlace || source.RootSpeed != 0, Skin = skinned != null ? ClipRule.Skin(skinned) : null });
        var name = RigMath.SanitizeClipName(o.Name ?? Path.GetFileNameWithoutExtension(o.Source));
        var result = new ClipImported { Run = run, Source = source, Name = name, AnimPath = AnimPathFor(o.Mesh, name), Fps = fps };
        result.RootSpeed = o.InPlace ? Clips.InPlace(bones, run.Frames, fps) : source.RootSpeed * run.Unit;
        // A clip that was made in place has no travel in its root: the speed is then read off its feet.
        var measured = false;
        if (o.InPlace && ClipRule.FootSpeed(run) is var feet && result.RootSpeed < 0.25 * feet)
        {
            result.RootSpeed = feet;
            measured = true;
        }
        if (o.Close) Clips.Close(run.Frames);

        // Markers: the source's (at their frames, or at their times when the fps changes), then --marker.
        var end = run.Frames.Length - 1;
        foreach (var (marker, frame) in source.Markers) result.Markers.Add((marker, own ? frame : Math.Round(frame / source.Fps * fps)));
        foreach (var (marker, frame) in o.Markers)
        {
            if (frame < 0 || frame > end) throw new ArgumentException($"--marker {marker}={frame}: the clip has frames 0..{end}");
            result.Markers.RemoveAll(m => m.Name == marker);
            result.Markers.Add((marker, frame));
        }
        if (result.Markers.Count == 0 && File.Exists(result.AnimPath)) result.Markers = ClipSource.ReadMarkers(result.AnimPath).Where(m => m.Frame <= end).ToList();
        result.Markers = result.Markers.OrderBy(m => m.Frame).ToList();
        result.Loop = o.Loop ?? source.Loop;

        var meshChanged = false;
        if (o.Write)
        {
            if (!o.Replace) Master.Exists(result.AnimPath, "clip", false, "--replace 1 (the clip made again from its source; the `edits` block a person added in the mesh editor is kept)");
            result.Written = RigMath.WriteClip(result.AnimPath, name, bones, Clips.Bases(bones, run.Frames), fps, result.RootSpeed, result.Loop, markers: result.Markers);
            var text = File.ReadAllText(o.Mesh);
            var updated = RigMath.SetClip(text.Replace("\r\n", "\n"), name, $"{Path.GetFileNameWithoutExtension(o.Mesh)}/{name}.anim");
            meshChanged = updated != text;
            if (meshChanged) File.WriteAllText(o.Mesh, updated);
        }

        var report = result.Written != null ? Character.Report(result.Written) : new JsonObject { ["name"] = name, ["frames"] = run.Frames.Length, ["fps"] = fps };
        report["source"] = source.Clip.Name;
        report["source_kind"] = source.Kind;
        report["retarget"] = "pose";
        report["align"] = o.Align;
        report["feet"] = o.Feet;
        report["root_speed_from"] = !o.InPlace ? "source" : measured ? "feet" : "root";
        report["foot_reach_miss_mm"] = Math.Round(run.FootReachMiss * 1000, 2);
        report["mirror"] = o.Mirror;
        report["matched"] = run.Matched;
        report["bones"] = bones.Count;
        report["turned_deg"] = run.FacingDegrees;
        report["unit"] = Math.Round(run.Unit, 5);
        report["missing"] = new JsonArray([.. run.Missing.Select(m => (JsonNode)m)]);
        report["unused"] = new JsonArray([.. run.Unused.Select(m => (JsonNode)m)]);
        report["markers"] = new JsonArray([.. result.Markers.Select(m => (JsonNode)new JsonObject { ["name"] = m.Name, ["frame"] = m.Frame })]);
        var modes = new JsonObject();
        foreach (var mode in new[] { "aim", "keep", "follow", "rest" })
            modes[mode] = new JsonArray([.. Enumerable.Range(0, bones.Count).Where(j => run.Mode[j] == mode).Select(j => (JsonNode)bones[j].Name)]);
        report["modes"] = modes;
        var swings = new JsonObject();
        for (var j = 0; j < bones.Count; j++)
            if (run.Mode[j] == "aim" && run.RestSwingDegrees[j] >= 0.5f) swings[bones[j].Name] = Math.Round(run.RestSwingDegrees[j], 1);
        report["rest_swing_deg"] = swings;
        report["mesh"] = Path.GetFullPath(o.Mesh);
        report["mesh_changed"] = meshChanged;
        result.Report = report;
        return result;
    }
}
