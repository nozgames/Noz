//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `ready` asks of a clip as it plays on one mesh. `ready list=true` tells it without a run:
//
//      bones       every joint in every frame and between two: how far a body's goes, jumps, trembling, limbs wrung thin
//      through     limbs through him, his clothes, what he holds
//      ground      feet that slide, sink, stand on air
//      weight      would he fall over, does he fall as things fall, is there a push before a leap and a give after it, do the hips go
//                  along with a thrown arm, is he as heavy as he is: advice
//      life        still, all at once, both arms alike, no wind-up, dead stops: advice
//      fit         the loop's seam, the length, the speed and the neighbours the game gives it, markers, a hand that has to be there
//      skin        where it breaks in this clip
//      light       a plane lit as one that the clip pulls apart, so that its light runs: advice, of meshes with island_normals
//      others      the same on every other body that plays it
//      take        the running game's: what the clip leaves to its code
//      look        what only eyes see, each with the call for its picture
//
//  What is measured surely is an open row, what a number only suspects is a row to look at, one for each part: a clip has a few
//  rows and not forty. The measures are ClipFaults, ClipThrough, ClipFits and Rig; here is only how they are told.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class ClipReady
{
    private static readonly string[] Heavy = ["fall", "arc", "about", "over", "landing", "support", "thrust", "hips", "crouch", "statue", "beside"], Feet = ["slide", "sink", "air", "jerk"];

    // One run's clip, and the one it was, with what is wrong with either.
    private sealed class Asked(ReadyWork work)
    {
        public readonly Motion Now = Motion.Of(work.Studio, work.Subject.Model, work.Subject.Clip!, work.Args.Only("mesh"));
        public readonly Motion? Was = Before(work);
        private List<ClipFault>? _faults, _were;
        public List<ClipFault> Faults => _faults ??= ClipFaults.Find(work.Studio.Game, Now);
        public List<ClipFault> Were => _were ??= Was == null ? [] : ClipFaults.Find(work.Studio.Game, Was);

        // One that git didn't have yet was made since.
        private static Motion? Before(ReadyWork work)
        {
            if (work.Args.Text("since") is not { Length: > 0 } since) return null;
            try { return Motion.Of(work.Studio, work.Subject.Model, $"{work.Subject.Clip}@{since}", work.Args.Only("mesh")); }
            catch (ArtException) { return null; }
        }
    }

    private static readonly ConditionalWeakTable<ReadyWork, Asked> _asked = [];
    private static Asked Of(ReadyWork work) => _asked.GetValue(work, w => new Asked(w));

    private static IEnumerable<string> Files(ReadyWork work) => [.. Ready.FilesOf(work), "art.cfg#motion", "art.cfg#skeleton"];
    private static IEnumerable<string> Weighed(ReadyWork work) => [.. Files(work), "art.cfg#weight", "art.cfg#mass"];

    public static readonly ReadyPart[] Parts =
    [
        new("bones", Ready.Clip, "every joint in every frame and between two: how far it can go, jumps, trembling, limbs wrung thin", Files, Bones),
        new("through", Ready.Clip, "limbs through him, his clothes and what he holds", Files, Through),
        new("ground", Ready.Clip, "feet that slide, sink or stand on air", Files, Ground),
        new("weight", Ready.Clip, "whether he weighs anything: balance, falls, a push before a leap and a give after it, hips under a thrown arm (advice)", Weighed, Weight),
        new("life", Ready.Clip, "still, all at once, both arms alike, no wind-up, dead stops (advice)", Files, Life),
        new("fit", Ready.Clip, "the loop's seam, markers, and what art.cfg [motion] says of it: length, speed, from, to, touch", w => [.. Files(w), .. Neighbours(w)], Fit),
        new("skin", Ready.Clip, "where the skin breaks in it", w => [.. Files(w), "art.cfg#camera"], Skin),
        new("light", Ready.Clip, "planes meant to be one even tone whose light runs in it (island_normals; advice)", w => [.. Files(w), "art.cfg#camera"], Light),
        new("others", Ready.Clip, "bones, ground and touch on every other body that plays it", w => [.. Weighed(w), "art.cfg#plays", .. Others(w).Select(o => o.File)], OnOthers),
        new("take", Ready.Clip, "what the clip leaves to the game's code: a take of the game (art.cfg [motion] take = moment:chase)", Files, Take),
        new("look", Ready.Clip, "eyes: does one read it as small as the game shows it, does it tell what he does, does it feel heavy", Files, Looks),
    ];

    // ---- what is measured ----

    private static IEnumerable<ReadyRow> Bones(ReadyWork work)
    {
        var asked = Of(work);
        foreach (var row in Told(work, asked.Now, New(asked.Faults, asked.Were).Where(f => f.Kind != "seam" && !Feet.Contains(f.Kind)))) yield return row;
        var joints = ClipFaults.Bones(work.Studio.Game, asked.Now);
        var section = $"art.cfg [skeleton {work.Subject.Model.Name}*]";
        if (joints.Unknown.Length > 0) yield return new ReadyRow { Id = "bones.limits", State = ReadyState.Look, Says = $"not judged: no limits for {string.Join(", ", joints.Unknown.Take(6))}{More(joints.Unknown.Length - 6)}. Look at each where it is folded most; once for all clips: {section} limits = {joints.Unknown[0]} -10..60", Past = 1f, Size = joints.Unknown.Length, Unit = " joints", Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} view=right" };
        // One that is only a little past what is usual is what clips are made of.
        var strained = New(joints.Strained, asked.Was == null ? [] : ClipFaults.Bones(work.Studio.Game, asked.Was).Strained).Where(f => f.Weight >= 1.15f).ToList();
        if (strained.Count == 0) yield break;
        yield return Advice(work, asked.Now, "bones.strained", $"further than is usual, and no body's limit: {string.Join("; ", strained.Take(3).Select(f => $"{Plain(f.What)}, {ClipFaults.When(asked.Now, f)}"))}{More(strained.Count - 3)}", strained[0].Weight, "times what is usual", Mended(work, strained[0]), strained[0]);
    }

    private static IEnumerable<ReadyRow> Ground(ReadyWork work)
    {
        var asked = Of(work);
        foreach (var row in Told(work, asked.Now, New(asked.Faults, asked.Were).Where(f => Feet.Contains(f.Kind)))) yield return row;
        if (Rubbed(asked.Now) is ({ } foot, var far, var from, var to) && far > 0.2f * asked.Now.Height && !(asked.Was is { } was && Rubbed(was).Far * 1.1f > far))
            yield return new ReadyRow
            {
                Id = "ground.drag", State = ReadyState.Look, Past = far / (0.2f * asked.Now.Height), Size = far * 100f, Unit = " cm",
                Says = FormattableString.Invariant($"{ClipFaults.Of(foot)} goes {far * 100f:0} cm over the ground and never leaves it, {Frames(asked.Now, from, to)}. People do that too: is it meant, or a step that lost its lift?"),
                Try = $"clip {work.Subject.Name} do=\"plant\"", Picture = $"look {work.Subject.Model.Name} shots=\"{work.Subject.Clip}:{asked.Now.Course.Call(from)} left; {work.Subject.Clip}:{asked.Now.Course.Call(to)} left\"",
            };
        if (asked.Now.Feet.Length == 0) yield return new ReadyRow { Id = "ground.feet", State = ReadyState.Look, Says = Unfooted(work), Past = 1f, Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} film=true" };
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
        var found = ClipThrough.Of(work.Subject.Model, [asked.Now])[asked.Now];
        if (found.Count > 0 && asked.Was is { } was) found = New(found, ClipThrough.Of(work.Subject.Model, [was])[was]);
        foreach (var row in Told(work, asked.Now, found.Where(f => !f.Advice).OrderByDescending(f => f.Weight))) yield return row;
        if (found.Where(f => f.Advice).ToArray() is { Length: > 0 } crossed)
            yield return Advice(work, asked.Now, "through.held", $"{string.Join("; ", crossed.Take(3).Select(f => $"{f.What}, {ClipFaults.When(asked.Now, f)}"))}{More(crossed.Length - 3)}", 1f + crossed.Sum(f => f.To - f.From), "", "", crossed[0]);
        foreach (var row in Held(work)) yield return row;
    }

    // What the game's code puts in his hand is in no file: [motion] holds = ball 0.22, the bone it hangs on and how wide it is, in metres.
    private static IEnumerable<ReadyRow> Held(ReadyWork work)
    {
        var (asked, model) = (Of(work), work.Subject.Model);
        if (ClipFaults.Said(work.Studio.Game, asked.Now, "holds") is not { Length: > 0 } said) yield break;
        var words = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 2 || !Text.Number(words[1], out var wide) || !(wide > 0f)) throw new ArtException($"art.cfg [motion] holds = {said}: a bone and how wide the thing is in metres, ball 0.22");
        var its = InHim(asked.Now, words[0], wide * 0.5f);
        if (its.Deep < 0.25f * wide || asked.Was is { } was && InHim(was, words[0], wide * 0.5f).Deep * 1.1f > its.Deep) yield break;
        yield return new ReadyRow
        {
            Id = "through.holds", State = ReadyState.Look, Past = its.Deep / (0.25f * wide), Size = its.Deep * 100f, Unit = " cm",
            Says = FormattableString.Invariant($"what he holds at {words[0]}, {wide * 100f:0} cm wide, goes {its.Deep * 100f:0} cm into {its.Where}, frame {asked.Now.Course.Call(its.At)}"),
            Picture = $"look {model.Name} shots=\"{work.Subject.Clip}:{asked.Now.Course.Call(its.At)} left34; {work.Subject.Clip}:{asked.Now.Course.Call(its.At)} right34\"",
        };
    }

    // How deep a ball about a bone is in his skin, but for the hands and the arm that holds it.
    private static (float Deep, string Where, float At) InHim(Motion motion, string bone, float radius)
    {
        var mesh = motion.Take.Mesh;
        var on = Array.FindIndex(mesh.JointNames, n => MeshWhole.Fits(n, bone) || MeshWhole.Fits(MeshWhole.LastOf(n), bone));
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
        if (ClipFaults.Dulls(game, asked.Now) is not { } all || id == "life" && !ClipFaults.IsPerson(asked.Now))
        {
            yield return new ReadyRow { Id = id + ".skeleton", State = ReadyState.Look, Says = $"not judged {(id == "life" ? "whether he moves lifelessly" : "whether he weighs anything")}: the measure is a person's{(id == "life" ? "" : " or of what has feet")}", Past = 1f, Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} film=true" };
            yield break;
        }
        var meant = ClipFaults.Meant(game, asked.Now);
        var were = asked.Was == null ? [] : ClipFaults.Dulls(game, asked.Was) ?? [];
        var told = all.Where(d => d.Told && its(d.Kind) && !meant.Contains(d.Kind) && !(asked.Was != null && d.As(were))).OrderByDescending(d => d.Off).ToArray();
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
            Says = $"{called}: {string.Join("; ", told.Take(3).Select(d => $"{d.What} ({Frames(asked.Now, d.From, d.To)}; {d.People})"))}{(told.Length > 3 ? $"; and {string.Join(", ", told.Skip(3).Select(d => d.Kind))} (check {clip})" : "")}",
            Try = told.Select(d => d.Mend).FirstOrDefault(m => m.Length > 0) is { } mend ? $"clip {clip} do=\"{mend}\"" : "",
            Picture = $"look {work.Subject.Model.Name} clip={work.Subject.Clip} film=true",
        };
    }

    private static IEnumerable<ReadyRow> Fit(ReadyWork work)
    {
        var asked = Of(work);
        foreach (var row in Told(work, asked.Now, New(asked.Faults, asked.Were).Where(f => f.Kind == "seam"))) yield return row;
        var were = asked.Was == null ? [] : ClipFits.Of(work.Studio, asked.Was, work.Args.Only("mesh"));
        foreach (var off in ClipFits.Of(work.Studio, asked.Now, work.Args.Only("mesh")).Where(o => !were.Exists(w => w.Kind == o.Kind && o.Off <= w.Off * 1.1f)))
            yield return new ReadyRow
            {
                Id = "fit." + off.Kind, State = off.Sure ? ReadyState.Open : ReadyState.Look, Says = off.What, Past = off.Off, Size = off.Off, Unit = " times what is allowed", Try = off.Try,
                Picture = $"look {work.Subject.Model.Name} shots=\"{work.Subject.Clip}:{asked.Now.Course.Call(off.At)} left\"",
            };
    }

    private static IEnumerable<string> Neighbours(ReadyWork work)
    {
        var motion = Of(work).Now;
        foreach (var way in new[] { "from", "to" })
            foreach (var one in (ClipFaults.Said(work.Studio.Game, motion, way) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                foreach (var file in Ready.ClipFiles(work.Studio, work.Subject.Model, one.Split(' ')[0])) yield return file;
    }

    private static IEnumerable<ReadyRow> Skin(ReadyWork work)
    {
        var asked = Of(work);
        var places = Rig.In(work.Studio, work.Subject.Model, asked.Now.Take, work.Args.Only("mesh"));
        if (asked.Was is { } was && places.Length > 0)
        {
            static string Place(string said) => said.Split(" in ")[0].Split(' ')[0];
            var were = Rig.In(work.Studio, work.Subject.Model, was.Take, work.Args.Only("mesh")).Select(Place).ToHashSet();
            places = [.. places.Where(p => !were.Contains(Place(p)))];
        }
        var (mesh, clip) = (work.Subject.Model.Name, work.Subject.Clip);
        if (places.Length > 0)
            yield return new ReadyRow { Id = "skin", State = ReadyState.Look, Says = $"the skin breaks, by the clip or by the rig: {string.Join("; ", places.Take(3))}{More(places.Length - 3)}", Past = 1f + places.Length * 0.1f, Size = places.Length, Unit = " places", Picture = $"rig {mesh} clip={clip} all=true" };
    }

    // At a joint light always runs a little: told is what is seen, and at rest it is `ready <mesh>` that asks.
    public const float RunsDegrees = 75f, RunsPixels = 60f;

    private static IEnumerable<ReadyRow> Light(ReadyWork work)
    {
        var asked = Of(work);
        var sights = Cameras.For(work.Subject.Model, Cameras.Of(work.Studio.Game, work.Args.Only("mesh")));
        List<Leak> In(Motion motion) => [.. new LeakRows(work.Subject.Model, sights).InMotion(motion).Where(l => l.Degrees >= RunsDegrees && l.Pixels >= RunsPixels)];
        var runs = In(asked.Now);
        if (runs.Count > 0 && asked.Was is { } was && In(was) is var were) runs.RemoveAll(l => were.Exists(o => o.Key == l.Key && l.Degrees < o.Degrees + 10f && l.Area < o.Area * 1.5f));
        if (runs.Count == 0) yield break;
        var (mesh, clip, worst) = (work.Subject.Model.Name, work.Subject.Clip, runs[0]);
        yield return new ReadyRow
        {
            Id = "light", State = ReadyState.Look, Past = worst.Degrees / RunsDegrees, Size = runs.Sum(l => l.Degrees / RunsDegrees), Unit = " times what is told, together",
            Says = $"planes that are one tone at rest run in it: {string.Join("; ", runs.Take(3).Select(l => FormattableString.Invariant($"{LeakRows.PlaneOf(l)} up to {l.Degrees:0} degrees, {l.Pixels:0} px, frame {l.Frame:0}")))}{More(runs.Count - 3)}. By the weights there, no edge helps",
            Try = $"check {mesh} clip={clip}", Picture = FormattableString.Invariant($"look {mesh} shots=\"{clip}:{worst.Frame:0} front34\" leaks=true"),
        };
    }

    // ---- on the others ----

    // Asked once, at the mesh whose clip it is.
    private static IEnumerable<(string Name, string File)> Others(ReadyWork work)
    {
        var (game, mine) = (work.Studio.Game, work.Subject.Model);
        if (mine.Listed(work.Subject.Clip!) is not { } its || mine.Source.Parent != null && !its.Own) yield break;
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

    private static IEnumerable<ReadyRow> OnOthers(ReadyWork work)
    {
        var (asked, studio, clip) = (Of(work), work.Studio, work.Subject.Clip!);
        var (all, rows, same) = (Others(work).ToArray(), new List<(string Name, Motion Motion, ClipFault Fault)>(), new List<string>());
        var mass = BodyMiddle.MassOf(studio.Game, work.Subject.Model.Name);
        foreach (var (name, _) in all)
        {
            var motion = Motion.Of(studio, studio.Model(name, work.Args.From), clip, work.Args.Only("mesh"));
            // What it has on the first body too is told there.
            var found = ClipFaults.Find(studio.Game, motion).Where(f => !asked.Faults.Exists(o => ClipFaults.Same(f, o))).ToList();
            var reach = ClipFits.Touches(studio.Game, motion).Where(t => t.Gap > t.Limit).ToArray();
            foreach (var t in reach) found.Add(new ClipFault("touch", FormattableString.Invariant($"{t.What}: {t.Gap * 100f:0} cm short of it"), t.At, t.At, t.What, t.Gap / t.Limit));
            rows.AddRange(found.Select(f => (name, motion, f)));
            if (BodyMiddle.MassOf(studio.Game, name) is var its && (its > mass * 1.3f || its < mass / 1.3f)) same.Add(FormattableString.Invariant($"{name} {its:0.##}"));
        }
        foreach (var kind in rows.GroupBy(r => r.Fault.Kind))
        {
            var (name, motion, fault) = kind.MaxBy(r => r.Fault.Weight);
            string[] names = [.. kind.OrderByDescending(r => r.Fault.Weight).Select(r => r.Name).Distinct()];
            yield return new ReadyRow
            {
                Id = "on." + kind.Key, Says = $"on {string.Join(", ", names)}{(names.Length > 1 ? $", worst on {name}" : "")}: {Plain(fault.What)}, {ClipFaults.When(motion, fault)}", Past = fault.Weight, Size = kind.Sum(r => r.Fault.Weight), Unit = " times its limit",
                Try = $"clip {name}:{clip} from={clip} do=\"{(Step(fault) is { Length: > 0 } step ? step : "pose at ..")}\"", Picture = $"look {name} shots=\"{clip}:{motion.Course.Call(fault.Most ?? fault.From)} front\"",
            };
        }
        var calm = asked.Now.Calm || asked.Now.Still;
        if (same.Count > 0 && !calm)
            yield return new ReadyRow { Id = "others.mass", State = ReadyState.Look, Says = FormattableString.Invariant($"the same motion on bodies that weigh otherwise ({work.Subject.Model.Name} {mass:0.##}): {string.Join(", ", same)} (art.cfg [mass]). A heavy one sinks deeper and takes longer over it"), Past = 1f, Size = same.Count, Unit = " bodies", Try = $"clip {same[0].Split(' ')[0]}:{clip} from={clip} do=weight", Picture = $"look {work.Subject.Model.Name} {same[0].Split(' ')[0]} clip={clip} film=true" };
        if (rows.Count == 0) yield return new ReadyRow { Id = "others", State = ReadyState.Passed, Says = all.Length == 0 ? "nobody else plays it, or it is asked at the mesh whose clip it is" : $"{all.Length} more play it; limbs through each other and skin on them: ready *:{clip}" };
    }

    // ---- the running game ----

    private static IEnumerable<ReadyRow> Take(ReadyWork work)
    {
        var (asked, game, mesh) = (Of(work), work.Studio.Game, work.Subject.Model);
        if (ClipFaults.Said(game, asked.Now, "take") is { Length: > 0 } moment)
        {
            var take = Motion.Of(work.Studio, mesh, moment, work.Args.Only("mesh"));
            foreach (var row in Told(work, take, ClipFaults.Find(game, take).Concat(ClipThrough.Of(mesh, [take])[take].Where(f => !f.Advice)), "take.", moment)) yield return row;
            yield break;
        }
        var left = new List<string>();
        if (ClipFaults.FeetAreTheGames(game, asked.Now)) left.Add("the feet on the ground");
        if (ClipFaults.ArmsAreTheGames(game, asked.Now)) left.Add("an arm's turn along its length");
        if (ClipFaults.Said(game, asked.Now, "apart") != null) left.Add("the blend from pose to pose");
        ClipFaults.Dulls(game, asked.Now, out var sky);
        if (sky != null) left.Add("how he goes up and down");
        if (ClipFaults.ArmsOnly(asked.Now)) left.Add("the legs and the hips, which are quite still in it");
        if (left.Count > 0)
            yield return new ReadyRow { Id = "take", State = ReadyState.Look, Says = $"the clip leaves to the game's code: {string.Join(", ", left)}. Only a take of the game shows it (once and for all: art.cfg [motion {work.Subject.Name}] take = moment:<where he plays it>)", Past = 0.5f, Try = $"check {mesh.Name}:moment:<where he plays it>", Picture = $"look {mesh.Name} clip=moment:<where he plays it>" };
    }

    // ---- eyes ----

    private static IEnumerable<ReadyRow> Looks(ReadyWork work)
    {
        var (motion, mesh, clip) = (Of(work).Now, work.Subject.Model.Name, work.Subject.Clip);
        if (motion.Still) yield break;
        if (Of(work).Was != null)
        {
            var then = work.Args.Text("since");
            yield return new ReadyRow { Id = "look.changed", State = ReadyState.Look, Says = $"beside the one of {then}, at full speed and slow: is it better, and has nothing been lost that was good?", Picture = $"compare {mesh} clip={clip} with={then} film=true", Past = 0.4f };
            yield break;
        }
        var far = Far(work.Studio.Game);
        string At(float share) => motion.Course.Call(MathF.Round(share * (motion.Count - 1)) * motion.Step);
        ReadyRow Look(string id, string says, string picture, float past) => new() { Id = id, State = ReadyState.Look, Says = says, Picture = picture, Past = past };
        yield return Look("look.tells", "from ahead: does one see in a second what he does, and what he feels? Say it before you read the clip's name; then where his weight is, what leads, what comes last", $"look {mesh} clip={clip} view=front", 0.4f);
        yield return Look("look.heavy", "from his side, as a film at full speed and at a quarter: does he weigh something? He pushes before he goes, sinks where he lands, the heavy parts come later than the light, and nothing stops dead", $"look {mesh} clip={clip} view=left film=true", 0.3f);
        yield return Look("look.small", FormattableString.Invariant($"as small as the game shows it, {far:0} m off: is the outline a different one in each picture, and does an arm get lost before the body?"),
            $"look {mesh} shots=\"{string.Join("; ", new[] { 0.15f, 0.4f, 0.65f, 0.9f }.Select(s => FormattableString.Invariant($"{clip}:{At(s)} front34 {far:0}m")))}\"", 0.2f);
    }

    // Where the game's camera stands, the first of art.cfg [camera] with a distance.
    private static float Far(Game game)
    {
        foreach (var key in game.Art.GetKeys("camera"))
            if (Regex.Match(game.Art.GetString("camera", key, ""), @"distance\s+([\d.]+)(?:\.\.([\d.]+))?") is { Success: true } m && Text.Number(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value, out var far) && far > 0f) return far;
        return 12f;
    }

    // ---- how it is told ----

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
            : [$"{At(fault.Most ?? (fault.From + fault.To) * 0.5f)} {side}", $"{At(fault.Most ?? (fault.From + fault.To) * 0.5f)} front"];
        return $"look {work.Subject.Model.Name} shots=\"{string.Join("; ", shots.Select(s => $"{name}:{s}"))}\"";
    }

    private static string Frames(Motion motion, float from, float to) => motion.Course.Call(from) == motion.Course.Call(to) ? $"frame {motion.Course.Call(from)}" : $"frames {motion.Course.Call(from)} to {motion.Course.Call(to)}";
    private static string More(int left) => left > 0 ? $"; and {left} more" : "";
}
