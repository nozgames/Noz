//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The ends of the limbs, near: feet with their ankles and toes, hands. They are small on a picture of the whole, and what is wrong there
//  breaks nothing, so no other measure tells it:
//
//      splinter    a plane like a needle that starts at the joint and runs out over the foot: one light where the form has none
//      ankle       planes of the shin that run on over the joint into the foot: nothing marks where the one ends and the other begins
//      toes        closed pieces of their own pushed into the foot, no corner shared: a slit stands round each where it goes in
//      short       and of what is worn, a strap that ends in the air before what it runs at (Dangling)
//
//  Read off the file's named planes and its corners at rest. The limits are those that sound bodies keep: fingers are often pieces of their own there, so
//  only toes are told, and a hand goes on straight from its arm, so only a joint that bends at rest needs a corner.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Bone: the end's, without what stands before a colon. Past: how far over the limit, 1 at it. Steps: to try, the first that mends it is told.
public sealed record End(string What, string Bone, string Says, string[] Steps, int[] Faces, Vector3 At, float Reach, float Past)
{
    public const string Splinter = "splinter", Ankle = "ankle", Toes = "toes", Short = "short";

    // Somebody's to judge, no fault by itself: a style may have its toes so.
    public bool Look => What == Toes;
}

public static class Ends
{
    private const float Its = 0.6f;                     // so much of a face hangs on the end or the limb above it
    private const float Thin = 0.16f, Long = 0.07f, Near = 0.06f;       // a needle's width by its length; its length and how near to the joint it comes, of the height
    private const float Bends = 35f * (MathF.PI / 180f);        // the end stands so far off the limb's way
    private const float Runs = 1.5f, Share = 0.3f;      // limb's radii past the joint on both sides; how much of the way round may do so
    private const float Small = 0.25f;                  // a toe has less skin than that share of the foot's

    private sealed record All(End[] Ends);

    public static IReadOnlyList<End> Of(Game game, Model model) => KeptOf.Get(model, "ends", () => new All([.. (!model.Rigged || model.Skeleton.Vertices.Length == 0 ? [] : Joints(game, model).SelectMany(j => At(model, j.Joint, j.Foot))).Concat(Dangling.Of(model).Select(d => Hanging(model, d))).OrderByDescending(e => e.Past)])).Ends;

    private static End Hanging(Model model, Dangling d)
    {
        var bone = d.Points.SelectMany(v => model.Body.WeightsOf(v) ?? []).GroupBy(w => w.Bone).MaxBy(g => g.Sum(w => w.Weight))?.Key ?? "";
        var by = d.Way * (d.Gap + Into);
        return new(End.Short, MeshWhole.LastOf(bone), FormattableString.Invariant($"{d.Name} ends in the air, {d.Gap * 100f:0.#} cm before {d.Into}, which it runs straight at"),
            [FormattableString.Invariant($"move vertices:{string.Join(',', d.Points)} by={by.X:0.####},{by.Y:0.####},{by.Z:0.####} soft={d.Wide * 2f:0.###}")], d.Faces, d.At, d.Wide * 2f, 1f + d.Gap * 50f);
    }

    private const float Into = 0.006f;                  // m: so far it goes in, that nothing opens there when it bends

    private static IEnumerable<(int Joint, bool Foot)> Joints(Game game, Model model)
    {
        var skin = Skin.Of(model.Skeleton);
        foreach (var (joint, _) in Skeleton.Of(game, model).Feet) if (model.Skeleton.Parents[joint] >= 0) yield return (joint, true);
        for (var j = 0; j < skin.Canonical.Length; j++) if (skin.Canonical[j] is "lefthand" or "righthand") yield return (j, false);
    }

    private static List<End> At(Model model, int joint, bool foot)
    {
        var (mesh, skeleton, skin) = (model.Source, model.Skeleton, Skin.Of(model.Skeleton));
        var (found, faces, above) = (new List<End>(), mesh.Faces.ToArray(), skeleton.Parents[joint]);
        var (head, height, bone) = (skin.Heads[joint], skin.Height, MeshWhole.LastOf(skeleton.JointNames[joint]));

        // What hangs on the end and all below it, and on the limb above.
        var (end, limb) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal) { skeleton.JointNames[above] });
        for (var j = 0; j < skeleton.JointCount; j++) for (var up = j; up >= 0; up = skeleton.Parents[up]) if (up == joint) { end.Add(skeleton.JointNames[j]); break; }
        var normals = new Vector3[faces.Length];        // as long as the face is large
        var its = new List<int>();
        for (var f = 0; f < faces.Length; f++)
        {
            if (!MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count)) continue;
            var (on, both) = (0f, 0f);
            foreach (var v in faces[f].Vertices) foreach (var w in mesh.WeightsOf(v) ?? []) { if (end.Contains(w.Bone)) on += w.Weight; if (end.Contains(w.Bone) || limb.Contains(w.Bone)) both += w.Weight; }
            if (both <= Its * faces[f].Vertices.Length) continue;
            normals[f] = MeshNormals.Newell(CollectionsMarshal.AsSpan(mesh.Vertices), faces[f].Vertices) * 0.5f;
            its.Add(f);
        }
        if (its.Count == 0) return found;

        var at = new List<List<int>>();
        var place = Blame.Weld(mesh, at);
        (int, int) Edge(int a, int b) => (Math.Min(place[a], place[b]), Math.Max(place[a], place[b]));
        var edges = new Dictionary<(int, int), List<int>>();
        foreach (var f in its) for (var i = 0; i < faces[f].Vertices.Length; i++) (CollectionsMarshal.GetValueRefOrAddDefault(edges, Edge(faces[f].Vertices[i], faces[f].Vertices[(i + 1) % faces[f].Vertices.Length]), out _) ??= []).Add(f);
        List<List<int>> Joined(Func<int, int, bool> with)
        {
            var root = its.ToDictionary(f => f, f => f);
            int Root(int f) { while (root[f] != f) f = root[f] = root[root[f]]; return f; }
            foreach (var on in edges.Values) for (var i = 0; i < on.Count; i++) for (var k = i + 1; k < on.Count; k++) if (with(on[i], on[k])) root[Root(on[k])] = Root(on[i]);
            return [.. its.GroupBy(Root).Select(g => g.ToList())];
        }
        // The planes, each as far as it hangs together; a face without a name is none.
        var planes = Joined((a, b) => faces[a].Plane.Length > 0 && faces[a].Plane == faces[b].Plane).Where(p => faces[p[0]].Plane.Length > 0).ToList();
        var plane = new Dictionary<int, int>();
        for (var p = 0; p < planes.Count; p++) foreach (var f in planes[p]) plane[f] = p;
        Vector3 Way(IEnumerable<int> of) => of.Aggregate(Vector3.Zero, (sum, f) => sum + normals[f]) is var sum && sum.LengthSquared() > 1e-16f ? Vector3.Normalize(sum) : Vector3.Zero;
        // The planes beside some faces, of their colour, that have one of these corners: the one that turns least from them first.
        string[] Beside(HashSet<int> of, int[] tips) => [.. edges.Values.Where(on => on.Exists(of.Contains)).SelectMany(on => on).Where(f => !of.Contains(f) && plane.ContainsKey(f) && faces[f].Gradient == faces[of.First()].Gradient).Select(f => plane[f]).Distinct()
            .Where(p => planes[p].Exists(f => Array.Exists(faces[f].Vertices, v => tips.Contains(place[v]))))
            .OrderByDescending(p => Vector3.Dot(Way(planes[p]), Way(of))).Select(p => faces[planes[p][0]].Plane).Where(n => n != faces[of.First()].Plane).Distinct()];
        string Plane(IEnumerable<int> of, string to) => $"plane {Check.Listed([.. of], int.MaxValue)} to={to}";
        (Vector3 Middle, float Reach) Round(IEnumerable<int> of)
        {
            var box = Box.Empty;
            foreach (var v in of.SelectMany(f => faces[f].Vertices)) box = box.With(mesh.Vertices[v]);
            return (box.Middle, 0.5f * box.Size.Length() + 0.01f);
        }

        // ---- a needle ----
        foreach (var one in planes)
        {
            int[] corners = [.. one.SelectMany(f => faces[f].Vertices).Select(v => place[v]).Distinct()];
            Vector3[] points = [.. corners.Select(p => mesh.Vertices[at[p][0]])];
            var (far, from, to) = (0f, 0, 0);
            for (var i = 0; i < points.Length; i++) for (var k = i + 1; k < points.Length; k++) if (Vector3.Distance(points[i], points[k]) is var d && d > far) (far, from, to) = (d, i, k);
            var area = one.Sum(f => normals[f].Length());
            if (far < Long * height || area > Thin * far * far || points.Min(p => Vector3.Distance(p, head)) > Near * height) continue;
            // It ends in a point: a rim or a strap is as wide there as elsewhere.
            var along = (points[to] - points[from]) / far;
            var (first, last) = (points.Count(p => Vector3.Dot(p - points[from], along) < 0.15f * far) == 1, points.Count(p => Vector3.Dot(p - points[from], along) > 0.85f * far) == 1);
            if (!first && !last) continue;
            // Given to a plane that doesn't reach its point it would be a spike of that one.
            int[] tips = [.. first ? new[] { corners[from] } : [], .. last ? new[] { corners[to] } : []];
            // One of the limb's own runs beside the joint, not over it.
            if (one.Average(f => faces[f].Vertices.Average(v => (mesh.WeightsOf(v) ?? []).Where(w => end.Contains(w.Bone)).Sum(w => w.Weight))) < 0.5f) continue;
            var (middle, reach) = Round(one);
            found.Add(new(End.Splinter, bone, FormattableString.Invariant($"{faces[one[0]].Plane} is a splinter: a plane {far * 100f:0.#} cm long and {area / far * 100f:0.#} wide that starts in a point at {bone}'s joint and runs out over the form, a light of its own where nothing ends"),
                [.. Beside([.. one], tips).Take(3).Select(n => Plane(one, n))], [.. one], middle, reach, Thin * far * far / MathF.Max(area, 1e-8f)));
        }

        // ---- the joint's corner ----
        var axis = Vector3.Normalize(head - skin.Heads[above]);
        // Its own way: to its farthest corner. A foot without toe joints has no tail but its shin's.
        var tail = its.SelectMany(f => faces[f].Vertices).Where(v => (mesh.WeightsOf(v) ?? []).Where(w => end.Contains(w.Bone)).Sum(w => w.Weight) > Its).Select(v => mesh.Vertices[v] - head).DefaultIfEmpty(Vector3.Zero).MaxBy(v => v.LengthSquared());
        if (foot && tail.LengthSquared() > 1e-8f && MathF.Acos(Math.Clamp(Vector3.Dot(axis, Vector3.Normalize(tail)), -1f, 1f)) > Bends)
        {
            // Cut square to the limb at the joint: which planes one goes over on the way round, and how far each goes up and down.
            var (round, total, radius) = (new Dictionary<int, float>(), 0f, 0f);
            foreach (var f in its)
            {
                var cut = new List<Vector3>();
                var polygon = faces[f].Vertices;
                for (var i = 0; i < polygon.Length; i++)
                {
                    var (a, b) = (mesh.Vertices[polygon[i]], mesh.Vertices[polygon[(i + 1) % polygon.Length]]);
                    var (over, under) = (Vector3.Dot(a - head, axis), Vector3.Dot(b - head, axis));
                    if (over > 0f != under > 0f) cut.Add(Vector3.Lerp(a, b, over / (over - under)));
                }
                if (cut.Count != 2 || Vector3.Dot(normals[f], (cut[0] + cut[1]) * 0.5f - head) <= 0f) continue;
                var length = Vector3.Distance(cut[0], cut[1]);
                (total, radius) = (total + length, radius + length * Vector3.Distance((cut[0] + cut[1]) * 0.5f, head));
                if (plane.TryGetValue(f, out var p)) round[p] = round.GetValueOrDefault(p) + length;
            }
            if (total > 0f)
            {
                radius /= total;
                float High(int v) => Vector3.Dot(mesh.Vertices[v] - head, axis);
                int[] through = [.. round.Keys.Where(p => planes[p].Min(f => faces[f].Vertices.Min(v => High(v))) < -Runs * radius && planes[p].Max(f => faces[f].Vertices.Max(v => High(v))) > Runs * radius)];
                var share = through.Sum(p => round[p]) / total;
                if (share > Share)
                {
                    // What of them lies below the joint is a plane of its own: one of the foot's beside it is of another form, a sole's side.
                    var parts = new List<string>();
                    foreach (var p in through)
                    {
                        int[] below = [.. planes[p].Where(f => faces[f].Vertices.Average(v => High(v)) > 0.25f * radius)];
                        if (below.Length > 0 && below.Length < planes[p].Count) parts.Add(Plane(below, Own(faces[below[0]].Plane)));
                    }
                    int[] all = [.. through.SelectMany(p => planes[p])];
                    found.Add(new(End.Ankle, bone, FormattableString.Invariant($"{bone} has no corner at its joint: {string.Join(", ", through.Select(p => faces[planes[p][0]].Plane))} run from the limb on into the foot as one plane, over {share * 100f:0} % of the way round, so nothing shows where the ankle is"),
                        parts.Count == 0 ? [] : [string.Join("; ", parts)], all, head, MathF.Max(2.5f * radius, 0.04f * height), share / Share));
                }
            }
        }

        // ---- toes ----
        if (!foot) return found;
        var pieces = Joined((_, _) => true).OrderByDescending(p => p.Sum(f => normals[f].Length())).ToList();
        var main = pieces[0].Sum(f => normals[f].Length());
        var skinned = pieces[0].GroupBy(f => faces[f].Gradient).MaxBy(g => g.Sum(f => normals[f].Length()))!.Key;
        // Joined over corners alone is joined too.
        var held = pieces[0].SelectMany(f => faces[f].Vertices).Select(v => place[v]).ToHashSet();
        var toes = pieces.Skip(1).Where(p => p.Sum(f => normals[f].Length()) < Small * main && p.TrueForAll(f => faces[f].Gradient == skinned) && !p.SelectMany(f => faces[f].Vertices).Any(v => held.Contains(place[v]))
            && p.SelectMany(f => Enumerable.Range(0, faces[f].Vertices.Length).Select(i => Edge(faces[f].Vertices[i], faces[f].Vertices[(i + 1) % faces[f].Vertices.Length]))).Distinct().All(e => edges[e].Count > 1)).ToList();
        if (toes.Count > 1)
        {
            int[] all = [.. toes.SelectMany(t => t)];
            var (middle, reach) = Round(all);
            found.Add(new(End.Toes, bone, $"{toes.Count} toes at {bone} are closed pieces of their own pushed into the foot and share no corner with it: a slit stands round each where it goes in. No step does it: lead the foot's front row out into them (`extrude`), or open each at its root and `join` it",
                [], all, middle, reach, toes.Count));
        }
        return found;

        static string Own(string name) => name.IndexOf('|') is > 0 and var side ? $"{name[..side]}_foot{name[side..]}" : name + "_foot";
    }

    // ---- for `check` and `ready` ----

    // What was not so before.
    private static List<End> New(IReadOnlyList<End> now, IReadOnlyList<End> was) => [.. now.Where(e => !was.Any(o => o.What == e.What && o.Bone == e.Bone && Vector3.Distance(o.At, e.At) < o.Reach && e.Past < o.Past * 1.15f))];

    // Both sides' in one, as they are most often alike.
    public static List<(End End, End? Twin)> Found(Studio studio, Model model, Model? older)
    {
        var all = older != null ? New(Of(studio.Game, model), Of(studio.Game, older)) : [.. Of(studio.Game, model)];
        var found = new List<(End, End?)>();
        while (all.Count > 0)
        {
            var one = all[0];
            var twin = all.Find(e => e != one && e.What == one.What && BoneSides.Side(e.Bone) == -BoneSides.Side(one.Bone) && Vector3.Distance(e.At with { X = -e.At.X }, one.At) < one.Reach);
            all.Remove(one);
            if (twin != null) all.Remove(twin);
            found.Add((one, twin));
        }
        return found;
    }

    // The first that can be done and leaves less of it, "": none does. Both sides at once.
    private static string Step(Studio studio, Model model, End end, End? twin)
    {
        for (var i = 0; i < end.Steps.Length; i++)
        {
            var call = $"edit {model.Name} do=\"{end.Steps[i]}{(twin != null && i < twin.Steps.Length ? $"; {twin.Steps[i]}" : "")}\"";
            if (Tried.Made(studio, model, call) is not { } made) continue;
            var left = Of(studio.Game, made);
            // It is gone, and nothing else came of it.
            if (left.Count < Of(studio.Game, model).Count && !left.Any(e => e.What == end.What && Vector3.Distance(e.At, end.At) < end.Reach)) return call;
        }
        return "";
    }

    // Its words, and of what is only to be looked at the approved ones that have it as well.
    private static string Says(Studio studio, Model model, End end, End? twin)
    {
        var also = !end.Look ? [] : Holds.Beside(studio, model, []).Where(m => m.File != model.File && Of(studio.Game, m).Any(e => e.What == end.What)).Select(m => m.Name).ToArray();
        return $"{end.Says}{(twin != null ? "; the other side too" : "")}{(also.Length > 0 ? $"; {Art.Look.Few(also, 4)} {(also.Length > 1 ? "have" : "has")} them so too" : "")}";
    }

    private static string Picture(Model model, End end) => end.What == End.Short ? FormattableString.Invariant($"look {model.Name} shots=\"front34 close=near:{end.At.X:0.###},{end.At.Y:0.###},{end.At.Z:0.###},0.12; {(end.At.X < 0f ? "right" : "left")} close=near:{end.At.X:0.###},{end.At.Y:0.###},{end.At.Z:0.###},0.12; back34 close=near:{end.At.X:0.###},{end.At.Y:0.###},{end.At.Z:0.###},0.12\"") : $"look {model.Name} shots=\"front34 close={end.Bone}; {(BoneSides.Side(end.Bone) < 0 ? "right" : "left")} close={end.Bone}; back34 close={end.Bone}\"";

    // most: of a kind. number: of the last fault told before them, whose count they go on with.
    public static string Lines(Studio studio, Model model, List<(End End, End? Twin)> found, int most, int number)
    {
        var text = new System.Text.StringBuilder();
        foreach (var (end, twin) in found.Where(f => !f.End.Look).Take(most).Concat(found.Where(f => f.End.Look).Take(most)))
        {
            text.Append(FormattableString.Invariant($"{(!end.Look ? $"{++number}. " : "to be looked at, no fault by itself: ")}{Says(studio, model, end, twin)}; near:{end.At.X:0.###},{end.At.Y:0.###},{end.At.Z:0.###},{end.Reach:0.##}\n"));
            if (Step(studio, model, end, twin) is { Length: > 0 } step) text.Append($"   to try: {step}\n");
            text.Append($"   picture: {Picture(model, end)}\n");
        }
        foreach (var kind in found.GroupBy(f => f.End.Look))
            if (kind.Count() > most) text.Append($"and {kind.Count() - most} more at the ends of its limbs{(kind.Key ? " to be looked at" : "")} (all=true)\n");
        return text.ToString();
    }

    public static IEnumerable<ReadyRow> Rows(ReadyWork work)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        if ((!model.Rigged || !Joints(studio.Game, model).Any()) && Of(studio.Game, model).Count == 0) return [new ReadyRow { Id = "ends", State = ReadyState.Passed, Says = "it has no feet and no hands" }];
        var older = work.Than();
        List<ReadyRow> rows = [.. Found(studio, model, older).Select(f => new ReadyRow
        {
            Id = $"ends.{f.End.What}.{f.End.Bone}", State = f.End.Look ? ReadyState.Look : ReadyState.Open, Past = f.End.Past, Size = f.End.Past * 100f, Unit = " % of the limit", At = f.End.At, Says = Says(studio, model, f.End, f.Twin),
            Try = Step(studio, model, f.End, f.Twin), Picture = Picture(model, f.End),
        })];
        if (rows.Count == 0) rows.Add(new ReadyRow { Id = "ends", State = ReadyState.Passed, Says = "no splinter, no shin that runs on into a foot, no toes stuck on, no strap that ends in the air" });
        if (older == null && model.Rigged && Joints(studio.Game, model).Any()) rows.Add(new ReadyRow { Id = "ends.look", State = ReadyState.Look, Says = "feet, ankles and hands near, at rest and where its clips bend them furthest: does each read as one, with a corner where it joins its limb?", Picture = Sheet(studio.Game, model), Turned = true });
        return rows;
    }

    // One foot and one hand near, at rest from two sides and in the frame that bends each furthest.
    private static string Sheet(Game game, Model model)
    {
        var (mesh, shots) = (model.Skeleton, new List<string>());
        foreach (var kind in Joints(game, model).GroupBy(j => j.Foot))
        {
            var joint = kind.OrderByDescending(j => BoneSides.Side(mesh.JointNames[j.Joint])).First().Joint;
            var name = MeshWhole.LastOf(mesh.JointNames[joint]);
            var (least, clip, frame) = (1f, "", 0f);
            foreach (var played in model.Played)
            {
                Take take;
                try { take = model.Take(played); }
                catch (ArtException) { continue; }
                var (pose, offsets) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount]);
                for (var f = 0; f < take.Clip.FrameCount; f += TestPoses.Step)
                {
                    take.Sample(f / take.Clip.SampleRate, pose, offsets);
                    if (MathF.Abs(Quaternion.Dot(pose[joint].Rotation, mesh.RestPose[joint].Rotation)) is var like && like < least) (least, clip, frame) = (like, played, MathF.Round(f / take.Clip.SampleRate * take.Fps));
                }
            }
            foreach (var view in new[] { "front34", "left", "back34" }) shots.Add($"{view} close={name}");
            if (clip.Length > 0) foreach (var view in new[] { "front34", "left" }) shots.Add(FormattableString.Invariant($"{clip}:{frame:0} {view} close={name}"));
        }
        return $"look {model.Name} shots=\"{string.Join("; ", shots)}\"";
    }
}
