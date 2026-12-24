//
//  Is a clip a closed cycle (an idle, a walk, a run: frame `end` is frame 0 again), so that its
//  `.anim` header should say `loop=#true` (docs/MeshFormat.md "The animation format")?
//
//  Measured on the character's own bones, the clip played as the importer bakes it (whole frames,
//  keys, slerp, the rests): every joint's head and tail in model space, the body's travel over the
//  ground (the points' centre, a clip with root motion left in) taken out between two frames, then
//
//    seam    the largest distance a joint point has between the last frame and the first;
//    step    the median of the largest per-frame step (an ordinary frame's motion);
//    swing   the largest distance any joint point gets from where it is at frame 0 (reported).
//
//  A clip is cyclic when its seam is closed (within SeamShare of the body's height, or within
//  SeamSteps ordinary steps when that is more: a cycle whose last frame is the first, or one
//  step short of it) AND it keeps moving through the seam: the step out of frame 0 and the step
//  into the last frame are each at least SettleShare of an ordinary step. A one-shot that comes
//  back to its start (a hit reaction, a swing back to guard, a reload) eases in and out at its
//  ends: on a game's clips those ends are 0.00..0.45 of a step, the cycles' 0.54 and
//  up (a heavy walk the least). A gait may pass its seam at its slowest moment (a strafe, its
//  feet side by side): slower than that, down to SlowShare, it is still a cycle when it goes on the
//  way it came (Onward: the joints' step into the last frame against the one out of frame 0; a
//  one-shot leaves the way it came back from). A clip of any size (SwingShare) that turns back at
//  its seam (under FastOnward) is a one-shot however fast it passes: a swing cut to its guard. Fewer than 3 frames (a held pose) is not a cycle.
//
//  `clip cycles` lists every clip of a mesh (or every mesh under a folder) with these numbers,
//  the verdict and the flag the file has; `--write 1` sets `loop=#true` on the cyclic clips whose
//  header says nothing, changing only that line (RigMath.WithLoopHeader); a header that says
//  `loop=#false` or `#true` is never changed; an additive clip (`additive=`, edits only) is listed
//  and never flagged. RigMath.WriteClip uses the same verdict for a
//  clip it writes with no flag given and none in the file it replaces.
//

using System.Numerics;
using System.Text.Json.Nodes;
using NoZ;

namespace MeshConvert.Rig;

public sealed record CycleMeasure(double Height, double Seam, double Step, double Swing, double SeamVelocity, string Bone, bool Cyclic, string Why)
{
    public double SeamCm => Math.Round(Seam * 100, 2);
    public double StepCm => Math.Round(Step * 100, 2);

    public JsonObject Json() => new()
    {
        ["cyclic"] = Cyclic,
        ["seam_cm"] = SeamCm,
        ["seam_bone"] = Bone,
        ["seam_share"] = Height > 0 ? Math.Round(Seam / Height, 4) : null,
        ["step_cm"] = StepCm,
        ["seam_velocity_steps"] = Step > 0 ? Math.Round(SeamVelocity / Step, 2) : null,
        ["swing_cm"] = Math.Round(Swing * 100, 1),
        ["why"] = Why,
    };
}

public static class ClipCycles
{
    public const double SeamShare = 0.01;       // a closed seam: within 1% of the body's height ...
    public const double SeamSteps = 1.5;        // ... or 1.5 ordinary frame steps, whichever is more
    public const double SettleShare = 0.5;      // at the seam both sides move at least half a median step
    public const double SlowShare = 0.3;        // ... or this much, going on the way they came:
    public const double Onward = 0.8;           // the cosine between the step into the seam and the step out of it
    public const double SwingShare = 0.15;      // a clip that gets this share of the body's height from its start ...
    public const double FastOnward = 0.5;       // ... goes on at least this much the way it came at any speed (an idle's few mm are jitter)

    // Keys alone (a clip being written: its keys are new, the edits kept from the file are not
    // part of what is measured).
    public static CycleMeasure Measure(List<RigBone> bones, RigMath.AnimFile anim)
    {
        var empty = new BoneKeys();
        var keys = bones.Select(b => anim.Bones.GetValueOrDefault(b.Name) ?? empty).ToArray();
        return Measure(bones, anim.End + 1, (f, world, points) => RigMath.JointPoints(bones, j => RigMath.BasisFromKeys(keys[j], f), world, points));
    }

    // A clip as the game plays it (its edits too, GameClip).
    public static CycleMeasure Measure(List<RigBone> bones, GameClip clip, int frames) =>
        Measure(bones, frames, (f, world, points) =>
        {
            clip.World(f, world);
            RigMath.PointsOf(bones, world, points);
        });

    private static CycleMeasure Measure(List<RigBone> bones, int frames, Action<int, Matrix4x4[], List<Vector3>> pose)
    {
        var world = new Matrix4x4[bones.Count];
        var points = new List<Vector3[]>(frames);
        var scratch = new List<Vector3>();
        for (var f = 0; f < frames; f++)
        {
            pose(f, world, scratch);
            points.Add([.. scratch]);
        }
        // The body's height: the rest's joint points (heads and tails).
        RigMath.JointPoints(bones, _ => Matrix4x4.Identity, world, scratch);
        var height = scratch.Count == 0 ? 1 : scratch.Max(p => p.Y) - scratch.Min(p => p.Y);
        if (height <= 1e-4) height = 1;
        // The body's travel over the ground (a clip with root motion left in): the joint points'
        // centre's, taken out, so a walk that moves on compares its poses.
        static Vector3 Centre(Vector3[] p)
        {
            var sum = Vector3.Zero;
            foreach (var v in p) sum += v;
            return sum / Math.Max(1, p.Length);
        }

        double Distance(Vector3[] a, Vector3[] b, bool takeTravel, out int at)
        {
            var travel = Centre(b) - Centre(a);
            var shift = takeTravel ? new Vector3(travel.X, 0, travel.Z) : Vector3.Zero;
            var worst = 0.0;
            at = 0;
            for (var i = 0; i < a.Length; i++)
            {
                var d = (b[i] - shift - a[i]).Length();
                if (d > worst) { worst = d; at = i; }
            }
            return worst;
        }

        if (frames < 3) return new CycleMeasure(height, 0, 0, 0, 0, "", false, "fewer than 3 frames");
        var steps = new double[frames - 1];
        for (var f = 0; f + 1 < frames; f++) steps[f] = Distance(points[f], points[f + 1], true, out _);
        var sorted = steps.OrderBy(s => s).ToArray();
        var step = sorted[sorted.Length / 2];
        var seam = Distance(points[^1], points[0], true, out var seamPoint);
        var swing = 0.0;
        for (var f = 1; f < frames; f++) swing = Math.Max(swing, Distance(points[0], points[f], true, out _));
        // The motion across the seam: out of frame 0 and into the last frame.
        var seamVelocity = Math.Min(steps[0], steps[^1]);
        var bone = bones[seamPoint / 2].Name;

        var onward = Onwards(points[^2], points[^1], points[0], points[1]);

        var closed = seam <= Math.Max(SeamShare * height, SeamSteps * step);
        string why;
        bool cyclic;
        if (!closed)
        {
            cyclic = false;
            why = $"open: the last frame is {seam * 100:0.0} cm from the first ({bone}; closed is within {Math.Max(SeamShare * height, SeamSteps * step) * 100:0.0} cm)";
        }
        else if (seamVelocity >= SettleShare * step && (swing < SwingShare * height || onward >= FastOnward))
        {
            cyclic = true;
            why = $"closed ({seam * 100:0.00} cm) and moving through the seam ({seamVelocity / Math.Max(step, 1e-9):0.00} of an ordinary step on both sides, the way on {onward:0.00})";
        }
        else if (seamVelocity >= SlowShare * step && onward >= Onward)
        {
            cyclic = true;
            why = $"closed ({seam * 100:0.00} cm) and going on through the seam at its slow moment ({seamVelocity / Math.Max(step, 1e-9):0.00} of an ordinary step, the same way on both sides: {onward:0.00})";
        }
        else
        {
            cyclic = false;
            why = $"comes back but settles at its ends ({seamVelocity / Math.Max(step, 1e-9):0.00} of an ordinary step at the seam, the way on {onward:0.00}): a one-shot that returns to its start";
        }
        return new CycleMeasure(height, seam, step, swing, seamVelocity, bone, cyclic, why);
    }

    // How far the points go on the way they came: the cosine between every point's step from a to b and its step from c to d.
    private static double Onwards(Vector3[] a, Vector3[] b, Vector3[] c, Vector3[] d)
    {
        double dot = 0, into = 0, outOf = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var u = b[i] - a[i];
            var v = d[i] - c[i];
            dot += Vector3.Dot(u, v);
            into += u.LengthSquared();
            outOf += v.LengthSquared();
        }
        return dot / Math.Max(1e-12, Math.Sqrt(into * outOf));
    }

    // The clips a mesh lists: (name, the .anim's full path).
    public static List<(string Name, string Path)> MeshClips(string meshPath) =>
        [.. MeshClip.Of(meshPath).Select(c => (c.Name, c.Path))];

    // The meshes a path names: a .mesh, or every .mesh under a folder that lists clips.
    public static List<string> Meshes(string path)
    {
        if (File.Exists(path)) return [Path.GetFullPath(path)];
        if (!Directory.Exists(path)) throw new ArgumentException($"no {path}");
        return [.. Directory.GetFiles(path, "*.mesh", SearchOption.AllDirectories)
            .Where(m => File.ReadAllText(m).Contains("\nclips", StringComparison.Ordinal))
            .Select(Path.GetFullPath).OrderBy(m => m, StringComparer.Ordinal)];
    }

    // Every clip of the meshes: its numbers, the verdict, the flag in its file; with write, the
    // cyclic clips whose header says nothing get loop=#true (the header line only).
    public static JsonObject Run(IEnumerable<string> paths, bool write, Action<string> log)
    {
        var rows = new JsonArray();
        var flagged = new JsonArray();
        foreach (var mesh in paths.SelectMany(Meshes).Distinct())
        {
            List<RigBone> bones;
            List<MeshClip> clips;
            // A variant (a kit) on its body's bones: its own clips only (its parent's are the
            // parent's rows).
            try
            {
                clips = MeshClip.Of(mesh);
                bones = RigMath.ReadBones(MeshClip.BodyOf(mesh));
            }
            catch (Exception e) when (e is InvalidDataException or KdlException or IOException) { continue; }
            var variant = MeshClip.IsVariant(mesh);
            foreach (var clip in clips)
            {
                if (variant && !clip.Own) continue;
                var (name, path) = (clip.Name, clip.Path);
                if (!File.Exists(path)) { log($"{Path.GetFileName(mesh)} {name}: no {path}"); continue; }
                var anim = RigMath.ReadAnim(path);
                var measure = Measure(bones, new GameClip(bones, path, clip.Layer), anim.End + 1);
                var text = File.ReadAllText(path);
                var set = false;
                // A layer (over=) loops as the clip under it: measured as that clip, its file
                // (edits only) never gets a loop line.
                if (clip.Layer != null)
                {
                    var layerRow = measure.Json();
                    layerRow["mesh"] = Path.GetFileNameWithoutExtension(mesh);
                    layerRow["clip"] = name;
                    layerRow["file"] = clip.Layer;
                    layerRow["over"] = clip.Over;
                    layerRow["base"] = path;
                    layerRow["frames"] = anim.End + 1;
                    layerRow["flag"] = anim.Loop;
                    layerRow["set"] = false;
                    rows.Add(layerRow);
                    log($"{Path.GetFileNameWithoutExtension(mesh),-12} {name,-22} layer over {clip.Over}: loops as it does (flag {(anim.Loop is { } f ? (f ? "#true" : "#false") : "none")} in {Path.GetFileName(path)}); its file gets no loop line");
                    continue;
                }
                // An additive clip (`additive=<preview base>`, edits only: a hit reaction played
                // over whatever runs) is a one-shot overlay, not a pose of its own: measured on the
                // rest it reads as a closed cycle, so it is listed and never gets a loop line.
                if (KdlDocument.Parse(text, path).Node("anim")?.Prop("additive") is { } additive)
                {
                    var additiveRow = measure.Json();
                    additiveRow["mesh"] = Path.GetFileNameWithoutExtension(mesh);
                    additiveRow["clip"] = name;
                    additiveRow["file"] = path;
                    additiveRow["additive"] = additive.AsString();
                    additiveRow["frames"] = anim.End + 1;
                    additiveRow["flag"] = anim.Loop;
                    additiveRow["set"] = false;
                    rows.Add(additiveRow);
                    log($"{Path.GetFileNameWithoutExtension(mesh),-12} {name,-22} additive over {additive.AsString()}: an overlay, its file gets no loop line");
                    continue;
                }
                if (write && measure.Cyclic && anim.Loop == null)
                {
                    File.WriteAllText(path, RigMath.WithLoopHeader(text, true));
                    set = true;
                    flagged.Add((JsonNode)Path.GetFullPath(path));
                }
                var row = measure.Json();
                row["mesh"] = Path.GetFileNameWithoutExtension(mesh);
                row["clip"] = name;
                row["file"] = path;
                row["frames"] = anim.End + 1;
                row["fps"] = anim.Fps;
                row["root_speed"] = anim.RootSpeed;
                row["flag"] = anim.Loop;
                row["edits"] = RigMath.ExistingEdits(text.Replace("\r\n", "\n")).Length > 0;
                row["set"] = set;
                rows.Add(row);
                log($"{Path.GetFileNameWithoutExtension(mesh),-12} {name,-22} {(measure.Cyclic ? "cyclic" : "once  ")}  seam {measure.SeamCm,7:0.00} cm  step {measure.StepCm,6:0.00} cm  " +
                    $"seam velocity {(measure.Step > 0 ? measure.SeamVelocity / measure.Step : 0),5:0.00}  swing {measure.Swing * 100,6:0.0} cm  flag {(anim.Loop is { } l ? (l ? "#true " : "#false") : "none  ")}" +
                    (set ? "  -> loop=#true" : "") + $"  ({measure.Why})");
            }
        }
        return new JsonObject
        {
            ["rule"] = $"cyclic: the last frame within max({SeamShare:P0} of the height, {SeamSteps} median steps) of the first, and moving through the seam (both sides at least {SettleShare} of a median step); fewer than 3 frames is not a cycle",
            ["written"] = write,
            ["flagged"] = flagged,
            ["clips"] = rows,
        };
    }
}

// A clip a mesh lists, resolved as the editor's importer resolves it (MeshFile.Variant.cs "own
// clips"): a body's clips; a variant's (a kit's) its parent's, then its own `clips` block's, each
// replacing the parent's of its name in place, new names after. Path is the .anim the keys are
// read from: a layer's (`clip <n> "<file>" over=<m>`) is the parent clip's, its own file (edits
// only) in Layer. Posed as the game plays it (GameClip: the parent clip's keys and edits, then
// the layer's edits).
public sealed record MeshClip(string Name, string Path, bool Own, string? Over = null, string? Layer = null)
{
    // As the score tools and the sheets pose it: an additive clip over the mesh's clip it names.
    public AutoRig.ClipFile Played(List<MeshClip> listed)
    {
        var under = Layer == null && KdlDocument.Parse(File.ReadAllText(Path), Path).Node("anim")?.Prop("additive")?.AsString() is { } name ? listed.Find(c => c.Name == name) : null;
        return new AutoRig.ClipFile(Path, Layer, under);
    }

    public static bool IsVariant(string meshPath) => ParentOf(meshPath) != null;

    // The body a variant's chain ends at (the mesh itself when it isn't a variant).
    public static string BodyOf(string meshPath)
    {
        var at = System.IO.Path.GetFullPath(meshPath);
        for (var depth = 0; depth < 16 && ParentOf(at) is { } parent; depth++) at = parent;
        return at;
    }

    private static string? ParentOf(string meshPath)
    {
        var text = File.ReadAllText(meshPath);
        if (!text.Contains("parent", StringComparison.Ordinal)) return null;
        var parent = KdlDocument.Parse(text, meshPath).Node("parent")?.GetString(0);
        return parent == null ? null : System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(meshPath))!, parent));
    }

    public static List<MeshClip> Of(string meshPath) => Of(System.IO.Path.GetFullPath(meshPath), 0);

    private static List<MeshClip> Of(string meshPath, int depth)
    {
        var document = KdlDocument.Parse(File.ReadAllText(meshPath), meshPath);
        var folder = System.IO.Path.GetDirectoryName(meshPath)!;
        var own = new List<MeshClip>();
        foreach (var node in document.Node("clips")?.Children ?? [])
            if (node.Name == "clip" && node.GetString(0) is { } name && node.GetString(1) is { } file)
                own.Add(new MeshClip(name, System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, file)), true, node.Prop("over")?.AsString()));
        var parentName = document.Node("parent")?.GetString(0);
        if (parentName == null || depth >= 16) return own;
        var inherited = Of(System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, parentName)), depth + 1)
            .Select(c => c with { Own = false, Over = null, Layer = null }).ToList();
        // `hide <n>`: a parent's clip this one doesn't have.
        var hidden = (document.Node("clips")?.Children ?? []).Where(n => n.Name == "hide").Select(n => n.GetString(0)).ToHashSet(StringComparer.Ordinal);
        var clips = inherited.Where(c => !hidden.Contains(c.Name)).ToList();
        foreach (var clip in own)
        {
            var resolved = clip;
            if (clip.Over != null)
            {
                var under = inherited.Find(c => c.Name == clip.Over)
                    ?? throw new InvalidDataException($"{meshPath}: clip `{clip.Name}` is over `{clip.Over}`, which its parent doesn't have ({string.Join(", ", inherited.Select(c => c.Name))})");
                resolved = clip with { Path = under.Path, Layer = clip.Path };
            }
            var at = clips.FindIndex(c => c.Name == clip.Name && !c.Own);
            if (at >= 0) clips[at] = resolved;
            else clips.Add(resolved);
        }
        return clips;
    }
}
