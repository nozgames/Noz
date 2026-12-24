//
//  `arms check`'s hold rows `thumb end`, `outline`, `index` and `outline back`: how the firing hand looks to the
//  player (README "First-person arms", "The hold"). The hold's other rows ask where the thumb is and pass a
//  thick one lying across the grip, its broad side to the eye and its outline in steps: jagged, the
//  fingers fat and lumpy.
//
//  Drawn from the player's camera at rest; a thumb he sees next to nothing of has no rows. `thumb end` is how wide
//  the last third of the thumb's two end bones looks, in millimetres at its distance (a finger tapers). `outline` is how far
//  the edge of thumb and web turns to and fro, in degrees, over what the way round it needs. `index` is how wide the hand
//  is across the index's first bone, and `outline back` the edge of index, back of the hand and the knuckles behind it.
//

using System.Numerics;
using MeshConvert.Rig;

namespace MeshConvert.Arms;

public static class ArmsThumb
{
    public const float End = 21, Outline = 80, IndexWide = 30, OutlineBack = 100;     // mm, degrees
    private const float Seen = 100;                     // mm2
    private const float Step = 0.0012f;                 // m: a step in the outline smaller than this isn't seen
    private const float Behind = 0.002f;                // m: what covers the hand by more than this makes the edge its own
    private const byte Thumb = 1, Web = 2, Arm = 3, Else = 4, Index = 5, Back = 6;   // Back: the rest of the hand

    private static readonly (int X, int Y)[] Ways = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)];

    public static List<HoldRow> Clip(ArmsScene scene, string name, GameClip clip, Action<string>? trace = null)
    {
        var pose = scene.Skin(clip.World(0));
        var (matrix, fov) = ArmsView.Of(scene, "eye", pose);
        const int wide = ArmsLight.Wide, high = ArmsLight.High;
        var focal = high * 0.5f / MathF.Tan(fov * MathF.PI / 360f);
        var bones = scene.Right.Fingers[0];
        var away = -Vector3.Transform(pose.World[bones[1]].Translation, matrix).Z;
        if (away < 0.02f) return [];
        var mm = 1000 * away / focal;
        var (map, depth) = ArmsLight.Map(scene, pose, matrix, focal, 0, 0, wide, high, t =>
        {
            if (t >= scene.ArmTris || ArmsView.SideOf(scene, scene.Tris[t].A) != 2) return Else;
            var (a, b, c, _) = scene.Tris[t];
            int thumb = 0, web = 0, index = 0, hand = 0;
            foreach (var v in new[] { a, b, c })
            {
                var on = scene.Weights[v].MaxBy(w => w.W).Bone;
                if (on == bones[1] || on == bones[2]) thumb++;
                else if (on == bones[0]) web++;
                else if (on == scene.Right.Fingers[1][0]) index++;
                else if (on == scene.Right.Hand || scene.Right.Fingers.Any(f => f.Contains(on))) hand++;
            }
            return thumb >= 2 ? Thumb : thumb + web >= 2 ? Web : index >= 2 ? Index : thumb + web + index + hand >= 2 ? Back : Arm;
        });
        Vector2 Screen(int bone)
        {
            var q = Vector3.Transform(pose.World[bone].Translation, matrix);
            return new(wide * 0.5f - q.X / q.Z * focal, high * 0.5f + q.Y / q.Z * focal);
        }
        var (thumb, long1, tip) = Widths(Thumb, Screen(bones[1]));
        if (thumb.Length == 0) return [];
        var index = Finger();
        trace?.Invoke(FormattableString.Invariant($"{name} right: thumb long {long1:0.0} mm in the picture, wide {Said(thumb)}"));
        trace?.Invoke(FormattableString.Invariant($"{name} right: index wide {Said(index)}"));
        var path = Round();
        var (turns, line) = Edge(p => p is Thumb or Web);
        trace?.Invoke(FormattableString.Invariant($"{name} right: outline {turns:0} degrees: {string.Join(" ", line.Select(p => $"{p.X:0},{p.Y:0}"))}"));
        var (steps, side) = Edge(p => p is Index or Back);
        trace?.Invoke(FormattableString.Invariant($"{name} right: outline back {steps:0} degrees: {string.Join(" ", side.Select(p => $"{p.X:0},{p.Y:0}"))}"));
        var end = thumb[^(thumb.Length / 3)..].Average();
        HoldRow Row(string what, float value, float limit, Vector2 at) => new()
        {
            Clip = name, Side = "right", What = what, Value = value, Limit = limit, Level = value > limit ? "fail" : "pass",
            Where = FormattableString.Invariant($"at {at.X:0},{at.Y:0} of 1920x1080"),
        };
        var rows = new List<HoldRow> { Row("thumb end", end, End, tip), Row("outline", turns, Outline, line[line.Count / 2]) };
        if (index.Length > 0) rows.Add(Row("index", index.Average(), IndexWide, Screen(scene.Right.Fingers[1][1])));
        if (side.Count > 2) rows.Add(Row("outline back", steps, OutlineBack, side[side.Count / 2]));
        return rows;

        // The index's first bone as he sees it: how wide the hand is square across it, from a quarter of the way out of the
        // knuckle to the middle joint; mm.
        float[] Finger()
        {
            Vector2 a = Screen(scene.Right.Fingers[1][0]), b = Screen(scene.Right.Fingers[1][1]);
            var d = b - a;
            if (d.Length() * mm < 5) return [];              // he looks straight down it
            var across = Vector2.Normalize(new Vector2(-d.Y, d.X));
            var wides = new List<float>();
            for (var t = 0.25f; t <= 1; t += 0.05f)
            {
                var mid = a + d * t;
                var run = 0;
                foreach (var way in new[] { across, -across })
                    for (var q = mid; Hand(q); q += way) run++;
                if (run > 0) wides.Add((run - 1) * mm);
            }
            return [.. wides];
        }

        bool Hand(Vector2 q) => q.X >= 0 && q.Y >= 0 && q.X < wide && q.Y < high && map[(int)q.Y * wide + (int)q.X] is Index or Back;

        static string Said(float[] widths) => string.Join(" ", widths.Select(w => w.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));

        // A part's long way in the picture, away from its root, and how wide it is in twelve cuts along it; mm.
        (float[] Wide, float Long, Vector2 Tip) Widths(byte part, Vector2 root)
        {
            var seen = new List<Vector2>();
            for (var at = 0; at < map.Length; at++) if (map[at] == part) seen.Add(new Vector2(at % wide, at / wide));
            if (seen.Count * mm * mm < Seen) return ([], 0, default);
            var mid = seen.Aggregate(Vector2.Zero, (s, p) => s + p) / seen.Count;
            float xx = 0, xy = 0, yy = 0;
            foreach (var p in seen) { var d = p - mid; (xx, xy, yy) = (xx + d.X * d.X, xy + d.X * d.Y, yy + d.Y * d.Y); }
            var turn = 0.5f * MathF.Atan2(2 * xy, xx - yy);
            var axis = new Vector2(MathF.Cos(turn), MathF.Sin(turn));
            if (Vector2.Dot(root - mid, axis) > 0) axis = -axis;
            var across = new Vector2(-axis.Y, axis.X);
            var along = seen.Select(p => Vector2.Dot(p - mid, axis)).ToArray();
            float l0 = along.Min(), l1 = along.Max();
            const int cuts = 12;
            var lo = Enumerable.Repeat(float.MaxValue, cuts).ToArray();
            var hi = Enumerable.Repeat(float.MinValue, cuts).ToArray();
            for (var i = 0; i < seen.Count; i++)
            {
                var c = Math.Clamp((int)((along[i] - l0) / (l1 - l0) * cuts), 0, cuts - 1);
                var o = Vector2.Dot(seen[i] - mid, across);
                (lo[c], hi[c]) = (MathF.Min(lo[c], o), MathF.Max(hi[c], o));
            }
            return ([.. Enumerable.Range(0, cuts).Select(c => MathF.Max(0, hi[c] - lo[c]) * mm)], (l1 - l0) * mm, mid + axis * l1);
        }

        bool Own(int x, int y) => x >= 0 && y >= 0 && x < wide && y < high && map[y * wide + x] is not (0 or Else);

        // Once round the arm as it shows, from the thumb.
        List<(int X, int Y)> Round()
        {
            var start = -1;
            for (var at = 0; at < map.Length && start < 0; at++) if (map[at] == Thumb) start = at;
            // Up from the thumb's top pixel to the arm's own edge there.
            int sx = start % wide, sy = start / wide;
            while (Own(sx, sy - 1)) sy--;
            var path = new List<(int X, int Y)>();
            int x0 = sx, y0 = sy, from = 6;
            for (var n = 0; n < 40000; n++)
            {
                path.Add((x0, y0));
                var k = 0;
                for (; k < 8; k++)
                {
                    var (dx, dy) = Ways[(from + k) % 8];
                    if (!Own(x0 + dx, y0 + dy)) continue;
                    (x0, y0, from) = (x0 + dx, y0 + dy, ((from + k) % 8 + 5) % 8);
                    break;
                }
                if (k == 8 || (x0 == sx && y0 == sy && n > 2)) break;
            }
            return path;
        }

        // A part's longest edge against what is behind it, as straight pieces no step of `Step` strays from, and how far it
        // turns to and fro.
        (float, List<Vector2>) Edge(Func<byte, bool> part)
        {
            // The hand itself the nearer of the two sides, and not the picture's own edge.
            bool Mine((int X, int Y) p)
            {
                if (!part(map[p.Y * wide + p.X]) || p.X == 0 || p.Y == 0 || p.X == wide - 1 || p.Y == high - 1) return false;
                foreach (var (dx, dy) in Ways)
                {
                    int x = p.X + dx, y = p.Y + dy;
                    if (Own(x, y)) continue;
                    if (depth[y * wide + x] > 0 && 1 / depth[y * wide + x] < 1 / depth[p.Y * wide + p.X] - Behind) return false;
                }
                return true;
            }
            var best = new List<Vector2>();
            var run = new List<Vector2>();
            foreach (var p in path.Concat(path))
            {
                if (Mine(p)) { run.Add(new Vector2(p.X, p.Y)); if (run.Count > best.Count) best = [.. run]; if (run.Count >= path.Count) break; }
                else run.Clear();
            }
            if (best.Count < 3) return (0, best);
            var keep = new SortedSet<int> { 0, best.Count - 1 };
            Split(0, best.Count - 1);
            var line = keep.Select(i => best[i]).ToList();
            float sum = 0, net = 0;
            for (var i = 1; i + 1 < line.Count; i++)
            {
                Vector2 a = line[i] - line[i - 1], b = line[i + 1] - line[i];
                var t = MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)) * 180 / MathF.PI;
                (sum, net) = (sum + MathF.Abs(t), net + t);
            }
            return (sum - MathF.Abs(net), line);

            void Split(int a, int b)
            {
                var far = Step * 1000 / mm;
                var at = -1;
                var d = best[b] - best[a];
                var len = d.Length();
                for (var i = a + 1; i < b; i++)
                {
                    var q = best[i] - best[a];
                    var off = len < 1e-3f ? q.Length() : MathF.Abs(d.X * q.Y - d.Y * q.X) / len;
                    if (off > far) (far, at) = (off, i);
                }
                if (at < 0) return;
                keep.Add(at);
                Split(a, at);
                Split(at, b);
            }
        }
    }
}
