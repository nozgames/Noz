//
//  `rig rom`: the pose test's poses as one clip of the mesh (a range-of-motion clip), one pose a
//  frame, in the poses' own order, with exactly one marker a pose, named after it, on the frame
//  that holds it. Frame k of the clip is pose k as `rig pose` skins it, so what the pose test
//  counts on a pose is what the editor shows on that marker (weight paint mode, T for the stretch
//  overlay, Up/Down to step the markers) and what the game would draw.
//
//  The clip is written beside the mesh's other clips (<mesh name>/<name>.anim) and listed in the
//  mesh's clips. A joint moved afterwards changes the rest pose the keys are written against:
//  run it again then.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class RomResult
{
    public string Name = "", AnimPath = "";
    public List<(string Name, double Frame)> Markers = [];
    public double Fps;
    public bool MeshChanged;
    public float Error;             // the farthest a vertex of the clip's frames is from the pose it holds, metres
    public List<StretchCount> Overlay = [];     // per marker: the editor's stretch overlay on the clip's frame (EditorStretch.cs)
    public List<StretchCount> Posed = [];       // the same on the pose as `rig pose` skins it
    public string? EditorScript;

    public JsonObject Json(string mesh) => new()
    {
        ["mesh"] = mesh, ["clip"] = Name, ["anim"] = AnimPath.Replace('\\', '/'), ["fps"] = Fps, ["frames"] = Markers.Count,
        ["markers"] = new JsonArray(Markers.Select((m, k) => (JsonNode)new JsonObject
        {
            ["name"] = m.Name, ["frame"] = m.Frame,
            ["overlay"] = k < Overlay.Count ? Overlay[k].Json() : null, ["overlayPose"] = k < Posed.Count ? Posed[k].Json() : null,
        }).ToArray()),
        ["error_mm"] = Math.Round(Error * 1000, 3), ["meshChanged"] = MeshChanged, ["editorScript"] = EditorScript?.Replace('\\', '/'),
    };
}

public static class RigRom
{
    public const double DefaultFps = 2;     // half a second a pose when the clip plays

    public static RomResult Run(string meshPath, List<PoseDef> poses, string name = "rom", double fps = DefaultFps, bool write = true)
    {
        if (poses.Count == 0) throw new ArgumentException("no poses");
        var rig = Rigged.Load(meshPath);
        var bones = RigMath.ReadBones(meshPath);
        var count = bones.Count;
        var frames = new Pose[poses.Count][];
        var held = new Posed[poses.Count];
        for (var f = 0; f < poses.Count; f++)
        {
            held[f] = PoseTest.Apply(rig, poses[f]);
            var world = new Matrix4x4[count];
            for (var j = 0; j < count; j++) world[j] = bones[j].Model * held[f].Move[j];
            frames[f] = new Pose[count];
            for (var j = 0; j < count; j++)
            {
                var parent = bones[j].ParentIndex;
                var local = parent >= 0 && Matrix4x4.Invert(world[parent], out var inverse) ? world[j] * inverse : world[j];
                frames[f][j] = Matrix4x4.Decompose(local, out var scale, out var rotation, out var translation)
                    ? new Pose(translation, Quaternion.Normalize(rotation), scale)
                    : new Pose(local.Translation, Quaternion.Identity, Vector3.One);
            }
        }
        var result = new RomResult { Name = RigMath.SanitizeClipName(name), Fps = fps };
        result.AnimPath = ClipPose.AnimPathFor(meshPath, result.Name);
        for (var f = 0; f < poses.Count; f++) result.Markers.Add((poses[f].Name, f));
        if (!write) return result;

        Directory.CreateDirectory(Path.GetDirectoryName(result.AnimPath)!);
        RigMath.WriteClip(result.AnimPath, result.Name, bones, Clips.Bases(bones, frames), fps, 0, false, lossless: true, markers: result.Markers);
        var text = File.ReadAllText(meshPath);
        var updated = RigMath.SetClip(text.Replace("\r\n", "\n"), result.Name, $"{Path.GetFileNameWithoutExtension(meshPath)}/{result.Name}.anim");
        result.MeshChanged = updated != text.Replace("\r\n", "\n");
        if (result.MeshChanged) File.WriteAllText(meshPath, updated);

        // What was written, read back: each frame against the pose it holds, and the editor's
        // overlay counted on the frame (what the marker shows) and on the pose.
        var again = Rigged.Load(meshPath);
        var play = ClipPlayback.Load(again, result.AnimPath);
        if (play.Frames != poses.Count) throw new InvalidDataException($"{result.AnimPath} has {play.Frames} frames for {poses.Count} poses");
        var edges = EditorStretch.Edges(again.File);
        var weights = again.File.Weights();
        for (var f = 0; f < poses.Count; f++)
        {
            var skinned = play.Skin(f);
            for (var v = 0; v < skinned.P.Length; v++) result.Error = MathF.Max(result.Error, (skinned.P[v] - held[f].P[v]).Length());
            result.Overlay.Add(EditorStretch.Count(again, skinned, edges, weights));
            result.Posed.Add(EditorStretch.Count(again, held[f], edges, weights));
        }
        return result;
    }

    // An editor script (`editor --script <file>`) that opens the mesh in weight paint with the
    // stretch overlay on, holds each marker of the clip and asserts the overlay's counts there:
    // the cross-check of the two programs in one command. A count may differ by the vertices whose
    // ratio sits within EditorStretch.NearShare of a mark (float maths on either side).
    public static string EditorScript(RomResult rom, string asset)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"# rig rom's cross-check (MeshConvert rig rom --editor-script): clip {rom.Name} of {asset}, a marker a pose; written by the tool, run with\n");
        sb.Append("#   editor --project <the project holding the mesh> --background --script <this file> --quit-after 120\n");
        sb.Append("# each marker held in weight paint, the stretch overlay's counts asserted as `rig rom --json` has them (markers[].overlay); a failed step ends the run with exit code 1\n");
        sb.Append($"open {asset}\nframes 10\nmeshweight mode on\nmeshweight stretch on\nframes 2\n");
        for (var k = 0; k < rom.Markers.Count; k++)
        {
            var (name, _) = rom.Markers[k];
            var c = rom.Overlay[k];
            sb.Append($"meshweight marker {name}\nframes 2\nmeshweight marker expect {name}\nmeshweight stretch info\n");
            sb.Append($"meshweight stretch expect squashed ge {Math.Max(0, c.Squashed - c.Near)}\nmeshweight stretch expect squashed le {c.Squashed + c.Near}\n");
            sb.Append($"meshweight stretch expect stretched ge {Math.Max(0, c.Stretched - c.Near)}\nmeshweight stretch expect stretched le {c.Stretched + c.Near}\n");
            sb.Append($"log rom: {name} squashed {c.Squashed} stretched {c.Stretched} (near a mark {c.Near}): as the editor counts\n");
        }
        sb.Append($"log rom: every marker of {rom.Name} agrees\nquit\n");
        return sb.ToString();
    }
}
