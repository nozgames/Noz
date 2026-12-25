using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using Xunit;

namespace MeshConvert.Tests;

// A clip changed in place (Score/ClipFix.cs) on the generated biped: the bones that changed get new
// keys, every other line stays; `gate` puts back a weight change that pulls the legs to the head.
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
    public void OnlyTheBonesThatChangedAreWritten()
    {
        var mesh = figure.With("fix_write", new() { ["wring"] = new() { ["RightHand"] = [(0, 0, 0, 0), (10, 0, 80, 0)], ["LeftHand"] = [(0, 0, 0, 0), (10, 30, 0, 0)] } });
        var (rig, play, anim) = Open(mesh, "wring");
        var before = File.ReadAllText(anim);
        var locals = ClipFix.Locals(rig, play);
        var arm = rig.Need("RightForeArm");
        for (var f = 0; f < locals.Length; f++) locals[f][arm] = Matrix4x4.CreateRotationX(0.03f * f) * locals[f][arm];
        File.WriteAllText(anim, ClipFix.Write(before, rig, play, locals, [arm]));
        var after = ClipPlayback.Load(rig, new ClipFile(anim));
        for (var f = 0; f < play.Frames; f++)
        {
            var want = ClipFix.World(rig, locals[f]);
            for (var j = 0; j < rig.Bones.Count; j++) Assert.True((after.World[f][j].Translation - want[j].Translation).Length() < 6e-4f, $"{rig.Short[j]} frame {f}");
        }
        var (a, b) = (Blocks(before), Blocks(File.ReadAllText(anim)));
        Assert.Contains("RightForeArm", Assert.Single(b.Keys.Union(a.Keys), k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)));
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
