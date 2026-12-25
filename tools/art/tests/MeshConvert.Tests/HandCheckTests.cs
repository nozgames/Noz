//
//  `hand check` (Hands/): each rule fails on a pose made wrong for it and passes the hands a person
//  makes (flat, fist, point, pinch, a rifle's grip); the angles come from the joints alone, so the
//  same bones in another skin read the same.
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using Xunit;

namespace MeshConvert.Tests;

public class HandCheckTests
{
    private static string Guard => TestProject.Character("guard");
    private static string Giant => TestProject.Character("giant");

    private static readonly Lazy<Rigged> GuardRig = new(() => Rigged.Load(Guard));
    private static readonly Lazy<Rigged> GiantRig = new(() => Rigged.Load(Giant));

    private static (HandRig Rig, Matrix4x4[] World) Shape(Rigged body, string shape)
    {
        var clip = HandCheck.Pose(body, shape);
        return (HandRig.Find(body.Bones), clip.World[0]);
    }

    private static List<HandRow> Check(HandRig rig, params Matrix4x4[][] frames) =>
        HandScan.Clip(rig, new HandClip { Name = "test", Fps = 30, World = frames });

    private static void Fails(List<HandRow> rows, string rule, string? finger = null)
    {
        var hit = rows.Where(r => r.Rule == rule && r.Status == "FAIL" && (finger == null || r.Finger.Contains(finger))).ToList();
        Assert.True(hit.Count > 0, $"no FAIL on {rule}{(finger != null ? " for " + finger : "")}:\n{HandScan.Table(rows, 20)}");
    }

    // The rows a bent joint brings: a pose made by HandPose.Set on one joint of the right hand.
    private static List<HandRow> Bent(string shape, string finger, int joint, float flex, float side, float twist)
    {
        var (rig, world) = Shape(GuardRig.Value, shape);
        var hand = rig.Hands.First(h => h.Side == "right");
        var i = hand.Fingers.FindIndex(f => f.Name == finger);
        HandPose.Set(rig, hand, i, joint, world, flex, side, twist);
        return Check(rig, world);
    }

    [Theory]
    [InlineData("flat")]
    [InlineData("fist")]
    [InlineData("point")]
    [InlineData("pinch")]
    [InlineData("grip")]
    public void AHandAPersonMakesPasses(string shape)
    {
        var (rig, world) = Shape(GuardRig.Value, shape);
        var rows = Check(rig, world);
        Assert.True(rows.All(r => r.Status != "FAIL"), HandScan.Table(rows, 20));
    }

    [Theory]
    [InlineData("flat")]
    [InlineData("point")]
    [InlineData("pinch")]
    [InlineData("fist")]
    public void AnotherRigsHandPasses(string shape)
    {
        var (rig, world) = Shape(GiantRig.Value, shape);
        var rows = Check(rig, world);
        Assert.True(rows.All(r => r.Status != "FAIL"), HandScan.Table(rows, 20));
    }

    [Fact]
    public void TheMeasureReadsBackWhatWasSet()
    {
        var (rig, world) = Shape(GuardRig.Value, "flat");
        var hand = rig.Hands.First(h => h.Side == "right");
        var i = hand.Fingers.FindIndex(f => f.Name == "middle");
        HandPose.Set(rig, hand, i, 1, world, 40, 0, 0);
        var read = HandMeasure.Read(rig, hand, world).Joints[i][1];
        Assert.InRange(read.Flex, 38, 42);
        Assert.InRange(MathF.Abs(read.Side), 0, 2);
        Assert.InRange(MathF.Abs(read.Twist), 0, 2);
    }

    [Fact] public void AMiddleJointBentBackwardFails() => Fails(Bent("flat", "index", 1, -40, 0, 0), "middle.back", "index");
    [Fact] public void AKnuckleBentBackwardFails() => Fails(Bent("flat", "middle", 0, -60, 0, 0), "knuckle.back", "middle");
    [Fact] public void AMiddleJointBentSidewaysFails() => Fails(Bent("flat", "index", 1, 20, 30, 0), "middle.side", "index");
    [Fact] public void AnEndJointTwistedFails() => Fails(Bent("flat", "ring", 2, 10, 0, 40), "end.twist", "ring");
    [Fact] public void AKnuckleBentPastItsStopFails() => Fails(Bent("flat", "index", 0, 120, 0, 0), "knuckle.bend", "index");
    [Fact] public void AnEndJointBentAloneFails() => Fails(Bent("flat", "middle", 2, 80, 0, 0), "couple.end", "middle");
    [Fact] public void ASpreadInAFistFails() => Fails(Bent("fist", "index", 0, 75, 35, 0), "knuckle.side", "index");
    [Fact] public void AThumbPointingBackToTheWristFails() => Fails(Bent("flat", "thumb", 0, 10, 160, 0), "thumb.base.back", "thumb");

    [Fact]
    public void AStraightRingInAFistFails()
    {
        var (rig, world) = Shape(GuardRig.Value, "fist");
        var hand = rig.Hands.First(h => h.Side == "right");
        var ring = hand.Fingers.FindIndex(f => f.Name == "ring");
        for (var k = 0; k < 3; k++) HandPose.Set(rig, hand, ring, k, world, 0, 0, 0);
        Fails(Check(rig, world), "couple.ring", "ring");
    }

    [Fact]
    public void CrossedFingersFail()
    {
        var (rig, world) = Shape(GuardRig.Value, "flat");
        var hand = rig.Hands.First(h => h.Side == "right");
        HandPose.Set(rig, hand, hand.Fingers.FindIndex(f => f.Name == "middle"), 0, world, 30, 38, 0);
        HandPose.Set(rig, hand, hand.Fingers.FindIndex(f => f.Name == "index"), 0, world, 0, -38, 0);
        var rows = Check(rig, world);
        Assert.True(rows.Any(r => r.Status == "FAIL" && (r.Rule == "crossed" || r.Rule == "through") && r.Finger == "index+middle"), HandScan.Table(rows, 20));
    }

    [Fact]
    public void APopFails()
    {
        var (rig, flat) = Shape(GuardRig.Value, "flat");
        var hand = rig.Hands.First(h => h.Side == "right");
        var popped = (Matrix4x4[])flat.Clone();
        HandPose.Set(rig, hand, hand.Fingers.FindIndex(f => f.Name == "middle"), 1, popped, 70, 0, 0);
        Fails(Check(rig, flat, flat, popped, flat, flat), "pop", "middle");
    }

    // A fist made in code closes each finger in its own plane: no joint sideways, rolled or bent
    // backward. (Turned about the palm's normal the fingers swing sideways across each other: the
    // spread in a fist above.)
    [Fact]
    public void AFistMadeInCodeClosesEachFingerInItsOwnPlane()
    {
        var body = GuardRig.Value;
        var rig = HandRig.Find(body.Bones);
        var fist = Check(rig, HandCheck.Fist(body));
        var joints = fist.Where(r => r.Status == "FAIL" && (r.Rule.EndsWith(".side") || r.Rule.EndsWith(".twist") || r.Rule.EndsWith(".back"))).ToList();
        Assert.True(joints.Count == 0, HandScan.Table(fist, 20));
    }

    [Fact]
    public void ARigWithoutFingerJointsSaysSo()
    {
        var bones = GuardRig.Value.Bones.Where(b => !b.Name.Contains("Hand", StringComparison.Ordinal) || b.Name.EndsWith("Hand", StringComparison.Ordinal)).ToList();
        var rig = HandRig.Find(bones);
        Assert.DoesNotContain(rig.Hands, h => h.Fingers.Count > 0);
    }

    // The thumb as a whole (Li and Tang 2007): its knuckle bends with its base out of the palm. A
    // flat thumb bent hard at the knuckle is a zigzag; the grip and the pinch pass
    // (AHandAPersonMakesPasses).
    [Fact]
    public void AFlatThumbKinkedAtItsKnuckleFails()
    {
        var (rig, world) = Shape(GuardRig.Value, "flat");
        var hand = rig.Hands.First(h => h.Side == "right");
        var thumb = hand.Fingers.FindIndex(f => f.Thumb);
        var base0 = HandMeasure.Read(rig, hand, world).Joints[thumb][0];
        HandPose.Set(rig, hand, thumb, 0, world, -5, base0.Side, base0.Twist);
        HandPose.Set(rig, hand, thumb, 1, world, 50, 0, 0);
        Fails(Check(rig, world), "thumb.zigzag", "thumb");
    }

    // A character's body goes through the skin rows too, LOOK only: it is seen far smaller.
    [Fact]
    public void ABodysSkinRowsAreLookOnly()
    {
        var body = GuardRig.Value;
        var rig = HandRig.Find(body.Bones);
        var skin = HandSkin.Of(body);
        skin.Build(rig);
        var clip = HandCheck.Pose(body, "fist");
        clip.Skin = skin;
        var rows = skin.RestRows(rig, Guard).Concat(HandScan.Clip(rig, clip)).Where(r => r.Rule.StartsWith("skin.")).ToList();
        Assert.NotEmpty(skin.RestRows(rig, Guard));
        Assert.DoesNotContain(rows, r => r.Status == "FAIL");
    }

    // `hand fix` goes by the hands' own rows: a finger bent back is mended and only its bones change; a clip
    // with nothing to mend stays as it is, and so does a mended one of a dry run.
    [Fact]
    public void HandFixMendsAFingerAndLeavesTheRest()
    {
        var mesh = TestPaths.Scratch("hand_fix.mesh");
        File.Copy(Guard, mesh);
        var anim = Path.Combine(Path.GetDirectoryName(mesh)!, "guard", "idle.anim");
        Directory.CreateDirectory(Path.GetDirectoryName(anim)!);
        File.Copy(TestProject.Clip("guard", "idle"), anim, true);
        Assert.Equal(0, Program.Run(["hand", "fix", mesh, "idle"]));
        var sound = File.ReadAllText(anim);

        var body = Rigged.Load(mesh);
        var rig = HandRig.Find(body.Bones);
        var hand = rig.Hands.First(h => h.Side == "right");
        var index = hand.Fingers.FindIndex(f => f.Name == "index");
        var bones = hand.Fingers[index].Bones;
        var (_, play) = ClipFix.Open(body, "idle");
        var locals = ClipFix.Locals(body, play);
        foreach (var frame in locals)
        {
            var world = ClipFix.World(body, frame);
            HandPose.Set(rig, hand, index, 1, world, -60, 0, 0);
            foreach (var j in bones)
            {
                Matrix4x4.Invert(world[body.Bones[j].ParentIndex], out var inverse);
                frame[j] = world[j] * inverse;
            }
        }
        File.WriteAllText(anim, ClipFix.Write(sound, body, play, locals, bones));
        int Fails() => HandCheck.Clips(body, "idle").Sum(c => HandScan.Clip(rig, c).Count(r => r.Status == "FAIL"));
        Assert.True(Fails() > 0);
        var bent = File.ReadAllText(anim);
        Assert.Equal(0, Program.Run(["hand", "fix", mesh, "idle", "--dry", "1"]));
        Assert.Equal(bent, File.ReadAllText(anim));
        Assert.Equal(0, Program.Run(["hand", "fix", mesh, "idle"]));
        Assert.NotEqual(bent, File.ReadAllText(anim));
        Assert.Equal(0, Fails());
    }
}
