//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A step that `rig` or `ready` prints is done on a copy first, and told only if it can be done and mends its place. Where the approved ones hold
//  that joint well, their weights are tried beside it, and the one that leaves least of the skin past a limit is told.
//
//  One that gives a joint its thickness back is no help if it opens instead: the skin round it in all test poses is measured before and after
//  (Past), and no other joint may lose its form by it. Nor may it bring a hole or an inner layer (Brings), and one that was done here and taken
//  back (Draft.WasUndone) is not offered again.
//

using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Tried
{
    // Step: the call to print, "": none helps. Says: what came of it on the copy.
    public readonly record struct Outcome(string Step, string Says);

    private const float Slack = 1.15f, Much = 1.5f;     // so much more past the limits is as good; so much more is what a joint that opens has
    private const float Speck = 6e-4f, Open = 1.8e-3f;  // and at least that, of the height squared: 20 and 60 cm2 on a person
    private const int Poses = 8;                        // those that show most of the place as it is: the others are not looked at again
    private const int Bent = 2;                         // ... and in so many of them, and the one of the fault, what is worn there is looked at
    private const float Mends = 0.6f;                   // of a place past the limits so much may stay
    private const int AtOnce = 3;                       // candidates for one place
    private const int Shares = 4;                       // approved ones whose weights are tried, those that hold the place best
    private static readonly (float Wider, float Further, bool Centred)[] Fades = [(1.4f, 1f, false), (2f, 1f, false), (3f, 1.35f, false), (2f, 1f, true), (2f, 1.35f, true), (3f, 1.35f, true), (3f, 1.75f, true)];
    private const float Like = 0.035f;                  // of the height: further off lies another cut of cloth, which hangs otherwise and tears

    private static readonly ConditionalWeakTable<Model, ConcurrentDictionary<string, Lazy<object>>> Known = [];
    private static T Once<T>(Model model, string key, Func<T> make) where T : notnull => (T)Known.GetOrCreateValue(model).GetOrAdd(key, _ => new Lazy<object>(() => make())).Value;

    private static Skin SkinOf(Model model) => Once(model, "skin", () => Skin.Of(model.Skeleton));

    // ---- on a copy ----

    // The mesh after a printed call, `edit zebra do=".."`, and the call without those of its steps that find nothing. null: it can't be done, and why.
    private static (Model? Made, string Call, string Why) On(Studio studio, Model model, string call)
    {
        var steps = StepsOf(studio, call);
        if (studio.Drafts.Of(model.File).WasUndone(steps, model.Source)) return (null, call, Undone);
        using var spent = Spent.On(Spent.Tried);
        var own = Once(model, "own", () => MeshFile.Parse(studio.Drafts.Of(model.File).Unsaved ?? File.ReadAllText(model.File), model.File));
        var work = Edit.On(studio, model.File, own, model, studio.Game.Root);
        var (done, why) = (new List<string>(), "");
        foreach (var step in steps)
            try { work.Do(step); done.Add(step); }
            catch (Exception e) when (e is ArtException or ArgumentException or InvalidOperationException) { why = Regex.Replace(e.Message.Split('\n')[0], "^`[^`]*`: ", ""); }
        // Those of several that reach nothing are no loss; the last one has to stand, the others only prepare it.
        if (done.Count == 0 || done[^1] != steps[^1]) return (null, call, why);
        try
        {
            work.Finish();
            var made = studio.Copy(model.File, work.Mesh.Write());
            made.Trial = true;
            Reworked.Told(model, made);
            if (work.Tears) Torn.AddOrUpdate(made, Undone);
            return (made, done.Count == steps.Length ? call : $"edit {model.Name} do=\"{string.Join("; ", done)}\"", "");
        }
        catch (Exception e) when (e is ArtException or ArgumentException or InvalidOperationException) { return (null, call, e.Message.Split('\n')[0]); }
    }

    // Copies whose step took neighbours apart: such a step may mend what it was tried for, and the skin tears beside it in another clip.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Model, string> Torn = [];
    public static bool Tears(Model made) => Torn.TryGetValue(made, out _);

    // null: it can't be done, or is none to try.
    public static Model? Made(Studio studio, Model model, string call) => Can(studio, model, call) ? On(studio, model, call).Made : null;

    public const string Undone = "was done here and taken back";

    private static string[] StepsOf(Studio studio, string call) =>
        new Args(new JsonObject { ["do"] = new JsonArray([.. Regex.Matches(call, " do=\"([^\"]*)\"").Select(m => (JsonNode?)m.Groups[1].Value)]) }, studio.Game.Root).Lines("do");

    // Only an edit of this mesh as it is now, and whole: one to fill in, `<file>`, is nobody's to try.
    private static bool Can(Studio studio, Model model, string call) =>
        call.StartsWith($"edit {model.Name} do=\"", StringComparison.Ordinal) && !call.Contains('<') && File.Exists(model.File) && studio.Model(model.File, studio.Game.Root) is var now && (ReferenceEquals(now, model) || Is(now, model));

    // The same mesh, read anew: right after one of its clips was written none is kept.
    private static bool Is(Model now, Model model) => now.JudgedFile == model.JudgedFile && now.Rigged == model.Rigged && now.Drawn == model.Drawn;

    // "": it can be done, or it is none to try; else why not. For every row that names a step.
    public static string Fails(Studio studio, Model model, string call) =>
        !Can(studio, model, call) ? "" : Once(model, $"can {call} {studio.Drafts.Of(model.File).UndoneKey}", () => On(studio, model, call) is { Made: null } failed ? failed.Why : "");

    // What a printed step breaks elsewhere, in words (Brings). "": nothing, or it is none to try.
    public static string Brought(Studio studio, Model model, string call) => !Can(studio, model, call) ? "" : Once(model, "brings " + call, () => On(studio, model, call).Made is { } made ? Brings.Of(studio, model, made) : "");

    // ---- what stays known ----

    private static readonly string[] Limbs = ["leftforearm", "rightforearm", "leftleg", "rightleg"];     // the hinges: a limb is what is above one and all below it

    private sealed record Answered(Outcome Its);

    [GeneratedRegex(@"\b(faces|vertices):([\d,-]+)")]
    private static partial Regex Numbers();

    [GeneratedRegex(@"near:(-?[\d.]+),(-?[\d.]+),(-?[\d.]+),([\d.]+)")]
    private static partial Regex Near();

    // What came of it is the same until an edit reaches the place. Its key: the skin as far as a step goes there and on the other side, with what lies
    // round the joints it can reach; the whole of a limb that begins there, for a corner or an arm that draws goes by that; and the approved ones.
    // Where faces or points are named by number, theirs there go into it too. A step that names some that lie elsewhere, or no place, goes by the
    // whole mesh, and so does one on a body that is no person.
    internal static T Stays<T>(Studio studio, Model model, string what, string step, Vector3 at, UInt128 take, Func<T> make, Func<T, long> bytes, bool numbered = false) where T : class
    {
        var made = false;
        var its = Kept.Get("tried", There(studio, model, what, step, at, take, numbered), () => { made = true; return make(); }, bytes);
        if (!made) Spent.On(Spent.Stood).Dispose();
        return its;
    }

    private static Outcome Stays(Studio studio, Model model, string what, string step, Vector3 at, UInt128 take, Func<Outcome> make) =>
        Stays(studio, model, what, step, at, take, () => new Answered(make()), a => 2L * (a.Its.Says.Length + a.Its.Step.Length)).Its;

    // numbered: what is asked counts faces and names their colours, whatever the step says.
    public static UInt128 There(Studio studio, Model model, string what, string step, Vector3 at, UInt128 take, bool numbered = false)
    {
        var (mesh, skin) = (model.Skeleton, SkinOf(model));
        var spots = Near().Matches(step).Select(m => m.Groups.Values.Skip(1).Select(g => float.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToArray();
        var far = spots.Select(n => Vector3.Distance(new(n[0], n[1], n[2]), at) + n[3] * Fades.Max(f => f.Further)).Append(0.18f * skin.Height).Max();
        bool Within(Vector3 p, float reach) => Vector3.Distance(p, at) < reach || Vector3.Distance(p, at with { X = -at.X }) < reach;
        void Hung(int place, Action<int> on) { ref readonly var v = ref mesh.Vertices[skin.First[place]]; for (var k = 0; k < 4; k++) if (v.Weights[k] > 0f) on(v.GetJoint(k)); }
        var (moved, bones) = (new bool[mesh.JointCount], new bool[mesh.JointCount]);
        for (var i = 0; i < skin.Rest.Length; i++) if (Within(skin.Rest[i], far)) Hung(i, j => moved[j] = true);
        for (var j = 0; j < bones.Length; j++)
            if (Limbs.Contains(skin.Canonical[j]) && Corner.Limb(skin, j) is var limb && limb.Where((its, k) => its && moved[k]).Any())
                for (var k = 0; k < bones.Length; k++) bones[k] |= limb[k];
        var named = Numbers().Matches(step);
        numbered |= named.Count > 0;
        var whole = !Skeleton.Of(studio.Game, model).Person || step.Length > 0 && StepsOf(studio, step).Any(s => !Near().IsMatch(s) && !Numbers().IsMatch(s));
        var number = new int[skin.Rest.Length];
        var key = new KeyOf().Add(what).Add(step).Add(model.Name).Add(at.X).Add(at.Y).Add(at.Z).Add(skin.Height).Add(skin.Size).Add(Model.Front).Add(take).Add(studio.Drafts.Of(model.File).UndoneKey);
        key.Add(string.Join('\n', mesh.JointNames)).Add(mesh.Parents).Add(mesh.InverseBindMatrices).Add(TestPoses.Of(studio.Game, model) is { } tests ? TakeKey.Of(tests) : 0);
        foreach (var other in Art.Holds.Beside(studio, model, [])) key.Add(string.Join('\n', other.Files.Select(f => $"{f} {MeshConvert.FileMark.Of(f)}"))).Add(studio.Drafts.Stamp([.. other.Files]));
        if (numbered && !whole) whole = !Numbered(key, model.Source, named, p => Within(p, far + 0.2f * skin.Height));
        if (whole) key.Add(model.Source.Write());
        var all = new List<float>();
        var count = 0;
        for (var i = 0; i < number.Length; i++)
        {
            var held = Within(skin.Rest[i], far + 0.2f * skin.Height);
            if (!held) Hung(i, j => held |= bones[j]);
            if (!held) continue;
            number[i] = ++count;
            ref readonly var v = ref mesh.Vertices[skin.First[i]];
            all.AddRange([skin.Rest[i].X, skin.Rest[i].Y, skin.Rest[i].Z]);
            for (var k = 0; k < 4; k++) all.AddRange([v.Weights[k], v.Weights[k] > 0f ? v.GetJoint(k) : 0]);
        }
        key.Add(all.ToArray()).Add([.. Enumerable.Range(0, skin.Count).Where(t => number[skin.Corners[t * 3]] > 0 && number[skin.Corners[t * 3 + 1]] > 0 && number[skin.Corners[t * 3 + 2]] > 0).SelectMany(t => new[] { number[skin.Corners[t * 3]], number[skin.Corners[t * 3 + 1]], number[skin.Corners[t * 3 + 2]] })]);
        return key.Done;
    }

    // The faces that have a corner there, by their numbers and their corners', with their colours. False: one that is named has none there.
    private static bool Numbered(KeyOf key, MeshFile mesh, MatchCollection named, Func<Vector3, bool> there)
    {
        var (near, held, all, colours) = (mesh.Vertices.Select(there).ToArray(), new HashSet<int>(), new List<int>(), new StringBuilder());
        var f = 0;
        foreach (var face in mesh.Faces)
        {
            if (Array.Exists(face.Vertices, v => near[v]))
            {
                held.Add(f);
                all.Add(f);
                all.Add(face.Vertices.Length);
                all.AddRange(face.Vertices);
                colours.Append(face.Gradient).Append(' ').Append(face.Plane).Append(' ').Append(face.Tone.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                foreach (var tone in face.CornerTones ?? []) colours.Append(' ').Append(tone.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                colours.Append('\n');
            }
            f++;
        }
        key.Add(all.ToArray()).Add(colours.ToString());
        foreach (Match m in named)
            foreach (var part in m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var ends = part.Split('-');
                if (ends.Length > 2 || !int.TryParse(ends[0], out var from) || !int.TryParse(ends[^1], out var to) || to < from) return false;
                for (var n = from; n <= to; n++) if (m.Groups[1].Value == "faces" ? !held.Contains(n) : n >= near.Length || !near[n]) return false;
            }
        return true;
    }

    // ---- which of them ----

    // calls: the tool's own first, each made only when those before it don't do. mends: whether the fault is gone. past: how much of the skin there
    // is past a limit, m2. The first that mends it and leaves no more of that is told; else of those that open it a little the one that does least.
    private static Outcome Best(Studio studio, Model model, IEnumerable<string> calls, Func<Model, bool> mends, Func<Model, float> past, bool lessens = false, (string, float)[]? poses = null)
    {
        var (was, scale, them, whys) = (new Lazy<float>(() => past(model)), SkinOf(model).Height, new Lazy<Model[]>(() => Art.Holds.Beside(studio, model, [])), new List<string>());
        var dearer = new List<(string Call, float Past, Model Made)>();
        foreach (var (one, can, made, call, why, its) in Ahead())
        {
            if (!can) return new(one, "");
            var most = lessens ? was.Value * Mends : MathF.Max(was.Value * Much, was.Value + Open * scale * scale);
            if (made == null) { No(call, why == Undone ? why : $"can't be done: {why}"); continue; }
            if (its > most) No(call, FormattableString.Invariant($"{(lessens ? "leaves" : "opens it:")} {was.Value * 1e4f:0} -> {its * 1e4f:0} cm2 past the limits"));
            else if (!lessens && its > was.Value * Slack) dearer.Add((call, its, made));
            else if (Stands(call, made)) return Told(call, its);
        }
        foreach (var (call, its, made) in dearer.OrderBy(d => d.Past)) if (Stands(call, made)) return Told(call, its);
        return whys.Count == 0 ? new("", "") : new("", "Tried on a copy, and none told for that: " + string.Join("; ", whys.Distinct().Take(3)));

        // The first by itself, for it often stands; then a few at a time, of which some may have been made for nothing. They are judged in their order.
        IEnumerable<(string One, bool Can, Model? Made, string Call, string Why, float Past)> Ahead()
        {
            var most = 1;
            foreach (var first in new[] { calls.Take(1), calls.Skip(1) })
            {
                foreach (var some in first.Chunk(most))
                    foreach (var its in Together.Of(some.Length, i =>
                    {
                        if (!Can(studio, model, some[i])) return (some[i], false, (Model?)null, "", "", 0f);
                        var (made, call, why) = On(studio, model, some[i]);
                        return (some[i], true, made, call, why, made == null ? 0f : past(made));
                    })) yield return its;
                most = AtOnce;
            }
        }

        void No(string call, string why) => whys.Add($"`{Short(call)}` {why}");
        bool Stands(string call, Model made)
        {
            if (!mends(made)) No(call, "doesn't mend it");
            else if (Lost(studio, model, made, them.Value) is { Length: > 0 } lost) No(call, $"makes {lost} worse");
            else if (Brings.Of(studio, model, made, also: poses) is { Length: > 0 } brought) No(call, $"mends it, but then there is, newly: {brought}");
            else return true;
            return false;
        }
        Outcome Told(string call, float its) => new(call, FormattableString.Invariant($"Tried on a copy: {was.Value * 1e4f:0} -> {its * 1e4f:0} cm2 past the limits round it{(its > was.Value * Slack ? ", which it opens a little more: look at it bent" : "")}"));
    }

    private static string Short(string call) => Regex.Match(call, "(fade|from|to|without|smooth|mirror|weld|share|like)=[^ \";]+( share=[^ \";]+)?") is { Success: true } said ? said.Value : call.Length > 60 ? call[..60] + ".." : call;

    // Neither opened round a place, nor a joint worse.
    public static bool Holds(Studio studio, Model before, Model after, Vector3 at, float reach, float was) =>
        Past(studio, after, at, reach) <= MathF.Max(was * Slack, was + Speck * SkinOf(before).Height * SkinOf(before).Height) && Lost(studio, before, after, Art.Holds.Beside(studio, before, [])).Length == 0;

    // The joints that lose their form by it.
    private static string Lost(Studio studio, Model before, Model after, Model[] them)
    {
        var game = studio.Game;
        var names = after.Skeleton.JointNames;
        return string.Join(", ", Art.Holds.New(after, Art.Holds.Of(game, after, them), before, Art.Holds.Of(game, before, them)).Select(h => h.Joint)
            .Concat(Corner.New(after, Corner.Of(game, after, them), before, Corner.Of(game, before, them)).Select(c => c.Joint))
            .Concat(Drag.New(after, Drag.Of(game, after), before, Drag.Of(game, before)).Select(d => d.Joint)).Distinct().Take(3).Select(j => MeshWhole.LastOf(names[j])));
    }

    // The weights of the approved ones round a place, first those that have least of it past a limit.
    private static IEnumerable<string> Theirs(Studio studio, Model model, Vector3 at, float reach, int[] frames, params string[] more)
    {
        var skin = SkinOf(model);
        var its = skin.Rest.Where(p => Vector3.Distance(p, at) < reach).ToArray();
        its = [.. its.Where((_, i) => i % Math.Max(1, its.Length / 100) == 0)];
        if (its.Length == 0) yield break;
        var them = Art.Holds.Beside(studio, model, []).Where(o => o.File != model.File).ToArray();
        var best = Together.Of(them.Length, i =>
        {
            var there = them[i].Skeleton.Vertices.Select(v => v.Position).Where(p => Vector3.Distance(p, at) < reach * 2f).ToArray();
            var far = there.Length == 0 ? float.MaxValue : its.Average(p => MathF.Sqrt(there.Min(q => Vector3.DistanceSquared(q, p))));
            return (them[i].Name, Past: far > Like * skin.Height ? float.MaxValue : Once(them[i], FormattableString.Invariant($"past {at.X:0.00} {at.Y:0.00} {at.Z:0.00} {string.Join(' ', frames)}"), () => Past(studio, them[i], at, reach, frames)));
        }).Where(o => o.Past < float.MaxValue).OrderBy(o => o.Past).Take(Shares).ToArray();
        foreach (var share in more) foreach (var (name, _) in best) yield return FormattableString.Invariant($"edit {model.Name} do=\"weights points near:{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{reach:0.##} from={name}{share}\"");
    }

    // ---- how much is past a limit ----

    // Round a place at rest, in the test pose that shows most of it: m2.
    public static float Past(Studio studio, Model model, Vector3 at, float reach, int[]? frames = null) => Worst(studio, model, at, reach, frames) is { Length: > 0 } worst ? worst[0].Area : 0f;

    // The poses, the one that shows most first. frames: only these.
    private static (float Area, int Frame)[] Worst(Studio studio, Model model, Vector3 at, float reach, int[]? frames = null)
    {
        if (TestPoses.Of(studio.Game, model) is not { } take) return [];
        var skin = SkinOf(model);
        var there = Around(skin, at, reach);
        frames ??= [.. Enumerable.Range(0, (int)MathF.Round(take.Last / TestPoses.Step) + 1).Select(p => p * TestPoses.Step)];
        return [.. Together.Of(frames.Length, p => (Area: Past(skin, take, frames[p], there), Frame: frames[p])).OrderByDescending(p => p.Area)];
    }

    private static int[] Shown(Studio studio, Model model, Vector3 at, float reach) => [.. Worst(studio, model, at, reach).Take(Poses).Select(p => p.Frame)];

    public static int[] Around(Skin skin, Vector3 at, float reach) =>
        [.. Enumerable.Range(0, skin.Count).Where(t => Vector3.Distance((skin.Rest[skin.Corners[t * 3]] + skin.Rest[skin.Corners[t * 3 + 1]] + skin.Rest[skin.Corners[t * 3 + 2]]) / 3f, at) < reach)];

    private static float Past(Skin skin, Take take, float frame, int[] there)
    {
        var posed = skin.At(take, frame, out var places, out _, there);
        return Past(skin, posed, places, there);
    }

    // The same of a pose somebody has already.
    public static float Past(Skin skin, Skin.Posed posed, Vector3[] places, int[] there)
    {
        var sum = 0f;
        foreach (var t in there)
            if (posed.Stretched[t] > Skin.StretchMost || posed.Squashed[t] > Breaks.SquashMost || posed.Twisted[t] > Skin.TwistMost || posed.Odd[t] > 1f) sum += skin.Area(places, t);
        return sum;
    }

    // ---- what `rig` and `ready` ask ----

    // The same step with its shares going over further along the limb, and over more of it: less of a corner, and the skin less drawn. What
    // lies outside of its reach hangs as it did, so a short one leaves a jump there. Centred on the joint, as sound weights are, one half of it lies
    // on either bone. The step itself where it says no width.
    private static string Over(string step, float wider, float further, bool centred)
    {
        static string By(Match m, float factor) => FormattableString.Invariant($"{m.Groups[1].Value}{float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * factor:0.###}");
        return step.Contains(" over=", StringComparison.Ordinal) ? Regex.Replace(Regex.Replace(step, "( over=)([0-9.]+)", m => By(m, wider) + (centred && !step.Contains("centre=", StringComparison.Ordinal) ? " centre=on" : "")), "(near:[-0-9.]+,[-0-9.]+,[-0-9.]+,)([0-9.]+)", m => By(m, further)) : step;
    }

    // A joint that lost its form. still: whether a mesh has the fault yet.
    public static Outcome Joint(Studio studio, Model model, string step, Func<Model, bool> still, Vector3 at, bool twin, float frame = 0f) => Once(model, $"joint {step}", () => Stays(studio, model, $"joint {twin} {frame}", step, at, 0, () =>
    {
        var reach = 0.1f * SkinOf(model).Height;
        var (both, frames) = (twin ? " both=on" : "", Shown(studio, model, at, reach));
        var calls = Fades.Select(f => Over(step, f.Wider, f.Further, f.Centred)).Prepend(step).Concat(Theirs(studio, model, at, reach, frames, both, " share=0.4" + both));
        // The cloth and the lining over it bend in the pose the joint is mended in as well, and there a step opens them.
        return Best(studio, model, calls.Distinct(), m => !still(m), m => Past(studio, m, at, reach, frames), poses: TestPoses.Of(studio.Game, model) == null ? null : [.. frames.Take(Bent).Append((int)frame).Distinct().Select(f => (TestPoses.Called, (float)f))]);
    }));

    private const string OwnHand = "It lies on a finger: no step, for weights that are smoothed or taken from others make webs there. A hand taken over whole keeps its own";
    private static bool OnFinger(Model model, Vector3 at)
    {
        var mesh = model.Source;
        if (mesh.Vertices.Count == 0 || !mesh.Bones.Exists(b => Blame.IsFinger(b.Name))) return false;
        var nearest = Enumerable.Range(0, mesh.Vertices.Count).MinBy(v => Vector3.DistanceSquared(mesh.Vertices[v], at));
        return (mesh.WeightsOf(nearest) ?? []).Where(w => Blame.IsFinger(w.Bone)).Sum(w => w.Weight) > 0.25f;
    }

    // A place where the skin breaks in a pose. step: "" where nothing stands out in its weights.
    public static Outcome Break(Studio studio, Model model, string step, Take take, float frame, Vector3 at, float reach) => Once(model, FormattableString.Invariant($"break {step} {take.Reference.Path} {frame} {at}"), () => OnFinger(model, at) ? new("", OwnHand) : Stays(studio, model, FormattableString.Invariant($"break {frame} {reach}"), step, at, TakeKey.Of(take), () =>
    {
        float There(Model m) => Past(SkinOf(m), take, frame, Around(SkinOf(m), at, reach));
        var frames = Shown(studio, model, at, reach);
        var all = Past(studio, model, at, reach, frames);
        // Two points that lie nearly on each other and hang otherwise: one of them is enough, or the same weights.
        var evened = Regex.Match(step, "do=\"weld (vertices:[^ ]+|faces:[^ ]+) within=") is { Success: true } weld ? $"edit {model.Name} do=\"weights {weld.Groups[1].Value} smooth=3\"" : "";
        var calls = new[] { step, evened }.Where(s => s.Length > 0).Concat(Theirs(studio, model, at, reach, frames, "", " share=0.4"));
        var scale = SkinOf(model).Height;
        return Best(studio, model, calls, m => Past(studio, m, at, reach, frames) <= MathF.Max(all * Slack, all + Speck * scale * scale), There, true) is var its && its.Step.Length == 0 && step.Length == 0 ? new("", "") : its;
    }));

    // After an edit: a joint that has its thickness again and is open instead, in words. "": it isn't.
    public static string Opened(Studio studio, Model before, Model after, int joint)
    {
        var skin = SkinOf(after);
        var (at, reach) = (skin.Heads[joint], 0.1f * skin.Height);
        if (Worst(studio, after, at, reach) is not { Length: > 0 } worst) return "";
        var (was, now) = (Past(studio, before, at, reach), worst[0]);
        return now.Area < was * Much || now.Area - was < Open * skin.Height * skin.Height ? ""
            : FormattableString.Invariant($"{MeshWhole.LastOf(after.Skeleton.JointNames[joint])} keeps its thickness now and is worse all the same, for it opens: {was * 1e4f:0} -> {now.Area * 1e4f:0} cm2 past the limits round it, most in `{TestPoses.Name(studio.Game, after, now.Frame)}`: undo it; `rig {after.Name}` names what was tried and holds");
    }
}
