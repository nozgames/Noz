//
//  `rig outline`: is he known by his outline alone? The posed surface with what he holds, as a
//  black shape in the pixels a player gets at a distance (1440 lines, 74 degrees: 48 a metre at
//  20 m), from the front, three-quarter and the side:
//
//    kin       against every other kit on his body that is one of art.cfg's characters, each standing in its own
//              `idle`: the share of the two shapes together that only one of them covers;
//    windup    each clip with a contact or release marker, from the front: its frame that is least
//              like his `idle` up to the marker, against that idle. He must look like something is
//              coming;
//    carry     a kit that carries a thing high to be known by (`carries_high` in art.cfg: a spear, a
//              flag), over each of its idle, walk and run, from the front, both sides, three-quarter
//              and behind at 20 m: the share of what the thing covers that stands above his
//              shoulders and clear of his body, at its least; and how far his back (hips to neck)
//              leans from upright, at its most.
//
//  Limits in OutlineLimits.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public static class OutlineLimits
{
    public static readonly float[] Metres = [10, 20];
    public const float PixelsPerMetreAtOne = 955;       // 1440 lines over 74 degrees, one metre off
    public const float KinFail = 0.28f, KinWarn = 0.32f;
    public const float WindupFail = 0.25f, WindupWarn = 0.32f;
    public const float CarryMetres = 20;
    public const float CarryFail = 0.3f, CarryWarn = 0.4f;    // the thing's share clear above the shoulders
    public const float LeanFail = 28, LeanWarn = 22;            // the back off upright, degrees
}

public sealed class OutlineRow
{
    public string Level = "", Measure = "", Other = "", Text = "";
    public float Metres, Share;
}

public sealed class OutlineReport
{
    public List<OutlineRow> Rows = [];
    public int Fails => Rows.Count(r => r.Level == "fail");
    public int Warns => Rows.Count(r => r.Level == "warn");
}

public static class OutlineScan
{
    private static readonly (string Name, float Yaw)[] Views = [("front", 0), ("three-quarter", 40), ("side", 90)];

    // A kit standing or swinging, its skin a frame at a time.
    private sealed class Figure
    {
        public Rigged Rig = new();
        public float Scale = 1;
        public List<HeldProp> Props = [];
        public string Kit = "";
        public ClipPlayback? Idle;

        public static Figure? Of(string path)
        {
            var bare = Rigged.Load(path);
            var props = Held.Of(path, bare);
            var figure = new Figure { Props = props, Kit = Path.GetFileNameWithoutExtension(path), Scale = ScoreTarget.DrawScale(path) };
            figure.Rig = Held.With(bare, props);
            figure.Idle = ScoreClips.Load(figure.Rig).Find(c => c.Name == "idle")?.Play;
            return figure;
        }

        public List<int> Gone(string clip, ClipPlayback play, int frame)
        {
            var gone = new List<int>();
            if (Held.ThrownBy(Kit) is { } thrown && Held.Away(Kit, clip, play.Markers, frame, play.Frames - 1))
                for (var p = 0; p < Props.Count; p++) if (Props[p].Name == thrown) gone.Add(p);
            return gone;
        }
    }

    private static bool Reaction(string clip) => clip.Contains("stagger", StringComparison.Ordinal) || clip.Contains("reel", StringComparison.Ordinal) || clip.Contains("recover", StringComparison.Ordinal) || clip.Contains("flinch", StringComparison.Ordinal) || clip == "hit";
    private static bool Contact(string marker) => marker is "hit" or "impact" or "contact" or "strike" or "slam" or "release";

    public static OutlineReport Run(string path, List<string>? others = null, string? only = null)
    {
        var report = new OutlineReport();
        var me = Figure.Of(path);
        if (me?.Idle == null) return report;
        if (others == null)
        {
            others = [];
            if (Garment.Worn.Read(path)?.BodyPath is { } body)
            {
                others = [.. ScoreTarget.KitsOf(body).Where(k => Project.Current.Of(k) != null && !string.Equals(Path.GetFullPath(k), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))];
            }
        }
        var kin = others.Select(o => Figure.Of(o)).Where(f => f?.Idle != null).Select(f => f!).ToList();
        foreach (var metres in OutlineLimits.Metres)
        {
            var perMetre = OutlineLimits.PixelsPerMetreAtOne / metres;
            foreach (var other in kin)
            {
                var shares = Views.Select(v => (v.Name, Share: Apart(Shape(me, "idle", me.Idle, 0, v.Yaw, perMetre), Shape(other, "idle", other.Idle!, 0, v.Yaw, perMetre)))).ToArray();
                var mean = shares.Average(s => s.Share);
                report.Rows.Add(new OutlineRow
                {
                    Level = mean < OutlineLimits.KinFail ? "fail" : mean < OutlineLimits.KinWarn ? "warn" : "pass", Measure = "kin", Other = other.Kit, Metres = metres, Share = mean,
                    Text = FormattableString.Invariant($"{mean * 100:0}% apart from {other.Kit} at {metres:0} m ({string.Join(", ", shares.Select(s => $"{s.Name} {s.Share * 100:0}"))})"),
                });
            }


            foreach (var clip in ScoreClips.Load(me.Rig, only))
            {
                var marks = clip.Play.Markers.Where(m => Contact(m.Name)).ToList();
                if (marks.Count == 0 || Reaction(clip.Name)) continue;
                var last = Math.Clamp((int)Math.Round(marks[^1].Frame), 0, clip.Play.Frames - 1);
                var still = Shape(me, "idle", me.Idle, 0, 0, perMetre);
                var (best, at) = (0f, 0);
                for (var f = 0; f <= last; f++)
                    if (Apart(still, Shape(me, clip.Name, clip.Play, f, 0, perMetre)) is var share && share > best) (best, at) = (share, f);
                report.Rows.Add(new OutlineRow
                {
                    Level = best < OutlineLimits.WindupFail ? "fail" : best < OutlineLimits.WindupWarn ? "warn" : "pass", Measure = "windup", Other = clip.Name, Metres = metres, Share = best,
                    Text = FormattableString.Invariant($"{clip.Name} at {metres:0} m from the front: {best * 100:0}% apart from his idle at its most ({clip.Name}:{at})"),
                });
            }
        }
        if (Project.Current.Of(path)?.CarriesHigh is { Length: > 0 } high) Carry(report, me, high, only);
        return report;
    }

    private static readonly (string Name, float Yaw)[] Round = [("front", 0), ("three-quarter", 40), ("one side", 90), ("behind", 180), ("the other side", 270)];

    private static void Carry(OutlineReport report, Figure me, string high, string? only)
    {
        int thing = me.Props.FindIndex(p => p.Name == high), hips = me.Rig.Find("mixamorig:Hips"), neck = me.Rig.Find("mixamorig:Neck");
        int left = me.Rig.Find("mixamorig:LeftArm"), right = me.Rig.Find("mixamorig:RightArm");
        if (thing < 0 || hips < 0 || neck < 0 || left < 0 || right < 0) return;
        const float metres = OutlineLimits.CarryMetres;
        var perMetre = OutlineLimits.PixelsPerMetreAtOne / metres;
        var side = Size(perMetre);
        foreach (var clip in ScoreClips.Load(me.Rig, only).Where(c => c.Name is "idle" or "walk" or "run"))
        {
            var (least, seen, seenAt) = (1f, "", 0);
            var (lean, leanAt) = (0f, 0);
            for (var f = 0; f < clip.Play.Frames; f += 2)
            {
                var heads = clip.Play.Heads[f];
                var back = Vector3.Normalize(heads[neck] - heads[hips]);
                if (MathF.Acos(Math.Clamp(back.Y, -1f, 1f)) * 180 / MathF.PI is var off && off > lean) (lean, leanAt) = (off, f);
                var shoulders = (int)(MathF.Max(heads[left].Y, heads[right].Y) * me.Scale * perMetre + side * Floor);
                foreach (var (name, yaw) in Round)
                {
                    var body = Shape(me, clip.Name, clip.Play, f, yaw, perMetre, p => p != thing);
                    var held = Shape(me, clip.Name, clip.Play, f, yaw, perMetre, p => p == thing);
                    int all = 0, clear = 0;
                    for (var i = 0; i < held.Length; i++)
                    {
                        if (!held[i]) continue;
                        all++;
                        if (!body[i] && i / side > shoulders) clear++;
                    }
                    if (all > 0 && clear / (float)all < least) (least, seen, seenAt) = (clear / (float)all, name, f);
                }
            }
            report.Rows.Add(new OutlineRow
            {
                Level = least < OutlineLimits.CarryFail ? "fail" : least < OutlineLimits.CarryWarn ? "warn" : "pass", Measure = "carry", Other = clip.Name, Metres = metres, Share = least,
                Text = FormattableString.Invariant($"{clip.Name} at {metres:0} m: {least * 100:0}% of his {high} clear above the shoulders at its least ({clip.Name}:{seenAt}, {seen})"),
            });
            report.Rows.Add(new OutlineRow
            {
                Level = lean > OutlineLimits.LeanFail ? "fail" : lean > OutlineLimits.LeanWarn ? "warn" : "pass", Measure = "back", Other = clip.Name, Metres = metres, Share = lean / 90,
                Text = FormattableString.Invariant($"{clip.Name}: his back {lean:0} degrees off upright at its most ({clip.Name}:{leanAt})"),
            });
        }
    }

    // The posed surface as a filled shape, in pixels, his hips' column in the middle and the floor at the foot;
    // with `part`, only what it says yes to: a prop by its place in Props, the body by -1.
    private static bool[] Shape(Figure figure, string clip, ClipPlayback play, int frame, float yaw, float perMetre, Func<int, bool>? part = null)
    {
        var skin = play.Skin(frame).P;
        var mesh = figure.Rig.Mesh;
        var gone = figure.Gone(clip, play, frame);
        var side = Size(perMetre);
        var shape = new bool[side * side];
        var (sin, cos) = MathF.SinCos(yaw * MathF.PI / 180);
        var middle = Vector3.Zero;
        var hips = play.Heads[frame][0];
        middle = new Vector3(hips.X, 0, hips.Z);
        Vector2 At(int v)
        {
            var p = (skin[v] - middle) * figure.Scale;
            return new Vector2((p.X * cos + p.Z * sin) * perMetre + side / 2f, p.Y * perMetre + side * Floor);
        }
        var file = figure.Rig.File;
        var weld = mesh.Weld;
        foreach (var face in file.Faces)
        {
            if (gone.Count > 0 && gone.Any(p => face[0] >= figure.Props[p].Start && face[0] < figure.Props[p].Start + figure.Props[p].Count)) continue;
            if (part != null && !part(figure.Props.FindIndex(p => face[0] >= p.Start && face[0] < p.Start + p.Count))) continue;
            var a = At(weld[face[0]]);
            for (var k = 2; k < face.Length; k++) Fill(shape, side, a, At(weld[face[k - 1]]), At(weld[face[k]]));
        }
        return shape;
    }

    private const float Floor = 0.12f;      // the floor's height in the picture, of its side

    private static int Size(float perMetre) => (int)MathF.Ceiling(4.5f * perMetre);

    private static void Fill(bool[] shape, int side, Vector2 a, Vector2 b, Vector2 c)
    {
        int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), x1 = Math.Min(side - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), y1 = Math.Min(side - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        static float Cross(Vector2 o, Vector2 p, Vector2 q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                if (shape[y * side + x]) continue;
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float u = Cross(a, b, p), v = Cross(b, c, p), w = Cross(c, a, p);
                if (u >= 0 && v >= 0 && w >= 0 || u <= 0 && v <= 0 && w <= 0) shape[y * side + x] = true;
            }
    }

    private static float Apart(bool[] a, bool[] b)
    {
        int both = 0, any = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] && b[i]) both++;
            if (a[i] || b[i]) any++;
        }
        return any == 0 ? 0 : 1 - both / (float)any;
    }

    public static string Table(OutlineReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"outline: {report.Fails} fail, {report.Warns} warn");
        foreach (var r in report.Rows.OrderBy(r => r.Level switch { "fail" => 0, "warn" => 1, _ => 2 })) sb.AppendLine($"  {r.Level.ToUpperInvariant(),-4} {r.Measure,-7} {r.Text}");
        return sb.ToString();
    }

    public static JsonObject Json(OutlineReport report) => new()
    {
        ["fails"] = report.Fails, ["warns"] = report.Warns,
        ["rows"] = new JsonArray([.. report.Rows.Select(r => (JsonNode)new JsonObject { ["level"] = r.Level, ["measure"] = r.Measure, ["other"] = r.Other, ["metres"] = r.Metres, ["share"] = Math.Round(r.Share, 3), ["text"] = r.Text })]),
    };
}
