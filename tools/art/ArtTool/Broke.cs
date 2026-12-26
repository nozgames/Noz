//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a change broke and mended: a mesh and the same one before, held against each other at rest and in the moments that bend most
//  what is another in it, by the looks of `check` and `rig` and in their words: holes from all round, for what is gone shows what lies
//  far behind it; what lies under and comes through, light and the skin past its limits near the change (Near); borders and islands of
//  the whole mesh, the form of each joint. It is a part of what `check since=` and `rig since=` tell, and whoever calls it says so.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Broke
{
    // Of an edit.
    public static readonly Param Param = new("check", ParamKind.Flag, "true: what it broke or mended also in the clips that bend it most, as check changed=true: seconds more");
    private const int Lines = 4;
    public const string NoCause = "why a hole or an inner layer shows, and the step for it, was not looked for";

    private const int MostClips = 3, Looks = 8;             // Looks: moments of a clip that are held against each other

    public readonly List<string> Worse = [], Mended = [];   // a line each
    public readonly List<string> Unseen = [];               // worse as well, and hardly to be seen in the game
    public readonly string[] Clips;                         // those it looked at
    public readonly bool Uncaused;                          // among them is one whose cause and step `check` looks for (Causes), and this doesn't
    public readonly int Faces, Gone;                        // that only the later has, and only the earlier

    public Broke(Studio studio, Model before, Model after, Args args)
    {
        using var spent = Spent.On(Spent.Broke);
        var cameras = Cameras.Of(studio.Game, args);
        var had = before.Whole.Drawn > 0;
        var (old, its) = Near.Of(before, after);
        (Faces, Gone) = (its.Other.Count(f => f), old.Other.Count(f => f));
        var moments = had ? Moments(before, after, old, its) : [];
        Clips = [.. moments.Select(m => m.Clip)];
        if (after.Whole.Drawn == 0) return;

        // Side by side: each asks another thing. What a take is baked from is ready before.
        var rigged = after.Rigged && before.Rigged && after.Skeleton.Vertices.Length > 0 && before.Skeleton.Vertices.Length > 0;
        var bends = rigged && moments.Length > 0;
        string[] formed = [], teeth = [];
        (string Says, bool Covered)[] strained = [];
        List<Teeth.Raised> raised = [];
        List<(End End, End? Twin)> ends = [], gone = [];
        List<Finding> holes = [], cloth = [], had0 = [], had1 = [];
        List<Leak> dim = [], lit = [];
        var (seen, saw) = (Cameras.For(after, cameras), had ? Cameras.For(before, cameras) : []);
        var light = new LeakRows(after, seen, its);
        var dark = had ? new LeakRows(before, saw, old) : null;
        IslandChange? change = null;
        List<Leak> dimmed = [], cleared = [];
        RoughRows? rough = null, smooth = null;
        Action[] parts =
        [
            // One after the other: of the second only what the first has not is drawn (MeshBacks.Again).
            () => { if (had) had0 = Faults.Find(before, moments, saw); holes = Faults.Find(after, moments, seen); },
            () => cloth = Under.In(studio.Game, after, seen, Clips, after, still: moments.Length == 0, its),
            () => dim = light.Find(Clips),
            () => { if (had) had1 = Under.In(studio.Game, before, saw, Clips, after, still: moments.Length == 0, old); },
            () => { if (dark != null) lit = dark.Find(Clips); },
            () => { rough = new RoughRows(after, had ? before : null); smooth = had ? new RoughRows(before, after) : null; },
            () => { if (bends) strained = Rig.Newly(studio, before, after, Clips, old, its, args); },
            () => { if (rigged) teeth = Teeth.Said(studio, before, after, seen, $"rig {studio.Game.Again(after.File, after.Name)} since=file").Split('\n', StringSplitOptions.RemoveEmptyEntries); },
            () => { if (rigged) raised = Teeth.Since(studio, before, after); },
            () => { if (after.Rigged) ends = Ends.Found(studio, after, before); if (rigged) gone = Ends.Found(studio, before, after); },
            () => { if (rigged) formed = Rig.Caved(studio, before, after).Split('\n', StringSplitOptions.RemoveEmptyEntries); },
        ];
        Together.Of(parts.Length, i => { parts[i](); return true; });
        // The skin past its limits first, then the form of a joint: a bad edit brings a dozen seams besides, and few lines are read.
        foreach (var (says, covered) in strained) (covered ? Unseen : Worse).Add($"{(covered ? "hardly seen, " : "")}newly past its limits: {says}");
        foreach (var line in formed)
            if (line.StartsWith("! ", StringComparison.Ordinal)) Worse.Add(line); else Mended.Add(line);
        foreach (var line in teeth) (line.StartsWith("! ", StringComparison.Ordinal) ? Worse : Unseen).Add(line);
        Worse.AddRange(raised.Select(r => $"newly broken: {Teeth.Describe(studio, after, r)}\n   picture: {Teeth.Picture(after, r)}"));
        Worse.AddRange(Ends.Lines(studio, after, [.. ends.Where(e => !e.End.Look)], int.MaxValue, 0).Split("\n", StringSplitOptions.RemoveEmptyEntries).Aggregate(new List<string>(), (rows, line) => { if (line.StartsWith(' ')) rows[^1] += "\n" + line; else rows.Add("newly broken: " + line[(line.IndexOf(' ') + 1)..]); return rows; }));
        Mended.AddRange(gone.Where(e => !e.End.Look).Select(e => $"no {e.End.What} at {e.End.Bone} any more"));
        List<Finding> now = [.. holes, .. cloth], was = [.. had0, .. had1];
        var fresh = Check.New(before, was, after, now, studio.Game, saw).Where(f => f.Fault).OrderByDescending(f => f.What == Faults.Hole ? f.Share : float.MaxValue).ToList();
        var looks = Openings.One(after, fresh);
        Uncaused = fresh.Any(f => f.What is Faults.Hole or Faults.Through);
        Worse.AddRange(fresh.Select(f => $"newly broken: {Check.Describe(after, f)}{(looks.TryGetValue(f, out var more) ? $"; and {more} smaller look{(more > 1 ? "s" : "")} into the same opening" : "")}"));
        // Copies: which of two is worse is written into the row.
        if (dark == null) dimmed = dim;
        else
        {
            (dimmed, change) = LeakRows.Against(dark, light, [.. dim.Select(l => l.Copy())], Clips, Clips);
            (cleared, _) = LeakRows.Against(light, dark, [.. lit.Select(l => l.Copy())], Clips, Clips, state: true);
        }
        if (change != null) Worse.AddRange(change.Describe(after.Name, after.Source.Vertices.Count, int.MaxValue, true).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => $"newly broken: {l}"));
        Worse.AddRange(rough!.Told.Select(r => $"newly broken: {r.Says}\n   to try: edit {after.Name} do=\"{r.Step}\""));
        light.Ahead(dimmed);
        Worse.AddRange(dimmed.Select(l => $"{(l.Worse ? "worse than before" : "newly broken")}: {light.Describe(l)}"));
        if (had)
        {
            Mended.AddRange(Check.New(after, now, before, was).Where(f => f.Fault).Select(Short));
            Mended.AddRange(cleared.Where(l => !l.Worse).Select(l => $"{LeakRows.PlaneOf(l)} is lit as one again"));
            Mended.AddRange(smooth!.Told.Select(r => $"clean again: {r.Says}"));
        }

        static string Short(Finding f) => FormattableString.Invariant($"{f.What}{(f.Area > 0f ? $", {f.Area * 1e4f:0.#} cm2" : "")}{(f.Clip.Length > 0 ? $", in {f.Clip}" : "")}, near:{f.At.X:0.###},{f.At.Y:0.###},{f.At.Z:0.###},{MathF.Max(MathF.Sqrt(f.Area) * 1.5f, 0.05f):0.##}");
    }

    // A few lines for the answer of an edit. again: how a call names the mesh.
    public string Told(string again)
    {
        var text = new StringBuilder();
        foreach (var line in Worse.Take(Lines)) text.Append(line).Append('\n');
        if (Worse.Count > Lines) text.Append($"and {Worse.Count - Lines} more: check {again} changed=true\n");
        foreach (var line in Unseen) text.Append(line).Append('\n');
        if (Uncaused) text.Append($"{NoCause}: check {again}\n");
        if (Mended.Count > 0) text.Append($"mended: {string.Join("; ", Mended.Take(Lines))}{(Mended.Count > Lines ? $"; and {Mended.Count - Lines} more" : "")}\n");
        if (Worse.Count == 0) text.Append($"nothing newly broken near it, at rest{(Clips.Length > 0 ? $" and in {string.Join(", ", Clips)}, which bend it most" : "")}; the rest of it was not looked at\n");
        return text.ToString();
    }

    // One moment of each of a few clips both play: those that turn the bones most which what is another one hangs on.
    public static (string Clip, float Frame)[] Moments(Model before, Model after, Near was, Near now)
    {
        if (!after.Rigged || !before.Rigged) return [];
        // By name: the other state may have a bone more.
        var shares = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (model, its) in new[] { (before, was), (after, now) })
            for (var j = 0; j < its.Shares.Length; j++) if (its.Shares[j] > 0f) shares[model.Skeleton.JointNames[j]] = shares.GetValueOrDefault(model.Skeleton.JointNames[j]) + its.Shares[j];
        if (shares.Count == 0) return [];
        // Each bone that has a part worth naming counts alike, so that the next edit at the same place is looked at in the same moments.
        var most = shares.Values.Max();
        int[] bones = [.. Enumerable.Range(0, after.Skeleton.JointCount).Where(j => shares.GetValueOrDefault(after.Skeleton.JointNames[j]) > most * 0.1f)];
        string[] clips = [.. after.Readable(out _).Where(c => before.Listed(c) != null)];
        var much = Together.Of(clips.Length, c =>
        {
            var take = after.Take(clips[c]);
            var (pose, offsets, best) = (new JointPose[take.Mesh.JointCount], new JointPose[take.Mesh.JointCount], (Much: 0f, Frame: 0f));
            for (var i = 0; i < Looks; i++)
            {
                var frame = MathF.Round(take.Last * i / (Looks - 1));
                take.Sample(frame / take.Fps, pose, offsets);
                // Its own turn alone: what the bones above it do bends nothing here.
                var its = 0f;
                foreach (var j in bones) its += MathF.Acos(MathF.Min(MathF.Abs(Quaternion.Dot(pose[j].Rotation, take.Mesh.RestPose[j].Rotation)), 1f));
                if (its > best.Much) best = (its, frame);
            }
            return best;
        });
        return [.. Enumerable.Range(0, clips.Length).Where(c => much[c].Much > 0f).OrderByDescending(c => much[c].Much).ThenBy(c => clips[c], StringComparer.Ordinal).Take(MostClips).Select(c => (clips[c], much[c].Frame))];
    }
}
