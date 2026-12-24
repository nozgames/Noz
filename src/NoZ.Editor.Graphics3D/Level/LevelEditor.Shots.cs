//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `level shots`: the open level as it is edited, its shot-only solids against what is drawn
//  (LevelShotCheck), or with `walk` every drawn floor and wall that holds a player against where
//  a shot at it stops, or with `holes` where the look leaves the room through a wall that isn't drawn. Logs what it found and never fails on it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private const string ShotsUsage = "level shots <x|-x|z|-z|y|-y|all|walk|holes|view|eye <x y z> <yaw> <pitch> [fov]|marker <qa_name>|all> [names <a,b,..>] [step <m>] [min <m>] [inset <m>] [box <min xyz> <max xyz>] [recheck]";
    private const int MaxShotFindings = 32;     // an eye, or all the axes

    // The way the shots fly. `all`: the four sides and straight down.
    private static readonly (string Name, Vector3 Direction)[] ShotAxes =
        [("x", Vector3.UnitX), ("-x", -Vector3.UnitX), ("z", Vector3.UnitZ), ("-z", -Vector3.UnitZ), ("-y", -Vector3.UnitY), ("y", Vector3.UnitY)];

    private string? CheckShots(string[] args)
    {
        if (args.Length < 3) return ShotsUsage;
        if (_scene.IsLoading) return "level shots: wait for level expect pieces first";
        var from = args[2];
        var axes = from == "all" ? ShotAxes[..5] : ShotAxes.Where(a => a.Name == from).ToArray();
        if (axes.Length == 0 && from is not ("walk" or "holes" or "view" or "eye" or "marker")) return ShotsUsage;
        var i = 3;
        var eyes = new List<LevelReviewCamera>();
        if (from == "view")
        {
            var view = View.TransformView;
            if (!view.Perspective) return "level shots: the view is orthographic; give an axis or eye";
            eyes.Add(LevelReviewCamera.LookingAt(from, view.Eye, view.Eye - view.ToEye, View.Orbit.Camera.FieldOfView * 180f / MathF.PI));
        }
        else if (from == "eye")
        {
            if (args.Length < 8) return ShotsUsage;
            i = 8;
            var fieldOfView = 70f;
            if (args.Length > 8 && float.TryParse(args[8], System.Globalization.CultureInfo.InvariantCulture, out var degrees))
            {
                if (!(degrees is > 0f and < 170f)) return "level shots: expected a field of view in degrees";
                fieldOfView = degrees;
                i = 9;
            }
            // As a marker's: yaw 0 looks along -Z, positive to the left; positive pitch looks up.
            eyes.Add(new LevelReviewCamera(from, new Vector3(Float(args[3]), Float(args[4]), Float(args[5])),
                Math.Clamp(Float(args[7]), -LevelReviewCamera.MaxPitch, LevelReviewCamera.MaxPitch), Float(args[6]), fieldOfView));
        }
        else if (from == "marker")
        {
            if (args.Length < 4) return ShotsUsage;
            i = 4;
        }
        if (eyes.Exists(e => !float.IsFinite(e.Eye.LengthSquared() + e.Forward.LengthSquared()))) return "level shots: expected a finite eye";

        var settings = new ShotCheckSettings();
        string[]? names = null;
        var recheck = false;
        while (i < args.Length)
        {
            switch (args[i])
            {
                case "names" when i + 1 < args.Length: names = Names(args[i + 1]); i += 2; break;
                case "recheck" when from is "view" or "eye" or "marker": recheck = true; i++; break;
                case "recheck": return "level shots: recheck looks through an eye: give view, eye or marker";
                case "step" when i + 1 < args.Length: settings.Step = Float(args[i + 1]); i += 2; break;
                case "min" when i + 1 < args.Length: settings.MinSize = Float(args[i + 1]); i += 2; break;
                case "inset" when i + 1 < args.Length: settings.Inset = Float(args[i + 1]); i += 2; break;
                case "box" when i + 6 < args.Length:
                    settings.Min = new Vector3(Float(args[i + 1]), Float(args[i + 2]), Float(args[i + 3]));
                    settings.Max = new Vector3(Float(args[i + 4]), Float(args[i + 5]), Float(args[i + 6]));
                    if (!float.IsFinite(settings.Min.LengthSquared() + settings.Max.LengthSquared()) ||
                        settings.Min.X >= settings.Max.X || settings.Min.Y >= settings.Max.Y || settings.Min.Z >= settings.Max.Z)
                        return "level shots: expected finite min below max on all axes";
                    i += 7;
                    break;
                default: return ShotsUsage;
            }
        }
        if (!(settings.Step >= 0.005f && settings.Step <= 1f && settings.MinSize >= 0f && settings.Inset > 0f && float.IsFinite(settings.MinSize + settings.Inset)))
            return "level shots: expected step 0.005 to 1, min 0 or more and inset over 0 (metres)";

        var assembly = LevelAssembly.Assemble(Level, obj => _scene.Piece(obj).Piece, LevelDocument.FindEntitySource);
        foreach (var warning in assembly.Warnings) return "level shots: " + warning;
        if (from == "marker")
        {
            if (ReviewEyes(assembly.Markers, args[3], eyes) is { } problem) return "level shots: " + problem;
            from = args[3] == "all" ? $"{eyes.Count} markers" : args[3];
        }
        var entities = new List<(string, Vector3[], uint[])>();
        foreach (var entity in assembly.Entities)
            if (_scene.Entity(entity.Asset) is { Indices.Length: > 0 } model)
                entities.Add((entity.Name, model.Positions.Select(p => Vector3.Transform(p, entity.Matrix)).ToArray(), model.Indices));
        var check = new LevelShotCheck(assembly.Nodes, entities);
        if (names?.FirstOrDefault(n => !check.Has(n)) is { } missing)
            return $"level shots: no part or placement `{missing}`";
        Func<string, bool>? meant = names == null ? null : name => names.Any(n => LevelShotCheck.Named(name, n));

        if (from is "walk" or "holes")
        {
            if (EyeHeight() is not { } height) return "level shots: " + NoEyeHeight;
            var feet = LevelBakeInput.Walkable(assembly.Nodes, LevelBuilder.NavConfig(_document.Path + ".meta", EditorApplication.Config));
            if (feet.Length == 0) return "level shots: nowhere to walk";
            if (from == "holes")
            {
                foreach (var line in HoleLines(feet.Length, check.Holes(feet, height, settings, meant))) Log.Info(line);
                return null;
            }
            foreach (var line in WalkLines(feet.Length, check.Walk(feet, height, settings, meant))) Log.Info(line);
            return null;
        }

        var about = $"{check.SolidCount} shot-only solids, {check.ShotTriangles} shot and {check.DrawnTriangles} drawn triangles";
        if (eyes.Count == 0)
        {
            var found = new List<ShotFinding>();
            foreach (var (name, direction) in axes) found.AddRange(check.Along(direction, name, settings, meant));
            foreach (var line in ShotLines($"{from}: {about};", LevelShotCheck.Sorted(found), null)) Log.Info(line);
        }
        var again = recheck ? new ShotRechecks() : null;
        if (eyes.Count > 1) Log.Info($"level shots {from}: {about}");
        foreach (var eye in eyes)
        {
            var found = check.Through(eye, settings, meant);
            foreach (var line in ShotLines(eyes.Count > 1 ? eye.Name + ":" : $"{eye.Name}: {about};", found, eye,
                         again == null ? null : gap => again.Look(check, gap, eye, settings, meant))) Log.Info(line);
        }
        if (again != null) Log.Info(again.Summary());
        return null;
    }

    // Each line ends with the camera the shot came from, looking at the point, as camera_sheet takes it.
    internal static IEnumerable<string> WalkLines(int places, List<ShotWalkFinding> found)
    {
        yield return $"level shots walk: {places} places to stand; {found.Count(f => f.Fault == ShotFault.Passes)} drawn surfaces flown through, {found.Count(f => f.Fault == ShotFault.Air)} shot surfaces in the air" +
                     (found.Count > MaxShotFindings ? $" (the first {MaxShotFindings})" : "");
        foreach (var f in found.Take(MaxShotFindings))
        {
            var far = float.IsFinite(f.Depth) ? FormattableString.Invariant($"{f.Depth:0.00} m") : "ever";
            yield return FormattableString.Invariant($"{(f.Fault == ShotFault.Air ? $"in the air: {f.Part}, nothing drawn behind it for {far}" : $"flown through: {f.Part}, for {far}")}, {f.Area:0.00} m² at {Vec(f.At)}, camera ") +
                         Tuple(LevelReviewCamera.LookingAt("walk", f.Eye, f.At, 60f));
        }
    }

    internal static IEnumerable<string> HoleLines(int places, List<HoleFinding> found)
    {
        yield return $"level shots holes: {places} places to stand; {found.Count} places where the look leaves the room and nothing is drawn" +
                     (found.Count > MaxShotFindings ? $" (the first {MaxShotFindings})" : "");
        foreach (var f in found.Take(MaxShotFindings))
            yield return FormattableString.Invariant($"hole: {(f.Part == "" ? "no solid either" : f.Part)}, {f.Area:0.00} m² at {Vec(f.At)}, from {Vec(f.Min)} to {Vec(f.Max)}, camera ") +
                         Tuple(LevelReviewCamera.LookingAt("holes", f.Eye, f.At, 60f));
    }

    // Through an eye each line ends with the camera that puts its point in the middle, as
    // camera_sheet takes it. `recheck`: what is said under each gap.
    internal static IEnumerable<string> ShotLines(string what, List<ShotFinding> found, LevelReviewCamera? eye, Func<ShotFinding, string>? recheck = null)
    {
        int Count(ShotFault fault) => found.Count(f => f.Fault == fault && !f.Outside);
        yield return $"level shots {what} {Count(ShotFault.Gap)} gaps, {Count(ShotFault.Inset)} inset" +
                     (eye != null ? $", {Count(ShotFault.Passes)} flown through" : $", {found.Count(f => f.Outside)} outside") +
                     (found.Count > MaxShotFindings ? $" (the first {MaxShotFindings})" : "");
        foreach (var f in found.Take(MaxShotFindings))
        {
            yield return FormattableString.Invariant($"{(f.Outside ? "outside " : "")}{Word(f)}: {f.Solid} from {f.From}, {SizeAt(f)}, {f.Area:0.00} m² in all") +
                         (eye is { } e ? ", camera " + Tuple(e.CloseUp(f.At, f.Width, f.Height)) : "");
            if (recheck != null && f.Fault == ShotFault.Gap) yield return recheck(f);
        }
    }

    private static string SizeAt(in ShotFinding f) => FormattableString.Invariant($"{f.Width:0.00} x {f.Height:0.00} m at {Vec(f.At)}");

    private static string Tuple(in LevelReviewCamera c) =>
        FormattableString.Invariant($"[{c.Eye.X:0.###},{c.Eye.Y:0.####},{c.Eye.Z:0.###},{c.Pitch:0.##},{c.Yaw:0.##},{c.FieldOfView:0.#}]");

    // The camera its printed tuple reads back as: what anyone who types the line measures through.
    internal static LevelReviewCamera Printed(in LevelReviewCamera c)
    {
        var n = Tuple(c).Trim('[', ']').Split(',').Select(Float).ToArray();
        return new LevelReviewCamera(c.Name, new Vector3(n[0], n[1], n[2]), n[3], n[4], n[5]);
    }

    private static string Word(in ShotFinding f) => f.Fault switch
    {
        ShotFault.Gap => "gap",
        ShotFault.Inset => FormattableString.Invariant($"inset {f.Depth:0.00} m"),
        _ => float.IsFinite(f.Depth) ? FormattableString.Invariant($"flown through for {f.Depth:0.00} m") : "flown through",
    };

    // `recheck`: every listed gap once more through its own close camera (LevelShotCheck.Recheck).
    internal sealed class ShotRechecks
    {
        private readonly List<string> _still = [];
        private int _count;

        public string Look(LevelShotCheck check, ShotFinding gap, LevelReviewCamera eye, ShotCheckSettings settings, Func<string, bool>? meant)
        {
            var close = Printed(eye.CloseUp(gap.At, gap.Width, gap.Height));
            var found = check.Recheck(gap, close, settings, meant);
            _count++;
            if (found.Now is { } still) _still.Add($"{still.Solid} from {still.From}");
            var others = string.Concat(found.Others.Select(o => $"; also in view: {(o.Solid == gap.Solid ? "another gap of this solid" : "a gap of " + o.Solid)}, {SizeAt(o)}"));
            // As `eye` takes it: yaw before pitch.
            var again = FormattableString.Invariant($"; again with eye [{close.Eye.X},{close.Eye.Y},{close.Eye.Z},{close.Yaw},{close.Pitch},{close.FieldOfView}]");
            return "recheck: " + (found.Now is { } now ? "still there, " + SizeAt(now)
                : found.Inset is { } inset ? "gone, " + Word(inset) + " there" : "gone") + others + again;
        }

        public string Summary() => _count == 0 ? "level shots recheck: no gap to look at again"
            : $"level shots recheck: {_count} gaps looked at again, {_still.Count} still there, {_count - _still.Count} gone" +
              (_still.Count > 0 ? ". Still there: " + string.Join(", ", _still.Take(4)) + (_still.Count > 4 ? $" and {_still.Count - 4} more" : "") : "");
    }

    private const string NoEyeHeight = $"editor.cfg needs [{LevelReviewCamera.ConfigSection}] {LevelReviewCamera.EyeHeightKey}, the player's eye above the feet in metres";

    private static float? EyeHeight() =>
        float.TryParse(EditorApplication.Config?.GetString(LevelReviewCamera.ConfigSection, LevelReviewCamera.EyeHeightKey, ""),
            System.Globalization.CultureInfo.InvariantCulture, out var height) && height is > 0f and < 10f ? height : null;

    // The views of the level's review markers (LevelReviewCamera): all of them, or the one named.
    private static string? ReviewEyes(IReadOnlyList<LevelMarker> markers, string name, List<LevelReviewCamera> eyes)
    {
        if (EyeHeight() is not { } height) return NoEyeHeight;
        var problems = new List<string>();
        eyes.AddRange(LevelReviewCamera.Of(name == "all" ? markers : markers.Where(m => m.Name == name), height, problems));
        if (eyes.Count == 0)
            return problems.Count > 0 ? problems[0] : name == "all" ? $"the level has no {LevelReviewCamera.Prefix}* marker" : $"no {LevelReviewCamera.Prefix}* marker `{name}`";
        foreach (var problem in problems) Log.Warning("level shots: " + problem);
        return null;
    }
}
