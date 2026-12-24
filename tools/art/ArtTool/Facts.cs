//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a clip is, measured from its own skeleton without any mesh: how long, whether its end is its
//  start, where it goes and how fast, how he turns, his hips, his feet, his hands. For finding a clip among
//  hundreds: what is told of one on a sheet is measured on the character (Motion).
//
//  Lengths are in legs (his hips over the ground at rest), so that a clip says the same on every body.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace NoZ.Art;

public sealed record Facts(float Length, bool Loop, bool Still)
{
    public const int Version = 3;                       // another: every file is measured again

    public string Unknown { get; init; } = "";          // why there is no more than that: it isn't a person's
    public float Way { get; init; }                     // over the ground, from first to last
    public float Speed { get; init; }                   // legs a second; of a clip played in place its feet's
    public float Heading { get; init; }                 // where to, in degrees from where he looks at rest, his left above 0
    public bool InPlace { get; init; }                  // he runs and stays where he is
    public float Turn { get; init; }                    // degrees, to his left above 0
    public float Low { get; init; }                     // of his hips, 1 as at rest
    public float High { get; init; }
    public float Air { get; init; }                     // seconds in one go with no foot on the ground
    public int Falls { get; init; }                     // of a foot
    public int Hand { get; init; }                      // the busy one: 1 left, -1 right, 0 both or none
    public float HandSpeed { get; init; }               // of the faster one, at its fastest
    public float HandAt { get; init; }                  // seconds
    public float Lying { get; init; }                   // which part of it
    public bool LiesFirst { get; init; }
    public bool LiesLast { get; init; }

    public bool Travels => !InPlace && Way > 1.2f;

    private const float Degrees = 180f / MathF.PI, Rate = 30f;

    // loop, speed (metres a second): what the clip's file says of itself, if it does.
    public static Facts Of(SourceClip clip, bool? loop = null, double speed = 0)
    {
        var count = MeshConvert.Rig.Clips.FrameCount(clip.Duration, Rate);
        var length = (float)clip.Duration;
        var step = count > 1 ? length / (count - 1) : 1f / Rate;
        var at = new Vector3[count][];
        var world = new Matrix4x4[clip.Names.Length];
        for (var f = 0; f < count; f++)
        {
            clip.WorldsAt(Math.Min(f * (double)step, clip.Duration), world);
            at[f] = [.. world.Select(m => m.Translation)];
        }
        var joints = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var j = 0; j < clip.Names.Length; j++) joints.TryAdd(ClipNames.Canonical(clip.Names[j]), j);
        int J(string name) => joints.GetValueOrDefault(name, -1);
        var rest = clip.Rest.Select(m => m.Translation).ToArray();

        int hips = J("hips"), neck = J("neck") >= 0 ? J("neck") : J("head"), leftLeg = J("leftupleg"), rightLeg = J("rightupleg");
        int[] foot = [J("leftfoot"), J("rightfoot")], toe = [J("lefttoebase"), J("righttoebase")], hand = [J("lefthand"), J("righthand")];
        var missing = new[] { ("hips", hips), ("neck", neck), ("legs", Math.Min(leftLeg, rightLeg)), ("feet", foot.Min()), ("hands", hand.Min()) }.Where(j => j.Item2 < 0).Select(j => j.Item1).ToArray();
        var known = Enumerable.Range(0, rest.Length).Where(j => clip.Parents[j] >= 0 || j == hips).ToArray();
        var leg = missing.Length == 0 ? rest[hips].Y - Lowest(rest, foot, toe) : known.Length == 0 ? 1f : 0.5f * (known.Max(j => rest[j].Y) - known.Min(j => rest[j].Y));
        if (leg < 1e-6f) leg = 1f;

        var most = 0f;
        foreach (var places in at) foreach (var j in known) most = MathF.Max(most, Vector3.Distance(places[j], at[0][j]));
        var facts = new Facts(length, loop ?? Closes(at, known, hips, leg, length), most < 0.015f * leg);
        if (missing.Length > 0) return facts with { Unknown = $"no person's skeleton (no {string.Join(", ", missing)})" };

        // ---- where he goes ----
        // From his front at rest, as the game turns him: in a run to the side his hips are turned half way.
        float Heading(Vector3 way)
        {
            var side = Motion.Flat(rest[leftLeg] - rest[rightLeg]);
            return MathF.Atan2(Vector3.Dot(way, side), Vector3.Dot(way, Vector3.Cross(side, Vector3.UnitY))) * Degrees;
        }
        var gone = Motion.Flat(at[^1][hips] - at[0][hips]);
        var turn = 0f;
        var (last, wide) = (Vector3.Zero, 0.7f * Vector3.Distance(rest[leftLeg], rest[rightLeg]));
        for (var f = 0; f < count; f++)
        {
            // On his side or over his head his legs say nothing of it.
            var side = Motion.Flat(at[f][leftLeg] - at[f][rightLeg]);
            if (side.Length() < wide || at[f][neck].Y < at[f][hips].Y) continue;
            if (last != default) turn += MathF.Atan2(Vector3.Cross(last, side).Y, Vector3.Dot(last, side)) * Degrees;
            last = side;
        }

        // ---- feet ----
        var ground = Lowest(rest, foot, toe);
        var down = new bool[count][];
        var (slid, times) = (Vector3.Zero, 0);
        for (var f = 0; f < count; f++)
        {
            down[f] = new bool[2];
            for (var i = 0; i < 2; i++) down[f][i] = Under(f, i) < 0.09f;
            for (var i = 0; f > 0 && i < 2; i++)
                if (down[f][i] && down[f - 1][i]) (slid, times) = (slid + Motion.Flat(Sole(f, i) - Sole(f - 1, i)), times + 1);
        }
        // A foot over the ground as at rest: its ankle or, on tiptoe, its toes.
        float Under(int f, int i) => (toe[i] < 0 ? at[f][foot[i]].Y - rest[foot[i]].Y : MathF.Min(at[f][foot[i]].Y - rest[foot[i]].Y, at[f][toe[i]].Y - rest[toe[i]].Y)) / leg;
        Vector3 Sole(int f, int i) => toe[i] < 0 ? at[f][foot[i]] : (at[f][foot[i]] + at[f][toe[i]]) * 0.5f;
        var (falls, air, off) = (0, 0f, 0);
        for (var f = 1; f < count; f++)
        {
            for (var i = 0; i < 2; i++) if (down[f][i] && !down[f - 1][i]) falls++;
            off = down[f][0] || down[f][1] ? 0 : off + 1;
            air = MathF.Max(air, off * step);
        }

        var belt = times > 0 ? slid / (times * step) : Vector3.Zero;
        var stays = gone.Length() < 0.6f * leg;
        var inPlace = stays && (speed > 0.02 || facts.Loop && falls > 1 && belt.Length() > 0.8f * leg);
        var way = inPlace ? -belt : gone;
        var pace = inPlace ? speed > 0.02 ? (float)speed / leg : belt.Length() / leg : gone.Length() / leg / MathF.Max(length, 1e-3f);

        // ---- his hands, and how he holds himself ----
        var (fast, when) = (new float[2], new float[2]);
        var (low, high, lying) = (float.MaxValue, float.MinValue, 0);
        for (var f = 0; f < count; f++)
        {
            for (var i = 0; f > 0 && f + 1 < count && i < 2; i++)
                if (Vector3.Distance(at[f + 1][hand[i]] - at[f + 1][hips], at[f - 1][hand[i]] - at[f - 1][hips]) / (2f * step * leg) is var v && v > fast[i]) (fast[i], when[i]) = (v, f * step);
            var hip = (at[f][hips].Y - ground) / leg;
            (low, high) = (MathF.Min(low, hip), MathF.Max(high, hip));
            if (Lies(f)) lying++;
        }
        bool Lies(int f) => at[f][neck] - at[f][hips] is var up && up.Y < 0.45f * up.Length() && at[f][hips].Y - ground < 0.6f * leg;
        var busy = fast[0] > 1.35f * fast[1] ? 0 : fast[1] > 1.35f * fast[0] ? 1 : -1;
        var faster = fast[0] >= fast[1] ? 0 : 1;
        return facts with
        {
            Way = gone.Length() / leg, Speed = pace, Heading = way.Length() > 0.2f * leg ? Heading(way) : 0f, InPlace = inPlace, Turn = turn,
            Low = low, High = high, Air = air, Falls = falls, Hand = busy < 0 ? 0 : busy == 0 ? 1 : -1, HandSpeed = fast[faster], HandAt = when[faster],
            Lying = lying / (float)count, LiesFirst = Lies(0), LiesLast = Lies(count - 1),
        };
    }

    private static float Lowest(Vector3[] places, int[] foot, int[] toe) => foot.Concat(toe).Where(j => j >= 0).Min(j => places[j].Y);

    // Its end is its start, no joint further from it than it goes somewhere in a frame; what it went over the
    // ground doesn't count.
    private static bool Closes(Vector3[][] at, int[] known, int hips, float leg, float length)
    {
        if (at.Length < 9 || length < 0.3f || known.Length == 0) return false;
        var gone = hips < 0 ? Vector3.Zero : Motion.Flat(at[^1][hips] - at[0][hips]);
        foreach (var j in known)
        {
            var most = 0f;
            for (var f = 1; f < at.Length; f++) most = MathF.Max(most, Vector3.Distance(at[f][j], at[f - 1][j]));
            if (Vector3.Distance(at[0][j] + gone, at[^1][j]) > MathF.Max(most, 0.01f * leg)) return false;
        }
        return true;
    }

    // leg: of the figure it is shown on, in metres.
    public string Text(float leg)
    {
        var said = new List<string> { FormattableString.Invariant($"{Length:0.00} s") };
        if (Loop) said.Add("loops");
        if (Unknown.Length > 0) said.Add($"not measured: {Unknown}");
        else if (Still) said.Add("a pose");
        else
        {
            if (InPlace) said.Add(FormattableString.Invariant($"in place, feet go {Speed * leg:0.0} m/s {Direction}"));
            else if (Way > 0.35f) said.Add(FormattableString.Invariant($"{Way * leg:0.0} m {Direction}, {Speed * leg:0.0} m/s"));
            if (MathF.Abs(Turn) >= 30f) said.Add(FormattableString.Invariant($"turns {MathF.Abs(Turn):0} {(Turn > 0f ? "left" : "right")}"));
            if (Falls > 0) said.Add($"{Falls} footfall{(Falls > 1 ? "s" : "")}");
            if (Air >= 0.15f) said.Add(FormattableString.Invariant($"off the ground {Air:0.0} s"));
            if (Low < 0.8f || High > 1.15f) said.Add(FormattableString.Invariant($"hips {Low * leg:0.0} to {High * leg:0.0} m"));
            if (HandSpeed > 3f) said.Add(FormattableString.Invariant($"{(Hand > 0 ? "left hand" : Hand < 0 ? "right hand" : "hands")} {HandSpeed * leg:0.0} m/s at {HandAt:0.0} s"));
            if (Lying > 0.9f) said.Add("lying");
            else if (LiesFirst && !LiesLast) said.Add("gets up");
            else if (LiesLast) said.Add("ends lying");
        }
        return string.Join(", ", said);
    }

    // What it is in words one looks for: the game's own clips have no others than their names.
    public string Words => Still || Unknown.Length > 0 ? "" : string.Join(' ', new[]
    {
        InPlace || Travels ? MathF.Abs(Heading) switch { < 30f => "forward ahead", > 150f => "backward back", _ => Heading > 0f ? "sideways left strafe" : "sideways right strafe" } : "",
        MathF.Abs(Turn) > 60f ? "turn" : "", Air > 0.3f ? "jump" : "", LiesLast && !LiesFirst ? "fall" : "", LiesFirst && !LiesLast ? "getup rise" : "", Lying > 0.5f ? "lie" : "",
    }.Where(w => w.Length > 0));

    private string Direction => MathF.Abs(Heading) switch { < 30f => "ahead", > 150f => "back", var a => $"{(a < 60f ? "ahead and " : a > 120f ? "back and " : "")}{(Heading > 0f ? "left" : "right")}" };
}
