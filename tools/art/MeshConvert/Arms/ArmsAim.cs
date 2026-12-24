//
//  `arms check`'s aim rows: does each gun point where it shoots (README "First-person arms", "The
//  aim"). The gun at the hip in its idle, from the player's eye as the game draws it: the arms'
//  camera named after the gun, else `eye`, its field of view, a 16:9 screen.
//
//    miss px     how far the bore's line, drawn on the screen, passes from the crosshair (pixels of a
//                1440 pixel high screen)
//    at 17 m     where the bore crosses the depth the shots converge at (`converge` in art.cfg's
//                [arms] or [gun <name>]), off the aim point (mm, + right and up): told
//    roll        the gun's top leaning off the screen's up about its bore (degrees, + to the right)
//    crooked     the mesh's barrel off the gun's own -Z, which a game's aim solve takes for the bore
//                (degrees): told; a crooked barrel shows in `miss px`
//    sight       in the aim, with the sight's line on the crosshair (where the game's aim solve puts
//                it): where the bore is at the converge depth, off that point (mm)
//
//  The bore: from the back of the barrel through the muzzle socket. The barrel is the longest
//  slender piece of the gun's mesh (faces joined by their edges, of one gradient) whose own axis runs
//  through the muzzle and that lies close round that axis all along: a receiver with its grip and its
//  sights is slender too, and its axis can pass the muzzle by chance. A gun
//  with only a stub of a barrel showing: from the middle of the stub's back end to the muzzle. A gun
//  whose mesh can't tell names a point at the back of its barrel, `socket breech { position x y z }`,
//  else it is the gun's -Z through the muzzle. The sight: the sockets `aim` and
//  `aim_front`, else `rail_rear` and `rail_front`.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Arms;

public sealed class AimRow
{
    public string Gun = "", Bore = "", Level = "pass", Why = "";
    public float FovY, MissPx, Roll, Crooked, SightMm = float.NaN, Converge;
    public Vector2 At;                                      // mm off the aim point at the converge depth (+ right, up)
    public Vector2 SightAt = new(float.NaN);
}

public static class ArmsAim
{
    // Pixels of a 1440 pixel high screen: a gun that looks right passes 9 from the crosshair, one drawn with another
    // gun's camera 74. Degrees. Millimetres: a sight sits a few centimetres over the bore, parallel.
    public const float MissPx = 20, Roll = 1, SightMm = 150;
    public const float ScreenHigh = 1440, Aspect = 16f / 9;

    // A barrel: nothing of it further than this from its axis (metres; barrels are 7 to 31 mm, a receiver 72).
    // A stub of one: its front within StubFront of the muzzle, its length at least StubLong.
    private const float BarrelRadius = 0.04f, StubFront = 0.002f, StubLong = 0.025f;

    // The bore in the gun's own axes: a point (the muzzle) and the way out of it, and what it was taken from.
    public static (Vector3 Muzzle, Vector3 Way, float Crooked, string From)? Bore(ArmsScene scene)
    {
        Matrix4x4.Invert(scene.Bones[scene.Weapon].Model, out var toGun);
        Vector3? Socket(string name) => scene.Sockets.TryGetValue(name, out var s) ? Vector3.Transform(Vector3.Transform(Vector3.Zero, s.Local * scene.Bones[s.Bone].Model), toGun) : null;
        if (Socket("muzzle") is not { } muzzle) return null;
        if (Socket("breech") is { } breech) return (muzzle, Vector3.Normalize(muzzle - breech), Off(Vector3.Normalize(muzzle - breech)), "socket breech");

        // The pieces of the gun's own file, and the longest slender one whose axis meets the muzzle.
        var rest = scene.Rest.Select(p => Vector3.Transform(p, toGun)).ToArray();
        var tris = Enumerable.Range(scene.ArmTris, scene.GunTris - scene.ArmTris).ToArray();
        var parent = tris.ToDictionary(t => t, t => t);
        int Find(int t) { while (parent[t] != t) t = parent[t] = parent[parent[t]]; return t; }
        var edges = new Dictionary<(int, int), int>();
        foreach (var t in tris)
        {
            var (a, b, c, face) = scene.Tris[t];
            foreach (var (i, j) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = i < j ? (i, j) : (j, i);
                if (!edges.TryGetValue(key, out var other)) { edges[key] = t; continue; }
                if (scene.FaceGradient[scene.Tris[other].Face] == scene.FaceGradient[face]) parent[Find(t)] = Find(other);
            }
        }
        (Vector3 Way, float Length)? best = null, stub = null;
        foreach (var piece in tris.GroupBy(Find))
        {
            var points = piece.SelectMany(t => new[] { scene.Tris[t].A, scene.Tris[t].B, scene.Tris[t].C }).Distinct().Select(v => rest[v]).ToArray();
            if (points.Length < 6) continue;
            if (Stub(points, muzzle) is { } s && (stub == null || s.Length > stub.Value.Length)) stub = s;
            var (middle, axis, slender) = Axis(points);
            if (slender > 0.35f) continue;
            var along = points.Select(p => Vector3.Dot(p - middle, axis)).ToArray();
            var length = along.Max() - along.Min();
            var off = Vector3.Cross(muzzle - middle, axis).Length();
            if (length < 0.04f || off > 0.003f || points.Any(p => Vector3.Cross(p - middle, axis).Length() > BarrelRadius)) continue;
            if (Vector3.Dot(axis, muzzle - middle) < 0) axis = -axis;           // out of the muzzle
            if (best == null || length > best.Value.Length) best = (axis, length);
        }
        if (best is { } found) return (muzzle, found.Way, Off(found.Way), $"barrel {found.Length * 1000:0} mm");
        if (stub is { } end) return (muzzle, end.Way, Off(end.Way), $"barrel's end {end.Length * 1000:0} mm");
        return (muzzle, -Vector3.UnitZ, 0, "the gun's -Z");

        static float Off(Vector3 way) => MathF.Acos(Math.Clamp(-way.Z, -1, 1)) * 180 / MathF.PI;
    }

    // A piece round the muzzle that ends at it: the way from the middle of its back end to the muzzle.
    private static (Vector3 Way, float Length)? Stub(Vector3[] points, Vector3 muzzle)
    {
        float front = points.Min(p => p.Z), back = points.Max(p => p.Z);
        if (MathF.Abs(front - muzzle.Z) > StubFront || back - front < StubLong) return null;
        if (points.Any(p => new Vector2(p.X - muzzle.X, p.Y - muzzle.Y).Length() > BarrelRadius)) return null;
        var end = points.Where(p => p.Z > back - StubFront).ToArray();
        var middle = (end.Aggregate(Vector3.Min) + end.Aggregate(Vector3.Max)) / 2;
        return (Vector3.Normalize(muzzle - middle), back - front);
    }

    // A point cloud's middle, its main axis, and how slender it is (the second spread over the first).
    private static (Vector3 Middle, Vector3 Axis, float Slender) Axis(Vector3[] points)
    {
        var middle = points.Aggregate(Vector3.Zero, (s, p) => s + p) / points.Length;
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (var p in points)
        {
            var d = p - middle;
            xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z; yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
        }
        Vector3 M(Vector3 v) => new(xx * v.X + xy * v.Y + xz * v.Z, xy * v.X + yy * v.Y + yz * v.Z, xz * v.X + yz * v.Y + zz * v.Z);
        var axis = Vector3.Normalize(new Vector3(0.3f, 0.2f, 1));
        for (var i = 0; i < 64; i++) axis = Vector3.Normalize(M(axis));
        var first = Vector3.Dot(axis, M(axis));
        // The second: the same, kept square to the first.
        var side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY));
        for (var i = 0; i < 64; i++)
        {
            var next = M(side);
            next -= axis * Vector3.Dot(next, axis);
            if (next.LengthSquared() < 1e-20f) break;
            side = Vector3.Normalize(next);
        }
        var second = Vector3.Dot(side, M(side));
        return (middle, axis, first > 1e-12f ? MathF.Sqrt(MathF.Max(second, 0) / first) : 1);
    }

    // On the screen: pixels from the crosshair (+ right, down), a 1440 pixel high one.
    public static Vector2 Screen(Vector3 view, float fovY)
    {
        var scale = ScreenHigh / 2 / MathF.Tan(fovY * MathF.PI / 360);
        return new Vector2(view.X / -view.Z * scale, -view.Y / -view.Z * scale);
    }

    public static AimRow? Gun(ArmsScene scene, Rig.GameClip idle, Rig.GameClip? aim)
    {
        if (Bore(scene) is not { } bore) return null;
        var world = idle.World(0);
        var gun = world[scene.Weapon];
        var row = new AimRow { Gun = scene.Gun, Bore = bore.From, FovY = scene.FovY, Crooked = bore.Crooked, Converge = Project.Current.Converge(scene.Gun) };
        Vector3 muzzle = Vector3.Transform(Vector3.Transform(bore.Muzzle, gun), scene.View), way = Vector3.Normalize(Vector3.TransformNormal(Vector3.TransformNormal(bore.Way, gun), scene.View));
        // The line on the screen: from the muzzle's image toward the point it runs to at infinity.
        Vector2 a = Screen(muzzle, scene.FovY), b = Screen(muzzle + way * 1000, scene.FovY);
        var along = Vector2.Normalize(b - a);
        row.MissPx = MathF.Abs(a.X * along.Y - a.Y * along.X);
        var t = (-row.Converge - muzzle.Z) / way.Z;
        var there = muzzle + way * t;
        row.At = new Vector2(there.X, there.Y) * 1000;
        // The roll: the gun's up against the screen's, both square to the bore.
        var up = Vector3.Normalize(Vector3.TransformNormal(Vector3.TransformNormal(Vector3.UnitY, gun), scene.View));
        Vector3 Flat(Vector3 v) => Vector3.Normalize(v - way * Vector3.Dot(v, way));
        Vector3 gunUp = Flat(up), screenUp = Flat(Vector3.UnitY);
        row.Roll = MathF.Atan2(Vector3.Dot(Vector3.Cross(screenUp, gunUp), way), Vector3.Dot(screenUp, gunUp)) * 180 / MathF.PI;
        if (aim != null && Sight(scene) is { } sight)
        {
            // The sight's line laid on the view axis: where the bore is at the converge depth, off the point it looks at.
            var held = aim.World(0)[scene.Weapon];
            Vector3 from = Vector3.Transform(sight.From, held), to = Vector3.Transform(sight.To, held);
            Vector3 m = Vector3.Transform(bore.Muzzle, held), w = Vector3.Normalize(Vector3.TransformNormal(bore.Way, held));
            var look = Vector3.Normalize(to - from);
            var right = Vector3.Normalize(Vector3.Cross(look, Vector3.Transform(Vector3.UnitY, Matrix4x4.Identity)));
            var top = Vector3.Cross(right, look);
            var u = Vector3.Dot(from + look * row.Converge - m, look) / Vector3.Dot(w, look);
            var off = m + w * u - (from + look * row.Converge);
            row.SightAt = new Vector2(Vector3.Dot(off, right), Vector3.Dot(off, top)) * 1000;
            row.SightMm = row.SightAt.Length();
        }
        var why = new List<string>();
        if (row.MissPx > MissPx) why.Add($"the bore passes {row.MissPx:0} px from the crosshair");
        if (MathF.Abs(row.Roll) > Roll) why.Add($"rolled {row.Roll:0.0} degrees");
        if (row.SightMm > SightMm) why.Add($"in the aim the bore is {row.SightMm:0} mm off the sight's point at {row.Converge:0} m");
        row.Why = string.Join("; ", why);
        row.Level = why.Count == 0 ? "pass" : "fail";
        return row;
    }

    // The sight's line in the gun's axes, from the sockets.
    private static (Vector3 From, Vector3 To)? Sight(ArmsScene scene)
    {
        Matrix4x4.Invert(scene.Bones[scene.Weapon].Model, out var toGun);
        Vector3? Socket(string name) => scene.Sockets.TryGetValue(name, out var s) ? Vector3.Transform(Vector3.Transform(Vector3.Zero, s.Local * scene.Bones[s.Bone].Model), toGun) : null;
        if (Socket("aim") is { } a && Socket("aim_front") is { } b) return (a, b);
        if (Socket("rail_rear") is { } c && Socket("rail_front") is { } d) return (c, d);
        return null;
    }

    // The hip view from the eye with the bore's line (yellow, red where it fails) and the crosshair (white).
    public static Canvas Picture(ArmsScene scene, Rig.GameClip idle, AimRow row, int width, int height)
    {
        var world = idle.World(0);
        var canvas = ArmsView.Shot(scene, scene.Skin(world), "eye", width, height, FormattableString.Invariant($"{row.Gun}: {row.MissPx:0} px off, {row.Roll:0.0} deg, at {row.Converge:0} m {row.At.X:0} {row.At.Y:0} mm"));
        var bore = Bore(scene)!.Value;
        var gun = world[scene.Weapon];
        Vector3 muzzle = Vector3.Transform(Vector3.Transform(bore.Muzzle, gun), scene.View), way = Vector3.Normalize(Vector3.TransformNormal(Vector3.TransformNormal(bore.Way, gun), scene.View));
        var scale = canvas.H / ScreenHigh;
        Vector2 Px(Vector3 v) => Screen(v, scene.FovY) * scale + new Vector2(canvas.W / 2f, canvas.H / 2f);
        var ink = row.Level == "fail" ? new Rgba32(230, 60, 60) : new Rgba32(250, 210, 60);
        // The bore from 5 cm behind the muzzle out to 100 m, in short spans (a far point projects poorly).
        var last = Px(muzzle - way * 0.05f);
        foreach (var d in new[] { 0f, 0.5f, 1, 2, 4, 8, 17, 40, 100 })
        {
            var next = Px(muzzle + way * d);
            canvas.Line(last.X, last.Y, next.X, next.Y, 2, ink);
            last = next;
        }
        var t = (-row.Converge - muzzle.Z) / way.Z;
        var cross = Px(muzzle + way * t);
        canvas.Disc(cross.X, cross.Y, 4, ink);
        var white = new Rgba32(255, 255, 255);
        canvas.Line(canvas.W / 2f - 10, canvas.H / 2f, canvas.W / 2f + 10, canvas.H / 2f, 2, white);
        canvas.Line(canvas.W / 2f, canvas.H / 2f - 10, canvas.W / 2f, canvas.H / 2f + 10, 2, white);
        return canvas;
    }

    public static string Table(IReadOnlyList<AimRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{"gun",-10}{"fov",5}{"miss px",9}{"at m",6}{"x, y mm",16}{"roll",7}{"crooked",9}{"sight mm",10}  bore");
        foreach (var r in rows)
            sb.AppendLine(FormattableString.Invariant($"{r.Gun,-10}{r.FovY,5:0}{r.MissPx,9:0.0}{r.Converge,6:0}{$"{r.At.X:0}, {r.At.Y:0}",16}{r.Roll,7:0.00}{r.Crooked,9:0.00}{(float.IsNaN(r.SightMm) ? "-" : $"{r.SightMm:0}"),10}  {r.Bore}{(r.Level == "fail" ? "  ! " + r.Why : "")}"));
        sb.Append($"{rows.Count(r => r.Level == "fail")} fail of {rows.Count} (limits: the bore within {MissPx:0} px of the crosshair on a 1440 pixel high screen, roll {Roll:0} degree, in the aim the bore within {SightMm:0} mm of the sight's point)");
        return sb.ToString();
    }

    public static JsonArray Json(IEnumerable<AimRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["gun"] = r.Gun, ["bore"] = r.Bore, ["fov"] = r.FovY, ["miss_px"] = MathF.Round(r.MissPx, 2), ["converge"] = r.Converge, ["at_x_mm"] = MathF.Round(r.At.X), ["at_y_mm"] = MathF.Round(r.At.Y),
        ["roll"] = MathF.Round(r.Roll, 3), ["crooked"] = MathF.Round(r.Crooked, 3), ["sight_mm"] = float.IsNaN(r.SightMm) ? null : MathF.Round(r.SightMm), ["level"] = r.Level, ["why"] = r.Why,
    })]);
}
