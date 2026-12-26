//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `ready` asks of a clip as it plays on one mesh. `ready list=true` tells it without a run:
//
//      bones       every joint in every frame and between two: how far a body's goes, jumps, trembling, limbs wrung thin
//      through     limbs through him, his clothes, what he holds
//      ground      feet that slide, sink, stand on air, the whole body off its spot
//      weight      would he fall over, does he fall as things fall, is there a push before a leap and a give after it, do the hips go
//                  along with a thrown arm, is he as heavy as he is: advice
//      life        still, all at once, both arms alike, no wind-up, dead stops: advice
//      fit         the loop's seam, the length, the speed and the neighbours the game gives it, markers, a hand that has to be there
//      skin        where it breaks in this clip
//      light       a plane lit as one that the clip pulls apart, so that its light runs: advice, of meshes with island_normals
//      others      bodies that play it too and weigh otherwise; what each makes of it is asked there
//      take        the running game's: what the clip leaves to its code
//      look        what only eyes see, each with the call for its picture
//
//  What is measured surely is an open row, what a number only suspects is a row to look at, one for each part: a clip has a few
//  rows and not forty. On a body that takes the clip from its parent all is held against that mesh: told is what is so on this body and
//  not there; skin and light are the mesh's own report there, over all its clips, and life, others, look are not asked again (ReadyShared.cs). The measures are ClipFaults, ClipThrough, ClipFits and Rig; here is only how they are told.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class ClipReady
{
    private static readonly string[] Heavy = ["fall", "arc", "about", "over", "landing", "support", "thrust", "hips", "crouch", "statue", "beside"], Feet = ["slide", "sink", "air", "jerk", "spot"];
    public static bool OfWeight(string kind) => Heavy.Contains(kind);

    // A clip on a body, and what is wrong with it, each measured when it is asked for.
    private sealed class Judged(Studio studio, Model model, string clip, Args args)
    {
        public readonly Motion Motion = Motion.Of(studio, model, clip, args);
        private readonly Dictionary<string, object?> _known = [];
        private T Once<T>(string what, Func<T> find) => (T)(_known.TryGetValue(what, out var known) ? known : _known[what] = find())!;

        public List<ClipFault> Faults => Once(nameof(Faults), () => ClipFaults.Find(studio.Game, Motion));
        public Joints Bones => Once(nameof(Bones), () => ClipFaults.Bones(studio.Game, Motion));
        public List<ClipFault> Through => Once(nameof(Through), () => ClipThrough.Of(Motion.Model, [Motion])[Motion]);
        public List<Dull>? Dulls => Once(nameof(Dulls), () => ClipFaults.Dulls(studio.Game, Motion));
        public List<Misfit> Fits => Once(nameof(Fits), () => ClipFits.Of(studio, Motion, args));
        public string[] Skin => Once(nameof(Skin), () => Skeleton.Of(studio.Game, model).Stiff ? [] : Rig.In(studio, Motion.Model, Motion.Take, args));
        public List<Leak> Light => Once(nameof(Light), () => new LeakRows(Motion.Model, Cameras.For(Motion.Model, Cameras.Of(studio.Game, args))).InMotion(Motion).Where(l => l.Kind == LeakKind.Runs && l.Degrees >= RunsDegrees && l.Pixels >= RunsPixels).ToList());
    }

    // One run's clip, the one it was (since=), and what it is held against: that one, and the clip on the mesh whose it is.
    private sealed class Asked
    {
        public readonly Judged Now;
        public readonly Judged? Was, Owner;
        public readonly Judged[] Than;

        public Asked(ReadyWork work)
        {
            var (studio, model, clip, args) = (work.Studio, work.Subject.Model, work.Subject.Clip!, work.Args.Only("mesh"));
            Now = new Judged(studio, model, clip, args);
            if (work.Args.Text("since") is { Length: > 0 } since)
                try { Was = new Judged(studio, model, $"{clip}@{since}", args); }
                catch (ArtException) { }                // git didn't have it yet: it was made since
            if (work.Subject.Owner is { } owner) Owner = Owned(studio, owner, clip, args);
            Than = [.. new[] { Was, Owner }.OfType<Judged>()];
        }
    }

    // The owner's is asked again by each body that shares it: kept as long as its mesh, its clips and art.cfg are the same.
    private static readonly ConditionalWeakTable<Model, Dictionary<string, Judged>> _owned = [];

    private static Judged Owned(Studio studio, string owner, string clip, Args args)
    {
        var model = studio.Model(owner, studio.Game.Root);
        var known = _owned.GetOrCreateValue(model);
        var key = $"{clip} {ReadyMarks.OfFile(Path.Combine(studio.Game.Root, "art.cfg"))} {string.Join(' ', Ready.ClipFiles(studio, model, clip).Select(f => ReadyMarks.OfFile(studio.Drafts.Now(f))))}";
        return known.TryGetValue(key, out var its) ? its : known[key] = new Judged(studio, model, clip, args);
    }

    private const float Clear = 1.25f;                  // a body differs from another, or a clip from what it was, when it is so much worse

    private static readonly ConditionalWeakTable<ReadyWork, Asked> _asked = [];
    private static Asked Of(ReadyWork work) => _asked.GetValue(work, w => new Asked(w));

    private static IEnumerable<string> Files(ReadyWork work) => [.. Ready.FilesOf(work), "art.cfg#motion", "art.cfg#turns", "art.cfg#skeleton", "art.cfg#held", "art.cfg#recorded"];
    private static IEnumerable<string> Weighed(ReadyWork work) => [.. Files(work), "art.cfg#weight", "art.cfg#mass"];

    public static readonly ReadyPart[] Parts =
    [
        new("bones", Ready.Clip, "every joint in every frame and between two: how far it can go, jumps, trembling, limbs wrung thin", Files, Bones),
        new("through", Ready.Clip, "limbs through him, his clothes and what he holds", Files, Through, Rule: 4),
        new("ground", Ready.Clip, "feet that slide, sink or stand on air, a body off its spot", Files, Ground),
        new("weight", Ready.Clip, "whether he weighs anything: balance, falls, a push before a leap and a give after it, hips under a thrown arm (advice)", Weighed, Weight),
        new("life", Ready.Clip, "still, all at once, both arms alike, no wind-up, dead stops (advice)", Files, Life, Once: true),
        new("fit", Ready.Clip, "the loop's seam, markers, and what art.cfg [motion] says of it: length, speed, from, to, touch", w => [.. Files(w), .. Neighbours(w)], Fit),
        new("skin", Ready.Clip, "where the skin breaks in it", w => [.. Files(w), "art.cfg#camera"], Skin, Once: true),
        new("light", Ready.Clip, "planes meant to be one even tone whose light runs in it (island_normals; advice)", w => [.. Files(w), "art.cfg#camera"], Light, Once: true, Turned: true),
        new("others", Ready.Clip, "others who play it and weigh otherwise (art.cfg [mass]); what each makes of it is asked there: ready *:<clip>", w => [.. Files(w), "art.cfg#mass", "art.cfg#plays"], OnOthers, Rule: 2, Once: true),
        new("take", Ready.Clip, "what the clip leaves to the game's code: a take of the game (art.cfg [motion] take = moment:chase)", Files, Take, Rule: 3),
        new("look", Ready.Clip, "eyes: does one read it as small as the game shows it, does it tell what he does, does it feel heavy", Files, Looks, Once: true),
    ];

    // ---- what is measured ----

    private static IEnumerable<ReadyRow> Bones(ReadyWork work)
    {
        var asked = Of(work);
        var faults = New(asked, j => j.Faults).Where(f => f.Kind != "seam" && !Feet.Contains(f.Kind)).ToList();
        // What several clips have by their grip is the mesh's row.
        if (faults.Exists(f => f.Kind == "people.arm"))
            foreach (var grip in Grips.Of(work.Studio, asked.Now.Motion)) faults.RemoveAll(f => grip.Has(work.Subject.Clip!, f));
        foreach (var row in Told(work, asked.Now.Motion, faults)) yield return row;
        string[] unknown = [.. asked.Than.Aggregate(asked.Now.Bones.Unknown.AsEnumerable(), (left, t) => left.Except(t.Bones.Unknown))];
        var section = $"art.cfg [skeleton {work.Subject.Model.Name}*]";
        if (unknown.Length > 0) yield return new ReadyRow { Id = "bones.limits", State = ReadyState.Look, Says = $"not judged: no limits for {string.Join(", ", unknown.Take(6))}{More(unknown.Length - 6)}. Look at each where it is folded most; once for all clips: {section} limits = {unknown[0]} -10..60", Past = 1f, Size = unknown.Length, Unit = " joints", Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} view=right" };
        // One that is only a little past what is usual is what clips are made of.
        var strained = New(asked, j => j.Bones.Strained).Where(f => f.Weight >= 1.15f).ToList();
        if (strained.Count == 0) yield break;
        yield return Advice(work, asked.Now.Motion, "bones.strained", $"further than is usual, and no body's limit: {string.Join("; ", strained.Take(3).Select(f => $"{Plain(f.What)}, {ClipFaults.When(asked.Now.Motion, f)}"))}{More(strained.Count - 3)}", strained[0].Weight, "times what is usual", Mended(work, strained[0]), strained[0]);
    }

    private static IEnumerable<ReadyRow> Ground(ReadyWork work)
    {
        var asked = Of(work);
        foreach (var row in Told(work, asked.Now.Motion, New(asked, j => j.Faults).Where(f => Feet.Contains(f.Kind)))) yield return row;
        var motion = asked.Now.Motion;
        if (Rubbed(motion) is ({ } foot, var far, var from, var to) && far > 0.2f * motion.Height && !asked.Than.Any(t => Rubbed(t.Motion).Far / t.Motion.Height * Clear > far / motion.Height))
            yield return new ReadyRow
            {
                Id = "ground.drag", State = ReadyState.Look, Past = far / (0.2f * motion.Height), Size = far * 100f, Unit = " cm",
                Says = FormattableString.Invariant($"{ClipFaults.Of(foot)} goes {far * 100f:0} cm over the ground and never leaves it, {Frames(motion, from, to)}. People do that too: is it meant, or a step that lost its lift?"),
                Try = $"clip {work.Subject.Name} do=\"plant\"", Picture = $"look {work.Subject.Model.Name} shots=\"{work.Subject.Clip}:{asked.Now.Motion.Course.Call(from)} left; {work.Subject.Clip}:{asked.Now.Motion.Course.Call(to)} left\"",
            };
        if (motion.Feet.Length == 0 && !asked.Than.Any(t => t.Motion.Feet.Length == 0)) yield return new ReadyRow { Id = "ground.feet", State = ReadyState.Look, Says = Unfooted(work), Past = 1f, Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} film=true" };
    }

    // The furthest a foot goes while it touches, in a clip that stays where it is.
    private static (Motion.Foot? Foot, float Far, float From, float To) Rubbed(Motion motion)
    {
        var most = ((Motion.Foot?)null, Far: 0f, 0f, 0f);
        if (motion.Course.Loop || motion.Travels || motion.Belt.Length() > 0f) return most;
        foreach (var foot in motion.Feet)
            for (var f = 0; f < motion.Count; f++)
            {
                var from = f;
                while (f < motion.Count && foot.Low[f] < 0.02f * motion.Height) f++;
                if ((f - 1 - from) * motion.Step < 0.1f) continue;
                for (var g = from; g < f; g++)
                    if (Motion.Flat(foot.Middle[g] - foot.Middle[from]).Length() is var far && far > most.Far) most = (foot, far, from * motion.Step, g * motion.Step);
            }
        return most;
    }

    private static string Unfooted(ReadyWork work)
    {
        var its = Skeleton.Of(work.Studio.Game, work.Subject.Model);
        var guess = its.Feet.Length > 0 ? string.Join(", ", its.Feet.Select(f => work.Subject.Model.Skeleton.JointNames[f.Joint])) : "...";
        return $"not judged whether he slides, sinks or weighs anything: nothing of him is called a foot, a paw or a hoof. If he has feet: art.cfg [skeleton {work.Subject.Model.Name}*] feet = {guess}";
    }

    private static IEnumerable<ReadyRow> Through(ReadyWork work)
    {
        var asked = Of(work);
        var found = New(asked, j => j.Through);
        foreach (var row in Told(work, asked.Now.Motion, found.Where(f => !f.Advice).OrderByDescending(f => f.Weight))) yield return row;
        if (found.Where(f => f.Kind == "deep").OrderByDescending(f => f.Weight).ToArray() is { Length: > 0 } deep) yield return Deep(work, asked.Now.Motion, "through.deep", deep);
        if (found.Where(f => f.Advice && f.Kind != "deep").ToArray() is { Length: > 0 } crossed)
            yield return Advice(work, asked.Now.Motion, "through.held", $"{string.Join("; ", crossed.Take(3).Select(f => $"{f.What}, {ClipFaults.When(asked.Now.Motion, f)}"))}{More(crossed.Length - 3)}", 1f + crossed.Sum(f => f.To - f.From), "", "", crossed[0]);
        foreach (var row in Held(work)) yield return row;
    }

    private static ReadyRow Deep(ReadyWork work, Motion motion, string id, ClipFault[] deep) =>
        Advice(work, motion, id, $"{string.Join("; ", deep.Take(3).Select(f => $"{f.What}, {ClipFaults.When(motion, f)}"))}{More(deep.Length - 3)}: does one see it?", deep[0].Weight, "times 3 % of his height", "", deep[0]);

    // What the game's code puts in his hand is in no file: [motion] holds = ball 0.22, the bone it hangs on and how wide it is, in metres.
    private static IEnumerable<ReadyRow> Held(ReadyWork work)
    {
        var (asked, model) = (Of(work), work.Subject.Model);
        if (ClipFaults.Said(work.Studio.Game, asked.Now.Motion, "holds") is not { Length: > 0 } said) yield break;
        var words = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 2 || !Text.Number(words[1], out var wide) || !(wide > 0f)) throw new ArtException($"art.cfg [motion] holds = {said}: a bone and how wide the thing is in metres, ball 0.22");
        var its = InHim(asked.Now.Motion, words[0], wide * 0.5f);
        if (its.Deep < 0.25f * wide || asked.Than.Any(t => Holds(t.Motion, words[0]) >= 0 && InHim(t.Motion, words[0], wide * 0.5f).Deep * Clear > its.Deep)) yield break;
        yield return new ReadyRow
        {
            Id = "through.holds", State = ReadyState.Look, Past = its.Deep / (0.25f * wide), Size = its.Deep * 100f, Unit = " cm",
            Says = FormattableString.Invariant($"what he holds at {words[0]}, {wide * 100f:0} cm wide, goes {its.Deep * 100f:0} cm into {its.Where}, frame {asked.Now.Motion.Course.Call(its.At)}"),
            Picture = $"look {model.Name} shots=\"{work.Subject.Clip}:{asked.Now.Motion.Course.Call(its.At)} left34; {work.Subject.Clip}:{asked.Now.Motion.Course.Call(its.At)} right34\"",
        };
    }

    private static int Holds(Motion motion, string bone) => Array.FindIndex(motion.Take.Mesh.JointNames, n => MeshWhole.Fits(n, bone) || MeshWhole.Fits(MeshWhole.LastOf(n), bone));

    // How deep a ball about a bone is in his skin, but for the hands and the arm that holds it.
    private static (float Deep, string Where, float At) InHim(Motion motion, string bone, float radius)
    {
        var mesh = motion.Take.Mesh;
        var on = Holds(motion, bone);
        if (on < 0) throw new ArtException($"art.cfg [motion] holds: `{motion.Model.Name}` has no bone `{bone}`");
        var hand = new bool[mesh.JointCount];
        for (var j = 0; j < hand.Length; j++) hand[j] = j == on || mesh.Parents[j] is >= 0 and var up && hand[up] || ClipNames.Canonical(mesh.JointNames[j]) is "lefthand" or "righthand";
        // Nor the forearm over the hand it is in; both, of a bone that hangs on neither hand.
        var held = on;
        while (held >= 0 && ClipNames.Canonical(mesh.JointNames[held]) is not ("lefthand" or "righthand")) held = mesh.Parents[held];
        for (var j = 0; j < hand.Length; j++) if (ClipNames.Canonical(mesh.JointNames[j]) is "lefthand" or "righthand" && (held < 0 || held == j) && mesh.Parents[j] >= 0) hand[mesh.Parents[j]] = true;
        int Lead(in SkinnedVertex3D v) { var most = 0; for (var k = 1; k < 4; k++) if (v.Weights[k] > v.Weights[most]) most = k; return v.GetJoint(most); }
        var found = new (float Deep, int Joint)[motion.Count];
        Parallel.For(0, motion.Count, f =>
        {
            var (at, skin) = (motion.At[f][on], motion.SkinAt(f));
            Vector3 Place(uint i) { ref readonly var v = ref mesh.Vertices[i]; return SkinnedMesh.SkinPosition(v.Position, v.Joint0, v.Joint1, v.Joint2, v.Joint3, v.Weights, skin); }
            for (var t = 0; t + 2 < mesh.Indices.Length; t += 3)
            {
                var joint = Lead(mesh.Vertices[mesh.Indices[t]]);
                if (hand[joint] || mesh.JointNames[joint].Contains('/')) continue;
                var (a, b, c) = (Place(mesh.Indices[t]), Place(mesh.Indices[t + 1]), Place(mesh.Indices[t + 2]));
                if (radius - Vector3.Distance(at, Choice.OnTriangle(at, a, b, c)) is var deep && deep > found[f].Deep) found[f] = (deep, joint);
            }
        });
        var worst = Enumerable.Range(0, motion.Count).MaxBy(f => found[f].Deep);
        return (found[worst].Deep, found[worst].Deep > 0f ? MeshWhole.LastOf(mesh.JointNames[found[worst].Joint]) : "", worst * motion.Step);
    }

    private static IEnumerable<ReadyRow> Weight(ReadyWork work) => Advised(work, "weight", Heavy.Contains, "as advice");
    private static IEnumerable<ReadyRow> Life(ReadyWork work) => Advised(work, "life", k => !Heavy.Contains(k), "as advice");

    private static IEnumerable<ReadyRow> Advised(ReadyWork work, string id, Func<string, bool> its, string called)
    {
        var (asked, game) = (Of(work), work.Studio.Game);
        if (asked.Now.Dulls is not { } all || id == "life" && !ClipFaults.IsPerson(asked.Now.Motion))
        {
            if (asked.Owner is { Dulls: null }) yield break;
            yield return new ReadyRow { Id = id + ".skeleton", State = ReadyState.Look, Says = $"not judged {(id == "life" ? "whether he moves lifelessly" : "whether he weighs anything")}: the measure is a person's{(id == "life" ? "" : " or of what has feet")}", Past = 1f, Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} film=true" };
            yield break;
        }
        var meant = ClipFaults.Meant(game, asked.Now.Motion);
        var told = all.Where(d => d.Told && its(d.Kind) && !meant.Contains(d.Kind) && !asked.Than.Any(t => d.As(t.Dulls ?? []))).OrderByDescending(d => d.Off).ToArray();
        if (told.Length == 0) yield break;
        // One suspicion alone, just past its limit, is none: 2 of 161 recorded clips have more than that of the one sort, 7 of the other.
        // But where he stands is plain to see.
        if (told.Length == 1 && told[0].Off < 1.5f && told[0].Kind != "beside")
        {
            yield return new ReadyRow { Id = id, State = ReadyState.Passed, Says = $"but for a little {told[0].Kind}: {told[0].Figure}" };
            yield break;
        }
        var (clip, worst) = (work.Subject.Name, told[0]);
        yield return new ReadyRow
        {
            Id = id, State = ReadyState.Look, Past = worst.Off, Size = told.Sum(d => d.Off), Unit = " past its limits, together",
            Says = $"{called}: {string.Join("; ", told.Take(3).Select(d => $"{d.What} ({Frames(asked.Now.Motion, d.From, d.To)}; {d.People})"))}{(told.Length > 3 ? $"; and {string.Join(", ", told.Skip(3).Select(d => d.Kind))} (check {clip})" : "")}",
            Try = told.Select(d => d.Mend).FirstOrDefault(m => m.Length > 0) is { } mend ? $"clip {clip} do=\"{mend}\"" : "",
            Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} film=true",
        };
    }

    private static IEnumerable<ReadyRow> Fit(ReadyWork work)
    {
        var asked = Of(work);
        foreach (var row in Told(work, asked.Now.Motion, New(asked, j => j.Faults).Where(f => f.Kind == "seam"))) yield return row;
        foreach (var off in asked.Now.Fits.Where(o => !asked.Than.Any(t => t.Fits.Exists(w => w.Kind == o.Kind && o.Off <= w.Off * Clear))))
            yield return new ReadyRow
            {
                Id = "fit." + off.Kind, State = off.Sure ? ReadyState.Open : ReadyState.Look, Says = off.What, Past = off.Off, Size = off.Off, Unit = " times what is allowed", Try = off.Try,
                Picture = $"look {work.Subject.Model.Name} shots=\"{work.Subject.Clip}:{asked.Now.Motion.Course.Call(off.At)} left\"",
            };
    }

    private static IEnumerable<string> Neighbours(ReadyWork work)
    {
        var motion = Of(work).Now.Motion;
        foreach (var way in new[] { "from", "to" })
            foreach (var one in (ClipFaults.Said(work.Studio.Game, motion, way) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                foreach (var file in Ready.ClipFiles(work.Studio, work.Subject.Model, one.Split(' ')[0])) yield return file;
    }

    private static IEnumerable<ReadyRow> Skin(ReadyWork work)
    {
        var asked = Of(work);
        static string Place(string said) => said.Split(" in ")[0].Split(' ')[0];
        string[] places = [.. asked.Now.Skin.Where(p => !asked.Than.Any(t => t.Skin.Any(w => Place(w) == Place(p))))];
        var (mesh, clip) = (work.Subject.Model.Name, work.Subject.Clip);
        if (places.Length > 0)
            yield return new ReadyRow { Id = "skin", State = ReadyState.Look, Says = $"the skin breaks, by the clip or by the rig: {string.Join("; ", places.Take(3))}{More(places.Length - 3)}", Past = 1f + places.Length * 0.1f, Size = places.Length, Unit = " places", Picture = $"rig {mesh} clip={clip} all=true" };
    }

    // At a joint light always runs a little: told is what is seen, and at rest it is `ready <mesh>` that asks.
    public const float RunsDegrees = 75f, RunsPixels = 60f;

    private static IEnumerable<ReadyRow> Light(ReadyWork work)
    {
        var asked = Of(work);
        var runs = asked.Now.Light.Where(l => !asked.Than.Any(t => t.Light.Exists(o => o.Key == l.Key && l.Degrees < o.Degrees + 10f && l.Area < o.Area * 1.5f))).ToList();
        if (runs.Count == 0) yield break;
        var (mesh, clip, worst) = (work.Subject.Model.Name, work.Subject.Clip, runs[0]);
        yield return new ReadyRow
        {
            Id = "light", State = ReadyState.Look, Past = worst.Degrees / RunsDegrees, Size = runs.Sum(l => l.Degrees / RunsDegrees), Unit = " times what is told, together",
            Says = $"planes that are one tone at rest run in it: {string.Join("; ", runs.Take(3).Select(l => FormattableString.Invariant($"{LeakRows.PlaneOf(l)} up to {l.Degrees:0} degrees, {l.Pixels:0} px, frame {l.Frame:0}")))}{More(runs.Count - 3)}. By the weights there, no edge helps",
            Try = $"check {mesh} clip={clip}", Picture = FormattableString.Invariant($"look {mesh} shots=\"{clip}:{worst.Frame:0} front34\" leaks=true"),
        };
    }

    // ---- the others who play it ----

    private static IEnumerable<(string Name, string File)> Others(ReadyWork work)
    {
        var (game, mine) = (work.Studio.Game, work.Subject.Model);
        if (mine.Listed(work.Subject.Clip!) is not { } its) yield break;
        var path = Path.GetFullPath(mine.Source.ClipPath(its));
        var meshes = game.ByName(MeshFile.Extension);
        var plays = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // What names the clip's file, or stands on a mesh that does: the others need not be read.
        bool May(string file)
        {
            if (plays.TryGetValue(file, out var known)) return known;
            plays[file] = false;
            var (parent, clips) = Named(file);
            return plays[file] = clips.Contains(Path.GetFileNameWithoutExtension(path)) || parent.Length > 0 && May(MeshFile.ResolvePath(file, parent));
        }
        foreach (var (name, file) in meshes.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            if (Path.GetFullPath(file).Equals(Path.GetFullPath(mine.File), StringComparison.OrdinalIgnoreCase) || !May(file)) continue;
            MeshFile mesh;
            try { mesh = MeshFile.Resolve(MeshFile.Load(file)); }
            catch (Exception e) when (e is KdlException or InvalidDataException or IOException) { continue; }
            if (mesh.Bones.Count > 0 && mesh.Clips.Find(c => Path.GetFullPath(mesh.ClipPath(c)).Equals(path, StringComparison.OrdinalIgnoreCase)) is { } listed && Plays.Has(game, name, mesh, listed)) yield return (name, file);
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Mark, string Parent, HashSet<string> Clips)> _named = new(StringComparer.OrdinalIgnoreCase);

    // Its parent and the files of its own clips, out of what stands before its vertices.
    private static (string Parent, HashSet<string> Clips) Named(string file)
    {
        var mark = MeshConvert.FileMark.Of(file);
        if (_named.TryGetValue(file, out var known) && known.Mark == mark) return (known.Parent, known.Clips);
        var (parent, clips) = ("", new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        if (File.Exists(file))
            foreach (var line in File.ReadLines(file).TakeWhile(l => !l.StartsWith("vertices", StringComparison.Ordinal)))
                if (Regex.Match(line, @"^\s*parent\s+""?([^""\s]+)") is { Success: true } up) parent = up.Groups[1].Value;
                else if (Regex.Match(line, @"^\s*clip\s.*?""?([^""\s]+)\.anim") is { Success: true } its) clips.Add(Path.GetFileNameWithoutExtension(its.Groups[1].Value));
        _named[file] = (mark, parent, clips);
        return (parent, clips);
    }

    // One look for all of them; what the clip does on each is that body's own `ready`.
    private static IEnumerable<ReadyRow> OnOthers(ReadyWork work)
    {
        var (motion, game, clip, me) = (Of(work).Now.Motion, work.Studio.Game, work.Subject.Clip!, work.Subject.Model.Name);
        var (all, mass) = (Others(work).ToArray(), BodyMiddle.MassOf(game, me));
        string[] unlike = [.. all.Select(o => (o.Name, Mass: BodyMiddle.MassOf(game, o.Name))).Where(o => o.Mass > mass * 1.3f || o.Mass < mass / 1.3f).Select(o => FormattableString.Invariant($"{o.Name} {o.Mass:0.##}"))];
        if (unlike.Length > 0 && !motion.Calm && !motion.Still)
        {
            var name = unlike[0].Split(' ')[0];
            if (ClipFaults.MassIsTheGames(game, motion, out var section))
            {
                yield return new ReadyRow { Id = "others.mass", State = ReadyState.Passed, Says = $"the game itself gives it the weight of {string.Join(", ", unlike)}: art.cfg [{section}] mass = game" };
                yield break;
            }
            yield return new ReadyRow { Id = "others.mass", State = ReadyState.Look, Says = FormattableString.Invariant($"the same motion on bodies that weigh otherwise ({me} {mass:0.##}): {string.Join(", ", unlike)} (art.cfg [mass]). A heavy one sinks deeper and takes longer over it"), Past = 1f, Size = unlike.Length, Unit = " bodies", Try = $"clip {name}:{clip} from={clip} do=weight", Picture = $"look {me} {name} clip={clip} film=true" };
        }
        else yield return new ReadyRow { Id = "others", State = ReadyState.Passed, Says = all.Length == 0 ? "nobody else plays it" : $"what each who plays it makes of it is asked there: ready *:{clip}" };
    }

    // ---- the running game ----

    private static IEnumerable<ReadyRow> Take(ReadyWork work)
    {
        var (motion, game, mesh) = (Of(work).Now.Motion, work.Studio.Game, work.Subject.Model);
        // What is said of them all is seen on the mesh whose clip it is.
        if (Of(work).Owner is { } owner && ClipFaults.Said(game, motion, "take") == ClipFaults.Said(game, owner.Motion, "take")) yield break;
        if (ClipFaults.Said(game, motion, "take") is { Length: > 0 } moment)
        {
            var take = Motion.Of(work.Studio, mesh, moment, work.Args.Only("mesh"));
            var through = ClipThrough.Of(mesh, [take], Cameras.For(mesh, Cameras.Of(game, work.Args)))[take];
            foreach (var row in Told(work, take, ClipFaults.Find(game, take).Concat(through.Where(f => !f.Advice)), "take.", moment)) yield return row;
            if (through.Where(f => f.Kind == "deep").OrderByDescending(f => f.Weight).ToArray() is { Length: > 0 } deep) yield return Deep(work, take, "take.deep", deep);
            yield break;
        }
        var left = new List<string>();
        if (ClipFaults.FeetAreTheGames(game, motion)) left.Add("the feet on the ground");
        if (ClipFaults.Said(game, motion, "apart") != null) left.Add("the blend from pose to pose");
        ClipFaults.Dulls(game, motion, out var sky);
        if (sky != null) left.Add("how he goes up and down");
        if (ClipFaults.ArmsOnly(motion)) left.Add("the legs and the hips, which are quite still in it");
        if (left.Count > 0)
            yield return new ReadyRow { Id = "take", State = ReadyState.Look, Says = $"the clip leaves to the game's code: {string.Join(", ", left)}. Only a take of the game shows it (once and for all: art.cfg [motion {work.Subject.Name}] take = moment:<where he plays it>)", Past = 0.5f, Try = $"check {mesh.Name}:moment:<where he plays it>", Picture = $"look {mesh.Name} clip=moment:<where he plays it>" };
    }

    // ---- eyes ----

    private const int Moments = 6;                      // of a picture for all three looks

    private static IEnumerable<ReadyRow> Looks(ReadyWork work)
    {
        var (motion, mesh, clip) = (Of(work).Now.Motion, work.Subject.Model.Name, work.Subject.Clip);
        if (motion.Still) yield break;
        if (Of(work).Was != null)
        {
            var then = work.Args.Text("since");
            yield return new ReadyRow { Id = "look.changed", State = ReadyState.Look, Says = $"beside the one of {then}, at full speed and slow: is it better, and has nothing been lost that was good?", Picture = $"compare {mesh} clip={clip} with={then} film=true", Past = 0.4f };
            yield break;
        }
        var far = Far(work.Studio.Game);
        string At(float share) => motion.Course.Call(MathF.Round(share * (motion.Count - 1)) * motion.Step);
        // The three by one picture as well: the same moments, evenly in time, from ahead, from his side and small.
        string All(string from) => $"{clip}:{string.Join(',', Enumerable.Range(0, Moments).Select(i => At((i + 0.5f) / Moments)).Distinct())} {from}";
        ReadyRow Look(string id, string says, string picture, float past, string from) => new() { Id = id, State = ReadyState.Look, Says = says, Picture = picture, Past = past, Shots = All(from) };
        yield return Look("look.tells", "from ahead: does one see in a second what he does, and what he feels? Say it before you read the clip's name; then where his weight is, what leads, what comes last", $"look {mesh} clip={clip} view=front", 0.4f, "front");
        yield return Look("look.heavy", "from his side, as a film at full speed and at a quarter: does he weigh something? He pushes before he goes, sinks where he lands, the heavy parts come later than the light, and nothing stops dead", $"look {mesh} clip={clip} view=left film=true", 0.3f, "left");
        yield return Look("look.small", FormattableString.Invariant($"as small as the game shows it, {far:0} m off: is the outline a different one in each picture, and does an arm get lost before the body?"),
            $"look {mesh} shots=\"{string.Join("; ", new[] { 0.15f, 0.4f, 0.65f, 0.9f }.Select(s => FormattableString.Invariant($"{clip}:{At(s)} front34 {far:0}m")))}\"", 0.2f, FormattableString.Invariant($"front34 {far:0}m"));
    }

    // Where the game's camera stands, the first of art.cfg [camera] with a distance.
    private static float Far(Game game)
    {
        foreach (var key in game.Art.GetKeys("camera"))
            if (Regex.Match(game.Art.GetString("camera", key, ""), @"distance\s+([\d.]+)(?:\.\.([\d.]+))?") is { Success: true } m && Text.Number(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value, out var far) && far > 0f) return far;
        return 12f;
    }

    // ---- how it is told ----

    private static List<ClipFault> New(Asked asked, Func<Judged, List<ClipFault>> of) => of(asked.Now) is { Count: > 0 } now ? asked.Than.Aggregate(now, (left, t) => New(left, of(t))) : [];

    private static List<ClipFault> New(List<ClipFault> now, List<ClipFault> then) => [.. now.Where(f => !then.Exists(w => ClipFaults.Same(f, w)))];

    // An open row for each kind of fault, the worst of it first. What is accepted of it is all of it together, so that one more opens it again.
    private static IEnumerable<ReadyRow> Told(ReadyWork work, Motion motion, IEnumerable<ClipFault> found, string before = "", string? played = null)
    {
        foreach (var kind in found.GroupBy(f => f.Kind))
        {
            var its = kind.OrderByDescending(f => f.Weight).ToArray();
            yield return new ReadyRow
            {
                Id = before + kind.Key, Says = string.Join("; ", its.Take(3).Select(f => $"{Plain(f.What)}, {ClipFaults.When(motion, f)}")) + More(its.Length - 3), Past = its[0].Weight, Size = its.Sum(f => f.Weight), Unit = " times its limit",
                Try = before.Length > 0 ? "" : Mended(work, its[0]), Picture = Shot(work, motion, its[0], played),
            };
        }
    }

    private static ReadyRow Advice(ReadyWork work, Motion motion, string id, string says, float past, string unit, string mend, ClipFault worst) =>
        new() { Id = id, State = ReadyState.Look, Says = says, Past = past, Size = past, Unit = unit.Length > 0 ? " " + unit : "", Try = mend, Picture = Shot(work, motion, worst, null) };

    // The step stands in the sentence of `check`; here it has a line of its own.
    private static readonly Regex Mends = new(@" \(mended by `([^`]*)`\)");
    private static string Plain(string what) => Mends.Replace(what, "");
    private static string Mended(ReadyWork work, ClipFault fault) => Step(fault) is { Length: > 0 } step ? $"clip {work.Subject.Name} do=\"{step}\"" : "";

    private static string Step(ClipFault fault)
    {
        if (Mends.Match(fault.What) is { Success: true } said) return said.Groups[1].Value;
        return fault.Kind switch
        {
            "slide" or "sink" or "air" => "plant",
            "seam" => "loop",
            "pop" or "shake" => $"smooth {fault.Joint}",
            "thin" when fault.Joint.Contains("arm", StringComparison.OrdinalIgnoreCase) || fault.Joint.Contains("leg", StringComparison.OrdinalIgnoreCase) =>
                $"untwist {(fault.Joint.Contains("arm", StringComparison.OrdinalIgnoreCase) ? "arm" : "leg")}_{(fault.Joint.Contains("left", StringComparison.OrdinalIgnoreCase) ? "l" : "r")}",
            _ => "",
        };
    }

    // When it is worst, from its own side and from ahead; what comes in time before and after.
    private static string Shot(ReadyWork work, Motion motion, ClipFault fault, string? played)
    {
        var side = fault.What.Contains("left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
        var name = played ?? work.Subject.Clip;
        string At(float time) => motion.Course.Call(time);
        string[] shots = fault.Kind is "slide" or "pop" or "jerk" or "shake" ? [$"{At(fault.From)} {side}", $"{At(fault.To)} {side}"] : fault.Kind == "seam" ? [$"0 {side}", $"{At(fault.To)} {side}"]
            : fault.Beside.Length > 0 ? [$"{At(fault.Most ?? fault.From)} {side}"]
            : [$"{At(fault.Most ?? (fault.From + fault.To) * 0.5f)} {side}", $"{At(fault.Most ?? (fault.From + fault.To) * 0.5f)} front"];
        return $"look {work.Subject.Model.Name} shots=\"{string.Join("; ", shots.Select(s => $"{name}:{s}").Concat(fault.Beside.Length > 0 ? [$"{fault.Beside} {side}"] : []))}\"";
    }

    private static string Frames(Motion motion, float from, float to) => motion.Course.Call(from) == motion.Course.Call(to) ? $"frame {motion.Course.Call(from)}" : $"frames {motion.Course.Call(from)} to {motion.Course.Call(to)}";
    private static string More(int left) => left > 0 ? $"; and {left} more" : "";
}
