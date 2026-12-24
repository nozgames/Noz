//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A recorded take (docs/LiveCapture.md "Record"): the frames received between record start
//  and stop, retargeted onto the character without smoothing (a take is raw), resampled to 30
//  frames a second by their arrival times (each joint's pose between the two frames around a
//  sample, slerped), and written as a native clip with a key on every frame on every joint the
//  stream moves (rotation; the hips' translation too):
//
//    <project>/<staging>/mocap/<character>/take_NNN[_name].anim  the clip (never under assets/,
//                                                                 never added to the .mesh)
//    <staging> is the project's scratch folder, editor.cfg [editor] staging_path (default staging).
//    <take>.json   the sender's address, the rates (frames received, a second, kept), the
//                  calibration, the conventions (handedness, rest, turn), the mapped joints and the
//                  stream's names nothing took
//    <take>.vmc    the raw stream as received (VmcLog), when kept: retarget it again later with
//                  other conventions
//
//  The mesh editor lists the folder's takes beside the mesh's clips (marked take; Animate plays
//  them); a save never writes them.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Editor.Graphics3D;

public static class LiveTake
{
    public const float Fps = 30f;
    public const string Prefix = "take_";

    // The project's scratch folder (editor.cfg [editor] staging_path, default staging) and its takes.
    public static string StagingPath => EditorApplication.Config?.StagingPath is { Length: > 0 } s ? s : "staging";
    public static string FolderLabel => StagingPath.TrimEnd('/') + "/mocap";

    public static string Folder(string projectRoot, string character) =>
        Path.GetFullPath(Path.Combine(projectRoot, StagingPath, "mocap", character));

    // The next take's file name (without extension): take_001, take_002 ... then _name.
    public static string NextName(string folder, string? name)
    {
        var highest = 0;
        if (Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder, Prefix + "*.anim"))
            {
                var stem = Path.GetFileNameWithoutExtension(file)[Prefix.Length..];
                var digits = stem.Split('_', 2)[0];
                if (int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) highest = Math.Max(highest, n);
            }
        var safe = name == null ? "" : SafeName(name);
        return $"{Prefix}{highest + 1:000}" + (safe.Length > 0 ? "_" + safe : "");
    }

    // A take's files: the clip, the record beside it, the raw stream.
    public static readonly string[] Extensions = [".anim", ".json", ".vmc"];

    // A name as a file name keeps it: letters, digits, `_` and `-`.
    public static string SafeName(string name) => new(name.Trim().Where(c => char.IsLetterOrDigit(c) || c is '_' or '-').ToArray());

    // Renames a take's files together (null, or why not: no such take, a bad or taken name).
    public static string? Rename(string folder, string name, string newName)
    {
        var safe = SafeName(newName);
        if (safe.Length == 0) return $"`{newName}` is not a take name (letters, digits, _ and -)";
        if (safe == name) return null;
        if (!File.Exists(Path.Combine(folder, name + ".anim"))) return $"no take `{name}` in {folder}";
        foreach (var extension in Extensions)
            if (File.Exists(Path.Combine(folder, safe + extension))) return $"`{safe}` is taken ({safe}{extension})";
        foreach (var extension in Extensions)
        {
            var from = Path.Combine(folder, name + extension);
            if (File.Exists(from)) File.Move(from, Path.Combine(folder, safe + extension));
        }
        return null;
    }

    // Deletes a take's files together (null, or why not).
    public static string? Delete(string folder, string name)
    {
        if (!File.Exists(Path.Combine(folder, name + ".anim"))) return $"no take `{name}` in {folder}";
        foreach (var extension in Extensions)
        {
            var path = Path.Combine(folder, name + extension);
            if (File.Exists(path)) File.Delete(path);
        }
        return null;
    }

    // The takes in a folder, by name (the .anim files).
    public static List<string> List(string? folder)
    {
        if (folder == null || !Directory.Exists(folder)) return [];
        return [.. Directory.EnumerateFiles(folder, "*.anim").Where(AnimFile.IsAnimFile).Order(StringComparer.OrdinalIgnoreCase)];
    }

    // The frames as a clip on the retarget's character (its conventions, calibration and
    // reference; no smoothing). Frames with no mapped bone are left out.
    public static AnimFile Build(LiveRetarget live, IReadOnlyList<VmcFrame> frames, out int used)
    {
        var rig = live.Rig;
        var retarget = new LiveRetarget(rig) { Conventions = live.Conventions.Clone() };
        retarget.Conventions.Smooth = false;
        retarget.CopyState(live);
        var poses = new List<(double Time, JointPose[] Local)>(frames.Count);
        foreach (var frame in frames)
        {
            if (retarget.MappedIn(frame) == 0) continue;
            var local = new JointPose[rig.JointCount];
            retarget.Pose(frame, local);
            poses.Add((frame.Time, local));
        }
        used = poses.Count;
        var anim = new AnimFile { Fps = Fps, Loop = false };
        if (poses.Count == 0)
        {
            anim.End = 0;
            return anim;
        }
        var start = poses[0].Time;
        var count = Math.Max(1, (int)Math.Floor((poses[^1].Time - start) * Fps + 1e-6) + 1);
        anim.End = count - 1;
        var joints = new List<int>();
        for (var j = 0; j < rig.JointCount; j++)
            if (retarget.SourceOf(j) >= 0) joints.Add(j);
        var hips = retarget.HipsJoint;
        var bones = joints.ToDictionary(j => j, j => new AnimBone { Name = rig.BoneNames[j] });
        var at = 0;
        var sample = new JointPose[rig.JointCount];
        var previous = new Dictionary<int, Vector3>();
        for (var f = 0; f < count; f++)
        {
            var time = start + f / (double)Fps;
            while (at + 1 < poses.Count && poses[at + 1].Time <= time) at++;
            var a = poses[at];
            var b = at + 1 < poses.Count ? poses[at + 1] : a;
            var span = b.Time - a.Time;
            var t = span > 1e-9 ? (float)Math.Clamp((time - a.Time) / span, 0, 1) : 0f;
            for (var j = 0; j < rig.JointCount; j++) sample[j] = JointPose.Lerp(a.Local[j], b.Local[j], t);
            foreach (var j in joints)
            {
                ref readonly var rest = ref rig.RestPose[j];
                var key = Quaternion.Normalize(Quaternion.Conjugate(rest.Rotation) * sample[j].Rotation);
                var euler = RigImporter.ToEulerXyz(key, previous.TryGetValue(j, out var p) ? p : null);
                previous[j] = euler;
                bones[j].Rotation.Add(new AnimKey(f, euler));
                if (j == hips)
                {
                    var offset = Vector3.Transform(sample[j].Translation - rest.Translation, Quaternion.Conjugate(rest.Rotation));
                    offset /= new Vector3(rest.Scale.X != 0 ? rest.Scale.X : 1, rest.Scale.Y != 0 ? rest.Scale.Y : 1, rest.Scale.Z != 0 ? rest.Scale.Z : 1);
                    bones[j].Translation.Add(new AnimKey(f, offset));
                }
            }
        }
        foreach (var j in joints) anim.Bones.Add(bones[j]);
        return anim;
    }

    public sealed record Written(string Anim, string Json, string? Raw, int Frames, int Received, int Used, double Seconds);

    // The take's files in the folder (created); name: NextName's.
    public static Written Write(LiveRetarget live, IReadOnlyList<VmcFrame> frames, string? raw, string folder, string name, string? sender, string character)
    {
        Directory.CreateDirectory(folder);
        var anim = Build(live, frames, out var used);
        var animPath = Path.Combine(folder, name + AnimFile.Extension);
        anim.File = animPath;
        File.WriteAllText(animPath, anim.Write());
        string? rawPath = null;
        if (raw != null)
        {
            rawPath = Path.Combine(folder, name + ".vmc");
            File.WriteAllText(rawPath, raw);
        }
        var seconds = frames.Count > 1 ? frames[^1].Time - frames[0].Time : 0;
        var unmapped = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var frame in frames)
            foreach (var bone in live.Unmapped(frame)) unmapped.Add(bone);
        var c = live.Conventions;
        var info = new JsonObject
        {
            ["take"] = name,
            ["character"] = character,
            ["sender"] = sender,
            ["recorded"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["seconds"] = Math.Round(seconds, 3),
            ["framesReceived"] = frames.Count,
            ["framesUsed"] = used,
            ["receivedPerSecond"] = seconds > 0 ? Math.Round((frames.Count - 1) / seconds, 2) : 0,
            ["fps"] = Fps,
            ["frames"] = (int)(anim.End ?? 0) + 1,
            ["conventions"] = new JsonObject
            {
                ["handed"] = c.LeftHanded ? "left" : "right",
                ["rest"] = c.Rest == LiveRest.TPose ? "tpose" : "stream",
                ["turn"] = c.Turn,
                ["smoothLive"] = c.Smooth,
                ["smoothTake"] = false,
            },
            ["calibrated"] = live.Calibration != null,
            ["calibration"] = live.Calibration is { } cal ? FrameJson(cal) : null,
            ["hipsUnit"] = Math.Round(live.Unit, 5),
            ["mapped"] = new JsonArray([.. live.MappedJoints().Select(n => (JsonNode)JsonValue.Create(n))]),
            ["unmapped"] = new JsonArray([.. unmapped.Select(n => (JsonNode)JsonValue.Create(n))]),
            ["anim"] = Path.GetFileName(animPath),
            ["raw"] = rawPath != null ? Path.GetFileName(rawPath) : null,
        };
        var jsonPath = Path.Combine(folder, name + ".json");
        File.WriteAllText(jsonPath, info.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return new Written(animPath, jsonPath, rawPath, (int)(anim.End ?? 0) + 1, frames.Count, used, seconds);
    }

    // ---- retake: a take retargeted again from its raw stream ----

    public sealed record Retaken(string Name, int FramesBefore, int FramesAfter, double WorstDegrees, string? WorstJoint, int WorstFrame,
        double MeanDegrees, JsonObject? ConventionsBefore, bool Written, string? Error);

    // The take's .vmc read again and retargeted with the retarget's conventions and calibration;
    // compared with its .anim (each mapped joint's model-space rotation, frame by frame: the worst
    // and the mean); with write, the .anim and .json written again (the .vmc left as it is; the
    // .json keeps when it was recorded and says when it was retargeted).
    public static Retaken Retake(LiveRetarget live, string folder, string name, bool write)
    {
        var anim = Path.Combine(folder, name + AnimFile.Extension);
        var raw = Path.Combine(folder, name + ".vmc");
        var json = Path.Combine(folder, name + ".json");
        if (!File.Exists(anim)) return Failed(name, $"no take `{name}` in {folder}");
        if (!File.Exists(raw)) return Failed(name, $"the take `{name}` has no {name}.vmc (recorded with raw off): nothing to retarget again");
        var frames = VmcReplay.ReadFrames(raw);
        if (frames.Count == 0) return Failed(name, $"{name}.vmc holds no frames");
        JsonObject? before = null;
        try { before = File.Exists(json) ? JsonNode.Parse(File.ReadAllText(json)) as JsonObject : null; }
        catch (System.Text.Json.JsonException) { }

        var rig = live.Rig;
        var old = AnimFile.Load(anim);
        var again = Build(live, frames, out _);
        var a = new AnimSampler(rig, old);
        var b = new AnimSampler(rig, again);
        var la = new JointPose[rig.JointCount];
        var lb = new JointPose[rig.JointCount];
        var ma = new JointPose[rig.JointCount];
        var mb = new JointPose[rig.JointCount];
        int oldFrames = (int)(old.End ?? 0) + 1, newFrames = (int)(again.End ?? 0) + 1;
        double worst = 0, sum = 0;
        var count = 0;
        string? worstJoint = null;
        var worstFrame = 0;
        for (var f = 0; f < Math.Min(oldFrames, newFrames); f++)
        {
            a.Base(f, la);
            b.Base(f, lb);
            AnimSampler.ModelPoses(rig.Parents, la, ma);
            AnimSampler.ModelPoses(rig.Parents, lb, mb);
            for (var j = 0; j < rig.JointCount; j++)
            {
                if (live.SourceOf(j) < 0) continue;
                var dot = Math.Min(1.0, Math.Abs((double)Quaternion.Dot(Quaternion.Normalize(ma[j].Rotation), Quaternion.Normalize(mb[j].Rotation))));
                var deg = 2 * Math.Acos(dot) * 180 / Math.PI;
                sum += deg;
                count++;
                if (deg > worst)
                {
                    worst = deg;
                    worstJoint = rig.BoneNames[j];
                    worstFrame = f;
                }
            }
        }
        var conventions = before?["conventions"]?.DeepClone() as JsonObject;
        if (write)
        {
            var sender = before?["sender"]?.GetValue<string>();
            var character = before?["character"]?.GetValue<string>() ?? "";
            var written = Write(live, frames, null, folder, name, sender, character);
            if (JsonNode.Parse(File.ReadAllText(written.Json)) is JsonObject info)
            {
                if (before?["recorded"] is { } recorded) info["recorded"] = recorded.DeepClone();
                info["retargeted"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                info["raw"] = Path.GetFileName(raw);
                if (conventions != null) info["conventionsBefore"] = conventions.DeepClone();
                File.WriteAllText(written.Json, info.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        return new Retaken(name, oldFrames, newFrames, Math.Round(worst, 2), worstJoint, worstFrame, count > 0 ? Math.Round(sum / count, 2) : 0, conventions, write, null);
    }

    private static Retaken Failed(string name, string error) => new(name, 0, 0, 0, null, 0, 0, null, false, error);

    public static JsonObject RetakeJson(Retaken r) => new()
    {
        ["take"] = r.Name,
        ["error"] = r.Error,
        ["framesBefore"] = r.FramesBefore,
        ["framesAfter"] = r.FramesAfter,
        ["worstDeg"] = r.WorstDegrees,
        ["worstJoint"] = r.WorstJoint,
        ["worstFrame"] = r.WorstFrame,
        ["meanDeg"] = r.MeanDegrees,
        ["conventionsBefore"] = r.ConventionsBefore?.DeepClone(),
        ["written"] = r.Written,
    };

    // A frame's bones as received (for the take's record of its calibration).
    public static JsonObject FrameJson(VmcFrame frame)
    {
        var bones = new JsonObject();
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            if (!frame.Has(i)) continue;
            var p = frame.Positions[i];
            var q = frame.Rotations[i];
            bones[HumanoidNames.Humanoid[i].Name] = new JsonArray(R(p.X), R(p.Y), R(p.Z), R(q.X), R(q.Y), R(q.Z), R(q.W));
        }
        var root = new JsonArray(R(frame.RootPosition.X), R(frame.RootPosition.Y), R(frame.RootPosition.Z),
            R(frame.RootRotation.X), R(frame.RootRotation.Y), R(frame.RootRotation.Z), R(frame.RootRotation.W));
        return new JsonObject { ["root"] = frame.HasRoot ? root : null, ["bones"] = bones };
    }

    private static JsonNode R(float v) => JsonValue.Create(Math.Round(v, 6))!;
}
