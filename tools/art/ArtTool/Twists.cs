//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The twist test: each joint by itself turned about its own length, and bent both ways, as far as the clips of its mesh go and a third
//  beyond. The clips find a fault where they come by; this finds the one the next clip, a ragdoll or a player finds. Its poses are the clip
//  `twists` to every call, a pose each TestPoses.Step frames: `look zebra clip=twists`. Asked by `check` and `ready` of every mesh whose skin bends.
//
//  Measured round each joint: how thin it gets (Rings), and what share of its skin is stretched, squashed or wrung past a limit (Skin). The approved
//  ones are bent the same way, by the same degrees, and the worst of them is the measure: sound bodies differ by up to a sixth of that skin, as one has
//  a jacket there and one none, and nobody sees it.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Degrees: how far in that pose, Gone: how far its clips go that way. Left: of its width, 1 all; Torn: the share of the skin round it past a limit. Theirs: the approved ones' worst, -1: none asked.
public sealed record Twist(int Joint, int Frame, string Pose, float Degrees, float Gone, float Left, float Torn, float LeftTheirs, float TornTheirs, float Past);

public static class Twists
{
    public const string Called = "twists";
    public const float Beyond = 4f / 3f;                // of what its clips do
    private const float Turned = 20f, Moves = 5f;       // degrees: every joint is turned so far about its length; one its clips bend less isn't bent
    private const float TurnMost = 150f;
    private const float Reach = 2.5f, ReachMost = 0.1f; // of the limb's radius, and of the height: what lies round a joint
    private const float Trunk = 0.12f;                  // of the height: what the picture shows round a joint of the trunk
    private const float More = 0.2f, Much = 1.5f, Alone = 0.35f, Thinner = 0.1f;     // shares of the skin: so much more than theirs; where nobody is asked

    // One way of one joint, both sides at once. Axis: 0 about its length, 1 the way it bends, 2 across that.
    private readonly record struct Way(string Joint, int Axis, float Degrees, float Gone)
    {
        public string Name => FormattableString.Invariant($"{Joint} {(Axis == 0 ? "turned" : Axis == 1 ? "bent" : "aside")} {Degrees:0}");
    }

    private sealed record Made(string Key, Way[] Ways, Take? Take);
    private static readonly ConditionalWeakTable<Model, Made> Known = [];

    // Null: nothing of it bends.
    public static Take? Of(Game game, Model model) => For(game, model).Take;

    public static string Name(Game game, Model model, float frame) => For(game, model).Ways.ElementAtOrDefault((int)MathF.Round(frame / TestPoses.Step) - 1) is { Joint: not null } way ? way.Name : "at rest";

    private static Made For(Game game, Model model)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0 || Skeleton.Of(game, model).Stiff) return new("", [], null);
        var key = string.Join('|', model.Played.Select(c => model.Listed(c) is { } listed ? string.Join(',', model.Source.ClipFiles(listed).Select(f => $"{f} {MeshConvert.FileMark.Of(f)}")) : c));
        lock (Known)
        {
            if (Known.TryGetValue(model, out var known) && known.Key == key) return known;
            var ways = Ways(game, model);
            var made = new Made(key, ways, ways.Length == 0 ? null : TakeOf(game, model, ways));
            Known.AddOrUpdate(model, made);
            return made;
        }
    }

    // A joint's name without its side: both do the same in one pose.
    private static string Plain(string name) => BoneSides.Sideless(MeshWhole.LastOf(name));

    private static int[] Joints(Model model)
    {
        var (mesh, skin, skinned) = (model.Skeleton, Skin.Of(model.Skeleton), TestPoses.Skinned(model.Skeleton));
        // A finger is told by its hand, and what swings is bent by looks of its own.
        return [.. Enumerable.Range(0, mesh.JointCount).Where(j => mesh.Parents[j] >= 0 && skinned[j] && skin.Told[j] == j && !mesh.JointNames[j].Contains('/') && !mesh.JointNames[j].Contains("swing", StringComparison.OrdinalIgnoreCase))];
    }

    // The three it is turned about, in its own frame: its length, the hinge it bends by, and what is square to both.
    private static Vector3[] Axes(Model model, int joint)
    {
        var (mesh, skin) = (model.Skeleton, Skin.Of(model.Skeleton));
        var (world, joints) = (new Matrix4x4[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        mesh.ComputeSkin(mesh.RestPose, world, joints);
        var along = skin.Tails[joint] - skin.Heads[joint];
        if (along.LengthSquared() < 1e-10f) along = skin.Heads[joint] - skin.Heads[mesh.Parents[joint]];
        if (along.LengthSquared() < 1e-10f) along = Vector3.UnitY;
        along = Vector3.Normalize(Vector3.Transform(along, Quaternion.Inverse(Bend.RotationOf(world[joint]))));
        var hinge = Skeleton.HingeOf(mesh, joint);
        hinge -= along * Vector3.Dot(hinge, along);
        if (hinge.LengthSquared() < 1e-4f) hinge = Vector3.Cross(along, MathF.Abs(along.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY);
        hinge = Vector3.Normalize(hinge);
        return [along, hinge, Vector3.Cross(along, hinge)];
    }

    // How far a turn goes about each of them: first the share about its length, then what is left.
    private static Vector3 Parts(Quaternion turn, Vector3[] axes)
    {
        var twist = TestPoses.About(turn, axes[0]);
        var swing = turn * Quaternion.Conjugate(Quaternion.CreateFromAxisAngle(axes[0], twist * (MathF.PI / 180f)));
        if (swing.W < 0f) swing = -swing;
        var way = new Vector3(swing.X, swing.Y, swing.Z);
        if (way.LengthSquared() > 1e-12f) way *= 2f * MathF.Atan2(way.Length(), swing.W) * (180f / MathF.PI) / way.Length();
        return new(twist, Vector3.Dot(way, axes[1]), Vector3.Dot(way, axes[2]));
    }

    private static Way[] Ways(Game game, Model model)
    {
        var (mesh, its) = (model.Skeleton, Skeleton.Of(game, model));
        var joints = Joints(model);
        var axes = joints.Select(j => Axes(model, j)).ToArray();
        string[] clips = [.. model.Played];
        var each = Together.Of(clips.Length, c =>
        {
            var far = new (Vector3 Min, Vector3 Max)[joints.Length];
            Take take;
            try { take = model.Take(clips[c]); }
            catch (ArtException) { return far; }        // `rig` tells of it
            var (pose, offsets) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount]);
            for (var f = 0; f < take.Clip.FrameCount; f += TestPoses.Step)
            {
                take.Sample(f / take.Clip.SampleRate, pose, offsets);
                for (var n = 0; n < joints.Length; n++)
                {
                    var parts = Parts(Quaternion.Conjugate(mesh.RestPose[joints[n]].Rotation) * pose[joints[n]].Rotation, axes[n]);
                    far[n] = (Vector3.Min(far[n].Min, parts), Vector3.Max(far[n].Max, parts));
                }
            }
            return far;
        });

        var ways = new List<Way>();
        foreach (var pair in Enumerable.Range(0, joints.Length).GroupBy(n => Plain(mesh.JointNames[joints[n]])))
            for (var a = 0; a < 3; a++)
            {
                var (min, max) = (0f, 0f);
                foreach (var far in each) foreach (var n in pair) (min, max) = (MathF.Min(min, far[n].Min[a]), MathF.Max(max, far[n].Max[a]));
                // Left and right mirror each other about two of the three.
                if (a != 1) (min, max) = (-MathF.Max(-min, max), MathF.Max(-min, max));
                // Its hinge goes no further than it can, wherever that is known.
                var limit = a == 1 && its.LimitOf(joints[pair.First()]) is { } known && known.Axis != Vector3.Zero ? known : null;
                foreach (var (gone, sign) in new[] { (min, -1f), (max, 1f) })
                {
                    var asked = Math.Clamp(gone * Beyond, -TurnMost, TurnMost);
                    if (a == 0) asked = sign * MathF.Max(MathF.Abs(asked), Turned);
                    if (limit != null) asked = Math.Clamp(asked, MathF.Min(limit.Min, gone), MathF.Max(limit.Max, gone));
                    if (MathF.Abs(asked) >= Moves) ways.Add(new(pair.Key, a, asked, MathF.Abs(gone)));
                }
            }
        return [.. ways];
    }

    // These ways on this mesh: the approved ones are bent as this one is.
    private static Take TakeOf(Game game, Model model, Way[] ways)
    {
        var mesh = model.Skeleton;
        var axes = Joints(model).ToDictionary(j => j, j => (Name: Plain(mesh.JointNames[j]), Axes: Axes(model, j), Side: BoneSides.Side(mesh.JointNames[j])));
        return TestPoses.Written(game, model, TestPoses.Text(mesh, ways.Length + 1, [.. ways.Select(w => w.Name).Prepend("at rest")], (i, j) =>
            i == 0 || !axes.TryGetValue(j, out var its) || its.Name != ways[i - 1].Joint ? Quaternion.Identity
            : Quaternion.CreateFromAxisAngle(its.Axes[ways[i - 1].Axis], ways[i - 1].Degrees * (ways[i - 1].Axis != 1 && its.Side < 0 ? -1f : 1f) * (MathF.PI / 180f))), Called);
    }

    // ---- what comes of it ----

    private readonly record struct Shown(string Joint, int Frame, float Left, float Torn);
    private sealed record Seen(Shown[] All);

    private static float ReachOf(Skin skin, int joint) => MathF.Min(Reach * MathF.Max(skin.Radius[joint], 0.02f * skin.Height), ReachMost * skin.Height);

    private static int[] Round(Skin skin, int joint) => Tried.Around(skin, skin.Heads[joint], ReachOf(skin, joint));

    // How much of the skin round a joint may be torn. theirs: the worst of the approved ones, below 0: none.
    private static float Most(float theirs) => theirs < 0f ? Alone : MathF.Max(theirs * Much, theirs + More);

    private static float PastOf(float left, float torn, bool thin, float theirs) => (thin ? Rings.LeftLeast / MathF.Max(left, 0.05f) : 0f) + torn / Most(theirs);

    // The same, or as a program before this one found it: the approved ones of every mesh are measured for each.
    private static Shown[] Measured(Game game, Model model, Way[] ways)
    {
        if (OnDisk.Folder == null) return Measured(model, ways, TakeOf(game, model, ways));
        var said = new KeyOf().Add(TakeKey.Of(model.Skeleton, model.Turns)).Add(string.Join('|', ways.Select(w => FormattableString.Invariant($"{w.Joint} {w.Axis} {w.Degrees:R}")))).Done;
        return KeptOf.Get(model, $"twists on disk {said}", () =>
        {
            var names = model.Skeleton.JointNames;
            if (OnDisk.Read("twists", said) is [var there])
                return new Seen([.. there.Value.Chunk(4).Select(n => new Shown(names[n[0]], n[1], BitConverter.Int32BitsToSingle(n[2]), BitConverter.Int32BitsToSingle(n[3])))]);
            var all = Measured(model, ways, TakeOf(game, model, ways));
            OnDisk.Write("twists", said, [new(said, [.. all.SelectMany(s => new[] { Array.IndexOf(names, s.Joint), s.Frame, BitConverter.SingleToInt32Bits(s.Left), BitConverter.SingleToInt32Bits(s.Torn) })])]);
            return new Seen(all);
        }).All;
    }

    // Every joint in its own poses.
    private static Shown[] Measured(Model model, Way[] ways, Take take) => KeptOf.Get(model, $"twists {TakeKey.Of(take)}", () =>
    {
        using var spent = Spent.On(Spent.Bent);
        var (skin, rings) = (Skin.Of(model.Skeleton), Rings.Of(model));
        var joints = Joints(model).GroupBy(j => Plain(model.Skeleton.JointNames[j])).ToDictionary(g => g.Key, g => g.Select(j => Round(skin, j) is var round ? (Joint: j, Round: round, Skin: MathF.Max(round.Sum(t => skin.Area(skin.Rest, t)), 1e-8f)) : default).ToArray());
        return new Seen([.. Together.Of(ways.Length, w =>
        {
            if (!joints.TryGetValue(ways[w].Joint, out var its)) return Array.Empty<Shown>();
            var frame = (w + 1) * TestPoses.Step;
            var there = its.SelectMany(i => i.Round).Distinct().ToArray();
            var posed = skin.At(take, frame, out var places, out var turned, there);
            var thin = rings.In(turned).ToArray();
            return its.Select(i => new Shown(model.Skeleton.JointNames[i.Joint], frame, thin.Where(t => t.Joint == i.Joint).Select(t => t.Left).DefaultIfEmpty(1f).Min(),
                Tried.Past(skin, posed, places, i.Round) / i.Skin)).ToArray();
        }).SelectMany(s => s)]);
    }).All;

    // The joints that fail, each in the pose where it is worst, the worst first. them: approved ones of its kind.
    public static List<Twist> Faults(Game game, Model model, IReadOnlyList<Model> them)
    {
        var (_, ways, take) = For(game, model);
        if (take == null) return [];
        using var spent = Spent.On(Spent.Twisted);
        var theirs = new Dictionary<(string, int), List<Shown>>();
        foreach (var other in them)
            if (other.Rigged && other.File != model.File)
                foreach (var s in Measured(game, other, ways))
                    if (theirs.TryGetValue((MeshWhole.LastOf(s.Joint), s.Frame), out var its)) its.Add(s); else theirs[(MeshWhole.LastOf(s.Joint), s.Frame)] = [s];
        var names = model.Skeleton.JointNames;
        var found = new List<Twist>();
        foreach (var s in Measured(game, model, ways))
        {
            var its = theirs.GetValueOrDefault((MeshWhole.LastOf(s.Joint), s.Frame));
            var (left, torn) = its == null ? (-1f, -1f) : (its.Min(i => i.Left), its.Max(i => i.Torn));
            var thin = s.Left < Rings.LeftLeast && (its == null || s.Left < left - Thinner);
            if (!thin && s.Torn <= Most(torn)) continue;
            var way = ways[s.Frame / TestPoses.Step - 1];
            found.Add(new(Array.IndexOf(names, s.Joint), s.Frame, way.Name, MathF.Abs(way.Degrees), way.Gone, s.Left, s.Torn, left, torn, PastOf(s.Left, s.Torn, thin, torn)));
        }
        return [.. found.GroupBy(t => t.Joint).Select(g => g.MaxBy(t => t.Past)!).OrderByDescending(t => t.Past)];
    }

    // What was not so before, or is worse by a third.
    public static List<Twist> New(Game game, Model after, List<Twist> now, Model before, IReadOnlyList<Model> them)
    {
        if (now.Count == 0 || !before.Rigged) return now;
        var was = Faults(game, before, them);
        return [.. now.Where(t => !was.Exists(b => before.Skeleton.JointNames[b.Joint] == after.Skeleton.JointNames[t.Joint] && t.Past < b.Past * 1.33f))];
    }

    // In words, and the step that leaves least of it, tried on copies; "": none does. twin: the other side too.
    public static (string Says, string Step, string Picture, Vector3 At) Describe(Studio studio, Model model, Twist t, bool twin, bool tried = true)
    {
        var (mesh, skin, name) = (model.Skeleton, Skin.Of(model.Skeleton), MeshWhole.LastOf(model.Skeleton.JointNames[t.Joint]));
        var words = new List<string>();
        if (t.Left < Rings.LeftLeast) words.Add(FormattableString.Invariant($"it is pinched to {t.Left * 100f:0} % of its width{(t.LeftTheirs >= 0f ? $", the approved ones to {t.LeftTheirs * 100f:0} % at worst" : "")}"));
        if (t.Torn > Most(t.TornTheirs)) words.Add(FormattableString.Invariant($"{t.Torn * 100f:0} % of the skin round it are stretched, squashed or wrung too far{(t.TornTheirs >= 0f ? $", {t.TornTheirs * 100f:0} % on the worst of the approved ones" : "")}"));
        var says = FormattableString.Invariant($"{name} in the twist test, `{t.Pose}` (its clips go {t.Gone:0} degrees; clip={Called} frame={t.Frame}): {string.Join("; ", words)}{(twin ? "; the other side too" : "")}");
        var (at, reach) = (skin.Heads[t.Joint], ReachOf(skin, t.Joint));
        return (says, tried ? Step() : "", FormattableString.Invariant($"look {model.Name} shots=\"{Called}:{t.Frame} front close={name}; {Called}:{t.Frame} left close={name}\""), at);

        string Step()
        {
            var above = skin.Names[skin.Told[mesh.Parents[t.Joint]]];
            var where = FormattableString.Invariant($"points near:{at.X:0.###},{at.Y:0.###},{at.Z:0.###}");
            var both = twin ? " both=on" : "";
            string[] calls = [.. new[] { 1f, 1.6f }.Select(wider => FormattableString.Invariant($"{where},{reach * wider:0.##} bone:{above},{name} fade={above},{name} over={MathF.Max(skin.Radius[t.Joint], 0.01f) * 2f * wider:0.##}{both}"))
                .Concat(new[] { 5, 15 }.Select(times => FormattableString.Invariant($"{where},{reach:0.##} smooth={times}{both}"))).Select(s => $"edit {model.Name} do=\"weights {s}\"")];
            var (best, least) = ("", t.Past * 0.6f);
            foreach (var call in calls)
            {
                if (Tried.Made(studio, model, call) is not { } made) continue;
                var left = After(studio.Game, model, made, t);
                if (left >= least || !Tried.Holds(studio, model, made, at, reach, Tried.Past(studio, model, at, reach))) continue;
                (best, least) = (call, left);
                if (left < 0.9f) break;                 // it is none any more
            }
            return best;
        }
    }

    // How much of a fault is left on a copy, in the pose it was told in, by the limits it was told by.
    private static float After(Game game, Model model, Model made, Twist t)
    {
        var (_, ways, _) = For(game, model);
        var name = model.Skeleton.JointNames[t.Joint];
        var its = Measured(made, ways, TakeOf(game, made, ways)).FirstOrDefault(s => s.Joint == name && s.Frame == t.Frame);
        return its.Joint == null ? float.MaxValue : PastOf(its.Left, its.Torn, its.Left < Rings.LeftLeast && (t.LeftTheirs < 0f || its.Left < t.LeftTheirs - Thinner), t.TornTheirs);
    }

    // ---- for `check` and `ready` ----

    public static List<(Twist Twist, bool Twin)> Found(Studio studio, Model model, Model? older)
    {
        var them = Holds.Beside(studio, model, []);
        var found = Faults(studio.Game, model, them);
        if (older != null) found = New(studio.Game, model, found, older, them);
        return [.. Holds.Paired(model, found, t => t.Joint)];
    }

    public static IEnumerable<ReadyRow> Rows(ReadyWork work)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        if (Of(studio.Game, model) == null) return [new ReadyRow { Id = "twist", State = ReadyState.Passed, Says = "no skin of it bends" }];
        var older = work.Than();
        List<ReadyRow> rows = [.. Found(studio, model, older).Select(f =>
        {
            var (says, step, picture, at) = Describe(studio, model, f.Twist, f.Twin);
            return new ReadyRow { Id = "twist." + MeshWhole.LastOf(model.Skeleton.JointNames[f.Twist.Joint]), Past = f.Twist.Past, Size = f.Twist.Past * 100f, Unit = " % of the limit", At = at, Says = says, Try = step, Picture = picture };
        })];
        if (rows.Count == 0) rows.Add(new ReadyRow { Id = "twist", State = ReadyState.Passed, Says = $"{Ways(studio, model)}, each a third further than its clips" });
        if (older == null) rows.Add(new ReadyRow { Id = "twist.look", State = ReadyState.Look, Says = "each joint near, turned about its length a third further than its clips do: does any cave in, pinch or shear?", Picture = Sheet(studio.Game, model), Turned = true });
        return rows;
    }

    private static string Ways(Studio studio, Model model) => Steps.Of(For(studio.Game, model).Ways.Select(w => w.Joint).Distinct().Count(), "joints");

    // All joints near in one picture, each turned about its length: of two sides the left one.
    private static string Sheet(Game game, Model model)
    {
        var ways = For(game, model).Ways;
        var skin = Skin.Of(model.Skeleton);
        // One of the trunk's is most of the body by its name, with all that is worn there: the skin round the joint.
        string Near(string joint) => Joints(model).Where(j => Plain(model.Skeleton.JointNames[j]) == joint).OrderByDescending(j => BoneSides.Side(model.Skeleton.JointNames[j])).First() is var j && BoneSides.Side(model.Skeleton.JointNames[j]) != 0 ? MeshWhole.LastOf(model.Skeleton.JointNames[j])
            : FormattableString.Invariant($"near:{skin.Heads[j].X:0.###},{skin.Heads[j].Y:0.###},{skin.Heads[j].Z:0.###},{Trunk * skin.Height:0.##}");
        var shots = Enumerable.Range(0, ways.Length).Where(i => ways[i].Axis == 0 && ways[i].Degrees > 0f)
            .Select(i => FormattableString.Invariant($"{Called}:{(i + 1) * TestPoses.Step} front34 close={Near(ways[i].Joint)}"));
        return $"look {model.Name} shots=\"{string.Join("; ", shots)}\"";
    }

    // The lines of `check`, "" where nothing fails. why: with the steps, tried on copies: that takes longer than all the rest of the test.
    public static string Lines(Studio studio, Model model, List<(Twist Twist, bool Twin)> found, int most, bool why, int number)
    {
        var text = new System.Text.StringBuilder();
        foreach (var (twist, twin) in found.Take(most))
        {
            var (says, step, picture, _) = Describe(studio, model, twist, twin, why);
            text.Append($"{++number}. {says}\n{(step.Length > 0 ? $"   to try: {step}\n" : "")}   picture: {picture}\n");
        }
        if (found.Count > most) text.Append($"and {found.Count - most} more joints that fail the twist test (all=true)\n");
        if (!why && found.Count > 0) text.Append($"   with a step that was tried: check {model.Name} why=true\n");
        return text.ToString();
    }
}
