//
//  A check's fault list (`MeshConvert garment check`, `garment sheets`): everything over a limit
//  in a judged row, one entry per cause, worst first. Each says where it is (the item's part, its
//  place at rest, its weights), the pose or the clip and frame, how far over the limit, whose it
//  is to put right (the garment's, the body's, the clip's, the kit's), the command likely to, and
//  names a close-up placed on it. It is what to read instead of the sheets.
//
//  The same fault in several rows is one entry (its worst row) with the others under `also`.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Garment;

public sealed class Fault
{
    public string Kind = "";                // rest | holes | own | limb | stretch | rigid
    public string Row = "";                 // rest, "pose <name>" or a clip's name
    public int Frame = -1;                  // the clip's frame; -1: a pose or rest
    public float Value, Limit;              // in Unit
    public string Unit = "mm";
    public string Whose = "";               // garment | body | clip | kit
    public string What = "";                // one line: what is wrong
    public string Where = "";               // the item's part, place at rest and weights, or the body's faces
    public string Why = "";                 // the measure that says whose it is
    public string Fix = "";                 // the command likely to put it right, or why there is none
    public List<string> Also = [];          // the other rows it shows in
    public Vector3 At, Way;                 // for the close-up: the place in the pose, the way to look from
    public string Picture = "";
    public string Key = "";

    public float Score => Limit > 0 ? Value / Limit : 1 + Value;
    public bool IsPose => Row.StartsWith("pose ", StringComparison.Ordinal);
    public string Stage => Frame >= 0 ? $"{Row} f{Frame}" : Row;

    // In `rig doctor`'s form (rank, level, blame, kind, where: the pose or clip:frame, value, limit,
    // at, text, fix, crop: the close-up's full path) so one reader shows both lists, and the
    // garment's own fields beside them (row, frame, unit, whose, what, place, why, also, picture).
    public JsonObject Json(int rank = 0, string? folder = null) => new()
    {
        ["rank"] = rank, ["level"] = "fail", ["blame"] = Whose, ["kind"] = Kind,
        ["where"] = Frame >= 0 ? $"{Row}:{Frame}" : IsPose ? Row["pose ".Length..] : Row,
        ["value"] = Math.Round(Value, 3), ["limit"] = Math.Round(Limit, 3),
        ["at"] = new JsonArray(Math.Round(At.X, 4), Math.Round(At.Y, 4), Math.Round(At.Z, 4)),
        ["text"] = $"{What}. {Why}",
        ["fix"] = Fix,
        ["crop"] = Picture.Length == 0 ? null : folder == null ? Picture : Path.GetFullPath(Path.Combine(folder, Picture)).Replace('\\', '/'),
        ["row"] = Row, ["frame"] = Frame, ["unit"] = Unit, ["whose"] = Whose, ["what"] = What, ["place"] = Where, ["why"] = Why,
        ["also"] = new JsonArray(Also.Select(a => (JsonNode)a).ToArray()), ["picture"] = Picture,
    };
}

public sealed class FaultContext
{
    public string Item = "";                // the item's file name, as a command takes it
    public string Body = "";
    public string KitCommand = "";          // `MeshConvert garment kit ...` without its margin
    public float Margin;                    // the cover margin checked with, metres
    public float Height;
    public float Gap = 0.006f;              // the recipe's
    public string Held = "";              // a held item's bone (its recipe's hold)
    public List<OpenRule> Openings = [];    // the recipe's `open` lines: skin through their rim is the opening's to fix
    public float OpenMargin;                // the fit's gap: an opening's margin when its line has none
}

public static class GarmentFaults
{
    private static string F(float value, string format = "0.###") => value.ToString(format, CultureInfo.InvariantCulture);
    private static string Mm(float metres) => F(metres * 1000, "0.0");
    private static string Place(Vector3 p) => $"{F(p.X)} {F(p.Y)} {F(p.Z)}";

    // "Bone w Bone w" with `share` of it moved to `bone`, as `garment part ... weights` takes it.
    private static string Toward(string set, string bone, float share)
    {
        var words = set.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var weights = new List<(string Bone, float W)>();
        for (var k = 0; k + 1 < words.Length; k += 2) weights.Add((words[k], float.Parse(words[k + 1], CultureInfo.InvariantCulture)));
        for (var k = 0; k < weights.Count; k++) weights[k] = (weights[k].Bone, weights[k].W * (1 - share));
        var at = weights.FindIndex(w => w.Bone == bone);
        if (at >= 0) weights[at] = (bone, weights[at].W + share);
        else weights.Add((bone, share));
        var kept = weights.OrderByDescending(w => w.W).Take(RigMath.MaxInfluences).ToList();
        var total = kept.Sum(w => w.W);
        return string.Join(" ", kept.Select(w => $"{w.Bone} {F(w.W / total, "0.##")}"));
    }

    // One limb, whichever of its bones is named: a hand's fingers are the hand, a foot's toes the foot.
    private static string Limb(string bone)
    {
        var side = bone.StartsWith("Left", StringComparison.Ordinal) ? "Left" : bone.StartsWith("Right", StringComparison.Ordinal) ? "Right" : "";
        var rest = bone[side.Length..];
        return side + (rest.StartsWith("Hand", StringComparison.Ordinal) ? "Hand" : rest.StartsWith("Toe", StringComparison.Ordinal) || rest == "Foot" ? "Foot" : rest);
    }

    // The trunk's share of a set alone (no bone of a limb the part cannot follow), or "" when it has none.
    private static string Without(string set, Func<string, bool> drop)
    {
        var words = set.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var weights = new List<(string Bone, float W)>();
        for (var k = 0; k + 1 < words.Length; k += 2)
            if (!drop(words[k])) weights.Add((words[k], float.Parse(words[k + 1], CultureInfo.InvariantCulture)));
        var total = weights.Sum(w => w.W);
        return total <= 0 ? "" : string.Join(" ", weights.Select(w => $"{w.Bone} {F(w.W / total, "0.##")}"));
    }

    // Everything over a limit in the judged rows (rows[0] is rest), one entry per cause, worst first.
    // A final item (no recipe) is never built again: a recipe command on it is no fix; what is the
    // garment's is fixed in place (the weights, a part's place, an opening) or by hand in the mesh
    // editor (the tool's command for a fitted item kept as a hint of what to change).
    public static void ForFinal(List<Fault> faults, string item)
    {
        foreach (var f in faults)
            if (f.Fix.Contains($"garment ", StringComparison.Ordinal) && f.Fix.Contains(item, StringComparison.Ordinal) && !f.Fix.StartsWith("MeshConvert garment kit", StringComparison.Ordinal) && !InPlaceFix(f.Fix, item))
                f.Fix = $"by hand in the mesh editor, or in place on the item as it stands (garment reskin|weight|part <n> weights|move|turn|scale|open|gradient): {item} is final (no recipe), nothing rebuilds it. What a fitted item's command would change: {f.Fix}";
    }

    // Faces off their plane as written (Measures.NotPlanar): the importer warns of each, and the cut
    // in place (MeshConvert planar, the build's own last step) puts them right without moving a vertex.
    public static Fault NotPlanar(JsonObject notPlanar, string item)
    {
        var count = notPlanar["count"]!.GetValue<int>();
        var worst = notPlanar["worst"]!.AsArray();
        static float N(JsonNode? x) => float.Parse(x!.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
        Vector3 At(JsonNode? n) => n?["at"] is JsonArray a ? new Vector3(N(a[0]), N(a[1]), N(a[2])) : Vector3.Zero;
        return new Fault
        {
            Kind = "planar", Row = "rest", Value = count, Limit = 0, Way = Vector3.UnitZ, Unit = "faces", Whose = "garment", Key = "planar",
            What = $"{count} faces off their plane: the editor's importer warns `face is not planar` for each (the editor test ProjectMeshes fails on any)",
            Where = string.Join("; ", worst.Select(w => $"face {w!["face"]} at ({string.Join(' ', w["at"]!.AsArray().Select(x => x!.ToString()))}): {w["offMm"]} mm off, {w["sizeMm"]} mm across")),
            Why = "a corner off the face's plane by more than a tenth of its size and 0.1 mm, as written: something moved a polygon's corners apart after it was cut (a fit, a hold, an edit by hand)",
            Fix = $"MeshConvert planar {item}",
            At = At(worst.FirstOrDefault()),
        };
    }

    // A fix that acts on a final item in place (Program.InPlace.cs: GarmentInPlace) stays as it is.
    public static bool InPlaceFix(string fix, string item)
    {
        var prefix = $"MeshConvert garment ";
        if (!fix.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var words = fix[prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3 || words[1] != item) return false;
        return words[0] switch
        {
            "weight" => words[2] is "assign" or "smooth",
            "part" => words.Length > 3 && int.TryParse(words[2], out _) && words[3] is "weights" or "move" or "turn" or "scale",
            "open" => words[2] is not ("off" or "none"),
            "reskin" or "gradient" or "weights" => true,
            _ => false,
        };
    }

    public static List<Fault> List(IReadOnlyList<WearNumbers> rows, WearLimits limits, FaultContext c)
    {
        var h = c.Height;
        var found = new Dictionary<string, Fault>(StringComparer.Ordinal);
        var carried = new List<string>();
        void Add(Fault fault)
        {
            if (!found.TryGetValue(fault.Key, out var has)) { found[fault.Key] = fault; return; }
            var (keep, other) = fault.Score > has.Score ? (fault, has) : (has, fault);
            keep.Also = [.. has.Also, .. fault.Also, $"{other.Stage} {F(other.Value, other.Unit == "mm" ? "0.0" : "0.##")}{(other.Unit == "faces" ? "" : " " + other.Unit)}"];
            found[fault.Key] = keep;
        }

        // The opening a bone's skin is cut for, and the command that makes it wider.
        OpenRule? OpenFor(string bone) => bone.Length == 0 ? null : c.Openings.Find(o => o.Names(bone));
        string Wider(OpenRule o, float by) =>
            $"MeshConvert garment open {c.Item} {o.Key} --margin {F((o.Margin ?? c.OpenMargin) + by)}   (the opening {Mm(by)} mm wider round {o.Key}'s skin; try a sweep first: garment try {c.Item} --sweep \"open {o.Key.Replace(' ', ',')} --margin {{}}\" --values ...)";
        for (var r = 0; r < rows.Count; r++)
        {
            var m = rows[r];
            if (m.Hard) continue;
            if (r == 0 && m.Under + m.Crossings > 0)
            {
                // Only crossings (nothing under the skin): the place is the crossings', not the deepest point's.
                var crossingsOnly = m.Under == 0;
                var opening = OpenFor(crossingsOnly ? m.CrossBone : m.UnderBone);
                Add(new Fault
                {
                    Kind = "rest", Key = "rest", Row = m.Name, Value = m.UnderDepth * 1000, Limit = 0, Whose = "garment",
                    What = crossingsOnly
                        ? $"{m.Crossings} crossings at rest (an edge of the item through the skin or the skin's through the item), nothing under the skin, at {(m.CrossBone.Length > 0 ? m.CrossBone : "the skin")}"
                        : $"{m.Under} points under the skin and {m.Crossings} crossings at rest, the deepest {Mm(m.UnderDepth)} mm at {m.UnderBone}",
                    Where = crossingsOnly ? m.CrossWhat : m.UnderWhat + (m.Crossings > 0 && m.CrossWhat.Length > 0 ? $"; crossings: {m.CrossWhat}" : ""),
                    Why = opening != null ? $"{m.UnderBone}'s skin comes through the rim of the opening cut for it (open {opening.Key}): the opening is too small there" : "the fit left it there (its notes say where the push gave up)",
                    Fix = opening != null ? Wider(opening, 0.004f) : $"MeshConvert garment fit {c.Item} min {F(MathF.Max(c.Gap * 0.5f, 0.003f) + 0.002f)}   (or gap {F(c.Gap + 0.003f)}; a rigid part: garment part {c.Item} <n> cloth)",
                    At = crossingsOnly ? m.CrossAt : m.UnderAt, Way = crossingsOnly ? m.CrossWay : Vector3.UnitZ,
                });
            }
            if (m.Holes > limits.Holes)
            {
                var next = MathF.Ceiling(MathF.Max(c.Margin * 1.6f, c.Margin + 0.01f) / 0.005f) * 0.005f;
                Add(new Fault
                {
                    Kind = "holes", Key = "holes", Row = m.Name, Frame = m.HoleFrame, Value = m.Holes, Limit = limits.Holes, Unit = "faces", Whose = "kit",
                    What = $"{m.Holes} body faces the kit leaves out show: a hole in the skin",
                    Where = $"the body's faces at {m.HolesAt}",
                    Why = $"the kit's margin ({Mm(c.Margin)} mm) keeps too little skin drawn around what the cloth covers at rest",
                    Fix = $"{c.KitCommand} --margin {F(next)}   (try it first: MeshConvert garment check {c.Item} --margin {F(next)})",
                    At = m.HoleAt, Way = m.HoleWay,
                });
            }
            var ownLimit = m.OwnLimit > 0 ? m.OwnLimit : limits.Through * h;
            if (m.OwnDepth > ownLimit && m.OwnIsRest) { if (r > 0) carried.Add(m.OwnFrame >= 0 ? $"{m.Name} f{m.OwnFrame}" : m.Name); }
            else if (m.OwnDepth > ownLimit)
            {
                var body = m.OwnOff <= limits.OffAnchor * h;
                var rest = m.OwnRestAt;
                Add(new Fault
                {
                    Kind = "own", Key = $"own|{(body ? "body" : "garment")}|{m.OwnPart}|{m.OwnBone}", Row = m.Name, Frame = m.OwnFrame, Value = m.OwnDepth * 1000, Limit = ownLimit * 1000,
                    Whose = body ? "body" : "garment",
                    What = $"the wearer's skin at {m.OwnBone} comes {Mm(m.OwnDepth)} mm through {(m.OwnRigid ? $"rigid part {m.OwnPart}" : "the cloth")}{(m.OwnRegion.Length > 0 ? $" (the {m.OwnRegion}: limit {Mm(ownLimit)} mm)" : "")}",
                    Where = m.OwnWhat,
                    Why = body
                        ? $"the cloth there is {Mm(m.OwnOff)} mm from where the skin under it at rest carries it: it follows its skin and the skin folds over it, the body's weights at {m.OwnBone}"
                        : $"the cloth there is {Mm(m.OwnOff)} mm from where the skin under it at rest carries it: it has left its skin, the garment's weights",
                    Fix = body
                        ? $"the body: its weights around {m.OwnBone} (MeshConvert rig weight on {c.Body}), then MeshConvert garment {c.Item}"
                        : m.OwnRigid
                            ? $"MeshConvert garment part {c.Item} {m.OwnPart} weights {Toward(m.OwnSet, m.OwnBone, 0.2f)}   (more of {m.OwnBone}, whose skin comes through; its set is {m.OwnSet})"
                            : $"MeshConvert garment weight {c.Item} assign {m.OwnBone} 0.3 --mode add --where \"sphere {Place(rest)} {F(0.04f * h)}\"",
                    At = m.OwnAt, Way = m.OwnWay,
                });
            }
            if (m.LimbDepth > limits.LimbThrough * h && OpenFor(m.LimbBone) is { } through)
                Add(new Fault
                {
                    Kind = "limb", Key = $"limb|open|{through.Key}", Row = m.Name, Frame = m.LimbFrame, Value = m.LimbDepth * 1000, Limit = limits.LimbThrough * h * 1000,
                    Whose = "garment",
                    What = $"{m.LimbBone} goes {Mm(m.LimbDepth)} mm through the rim of its opening",
                    Where = m.LimbWhat,
                    Why = $"the item has an opening for {through.Key} ({Mm(through.Margin ?? c.OpenMargin)} mm round their skin at rest); {m.LimbBone} moves past its rim here",
                    Fix = Wider(through, MathF.Max(0.004f, m.LimbDepth)),
                    At = m.LimbAt, Way = m.LimbWay,
                });
            else if (m.LimbDepth > limits.LimbThrough * h)
            {
                var whose = limits.LimbWhose(m, h);
                var flare = m.LimbRest > 3 * c.Gap;
                var trunk = m.LimbRigid ? Without(m.LimbSet, bone => bone.Contains("Leg", StringComparison.Ordinal) || bone.Contains("Arm", StringComparison.Ordinal)) : "";
                if (trunk == m.LimbSet) trunk = "";     // on the trunk already: its weights have nothing more to give
                Add(new Fault
                {
                    Kind = "limb", Key = $"limb|{whose}|{m.LimbPart}|{Limb(m.LimbBone)}", Row = m.Name, Frame = m.LimbFrame, Value = m.LimbDepth * 1000, Limit = limits.LimbThrough * h * 1000,
                    Whose = whose,
                    What = $"{m.LimbBone} goes {Mm(m.LimbDepth)} mm through {(m.LimbRigid ? $"rigid part {m.LimbPart}" : "the cloth")}",
                    Where = m.LimbWhat,
                    Why = whose switch
                    {
                        "body" => $"{m.LimbBone}'s skin there is {Mm(m.LimbSkinOff)} mm from where its bone alone would carry it, as far as it goes through or farther: the body's weights took that skin into the cloth",
                        "clip" => m.LimbRoom <= limits.NoRoom * h
                            ? $"the cloth there is {Mm(m.LimbRoom)} mm from the body: {m.LimbBone} passes that near it and no garment has room"
                            : $"{m.LimbBone} comes to {Mm(MathF.Max(0, m.LimbRoom - m.LimbDepth))} mm of the body itself there, past cloth {Mm(m.LimbRoom)} mm off it: the {(m.Name.StartsWith("pose ", StringComparison.Ordinal) ? "pose" : "clip")} holds it to the body, and only cloth thinner than that clears it",
                        _ => $"the garment stands {Mm(m.LimbRoom)} mm off the body there ({Mm(m.LimbRest)} mm at rest), in {m.LimbBone}'s way ({m.LimbBone}'s skin {Mm(m.LimbSkinOff)} mm off its bone): its shape{(c.Held.Length > 0 ? $" (the whole item held by {c.Held})" : m.LimbRigid ? trunk.Length > 0 ? " or where its weights carry the part" : " (the part is weighted to the trunk alone)" : flare ? " (the hang keeps the model's flare)" : "")}",
                    },
                    Fix = whose switch
                    {
                        "body" => $"the body: its weights around {m.LimbBone} (MeshConvert rig doctor {c.Body} --joint {m.LimbBone}, rig tune), then MeshConvert garment {c.Item}",
                        "clip" => m.Name.StartsWith("pose ", StringComparison.Ordinal)
                            ? $"the pose ({m.Name[5..]}: where {m.LimbBone} is held): nothing in the item helps"
                            : $"the clip ({m.Name}.anim{(m.LimbFrame >= 0 ? $" around frame {m.LimbFrame}" : "")}): nothing in the item helps",
                        _ when c.Held.Length > 0 => $"the item's size or place on {c.Held}: MeshConvert garment hold {c.Item} {c.Held} --rim <higher>  (sat higher, so smaller), or garment place {c.Item} turn <x> <y> <z>; else the pose: where {m.LimbBone} is held there",
                        _ => m.LimbRigid
                            ? (trunk.Length > 0 ? $"MeshConvert garment part {c.Item} {m.LimbPart} weights {trunk}   (holds it to the trunk, out of a swinging limb's way; its set is {m.LimbSet}); else " : "") +
                              $"the part's place or size: MeshConvert garment part {c.Item} {m.LimbPart} move <dx> <dy> <dz> | scale <sx> <sy> <sz> (flatter: the axis out of the body)"
                            : flare
                                ? $"MeshConvert garment hang {c.Item} follow 0.5   (the hang halfway from the model's flare to the legs; the model's hem there otherwise)"
                                : $"MeshConvert garment fit {c.Item} gap {F(MathF.Max(0.002f, c.Gap - 0.002f))}",
                    },
                    At = m.LimbAt, Way = m.LimbWay,
                });
            }
            if (m.StretchP99 > limits.Stretch)
                Add(new Fault
                {
                    Kind = "stretch", Key = "stretch", Row = m.Name, Frame = m.StretchFrame, Value = m.StretchP99, Limit = limits.Stretch, Unit = "x", Whose = "garment",
                    What = $"one edge in a hundred is over x{F(m.StretchP99, "0.00")} its length, the longest x{F(m.StretchMax, "0.00")}",
                    Where = $"the longest at rest {Place(m.StretchAt)}: {m.StretchBones}", Why = "neighbouring vertices on bones that part",
                    Fix = $"MeshConvert garment weight {c.Item} smooth 2 --where \"sphere {Place(m.StretchAt)} {F(0.05f * h)}\"",
                    At = m.StretchPlace, Way = m.StretchWay,
                });
            if (m.RigidChange > limits.Rigid)
            {
                var first = m.RigidSet.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "<Bone>";
                Add(new Fault
                {
                    Kind = "rigid", Key = $"rigid|{m.RigidPart}", Row = m.Name, Frame = m.RigidFrame, Value = m.RigidChange * 100, Limit = limits.Rigid * 100, Unit = "%", Whose = "garment",
                    What = $"rigid part {m.RigidPart} changes size by {F(m.RigidChange * 100, "0")}%",
                    Where = $"part {m.RigidPart}: {m.RigidSet}", Why = "its one weight set is on bones that turn apart here",
                    Fix = $"MeshConvert garment part {c.Item} {m.RigidPart} weights {first} 1   (one bone keeps its shape; or the bones of one chain)",
                    At = m.RigidAt, Way = m.RigidWay,
                });
            }
        }
        // The rest fault of a wholly rigid item, carried by its bone into rows over the own limit: one
        // fault (rest's), the rows named under it, not one more of their own.
        if (carried.Count > 0 && found.TryGetValue("rest", out var restFault))
            restFault.Why += $"; the bone carries it into {carried.Count} row(s) over the own limit at the same depth ({string.Join(", ", carried.Take(6))}{(carried.Count > 6 ? ", ..." : "")}): counted here once";
        return [.. found.Values.OrderByDescending(f => f.Score).ThenBy(f => f.Key, StringComparer.Ordinal)];
    }

    public static string Text(IReadOnlyList<Fault> faults, int judged)
    {
        var sb = new StringBuilder();
        if (faults.Count == 0) return $"faults: none in {judged} judged rows.\n";
        sb.Append($"faults, worst first ({faults.Count}; one per cause, its worst row first):\n");
        for (var k = 0; k < faults.Count; k++)
        {
            var f = faults[k];
            var over = f.Unit switch
            {
                "faces" => $"{F(f.Value, "0")} faces (limit {F(f.Limit, "0")})",
                "edges" => $"{F(f.Value, "0")} edges (limit {F(f.Limit, "0")})",
                "x" => $"x{F(f.Value, "0.00")} (limit x{F(f.Limit, "0.##")})",
                "%" => $"{F(f.Value, "0")}% (limit {F(f.Limit, "0")}%)",
                _ => $"{F(f.Value, "0.0")} mm (limit {F(f.Limit, "0.0")})",
            };
            // The head line and `try:` as `rig doctor` writes its faults (rank, level, what is
            // measured, value against limit, the pose or clip:frame, the place), so one reader
            // takes both lists; everything here is over a limit, so every level is FAIL.
            var state = f.Frame >= 0 ? $"{f.Row}:{f.Frame}" : f.IsPose ? f.Row["pose ".Length..] : f.Row;
            const string pad = "         ";
            sb.Append($"{k + 1,3} FAIL {f.Kind} {over} in {state}, at ({F(f.At.X)} {F(f.At.Y)} {F(f.At.Z)})\n");
            sb.Append($"{pad}{f.What}\n");
            sb.Append($"{pad}where: {f.Where}\n");
            sb.Append($"{pad}whose: the {f.Whose}'s: {f.Why}\n");
            if (f.Also.Count > 0) sb.Append($"{pad}also: {string.Join(", ", f.Also)}\n");
            sb.Append($"{pad}try: {f.Fix}\n");
            if (f.Picture.Length > 0) sb.Append($"{pad}look: {f.Picture}\n");
        }
        return sb.ToString();
    }

    // A close-up placed on the fault, in its pose or clip frame, as the kit draws it (red: under the skin).
    public static Canvas Shot(Composed worn, Fault fault, int number, GarmentRecipe? recipe, List<PoseDef> poses, int size = 620)
    {
        Posed? posed = null;
        if (fault.IsPose)
        {
            var pose = poses.Find(p => p.Name == fault.Row[5..]);
            if (pose != null) posed = PoseTest.Apply(worn.Kit, pose);
        }
        else if (fault.Row != "rest")
        {
            var path = ClipPlayback.Resolve(worn.Body.Path, fault.Row);
            if (File.Exists(path))
            {
                var play = ClipPlayback.Load(worn.Kit, path);
                posed = play.Skin(Math.Clamp(fault.Frame, 0, play.Frames - 1));
            }
        }
        var h = worn.Body.Mesh.H;
        var way = fault.Way.LengthSquared() > 1e-10f ? fault.Way : Vector3.UnitZ;
        var view = new View { Name = "fault", Centre = fault.At, Radius = (fault.Kind is "holes" or "limb" ? 0.2f : 0.16f) * h, Back = Vector3.Normalize(way + new Vector3(0, 0.3f, 0)) };
        var caption = $"#{number} {fault.Stage}: {fault.Kind} {F(fault.Value, fault.Unit == "mm" ? "0.0" : "0.##")} {fault.Unit}, ({fault.Whose})";
        var shot = RigRender.Shot(worn.Kit, view, new ShotOptions
        {
            Width = size, Height = size, Positions = posed?.P, Heads = posed?.Heads, Tails = posed?.Tails, Bones = false, Wire = true, Caption = caption,
            Colour = GarmentRender.Colours(worn, "worn", posed, recipe),
        });
        // A ring on the place itself (the picture's middle).
        const int Segments = 32;
        var ring = 0.07f * size;
        var yellow = new Rgba32(255, 225, 40);
        for (var k = 0; k < Segments; k++)
        {
            float a = k * MathF.Tau / Segments, b = (k + 1) * MathF.Tau / Segments;
            shot.Line(size * 0.5f + ring * MathF.Cos(a), size * 0.5f + ring * MathF.Sin(a), size * 0.5f + ring * MathF.Cos(b), size * 0.5f + ring * MathF.Sin(b), 2f, yellow);
        }
        return shot;
    }
}
