//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A step that `rig` or `ready` prints is done on a copy first, and told only if it can be done and mends its place. Where the approved ones hold
//  that joint well, their weights are tried beside it, and the one that leaves least of the skin past a limit is told.
//
//  One that gives a joint its thickness back is no help if it opens instead: the skin round it in all test poses is measured before and after
//  (Past), and no other joint may lose its form by it.
//

using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Tried
{
    // Step: the call to print, "": none helps. Says: what came of it on the copy.
    public readonly record struct Outcome(string Step, string Says);

    private const float Slack = 1.15f, Much = 1.5f;     // so much more past the limits is as good; so much more is what a joint that opens has
    private const float Speck = 6e-4f, Open = 1.8e-3f;  // and at least that, of the height squared: 20 and 60 cm2 on a person
    private const int Poses = 8;                        // those that show most of the place as it is: the others are not looked at again
    private const float Mends = 0.6f;                   // of a place past the limits so much may stay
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
        var draft = studio.Drafts.Of(model.File);
        var work = Edit.On(studio, model.File, draft.Unsaved ?? File.ReadAllText(model.File), model, studio.Game.Root);
        var (done, why) = (new List<string>(), "");
        foreach (var step in steps)
            try { work.Do(step); done.Add(step); }
            catch (Exception e) when (e is ArtException or ArgumentException or InvalidOperationException) { why = Regex.Replace(e.Message.Split('\n')[0], "^`[^`]*`: ", ""); }
        // Those of several that reach nothing are no loss; the last one has to stand, the others only prepare it.
        if (done.Count == 0 || done[^1] != steps[^1]) return (null, call, why);
        try { work.Finish(); return (studio.Copy(model.File, work.Mesh.Write()), done.Count == steps.Length ? call : $"edit {model.Name} do=\"{string.Join("; ", done)}\"", ""); }
        catch (Exception e) when (e is ArtException or ArgumentException or InvalidOperationException) { return (null, call, e.Message.Split('\n')[0]); }
    }

    // null: it can't be done, or is none to try.
    public static Model? Made(Studio studio, Model model, string call) => Can(studio, model, call) ? On(studio, model, call).Made : null;

    private static string[] StepsOf(Studio studio, string call) =>
        new Args(new JsonObject { ["do"] = new JsonArray([.. Regex.Matches(call, " do=\"([^\"]*)\"").Select(m => (JsonNode?)m.Groups[1].Value)]) }, studio.Game.Root).Lines("do");

    // Only an edit of this mesh as it is now, and whole: one to fill in, `<file>`, is nobody's to try.
    private static bool Can(Studio studio, Model model, string call) =>
        call.StartsWith($"edit {model.Name} do=\"", StringComparison.Ordinal) && !call.Contains('<') && File.Exists(model.File) && ReferenceEquals(studio.Model(model.File, studio.Game.Root), model);

    // "": it can be done, or it is none to try; else why not. For every row that names a step.
    public static string Fails(Studio studio, Model model, string call) =>
        !Can(studio, model, call) ? "" : Once(model, "can " + call, () => On(studio, model, call) is { Made: null } failed ? failed.Why : "");

    // ---- which of them ----

    // calls: the tool's own first. mends: whether the fault is gone. past: how much of the skin there is past a limit, m2.
    private static Outcome Best(Studio studio, Model model, string[] calls, Func<Model, bool> mends, Func<Model, float> past, bool lessens = false)
    {
        if (calls.Length == 0 || !Can(studio, model, calls[0])) return new(calls.FirstOrDefault() ?? "", "");
        var (was, scale) = (past(model), SkinOf(model).Height);
        var most = lessens ? was * Mends : MathF.Max(was * Much, was + Open * scale * scale);
        var them = Art.Holds.Beside(studio, model, []);
        var tried = Together.Of<(string Call, float Past, string Why)>(calls.Length, i =>
        {
            var (made, call, why) = On(studio, model, calls[i]);
            if (made == null) return (Call: call, Past: float.MaxValue, Why: $"can't be done: {why}");
            var its = past(made);
            return (call, its, its > most ? FormattableString.Invariant($"{(lessens ? "leaves" : "opens it:")} {was * 1e4f:0} -> {its * 1e4f:0} cm2 past the limits") : "");
        });
        // The best first, its own where another is hardly better: what each does to the joints is asked only until one stands.
        var least = tried.Where(t => t.Why.Length == 0).Select(t => t.Past).DefaultIfEmpty(0f).Min();
        foreach (var i in Enumerable.Range(0, tried.Length).Where(i => tried[i].Why.Length == 0).OrderBy(i => i == 0 && tried[0].Past <= least * Slack ? 0f : tried[i].Past))
        {
            var made = On(studio, model, tried[i].Call).Made!;
            if (!mends(made)) tried[i].Why = "doesn't mend it";
            else if (Lost(studio, model, made, them) is { Length: > 0 } lost) tried[i].Why = $"makes {lost} worse";
            else return new(tried[i].Call, FormattableString.Invariant($"Tried on a copy: {was * 1e4f:0} -> {tried[i].Past * 1e4f:0} cm2 past the limits round it{(tried[i].Past > was * Slack ? ", which it opens a little more: look at it bent" : "")}"));
        }
        return new("", "Tried on a copy, and none told for that: " + string.Join("; ", tried.Select(t => $"`{Short(t.Call)}` {t.Why}").Distinct().Take(3)));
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
        frames ??= [.. Enumerable.Range(0, (int)MathF.Round(take.Last / TestPoses.Step) + 1).Select(p => p * TestPoses.Step)];
        return [.. Together.Of(frames.Length, p => (Area: Past(skin, take, frames[p], at, reach), Frame: frames[p])).OrderByDescending(p => p.Area)];
    }

    private static int[] Shown(Studio studio, Model model, Vector3 at, float reach) => [.. Worst(studio, model, at, reach).Take(Poses).Select(p => p.Frame)];

    private static float Past(Skin skin, Take take, float frame, Vector3 at, float reach)
    {
        var posed = skin.At(take, frame, out var places, out _);
        var sum = 0f;
        for (var t = 0; t < skin.Count; t++)
        {
            if (posed.Stretched[t] <= Skin.StretchMost && posed.Squashed[t] <= Breaks.SquashMost && posed.Twisted[t] <= Skin.TwistMost && posed.Odd[t] <= 1f) continue;
            var middle = (skin.Rest[skin.Corners[t * 3]] + skin.Rest[skin.Corners[t * 3 + 1]] + skin.Rest[skin.Corners[t * 3 + 2]]) / 3f;
            if (Vector3.Distance(middle, at) < reach) sum += skin.Area(places, t);
        }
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
    public static Outcome Joint(Studio studio, Model model, string step, Func<Model, bool> still, Vector3 at, bool twin) => Once(model, $"joint {step}", () =>
    {
        var reach = 0.1f * SkinOf(model).Height;
        var (both, frames) = (twin ? " both=on" : "", Shown(studio, model, at, reach));
        string[] calls = [step, .. Fades.Select(f => Over(step, f.Wider, f.Further, f.Centred)), .. Theirs(studio, model, at, reach, frames, both, " share=0.4" + both)];
        return Best(studio, model, [.. calls.Distinct()], m => !still(m), m => Past(studio, m, at, reach, frames));
    });

    // A place where the skin breaks in a pose. step: "" where nothing stands out in its weights.
    public static Outcome Break(Studio studio, Model model, string step, Take take, float frame, Vector3 at, float reach) => Once(model, FormattableString.Invariant($"break {step} {take.Reference.Path} {frame} {at}"), () =>
    {
        float There(Model m) => Past(SkinOf(m), take, frame, at, reach);
        var frames = Shown(studio, model, at, reach);
        var all = Past(studio, model, at, reach, frames);
        // Two points that lie nearly on each other and hang otherwise: one of them is enough, or the same weights.
        var evened = Regex.Match(step, "do=\"weld (vertices:[^ ]+|faces:[^ ]+) within=") is { Success: true } weld ? $"edit {model.Name} do=\"weights {weld.Groups[1].Value} smooth=3\"" : "";
        string[] calls = [.. new[] { step, evened }.Where(s => s.Length > 0), .. Theirs(studio, model, at, reach, frames, "", " share=0.4")];
        var scale = SkinOf(model).Height;
        return Best(studio, model, calls, m => Past(studio, m, at, reach, frames) <= MathF.Max(all * Slack, all + Speck * scale * scale), There, true) is var its && its.Step.Length == 0 && step.Length == 0 ? new("", "") : its;
    });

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
