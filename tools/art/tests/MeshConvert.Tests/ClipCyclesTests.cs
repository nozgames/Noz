using System.Numerics;
using MeshConvert.Rig;
using Xunit;

namespace MeshConvert.Tests;

// A clip's loop flag (Rig/Cycles.cs): the guard's cycles measure as cycles and its one-shots
// (a blow back to guard, a fall) as one-shots; a clip written with no flag given keeps the
// flag of the file it replaces, else gets loop=#true when it is a closed cycle. A variant's (a
// kit's) own clips (MeshClip): a layer (over=) resolves by name to the parent clip's keys.
public class ClipCyclesTests
{
    private static string Guard => TestProject.Character("guard");
    private static string Anim(string clip) => TestProject.Clip("guard", clip);

    [Fact]
    public void CyclesAndOneShotsAreToldApart()
    {
        var bones = RigMath.ReadBones(Guard);
        foreach (var clip in (string[])["idle", "walk", "run"])
            Assert.True(ClipCycles.Measure(bones, RigMath.ReadAnim(Anim(clip))).Cyclic, clip);
        foreach (var clip in (string[])["strike", "fall"])
        {
            var measure = ClipCycles.Measure(bones, RigMath.ReadAnim(Anim(clip)));
            Assert.False(measure.Cyclic, $"{clip}: {measure.Why}");
        }
    }

    // The seam at a gait's slowest moment (a strafe with its feet side by side, a turn on the spot):
    // slower than half a step there, but going on the way it came, where a one-shot turns back.
    [Theory]
    [InlineData("round", true)]
    [InlineData("there_and_back", false)]
    [InlineData("cut", false)]
    public void ACycleGoesOnThroughItsSlowSeamAndAOneShotTurnsBack(string way, bool cyclic)
    {
        const int end = 24;
        var text = new System.Text.StringBuilder($"version 1\nanim fps=24 end={end}\nbone Root {{\n");
        for (var f = 0; f <= end; f++)
        {
            var u = f / (float)end;
            var turn = way switch
            {
                "round" => 360 * (u - 0.09f * MathF.Sin(u * MathF.Tau)),                    // on the spot, slow at the seam
                "there_and_back" => 60 * MathF.Pow(MathF.Sin(u * MathF.PI), 2),
                _ => 60 * MathF.Sin(u * MathF.PI),                                          // fast at the seam, and back
            };
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"    r {f} 0 {turn} 0\n");
        }
        var path = TestPaths.Scratch(way + ".anim");
        File.WriteAllText(path, text.Append("}\n").ToString());
        var measure = ClipCycles.Measure(RigMath.ReadBones(TestProject.Character("wolf")), RigMath.ReadAnim(path));
        Assert.True(measure.Cyclic == cyclic, $"{way}: {measure.Why}");
    }

    // The every-frame samples of a clip on disk (what a converter hands WriteClip).
    private static BasisSample[][] Samples(List<RigBone> bones, RigMath.AnimFile anim)
    {
        var empty = new BoneKeys();
        var samples = new BasisSample[bones.Count][];
        for (var j = 0; j < bones.Count; j++)
        {
            var keys = anim.Bones.GetValueOrDefault(bones[j].Name) ?? empty;
            samples[j] = new BasisSample[anim.End + 1];
            for (var f = 0; f <= anim.End; f++)
            {
                Matrix4x4.Decompose(RigMath.BasisFromKeys(keys, f), out var scale, out var rotation, out var translation);
                samples[j][f] = new BasisSample(translation, rotation, scale.X);
            }
        }
        return samples;
    }

    private static string Header(string path) => File.ReadAllLines(path)[1];

    [Fact]
    public void AWrittenClipKeepsTheReplacedFlagElseMeasures()
    {
        var bones = RigMath.ReadBones(Guard);
        var idle = RigMath.ReadAnim(Anim("idle"));
        var fall = RigMath.ReadAnim(Anim("fall"));
        var path = TestPaths.Scratch("idle.anim");

        // New, a closed cycle: loop=#true, and the report says it was measured.
        var written = RigMath.WriteClip(path, "idle", bones, Samples(bones, idle), idle.Fps, idle.RootSpeed, null);
        Assert.True(written.Loop);
        Assert.StartsWith("measured: loops", written.LoopWhy);
        Assert.EndsWith(" loop=#true", Header(path));

        // Over a file that says loop=#false (a person's choice): kept.
        File.WriteAllText(path, File.ReadAllText(path).Replace("loop=#true", "loop=#false"));
        written = RigMath.WriteClip(path, "idle", bones, Samples(bones, idle), idle.Fps, idle.RootSpeed, null);
        Assert.False(written.Loop);
        Assert.Equal("kept from the file it replaces", written.LoopWhy);
        Assert.EndsWith(" loop=#false", Header(path));

        // Given (--loop): as given.
        written = RigMath.WriteClip(path, "idle", bones, Samples(bones, idle), idle.Fps, idle.RootSpeed, true);
        Assert.Equal("given", written.LoopWhy);
        Assert.EndsWith(" loop=#true", Header(path));

        // A one-shot, new: no flag.
        var once = TestPaths.Scratch("fall.anim");
        written = RigMath.WriteClip(once, "fall", bones, Samples(bones, fall), fall.Fps, fall.RootSpeed, null);
        Assert.Null(written.Loop);
        Assert.StartsWith("measured: left out", written.LoopWhy);
        Assert.DoesNotContain("loop=", Header(once));
    }

    [Fact]
    public void AVariantsOwnClipsResolveByName()
    {
        var mesh = TestPaths.Scratch("guard.mesh");
        var root = Path.GetDirectoryName(mesh)!;
        File.Copy(Guard, mesh);
        Directory.CreateDirectory(Path.Combine(root, "guard"));
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(Anim("idle"))!, "*.anim"))
            File.Copy(file, Path.Combine(root, "guard", Path.GetFileName(file)));
        Directory.CreateDirectory(Path.Combine(root, "variant"));
        const string layer = "version 1\nanim fps=24\nedits {\n    bone mixamorig:LeftArm {\n        r 4 0 0 10\n    }\n}\n";
        File.WriteAllText(Path.Combine(root, "variant", "idle.anim"), layer);
        File.WriteAllText(Path.Combine(root, "variant", "cast.anim"), File.ReadAllText(Anim("walk")).Replace(" loop=#true", ""));
        var variant = Path.Combine(root, "variant.mesh");
        File.WriteAllText(variant, "version 1\nparent \"guard.mesh\"\npalette palette\nclips {\n    clip idle \"variant/idle.anim\" over=idle\n    clip cast \"variant/cast.anim\"\n}\nitems {\n}\n");

        var clips = MeshClip.Of(variant);
        var guard = MeshClip.Of(mesh);
        Assert.Equal([.. guard.Select(c => c.Name), "cast"], clips.Select(c => c.Name));
        var idle = clips.Find(c => c.Name == "idle")!;
        Assert.True(idle.Own);
        Assert.Equal("idle", idle.Over);
        Assert.Equal(Path.Combine(root, "guard", "idle.anim"), idle.Path);
        Assert.Equal(Path.Combine(root, "variant", "idle.anim"), idle.Layer);
        // By name: the layer poses as the clip under it, a clip of its own is its file.
        Assert.Equal(Path.Combine(root, "guard", "idle.anim"), MeshConvert.AutoRig.ClipPlayback.Resolve(variant, "idle"));
        Assert.Equal(Path.Combine(root, "variant", "cast.anim"), MeshConvert.AutoRig.ClipPlayback.Resolve(variant, "cast"));
    }
}
