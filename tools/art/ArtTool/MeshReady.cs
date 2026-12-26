//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `ready` asks of a mesh: what the calls find that judge one, each whole, so that whatever they learn to see is asked here too; and
//  what no number tells, each a look of its own. Which call is asked where, or why it isn't, is in Asks, and a test holds that to all calls.
//

using System.Numerics;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class MeshReady
{
    private const int Bent = 4;                         // of the test poses, in which its surface is looked at
    private const float Together = 0.12f;               // m

    private static IEnumerable<string> Body(ReadyWork work) => Ready.FilesOf(work);

    // All it plays, and what art.cfg says of cameras, skeletons and an arm's turn.
    private static IEnumerable<string> Moved(ReadyWork work)
    {
        var (game, model) = (work.Studio.Game, work.Subject.Model);
        foreach (var file in model.Files) yield return file;
        foreach (var section in new[] { "camera", "plays", "skeleton", "turns" }) yield return "art.cfg#" + section;
        if (model.Rigged && TestPoses.Of(game, model) is { } poses && !Skeleton.Of(game, model).Person && !TestPoses.ByLimits(game, model)) yield return Path.GetFullPath(model.Source.ClipPath(poses.Reference));
    }

    // The approved ones it is held against, and who they are: another verdict on them is one on it.
    private static IEnumerable<string> Beside(ReadyWork work) => Near(work).Select(n => work.Studio.Game.Mesh(n)).Prepend("art.cfg#approved");

    // Call by call: the parts that ask it, or why it is asked nothing here.
    public static readonly Dictionary<string, string> Asks = new(StringComparer.Ordinal)
    {
        ["check"] = "broken, faces, needs, light, smears, unlike, clips, creases, patches, borders, raised, twist, ends, swing", ["clips"] = "- finds clips", ["rig"] = "rig", ["poses"] = "skeleton", ["look"] = "look", ["edit"] = "quads", ["ready"] = "clips",
        ["compare"] = "- what somebody changed is theirs to know: `compare` before `save`", ["stands"] = "- needs the game running: a row of the game's own (art.cfg [ready mesh])",
        ["unused"] = "- about the game's files, not one mesh", ["guide"] = "- words", ["brief"] = "- words", ["config"] = "- what the game says of itself", ["list"] = "- names", ["new"] = "- makes one", ["clip"] = "- makes clips", ["save"] = "- files", ["import"] = "- files",
    };

    public static readonly ReadyPart[] Parts =
    [
        new("needs", Ready.Mesh, "what the game needs of it (art.cfg [needs])", w => [.. Body(w), "art.cfg#needs", .. w.Subject.Model.Files.Where(f => f.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase))], Needed, Rule: 2),
        new("broken", Ready.Mesh, "holes, turned and doubled faces, flicker, what lies under a cloth and comes through: at rest, in the moments of its clips that show most, and in test poses", Moved, Broken, Rule: 7),
        new("faces", Ready.Mesh, "the same of the meshes that belong to it (art.cfg [needs] meshes), as it wears them", w => [.. Body(w), "art.cfg#needs", "art.cfg#camera", .. Needs.Meshes(w.Studio.Game, w.Subject.Name).Select(m => w.Studio.Game.Mesh(m))], Faces, Rule: 5),
        new("rig", Ready.Mesh, "where its rig breaks in its clips and in test poses", w => [.. Moved(w), .. Beside(w)], Rig.Rows, Rule: 10),
        new("twist", Ready.Mesh, "each joint turned about its length and bent, a third further than its clips do it: what caves in, pinches or shears", w => [.. Moved(w), .. Beside(w)], Twists.Rows),
        new("ends", Ready.Mesh, "feet, ankles, toes and hands near: splinters, a shin that runs on into the foot, toes stuck on; a strap that ends in the air before what it runs at", w => [.. Moved(w), .. Beside(w)], Ends.Rows, Rule: 2),
        new("swing", Ready.Mesh, "what swings by the mesh's own numbers, in each of its clips: whether it goes through a limb", Moved, SwingThrough.Rows),
        new("creases", Ready.Mesh, "whether an elbow or a knee folds at its joint, and the crease drawn there where it folds", w => [.. Body(w), "art.cfg#skeleton"], Creased, Rule: 2),
        new("patches", Ready.Mesh, "faces that lie among another plane than the one whose name they have", w => [w.Subject.Model.File], Patched, Rule: 2),
        new("borders", Ready.Mesh, "borders that go in stairs, have a tooth or a point off their line; planes in scraps, slits", Body, w => [new RoughRows(w.Subject.Model, w.Than()).Row()], Rule: 2),
        new("raised", Ready.Mesh, "borders round a shoulder that go in teeth with the arm raised", Moved, Teeth.Rows),
        new("skeleton", Ready.Mesh, "whether its skeleton has test poses, and limits for its joints", w => [.. Body(w), "art.cfg#skeleton"], Known, Rule: 2),
        new("grip", Ready.Mesh, "whether what it holds lies in the fist as an arm can carry it, over all its clips", w => [.. Moved(w), "art.cfg#recorded", "art.cfg#held", "art.cfg#motion"], Gripped),
        new("clips", Ready.Mesh, "whether each clip it plays is ready: `ready zebra:*` judges them", ClipRecords, Played, Rule: 2, Anew: true, Turned: true),
        new("light", Ready.Mesh, "planes that are not one even tone at rest", w => [.. Body(w), "art.cfg#camera"], Uneven, Rule: 5),
        new("smears", Ready.Mesh, "light that runs over a plane in its clips", Moved, Smeared, Rule: 4, Turned: true),
        new("unlike", Ready.Mesh, "what is unlike the approved ones of its kind", w => [.. Body(w), .. Beside(w)], Unlike),
        new("look", Ready.Mesh, "what no number tells", w => [.. Body(w), "art.cfg#approved", "art.cfg#dress", "art.cfg#sheet", "art.cfg#needs", "art.cfg#skeleton"], Looks, Turned: true),
        new("quads", Ready.Mesh, "triangles that could be quads, and then how many faces could go: rows that neither its form nor any frame of its clips needs", Moved, Quads, Rule: 3),
    ];

    private static IEnumerable<ReadyRow> Needed(ReadyWork work) =>
        Needs.Lacks(work.Studio, work.Subject.Model).Select(l => new ReadyRow { Id = "needs." + l.Split(' ')[0], Says = $"the game needs of it what it has not: {l}", Past = 10f });

    // ---- its surface ----

    private static IEnumerable<ReadyRow> Broken(ReadyWork work)
    {
        var (studio, model, args) = (work.Studio, work.Subject.Model, work.Args);
        var cameras = Cameras.Of(studio.Game, args);
        var sights = Cameras.For(model, cameras);
        var scan = new Faults.Scanning([], []);
        var poses = model.Rigged ? Faults.Every(model, sights, out scan) : [];
        if (model.Rigged && TestPoses.Of(studio.Game, model) != null) poses = [.. poses, .. Faults.Poses(model, Bent, sights, out _, [TestPoses.Called])];
        var loose = Array.Empty<Loose>();
        List<Finding> found = [.. NoZ.Art.Together.Of(3, i =>
        {
            if (i < 2) return i == 0 ? Faults.Find(model, poses, sights) : Under.In(studio.Game, model, sights);
            if (!model.Rigged || !Skeleton.Of(studio.Game, model).Stiff) loose = Loose.Of(studio, model, sights);
            return [];
        }).SelectMany(f => f)];
        if (args.Text("since") is { Length: > 0 } since)
        {
            var older = Since.Of(studio, model, since, work.Args.From);
            found = Check.New(older, older.Whole.Drawn == 0 ? [] : Faults.Find(older, [.. poses.Where(p => older.CanPlay(p.Clip))], Cameras.For(older, cameras)).Concat(older.Whole.Drawn == 0 ? [] : Under.In(studio.Game, older, Cameras.For(older, cameras), null, model)).ToList(), model, found, studio.Game, Cameras.For(older, cameras));
        }
        if (!model.Rigged && Worn.By(studio, model, null, args.From, Near(work)) is { } worn) Faults.Cover(found, model, worn, Cameras.For(worn.Body, cameras));
        var rows = Rows(model, found, "broken", scan, loose, f => Causes.Of(studio, model, f, [.. found.Where(o => o.Fault && o.Clip.Length > 0).Select(o => (o.Clip, o.Frame)).Distinct().Take(8)], sights));
        return rows.Exists(r => r.State != ReadyState.Passed) ? rows : [new ReadyRow { Id = "broken", State = ReadyState.Passed, Says = $"at rest, and in each of its clips{(model.Rigged ? $", {scan.Moments.Count} moments" : "")}" }, .. rows];
    }

    private static IEnumerable<ReadyRow> Faces(ReadyWork work)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        var cameras = Cameras.Of(studio.Game, work.Args);
        var (rows, names) = (new List<ReadyRow>(), Needs.Meshes(studio.Game, model.Name));
        foreach (var name in names)
        {
            var face = studio.Model(name, studio.Game.Root);
            var found = Faults.Find(face, [], Cameras.For(face, cameras));
            Worn? worn;
            try { worn = Worn.By(studio, face, model.Source.PropBindings.Count > 0 ? model.Name : null, studio.Game.Root, []); }
            catch (ArtException) { worn = null; }
            if (worn != null) Faults.Cover(found, face, worn, Cameras.For(worn.Body, cameras));
            rows.AddRange(Rows(face, found, "faces." + name));
        }
        return rows.Exists(r => r.State != ReadyState.Passed) || names.Length == 0 ? rows : [new ReadyRow { Id = "faces", State = ReadyState.Passed, Says = string.Join(", ", names) }, .. rows];
    }

    // Each that one sees; the gaps of a few pixels, as any hem, collar and sole has them, in one row to look at, with how many and how large
    // together, so that more of them come back.
    private static List<ReadyRow> Rows(Model model, List<Finding> found, string id, Faults.Scanning? scan = null, Loose[]? loose = null, Func<Finding, (string Says, string Step)>? because = null)
    {
        var small = found.Where(Faults.IsGap).OrderByDescending(f => f.Share).ToArray();
        // What is the same within a hand's breadth is one place, told where it is largest.
        // In whichever clips it shows.
        var places = new List<(Finding First, List<Finding> All)>();
        var openings = found.Exists(f => f is { Fault: true, Rim.Length: > 0 }) ? new Openings(model) : null;
        bool OneOpening(Finding a, Finding b) => openings?.Of(a) is >= 0 and var its && openings.Of(b) == its;
        foreach (var f in found.Where(f => f.Fault).Except(small).OrderByDescending(f => f.Share).ThenByDescending(f => f.Area))
            if (f.Faces.Length > 0 && places.FindIndex(p => p.First.What == f.What && p.First.Faces.Length > 0 && (Vector3.Distance(p.First.At, f.At) < Together || OneOpening(p.First, f))) is >= 0 and var at) places[at].All.Add(f);
            else places.Add((f, [f]));
        List<ReadyRow> rows = [.. places.Select(p => Row(model, p.First, id, p.All, scan, loose ?? []))];
        // Those with no step yet are asked for their cause, the largest: each is tried on copies.
        var asked = 0;
        int[] none = because == null ? [] : [.. Enumerable.Range(0, rows.Count).Where(i => rows[i].Try.Length == 0 && (places[i].First.What == Under.What || asked++ < Asked))];
        foreach (var (i, why) in none.Zip(NoZ.Art.Together.Of(none.Length, n => because!(places[none[n]].First))))
            if (why.Says is { Length: > 0 }) (rows[i].Says, rows[i].Try) = ($"{rows[i].Says}; {why.Says}", why.Step);
        if (small.Length > 0)
            rows.Add(new ReadyRow
            {
                Id = id + ".gaps", State = ReadyState.Look, Past = 1f, Size = MathF.Sqrt(small.Sum(f => f.Share)) * 1080f, Unit = " px together", Picture = $"check {model.Name} picture=true",
                Says = $"{small.Length} place{(small.Length > 1 ? "s" : "")} where one sees inside or a lining, less than {Faults.Plainly:0} px each: a hem, a collar, a sole, or a face that is missing? The largest: {string.Join("; ", small.Take(3).Select(f => FormattableString.Invariant($"{f.Pixels:0} px{(f.Clip.Length > 0 ? $" in {f.Clip} frame {f.Frame:0}" : "")} near:{f.At.X:0.###},{f.At.Y:0.###},{f.At.Z:0.###},0.05")))}",
            });
        if (found.Count(f => f.Note == Faults.Hardly) is > 0 and var left)
            rows.Add(new ReadyRow { Id = id + ".hardly", State = ReadyState.Passed, Says = $"{left} place{(left > 1 ? "s" : "")} hardly seen, left out: check {model.Name} all=true" });
        return rows;
    }

    private const int Asked = 3;                        // rows whose cause is looked for

    private static ReadyRow Row(Model model, Finding f, string id, List<Finding> all, Faults.Scanning? scan, Loose[] loose)
    {
        if (scan != null && f.Clip.Length > 0 && f.Clip != TestPoses.Called)
        {
            string[] others = [.. all.Where(o => o.Clip.Length > 0 && o.Clip != TestPoses.Called).SelectMany(o => scan.ClipsOf(o.Faces).Prepend(o.Clip)).Distinct().Where(c => c != f.Clip)];
            f.Note = others.Length > 0 ? $"also in {(others.Length > 4 ? $"{others.Length} more clips: " : "")}{Look.Few(others, 4)}" : "";
        }
        var more = all.Count(o => o.Clip == f.Clip) - 1;
        // What opens in motion alone because two edges are not one tells that, not the hole.
        var cause = f.Clip.Length > 0 ? loose.FirstOrDefault(l => l.Faces.Overlaps(f.Faces)) : null;
        return new()
        {
            Id = $"{id}." + Regex.Replace(Regex.Replace(f.What.ToLowerInvariant(), "^an? |[0-9]+ ?", ""), "[^a-z]+", "_").Trim('_'), Firm = all.Exists(o => o.Firm), Try = cause?.Step(model.Name) ?? (f.What == Faults.BentFace ? $"edit {model.Name} do=\"split {Check.Listed([.. all.SelectMany(o => o.Faces).Distinct().Order()], 400)}\"" : ""), Says = (cause != null ? $"{cause.Says}. What one sees of it: " : "") + Check.Describe(model, f) + (more > 0 ? $"; and {more} more beside it" : ""), At = f.Faces.Length > 0 ? f.At : null, Past = 1f + f.Pixels / 6f + (f.Pixels > 0f ? 0f : MathF.Sqrt(f.Area) * 20f),
            Size = f.Share > 0f ? f.Pixels : MathF.Sqrt(f.Area) * 100f, Unit = f.Share > 0f ? " px" : " cm", Picture = $"check {model.Name}{(f.Clip.Length > 0 && f.Clip != TestPoses.Called ? $" clip={f.Clip}" : "")} picture=true",
        };
    }

    private static IEnumerable<ReadyRow> Creased(ReadyWork work)
    {
        var name = work.Subject.Model.Name;
        List<Crease> found = work.Subject.Model.Rigged && Skeleton.Of(work.Studio.Game, work.Subject.Model).Stiff ? [] : [.. Crease.Of(work.Subject.Model)];
        if (found.Count > 0 && work.Than() is { } than)
        {
            var old = Crease.Of(than);
            found.RemoveAll(c => old.Exists(o => o.Joint == c.Joint && (o.Drawn || !c.Drawn) && Crease.IsOld(c.Off, o.Off)));
        }
        // Alike on both sides: one row, and one step for both.
        bool Too(Crease c, Crease o) => o.Drawn == c.Drawn && BoneSides.Side(o.Joint) == -BoneSides.Side(c.Joint) && BoneSides.Sideless(o.Joint) == BoneSides.Sideless(c.Joint) && MathF.Abs(o.Off - c.Off) < 0.01f;
        foreach (var c in found.Where(c => BoneSides.Side(c.Joint) >= 0 || !found.Exists(o => Too(c, o))))
        {
            var twin = found.Find(o => Too(c, o));
            var step = c.Drawn ? c.Step(work.Studio, work.Subject.Model, twin) : "";
            yield return new ReadyRow
            {
                Id = "creases." + c.Joint, State = c.Drawn ? ReadyState.Open : ReadyState.Look, Past = c.Drawn ? 2f : 0.5f, Size = MathF.Abs(c.Off) * 100f, Unit = " cm", At = c.At, Says = c.Says + (twin != null ? "; the other side alike" : "") + (c.Drawn ? step.Length > 0 ? "" : ". No step for it: moved there on a copy its faces turn over, or it lies wrong still. `cut` a row where the skin folds, and `border` it there" : ": is it meant to be the fold, or an edge of its own?"),
                Try = step, Picture = $"look {name} bend={c.Joint}:90 close={c.Joint}",
            };
        }
        ReadyRow[] folds = [.. Fold.Rows(work)];
        foreach (var row in folds) yield return row;
        if (found.Count + folds.Length == 0) yield return new ReadyRow { Id = "creases", State = ReadyState.Passed };
    }

    // Whether a border that runs in and out is meant no number tells: one row for all, with the steps for the largest.
    private static IEnumerable<ReadyRow> Patched(ReadyWork work)
    {
        var name = work.Subject.Model.Name;
        var body = work.Subject.Model.Body;
        var found = Patch.Find(body);
        if (found.Count > 0 && work.Than() is { } than)
        {
            // By where they lie: their numbers and their planes' names may be others.
            var (faces, others) = (body.Faces.ToArray(), than.Body.Faces.ToArray());
            Vector3[] old = [.. Patch.Find(than.Body).SelectMany(p => p.Faces).Select(f => Choice.Middle(than.Body, others[f]))];
            found.RemoveAll(p => p.Faces.All(f => Array.Exists(old, o => Vector3.Distance(o, Choice.Middle(body, faces[f])) < SamePlace)));
        }
        if (found.Count == 0) return [new ReadyRow { Id = "patches", State = ReadyState.Passed }];
        var most = found.Take(Leading).ToArray();
        // Tried, all in one: one that makes a border less clean than it is is held back.
        var (work_, held) = (new Steps(body.Copy(), null), new List<Patch>());
        var steps = new List<string>();
        var rough = new RoughBorders(body).Find();
        foreach (var p in most)
        {
            var (step, next) = ($"plane {Check.Listed(p.Faces, 400)} to={p.Among}", new Steps(work_.Mesh.Copy(), null));
            try { next.Do(step); }
            catch (ArtException) { held.Add(p); continue; }
            var then = new RoughBorders(next.Mesh).Find();
            if (RoughBorders.New(then, rough).Count > 0) { held.Add(p); continue; }
            (work_, rough) = (next, then);
            steps.Add(step);
        }
        var kept = held.Count == 0 ? "" : $". Without a step, for it would leave a hook, a tooth or stairs in the border: {string.Join(", ", held.Select(p => FormattableString.Invariant($"{p.Of} among {p.Among} near:{p.At.X:0.##},{p.At.Y:0.##},{p.At.Z:0.##}")))}";
        return [new ReadyRow
        {
            Id = "patches", State = ReadyState.Look, Past = 0.5f, Size = found.Sum(p => p.Faces.Length), Unit = " faces", At = found[0].At, Picture = $"look {name} close={Check.Listed(found[0].Faces, 400)}",
            Says = $"faces that lie among another plane and face its way: {string.Join(", ", most.Select(p => FormattableString.Invariant($"{p.Faces.Length} of {p.Of} among {p.Among} near:{p.At.X:0.##},{p.At.Y:0.##},{p.At.Z:0.##}")))}{(found.Count > most.Length ? $" and {found.Count - most.Length} smaller places" : "")}: is the border meant to run so?{kept}",
            Try = steps.Count == 0 ? "" : $"edit {name} do=\"{string.Join("; ", steps)}\"",
        }];
    }

    // ---- its light ----

    private const float SamePlace = 0.003f;             // m: a face whose middle lies so near where one lay is that one
    private const int Leading = 6;                      // so many planes have a row of their own; what is less seen is one row

    // Those a step mends, the most seen first.
    private static IEnumerable<ReadyRow> Uneven(ReadyWork work)
    {
        var (model, rows) = (work.Subject.Model, LightOf(work));
        var found = Leaks(rows, work, []);
        rows.Ahead(found);
        var (fresh, joined) = Fresh(work, found, []);
        var told = found.OrderByDescending(fresh.Contains).Select(l => (Leak: l, Says: rows.Describe(l).Split('\n')[0] + (fresh.Contains(l) ? l.Worse ? ". WORSE than in the last commit" : ". NEW since the last commit" : ""))).ToArray();
        var seams = told.Where(l => l.Leak.Seam).ToArray();
        // One without a step is told where it is new: it wants a `cut`.
        told = [.. told.Where(l => l.Leak.Step.Length > 0 || fresh.Contains(l.Leak) && !l.Leak.Seam)];
        foreach (var one in joined) yield return one;
        var few = !work.All && told.Length > Leading + 1;
        foreach (var (l, says) in few ? told[..Leading] : told)
            yield return new ReadyRow { Fresh = fresh.Contains(l), Id = "light." + l.Kind.ToString().ToLowerInvariant(), Says = says + (l.Step.Length > 0 ? l.Lone ? ". " + LeakRows.LoneSays : "" : l.Waits ? ". Its step doesn't go with those told before it: do these first" : ". No line along its edges parts it into even planes: it wants a `cut`"), At = l.At, Past = l.Pixels / Faults.Plainly, Size = l.Pixels, Unit = " px", Try = l.Step.Length == 0 ? "" : $"edit {(l.Mesh.Length > 0 ? l.Mesh : model.Name)} do=\"{l.Step}\"", Picture = $"look {model.Name} leaks=true" };
        if (few && told[Leading..].Count(l => fresh.Contains(l.Leak)) is var news)
            yield return new ReadyRow { Id = "light.more", State = news > 0 ? ReadyState.Open : ReadyState.Look, Fresh = news > 0, Past = 1f, Size = told.Length - Leading, Unit = " planes", Says = $"{told.Length - Leading} more planes not in one tone, less seen{(news > 0 ? $", {news} of them new or worse than in the last commit" : "")}: does any of it catch the eye?", Picture = $"look {model.Name} leaks=true" };
        foreach (var (l, says) in seams.Take(Leading))
            yield return new ReadyRow { Id = "light.middle", State = fresh.Contains(l) ? ReadyState.Open : ReadyState.Look, Fresh = fresh.Contains(l), Says = says + ". It would need a border down the middle, where both sides are alike: does it look uneven, and may a seam be there?", At = l.At, Past = l.Pixels / Faults.Plainly * 0.5f, Size = l.Pixels, Unit = " px", Picture = $"look {model.Name} leaks=true" };
        if (Approved.Round(work.Studio, model, Near(work), work.Args.From) is { Length: > 0 } round) yield return new ReadyRow { Id = "light.round", Says = round, State = ReadyState.Look, Try = $"edit {model.Name} do=\"set island_normals=1\"", Picture = $"look {model.Name} set=island_normals=1" };
        else if (told.Length + seams.Length + joined.Count == 0) yield return new ReadyRow { Id = "light", State = ReadyState.Passed, Says = rows.Any ? "each plane in one tone" : MeshNormals.ForceFlat && !model.Source.OwnShading ? "every face is shaded flat by itself: no light runs over an edge" : "round shading, not lit by its planes" };
    }

    // What comes from the weights and no step mends: one row, to be looked at. A part of its own, so that it can go.
    private static IEnumerable<ReadyRow> Smeared(ReadyWork work)
    {
        var rows = LightOf(work);
        var found = Leaks(rows, work, null);
        var (fresh, parted) = Fresh(work, [.. found.Where(l => l.Kind is LeakKind.Runs or LeakKind.Folds)], null);
        foreach (var one in parted) yield return one;
        // Planes that turn as one and go over a joint are off their light as those at rest are, each with its step.
        var folds = found.Where(l => l.Kind == LeakKind.Folds).OrderByDescending(fresh.Contains).ToArray();
        // The steps of those at rest are told in rows of another part: the names they give count here too.
        if (folds.Length > 0) rows.Ahead(found);
        if (folds.Length > 0) foreach (var l in found.Where(l => l.Kind is not (LeakKind.Runs or LeakKind.Folds))) rows.Describe(l);
        foreach (var l in folds.Take(Leading))
        {
            var says = rows.Describe(l).Split('\n')[0];
            yield return new ReadyRow { Id = "light.folds", State = l.Step.Length > 0 || fresh.Contains(l) ? ReadyState.Open : ReadyState.Look, Fresh = fresh.Contains(l), Says = says + (l.Step.Length > 0 ? ". It wants a border at the fold" : l.Waits ? ". Its step doesn't go with those told before it: do these first" : ". No border between two of its bones is enough: does one see a wrong tone, and do smaller planes at the fold help?"), At = l.At, Past = l.Pixels / Faults.Plainly, Size = l.Pixels, Unit = " px", Try = l.Step.Length > 0 ? $"edit {l.Mesh} do=\"{l.Step}\"" : "", Picture = $"look {work.Subject.Model.Name} leaks=true" };
        }
        if (folds.Length > Leading)
            yield return new ReadyRow { Id = "light.folds.more", State = folds[Leading..].Any(fresh.Contains) ? ReadyState.Open : ReadyState.Look, Fresh = folds[Leading..].Any(fresh.Contains), Past = 1f, Size = folds.Length - Leading, Unit = " planes", Says = $"{folds.Length - Leading} more planes that fold over a joint, less seen: is any of them a wrong tone? check {work.Subject.Model.Name} all=true names them", Picture = $"look {work.Subject.Model.Name} leaks=true" };
        fresh.RemoveWhere(l => l.Kind == LeakKind.Folds);
        var runs = found.Where(l => l.Kind == LeakKind.Runs).ToArray();
        runs = [.. runs.OrderByDescending(fresh.Contains)];
        if (runs.Length == 0) { yield return new ReadyRow { Id = "smears", State = ReadyState.Passed }; yield break; }
        yield return new ReadyRow { Id = "smears", State = fresh.Count > 0 ? ReadyState.Open : ReadyState.Look, Fresh = fresh.Count > 0, Past = 1f, Size = runs.Length, Unit = " planes", Says = $"light runs over {runs.Length} plane{(runs.Length > 1 ? "s" : "")} in its clips{(fresh.Count > 0 ? $", {fresh.Count} of them new or worse than in the last commit" : "")}, most in {Look.Few([.. runs.Take(3).Select(l => FormattableString.Invariant($"{l.Clip} frame {l.Frame:0} near:{l.At.X:0.##},{l.At.Y:0.##},{l.At.Z:0.##},0.1 ({l.Degrees:0} degrees over {l.Pixels:0} px)"))])}: does it look like a smear?", Picture = $"look {work.Subject.Model.Name} leaks=true" };
    }

    private static LeakRows LightOf(ReadyWork work) => new(work.Subject.Model, Cameras.For(work.Subject.Model, Cameras.Of(work.Studio.Game, work.Args)));

    // Of these what the last commit hasn't or has less of, and a row for each island that has become one with what lies beside it, where one sees that; of its clips (null) for each
    // that fell apart: to be looked at where it is no fault, none where it was asked for. Nothing of a
    // mesh that commit doesn't know: there it is all its maker's.
    private static (HashSet<Leak> Leaks, List<ReadyRow> Changed) Fresh(ReadyWork work, IReadOnlyList<Leak> found, string[]? clips)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        var than = ReadyMaker.Before(studio.Game.Root);
        if (studio.Drafts.Of(model.File).Unsaved == null && MeshPast.Git(studio.Game.Root, ["diff", "--quiet", than, "--", .. model.Files]).Code == 0) return ([], []);
        Model older;
        try { older = studio.At(model.File, than); }
        catch (ArtException) { return ([], []); }
        var (news, change) = LeakRows.Against(new LeakRows(older, Cameras.For(older, Cameras.Of(studio.Game, work.Args))), LightOf(work), [.. found], clips, clips);
        var fresh = news.ToHashSet();
        // What became of a parting its clips tell too.
        if (clips == null) return (fresh, [.. change!.Parted.Where(p => p.Fault || !p.Asked && p.Angle >= IslandChange.Shown).Take(Leading).Select(p => new ReadyRow
        {
            Id = "light.parted", State = p.Fault ? ReadyState.Open : ReadyState.Look, Fresh = p.Fault, Says = change.Says(p) + ". NEW since the last commit", At = change.At(p), Past = p.Angle / IslandChange.Shown, Size = p.Angle, Unit = " degrees", Picture = $"look {model.Name} leaks=true",
        })]);
        // One that is told as a plane off its light is told once.
        return (fresh, [.. change!.Joined.Where(j => j.Angle >= IslandChange.Shown && !j.Strips && !fresh.Any(l => l.Island == j.Is)).Take(Leading).Select(j => new ReadyRow
        {
            Id = "light.one", Fresh = true, Says = change.Says(j) + ". NEW since the last commit", At = change.At(j), Past = j.Angle / IslandChange.Shown, Size = j.Angle, Unit = " degrees", Picture = $"look {model.Name} leaks=true",
            Try = IslandChange.Step(j, model.Source.Vertices.Count) is { Length: > 0 } step ? $"edit {model.Name} do=\"{step}\"" : "",
        })]);
    }

    // clips: null for all it plays.
    private static List<Leak> Leaks(LeakRows rows, ReadyWork work, string[]? clips)
    {
        var found = rows.Find(clips);
        if (work.Args.Text("since") is not { Length: > 0 } since) return found;
        var older = Since.Of(work.Studio, work.Subject.Model, since, work.Args.From);
        return LeakRows.Against(new LeakRows(older, Cameras.For(older, Cameras.Of(work.Studio.Game, work.Args))), rows, found, clips, clips).New;
    }

    // ---- what is known of it ----

    private static IEnumerable<ReadyRow> Known(ReadyWork work)
    {
        var model = work.Subject.Model;
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0) yield break;
        var its = Skeleton.Of(work.Studio.Game, model);
        if (its.Stiff) { yield return new ReadyRow { Id = "skeleton", State = ReadyState.Passed, Says = "stiff parts on bones" }; yield break; }      // whether it is so: Rig.Rows
        // Which it is only the game knows: a figure of blocks hangs so too.
        var stiff = !its.Person && Skeleton.Parted(model.Skeleton) ? $". Each corner hangs on one bone alone: if its bones carry stiff parts, art.cfg [skeleton {model.Name}*] stiff = on" : "";
        var limits = TestPoses.ByLimits(work.Studio.Game, model);
        if (limits || TestPoses.Of(work.Studio.Game, model) == null)
            yield return new ReadyRow { Id = "skeleton.poses", Past = 5f, Says = $"no test poses for this skeleton: {(limits ? "it is bent only to the limits of its joints" : "nobody knows how it bends but in its clips")}" + stiff, Try = $"poses {model.Name} draft=<file.anim>" };
        if (its.Person) yield break;
        var skinned = TestPoses.Skinned(model.Skeleton);
        string[] none = [.. model.Skeleton.JointNames.Where((n, j) => skinned[j] && model.Skeleton.Parents[j] >= 0 && !n.Contains('/') && its.LimitOf(j) == null)];
        if (none.Length > 0) yield return new ReadyRow { Id = "skeleton.limits", State = ReadyState.Look, Past = 1f, Says = $"not judged how far its joints go: no limits for {Look.Few(none, 6)} (art.cfg [skeleton ...] limits, or its ragdoll){stiff}", Picture = $"look {model.Name} clip={TestPoses.Called}" };
    }

    private static IEnumerable<ReadyRow> Gripped(ReadyWork work)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        if (!model.Rigged || model.Played.FirstOrDefault() is not { } clip || People.Of(studio.Game, out _) == null) yield break;
        // What the game puts in his hand hangs on a mesh of its own.
        foreach (var grip in model.Played.Select(c => Held.Of(studio.Game, model, c, null)).Distinct().Select(held => model.Played.First(c => Held.Of(studio.Game, model, c, null) == held))
            .SelectMany(c => Grips.Of(studio, Motion.Of(studio, model, c, work.Args.Only("mesh")))).DistinctBy(g => (g.Side, g.Thing)))
            yield return new ReadyRow
            {
                Id = $"grip.{(grip.Thing.Length > 0 ? grip.Thing : grip.Hand)}", Says = grip.Says, Past = 5f, Size = grip.Clips.Length, Unit = " clips", Try = grip.Step.Length > 0 ? $"clip {model.Name}:* do=\"{grip.Step}\"" : "",
                Picture = $"look {model.Name} shots=\"{string.Join("; ", grip.Clips.Take(3).Select(c => $"{c}:0 {grip.Hand} close={(grip.Side == 0 ? "LeftHand" : "RightHand")}"))}\"",
            };
    }

    private static IEnumerable<string> ClipRecords(ReadyWork work) =>
        ClipReady.Parts.Length == 0 ? [work.Subject.Model.File] : [.. work.Subject.Model.Files, .. new[] { "plays", "ready clip", "motion", "turns", "held", "recorded", "skeleton", "mass", "weight", "camera" }.Select(s => "art.cfg#" + s), .. Ready.RecordsOf(work.Studio, work.Subject.Model).Select(r => r.Record).Where(File.Exists)];

    // By the clips' own files: none is judged a second time.
    private static IEnumerable<ReadyRow> Played(ReadyWork work)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        if (ClipReady.Parts.Length == 0 || work.Args.Has("since")) return [];
        var marks = new ReadyMarks(studio.Game, studio.Drafts);
        var all = Ready.RecordsOf(studio, model).Select(c => (c.Clip, c.Owner, Stand: Ready.Stand(studio, c.Subject, c.Record, c.Owner, marks))).ToArray();
        var (own, shared) = (all.Where(c => c.Owner == null).ToArray(), all.Where(c => c.Owner != null).ToArray());
        // Of those it shares what is open on this body; whether they are looked at is their owner's to say.
        var kept = shared.Length > 0 && Ready.NameOf(shared[0].Owner!) is var o ? $"{shared.Length} it shares with {o}, where they are looked at (ready {o}:*)" : "";
        string[] Of((string Clip, string? Owner, Ready.Standing Stand)[] its, params Ready.Standing[] stand) => [.. its.Where(c => stand.Contains(c.Stand)).Select(c => c.Clip)];
        string[] none = Of(own, Ready.Standing.Open, Ready.Standing.Behind), open = Of(shared, Ready.Standing.Open), behind = Of(shared, Ready.Standing.Behind);
        if (none.Length + open.Length + behind.Length == 0) return [new ReadyRow { Id = "clips", State = ReadyState.Passed, Says = shared.Length == 0 ? $"all {own.Length}" : $"all {own.Length} of its own, and {kept}" }];
        var said = new List<string>();
        if (none.Length > 0) said.Add($"{none.Length} of {(shared.Length == 0 ? $"the {own.Length} clips it plays" : $"its {own.Length} own clips")} are not ready: {Look.Few(none, 6)}");
        if (open.Length > 0) said.Add($"{open.Length} that it shares {(open.Length > 1 ? "have" : "has")} something open on it: {Look.Few(open, 6)}");
        if (behind.Length > 0) said.Add($"{behind.Length} that it shares {(behind.Length > 1 ? "were" : "was")} not asked on it as it is now: {Look.Few(behind, 6)}");
        return [new ReadyRow { Id = "clips", Past = 3f, Size = none.Length + open.Length + behind.Length, Unit = " clips", Says = string.Join("; ", said) + (shared.Length > 0 ? $". Of all it plays {kept}" : ""), Try = $"ready {model.Name}:*" }];
    }

    private static string[] Near(ReadyWork work) => Approved.For(work.Studio, work.Subject.Model.File, []);

    private static IEnumerable<ReadyRow> Unlike(ReadyWork work)
    {
        var (studio, model, near) = (work.Studio, work.Subject.Model, Near(work));
        if (work.Args.Has("since")) yield break;
        foreach (var said in Approved.Unlike(Measures.Of(model), [.. near.Select(n => Measures.Of(studio.Model(n, studio.Game.Root)))]))
            yield return new ReadyRow { Id = "unlike." + (said.StartsWith("gradients", StringComparison.Ordinal) ? "gradients" : said.StartsWith("a middling edge", StringComparison.Ordinal) ? "edge" : said.Split(' ')[0]), State = ReadyState.Look, Past = 1f, Says = $"unlike the approved ones: {said}. Is it meant?", Picture = $"look {model.Name} {string.Join(' ', near.Take(2))}" };
    }

    // ---- what no number tells ----

    private static IEnumerable<ReadyRow> Looks(ReadyWork work)
    {
        var (studio, model, near) = (work.Studio, work.Subject.Model, Near(work));
        var (game, name) = (studio.Game, work.Subject.Name);
        if (work.Args.Has("since")) yield break;
        // about: what the look is about besides the mesh. Nothing else that changes makes anybody look again.
        string[] body = [.. Body(work)];
        ReadyRow Row(string id, string says, string picture, params string[] about) => new() { Id = "look." + id, State = ReadyState.Look, Says = says, Picture = picture, Held = [.. body, .. about.Select(a => "art.cfg#" + a)] };
        ReadyRow Turning(ReadyRow row) { row.Turned = true; return row; }
        // One picture can show them together.
        ReadyRow Sharing(ReadyRow row) { row.Shots = Regex.Match(row.Picture, "shots=\"([^\"]+)\"").Groups[1].Value; return row; }

        yield return Sharing(Row("near", "from all sides and from below, close: does each form read, does any border or shade stand where nothing is?", $"look {name} shots=\"front; right; back; left; below\""));
        yield return Row("form", "in clay, without its colours: does the form hold by itself?", $"look {name} clay=true");
        yield return Sharing(Row("far", "as small as the game shows it: is it known at once for what it is?", $"look {name} shots=\"front 3m; front 12m; front 35m; back 12m\""));
        if (near.Length > 0) yield return Row("beside", $"beside the approved ones, at one scale: is it one of them, and is it itself?", $"look {name} {string.Join(' ', near.Take(2))}", "approved");
        string[] dresses = [.. game.Art.GetGroups().Where(g => g.StartsWith("dress ", StringComparison.OrdinalIgnoreCase)).Select(g => g[6..].Trim())];
        if (dresses.Length > 0) yield return Row("teams", $"in the colours of each team: does every part take them, and nothing else?", $"look {name} dress=own,{string.Join(',', dresses)}", "dress");
        if (Needs.Meshes(game, name) is { Length: > 0 } faces)
        {
            var prop = model.Source.PropBindings.Find(p => faces.Contains(Path.GetFileNameWithoutExtension(p.File), StringComparer.OrdinalIgnoreCase))?.Name;
            yield return Row("faces", $"each of its {faces.Length} faces, near and small: is each mood read at once?", prop != null ? $"look {name} each={prop}:{string.Join(',', faces)}" : $"look {string.Join(' ', faces)}", "needs");
        }
        if (game.Art.GetGroups().Any(g => g.StartsWith("sheet", StringComparison.OrdinalIgnoreCase))) yield return Row("sheet", "beside its drawing: what is unlike, and is it better so?", $"look {name} sheet=<its drawing>", "sheet");
        if (!model.Rigged) yield break;
        if (!Skeleton.Of(game, model).Stiff && (model.Listed(TestPoses.Called) != null || TestPoses.Of(game, model) != null)) yield return Turning(Row("bent", "bent into the test poses: does each joint fold as a body's does?", $"look {name} clip={TestPoses.Called}", "skeleton"));
        string[] own = [.. model.Played.Where(c => model.Listed(c) is { Own: true } || c.Contains(name, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(model.Played.FirstOrDefault() ?? "").Where(c => c.Length > 0)];
        if (own.Length > 0) yield return Turning(Row("clips", $"in motion, its own clips above all: {Look.Few(own, 6)}", $"look {name} clip={own[0]} film=true"));
        string[] swings = [.. model.Skeleton.JointNames.Where(n => !n.Contains('/') && n.Contains("swing", StringComparison.OrdinalIgnoreCase)).Select(MeshWhole.LastOf)];
        if (swings.Length > 0) yield return Row("swings", $"what swings, bent each way: does it take along what it shouldn't? {Look.Few(swings, 8)}", $"look {name} bend={swings[0]}:30");
    }

    // By the step `quads` itself, tried and thrown away: what it would leave is meant to be a triangle.
    private static IEnumerable<ReadyRow> Quads(ReadyWork work)
    {
        var (name, mesh) = (work.Subject.Name, MeshFile.Parse(Text(work), work.Subject.Model.File));
        var three = mesh.Faces.Count(f => f.Vertices.Length == 3);
        var made = three > 0 ? MeshQuads.Make(mesh) : null;
        var than = work.Than();
        if (made is not { Joined: > 0 })
        {
            if (three > 0) yield return new ReadyRow { Id = "quads", State = ReadyState.Passed, Says = $"{three} triangles are meant so" };
            foreach (var row in Rows(work, mesh)) yield return row;
            yield break;
        }
        // Which are gone, by where they lie: the faces have other numbers now.
        var left = made.Mesh.Faces.Where(f => f.Vertices.Length == 3).GroupBy(f => Corners(made.Mesh, f)).ToDictionary(g => g.Key, g => g.Count());
        var faces = mesh.Faces.ToArray();
        var gone = new HashSet<int>();
        for (var f = 0; f < faces.Length; f++)
            if (faces[f].Vertices.Length == 3 && !(left.TryGetValue(Corners(mesh, faces[f]), out var n) && n > 0 && (left[Corners(mesh, faces[f])] = n - 1) >= 0)) gone.Add(f);
        if (than != null)
        {
            var old = than.Source.Faces.Where(f => f.Vertices.Length == 3).Select(f => Corners(than.Source, f)).ToHashSet(StringComparer.Ordinal);
            gone.RemoveWhere(f => old.Contains(Corners(mesh, faces[f])));
            if (gone.Count == 0) { yield return new ReadyRow { Id = "quads", State = ReadyState.Passed }; yield break; }
        }
        Difference.Islands(mesh, out var of);
        var islands = gone.Where(f => of[f] >= 0).GroupBy(f => of[f]).OrderByDescending(g => g.Count()).ToArray();
        var told = string.Join("; ", islands.Take(4).Select(g => $"{g.Count()} in {Where(mesh, faces, g)}, {Check.Listed(g, 3)}"));
        var count = than == null ? made.Joined * 2 : gone.Count;
        yield return new ReadyRow
        {
            Id = "quads", Size = count, Unit = " triangles", Past = 1f + (float)count / three, Try = $"edit {name} do=\"quads {(than == null ? "all" : Check.Listed([.. gone.Order()], 400))}\"", Picture = $"look {name} edges=true",
            Says = $"{count} of {three} triangles{(than == null ? "" : " that weren't there before")} could be quads and look the same{(told.Length > 0 ? $": {told}{(islands.Length > 4 ? $"; and in {islands.Length - 4} more islands" : "")}" : "")}",
        };

        static string Corners(MeshFile mesh, MeshFace f) => string.Join('|', f.Vertices.Select(v => mesh.Vertices[v]).Select(p => FormattableString.Invariant($"{p.X:0.####},{p.Y:0.####},{p.Z:0.####}")).Order(StringComparer.Ordinal));
    }

    private const int Many = 40;                        // quads of an island worth a word ...
    private const float Share = 0.2f;                   // ... where so many of its faces could go
    private const int Worth = 500;                      // of the whole mesh: so many are worth one wherever they lie

    // Never a fault: whoever made it knows whether the rows are there for a purpose.
    private static IEnumerable<ReadyRow> Rows(ReadyWork work, MeshFile mesh)
    {
        var (name, faces) = (work.Subject.Name, mesh.Faces.ToArray());
        if (work.Args.Has("since") || faces.Count(f => f.Vertices.Length == 4) < Many) yield break;     // advice about the whole mesh, not about a change
        var spare = Spare.Of(mesh, work.Subject.Model.Source.Bones, Moves.Of(work.Studio.Game, work.Subject.Model));
        if (spare.Gone < Worth && !Array.Exists(spare.Islands, i => i.Share >= Share && i.Faces.Count(f => faces[f].Vertices.Length == 4) >= Many)) yield break;
        var most = spare.Islands.Where(i => i.Gone > 0).ToArray();
        yield return new ReadyRow
        {
            Id = "quads.rows", State = ReadyState.Look, Past = 0.3f, Size = spare.Gone, Unit = " faces", At = Choice.Middle(mesh, faces[most[0].Faces[0]]), Picture = $"look {name} density=idle",
            Says = $"{spare.Gone} of {spare.Made.Faces} faces could go in all, rows that neither the form nor any frame needs ({spare.Made.Most()}, {spare.Made.Clips} clips looked at): {string.Join("; ", most.Take(Leading).Select(i => $"{i.Name}, {Check.Listed(i.Faces, 2)}: {i.Faces.Length} -> {i.Left}"))}{(most.Length > Leading ? $"; and in {most.Length - Leading} more islands" : "")}. Are they there for a purpose?",
            Try = $"edit {name} do=\"thin all keep=joints\"",
        };
    }

    // The mesh's own file or its draft, without its parent's.
    private static string Text(ReadyWork work) => work.Studio.Drafts.Of(work.Subject.Model.File).Unsaved ?? File.ReadAllText(work.Subject.Model.File);

    // Which part of the body a group of faces is, by the bone most of it hangs on, else its colour.
    private static string Where(MeshFile mesh, MeshFace[] faces, IEnumerable<int> its)
    {
        var bones = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var v in its.SelectMany(f => faces[f].Vertices)) foreach (var w in mesh.WeightsOf(v) ?? []) bones[w.Bone] = bones.GetValueOrDefault(w.Bone) + w.Weight;
        return bones.Count > 0 ? bones.MaxBy(b => b.Value).Key : faces[its.First()].Gradient;
    }
}
