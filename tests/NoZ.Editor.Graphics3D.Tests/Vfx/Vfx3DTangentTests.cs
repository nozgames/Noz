//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Curve key tangents as Unity's curve editor has them: Clamped Auto unsaid, Auto, Free (a
//  written slope), Linear and Constant sides, Broken keys; written only where they differ from
//  Clamped Auto, kept when a key is dragged, read back as written.
//

using System.Text;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DTangentTests
{
    private static Vfx3DCurve Read(string keys)
    {
        var errors = new List<Vfx3DDiagnostic>();
        var source = Vfx3DSource.Parse($"emitter \"a\" {{ sizeOverLifetime {{ size curve {{ {keys} }} }} }}", errors);
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        return source.Emitters[0].Get(Vfx3DVocabulary.SizeLife, "size")!.CurveA!;
    }

    private static string KeyLines(Vfx3DCurve c)
    {
        var sb = new StringBuilder();
        Vfx3DValues.Write(sb, new Vfx3DValue { Kind = Vfx3DValueKind.Curve, CurveA = c }, "");
        return string.Join("; ", sb.ToString().Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("key")));
    }

    [Theory]
    [InlineData("key 0 0; key 1 1")]
    [InlineData("key 0 0 tangent=2; key 1 1 tangent=0")]
    [InlineData("key 0 0 outTangent=3; key 1 1")]
    [InlineData("key 0 0; key 0.5 1 inTangent=1 outTangent=-1; key 1 0")]
    [InlineData("key 0 0; key 0.5 1 inTangent=2 outTangent=2; key 1 0")]
    [InlineData("key 0 0 outTangent=constant; key 0.5 1 inTangent=linear outTangent=0.5; key 1 0")]
    [InlineData("key 0 0; key 0.4 1 tangent=auto; key 1 0.2")]
    public void TangentsReadAndWriteBackAsWritten(string keys) => Assert.Equal(keys, KeyLines(Read(keys)));

    [Fact]
    public void WordsAreCheckedWhereTheyBelong()
    {
        var errors = new List<Vfx3DDiagnostic>();
        Vfx3DSource.Parse("emitter \"a\" { sizeOverLifetime { size curve { key 0 0 tangent=linear; key 1 1 inTangent=auto } } }", errors);
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void ConstantHoldsAndLinearPointsAtItsNeighbour()
    {
        var step = Read("key 0 0 outTangent=constant; key 1 1");
        Assert.Equal(0f, step.Evaluate(0.99f));
        Assert.Equal(1f, step.Evaluate(1f));
        var linear = Read("key 0 0; key 0.5 1 inTangent=linear outTangent=linear; key 1 0");
        Assert.Equal((2f, -2f), linear.Slopes(1));
        Assert.Equal(0.5f, linear.Evaluate(0.25f), 2);
        Vfx3DFields.MoveKey(linear, 0, 0f, 0.5f);                    // Linear follows its neighbour
        Assert.Equal(1f, linear.Slopes(1).In, 3);
    }

    [Fact]
    public void DraggingAKeyKeepsItsWrittenTangents()
    {
        var ease = Vfx3DFields.Preset("Ease Out");
        var before = ease.Evaluate(0.25f);
        Assert.True(before > 0.25f);                                // eased out: fast start
        Vfx3DFields.MoveKey(ease, 1, 1f, 1.2f);
        Assert.Equal("key 0 0 tangent=2; key 1 1.2 tangent=0", KeyLines(ease));
        Assert.True(ease.Evaluate(0.25f) > 0.3f);                   // still eased, not a line
    }

    [Fact]
    public void KeyModesWriteOnlyWhatDiffersFromClampedAuto()
    {
        var c = Read("key 0 0; key 0.5 1; key 1 0.5");
        Vfx3DFields.SetKeyMode(c, 1, Vfx3DFields.KeyMode.FreeSmooth);  // the slope it had: nothing to say
        Assert.Equal("key 0 0; key 0.5 1; key 1 0.5", KeyLines(c));
        Assert.Equal(Vfx3DFields.KeyMode.ClampedAuto, Vfx3DFields.ModeOf(c.Keys[1]));
        Vfx3DFields.SetSlope(c, 1, left: false, 0.75f);               // a handle: both sides
        Assert.Equal("key 0 0; key 0.5 1 tangent=0.75; key 1 0.5", KeyLines(c));
        Assert.Equal(Vfx3DFields.KeyMode.FreeSmooth, Vfx3DFields.ModeOf(c.Keys[1]));
        Vfx3DFields.SetKeyMode(c, 1, Vfx3DFields.KeyMode.Flat);        // a peak: flat is Clamped Auto's
        Assert.Equal("key 0 0; key 0.5 1; key 1 0.5", KeyLines(c));
        Vfx3DFields.SetKeyMode(c, 0, Vfx3DFields.KeyMode.Flat);
        Assert.Equal("key 0 0 tangent=0; key 0.5 1; key 1 0.5", KeyLines(c));
        Assert.Equal(Vfx3DFields.KeyMode.Flat, Vfx3DFields.ModeOf(c.Keys[0]));
        Vfx3DFields.SetKeyMode(c, 0, Vfx3DFields.KeyMode.ClampedAuto);
        Vfx3DFields.SetKeyMode(c, 1, Vfx3DFields.KeyMode.Auto);
        Assert.Equal("key 0 0; key 0.5 1 tangent=auto; key 1 0.5", KeyLines(c));
        Assert.Equal(0.5f, c.Slopes(1).Out, 3);                        // through the neighbours, unclamped
    }

    [Fact]
    public void BrokenKeysHaveTwoSides()
    {
        var c = Read("key 0 0; key 0.5 1; key 1 0");
        Vfx3DFields.SetKeyMode(c, 1, Vfx3DFields.KeyMode.Broken);
        Assert.Equal("key 0 0; key 0.5 1 inTangent=0 outTangent=0; key 1 0", KeyLines(c));
        Vfx3DFields.SetSlope(c, 1, left: true, 3f);                    // one side only
        Assert.Equal("key 0 0; key 0.5 1 inTangent=3 outTangent=0; key 1 0", KeyLines(c));
        Vfx3DFields.SetSideMode(c, 1, left: false, right: true, Vfx3DTangentMode.Constant);
        Assert.Equal("key 0 0; key 0.5 1 inTangent=3 outTangent=constant; key 1 0", KeyLines(c));
        Vfx3DFields.SetSideMode(c, 0, left: true, right: true, Vfx3DTangentMode.Linear);
        Assert.Equal("key 0 0 inTangent=linear outTangent=linear; key 0.5 1 inTangent=3 outTangent=constant; key 1 0", KeyLines(c));
        Vfx3DFields.SetKeyMode(c, 1, Vfx3DFields.KeyMode.Broken);       // a toggle: off is Free Smooth
        Assert.False(c.Keys[1].Broken);
    }

    [Fact]
    public void ATangentEditChangesOnlyItsLine()
    {
        const string text = "// a curve\nemitter \"a\" {\n    sizeOverLifetime {\n        size curve {\n            key 0 0   // start\n            key 1 1\n        }\n    }\n}\n";
        var source = Vfx3DSource.Parse(text);
        var value = Vfx3DFields.Clone(source.Emitters[0].Get(Vfx3DVocabulary.SizeLife, "size")!);
        Vfx3DFields.SetKeyMode(value.CurveA!, 0, Vfx3DFields.KeyMode.Flat);
        var after = Vfx3DTextEdit.SetSetting(text, "a", Vfx3DVocabulary.SizeLife, "size", value);
        Assert.Contains("key 0 0 tangent=0", after);
        Assert.StartsWith("// a curve\n", after);
        var back = Vfx3DSource.Parse(after).Emitters[0].Get(Vfx3DVocabulary.SizeLife, "size")!.CurveA!;
        Assert.Equal(Vfx3DFields.KeyMode.Flat, Vfx3DFields.ModeOf(back.Keys[0]));
    }
}
