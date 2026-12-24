//
//  `rig feet`: each foot's contacts with the ground in every clip, and how far it slides in them.
//  A contact is decided by the sole alone, its height and its vertical motion, never by how far it
//  moves over the ground (a skating foot is still on the ground):
//
//    on the ground  the foot's sole vertices (those whose bone is the foot, its ball or its toes;
//                   a boot's too, on a kit) within Touch of the ground (the feet's lowest point at
//                   rest) and moving up or down by at most Lift a frame;
//    standing       at least Patch of the sole vertices that touch the ground at rest are on it in
//                   both frames of a pair (a heel, a ball: not a toe or a claw skimming by);
//    contact        at least MinFrames frames in a row standing: from its touch-down to its lift-off.
//
//  Slide is measured on the vertices on the ground in both frames of a step (a heel rolling onto
//  its toes has none that move: no slide), by their centre's step over the ground (a foot turning
//  on its ball turns about it: no slide), less what the game does to the model while it plays the
//  clip: a clip played in place (root_speed) has its belt taken off (the root's speed along the
//  way the grounded feet travel), a clip played while the game turns him (Score/ClipTurns.cs) its
//  turn (the planted foot goes round the model's origin the other way). A clip whose feet go round
//  steadily with no turn named has the turn they fit taken off, and is a warning that names it.
//  A death clip (die*, death*) counts only what the feet do once the body lies still, and how far
//  its last frame ends in the floor. Per contact: how far it gets from where it touched down (what
//  is judged), the path, the fastest step over the ground (m/s), how far the sole sinks under the
//  ground or floats over it while down. Everything at the drawn size
//  (ScoreTarget: art.cfg's `scale`). Limits in FootLimits (README "Foot slide").
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public static class FootLimits
{
    public const float Touch = 0.012f;          // of the height: a sole this close to the ground is on it
    public const float Lift = 0.004f;           // of the height a frame: up or down more is not standing
    public const int MinFrames = 3;             // a shorter touch is a foot passing over the ground
    public const float Patch = 0.25f;           // of the sole flat on the ground at rest: standing on it
    public const float SlideWarn = 1, SlideFail = 2;        // cm slid in one contact, at the drawn size
    public const float SinkWarn = 1, SinkFail = 2;          // cm under the ground while down
}

public sealed class FootContact
{
    public string Side = "", Clip = "";
    public int Down, Up;                        // touch-down and lift-off frames
    public float SlideCm, PathCm, PeakMps;      // slid: the farthest from its touch-down, the path; the fastest step over the ground
    public float SinkCm, FloatCm;               // under the ground at its deepest, the sole's highest while down
    public float? FitTurn;                      // degrees a cycle the feet go round with no turn named (taken off; a warning at most)
    public float Score => MathF.Max(SlideCm / FootLimits.SlideFail, SinkCm / FootLimits.SinkFail);
    public string Level => FitTurn != null && Raw != "pass" ? "warn" : Raw;
    private string Raw => SlideCm > FootLimits.SlideFail || SinkCm > FootLimits.SinkFail ? "fail"
        : SlideCm > FootLimits.SlideWarn || SinkCm > FootLimits.SinkWarn ? "warn" : "pass";
    public string Where => $"{Clip}:{Down}-{Up}";
}

public sealed class FootReport
{
    public List<FootContact> Contacts = [];
    public int Clips, Frames;
    public float Scale = 1;
    public List<string> NoContact = [];         // clips where neither foot stands (a leap, a fall)
    public List<(string Clip, float Cm, string Part)> EndsUnder = [];       // a death clip's last frame in the floor
    public int Fails => Contacts.Count(c => c.Level == "fail") + EndsUnder.Count(e => e.Cm > FootLimits.SinkFail);
    public int Warns => Contacts.Count(c => c.Level == "warn") + EndsUnder.Count(e => e.Cm > FootLimits.SinkWarn && e.Cm <= FootLimits.SinkFail);
}

public static class FootScan
{
    // The sole: per side the vertices whose dominant bone is the foot, its ball or its toes.
    public static Dictionary<string, int[]> Soles(Rigged rig)
    {
        var canonical = rig.Bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        var soles = new Dictionary<string, int[]>();
        foreach (var side in new[] { "left", "right" })
        {
            var bones = new[] { "foot", "toebase", "toeend" }.Select(b => Array.IndexOf(canonical, side + b)).Where(b => b >= 0).ToArray();
            if (bones.Length == 0) continue;
            var list = Enumerable.Range(0, rig.Mesh.P.Length).Where(v => bones.Contains(rig.Dominant(v))).ToArray();
            if (list.Length > 0) soles[side] = list;
        }
        return soles;
    }

    public static bool IsDeath(string clip) => clip.StartsWith("die", StringComparison.OrdinalIgnoreCase) || clip.StartsWith("death", StringComparison.OrdinalIgnoreCase);

    // A death clip: the first frame from which the body lies still (no joint moves 0.2% of the
    // height a frame from there to the end).
    public static int StillFrom(Rigged rig, ClipPlayback play)
    {
        var still = play.Frames - 1;
        bool Moves(int f)
        {
            for (var j = 0; j < play.Heads[f].Length; j++)
                if ((play.Heads[f][j] - play.Heads[f - 1][j]).Length() >= 0.002f * rig.Mesh.H) return true;
            return false;
        }
        while (still > 0 && !Moves(still)) still--;
        return still;
    }

    // One clip's contacts. scale: the drawn size. turn: degrees a cycle the game turns him while
    // it plays (ClipTurns; null: none named, fitted when the feet go round steadily). trace: each
    // frame's sole, side by side.
    // carry: told the belt (model units a frame) and the turn a frame the planted feet were measured
    // against (`clip fix plant` pins a foot to them).
    public static List<FootContact> Contacts(Rigged rig, string clip, ClipPlayback play, float scale, Dictionary<string, int[]>? soles = null, StringBuilder? trace = null, float? turn = null,
        Action<Vector3, Matrix4x4>? carry = null)
    {
        soles ??= Soles(rig);
        var contacts = new List<FootContact>();
        if (soles.Count == 0) return contacts;
        var h = rig.Mesh.H;
        var ground = soles.Values.SelectMany(v => v).Min(v => rig.Mesh.P[v].Y);
        var frames = play.Frames;
        var fps = play.Anim.Fps > 0 ? play.Anim.Fps : 24;
        var touch = FootLimits.Touch * h;
        var lift = FootLimits.Lift * h;

        // Per side and frame pair: the sole vertices on the ground in both, their centre in each (over the ground).
        var from = IsDeath(clip) ? StillFrom(rig, play) : 0;
        var steps = new Dictionary<string, (bool On, Vector3 A, Vector3 B, float Low, float High)[]>();
        foreach (var (side, sole) in soles)
        {
            var row = new (bool, Vector3, Vector3, float, float)[Math.Max(0, frames - 1)];
            var flat = sole.Count(v => rig.Mesh.P[v].Y - ground <= touch);
            var patch = Math.Max(3, (int)MathF.Ceiling(FootLimits.Patch * flat));
            for (var f = 0; f + 1 < frames; f++)
            {
                var a = play.Skin(f).P;
                var b = play.Skin(f + 1).P;
                var moved = 0;
                Vector3 sumA = Vector3.Zero, sumB = Vector3.Zero;
                float low = float.MaxValue, high = float.MinValue;
                foreach (var v in sole)
                {
                    var ya = a[v].Y - ground;
                    var yb = b[v].Y - ground;
                    if (ya > touch || yb > touch || MathF.Abs(yb - ya) > lift) continue;
                    sumA += new Vector3(a[v].X, 0, a[v].Z);
                    sumB += new Vector3(b[v].X, 0, b[v].Z);
                    moved++;
                    low = MathF.Min(low, MathF.Min(ya, yb));
                    high = MathF.Max(high, MathF.Max(ya, yb));
                }
                var lowest = sole.Min(v => a[v].Y) - ground;
                row[f] = moved < patch || f < from ? (false, Vector3.Zero, Vector3.Zero, 0, 0) : (true, sumA / moved, sumB / moved, low, high);
                trace?.AppendLine(FormattableString.Invariant($"{side} {f}: lowest {lowest * scale * 100:0.00} cm, {moved} of {sole.Length} down (standing from {patch}), step {(moved > 0 ? (sumB - sumA).Length() / moved * fps * scale : 0):0.00} m/s"));
            }
            steps[side] = row;
        }

        // A clip played in place: its feet ride a belt while down (the root's speed, along the way
        // the grounded feet travel).
        var belt = Vector3.Zero;
        if (Math.Abs(play.Anim.RootSpeed) > 0.02 * h)
        {
            var sum = Vector3.Zero;
            foreach (var row in steps.Values) foreach (var s in row) if (s.On) sum += s.B - s.A;
            if (sum.LengthSquared() > 1e-12f) belt = Vector3.Normalize(sum) * (float)(Math.Abs(play.Anim.RootSpeed) / fps);
        }
        // A clip played while the game turns him: the planted feet go round the model's origin the
        // other way, by the turn over the clip's length. None named: the turn the feet fit, taken
        // when it explains most of their motion and comes to 20 degrees a cycle or more.
        var cycle = Math.Max(1, frames - 1);
        float? fitted = null;
        if (turn == null)
        {
            double weighed = 0, angle = 0, raw = 0;
            foreach (var row in steps.Values)
                foreach (var s in row)
                {
                    if (!s.On) continue;
                    var r2 = s.A.X * s.A.X + s.A.Z * s.A.Z;
                    if (r2 < 1e-8f) continue;
                    var d = MathF.Atan2(s.A.Z * s.B.X - s.A.X * s.B.Z, s.A.X * s.B.X + s.A.Z * s.B.Z);
                    angle += d * r2;
                    weighed += r2;
                    raw += (s.B - s.A).Length();
                }
            if (weighed > 0)
            {
                var perFrame = (float)(angle / weighed);
                var degrees = -perFrame * cycle * 180 / MathF.PI;
                double left = 0;
                var spin = Matrix4x4.CreateRotationY(perFrame);
                foreach (var row in steps.Values) foreach (var s in row) if (s.On) left += (s.B - Vector3.Transform(s.A, spin)).Length();
                if (MathF.Abs(degrees) >= 20 && left < 0.5 * raw) fitted = degrees;
            }
        }
        var turning = turn ?? fitted;
        var round = turning is { } t ? Matrix4x4.CreateRotationY(-t * MathF.PI / 180 / cycle) : Matrix4x4.Identity;
        carry?.Invoke(belt, round);

        foreach (var (side, row) in steps)
        {
            for (var f = 0; f < row.Length;)
            {
                if (!row[f].On) { f++; continue; }
                var end = f;
                while (end < row.Length && row[end].On) end++;
                // Pairs f..end-1 on the ground: frames f..end.
                if (end - f + 1 >= FootLimits.MinFrames)
                {
                    var c = new FootContact { Side = side, Clip = clip, Down = f, Up = end, FitTurn = fitted };
                    var net = Vector3.Zero;
                    float path = 0, span = 0, peak = 0, low = float.MaxValue, high = float.MinValue;
                    for (var k = f; k < end; k++)
                    {
                        var step = row[k].B - Vector3.Transform(row[k].A, round) - belt;
                        net += step;
                        span = MathF.Max(span, net.Length());
                        path += step.Length();
                        peak = MathF.Max(peak, step.Length() * (float)fps);
                        low = MathF.Min(low, row[k].Low);
                        high = MathF.Max(high, row[k].High);
                    }
                    c.SlideCm = span * scale * 100;
                    c.PathCm = path * scale * 100;
                    c.PeakMps = peak * scale;
                    c.SinkCm = MathF.Max(0, -low) * scale * 100;
                    c.FloatCm = MathF.Max(0, high) * scale * 100;
                    contacts.Add(c);
                }
                f = end;
            }
        }
        return contacts;
    }

    public static FootReport Run(Rigged rig, List<ScoreClip> clips, float scale)
    {
        var report = new FootReport { Clips = clips.Count, Scale = scale };
        var soles = Soles(rig);
        var found = new List<FootContact>[clips.Count];
        Parallel.For(0, clips.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) },
            i => found[i] = Contacts(rig, clips[i].Name, clips[i].Play, scale, soles, null, ClipTurns.Of(rig.Path, clips[i].Name)));
        for (var i = 0; i < clips.Count; i++)
        {
            report.Frames += clips[i].Play.Frames;
            report.Contacts.AddRange(found[i]);
            if (found[i].Count == 0) report.NoContact.Add(clips[i].Name);
            if (!IsDeath(clips[i].Name)) continue;
            // How far its last frame ends in the floor (the body's lowest point under the feet's ground at rest).
            var ground = soles.Values.SelectMany(v => v).DefaultIfEmpty(-1).Min(v => v >= 0 ? rig.Mesh.P[v].Y : rig.Mesh.Min.Y);
            var last = clips[i].Play.Skin(clips[i].Play.Frames - 1).P;
            var deepest = 0;
            for (var v = 1; v < last.Length; v++) if (last[v].Y < last[deepest].Y) deepest = v;
            var under = (ground - last[deepest].Y) * scale * 100;
            if (under > 0.05f) report.EndsUnder.Add((clips[i].Name, under, rig.Dominant(deepest) is var b and >= 0 ? PoseTest.Segment(rig, b) : ""));
        }
        report.Contacts.Sort((a, b) => b.Score.CompareTo(a.Score));
        return report;
    }

    public static string Table(FootReport report, int top)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"feet: {report.Fails} fail, {report.Warns} warn; {report.Contacts.Count} contacts over {report.Clips} clips ({report.Frames} frames), drawn x{report.Scale:0.##}" +
                      (report.NoContact.Count > 0 ? $"; no foot down in {string.Join(", ", report.NoContact)}" : ""));
        foreach (var (clip, cm, part) in report.EndsUnder)
            sb.AppendLine($"  {(cm > FootLimits.SinkFail ? "FAIL" : cm > FootLimits.SinkWarn ? "WARN" : "PASS"),-4} {clip}: its last frame ends {cm:0.0} cm in the floor ({part})");
        foreach (var c in report.Contacts.Take(top))
            sb.AppendLine($"  {c.Level.ToUpperInvariant(),-4} {c.Side,-5} {c.Where,-22} slides {c.SlideCm,5:0.0} cm (path {c.PathCm:0.0}), fastest {c.PeakMps:0.00} m/s" +
                          $"{(c.SinkCm > 0.05f ? $", {c.SinkCm:0.0} cm under the ground" : "")}, sole up to {c.FloatCm:0.0} cm while down" +
                          (c.FitTurn is { } fit ? $"; its feet go round {fit:+0;-0} deg a cycle with no turn named (taken off: name it in ClipTurns if the game turns him by it)" : ""));
        return sb.ToString();
    }

    public static JsonObject Json(FootReport report)
    {
        var rows = new JsonArray();
        foreach (var c in report.Contacts)
            rows.Add(new JsonObject
            {
                ["level"] = c.Level, ["side"] = c.Side, ["clip"] = c.Clip, ["down"] = c.Down, ["up"] = c.Up,
                ["slide_cm"] = Math.Round(c.SlideCm, 2), ["path_cm"] = Math.Round(c.PathCm, 2), ["peak_mps"] = Math.Round(c.PeakMps, 3),
                ["sink_cm"] = Math.Round(c.SinkCm, 2), ["float_cm"] = Math.Round(c.FloatCm, 2),
                ["fit_turn_deg"] = c.FitTurn is { } fit ? Math.Round(fit, 1) : null,
            });
        return new JsonObject
        {
            ["fails"] = report.Fails, ["warns"] = report.Warns, ["clips"] = report.Clips, ["frames"] = report.Frames, ["scale"] = report.Scale,
            ["no_contact"] = new JsonArray([.. report.NoContact.Select(n => (JsonNode)n)]), ["contacts"] = rows,
            ["ends_under"] = new JsonArray([.. report.EndsUnder.Select(e => (JsonNode)new JsonObject { ["clip"] = e.Clip, ["cm"] = Math.Round(e.Cm, 2), ["part"] = e.Part })]),
        };
    }
}
