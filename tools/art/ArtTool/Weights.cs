//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rig's weights seen: one bone's as colours on the mesh (rig view=weights), and what an edit of them does,
//  before and after, in the pose of its clips that shows most of it: at rest nothing of it is to be seen.
//

using System.Numerics;
using System.Text;

namespace NoZ.Art;

public static class Weights
{
    private static readonly (float At, Vector3 Ink)[] Inks = [(0f, new(0.1f, 0.12f, 0.35f)), (0.02f, new(0.1f, 0.2f, 0.75f)), (0.33f, new(0f, 0.75f, 0.7f)), (0.66f, new(0.95f, 0.85f, 0.1f)), (1f, new(0.95f, 0.1f, 0.05f))];

    public static Answer Shown(Studio studio, Model model, Args args)
    {
        var mesh = model.Skeleton;
        var names = mesh.JointNames.Select(n => n[(n.LastIndexOf(':') + 1)..]).ToArray();
        var asked = args.Text("bone") is { Length: > 0 } b ? b[(b.LastIndexOf(':') + 1)..] : throw new ArtException($"view=weights needs bone=: {Look.Few([.. Heavy()], 40)}");
        var bone = Array.FindIndex(names, n => n.Equals(asked, StringComparison.OrdinalIgnoreCase));
        if (bone < 0) throw new ArtException($"`{model.Name}` has no bone `{asked}`: {Look.Few([.. Heavy()], 40)}");
        var clips = args.List("clip");
        if (clips.Length > 1 || clips.Length == 0 && args.Has("frame")) throw new ArtException("view=weights is at rest, or in one clip at one frame: clip=run frame=12");

        var its = mesh.Vertices.Select(v => { var sum = 0f; for (var k = 0; k < 4; k++) if (v.GetJoint(k) == bone) sum += v.Weights[k]; return sum; }).ToArray();
        var text = new StringBuilder();
        // By places: the drawn mesh has a vertex more than once.
        var skin = Skin.Of(mesh);
        var on = Enumerable.Range(0, skin.Rest.Length).Where(p => its[skin.First[p]] > 0.005f).ToArray();
        text.Append($"{model.Name}: {names[bone]} moves {on.Length} of {skin.Rest.Length} places, {on.Count(p => its[skin.First[p]] > 0.99f)} of them alone");
        var others = new Dictionary<int, int>();
        foreach (var p in on) for (var k = 0; k < 4; k++) if (mesh.Vertices[skin.First[p]] is var v && v.Weights[k] > 0.02f && v.GetJoint(k) != bone) others[v.GetJoint(k)] = others.GetValueOrDefault(v.GetJoint(k)) + 1;
        if (others.Count > 0) text.Append($"; shares with {string.Join(", ", others.OrderByDescending(o => o.Value).Take(6).Select(o => $"{names[o.Key]} {o.Value}"))}");
        text.Append("\nblue nothing, green a third, yellow two thirds, red all of it");

        var frame = clips.Length > 0 ? args.Number("frame") ?? 0f : 0f;
        var surfaces = clips.Length > 0 && Clips.Find(studio, model, clips[0], args.From, out _, args) is var take ? model.Pose(take, frame / take.Fps) : model.Pose();
        var indices = surfaces[0].Indices;
        var coloured = Rig.Coloured(surfaces, i => Rig.Between(Inks, its[indices[i]]));
        var height = Sheet.CellHeight([[1f, 1f, 1f]], Stage.HeightOf(args, 520));
        var where = clips.Length > 0 ? FormattableString.Invariant($"{clips[0]} {frame:0}") : "at rest";
        var rows = new[] { ("front34", -35f, 15f), ("front", 0f, 5f), ("left", 90f, 5f), ("right", -90f, 5f), ("back34", 145f, 15f), ("back", 180f, 5f) }
            .Select(v => new Cell($"{v.Item1} {where}", new Shot { Surfaces = coloured, From = Rig.Whole(surfaces, new View("", v.Item2 + model.Yaw, v.Item3)), Width = height, Height = height })).Chunk(3).Select(r => r.ToList()).ToList();
        var answer = new Answer { Text = text.ToString() };
        if (!args.Has("picture") || args.Flag("picture")) studio.Sheet(answer, rows, $"{model.Name}_weights", args);
        return answer;

        IEnumerable<string> Heavy() => mesh.Vertices.SelectMany(v => Enumerable.Range(0, 4).Where(k => v.Weights[k] > 0.1f).Select(k => (int)v.GetJoint(k))).Distinct().Order().Select(j => names[j]);
    }

    private const float Still = 1e-4f;          // m: a corner moved less hasn't moved

    // Where another weighting shows most: the clip's frame, and the place at rest. null: in no clip.
    public static (string Clip, float Frame, Vector3 At, float Reach)? Most(Model before, Model after)
    {
        var (old, now) = (Skin.Of(before.Skeleton), Skin.Of(after.Skeleton));
        if (Seen(before, after, old, now, new StringBuilder()) is not { } seen) return null;
        var (at, was, its) = seen;
        old.At(was, at.Frame, out var from, out _);
        now.At(its, at.Frame, out var to, out _);
        Vector3[] moved = [.. Enumerable.Range(0, to.Length).Where(i => Vector3.Distance(from[i], to[i]) > Still).Select(i => now.Rest[i])];
        // Of a change on both sides the one: between the two there is nothing to see.
        if (moved.Where(p => p.X > 0f).ToArray() is { Length: > 0 } left) moved = left;
        var middle = moved.Aggregate(Vector3.Zero, (sum, p) => sum + p) / moved.Length;
        return (at.Clip, at.Frame, middle, MathF.Max(moved.Max(p => Vector3.Distance(p, middle)), 0.05f * now.Height));
    }

    // What another weighting does to it. null: it can't be shown in a pose, and why is said.
    public static List<List<Cell>>? Changed(Model before, Model after, Args args, StringBuilder text)
    {
        var (old, now) = (Skin.Of(before.Skeleton), Skin.Of(after.Skeleton));
        if (Seen(before, after, old, now, text) is not { } seen) return null;
        var (at, takes) = (seen.At, (seen.Was, seen.Now));

        var (was, its) = (old.At(takes.Was, at.Frame, out var from, out var joints), now.At(takes.Now, at.Frame, out var to, out var turned));
        var (ringed, rings) = (new Rings(old), new Rings(now));
        var moved = Enumerable.Range(0, to.Length).Where(i => Vector3.Distance(from[i], to[i]) > Still).ToArray();
        int[] faces = [.. now.Around(moved)];
        text.Append(FormattableString.Invariant($"seen most in {at.Clip} frame {at.Frame:0.#}, up to {moved.Max(i => Vector3.Distance(from[i], to[i])) * 100f:0.#} cm: "));
        // How much of what moved, with what is round it, is past a limit; the kind with the most of it gives the colours.
        float Past(Skin skin, Vector3[] places, float[] heat) => faces.Where(t => heat[t] > 1f).Sum(t => skin.Area(places, t));
        var kinds = Breaks.Kinds.Select(k => (Kind: k, Was: Breaks.Heat(old, ringed, was, joints, k), Now: Breaks.Heat(now, rings, its, turned, k))).Select(k => (k.Kind, k.Was, k.Now, From: Past(old, from, k.Was) * 1e4f, To: Past(now, to, k.Now) * 1e4f)).OrderByDescending(k => MathF.Max(k.From, k.To)).ToArray();
        var past = kinds.Where(k => MathF.Max(k.From, k.To) >= 0.5f).ToArray();
        text.Append(past.Length == 0 ? "nothing there is past a limit, before or after" : string.Join(", ", past.Select(k => FormattableString.Invariant($"{k.Kind} past the limit on {k.From:0.#} -> {k.To:0.#} cm2")))).Append($"\n`rig {after.Name} since=file` says what it broke elsewhere\n");
        var worst = kinds[0];

        var (one, two) = (before.Pose(at.Clip, at.Frame), after.Pose(at.Clip, at.Frame));
        var side = Breaks.Side(two, [.. faces]);
        var middle = moved.Aggregate(Vector3.Zero, (sum, i) => sum + to[i]) / moved.Length;
        var reach = MathF.Max(moved.Max(i => Vector3.Distance(to[i], middle)) * 1.2f, 0.07f * now.Height);
        var height = Sheet.CellHeight([[1f, 1f, 1f], [1f, 1f, 1f]], Stage.HeightOf(args, 420));
        var name = FormattableString.Invariant($"{at.Clip} {at.Frame:0}");
        return [Rig.Cells(one, [.. worst.Was.Select(Rig.Heat)], side, middle, reach, height, $"before {name}", $"before: {worst.Kind}", "before"), Rig.Cells(two, [.. worst.Now.Select(Rig.Heat)], side, middle, reach, height, $"after {name}", $"after: {worst.Kind}", "after")];
    }

    // The frame of its clips in which most of it is elsewhere, and both takes.
    private static (Played At, Take Was, Take Now)? Seen(Model before, Model after, Skin old, Skin now, StringBuilder text)
    {
        if (!old.Corners.SequenceEqual(now.Corners)) { text.Append("the shape changed as well: `rig` shows it in poses\n"); return null; }
        var (most, at, failed) = (0f, default(Played), 0);
        (Take Was, Take Now)? shown = null;
        // A bone more or less, and a joint's number is another's: each version is posed by its own skeleton.
        var alike = before.Skeleton.JointNames.SequenceEqual(after.Skeleton.JointNames) && before.Skeleton.Parents.SequenceEqual(after.Skeleton.Parents) && before.Skeleton.InverseBindMatrices.SequenceEqual(after.Skeleton.InverseBindMatrices);
        var clips = before.Played.ToArray();
        text.Append(Plays.Left(before));
        foreach (var clip in clips)
        {
            Take take, own;
            try
            {
                take = before.Take(clip);
                own = alike ? take : after.Listed(clip) != null ? after.Take(clip) : after.Take(before.Read(take.Reference));
            }
            catch (ArtException) { failed++; continue; }
            var best = new (float Much, int Frame)[Skin.Quarter.MaxDegreeOfParallelism];
            var count = (take.Clip.FrameCount + 2) / 3;
            Parallel.For(0, best.Length, Skin.Quarter, part =>
            {
                var (a, b) = (new Vector3[old.Rest.Length], new Vector3[old.Rest.Length]);
                var was = Room(take);
                var its = alike ? was : Room(own);
                for (var f = part; f < count; f += best.Length)
                {
                    Pose(take, was, f);
                    if (!alike) Pose(own, its, f);
                    old.Place(was.Skin, a);
                    now.Place(its.Skin, b);
                    var far = 0f;
                    for (var i = 0; i < a.Length; i++) if (Vector3.Distance(a[i], b[i]) is > 2f * Still and var by) far += by;      // no rounding: then nothing moved
                    if (far > best[part].Much) best[part] = (far, f);
                }
            });
            static (JointPose[] Local, JointPose[] Offsets, Matrix4x4[] World, Matrix4x4[] Skin) Room(Take take) => take.Mesh.JointCount is var n ? (new JointPose[n], new JointPose[n], new Matrix4x4[n], new Matrix4x4[n]) : default;
            void Pose(Take of, (JointPose[] Local, JointPose[] Offsets, Matrix4x4[] World, Matrix4x4[] Skin) room, int f)
            {
                of.Sample(f * 3 / take.Clip.SampleRate, room.Local, room.Offsets);
                of.Mesh.ComputeSkin(room.Local, room.World, room.Skin);
            }
            var (much, frame) = best.MaxBy(b => b.Much);
            if (much <= most) continue;
            (most, at, shown) = (much, new Played(clip, MathF.Round(frame * 3 / take.Clip.SampleRate * take.Fps, 2)), (take, own));
        }
        if (failed > 0) text.Append($"NOT LOOKED AT: {failed} of {clips.Length} clips could not be played (`rig` says why)\n");
        if (shown is not { } takes) { text.Append(clips.Length == 0 ? "NOT LOOKED AT in a pose: it has no clips\n" : failed < clips.Length ? "no clip shows a difference\n" : ""); return null; }
        return (at, takes.Was, takes.Now);
    }
}
