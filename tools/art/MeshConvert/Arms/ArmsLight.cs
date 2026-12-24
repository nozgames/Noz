//
//  `arms check`'s hold row `light`: the daylight the player sees between the support hand and the gun it holds
//  (README "First-person arms", "The hold"). The hold's other rows measure skin to gun in millimetres and pass a hand
//  whose thumb touches with its end and its root and stands off between them; from the eye that is a hole beside
//  the wood, and a weak grip.
//
//  Every clip's frames with the hand on the gun as in the gun's idle are drawn from the player's camera (the aim
//  from the sights) as what each pixel is: that arm, the gun or the other arm, or the air. Air shut in
//  between that arm and the gun is a hole; air open at one end is the outline of a hand on a gun. Told is the largest hole,
//  in square millimetres at the hand's distance.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Arms;

public static class ArmsLight
{
    public const float Light = 60;                      // mm2
    public const int High = 1080, Wide = 1920;
    private const float Across = 0.05f;                 // m: how far round the hand's bones the picture is read
    private const float Slit = 0.0015f;                 // m: air reached only through a slit under twice this is shut in
    private const float Edge = 0.2f;                    // the share of a hole's edge that is the hand's
    private const float Near = 0.02f;
    private const byte Air = 0, Hand = 1, Gun = 2, Else = 3;

    public static List<HoldRow> Clip(ArmsScene scene, string name, GameClip clip, GameClip? idle, Action<string>? trace = null)
    {
        var rows = new List<HoldRow>();
        if (idle == null) return rows;
        var limb = scene.Left;
        var bones = limb.Fingers.SelectMany(f => f).Prepend(limb.Hand).ToArray();
        Matrix4x4[] Held(Matrix4x4[] world) { var inverse = ArmsHold.GunInverse(world, scene.Weapon); return [.. bones.Select(b => world[b] * inverse)]; }
        var hold = Held(idle.World(0));
        var end = (int)Math.Round(clip.Anim.End ?? 0);
        var aimed = name.EndsWith("_aim", StringComparison.Ordinal);
        var worst = new HoldRow { Clip = name, Side = "left", What = "light", Limit = Light, Frame = -1 };
        Matrix4x4[]? last = null;
        for (var f = 0; f <= end; f++)
        {
            var world = clip.World(f);
            if (last != null && Enumerable.Range(0, world.Length).All(b => ArmsHold.Alike(world[b], last[b], 2e-4f))) continue;
            last = world;
            var held = Held(world);
            if (!Enumerable.Range(0, bones.Length).All(i => ArmsHold.Alike(held[i], hold[i], 1e-3f))) continue;
            foreach (var view in aimed ? new[] { "eye", "aimed" } : ["eye"])
            {
                var pose = scene.Skin(world);
                if (view == "aimed" && ArmsThrough.Aimed(scene, pose.World) == null) continue;
                var (mm2, at) = See(scene, pose, view);
                trace?.Invoke(FormattableString.Invariant($"{name} left: frame {f} light {mm2:0.0} mm2 from the {view}{(mm2 > 0 ? $" at {at.X:0},{at.Y:0} of 1920x1080" : "")}"));
                if (mm2 > worst.Value || worst.Frame < 0) (worst.Value, worst.Frame, worst.Where) = (mm2, f, mm2 > 0 ? FormattableString.Invariant($"at {at.X:0},{at.Y:0} of 1920x1080, {view}") : "");
            }
        }
        if (worst.Frame < 0) return rows;
        worst.Level = worst.Value > Light ? "fail" : "pass";
        rows.Add(worst);
        return rows;
    }

    // The shut-in air between the left hand and the gun in one picture: the largest hole in mm2 at the hand's distance, its
    // middle, and every hole's pixels when asked for.
    public static (float Mm2, Vector2 At) See(ArmsScene scene, ArmsPose pose, string view, List<int>? shown = null)
    {
        var (matrix, fov) = ArmsView.Of(scene, view, pose);
        var focal = High * 0.5f / MathF.Tan(fov * MathF.PI / 360f);
        var hand = -Vector3.Transform(pose.World[scene.Left.Fingers[0][1]].Translation, matrix).Z;
        if (hand < Near) return (0, default);
        var reach = (int)(Across * focal / hand);
        // The hand's own part of the picture, and as far round it as a gap can be shut.
        float l = Wide, r = 0, t = High, b = 0;
        foreach (var bone in scene.Left.Fingers.SelectMany(f => f).Prepend(scene.Left.Hand))
        {
            var q = Vector3.Transform(pose.World[bone].Translation, matrix);
            if (q.Z > -Near) continue;
            float x = Wide * 0.5f - q.X / q.Z * focal, y = High * 0.5f + q.Y / q.Z * focal;
            (l, r, t, b) = (MathF.Min(l, x), MathF.Max(r, x), MathF.Min(t, y), MathF.Max(b, y));
        }
        int x0 = Math.Clamp((int)l - reach, 0, Wide), x1 = Math.Clamp((int)r + reach, 0, Wide), y0 = Math.Clamp((int)t - reach, 0, High), y1 = Math.Clamp((int)b + reach, 0, High);
        if (x1 <= x0 || y1 <= y0) return (0, default);
        var map = Map(scene, pose, matrix, focal, x0, y0, x1, y1);
        // The air outside: what a disc of `Slit` reaches from the edge of the cut without touching anything. The rest is shut in.
        var slit = Slit * focal / hand;
        var clear = Within(at => map[at] != Air, slit);                 // too near something for the disc's middle
        var outside = new bool[map.Length];
        var walk = new Stack<int>();
        void Reach(int x, int y)
        {
            if (x < x0 || y < y0 || x >= x1 || y >= y1 || outside[y * Wide + x] || clear[y * Wide + x]) return;
            outside[y * Wide + x] = true;
            walk.Push(y * Wide + x);
        }
        for (var x = x0; x < x1; x++) { Reach(x, y0); Reach(x, y1 - 1); }
        for (var y = y0; y < y1; y++) { Reach(x0, y); Reach(x1 - 1, y); }
        while (walk.TryPop(out var at))
        {
            int x = at % Wide, y = at / Wide;
            Reach(x - 1, y); Reach(x + 1, y); Reach(x, y - 1); Reach(x, y + 1);
        }
        var open = Within(at => outside[at], slit + 1);
        var gap = new bool[map.Length];
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++) gap[y * Wide + x] = map[y * Wide + x] == Air && !open[y * Wide + x];
        // Its holes, each pixel joined to its neighbours.
        var most = 0;
        var middle = Vector2.Zero;
        var hole = new List<int>();
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                if (!gap[y * Wide + x]) continue;
                var sum = Vector2.Zero;
                int byHand = 0, byGun = 0, byElse = 0;
                hole.Clear();
                walk.Push(y * Wide + x);
                gap[y * Wide + x] = false;
                while (walk.TryPop(out var at))
                {
                    hole.Add(at);
                    sum += new Vector2(at % Wide, at / Wide);
                    foreach (var next in new[] { at - 1, at + 1, at - Wide, at + Wide })
                    {
                        if (next < 0 || next >= gap.Length) continue;
                        if (map[next] == Hand) byHand++;
                        else if (map[next] == Gun) byGun++;
                        else if (map[next] == Else) byElse++;
                        if (gap[next]) { gap[next] = false; walk.Push(next); }
                    }
                }
                if (byGun == 0 || byHand < Edge * (byHand + byGun + byElse)) continue;         // the far fingers, seen through the gun's own holes, shut none in
                shown?.AddRange(hole);
                if (hole.Count > most) (most, middle) = (hole.Count, sum / hole.Count);
            }
        return (most * MathF.Pow(1000 * hand / focal, 2), middle);

        // The pixels within `off` of one that `is`.
        bool[] Within(Func<int, bool> @is, float off)
        {
            var near = new bool[map.Length];
            var n = (int)off;
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var at = y * Wide + x;
                    if (!@is(at)) continue;
                    near[at] = true;
                    // Only an edge reaches beyond itself.
                    if (x > x0 && x < x1 - 1 && y > y0 && y < y1 - 1 && @is(at - 1) && @is(at + 1) && @is(at - Wide) && @is(at + Wide)) continue;
                    for (var j = Math.Max(y0, y - n); j <= Math.Min(y1 - 1, y + n); j++)
                        for (var i = Math.Max(x0, x - n); i <= Math.Min(x1 - 1, x + n); i++)
                            if ((i - x) * (i - x) + (j - y) * (j - y) <= off * off) near[j * Wide + i] = true;
                }
            return near;
        }
    }

    // The worst moment of a row, cut to the hand, its holes yellow.
    public static Canvas Picture(ArmsScene scene, GameClip clip, HoldRow row, int width, int height)
    {
        var pose = scene.Skin(clip.World(row.Frame));
        var view = row.Where.EndsWith("aimed", StringComparison.Ordinal) ? "aimed" : "eye";
        var holes = new List<int>();
        See(scene, pose, view, holes);
        var whole = ArmsView.Shot(scene, pose, view, Wide, High);
        foreach (var at in holes) whole.Pixels[at] = new Rgba32(255, 225, 40);
        var (matrix, fov) = ArmsView.Of(scene, view, pose);
        var q = Vector3.Transform(pose.World[scene.Left.Fingers[1][0]].Translation, matrix);
        var focal = High * 0.5f / MathF.Tan(fov * MathF.PI / 360f);
        int x0 = Math.Clamp((int)(Wide * 0.5f - q.X / q.Z * focal) - width / 2, 0, Wide - width), y0 = Math.Clamp((int)(High * 0.5f + q.Y / q.Z * focal) - height / 2, 0, High - height);
        var cut = new Canvas(width, height, new Rgba32(0, 0, 0));
        for (var y = 0; y < height; y++) Array.Copy(whole.Pixels, (y0 + y) * Wide + x0, cut.Pixels, y * width, width);
        cut.Text(5, 5, FormattableString.Invariant($"{row.Clip} {row.Frame}: {row.Value:0.0} mm2"), new Rgba32(255, 255, 255), 1, new Rgba32(0, 0, 0));
        return cut;
    }

    // What each pixel shows: the left arm with its palm and thumb, the gun, the other arm or the left's fingers, or nothing.
    private static byte[] Map(ArmsScene scene, ArmsPose pose, Matrix4x4 matrix, float focal, int left, int top, int right, int bottom)
    {
        var far = scene.Left.Fingers.Skip(1).SelectMany(f => f).ToHashSet();
        return Map(scene, pose, matrix, focal, left, top, right, bottom, t => t >= scene.ArmTris ? Gun
            : ArmsView.SideOf(scene, scene.Tris[t].A) != 1 || far.Contains(scene.Weights[scene.Tris[t].A].MaxBy(w => w.W).Bone) ? Else : Hand).Map;
    }

    // The nearest triangle of each pixel as what `called` calls it, and one over its distance.
    public static (byte[] Map, float[] Depth) Map(ArmsScene scene, ArmsPose pose, Matrix4x4 matrix, float focal, int left, int top, int right, int bottom, Func<int, byte> called)
    {
        var map = new byte[Wide * High];
        var depth = new float[map.Length];
        var p = pose.P.Select(v => Vector3.Transform(v, matrix)).ToArray();
        for (var t = 0; t < scene.Tris.Count; t++)
        {
            var (ia, ib, ic, _) = scene.Tris[t];
            Vector3 a = p[ia], b = p[ib], c = p[ic];
            if (a.Z > -Near || b.Z > -Near || c.Z > -Near) continue;                 // what touches the eye's plane is off the picture's edge here
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), -a) < 0) continue;          // the inside of a face isn't drawn
            var what = called(t);
            float az = -1 / a.Z, bz = -1 / b.Z, cz = -1 / c.Z;
            float ax = Wide * 0.5f + a.X * az * focal, ay = High * 0.5f - a.Y * az * focal;
            float bx = Wide * 0.5f + b.X * bz * focal, by = High * 0.5f - b.Y * bz * focal;
            float cx = Wide * 0.5f + c.X * cz * focal, cy = High * 0.5f - c.Y * cz * focal;
            var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (MathF.Abs(area) < 1e-6f) continue;
            int x0 = Math.Max(left, (int)MathF.Min(ax, MathF.Min(bx, cx))), x1 = Math.Min(right - 1, (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))));
            int y0 = Math.Max(top, (int)MathF.Min(ay, MathF.Min(by, cy))), y1 = Math.Min(bottom - 1, (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var u = ((bx - px) * (cy - py) - (by - py) * (cx - px)) / area;
                    var v = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) / area;
                    var s = 1 - u - v;
                    if (u < 0 || v < 0 || s < 0) continue;
                    var z = u * az + v * bz + s * cz;
                    var at = y * Wide + x;
                    if (z <= depth[at]) continue;
                    depth[at] = z;
                    map[at] = what;
                }
        }
        return (map, depth);
    }
}
