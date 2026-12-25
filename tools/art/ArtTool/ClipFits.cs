//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Does a clip fit what the game does with it. What nobody can know from the clip the game says in art.cfg, under
//  [motion], [motion zebra] or [motion zebra:cheer]:
//
//      length = 1.2                        seconds the game gives it
//      speed = 3.2                         metres a second the game moves him at while it plays
//      from = idle, run                    what plays before it, and over how long the game blends (0.2)
//      to = idle 0.15
//      touch = hand_r Head 0.6s..1.2s      his hand is there all that time, or at one moment (0.6s), for any that plays it; several with `;`
//
//  And one thing the clip says itself: a marker `contact`, `impact`, `hit`, `strike`, `blow`, `slam` is where something is
//  fast, and `land` where a foot comes down. Of 27 such markers of two games every one keeps that.
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Kind: length, speed, marker, from, to, touch. Off: how far past what is allowed, 1: at it. Sure: nobody has to look whether it is so.
public sealed record Misfit(string Kind, string What, float Off, bool Sure, string Try, float At);

public static class ClipFits
{
    private const float Blend = 0.2f;
    private const float Touch = 0.05f;                  // metres; more on one larger than a person
    private static readonly string[] Blows = ["contact", "impact", "hit", "strike", "blow", "slam"];

    public static List<Misfit> Of(Studio studio, Motion motion, Args args)
    {
        var (game, found, clip) = (studio.Game, new List<Misfit>(), $"{motion.Model.Name}:{motion.Take.Reference.Name}");
        var (length, step) = (motion.Course.Length, 1f / motion.Take.File.Fps);
        if (Number(game, motion, "length") is { } wanted && MathF.Abs(wanted - length) > step * 1.01f)
            found.Add(new Misfit("length", FormattableString.Invariant($"it is {length:0.00} s long, the game gives it {wanted:0.00} s"), 1f + MathF.Abs(wanted - length) / wanted * 5f, true, FormattableString.Invariant($"clip {clip} do=\"length {wanted:0.###}s\""), length));
        if (Number(game, motion, "speed") is { } speed && motion.Belt.Length() is > 0f and var goes && MathF.Abs(goes - speed) > 0.1f * speed)
        {
            var stand = motion.Feet.SelectMany(f => f.Stands).Select(s => s.To - s.From).DefaultIfEmpty(0f).Max();
            found.Add(new Misfit("speed", FormattableString.Invariant($"his feet go {goes:0.0#} m/s and the game moves him at {speed:0.0#}: each step slides {MathF.Abs(goes - speed) * stand * 100f:0} cm"), MathF.Abs(goes - speed) / (0.1f * speed), true, FormattableString.Invariant($"clip {clip} do=\"speed {speed / goes:0.##}\""), 0f));
        }
        Markers(motion, clip, ClipFaults.FeetAreTheGames(game, motion), found);
        foreach (var way in new[] { "from", "to" }) Neighbours(studio, motion, clip, way, args, found);
        foreach (var (what, gap, at, limit) in Touches(game, motion).Where(t => t.Gap > t.Limit))
            found.Add(new Misfit("touch", FormattableString.Invariant($"{what}: {gap * 100f:0} cm short of it"), gap / limit, true, $"clip {clip} do=\"pose at {motion.Course.Call(at)} | {what.Split(' ')[0]} to {what.Split(' ')[^1]} ..\" (guide poses)", at));
        return found;
    }

    private static float? Number(Game game, Motion motion, string key) => ClipFaults.Said(game, motion, key) is not { } said ? null
        : Text.Number(said.TrimEnd('s'), out var value) && value > 0f ? value : throw new ArtException($"art.cfg [motion] {key}: `{said}` is no number");

    // ---- markers ----

    private static void Markers(Motion motion, string clip, bool feet, List<Misfit> found)
    {
        int[] ends = [.. new[] { "lefthand", "righthand", "leftfoot", "rightfoot" }.Select(motion.Joint).Where(j => j >= 0)];
        if (ends.Length == 0 || motion.Count < 6) return;
        var fps = motion.Take.File.Fps;
        foreach (var marker in motion.Take.File.Markers)
        {
            var time = marker.Frame / fps;
            var name = marker.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').ToLowerInvariant();
            if (Blows.Contains(name))
            {
                float Fast(int f) => ends.Max(j => Vector3.Distance(motion.At[f][j] - motion.At[f][motion.Hips], motion.At[f - 1][j] - motion.At[f - 1][motion.Hips])) / motion.Step;
                var speeds = Enumerable.Range(1, motion.Count - 1).Select(f => (Time: f * motion.Step, Speed: Fast(f))).ToArray();
                var best = speeds.MaxBy(s => s.Speed);
                var near = speeds.Where(s => MathF.Abs(s.Time - time) <= 0.1f).Select(s => s.Speed).DefaultIfEmpty(0f).Max();
                if (best.Speed > 1.5f * motion.Height && near < 0.7f * best.Speed)
                    found.Add(new Misfit("marker." + marker.Name, FormattableString.Invariant($"the marker {marker.Name} stands at frame {motion.Course.Call(time)}, where nothing is fast ({near:0.#} m/s): the blow is at frame {motion.Course.Call(best.Time)} ({best.Speed:0.#} m/s)"), 0.7f * best.Speed / MathF.Max(near, 0.01f), false,
                        FormattableString.Invariant($"clip {clip} do=\"marker {marker.Name}={best.Time:0.###}s\""), time));
            }
            else if (name == "land" && !motion.Uneven && !feet)
            {
                var limit = ClipFaults.Air * MathF.Max(motion.Height / 1.8f, 1f);
                var downs = motion.Feet.SelectMany(o => Enumerable.Range(1, motion.Count - 1).Where(f => o.Low[f] < limit && o.Low[f - 1] >= limit)).Select(f => f * motion.Step).ToArray();
                if (downs.Length > 0 && downs.MinBy(d => MathF.Abs(d - time)) is var down && MathF.Abs(down - time) > 0.07f)
                    found.Add(new Misfit("marker." + marker.Name, FormattableString.Invariant($"the marker {marker.Name} stands at frame {motion.Course.Call(time)}, and the foot comes down at frame {motion.Course.Call(down)}"), MathF.Abs(down - time) / 0.07f, false,
                        FormattableString.Invariant($"clip {clip} do=\"marker {marker.Name}={down:0.###}s\""), time));
            }
        }
    }

    // ---- what plays before and after ----

    // The game goes from one pose to the other in so short a time: a foot that stands in both slides over, and he may spin.
    private static void Neighbours(Studio studio, Motion motion, string clip, string way, Args args, List<Misfit> found)
    {
        if (ClipFaults.Said(studio.Game, motion, way) is not { } said) return;
        foreach (var one in said.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var words = one.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var over = words.Length > 1 ? Text.Number(words[1].TrimEnd('s'), out var s) && s > 0f ? s : throw new ArtException($"art.cfg [motion] {way}: `{one}`: as `idle 0.15`") : Blend;
            var other = Motion.Of(studio, motion.Model, words[0], args);
            // A loop is left and entered anywhere, so where it is nearest; anything else at its end or its start.
            var mine = way == "from" ? 0 : motion.Count - 1;
            int[] theirs = other.Course.Loop ? [.. Enumerable.Range(0, other.Count)] : [way == "from" ? other.Count - 1 : 0];
            var (far, what) = theirs.Select(f => Apart(motion, mine, other, f)).MinBy(a => a.Far);
            if (far > 1f) found.Add(new Misfit($"{way}.{words[0]}", FormattableString.Invariant($"{(way == "from" ? $"out of {words[0]} into it" : $"out of it into {words[0]}")} the game blends over {over:0.##} s, and in that time {what}"), far, false,
                way == "from" ? FormattableString.Invariant($"clip {words[0]}_first from={words[0]} do=\"join {motion.Take.Reference.Name} over={over:0.##}s\"") : FormattableString.Invariant($"clip {clip} do=\"join {words[0]} over={over:0.##}s\""), mine * motion.Step));
        }
    }

    private static (float Far, string What) Apart(Motion a, int f, Motion b, int g)
    {
        var said = new List<(float Far, string What)> { (0f, "") };
        Vector3 Ahead(Motion m, int at) => Motion.Flat(Vector3.Transform(Vector3.UnitZ, m.Turned(at, m.Hips)));
        var (one, two) = (Ahead(a, f), Ahead(b, g));
        if (one.Length() > 0.3f && two.Length() > 0.3f && MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(one), Vector3.Normalize(two)), -1f, 1f)) * 180f / MathF.PI is var turned) said.Add((turned / 60f, FormattableString.Invariant($"he turns {turned:0} degrees")));
        var high = MathF.Abs(a.At[f][a.Hips].Y - b.At[g][b.Hips].Y);
        said.Add((high / (0.2f * a.Height), FormattableString.Invariant($"his hips go {high * 100f:0} cm up or down")));
        foreach (var foot in a.Feet)
            if (b.Feet.FirstOrDefault(o => o.Name == foot.Name) is { } its && MathF.Max(foot.Low[f], its.Low[g]) < 0.03f * a.Height)
            {
                var gone = Motion.Flat(foot.Middle[f] - a.At[f][a.Hips] - (its.Middle[g] - b.At[g][b.Hips])).Length();
                said.Add((gone / (0.12f * a.Height), FormattableString.Invariant($"{ClipFaults.Of(foot)} slides {gone * 100f:0} cm over the ground")));
            }
        return said.MaxBy(s => s.Far);
    }

    // ---- a hand that has to be there ----

    // Of each `touch`: how far its skin is from the other's at the worst of the time. A larger body has a coarser skin.
    public static IEnumerable<(string What, float Gap, float At, float Limit)> Touches(Game game, Motion motion)
    {
        if (ClipFaults.Said(game, motion, "touch") is not { } said) yield break;
        foreach (var one in said.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var words = one.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var times = words.Length == 3 ? words[2].Split("..").Select(t => Text.Number(t.TrimEnd('s'), out var s) ? s : -1f).ToArray() : [];
            if (times.Length is 0 or > 2 || times.Any(t => t < 0f)) throw new ArtException($"art.cfg [motion] touch: `{one}`: as `hand_r Head 0.6s..1.2s`");
            var (hand, place) = (Skin(motion, words[0]), Skin(motion, words[1]));
            var (from, to) = ((int)MathF.Round(times[0] / motion.Step), (int)MathF.Round(times[^1] / motion.Step));
            // One moment is not the very frame.
            if (times.Length == 1) (from, to) = (from - 2, to + 2);
            var gaps = Enumerable.Range(0, motion.Count).Where(f => f >= from && f <= to).Select(f => (Frame: f, Gap: Gap(motion, f, hand, place))).ToArray();
            if (gaps.Length == 0) throw new ArtException($"art.cfg [motion] touch: `{one}` is after the end of {motion.Take.Reference.Name}");
            var its = times.Length == 1 ? gaps.MinBy(g => g.Gap) : gaps.MaxBy(g => g.Gap);
            yield return ($"{words[0]} at {words[1]}", its.Gap, its.Frame * motion.Step, Touch * MathF.Max(motion.Height / 1.8f, 1f));
        }
    }

    // The triangles that hang on a joint and what it carries.
    private static int[] Skin(Motion motion, string name)
    {
        var joint = motion.Joint(name.ToLowerInvariant() switch { "hand_l" => "lefthand", "hand_r" => "righthand", "foot_l" => "leftfoot", "foot_r" => "rightfoot", var other => ClipNames.Canonical(other) });
        if (joint < 0) throw new ArtException($"art.cfg [motion] touch: {motion.Model.Name} has no joint `{name}`");
        var mesh = motion.Take.Mesh;
        var its = new bool[mesh.JointCount];
        for (var j = 0; j < its.Length; j++) its[j] = j == joint || mesh.Parents[j] is >= 0 and var p && its[p];
        bool On(int v) => its[mesh.Vertices[v].Joint0];
        int[] all = [.. mesh.Indices.Select(i => (int)i)];
        return [.. Enumerable.Range(0, all.Length / 3).Where(t => On(all[t * 3]) && On(all[t * 3 + 1]) && On(all[t * 3 + 2])).SelectMany(t => new[] { all[t * 3], all[t * 3 + 1], all[t * 3 + 2] })];
    }

    private static float Gap(Motion motion, int frame, int[] a, int[] b)
    {
        var (mesh, at) = (motion.Take.Mesh, motion.SkinAt(frame));
        Vector3 Place(int i) { ref readonly var v = ref mesh.Vertices[i]; return SkinnedMesh.SkinPosition(v.Position, v.Joint0, v.Joint1, v.Joint2, v.Joint3, v.Weights, at); }
        Vector3[] one = [.. a.Select(Place)], two = [.. b.Select(Place)];
        float Least(Vector3[] points, Vector3[] faces)
        {
            var least = float.MaxValue;
            foreach (var p in points.Distinct())
                for (var t = 0; t + 2 < faces.Length; t += 3)
                    least = MathF.Min(least, Vector3.DistanceSquared(p, Closest(p, faces[t], faces[t + 1], faces[t + 2])));
            return MathF.Sqrt(least);
        }
        return one.Length == 0 || two.Length == 0 ? 0f : MathF.Min(Least(one, two), Least(two, one));
    }

    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, normal = Vector3.Cross(ab, ac);
        if (normal.LengthSquared() > 1e-14f)
        {
            var on = p - normal * (Vector3.Dot(p - a, normal) / normal.LengthSquared());
            if (Vector3.Dot(Vector3.Cross(ab, on - a), normal) >= 0f && Vector3.Dot(Vector3.Cross(c - b, on - b), normal) >= 0f && Vector3.Dot(Vector3.Cross(a - c, on - c), normal) >= 0f) return on;
        }
        Vector3 Edge(Vector3 u, Vector3 v) => u + (v - u) * Math.Clamp(Vector3.Dot(p - u, v - u) / MathF.Max((v - u).LengthSquared(), 1e-14f), 0f, 1f);
        return new[] { Edge(a, b), Edge(b, c), Edge(c, a) }.MinBy(q => Vector3.DistanceSquared(p, q));
    }
}
