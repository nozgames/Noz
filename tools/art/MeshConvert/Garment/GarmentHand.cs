//
//  A person's work on a worn item is never lost to a tool run (README "Cleaning an
//  item up by hand"). Before any command writes the item again it compares the item on disk with
//  what the tool last wrote (the recipe's `written` marks):
//
//    - what a build can carry: weights painted and places moved on the source's vertices (taken
//      into `painted` and `moved`, GarmentBuild.cs); on an item without an opening also a face's
//      gradient and the sharp edges (its own text is the base of what is written).
//    - what it cannot: a change of topology (a vertex or a face added, removed, merged, split, its
//      corners changed), on an opened item the opening's new vertices moved or weighted again, a
//      face's gradient or the sharp edges changed (an opened item is written from its source).
//      The command refuses (exit 3) naming the item, what was found, and the two ways on: adopt it
//      as it stands (`garment source <item>`) or drop the edits on purpose (`--hand discard`).
//
//  An adopted item (`adopted` in the recipe) is its own source, in place on the body: no place,
//  fit, part shape, lay, hang or opening cut acts on it again, so a rebuild leaves every vertex and
//  face where the person put them. What still acts: its weights (a held item's bone, a loose one's
//  skin where nothing is painted) and the check (its opening lines are judged, not cut).
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Garment;

// A change made by hand the command cannot carry: exit 3, as the unmarked weights' refusal.
public sealed class GarmentHandException(string message) : GarmentPaintedException(message);

// A final item (accepted, `garment accept`: no recipe, no source) is never written by a tool: exit 3.
public sealed class GarmentFinalException(string message) : GarmentPaintedException(message);

// An item is final when it is a worn item (a variant of a body with a surface of its own) and has
// no garment recipe beside it: accepted (`garment accept`), or made outside the tool. Only a person
// edits it, in the mesh editor; the tool reads it (check, sheets, shots, measure, the kit) and, each
// only when asked, takes its weights from the body again (`garment reskin`) or makes the other
// side's final item from it (`garment mirror`).
public static class GarmentFinal
{
    public static bool Is(string item) =>
        File.Exists(item) && !GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(Path.GetFullPath(item))) && Worn.Read(Path.GetFullPath(item)) is { IsKit: false };

    public static string Message(string item, string? command = null)
    {
        var name = Path.GetFileName(item);
        return $"{name} is final: it has no recipe (accepted, or made outside the tool), so it is a hand-edited master and nothing makes it again from a recipe or a model{(command != null ? $" (`{command}` refused, nothing written)" : "")}. " +
               $"Change it in place, from the file as it is: garment reskin {name} [--where \"<selection>\"] (weights from the body's skin, the border smoothed), garment weight {name} assign <Bone> <w> | smooth <n> [--where ...], " +
               $"garment part {name} <n> weights <Bone> <share> ... | move|turn|scale <x> <y> <z>, garment open {name} <Bones>, garment gradient {name} <old>=<new>, garment mirror {name} <other side> " +
               $"(MeshConvert weights|move|gradient {name} ... take any selection), or in the mesh editor. " +
               $"Read-only commands work on it (garment check, sheets, shot, try without a variant, measure, garment kit). " +
               $"To start it over on purpose from a model (only when its owner asks): MeshConvert garment <static.mesh> <body.mesh> {name} --start-over 1 (the item is replaced; its hand work is gone).";
    }

    public static void Refuse(string item, string? command = null)
    {
        if (Is(item)) throw new GarmentFinalException(Message(item, command));
    }
}

public sealed class HandEdits
{
    public string Item = "";
    public bool Opened, Adopted, Legacy;
    public int Painted, Moved;                  // carried: the source's vertices
    public int MadeMoved, MadePainted;          // an opening's new vertices
    public bool Topology;
    public int VerticesWas, VerticesNow, FacesWas, FacesNow, FacesGone, FacesNew;
    public int Gradients;                       // faces whose line (gradient, group) changed, same topology
    public bool Edges;                          // the sharp edges changed

    // What a build from the source cannot carry.
    public bool CannotCarry => Topology || (Opened && (MadeMoved + MadePainted + Gradients > 0 || Edges));
    public bool Any => Topology || Painted + Moved + MadeMoved + MadePainted + Gradients > 0 || Edges;

    public string Found()
    {
        var parts = new List<string>();
        if (Topology)
        {
            var counts = new List<string>();
            if (VerticesWas != VerticesNow) counts.Add($"{VerticesWas} -> {VerticesNow} vertices");
            if (FacesWas != FacesNow) counts.Add($"{FacesWas} -> {FacesNow} faces");
            var faces = FacesGone < 0 ? "" : $"{FacesGone} faces gone or changed, {FacesNew} new or changed";
            parts.Add($"its topology ({string.Join("; ", counts.Append(faces).Where(x => x.Length > 0))})");
        }
        if (MadeMoved > 0) parts.Add($"{MadeMoved} of the opening's new vertices moved");
        if (MadePainted > 0) parts.Add($"{MadePainted} of the opening's new vertices weighted again");
        if (Gradients > 0) parts.Add($"{Gradients} faces' colour (gradient or tone){(Opened ? "" : " (carried)")}");
        if (Edges) parts.Add($"the sharp edges{(Opened ? "" : " (carried)")}");
        if (Painted > 0) parts.Add($"{Painted} vertices' weights painted (carried)");
        if (Moved > 0) parts.Add($"{Moved} of the source's vertices moved (carried)");
        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }

    public string Refusal(string item) =>
        $"{Path.GetFileName(item)} was changed by hand since the tool last wrote it{(Legacy ? " (told from a build of its recipe as it stands by this version of the tool: the recipe had no marks of the faces yet; if the tool changed how it fits or cuts since the item was written, part of this is the tool's own change, not a hand edit)" : "")}: {Found()}. " +
        $"A build makes the item again from its source{(Opened ? " and cuts its opening again" : "")}, so {(Topology ? "the change of topology" : "those changes")} would be lost. " +
        $"Either take the item as it stands (MeshConvert garment source {Path.GetFileName(item)}: its surface becomes the source, in place, and nothing of the fit, the part shapes or the opening is applied to it again), " +
        "or drop the hand edits on purpose (--hand discard on this command).";

    public JsonObject Json() => new()
    {
        ["found"] = Found(), ["cannotCarry"] = CannotCarry, ["opened"] = Opened, ["adopted"] = Adopted, ["legacy"] = Legacy,
        ["topology"] = Topology, ["vertices"] = new JsonArray(VerticesWas, VerticesNow), ["faces"] = new JsonArray(FacesWas, FacesNow),
        ["facesGone"] = FacesGone, ["facesNew"] = FacesNew, ["madeMoved"] = MadeMoved, ["madePainted"] = MadePainted,
        ["gradients"] = Gradients, ["edges"] = Edges, ["painted"] = Painted, ["moved"] = Moved,
    };
}

public static class GarmentHand
{
    // ---- the item's shape as text: faces (corners, the rest of the line, the group), sharp edges ----

    public sealed class Shape
    {
        public int Vertices;
        public List<(int[] Corners, string Line)> Faces = [];
        public string Edges = "";
    }

    public static Shape Read(string text)
    {
        var shape = new Shape();
        var edges = new StringBuilder();
        foreach (var (name, start, end) in RigMath.TopLevelSpans(text))
        {
            if (name is not ("faces" or "edges" or "vertices")) continue;
            var lines = text[start..end].Replace("\r\n", "\n").Split('\n');
            var header = lines[0].Trim();
            foreach (var raw in lines.Skip(1))
            {
                var trimmed = raw.Trim();
                if (trimmed.Length == 0 || trimmed == "}") continue;
                if (name == "vertices")
                {
                    if (trimmed.StartsWith("v ", StringComparison.Ordinal)) shape.Vertices++;
                    continue;
                }
                if (name == "edges")
                {
                    edges.Append(string.Join(' ', trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries))).Append('\n');
                    continue;
                }
                if (!trimmed.StartsWith("f ", StringComparison.Ordinal)) continue;
                var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var corners = words.Skip(1).TakeWhile(w => int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out _)).Select(w => int.Parse(w, CultureInfo.InvariantCulture)).ToArray();
                shape.Faces.Add((corners, string.Join(' ', words.Skip(1 + corners.Length)) + " | " + header));
            }
        }
        shape.Edges = edges.ToString();
        return shape;
    }

    public static string FaceMarks(Shape s) => GarmentFiles.Marks(s.Faces.Select(f => string.Join(' ', f.Corners) + "|" + f.Line));
    public static string TopologyMark(Shape s) => GarmentFiles.Marks([s.Vertices + ";" + string.Join(";", s.Faces.Select(f => string.Join(' ', f.Corners)))]);
    public static string EdgesMark(Shape s) => GarmentFiles.Marks([s.Edges]);

    // An opening's new vertices (the item's after the source's kept ones): where, and how weighted.
    private static (string At, string Weights) MadeMarks(RigFile file, OpenMap map)
    {
        if (map.IsEmpty) return ("", "");
        var weights = file.Weights();
        var range = Enumerable.Range(map.Kept.Length, Math.Max(0, file.Vertices.Count - map.Kept.Length)).ToList();
        return (GarmentFiles.Marks(range.Select(k => GarmentFiles.PositionKey(file.Vertices[k]))), GarmentFiles.Marks(range.Select(k => GarmentFiles.WeightKey(weights[k]))));
    }

    // The marks of the item as written (`text`), beside the per-source-vertex ones the build sets.
    public static void Mark(GarmentRecipe recipe, string text, string path)
    {
        var shape = Read(text);
        recipe.WrittenFaces = FaceMarks(shape);
        recipe.WrittenTopology = TopologyMark(shape);
        recipe.WrittenEdges = EdgesMark(shape);
        (recipe.WrittenMadeAt, recipe.WrittenMadeWeights) = MadeMarks(RigFile.Parse(text, path), OpenMap.Parse(recipe.WrittenOpened));
    }

    // ---- what changed by hand ----

    // `dry`: the item as a build of its recipe would write it now, for a recipe without the marks
    // of faces (written before they were kept): what the tool last wrote, as long as the body's
    // surface and the source have not changed since.
    public static HandEdits Find(string item, GarmentRecipe recipe, RigFile source, Func<string>? dry = null)
    {
        var edits = new HandEdits { Item = item, Adopted = recipe.Adopted };
        if (!File.Exists(item)) return edits;
        var text = File.ReadAllText(item);
        var now = RigFile.Parse(text, item);
        var shape = Read(text);
        var map = OpenMap.Parse(recipe.WrittenOpened);
        edits.Opened = !map.IsEmpty;
        edits.VerticesWas = map.IsEmpty ? source.Vertices.Count : map.Count;
        edits.VerticesNow = now.Vertices.Count;
        edits.FacesNow = shape.Faces.Count;
        var marks = recipe;
        if (recipe.WrittenTopology.Length == 0)
        {
            // No marks of the faces yet (a recipe written before they were kept).
            edits.Legacy = true;
            edits.FacesWas = map.IsEmpty ? source.Faces.Count : -1;
            if (edits.VerticesNow != edits.VerticesWas || (map.IsEmpty && edits.FacesNow != source.Faces.Count))
            {
                edits.Topology = true;
                if (edits.FacesWas < 0) edits.FacesWas = edits.FacesNow;
                edits.FacesGone = edits.FacesNew = -1;
                return edits;
            }
            if (map.IsEmpty)
            {
                // Without an opening the item's faces are its source's (the corners; a gradient may be the item's own).
                var sourceShape = Read(File.ReadAllText(source.Path));
                var gone = 0;
                for (var f = 0; f < shape.Faces.Count; f++)
                    if (!shape.Faces[f].Corners.SequenceEqual(sourceShape.Faces[f].Corners)) gone++;
                if (gone > 0) { edits.Topology = true; edits.FacesGone = edits.FacesNew = gone; return edits; }
                marks = null;
            }
            else
            {
                if (dry == null) return edits;
                var built = dry();
                marks = new GarmentRecipe { WrittenOpened = recipe.WrittenOpened };
                Mark(marks, built, item);
            }
        }
        if (marks != null)
        {
            edits.FacesWas = marks.WrittenFaces.Length / 6;
            var faceMarks = FaceMarks(shape);
            if (TopologyMark(shape) != marks.WrittenTopology)
            {
                edits.Topology = true;
                // Faces gone and new, as marks counted both ways (a face's line changed counts in both).
                var was = Enumerable.Range(0, marks.WrittenFaces.Length / 6).Select(k => marks.WrittenFaces.Substring(6 * k, 6)).GroupBy(m => m).ToDictionary(g => g.Key, g => g.Count());
                var nowCount = Enumerable.Range(0, faceMarks.Length / 6).Select(k => faceMarks.Substring(6 * k, 6)).GroupBy(m => m).ToDictionary(g => g.Key, g => g.Count());
                edits.FacesGone = was.Sum(kv => Math.Max(0, kv.Value - nowCount.GetValueOrDefault(kv.Key)));
                edits.FacesNew = nowCount.Sum(kv => Math.Max(0, kv.Value - was.GetValueOrDefault(kv.Key)));
                return edits;
            }
            edits.Gradients = GarmentFiles.Changed(marks.WrittenFaces, faceMarks).Count;
            edits.Edges = marks.WrittenEdges.Length > 0 && EdgesMark(shape) != marks.WrittenEdges;
            if (!map.IsEmpty)
            {
                var (at, weights) = MadeMarks(now, map);
                if (marks.WrittenMadeAt.Length > 0) edits.MadeMoved = GarmentFiles.Changed(marks.WrittenMadeAt, at).Count;
                if (marks.WrittenMadeWeights.Length > 0) edits.MadePainted = GarmentFiles.Changed(marks.WrittenMadeWeights, weights).Count;
            }
        }
        // The source's vertices: weights painted, places moved (the build takes them).
        var byWeights = OpenMap.BySource(now.Weights(), recipe.WrittenOpened, source.Vertices.Count, []);
        var byPlace = OpenMap.BySource<Vector3?>(now.Vertices.Select(p => (Vector3?)p).ToList(), recipe.WrittenOpened, source.Vertices.Count, null);
        if (recipe.WrittenWeights.Length > 0)
            edits.Painted = GarmentFiles.Changed(recipe.WrittenWeights, GarmentFiles.Marks(byWeights.Select(GarmentFiles.WeightKey))).Count(v => byWeights[v].Length > 0);
        if (recipe.WrittenPositions.Length > 0)
            edits.Moved = GarmentFiles.Changed(recipe.WrittenPositions, GarmentFiles.Marks(byPlace.Select(GarmentFiles.PositionKey))).Count(v => byPlace[v] != null);
        return edits;
    }

    // Before a command writes the item: refuse what it cannot carry, unless `discard`. A recipe
    // without the marks of faces gets them now (from a build of it in memory), so a later command
    // compares with them however the recipe changes meanwhile.
    public static HandEdits Guard(string item, bool discard, Action<string>? log = null)
    {
        item = Path.GetFullPath(item);
        var recipePath = GarmentFiles.RecipePathFor(item);
        var sourcePath = GarmentFiles.SourcePathFor(item);
        if (!File.Exists(item) || !GarmentRecipe.IsGarment(recipePath) || !File.Exists(sourcePath)) return new HandEdits { Item = item };
        var recipe = GarmentRecipe.Read(recipePath);
        var source = RigFile.Read(sourcePath);
        string? built = null;
        var edits = Find(item, recipe, source, () => built = GarmentBuild.Run(new BuildOptions { Item = item, Dry = true, Guarded = true, KeepUnmarked = true }).Text);
        if (built != null)
        {
            // Kept in the recipe: only its `written` line changes.
            var marks = new GarmentRecipe { WrittenOpened = recipe.WrittenOpened };
            Mark(marks, built, item);
            (recipe.WrittenFaces, recipe.WrittenTopology, recipe.WrittenEdges, recipe.WrittenMadeAt, recipe.WrittenMadeWeights) =
                (marks.WrittenFaces, marks.WrittenTopology, marks.WrittenEdges, marks.WrittenMadeAt, marks.WrittenMadeWeights);
            File.WriteAllText(recipePath, recipe.Write());
            log?.Invoke($"hand: {Path.GetFileName(recipePath)} had no marks of the item's faces: taken from a build of it as it stands and kept");
        }
        if (edits.CannotCarry)
        {
            if (!discard) throw new GarmentHandException(edits.Refusal(item));
            log?.Invoke($"hand: dropped on purpose (--hand discard): {edits.Found()}");
        }
        return edits;
    }

    public static bool Discard(string? option) => option switch
    {
        null or "keep" => false,
        "discard" => true,
        _ => throw new ArgumentException("--hand discard (drop what was changed by hand in the item that a build cannot carry)"),
    };

    // ---- an item taken as it stands ----

    // The settings that would act on an adopted item's shape (none may: its surface is its source,
    // in place); each as the recipe writes it.
    public static List<string> AdoptedConflicts(GarmentRecipe r)
    {
        var list = new List<string>();
        if (!r.Adopted) return list;
        if (r.Offset != Vector3.Zero || r.Scale != 1 || r.Turn != Vector3.Zero) list.Add("place (offset, scale, turn)");
        if (r.Hold is { } hold && (hold.Fit || hold.Rim != null)) list.Add($"hold {hold.Bone}: the fit and the rim (only the bone acts: hold {hold.Bone} --fit 0)");
        if (r.Lays.Count > 0) list.Add("lay");
        if (r.Hang.Count > 0 || r.Follow != 0) list.Add("hang");
        if (r.PartShapes.Count > 0) list.Add("part move|turn|scale");
        if (r.PartOn.Count > 0) list.Add("part on");
        if (r.Ropes.Count > 0) list.Add("part kind=rope");
        if (r.PartRide.Count > 0) list.Add("part ride");
        if (r.PartGap.Count > 0) list.Add("part gap");
        return list;
    }

    public static void RefuseConflicts(GarmentRecipe r, string item)
    {
        if (AdoptedConflicts(r) is { Count: > 0 } conflicts)
            throw new ArgumentException($"{Path.GetFileName(item)} is taken as it stands (`adopted` in its recipe, by `garment source`): its surface is its source, in place on the body, and nothing reshapes it. " +
                                        $"Refused: {string.Join("; ", conflicts)}. Edit the shape by hand in the mesh editor (then `garment source` again), or start again from the garment as modelled (garment <garment.mesh> <body.mesh> {Path.GetFileName(item)} --painted replace --moved replace).");
    }

    // The adjust verbs that reshape: refused on an adopted item before the recipe is touched.
    public static void RefuseVerb(GarmentRecipe r, string verb, List<string> rest, string item)
    {
        if (!r.Adopted) return;
        string? why = verb switch
        {
            "place" or "fit" or "hang" or "lay" => $"`garment {verb}` reshapes the item from its source",
            "part" when rest.Count > 1 && rest[1] is "move" or "turn" or "scale" or "on" or "rope" or "kind" or "gap" or "ride" => "`garment part ... move|turn|scale|on|rope|gap|ride` reshapes a part in the fit",
            "open" when rest.Count > 0 && rest[0] is not ("off" or "none") && !r.Openings.Any(o => o.Key == string.Join(' ', rest.SelectMany(w => w.Split(',', StringSplitOptions.RemoveEmptyEntries)))) =>
                "`garment open` cuts an opening by rule, and an adopted item is not cut any more (its opening lines are the check's only)",
            _ => null,
        };
        if (why != null)
            throw new ArgumentException($"{Path.GetFileName(item)} is taken as it stands (`adopted` in its recipe, by `garment source`): {why}, and its surface is now the person's. " +
                                        $"Edit it by hand in the mesh editor (then `garment source` again), or start again from the garment as modelled (garment <garment.mesh> <body.mesh> {Path.GetFileName(item)} --painted replace --moved replace).");
    }

    // `garment source`: the recipe of an item taken as it stands. The settings that shaped it are
    // kept as `was` lines (for the record: none acts), the rest stays.
    public static List<string> Adopt(GarmentRecipe r)
    {
        var was = new List<string>();
        static string N(float v) => RigMath.Num(v, 5);
        static string T(Vector3 v) => $"\"{N(v.X)} {N(v.Y)} {N(v.Z)}\"";
        if (r.Offset != Vector3.Zero || r.Scale != 1 || r.Turn != Vector3.Zero)
            was.Add($"place offset={T(r.Offset)} scale={N(r.Scale)}" + (r.Turn != Vector3.Zero ? $" turn={T(r.Turn)}" : ""));
        if (r.Hold is { } hold && (hold.Fit || hold.Rim != null))
            was.Add($"hold bone={hold.Bone}" + (hold.Fit ? "" : " fit=#false") + (hold.Rim is { } rim ? $" rim={N(rim)}" : ""));
        foreach (var lay in r.Lays) was.Add($"lay bone={lay.Bone} part={(lay.Part < 0 ? "all" : lay.Part.ToString(CultureInfo.InvariantCulture))}" + (lay.At is { } at ? $" at={N(at)}" : ""));
        if (r.Hang.Count > 0) was.Add($"hang {string.Join(" | ", r.Hang.Select(GarmentRecipe.SelectText))}");
        if (r.Follow != 0) was.Add($"fit follow={N(r.Follow)}");
        foreach (var (part, shape) in r.PartShapes)
            was.Add($"part {part}" + (shape.Move != Vector3.Zero ? $" move={T(shape.Move)}" : "") + (shape.Turn != Vector3.Zero ? $" turn={T(shape.Turn)}" : "") + (shape.Scale != Vector3.One ? $" scale={T(shape.Scale)}" : ""));
        foreach (var (part, on) in r.PartOn) was.Add($"part {part} on={on}");
        foreach (var part in r.Ropes) was.Add($"part {part} kind=rope");
        foreach (var (part, gap) in r.PartGap) was.Add($"part {part} gap={N(gap)}");
        foreach (var (part, ride) in r.PartRide) was.Add($"part {part} ride={ride}");
        foreach (var open in r.Openings) was.Add($"open bones=\"{open.Key}\" (cut; the opening is the surface's own now, the line judged by the check only)");
        r.Offset = Vector3.Zero;
        r.Scale = 1;
        r.Turn = Vector3.Zero;
        if (r.Hold != null) { r.Hold.Fit = false; r.Hold.Rim = null; }
        r.Lays.Clear();
        r.Hang.Clear();
        r.Follow = 0;
        r.PartShapes.Clear();
        r.PartOn.Clear();
        r.Ropes.Clear();
        r.PartGap.Clear();
        r.PartRide.Clear();
        r.Adopted = true;
        r.AdoptedWas.AddRange(was);
        return was;
    }

    // ---- a mirrored item against the item it was mirrored from ----

    public static string MirrorMark(string item) =>
        GarmentFiles.Marks([File.ReadAllText(item).Replace("\r\n", "\n") + "\u0001" + (File.Exists(GarmentFiles.SourcePathFor(item)) ? File.ReadAllText(GarmentFiles.SourcePathFor(item)).Replace("\r\n", "\n") : "")]);

    // Null when the item is not a mirror or its other side is as it was mirrored; else what to say.
    public static string? Stale(string item, GarmentRecipe recipe)
    {
        if (recipe.MirrorOf.Length == 0) return null;
        var other = GarmentFiles.Resolve(GarmentFiles.RecipePathFor(item), recipe.MirrorOf);
        if (!File.Exists(other)) return $"stale: mirrored from {recipe.MirrorOf}, which is not there any more";
        return MirrorMark(other) == recipe.MirrorMark ? null
            : $"stale: {Path.GetFileName(other)} (its .mesh or .source) changed since this item was mirrored from it; the two sides differ by more than the body. MeshConvert garment mirror {Path.GetFileName(other)} {Path.GetFileName(item)} makes it again";
    }
}
