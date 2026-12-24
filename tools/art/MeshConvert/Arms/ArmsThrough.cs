//
//  `arms check`'s inside rows: is an arm inside the gun (README "First-person arms", "The arm in the
//  gun"). The hold's `deep` rows look at the palm and the fingers; these look at what follows them, the
//  wrist and the forearm to the elbow, in every clip at every sample the game plays (ArmsMotion.BakeRate),
//  against the whole gun with every attachment on it.
//
//  The arm's skin is sampled every few millimetres and cut into slices along the forearm. A slice is as
//  deep as its deepest skin that the gun's solids really enclose (ArmsHold.Winding). Slices deeper than an
//  arm that rests on the gun (`Rests`) and next to each other are one stretch: how deep and how long it is.
//
//    hip         the worst stretch whose edge the player sees at the hip: a place where the arm's skin goes
//                into the gun, in the open, on the screen
//    aimed       the same down the sights (the clips the sights stay up in)
//    hidden      the worst stretch the player doesn't see the edge of: told, never a fail
//
//  A stretch fails deeper than `Deep` over more than `Long`, kept up over Lasts samples running.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Arms;

public sealed class ThroughRow
{
    public string Clip = "", Side = "", What = "", Level = "pass";
    public float Deep, Long, From, Ms;                      // mm inside, mm along the forearm, mm from the wrist where it starts
}

public static class ArmsThrough
{
    // Millimetres.
    public const float Rests = 4;                           // the hold's own `deep`: an arm lying on the gun
    public const float Deep = 8, Long = 30;
    public const int Lasts = 2;

    private const float Spacing = 0.005f, Slice = 0.010f;   // metres: the skin's samples, the slices along the forearm
    private const float Past = 0.020f;                      // how far before the wrist, toward the hand, the arm starts
    private const float Edge = 0.006f;                      // skin this near the gun, seen beside skin in it, is where it goes in

    // The attachments beside what a gun first wears ([arms] attachments); a part of a hold only with the hold that is its own.
    public static string[] Attachments(string clip) => [.. Project.Current.Words("arms", "attachments"), .. ArmsScene.Wears(clip) ?? []];

    // From the model to the view down the sights, the gun held as `world` has it. The eye's place behind
    // the sight is art.cfg's (a [gun <name>]'s eye_relief; none: the aim isn't looked at); the sight's two
    // points the gun's sockets `aim` and `aim_front`, or on a rail the fitted optic's own (`optic`).
    public static (Matrix4x4 View, float FovY)? Aimed(ArmsScene scene, Matrix4x4[] world)
    {
        var known = Project.Current.Gun(scene.Gun);
        var relief = known.Relief;
        if (relief <= 0) return null;
        Vector3 aim, front;
        var hold = world[scene.Weapon];
        if (scene.Sockets.TryGetValue("aim", out var a) && scene.Sockets.TryGetValue("aim_front", out var f))
            (aim, front) = (Vector3.Transform(a.Local.Translation, world[a.Bone]), Vector3.Transform(f.Local.Translation, world[f.Bone]));
        else if (scene.Sockets.TryGetValue("rail_rear", out var rail) && known.Optic is { } optic)
            (aim, front) = (Vector3.Transform(optic.Aim, rail.Local * world[rail.Bone]), Vector3.Transform(optic.Front, rail.Local * world[rail.Bone]));
        else return null;
        var forward = Vector3.Normalize(front - aim);
        return (Matrix4x4.CreateLookAt(aim - forward * relief, aim, Vector3.TransformNormal(Vector3.UnitY, hold)), Project.Current.Number("arms", "aimed_fov", 54));
    }

    // The clips a gun's sights stay up in: held, shot, pumped (a reload, a draw and a bolt lower them).
    public static bool SightsUp(string clip, string gun) => ArmsHold.Judged(clip, gun) || clip == gun + "_pump";

    // ---- the arm's skin from the wrist to the elbow ----
    private sealed class Skin
    {
        public (int A, int B, int C)[] Corners = [];
        public Vector3[] Weights = [];
        public int[] At = [];                               // the slice, 0 nearest the hand
        public int[] Verts = [], Tri = [];
        public (int A, int B, int C, float Longest)[] Tris = [];
        public int Slices;
    }

    private static readonly ParallelOptions Cores = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) };

    private static Skin SkinOf(ArmsScene scene, ArmsScene.Limb limb)
    {
        Vector3 wrist = scene.Bones[limb.Hand].Model.Translation, elbow = scene.Bones[limb.Fore].Model.Translation;
        var along = Vector3.Normalize(elbow - wrist);
        var fingers = limb.Fingers.SelectMany(f => f).ToHashSet();
        var arm = new HashSet<int> { limb.Hand, limb.Fore, limb.Arm };
        // The arm's own skin: the hand's bone and the forearm's, not the fingers'.
        bool Own(int v) => scene.Weights[v].Sum(w => arm.Contains(w.Bone) ? w.W : 0) > 0.5f && scene.Weights[v].Sum(w => fingers.Contains(w.Bone) ? w.W : 0) < 0.3f;
        var skin = new Skin { Slices = (int)MathF.Ceiling((limb.ForeLength + Past) / Slice) };
        var corners = new List<(int, int, int)>();
        var weights = new List<Vector3>();
        var at = new List<int>();
        var on = new List<int>();
        var tris = new List<(int, int, int, float)>();
        foreach (var (a, b, c, _) in scene.Tris.Take(scene.ArmTris))
        {
            if (!Own(a) || !Own(b) || !Own(c)) continue;
            Vector3 pa = scene.Rest[a], pb = scene.Rest[b], pc = scene.Rest[c];
            var longest = MathF.Max((pa - pb).Length(), MathF.Max((pb - pc).Length(), (pc - pa).Length()));
            var n = Math.Max(1, (int)MathF.Ceiling(longest / Spacing));
            var any = false;
            for (var i = 0; i <= n; i++)
                for (var j = 0; j <= n - i; j++)
                {
                    var w = new Vector3(i, j, n - i - j) / n;
                    var station = Vector3.Dot(pa * w.X + pb * w.Y + pc * w.Z - wrist, along) + Past;
                    if (station < 0 || station >= skin.Slices * Slice) continue;
                    corners.Add((a, b, c));
                    weights.Add(w);
                    at.Add((int)(station / Slice));
                    on.Add(tris.Count);
                    any = true;
                }
            if (any) tris.Add((a, b, c, longest));
        }
        (skin.Corners, skin.Weights, skin.At, skin.Tri, skin.Tris) = ([.. corners], [.. weights], [.. at], [.. on], [.. tris]);
        skin.Verts = [.. skin.Tris.SelectMany(t => new[] { t.A, t.B, t.C }).Distinct()];
        return skin;
    }

    // ---- one sample of the game ----
    private sealed class Frame
    {
        public Vector3[] P = [];                            // the skin's samples, in the model's axes
        public Vector3[] Out = [];                          // the way each faces
        public float[] Off = [];                            // mm off the gun, below 0 in it (1000: far)
        public float[] Slices = [];                         // mm, the deepest the gun really encloses
        public TriSurface Gun = null!;
    }

    private static Frame Measure(ArmsScene scene, Skin skin, Matrix4x4[] world)
    {
        var pose = scene.Skin(world);
        var frame = new Frame { Gun = scene.GunSurface(pose), P = new Vector3[skin.At.Length], Out = new Vector3[skin.At.Length], Off = new float[skin.At.Length], Slices = new float[skin.Slices] };
        var gun = frame.Gun;
        var corner = new float[pose.P.Length];
        Parallel.ForEach(skin.Verts, Cores, v => corner[v] = gun.Closest(pose.P[v]).Distance);
        Parallel.For(0, skin.At.Length, Cores, s =>
        {
            var (a, b, c) = skin.Corners[s];
            var w = skin.Weights[s];
            frame.P[s] = pose.P[a] * w.X + pose.P[b] * w.Y + pose.P[c] * w.Z;
            frame.Out[s] = Vector3.Cross(pose.P[b] - pose.P[a], pose.P[c] - pose.P[a]);
            // Its triangle can't reach the gun's surface; whether it is in it the corners' own sides would tell, but a
            // gun is nowhere so thick that a whole triangle lies this deep.
            var longest = skin.Tris[skin.Tri[s]].Longest;
            frame.Off[s] = MathF.Min(corner[a], MathF.Min(corner[b], corner[c])) > longest + 0.03f ? 1000 : gun.Signed(frame.P[s], out _) * 1000;
        });
        var inside = new List<int>[skin.Slices];
        for (var k = 0; k < inside.Length; k++) inside[k] = [];
        for (var s = 0; s < skin.At.Length; s++) if (frame.Off[s] < -Rests / 2) inside[skin.At[s]].Add(s);
        Parallel.For(0, inside.Length, Cores, k =>
        {
            foreach (var s in inside[k].OrderBy(s => frame.Off[s]))
            {
                if (ArmsHold.Winding(gun, frame.P[s]) <= 0.5f) { frame.Off[s] = -frame.Off[s]; continue; }
                frame.Slices[k] = -frame.Off[s];
                break;
            }
        });
        return frame;
    }

    // The slices with skin going into the gun that the player sees: on the screen, facing the eye, nothing of the gun before it.
    private static bool[] Edges(Skin skin, Frame frame, Matrix4x4 view, float fovY)
    {
        Matrix4x4.Invert(view, out var toModel);
        var eye = toModel.Translation;
        var tan = MathF.Tan(fovY * MathF.PI / 360);
        var seen = new bool[skin.Slices];
        Parallel.For(0, skin.At.Length, Cores, s =>
        {
            if (frame.Off[s] < 0 || frame.Off[s] > Edge * 1000 || Volatile.Read(ref seen[skin.At[s]])) return;
            var p = frame.P[s];
            if (Vector3.Dot(frame.Out[s], eye - p) <= 0) return;
            var q = Vector3.Transform(p, view);
            if (q.Z > -0.02f || MathF.Abs(q.Y / q.Z) > tan || MathF.Abs(q.X / q.Z) > tan * 16 / 9) return;
            var off = Vector3.Normalize(eye - p) * 0.0005f;
            if (frame.Gun.Segment(p + off, eye) < 0) Volatile.Write(ref seen[skin.At[s]], true);
        });
        return seen;
    }

    // The stretches of slices deeper than an arm resting on the gun: first, count, the deepest.
    private static List<(int First, int Count, float Deep)> Stretches(float[] slices)
    {
        var runs = new List<(int, int, float)>();
        for (var k = 0; k < slices.Length; k++)
        {
            if (slices[k] <= Rests) continue;
            var first = k;
            var deep = 0f;
            for (; k < slices.Length && slices[k] > Rests; k++) deep = MathF.Max(deep, slices[k]);
            runs.Add((first, k - first, deep));
        }
        return runs;
    }

    private static bool Bad(float deep, float length) => deep > Deep && length > Long;

    public static List<ThroughRow> Clip(ArmsScene scene, string name, GameClip clip, GameClip? idle, Action<string>? trace = null)
    {
        var rows = new List<ThroughRow>();
        const float ms = 1000 / ArmsMotion.BakeRate;
        var end = (int)MathF.Round((float)((clip.Anim.End ?? 0) / clip.Anim.Fps) * ArmsMotion.BakeRate);
        var worlds = Enumerable.Range(0, end + 1).Select(f => clip.World(Math.Min(f * ms / 1000 * clip.Anim.Fps, clip.Anim.End ?? 0))).ToArray();
        var own = name.EndsWith("_aim", StringComparison.Ordinal);
        var aimed = SightsUp(name, scene.Gun) ? Aimed(scene, own || idle == null ? worlds[^1] : idle.World(0)) : null;
        foreach (var limb in new[] { scene.Left, scene.Right })
        {
            var skin = SkinOf(scene, limb);
            // hip, aimed, hidden: each sample's worst stretch
            var worst = new (float Deep, float Long, float From)[3][];
            for (var v = 0; v < 3; v++) worst[v] = new (float, float, float)[worlds.Length];
            for (var f = 0; f < worlds.Length; f++)
            {
                // Everything of the gun gathered in one point: put away.
                if (MathF.Abs(worlds[f][scene.Weapon].GetDeterminant()) < 1e-6f) continue;
                if (f > 0 && Enumerable.Range(0, scene.Bones.Count).All(b => ArmsHold.Alike(worlds[f][b], worlds[f - 1][b], 2e-4f)))
                {
                    for (var v = 0; v < 3; v++) worst[v][f] = worst[v][f - 1];
                    continue;
                }
                var frame = Measure(scene, skin, worlds[f]);
                var runs = Stretches(frame.Slices);
                if (runs.Count == 0) continue;
                var hip = Edges(skin, frame, scene.View, scene.FovY);
                var ads = own ? new bool[skin.Slices] : null;
                if (aimed is { } a) ads = Edges(skin, frame, a.View, a.FovY);
                foreach (var (first, count, deep) in runs)
                {
                    bool Sees(bool[]? edges) => edges != null && Enumerable.Range(Math.Max(0, first - 1), count + 2).Any(k => k < edges.Length && edges[k]);
                    bool atHip = !own && Sees(hip), atAim = Sees(ads);
                    var found = (deep, count * Slice * 1000, (first * Slice - Past) * 1000);
                    void Keep(int v) { if (deep * count > worst[v][f].Deep * worst[v][f].Long / (Slice * 1000)) worst[v][f] = found; }
                    if (atHip) Keep(0);
                    if (atAim) Keep(1);
                    if (!atHip && !atAim) Keep(2);
                }
            }
            for (var v = 0; v < 3; v++)
            {
                if (v == 0 && own || v == 1 && aimed == null) continue;
                // The most it keeps up over Lasts samples running (a clip of one sample: that one).
                var lasts = Math.Min(Lasts, worlds.Length);
                var row = new ThroughRow { Clip = name, Side = limb.Left ? "left" : "right", What = v switch { 0 => "hip", 1 => "aimed", _ => "hidden" } };
                for (var f = 0; f + lasts <= worlds.Length; f++)
                {
                    var least = Enumerable.Range(f, lasts).MinBy(g => worst[v][g].Deep * worst[v][g].Long);
                    var (deep, length, start) = worst[v][least];
                    var (bad, was) = (Bad(deep, length), Bad(row.Deep, row.Long));
                    if (bad != was ? was : deep * length <= row.Deep * row.Long) continue;
                    (row.Deep, row.Long, row.From, row.Ms) = (deep, length, start, least * ms);
                }
                row.Level = v < 2 && Bad(row.Deep, row.Long) ? "fail" : "pass";
                rows.Add(row);
            }
            if (trace == null) continue;
            trace($"{name} {(limb.Left ? "left" : "right")}: ms  mm deep x mm long, from mm behind the wrist: hip  aimed  hidden");
            for (var f = 0; f < worlds.Length; f++)
                if (worst.Any(w => w[f].Deep > 0))
                    trace(FormattableString.Invariant($"  {f * ms,6:0}  {string.Join("   ", worst.Select(w => w[f].Deep <= 0 ? "-".PadRight(18) : FormattableString.Invariant($"{w[f].Deep,4:0.0} x {w[f].Long,3:0} at {w[f].From,4:0}")))}"));
        }
        return rows;
    }

    // Worst first: what the player sees, then what they don't.
    public static List<ThroughRow> Rank(IEnumerable<ThroughRow> rows) => [.. rows.Where(r => r.Deep > 0).OrderBy(r => r.Level == "fail" ? 0 : 1).ThenBy(r => r.What == "hidden" ? 1 : 0).ThenByDescending(r => r.Deep * r.Long)];

    // For whoever fixes it: a row's moment from the eye, the arm's skin that is in the gun marked through it, from beside,
    // and the arm alone.
    public static List<Canvas> Picture(ArmsScene scene, GameClip clip, GameClip? idle, ThroughRow row, int width, int height)
    {
        var world = clip.World(Math.Min(row.Ms / 1000 * clip.Anim.Fps, clip.Anim.End ?? 0));
        var limb = row.Side == "left" ? scene.Left : scene.Right;
        var frame = Measure(scene, SkinOf(scene, limb), world);
        var dots = new List<(Vector3, Rgba32)>();
        for (var s = 0; s < frame.P.Length; s++)
            if (frame.Off[s] < -Rests) dots.Add((frame.P[s], frame.Off[s] < -Deep ? new Rgba32(235, 20, 60) : new Rgba32(250, 190, 40)));
        var pose = scene.Skin(world);
        var eye = row.What == "aimed" ? "aimed" : "eye";
        var aim = eye == "aimed" ? Aimed(scene, row.Clip.EndsWith("_aim", StringComparison.Ordinal) || idle == null ? world : idle.World(0)) : null;
        var told = FormattableString.Invariant($"{row.Clip} {row.Side} {row.Ms:0} ms, {row.What}: {row.Deep:0} mm deep over {row.Long:0} mm");
        var beside = row.Side + ":" + row.Side + ":0.5";
        return
        [
            ArmsView.Shot(scene, pose, eye, width, height, told, camera: aim),
            ArmsView.Shot(scene, pose, eye, width, height, "in the gun: red deeper than " + Deep + " mm", dots: dots, camera: aim),
            ArmsView.Shot(scene, pose, beside, width, height, beside, dots: dots),
            ArmsView.Shot(scene, pose, "under:" + row.Side + ":0.5", width, height, "under", dots: dots),
        ];
    }

    public static string Table(IReadOnlyList<ThroughRow> rows, int most = 40)
    {
        var sb = new StringBuilder();
        var ranked = Rank(rows);
        foreach (var r in ranked.Take(Math.Max(most, ranked.Count(r => r.Level == "fail"))))
            sb.AppendLine(FormattableString.Invariant($"{(r.Level == "fail" ? "! " : "  ")}{r.Clip,-24}{r.Side,-6}{r.What,-7}{r.Deep,6:0.0} mm deep over {r.Long,4:0} mm, from {r.From,4:0} mm behind the wrist @{r.Ms:0}ms"));
        if (ranked.Count > most) sb.AppendLine($"  ... {ranked.Count} in all (--json has them)");
        sb.Append($"{rows.Count(r => r.Level == "fail")} fail of {rows.Count} (the wrist and forearm in the gun, where the player sees it go in: deeper than {Deep} mm over more than {Long} mm, over {Lasts} of the game's samples; up to {Rests} mm is an arm resting on it)");
        return sb.ToString();
    }

    public static JsonArray Json(IEnumerable<ThroughRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["clip"] = r.Clip, ["arm"] = r.Side, ["what"] = r.What, ["deep"] = MathF.Round(r.Deep, 1), ["long"] = MathF.Round(r.Long), ["from"] = MathF.Round(r.From), ["ms"] = MathF.Round(r.Ms), ["level"] = r.Level,
    })]);
}
