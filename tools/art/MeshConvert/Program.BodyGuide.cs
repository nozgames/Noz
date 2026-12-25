//
//  clip guide: a reference's movement as a clip for our body, with our timing (README "Body keys").
//
//  The reference is an .anim that plays on the mesh, or (with --source-mesh, or a GLB or FBX) a clip
//  the importer retargets onto it in memory; nothing is written but the clip (and the retargeted
//  reference, as a draft in artifacts/temp/guide/ for a look). Rows: the clip written, planted feet still (FAIL), every
//  wrist and ankle within reach, every elbow and knee folding its way (FAIL), then what carried over
//  (each measure on the reference and ours) and what didn't, and a LOOK: the movement wants an eye.
//

using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Body;
using MeshConvert.Rig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string BodyGuideUsage =
        "MeshConvert clip guide <mesh> <reference.anim|.glb|.fbx> [--source-mesh <its mesh>] [--clip <name in the file>] [--base <our clip>] [--out <file.anim>]\n" +
        "        [--end <our last frame>] [--fps n] [--time \"ref:ours,...\"] [--gain 1|\"hips_y=0.7,chest=1.4,...\"] [--head-gain 0.5] [--speed <m/s>] [--loop 0|1] [--contacts \"left=40:25,right=19:4\"] [--markers \"name=frame,...\"] [--json file]\n" +
        "        (a reference's order of movement, weight shift, hip drop and shoulder turn as a clip for our body, with our timing; says what it doesn't carry)\n";

    private static int ClipGuideCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(BodyGuideUsage);
        var (mesh, source) = (positional[0], positional[1]);
        var sourceMesh = Take(opts, "source-mesh");
        var clipInFile = Take(opts, "clip");
        var baseName = Take(opts, "base");
        var output = Take(opts, "out") ?? Path.Combine(Project.Current.Root, "artifacts", "art", "guide", Path.GetFileNameWithoutExtension(mesh), Path.GetFileNameWithoutExtension(source) + ".anim");
        var o = new GuideOptions
        {
            End = (int)Num(opts, "end", -1), Fps = Num(opts, "fps", 0), HeadGain = (float)Num(opts, "head-gain", 0.5),
            Speed = Num(opts, "speed", -1), Loop = Flag(opts, "loop"),
        };
        // --gain: one number for all, or part=gain pairs (all=, hips, hips_x|y|z, chest, head, hands, lift).
        foreach (var pair in List(Take(opts, "gain")))
        {
            var bits = pair.Split('=');
            var text = bits[^1];
            if (bits.Length > 2 || !float.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var gain)) throw new ArgumentException($"--gain {pair}: a number, or part=number ({string.Join(", ", GuideOptions.Parts)}, all)");
            if (bits.Length == 1 || bits[0] == "all") o.Gain = gain;
            else if (GuideOptions.Parts.Contains(bits[0])) o.Gains[bits[0]] = gain;
            else throw new ArgumentException($"--gain {bits[0]}: one of {string.Join(", ", GuideOptions.Parts)}, all");
        }
        foreach (var pair in List(Take(opts, "time")))
        {
            var bits = pair.Split(':');
            if (bits.Length != 2 || !float.TryParse(bits[0], System.Globalization.CultureInfo.InvariantCulture, out var r) || !float.TryParse(bits[1], System.Globalization.CultureInfo.InvariantCulture, out var ours))
                throw new ArgumentException($"--time {pair}: ref:ours frame pairs, as 0:0,12:18");
            o.Time.Add((r, ours));
        }
        foreach (var pair in List(Take(opts, "contacts")))
        {
            var bits = pair.Split('=', ':');
            if (bits.Length != 3 || bits[0] is not ("left" or "right") || !float.TryParse(bits[1], System.Globalization.CultureInfo.InvariantCulture, out var from) || !float.TryParse(bits[2], System.Globalization.CultureInfo.InvariantCulture, out var to))
                throw new ArgumentException($"--contacts {pair}: left|right=<first>:<last> frames of the reference the ball is down");
            o.Contacts[bits[0] == "left" ? 0 : 1] = (from, to);
        }
        foreach (var pair in List(Take(opts, "markers")))
        {
            var bits = pair.Split('=');
            if (bits.Length != 2 || !double.TryParse(bits[1], System.Globalization.CultureInfo.InvariantCulture, out var frame)) throw new ArgumentException($"--markers {pair}: name=frame");
            o.Markers.Add((bits[0], frame));
        }
        var json = Take(opts, "json");
        NoMore(opts);
        if (Master.InAssets(output)) throw new ArgumentException($"--out {output}: a guided clip is a draft, not an asset (artifacts/art/guide/ by default)");
        if (!output.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"--out {output}: an .anim");
        if (Path.GetFullPath(output).Equals(Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"--out {output}: that is the reference itself");
        if (!File.Exists(source)) throw new ArgumentException($"no {source}");

        var (rig, _) = BodyOf(mesh);
        var body = Garment.Worn.Read(mesh)?.BodyPath ?? mesh;
        string refPath;
        var retargeted = false;
        if (source.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) && sourceMesh == null) refPath = source;
        else
        {
            // Retargeted in memory onto our body; the result kept as a draft for a look.
            var imported = ClipPose.Import(new ClipImportOptions { Source = source, Mesh = body, SourceMesh = sourceMesh, ClipName = clipInFile });
            var root = Project.Current.Root;
            refPath = Path.Combine(root, "artifacts", "temp", "guide", Path.GetFileNameWithoutExtension(mesh), RigMath.SanitizeClipName(Path.GetFileNameWithoutExtension(source)) + ".anim");
            Directory.CreateDirectory(Path.GetDirectoryName(refPath)!);
            RigMath.WriteClip(refPath, Path.GetFileNameWithoutExtension(refPath), imported.Run.Bones, Clips.Bases(imported.Run.Bones, imported.Run.Frames), imported.Fps, imported.RootSpeed, imported.Loop, markers: imported.Markers);
            retargeted = true;
        }
        var reference = BodyClip.Load(rig, refPath);
        var baseClip = baseName != null ? BodyClip.Load(rig, ClipPlayback.Resolve(mesh, baseName)) : null;
        var made = BodyGuide.Make(rig, reference, baseClip, o);
        var keys = BodyClip.ToKeys(made.Clip);
        var built = BodyClip.Build(rig, keys);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        BodyClip.Write(output, rig, keys, built.World);

        var l = built.Limits;
        var rows = new List<(string Level, string Text)>
        {
            ("PASS", $"wrote {output}: {made.Clip.World.Count} frames at {made.Clip.Fps:0.#} fps{(retargeted ? $" (the reference retargeted onto {Path.GetFileName(body)}: {refPath})" : "")}"),
            (built.SlideCm > BuildSlideFailCm ? "FAIL" : "PASS", $"planted feet slide {built.SlideCm:0.0} cm at most{(built.SlideAt.Length > 0 ? $" ({built.SlideAt})" : "")} (limit {BuildSlideFailCm})"),
            (l.ShortCm > BuildShortFailCm ? "FAIL" : "PASS", l.ShortFrames == 0 ? "every wrist and ankle within reach" : $"out of reach on {l.ShortFrames} limb frames, {l.ShortCm:0.0} cm at most ({l.ShortAt}): lower --gain, or a --base nearer the reference's posture"),
            (l.WrongBend > 0 ? "LOOK" : "PASS", l.WrongBend == 0 ? "every elbow and knee folds the way it can" : $"{l.WrongBend} limb frames may fold the wrong way (first: {l.WrongAt})"),
        };
        foreach (var (level, text) in rows) Log.Info($"{level} {text}");
        Log.Info("  carried (reference -> ours):");
        foreach (var (what, r, ours) in made.Measures) Log.Info($"    {what,-38} {r,10} -> {ours}");
        Log.Info("  order of movement, the reference: " + string.Join(" > ", made.OrderRef));
        Log.Info("  order of movement, ours:          " + string.Join(" > ", made.Order));
        Log.Info("  not carried:");
        foreach (var n in made.NotCarried) Log.Info("    " + n);
        Log.Info($"LOOK the movement: `art.exe look {mesh} clip={output}`, and the reference the same way");
        var fail = rows.Any(r => r.Level == "FAIL");
        var report = new JsonObject
        {
            ["mesh"] = Path.GetFullPath(mesh), ["reference"] = Path.GetFullPath(source), ["retargeted"] = retargeted ? refPath : null, ["anim"] = Path.GetFullPath(output),
            ["verdict"] = fail ? "FAIL" : "LOOK", ["frames"] = made.Clip.World.Count, ["fps"] = made.Clip.Fps, ["stride"] = Math.Round(made.Stride, 3),
            ["carried"] = new JsonArray(made.Measures.Select(m => (JsonNode)new JsonObject { ["what"] = m.What, ["reference"] = m.Reference, ["ours"] = m.Ours }).ToArray()),
            ["orderReference"] = new JsonArray(made.OrderRef.Select(x => (JsonNode)x).ToArray()),
            ["order"] = new JsonArray(made.Order.Select(x => (JsonNode)x).ToArray()),
            ["notCarried"] = new JsonArray(made.NotCarried.Select(x => (JsonNode)x).ToArray()),
        };
        Log.Info("RESULT " + report.ToJsonString());
        if (json != null) File.WriteAllText(json, report.ToJsonString(Indented));
        return fail ? 2 : 0;
    }
}
