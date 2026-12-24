//
//  Weights painted by hand on a rigged body (the editor's weight paint, saved into the .mesh)
//  survive every later `rig` run: the rule the worn items' `garment` commands keep too.
//
//    written     each run marks what it wrote, a mark per vertex (6 hex digits of a hash of the
//                vertex's weights to 0.001), in the recipe's `written weights="..."`. An editor
//                save that changed nothing there gives the same marks.
//    painted     on the next run every vertex whose weights differ from its mark was set by hand:
//                taken into the recipe's `painted` block (its index, where it was, its weights as
//                the file has them) and written back as painted, the last weight step, whatever
//                the joints, the solver or the recipe's edits now give. A painted vertex is
//                found again by index where the vertex is still there, else by place (as `rig
//                carry` pairs); one with no vertex within 0.5 mm, or naming a bone the rig no
//                longer has, is dropped and the run says so.
//    dropping    is its own act: `rig unpaint <mesh> [--select "..."]`, or `--painted replace` on a
//                run (every painted vertex back to the recipe's weights).
//    unmarked    a mesh rigged before the marks (or whose vertex count changed) has weights the
//                run can't tell from its own: it is refused (exit code 3) until the run says
//                `--painted keep` (the vertices whose weights differ from what the recipe gives
//                become painted) or `--painted replace`.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using NoZ;

using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class PaintedVertex
{
    public Vector3 At;                      // where the vertex was when it was taken (the rigged mesh's space)
    public (string Bone, float W)[] W = []; // as the file had them (bone names as written)
}

public enum PaintedMode
{
    Default,        // take in what was painted since the last run (by the marks); refuse an unmarked mesh
    Keep,           // the same; an unmarked mesh: the vertices whose weights differ from the recipe's become painted
    Replace,        // drop every painted vertex: the recipe's weights everywhere
    Recipe,         // no look at the file: the recipe's painted block as it is (a work copy's run)
}

public sealed class RigPaintedException(string message) : Exception(message);

public sealed class PaintReport
{
    public int Kept;                        // painted vertices written as painted
    public int Taken;                       // of them, found painted since the last run
    public int Replaced;                    // dropped by --painted replace
    public List<(int Vertex, string Why)> Dropped = [];
    public int ByPlace;                     // found again by place, not by index
    public bool Unmarked;                   // the mesh had weights and no marks (--painted keep: compared with the recipe's)
    public List<string> Bones = [];         // the bones the kept ones name

    public string Line()
    {
        var sb = new StringBuilder($"painted by hand: {(Kept == 0 ? "none" : $"{Kept} vertices kept")}");
        if (Taken > 0) sb.Append($" ({Taken} new since the last run{(Unmarked ? ", told from the recipe's weights (--painted keep)" : "")}: taken into the recipe)");
        if (ByPlace > 0) sb.Append($", {ByPlace} found by place (their index changed)");
        if (Replaced > 0) sb.Append($"; {Replaced} dropped (--painted replace): the recipe's weights there");
        if (Dropped.Count > 0)
            sb.Append($"; {Dropped.Count} dropped: " + string.Join("; ", Dropped.GroupBy(d => d.Why).Select(g =>
                $"{(g.Count() == 1 ? "vertex" : "vertices")} {string.Join(", ", g.Take(6).Select(d => d.Vertex))}{(g.Count() > 6 ? $" and {g.Count() - 6} more" : "")} {g.Key}")));
        if (Kept > 0) sb.Append(" (`rig painted` lists them, `rig unpaint` drops them)");
        return sb.ToString();
    }

    public JsonObject Json() => new()
    {
        ["kept"] = Kept, ["new"] = Taken, ["replaced"] = Replaced, ["byPlace"] = ByPlace, ["unmarked"] = Unmarked,
        ["bones"] = new JsonArray(Bones.Select(b => (JsonNode)b).ToArray()),
        ["dropped"] = new JsonArray(Dropped.Select(d => (JsonNode)new JsonObject { ["vertex"] = d.Vertex, ["why"] = d.Why }).ToArray()),
    };
}

public static class RigPaint
{
    public const float Tolerance = 0.0005f;    // metres: a painted vertex is found again within this (as `rig carry`)

    // A mark per vertex (6 hex digits each) of the weights a line of the mesh holds: the same marks
    // after an editor save that changed nothing there. The same marks as the garment commands'.
    public static string Marks(IEnumerable<(string Bone, float W)[]> weights)
    {
        var sb = new StringBuilder();
        foreach (var w in weights)
        {
            var hash = 2166136261u;
            foreach (var c in WeightKey(w)) hash = (hash ^ c) * 16777619u;
            sb.Append(((hash ^ (hash >> 24)) & 0xFFFFFF).ToString("x6", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static string WeightKey((string Bone, float W)[] weights) =>
        string.Join(";", weights.Where(w => MathF.Round(w.W * 1000) != 0).OrderBy(w => w.Bone, StringComparer.Ordinal).Select(w => $"{w.Bone}={RigMath.Num(w.W, RigMath.WeightDecimals)}"));

    // Vertices whose mark differs from the one written (null when the counts differ: can't tell).
    public static List<int>? Changed(string written, string now)
    {
        if (written.Length != now.Length || written.Length % 6 != 0) return null;
        var changed = new List<int>();
        for (var v = 0; v * 6 < now.Length; v++)
            if (string.CompareOrdinal(written, v * 6, now, v * 6, 6) != 0) changed.Add(v);
        return changed;
    }

    // Can the file's weights be told apart from the tool's own? (it has weights, and the marks fit it)
    public static bool Marked(Recipe recipe, RigFile file) => recipe.Written.Length == 6 * file.Vertices.Count;

    public static bool HasWeights(RigFile file) => file.HasBones && file.Weights().Any(w => w.Length > 0);

    // What was painted since the last run (the file against the marks), taken into the recipe.
    // Returns how many; throws on an unmarked mesh unless the mode says what to do (Keep: the caller
    // compares with the recipe's weights after the solve, `unmarked` set).
    public static int TakeIn(RigFile file, Recipe recipe, PaintedMode mode, out bool unmarked)
    {
        unmarked = false;
        if (mode is PaintedMode.Recipe or PaintedMode.Replace || !HasWeights(file)) return 0;
        var weights = file.Weights();
        if (!Marked(recipe, file))
        {
            if (mode == PaintedMode.Keep) { unmarked = true; return 0; }
            throw new RigPaintedException(
                (recipe.Written.Length == 0
                    ? $"{Path.GetFileName(file.Path)} has weights and its recipe no mark of what `rig` wrote (rigged before the marks, or weighted elsewhere): some may be painted by hand. "
                    : $"{Path.GetFileName(file.Path)} has {file.Vertices.Count} vertices and its recipe marks {recipe.Written.Length / 6}: the weights can't be told from the tool's own. ") +
                "--painted keep takes the vertices whose weights differ from what the recipe gives as painted (kept from now on), --painted replace gives every vertex the recipe's weights.");
        }
        var taken = 0;
        foreach (var v in Changed(recipe.Written, Marks(weights))!)
        {
            if (weights[v].Length == 0) continue;
            recipe.Painted[v] = new PaintedVertex { At = file.Vertices[v], W = weights[v] };
            taken++;
        }
        return taken;
    }

    // The recipe's painted vertices onto the vertices written (positions: the rigged mesh's):
    // by index where the vertex is still there, else by place; a bone the rig no longer has drops
    // the vertex. perVertex gets their weights; the recipe's block is keyed by the new indices.
    public static void Apply(Recipe recipe, IReadOnlyList<Vector3> positions, IReadOnlyCollection<string> bones, (string Bone, float W)[][] perVertex, bool[] exact, PaintReport report)
    {
        if (recipe.Painted.Count == 0) return;
        var names = bones as HashSet<string> ?? new HashSet<string>(bones, StringComparer.Ordinal);
        var kept = new SortedDictionary<int, PaintedVertex>();
        Dictionary<(int, int, int), List<int>>? grid = null;
        (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / Tolerance), (int)MathF.Floor(p.Y / Tolerance), (int)MathF.Floor(p.Z / Tolerance));
        int Near(Vector3 p)
        {
            if (grid == null)
            {
                grid = [];
                for (var k = 0; k < positions.Count; k++)
                {
                    if (!grid.TryGetValue(Key(positions[k]), out var list)) grid[Key(positions[k])] = list = [];
                    list.Add(k);
                }
            }
            var (cx, cy, cz) = Key(p);
            var best = -1;
            var bestDistance = Tolerance;
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
                        foreach (var k in list)
                        {
                            var d = (positions[k] - p).Length();
                            if (d <= bestDistance && !kept.ContainsKey(k)) { best = k; bestDistance = d; }
                        }
                    }
            return best;
        }
        foreach (var (index, painted) in recipe.Painted)
        {
            var target = index < positions.Count && (positions[index] - painted.At).Length() <= Tolerance && !kept.ContainsKey(index) ? index : Near(painted.At);
            if (target < 0)
            {
                report.Dropped.Add((index, FormattableString.Invariant($"at ({painted.At.X:0.####} {painted.At.Y:0.####} {painted.At.Z:0.####}): no vertex of the mesh within {Tolerance * 1000:0.#} mm")));
                continue;
            }
            if (painted.W.FirstOrDefault(w => !names.Contains(w.Bone)) is { Bone: not null } gone)
            {
                report.Dropped.Add((index, $"names {Short(gone.Bone)}, which the rig no longer has (the recipe's weights there)"));
                continue;
            }
            if (target != index) report.ByPlace++;
            kept[target] = new PaintedVertex { At = positions[target], W = painted.W };
            perVertex[target] = painted.W;
            exact[target] = true;
        }
        recipe.Painted = kept;
        report.Kept = kept.Count;
        report.Bones = kept.Values.SelectMany(p => p.W.Where(w => w.W > 0).Select(w => Short(w.Bone))).Distinct().OrderBy(b => b, StringComparer.Ordinal).ToList();
    }

    public static string Short(string bone) => bone.Contains(':') ? bone[(bone.LastIndexOf(':') + 1)..] : bone;

    // Per file vertex: painted (in the recipe, or since the last run by the marks), and of those how many fresh.
    public static bool[] Of(RigFile file, Recipe? recipe, out int fresh)
    {
        fresh = 0;
        var painted = new bool[file.Vertices.Count];
        if (recipe == null) return painted;
        foreach (var v in recipe.Painted.Keys)
            if ((uint)v < (uint)painted.Length) painted[v] = true;
        if (Marked(recipe, file) && file.HasBones)
        {
            var weights = file.Weights();
            foreach (var v in Changed(recipe.Written, Marks(weights))!)
            {
                if (weights[v].Length == 0 || painted[v]) continue;
                painted[v] = true;
                fresh++;
            }
        }
        return painted;
    }

    // A rigged mesh's bones and weights as the selections of `rig weight` read them.
    public static WeightSet SetOf(Rigged rig)
    {
        var set = new WeightSet { W = new float[rig.Mesh.P.Length][] };
        for (var b = 0; b < rig.Bones.Count; b++)
            set.Bones.Add(new SkeletonBone { Name = rig.Bones[b].Name, Short = rig.Short[b], Head = rig.Head[b], Tail = rig.Tail[b], Parent = rig.Bones[b].ParentIndex, Deform = rig.Bones[b].Deform });
        for (var v = 0; v < set.W.Length; v++)
        {
            set.W[v] = new float[rig.Bones.Count];
            foreach (var (bone, w) in rig.W[v]) set.W[v][bone] += w;
        }
        return set;
    }

    public static string Format(float w) => KdlValue.FormatFloat(w);
}
