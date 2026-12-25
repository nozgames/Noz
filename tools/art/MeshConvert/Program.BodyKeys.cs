//
//  `clip keys`, `clip build`, `clip guide`: a clip as body keys a person can read and edit, and back
//  (Body/, README "Body keys").
//
//    clip keys <mesh> <clip> [--out <file.keys>] [--weapon <prop>|left|right] [--plants 0] [--tolerance 1] [--json file]
//        the keys file (default artifacts/art/keys/<mesh>/<clip>.keys), then a round trip: the keys
//        built again and laid on the clip, every joint's head in cm and turn in degrees. FAIL over
//        1.5 cm or 4 degrees on the body's joints (10 degrees on a finger).
//    clip build <mesh> <file.keys> [--out <file.anim>] [--replace 1] [--lock 0] [--against <clip>] [--json file]
//        the .anim (default beside the keys) from the keys: two-bone arms and legs, hands on the
//        weapon's grips, planted feet locked to the ground at root_speed, markers from the keys.
//        FAIL when a planted foot still slides over 2 cm or a wrist or ankle is out of reach by over
//        2 cm; LOOK when an elbow or knee may fold the wrong way, or on a twist past the limit.
//    clip guide <mesh> <reference> --out <file.keys> [...]   (Program.BodyGuide.cs)
//

using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Body;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private static int ClipCommand(string[] args) => args.Length == 0 ? throw new ArgumentException(BodyKeysUsage + BodyGuideUsage) : args[0] switch
    {
        "keys" => ClipKeysCommand(args[1..]),
        "build" => ClipBuildCommand(args[1..]),
        "guide" => ClipGuideCommand(args[1..]),
        // What this command was before the art tool had it.
        _ => throw new ArgumentException($"clip {args[0]}: only keys, build and guide are here. All else is `art.exe clip <mesh>:<clip>` (tools/art/ArtTool/GUIDE.md, Clips): from=<file or mesh:clip>, <mesh>:* from=<mesh> for a set, do=\"smooth\", \"untwist arm_l\", \"plant\", \"loop on\"; `art.exe check <mesh>:<clip>` and `art.exe look <mesh> clip=<clip>`"),
    };

    private const string BodyKeysUsage =
        "MeshConvert clip keys <mesh> <clip> [--out <file.keys>] [--weapon <prop>|left|right] [--plants 0] [--tolerance 1] [--joints 1] [--json file]   (a clip as body keys, and its round trip)\n" +
        "MeshConvert clip build <mesh> <file.keys> [--out <file.anim>] [--replace 1] [--lock 0] [--against <clip>] [--json file]   (body keys to an .anim)\n";

    public const float KeysFailCm = 1.5f, KeysFailDegrees = 4f, KeysFailFingerDegrees = 10f;
    public const float BuildSlideFailCm = 2f, BuildShortFailCm = 2f;

    public static (BodyRig Rig, Rigged Rigged) BodyOf(string mesh)
    {
        if (!File.Exists(mesh)) throw new ArgumentException($"no {mesh}");
        var rigged = Rigged.Load(mesh);
        return (BodyRig.Of(rigged.Bones, Path.GetFileName(mesh)), rigged);
    }

    // A weapon by its prop's name (a prop the mesh or its kit lists on a hand), or a hand itself.
    internal static BodyWeapon? WeaponOf(string mesh, Rigged rigged, BodyRig rig, string? name)
    {
        if (name == null) return null;
        if (name is "left" or "right") return new BodyWeapon(name, name == "left" ? 0 : 1, System.Numerics.Matrix4x4.Identity);
        var props = Held.Of(mesh, rigged);
        var prop = props.Find(p => p.Name == name) ?? throw new ArgumentException($"--weapon {name}: {Path.GetFileName(mesh)} holds {(props.Count == 0 ? "no props" : string.Join(", ", props.Select(p => p.Name)))} (or left|right: a hand itself leads)");
        var hand = -1;
        for (var j = prop.Joint; j >= 0 && hand < 0; j = rig.Bones[j].ParentIndex)
        {
            if (j == rig.Arms[0].End) hand = 0;
            if (j == rig.Arms[1].End) hand = 1;
        }
        if (hand < 0) throw new ArgumentException($"--weapon {name}: it hangs from {rig.Short[prop.Joint]}, not a hand");
        if (prop.Joint != rig.Arms[hand].End) throw new ArgumentException($"--weapon {name}: on {rig.Short[prop.Joint]}, below the hand: body keys take a prop on the hand joint itself");
        return new BodyWeapon(name, hand, prop.Local);
    }

    private static string DefaultKeysPath(string mesh, string clip)
    {
        var root = Project.Current.Root;
        return Path.Combine(root, "artifacts", "art", "keys", Path.GetFileNameWithoutExtension(mesh), Path.GetFileNameWithoutExtension(clip) + ".keys");
    }

    private static int ClipKeysCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(BodyKeysUsage);
        var (mesh, clipName) = (positional[0], positional[1]);
        var output = Take(opts, "out") ?? DefaultKeysPath(mesh, clipName);
        var weaponName = Take(opts, "weapon");
        var plants = Flag(opts, "plants") ?? true;
        var tolerance = (float)Num(opts, "tolerance", 1);
        var json = Take(opts, "json");
        var perJoint = Flag(opts, "joints") ?? false;
        NoMore(opts);
        if (Master.InAssets(output)) throw new ArgumentException($"--out {output}: keys are drafts, not assets (artifacts/art/keys/ by default)");
        var (rig, rigged) = BodyOf(mesh);
        var weapon = WeaponOf(mesh, rigged, rig, weaponName);
        var clipFile = ClipPlayback.Resolve(mesh, clipName);
        var clip = BodyClip.Load(rig, clipFile);
        var made = BodyClip.ToKeys(clip, Path.GetFileName(mesh), Path.GetFileNameWithoutExtension(clipFile.Path), weapon, plants, tolerance);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, made.Keys.Text());

        // The round trip: read back from the file as written, built, laid on the clip.
        var keys = BodyKeys.Read(output);
        var free = BodyClip.Build(rig, keys, weapon, lockFeet: false);
        var trip = BodyClip.Compare(rig, clip.World, free.World);
        var locked = plants ? BodyClip.Build(rig, keys, weapon, lockFeet: true) : free;
        var lines = File.ReadAllLines(output).Length;
        var keyCount = keys.Tracks.Sum(t => t.Frames.Count);
        var fail = trip.BodyCm > KeysFailCm || trip.BodyDeg > KeysFailDegrees || trip.FingerDeg > KeysFailFingerDegrees || trip.OtherDeg > KeysFailDegrees;
        Log.Info($"wrote {output}: {keys.Tracks.Count} tracks, {keyCount} keys ({lines} lines) for {clip.World.Count} frames");
        if (made.Overrides > 0) made.Notes.Add($"{made.Overrides} finger, toe, spine or neck joints turn as their rule (curl, bend, share) can't carry: keyed as bones over it");
        if (made.Refined > 0) made.Notes.Add($"{made.Refined} keys added where the body built from the first choice strayed past {BodyClip.AimCm} cm / {BodyClip.AimDegrees} degrees");
        foreach (var note in made.Notes) Log.Info("  " + note);
        if (perJoint)
            foreach (var j in Enumerable.Range(0, rig.Bones.Count).OrderByDescending(j => trip.JointDeg[j]).Take(rig.Bones.Count))
                if (trip.JointCm[j] > 0.05f || trip.JointDeg[j] > 0.5f) Log.Info($"  {rig.Short[j],-22} {trip.JointCm[j],6:0.00} cm {trip.JointDeg[j],6:0.0} deg");
        Log.Info($"{(fail ? "FAIL" : "PASS")} round trip (keys built again, feet free): {trip.Line()}  (limit {KeysFailCm} cm, {KeysFailDegrees} degrees; fingers {KeysFailFingerDegrees})");
        if (plants)
        {
            var spans = keys.Tracks.Where(t => t.Name.StartsWith("foot_", StringComparison.Ordinal)).Sum(t => t.Plants.Count);
            Log.Info($"{(locked.LockMovedCm > BuildSlideFailCm ? "LOOK" : "PASS")} plants: {spans} found; locked to the ground they move a foot {locked.LockMovedCm:0.0} cm off the clip{(locked.LockAt.Length > 0 ? $" ({locked.LockAt})" : "")}: what the clip's own feet slide");
        }
        var result = new JsonObject
        {
            ["mesh"] = Path.GetFullPath(mesh), ["clip"] = clipFile.Path, ["keys"] = Path.GetFullPath(output), ["verdict"] = fail ? "FAIL" : "PASS",
            ["tracks"] = keys.Tracks.Count, ["keyCount"] = keyCount, ["lines"] = lines, ["frames"] = clip.World.Count, ["closedLoop"] = made.Closed,
            ["roundTrip"] = trip.Json(), ["lockMovedCm"] = Math.Round(locked.LockMovedCm, 2), ["lockAt"] = locked.LockAt,
            ["notes"] = new JsonArray(made.Notes.Select(n => (JsonNode)n).ToArray()),
        };
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return fail ? 2 : 0;
    }

    private static int ClipBuildCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(BodyKeysUsage);
        var (mesh, keysPath) = (positional[0], positional[1]);
        if (!File.Exists(keysPath)) throw new ArgumentException($"no {keysPath}");
        var output = Take(opts, "out") ?? Path.ChangeExtension(keysPath, ".anim");
        var replace = Flag(opts, "replace") ?? false;
        var lockFeet = Flag(opts, "lock") ?? true;
        var against = Take(opts, "against");
        var json = Take(opts, "json");
        NoMore(opts);
        Master.Exists(output, "clip build", replace, "--replace 1 (the clip made again from its keys; an `edits` block in it is kept)");
        var (rig, rigged) = BodyOf(mesh);
        var keys = BodyKeys.Read(keysPath);
        var weaponTrack = keys.Tracks.Find(t => t.Name == "weapon");
        var weapon = weaponTrack == null ? null : WeaponOf(mesh, rigged, rig, weaponTrack.Arg);
        var built = BodyClip.Build(rig, keys, weapon, lockFeet);
        var written = BodyClip.Write(output, rig, keys, built.World);
        var back = BodyClip.Load(rig, new ClipFile(output));
        var bake = BodyClip.Compare(rig, built.World, back.World);
        var l = built.Limits;
        var rows = new List<(string Level, string Text)>
        {
            (bake.BodyCm > 0.2f ? "FAIL" : "PASS", $"written {output}: {written.Frames} frames, {written.RKeys + written.TKeys} keys ({written.Mode}), as the game plays it {bake.BodyCm:0.00} cm off the solve"),
            (built.SlideCm > BuildSlideFailCm ? "FAIL" : "PASS", lockFeet ? $"planted feet slide {built.SlideCm:0.0} cm at most{(built.SlideAt.Length > 0 ? $" ({built.SlideAt})" : "")} (limit {BuildSlideFailCm}); the lock moved a foot {built.LockMovedCm:0.0} cm off its keys{(built.LockAt.Length > 0 ? $" ({built.LockAt})" : "")}" : "feet not locked (--lock 0)"),
            (l.ShortCm > BuildShortFailCm ? "FAIL" : "PASS", l.ShortFrames == 0 ? "every wrist and ankle within reach" : $"out of reach on {l.ShortFrames} limb frames, {l.ShortCm:0.0} cm at most ({l.ShortAt}): the limb straightened toward it (limit {BuildShortFailCm})"),
            (l.WrongBend > 0 ? "LOOK" : "PASS", (l.WrongBend == 0 ? "every elbow and knee folds the way it can" : $"{l.WrongBend} limb frames may fold the wrong way (first: {l.WrongAt}): look, and turn the elbow or knee track's direction if so") + (l.WorstFoldAt.Length > 0 ? $" (the farthest against its way: {MathF.Acos(Math.Clamp(l.WorstFold, -1, 1)) * 180 / MathF.PI:0} degrees off, {l.WorstFoldAt}; limit {MathF.Acos(BodyLimitsTable.WrongBendCos) * 180 / MathF.PI:0})" : "")),
            (l.TwistMax > BodyLimitsTable.Twist ? "LOOK" : "PASS", $"largest forearm or shin twist {l.TwistMax:0} degrees ({(l.TwistAt.Length > 0 ? l.TwistAt : "-")}; limit {BodyLimitsTable.Twist:0}, {BodyLimitsTable.Source})"),
        };
        BodyClip.Distance? off = null;
        if (against != null)
        {
            var other = BodyClip.Load(rig, ClipPlayback.Resolve(mesh, against));
            off = BodyClip.Compare(rig, other.World, back.World);
            var near = off.BodyCm <= KeysFailCm && off.BodyDeg <= KeysFailDegrees && off.FingerDeg <= KeysFailFingerDegrees;
            rows.Add((near ? "PASS" : "LOOK", $"against {against}: {off.Line()}{(near ? "" : $" (past {KeysFailCm} cm / {KeysFailDegrees} degrees: what the keys or the feet's lock changed)")}"));
        }
        foreach (var (level, text) in rows) Log.Info($"{level} {text}");
        var fail = rows.Any(r => r.Level == "FAIL");
        var result = new JsonObject
        {
            ["mesh"] = Path.GetFullPath(mesh), ["keys"] = Path.GetFullPath(keysPath), ["anim"] = Path.GetFullPath(output), ["verdict"] = fail ? "FAIL" : rows.Any(r => r.Level == "LOOK") ? "LOOK" : "PASS",
            ["frames"] = written.Frames, ["bakeCm"] = Math.Round(bake.BodyCm, 3), ["slideCm"] = Math.Round(built.SlideCm, 2), ["slideAt"] = built.SlideAt,
            ["lockMovedCm"] = Math.Round(built.LockMovedCm, 2), ["shortFrames"] = l.ShortFrames, ["shortCm"] = Math.Round(l.ShortCm, 2), ["wrongBend"] = l.WrongBend,
            ["twistMax"] = Math.Round(l.TwistMax, 1), ["limits"] = BodyLimitsTable.Source, ["against"] = off?.Json(),
            ["rows"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject { ["level"] = r.Level, ["text"] = r.Text }).ToArray()),
        };
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return fail ? 2 : 0;
    }
}
