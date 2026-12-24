//
//  `rig carriage`: does the whole body do it? Judged from the posed joints, on a biped (hips, chest,
//  arms, legs by their canonical names; anything else has no rows):
//
//    frozen   a walk or a run whose chest and arms hardly move against its legs: the turn the chest
//             goes through over the loop, and each arm's (shoulder to hand, in the chest's own
//             frame), against the thighs';
//    held     an arm raised off the body for a whole loop and all but still in it (a waiter's tray);
//    swing    a clip with a contact or release marker (Contact) whose body stays out of it: the
//             hips' travel over the ground, the chest's turn into the blow, hips and chest at their
//             fastest no later than the hand, and the hand and the chest going on after the marker
//             (over the kit's `recover` where the marker is the clip's end);
//    hidden   a clip played over the ground with an arm raised: seen from ahead, its shoulder is behind
//             the head (the chest turned away from the arm), so the arm grows out of the jaw;
//    locked   the same, its elbow straight: a tube, not an arm;
//    stoop    a walk ahead with the chest bowed and the head out in front, over short steps;
//    splayed  a hand his kit leaves empty, held open for a whole walk or run on an arm that swings;
//    off      a foot standing off the floor: still over the ground, or riding the belt as a planted
//             foot does, with its sole up in the air.
//
//  Limits in CarriageLimits, the cases they were set on in README "The whole body".
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public static class CarriageLimits
{
    public const float FrozenShare = 0.12f;     // the chest's turn over a gait's loop against the thighs': under it a FAIL
    public const float Stride = 20;             // thighs that go through less aren't walking
    public const float HeldRaised = 65;         // an arm never nearer to hanging than this over the loop ...
    public const float HeldStill = 30;          // ... that goes through no more, on a chest that is frozen: held out
    public const float TravelFail = 0.025f, TravelWarn = 0.032f;    // the hips' travel over the ground in a swing, of the height
    public const float OrderMs = 70;            // hips and chest at their fastest no later than this after the hand
    public const float AfterFail = 0.04f, AfterTurnFail = 8;        // the hand (of the height) and the chest (degrees) go on after the marker: both under, a FAIL
    public const float RaisedOver = 0.03f;      // an arm is raised with its elbow or its hand this much of the height over its shoulder
    public const float HiddenShare = 0.45f;     // its shoulder nearer the head than this share of what it is at rest, across the view from ahead: hidden
    public const float LockedBend = 40;         // its elbow bent less than this (degrees off straight): locked
    public const float RaisedFailMs = 100;      // either for this long: a FAIL
    public const float StoopLean = 12, StoopHead = 0.05f, StoopStride = 50;     // a walk whose chest leans this much and whose head is this much of the height out in front, over thighs that go through less than this: a FAIL
    public const float SplayedOpen = 0.93f, SplayedSwing = 45;      // an empty hand never less open than this on an arm that swings this many degrees: a FAIL
    public const float OffFailCm = 2.5f, OffFailMs = 150;           // a standing foot's sole over the floor (a boot sole's own play is 1 to 1.8 cm)
}

public sealed class CarriageRow
{
    public string Level = "fail", Clip = "", Measure = "", Text = "";
}

// What was measured in a clip, judged or not.
public sealed class CarriageClip
{
    public string Clip = "";
    public bool Gait;
    public float Chest, Thigh, ArmL, ArmR;          // degrees gone through
    public float RaisedL, RaisedR;                  // degrees off hanging, the least over the loop
    public string Marker = "", End = "";
    public float Travel, Turn, After, AfterTurn;    // of the height; degrees; of the height; degrees
    public int HipsAt, ChestAt, HandAt, MarkerAt;
    public bool Travels;                            // played over the ground, looping
    public float[] Shoulder = [9, 9], Bend = [180, 180];    // left, right, while raised: the shoulder's least distance out from the head from ahead (1 = at rest), the elbow's least bend
    public int[] HiddenMs = [0, 0], LockedMs = [0, 0];
    public string[] HiddenAt = ["", ""], LockedAt = ["", ""];
    public bool Ahead;                              // a walk or a run forward over the ground
    public float Lean, HeadOut;                     // the chest's mean lean forward (degrees), the head's mean way before the hips (of the height), both from the rest
    public float[] Open = [0, 0];                   // left, right, going ahead: the least openness of an empty hand (1: every finger straight), 0 when it holds something or may
    public float OffCm;
    public int OffMs;
    public string OffAt = "";
    public bool Judged;                             // there is something after the marker to follow through in
}

public sealed class CarriageReport
{
    public List<CarriageClip> Clips = [];
    public List<CarriageRow> Rows = [];
    public int Fails => Rows.Count(r => r.Level == "fail");
    public int Warns => Rows.Count(r => r.Level == "warn");
}

public static class CarriageScan
{
    public static bool IsGait(string clip) => clip.StartsWith("walk", StringComparison.Ordinal) || clip.StartsWith("run", StringComparison.Ordinal) || clip.StartsWith("strafe", StringComparison.Ordinal);
    // Taking a blow, not giving one: its markers are something else's.
    public static bool Reaction(string clip) => clip.Contains("stagger", StringComparison.Ordinal) || clip.Contains("reel", StringComparison.Ordinal) || clip.Contains("recover", StringComparison.Ordinal) || clip.Contains("flinch", StringComparison.Ordinal) || clip == "hit";
    public static bool Contact(string marker) => marker is "hit" or "impact" or "contact" or "strike" or "slam" or "release";

    public static CarriageReport Run(Rigged rig, List<ScoreClip> clips, float scale, List<ScoreClip>? all = null)
    {
        var report = new CarriageReport();
        var canonical = rig.Bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        int Bone(string name) => Array.IndexOf(canonical, name);
        int hips = Bone("hips"), chest = Bone("spine2") >= 0 ? Bone("spine2") : Bone("spine1");
        int armL = Bone("leftarm"), armR = Bone("rightarm"), handL = Bone("lefthand"), handR = Bone("righthand");
        int legL = Bone("leftupleg"), legR = Bone("rightupleg"), kneeL = Bone("leftleg"), kneeR = Bone("rightleg");
        if (new[] { hips, chest, armL, armR, handL, handR, legL, legR, kneeL, kneeR }.Any(b => b < 0)) return report;
        var h = rig.Mesh.H;
        var soles = FootScan.Soles(rig);
        Quaternion Rest(int b) => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rig.Bones[b].Model));
        Quaternion hipsRest = Quaternion.Conjugate(Rest(hips)), chestRest = Quaternion.Conjugate(Rest(chest));

        // What his kit puts in his hands. One with nothing in either may be given its weapon by the
        // game, so its hands aren't known to be empty.
        var props = Held.Of(rig.Path, rig);
        bool Full(string side) => props.Any(p => canonical[p.Joint] is var b && (b == side + "hand" || b == side + "forearm"));
        bool[] full = [Full("left"), Full("right")];
        var holds = full[0] || full[1];
        int[][] Fingers(string side) => [.. new[] { "index", "middle", "ring", "pinky" }.Select(f => Enumerable.Range(1, 4).Select(k => Bone($"{side}hand{f}{k}")).Where(b => b >= 0).ToArray()).Where(b => b.Length > 2)];
        int[][] fingersL = Fingers("left"), fingersR = Fingers("right");

        foreach (var clip in clips)
        {
            var play = clip.Play;
            var n = play.Frames;
            if (n < 3) continue;
            var fps = clip.Fps;
            var m = new CarriageClip { Clip = clip.Name, Gait = IsGait(clip.Name) };
            report.Clips.Add(m);
            // Turns from the rest, in the model's axes.
            Quaternion Turned(ClipPlayback p, int f, int b, Quaternion rest) => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(p.World[f][b])) * rest;
            Vector3 Arm(ClipPlayback p, int f, int a, int hand) =>
                Vector3.Transform(Vector3.Normalize(p.Heads[f][hand] - p.Heads[f][a]), Quaternion.Conjugate(Turned(p, f, chest, chestRest)));
            var chests = Enumerable.Range(0, n).Select(f => Turned(play, f, chest, chestRest)).ToArray();

            m.Chest = Widest(chests, ScoreClips.Between);
            m.Thigh = MathF.Max(Widest([.. Enumerable.Range(0, n).Select(f => play.Heads[f][kneeL] - play.Heads[f][legL])], Degrees),
                Widest([.. Enumerable.Range(0, n).Select(f => play.Heads[f][kneeR] - play.Heads[f][legR])], Degrees));
            m.ArmL = Widest([.. Enumerable.Range(0, n).Select(f => Arm(play, f, armL, handL))], Degrees);
            m.ArmR = Widest([.. Enumerable.Range(0, n).Select(f => Arm(play, f, armR, handR))], Degrees);
            m.RaisedL = Enumerable.Range(0, n).Min(f => Degrees(play.Heads[f][handL] - play.Heads[f][armL], -Vector3.UnitY));
            m.RaisedR = Enumerable.Range(0, n).Min(f => Degrees(play.Heads[f][handR] - play.Heads[f][armR], -Vector3.UnitY));

            if (play.Anim is { Loop: true, RootSpeed: not 0 }) Raised(rig, clip, m, Bone("head"), [(armL, Bone("leftforearm"), handL), (armR, Bone("rightforearm"), handR)]);
            (m.Lean, m.HeadOut) = Posture(rig, play, chest, chestRest, hips, Bone("head"));
            m.Ahead = m.Gait && play.Anim is { Loop: true, RootSpeed: > 0 } && !clip.Name.Contains("back", StringComparison.Ordinal) && !clip.Name.StartsWith("strafe", StringComparison.Ordinal);
            if (m.Ahead) m.Open = [holds ? Openness(play, fingersL) : 0, holds ? Openness(play, fingersR) : 0];
            for (var i = 0; i < 2; i++)
                if (full[i]) m.Open[i] = 0;

            // The swing.
            foreach (var (name, at) in play.Markers.Where(k => Contact(k.Name)).TakeLast(1))
            {
                var mark = Math.Clamp((int)Math.Round(at), 0, n - 1);
                var near = (int)Math.Round(0.25 * fps);
                float Speed(int b, int f) => f <= 0 ? 0 : Vector3.Distance(play.Heads[f][b], play.Heads[f - 1][b]) * (float)fps;
                var (hand, peak, top) = (handR, mark, 0f);
                foreach (var b in new[] { handR, handL })
                    for (var f = Math.Max(1, mark - near); f <= Math.Min(n - 1, mark + near / 2); f++)
                        if (Speed(b, f) is var v && v > top) (hand, peak, top) = (b, f, v);
                m.Marker = name;
                m.MarkerAt = mark;
                m.End = rig.Short[hand];
                m.HandAt = peak;
                // The strike starts at the hand's last pause before its peak.
                var start = peak;
                while (start > 1 && Speed(hand, start) > 0.25f * top) start--;
                var from = Math.Max(1, start - near / 2);
                var to = Math.Min(n - 1, mark + near / 2);
                float TurnSpeed(int b, int f) => ScoreClips.Between(Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(play.World[f - 1][b])), Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(play.World[f][b])));
                m.HipsAt = Enumerable.Range(from, to - from + 1).MaxBy(f => TurnSpeed(hips, f) / 10 + Flat(play.Heads[f][hips] - play.Heads[f - 1][hips]) / h * 100);
                m.ChestAt = Enumerable.Range(from, to - from + 1).MaxBy(f => TurnSpeed(chest, f));
                m.Travel = Widest([.. Enumerable.Range(0, to + 1).Select(f => play.Heads[f][hips])], (a, b) => Flat(a - b)) / h;
                m.Turn = Widest(chests[from..(to + 1)], ScoreClips.Between);
                // After it: in the clip, else on in the recovery.
                var (next, f0, count) = (play, mark, n - 1 - mark);
                if (count < 2 && (all ?? clips).Find(k => k.Name == "recover") is { } recover) (next, f0, count) = (recover.Play, 0, recover.Play.Frames - 1);
                m.Judged = count >= 2;
                var last = f0 + Math.Min(count, (int)Math.Round(0.3 * fps));
                for (var f = f0; f <= last; f++)
                {
                    m.After = MathF.Max(m.After, Vector3.Distance(next.Heads[f][hand], next.Heads[f0][hand]) / h);
                    m.AfterTurn = MathF.Max(m.AfterTurn, ScoreClips.Between(Turned(next, f, chest, chestRest), Turned(next, f0, chest, chestRest)));
                }
            }
            Off(rig, clip, soles, scale, m);
            Judge(m, fps, report.Rows);
        }
        return report;
    }

    private static void Judge(CarriageClip m, double fps, List<CarriageRow> rows)
    {
        void Add(string level, string measure, string text) => rows.Add(new CarriageRow { Level = level, Clip = m.Clip, Measure = measure, Text = text });
        static string F(FormattableString s) => FormattableString.Invariant(s);
        var frozen = m.Gait && m.Thigh >= CarriageLimits.Stride && m.Chest < CarriageLimits.FrozenShare * m.Thigh;
        if (frozen) Add("fail", "frozen", F($"the chest goes through {m.Chest:0} deg over legs that go through {m.Thigh:0}: turn it against the hips and let it rock"));
        foreach (var (side, raised, range) in new[] { ("left", m.RaisedL, m.ArmL), ("right", m.RaisedR, m.ArmR) })
            if (frozen && raised >= CarriageLimits.HeldRaised && range <= CarriageLimits.HeldStill)
                Add("fail", "held", F($"the {side} arm stands {raised:0} deg off hanging or more for the whole loop and moves {range:0} deg: carried like a tray"));
        if (m.Ahead && m.Clip.StartsWith("walk", StringComparison.Ordinal) && m.Lean >= CarriageLimits.StoopLean && m.HeadOut >= CarriageLimits.StoopHead && m.Thigh < CarriageLimits.StoopStride)
            Add("fail", "stoop", F($"the chest leans {m.Lean:0} deg and the head is {m.HeadOut * 100:0.0}% of the height out in front over thighs that go through {m.Thigh:0}: an old man's shuffle; bring the chest up over the hips and lengthen the step"));
        foreach (var (i, side, range) in new[] { (0, "left", m.ArmL), (1, "right", m.ArmR) })
            if (m.Open[i] >= CarriageLimits.SplayedOpen && range >= CarriageLimits.SplayedSwing)
                Add("fail", "splayed", F($"the empty {side} hand stays open ({m.Open[i] * 100:0}% of its length) on an arm that swings {range:0} deg: a board, not a hand; close it, or let it hang half closed"));
        if (m.Marker.Length > 0 && !Reaction(m.Clip))
        {
            if (m.Travel < CarriageLimits.TravelWarn)
                Add(m.Travel < CarriageLimits.TravelFail ? "fail" : "warn", "weight", F($"the hips travel {m.Travel * 100:0.0}% of the height into `{m.Marker}`: an arm's swing on a standing body; shift the weight or step"));
            var late = (Math.Min(m.HipsAt, m.ChestAt) - m.HandAt) * 1000 / fps;
            if (late > CarriageLimits.OrderMs) Add("fail", "order", F($"hips and chest are fastest at {m.HipsAt} and {m.ChestAt}, after {m.End} at {m.HandAt}: the arm throws the body"));
            if (m.Judged && m.After < CarriageLimits.AfterFail && m.AfterTurn < CarriageLimits.AfterTurnFail)
                Add("fail", "follow", F($"after `{m.Marker}` {m.End} goes on {m.After * 100:0}% of the height and the chest {m.AfterTurn:0} deg: it stops at the blow"));
        }
        foreach (var (i, side) in new[] { (0, "left"), (1, "right") })
        {
            if (m.HiddenMs[i] >= CarriageLimits.RaisedFailMs)
                Add("fail", "hidden", F($"the {side} arm is raised with its shoulder behind the head from ahead for {m.HiddenMs[i]} ms ({m.HiddenAt[i]}, {m.Shoulder[i] * 100:0}% as far out as at rest): it grows out of the jaw; turn the chest less away from it"));
            if (m.LockedMs[i] >= CarriageLimits.RaisedFailMs)
                Add("fail", "locked", F($"the {side} arm is raised with its elbow bent {m.Bend[i]:0} deg for {m.LockedMs[i]} ms ({m.LockedAt[i]}): a tube; bend it, the elbow first and the hand after it"));
        }
        if (m.OffCm >= CarriageLimits.OffFailCm && m.OffMs >= CarriageLimits.OffFailMs)
            Add("fail", "off", F($"a standing foot is {m.OffCm:0.0} cm off the floor for {m.OffMs} ms ({m.OffAt})"));
    }

    // The mean over a clip of the chest's lean forward (degrees) and of the head's way before the hips (of the
    // height), both from the rest.
    private static (float Lean, float HeadOut) Posture(Rigged rig, ClipPlayback play, int chest, Quaternion chestRest, int hips, int head)
    {
        var cycle = Math.Max(1, play.Frames - 1);
        var lean = Enumerable.Range(0, cycle).Average(f =>
        {
            var up = Vector3.Transform(Vector3.UnitY, Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(play.World[f][chest])) * chestRest);
            return MathF.Atan2(up.Z, up.Y) * 180 / MathF.PI;
        });
        if (head < 0) return (lean, 0);
        var rest = rig.Bones[head].Model.Translation.Z - rig.Bones[hips].Model.Translation.Z;
        return (lean, Enumerable.Range(0, cycle).Average(f => play.Heads[f][head].Z - play.Heads[f][hips].Z - rest) / rig.Mesh.H);
    }

    // How open a hand stays, the least over a clip: each finger's first joint to its last against its length
    // (1: straight).
    private static float Openness(ClipPlayback play, int[][] fingers) => fingers.Length == 0 ? 0 : Enumerable.Range(0, play.Frames).Min(f => fingers.Average(b =>
        Vector3.Distance(play.Heads[f][b[^1]], play.Heads[f][b[0]]) / Enumerable.Range(1, b.Length - 1).Sum(k => Vector3.Distance(play.Heads[f][b[k]], play.Heads[f][b[k - 1]]))));

    // An arm raised on a body that runs, as a player it comes at sees it (model x across his view): the
    // longest time its shoulder is behind the head, and its elbow straight. A loop runs on over its seam.
    private static void Raised(Rigged rig, ScoreClip clip, CarriageClip m, int head, (int Arm, int Elbow, int Hand)[] arms)
    {
        if (head < 0 || arms.Any(a => a.Elbow < 0)) return;
        m.Travels = true;
        var play = clip.Play;
        var cycle = play.Frames - 1;
        for (var i = 0; i < 2; i++)
        {
            var (arm, elbow, hand) = arms[i];
            var rest = rig.Bones[arm].Model.Translation.X - rig.Bones[head].Model.Translation.X;
            if (MathF.Abs(rest) < 0.01f * rig.Mesh.H) continue;
            var (hidden, locked) = (0, 0);
            for (var k = 0; k < cycle * 2; k++)
            {
                var p = play.Heads[k % cycle];
                var up = MathF.Max(p[elbow].Y, p[hand].Y) - p[arm].Y > CarriageLimits.RaisedOver * rig.Mesh.H;
                var share = (p[arm].X - p[head].X) / rest;
                var bend = Degrees(p[elbow] - p[arm], p[hand] - p[elbow]);
                if (up) (m.Shoulder[i], m.Bend[i]) = (MathF.Min(m.Shoulder[i], share), MathF.Min(m.Bend[i], bend));
                hidden = up && share < CarriageLimits.HiddenShare ? Math.Min(cycle, hidden + 1) : 0;
                locked = up && bend < CarriageLimits.LockedBend ? Math.Min(cycle, locked + 1) : 0;
                Longest(hidden, k, m.HiddenMs, m.HiddenAt);
                Longest(locked, k, m.LockedMs, m.LockedAt);
            }

            void Longest(int run, int k, int[] most, string[] at)
            {
                var ms = (int)Math.Round(run * 1000 / clip.Fps);
                if (ms > most[i]) (most[i], at[i]) = (ms, $"{clip.Name}:{(k + 1 - run) % cycle}-{k % cycle}");
            }
        }
    }

    // A foot standing in the air: riding over the ground as a planted one does (still, or at the
    // clip's own root speed) and level, its sole's lowest point up.
    private static void Off(Rigged rig, ScoreClip clip, Dictionary<string, int[]> soles, float scale, CarriageClip m)
    {
        if (soles.Count == 0 || FootScan.IsDeath(clip.Name)) return;
        var play = clip.Play;
        var ground = soles.Values.SelectMany(v => v).Min(v => rig.Mesh.P[v].Y);
        var h = rig.Mesh.H;
        var belt = (float)Math.Abs(play.Anim.RootSpeed) / (float)clip.Fps;
        foreach (var (side, sole) in soles)
        {
            var run = 0;
            var least = float.MaxValue;
            for (var f = 0; f + 1 < play.Frames; f++)
            {
                var a = play.Skin(f).P;
                var b = play.Skin(f + 1).P;
                Vector3 ca = Vector3.Zero, cb = Vector3.Zero;
                float la = float.MaxValue, lb = float.MaxValue;
                foreach (var v in sole) { ca += a[v]; cb += b[v]; la = MathF.Min(la, a[v].Y); lb = MathF.Min(lb, b[v].Y); }
                var step = (cb - ca) / sole.Length;
                var low = MathF.Min(la, lb) - ground;
                var stands = MathF.Abs(lb - la) < 0.003f * h && MathF.Abs(step.Y) < 0.003f * h && MathF.Abs(Flat(step) - belt) < MathF.Max(0.003f * h, 0.2f * belt);
                if (stands && low > 0.006f * h && low < 0.06f * h)
                {
                    run++;
                    least = MathF.Min(least, low);
                    var ms = (int)Math.Round(run * 1000 / clip.Fps);
                    if (ms > m.OffMs) { m.OffMs = ms; m.OffCm = least * scale * 100; m.OffAt = $"{side} foot, {clip.Name}:{f + 1 - run}-{f + 1}"; }
                }
                else { run = 0; least = float.MaxValue; }
            }
        }
    }

    private static float Flat(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);
    private static float Degrees(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * 180 / MathF.PI;

    private static float Widest<T>(T[] all, Func<T, T, float> between)
    {
        var most = 0f;
        for (var a = 0; a < all.Length; a++)
            for (var b = a + 1; b < all.Length; b++) most = MathF.Max(most, between(all[a], all[b]));
        return most;
    }

    public static string Table(CarriageReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"carriage: {report.Fails} fail, {report.Warns} warn; {report.Clips.Count} clips (degrees gone through by the chest, the thighs, each arm; an arm's least raise)");
        foreach (var r in report.Rows.OrderBy(r => r.Level == "fail" ? 0 : 1)) sb.AppendLine($"  {r.Level.ToUpperInvariant(),-4} {r.Clip,-16} {r.Measure,-7} {r.Text}");
        foreach (var m in report.Clips)
            sb.AppendLine(FormattableString.Invariant($"  {m.Clip,-16} chest {m.Chest,4:0} thigh {m.Thigh,4:0} arms {m.ArmL,4:0}/{m.ArmR,4:0} raised {m.RaisedL,4:0}/{m.RaisedR,4:0}") +
                (m.Ahead ? FormattableString.Invariant($" | leans {m.Lean:0} head {m.HeadOut * 100:0.0}%") : "") +
                (m.Open.Max() > 0 ? FormattableString.Invariant($" open {m.Open[0]:0.00}/{m.Open[1]:0.00}") : "") +
                (m.Marker.Length > 0 ? FormattableString.Invariant($" | {m.Marker} {m.MarkerAt} {m.End} travel {m.Travel * 100:0.0}% turn {m.Turn:0} peaks {m.HipsAt}/{m.ChestAt}/{m.HandAt} after {m.After * 100:0}% {m.AfterTurn:0}") : "") +
                (m.Travels && m.Bend.Min() < 180 ? $" | raised:{Up(m, 0, " left")}{Up(m, 1, " right")}" : "") +
                (m.OffMs > 60 ? FormattableString.Invariant($" | off {m.OffCm:0.0} cm {m.OffMs} ms {m.OffAt}") : ""));
        return sb.ToString();
    }

    private static string Up(CarriageClip m, int i, string side) => m.Bend[i] >= 180 ? "" : FormattableString.Invariant($"{side} shoulder {m.Shoulder[i] * 100:0}% out, elbow {m.Bend[i]:0} at least");

    public static JsonObject Json(CarriageReport report) => new()
    {
        ["fails"] = report.Fails, ["warns"] = report.Warns,
        ["rows"] = new JsonArray([.. report.Rows.Select(r => (JsonNode)new JsonObject { ["level"] = r.Level, ["clip"] = r.Clip, ["measure"] = r.Measure, ["text"] = r.Text })]),
        ["clips"] = new JsonArray([.. report.Clips.Select(m => (JsonNode)new JsonObject
        {
            ["clip"] = m.Clip, ["chest"] = R(m.Chest), ["thighs"] = R(m.Thigh), ["arms"] = new JsonArray(R(m.ArmL), R(m.ArmR)), ["raised"] = new JsonArray(R(m.RaisedL), R(m.RaisedR)),
            ["marker"] = m.Marker, ["travel"] = Math.Round(m.Travel, 3), ["turn"] = R(m.Turn), ["after"] = Math.Round(m.After, 3), ["after_turn"] = R(m.AfterTurn), ["hidden_ms"] = new JsonArray(m.HiddenMs[0], m.HiddenMs[1]), ["locked_ms"] = new JsonArray(m.LockedMs[0], m.LockedMs[1]), ["lean"] = R(m.Lean), ["head_out"] = Math.Round(m.HeadOut, 3), ["open"] = new JsonArray(Math.Round(m.Open[0], 2), Math.Round(m.Open[1], 2)), ["off_cm"] = Math.Round(m.OffCm, 1), ["off_ms"] = m.OffMs,
        })]),
    };

    private static double R(float v) => Math.Round(v);
}
