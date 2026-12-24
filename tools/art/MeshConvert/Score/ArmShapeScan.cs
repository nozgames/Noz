//
//  `rig arms`: does an arm read as bone and muscle, or as a hose? An arm can pass `rig twist`,
//  `rig rings` and the width of the elbow's weight band and still look like rubber.
//  Six measures of each arm, the first two of the mesh at rest, the rest of
//  every frame of every clip:
//
//    outline    the thickness down the arm: the upper arm's most, the elbow's least, the forearm's
//               most. A hose only tapers; an arm narrows at the elbow and swells below it
//               (swell = forearm over elbow).
//    sharp      the share of the elbow's bend the skin takes within one elbow radius of the joint,
//               each way (by its weights): a hinge takes most of it there.
//    hinge      the elbow bends about one axis, the one its shape was made for. off = how far the
//               bend's axis is turned from that hinge about the forearm (and about the upper arm):
//               an arm that bends sideways, its muscles on the wrong side, looks boneless however
//               sharp the skin is. The hinge is the rest pose's when the arm is bent there by
//               RestBend or more, else the axis the clips bend it about most (its middle), so off is
//               then how much that axis wanders.
//    corner     the outside of a bent elbow, looked at square to the bend: a bone makes one point of it
//               stand out over a wide arc of directions, a hose turns evenly and no point does (degrees
//               one point of the skin is the furthest out for, the middle of the frames bent by CornerBend).
//    straight   the share of the time the elbow is bent under Straight degrees: a limb without an elbow.
//    turn       the hand's turn about the forearm from the hinge (pronation), the most held over
//               TurnHeld seconds, in every clip.
//
//  Three of them are the hose (ArmShapeLimits, README "Arms"): an arm whose bend is off its hinge over
//  half its clips, and a thick arm without a corner at its elbow, or whose forearm is no thicker than
//  the elbow. The rest warn.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public static class ArmShapeLimits
{
    // Degrees off the hinge, the middle of the clips. Good arms 3 to 15; one that read as
    // rubber 52, over OffClip in 29 of 31 clips.
    public const float Off = 25f, OffClip = 40f;
    // An arm thicker than Thick (the elbow's radius of the arm's length) needs an elbow one can see; the slim ones
    // (0.06 to 0.13) read by their bend alone. A thick one (0.18, 0.20) read as a hose at 40 and 45 degrees of corner. Of
    // three shapes shown blind the one of 60 was put first, 14 times of 16, and the one of 50 called pinched.
    // Swell: only no thinner than the elbow. More of it is no better: at 1.24 the forearm looks plugged on.
    public const float Thick = 0.16f, Corner = 50f, Swell = 1.02f;
    public const float CornerBend = 50f, CornerStep = 5f, CornerArc = 60f, CornerSame = 0.03f;     // degrees; the last of the upper arm's length: one point
    public const float Sharp = 0.55f;           // of the bend within a radius of the joint, at least
    public const float Bent = 25f;              // degrees: under it the bend has no axis to read
    public const float RestBend = 8f;
    public const float Straight = 20f, StraightTime = 0.35f;    // degrees; the share of all its frames, at most (a stiff arm 37%, good ones up to 25%)
    public const float Turn = 110f, TurnHeld = 0.1f;            // degrees; seconds
    public const int FewFrames = 5;             // a clip with fewer bent frames has no hinge read
    public const int Stations = 24;
}

public sealed class ArmShapeClip
{
    public string Name = "";
    public float Bend, Off, OffUpper, Straight, Turn;       // the middle frame's bend and off; the share of it straight; the most turned, held
    public int Read, Frames;                                // frames bent enough to read a hinge
}

public sealed class ArmShape
{
    public string Side = "";
    public float Upper, Elbow, Fore, Radius;                // metres
    public float UpperAt, ElbowAt, ForeAt;                  // of the arm's length, 0 the shoulder, 1 the wrist
    public float Swell, Sharp, Slim;                        // Slim: the elbow's radius of the arm's length
    public float Corner = 180f;                             // degrees; 180: never bent enough to tell
    public float Off, Straight;                             // over the clips: the middle one's off, the share of all frames straight
    public bool RestHinge;
    public List<ArmShapeClip> Clips = [];
    public List<string> Faults = [];
    public string Level = "pass";
}

public static class ArmShapeScan
{
    public static List<ArmShape> Run(Rigged rig, List<ScoreClip> clips)
    {
        var rows = new List<ArmShape>();
        foreach (var side in new[] { "Left", "Right" })
        {
            int arm = rig.Find(side + "Arm"), fore = rig.Find(side + "ForeArm"), hand = rig.Find(side + "Hand");
            if (arm < 0 || fore < 0 || hand < 0) continue;
            var row = new ArmShape { Side = side };
            Outline(rig, row, arm, fore, hand);
            row.Sharp = Sharpness(rig, row.Radius, arm, fore, hand);
            Motion(rig, row, clips, arm, fore, hand);
            row.Corner = CornerOf(rig, clips, arm, fore, hand);
            Judge(row);
            rows.Add(row);
        }
        return rows;
    }

    // The thickness (a section's mean radius) at Stations places down each bone, the cuts turning
    // from one bone's way to the other's round the elbow.
    private static void Outline(Rigged rig, ArmShape row, int arm, int fore, int hand)
    {
        Vector3 a = rig.Head[arm], e = rig.Head[fore], h = rig.Head[hand];
        Vector3 u = Vector3.Normalize(e - a), f = Vector3.Normalize(h - e);
        float lu = (e - a).Length(), lf = (h - e).Length();
        var n = ArmShapeLimits.Stations;
        row.Elbow = float.PositiveInfinity;
        for (var k = 0; k <= 2 * n; k++)
        {
            var upper = k <= n;
            var t = upper ? k / (float)n : (k - n) / (float)n;
            var p = upper ? Vector3.Lerp(a, e, t) : Vector3.Lerp(e, h, t);
            var near = upper ? Math.Clamp((t - 0.7f) / 0.3f, 0, 1) * 0.5f : 1 - Math.Clamp((0.3f - t) / 0.3f, 0, 1) * 0.5f;
            var section = RigProbe.Section(rig.Mesh, p, Vector3.Normalize(Vector3.Lerp(u, f, near)));
            if (section.Contour == null || !section.Contains) continue;
            var r = section.Radius;
            var at = (upper ? t * lu : lu + t * lf) / (lu + lf);
            if (upper && t is > 0.35f and < 0.75f && r > row.Upper) (row.Upper, row.UpperAt) = (r, at);
            if ((upper ? t >= 0.75f : t <= 0.12f) && r < row.Elbow) (row.Elbow, row.ElbowAt) = (r, at);
            if (!upper && t is > 0.12f and < 0.6f && r > row.Fore) (row.Fore, row.ForeAt) = (r, at);
        }
        if (float.IsInfinity(row.Elbow)) row.Elbow = 0;
        row.Swell = row.Elbow > 0 ? row.Fore / row.Elbow : 0;
        row.Radius = row.Elbow;
        row.Slim = row.Elbow / MathF.Max(lu + lf, 1e-6f);
    }

    // Of the bend, what the skin has taken a radius past the joint less what it had a radius before it.
    private static float Sharpness(Rigged rig, float radius, int arm, int fore, int hand)
    {
        Vector3 a = rig.Head[arm], e = rig.Head[fore], h = rig.Head[hand];
        Vector3 u = Vector3.Normalize(e - a), f = Vector3.Normalize(h - e), m = Vector3.Normalize(u + f);
        float[] ownArm = ScoreClips.Own(rig, arm), own = ScoreClips.Own(rig, fore), ownHand = ScoreClips.Own(rig, hand);
        float before = 0, after = 0;
        int nb = 0, na = 0;
        for (var v = 0; v < own.Length; v++)
        {
            if (ownArm[v] < 0.5f || ownHand[v] > 0.5f) continue;
            var s = Vector3.Dot(rig.Mesh.P[v] - e, m) / radius;
            if (s is > -1.6f and < -0.7f) { before += own[v]; nb++; }
            if (s is < 1.6f and > 0.7f) { after += own[v]; na++; }
        }
        return na == 0 || nb == 0 ? 1 : after / na - before / nb;
    }

    private static void Motion(Rigged rig, ArmShape row, List<ScoreClip> clips, int arm, int fore, int hand)
    {
        Vector3 ru = Vector3.Normalize(rig.Head[fore] - rig.Head[arm]), rf = Vector3.Normalize(rig.Head[hand] - rig.Head[fore]);
        var rest = Vector3.Cross(ru, rf);
        row.RestHinge = MathF.Asin(Math.Clamp(rest.Length(), 0, 1)) * 180 / MathF.PI >= ArmShapeLimits.RestBend;
        Matrix4x4 Turned(Matrix4x4[] world, int b) => Matrix4x4.Invert(rig.Bones[b].Model, out var i) ? i * world[b] : Matrix4x4.Identity;

        // Each frame's bend axis brought back to the rest pose by the upper arm and by the forearm.
        var frames = new List<(int Clip, float Bend, Vector3 InUpper, Vector3 InFore, Vector3 Way, Matrix4x4 Fore, Matrix4x4 Hand)>();
        for (var c = 0; c < clips.Count; c++)
        {
            var play = clips[c].Play;
            for (var k = 0; k < play.Frames; k++)
            {
                var heads = play.Heads[k];
                Vector3 u = Vector3.Normalize(heads[fore] - heads[arm]), f = Vector3.Normalize(heads[hand] - heads[fore]);
                var axis = Vector3.Cross(u, f);
                var bend = MathF.Atan2(axis.Length(), Vector3.Dot(u, f)) * 180 / MathF.PI;
                Matrix4x4 du = Turned(play.World[k], arm), df = Turned(play.World[k], fore);
                Matrix4x4.Invert(du, out var iu);
                Matrix4x4.Invert(df, out var i);
                frames.Add((c, bend, Vector3.TransformNormal(axis, iu), Vector3.TransformNormal(axis, i), f, df, Turned(play.World[k], hand)));
            }
        }
        Vector3 hingeUpper = Flat(rest, ru), hingeFore = Flat(rest, rf);
        if (!row.RestHinge)
        {
            // No bend at rest: the axis the clips bend it about, each frame by its bend (the axis' length).
            Vector3 su = default, sf = default;
            foreach (var x in frames)
                if (x.Bend >= ArmShapeLimits.Bent) { su += Flat(x.InUpper, ru); sf += Flat(x.InFore, rf); }
            (hingeUpper, hingeFore) = (Flat(su, ru), Flat(sf, rf));
        }
        for (var c = 0; c < clips.Count; c++)
        {
            var mine = frames.Where(x => x.Clip == c).ToList();
            if (mine.Count == 0) continue;
            var bent = mine.Where(x => x.Bend >= ArmShapeLimits.Bent).ToList();
            var clip = new ArmShapeClip
            {
                Name = clips[c].Name, Frames = mine.Count, Read = bent.Count,
                Bend = Middle(mine.Select(x => x.Bend)), Straight = mine.Count(x => x.Bend < ArmShapeLimits.Straight) / (float)mine.Count,
                Off = Middle(bent.Select(x => MathF.Abs(Angle(hingeFore, Flat(x.InFore, rf), rf)))),
                OffUpper = Middle(bent.Select(x => MathF.Abs(Angle(hingeUpper, Flat(x.InUpper, ru), ru)))),
            };
            // The hand's turn about the forearm, counted from the bend's own axis: what the wrist and forearm must give.
            var window = Math.Max(1, (int)MathF.Ceiling((float)(ArmShapeLimits.TurnHeld * clips[c].Fps)));
            var turns = mine.Select(x =>
            {
                Matrix4x4.Invert(x.Fore, out var i);
                var carried = Vector3.TransformNormal(hingeFore, x.Hand * i);
                var roll = Angle(hingeFore, Flat(carried, rf), rf);
                return x.Bend >= ArmShapeLimits.Bent ? ScoreClips.Wrap(roll - Angle(hingeFore, Flat(x.InFore, rf), rf)) : roll;
            }).ToArray();
            for (var k = 0; k + window <= turns.Length; k++)
            {
                var least = turns.Skip(k).Take(window).MinBy(MathF.Abs);
                if (MathF.Abs(least) > MathF.Abs(clip.Turn)) clip.Turn = least;
            }
            row.Clips.Add(clip);
        }
    }

    // The elbow's outside in the plane of the bend: for each direction round the way it points, the point of
    // the skin furthest out; the widest run of directions one point holds.
    private static float CornerOf(Rigged rig, List<ScoreClip> clips, int arm, int fore, int hand)
    {
        var found = new List<float>();
        var steps = (int)(2 * ArmShapeLimits.CornerArc / ArmShapeLimits.CornerStep) + 1;
        var furthest = new Vector2[steps];
        var most = new float[steps];
        foreach (var clip in clips)
            for (var k = 0; k < clip.Play.Frames; k += 3)
            {
                var heads = clip.Play.Heads[k];
                Vector3 e = heads[fore], u = Vector3.Normalize(e - heads[arm]), f = Vector3.Normalize(heads[hand] - e);
                if (MathF.Acos(Math.Clamp(Vector3.Dot(u, f), -1, 1)) * 180 / MathF.PI < ArmShapeLimits.CornerBend) continue;
                Vector3 way = Vector3.Normalize(u - f), side = Vector3.Normalize(Vector3.Cross(u, f)), along = Vector3.Cross(side, way);
                var length = (e - heads[arm]).Length();
                Array.Fill(most, float.NegativeInfinity);
                foreach (var p in clip.Play.Skin(k).P)
                {
                    var q = p - e;
                    if (q.Length() > 0.75f * length || MathF.Abs(Vector3.Dot(q, side)) > 0.3f * length) continue;
                    var at = new Vector2(Vector3.Dot(q, along), Vector3.Dot(q, way));
                    for (var s = 0; s < steps; s++)
                    {
                        var (sin, cos) = MathF.SinCos((s * ArmShapeLimits.CornerStep - ArmShapeLimits.CornerArc) * MathF.PI / 180);
                        var d = at.Y * cos + at.X * sin;
                        if (d > most[s]) (most[s], furthest[s]) = (d, at);
                    }
                }
                var best = 0;
                for (int s = 0, end; s < steps; s = end)
                {
                    for (end = s + 1; end < steps && Vector2.Distance(furthest[end], furthest[s]) < ArmShapeLimits.CornerSame * length; end++) { }
                    best = Math.Max(best, end - s);
                }
                found.Add(best * ArmShapeLimits.CornerStep);
            }
        return found.Count == 0 ? 180f : Middle(found);
    }

    private static Vector3 Flat(Vector3 v, Vector3 axis)
    {
        v -= axis * Vector3.Dot(v, axis);
        return v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : default;
    }

    private static float Angle(Vector3 from, Vector3 to, Vector3 axis) =>
        MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), axis), Vector3.Dot(from, to)) * 180 / MathF.PI;

    private static float Middle(IEnumerable<float> values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
    }

    public static void Judge(ArmShape row)
    {
        var level = 0;
        void Note(int l, string text)
        {
            level = Math.Max(level, l);
            row.Faults.Add(text);
        }
        var read = row.Clips.Where(c => c.Read >= ArmShapeLimits.FewFrames).ToList();
        row.Off = Middle(read.Select(c => c.Off));
        row.Straight = row.Clips.Count == 0 ? 0 : row.Clips.Sum(c => c.Straight * c.Frames) / row.Clips.Sum(c => c.Frames);
        var off = read.Where(c => c.Off > ArmShapeLimits.OffClip).OrderByDescending(c => c.Off).ToList();
        if (row.Off > ArmShapeLimits.Off)
            Note(2, $"bends off its hinge: {row.Off:0} deg about the forearm in its middle clip, over {ArmShapeLimits.OffClip:0} in {off.Count} of {read.Count} (worst {off.FirstOrDefault()?.Name}): turn the upper arm and the forearm until the elbow's own hinge lies across the bend, and give the rest of the hand's turn to the forearm");
        else if (off.Count > 0) Note(1, $"off its hinge by {string.Join(", ", off.Select(c => $"{c.Off:0} deg in {c.Name}"))}");
        if (row.Slim > ArmShapeLimits.Thick && row.Swell < ArmShapeLimits.Swell)
            Note(2, $"a hose: a thick arm (the elbow {row.Slim * 100:0}% of its length) whose forearm is {row.Swell:0.00} of the elbow (at least {ArmShapeLimits.Swell:0.00}): it only tapers");
        if (row.Slim > ArmShapeLimits.Thick && row.Corner < ArmShapeLimits.Corner)
            Note(2, $"a hose: its elbow has no point, {row.Corner:0} deg of the outside of the bend (at least {ArmShapeLimits.Corner:0}): one vertex out behind the joint that goes with the forearm, flat planes running into it");
        if (row.Sharp < ArmShapeLimits.Sharp) Note(1, $"{row.Sharp * 100:0}% of the bend falls within a radius of the elbow (at least {ArmShapeLimits.Sharp * 100:0}%): shorten the handover of its weights");
        if (row.Straight > ArmShapeLimits.StraightTime) Note(1, $"nearly straight (under {ArmShapeLimits.Straight:0} deg) {row.Straight * 100:0}% of the time");
        var turned = row.Clips.Where(c => MathF.Abs(c.Turn) > ArmShapeLimits.Turn).ToList();
        if (turned.Count > 0) Note(1, $"the hand turned past what a forearm gives: {string.Join(", ", turned.Select(c => $"{c.Turn:+0;-0} in {c.Name}"))}");
        row.Level = level == 2 ? "fail" : level == 1 ? "warn" : "pass";
    }

    public static string Table(List<ArmShape> rows)
    {
        var sb = new StringBuilder($"arms: {rows.Count(r => r.Level == "fail")} fail, {rows.Count(r => r.Level == "warn")} warn\n");
        foreach (var r in rows)
        {
            sb.Append($"  {r.Level.ToUpperInvariant(),-4} {r.Side,-5} upper {r.Upper * 100:0.0} cm at {r.UpperAt:0.00}, elbow {r.Elbow * 100:0.0} at {r.ElbowAt:0.00}, forearm {r.Fore * 100:0.0} at {r.ForeAt:0.00}: swell {r.Swell:0.00}; corner {r.Corner:0} deg; sharp {r.Sharp * 100:0}%; off its hinge {r.Off:0} deg ({(r.RestHinge ? "the rest pose's" : "the clips' own")}); straight {r.Straight * 100:0}% of the time\n");
            foreach (var f in r.Faults) sb.Append($"         {f}\n");
            foreach (var c in r.Clips) sb.Append($"         {c.Name,-20} bend {c.Bend,4:0}  off {c.Off,4:0} (upper {c.OffUpper,3:0}, {c.Read} of {c.Frames} frames)  straight {c.Straight * 100,3:0}%  turn {c.Turn,5:+0;-0}\n");
        }
        return sb.ToString();
    }

    public static JsonObject Json(List<ArmShape> rows) => new()
    {
        ["fails"] = rows.Count(r => r.Level == "fail"), ["warns"] = rows.Count(r => r.Level == "warn"),
        ["arms"] = new JsonArray([.. rows.Select(r => (JsonNode)new JsonObject
        {
            ["side"] = r.Side, ["level"] = r.Level, ["faults"] = new JsonArray([.. r.Faults.Select(f => (JsonNode)f)]),
            ["upper"] = R(r.Upper), ["elbow"] = R(r.Elbow), ["forearm"] = R(r.Fore), ["thick"] = R(r.Slim), ["swell"] = R(r.Swell), ["corner"] = R(r.Corner), ["sharp"] = R(r.Sharp),
            ["off"] = Math.Round(r.Off, 1), ["straight"] = R(r.Straight), ["hinge"] = r.RestHinge ? "rest" : "clips",
            ["clips"] = new JsonArray([.. r.Clips.Select(c => (JsonNode)new JsonObject
            {
                ["clip"] = c.Name, ["bend"] = Math.Round(c.Bend, 1), ["off"] = c.Read >= ArmShapeLimits.FewFrames ? Math.Round(c.Off, 1) : null,
                ["offUpper"] = c.Read >= ArmShapeLimits.FewFrames ? Math.Round(c.OffUpper, 1) : null, ["straight"] = R(c.Straight), ["turn"] = Math.Round(c.Turn, 1),
            })]),
        })]),
    };

    private static double R(float v) => Math.Round(v, 3);
}
