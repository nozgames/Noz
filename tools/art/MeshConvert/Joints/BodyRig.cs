//
//  The body of a skeleton for `pose check`, found by name (Mixamo's: Hips, Spine..Spine2, Neck,
//  Head, <Side>Shoulder, Arm, ForeArm, Hand, UpLeg, Leg, Foot, ToeBase, Toe_End; any prefix such as
//  `mixamorig:`), with a person's axes read from the joints alone at rest, never from the skin:
//
//    up       the hips to the head (or the first spine bone to the chest: the first-person arms)
//    right    the left thigh to the right one (or the left shoulder to the right one)
//    forward  up x right (right-handed, Y up): the way the body faces
//
//  Each segment carries these three axes with its bone: a segment's axes at a frame are the rest's
//  turned by its bone's turn since the rest. A joint is read as the child's axes and position in
//  its parent's: so the rest pose is the body's neutral for the joints read against it (the neck,
//  the spine, the collar, the hip's rolls, the ankle, the toes), and the hinges (the elbow, the
//  knee, the wrist) and the shoulder are read as they stand (an arm out to the side is 90 degrees
//  raised whatever the rest). Hands come from HandRig when the hand has fingers.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using MeshConvert.Rig;

namespace MeshConvert.Joints;

public sealed class Limb
{
    public string Side = "";                // left, right
    public int Collar = -1, Upper = -1, Fore = -1, Hand = -1;
    public int Thigh = -1, Shin = -1, Foot = -1, Toe = -1, ToeEnd = -1;
    public Hand? Fingers;                   // the hand's axes (HandRig), when it has fingers
    public Vector3 ElbowFront, KneeBack;    // at rest, world: the way the forearm goes as the elbow bends, the shin as the knee bends
    public string ElbowFrom = "", KneeFrom = "";    // where those came from (the rest's own bend, or the body's front)
    public float Out => Side == "right" ? 1 : -1;     // the outward side along the body's right
}

public sealed class BodyRig
{
    public IReadOnlyList<RigBone> Bones = [];
    public string[] Short = [];
    public int Pelvis = -1, Chest = -1, Neck = -1, Head = -1;
    public int[] SpineChain = [], NeckChain = [];   // hips to chest, chest to head: those there are
    public Limb Left = new() { Side = "left" }, Right = new() { Side = "right" };
    public Vector3 Up, RightAxis, Forward;  // the body's axes at rest, world
    public Vector3 TrunkUp, TrunkForward;   // the hip's frame: the world's up at rest and its front
    public Quaternion[] RestTurn = [];      // each bone's rotation at rest
    public string Why = "";                 // when there is nothing to judge: why
    public HandRig Hands = new();
    public bool Legs => Left.Thigh >= 0 && Left.Shin >= 0 && Right.Thigh >= 0 && Right.Shin >= 0;
    public bool Arms => Left.Upper >= 0 && Left.Fore >= 0 && Right.Upper >= 0 && Right.Fore >= 0;
    public IEnumerable<Limb> Limbs => [Left, Right];

    public static BodyRig Find(IReadOnlyList<RigBone> bones)
    {
        var rig = new BodyRig { Bones = bones, Short = [.. bones.Select(b => HandRig.Short(b.Name))] };
        var canonical = bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        int F(params string[] names)
        {
            foreach (var n in names)
            {
                var k = Array.FindIndex(rig.Short, s => string.Equals(s, n, StringComparison.OrdinalIgnoreCase));
                if (k < 0) k = Array.IndexOf(canonical, ClipNames.Key(n));      // another rig's own names (upperarm_l)
                if (k >= 0) return k;
            }
            return -1;
        }
        rig.Pelvis = F("Hips", "Pelvis");
        rig.Chest = F("Spine2", "Spine1", "Spine");
        rig.Neck = F("Neck");
        rig.Head = F("Head");
        rig.SpineChain = [.. new[] { rig.Pelvis, F("Spine"), F("Spine1"), F("Spine2") }.Where(b => b >= 0)];
        rig.NeckChain = [.. new[] { rig.Chest, rig.Neck, rig.Head }.Where(b => b >= 0)];
        foreach (var limb in rig.Limbs)
        {
            var s = limb.Side == "left" ? "Left" : "Right";
            limb.Collar = F($"{s}Shoulder");
            limb.Upper = F($"{s}Arm");
            limb.Fore = F($"{s}ForeArm");
            limb.Hand = F($"{s}Hand");
            limb.Thigh = F($"{s}UpLeg");
            limb.Shin = F($"{s}Leg");
            limb.Foot = F($"{s}Foot");
            limb.Toe = F($"{s}ToeBase");
            limb.ToeEnd = F($"{s}Toe_End");
        }
        rig.RestTurn = [.. bones.Select(b => Turn(b.Model))];
        if (!rig.Legs && !rig.Arms) { rig.Why = "no arms or legs by a person's names (LeftArm, LeftForeArm, LeftUpLeg, LeftLeg, ...)"; return rig; }
        Vector3 P(int b) => bones[b].Model.Translation;
        var right = rig.Legs ? P(rig.Right.Thigh) - P(rig.Left.Thigh) : P(rig.Right.Upper) - P(rig.Left.Upper);
        var top = rig.Head >= 0 ? rig.Head : rig.Neck >= 0 ? rig.Neck : rig.Chest;
        var bottom = rig.Pelvis >= 0 ? rig.Pelvis : F("Spine1", "Spine") is var s1 and >= 0 && s1 != top ? s1 : -1;
        var up = top >= 0 && bottom >= 0 && top != bottom ? P(top) - P(bottom) : Vector3.UnitY;
        if (up.LengthSquared() < 1e-10f || Vector3.Dot(Vector3.Normalize(up), Vector3.UnitY) < 0.3f) up = Vector3.UnitY;
        rig.Up = Vector3.Normalize(up);
        rig.RightAxis = Vector3.Normalize(right - rig.Up * Vector3.Dot(right, rig.Up));
        rig.Forward = Vector3.Cross(rig.Up, rig.RightAxis);
        // The hip's frame: the world's up at rest. A rest stands on straight legs, so its thighs hang
        // at the hip's zero whatever its trunk does (a hunched body's head is far ahead of its hips,
        // and a rig's chest joint can sit behind them: neither is the hip's bend).
        var vertical = Vector3.UnitY - rig.RightAxis * Vector3.Dot(Vector3.UnitY, rig.RightAxis);
        rig.TrunkUp = vertical.LengthSquared() > 0.25f ? Vector3.Normalize(vertical) : rig.Up;
        rig.TrunkForward = Vector3.Cross(rig.TrunkUp, rig.RightAxis);
        // A hinge bends the way the rest already leans it, when it leans (over 10 degrees, roughly
        // the way a person's does); else the elbow forward, the knee back.
        foreach (var limb in rig.Limbs)
        {
            (limb.ElbowFront, limb.ElbowFrom) = Hinge(limb.Upper, limb.Fore, limb.Hand, rig.Forward, "elbow");
            (limb.KneeBack, limb.KneeFrom) = Hinge(limb.Thigh, limb.Shin, limb.Foot, -rig.Forward, "knee");
        }
        (Vector3, string) Hinge(int a, int b, int c, Vector3 usual, string what)
        {
            if (a < 0 || b < 0 || c < 0) return (usual, "");
            var u = Vector3.Normalize(P(b) - P(a));
            var s = Vector3.Normalize(P(c) - P(b));
            var flat = s - u * Vector3.Dot(s, u);
            var bend = MathF.Acos(Math.Clamp(Vector3.Dot(u, s), -1, 1)) * HandMath.Degrees;
            var plain = Vector3.Normalize(usual - u * Vector3.Dot(usual, u));
            if (bend > 10 && flat.LengthSquared() > 1e-8f && Vector3.Dot(Vector3.Normalize(flat), plain) > 0.3f)
                return (Vector3.Normalize(flat), $"the {what}'s own bend at rest ({bend:0} degrees)");
            return (plain, $"the body's {(usual == rig.Forward ? "front" : "back")} (the {what} rests {bend:0} degrees bent)");
        }
        rig.Hands = HandRig.Find(bones);
        foreach (var h in rig.Hands.Hands) (h.Side == "left" ? rig.Left : rig.Right).Fingers = h;
        return rig;
    }

    public static Quaternion Turn(in Matrix4x4 m)
    {
        Matrix4x4.Decompose(m, out _, out var q, out _);
        return Quaternion.Normalize(q);
    }

    // A rest-pose world direction carried by bone b to the frame `turns` (each bone's world rotation).
    public Vector3 Carry(Quaternion[] turns, int b, Vector3 rest) =>
        Vector3.Normalize(Vector3.Transform(Vector3.Transform(rest, Quaternion.Conjugate(RestTurn[b])), turns[b]));
}
