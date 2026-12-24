//
//  `hand check`: every hand of a clip, frame by frame, against HandLimits. Read from the joints
//  alone (HandRig, HandMeasure), so a clip from any tool and a hand of any shape on the same bones
//  read the same; only `pad` (what the hand holds touching the back of a finger) needs a surface,
//  that of the held thing, given per frame.
//
//  A row is a rule broken at a place (hand, finger, joint) in a clip: its worst frame, how far past
//  the limit, how many frames, and whether it is held (a run of at least 0.1 s) or passed
//  through. Rows rank FAIL first, then by how far past, a held one counting double.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Garment;

namespace MeshConvert.Hands;

public sealed class HandClip
{
    public string Name = "", Gun = "", Owner = "";  // the clip, its gun (first-person), the mesh
    public double Fps = 30;
    public bool Loop;
    public Matrix4x4[][] World = [];                // [frame][bone]
    public Func<int, TriSurface?>? Held;            // what the hands hold at a frame (null: nothing)
    public HandSkin? Skin;                          // the mesh at the joints (HandSkin.cs), null: the joints alone
    public Func<System.Numerics.Vector3, bool>? Seen;   // a skin row counts where this says the joint is on the screen (null: everywhere)
}

public sealed class HandRow
{
    public string Clip = "", Gun = "", Hand = "", Finger = "", Joint = "", Rule = "", Status = "PASS", Text = "", Show = "";
    public float Value, Look, Fail;
    public string Unit = "";
    public int Frame, First, Last, Frames, Run;
    public bool Held;
    public float Score;
    public HandClip? Pose;                          // a pose of its own (the skin's `bend 45`): what the sheet draws
    public int Order => Status switch { "FAIL" => 0, "LOOK" => 1, _ => 2 };
    public string Place => $"{Hand} {Finger}{(Joint.Length > 0 ? ", " + Joint : "")}".Trim();
}

public sealed class HandHit
{
    public string Rule = "", Finger = "", Joint = "";
    public float Value, Look, Fail;
    public string Words = "";
}

public static class HandScan
{
    // Every rule at one frame of one hand. `held`: the surface of what it holds, or null.
    public static List<HandHit> Frame(Hand hand, HandRead r, TriSurface? held)
    {
        var hits = new List<HandHit>();
        void Hit(string rule, string finger, string joint, float value, string words, float? look = null, float? fail = null)
        {
            var l = HandLimits.All[rule];
            hits.Add(new HandHit { Rule = rule, Finger = finger, Joint = joint, Value = value, Look = look ?? l.Look, Fail = fail ?? l.Fail, Words = words });
        }
        var pressed = new bool[hand.Fingers.Count];
        if (held != null)
            for (var i = 0; i < hand.Fingers.Count; i++)
            {
                var f = hand.Fingers[i];
                var p = r.Points[i];
                var radius = 0.5f * f.Width;
                for (var k = Math.Max(0, f.Bones.Length - 2); k < f.Bones.Length; k++)
                {
                    var mid = (p[k] + p[k + 1]) / 2;
                    var hit = held.Closest(mid, radius * 1.6f);
                    if (!hit.Found) continue;
                    var to = hit.Point - mid;
                    if (to.LengthSquared() < 1e-12f) continue;
                    var dot = Vector3.Dot(Vector3.Normalize(to), -r.Pad[i][k]);
                    if (k == f.Bones.Length - 1 && Vector3.Dot(Vector3.Normalize(to), r.Pad[i][k]) > 0.3f) pressed[i] = true;
                    if (hit.Distance < radius * 1.2f)
                        Hit("pad", f.Name, k == f.Bones.Length - 1 ? "tip" : f.Joint(k), dot * 100,
                            $"the {(dot > 0.85f ? "nail" : "back")} of the {f.Name}'s {(k == f.Bones.Length - 1 ? "last" : "middle")} phalanx on what it holds ({hit.Distance * 1000:0} mm off it)");
                }
            }

        for (var i = 0; i < hand.Fingers.Count; i++)
        {
            var f = hand.Fingers[i];
            var j = r.Joints[i];
            var pre = f.Thumb ? "thumb." : "";
            for (var k = 0; k < j.Length; k++)
            {
                var joint = f.Joint(k);
                var key = f.Thumb ? k switch { 0 => "base", 1 => "knuckle", _ => "end" } : k switch { 0 => "knuckle", 1 => "middle", _ => "end" };
                var a = j[k];
                if (f.Thumb && k == 0)
                {
                    Hit("thumb.base.out", f.Name, joint, a.Flex, $"its metacarpal {a.Flex:0} degrees out of the palm's plane");
                    Hit("thumb.base.behind", f.Name, joint, -a.Flex, $"its metacarpal {-a.Flex:0} degrees behind the palm's plane");
                    // Pointing back toward the wrist (its tip nearer the wrist than its base): no
                    // reach of the saddle joint does that. The in-plane angle means little once the
                    // metacarpal stands far out of the palm, and none once it points back.
                    var r2d = 180 / MathF.PI;
                    var back = MathF.Asin(Math.Clamp(-MathF.Cos(a.Flex / r2d) * MathF.Cos(a.Side / r2d), -1, 1)) * r2d;
                    Hit("thumb.base.back", f.Name, joint, back, $"its metacarpal points {back:0} degrees back toward the wrist");
                    if (back <= 0 && MathF.Abs(a.Flex) < 60) Hit("thumb.base.wide", f.Name, joint, a.Side, $"its metacarpal {a.Side:0} degrees from the hand in the palm's plane");
                    if (a.Flex < 20 && back <= 0) Hit("thumb.base.across", f.Name, joint, -a.Side, $"its metacarpal {-a.Side:0} degrees across the index's, only {a.Flex:0} degrees out of the palm");
                    Hit("thumb.base.twist", f.Name, joint, MathF.Abs(a.Twist), $"rolled {MathF.Abs(a.Twist):0} degrees {(a.Twist > 0 ? "+" : "-")} at its base against the rest");
                    continue;
                }
                Hit($"{pre}{key}.bend", f.Name, joint, a.Flex, $"{joint} bent {a.Flex:0} degrees");
                var backLimit = HandLimits.All[$"{pre}{key}.back"];
                var press = key == "end" && pressed[i] ? HandLimits.PressedBack : 0;
                Hit($"{pre}{key}.back", f.Name, joint, -a.Flex, $"{joint} {-a.Flex:0} degrees backward{(press > 0 ? " (pressed on what it holds)" : "")}", backLimit.Look + press, backLimit.Fail + press);
                var side = MathF.Abs(a.Side);
                var way = a.Side > 0 ? "toward the thumb" : "away from the thumb";
                if (!f.Thumb && k == 0)
                {
                    var (look, fail) = HandLimits.KnuckleSide(a.Flex);
                    Hit("knuckle.side", f.Name, joint, side, $"knuckle {side:0} degrees sideways {way} at {a.Flex:0} degrees bent", look, fail);
                }
                else Hit($"{pre}{key}.side", f.Name, joint, side, $"{joint} {side:0} degrees sideways {way}");
                Hit($"{pre}{key}.twist", f.Name, joint, MathF.Abs(a.Twist), $"rolled {MathF.Abs(a.Twist):0} degrees at the {joint} ({(a.Twist > 0 ? "+" : "-")})");
            }
            // The thumb as a whole: its knuckle bends as far as its base has come out of the palm.
            if (f.Thumb && j.Length >= 2)
            {
                var allowed = HandLimits.ThumbKnuckleFree + MathF.Max(0, j[0].Flex);
                Hit("thumb.zigzag", f.Name, "knuckle", j[1].Flex - allowed,
                    $"its knuckle bent {j[1].Flex:0} degrees with its metacarpal {j[0].Flex:0} out of the palm's plane ({j[0].Side:0} wide): a bend of {allowed:0} goes with that, so the thumb lies flat and then kinks across");
            }
            // The end joint follows the middle one.
            if (!f.Thumb && j.Length >= 3)
                Hit("couple.end", f.Name, "end joint", j[2].Flex - MathF.Max(0, j[1].Flex), $"end joint bent {j[2].Flex:0} with the middle joint at {j[1].Flex:0}");
        }

        // The ring finger and its neighbours.
        var longs = hand.Fingers.Select((f, i) => (f, i)).Where(x => !x.f.Thumb).ToList();
        float Curl(int i) => r.Joints[i][0].Flex + (r.Joints[i].Length > 1 ? r.Joints[i][1].Flex : 0);
        var ring = longs.FindIndex(x => x.f.Name == "ring");
        if (ring > 0 && ring + 1 < longs.Count)
        {
            float a = Curl(longs[ring - 1].i), b = Curl(longs[ring + 1].i), c = Curl(longs[ring].i);
            Hit("couple.ring", "ring", "", MathF.Min(a, b) - c, $"ring finger curled {c:0} degrees (knuckle + middle joint) between the {longs[ring - 1].f.Name} at {a:0} and the {longs[ring + 1].f.Name} at {b:0}");
        }

        // Fingers into each other, crossed; into the palm.
        for (var x = 0; x < hand.Fingers.Count; x++)
            for (var y = x + 1; y < hand.Fingers.Count; y++)
            {
                HandFinger fa = hand.Fingers[x], fb = hand.Fingers[y];
                var near = (D: float.MaxValue, Ka: 0, Kb: 0, R: 0f);
                for (var ka = 0; ka < fa.Bones.Length; ka++)
                    for (var kb = 0; kb < fb.Bones.Length; kb++)
                    {
                        if (ka == 0 && kb == 0) continue;           // the knuckles sit side by side
                        if (fa.Thumb && ka == 0) continue;          // the thumb's metacarpal is in the palm
                        var d = Segments(r.Points[x][ka], r.Points[x][ka + 1], r.Points[y][kb], r.Points[y][kb + 1]);
                        var touch = (fa.Thick(ka) + fb.Thick(kb)) / 2;
                        if (near.D == float.MaxValue || d / touch < near.D / near.R) near = (d, ka, kb, touch);
                    }
                if (near.D < float.MaxValue)
                    Hit("through", $"{fa.Name}+{fb.Name}", "", (1 - near.D / near.R) * 100,
                        $"the {fa.Name}'s {Phalanx(fa, near.Ka)} and the {fb.Name}'s {Phalanx(fb, near.Kb)} {near.D * 1000:0} mm apart, centre to centre (touching at about {near.R * 1000:0})");
                if (!fa.Thumb && !fb.Thumb && y == x + 1)
                {
                    // Across the hand: the index is the most radial. Their middle phalanges' order.
                    var ma = (r.Points[x][1] + r.Points[x][2]) / 2;
                    var mb = (r.Points[y][1] + r.Points[y][2]) / 2;
                    var flip = Vector3.Dot(mb - ma, r.Radial);
                    var width = (fa.Thick(1) + fb.Thick(1)) / 2;
                    Hit("crossed", $"{fa.Name}+{fb.Name}", "", flip / width * 100, $"the {fb.Name} lies {flip * 1000:0} mm to the thumb's side of the {fa.Name}");
                }
            }
        var knuckles = longs.Select(x => r.Points[x.i][0]).ToList();
        if (knuckles.Count >= 2)
        {
            float span0 = Vector3.Dot(knuckles[^1] - r.Wrist, r.Radial) - hand.Width / 2, span1 = Vector3.Dot(knuckles[0] - r.Wrist, r.Radial) + hand.Width / 2;
            var reach = knuckles.Average(k => Vector3.Dot(k - r.Wrist, r.Along));
            foreach (var (f, i) in hand.Fingers.Select((f, i) => (f, i)))
            {
                var tip = r.Points[i][^1];
                var rel = tip - r.Wrist;
                float al = Vector3.Dot(rel, r.Along), ac = Vector3.Dot(rel, r.Radial), off = Vector3.Dot(rel, r.Volar);
                if (al < 0.1f * reach || al > reach || ac < span0 || ac > span1) continue;
                Hit("palm", f.Name, "tip", (1 - off / hand.Width) * 100, $"the {f.Name}'s tip {off * 1000:0} mm out of the palm's middle plane (a hand {hand.Width * 1000:0} mm thick at the knuckles: touching is about one thickness)");
            }
        }
        // Closing: the little and ring fingers' tips lean toward the thumb's base.
        foreach (var (f, i) in longs)
        {
            if (f.Name is not ("ring" or "little") || Curl(i) < 120) continue;
            var lean = Vector3.Dot(r.Points[i][^1] - r.Points[i][0], r.Radial);
            Hit("cascade", f.Name, "", -lean / f.Width * 100, $"the curled {f.Name}'s tip {-lean * 1000:0} mm away from the thumb's side of its knuckle");
        }
        return hits;
    }

    private static string Phalanx(HandFinger f, int k) => f.Thumb ? k switch { 0 => "metacarpal", 1 => "first phalanx", _ => "last phalanx" } : k switch { 0 => "first phalanx", 1 => "middle phalanx", _ => "last phalanx" };

    // The least distance between two segments.
    public static float Segments(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float s, t;
        if (a < 1e-12f && e < 1e-12f) return r.Length();
        if (a < 1e-12f) { s = 0; t = Math.Clamp(f / e, 0, 1); }
        else
        {
            var c = Vector3.Dot(d1, r);
            if (e < 1e-12f) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
            else
            {
                var b = Vector3.Dot(d1, d2);
                var denom = a * e - b * b;
                s = denom > 1e-12f ? Math.Clamp((b * f - c * e) / denom, 0, 1) : 0;
                t = (b * s + f) / e;
                if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
                else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0, 1); }
            }
        }
        return (p1 + d1 * s - (p2 + d2 * t)).Length();
    }

    // A clip: every frame of every hand, the motion rules over the frames, rows worst first.
    public static List<HandRow> Clip(HandRig rig, HandClip clip, Func<HandRow, string>? show = null, bool againstRest = true)
    {
        var rows = new List<HandRow>();
        var frames = clip.World.Length;
        if (frames == 0) return rows;
        var held = new TriSurface?[frames];
        if (clip.Held != null) Parallel.For(0, frames, new ParallelOptions { MaxDegreeOfParallelism = HandWork.Cores }, f => held[f] = clip.Held(f));
        foreach (var hand in rig.Hands)
        {
            // What the rig's own rest already breaks is the rig's (a rest row says so once): a clip
            // answers for what it adds, its joint limits moved by the rest's excess.
            var restExcess = new Dictionary<(string, string, string), float>();
            if (againstRest)
            foreach (var h in Frame(hand, HandMeasure.Read(rig, hand, [.. rig.Bones.Select(b => b.Model)]), null))
                if (h.Rule.Contains('.') && !h.Rule.StartsWith("couple", StringComparison.Ordinal) && h.Value > h.Look) restExcess[(h.Rule, h.Finger, h.Joint)] = h.Value - h.Look + 1;
            var reads = new HandRead[frames];
            var hits = new List<HandHit>[frames];
            Parallel.For(0, frames, new ParallelOptions { MaxDegreeOfParallelism = HandWork.Cores }, f =>
            {
                reads[f] = HandMeasure.Read(rig, hand, clip.World[f]);
                hits[f] = Frame(hand, reads[f], held[f]);
                clip.Skin?.Frame(hand, reads[f], clip.World[f], hits[f], clip.Seen);
                foreach (var h in hits[f])
                    if (restExcess.TryGetValue((h.Rule, h.Finger, h.Joint), out var excess))
                    {
                        h.Look += excess;
                        h.Fail += excess;
                        h.Words += $" (the rig rests at {h.Look:0}: the rest row)";
                    }
            });
            // Motion: speed and pops per joint.
            var rate = (float)(clip.Fps / 30);
            for (var i = 0; i < hand.Fingers.Count; i++)
            {
                var f = hand.Fingers[i];
                for (var k = 0; k < f.Bones.Length; k++)
                {
                    var joint = f.Joint(k);
                    for (var t = 0; t < frames; t++)
                    {
                        if (t > 0 || clip.Loop && frames > 2)
                        {
                            var prev = t > 0 ? t - 1 : frames - 1;
                            var step = Between(reads[t].Local[i][k], reads[prev].Local[i][k]);
                            hits[t].Add(Make("speed", f.Name, joint, step * (float)clip.Fps, $"{joint} turned {step:0} degrees in one frame ({step * clip.Fps:0} degrees a second)"));
                        }
                        if (t > 0 && t + 1 < frames)
                        {
                            var mid = Quaternion.Slerp(reads[t - 1].Local[i][k], reads[t + 1].Local[i][k], 0.5f);
                            var pop = Between(reads[t].Local[i][k], mid) * rate;
                            hits[t].Add(Make("pop", f.Name, joint, pop, $"{joint} {pop:0} degrees off the way between its neighbouring frames"));
                        }
                    }
                }
            }
            // Comb: the long fingers' curls move as one.
            var comb = Comb(hand, reads);
            if (comb != null) hits[comb.Value.Frame].Add(Make("comb", "fingers", "", 2, comb.Value.Words));
            rows.AddRange(Rows(clip, hand, hits, show));
        }
        return Rank(rows);
    }

    private static HandHit Make(string rule, string finger, string joint, float value, string words)
    {
        var l = HandLimits.All[rule];
        return new HandHit { Rule = rule, Finger = finger, Joint = joint, Value = value, Look = l.Look, Fail = l.Fail, Words = words };
    }

    private static float Between(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0, 1)) * HandMath.Degrees;

    // The long fingers' curls, each scaled to its own range: when three or more move over 40
    // degrees and stay within 6% of each other all through, they move as one comb.
    private static (int Frame, string Words)? Comb(Hand hand, HandRead[] reads)
    {
        var curls = hand.Fingers.Select((f, i) => (f, i)).Where(x => !x.f.Thumb)
            .Select(x => (x.f.Name, C: reads.Select(r => r.Joints[x.i].Sum(j => j.Flex)).ToArray())).ToList();
        var moving = curls.Where(c => c.C.Max() - c.C.Min() > 40).ToList();
        if (moving.Count < 3) return null;
        var norm = moving.Select(c => { float lo = c.C.Min(), span = c.C.Max() - lo; return c.C.Select(v => (v - lo) / span).ToArray(); }).ToList();
        var worst = 0f;
        for (var t = 0; t < reads.Length; t++)
            worst = MathF.Max(worst, norm.Max(n => n[t]) - norm.Min(n => n[t]));
        if (worst > 0.06f) return null;
        var at = 0;
        var steepest = 0f;
        for (var t = 1; t < reads.Length; t++)
            if (MathF.Abs(norm[0][t] - norm[0][t - 1]) > steepest) (steepest, at) = (MathF.Abs(norm[0][t] - norm[0][t - 1]), t);
        return (at, $"{string.Join(", ", moving.Select(m => m.Name))} open and close together within {worst * 100:0}% of their travel all through: no finger leads or trails");
    }

    private static List<HandRow> Rows(HandClip clip, Hand hand, List<HandHit>[] hits, Func<HandRow, string>? show)
    {
        var rows = new List<HandRow>();
        var frames = hits.Length;
        var heldRun = Math.Max(3, (int)Math.Round(0.1 * clip.Fps));
        var groups = new Dictionary<(string, string, string), (HandHit?[] At, HandHit Any)>();
        for (var t = 0; t < frames; t++)
            foreach (var h in hits[t])
            {
                var key = (h.Rule, h.Finger, h.Joint);
                if (!groups.TryGetValue(key, out var g)) groups[key] = g = (new HandHit?[frames], h);
                var old = g.At[t];
                if (old == null || h.Value - h.Look > old.Value - old.Look) g.At[t] = h;
            }
        foreach (var ((rule, finger, joint), (at, _)) in groups)
        {
            var over = new bool[frames];
            var worst = -1;
            for (var t = 0; t < frames; t++)
            {
                if (at[t] is not { } h) continue;
                over[t] = h.Value > h.Look;
                if (over[t] && (worst < 0 || h.Value - h.Look > at[worst]!.Value - at[worst]!.Look)) worst = t;
            }
            if (worst < 0) continue;
            var w = at[worst]!;
            int first = worst, last = worst;
            while (first > 0 && over[first - 1]) first--;
            while (last + 1 < frames && over[last + 1]) last++;
            var run = last - first + 1;
            var count = over.Count(o => o);
            var fail = w.Value > w.Fail;
            var span = float.IsInfinity(w.Fail) ? MathF.Max(1, w.Look) : MathF.Max(1, w.Fail - w.Look);
            var row = new HandRow
            {
                Clip = clip.Name, Gun = clip.Gun, Hand = hand.Side, Finger = finger, Joint = joint, Rule = rule, Status = fail ? "FAIL" : "LOOK",
                Value = w.Value, Look = w.Look, Fail = w.Fail, Unit = HandLimits.All[rule].Unit, Frame = worst, First = first, Last = last, Frames = count, Run = run,
                Held = run >= heldRun, Text = w.Words,
            };
            row.Score = (w.Value - w.Look) / span * (row.Held ? 2 : 1) + MathF.Min(count, 30) * 0.02f;
            row.Show = show?.Invoke(row) ?? "";
            rows.Add(row);
        }
        return rows;
    }

    public static List<HandRow> Rank(IEnumerable<HandRow> rows) => [.. rows.OrderBy(r => r.Order).ThenByDescending(r => r.Score)];

    // The hand at rest: its build, read once per mesh.
    public static List<HandRow> Rest(HandRig rig, string owner)
    {
        var rows = new List<HandRow>();
        foreach (var hand in rig.Hands)
        {
            var longs = hand.Long.ToList();
            float Len(HandFinger f) => f.Length.Sum();
            var middle = longs.Find(f => f.Name == "middle");
            var little = longs.Find(f => f.Name == "little");
            var odd = new List<string>();
            if (middle != null && longs.Any(f => f != middle && Len(f) > Len(middle) * 1.02f)) odd.Add($"the {longs.First(f => f != middle && Len(f) > Len(middle) * 1.02f).Name} is longer than the middle");
            if (little != null && longs.Any(f => f != little && Len(f) < Len(little) * 0.98f)) odd.Add($"the {longs.First(f => f != little && Len(f) < Len(little) * 0.98f).Name} is shorter than the little finger");
            var lengths = string.Join(", ", longs.Select(f => $"{f.Name} {Len(f) * 100:0.0}"));
            rows.Add(new HandRow { Clip = "rest", Hand = hand.Side, Finger = "fingers", Rule = "rest.lengths", Status = odd.Count > 0 ? "LOOK" : "PASS", Value = odd.Count, Look = 1, Fail = HandLimits.Never, Text = odd.Count > 0 ? $"{string.Join("; ", odd)} (cm: {lengths})" : $"lengths in a hand's order (cm: {lengths})" });
            if (longs.Count >= 3)
            {
                var bones = rig.Bones;
                Vector3 K(HandFinger f) => bones[f.Bones[0]].Model.Translation;
                var a = K(longs[0]);
                var b = K(longs[^1]);
                var line = Vector3.Normalize(b - a);
                var bow = longs.Skip(1).Take(longs.Count - 2).Max(f => { var p = K(f) - a; return (p - line * Vector3.Dot(p, line)).Length(); });
                var flat = bow < 0.12f * hand.Width;
                rows.Add(new HandRow { Clip = "rest", Hand = hand.Side, Finger = "knuckles", Rule = "rest.arch", Status = flat ? "LOOK" : "PASS", Value = bow * 1000, Look = 1, Fail = HandLimits.Never, Text = $"the knuckles bow {bow * 1000:0.0} mm off the line from the index's to the little finger's{(flat ? " (a straight row)" : "")}" });
            }
            foreach (var note in hand.Notes) rows.Add(new HandRow { Clip = "rest", Hand = hand.Side, Finger = "axes", Rule = "rest.note", Status = "PASS", Text = note });
        }
        // The rest's own joints, once: what every clip inherits (the clips are judged on what they add).
        var rest = new HandClip { Name = "rest", Owner = owner, World = [[.. rig.Bones.Select(b => b.Model)]] };
        foreach (var r in Clip(rig, rest, null, againstRest: false).Where(r => r.Status != "PASS"))
        {
            // The skin at rest is what the modeller made; a joint reading crooked at rest says the
            // bones lie off the finger's line (a zigzag inside a straight finger), which a bend then
            // swings off its plane. The rig's to fix, LOOK (the rest itself looks as modelled).
            r.Clip = "rest";
            r.Status = "LOOK";
            r.Text += " at rest: the bones lie off the finger's line (the rig's; a bend swings it off its plane)";
            rows.Add(r);
        }
        return rows;
    }

    // One fault, the clips it is in: rows of the same rule at the same place reading the same (within
    // 2 degrees, or 2 points of a %): one grip or hold used by many clips is one thing to fix.
    public static List<HandFault> Faults(IEnumerable<HandRow> rows)
    {
        var faults = new List<HandFault>();
        foreach (var g in rows.Where(r => r.Status != "PASS").GroupBy(r => (r.Status, r.Hand, r.Finger, r.Joint, r.Rule)))
        {
            HandFault? open = null;
            foreach (var r in g.OrderByDescending(r => r.Value))
            {
                if (open == null || open.Rows[^1].Value - r.Value > 2) faults.Add(open = new HandFault());
                open.Rows.Add(r);
            }
        }
        foreach (var f in faults) f.Rows = Rank(f.Rows);
        return [.. faults.OrderBy(f => f.Worst.Order).ThenByDescending(f => f.Worst.Score + MathF.Min(f.Rows.Count, 20) * 0.05f)];
    }

    // Worst first, a line a fault: status, where, the clips it is in, what, the limit, how to see it.
    public static string Table(IReadOnlyList<HandRow> rows, int top = 40, bool all = false)
    {
        var sb = new StringBuilder();
        var faults = Faults(rows);
        foreach (var fault in faults.Take(top))
        {
            var r = fault.Worst;
            var limit = r.Unit == "rows" ? (float.IsInfinity(r.Fail) || r.Fail <= 0 ? $" (look under {r.Look:0} rows)" : $" (look under {r.Look:0}, fail under {r.Fail:0} rows)") : r.Unit == "" ? "" : float.IsInfinity(r.Fail) ? $" (look past {r.Look:0}{U(r)})" : $" (look past {r.Look:0}, fail past {r.Fail:0}{U(r)})";
            sb.AppendLine($"{r.Status,-5} {r.Place,-28} {fault.Where(),-44} {r.Text}{limit}");
            if (r.Show.Length > 0) sb.AppendLine($"      show: {r.Show}");
        }
        if (all)
            foreach (var r in rows.Where(r => r.Status == "PASS")) sb.AppendLine($"{r.Status,-5} {r.Place,-28} {(r.Clip == "rest" ? "rest" : r.Clip),-44} {r.Text}");
        if (faults.Count > top) sb.AppendLine($"... {faults.Count - top} more faults (--top {faults.Count})");
        sb.AppendLine($"{faults.Count(f => f.Worst.Status == "FAIL")} FAIL and {faults.Count(f => f.Worst.Status == "LOOK")} LOOK faults ({rows.Count(r => r.Status == "FAIL")} FAIL, {rows.Count(r => r.Status == "LOOK")} LOOK rows)");
        return sb.ToString();
        static string U(HandRow r) => r.Unit switch { "deg" => " degrees", "%" when r.Rule.StartsWith("skin.") => "%", "%" => "% of a finger's thickness", _ => " " + r.Unit };
    }

    public static JsonArray FaultsJson(IEnumerable<HandRow> rows) => new([.. Faults(rows).Select(f => (JsonNode)new JsonObject
    {
        ["status"] = f.Worst.Status, ["hand"] = f.Worst.Hand, ["finger"] = f.Worst.Finger, ["joint"] = f.Worst.Joint, ["rule"] = f.Worst.Rule,
        ["value"] = MathF.Round(f.Worst.Value, 1), ["look"] = float.IsInfinity(f.Worst.Look) ? null : f.Worst.Look, ["fail"] = float.IsInfinity(f.Worst.Fail) ? null : f.Worst.Fail, ["unit"] = f.Worst.Unit,
        ["text"] = f.Worst.Text, ["show"] = f.Worst.Show, ["clipCount"] = f.Rows.Count,
        ["clips"] = new JsonArray([.. f.Rows.Select(r => (JsonNode)new JsonObject { ["clip"] = r.Clip, ["gun"] = r.Gun, ["frame"] = r.Frame, ["first"] = r.First, ["last"] = r.Last, ["held"] = r.Held, ["value"] = MathF.Round(r.Value, 1) })]),
    })]);

    public static JsonArray Json(IEnumerable<HandRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["status"] = r.Status, ["clip"] = r.Clip, ["gun"] = r.Gun, ["hand"] = r.Hand, ["finger"] = r.Finger, ["joint"] = r.Joint, ["rule"] = r.Rule,
        ["value"] = MathF.Round(r.Value, 1), ["look"] = float.IsInfinity(r.Look) ? null : r.Look, ["fail"] = float.IsInfinity(r.Fail) ? null : r.Fail, ["unit"] = r.Unit,
        ["frame"] = r.Frame, ["first"] = r.First, ["last"] = r.Last, ["frames"] = r.Frames, ["held"] = r.Held, ["text"] = r.Text, ["show"] = r.Show,
    })]);
}

public sealed class HandFault
{
    public List<HandRow> Rows = [];
    public HandRow Worst => Rows[0];

    // "rest", "gun_reload @22 (0-36, held)", or "20 clips: a @1, b @2, c @3 +17 more".
    public string Where()
    {
        static string One(HandRow r) => r.Clip == "rest" ? "rest" : $"{r.Clip} @{r.Frame}{(r.Last > r.First ? $" ({r.First}-{r.Last}, {(r.Held ? "held" : "passing")})" : "")}";
        if (Rows.Count == 1) return One(Rows[0]);
        return $"{Rows.Count} clips: {string.Join(", ", Rows.Take(3).Select(r => $"{r.Clip} @{r.Frame}"))}{(Rows.Count > 3 ? $" +{Rows.Count - 3} more" : "")}";
    }
}

public static class HandWork
{
    // Half the machine's cores at most (somebody works on it).
    public static int Cores => Math.Max(1, Environment.ProcessorCount / 2);
}
