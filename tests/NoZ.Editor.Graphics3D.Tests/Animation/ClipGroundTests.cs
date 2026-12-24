//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip's ground speed measured from its planted feet (ClipGround; the mesh editor's Ground
//  row, MeshEditor.Ground.cs), and root_speed set by a header rewrite that leaves every other
//  byte alone (AnimFile.WithRootSpeed). NOZ_CLIPGROUND=1 prints every project clip's
//  measurement against its root_speed.
//

using System.Globalization;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class ClipGroundTests(ITestOutputHelper output)
{
    private const string Clip = "version 1\nanim fps=24 end=12 root_speed=0.5 loop=#true\nbone a {\n    r 0 0 0 0\n}\n";

    [Fact]
    public void WithRootSpeedKeepsEveryOtherByte()
    {
        Assert.Equal(Clip.Replace("root_speed=0.5", "root_speed=1.604"), AnimFile.WithRootSpeed(Clip, 1.604f));
        var none = Clip.Replace(" root_speed=0.5", "");
        Assert.Equal(none.Replace("loop=#true\n", "loop=#true root_speed=2\n"), AnimFile.WithRootSpeed(none, 2f));
        Assert.Equal(none, AnimFile.WithRootSpeed(Clip, 0f));
        var crlf = Clip.Replace("\n", "\r\n");
        Assert.Equal(crlf.Replace("root_speed=0.5", "root_speed=1.25"), AnimFile.WithRootSpeed(crlf, 1.25f));
    }

    [Fact]
    public void DirectionIsReadWrittenAndSetInPlace()
    {
        Assert.Null(AnimFile.Parse(Clip, "a.anim").Direction);
        var back = AnimFile.WithDirection(Clip, AnimDirection.Back);
        Assert.Equal(Clip.Replace("loop=#true\n", "loop=#true direction=back\n"), back);
        Assert.Equal(AnimDirection.Back, AnimFile.Parse(back, "a.anim").Direction);
        Assert.Equal(back.Replace("direction=back", "direction=left"), AnimFile.WithDirection(back, AnimDirection.Left));
        Assert.Equal(Clip, AnimFile.WithDirection(back, null));
        Assert.Equal(AnimDirection.Right, AnimFile.Parse(AnimFile.Parse(Clip.Replace("loop=#true", "loop=#true direction=right"), "a.anim").Write(), "a.anim").Direction);
        Assert.Throws<KdlException>(() => AnimFile.Parse(Clip.Replace("loop=#true", "loop=#true direction=up"), "a.anim"));
    }

    [Fact]
    public void TheOldGroundSpeedIsGone()
    {
        var anim = AnimFile.Parse(Clip.Replace("loop=#true", "loop=#true move_z=1.5"), "a.anim");
        Assert.Contains(anim.Diagnostics, d => d.Message.Contains("move_z"));
    }

    [Fact]
    public void TheFeetGiveTheSpeedAndTheWay()
    {
        var figure = Measure(EngineFolder.Figure);
        AssertMeasured(figure, "walk", 1.14f, "forward");
        AssertMeasured(figure, "run", 4.17f, "forward");
        // This one drifts back a little as it goes left: read along left, the drift said.
        AssertMeasured(figure, "strafe_left", 1.89f, "left");
        Assert.InRange(figure["strafe_left"].Drift, 15f, 19f);
        AssertMeasured(figure, "strafe_right", 2.92f, "right");
        AssertMeasured(figure, "run_back", 2.65f, "back");
        Assert.False(figure["idle"].Valid);
    }

    [Fact]
    public void EveryProjectClip()
    {
        if (Environment.GetEnvironmentVariable("NOZ_CLIPGROUND") != "1") return;
        var text = new StringBuilder();
        foreach (var path in Directory.GetFiles(EngineFolder.Game is { } game ? Path.Combine(game, "assets", "character") : Path.GetDirectoryName(EngineFolder.Figure)!, "*.mesh").Order())
        {
            Dictionary<string, (ClipGroundMeasure Measure, float RootSpeed)> clips;
            try { clips = MeasureWithRootSpeed(path); }
            catch (Exception e) { text.AppendLine($"{Path.GetFileName(path)}: {e.Message}"); continue; }
            foreach (var (name, (m, root)) in clips)
                if (root != 0f || m.Valid)
                    text.AppendLine(string.Create(CultureInfo.InvariantCulture,
                        $"{Path.GetFileNameWithoutExtension(path),-24} {name,-16} root_speed {root,7:0.###}  feet {(m.Valid ? $"{m.Speed:0.####} {m.DirectionName} drift {m.Drift:0.0}" : "not measured"),-20} steps {m.Steps}"));
        }
        output.WriteLine(text.ToString());
    }

    private static void AssertMeasured(Dictionary<string, ClipGroundMeasure> clips, string name, float speed, string way)
    {
        var m = clips[name];
        Assert.True(m.Valid, $"{name}: not measured ({m.Steps} steps)");
        Assert.True(MathF.Abs(m.Speed - speed) <= 0.04f * speed, $"{name}: {m.Speed} m/s, expected about {speed}");
        Assert.Equal(way, m.DirectionName);
    }

    private static Dictionary<string, ClipGroundMeasure> Measure(string mesh) =>
        MeasureWithRootSpeed(mesh).ToDictionary(e => e.Key, e => e.Value.Measure);

    private static Dictionary<string, (ClipGroundMeasure Measure, float RootSpeed)> MeasureWithRootSpeed(string file)
    {
        var mesh = MeshFile.LoadResolved(file);
        var rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 30);
        var result = new Dictionary<string, (ClipGroundMeasure, float)>();
        foreach (var clip in pose.Clips)
            result[clip.Name] = (ClipGround.Measure(clip.Rig, pose.SamplerOf(clip), pose.EditsOf(clip), clip.EndFrame, clip.Fps, pose.Loops(clip), ClipGround.AxisOf(clip.Anim.Direction)), clip.Anim.RootSpeed);
        return result;
    }
}
