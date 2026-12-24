using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using Xunit;

namespace MeshConvert.Tests;

// The fixers (Score/ClipFix.cs, Score/RigFix.cs, Program.Gate.cs) on the generated biped:
// untwist shares a hand's 80 degree roll over the arm without moving a bone and leaves every
// other line of the file as it was; smooth takes the jerk out of a spine moved back and forth;
// plant pins feet skated by hips turned on the spot; `clip fix` keeps what scores better and puts
// back what doesn't; `gate` puts back a weight change that pulls the legs to the head.
public class ClipFixTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    private static (Rigged Rig, ClipPlayback Play, string Anim) Open(string mesh, string clip)
    {
        var rig = Rigged.Load(mesh);
        var (anim, play) = ClipFix.Open(rig, clip);
        return (rig, play, anim);
    }

    private static Dictionary<string, string> Blocks(string text)
    {
        var blocks = new Dictionary<string, string>();
        foreach (var (name, start, end) in RigMath.TopLevelSpans(text.Replace("\r\n", "\n")))
            blocks[name == "bone" ? text.Replace("\r\n", "\n")[start..end].Split('\n')[0] : name] = text.Replace("\r\n", "\n")[start..end];
        return blocks;
    }

    [Fact]
    public void UntwistSharesAHandsRollOverTheArmWithoutMovingABone()
    {
        var mesh = figure.With("fix_untwist", new() { ["wring"] = new() { ["RightHand"] = [(0, 0, 0, 0), (10, 0, 80, 0)] } });
        var (rig, play, anim) = Open(mesh, "wring");
        var before = File.ReadAllText(anim);
        var locals = ClipFix.Locals(rig, play);
        var chain = ClipFix.Chain(rig, "arm_r");
        Assert.Equal(["RightArm", "RightForeArm", "RightHand"], chain.Select(j => rig.Short[j]));
        var changed = ClipFix.Untwist(rig, locals, chain, 0, play.Frames - 1, 2);
        File.WriteAllText(anim, ClipFix.Write(before, rig, play, locals, changed));
        var after = ClipPlayback.Load(rig, new ClipFile(anim));

        // Every bone where it was, facing as it was.
        for (var f = 0; f < play.Frames; f++)
            for (var j = 0; j < rig.Bones.Count; j++)
            {
                var tail = new Vector3(0, rig.Bones[j].Length, 0);
                Assert.True((after.World[f][j].Translation - play.World[f][j].Translation).Length() < 5e-4f, $"{rig.Short[j]} frame {f}");
                Assert.True((Vector3.Transform(tail, after.World[f][j]) - Vector3.Transform(tail, play.World[f][j])).Length() < 5e-4f, $"{rig.Short[j]} tail frame {f}");
            }
        // The roll shared by Share: the hand half what the forearm and the upper arm take.
        var last = ClipFix.Locals(rig, after)[^1];
        var rolls = chain.Select(j => ClipFix.Roll(rig, last[j], j)).ToArray();
        Assert.True(MathF.Abs(rolls[2]) < 25 && MathF.Abs(rolls[1]) > 25, string.Join(", ", rolls));
        Assert.True(MathF.Abs(rolls.Sum() - 80) < 8, string.Join(", ", rolls));
        // Only the arm's bones' blocks changed; the rest of the file byte for byte.
        var a = Blocks(before);
        var b = Blocks(File.ReadAllText(anim));
        var differ = b.Keys.Union(a.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)).ToList();
        Assert.All(differ, k => Assert.Matches("RightArm|RightForeArm|RightHand", k));
    }

    [Fact]
    public void SmoothTakesTheJerkOutOfASpineMovedBackAndForth()
    {
        var keys = Enumerable.Range(0, 13).Select(f => (f, 0f, 0f, f % 4 == 2 ? 0.06f : 0f)).ToArray();
        var mesh = figure.With("fix_smooth", new() { ["jerk"] = new() { ["Hips"] = [(0, 0, 0, 0)] } }, end: 12, moves: new() { ["jerk"] = new() { ["Spine"] = keys } });
        var (rig, play, anim) = Open(mesh, "jerk");
        var spine = rig.Need("Spine");
        float Jerk(ClipPlayback p) => Enumerable.Range(1, p.Frames - 2).Max(f => (p.World[f - 1][spine].Translation + p.World[f + 1][spine].Translation - 2 * p.World[f][spine].Translation).Length());
        var locals = ClipFix.Locals(rig, play);
        ClipFix.Smooth(rig, locals, [spine], 0, play.Frames - 1, 4);
        File.WriteAllText(anim, ClipFix.Write(File.ReadAllText(anim), rig, play, locals, [spine]));
        var after = ClipPlayback.Load(rig, new ClipFile(anim));
        Assert.True(Jerk(after) < 0.5f * Jerk(play), $"{Jerk(after)} against {Jerk(play)}");
        Assert.True((after.World[0][spine].Translation - play.World[0][spine].Translation).Length() < 5e-4f);
    }

    [Fact]
    public void PlantPinsFeetSkatedByHipsTurnedOnTheSpot()
    {
        var mesh = figure.With("fix_plant", new() { ["turn"] = new() { ["Hips"] = [(0, 0, 0, 0), (10, 0, 20, 0)] } });
        var (rig, play, anim) = Open(mesh, "turn");
        var before = FootScan.Contacts(rig, "turn", play, 1);
        Assert.All(before, c => Assert.True(c.SlideCm > 5, $"{c.Side} {c.SlideCm}"));
        var locals = ClipFix.Locals(rig, play);
        var notes = new List<string>();
        var changed = ClipFix.Plant(rig, "turn", play, locals, 1, "both", false, notes);
        Assert.Equal(6, changed.Count);
        File.WriteAllText(anim, ClipFix.Write(File.ReadAllText(anim), rig, play, locals, changed));
        var after = FootScan.Contacts(rig, "turn", ClipPlayback.Load(rig, new ClipFile(anim)), 1);
        Assert.Equal(2, after.Count);
        Assert.All(after, c => Assert.True(c.SlideCm < 1, $"{c.Side} {c.SlideCm} ({string.Join("; ", notes)})"));
    }

    [Fact]
    public void ClipFixKeepsWhatScoresBetterAndPutsBackWhatDoesnt()
    {
        var mesh = figure.With("fix_command", new() { ["turn"] = new() { ["Hips"] = [(0, 0, 0, 0), (10, 0, 20, 0)] } });
        var anim = Path.Combine(Path.GetDirectoryName(mesh)!, "fix_command", "turn.anim");
        var original = File.ReadAllBytes(anim);
        // smooth on a steady turn: no flicker scores better, so nothing is kept.
        Assert.Equal(3, Program.Run(["clip", "fix", mesh, "turn", "smooth", "--bones", "Hips", "--bare", "1"]));
        Assert.Equal(original, File.ReadAllBytes(anim));
        Assert.Equal(0, Program.Run(["clip", "fix", mesh, "turn", "plant", "--dry", "1", "--bare", "1"]));
        Assert.Equal(original, File.ReadAllBytes(anim));
        Assert.Equal(0, Program.Run(["clip", "fix", mesh, "turn", "plant", "--bare", "1"]));
        Assert.NotEqual(original, File.ReadAllBytes(anim));
    }

    [Fact]
    public void GatePutsBackAWeightChangeThatPullsTheLegsToTheHead()
    {
        var mesh = figure.With("fix_gate", new() { ["bend"] = new() { ["Spine"] = [(0, 0, 0, 0), (10, 40, 0, 0)] } });
        var original = File.ReadAllBytes(mesh);
        var code = Program.Run(["gate", mesh, "--bare", "1", "--", "weights", mesh, "assign", "Head", "1", "--where", "below Hips"]);
        Assert.Equal(3, code);
        Assert.Equal(original, File.ReadAllBytes(mesh));
    }
}
