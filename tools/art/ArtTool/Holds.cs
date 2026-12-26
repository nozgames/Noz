//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How much of its thickness a joint keeps when it bends. A place that hangs on two bones lies between where each would put it, and
//  that is nearer to the joint than either: the further they are turned from one another, the more. Where only a narrow row hangs so it is
//  a fold; where all that lies round the joint does, the joint caves in. The skin is stretched nowhere by it, so no measure of
//  the faces sees it: weights smoothed far too much look the better there the worse this gets.
//
//  Measured in the test poses of its skeleton (TestPoses), for each joint over what lies round it. A joint fails by itself, against
//  its own rest and how far it is turned; and against the approved ones in the same pose.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Holds
{
    // Keeps: the share of its thickness, 1 at rest. Of: how much of what could be lost at that turn is not, 1 at best, 0 where all
    // round it hangs on both bones by half. Theirs: what the approved ones keep there, the middle one of them; 0: none was asked.
    public readonly record struct Hold(int Joint, int Frame, float Keeps, float Of, float Degrees, float Theirs)
    {
        public bool Caved => Of < OfLeast && Degrees > Turned && Keeps < KeepsMost;
        public bool Worse => Theirs > 0f && Degrees > Bent && 1f - Keeps > (1f - Theirs) * Slack + Aside;
        public float Gone => 1f - Keeps;
    }

    private const float Reach = 2.5f, ReachMost = 0.1f;     // of the limb's radius, and no further than so much of the height: what lies round a joint
    private const float OfLeast = 0.4f, KeepsMost = 0.85f, Turned = 40f;     // sound weights keep half and more of it at the worst, smoothed ones a third and less
    private const float Slack = 1.25f, Aside = 0.12f, Bent = 20f;     // so much more than the approved ones lose, at a joint that is turned itself

    // Keys: of each its joint and its pose by name, which another body's are found by.
    private sealed record Known(string Key, List<Hold> All, (string, string)[] Keys);
    private static readonly ConditionalWeakTable<Model, Known> Kept = [];

    private static float ReachOf(Skin skin, int joint) => MathF.Min(Reach * MathF.Max(skin.Radius[joint], 0.02f * skin.Height), ReachMost * skin.Height);

    // Every joint in every test pose; none without test poses.
    private static List<Hold> All(Game game, Model model) => Of(game, model).All;

    private static Known Of(Game game, Model model)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0 || TestPoses.Of(game, model) is not { } take) return new("", [], []);
        var key = take.Reference.Path + MeshConvert.FileMark.Of(take.Reference.Path);
        if (Kept.TryGetValue(model, out var known) && known.Key == key) return known;
        var was = Reworked.Of(model);
        var all = Measure(model.Skeleton, Skin.Of(model.Skeleton), take, was, was == null ? null : All(game, was.From));
        var (joints, poses) = (model.Skeleton.JointNames.Select(ClipNames.Canonical).ToArray(), all.Select(h => h.Frame).Distinct().ToDictionary(f => f, f => TestPoses.Name(game, model, f)));
        var made = new Known(key, all, [.. all.Select(h => (joints[h.Joint], poses[h.Frame]))]);
        Kept.AddOrUpdate(model, made);
        return made;
    }

    // was, old: what it is a copy of and what that holds. Only the joints that something changed round are measured then.
    private static List<Hold> Measure(SkinnedMesh mesh, Skin skin, Take take, Reworked? was, List<Hold>? old)
    {
        using var spent = Spent.On(Spent.Holds);
        // What lies round each joint, and how much each place counts: what is far from the joint has more to lose.
        var round = new List<(int Joint, (int Place, float Counts)[] Places)>();
        for (var j = 0; j < mesh.JointCount; j++)
        {
            if (skin.Told[j] != j || mesh.Parents[j] < 0 || mesh.JointNames[j].Contains('/')) continue;
            var (counts, near, reach) = (new Dictionary<int, float>(), new List<(int T, float Far)>(), ReachOf(skin, j));
            for (var t = 0; t < skin.Count; t++)
                if (Vector3.Distance((skin.Rest[skin.Corners[t * 3]] + skin.Rest[skin.Corners[t * 3 + 1]] + skin.Rest[skin.Corners[t * 3 + 2]]) / 3f, skin.Heads[j]) is var off && off <= reach) near.Add((t, off));
            // A sleeve that hangs loose about the arm folds over it: how thick the arm stays is measured on the arm.
            var limb = Overlaid.Of(skin).Within(j, [.. near.Select(n => n.T)], reach);
            foreach (var (t, far) in near)
            {
                if (limb?.Contains(t) == false) continue;
                var much = far * skin.Area(skin.Rest, t);
                for (var e = 0; e < 3; e++) counts[skin.Corners[t * 3 + e]] = counts.GetValueOrDefault(skin.Corners[t * 3 + e]) + much;
            }
            if (counts.Values.Sum() > 0f) round.Add((j, [.. counts.Select(c => (c.Key, c.Value))]));
        }

        var frames = (int)MathF.Round(take.Last / TestPoses.Step) + 1;
        var found = new List<Hold>[frames];
        var like = was != null && old!.Count == frames * round.Count && round.Select((r, n) => r.Joint == old[n].Joint).All(s => s) ? was : null;
        bool[] stays = [.. round.Select(r => like != null && ReachOf(Skin.Of(like.From.Skeleton), r.Joint) == ReachOf(skin, r.Joint) && !r.Places.Any(p => like.Places[p.Place]))];
        int[] asked = [.. round.Where((_, n) => !stays[n]).SelectMany(r => r.Places).Select(p => p.Place).Distinct()];
        Parallel.For(0, frames, Skin.Quarter, p =>
        {
            var (local, world, joints) = (new JointPose[mesh.JointCount], new Matrix4x4[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
            take.Sample(p * TestPoses.Step / take.Fps, local, new JointPose[local.Length]);
            take.Mesh.ComputeSkin(local, world, joints);
            var size = joints.Select(m => MathF.Max(MathF.Abs(m.GetDeterminant()), 1e-9f)).ToArray();
            var left = new float[skin.Rest.Length];
            foreach (var i in asked)
            {
                ref readonly var v = ref mesh.Vertices[skin.First[i]];
                var (sum, whole) = (new Matrix4x4(), 0f);
                for (var k = 0; k < 4; k++)
                    if (v.Weights[k] is > 0f and var w) (sum, whole) = (sum + joints[v.GetJoint(k)] * w, whole + size[v.GetJoint(k)] * w);
                // Across the axis of the turn it shrinks both ways alike, along it not at all.
                left[i] = whole <= 0f ? 1f : MathF.Sqrt(Math.Clamp(sum.GetDeterminant() / whole, 0f, 1f));
            }
            var its = found[p] = [];
            for (var n = 0; n < round.Count; n++)
            {
                if (stays[n]) { its.Add(old![p * round.Count + n]); continue; }
                var (j, places) = round[n];
                var (kept, all) = (0f, 0f);
                foreach (var (place, counts) in places) (kept, all) = (kept + left[place] * counts, all + counts);
                var half = Matrix4x4.Decompose(joints[j], out _, out var own, out _) && Matrix4x4.Decompose(joints[skin.Told[mesh.Parents[j]]], out _, out var before, out _) ? MathF.Min(MathF.Abs(Quaternion.Dot(own, before)), 1f) : 1f;
                its.Add(new Hold(j, p * TestPoses.Step, kept / all, half > 0.9999f ? 1f : 1f - (1f - kept / all) / (1f - half), 2f * MathF.Acos(half) * (180f / MathF.PI), 0f));
            }
        });
        return [.. found.SelectMany(f => f)];
    }

    // The joints that cave in, each in the pose where it is worst, the worst first. them: approved ones of its kind.
    public static List<Hold> Of(Game game, Model model, IEnumerable<Model> them)
    {
        var (_, all, keys) = Of(game, model);
        if (all.Count == 0) return [];
        // Those with the same bones and the same poses, by their names: one that has something that swings has poses more.
        var theirs = new Dictionary<(string, string), List<float>>();
        foreach (var other in them)
        {
            var (_, held, named) = Of(game, other);
            for (var i = 0; i < named.Length; i++)
                if (theirs.TryGetValue(named[i], out var its)) its.Add(held[i].Keeps); else theirs[named[i]] = [held[i].Keeps];
        }
        var caved = all.Select((h, i) => theirs.TryGetValue(keys[i], out var its) ? h with { Theirs = its.Order().ElementAt((its.Count - 1) / 2) } : h);
        return [.. caved.Where(h => h.Caved || h.Worse).GroupBy(h => h.Joint).Select(g => g.MaxBy(h => h.Gone)).OrderByDescending(h => h.Gone)];
    }

    // What was not so before, or is worse by a tenth of its thickness.
    public static List<Hold> New(Model after, List<Hold> now, Model before, List<Hold> was)
    {
        // By name: with a bone more a joint's number is another's.
        var (names, old) = (after.Skeleton.JointNames, before.Skeleton.JointNames);
        return [.. now.Where(h => !was.Exists(b => old[b.Joint] == names[h.Joint] && b.Keeps < h.Keeps + 0.1f))];
    }

    // The joint that lost most of its thickness by an edit, failing or not: "" when none lost a tenth.
    public static string Fell(Game game, Model before, Model after)
    {
        // By the names of the joint and the pose: with a bone more both numbers may be another's.
        var was = new Dictionary<(string, string), float>();
        foreach (var pose in All(game, before).GroupBy(h => h.Frame))
        {
            var name = TestPoses.Name(game, before, pose.Key);
            foreach (var h in pose) was[(before.Skeleton.JointNames[h.Joint], name)] = h.Keeps;
        }
        var worst = All(game, after).GroupBy(h => h.Frame).SelectMany(p => TestPoses.Name(game, after, p.Key) is var name ? p.Select(h => (Hold: h, Was: was.GetValueOrDefault((after.Skeleton.JointNames[h.Joint], name), h.Keeps))) : []).OrderByDescending(h => h.Was - h.Hold.Keeps).FirstOrDefault();
        return worst.Was - worst.Hold.Keeps < 0.1f ? "" : FormattableString.Invariant($"{MeshWhole.LastOf(after.Skeleton.JointNames[worst.Hold.Joint])} keeps {worst.Hold.Keeps * 100f:0} % of its thickness in `{TestPoses.Name(game, after, worst.Hold.Frame)}`, before it was {worst.Was * 100f:0} %: look at it bent, `look {after.Name} clip={TestPoses.Called} frame={worst.Hold.Frame}`");
    }

    public static Model[] Beside(Studio studio, Model model, string[] beside) => beside.Length == 0 ? Game.Beside(model, () => Looked(studio, model, beside)) : Looked(studio, model, beside);

    private static Model[] Looked(Studio studio, Model model, string[] beside) => [.. Approved.For(studio, model.JudgedFile, beside).Select(n =>
    {
        try { return studio.Model(n, studio.Game.Root); } catch (ArtException) { return null; }
    }).OfType<Model>().Where(m => m.Rigged)];

    // One of two sides that do the same, and whether its other one does.
    public static IEnumerable<(Hold Hold, bool Twin)> Paired(Model model, List<Hold> holds) => Paired(model, holds, h => h.Joint);

    public static IEnumerable<(T One, bool Twin)> Paired<T>(Model model, List<T> all, Func<T, int> joint)
    {
        var names = model.Skeleton.JointNames;
        bool Pair(T a, T b) => (names[joint(a)], names[joint(b)]) is var (one, two) && BoneSides.Side(one) == -BoneSides.Side(two) && BoneSides.Side(one) != 0 && BoneSides.Sideless(one) == BoneSides.Sideless(two);
        for (var i = 0; i < all.Count; i++)
            if (!all.Take(i).Any(o => Pair(o, all[i]))) yield return (all[i], all.Skip(i + 1).Any(o => Pair(o, all[i])));
    }

    private static readonly string[] Hinges = ["forearm", "hand", "leg", "foot"];

    // Whose weights to take there: of the approved ones the one whose skin lies nearest to its own round the joint. Another cut of cloth
    // hangs otherwise, and tears. "": none lies near, or the joint bends one way, where a fade along the bone does it.
    private static string Like(Skin skin, int joint, Model[] them)
    {
        if (Hinges.Contains(BoneSides.Sideless(skin.Canonical[joint]), StringComparer.OrdinalIgnoreCase)) return "";
        var its = Enumerable.Range(0, skin.Rest.Length).Where(p => Vector3.Distance(skin.Rest[p], skin.Heads[joint]) < ReachMost * skin.Height).ToArray();
        its = [.. its.Where((_, i) => i % Math.Max(1, its.Length / 100) == 0)];
        var (best, name) = (0.03f, "");
        foreach (var other in them)
        {
            var there = other.Skeleton.Vertices.Select(v => v.Position).Where(p => Vector3.Distance(p, skin.Heads[joint]) < 2f * ReachMost * skin.Height).ToArray();
            if (there.Length == 0 || its.Length == 0) continue;
            if (its.Average(p => MathF.Sqrt(there.Min(q => Vector3.DistanceSquared(q, skin.Rest[p])))) is var far && far < best) (best, name) = (far, other.Name);
        }
        return name;
    }

    // In words, with the step to try. twin: the other side does the same, so one step is for both.
    public static (string Says, string Step, Vector3 At) Describe(Game game, Model model, Hold h, Model[] them, bool twin)
    {
        var (mesh, skin) = (model.Skeleton, Skin.Of(model.Skeleton));
        var approved = Like(skin, h.Joint, them);
        var (name, before, at, reach) = (skin.Names[h.Joint], skin.Told[mesh.Parents[h.Joint]], skin.Heads[h.Joint], approved.Length > 0 ? ReachMost * skin.Height : ReachOf(skin, h.Joint));
        var says = FormattableString.Invariant($"{name} caves in: turned {h.Degrees:0} degrees in `{TestPoses.Name(game, model, h.Frame)}` (clip=poses frame={h.Frame}) it keeps {h.Keeps * 100f:0} % of its thickness")
            + (h.Theirs > 0f ? FormattableString.Invariant($", {(h.Theirs - h.Keeps) / h.Theirs * 100f:0} % thinner than on the approved ones") : "")
            + (h.Caved ? ". Nearly all that lies round it hangs on both bones at once" : ". More of what lies round it hangs on both bones at once than on theirs")
            + ": smoothing makes that worse";
        var where = FormattableString.Invariant($"points near:{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{reach:0.##}");
        var both = twin ? " both=on" : "";
        var step = approved.Length > 0 ? $"weights {where} from={approved}{both}" : FormattableString.Invariant($"weights {where} bone:{skin.Names[before]},{name} fade={skin.Names[before]},{name} over={MathF.Max(skin.Radius[h.Joint], 0.01f):0.##}{both}");
        return (says, $"edit {model.Name} do=\"{step}\"", at);
    }
}
