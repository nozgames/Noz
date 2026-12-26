//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A strap whose edge goes down into the shoulder in a roll: the body comes through beside it, open to one side, and no ray from the body meets the
//  strap, for it stands on edge by then. So it is asked the other way round too: a spot of what covers something, out at rest, that has the front of what
//  it covered over it. What one sees of that is a notch: the body where the strap is right behind it, with the strap beside it.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Under
{
    private const float Between = 0.022f;               // of the height, 4 cm: so far from a notch the strap goes on, on either side of it
    private const float Plain = 10f;                    // px
    private const float Deep = 0.011f;                  // 2 cm: so far under the skin a spot of the cloth is looked for; what stands on edge has some there
    private const int MostUp = (Cuts + 1) / 2 * ((Cuts + 1) / 2);   // spots of a triangle of what covers
    private const int Moments = 3;                      // of a place: the frames in which most of it is under

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Model, Layers> Over = [];

    // Which layer lies over which. Of a strap and the body more of the body is under the strap than of the strap, whose edges go into it, under the body: a strap between
    // two parts of the body is no body between two parts of a strap.
    private static HashSet<(int Cloth, int Skin)> Pairs(Layers its)
    {
        var count = new Dictionary<(int, int), float>();
        foreach (var s in its.Covered)
            if (!s.Out && !s.Bare) CollectionsMarshal.GetValueRefOrAddDefault(count, (its.Piece[s.By], its.Piece[s.Triangle]), out _) += its.Skin.Area(its.Skin.Rest, s.Triangle) / MathF.Max(its.Cut[s.Triangle] * its.Cut[s.Triangle], 1);
        // Two colours of one piece are left out: none is worn over the other.
        return [.. its.Covered.Where(s => !s.Out && !s.Bare && its.Piece[s.By] != its.Piece[s.Triangle] && count[(its.Piece[s.By], its.Piece[s.Triangle])] > 2f * count.GetValueOrDefault((its.Piece[s.Triangle], its.Piece[s.By]))).Select(s => (its.Layer[s.By], its.Layer[s.Triangle]))];
    }

    // The spots of all that covers something, out at rest.
    private static Layers Covering(Layers its)
    {
        var skin = its.Skin;
        var spots = new List<Spot>();
        var pairs = Pairs(its);
        // Half as fine as what is covered: they say where to look, and the picture says what is there.
        int[] cut = [.. its.Cut.Select(c => (c + 1) / 2)];
        foreach (var t in its.Covered.Where(s => s is { Out: false, Bare: false } && pairs.Contains((its.Layer[s.By], its.Layer[s.Triangle]))).Select(s => s.By).Distinct().Order())
            for (var (n, i) = (its.Skin.Fair(t) ? Math.Max(cut[t], 1) : 0, 0); i < n; i++)
                for (var j = 0; i + j < n; j++)
                    foreach (var upper in (ReadOnlySpan<bool>)[false, true])
                        if (!upper || i + j < n - 1) spots.Add(new Spot(t, (i + (upper ? 2f : 1f) / 3f) / n, (j + (upper ? 2f : 1f) / 3f) / n, t, Up: true));
        return its.With([.. spots], cut, Mix(its.File, 77));
    }

    private static void Sunk(Model model, Layers its, IReadOnlyList<(string Name, Take Take)> takes, (Vector3 From, float Scale)[] from, Near? only, float? alone, List<Finding> found)
    {
        if (takes.Count == 0) return;
        var up = Over.GetValue(model, _ => Covering(its));
        var (skin, spots) = (up.Skin, up.Covered);
        if (spots.Length == 0) return;
        // What each cloth lies over: a layer's layers.
        var below = Pairs(its).GroupBy(p => p.Cloth).ToDictionary(g => g.Key, g => g.SelectMany(p => its.Of[p.Skin]).ToArray());
        Vector3 Middle(int t) => On(skin, skin.Rest, t, 1f / 3f, 1f / 3f);
        float Round(int t) => Enumerable.Range(0, 3).Max(e => Vector3.Distance(Middle(t), skin.Rest[skin.Corners[t * 3 + e]]));
        var still = model.Pose();
        (int Triangle, int[] Spots)[] all = [.. Enumerable.Range(0, spots.Length).GroupBy(i => spots[i].Triangle).Select(g => (g.Key, g.ToArray()))];
        var lists = Art.Together.Of(all.Length, i =>
        {
            var (t, reach) = (all[i].Triangle, Round(all[i].Triangle) + Slides * skin.Size);
            return Array.FindAll(below[its.Layer[t]], o => Vector3.Distance(Middle(t), Middle(o)) < reach + Round(o));
        });
        var near = Enumerable.Range(0, all.Length).ToDictionary(i => all[i].Triangle, i => lists[i]);
        // One that is under at rest is meant to be, or `rest` tells it.
        var lies = PlacesOf(skin, still[0]);
        var (lying, gone) = (new Bounds(skin, lies, [.. near.Values.SelectMany(n => n).Distinct()]), new List<int>());
        foreach (var (t, own) in all) Standing(up, lies, lying, t, own, near[t], [], gone);
        var under = gone.ToHashSet();
        all = [.. all.Select(u => (u.Triangle, Array.FindAll(u.Spots, i => !under.Contains(i)))).Where(u => u.Item2.Length > 0)];
        var frames = Standing(up, takes, all, near).SelectMany(e => e).Where(f => alone == null || f.Frame == alone).ToArray();
        if (frames.Length == 0) return;

        var place = Together(skin, spots, [.. frames.SelectMany(f => f.Which).Distinct()]);
        bool Asks(int i) => only == null || only.Has(still[0].Faces![spots[i].Triangle]) || near[spots[i].Triangle].Any(o => only.Has(still[0].Faces![o]));
        var asked = place.Where(p => Asks(p.Key)).Select(p => p.Value).ToHashSet();
        var best = new Dictionary<int, List<(float Area, int Frame)>>();
        for (var f = 0; f < frames.Length; f++)
            foreach (var group in frames[f].Which.GroupBy(i => place[i]))
            {
                if (!asked.Contains(group.Key)) continue;
                if (!best.TryGetValue(group.Key, out var of)) best[group.Key] = of = [];
                of.Add((group.Sum(i => skin.Area(skin.Rest, spots[i].Triangle) / MathF.Max(up.Cut[spots[i].Triangle] * up.Cut[spots[i].Triangle], 1)), f));
            }
        // Of each place its moments, all of them side by side.
        (int Place, int Frame)[] looks = [.. best.Where(b => b.Value.Exists(v => v.Area > 0.5f * Slit * skin.Size * skin.Size)).SelectMany(b => b.Value.GroupBy(v => frames[v.Frame].Take).Select(g => g.MaxBy(v => v.Area))
            .OrderBy(v => takes[frames[v.Frame].Take].Name == TestPoses.Called).ThenByDescending(v => v.Area).Take(Moments).Select(v => (b.Key, v.Frame)))];
        var seen = new Finding?[looks.Length];
        Parallel.For(0, looks.Length, Skin.Quarter, n =>
        {
            var (t, frame, which) = frames[looks[n].Frame];
            var surfaces = model.Pose(takes[t].Take, frame / takes[t].Take.Fps);
            if (Notch(up, surfaces, PlacesOf(skin, surfaces[0]), [.. which.Where(i => place[i] == looks[n].Place)], near, from) is not { } one) return;
            (one.Clip, one.Frame, seen[n]) = (takes[t].Name, frame, one);
        });
        Finding[] others = [.. found];
        foreach (var one in Enumerable.Range(0, looks.Length).Where(n => seen[n] != null).GroupBy(n => looks[n].Place))
        {
            var most = one.Select(n => seen[n]!).OrderByDescending(f => f.Share).ThenByDescending(f => f.Area).First();
            // What is told already stands for it.
            if (!Array.Exists(others, o => o.Clip.Length > 0 && Vector3.Distance(o.At, most.At) < Slides * skin.Size)) found.Add(most);
        }
    }

    // What one sees of a notch: the triangles by their place among those its pictures reach.
    private sealed record Notched(float Area, float Share, float Long, Vector3 From, Vector3 Seen, int[] Skins, int[] Rim)
    {
        public static readonly Notched None = new(0f, 0f, 0f, default, default, [], []);
    }

    // The largest one sees from any side, in a pose. Kept by all that its pictures are made of: an edit elsewhere leaves it.
    private static Finding? Notch(Layers up, List<Surface> surfaces, Vector3[] at, int[] those, Dictionary<int, int[]> near, (Vector3 From, float Scale)[] from)
    {
        var (skin, spots) = (up.Skin, up.Covered);
        int[] sunk = [.. those.Select(i => spots[i].Triangle).Distinct()];
        var middle = those.Aggregate(Vector3.Zero, (s, i) => s + On(skin, at, spots[i])) / those.Length;
        var reach = those.Max(i => Vector3.Distance(middle, On(skin, at, spots[i]))) + 0.02f * skin.Size;
        var size = Math.Clamp((int)(reach * 2f / (0.0012f * skin.Size)), 60, Size / 2);
        var picture = Breaks.Flat(surfaces);
        var starts = new bool[skin.Count];
        foreach (var t in sunk) foreach (var o in near[t]) starts[o] = true;
        // A strap's side is of another tone than its top, and as much of it.
        var (layers, pieces, own) = (sunk.Select(t => up.Layer[t]).ToHashSet(), sunk.Select(t => up.Piece[t]).ToHashSet(), sunk.SelectMany(t => near[t]).Select(o => up.Piece[o]).ToHashSet());
        bool IsCloth(int t) => layers.Contains(up.Layer[t]) || pieces.Contains(up.Piece[t]) && !own.Contains(up.Piece[t]);
        int[] cloth = [.. pieces.SelectMany(p => up.Parts[p]).Where(t => IsCloth(t) && Enumerable.Range(0, 3).Any(e => Vector3.Distance(at[skin.Corners[t * 3 + e]], middle) < reach + Close * skin.Size))];
        var reached = new List<int>();
        picture.Reached([.. from.Select(f => f.From)], size, middle, reach, reached);
        var key = Mix(Mix(Bits(middle), new UInt128((ulong)size, BitConverter.SingleToUInt32Bits(reach))), BitConverter.SingleToUInt32Bits(skin.Size));
        key = Mix(key, Mix(Bits(picture.Extent.Low), Bits(picture.Extent.High)));
        foreach (var (e, scale) in from) key = Mix(Mix(key, Bits(e)), BitConverter.SingleToUInt32Bits(scale));
        var isCloth = cloth.ToHashSet();
        foreach (var t in reached)
        {
            var (a, b, c) = picture.CornersOf(t);
            key = Mix(Mix(Mix(key, Bits(a)), Bits(b)), Bits(c));
            if (t < skin.Count) key = Mix(Mix(key, Coloured(up, t)), (starts[t] ? 1ul : 0ul) + (isCloth.Contains(t) ? 2ul : 0ul) + (IsCloth(t) ? 4ul : 0ul) + (surfaces[0].Faces![t] >= 0 ? 8ul : 0ul));
        }
        var its = NoZ.Art.Kept.Get("notch", key, () => Seen(), n => 100 + 4 * (n.Skins.Length + n.Rim.Length));
        if (its.Skins.Length == 0) return null;
        int[] skins = [.. its.Skins.Select(i => reached[i])];
        int[] Faces(IEnumerable<int> triangles) => [.. triangles.Select(t => surfaces[0].Faces![t]).Where(f => f >= 0).Distinct().Order()];
        var found = new Finding { What = What, Area = its.Area, Share = its.Share, From = its.From, At = skins.Aggregate(Vector3.Zero, (s, t) => s + On(skin, skin.Rest, t, 1f / 3f, 1f / 3f)) / skins.Length, Seen = its.Seen, Long = its.Long, Wide = its.Area / its.Long, Faces = Faces(skins), By = Faces(its.Rim.Select(i => reached[i])) };
        return found.Faces.Length > 0 ? found : null;

        Notched Seen()
        {
            using var spent = Spent.On(Spent.Notched);
            var scratch = new MeshBacks.Scratch();
            var most = Notched.None;
            foreach (var (e, scale) in from)
            {
                if (picture.Draw(e, size, middle, reach, starts, (int)(Between * skin.Size * size / (reach * 2f)) + 1, scratch) is not { } p) continue;
                var (wide, high, span) = (p.Part.ToX - p.Part.FromX + 1, p.Part.ToY - p.Part.FromY + 1, (int)(Between * skin.Size / p.Pixel));
                int At(int i) => (p.Part.FromY + i / wide) * p.Width + p.Part.FromX + i % wide;
                Vector3 Place(int i) => p.Place(p.Part.FromX + i % wide, p.Part.FromY + i / wide, p.Depth[At(i)]);
                var shown = new bool[wide * high];              // the cloth
                for (var i = 0; i < shown.Length; i++) shown[i] = p.Face[At(i)] is >= 0 and var t && t < skin.Count && !p.Back[At(i)] && IsCloth(t);
                // Between two parts of it, whichever way: beside a rim that goes straight there is cloth on one side alone.
                bool Reaches(int i, int dx, int dy)
                {
                    var (x, y) = (i % wide, i / wide);
                    for (var n = 1; n <= span; n++) if (x + dx * n is var u && y + dy * n is var v && (u < 0 || v < 0 || u >= wide || v >= high)) return false; else if (shown[v * wide + u]) return true;
                    return false;
                }
                bool Amidst(int i) => Reaches(i, 1, 0) && Reaches(i, -1, 0) || Reaches(i, 0, 1) && Reaches(i, 0, -1) || Reaches(i, 1, 1) && Reaches(i, -1, -1) || Reaches(i, 1, -1) && Reaches(i, -1, 1);
                var faces = Array.FindAll(cloth, t => Vector3.Dot(Normal(skin, at, t), e) > 0f);
                var through = new bool[wide * high];
                for (var i = 0; i < through.Length; i++)
                {
                    if (shown[i] || p.Face[At(i)] is not (>= 0 and var f) || f >= starts.Length || !starts[f] || p.Back[At(i)] || !Amidst(i)) continue;
                    var place = Place(i);
                    foreach (var t in faces) if (Hit(skin, at, t, place, -e) is { } hit && hit.Far > Out * skin.Size && hit.Far < Close * skin.Size) { through[i] = true; break; }
                }
                for (var start = 0; start < through.Length; start++)
                {
                    if (!through[start]) continue;
                    var (patch, rim, next) = (new List<int>(), new List<int>(), new Stack<int>([start]));
                    through[start] = false;
                    while (next.TryPop(out var i))
                    {
                        patch.Add(i);
                        var (x, y) = (i % wide, i / wide);
                        foreach (var (u, v) in (ReadOnlySpan<(int, int)>)[(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)])
                        {
                            if (u < 0 || v < 0 || u >= wide || v >= high) continue;
                            var n = v * wide + u;
                            if (shown[n]) rim.Add(p.Face[At(n)]);
                            if (!through[n]) continue;
                            through[n] = false;
                            next.Push(n);
                        }
                    }
                    var area = patch.Count * p.Pixel * p.Pixel;
                    var share = area * scale * scale;
                    if (area < Slit * skin.Size * skin.Size || rim.Count == 0 || (scale > 0f ? MathF.Sqrt(share) * 1080f < Plain : area < 1e-4f * skin.Size * skin.Size)) continue;
                    if (most.Area > 0f && (scale > 0f ? share <= most.Share : area <= most.Area)) continue;
                    int[] bare = [.. patch.Select(i => p.Face[At(i)])];
                    if (Unalike(up, bare, [.. rim]) < Differs) continue;
                    var length = MathF.Max(patch.Max(i => i % wide) - patch.Min(i => i % wide), patch.Max(i => i / wide) - patch.Min(i => i / wide)) * p.Pixel + p.Pixel;
                    int[] Places(IEnumerable<int> triangles) => [.. triangles.Select(t => reached.BinarySearch(t)).Where(i => i >= 0)];
                    most = new Notched(area, share, length, e, patch.Aggregate(Vector3.Zero, (s, i) => s + Place(i)) / patch.Count, Places(bare), Places(rim.Distinct()));
                }
            }
            return most;
        }
    }

    // The spots of a cloth's triangle that have a triangle of the skin over them, the way the skin faces: a strap that stands on edge has nothing over it the
    // way it faces itself. inward: of the cloth. The far side of a wrist is not over the strap on this side.
    private static void Beneath(Layers its, Vector3[] at, List<int> over, int[] spots, Vector3 inward, Span<bool> under)
    {
        var skin = its.Skin;
        Span<Vector3> places = stackalloc Vector3[spots.Length];
        var middle = Vector3.Zero;
        for (var i = 0; i < spots.Length; i++)
        {
            var place = On(skin, at, its.Covered[spots[i]]);
            places[i] = place;
            middle += place / spots.Length;
        }
        var wide = 0f;
        for (var i = 0; i < places.Length; i++) wide = MathF.Max(wide, Vector3.Distance(places[i], middle));
        foreach (var t in over)
        {
            var way = Normal(skin, at, t);
            if (way.LengthSquared() < 1e-16f) continue;
            way = Vector3.Normalize(way);
            // How far it is over them says it for nearly all.
            var (a, low, deep) = (at[skin.Corners[t * 3]], Out * skin.Size, Deep * skin.Size);
            if (Vector3.Dot(way, inward) >= 0.3f || Vector3.Dot(a - middle, way) is var far && (far < low - wide || far > deep + wide)) continue;
            for (var i = 0; i < places.Length; i++)
                if (!under[i] && Vector3.Dot(a - places[i], way) is var high && high > low && high < deep && Hit(skin, at, t, places[i], way) != null) under[i] = true;
        }
    }

    private static float Unalike(Layers its, int[] skins, int[] cloth)
    {
        if (its.Colour.Length == 0) return Differs;
        Vector3 Mean(int[] triangles) => triangles.Aggregate(Vector3.Zero, (s, t) => s + its.Colour[t]) / triangles.Length;
        return ((Mean(skins) - Mean(cloth)) * new Vector3(0.5f, 1f, 1f)).Length();
    }
}
