//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is wrong with a clip as it plays on a mesh. Broken is what is wrong in any style:
//
//      number      a joint that is nowhere
//      slide       a foot that stands and goes over the ground
//      sink, air   it goes into the ground; in a walk or a run it stands over it
//      seam        a loop whose end is not its start
//      pop         a joint that jumps in one frame, for good or there and back
//      shake       a joint that goes to and fro in every frame
//      thin        a limb wrung to a thread where a joint is turned too far against the one before it
//      jerk        a take that goes over the ground now fast, now slow, from frame to frame
//      knee.back.. a joint folded further than any body folds it (ClipFaults.Bones.cs)
//      spot        the whole body off the place the game puts it on, in a clip that does not say it goes (ClipSpot)
//      through     a limb inside another or in what he wears, where one sees it (ClipThrough)
//
//  Everything else is a matter of the game: how he holds himself, whether all of him moves and how heavy he
//  goes is put beside the clips of its kind the user accepted, and is unlike them past the least and the
//  most of them (Unlike). ClipVerdict.cs says it in words.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Kind: one of those. What: a whole sentence. Times in seconds. Weight: how far
// past its limit. Most: when it is worst. The same fault in two versions of a clip has the same kind and joint.
public sealed record ClipFault(string Kind, string What, float From, float To, string Joint, float Weight = 1f, float? Most = null, bool Advice = false)
{
    public string Beside = "";                          // a recorded pose to look at beside it, as `shots=` takes it: ball/pitch.fbx:12
}

public static partial class ClipFaults
{
    public const float Slide = 0.03f, Sink = 0.025f, Air = 0.03f;       // metres; more on one larger than a person
    private const float AirFor = 0.15f;                                 // seconds
    private const float Jump = 0.06f, Turn = 45f, TurnAll = 30f;        // a pop: of the height, degrees; when the whole body jumps
    private const float Before = 3.5f, Alone = 4.5f;                    // ... and times as far as in the frames round it, as in the two round one joint
    private const float Reach = 0.06f;                                  // ... and what hangs on it goes this far, of the height
    private const float Person = 1.8f;

    // What art.cfg [motion] says of a clip, and for some alone [motion zebra], [motion zebra:run*]:
    //      slide, sink, air    centimetres
    //      dull = still, beat  so far lifeless is meant (ClipFaults.Dull.cs)
    //      limits = neck.back 95 (a long neck)     how far a joint may go here, and why (ClipFaults.Bones.cs)
    //      strained = fault    a joint past what is usual is a fault here and no advice
    //      apart = 12, contact the game plays what is before and after these frames or markers apart and blends: no jump there is a pop
    //      spot = travels      it goes over the ground in the clip itself and is meant to; or how far it may, in centimetres (ClipSpot)
    //      hit = contact       which frames or markers are blows, beside the markers called hit, strike and blow (Blows)
    //      feet = game         the game puts the feet on the ground, or moves him, by its own code: a clip alone does not show it
    public static string? Said(Game game, Motion motion, string key) => Said(game, motion, key, out _);

    // section: where it stands.
    public static string? Said(Game game, Motion motion, string key, out string section)
    {
        section = Section(game, NameOf(motion), key);
        return game.Art.HasKey(section, key) ? game.Art.GetString(section, key, "") : null;
    }

    private static string Section(Game game, string name, string key) =>
        game.Art.GetGroups().Where(g => g.StartsWith("motion ", StringComparison.OrdinalIgnoreCase) && game.Art.HasKey(g, key))
            .FirstOrDefault(g => g[7..].Trim() is var of && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(of.Contains(':') ? of : of + ":*", name)) ?? "motion";

    // One that still has `arms = game`, which nothing reads any more: said once, or it doesn't know why its arms are wrung. names: zebra:run.
    public static string Unread(Game game, IEnumerable<string> names)
    {
        const string Key = "arms";
        string[] its = [.. names.Select(n => Section(game, n, Key)).Distinct().Where(s => game.Art.GetString(s, Key, "").Equals("game", StringComparison.OrdinalIgnoreCase))];
        if (its.Length == 0) return "";
        return $"art.cfg {string.Join(", ", its.Select(s => $"[{s}]"))} arms = game is no longer read, [turns] takes its place: "
            + (game.Art.GetKeys("turns").Any() ? "it is there, so that line can go\n"
            : "the game's shares of an arm's turn stand there (caps = Cap_L, Cap_R; twist = cap 0.45, arm 0.78; collar and wrist too), and a clip is shown and judged with them. Without it as the clip alone has its arms\n");
    }

    private static string NameOf(Motion motion) => $"{motion.Model.Name}:{motion.Take.Reference.Name}";

    public static bool FeetAreTheGames(Game game, Motion motion) => Games(game, motion, "feet");
    public static bool MassIsTheGames(Game game, Motion motion, out string section) => Said(game, motion, "mass", out section)?.Equals("game", StringComparison.OrdinalIgnoreCase) == true;
    private static bool Games(Game game, Motion motion, string key) => !motion.Taken && Said(game, motion, key)?.Equals("game", StringComparison.OrdinalIgnoreCase) == true;

    private static float Limit(Game game, Motion motion, string key, float otherwise) =>
        Said(game, motion, key) is not { } text ? otherwise * MathF.Max(motion.Height / Person, 1f)
        : Text.Number(text, out var cm) && cm > 0f ? cm * 0.01f : throw new ArtException($"art.cfg [motion] {key}: `{text}` is no number of centimetres");

    public static List<ClipFault> Find(Game game, Motion motion)
    {
        var found = new List<ClipFault>();
        for (var f = 0; f < motion.Count; f++)
            if (Array.FindIndex(motion.At[f], p => !float.IsFinite(p.LengthSquared())) is >= 0 and var lost)
                return [new ClipFault("number", $"{Joint(motion, lost)} is nowhere: not a number", f * motion.Step, f * motion.Step, Joint(motion, lost), 100f)];
        if (!FeetAreTheGames(game, motion)) Feet(game, motion, found);
        if (motion.Seam is { } seam) found.Add(new ClipFault("seam", $"the loop does not close: {seam}", motion.Course.Length, motion.Course.Length, "", MathF.Max(motion.Jump!.Value.Far / (Jump * motion.Height), 1f)));
        if (new ClipSpot(motion).Fault(game) is { } off) found.Add(off);
        Jerks(motion, found);
        var frames = Frames(motion);
        Pops(motion, frames, Apart(game, motion), found);
        Shakes(motion, frames, found);
        Thins(motion, found);
        found.AddRange(Bones(game, motion).Broken);
        return [.. found.OrderByDescending(f => f.Weight)];
    }

    // Of what is broken in it what wasn't in the clip it was made of, or not so far, and what was so before.
    // back: the time of that one a time of it was; a jump at another moment is another jump. mirrored: its left was right.
    public static (List<ClipFault> New, List<ClipFault> Before) Since(Game game, Motion motion, Motion before, Func<float, float> back, bool mirrored = false)
    {
        var was = Find(game, before);
        if (mirrored) was = [.. was.Select(w => w with { Joint = w.Joint switch { "L foot" => "R foot", "R foot" => "L foot", var joint => BoneSides.Named(joint) ?? joint } })];
        var found = Find(game, motion).ToLookup(f => was.Exists(w => Same(f, w) && (f.Kind != "pop" || back(f.From) < w.To + 0.05f && back(f.To) > w.From - 0.05f)));
        return ([.. found[false]], [.. found[true]]);
    }

    public static bool Same(ClipFault now, ClipFault then) => now.Kind == then.Kind && now.Joint == then.Joint && now.Weight <= then.Weight * 1.25f;

    public static string When(Motion motion, ClipFault fault)
    {
        var (from, to) = (motion.Course.Call(fault.From), motion.Course.Call(fault.To));
        return from == to ? $"frame {from}" : $"frames {from} to {to}";
    }

    private static string Joint(Motion motion, int joint) => motion.Take.Mesh.JointNames[joint] is var name ? name[(name.LastIndexOf(':') + 1)..] : "";

    // ---- feet ----

    private static void Feet(Game game, Motion motion, List<ClipFault> found)
    {
        var (slide, sink, air) = (Limit(game, motion, "slide", Slide), Limit(game, motion, "sink", Sink), Limit(game, motion, "air", Air));
        // One that says how fast it goes over the ground and never touches it.
        if (motion.Course.Loop && motion.Take.Clip.RootSpeed != 0f && motion.Feet.Length > 0 && motion.Feet.All(f => f.Stands.Count == 0) && motion.Feet.Min(f => f.Low.Min()) is var least && least > air)
            found.Add(new ClipFault("air", FormattableString.Invariant($"no foot touches the ground, the lowest is {least * 100f:0.#} cm over it"), 0f, motion.Course.Length, "", least / air));
        foreach (var foot in motion.Feet)
        {
            if (foot.Stands.Where(s => s.Slide > slide).ToArray() is { Length: > 0 } slides && slides.MaxBy(s => s.Slide) is { } worst)
                found.Add(new ClipFault("slide", FormattableString.Invariant($"{Of(foot)} slides {worst.Slide * 100f:0.#} cm while it stands{(slides.Length > 1 ? $", in {slides.Length} stands" : "")}"), worst.From, worst.To, foot.Name, worst.Slide / slide));
            if (motion.Uneven) continue;
            foreach (var (from, to) in Runs(motion.Count, f => foot.Low[f] < -sink).OrderBy(r => Enumerable.Range(r.From, r.To - r.From + 1).Min(f => foot.Low[f])).Take(1))
            {
                var deep = -Enumerable.Range(from, to - from + 1).Min(f => foot.Low[f]);
                found.Add(new ClipFault("sink", FormattableString.Invariant($"{Of(foot)} sinks {deep * 100f:0.#} cm into the ground"), from * motion.Step, to * motion.Step, foot.Name, deep / sink));
            }
            // In a walk or a run it goes with the ground, level, as one that stands does, and is in the air. A foot
            // held up in any other motion is a foot held up.
            if (!Gait(motion)) continue;
            bool Hangs(int f)
            {
                var g = Math.Min(f, motion.Count - 2);
                var way = foot.Middle[g + 1] - foot.Middle[g];
                return foot.Low[f] > air && foot.Low[f] < 0.06f * motion.Height && MathF.Abs(way.Y) < 0.05f * motion.Height * motion.Step
                    && (Motion.Flat(way) - motion.Belt * motion.Step).Length() < MathF.Max(0.05f * motion.Height, 0.2f * motion.Belt.Length()) * motion.Step;
            }
            if (motion.Count > 2 && Runs(motion.Count, Hangs).OrderByDescending(r => r.To - r.From).FirstOrDefault() is var (first, last) && (last - first) * motion.Step >= AirFor)
            {
                var high = Enumerable.Range(first, last - first + 1).Min(f => foot.Low[f]);
                found.Add(new ClipFault("air", FormattableString.Invariant($"{Of(foot)} stands {high * 100f:0.#} cm over the ground"), first * motion.Step, last * motion.Step, foot.Name, high / air));
            }
        }
    }

    public static string Of(Motion.Foot foot) => foot.Name switch { "L foot" => "the left foot", "R foot" => "the right foot", var name => name };

    private static IEnumerable<(int From, int To)> Runs(int count, Func<int, bool> is_)
    {
        for (var f = 0; f < count; f++)
        {
            if (!is_(f)) continue;
            var from = f;
            while (f + 1 < count && is_(f + 1)) f++;
            yield return (from, f);
        }
    }

    // ---- jumps ----

    // Each joint against what carries it, in metres, at the frames its file has: baked at another rate, a jump
    // lies in two of them and looks like a quick move.
    private static (JointPose[][] Poses, float Step) Frames(Motion motion)
    {
        var (take, mesh) = (motion.Take, motion.Take.Mesh);
        var size = Vector3.TransformNormal(Vector3.UnitY, mesh.RootTransform).Length();
        var anim = take.File;
        var own = anim.Additive == null && anim.EndFrame > 0f;
        var (count, step) = own ? ((int)MathF.Round(anim.EndFrame) + 1, 1f / anim.Fps) : (motion.Count, motion.Step);
        var sampler = own ? new AnimSampler(RigImporter.BuildRig(motion.Model.Source, []), anim) : null;
        var (poses, offsets) = (new JointPose[count][], new JointPose[mesh.JointCount]);
        for (var f = 0; f < count; f++)
        {
            var pose = poses[f] = new JointPose[mesh.JointCount];
            if (sampler != null)
            {
                sampler.Evaluate(MathF.Min(f, anim.EndFrame), anim.Edits, pose);
                take.Turn(pose);
            }
            else take.Sample(f * step, pose, offsets);
            for (var j = 0; j < pose.Length; j++) pose[j].Translation *= size;
        }
        return (poses, step);
    }

    // The frames of its file at which the game leaves one pose for the next by itself.
    private static HashSet<int> Apart(Game game, Motion motion)
    {
        return [.. Named(game, motion, "apart").Select(m => (int)MathF.Round(m.Frame))];
    }

    // The frames of its file that a line of art.cfg names, each a number or a marker.
    private static IEnumerable<(string Name, float Frame)> Named(Game game, Motion motion, string key)
    {
        foreach (var one in (Said(game, motion, key) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // `[motion zebra:*]` may name a marker that only some of them have.
            if (Text.Number(one, out var frame)) yield return ("", frame);
            else foreach (var marker in motion.Take.File.Markers.Where(m => m.Name.Equals(one, StringComparison.OrdinalIgnoreCase))) yield return (marker.Name, marker.Frame);
        }
    }

    // Where he hits something. A marker `contact` alone may as well be a catch or a step, where a hand has to be still: art.cfg says that it is a blow.
    private static readonly string[] Hits = ["hit", "strike", "blow"];

    public static bool IsHit(string marker) => Hits.Contains(marker.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').ToLowerInvariant());

    public static (string Name, float Frame)[] Blows(Game game, Motion motion) =>
        [.. motion.Take.File.Markers.Where(m => IsHit(m.Name)).Select(m => (m.Name, m.Frame)).Concat(Named(game, motion, "hit")).DistinctBy(m => MathF.Round(m.Frame))];

    // Against what carries it: a hand on an arm that jumps is the arm's.
    private static void Pops(Motion motion, (JointPose[][] Poses, float Step) frames, HashSet<int> apart, List<ClipFault> found)
    {
        var parents = motion.Take.Mesh.Parents;
        var (poses, step) = frames;
        var count = poses.Length;
        if (count < 4) return;
        // How far from a joint the last of what hangs on it is.
        var reach = new float[parents.Length];
        for (var j = parents.Length - 1; j >= 0; j--)
            for (var p = parents[j]; p >= 0; p = parents[p]) reach[p] = MathF.Max(reach[p], Vector3.Distance(motion.Rest[j], motion.Rest[p]));
        // [joint][frame]: how far it turns and goes to come there.
        var turned = new float[parents.Length][];
        var gone = new float[parents.Length][];
        for (var j = 0; j < parents.Length; j++)
            (turned[j], gone[j]) = ([0f, .. Enumerable.Range(1, count - 1).Select(f => Between(poses[f - 1][j].Rotation, poses[f][j].Rotation))], [0f, .. Enumerable.Range(1, count - 1).Select(f => Vector3.Distance(poses[f - 1][j].Translation, poses[f][j].Translation))]);
        static float At(float[] steps, int f) => f < 1 || f >= steps.Length ? 0f : steps[f];
        // Another pose: most of what moves there does so much further than just before and after. A quick move is that
        // of a few joints, the others go on.
        var cut = new bool[count];
        for (var f = 1; f < count; f++)
        {
            var moving = Enumerable.Range(0, parents.Length).Where(j => turned[j][f] > 3f).ToArray();
            cut[f] = moving.Length >= parents.Length / 5 && moving.Count(j => turned[j][f] > Before * MathF.Max(At(turned[j], f - 1), At(turned[j], f + 1))) >= moving.Length * 2 / 3;
        }
        var pops = new List<(int Joint, int Frame, bool Back, float Far, string Text)>();
        for (var j = 0; j < parents.Length; j++)
        {
            Look(turned[j], (f, g) => Between(poses[f][j].Rotation, poses[g][j].Rotation), f => MathF.Max(cut[f] ? TurnAll : Turn, Reach * motion.Height / MathF.Max(reach[j], 1e-4f) * (180f / MathF.PI)), far => FormattableString.Invariant($"turns {far:0} degrees"));
            Look(gone[j], (f, g) => Vector3.Distance(poses[f][j].Translation, poses[g][j].Translation), _ => Jump * motion.Height, far => FormattableString.Invariant($"jumps {far * 100f:0} cm"));

            void Look(float[] steps, Func<int, int, float> between, Func<int, float> limit, Func<float, string> text)
            {
                for (var f = 1; f < count; f++)
                {
                    if (apart.Contains(f) || apart.Contains(f - 1)) continue;
                    var (far, least) = (steps[f], limit(f));
                    // Further than it is tall: a thing put out of sight.
                    if (far < least || gone[j][f] > motion.Height) continue;
                    float Step(int g) => At(steps, g);
                    // There and back: the frames round it are alike and it isn't. A blow is as fast, but comes from somewhere and goes on.
                    var back = f + 1 < count && Step(f + 1) >= least * 0.7f && between(f - 1, f + 1) < 0.35f * far && MathF.Max(Step(f - 1), Step(f + 2)) < 0.5f * far;
                    if (!back && MathF.Max(Step(f - 1), Step(f + 1)) * Before > far) continue;
                    if (!back && !cut[f] && MathF.Max(Step(f - 2), Step(f + 2)) * Alone > far) continue;
                    // The first and the last step the game blends over, unless it is a pose of another kind.
                    if (!back && (f == 1 || f == count - 1) && far < 2f * least) continue;
                    pops.Add((j, f, back, far / least, text(far)));
                    if (back) f++;
                }
            }
        }
        foreach (var frame in pops.GroupBy(p => p.Frame).OrderByDescending(g => g.Max(p => p.Far)).Take(3))
        {
            var worst = frame.MaxBy(p => p.Far);
            var others = frame.Select(p => p.Joint).Distinct().Count() - 1;
            var time = frame.Key * step;
            found.Add(new ClipFault("pop", $"{Joint(motion, worst.Joint)} {worst.Text} in one frame{(worst.Back ? " and back" : "")}{(others > 0 ? $", and {others} more joint{(others > 1 ? "s" : "")}" : "")}", time - step, time, Joint(motion, worst.Joint), worst.Far));
        }
    }

    private static float Between(Quaternion a, Quaternion b) => 2f * MathF.Acos(MathF.Min(MathF.Abs(Quaternion.Dot(a, b)), 1f)) * (180f / MathF.PI);

    // ---- how he goes in a take ----

    private const int Around = 3;       // frames before and after one that say how fast he goes

    private static float[] Ways(Motion motion) => [.. Enumerable.Range(0, motion.Count - 1).Select(f => Motion.Flat(motion.At[f + 1][motion.Hips] - motion.At[f][motion.Hips]).Length())];

    private static float Pace(float[] ways, int frame)
    {
        var (from, to) = (Math.Max(frame - Around, 0), Math.Min(frame + Around, ways.Length - 1));
        return ways.AsSpan(from, to - from + 1).ToArray().Average();
    }

    // The game's clock and what it is drawn at don't agree: a start, a stop and a blow go one way, this to and fro.
    private static void Jerks(Motion motion, List<ClipFault> found)
    {
        if (!motion.Taken || motion.Count < 2 * Around + 2) return;
        var ways = Ways(motion);
        var off = Enumerable.Range(0, ways.Length).Select(f => Pace(ways, f) is var pace && pace > 0.5f * motion.Height * motion.Step && MathF.Abs(ways[f] - pace) > 0.4f * pace ? MathF.Sign(ways[f] - pace) : 0).ToArray();
        bool Jerky(int f)
        {
            var near = off[Math.Max(f - Around, 0)..Math.Min(f + Around + 1, off.Length)];
            return near.Contains(1) && near.Contains(-1) && near.Count(o => o != 0) >= 3;
        }
        foreach (var (from, to) in Runs(ways.Length, Jerky).Where(r => (r.To - r.From) * motion.Step >= 0.2f).OrderByDescending(r => r.To - r.From).Take(1))
        {
            var its = ways[from..(to + 1)];
            found.Add(new ClipFault("jerk", FormattableString.Invariant($"he goes over the ground in jerks, {its.Min() * 100f:0} to {its.Max() * 100f:0} cm a frame at {its.Average() / motion.Step:0.#} m/s"), from * motion.Step, (to + 1) * motion.Step, "", 1.5f + its.Max() / its.Average()));
        }
    }

    // The longest he goes in a take with no foot on the ground long enough to be measured; null: a third of a second at most.
    public static (float From, float To)? Unstood(Motion motion)
    {
        if (!motion.Taken || motion.Feet.Length == 0 || motion.Count < 2) return null;
        var ways = Ways(motion);
        bool Goes(int f) => Pace(ways, f) > 0.5f * motion.Height * motion.Step && !motion.Feet.Any(o => o.Stands.Exists(s => s.From <= f * motion.Step && s.To >= f * motion.Step));
        var run = Runs(ways.Length, Goes).OrderByDescending(r => r.To - r.From).FirstOrDefault();
        return (run.To - run.From) * motion.Step > 0.34f ? (run.From * motion.Step, (run.To + 1) * motion.Step) : null;
    }

    // ---- beside the approved ones ----

    // What a person's clip has besides Stance: does all of him do it, and how heavy he goes.
    public static List<Figure> Figures(Motion motion)
    {
        var figures = new List<Figure>(MotionWords.Figures(motion).Where(f => f.Name != "a foot slides" && !f.Name.EndsWith("up to", StringComparison.Ordinal)));
        if (motion.Stance == null) return figures;
        int chest = motion.Joint("spine2") is >= 0 and var c ? c : motion.Joint("neck");
        var frames = Enumerable.Range(0, motion.Count).Where(f => f % Math.Max(motion.Count / 60, 1) == 0).ToArray();
        float Range(Func<int, Vector3> way)
        {
            var ways = frames.Select(way).ToArray();
            var most = 0f;
            foreach (var a in ways) foreach (var b in ways) most = MathF.Max(most, MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f)));
            return most * (180f / MathF.PI);
        }
        foreach (var side in new[] { "left", "right" })
        {
            var (arm, hand) = (motion.Joint(side + "arm"), motion.Joint(side + "hand"));
            var range = Range(f => Vector3.Transform(Vector3.Normalize(motion.At[f][hand] - motion.At[f][arm]), Quaternion.Conjugate(motion.Turned(f, chest))));
            figures.Add(new Figure($"{side} arm moves", range, " deg", 15f, $"the {side} arm moves more", $"the {side} arm moves less"));
            if (motion.Joint(side + "forearm") is >= 0 and var fore)
                figures.Add(new Figure($"{side} palm turns", frames.Max(f => MathF.Abs(Rolled(motion, f, arm, fore, fore, hand) + Rolled(motion, f, fore, hand, fore, hand))), " deg", 25f, $"the {side} palm is turned further against the elbow", $"the {side} palm is turned less against the elbow"));
            // Straight from the wrist to the tip of a finger: all of its length.
            int[] finger = [hand, .. Enumerable.Range(1, 4).Select(i => motion.Joint($"{side}handmiddle{i}") is >= 0 and var m ? m : motion.Joint($"{side}handindex{i}")).Where(j => j >= 0)];
            if (finger.Length > 2 && finger.Zip(finger.Skip(1)).Sum(b => Vector3.Distance(motion.Rest[b.First], motion.Rest[b.Second])) is > 0f and var length)
                figures.Add(new Figure($"{side} hand open", frames.Average(f => Vector3.Distance(motion.At[f][hand], motion.At[f][finger[^1]])) / length * 100f, " %", 8f, $"the {side} hand is held further open", $"the {side} hand is closed more"));
        }
        if (!Gait(motion)) return figures;
        var thigh = new[] { "left", "right" }.Max(s => Range(f => Vector3.Normalize(motion.At[f][motion.Joint(s + "leg")] - motion.At[f][motion.Joint(s + "upleg")])));
        figures.Add(new Figure("thighs swing", thigh, " deg", 12f, "the thighs swing further", "the thighs swing less"));
        if (Stride(motion) is > 0f and var stride) figures.Add(new Figure(Strides, stride, " s", 0.12f * stride, "the strides take longer", "the strides are quicker, as of a lighter body"));
        var heights = motion.At.Select(at => at[motion.Hips].Y).ToArray();
        figures.Add(new Figure("hips up and down", (heights.Max() - heights.Min()) * 100f, " cm", 0.02f * motion.Height * 100f, "the hips go further up and down", "the hips go up and down less: less weight comes onto the feet", true));
        return figures;
    }

    // Degrees a joint is turned about the length of a bone, against what carries it.
    private static float Rolled(Motion motion, int frame, int parent, int joint, int from, int to)
    {
        var along = Vector3.Normalize(motion.Rest[to] - motion.Rest[from]);
        var turn = Quaternion.Conjugate(motion.Turned(frame, parent)) * motion.Turned(frame, joint);
        var angle = 2f * MathF.Atan2(Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), along), turn.W) * (180f / MathF.PI);
        return angle > 180f ? angle - 360f : angle < -180f ? angle + 360f : angle;
    }

    private const string Strides = "a stride";

    // Seconds from one foot's stand to its next. Two short stands in a row (heel, toes) are one.
    private static float Stride(Motion motion)
    {
        var length = motion.Course.Length;
        var counts = motion.Feet.Where(f => f.Stands.Count > 0).Select(f => f.Stands.Where((s, i) => i == 0 ? f.Stands.Count == 1 || s.From + length - f.Stands[^1].To > 0.15f * length : s.From - f.Stands[i - 1].To > 0.15f * length).Count()).Where(n => n > 0).Order().ToArray();
        return counts.Length == 0 ? 0f : length / counts[counts.Length / 2];
    }

    // The way a small body and a large one of the same build go alike: lengths with the size, times with its root.
    private static float Sized(Figure figure, Figure its, Motion from, Motion to) =>
        figure.Name == Strides ? figure.Value * MathF.Sqrt(to.Height / from.Height) : MotionWords.Sized(figure, its, to, from);

    // How far past the least and the most of them is unlike them: so often what is worth a word between two.
    private const float Aside = 2f;

    // What is unlike all of them, the furthest first, with both numbers; null: they have no number in common. The
    // speed is not: it is the game's.
    public static List<string>? Unlike(Motion motion, IReadOnlyList<Motion> them)
    {
        var theirs = them.Select(t => (Motion: t, Figures: Figures(t))).ToArray();
        var (said, held) = (new List<(float Far, string Text)>(), false);
        foreach (var figure in Figures(motion).Where(f => f.Name != "goes"))
        {
            var values = theirs.SelectMany(t => t.Figures.Where(f => f.Name == figure.Name).Select(f => Sized(f, figure, t.Motion, motion))).ToArray();
            if (values.Length == 0) continue;
            held = true;
            var (least, most) = (values.Min(), values.Max());
            var far = MathF.Max(least - figure.Value, figure.Value - most) / (Aside * figure.Tells);
            if (far <= 1f) continue;
            var range = figure.Text(least) == figure.Text(most) ? figure.Text(least) : $"{figure.Text(least)} to {figure.Text(most)}";
            said.Add((far, $"{(figure.Value > most ? figure.More : figure.Less)}: {figure.Text(figure.Value)}, they {range}"));
        }
        return held ? [.. said.OrderByDescending(s => s.Far).Select(s => s.Text)] : null;
    }

    public static bool Gait(Motion motion) => motion.Course.Loop && (motion.Belt.Length() > 0f || motion.Travels) && motion.Feet.Any(f => f.Stands.Count > 0);
}
