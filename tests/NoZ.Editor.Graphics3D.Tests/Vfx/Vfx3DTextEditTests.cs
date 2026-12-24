//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor's text layer: every change rewrites only the lines it is about. Comments, blank
//  lines, order, line endings and lines the editor does not understand stay as they were.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DTextEditTests
{
    // Every effect in assets/vfx (the samples, the game's, the ones made by hand in the editor).
    public static TheoryData<string> Samples => new(Vfx3DRuntimeTests.AllEffects());

    private static List<Vfx3DDiagnostic> Errors(string text)
    {
        var errors = new List<Vfx3DDiagnostic>();
        Vfx3DSource.Parse(text, errors);
        return errors;
    }

    private static void Valid(string text) => Assert.True(Errors(text).Count == 0, string.Join("\n", Errors(text)) + "\n" + text);

    private static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    // The lines of `after` not in `before` and those of `before` not in `after`, in order.
    private static (List<string> Added, List<string> Removed) Diff(string before, string after)
    {
        var a = Lines(before);
        var b = Lines(after);
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var added = new List<string>();
        var removed = new List<string>();
        int x = 0, y = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y]) { x++; y++; }
            else if (y >= b.Length || x < a.Length && lcs[x + 1, y] >= lcs[x, y + 1]) removed.Add(a[x++]);
            else added.Add(b[y++]);
        }
        return (added, removed);
    }

    private static void Comments(string before, string after)
    {
        foreach (var line in Lines(before))
        {
            var at = line.IndexOf("//", StringComparison.Ordinal);
            if (at >= 0) Assert.Contains(line[at..], after);
        }
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void SettingEverySettingToItselfChangesNothing(string name)
    {
        var text = Vfx3DRuntimeTests.Sample(name);
        var source = Vfx3DSource.Parse(text);
        foreach (var emitter in source.Emitters)
            foreach (var (term, value) in emitter.Settings)
            {
                var after = Vfx3DTextEdit.SetSetting(text, emitter.Name, term.Place, term.Word, value);
                if (text == after) continue;
                var (added, removed) = Diff(text, after);
                Assert.Fail($"{name}.vfx3d, emitter \"{emitter.Name}\": {term.Word} is written another way than the editor writes it. To do: write the line in the file " +
                    $"as the editor does (1 for 1.0, 0.1 for 0.10).\n-{string.Join("\n-", removed)}\n+{string.Join("\n+", added)}");
            }
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void EveryEditKeepsTheFileValidAndItsComments(string name)
    {
        var text = Vfx3DRuntimeTests.Sample(name);
        var source = Vfx3DSource.Parse(text);
        foreach (var emitter in source.Emitters)
        {
            // Every setting of every module the emitter writes, set to something else, then
            // back: back to the same bytes when it was said, its line gone when it was not.
            foreach (var module in emitter.Modules.Select(m => m.Word).Prepend(Vfx3DVocabulary.Emitter))
                foreach (var term in Vfx3DVocabulary.Of(module))
                {
                    var (value, said) = Vfx3DFields.Get(emitter, term);
                    var other = Other(term, value);
                    if (other == null) continue;
                    var changed = Vfx3DTextEdit.SetSetting(text, emitter.Name, term.Place, term.Word, other);
                    Valid(changed);
                    Comments(text, changed);
                    var (added, removed) = Diff(text, changed);
                    Assert.True(removed.Count <= 1 && added.Count <= 4, $"{name}.vfx3d, emitter \"{emitter.Name}\": setting {term.Word} in {term.Place} rewrote {removed.Count} line(s) as {added.Count}, " +
                        $"at most 1 as 4. To do: its {term.Place} block is on one line that an edit no longer fits; write it over several in the file, a setting a line " +
                        $"(as rifle_muzzle.vfx3d's renderer).\n-{string.Join("\n-", removed)}\n+{string.Join("\n+", added)}");
                    var back = said
                        ? Vfx3DTextEdit.SetSetting(changed, emitter.Name, term.Place, term.Word, value)
                        : Vfx3DTextEdit.RemoveSetting(changed, emitter.Name, term.Place, term.Word);
                    if (said || removed.Count == 0) Assert.Equal(text, back);
                }
        }
    }

    // A value that says something else, of the same form where it can.
    private static Vfx3DValue? Other(Vfx3DTerm term, Vfx3DValue v)
    {
        var o = Vfx3DFields.Clone(v);
        switch (v.Kind)
        {
            case Vfx3DValueKind.Number: o.A = o.B = term.Kind == Vfx3DKind.Int ? Math.Clamp(v.A + 1, term.Min, term.Max) : Math.Clamp(v.A + 0.25f, term.Min, term.Max); break;
            case Vfx3DValueKind.Range: o.B = v.B + 1; break;
            case Vfx3DValueKind.Bool: o.Bool = !v.Bool; break;
            case Vfx3DValueKind.Word:
                if (term.Options.Length < 2) return null;
                o.Index = (v.Index + 1) % term.Options.Length;
                o.Text = term.Options[o.Index];
                break;
            case Vfx3DValueKind.Numbers: o.Numbers = v.Numbers.Select(n => n + 1).ToArray(); break;
            case Vfx3DValueKind.Text: o.Text = "other"; break;
            case Vfx3DValueKind.Color: o.ColorA = o.ColorB = new Vector4(0.5f, 0.25f, 1, 1); break;
            case Vfx3DValueKind.TwoColors: o.ColorB = new Vector4(0.5f, 0.25f, 1, 1); break;
            case Vfx3DValueKind.Curve: o.CurveA!.Keys[0] = o.CurveA.Keys[0] with { Value = o.CurveA.Keys[0].Value + 0.5f }; break;
            case Vfx3DValueKind.Gradient: o.GradientA!.ColorKeys[0] = (o.GradientA.ColorKeys[0].Time, new Vector4(0.5f, 0.25f, 1, 1)); break;
            default: return null;
        }
        return o;
    }

    [Fact]
    public void AKeyThatOverflowsAOneLineGradientLaysTheWholeGradientOut()
    {
        // The alpha block goes on lines only with the gradient around it, never inside its line.
        var text = """
            emitter "a" {
                colorOverLifetime {
                    color gradient { key 0 "#FFFFFF"; key 1 "#FF3010"; alpha { key 0 1; key 1 0 } }
                }
            }

            """.ReplaceLineEndings("\n");
        var after = Vfx3DTextEdit.SetSettingText(text, "a", "colorOverLifetime", "color",
            """gradient { key 0 "#FFFFFF"; key 1 "#FF3010"; alpha { key 0 1; key 0.8 0.9; key 1 0 } }""");
        Valid(after);
        Assert.Equal("""
            emitter "a" {
                colorOverLifetime {
                    color gradient {
                        key 0 "#FFFFFF"
                        key 1 "#FF3010"
                        alpha { key 0 1; key 0.8 0.9; key 1 0 }
                    }
                }
            }

            """.ReplaceLineEndings("\n"), after);
    }

    [Fact]
    public void ANumberChangesOnlyItsLine()
    {
        var text = Vfx3DRuntimeTests.Fixture("sparks");
        var after = Vfx3DTextEdit.SetSetting(text, "sparks", "", "startSize", new Vfx3DValue { Kind = Vfx3DValueKind.Range, A = 0.05f, B = 0.1f });
        var (added, removed) = Diff(text, after);
        Assert.Equal(["    startSize 0.04 .. 0.07"], removed);
        Assert.Equal(["    startSize 0.05 .. 0.1"], added);
        Assert.Contains("\r\n", after);
        Assert.DoesNotContain("\r\r", after);
        Assert.Equal(Lines(text).Length, Lines(after).Length);
    }

    [Fact]
    public void ACommentOnTheLineStays()
    {
        var text = Vfx3DRuntimeTests.Fixture("sparks");
        var after = Vfx3DTextEdit.SetSetting(text, "sparks", "", "simulationSpace", new Vfx3DValue { Kind = Vfx3DValueKind.Word, Text = "local", Index = 0 });
        Assert.Contains("    simulationSpace local               // sparks stay where they flew", after);
    }

    [Fact]
    public void ANewLineGoesInUnitysOrderIndentedLikeItsNeighbours()
    {
        var text = Vfx3DRuntimeTests.Fixture("sparks");
        var after = Vfx3DTextEdit.SetSetting(text, "sparks", "", "startDelay", Vfx3DValue.Constant(0.2f));
        var lines = Lines(after);
        var at = Array.IndexOf(lines, "    startDelay 0.2");
        Assert.True(at > 0, after);
        Assert.StartsWith("    simulationSpace", lines[at + 1]);       // after looping, before simulationSpace (Unity's order)
        Assert.Equal("    looping #false", lines[at - 1]);
        Assert.Equal(Lines(text).Length + 1, lines.Length);
        Valid(after);
    }

    [Fact]
    public void AOneLineBlockTakesANewSettingInline()
    {
        var text = Vfx3DRuntimeTests.Sample("ember_aura");
        var after = Vfx3DTextEdit.SetSetting(text, "motes", Vfx3DVocabulary.Shape, "arc", Vfx3DValue.Constant(180));
        Assert.Contains("    shape { shapeType circle; radius 0.7; radiusThickness 0; arc 180 }", after);
        var removed = Vfx3DTextEdit.RemoveSetting(after, "motes", Vfx3DVocabulary.Shape, "arc");
        Assert.Equal(text, removed);
        var first = Vfx3DTextEdit.RemoveSetting(text, "motes", Vfx3DVocabulary.Shape, "shapeType");
        Assert.Contains("    shape { radius 0.7; radiusThickness 0 }", first);
    }

    [Fact]
    public void AKeyMovedChangesItsNumbersOnly()
    {
        var text = Vfx3DRuntimeTests.Sample("ember_aura");
        var source = Vfx3DSource.Parse(text);
        var size = Vfx3DFields.Clone(source.Emitters[0].Get(Vfx3DVocabulary.SizeLife, "size")!);
        Vfx3DFields.MoveKey(size.CurveA!, 1, 0.6f, 0.9f);
        var after = Vfx3DTextEdit.SetSetting(text, "embers", Vfx3DVocabulary.SizeLife, "size", size);
        Assert.Contains("        size curve { key 0 1; key 0.6 0.9; key 1 0 }", after);
        Assert.Single(Diff(text, after).Removed);
    }

    [Fact]
    public void CommentsInsideACurveStay()
    {
        var text = Vfx3DRuntimeTests.Sample("smoke_puff");
        var source = Vfx3DSource.Parse(text);
        var size = Vfx3DFields.Clone(source.Emitters[0].Get(Vfx3DVocabulary.SizeLife, "size")!);
        Vfx3DFields.MoveKey(size.CurveA!, 0, 0, 0.5f);
        var after = Vfx3DTextEdit.SetSetting(text, "puff", Vfx3DVocabulary.SizeLife, "size", size);
        // The key moved keeps its written tangent, its neighbour is untouched, the comment stays.
        Assert.Contains("            key 0 0.5 outTangent=3     // swells fast, then slowly\r\n            key 1 1.7 inTangent=0.4\r\n        }", after);
        Assert.Single(Diff(text, after).Removed);
        Valid(after);
        Comments(text, after);
    }

    [Fact]
    public void KeysAddedAndRemovedAreLines()
    {
        var text = Vfx3DRuntimeTests.Sample("smoke_puff");
        var size = Vfx3DFields.Clone(Vfx3DSource.Parse(text).Emitters[0].Get(Vfx3DVocabulary.SizeLife, "size")!);
        var index = Vfx3DFields.AddKey(size.CurveA!, 0.5f);
        Assert.Equal(1, index);
        var added = Vfx3DTextEdit.SetSetting(text, "puff", Vfx3DVocabulary.SizeLife, "size", size);
        Valid(added);
        Assert.Contains("// swells fast, then slowly", added);
        var lines = Lines(added);
        var at = Array.FindIndex(lines, l => l.TrimStart().StartsWith("key 0.5 "));
        Assert.True(at > 0, added);
        Assert.StartsWith("            key", lines[at]);
        Assert.True(Vfx3DFields.RemoveKey(size.CurveA!, 1));
        var again = Vfx3DSource.Parse(Vfx3DTextEdit.SetSetting(added, "puff", Vfx3DVocabulary.SizeLife, "size", size));
        Assert.Equal(2, again.Emitters[0].Get(Vfx3DVocabulary.SizeLife, "size")!.CurveA!.Keys.Count);
    }

    [Fact]
    public void AConstantMadeACurveAndBack()
    {
        var text = Vfx3DRuntimeTests.Fixture("sparks");
        var curve = Vfx3DFields.ToCurveMode(Vfx3DValue.Constant(1.2f), Vfx3DCurveMode.Curve);
        var after = Vfx3DTextEdit.SetSetting(text, "sparks", "", "gravityModifier", curve);
        Valid(after);
        var said = Vfx3DSource.Parse(after).Emitters[0].Get("", "gravityModifier")!;
        Assert.Equal(Vfx3DValueKind.Curve, said.Kind);
        Assert.Equal(1.2f, said.CurveA!.Evaluate(0.5f), 4);
        var back = Vfx3DTextEdit.SetSetting(after, "sparks", "", "gravityModifier", Vfx3DValue.Constant(1.2f));
        Assert.Equal(text, back);
    }

    [Fact]
    public void ModulesAddedRemovedAndTurnedOff()
    {
        var text = Vfx3DRuntimeTests.Fixture("sparks");
        var added = Vfx3DTextEdit.AddModule(text, "sparks", Vfx3DVocabulary.Noise);
        Valid(added);
        var lines = Lines(added);
        var at = Array.IndexOf(lines, "    noise { }");
        Assert.True(at > 0, added);
        Assert.Equal("    renderer {", lines[at + 1]);          // Unity's order: Noise before the Renderer
        var set = Vfx3DTextEdit.SetSetting(added, "sparks", Vfx3DVocabulary.Noise, "strength", Vfx3DValue.Constant(2));
        Assert.Contains("    noise {\r\n        strength 2\r\n    }\r\n", set);
        Assert.Equal(text, Vfx3DTextEdit.RemoveModule(set, "sparks", Vfx3DVocabulary.Noise));

        var off = Vfx3DTextEdit.SetModuleEnabled(text, "sparks", Vfx3DVocabulary.Shape, false);
        Assert.Contains("    shape {\r\n        enabled #false\r\n        shapeType cone", off);
        Assert.False(Vfx3DSource.Parse(off).Emitters[0].Uses(Vfx3DVocabulary.Module(Vfx3DVocabulary.Shape)!));
        Assert.Equal(text, Vfx3DTextEdit.SetModuleEnabled(off, "sparks", Vfx3DVocabulary.Shape, true));

        // A module set where it was not written is written.
        var written = Vfx3DTextEdit.SetSetting(text, "flash", Vfx3DVocabulary.Noise, "frequency", Vfx3DValue.Constant(2));
        Valid(written);
        Assert.Contains("    noise {\r\n        frequency 2\r\n    }", written);
        // The flash's `shape { enabled #false }` turned on: the empty block goes.
        var on = Vfx3DTextEdit.SetModuleEnabled(text, "flash", Vfx3DVocabulary.Shape, true);
        Assert.DoesNotContain("enabled #false", on);
        Assert.Single(Diff(text, on).Removed);
        Assert.Empty(Diff(text, on).Added);
    }

    [Fact]
    public void EmittersAddedRenamedDuplicatedAndRemoved()
    {
        var text = Vfx3DRuntimeTests.Sample("ribbon_trail");
        var added = Vfx3DTextEdit.AddEmitter(text, "dust");
        Valid(added);
        Assert.EndsWith("}\r\n\r\nemitter \"dust\" {\r\n}\r\n", added);
        Assert.Equal(text, Vfx3DTextEdit.RemoveEmitter(added, "dust"));

        var renamed = Vfx3DTextEdit.RenameEmitter(text, "motes", "sparkles");
        Assert.Single(Diff(text, renamed).Removed);
        Assert.Contains("emitter \"sparkles\" {", renamed);

        var copy = Vfx3DTextEdit.DuplicateEmitter(text, "swirl", "swirl_2");
        Valid(copy);
        var source = Vfx3DSource.Parse(copy);
        Assert.Equal(["swirl", "swirl_2", "motes"], source.Emitters.Select(e => e.Name));
        Assert.Equal(source.Emitters[0].Settings.Count, source.Emitters[1].Settings.Count);
        Comments(text, copy);

        // Removing an emitter takes its comment with it and leaves one blank line.
        var removed = Vfx3DTextEdit.RemoveEmitter(text, "motes");
        Valid(removed);
        Assert.DoesNotContain("The same idea per particle", removed);
        Assert.EndsWith("    }\r\n}\r\n", removed);
        Assert.Contains("// Ribbon trail", removed);
    }

    [Fact]
    public void RenamingAnEmitterRenamesItsSubEmitterLines()
    {
        const string text = "emitter \"a\" {\n    subEmitters {\n        death \"b\" { inherit color }   // puffs\n    }\n}\n\nemitter \"b\" {\n}\n";
        var renamed = Vfx3DTextEdit.RenameEmitter(text, "b", "smoke");
        Assert.Equal(text.Replace("\"b\"", "\"smoke\""), renamed);
        var removed = Vfx3DTextEdit.RemoveEmitter(text, "b");
        Valid(removed);
        Assert.DoesNotContain("death", removed);
        Assert.DoesNotContain("\n\n\n", removed);
    }

    [Fact]
    public void BurstsAndSubEmitterLines()
    {
        var text = Vfx3DRuntimeTests.Fixture("sparks");
        var added = Vfx3DTextEdit.AddBurst(text, "sparks");
        var lines = Lines(added);
        Assert.Equal("        burst { time 0; count 30 }", lines[Array.IndexOf(lines, "        burst { time 0.06; count 6 .. 10 }") + 1]);
        var set = Vfx3DTextEdit.SetBurstField(added, "sparks", 2, "cycles", "infinite");
        Assert.Contains("        burst { time 0; count 30; cycles infinite }", set);
        var interval = Vfx3DTextEdit.SetBurstField(set, "sparks", 2, "interval", "0.5");
        Assert.Contains("        burst { time 0; count 30; cycles infinite; interval 0.5 }", interval);
        var time = Vfx3DTextEdit.SetBurstField(interval, "sparks", 0, "time", "0.1");
        Assert.Contains("        burst { time 0.1; count 28 .. 40 }", time);
        Assert.Equal(text, Vfx3DTextEdit.RemoveBurst(Vfx3DTextEdit.SetBurstField(time, "sparks", 0, "time", "0"), "sparks", 2));

        var sub = Vfx3DTextEdit.AddSubEmitter(text, "sparks", "death", "flash");
        Valid(sub);
        Assert.Contains("    subEmitters {\r\n        death \"flash\"\r\n    }", sub);
        var inherit = Vfx3DTextEdit.SetSubEmitterField(sub, "sparks", 0, "inherit", "color size");
        Assert.Contains("        death \"flash\" { inherit color size }", inherit);
        var birth = Vfx3DTextEdit.SetSubEmitter(inherit, "sparks", 0, "birth", "flash");
        Assert.Contains("        birth \"flash\" { inherit color size }", birth);
        Assert.Equal(sub, Vfx3DTextEdit.SetSubEmitterField(Vfx3DTextEdit.SetSubEmitter(birth, "sparks", 0, "death", "flash"), "sparks", 0, "inherit", null));
        Assert.Equal(text, Vfx3DTextEdit.RemoveModule(Vfx3DTextEdit.RemoveSubEmitter(sub, "sparks", 0), "sparks", Vfx3DVocabulary.SubEmitters));
    }

    [Fact]
    public void LinesTheEditorDoesNotKnowStay()
    {
        const string text = "version 1\n// top\nemitter \"a\" {\n    duration 2\n    startSped 4     // typo\n    noise {\n        quality high\n    }\n}\n";
        Assert.NotEmpty(Errors(text));
        var after = Vfx3DTextEdit.SetSetting(text, "a", "", "duration", Vfx3DValue.Constant(3));
        Assert.Equal(text.Replace("duration 2", "duration 3"), after);
        after = Vfx3DTextEdit.SetSetting(after, "a", Vfx3DVocabulary.Noise, "strength", Vfx3DValue.Constant(2));
        Assert.Contains("    startSped 4     // typo\n", after);
        Assert.Contains("        quality high\n", after);
        Assert.Contains("        strength 2\n", after);
        Assert.DoesNotContain("\r", after);
    }

    [Fact]
    public void PreviewRadiusIsATopLine()
    {
        var text = Vfx3DRuntimeTests.Fixture("sparks");
        Assert.Equal(text.Replace("previewRadius 1.5", "previewRadius 3"), Vfx3DTextEdit.SetTop(text, "previewRadius", "3"));
        var gone = Vfx3DTextEdit.SetTop(text, "previewRadius", null);
        Assert.DoesNotContain("previewRadius", gone);
        Assert.Equal(text, Vfx3DTextEdit.SetTop(gone, "previewRadius", "1.5"));
    }

    [Fact]
    public void ALongOneLineBlockIsLaidOutOnLines()
    {
        const string text = "emitter \"a\" {\n    shape { shapeType cone; angle 30; radius 0.5; arc 180; radiusThickness 0.5; randomizeDirection 0.25 }\n}\n";
        var after = Vfx3DTextEdit.SetSetting(text, "a", Vfx3DVocabulary.Shape, "spherizeDirection", Vfx3DValue.Constant(0.5f));
        Valid(after);
        Assert.Contains("    shape {\n        shapeType cone\n        angle 30\n", after);
        Assert.Contains("        spherizeDirection 0.5\n    }\n", after);
    }

    [Fact]
    public void ANewGradientIsWrittenWhole()
    {
        var text = "emitter \"a\" {\n    colorOverLifetime { }\n}\n";
        var g = Vfx3DFields.ToColorMode(new Vfx3DValue { Kind = Vfx3DValueKind.Color, ColorA = Vector4.One }, Vfx3DColorMode.Gradient);
        Vfx3DFields.AddAlphaKey(g.GradientA!, 0.5f);
        g.GradientA!.AlphaKeys[^1] = (1f, 0f);
        var after = Vfx3DTextEdit.SetSetting(text, "a", Vfx3DVocabulary.ColorLife, "color", g);
        Valid(after);
        var color = Vfx3DSource.Parse(after).Emitters[0].Get(Vfx3DVocabulary.ColorLife, "color")!;
        Assert.Equal(Vfx3DValueKind.Gradient, color.Kind);
        Assert.Equal(0f, color.GradientA!.Evaluate(1).W);
        Assert.Equal(1f, color.GradientA!.Evaluate(0.5f).W);
    }
}
