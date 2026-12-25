using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Body;
using Xunit;

namespace MeshConvert.Tests;

// Body keys (README "Body keys"): a clip to keys and back, and `clip guide`, on the guard and the giant.
public class BodyKeysTests
{
    private static string Character(string mesh) => TestProject.Character(mesh);

    private static (BodyRig Rig, BodyClip Clip) Load(string mesh, string clip)
    {
        var (rig, _) = Program.BodyOf(Character(mesh));
        return (rig, BodyClip.Load(rig, ClipPlayback.Resolve(Character(mesh), clip)));
    }

    // Keys and back, the feet free: the most the choice of keys may lose.
    private const float LostCm = 1.5f, LostDegrees = 4f, LostFingerDegrees = 10f;

    private static BodyClip.Distance RoundTrip(BodyRig rig, BodyClip clip) =>
        BodyClip.Compare(rig, clip.World, BodyClip.Build(rig, BodyClip.ToKeys(clip), lockFeet: false).World);

    [Theory]
    [InlineData("guard", "walk")]
    [InlineData("guard", "fall")]
    [InlineData("giant", "strike")]
    public void TheRoundTripLosesLittle(string mesh, string clip)
    {
        var (rig, c) = Load(mesh, clip);
        var d = RoundTrip(rig, c);
        Assert.True(d.BodyCm <= LostCm, $"{mesh} {clip}: {d.Line()}");
        Assert.True(d.BodyDeg <= LostDegrees, $"{mesh} {clip}: {d.Line()}");
        Assert.True(d.FingerDeg <= LostFingerDegrees, $"{mesh} {clip}: {d.Line()}");
    }

    [Fact]
    public void KeysToAClipAndBackAreStable()
    {
        var (rig, walk) = Load("guard", "walk");
        var first = BodyClip.ToKeys(walk);
        var anim = TestPaths.Scratch("walk_built.anim");
        var built = BodyClip.Build(rig, first, lockFeet: false);
        BodyClip.Write(anim, rig, first, built.World);
        var again = BodyClip.Load(rig, anim);
        // The clip the keys made, keyed again: it holds itself far closer than the first trip.
        var d = RoundTrip(rig, again);
        Assert.True(d.BodyCm <= 0.8f && d.BodyDeg <= 2, d.Line());
        Assert.Equal(walk.Loop, again.Loop);
    }

    [Fact]
    public void ARigWithoutLegsIsRefusedSayingWhy()
    {
        var (rig, _) = Program.BodyOf(Character("guard"));
        var legless = rig.Bones.Where(b => !b.Name.Contains("Leg") && !b.Name.Contains("Foot") && !b.Name.Contains("Toe")).Select(Copy).ToList();
        for (var i = 0; i < legless.Count; i++) legless[i].ParentIndex = legless.FindIndex(b => b.Name == legless[i].Parent);
        var e = Assert.Throws<ArgumentException>(() => { BodyRig.Of(legless, "legless"); });
        Assert.Contains("LeftUpLeg", e.Message);
    }

    private static MeshConvert.Rig.RigBone Copy(MeshConvert.Rig.RigBone b) => new()
    {
        Name = b.Name, Parent = b.Parent, Deform = b.Deform, Head = b.Head, Rot = b.Rot, Length = b.Length, Model = b.Model, RestLocal = b.RestLocal,
    };

    [Fact]
    public void ElbowsTurnedTheWrongWayAreCaught()
    {
        var (rig, strike) = Load("guard", "strike");
        var keys = BodyClip.ToKeys(strike);
        Assert.Equal(0, BodyClip.Build(rig, keys).Limits.WrongBend);
        // Both elbows pointed the other way round their arms on every key.
        foreach (var name in new[] { "elbow_l", "elbow_r" })
        {
            var elbow = keys.Track(name)!;
            for (var i = 0; i < elbow.Values.Count; i++)
            {
                var v = elbow.Values[i];
                elbow.Values[i] = [-v[0], -v[1], -v[2], v[3], v[4]];
            }
        }
        Assert.True(BodyClip.Build(rig, keys).Limits.WrongBend > 0);
    }

    [Fact]
    public void AHandOutOfReachFails()
    {
        var (rig, walk) = Load("guard", "walk");
        var keys = BodyClip.ToKeys(walk);
        Assert.True(BodyClip.Build(rig, keys).Limits.ShortCm <= Program.BuildShortFailCm);
        var hand = keys.Track("hand_l")!;
        for (var i = 0; i < hand.Values.Count; i++) hand.Values[i][0] += 0.5f;      // half a metre out to his left
        Assert.True(BodyClip.Build(rig, keys).Limits.ShortCm > Program.BuildShortFailCm);
    }

    [Fact]
    public void ASlidingPlantedFootIsLockedToTheGround()
    {
        var (rig, walk) = Load("guard", "walk");
        var keys = BodyClip.ToKeys(walk);
        var foot = keys.Track("foot_l")!;
        Assert.NotEmpty(foot.Plants);
        // The left foot's keys inside its plants pushed up to 8 cm sideways: a foot that skates.
        for (var i = 0; i < foot.Values.Count; i++)
            foreach (var (a, b) in foot.Plants.Where(p => p.To > p.From))
                if (foot.Frames[i] >= a && foot.Frames[i] <= b) foot.Values[i][0] += 0.08f * (foot.Frames[i] - a) / (b - a);
        var free = BodyClip.Build(rig, keys, lockFeet: false);
        var locked = BodyClip.Build(rig, keys, lockFeet: true);
        Assert.True(locked.SlideCm <= Program.BuildSlideFailCm, $"locked: {locked.SlideCm:0.0} cm at {locked.SlideAt}");
        Assert.True(Slide(rig, free.World, foot.Plants) > 2 * Program.BuildSlideFailCm);
    }

    private static float Slide(BodyRig rig, List<Matrix4x4[]> world, List<(int From, int To)> plants)
    {
        var ball = rig.Legs[0].Toe;
        var worst = 0f;
        foreach (var (a, b) in plants.Where(p => p.To > p.From))
            worst = MathF.Max(worst, MathF.Abs(world[b][ball].M41 - world[a][ball].M41) * 100);
        return worst;
    }

    [Fact]
    public void MarkersComeFromTheKeys()
    {
        var (rig, strike) = Load("giant", "strike");
        var keys = BodyClip.ToKeys(strike);
        keys.Markers = [("contact", 12)];
        var anim = TestPaths.Scratch("strike.anim");
        BodyClip.Write(anim, rig, keys, BodyClip.Build(rig, keys).World);
        Assert.Contains(("contact", 12.0), ClipSource.ReadMarkers(anim));
    }

    [Fact]
    public void TheGuideCarriesTheReferencesMovementOntoAnotherBody()
    {
        // The guard's walk guiding the giant: same names, another body.
        var (giant, _) = Program.BodyOf(Character("giant"));
        var reference = BodyClip.Load(giant, TestProject.Clip("guard", "walk"));
        var made = BodyGuide.Make(giant, reference, null, new GuideOptions());
        Assert.Equal(0, made.Limits.WrongBend);
        var drop = made.Measures.Find(m => m.What.StartsWith("hip drop"));
        Assert.Equal(drop.Reference, drop.Ours);
        Assert.Contains(made.NotCarried, n => n.StartsWith("fingers"));
    }

    [Fact]
    public void AGuideDrivenPastTheLegsFails()
    {
        var (giant, _) = Program.BodyOf(Character("giant"));
        var reference = BodyClip.Load(giant, TestProject.Clip("guard", "walk"));
        var o = new GuideOptions();
        o.Gains["hips_y"] = 20;
        var made = BodyGuide.Make(giant, reference, null, o);
        Assert.True(made.Limits.ShortCm > Program.BuildShortFailCm, $"short {made.Limits.ShortCm:0.0} cm");
    }

    [Fact]
    public void TheGuideWritesTheClipItself()
    {
        var output = TestPaths.Scratch("guided.anim");
        Assert.Equal(0, Program.Main(["clip", "guide", Character("giant"), TestProject.Clip("guard", "walk"), "--out", output]));
        var (giant, _) = Program.BodyOf(Character("giant"));
        var walk = BodyClip.Load(giant, TestProject.Clip("guard", "walk"));
        var guided = BodyClip.Load(giant, output);
        Assert.Equal(walk.World.Count, guided.World.Count);
        Assert.Equal(walk.Loop, guided.Loop);
        // What was written is the movement the guide laid over him.
        var d = BodyClip.Compare(giant, BodyGuide.Make(giant, walk, null, new GuideOptions()).Clip.World, guided.World);
        Assert.True(d.BodyCm <= LostCm && d.BodyDeg <= LostDegrees && d.FingerDeg <= LostFingerDegrees, d.Line());
    }

    [Fact]
    public void KeysAndBuildSayWhatTookTheirPlace()
    {
        foreach (var gone in new[] { "keys", "build" })
        {
            var said = Assert.Throws<ArgumentException>(() => Program.ClipCommand([gone, Character("guard"), "walk"])).Message;
            Assert.Contains("words=<file>", said);
            Assert.Contains("from=rest", said);
        }
    }
}
