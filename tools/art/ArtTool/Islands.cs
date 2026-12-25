//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The islands of light of a surface, the faces joined through edges that aren't sharp: as a list each of which a step
//  takes back as it is written, and all of them made planes in one step.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Islands
{
    public static readonly Param Param = new("islands", ParamKind.Flag, "in the words: each island of light (faces with no sharp edge between them) with its faces as an edit takes them, colour, area, place, which way it faces and which is its twin, the largest first, and those whose faces cancel out; all=true shows every one, close= only those there");

    private const int Most = 40;

    // near: only those that have one of these faces.
    public static string Describe(MeshFile mesh, bool all, bool[]? near = null)
    {
        Difference.Islands(mesh, out var of);
        var faces = mesh.Faces.ToArray();
        var rows = Enumerable.Range(0, faces.Length).Where(f => of[f] >= 0).GroupBy(f => of[f]).Select(its => (Faces: its.ToArray(), Area: its.Sum(f => Choice.Area(mesh, faces[f]).Length() / 2f))).OrderByDescending(r => r.Area).ToArray();
        var (across, middles) = (2f * MeshMiddle.Of(mesh.Vertices), rows.Select(r => Middle(mesh, r.Faces.Select(f => faces[f]))).ToArray());
        int[] round = [.. Enumerable.Range(0, rows.Length).Where(i => Cancels(mesh, rows[i].Faces.Select(f => faces[f])))];
        var text = new StringBuilder($"{rows.Length} islands of light (`plane all by=island` names them all){(round.Length > 0 ? $", {round.Length} whose faces cancel out in the light (`plane all by=direction to=rim` splits them)" : "")}:");
        foreach (var i in Enumerable.Range(0, rows.Length).Where(i => near == null || rows[i].Faces.Any(f => near[f])).Where((i, n) => all || n < Most || round.Contains(i)))
        {
            var (its, area) = rows[i];
            var twin = Twin(i, middles, [.. rows.Select(r => r.Area)], across) + 1;
            var way = its.Aggregate(Vector3.Zero, (sum, f) => sum + Choice.Area(mesh, faces[f]));
            var tones = its.SelectMany(f => Enumerable.Range(0, faces[f].Vertices.Length).Select(k => faces[f].CornerTone(k))).ToArray();
            var gradients = its.Select(f => faces[f].Gradient).Distinct().ToArray();
            var planes = its.Select(f => faces[f].Plane).Where(p => p.Length > 0).Distinct().ToArray();
            text.Append(FormattableString.Invariant($"\n  {i + 1}. {Check.Listed(its, int.MaxValue)}  {string.Join("+", gradients)} {tones.Min():0.##}{(tones.Max() - tones.Min() > 0.005f ? FormattableString.Invariant($"..{tones.Max():0.##}, mean {MeshPlanes.Mean(mesh, its.Select(f => faces[f])):0.##}") : "")}, {area * 1e4f:0.#} cm2, {Where.OfFaces(mesh, its)}, {(round.Contains(i) ? "CANCELS OUT" : "faces " + Choice.Facing(way))}{(planes.Length > 0 ? $", plane {string.Join("+", planes)}" : "")}{(twin > 0 ? $", twin {twin}" : "")}"));
        }
        if (!all && near == null && rows.Length > Most) text.Append($"\n  and {rows.Length - Most} smaller (all=true)");
        return text.ToString();
    }

    // Its faces look every way, a ring's rim or a sheet with its back: their mean normal is hardly one, and what is lit by it looks wrong.
    public static bool Cancels(MeshFile mesh, IEnumerable<MeshFace> faces)
    {
        const float Least = 0.35f;
        var (sum, all) = (Vector3.Zero, 0f);
        foreach (var area in faces.Select(f => Choice.Area(mesh, f))) (sum, all) = (sum + area, all + area.Length());
        return all > 0f && sum.Length() < Least * all;
    }

    // Which lies opposite and is as large, though its faces are cut otherwise; -1: none.
    private static int Twin(int of, Vector3[] middles, float[] areas, float across)
    {
        const float Near = 0.02f, Unlike = 0.25f;
        var (best, nearest, there) = (-1, Near, middles[of] with { X = across - middles[of].X });
        for (var o = 0; o < middles.Length; o++)
            if (o != of && MathF.Abs(areas[o] - areas[of]) < Unlike * areas[of] && Vector3.Distance(middles[o], there) is var far && far < nearest) (best, nearest) = (o, far);
        return best;
    }

    private static Vector3 Middle(MeshFile mesh, IEnumerable<MeshFace> faces)
    {
        var (sum, all) = (Vector3.Zero, 0f);
        foreach (var f in faces) (sum, all) = (sum + Choice.Middle(mesh, f) * Choice.Area(mesh, f).Length(), all + Choice.Area(mesh, f).Length());
        return sum / MathF.Max(all, 1e-12f);
    }

    // A name for each island: by the bone it hangs on (or `name`) and a number, none that is taken. -1 of a face: "".
    // twins: a face's on the other side, -1: none; two islands that are twins share a name.
    public static string[] Names(MeshFile mesh, string? name = null, Func<int, bool>? which = null, int[]? twins = null)
    {
        Difference.Islands(mesh, out var of);
        var (all, names, counts) = (mesh.Faces.ToArray(), new Dictionary<int, string>(), new Dictionary<string, int>());
        var taken = all.Where((f, i) => f.Plane.Length > 0 && which?.Invoke(i) != true).Select(f => f.Plane).ToHashSet(StringComparer.Ordinal);
        var islands = Enumerable.Range(0, all.Length).Where(f => of[f] >= 0 && which?.Invoke(f) != false).GroupBy(f => of[f]).ToArray();
        var middles = twins == null ? [] : islands.Select(i => Middle(mesh, i.Select(f => all[f]))).ToArray();
        var areas = twins == null ? [] : islands.Select(i => i.Sum(f => Choice.Area(mesh, all[f]).Length())).ToArray();
        for (var n = 0; n < islands.Length; n++)
        {
            var island = islands[n];
            if (twins != null && island.Select(f => twins[f]).FirstOrDefault(t => t >= 0, -1) is >= 0 and var twin && names.TryGetValue(of[twin], out var its)) { names[island.Key] = its; continue; }
            // Nearly the same on both sides.
            if (twins != null && Twin(n, middles, areas, 2f * MeshMiddle.Of(mesh.Vertices)) is >= 0 and var other && names.TryGetValue(islands[other].Key, out its) && all[islands[other].First()].Gradient == all[island.First()].Gradient) { names[island.Key] = its; continue; }
            var called = name;
            if (called == null)
            {
                var bones = new Dictionary<string, float>(StringComparer.Ordinal);
                foreach (var v in island.SelectMany(f => all[f].Vertices)) foreach (var w in mesh.WeightsOf(v) ?? []) bones[w.Bone] = bones.GetValueOrDefault(w.Bone) + w.Weight;
                called = bones.Count > 0 ? Where.Said(bones.MaxBy(b => b.Value).Key).Replace(' ', '_') : "plane";
            }
            do names[island.Key] = $"{called}_{counts[called] = counts.GetValueOrDefault(called) + 1}"; while (taken.Contains(names[island.Key]));
        }
        return [.. of.Select((i, f) => which?.Invoke(f) != false ? names.GetValueOrDefault(i, "") : "")];
    }
}

public sealed partial class Steps
{
    // plane <faces> by=island [to=name] [tone=mean]: each island of theirs that is in no plane yet.
    private void PlaneIslands(Words words)
    {
        if (words["by"] == "direction") { PlaneDirections(words); return; }
        if (words["by"] != "island") throw new ArtException($"`{words.Text}`: by=island, each of them a plane, or by=direction, those that cancel out split by the way their faces look");
        if (words["gradient"] != null) throw new ArtException($"`{words.Text}`: each keeps its colour, so without gradient=");
        var faces = Faces(words);
        var all = Mesh.Faces.ToArray();
        var before = faces.Count(f => f);
        for (var f = 0; f < faces.Length; f++) faces[f] &= all[f].Plane.Length == 0;
        var left = before - faces.Count(f => f);
        if (left == before) throw new ArtException($"`{words.Text}`: all of these faces are in planes already (`plane <faces> to=none` takes them out)");
        var names = Islands.Names(Mesh, words["to"], f => faces[f], FaceTwins(all));
        var (tone, add) = words["tone"] is "mean" ? (null, false) : Tone(words);
        var edit = Begin();
        var its = Numbers(faces).Where(f => names[f].Length > 0).GroupBy(f => names[f]).ToArray();
        foreach (var plane in its)
        {
            var mean = words["tone"] is "mean" || add ? MeshPlanes.Mean(Mesh, plane.Select(f => all[f])) : 0f;
            MeshPlanes.Assign(edit, plane, plane.Key, null, words["tone"] is null ? null : words["tone"] is "mean" ? mean : Math.Clamp(add ? mean + tone!.Value : tone!.Value, 0f, 1f));
        }
        Mesh = edit.Commit().Mesh;
        _last = Numbers(faces);
        Said.Add($"{Of(its.Length, "planes")} made of the islands of {Of(_last.Length, "faces")}: {Look.Few([.. its.Select(p => p.Key)], 24)}{(left > 0 ? $"; {Of(left, "faces")} in a plane already stay in it" : "")}; twins on the two sides share one");
    }

    // plane <faces> by=direction to=rim: the islands whose faces cancel out, each split into rim_up, rim_front ..
    private void PlaneDirections(Words words)
    {
        if (words["to"] is not { Length: > 0 } name || words["gradient"] != null || words["tone"] != null) throw new ArtException($"`{words.Text}`: by=direction needs to=name, for name_up, name_front .., and each face keeps its colour");
        var faces = Faces(words, alike: true);
        var all = Mesh.Faces.ToArray();
        Difference.Islands(Mesh, out var of);
        var islands = Numbers(faces).Where(f => of[f] >= 0).GroupBy(f => of[f]).ToArray();
        var round = islands.Where(i => Islands.Cancels(Mesh, i.Select(f => all[f]))).ToArray();
        // A figure whose surface has no borders yet cancels out as well: that one wants its planes named, not a rim.
        float Large(IEnumerable<int> which) => which.Sum(f => Choice.Area(Mesh, all[f]).Length());
        var most = 0.02f * Large(Enumerable.Range(0, all.Length));
        var large = words.What is ["all"] ? round.Where(i => Large(i) > most).ToArray() : [];
        round = [.. round.Except(large)];
        if (round.Length == 0 && large.Length > 0) throw new ArtException($"`{words.Text}`: the {Of(large.Length, "islands")} that cancel out {(large.Length > 1 ? "are" : "is")} no rim but a large surface without borders: name its planes, or this one alone, `plane island:x,y,z by=direction to={name}`");
        if (round.Length == 0) throw new ArtException($"`{words.Text}`: none of these {islands.Length} islands of light cancels out: `plane <faces> to=name` parts one that is only bent");
        var edit = Begin();
        var its = round.SelectMany(i => i).GroupBy(f => $"{name}_{Choice.Facing(Choice.Normal(Mesh, all[f]))}").ToArray();
        foreach (var plane in its) MeshPlanes.Assign(edit, plane, plane.Key, null, null);
        Mesh = edit.Commit().Mesh;
        _last = [.. its.SelectMany(p => p)];
        Said.Add($"{Of(round.Length, "islands")} whose faces cancelled out split into {string.Join(", ", its.Select(p => $"{p.Key} ({p.Count()})"))}{(islands.Length > round.Length ? $"; {islands.Length - round.Length} others left as they are" : "")}{(large.Length > 0 ? $"; {Of(large.Length, "islands")} among them large surfaces without borders: name their planes" : "")}");
    }

    // Each face's twin by its corners, -1: none.
    private int[] FaceTwins(MeshFace[] all)
    {
        var (twins, by) = (Twins(), new Dictionary<string, int>(StringComparer.Ordinal));
        for (var f = 0; f < all.Length; f++) by.TryAdd(string.Join(' ', all[f].Vertices.Order()), f);
        return [.. all.Select(f => f.Vertices.All(v => twins[v] >= 0) && by.TryGetValue(string.Join(' ', f.Vertices.Select(v => twins[v]).Order()), out var twin) ? twin : -1)];
    }

    // The tone at which another gradient is as bright as this one at that tone; the nearest to it where there are several.
    // out_: how far off it stays where the other has no tone so dark or so light.
    private Func<string, float, float> AsBright(Words words, string gradient, Dictionary<(string Gradient, float Tone), float> out_)
    {
        if (palette is not { HasStops: true }) throw new ArtException($"`{words.Text}`: tone=match needs the palette, and it was not found");
        const int Fine = 200;
        float[] bright = [.. Enumerable.Range(0, Fine + 1).Select(i => Bright(gradient, i / (float)Fine))];
        var known = new Dictionary<(string, float), float>();
        return (from, tone) =>
        {
            if (known.TryGetValue((from, tone), out var made)) return made;
            var wanted = Bright(from, tone);
            var off = bright.Min(b => MathF.Abs(b - wanted));
            if (off > 0.02f) out_[(from, tone)] = wanted < bright.Min() ? -off : off;
            return known[(from, tone)] = MeshFile.RoundTone(Enumerable.Range(0, Fine + 1).Where(i => MathF.Abs(bright[i] - wanted) <= off + 0.002f).Select(i => i / (float)Fine).MinBy(t => MathF.Abs(t - tone)));
        };
    }

    // As the eye has it: the grey of the same brightness, 0 to 1 as the palette is written.
    private float Bright(string gradient, float tone)
    {
        if (!palette!.TryGetUv(gradient, tone, out var uv)) return tone;
        var c = palette.SampleTexel(uv);
        static float Linear(byte b) => MathF.Pow(b / 255f, 2.2f);
        return MathF.Pow(0.2126f * Linear(c.R) + 0.7152f * Linear(c.G) + 0.0722f * Linear(c.B), 1f / 2.2f);
    }
}
