//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is worn under something and comes through it in motion: skin through a sleeve, a shirt through a jacket. Both show their fronts,
//  so no back of a face tells it (MeshBacks), and it is there for a few frames, so no pose picked for something else shows it.
//
//  At rest each spot of a triangle, a centimetre wide on a person, that has another piece over it and that no camera sees is remembered: a spot and not
//  the triangle, for an arm's planes are long, go on out of the sleeve, and come through it by an edge. In every other frame of every clip, or of a take
//  of the game, a ray goes from it inwards: when that meets the cloth, the spot stands out (at a hem it slid out of there is none under it). What does is
//  looked at close where it is most of it. It counts when it has another colour, and when one sees it plainly, or as a slit however thin when the cloth is
//  all round it. The skin beside a hem, bare at rest, comes through just so once the hem slides over it: it is asked too, and counts as such a slit alone.
//
//  At rest what is through already was never hidden. A layer that lies on another, while most of it there lies under that one, is through it: a chest
//  through a pocket's corner, a wrist through its cuff, of one piece and one colour or not. A strap is the other way round: most of it lies on the shoe,
//  and only its rim is sunk into it.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Under
{
    public const string What = "what lies under comes through";
    private const float Close = 0.022f;                 // of the height, 4 cm on a person: what lies so near over it covers it, and what came through stands so far out
    private const float Slides = 0.03f;                 // 5 cm: so far the cloth slides over what is under it and beside it: an arm turns in its sleeve, and lifted it draws the hem down over bare skin
    private const float Shallow = 0.01f;                // 2 cm: ... and so far out at rest
    private const float Out = 0.0005f;                  // 1 mm: so far out is out
    private const float Fine = 0.0055f;                 // 1 cm: a spot
    private const float Amid = 0.4f;                    // of its outline, that has the cloth beside it: where a leg comes out at a collar less has
    private const float Half = 0.5f;                    // ... and so much of it stands out over the cloth, or so much of its outline has the cloth beside it
    private const float Third = 0.3f;                   // of what is bare beside it, that lies over the cloth at rest: it is worn over that. A leg in a boot has a quarter at most
    private const float Shut = 0.85f;                   // ... of what is a slit in the cloth, and no hem it came out at
    private const float Slit = 6e-5f, Mark = 3.7e-5f;   // of the height squared, 2 cm2 and 1.2 cm2: the least of a slit, and of what is through at rest or lay bare
    private const float Patch = 1.9e-4f;                // 6 cm2: ... in the cloth's own colour, which only its form shows
    private const float Small = 5f;                     // px: ... that is through at rest in another colour. Less is a strap's end that goes down into the shoe
    private const float Mostly = 0.25f;                 // as much as lies under the other may lie on it at rest, and is through; more, and it is worn over it
    private const float Differs = 28f;                  // between two colours (CIE Lab), lightness by half: light and shade make as much of it
    private const float Unlike = 18f;                   // ... of a slit in the cloth all round it: tan skin is 21 from a red sleeve, two shades of one red 13
    private const int Stride = 2, Size = 420, Sides = 24, Tries = 6, Cuts = 12, Apart = 6;

    // Rest: what is through at rest. Hidden: patches of what nobody saw at rest. Slit: patches of its whole layer, closed all round.
    private enum Kind { Rest, Hidden, Slit }

    // Bare: it is no covered one, but near one, out of the hem. Out: neither, but lies on what it is beside, at rest already, where the layer it is of goes on under that one.
    // Up: of what covers, and asked whether what it covers is over it (Under.Sunk.cs).
    private readonly record struct Spot(int Triangle, float U, float V, int By, bool Out = false, bool Bare = false, bool Up = false);

    private sealed class Layers
    {
        public required Skin Skin;
        public required Vector3[] Colour;               // of a triangle, Lab; empty: no palette tells it
        public required Spot[] Covered;
        public required int[] Layer;                    // of a triangle: what hangs together in one colour. A strap and the shoe under it can be one piece
        public required int[] Sheet;                    // ... in one colour and one plane
        public required Dictionary<(int, int), (int Out, int In)> Buried;     // of two sheets, how many spots of the first lie on the other, and how many under it
        public required int[] Piece;                    // of a triangle: what hangs together
        public required int[] Cut, First, Index;        // of a triangle in how many each way it is, 0: not covered; where its spots begin in Index; the covered one there, or -1
        public required UInt128 File;                   // its mesh's, by which what is known of it lies on disk
        public OnDisk.Book? Seen => OnDisk.Book.Of("seen", File);
        public required Dictionary<int, int[]> Of, Parts;       // a layer's triangles, a piece's

        // The same skin with other spots, that are asked for by themselves and not by a place.
        public Layers With(Spot[] spots, int[] cut, UInt128 file) => new() { Skin = Skin, Colour = Colour, Covered = spots, Layer = Layer, Sheet = Sheet, Buried = Buried, Piece = Piece, Cut = cut, First = First, Index = Index, File = file, Of = Of, Parts = Parts };

        // Of each triangle its middle at rest and how far its corners are from that: who asks what lies near what asks it of millions of pairs.
        private (Vector3[] At, float[] Round)? _middles;
        public (Vector3[] At, float[] Round) Middles => _middles ??= MiddlesOf();
        private (Vector3[], float[]) MiddlesOf()
        {
            var (at, round) = (new Vector3[Skin.Count], new float[Skin.Count]);
            for (var t = 0; t < at.Length; t++)
            {
                at[t] = On(Skin, Skin.Rest, t, 1f / 3f, 1f / 3f);
                for (var e = 0; e < 3; e++) round[t] = MathF.Max(round[t], Vector3.Distance(at[t], Skin.Rest[Skin.Corners[t * 3 + e]]));
            }
            return (at, round);
        }

        // Of these lists of triangles those within reach of one, each once.
        public int[] Within(int one, float reach, IReadOnlyList<int[]> lists)
        {
            var ((at, round), near) = (Middles, new List<int>());
            var middle = at[one];
            foreach (var list in lists) foreach (var t in list) if (Vector3.Distance(middle, at[t]) < reach + round[t]) near.Add(t);
            return lists.Count > 1 ? [.. near.Distinct()] : [.. near];
        }

        // The covered spot at a place on a triangle, or -1.
        public int At(Vector3[] at, int t, Vector3 place)
        {
            if (t >= Cut.Length || Cut[t] is not (> 0 and var n)) return -1;
            var a = at[Skin.Corners[t * 3]];
            var (x, y, p) = (at[Skin.Corners[t * 3 + 1]] - a, at[Skin.Corners[t * 3 + 2]] - a, place - a);
            var (xx, xy, yy, px, py) = (Vector3.Dot(x, x), Vector3.Dot(x, y), Vector3.Dot(y, y), Vector3.Dot(p, x), Vector3.Dot(p, y));
            var det = xx * yy - xy * xy;
            if (det < 1e-20f) return -1;
            var (u, v) = (Math.Clamp((yy * px - xy * py) / det, 0f, 1f) * n, Math.Clamp((xx * py - xy * px) / det, 0f, 1f) * n);
            var i = Math.Min((int)u, n - 1);
            var j = Math.Min((int)v, n - 1 - i);
            return Index[First[t] + Cell(n, i, j, i + j < n - 1 && u - i + v - j > 1f)];
        }
    }

    private static int Cell(int n, int i, int j, bool upper) => (i * n + j) * 2 + (upper ? 1 : 0);

    private static readonly ConditionalWeakTable<Model, Layers> Known = [];

    // At rest, and in these of its clips, of an older mesh as the newer one plays them; without any named in all of them and in its test poses, for no clip
    // may bend a wrist as far as the next one will. still: at rest alone.
    public static List<Finding> In(Game game, Model model, IReadOnlyList<MeshBacks.Sight> sights, string[]? only = null, Model? newer = null, bool still = false, Near? near = null, float? frame = null)
    {
        if (!model.Rigged) return [];
        var plays = newer ?? model;
        List<(string, Take)> takes = [.. (only is { Length: > 0 } ? only : plays.Readable(out _)).Select(c => plays.Listed(c)).OfType<MeshClipRef>().Select(c => (c.Name, model.Take(plays.Read(c))))];
        if (still) takes.Clear();
        else if ((only is not { Length: > 0 } || only.Contains(TestPoses.Called, StringComparer.OrdinalIgnoreCase)) && !takes.Exists(t => t.Item1 == TestPoses.Called) && TestPoses.Of(game, model) is { } test) takes.Add((TestPoses.Called, test));
        var found = Of(model, takes, sights, rest: true, near, frame);
        foreach (var f in found) if (f.Clip == TestPoses.Called) f.Note = $"in the test pose `{TestPoses.Name(game, model, f.Frame)}`";
        return found;
    }

    // Whether an older mesh shows in that very frame what is new against it: each has its places told in the frames that show most of its own, and where an edit
    // makes that another one an old place would be new.
    public static bool Stood(Game game, Model older, Model newer, Finding found, IReadOnlyList<MeshBacks.Sight> sights)
    {
        if (!older.Rigged || found.Clip.Length == 0 || !older.CanPlay(found.Clip)) return false;
        var far = MathF.Max(Slides * Known.GetValue(older, Read).Skin.Size, found.Long * 0.5f);
        return In(game, older, sights, [found.Clip], newer, near: Near.Round(older, found.At, far), frame: found.Frame).Exists(o => o.Clip == found.Clip && Vector3.Distance(o.At, found.At) < far && o.Area * 1.5f >= found.Area);
    }

    // near: only places that have one of these faces, or lie under one. frame: only what is there in this one.
    // Of all these takes: a place once, in the frame that shows most of it, with the clips that show it too.
    public static List<Finding> Of(Model model, IReadOnlyList<(string Name, Take Take)> takes, IReadOnlyList<MeshBacks.Sight> sights, bool rest = false, Near? near = null, float? frame = null)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0 || takes.Count == 0 && !rest) return [];
        var key = $"under {rest} {string.Join(',', takes.Select(t => $"{t.Name}={TakeKey.Of(t.Take)}"))} {KeptOf.Sights(sights)} {near?.Key} {frame}";
        return [.. KeptOf.Get(model, key, () =>
        {
            var found = Looked(model, takes, sights, rest, near, frame);
            using (Spent.On(Spent.Sunk)) Sunk(model, Known.GetValue(model, Read), takes, [.. SidesOf(sights)], near, frame, found);
            found = Sorted(found);
            Known.GetValue(model, Read).Seen?.Save();
            return found;
        }).Select(f => f.Copy())];
    }

    private static List<Finding> Looked(Model model, IReadOnlyList<(string Name, Take Take)> takes, IReadOnlyList<MeshBacks.Sight> sights, bool rest, Near? only, float? alone)
    {
        using var spent = Spent.On(Spent.Under);
        var its = Known.GetValue(model, Read);
        if (its.Covered.Length == 0) return [];
        var (skin, covered) = (its.Skin, its.Covered);

        // ---- which one sees at rest already ----
        var from = SidesOf(sights);
        var still = model.Pose();
        var lies = PlacesOf(skin, still[0]);
        // Whichever clips are asked, it is the same.
        var before = KeptOf.Get(model, $"under at rest {KeptOf.Sights(sights)}", () =>
        {
            var (seen, flat, asked) = (new bool[covered.Length], Breaks.Flat(still), new bool[still.Sum(s => s.Indices.Length / 3)]);
            foreach (var spot in covered) if (!spot.Bare) asked[spot.Triangle] = true;
            Parallel.For(0, from.Length, Skin.Quarter, MeshBacks.Scratch.Take, (n, _, scratch) =>
            {
                if (flat.Draw(from[n].From, Size, asked, scratch) is not { } p) return scratch;
                for (var y = p.Part.FromY; y <= p.Part.ToY; y++)
                    for (var i = y * p.Width + p.Part.FromX; i <= y * p.Width + p.Part.ToX; i++)
                        if (p.Face[i] >= 0 && !p.Back[i] && asked[p.Face[i]] && its.At(lies, p.Face[i], p.Place(i % p.Width, y, p.Depth[i])) is >= 0 and var s) seen[s] = true;
                return scratch;
            }, scratch => scratch.Done());
            // Whether nobody saw it: else it is a slit or nothing.
            for (var i = 0; i < covered.Length; i++) seen[i] |= covered[i].Bare;
            return seen;
        });
        bool Asks(int i) => only == null || only.Has(still[0].Faces![covered[i].Triangle]) || only.Has(still[0].Faces![covered[i].By]);
        int[] ask = [.. Enumerable.Range(0, covered.Length).Where(i => !covered[i].Out)];
        var found = new List<Finding>();
        // What a sight of a place goes with besides the triangles in it.
        var (corners, looks) = (CornerKeys(skin), new KeyOf().Add(from.Select(f => f.From).ToArray()).Add(from.Select(f => f.Scale).ToArray()).Done);
        if (rest)
        {
            int[] outs = [.. Enumerable.Range(0, covered.Length).Where(i => covered[i].Out)];
            bool[] none = [.. covered.Select(s => s.Bare)];
            var (contents, stands) = (Contents(its, corners, none), Played.Of(skin, still));
            Parallel.ForEach(Together(skin, covered, outs).GroupBy(o => o.Value, o => o.Key).Where(g => g.Any(Asks)), Skin.Quarter, one =>
            {
                if (See(its, stands, one.ToHashSet(), none, from, its.Sheet, Kind.Rest, looks, contents) is { } finding) lock (found) found.Add(finding);
            });
        }

        if (takes.Count == 0) return found;

        // ---- which stand out, frame by frame ----
        // What stands over the cloth at rest already is worn over it, a strap on a shoe.
        var over = new bool[covered.Length];
        // The cloth that covered a triangle's spots, as far round it as it may slide over them: an arm turns in its sleeve. The band at a hem and the sleeve above it are one cloth.
        var near = new Dictionary<int, int[]>();
        (int Triangle, int[] Spots)[] under = [.. ask.GroupBy(i => covered[i].Triangle).Select(g => (g.Key, g.ToArray()))];
        var round = its.Middles.Round;
        var covers = new int[under.Length][];
        Parallel.For(0, under.Length, Skin.Quarter, u =>
        {
            var (one, spots) = under[u];
            covers[u] = its.Within(one, round[one] + Slides * skin.Size, [.. spots.Select(i => covered[i].By).DistinctBy(b => its.Layer[b]).Select(b => its.Piece[b] == its.Piece[one] ? its.Of[its.Layer[b]] : its.Parts[its.Piece[b]]).Distinct()]);
        });
        for (var u = 0; u < under.Length; u++) near[under[u].Triangle] = covers[u];
        // Each cloth's triangle once a frame, however many it covers.
        var cloths = Each(near.Values, skin.Count);
        var already = new List<int>();
        var lying = new Bounds(skin, lies, cloths);
        foreach (var (t, spots) in under) Standing(its, lies, lying, t, spots, near[t], [], already);
        foreach (var i in already) over[i] = true;
        under = [.. under.Select(u => (u.Triangle, Array.FindAll(u.Spots, i => !over[i]))).Where(u => u.Item2.Length > 0)];
        var each = Standing(its, takes, under, near);
        var frames = each.SelectMany(e => e).Where(f => alone == null || f.Frame == alone).ToArray();
        if (frames.Length == 0) return found;

        // ---- those that touch are one place ----
        var place = Together(skin, covered, [.. frames.SelectMany(f => f.Which).Distinct()]);
        var asked = place.Where(p => Asks(p.Key)).Select(p => p.Value).ToHashSet();
        float Large(IEnumerable<int> spots) => spots.Sum(i => skin.Area(skin.Rest, covered[i].Triangle) / (its.Cut[covered[i].Triangle] * its.Cut[covered[i].Triangle]));
        var best = new Dictionary<int, List<(float Hidden, float All, int Frame)>>();       // of each place
        for (var f = 0; f < frames.Length; f++)
            foreach (var group in frames[f].Which.GroupBy(i => place[i]))
            {
                if (!best.TryGetValue(group.Key, out var of)) best[group.Key] = of = [];
                of.Add((Large(group.Where(i => !before[i])), Large(group), f));
            }
        var least = 1e-5f * skin.Size * skin.Size;
        var (unseen, unworn) = (Contents(its, corners, before), Contents(its, corners, over));
        UInt128[] poses = [.. frames.Select(f => new KeyOf().Add(looks).Add(TakeKey.Of(takes[f.Take].Take)).Add(f.Frame).Done)];
        (int Layer, Vector3 At, bool Over)[] bares = [.. ask.Where(i => covered[i].Bare).Select(i => (its.Layer[covered[i].Triangle], On(skin, skin.Rest, covered[i]), over[i]))];
        var posed = new Played[frames.Length];
        var held = 0;
        Parallel.ForEach(best.Where(b => asked.Contains(b.Key) && b.Value.Exists(v => v.Hidden > least || v.All > Half * Mark * skin.Size * skin.Size)), Skin.Quarter, one =>
        {
            // Of each take the frame that has most of it out; for a slit some more, for where most is out it is often open at the hem.
            var most = one.Value.Where(v => v.Hidden > least).GroupBy(v => frames[v.Frame].Take).Select(g => g.MaxBy(v => v.Hidden)).OrderByDescending(v => v.Hidden).ToArray();
            var slits = new List<int>();
            bool Test(int f) => takes[frames[f].Take].Name == TestPoses.Called;
            foreach (var (_, all, f) in one.Value.OrderByDescending(v => v.All))
                if (all > Half * Mark * skin.Size * skin.Size && slits.Count(o => Test(o) == Test(f)) < Tries && !slits.Exists(o => frames[o].Take == frames[f].Take && MathF.Abs(frames[o].Frame - frames[f].Frame) < Apart)) slits.Add(f);
            // A clip's before a test pose's, whichever has more of it out: that is what the game shows.
            foreach (var (f, slit) in most.Where(v => !Test(v.Frame)).Take(Tries).Concat(most.Where(v => Test(v.Frame))).Select(v => (v.Frame, false)).Concat(slits.Select(f => (f, true))).OrderBy(v => Test(v.Item1)))
            {
                if (Asked(f, slit) is not { } finding) continue;
                // The frame beside it can show more of a slit.
                if (slit)
                    foreach (var (_, _, o) in one.Value)
                        if (o != f && frames[o].Take == frames[f].Take && MathF.Abs(frames[o].Frame - frames[f].Frame) < Apart && Asked(o, true) is { } more && more.Area > finding.Area) finding = more;
                string[] others = slit ? [] : [.. most.Where(o => frames[o.Frame].Take != frames[f].Take && o.Hidden > 0.5f * most[0].Hidden).Select(o => takes[frames[o.Frame].Take].Name)];
                finding.Note = others.Length > 0 ? $"also in {(others.Length > 4 ? $"{others.Length} more clips: " : "")}{Look.Few(others, 4)}" : "";
                lock (found) found.Add(finding);
                return;
            }

            Finding? Asked(int f, bool slit)
            {
                var (t, frame, which) = frames[f];
                var those = which.Where(i => place[i] == one.Key && (slit || !before[i])).ToHashSet();
                if (!slit && WornOver(those)) return null;
                // Many places show most in the same few frames.
                if (Volatile.Read(ref posed[f]) is not { } stood)
                {
                    stood = Played.Of(skin, model.Pose(takes[t].Take, frame / takes[t].Take.Fps));
                    if (Interlocked.Increment(ref held) <= Posed) Volatile.Write(ref posed[f], stood);
                }
                if (See(its, stood, those, slit ? over : before, from, its.Layer, slit ? Kind.Slit : Kind.Hidden, poses[f], slit ? unworn : unseen) is not { } finding) return null;
                (finding.Clip, finding.Frame) = (takes[t].Name, frame);
                return finding;
            }
        });
        return found;

        // A vest's edge that the bare arm bulges over at rest comes out from under it, and is right so: beside it the vest lies over the arm.
        bool WornOver(HashSet<int> those)
        {
            var reach = Slides * skin.Size;
            var layers = those.Select(i => its.Layer[covered[i].Triangle]).ToHashSet();
            Vector3[] at = [.. those.Select(i => On(skin, skin.Rest, covered[i]))];
            var (lie, all) = (0, 0);
            var (low, high) = (at.Aggregate(Vector3.Min) - new Vector3(reach), at.Aggregate(Vector3.Max) + new Vector3(reach));
            foreach (var (layer, p, worn) in bares)
            {
                if (Vector3.LessThanAny(p, low) || Vector3.GreaterThanAny(p, high) || !layers.Contains(layer)) continue;
                // No lambda here: it would be an object for every bare spot of every place, and the collector stops all threads for them.
                foreach (var a in at)
                    if (Vector3.Distance(a, p) < reach)
                    {
                        all++;
                        if (worn) lie++;
                        break;
                    }
            }
            return lie > Third * all;
        }
    }

    // The mesh in a frame: its surfaces, where its corners are, and what its pictures are drawn of.
    private sealed record Played(List<Surface> Surfaces, Vector3[] At, MeshBacks Drawn)
    {
        public static Played Of(Skin skin, List<Surface> surfaces) => new(surfaces, PlacesOf(skin, surfaces[0]), Breaks.Flat(surfaces));
    }

    private const int Posed = 64;                       // frames whose mesh is held while the places are looked at: some MB each

    private static (Vector3 From, float Scale)[] SidesOf(IReadOnlyList<MeshBacks.Sight> sights)
    {
        Vector3[] eyes = sights.Count == 0 ? [.. MeshBacks.Views.Where(v => v.Y > -0.1f)] : [.. sights.Select(s => s.From)];
        var every = Math.Max(1, eyes.Length / Sides);
        return [.. eyes.Select((e, i) => (e, sights.Count == 0 ? 0f : sights[i].Scale)).Where((_, i) => i % every == 0)];
    }

    // Two sides that are alike always in one order, whichever was looked at first.
    private static List<Finding> Sorted(List<Finding> found) => [.. found.OrderByDescending(f => f.Share).ThenByDescending(f => f.Area).ThenBy(f => f.Faces.Length > 0 ? f.Faces.Min() : -1).ThenBy(f => f.Clip, StringComparer.Ordinal).ThenBy(f => f.Frame)];

    // What one sees of these in a pose, from where it is most. left: these are not of it, and end a slit's claim. layer: what counts as one cloth. pose, contents: by which it is kept (Under.Seen.cs).
    private static Finding? See(Layers its, Played played, HashSet<int> those, bool[] left, (Vector3 From, float Scale)[] from, int[] layer, Kind kind, UInt128 pose, UInt128[] contents)
    {
        var (skin, covered, surfaces, at, picture) = (its.Skin, its.Covered, played.Surfaces, played.At, played.Drawn);
        var covering = those.Select(i => layer[covered[i].By]).ToHashSet();
        // Close: a slit is a pixel or two wide in a picture of the whole.
        var middle = those.Aggregate(Vector3.Zero, (s, i) => s + On(skin, at, covered[i])) / those.Count;
        var reach = those.Max(i => Vector3.Distance(middle, On(skin, at, covered[i]))) + 0.02f * skin.Size;
        var size = Math.Clamp((int)(reach * 2f / (0.0006f * skin.Size)), 60, Size);
        int[] order = [.. those];
        var seen = SightKey(its, picture, pose, contents, order, [.. from.Select(f => f.From)], layer, kind, middle, reach, size) is { } key ? Kept.Get("under seen", key, () => its.Seen is { } book ? Sighting.Of(book.Get(key, () => Anew().Numbers)) : Anew(), _ => 100) : Anew();
        if (seen.Much <= 0f) return null;
        int[] spots = [.. seen.Spots.Select(n => order[n])];
        Vector3 Mean(Vector3[] of) => spots.Aggregate(Vector3.Zero, (s, i) => s + On(skin, of, covered[i])) / spots.Length;
        int[] Faces(Func<Spot, int> triangle) => [.. spots.Select(i => surfaces[0].Faces![triangle(covered[i])]).Where(x => x >= 0).Distinct().Order()];
        var finding = new Finding { What = What, Area = seen.Area, Share = from[0].Scale > 0f ? seen.Much : 0f, From = seen.Eye, At = Mean(skin.Rest), Seen = Mean(at), Long = seen.Long, Wide = seen.Area / seen.Long, Faces = Faces(s => s.Triangle), By = Faces(s => s.By) };
        return finding.Faces.Length > 0 ? finding : null;

        Sighting Anew()
        {
            using var spent = Spent.On(Spent.Sighted);
            var pixel = reach * 2f / size;
            Vector3[] ways = [.. those.Select(i => covered[i].Triangle).Distinct().Select(t => Normal(skin, at, t))];
            var (sides, asked, asks) = (SidesKey(its, pose, order, layer, kind, middle, reach, size), SpotsOf(its, order), new Asking(its, those, covering, layer));
            // Of the picture only what lies round them is drawn: what comes through is small, and from most sides it is hidden. More where a patch goes on over that.
            // At rest the cloth beside a spot is looked for a spot's width on.
            var margin = 8 + (kind == Kind.Rest ? (int)MathF.Ceiling(Fine * skin.Size * size / (reach * 2f)) : 0);
            // The sides beside each other: often one place is all there is to look at.
            var all = new Sighting[from.Length];
            Parallel.For(0, from.Length, Skin.Quarter, Looking.Take, (n, _, own) =>
            {
                var (e, scale) = from[n];
                all[n] = Sighting.None;
                // From behind all of them none is seen. By a whole pixel: less may be the raster's rounding.
                if (Array.TrueForAll(ways, w => Vector3.Dot(w, e) < -pixel * pixel)) return own;
                Side one;
                for (var wide = margin; (one = Seen(e, scale, wide, own)).Beyond;) wide *= 4;
                all[n] = one.Its;
                return own;
            }, own => own.Done());
            var most = Sighting.None;
            foreach (var one in all) if (one.Much > most.Much) most = one;
            return most;

            Side Seen(Vector3 e, float scale, int margin, Looking own)
            {
                var (key, near) = (KeyOf(e, scale, margin, own), picture.Closely);
                var one = Kept.Get("under seen from", key, () => From(e, scale, margin, asks, own), _ => 120);
                return one.Holds(near) ? one : Kept.Get("under seen from", Mix(key, BitConverter.SingleToUInt32Bits(near)), () => From(e, scale, margin, asks, own), _ => 120);
            }

            UInt128 KeyOf(Vector3 e, float scale, int margin, Looking own)
            {
                var reached = own.Reached;
                reached.Clear();
                var part = picture.Reached(e, size, middle, reach, asks.Starts, margin, own.Scratch, reached);
                var key = Mix(Mix(sides, Bits(e)), new UInt128(BitConverter.SingleToUInt32Bits(scale), (ulong)margin));
                // By itself: of these one that stands on edge is in no pixel, and in the part.
                key = Mix(key, new UInt128((ulong)(uint)part.FromX << 32 | (uint)part.FromY, (ulong)(uint)part.ToX << 32 | (uint)part.ToY));
                foreach (var t in reached)
                {
                    if (t >= skin.Count)
                    {
                        var (a, b, c) = picture.CornersOf(t);
                        key = Mix(Mix(Mix(key, Bits(a)), Bits(b)), Bits(c));
                        continue;
                    }
                    key = Mix(Mix(key, contents[t]), asks.Of(t));
                    if (asked.TryGetValue(t, out var spots)) key = Mix(key, spots);
                }
                return key;
            }
        }

        Side From(Vector3 e, float scale, int margin, Asking asks, Looking own)
        {
            using var spent = Spent.On(Spent.Side);
            var (best, worth) = (default(Shown), 0f);
            if (picture.Draw(e, size, middle, reach, asks.Starts, margin, own.Scratch) is not { } p) return new(Sighting.None, false, picture.Closely, picture.Closely, picture.Closely);
            if (Shows(its, p, at, asks, left, kind, own) is not { } all) return new(Sighting.None, true, p.Near, p.Least, p.Most);
            foreach (var shown in all)
            {
                var much = scale > 0f ? shown.Area * scale * scale : shown.Area;
                if (much > worth && Counts(shown, scale > 0f ? MathF.Sqrt(much) * 1080f : 0f)) (best, worth) = (shown, much);
            }
            return new(worth <= 0f ? Sighting.None : new(best.Area, worth, best.Long, e, [.. best.Spots.Select(i => Array.IndexOf(order, i))]), false, p.Near, p.Least, p.Most);
        }

        // pixels: 0, no camera tells.
        bool Counts(in Shown shown, float pixels)
        {
            var other = Differ(its, shown.Spots, kind == Kind.Slit ? shown.Rim : []) >= (kind == Kind.Slit ? Unlike : Differs);
            var plain = pixels > 0f ? pixels >= Faults.Plainly : shown.Area >= 1e-4f * skin.Size * skin.Size;
            if (pixels is > 0f and < MeshSight.LeastPixels) return false;
            var slit = shown.Cloth >= Shut && shown.Area >= Slit * skin.Size * skin.Size;
            if (kind == Kind.Slit) return other && shown.Cloth >= Shut && shown.Stand >= Half && shown.Area >= Mark * skin.Size * skin.Size;
            if (kind == Kind.Hidden) return other && (slit || plain && shown.Cloth >= Amid && MathF.Max(shown.Cloth, shown.Stand) >= Half);
            if (shown.Stand < 0.6f || !(plain && shown.Area >= Patch * skin.Size * skin.Size || other && (pixels <= 0f || pixels >= Small) && shown.Cloth >= Amid && shown.Area >= Mark * skin.Size * skin.Size)) return false;
            var (on, under) = its.Buried.GetValueOrDefault(shown.Spots.GroupBy(i => (layer[covered[i].Triangle], layer[covered[i].By])).MaxBy(g => g.Count())!.Key);
            return on < Mostly * under;
        }
    }

    // How far what comes through is from the cloth's colour: from that of its rim, where it is known, for what covered it can be a band of another colour. Without a palette what is painted with another gradient is another.
    private static float Differ(Layers its, int[] spots, int[] rim)
    {
        if (its.Colour.Length == 0) return its.Layer[its.Covered[spots[0]].Triangle] != its.Layer[its.Covered[spots[0]].By] ? Differs : 0f;
        Vector3 Mean(IEnumerable<int> triangles) => triangles.Aggregate(Vector3.Zero, (s, t) => s + its.Colour[t]) / triangles.Count();
        var off = Mean(spots.Select(i => its.Covered[i].Triangle)) - Mean(rim.Length > 0 ? rim : spots.Select(i => its.Covered[i].By));
        return (off * new Vector3(0.5f, 1f, 1f)).Length();
    }

    // The step that takes it along with what covers it; at rest the one that lays it under that.
    public static string Step(Model model, Finding f) => f.By.Length > 0 ? $"edit {model.Name} do=\"{(f.Clip.Length > 0 ? $"weights {Check.Listed(f.Faces, 400)} like={Check.Listed(f.By, 400)}" : $"tuck points {Check.Listed(f.Faces, 400)} behind {Check.Listed(f.By, 400)}")}\"" : "";

    private static Vector3 On(Skin skin, Vector3[] at, in Spot s) => On(skin, at, s.Triangle, s.U, s.V);
    private static Vector3 On(Skin skin, Vector3[] at, int t, float u, float v) => at[skin.Corners[t * 3]] is var a ? a + (at[skin.Corners[t * 3 + 1]] - a) * u + (at[skin.Corners[t * 3 + 2]] - a) * v : default;
    private static Vector3[] PlacesOf(Skin skin, Surface surface) => [.. skin.First.Select(i => surface.Vertices[i].Position)];
    private static Vector3 Normal(Skin skin, Vector3[] at, int t) => Vector3.Cross(at[skin.Corners[t * 3 + 1]] - at[skin.Corners[t * 3]], at[skin.Corners[t * 3 + 2]] - at[skin.Corners[t * 3]]);

    // Cloth: how much of its outline in the picture borders on what covered it. Rim: the triangles there, one for a pixel.
    private readonly record struct Shown(float Area, float Cloth, float Long, int[] Spots, float Stand, int[] Rim);

    // What a picture shows of what lay hidden, each patch by itself, where some of it stands out.
    // Null: one of them goes on where the picture is not drawn.
    private static List<Shown>? Shows(Layers its, MeshBacks.Picture p, Vector3[] at, Asking asks, bool[] left, Kind kind, Looking own)
    {
        var (fromX, fromY, toX, toY) = p.Part;
        bool Drawn(int x, int y) => x >= fromX && x <= toX && y >= fromY && y <= toY;
        var (those, starts, begin) = (asks.Those, asks.Starts, own.Begin);
        begin.Clear();
        for (var y = fromY; y <= toY; y++) for (var i = y * p.Width + fromX; i <= y * p.Width + toX; i++) if ((uint)p.Face[i] < (uint)starts.Length && starts[p.Face[i]] && !p.Back[i]) begin.Add(i);
        if (begin.Count == 0) return [];
        // Half of it has to stand out (Counts), and no more than these can: one that is larger is not gone after to its end, which is an arm's.
        var large = kind == Kind.Hidden ? int.MaxValue : begin.Count * 2;
        // Its spots are a centimetre wide: at rest the cloth begins that far from them.
        var (whole, wide) = (kind == Kind.Slit, kind == Kind.Rest ? (int)MathF.Ceiling(Fine * its.Skin.Size / p.Pixel) : 0);
        var (patches, spots, gone) = (new List<Shown>(), own.Marks(p.Width * p.Height), own.Gone);
        // A pixel is asked for when a patch comes to it.
        for (var y = fromY; y <= toY; y++) Array.Fill(spots, Unasked, y * p.Width + fromX, toX - fromX + 1);
        int Of(int i)
        {
            if (spots[i] != Unasked) return spots[i];
            var t = p.Face[i];
            if (t < 0 || t >= its.Skin.Count || p.Back[i] || (whole ? (asks.Of(t) & Asking.Skin) == 0 : (asks.Of(t) & Asking.Covers) != 0)) return spots[i] = None;
            var s = its.At(at, t, p.Place(i % p.Width, i / p.Width, p.Depth[i]));
            return spots[i] = whole ? s < 0 ? Skinned : left[s] ? Worn : s : s < 0 || left[s] ? None : s;
        }
        foreach (var first in begin)
        {
            if (Of(first) < 0 || !those[spots[first]]) continue;
            var (stand, cloth, all, stood, worn, last, dropped) = (new HashSet<int>(), new List<int>(), 0, 0, 0, -1, false);
            // What was taken is gone on from in that order.
            gone.Clear();
            Take(first);
            for (var next = 0; !dropped && next < gone.Count; next++)
            {
                var i = gone[next];
                var (x, y) = (i % p.Width, i / p.Width);
                foreach (var (u, v) in (ReadOnlySpan<(int, int)>)[(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)])
                {
                    if (dropped) break;
                    var n = v * p.Width + u;
                    if (u < 0 || v < 0 || u >= p.Width || v >= p.Height) { all++; continue; }
                    if (!Drawn(u, v)) return null;
                    if (Of(n) is >= 0 or Skinned or Worn) { Take(n); continue; }
                    dropped |= spots[n] == Dropped;
                    if (spots[n] is Taken or Dropped) continue;
                    all++;
                    for (var k = 0; k < wide && p.Face[n] >= 0 && p.Face[n] < its.Skin.Count && (asks.Of(p.Face[n]) & Asking.Skin) != 0 && u + (u - x) * k is >= 0 and var q && q < p.Width && v + (v - y) * k is >= 0 and var w && w < p.Height; k++)
                    {
                        if (!Drawn(q, w)) return null;
                        n = w * p.Width + q;
                    }
                    if (p.Face[n] >= 0 && p.Face[n] < its.Skin.Count && !(whole && p.Back[n]) && asks.IsCloth(p.Face[n])) cloth.Add(p.Face[n]);
                }
            }
            if (dropped)
            {
                // Whatever else of it is come to is of the same.
                foreach (var i in gone) spots[i] = Dropped;
                continue;
            }
            if (worn * 10 > gone.Count) continue;
            // As long as it is the way it is longest.
            var middle = Vector2.Zero;
            foreach (var i in gone) middle += new Vector2(i % p.Width, i / p.Width);
            middle /= gone.Count;
            var (xx, xy, yy) = (0.0, 0.0, 0.0);
            foreach (var i in gone)
            {
                var (x, y) = (i % p.Width - middle.X, i / p.Width - middle.Y);
                (xx, xy, yy) = (xx + x * x, xy + x * y, yy + y * y);
            }
            var (sin, cos) = MathF.SinCos(0.5f * MathF.Atan2(2f * (float)xy, (float)xx - (float)yy));
            var (least, most) = (float.MaxValue, float.MinValue);
            foreach (var i in gone)
            {
                var along = i % p.Width * cos + i / p.Width * sin;
                (least, most) = (MathF.Min(least, along), MathF.Max(most, along));
            }
            patches.Add(new Shown(gone.Count * p.Pixel * p.Pixel, (float)cloth.Count / Math.Max(all, 1), (most - least + 1f) * p.Pixel, [.. stand], (float)stood / gone.Count, [.. cloth]));

            void Take(int i)
            {
                if (spots[i] == Worn) worn++;
                if (spots[i] >= 0 && those[spots[i]])
                {
                    if (spots[i] != last) stand.Add(last = spots[i]);
                    stood++;
                }
                spots[i] = Taken;
                gone.Add(i);
                dropped |= gone.Count > large;
            }
        }
        return patches;
    }

    // What the pictures of some spots ask of a triangle, from whatever side.
    private sealed class Asking
    {
        public const uint Covers = 1, Clothing = 2, Own = 4, Skin = 8;       // its cloth covers one of them, it hangs together with what does, with one of them; it is of the layer of one
        private const uint Told = 16;

        public readonly bool[] Those, Starts;           // of a spot; of a triangle, that it has one
        private readonly HashSet<int> _covering, _pieces, _own, _skins;
        private readonly int[] _layer, _piece, _skin;
        private readonly byte[] _all;                   // of a triangle once it was asked for, by whichever thread: each finds the same

        public Asking(Layers its, HashSet<int> those, HashSet<int> covering, int[] layer)
        {
            (Those, Starts, _all, _covering, _layer, _piece, _skin) = (new bool[its.Covered.Length], new bool[its.Skin.Count], new byte[its.Skin.Count], covering, layer, its.Piece, its.Layer);
            foreach (var i in those) Those[i] = Starts[its.Covered[i].Triangle] = true;
            (_pieces, _own, _skins) = (those.Select(i => its.Piece[its.Covered[i].By]).ToHashSet(), those.Select(i => its.Piece[its.Covered[i].Triangle]).ToHashSet(), those.Select(i => its.Layer[its.Covered[i].Triangle]).ToHashSet());
        }

        public uint Of(int t)
        {
            if (_all[t] == 0) _all[t] = (byte)(Told | (_covering.Contains(_layer[t]) ? Covers : 0) | (_pieces.Contains(_piece[t]) ? Clothing : 0) | (_own.Contains(_piece[t]) ? Own : 0) | (_skins.Contains(_skin[t]) ? Skin : 0));
            return _all[t] & ~Told;
        }

        // Another colour of the same cloth is cloth too, a band at its hem.
        public bool IsCloth(int t) => Of(t) is var its && ((its & Covers) != 0 || (its & (Clothing | Own)) == Clothing);
    }

    // What a thread that looks at pictures writes into, taken up again by the next.
    private sealed class Looking
    {
        private const int Most = 24;
        private static readonly System.Collections.Concurrent.ConcurrentBag<Looking> Free = [];
        private int[] _marks = [];
        public MeshBacks.Scratch Scratch = null!;
        public readonly List<int> Reached = [], Begin = [], Gone = [];      // triangles of a picture; pixels a patch can begin at, and those of a patch

        // A number a pixel.
        public int[] Marks(int count) => _marks.Length < count ? _marks = new int[count] : _marks;

        public static Looking Take()
        {
            if (!Free.TryTake(out var one)) one = new Looking();
            one.Scratch = MeshBacks.Scratch.Take();
            return one;
        }

        public void Done()
        {
            Scratch.Done();
            if (Free.Count < Most) Free.Add(this);
        }
    }

    private const int None = -1, Taken = -2, Skinned = -3, Worn = -4, Unasked = -5, Dropped = -6;     // of a pixel: nothing of it, counted already, of its layer without a spot, over the cloth at rest too, not asked for yet, of a patch too large

    // Of some triangles in a pose, by their number: the box each is in, and the way it looks.
    private sealed class Bounds
    {
        public readonly Vector3[] Low, High, Way;

        public Bounds(Skin skin, Vector3[] at, int[] those)
        {
            (Low, High, Way) = (new Vector3[skin.Count], new Vector3[skin.Count], new Vector3[skin.Count]);
            Take(skin, at, those);
        }

        public void Take(Skin skin, Vector3[] at, int[] those)
        {
            foreach (var t in those)
            {
                var (a, b, c) = (at[skin.Corners[t * 3]], at[skin.Corners[t * 3 + 1]], at[skin.Corners[t * 3 + 2]]);
                (Low[t], High[t], Way[t]) = (Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)), Vector3.Cross(b - a, c - a));
            }
        }
    }

    // Which of a triangle's spots stand out: the cloth lies close behind them now, its front the same way.
    private static void Standing(Layers its, Vector3[] at, Bounds bounds, int t, int[] spots, int[] cloth, List<int> behind, List<int> which)
    {
        var skin = its.Skin;
        var way = Normal(skin, at, t);
        if (way.LengthSquared() < 1e-16f) return;
        (way, var up) = (-Vector3.Normalize(way), spots.Length > 0 && its.Covered[spots[0]].Up);
        var (a, b, c, reach) = (at[skin.Corners[t * 3]], at[skin.Corners[t * 3 + 1]], at[skin.Corners[t * 3 + 2]], Close * skin.Size);
        // All that the rays from it can meet.
        var (low, high, deep) = (Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)), way * reach);
        (low, high) = up ? (low - new Vector3(Deep * skin.Size), high + new Vector3(Deep * skin.Size)) : (Vector3.Min(low, low + deep), Vector3.Max(high, high + deep));
        behind.Clear();
        foreach (var o in cloth)
        {
            if (Vector3.GreaterThanAny(bounds.Low[o], high) || Vector3.LessThanAny(bounds.High[o], low) || !up && Vector3.Dot(bounds.Way[o], way) >= 0f) continue;
            behind.Add(o);
        }
        if (behind.Count == 0) return;
        if (up)
        {
            Span<bool> sunk = stackalloc bool[MostUp];
            Beneath(its, at, behind, spots, way, sunk);
            for (var i = 0; i < spots.Length; i++) if (sunk[i]) which.Add(spots[i]);
            return;
        }
        foreach (var i in spots)
        {
            var from = On(skin, at, its.Covered[i]);
            foreach (var o in behind) if (Hit(skin, at, o, from, way) is { } hit && hit.Far > Out * skin.Size && hit.Far < reach) { which.Add(i); break; }
        }
    }

    private static (float Far, float U, float V)? Hit(Skin skin, Vector3[] at, int t, Vector3 from, Vector3 way)
    {
        var a = at[skin.Corners[t * 3]];
        var (u, v) = (at[skin.Corners[t * 3 + 1]] - a, at[skin.Corners[t * 3 + 2]] - a);
        var p = Vector3.Cross(way, v);
        var det = Vector3.Dot(u, p);
        if (MathF.Abs(det) < 1e-12f) return null;
        var s = from - a;
        var x = Vector3.Dot(s, p) / det;
        var q = Vector3.Cross(s, u);
        var y = Vector3.Dot(way, q) / det;
        var far = Vector3.Dot(v, q) / det;
        return x < 0f || y < 0f || x + y > 1f || far <= 0f ? null : (far, x, y);
    }

    // What lies over what at rest: another layer, of another colour (else nobody sees it).
    private static Layers Read(Model model)
    {
        var skin = Skin.Of(model.Skeleton);
        var piece = Enumerable.Range(0, skin.Rest.Length).ToArray();
        int Root(int p) { while (piece[p] != p) p = piece[p] = piece[piece[p]]; return p; }
        for (var t = 0; t < skin.Count; t++) for (var e = 1; e < 3; e++) piece[Root(skin.Corners[t * 3 + e])] = Root(skin.Corners[t * 3]);
        int[] pieces = [.. Enumerable.Range(0, skin.Count).Select(t => Root(skin.Corners[t * 3]))];

        var (sources, faces) = (model.Whole.Mesh.Faces.ToArray(), model.Pose()[0].Faces!);
        static float Tone(MeshFace f) => f.CornerTones is { Length: > 0 } tones ? tones.Average() : f.Tone;
        bool Alike(int a, int b) => faces[a] < 0 || faces[b] < 0 || sources[faces[a]].Gradient == sources[faces[b]].Gradient && MathF.Abs(Tone(sources[faces[a]]) - Tone(sources[faces[b]])) < 0.06f;
        var (palette, surface) = (new Flat.Palette(model.Palette), model.Pose()[0]);
        Vector3[] colour = model.Palette is not { HasStops: true } ? [] : [.. Enumerable.Range(0, skin.Count).Select(t => palette.At((surface.Vertices[surface.Indices[t * 3]].TexCoord0 + surface.Vertices[surface.Indices[t * 3 + 1]].TexCoord0 + surface.Vertices[surface.Indices[t * 3 + 2]].TexCoord0) / 3f))];
        var fans = new List<int>[skin.Rest.Length];
        for (var c = 0; c < skin.Corners.Length; c++) (fans[skin.Corners[c]] ??= []).Add(c / 3);
        int[] Joined(Func<int, int, bool> one)
        {
            var its = Enumerable.Range(0, skin.Count).ToArray();
            int Top(int t) { while (its[t] != t) t = its[t] = its[its[t]]; return t; }
            foreach (var fan in fans)
                for (var i = 0; fan != null && i < fan.Count; i++)
                    for (var j = i + 1; j < fan.Count; j++) if (one(fan[i], fan[j])) its[Top(fan[i])] = Top(fan[j]);
            for (var t = 0; t < its.Length; t++) its[t] = Top(t);
            return its;
        }
        var layer = Joined(Alike);
        var sheet = Joined((a, b) => Alike(a, b) && (faces[a] < 0 || faces[b] < 0 || sources[faces[a]].Plane == sources[faces[b]].Plane));
        bool Touch(int a, int b) { for (var i = 0; i < 9; i++) if (skin.Corners[a * 3 + i / 3] == skin.Corners[b * 3 + i % 3]) return true; return false; }

        // Triangles by the cells they reach into.
        var reach = Close * skin.Size;
        // No face over more than some cells: a floor is one face.
        var longest = 0f;
        for (var t = 0; t < skin.Corners.Length; t += 3)
            for (var e = 0; e < 3; e++) longest = MathF.Max(longest, Vector3.Distance(skin.Rest[skin.Corners[t + e]], skin.Rest[skin.Corners[t + (e + 1) % 3]]));
        var cell = MathF.Max(reach, longest / 16f);
        (int, int, int) Of(Vector3 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
        var cells = new Dictionary<(int, int, int), List<int>>();
        for (var t = 0; t < skin.Count; t++)
        {
            var (a, b, c) = (skin.Rest[skin.Corners[t * 3]], skin.Rest[skin.Corners[t * 3 + 1]], skin.Rest[skin.Corners[t * 3 + 2]]);
            var (low, high) = (Of(Vector3.Min(a, Vector3.Min(b, c))), Of(Vector3.Max(a, Vector3.Max(b, c))));
            for (var x = low.Item1; x <= high.Item1; x++) for (var y = low.Item2; y <= high.Item2; y++) for (var z = low.Item3; z <= high.Item3; z++)
                if (cells.TryGetValue((x, y, z), out var there)) there.Add(t); else cells[(x, y, z)] = [t];
        }
        var (cut, start) = (new int[skin.Count], new int[skin.Count + 1]);
        for (var t = 0; t < skin.Count; t++)
        {
            var (a, b, c) = (skin.Rest[skin.Corners[t * 3]], skin.Rest[skin.Corners[t * 3 + 1]], skin.Rest[skin.Corners[t * 3 + 2]]);
            var most = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
            cut[t] = skin.Fair(t) ? Math.Clamp((int)MathF.Ceiling(most / (Fine * skin.Size)), 1, Cuts) : 0;
            start[t + 1] = start[t] + cut[t] * cut[t] * 2;
        }
        var rest = new Bounds(skin, skin.Rest, [.. Enumerable.Range(0, skin.Count)]);
        // What may lie that way from a triangle, on another layer and turned as it is: asked once for all its spots.
        using var beside = new ThreadLocal<(int Of, float Side, bool Sheets, List<int> Which)>(() => (-1, 0f, false, []));
        List<int> Beside(int t, Vector3 normal, float side, bool sheets)
        {
            var (of, was, kind, which) = beside.Value;
            if (of == t && was == side && kind == sheets) return which;
            which.Clear();
            var (deep, spare) = (normal * side * reach, new Vector3(skin.Size * 1e-5f));
            var (least, most) = (Vector3.Min(rest.Low[t], rest.Low[t] + deep) - spare, Vector3.Max(rest.High[t], rest.High[t] + deep) + spare);
            var (low, high) = (Of(least), Of(most));
            for (var x = low.Item1; x <= high.Item1; x++) for (var y = low.Item2; y <= high.Item2; y++) for (var z = low.Item3; z <= high.Item3; z++)
                foreach (var o in cells.GetValueOrDefault((x, y, z)) ?? [])
                    if (!Vector3.GreaterThanAny(rest.Low[o], most) && !Vector3.LessThanAny(rest.High[o], least) && Vector3.Dot(rest.Way[o], normal) is > 0f and var turned
                        && (sheets ? sheet[t] != sheet[o] && turned > 0.8f * rest.Way[o].Length() : !Alike(t, o)) && !Touch(t, o)) which.Add(o);
            // One is in more cells than one.
            which.Sort();
            var count = 0;
            for (var i = 0; i < which.Count; i++) if (i == 0 || which[i] != which[count - 1]) which[count++] = which[i];
            which.RemoveRange(count, which.Count - count);
            beside.Value = (t, side, sheets, which);
            return which;
        }
        // The nearest layer that way from a place on a triangle, turned as it is.
        Spot? Next(int t, float u, float v, Vector3 normal, float side, bool sheets = false)
        {
            var (from, way, nearest, found) = (On(skin, skin.Rest, t, u, v), normal * side, sheets ? Shallow * skin.Size : reach, (Spot?)null);
            foreach (var o in Beside(t, normal, side, sheets))
                if (Hit(skin, skin.Rest, o, from, way) is { } hit && hit.Far < nearest) (nearest, found) = (hit.Far, new Spot(t, u, v, o, side < 0f));
            return found;
        }
        var covered = new Spot?[start[^1]];
        void Each(Action<int, int, float, float, Vector3> spot) => Parallel.For(0, skin.Count, Skin.Quarter, t =>
        {
            var (n, normal) = (cut[t], Normal(skin, skin.Rest, t));
            if (n == 0 || normal.LengthSquared() < 1e-16f) return;
            normal = Vector3.Normalize(normal);
            for (var i = 0; i < n; i++)
                for (var j = 0; i + j < n; j++)
                    foreach (var upper in (ReadOnlySpan<bool>)[false, true])
                        if (!upper || i + j < n - 1) spot(start[t] + Cell(n, i, j, upper), t, (i + (upper ? 2f : 1f) / 3f) / n, (j + (upper ? 2f : 1f) / 3f) / n, normal);
        });
        // A thumb over its palm is no cloth: one goes into it by a side that faces the palm, and it is a limb thick. A lining lies on its cloth.
        bool Limb(int t, float u, float v, Vector3 normal, int by)
        {
            if (pieces[t] != pieces[by] || Hit(skin, skin.Rest, by, On(skin, skin.Rest, t, u, v), normal) is not { } top) return false;
            var from = On(skin, skin.Rest, t, u, v);
            var (low, high) = (Of(Vector3.Min(from, from + normal * reach)), Of(Vector3.Max(from, from + normal * reach)));
            for (var x = low.Item1; x <= high.Item1; x++) for (var y = low.Item2; y <= high.Item2; y++) for (var z = low.Item3; z <= high.Item3; z++)
                foreach (var o in cells.GetValueOrDefault((x, y, z)) ?? [])
                    if (pieces[o] == pieces[by] && !Touch(t, o) && Vector3.Dot(Normal(skin, skin.Rest, o), normal) < 0f && Hit(skin, skin.Rest, o, from, normal) is { } hit && top.Far - hit.Far > Fine * skin.Size) return true;
            return false;
        }
        Each((at, t, u, v, normal) => covered[at] = Next(t, u, v, normal, 1f) is { } spot && !Limb(t, u, v, normal, spot.By) ? spot : null);

        // What lies on another layer although all round it its own goes under that: it is through at rest. A patch or a buckle on a cloth has nothing of itself under it.
        var fine = 1.5f * Fine * skin.Size;
        (int, int, int) Small(Vector3 p) => ((int)MathF.Floor(p.X / fine), (int)MathF.Floor(p.Y / fine), (int)MathF.Floor(p.Z / fine));
        var under = new Dictionary<(int, int, int), HashSet<(int Layer, int By)>>();
        var beneath = new Spot?[start[^1]];
        Each((at, t, u, v, normal) => beneath[at] = Next(t, u, v, normal, 1f, true));
        foreach (var spot in beneath.OfType<Spot>())
        {
            var key = Small(On(skin, skin.Rest, spot));
            if (!under.TryGetValue(key, out var its)) under[key] = its = [];
            its.Add((sheet[spot.Triangle], sheet[spot.By]));
        }
        bool GoesUnder(Vector3 p, int own, int by)
        {
            var (x, y, z) = Small(p);
            for (var i = 0; i < 27; i++) if (under.TryGetValue((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1), out var its) && its.Contains((own, by))) return true;
            return false;
        }
        var some = under.Values.SelectMany(u => u).Select(u => u.Layer).ToHashSet();
        var lying = new Spot?[covered.Length];
        Each((at, t, u, v, normal) =>
        {
            if (covered[at] == null && beneath[at] == null && some.Contains(sheet[t]) && Next(t, u, v, normal, -1f, true) is { } on && GoesUnder(On(skin, skin.Rest, t, u, v), sheet[t], sheet[on.By])) lying[at] = on;
        });
        var buried = new Dictionary<(int, int), (int Out, int In)>();
        void Count(Spot?[] spots, int o, int n) { for (var i = 0; i < spots.Length; i++) if (spots[i] is { } q) { var key = (sheet[q.Triangle], sheet[q.By]); var was = buried.GetValueOrDefault(key); buried[key] = (was.Item1 + o, was.Item2 + n); } }
        Count(beneath, 0, 1);
        Count(lying, 1, 0);
        for (var i = 0; i < covered.Length; i++) covered[i] ??= lying[i];
        // Out of the hem: what is near enough to a covered spot of its own layer that the cloth may slide over it.
        var slides = Slides * skin.Size;
        (int, int, int) Wide(Vector3 p) => ((int)MathF.Floor(p.X / slides), (int)MathF.Floor(p.Y / slides), (int)MathF.Floor(p.Z / slides));
        var hems = new Dictionary<((int, int, int), int), List<(Vector3 At, int By)>>();
        foreach (var spot in covered.OfType<Spot>().Where(s => !s.Out))
        {
            var (key, p) = ((Wide(On(skin, skin.Rest, spot)), layer[spot.Triangle]), On(skin, skin.Rest, spot));
            if (!hems.TryGetValue(key, out var those)) hems[key] = those = [];
            if (!those.Exists(o => Vector3.DistanceSquared(o.At, p) < 0.04f * slides * slides)) those.Add((p, spot.By));
        }
        var bare = new Spot?[covered.Length];
        Each((at, t, u, v, _) =>
        {
            if (covered[at] != null) return;
            var (p, nearest, by) = (On(skin, skin.Rest, t, u, v), slides, -1);
            var (x, y, z) = Wide(p);
            for (var i = 0; i < 27; i++)
                foreach (var (o, over) in hems.GetValueOrDefault(((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1), layer[t])) ?? [])
                    if (Vector3.Distance(o, p) is var far && far < nearest) (nearest, by) = (far, over);
            if (by >= 0) bare[at] = new Spot(t, u, v, by, Bare: true);
        });
        for (var i = 0; i < covered.Length; i++) covered[i] ??= bare[i];
        var (all, index) = (new List<Spot>(), new int[covered.Length]);
        for (var i = 0; i < covered.Length; i++)
            if (covered[i] is { } spot) { index[i] = all.Count; all.Add(spot); } else index[i] = -1;
        return new Layers
        {
            Skin = skin, Colour = colour, Covered = [.. all], Layer = layer, Sheet = sheet, Buried = buried, File = model.Place, Piece = pieces, Cut = cut, First = start, Index = index, Of = Enumerable.Range(0, skin.Count).GroupBy(t => layer[t]).ToDictionary(g => g.Key, g => g.ToArray()),
            Parts = Enumerable.Range(0, skin.Count).GroupBy(t => pieces[t]).ToDictionary(g => g.Key, g => g.ToArray()),
        };
    }

    private static Dictionary<int, int> Together(Skin skin, Spot[] covered, int[] which)
    {
        var (first, of) = (new Dictionary<int, int>(), which.ToDictionary(i => i, i => i));
        int Root(int i) { while (of[i] != i) i = of[i] = of[of[i]]; return i; }
        foreach (var i in which)
            for (var e = 0; e < 3; e++)
                if (first.TryGetValue(skin.Corners[covered[i].Triangle * 3 + e], out var other)) of[Root(i)] = Root(other); else first[skin.Corners[covered[i].Triangle * 3 + e]] = i;
        return which.ToDictionary(i => i, Root);
    }
}
