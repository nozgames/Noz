//
//  `MeshConvert rig painted | unpaint`: the weights painted by hand on a rigged body, which every
//  rig run keeps (AutoRig/RigPaint.cs; README "Auto-rig", "Painted by hand").
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    // Per file vertex of a rigged mesh: in the selection (every vertex without one).
    private static bool[] PaintSelection(Rigged rig, string? select)
    {
        var chosen = new bool[rig.File.Vertices.Count];
        if (select == null) { Array.Fill(chosen, true); return chosen; }
        var welded = RigWeights.Selected(rig.Mesh, RigPaint.SetOf(rig), Recipe.ParseSelects(select), rig.Cx);
        for (var v = 0; v < chosen.Length; v++) chosen[v] = welded[rig.Mesh.Weld[v]];
        return chosen;
    }

    private static int RigPaintedCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig painted <rigged.mesh> [--select \"sphere x y z r; ...\"] [--json file]   (weights painted by hand, which every rig run keeps)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var select = Take(opts, "select") ?? Take(opts, "where");
        var json = Take(opts, "json");
        NoMore(opts);
        var (rig, recipe, _) = LoadWithRecipe(positional[0]);
        var painted = RigPaint.Of(rig.File, recipe, out var fresh);
        var chosen = PaintSelection(rig, select);
        var weights = rig.File.Weights();
        var list = Enumerable.Range(0, painted.Length).Where(v => painted[v] && chosen[v]).ToList();
        var marked = RigPaint.Marked(recipe, rig.File);

        // Which bones, and where: by body part (the part of the bone that moves a vertex most).
        var byBone = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var parts = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var v in list)
        {
            foreach (var (bone, w) in weights[v])
                if (w > 0) byBone[RigPaint.Short(bone)] = byBone.GetValueOrDefault(RigPaint.Short(bone)) + 1;
            var dominant = rig.Dominant(rig.Mesh.Weld[v]);
            var part = dominant >= 0 ? PoseTest.Segment(rig, dominant) : "none";
            if (!parts.TryGetValue(part, out var members)) parts[part] = members = [];
            members.Add(v);
        }
        Log.Info($"rig painted: {list.Count} vertices{(select != null ? $" in \"{select}\"" : "")} of {rig.File.Vertices.Count} have weights painted by hand " +
                 $"({recipe.Painted.Count} in the recipe, {fresh} painted since the last rig run: taken in by the next){(marked ? "" : "; the mesh has no marks of what rig wrote: weights painted since are not told apart (a rig run with --painted keep marks it)")}");
        var partsJson = new JsonArray();
        foreach (var (part, members) in parts)
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue), centre = Vector3.Zero;
            foreach (var v in members)
            {
                var p = rig.File.Vertices[v];
                lo = Vector3.Min(lo, p);
                hi = Vector3.Max(hi, p);
                centre += p;
            }
            centre /= members.Count;
            Log.Info($"  {part,-12} {members.Count,5} vertices around ({V(centre)}), within ({V(lo)}) .. ({V(hi)})");
            partsJson.Add(new JsonObject { ["part"] = part, ["vertices"] = members.Count, ["centre"] = J(centre), ["min"] = J(lo), ["max"] = J(hi) });
        }
        if (byBone.Count > 0) Log.Info($"  bones: {string.Join(", ", byBone.Select(b => $"{b.Key} {b.Value}"))}");
        if (list.Count > 0) Log.Info($"  drop them: MeshConvert rig unpaint {positional[0]}{(select != null ? $" --select \"{select}\"" : "")}");
        if (json != null)
        {
            var vertices = new JsonArray();
            foreach (var v in list)
            {
                var w = new JsonObject();
                foreach (var (bone, value) in weights[v]) w[RigPaint.Short(bone)] = Math.Round(value, 4);
                vertices.Add(new JsonObject { ["vertex"] = v, ["at"] = J(rig.File.Vertices[v]), ["weights"] = w, ["new"] = !recipe.Painted.ContainsKey(v) });
            }
            var bones = new JsonObject();
            foreach (var (bone, n) in byBone) bones[bone] = n;
            File.WriteAllText(json, new JsonObject
            {
                ["mesh"] = positional[0], ["select"] = select, ["painted"] = list.Count, ["inRecipe"] = recipe.Painted.Count, ["new"] = fresh, ["marked"] = marked,
                ["vertexCount"] = rig.File.Vertices.Count, ["bones"] = bones, ["parts"] = partsJson, ["vertices"] = vertices,
            }.ToJsonString(Indented));
            Log.Info($"wrote {json}");
        }
        return 0;
    }

    private static int RigUnpaintCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig unpaint <rigged.mesh> [--select \"sphere x y z r; ...\"] [--apply 0]   (the painted weights there dropped: the recipe's weights again; every one without --select)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var select = Take(opts, "select") ?? Take(opts, "where");
        var apply = Num(opts, "apply", 1) != 0;
        NoMore(opts);
        var (rig, recipe, recipePath) = LoadWithRecipe(positional[0]);
        // What was painted since the last run is taken first, so what lies outside the selection stays.
        var taken = RigPaint.TakeIn(rig.File, recipe, PaintedMode.Default, out _);
        var chosen = PaintSelection(rig, select);
        var drop = recipe.Painted.Keys.Where(v => v < chosen.Length && chosen[v]).ToList();
        foreach (var v in drop) recipe.Painted.Remove(v);
        // The file as it is now is what the tool wrote: the dropped vertices are not taken again.
        recipe.Written = RigPaint.Marks(rig.File.Weights());
        Log.Info($"unpaint: {drop.Count} vertices' painted weights dropped{(select != null ? $" in \"{select}\"" : "")} (the recipe's weights there again), {recipe.Painted.Count} kept" +
                 (taken > 0 ? $" ({taken} were painted since the last run)" : ""));
        SaveAndApply(positional[0], recipe, recipePath, apply);
        return 0;
    }
}
