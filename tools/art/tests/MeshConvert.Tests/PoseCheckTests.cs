//
//  `pose check` (Joints/): each rule tells a pose made wrong for it, as broken where one sees that, the poses a body does every
//  day pass (stand, crouch, run, a full swing, a throw) on every humanoid, the readings go the way
//  the anatomy names them (a supinated forearm has its palm up), and it finds what is wrong today.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using MeshConvert.Joints;
using Xunit;

namespace MeshConvert.Tests;

public class PoseCheckTests
{
    private static string Mesh(string name) => TestProject.Character(name);
    private static readonly Lazy<Rigged> Guard = new(() => Rigged.Load(Mesh("guard")));
    private static readonly Lazy<BodyRig> GuardBody = new(() => BodyRig.Find(Guard.Value.Bones));

    private static List<HandRow> Check(BodyRig rig, params Matrix4x4[][] frames) =>
        PoseScan.Clip(rig, new HandClip { Name = "test", Fps = 30, World = frames });

    private static void Fails(List<HandRow> rows, string rule, string side = "")
    {
        var hit = rows.Where(r => r.Rule == rule && r.Status == "FAIL" && (side == "" || r.Hand == side)).ToList();
        Assert.True(hit.Count > 0, $"no FAIL on {rule} {side}:\n{PoseScan.Table(rows, 30)}");
    }

    private static void IsALook(List<HandRow> rows, string rule, string side)
    {
        Assert.True(rows.Any(r => r.Rule == rule && r.Status == "LOOK" && r.Hand == side), $"no LOOK on {rule} {side}:\n{PoseScan.Table(rows, 30)}");
        Assert.DoesNotContain(rows, r => r.Rule == rule && r.Status == "FAIL");
    }

    private static Vector3 Dir(Matrix4x4[] w, int a, int b) => Vector3.Normalize(w[b].Translation - w[a].Translation);

    // The guard standing, changed by `change`, then checked.
    private static List<HandRow> Made(Action<BodyRig, Matrix4x4[]> change)
    {
        var rig = GuardBody.Value;
        var w = PoseKit.Make(rig, "stand");
        change(rig, w);
        return Check(rig, w);
    }

    [Theory]
    [InlineData("guard")]
    [InlineData("giant")]
    [InlineData("captain")]
    public void EverydayPosesPass(string mesh)
    {
        var body = Rigged.Load(Mesh(mesh));
        var rig = BodyRig.Find(body.Bones);
        Assert.Equal("", rig.Why);
        foreach (var pose in PoseKit.Names)
        {
            var rows = Check(rig, PoseKit.Make(rig, pose));
            Assert.True(rows.All(r => r.Status == "PASS"), $"{mesh} {pose}:\n{PoseScan.Table(rows, 20)}");
        }
    }

    [Fact]
    public void TheRestPassesAndTheHingesBendTheUsualWay()
    {
        var rig = GuardBody.Value;
        Assert.Empty(Check(rig, PoseKit.Rest(rig)));
        foreach (var limb in rig.Limbs)
        {
            Assert.True(Vector3.Dot(limb.ElbowFront, rig.Forward) > 0.5f, limb.ElbowFrom);
            Assert.True(Vector3.Dot(limb.KneeBack, rig.Forward) < -0.5f, limb.KneeFrom);
        }
    }

    // The neck and the spine.
    [Theory]
    [InlineData("neck.forward", 1, -95f)]
    [InlineData("neck.back", 1, 110f)]
    [InlineData("neck.side", 2, 80f)]
    [InlineData("neck.turn", 0, 120f)]
    [InlineData("spine.forward", 1, -120f)]
    [InlineData("spine.back", 1, 65f)]
    [InlineData("spine.side", 2, 75f)]
    [InlineData("spine.turn", 0, 90f)]
    public void ATrunkTurnedTooFarFails(string rule, int axis, float degrees) =>
        Fails(Made((rig, w) =>
        {
            var about = axis switch { 0 => rig.Up, 1 => rig.RightAxis, _ => rig.Forward };
            PoseKit.Turn(rig, w, rule.StartsWith("neck", StringComparison.Ordinal) ? rig.Neck : rig.Chest, about, degrees);
        }), rule);

    [Fact]
    public void HeadAndChestTurnedPastWhatBothShareFails() =>
        Fails(Made((rig, w) => { PoseKit.Turn(rig, w, rig.Chest, rig.Up, 55); PoseKit.Turn(rig, w, rig.Neck, rig.Up, 85); }), "turn.total");

    // The shoulder girdle and the shoulder.
    [Theory]
    [InlineData("collar.up", 85f, "LOOK")]
    [InlineData("collar.down", -70f, "FAIL")]
    [InlineData("collar.fold", 118f, "FAIL")]
    public void ACollarShruggedOrPulledDownIsTold(string rule, float degrees, string status) =>
        Assert.Contains(Made((rig, w) =>
        {
            var l = rig.Right;
            PoseKit.Turn(rig, w, l.Collar, Vector3.Cross(Dir(w, l.Collar, l.Upper), rig.Up), degrees);
        }), r => r.Rule == rule && r.Hand == "right" && r.Status == status);

    [Theory]
    [InlineData("collar.forward", 95f, "FAIL")]
    [InlineData("collar.back", -85f, "LOOK")]
    [InlineData("collar.fold", -118f, "FAIL")]
    public void ACollarRolledIsTold(string rule, float degrees, string status) =>
        Assert.Contains(Made((rig, w) => PoseKit.Turn(rig, w, rig.Right.Collar, rig.Up, degrees)), r => r.Rule == rule && r.Hand == "right" && r.Status == status);

    [Fact]
    public void AnArmBehindTheBodyIsALook() =>
        IsALook(Made((rig, w) => PoseKit.Arm(rig, w, rig.Right, PoseKit.Way(rig, rig.Right, -80, 0), PoseKit.Way(rig, rig.Right, -70, 0))), "shoulder.back", "right");

    [Fact]
    public void AnArmAcrossTheBodyFails() =>
        Fails(Made((rig, w) => PoseKit.Arm(rig, w, rig.Right, PoseKit.Way(rig, rig.Right, 80, -85), PoseKit.Way(rig, rig.Right, 80, -70))), "shoulder.across", "right");

    [Fact]
    public void AnArmOverheadWithoutItsCollarIsALook() =>
        IsALook(Made((rig, w) => PoseKit.Arm(rig, w, rig.Right, PoseKit.Way(rig, rig.Right, 175, 0), PoseKit.Way(rig, rig.Right, 170, 0))), "shoulder.overhead", "right");

    [Theory]
    [InlineData("shoulder.inward", -1f)]
    [InlineData("shoulder.outward", 1f)]
    public void AnUpperArmRolledTooFarIsALook(string rule, float way) =>
        IsALook(Made((rig, w) =>
        {
            var l = rig.Right;
            var outside = rig.RightAxis * l.Out;
            // Hanging, the elbow at 90, the forearm turned 135 degrees from ahead.
            var lower = Vector3.Normalize(rig.Forward * MathF.Cos(135 / HandMath.Degrees) + outside * way * MathF.Sin(135 / HandMath.Degrees));
            PoseKit.Arm(rig, w, l, -rig.Up, lower);
        }), rule, "right");

    // The elbow.
    [Fact]
    public void AnElbowBentPastItsStopFails() =>
        Fails(Made((rig, w) => PoseKit.Arm(rig, w, rig.Left, -rig.Up, PoseKit.Way(rig, rig.Left, 176, 0))), "elbow.bend", "left");

    // Folded back under a hanging arm no turn of the upper arm explains it; a few degrees past straight nobody sees.
    [Fact]
    public void AnElbowFoldedBackwardFailsAndAnOverstretchedOneIsALook()
    {
        List<HandRow> Bent(float back) => Made((rig, w) => PoseKit.Aim(rig, w, rig.Left.Fore, rig.Left.Hand, PoseKit.Way(rig, rig.Left, -back, 0)));
        Fails(Bent(70), "elbow.back", "left");
        IsALook(Bent(27), "elbow.back", "left");
    }

    // The right arm raised ahead and out, the forearm as given; `wrong`: the elbow went there, not the upper arm's turn.
    // Then the arm's turn about itself shared: the upper arm keeps so much of it, no joint and no hand moves.
    private static List<HandRow> Raised(float outward, Vector3 lower, bool wrong, float kept) => Made((rig, w) =>
    {
        var l = rig.Right;
        Vector3 To(Vector3 v) => Vector3.Normalize(rig.RightAxis * l.Out * v.X + rig.Up * v.Y + rig.Forward * v.Z);
        var upper = To(new(outward, -0.3f, 0.8f));
        PoseKit.Arm(rig, w, l, upper, wrong ? To(new(0f, 0.8f, 0.5f)) : To(lower));
        PoseKit.Aim(rig, w, l.Fore, l.Hand, To(lower));
        var u0 = Vector3.Normalize(rig.Bones[l.Fore].Model.Translation - rig.Bones[l.Upper].Model.Translation);
        var turn = BodyRig.Turn(w[l.Upper]) * Quaternion.Conjugate(rig.RestTurn[l.Upper]);
        var twist = MeshConvert.Body.BodyMath.TwistAbout(Quaternion.Conjugate(HandMath.Between(u0, upper)) * turn, u0);
        PoseKit.Turn(rig, w, l.Upper, upper, -(1f - kept) * twist);
        PoseKit.Turn(rig, w, l.Fore, upper, (1f - kept) * twist);
        Assert.True(Vector3.Dot(Dir(w, l.Fore, l.Hand), To(lower)) > 0.9999f);
    });

    // A forearm that hangs under an elbow held out ahead is how an arm holds a thing at the hip.
    [Theory]
    [InlineData(1f)]
    [InlineData(0.78f)]
    public void AForearmThatHangsUnderARaisedElbowIsNotBentBackward(float kept) =>
        Assert.DoesNotContain(Raised(0.53f, new(0.4f, -0.84f, 0.38f), false, kept), r => r.Rule == "elbow.back");

    [Theory]
    [InlineData(1f)]
    [InlineData(0.78f)]
    public void ARaisedArmsElbowBentBackwardFailsHoweverItsTurnIsShared(float kept)
    {
        Fails(Raised(0.53f, new(0.4f, -0.84f, 0.38f), true, kept), "elbow.back", "right");
        // Straight ahead nothing lets the forearm hang back, whichever way the upper arm is turned.
        Fails(Raised(0f, new(0f, -1f, -0.1f), false, kept), "elbow.back", "right");
        Fails(Raised(0f, new(0f, -1f, -0.1f), true, kept), "elbow.back", "right");
    }

    [Fact]
    public void AForearmOffTheUpperArmsPlaneIsALook()
    {
        var rows = Made((rig, w) =>
        {
            var l = rig.Left;
            PoseKit.Aim(rig, w, l.Fore, l.Hand, PoseKit.Way(rig, l, 0, 90));    // bent sideways, the upper arm not turned
        });
        Assert.Contains(rows, r => r.Rule == "elbow.side" && r.Status == "LOOK");
        Assert.DoesNotContain(rows, r => r.Rule == "elbow.side" && r.Status == "FAIL");
    }

    [Fact]
    public void AnElbowLockedStraightAndHeldIsALook()
    {
        var rig = GuardBody.Value;
        var w = PoseKit.Make(rig, "stand");
        PoseKit.Arm(rig, w, rig.Right, -rig.Up, -rig.Up);
        var rows = Check(rig, [.. Enumerable.Repeat(w, 15)]);
        Assert.Contains(rows, r => r.Rule == "elbow.straight" && r.Status == "LOOK" && r.Hand == "right");
        Assert.DoesNotContain(Check(rig, w), r => r.Rule == "elbow.straight");     // passing through straight is no fault
    }

    // The forearm and the wrist: the guard's right arm hanging, the elbow at 90, the forearm ahead.
    private static List<HandRow> Hand(Func<BodyRig, Matrix4x4[], Hand, (Vector3 Axis, float Degrees)[]> turns, out Vector3 palm)
    {
        var rig = GuardBody.Value;
        var w = PoseKit.Make(rig, "stand");
        var l = rig.Right;
        PoseKit.Arm(rig, w, l, -rig.Up, rig.Forward);
        var hand = l.Fingers!;
        foreach (var (axis, degrees) in turns(rig, w, hand)) PoseKit.Turn(rig, w, hand.Bone, axis, degrees);
        palm = HandRig.Out(w[hand.Bone], hand.Volar);
        return Check(rig, w);
    }

    private static Vector3 A(Matrix4x4[] w, Hand h) => HandRig.Out(w[h.Bone], h.Along);
    private static Vector3 V(Matrix4x4[] w, Hand h) => HandRig.Out(w[h.Bone], h.Volar);
    private static Vector3 Rd(Matrix4x4[] w, Hand h) => HandRig.Out(w[h.Bone], h.Radial);

    [Fact]
    public void AForearmTurnedPalmUpTooFarIsALookAndItsPalmIsUp()
    {
        // The forearm turned by the hand about the forearm's line, both ways: the one read as palm up
        // (supination) has its palm facing up.
        foreach (var way in new[] { 1f, -1f })
        {
            var rows = Hand((rig, w, h) => [(Dir(w, rig.Right.Fore, h.Bone), way * 90)], out var palm);
            var up = Vector3.Dot(palm, GuardBody.Value.Up);
            var turn = rows.FirstOrDefault(r => r.Rule is "forearm.up" or "forearm.down");
            if (up > 0.7f) Assert.True(turn == null || turn.Rule == "forearm.up", $"palm up read as {turn?.Rule}: {turn?.Text}");
            if (up < -0.7f) Assert.True(turn == null || turn.Rule == "forearm.down", $"palm down read as {turn?.Rule}: {turn?.Text}");
        }
        foreach (var way in new[] { 1f, -1f })
        {
            var rows = Hand((rig, w, h) => [(Dir(w, rig.Right.Fore, h.Bone), way * 175)], out _);
            Assert.Contains(rows, r => r.Rule is "forearm.up" or "forearm.down" && r.Status == "LOOK");
        }
    }

    [Theory]
    [InlineData("wrist.bend", 100f, 0f)]
    [InlineData("wrist.back", -95f, 0f)]
    [InlineData("wrist.thumb", 0f, 60f)]
    [InlineData("wrist.little", 0f, -80f)]
    [InlineData("wrist.both", 80f, 60f)]
    public void AWristBentTooFarOneWayIsALook(string rule, float flex, float dev) =>
        IsALook(Hand((rig, w, h) =>
        {
            var a = A(w, h);
            // Toward the palm: the knuckles turned toward the palm's side; toward the thumb likewise.
            return [(Vector3.Cross(a, V(w, h)), flex), (Vector3.Cross(a, Rd(w, h)), dev)];
        }, out _), rule, "right");

    [Fact]
    public void AWristBentAndRolledAtOnceIsALook() =>
        IsALook(Hand((rig, w, h) => [(Vector3.Cross(A(w, h), V(w, h)), 70), (A(w, h), 140)], out _), "wrist.wring", "right");

    // Folded past its limit it is told as that, however far: never as a bend the other way round.
    [Theory]
    [InlineData(-130f, "back")]
    [InlineData(-160f, "back")]
    [InlineData(135f, "toward the palm")]
    public void AHandFoldedOnItsForearmFailsAndSaysWhichWay(float flex, string way)
    {
        var row = Hand((rig, w, h) => [(Vector3.Cross(A(w, h), V(w, h)), flex)], out _).Single(r => r.Rule == "wrist.fold" && r.Hand == "right");
        Assert.Equal("FAIL", row.Status);
        Assert.Equal(MathF.Abs(flex), row.Value, 2f);
        Assert.EndsWith(way, row.Text);
    }

    // The leg.
    private static List<HandRow> Leg(Action<BodyRig, Matrix4x4[], Limb> change) => Made((rig, w) => change(rig, w, rig.Left));

    [Fact]
    public void AThighRaisedPastItsStopFails() =>
        Fails(Leg((rig, w, l) => PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 183, 0), PoseKit.LegWay(rig, l, 60, 0))), "hip.forward", "left");

    [Fact]
    public void AThighBehindTheBodyFails() =>
        Fails(Leg((rig, w, l) => PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, -65, 0), PoseKit.LegWay(rig, l, -75, 0))), "hip.back", "left");

    [Theory]
    [InlineData("hip.out", 89f)]
    [InlineData("hip.in", -70f)]
    public void AThighOutOrInTooFarFails(string rule, float outward) =>
        Fails(Leg((rig, w, l) => PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 0, outward), PoseKit.LegWay(rig, l, 0, outward))), rule, "left");

    [Theory]
    [InlineData(80f)]
    [InlineData(-80f)]
    public void AThighRolledTooFarIsALook(float degrees)
    {
        var rows = Leg((rig, w, l) =>
        {
            PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 0, 0), PoseKit.LegWay(rig, l, -90, 0));
            PoseKit.Turn(rig, w, l.Thigh, Dir(w, l.Thigh, l.Shin), degrees);
        });
        Assert.Contains(rows, r => r.Rule is "hip.inward" or "hip.outward" && r.Status == "LOOK");
    }

    [Fact]
    public void AStraightLegRaisedHighFails() =>
        Fails(Leg((rig, w, l) => PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 140, 0), PoseKit.LegWay(rig, l, 140, 0))), "hip.legraise", "left");

    [Fact]
    public void AKneeBentPastItsStopFails() =>
        Fails(Leg((rig, w, l) => PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 100, 0), PoseKit.LegWay(rig, l, 100 - 176, 0))), "knee.bend", "left");

    [Fact]
    public void AKneeBentBackwardFails() =>
        Fails(Leg((rig, w, l) => PoseKit.Aim(rig, w, l.Shin, l.Foot, PoseKit.LegWay(rig, l, 25, 0))), "knee.back", "left");

    [Fact]
    public void AKneeBentFarTheWrongWayIsToldAsThat()
    {
        var row = Leg((rig, w, l) => PoseKit.Aim(rig, w, l.Shin, l.Foot, PoseKit.LegWay(rig, l, 70, 0))).Single(r => r.Rule == "knee.back");
        Assert.Equal("FAIL", row.Status);
        Assert.Contains("the wrong way", row.Text);
    }

    // Folded to the side by where thigh and shin lie it is broken; the thigh rolled under a sound knee is a roll.
    [Fact]
    public void AKneeFoldedSidewaysFailsAndARolledThighDoesNot()
    {
        Fails(Leg((rig, w, l) => PoseKit.Aim(rig, w, l.Shin, l.Foot, PoseKit.LegWay(rig, l, 0, 50))), "knee.in", "left");
        var rolled = Leg((rig, w, l) =>
        {
            PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 40, 0), PoseKit.LegWay(rig, l, -40, 0));
            var shin = Dir(w, l.Shin, l.Foot);
            PoseKit.Turn(rig, w, l.Thigh, Dir(w, l.Thigh, l.Shin), 60);
            PoseKit.Aim(rig, w, l.Shin, l.Foot, shin);
        });
        IsALook(rolled, "knee.side", "left");
        Assert.DoesNotContain(rolled, r => r.Status == "FAIL");
    }

    // The same turn of the head, shared by neck and head, and all of it in one of them.
    [Fact]
    public void OneJointThatTakesTheWholeTurnFails()
    {
        List<HandRow> Turned(float neck, float head) => Made((rig, w) => { PoseKit.Turn(rig, w, rig.Neck, rig.Up, neck); PoseKit.Turn(rig, w, rig.Head, rig.Up, head); });
        Fails(Turned(0, 105), "neck.link");
        Assert.DoesNotContain(Turned(52, 53), r => r.Rule == "neck.link");
    }

    // A clip made for an upright body tips a hunched one's hip bone and lets the spine bring it back.
    [Fact]
    public void ATippedHipBoneUnderAnUprightTrunkIsNoThighRaisedTooFar()
    {
        var rows = Leg((rig, w, l) =>
        {
            PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 110, 0), PoseKit.LegWay(rig, l, 0, 0));
            var (thigh, shin) = (Dir(w, l.Thigh, l.Shin), Dir(w, l.Shin, l.Foot));
            PoseKit.Turn(rig, w, rig.Pelvis, rig.RightAxis, 80);
            PoseKit.Turn(rig, w, rig.SpineChain[1], rig.RightAxis, -80);
            PoseKit.Leg(rig, w, l, thigh, shin);
        });
        Assert.DoesNotContain(rows, r => r.Rule == "hip.forward" && r.Status == "FAIL");
    }

    [Fact]
    public void AClipsOwnLimitStandsInsteadOfTheTables()
    {
        var rig = GuardBody.Value;
        var w = PoseKit.Make(rig, "stand");
        PoseKit.Turn(rig, w, rig.Neck, rig.RightAxis, 110);
        var clip = new HandClip { Name = "test", Fps = 30, World = [w] };
        Fails(PoseScan.Clip(rig, clip), "neck.back");
        Assert.DoesNotContain(PoseScan.Clip(rig, clip, own: new Dictionary<string, float> { ["neck.back"] = 120 }), r => r.Rule == "neck.back");
        Fails(PoseScan.Clip(rig, clip, own: new Dictionary<string, float> { ["neck.back"] = 40 }), "neck.back");
    }

    [Fact]
    public void AFootTurnedAgainstItsKneeIsALook() =>
        IsALook(Leg((rig, w, l) =>
        {
            PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 60, 0), PoseKit.LegWay(rig, l, -30, 0));
            PoseKit.FootFlat(rig, w, l);
            PoseKit.Turn(rig, w, l.Foot, Dir(w, l.Shin, l.Foot), 90);
        }), "knee.foot", "left");

    [Theory]
    [InlineData("ankle.up", 105f, 0f)]
    [InlineData("ankle.down", -120f, 0f)]
    public void AnAnkleBentTooFarFails(string rule, float pitch, float roll) =>
        Fails(Leg((rig, w, l) => PoseKit.Turn(rig, w, l.Foot, rig.RightAxis, pitch + roll)), rule, "left");

    [Fact]
    public void ASoleRolledTooFarFails()
    {
        foreach (var way in new[] { 1f, -1f })
        {
            var rows = Leg((rig, w, l) => PoseKit.Turn(rig, w, l.Foot, Dir(w, l.Foot, l.Toe), way * 80));
            Assert.Contains(rows, r => r.Rule is "ankle.in" or "ankle.out" && r.Status == "FAIL");
        }
    }

    [Theory]
    [InlineData("toes.up", 125f)]
    [InlineData("toes.down", -85f)]
    public void ToesBentTooFarFail(string rule, float degrees) =>
        Fails(Leg((rig, w, l) => PoseKit.Turn(rig, w, l.Toe, rig.RightAxis, degrees)), rule, "left");

    [Fact]
    public void APopFails()
    {
        var rig = GuardBody.Value;
        var stand = PoseKit.Make(rig, "stand");
        var popped = (Matrix4x4[])stand.Clone();
        PoseKit.Turn(rig, popped, rig.Neck, rig.Up, 45);
        Fails(Check(rig, stand, stand, popped, stand, stand), "pop");
    }

    // A snap that holds, or a fast move that carries on, is the clip's speed: no pop.
    [Fact]
    public void AFastMoveThatHoldsIsNoPop()
    {
        var rig = GuardBody.Value;
        var stand = PoseKit.Make(rig, "stand");
        Matrix4x4[] Turned(float degrees)
        {
            var w = (Matrix4x4[])stand.Clone();
            PoseKit.Turn(rig, w, rig.Neck, rig.Up, degrees);
            return w;
        }
        Assert.DoesNotContain(Check(rig, stand, stand, Turned(45), Turned(45), Turned(45)), r => r.Rule == "pop");
        Assert.DoesNotContain(Check(rig, stand, Turned(15), Turned(30), Turned(45), Turned(45)), r => r.Rule == "pop");
    }

    // Read from the joints alone: a thigh raised far up the front reads as raised, never as behind.
    [Fact]
    public void AThighUpTheFrontReadsRaisedNotBehind()
    {
        var rows = Leg((rig, w, l) => PoseKit.Leg(rig, w, l, PoseKit.LegWay(rig, l, 185, 0), PoseKit.LegWay(rig, l, 60, 0)));
        Assert.DoesNotContain(rows, r => r.Rule == "hip.back");
        Assert.Contains(rows, r => r.Rule == "hip.forward" && r.Status != "PASS");
    }

    // A one-handed blow whose hand holds; turned over on its forearm, either way, it is told.
    [Theory]
    [InlineData(150)]
    [InlineData(-120)]
    public void ASwingWithTheHandTurnedOverIsTold(float degrees)
    {
        var body = Rigged.Load(Mesh("guard"));
        var rig = BodyRig.Find(body.Bones);
        var swing = PoseCheck.Clips(body, "strike")[0];
        static bool TurnedOver(HandRow r) => r.Hand == "right" && r.Finger is ("forearm" or "wrist") && r.Rule is ("forearm.up" or "forearm.down" or "wrist.wring") && r.Status == "LOOK";
        Assert.DoesNotContain(PoseScan.Clip(rig, swing), TurnedOver);
        var arm = rig.Right;
        foreach (var w in swing.World)
            PoseKit.Turn(rig, w, arm.Hand, w[arm.Hand].Translation - w[arm.Fore].Translation, degrees);
        Assert.Contains(PoseScan.Clip(rig, swing), TurnedOver);
    }

    [Fact]
    public void ABodyWithoutAPersonsBonesSaysSo()
    {
        var rig = BodyRig.Find(Rigged.Load(Mesh("wolf")).Bones);
        Assert.NotEqual("", rig.Why);
    }
}
