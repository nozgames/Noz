//
//  `pose check`: every joint of a body, frame by frame, against PoseLimits (README "Joints"). Read
//  from the joints alone (BodyRig), so a clip from any tool and any skin on the same bones read the
//  same. Per frame and side:
//
//    neck, spine      the head on the chest, the chest on the hips: bent forward, back, sideways,
//                     turned (the turn a swing-twist split: its roll about its own up)
//    neck.link, spine.link   one joint of the chain taking the turn that they share
//    turn.total       the head's turn on the hips (the neck's and the spine's together)
//    collar           the shoulder girdle on the chest against the rest: shrugged, pulled down,
//                     rolled forward, pulled back
//    shoulder         the upper arm on the chest: behind the body, across its front, and raised on
//                     the joint itself (its raise less the scapula's share: a third of the rest's
//                     raise over 30 degrees, and what the collar bone turned up since)
//    elbow, knee      hinges: bent, bent backward, bent off the hinge's plane, the elbow held locked
//                     straight; which way the bent knee points; the foot's way against the knee's
//    forearm          its turn, palm up or down, against the elbow's plane (bent over 20 degrees)
//    wrist            folded against the forearm, whichever way; bent toward the palm, back, toward
//                     either side; both at once past the
//                     envelope; bent far and the hand rolled on the forearm's bone at once
//    hip              the thigh on the hips against the rest: forward, back, out, in, rolled in or
//                     out; raised with the knee straight
//    ankle, toes      against the rest: up, down, the sole turned in or out; the toes up, curled
//    pop              any of these angles out and back in one frame (off both its neighbours
//                     the same way: a spike)
//
//  A rule broken is a row (HandRow, as the fingers': its worst frame, how far past, how many frames,
//  held or passing); a rest already past a limit moves it (the rig's own, a rest row says so).
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Hands;

namespace MeshConvert.Joints;

public sealed class PoseFrame
{
    public Dictionary<(string Side, string Place, string Angle), float> Angles = [];
    public List<(string Side, HandHit Hit)> Hits = [];
}

public static class PoseScan
{
    private const float D = HandMath.Degrees;
    public const float CollarFollows = 0.2f;    // the clavicle's rise per degree of the arm's raise
    private static Vector3 Flat(Vector3 v, Vector3 n) { var f = v - n * Vector3.Dot(v, n); return f.LengthSquared() > 1e-12f ? Vector3.Normalize(f) : Vector3.Zero; }
    private static float Between(Quaternion a, Quaternion b) => 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(a, b)))) * D;
    private static float Asin(float x) => MathF.Asin(Math.Clamp(x, -1, 1)) * D;

    // The roll of a child about its own axis against its parent: the parent's reference carried by
    // the least swing from the parent's axis to the child's, then the angle to the child's reference.
    public static float Twist(Vector3 parentAxis, Vector3 parentRef, Vector3 childAxis, Vector3 childRef)
    {
        var expected = Vector3.Transform(parentRef, HandMath.Between(parentAxis, childAxis));
        Vector3 a = Flat(expected, childAxis), b = Flat(childRef, childAxis);
        return a == Vector3.Zero || b == Vector3.Zero ? 0 : HandMath.About(a, b, childAxis);
    }

    // Every rule at one frame. `skip`: rules another tool measures here (the arms: ArmScan's).
    public static PoseFrame Read(BodyRig rig, Matrix4x4[] world, ISet<string>? skip = null)
    {
        var frame = new PoseFrame();
        var bones = rig.Bones;
        var turns = new Quaternion[bones.Count];
        for (var b = 0; b < turns.Length; b++) turns[b] = BodyRig.Turn(world[b]);
        Vector3 P(int b) => world[b].Translation;
        Vector3 P0(int b) => bones[b].Model.Translation;
        Vector3 C(int b, Vector3 v) => rig.Carry(turns, b, v);
        Vector3 U = rig.Up, R = rig.RightAxis, F = rig.Forward;
        void Angle(string side, string place, string angle, float v) => frame.Angles[(side, place, angle)] = v;
        void Hit(string side, string rule, string place, float value, string words, float? look = null, float? fail = null)
        {
            if (skip != null && (skip.Contains(rule) || skip.Contains(place))) return;
            var l = PoseLimits.All[rule];
            frame.Hits.Add((side, new HandHit { Rule = rule, Finger = place, Joint = "", Value = value, Look = look ?? l.Look, Fail = fail ?? l.Fail, Words = words }));
        }
        void Two(string side, string place, string plus, string minus, float v, string plusWords, string minusWords)
        {
            if (v >= 0) Hit(side, plus, place, v, $"{plusWords} {v:0} degrees");
            if (v <= 0 && minus.Length > 0) Hit(side, minus, place, -v, $"{minusWords} {-v:0} degrees");
        }

        // The neck and the spine: a segment's up, right, forward in its parent's.
        float neckTurn = float.NaN, spineTurn = float.NaN;
        (float Fwd, float Side, float Turn) Bend(int parent, int child)
        {
            Vector3 Up = C(parent, U), Rp = C(parent, R), Fp = C(parent, F), Uc = C(child, U), Fc = C(child, F);
            var fwd = MathF.Atan2(Vector3.Dot(Uc, Fp), Vector3.Dot(Uc, Up)) * D;
            var sideways = Asin(Vector3.Dot(Uc, Rp));
            var turn = -Twist(Up, Fp, Uc, Fc);      // + to the right
            return (fwd, sideways, turn);
        }
        if (rig.Head >= 0 && rig.Chest >= 0)
        {
            var (fwd, sideways, turn) = Bend(rig.Chest, rig.Head);
            Angle("", "neck", "forward", fwd);
            Angle("", "neck", "side", sideways);
            Angle("", "neck", "turn", turn);
            Two("", "neck", "neck.forward", "neck.back", fwd, "head bent forward", "head bent back");
            Hit("", "neck.side", "neck", MathF.Abs(sideways), $"head bent toward the {(sideways > 0 ? "right" : "left")} shoulder {MathF.Abs(sideways):0} degrees");
            Hit("", "neck.turn", "neck", MathF.Abs(turn), $"head turned {MathF.Abs(turn):0} degrees to the {(turn > 0 ? "right" : "left")} on the chest");
            neckTurn = turn;
        }
        if (rig.Chest >= 0 && rig.Pelvis >= 0)
        {
            var (fwd, sideways, turn) = Bend(rig.Pelvis, rig.Chest);
            Angle("", "spine", "forward", fwd);
            Angle("", "spine", "side", sideways);
            Angle("", "spine", "turn", turn);
            Two("", "spine", "spine.forward", "spine.back", fwd, "chest bent forward on the hips", "chest bent back on the hips");
            Hit("", "spine.side", "spine", MathF.Abs(sideways), $"chest bent to the {(sideways > 0 ? "right" : "left")} {MathF.Abs(sideways):0} degrees");
            Hit("", "spine.turn", "spine", MathF.Abs(turn), $"chest turned {MathF.Abs(turn):0} degrees to the {(turn > 0 ? "right" : "left")} on the hips");
            spineTurn = turn;
        }
        if (!float.IsNaN(neckTurn) && !float.IsNaN(spineTurn))
        {
            var total = neckTurn + spineTurn;
            Hit("", "turn.total", "head on hips", MathF.Abs(total), $"head turned {MathF.Abs(total):0} degrees to the {(total > 0 ? "right" : "left")} on the hips (neck {neckTurn:0}, spine {spineTurn:0})");
        }

        // Each joint of the neck and of the spine on the one before it: a turn they should share, in one of them.
        foreach (var chain in new[] { rig.SpineChain, rig.NeckChain })
        {
            if (chain.Length < 3) continue;
            var (most, at) = (-1f, 0);
            for (var i = 1; i < chain.Length; i++)
            {
                var link = Between(Quaternion.Conjugate(rig.RestTurn[chain[i - 1]]) * rig.RestTurn[chain[i]], Quaternion.Conjugate(turns[chain[i - 1]]) * turns[chain[i]]);
                if (link > most) (most, at) = (link, chain[i]);
            }
            var place = chain == rig.NeckChain ? "neck" : "spine";
            Hit("", place + ".link", place, most, $"{place} turned {most:0} degrees in one joint, {HandRig.Short(bones[at].Name)}");
        }

        foreach (var limb in rig.Limbs)
        {
            var side = limb.Side;
            var o = limb.Out;
            // The collar: the shoulder joint's place on the chest against the rest's, less what the
            // arm's raise takes it with (the clavicle rises about a fifth of the arm's raise: a rest
            // with the arms out holds it up, an arm let down lowers it).
            var collarUp = 0f;
            var collarRead = false;
            var raise = float.NaN;
            var restRaise = float.NaN;
            if (limb.Upper >= 0 && limb.Fore >= 0 && rig.Chest >= 0)
            {
                raise = HandMath.Angle(Vector3.Normalize(P(limb.Fore) - P(limb.Upper)), -C(rig.Chest, U));
                restRaise = HandMath.Angle(Vector3.Normalize(P0(limb.Fore) - P0(limb.Upper)), -U);
            }
            if (limb.Collar >= 0 && limb.Upper >= 0 && rig.Chest >= 0)
            {
                var c = Vector3.Normalize(P(limb.Upper) - P(limb.Collar));
                var c0 = Vector3.Normalize(P0(limb.Upper) - P0(limb.Collar));
                collarUp = Asin(Vector3.Dot(c, C(rig.Chest, U))) - Asin(Vector3.Dot(c0, U));
                var follows = float.IsNaN(raise) ? 0 : (raise - restRaise) * CollarFollows;
                var up = collarUp - follows;
                var fwd = Asin(Vector3.Dot(c, C(rig.Chest, F))) - Asin(Vector3.Dot(c0, F));
                Angle(side, "collar", "up", collarUp);
                Angle(side, "collar", "forward", fwd);
                if (up >= 0) Hit(side, "collar.up", "collar", up, $"shoulder shrugged up {up:0} degrees past what the arm's raise takes it (it rose {collarUp:0} since the rest, the arm's raise asks {follows:0})");
                else Hit(side, "collar.down", "collar", -up, $"shoulder pulled down {-up:0} degrees past what the arm's raise takes it (it rose {collarUp:0} since the rest, the arm's raise asks {follows:0})");
                Two(side, "collar", "collar.forward", "collar.back", fwd, "shoulder rolled forward", "shoulder pulled back");
                var folded = HandMath.Angle(c, C(rig.Chest, c0));
                Hit(side, "collar.fold", "collar", folded, $"collarbone folded {folded:0} degrees from where it lies on the chest");
                collarRead = true;
            }
            var elbowBend = float.NaN;
            Vector3 u = default, s = default;
            if (limb.Upper >= 0 && limb.Fore >= 0 && rig.Chest >= 0)
            {
                u = Vector3.Normalize(P(limb.Fore) - P(limb.Upper));
                Vector3 Uc = C(rig.Chest, U), Fc = C(rig.Chest, F), Oc = C(rig.Chest, R) * o;
                var back = Asin(MathF.Max(0, -Vector3.Dot(u, Fc)));
                var across = Asin(MathF.Max(0, -Vector3.Dot(u, Oc)));
                Angle(side, "shoulder", "raise", raise);
                Hit(side, "shoulder.back", "shoulder", back, $"upper arm {back:0} degrees behind the body");
                Hit(side, "shoulder.across", "shoulder", across, $"upper arm {across:0} degrees across the front of the body");
                if (collarRead)
                {
                    // The scapula's share: a third of the rest's raise past 30 (the 2:1 rhythm), and twice
                    // what the collar bone rose since (the clavicle rises about half the scapula's turn).
                    var scapula = MathF.Max(0, restRaise - 30) / 3 + collarUp * 2;
                    var joint = raise - scapula;
                    Hit(side, "shoulder.overhead", "shoulder", joint, $"upper arm raised {raise:0} degrees, {joint:0} of it on the shoulder joint (the collar rose {collarUp:0} since the rest)");
                }
            }
            if (limb.Upper >= 0 && limb.Fore >= 0 && limb.Hand >= 0)
            {
                u = Vector3.Normalize(P(limb.Fore) - P(limb.Upper));
                s = Vector3.Normalize(P(limb.Hand) - P(limb.Fore));
                var front = Flat(C(limb.Upper, limb.ElbowFront), u);
                // The bend is the angle between the two bones; which way it goes is the upper arm's
                // roll (a person's humerus turns, so any way is reachable): backward is read only
                // near straight, against the upper arm's front, and a bend off the plane that front
                // makes is a skin fault (the upper arm's front faces one way, the forearm goes
                // another), not a broken joint.
                elbowBend = HandMath.Angle(u, s);
                var inPlane = MathF.Atan2(Vector3.Dot(s, front), Vector3.Dot(s, u)) * D;
                var off = LimbRoll.Read(P(limb.Upper), P(limb.Fore), P(limb.Hand), front).Off;
                Angle(side, "elbow", "bend", elbowBend);
                if (elbowBend >= 30) Angle(side, "elbow", "side", off);     // its plane is read only bent
                Hit(side, "elbow.bend", "elbow", elbowBend, $"elbow bent {elbowBend:0} degrees");
                // Nearly straight it is overstretched: seen by nobody, as the upper arm turns.
                if (elbowBend < 30 && inPlane < 0) Hit(side, "elbow.back", "elbow", -inPlane, $"elbow bent {-inPlane:0} degrees the wrong way", null, PoseLimits.Never);
                if (elbowBend >= 30) Hit(side, "elbow.side", "elbow", off, $"forearm {off:0} degrees off the plane the upper arm's front faces (the skin at the elbow wrings; the upper arm's bone should turn instead: arms check's roll, rig twist)");
                Hit(side, "elbow.straight", "elbow", 10 - elbowBend, $"elbow locked straight (bent {elbowBend:0} degrees)");
                // The upper arm's roll (humeral rotation), read from where the bent forearm points:
                // against the chest's front carried by the least swing from hanging to the arm's way. Not of a
                // raised arm: which way it came up decides what is no roll there.
                if (elbowBend >= 30 && rig.Chest >= 0 && !float.IsNaN(raise) && raise < 90)
                {
                    var neutral = Flat(Vector3.Transform(C(rig.Chest, F), HandMath.Between(-C(rig.Chest, U), u)), u);
                    var way = Flat(s, u);
                    if (neutral != Vector3.Zero && way != Vector3.Zero)
                    {
                        var inward = -HandMath.About(neutral, way, u) * o;
                        Angle(side, "shoulder", "roll", inward);
                        // Of an arm that hangs, the forearm points backward past any turn of the upper arm: a hinge the wrong way.
                        // Raised ahead it turns further in, by what the swing to there has of it: the forearm hangs under an
                        // elbow held out. Unless the upper arm's own front is on the other side: then the elbow is what turned.
                        // By where the joints are, which a turn shared out between shoulder, upper arm and elbow leaves as it was.
                        var inmost = inward > 0 && Vector3.Dot(way, front) > 0 ? 150 + 20 * Math.Clamp(Vector3.Dot(u, C(rig.Chest, F)) / 0.6f, 0, 1) : 150;
                        if (MathF.Abs(inward) > inmost) Hit(side, "elbow.back", "elbow", elbowBend, $"elbow bent {elbowBend:0} degrees the wrong way");
                        else Two(side, "shoulder", "shoulder.inward", "shoulder.outward", inward, "upper arm rolled inward", "upper arm rolled outward");
                    }
                }
            }
            if (limb.Fingers is { } hand && limb.Fore >= 0 && limb.Upper >= 0)
            {
                var h = world[hand.Bone];
                Vector3 A = HandRig.Out(h, hand.Along), Rd = HandRig.Out(h, hand.Radial), V = HandRig.Out(h, hand.Volar);
                var fore = Vector3.Normalize(P(hand.Bone) - P(limb.Fore));
                // The forearm's turn against the elbow's plane (ArmScan's turn).
                if (elbowBend > 20)
                {
                    var toShoulder = Flat(-u, fore);
                    var thumb = Flat(Rd, fore);
                    if (toShoulder != Vector3.Zero && thumb != Vector3.Zero)
                    {
                        var turn = HandMath.About(toShoulder, thumb, fore) * (limb.Side == "left" ? -1 : 1);
                        Angle(side, "forearm", "turn", turn);
                        Two(side, "forearm", "forearm.up", "forearm.down", turn, "forearm turned palm up", "forearm turned palm down");
                    }
                }
                var flex = -MathF.Atan2(Vector3.Dot(fore, V), Vector3.Dot(fore, A)) * D;
                var dev = -Asin(Vector3.Dot(fore, Rd));
                Angle(side, "wrist", "bend", flex);
                Angle(side, "wrist", "side", dev);
                Two(side, "wrist", "wrist.bend", "wrist.back", flex, "wrist bent toward the palm", "wrist bent back");
                Two(side, "wrist", "wrist.thumb", "wrist.little", dev, "wrist bent toward the thumb", "wrist bent toward the little finger");
                var fold = HandMath.Angle(fore, A);
                Hit(side, "wrist.fold", "wrist", fold, $"hand folded {fold:0} degrees against the forearm, {(MathF.Abs(flex) < MathF.Abs(dev) ? dev > 0 ? "toward the thumb" : "toward the little finger" : flex > 0 ? "toward the palm" : "back")}");
                var fl = flex >= 0 ? PoseLimits.WristBend : PoseLimits.WristBack;
                var dl = dev >= 0 ? PoseLimits.WristThumb : PoseLimits.WristLittle;
                var reach = MathF.Sqrt(flex / fl * (flex / fl) + dev / dl * (dev / dl));
                if (MathF.Abs(flex) / fl > 0.3f && MathF.Abs(dev) / dl > 0.3f)
                {
                    // The oblique envelope: flexion with the thumb's side, extension with the little
                    // finger's, are the short ways.
                    var shortWay = flex > 0 == dev > 0;
                    var both = reach * (shortWay ? 1.15f : 1) * 100;
                    Hit(side, "wrist.both", "wrist", both, $"wrist bent {(flex > 0 ? "toward the palm" : "back")} {MathF.Abs(flex):0} and toward the {(dev > 0 ? "thumb" : "little finger")} {MathF.Abs(dev):0} at once: {both:0}% of the way to the envelope's edge{(shortWay ? " (one of its short ways)" : "")}");
                }
                // Bent far and rolled at once: the hand's roll on the forearm's bone.
                var restHand = bones[hand.Bone].Model;
                Vector3 A0 = HandRig.Out(restHand, hand.Along), R0 = HandRig.Out(restHand, hand.Radial);
                var wring = Twist(C(limb.Fore, A0), C(limb.Fore, R0), A, Rd);
                Angle(side, "wrist", "wring", wring);
                if (reach >= 0.6f) Hit(side, "wrist.wring", "wrist", MathF.Abs(wring), $"wrist bent {reach * 100:0}% of its reach and the hand rolled {MathF.Abs(wring):0} degrees on the forearm's bone at once");
            }

            // The leg.
            if (limb.Thigh >= 0 && limb.Shin >= 0 && limb.Foot >= 0)
            {
                var t = Vector3.Normalize(P(limb.Shin) - P(limb.Thigh));
                var shin = Vector3.Normalize(P(limb.Foot) - P(limb.Shin));
                var back = Flat(C(limb.Thigh, limb.KneeBack), t);
                var hinge = Vector3.Normalize(Vector3.Cross(t, back));
                // The knee's bend between the bones; backward against the thigh's back (near straight);
                // sideways off the plane the kneecap faces (the thigh's front: the kneecap is on it).
                var knee = HandMath.Angle(t, shin);
                var inPlaneKnee = MathF.Atan2(Vector3.Dot(shin, back), Vector3.Dot(shin, t)) * D;
                var off = LimbRoll.Read(P(limb.Thigh), P(limb.Shin), P(limb.Foot), back).Off * MathF.Sign(Vector3.Dot(shin, hinge));
                Angle(side, "knee", "bend", knee);
                if (knee >= 15) Angle(side, "knee", "side", off);
                Hit(side, "knee.bend", "knee", knee, $"knee bent {knee:0} degrees");
                if (knee < 30 && inPlaneKnee < 0) Hit(side, "knee.back", "knee", -inPlaneKnee, $"knee bent {-inPlaneKnee:0} degrees the wrong way");
                // Bent, it points where thigh and shin lie, whatever the thigh is rolled: against the pelvis'
                // front carried by the least swing from the rest's thigh. Backward is a hinge the wrong way.
                if (knee >= 30)
                {
                    var hang = rig.Pelvis >= 0 ? C(rig.Pelvis, Vector3.Normalize(P0(limb.Shin) - P0(limb.Thigh))) : Vector3.Zero;
                    var seen = rig.Pelvis >= 0 && HandMath.Angle(t, hang) < 100;
                    var way = seen ? -Twist(hang, C(rig.Pelvis, rig.TrunkForward), t, -Flat(shin, t)) * o : 0;
                    if (seen ? MathF.Abs(way) > 135 : Vector3.Dot(Flat(shin, t), back) < -0.7f) Hit(side, "knee.back", "knee", knee, $"knee bent {knee:0} degrees the wrong way");
                    else if (seen) Two(side, "knee", "knee.in", "knee.out", way, "knee pointing inward", "knee pointing outward");
                    if (seen) Angle(side, "knee", "way", way);
                }
                var shinOut = Vector3.Dot(hinge, C(limb.Thigh, R)) * o * off;
                Hit(side, "knee.side", "knee", MathF.Abs(off), $"shin bent {MathF.Abs(off):0} degrees {(shinOut > 0 ? "out" : "in")} off the plane the kneecap faces");
                if (rig.Pelvis >= 0)
                {
                    Vector3 Up = C(rig.Pelvis, rig.TrunkUp), Fp = C(rig.Pelvis, rig.TrunkForward), Op = C(rig.Pelvis, R) * o;
                    var t0 = Vector3.Normalize(P0(limb.Shin) - P0(limb.Thigh));
                    var fwd = MathF.Atan2(Vector3.Dot(t, Fp), -Vector3.Dot(t, Up)) * D;
                    if (fwd < -90) fwd += 360;      // a thigh past straight up has come up the front (no hip extends 90)
                    // Raised high it is how near the thigh comes to the trunk, whichever way round: one that also goes out
                    // to the side passes beside the belly. A hunched body's clip tips the hip bone and lets the spine bring
                    // it back, so the line from the hips to the neck counts as well as the bone.
                    var top = rig.Neck >= 0 ? rig.Neck : rig.Chest;
                    if (fwd > 90)
                    {
                        var raised = HandMath.Angle(t, -Up);
                        if (top >= 0 && rig.Left.Thigh >= 0 && rig.Right.Thigh >= 0)
                            raised = MathF.Min(raised, HandMath.Angle(t, Vector3.Normalize((P(rig.Left.Thigh) + P(rig.Right.Thigh)) / 2 - P(top))));
                        fwd = MathF.Max(raised, 90);
                    }
                    var outward = Asin(Vector3.Dot(t, Op));
                    Angle(side, "hip", "forward", fwd);
                    Angle(side, "hip", "out", outward);
                    Two(side, "hip", "hip.forward", "hip.back", fwd, "thigh raised forward", "thigh behind the body");
                    Two(side, "hip", "hip.out", "hip.in", outward, "thigh out to the side", "thigh across under the body");
                    if (HandMath.Angle(t, C(rig.Pelvis, t0)) < 100)
                    {
                        var inward = -Twist(C(rig.Pelvis, t0), Fp, t, C(limb.Thigh, F)) * o;
                        Angle(side, "hip", "roll", inward);
                        Two(side, "hip", "hip.inward", "hip.outward", inward, "thigh rolled inward", "thigh rolled outward");
                    }
                    if (knee < 25) Hit(side, "hip.legraise", "hip", fwd, $"thigh raised {fwd:0} degrees with the knee bent only {knee:0}");
                }
                if (limb.Toe >= 0)
                {
                    var foot = Vector3.Normalize(P(limb.Toe) - P(limb.Foot));
                    var foot0 = Vector3.Normalize(P0(limb.Toe) - P0(limb.Foot));
                    var shin0 = Vector3.Normalize(P0(limb.Foot) - P0(limb.Shin));
                    // The foot's way against the knee's, about the shin.
                    // The shin's front: the thigh's front turned with the shin about the knee's hinge.
                    // Read by the foot's side axis against the knee's hinge: the ankle's up and down
                    // turn the foot about that axis, so a pointed foot reads as well as a flat one.
                    var t0 = Vector3.Normalize(P0(limb.Shin) - P0(limb.Thigh));
                    var hinge0 = Vector3.Normalize(Vector3.Cross(t0, limb.KneeBack));
                    var footSide = C(limb.Foot, R);
                    if (MathF.Abs(Vector3.Dot(footSide, shin)) < 0.9f && MathF.Abs(Vector3.Dot(R, shin0)) < 0.9f && hinge != Vector3.Zero)
                    {
                        var turned = (HandMath.About(hinge, Flat(footSide, shin), shin) - HandMath.About(Flat(hinge0, shin0), Flat(R, shin0), shin0)) * o;
                        turned = HandMath.Wrap(turned);
                        Angle(side, "knee", "foot", turned);
                        var (look, fail) = PoseLimits.KneeFoot(MathF.Max(0, knee));
                        Hit(side, "knee.foot", "knee", MathF.Abs(turned), $"foot turned {(turned > 0 ? "out" : "in")} {MathF.Abs(turned):0} degrees against the knee (bent {knee:0})", look, fail);
                    }
                    // The ankle: up and down against the rest, about the shin's side; the sole's roll.
                    var rs = C(limb.Shin, R);
                    var pitch = HandMath.About(shin, Flat(foot, rs), rs) - HandMath.About(shin0, Flat(foot0, R), R);
                    pitch = HandMath.Wrap(pitch);
                    Angle(side, "ankle", "up", pitch);
                    Two(side, "ankle", "ankle.up", "ankle.down", pitch, "foot bent up at the ankle", "foot pointed down at the ankle");
                    var roll = Twist(C(limb.Shin, foot0), C(limb.Shin, U), foot, C(limb.Foot, U)) * o;
                    Angle(side, "ankle", "roll", roll);
                    Two(side, "ankle", "ankle.in", "ankle.out", roll, "sole turned inward", "sole turned outward");
                    // The toes.
                    var toe0 = limb.ToeEnd >= 0 ? Vector3.Normalize(P0(limb.ToeEnd) - P0(limb.Toe)) : foot0;
                    var toe = limb.ToeEnd >= 0 ? Vector3.Normalize(P(limb.ToeEnd) - P(limb.Toe)) : C(limb.Toe, toe0);
                    var rf = C(limb.Foot, R);
                    var up = HandMath.Wrap(HandMath.About(foot, Flat(toe, rf), rf) - HandMath.About(foot0, Flat(toe0, R), R));
                    Angle(side, "toes", "up", up);
                    Two(side, "toes", "toes.up", "toes.down", up, "toes bent up", "toes curled down");
                }
            }
        }
        return frame;
    }

    // The rules for every frame of a clip, a row per rule and place broken. `restAt`: the rig's rest
    // as a frame (its excess moves the limits); `skip`: rules another tool measures; `own`: how far this
    // clip may go by a rule, instead of the limit.
    public static List<HandRow> Clip(BodyRig rig, HandClip clip, Func<HandRow, string>? show = null, bool againstRest = true, ISet<string>? skip = null, IReadOnlyDictionary<string, float>? own = null)
    {
        var frames = clip.World.Length;
        if (frames == 0 || rig.Why.Length > 0) return [];
        var restExcess = new Dictionary<(string, string, string), float>();
        if (againstRest)
            foreach (var (side, h) in Read(rig, [.. rig.Bones.Select(b => b.Model)], skip).Hits)
                if (h.Value > h.Look && h.Rule != "elbow.straight") restExcess[(side, h.Rule, h.Finger)] = h.Value - h.Look + 1;
        var reads = new PoseFrame[frames];
        Parallel.For(0, frames, new ParallelOptions { MaxDegreeOfParallelism = HandWork.Cores }, f =>
        {
            reads[f] = Read(rig, clip.World[f], skip);
            foreach (var (side, h) in reads[f].Hits)
                if (own != null && own.TryGetValue(h.Rule, out var its)) (h.Look, h.Fail) = (its, float.IsInfinity(h.Fail) ? h.Fail : its);
                else if (restExcess.TryGetValue((side, h.Rule, h.Finger), out var excess))
                {
                    h.Look += excess;
                    h.Fail += excess;
                    h.Words += $" (the rig rests past it: the limit moved to {h.Look:0}, the rest row)";
                }
        });
        // Pops: an angle that leaves both its neighbours the same way for one frame and comes back
        // (a spike: the smaller of its two steps). A fast move that carries on, or turns at the end
        // of a swing, is no pop; one that snaps and holds is the clip's speed, not a pop.
        var pops = new List<(string, HandHit)>[frames];
        for (var t = 0; t < frames; t++) pops[t] = [];
        if (skip == null || !skip.Contains("pop"))
            for (var t = 1; t + 1 < frames; t++)
                foreach (var (key, v) in reads[t].Angles)
                {
                    if (skip != null && skip.Contains(key.Place)) continue;
                    if (!reads[t - 1].Angles.TryGetValue(key, out var a) || !reads[t + 1].Angles.TryGetValue(key, out var b)) continue;
                    float da = HandMath.Wrap(v - a), db = HandMath.Wrap(v - b);
                    if (da * db <= 0) continue;
                    var pop = MathF.Min(MathF.Abs(da), MathF.Abs(db));
                    var l = PoseLimits.All["pop"];
                    pops[t].Add((key.Side, new HandHit { Rule = "pop", Finger = key.Place, Joint = key.Angle, Value = pop, Look = l.Look, Fail = l.Fail, Words = $"{key.Place}'s {key.Angle} {pop:0} degrees out and back in one frame ({a:0}, {v:0}, {b:0})" }));
                }
        var rows = new List<HandRow>();
        foreach (var side in new[] { "", "left", "right" })
        {
            var hits = new List<HandHit>[frames];
            for (var t = 0; t < frames; t++)
                hits[t] = [.. reads[t].Hits.Where(x => x.Side == side).Select(x => x.Hit), .. pops[t].Where(x => x.Item1 == side).Select(x => x.Item2)];
            rows.AddRange(Rows(clip, side, hits, show));
        }
        return HandScan.Rank(rows);
    }

    private static List<HandRow> Rows(HandClip clip, string side, List<HandHit>[] hits, Func<HandRow, string>? show)
    {
        var rows = new List<HandRow>();
        var frames = hits.Length;
        var heldRun = Math.Max(3, (int)Math.Round(0.1 * clip.Fps));
        var groups = new Dictionary<(string, string, string), HandHit?[]>();
        for (var t = 0; t < frames; t++)
            foreach (var h in hits[t])
            {
                var key = (h.Rule, h.Finger, h.Joint);
                if (!groups.TryGetValue(key, out var at)) groups[key] = at = new HandHit?[frames];
                if (at[t] is not { } old || h.Value - h.Look > old.Value - old.Look) at[t] = h;
            }
        foreach (var ((rule, place, joint), at) in groups)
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
            var held = run >= heldRun;
            // A locked elbow only counts held (a swing passes through straight).
            if (rule == "elbow.straight" && run < Math.Max(heldRun, (int)Math.Round(0.3 * clip.Fps))) continue;
            var span = float.IsInfinity(w.Fail) ? MathF.Max(1, w.Look) : MathF.Max(1, w.Fail - w.Look);
            var row = new HandRow
            {
                Clip = clip.Name, Gun = clip.Gun, Hand = side, Finger = place, Joint = joint, Rule = rule, Status = w.Value > w.Fail ? "FAIL" : "LOOK",
                Value = w.Value, Look = w.Look, Fail = w.Fail, Unit = PoseLimits.All[rule].Unit, Frame = worst, First = first, Last = last, Frames = over.Count(x => x), Run = run,
                Held = held, Text = w.Words,
            };
            row.Score = (w.Value - w.Look) / span * (held ? 2 : 1) + MathF.Min(row.Frames, 30) * 0.02f;
            row.Show = show?.Invoke(row) ?? "";
            rows.Add(row);
        }
        return rows;
    }

    // The rest's own joints once (what every clip inherits), and how the hinges were found.
    public static List<HandRow> Rest(BodyRig rig, string owner)
    {
        var rows = new List<HandRow>();
        if (rig.Why.Length > 0) return rows;
        var rest = new HandClip { Name = "rest", Owner = owner, World = [[.. rig.Bones.Select(b => b.Model)]] };
        foreach (var r in Clip(rig, rest, null, againstRest: false).Where(r => r.Status != "PASS" && r.Rule != "elbow.straight"))
        {
            r.Clip = "rest";
            r.Status = "LOOK";
            r.Text += " at rest: the rig's own (each clip is judged on what it adds)";
            rows.Add(r);
        }
        foreach (var limb in rig.Limbs)
        {
            if (limb.ElbowFrom.Length > 0) rows.Add(new HandRow { Clip = "rest", Hand = limb.Side, Finger = "elbow", Rule = "rest.hinge", Status = "PASS", Text = $"the elbow bends the way of {limb.ElbowFrom}" });
            if (limb.KneeFrom.Length > 0) rows.Add(new HandRow { Clip = "rest", Hand = limb.Side, Finger = "knee", Rule = "rest.hinge", Status = "PASS", Text = $"the knee bends the way of {limb.KneeFrom}" });
        }
        return rows;
    }

    public static string Table(IReadOnlyList<HandRow> rows, int top = 40, bool all = false)
    {
        var sb = new StringBuilder();
        var faults = HandScan.Faults(rows);
        foreach (var fault in faults.Take(top))
        {
            var r = fault.Worst;
            var unit = r.Unit switch { "%" => "%", "cm" => " cm", "mm" => " mm", _ => " degrees" };
            var limit = float.IsInfinity(r.Fail) ? $" (look past {r.Look:0}{unit})" : $" (look past {r.Look:0}, fail past {r.Fail:0}{unit})";
            sb.AppendLine($"{r.Status,-5} {r.Place,-24} {fault.Where(),-44} {r.Text}{limit}");
            if (r.Show.Length > 0) sb.AppendLine($"      show: {r.Show}");
        }
        if (all)
            foreach (var r in rows.Where(r => r.Status == "PASS")) sb.AppendLine($"{r.Status,-5} {r.Place,-24} {r.Clip,-44} {r.Text}");
        if (faults.Count > top) sb.AppendLine($"... {faults.Count - top} more faults (--top {faults.Count})");
        sb.AppendLine($"{faults.Count(f => f.Worst.Status == "FAIL")} FAIL and {faults.Count(f => f.Worst.Status == "LOOK")} LOOK faults ({rows.Count(r => r.Status == "FAIL")} FAIL, {rows.Count(r => r.Status == "LOOK")} LOOK rows)");
        return sb.ToString();
    }

    // Every angle of every frame (`pose check --trace <clip> [--places a,b]`): a column an angle,
    // signed as read (+ forward, right, up, out, palm up, toward the palm or the thumb, inward roll).
    public static string Trace(BodyRig rig, HandClip clip, string[]? places = null)
    {
        var reads = clip.World.Select(w => Read(rig, w)).ToArray();
        var keys = reads.SelectMany(r => r.Angles.Keys).Distinct()
            .Where(k => places == null || places.Any(p => k.Place == p || $"{k.Side} {k.Place}".Trim() == p || k.Side == p))
            .OrderBy(k => k.Side).ThenBy(k => k.Place).ToList();
        var sb = new StringBuilder();
        string Head((string Side, string Place, string Angle) k) => $"{(k.Side.Length > 0 ? k.Side[0] + "." : "")}{k.Place}.{k.Angle}";
        sb.Append("frame");
        foreach (var k in keys) sb.Append($" {Head(k),14}");
        sb.AppendLine();
        for (var t = 0; t < reads.Length; t++)
        {
            sb.Append($"{t,5}");
            foreach (var k in keys) sb.Append(reads[t].Angles.TryGetValue(k, out var v) ? $" {v,14:0.0}" : $" {"-",14}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // Every limit, for the README's table and `pose check --limits`.
    public static string Limits()
    {
        var sb = new StringBuilder();
        foreach (var l in PoseLimits.All.Values) sb.AppendLine($"{l.Id,-18} look past {l.Look,4:0}  fail past {(float.IsInfinity(l.Fail) ? "never" : l.Fail.ToString("0")),5} {l.Unit,-4} {l.What}");
        return sb.ToString();
    }

    public static JsonArray FaultsJson(IEnumerable<HandRow> rows) => HandScan.FaultsJson(rows);
}
