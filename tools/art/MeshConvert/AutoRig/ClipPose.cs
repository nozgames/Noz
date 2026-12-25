//
//  A clip from any source (ClipSource) through the one rule (ClipRule) onto a character's bones: each
//  bone's pose at each frame, for whoever writes or plays it (the art tool's `clip`, `clip guide`).
//  An .anim source keeps its frames: same fps, same frame count, its markers at their frames,
//  its loop flag, its root_speed scaled by the legs.
//

using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class ClipImportOptions
{
    public string Source = "", Mesh = "";
    public string? SourceMesh, ClipName;
    public double Fps;                      // 0: an .anim's own, else 24
    public string Align = "build", Feet = "ik", FeetPin = "ball";
    public Rigged? Rig;                     // the character with its skin, when the caller has it loaded
    public List<string> Keep = [], Aim = [];
}

public sealed class ClipImported
{
    public ClipRun Run = new();
    public ClipSource Source = new();
    public string Name = "";
    public List<(string Name, double Frame)> Markers = [];
    public bool? Loop;
    public double Fps, RootSpeed;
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
        var source = ClipSource.Load(o.Source, o.SourceMesh, o.ClipName);
        var skinned = o.Feet == "ik" ? o.Rig ?? Skinned(o.Mesh) : null;
        var fps = o.Fps > 0 ? o.Fps : source.Fps > 0 ? source.Fps : Clips.DefaultFps;
        var own = source.Fps > 0 && Math.Abs(fps - source.Fps) < 1e-9;      // frame for frame
        var run = ClipRule.Run(bones, source.Clip, new ClipRuleOptions { Fps = fps, Frames = own ? source.Frames : 0, Align = o.Align, Keep = o.Keep, Aim = o.Aim, Feet = o.Feet, FeetPin = o.FeetPin, Loop = source.Loop == true || source.RootSpeed != 0, Skin = skinned != null ? ClipRule.Skin(skinned) : null });
        return new ClipImported
        {
            Run = run, Source = source, Name = RigMath.SanitizeClipName(Path.GetFileNameWithoutExtension(o.Source)), Fps = fps, Loop = source.Loop, RootSpeed = source.RootSpeed * run.Unit,
            // At their frames, or at their times when the fps changes.
            Markers = [.. source.Markers.Select(m => (m.Name, own ? m.Frame : Math.Round(m.Frame / source.Fps * fps))).OrderBy(m => m.Item2)],
        };
    }
}
