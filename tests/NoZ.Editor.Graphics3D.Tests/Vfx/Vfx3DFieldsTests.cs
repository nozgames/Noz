//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The inspector's value model (defaults, Unity's modes and what a value becomes in another,
//  which settings show, the curve and gradient editors' key edits) and the document: text is
//  its state, undo gives back the same bytes, save writes them as they are.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DFieldsTests
{
    private static Vfx3DEmitterSource Emitter(string body) => Vfx3DSource.Parse($"emitter \"a\" {{ {body} }}").Emitters[0];

    private static Vfx3DTerm Term(string place, string word) => Vfx3DVocabulary.Of(place).First(t => t.Word == word);

    // ---- widget ids ----

    [Fact]
    public void AFieldsIdIsItsPathNotItsPlaceInTheInspector()
    {
        var id = Vfx3DFields.FieldId("sparks", "emission", "rateOverTime");
        Assert.Equal(id, Vfx3DFields.FieldId("sparks", "emission", "rateOverTime"));
        Assert.Equal(0UL, id.Value & 0xFFFFUL);                  // the low bits: the field's parts
        Assert.NotEqual(id, Vfx3DFields.FieldId("smoke", "emission", "rateOverTime"));
        Assert.NotEqual(id, Vfx3DFields.FieldId("sparks", "shape", "rateOverTime"));
        Assert.NotEqual(Vfx3DFields.FieldId("ab", "c"), Vfx3DFields.FieldId("a", "bc"));
        Assert.NotEqual(Vfx3DFields.FieldId(null, "x"), Vfx3DFields.FieldId("", "x"));
        Assert.False(Vfx3DFields.FieldId().IsNone);
    }

    [Fact]
    public void NoTwoSettingsShareAnIdSoTypingNeverLeaksIntoAnother()
    {
        // The leak the ids drawn in order had: a module ticked on (or a burst removed) while a value
        // was being typed moved every later field up, and the text went to the field that took the
        // focused id. Ids from paths: every setting of every module of two emitters, all distinct
        // (with their parts), and a field keeps its id whatever is drawn before it.
        var places = new[] { Vfx3DVocabulary.Emitter }.Concat(Vfx3DVocabulary.Modules.Select(m => m.Word)).ToArray();
        var seen = new HashSet<ulong>();
        foreach (var emitter in new[] { "sparks", "smoke" })
            foreach (var place in places)
                foreach (var term in Vfx3DVocabulary.Of(place))
                    Assert.True(seen.Add(Vfx3DFields.FieldId(emitter, term.Place, term.Word).Value >> 16), $"{emitter} {term.Place} {term.Word}");
        for (var i = 0; i < 8; i++)
            foreach (var word in new[] { "time", "count", "cycles", "interval", "probability" })
                Assert.True(seen.Add(Vfx3DFields.FieldId("sparks", "burst", i.ToString(), word).Value >> 16));
        Assert.True(seen.Count > 200);
    }

    [Fact]
    public void ANewSubEmitterStartsAsAOneShotBurst()
    {
        var text = Vfx3DFields.AddSubEmitter("version 1\n\nemitter \"sparks\" {\n}\n", "sparks", "death", "dust");
        var source = Vfx3DSource.Parse(text);
        var sparks = source.Emitters.Single(e => e.Name == "sparks");
        Assert.Equal("dust", sparks.SubEmitters.Single().Emitter);
        var dust = source.Emitters.Single(e => e.Name == "dust");
        Assert.Single(dust.Bursts);
        Assert.Equal(5, dust.Bursts[0].CountMin);
        Assert.Contains("looping #false", text);
        Assert.Contains("rateOverTime 0", text);
    }

    [Fact]
    public void ABurstCountKeepsItsModeWhenBothEndsMeet()
    {
        // Unity's Random Between Two Constants stays a range at 3 .. 3 (the inspector shows two numbers).
        var range = Emitter("emission { burst { time 0; count 3 .. 3 } }").Bursts[0];
        Assert.True(range.CountRange);
        Assert.Equal((3, 3), (range.CountMin, range.CountMax));
        Assert.False(Emitter("emission { burst { time 0; count 3 } }").Bursts[0].CountRange);
        var text = Vfx3DTextEdit.SetBurstField("emitter \"a\" { emission { burst { time 0; count 3 } } }", "a", 0, "count", "3 .. 3");
        Assert.Equal("emitter \"a\" { emission { burst { time 0; count 3 .. 3 } } }", text);
    }

    [Fact]
    public void AModuleIsAddedAsUnityStartsIt()
    {
        var text = "emitter \"a\" {\n}\n";
        text = Vfx3DFields.AddModule(text, "a", Vfx3DVocabulary.SizeLife);
        text = Vfx3DFields.AddModule(text, "a", Vfx3DVocabulary.ColorLife);
        text = Vfx3DFields.AddModule(text, "a", Vfx3DVocabulary.Noise);
        var e = Vfx3DSource.Parse(text).Emitters[0];
        Assert.Equal(Vfx3DCurveMode.Curve, Vfx3DFields.CurveMode(e.Get(Vfx3DVocabulary.SizeLife, "size")!));
        Assert.Equal(0f, e.Get(Vfx3DVocabulary.SizeLife, "size")!.CurveA!.Evaluate(0f));
        Assert.Equal(1f, e.Get(Vfx3DVocabulary.SizeLife, "size")!.CurveA!.Evaluate(1f));
        Assert.Equal(Vfx3DColorMode.Gradient, Vfx3DFields.ColorMode(e.Get(Vfx3DVocabulary.ColorLife, "color")!));
        Assert.Contains("noise { }", text);                     // nothing Unity starts differently

        // A module written and turned off comes back as it was.
        var off = Vfx3DTextEdit.SetModuleEnabled("emitter \"a\" { sizeOverLifetime { size 2 } }", "a", Vfx3DVocabulary.SizeLife, false);
        Assert.Equal("emitter \"a\" { sizeOverLifetime { size 2 } }", Vfx3DFields.AddModule(off, "a", Vfx3DVocabulary.SizeLife));
    }

    [Fact]
    public void EveryTermHasADefaultOfItsKind()
    {
        var e = Emitter("");
        foreach (var term in Vfx3DVocabulary.Terms)
        {
            var (value, said) = Vfx3DFields.Get(e, term);
            Assert.False(said);
            var expected = term.Kind switch
            {
                Vfx3DKind.Bool => Vfx3DValueKind.Bool,
                Vfx3DKind.Enum => Vfx3DValueKind.Word,
                Vfx3DKind.Vector3 or Vfx3DKind.Vector2 or Vfx3DKind.Euler => Vfx3DValueKind.Numbers,
                Vfx3DKind.Texture or Vfx3DKind.Mesh => Vfx3DValueKind.Text,
                _ => value.Kind,
            };
            Assert.True(value.Kind == expected, $"{term.Place}.{term.Word}: {value.Kind}");
            Assert.NotEqual(Vfx3DValueKind.None, value.Kind);
        }
        Assert.Equal(5f, Vfx3DFields.Get(e, Term("", "startLifetime")).Value.A);
        Assert.Equal(1000f, Vfx3DFields.Get(e, Term("", "maxParticles")).Value.A);
        Assert.Equal(Vector4.One, Vfx3DFields.Get(e, Term("", "startColor")).Value.ColorA);
    }

    [Fact]
    public void ASaidSettingIsSaid()
    {
        var e = Emitter("startSpeed 2 .. 4");
        var (value, said) = Vfx3DFields.Get(e, Term("", "startSpeed"));
        Assert.True(said);
        Assert.Equal(Vfx3DCurveMode.TwoConstants, Vfx3DFields.CurveMode(value));
    }

    [Fact]
    public void CurveModesConvertAsUnitys()
    {
        var c = Vfx3DValue.Constant(3f);
        var curve = Vfx3DFields.ToCurveMode(c, Vfx3DCurveMode.Curve);
        Assert.Equal(3f, curve.CurveA!.Multiplier);
        Assert.Equal(3f, curve.CurveA.Evaluate(0.3f), 4);
        var two = Vfx3DFields.ToCurveMode(curve, Vfx3DCurveMode.TwoCurves);
        Assert.Equal(Vfx3DValueKind.TwoCurves, two.Kind);
        Assert.Equal(3f, two.CurveB!.Evaluate(0.7f), 4);
        Assert.NotSame(two.CurveA, two.CurveB);
        var range = Vfx3DFields.ToCurveMode(new Vfx3DValue { Kind = Vfx3DValueKind.Range, A = 1, B = 2 }, Vfx3DCurveMode.TwoCurves);
        Assert.Equal(1f, range.CurveA!.Evaluate(0.5f), 4);
        Assert.Equal(2f, range.CurveB!.Evaluate(0.5f), 4);
        Assert.Equal(1f, Vfx3DFields.ToCurveMode(range, Vfx3DCurveMode.Constant).A);
        var zero = Vfx3DFields.ToCurveMode(Vfx3DValue.Constant(0f), Vfx3DCurveMode.Curve);
        Assert.Equal(1f, zero.CurveA!.Multiplier);                 // room to draw keys up from 0
    }

    [Fact]
    public void ColorModesConvertAsUnitys()
    {
        var red = new Vector4(1, 0, 0, 0.5f);
        var color = new Vfx3DValue { Kind = Vfx3DValueKind.Color, ColorA = red, ColorB = red };
        var gradient = Vfx3DFields.ToColorMode(color, Vfx3DColorMode.Gradient);
        Assert.Equal(red, gradient.GradientA!.Evaluate(0.5f));
        var two = Vfx3DFields.ToColorMode(color, Vfx3DColorMode.TwoColors);
        Assert.Equal(red, two.ColorB);
        var twoGradients = Vfx3DFields.ToColorMode(gradient, Vfx3DColorMode.TwoGradients);
        Assert.Equal(red, twoGradients.GradientB!.Evaluate(1));
        Assert.Equal(red, Vfx3DFields.ToColorMode(twoGradients, Vfx3DColorMode.Color).ColorA);
        Assert.Equal(Enum.GetValues<Vfx3DColorMode>().Length, Vfx3DFields.ColorModeLabels.Length);
        Assert.Equal(Enum.GetValues<Vfx3DCurveMode>().Length, Vfx3DFields.CurveModeLabels.Length);
        Assert.Equal("Random Between Two Gradients", Vfx3DFields.ColorModeLabels[(int)Vfx3DColorMode.TwoGradients]);
    }

    // Who picks between the two is a mode of its own: into it and back both ends stay, whatever they are.
    [Fact]
    public void ByStrengthIsAModeOfItsOwn()
    {
        var chance = new Vfx3DValue { Kind = Vfx3DValueKind.Range, A = 1, B = 2 };
        var range = Vfx3DFields.ToCurveMode(chance, Vfx3DCurveMode.ConstantsByStrength);
        Assert.Equal((Vfx3DValueKind.Range, true, 1f, 2f), (range.Kind, range.ByStrength, range.A, range.B));
        Assert.False(chance.ByStrength);
        Assert.Equal(Vfx3DCurveMode.ConstantsByStrength, Vfx3DFields.CurveMode(Vfx3DFields.Clone(range)));
        var curves = Vfx3DFields.ToCurveMode(range, Vfx3DCurveMode.CurvesByStrength);
        Assert.Equal(Vfx3DCurveMode.CurvesByStrength, Vfx3DFields.CurveMode(curves));
        var back = Vfx3DFields.ToCurveMode(curves, Vfx3DCurveMode.TwoCurves);
        Assert.Equal((false, 1f, 2f), (back.ByStrength, back.CurveA!.Evaluate(0.5f), back.CurveB!.Evaluate(0.5f)));

        var colors = new Vfx3DValue { Kind = Vfx3DValueKind.TwoColors, ColorA = Vector4.UnitX, ColorB = Vector4.UnitY };
        var by = Vfx3DFields.ToColorMode(colors, Vfx3DColorMode.ColorsByStrength);
        Assert.Equal((true, Vector4.UnitX, Vector4.UnitY), (by.ByStrength, by.ColorA, by.ColorB));
        var gradients = Vfx3DFields.ToColorMode(by, Vfx3DColorMode.GradientsByStrength);
        Assert.Equal(Vfx3DColorMode.GradientsByStrength, Vfx3DFields.ColorMode(gradients));
        var chanced = Vfx3DFields.ToColorMode(gradients, Vfx3DColorMode.TwoGradients);
        Assert.Equal((false, Vector4.UnitY), (chanced.ByStrength, chanced.GradientB!.Evaluate(0.5f)));
    }

    [Fact]
    public void WordsReadAsUnityLabelsThem()
    {
        Assert.Equal("Stretched Billboard", Vfx3DFields.OptionLabel("stretchedBillboard"));
        Assert.Equal("Cone Volume", Vfx3DFields.OptionLabel("coneVolume"));
        Assert.Equal("World", Vfx3DFields.OptionLabel("world"));
        Assert.Equal("FPS", Vfx3DFields.OptionLabel("fps"));
    }

    [Fact]
    public void SettingsShowWhereUnityShowsThem()
    {
        var cone = Emitter("shape { }");
        Assert.True(Vfx3DFields.IsShown(cone, Term(Vfx3DVocabulary.Shape, "angle")));
        var sphere = Emitter("shape { shapeType sphere }");
        Assert.False(Vfx3DFields.IsShown(sphere, Term(Vfx3DVocabulary.Shape, "angle")));
        Assert.True(Vfx3DFields.IsShown(sphere, Term(Vfx3DVocabulary.Shape, "radius")));
        var said = Emitter("shape { shapeType sphere; angle 10 }");
        Assert.True(Vfx3DFields.IsShown(said, Term(Vfx3DVocabulary.Shape, "angle")));  // every line of the file shows

        // How a particle makes room: only where it does, up to its corners only a mesh.
        foreach (var word in new[] { "yieldLeast", "yieldAge", "yieldCorners" }) Assert.False(Vfx3DFields.IsShown(Emitter("renderer { renderMode mesh }"), Term(Vfx3DVocabulary.Renderer, word)));
        foreach (var word in new[] { "yieldLeast", "yieldAge", "yieldCorners" }) Assert.Equal(word != "yieldCorners", Vfx3DFields.IsShown(Emitter("renderer { yields #true }"), Term(Vfx3DVocabulary.Renderer, word)));
        Assert.True(Vfx3DFields.IsShown(Emitter("renderer { renderMode mesh; yields #true }"), Term(Vfx3DVocabulary.Renderer, "yieldCorners")));

        Assert.False(Vfx3DFields.IsShown(Emitter(""), Term(Vfx3DVocabulary.Renderer, "maxMeshSize")));
        Assert.True(Vfx3DFields.IsShown(Emitter("renderer { renderMode mesh }"), Term(Vfx3DVocabulary.Renderer, "maxMeshSize")));

        // How a burst lies on the arc: only where a shape has one, its jitter and start once it is spread.
        Assert.True(Vfx3DFields.IsShown(cone, Term(Vfx3DVocabulary.Shape, "arcMode")));
        Assert.False(Vfx3DFields.IsShown(cone, Term(Vfx3DVocabulary.Shape, "arcJitter")));
        Assert.False(Vfx3DFields.IsShown(Emitter("shape { shapeType box }"), Term(Vfx3DVocabulary.Shape, "arcMode")));
        var spread = Emitter("shape { arcMode burstSpread }");
        Assert.True(Vfx3DFields.IsShown(spread, Term(Vfx3DVocabulary.Shape, "arcJitter")));
        Assert.True(Vfx3DFields.IsShown(spread, Term(Vfx3DVocabulary.Shape, "arcStart")));
        Assert.False(Vfx3DFields.IsShown(Emitter("renderer { silhouette octagon }"), Term(Vfx3DVocabulary.Renderer, "sides")));
        Assert.True(Vfx3DFields.IsShown(Emitter("renderer { silhouette round }"), Term(Vfx3DVocabulary.Renderer, "sides")));

        Assert.False(Vfx3DFields.IsShown(Emitter(""), Term("", "startSizeY")));
        Assert.True(Vfx3DFields.IsShown(Emitter("startSize3D #true"), Term("", "startSizeY")));
        Assert.False(Vfx3DFields.IsShown(Emitter(""), Term(Vfx3DVocabulary.Renderer, "lengthScale")));
        Assert.True(Vfx3DFields.IsShown(Emitter("renderer { renderMode stretchedBillboard }"), Term(Vfx3DVocabulary.Renderer, "lengthScale")));
    }

    [Fact]
    public void ModulesByCategoryInUnitysOrder()
    {
        var e = Emitter("noise { }");
        var stack = Vfx3DFields.StackModules(e).Select(m => m.Word).ToArray();
        Assert.Equal([Vfx3DVocabulary.Emission, Vfx3DVocabulary.Shape, Vfx3DVocabulary.Noise, Vfx3DVocabulary.Renderer], stack);
        var addable = Vfx3DFields.AddableModules(e).ToArray();
        Assert.Equal([Vfx3DCategory.Spawn, Vfx3DCategory.Motion, Vfx3DCategory.Size, Vfx3DCategory.Color, Vfx3DCategory.Rotation, Vfx3DCategory.Look], addable.Select(a => a.Category));
        Assert.DoesNotContain(addable.SelectMany(a => a.Modules), m => m.Word is Vfx3DVocabulary.Noise or Vfx3DVocabulary.Emission);
        Assert.Contains(addable.Single(a => a.Category == Vfx3DCategory.Spawn).Modules, m => m.Word == Vfx3DVocabulary.SubEmitters);
        Assert.Equal("dust_2", Vfx3DFields.UniqueName(["dust"], "dust"));
        Assert.Equal("dust_3", Vfx3DFields.UniqueName(["dust", "dust_2"], "dust_2"));
    }

    [Fact]
    public void CurveKeysMoveAddAndGo()
    {
        var c = Vfx3DFields.Preset("Bell");
        Vfx3DFields.MoveKey(c, 1, 2f, 0.5f);                     // kept between its neighbours
        Assert.True(c.Keys[1].Time < 1f);
        Assert.Equal(0.5f, c.Keys[1].Value);
        Vfx3DFields.MoveKey(c, 0, 0.3f, 0.2f);                   // an end stays at its end
        Assert.Equal(0f, c.Keys[0].Time);
        var at = Vfx3DFields.AddKey(c, 0.25f);
        Assert.Equal(1, at);
        Assert.Equal(4, c.Keys.Count);
        Assert.Equal(-1, Vfx3DFields.AddKey(c, 0.25f));          // a key is there
        Assert.True(Vfx3DFields.RemoveKey(c, 1));
        Assert.True(Vfx3DFields.RemoveKey(c, 1));
        Assert.False(Vfx3DFields.RemoveKey(c, 1));               // two are left
        Assert.Equal(2, c.Keys.Count);

        // Moving a key keeps the written tangents of it and its neighbours (the ease stays).
        var eased = Vfx3DFields.Preset("Ease In");
        Assert.True(eased.Keys[0].HasOut);
        Vfx3DFields.MoveKey(eased, 1, 1f, 0.8f);
        Assert.True(eased.Keys[0].HasOut);
        Assert.Equal(2f, eased.Keys[1].InTangent);
    }

    [Fact]
    public void APresetFillsTheGraphsRange()
    {
        // A curve keyed 0..3 (a graph from 0 to 3): Linear Down runs 3 to 0, Ease In keeps its shape.
        var curve = new Vfx3DCurve { Multiplier = 2f, Keys = [new() { Time = 0, Value = 0 }, new() { Time = 1, Value = 3 }] };
        var (lo, hi) = Vfx3DFields.GraphRange(curve);
        var down = Vfx3DFields.Preset("Linear Down", curve.Multiplier, lo, hi);
        Assert.Equal(2f, down.Multiplier);
        Assert.Equal(3f, down.Keys[0].Value);
        Assert.Equal(0f, down.Keys[1].Value);
        var ease = Vfx3DFields.Preset("Ease In", 1f, lo, hi);
        Assert.Equal(6f, ease.Keys[1].InTangent);                // 2 over a span of 3
        for (var t = 0f; t <= 1f; t += 0.125f)
            Assert.Equal(Vfx3DFields.Preset("Ease In").Evaluate(t) * 3f, ease.Evaluate(t), 3);

        // A signed range: -1..1 (a velocity curve), the Bell from -1 up to 1 and back.
        var bell = Vfx3DFields.Preset("Bell", 1f, -1f, 1f);
        Assert.Equal([-1f, 1f, -1f], bell.Keys.Select(k => k.Value));

        // The default graph (0..1): the presets as they are.
        var plain = Vfx3DFields.Preset("Ease Out", 1f, 0f, 1f);
        Assert.Equal(Vfx3DFields.Preset("Ease Out").Keys, plain.Keys);
    }

    [Fact]
    public void ClampedAutoNeverOvershoots()
    {
        var c = new Vfx3DCurve { Keys = [new() { Time = 0, Value = 0 }, new() { Time = 0.1f, Value = 1 }, new() { Time = 1, Value = 1.01f }] };
        for (var t = 0f; t <= 1f; t += 0.01f) Assert.True(c.Evaluate(t) <= 1.0101f, $"{t}: {c.Evaluate(t)}");
    }

    [Fact]
    public void GradientKeysMoveAddAndGo()
    {
        var g = new Vfx3DGradient { ColorKeys = [(0f, new Vector4(1, 1, 1, 1)), (1f, new Vector4(1, 0, 0, 0))] };
        var at = Vfx3DFields.AddAlphaKey(g, 0.5f);                // alpha of its own from now on
        Assert.True(g.HasAlpha);
        Assert.Equal(3, g.AlphaKeys.Count);
        Assert.Equal(1, at);
        Assert.Equal(0.5f, g.AlphaKeys[1].Alpha);
        Assert.Equal(0f, g.Evaluate(1).W);
        Assert.Equal(1f, g.ColorKeys[1].Color.W);
        Assert.Equal(2, Vfx3DFields.MoveColorKey(g, 0, 2f) + 1);  // keys stay in time order
        Assert.Equal(1f, g.ColorKeys[1].Time);
        Assert.True(Vfx3DFields.RemoveColorKey(g, 0));
        Assert.False(Vfx3DFields.RemoveColorKey(g, 0));           // one is left
        Assert.Equal(1, Vfx3DFields.AddColorKey(g, 1f) + 0);
    }
}

public class Vfx3DDocumentTests
{
    [Theory]
    [MemberData(nameof(Vfx3DTextEditTests.Samples), MemberType = typeof(Vfx3DTextEditTests))]
    public void UndoGivesBackTheSameBytesAndSaveWritesThem(string name)
    {
        var path = Vfx3DRuntimeTests.SamplePath(name);
        var original = File.ReadAllBytes(path);
        var temp = Path.Combine(Path.GetTempPath(), $"vfx3d_{Guid.NewGuid():N}.vfx3d");
        File.WriteAllBytes(temp, original);
        try
        {
            var doc = new Vfx3DDocument { Path = temp };
            doc.Load();
            Assert.Empty(doc.Errors);
            var first = doc.Parsed.Emitters[0].Name;

            // Several edits, each an undo step; one drag (a step recorded once, many changes).
            Assert.True(doc.Edit(Vfx3DTextEdit.SetSetting(doc.Text, first, "", "startSpeed", Vfx3DValue.Constant(7))));
            var unused = Vfx3DFields.AddableModules(doc.Parsed.Emitters[0]).First().Modules[0].Word;
            Assert.True(doc.Edit(Vfx3DTextEdit.AddModule(doc.Text, first, unused)));
            Assert.True(doc.Edit(Vfx3DTextEdit.AddEmitter(doc.Text, "extra")));
            Undo.Record(doc);
            for (var i = 1; i <= 5; i++) doc.Apply(Vfx3DTextEdit.SetSetting(doc.Text, "extra", "", "startSize", Vfx3DValue.Constant(i * 0.1f)));
            Assert.Contains("startSize 0.5", doc.Text);
            Assert.True(doc.IsModified);

            // Save writes the text as it is.
            doc.Save();
            Assert.Equal(doc.Text, File.ReadAllText(temp));

            for (var i = 0; i < 4; i++) Assert.True(Undo.DoUndo());
            Assert.Equal(original, System.Text.Encoding.UTF8.GetBytes(doc.Text));
            doc.Save();
            Assert.Equal(original, File.ReadAllBytes(temp));
            Assert.True(Undo.DoRedo());
            Assert.Contains("startSpeed 7", doc.Text);
        }
        finally
        {
            Undo.Clear();
            File.Delete(temp);
        }
    }

    [Fact]
    public void TypingInTheTextPaneIsUndoneWithTheInspectorsEditsByteForByte()
    {
        var original = System.Text.Encoding.UTF8.GetBytes(Vfx3DRuntimeTests.Own("smoke_puff"));
        var temp = Path.Combine(Path.GetTempPath(), $"vfx3d_{Guid.NewGuid():N}.vfx3d");
        File.WriteAllBytes(temp, original);
        try
        {
            var doc = new Vfx3DDocument { Path = temp };
            doc.Load();
            Assert.Contains("\r\n", doc.Text);                              // a CRLF file
            Assert.DoesNotContain("\r", doc.ShownText);                    // the pane shows "\n" lines

            // A burst of typing (a character a frame) is one step; the file keeps CRLF.
            var shown = doc.ShownText;
            var at = shown.IndexOf("startSpeed", StringComparison.Ordinal);
            var t = 10f;
            foreach (var c in "x ")
            {
                shown = shown.Insert(at, c.ToString());
                at++;
                Assert.True(doc.Typed(shown, t += 0.1f));
            }
            Assert.Single(doc.Errors);                                     // `x startSpeed ...` doesn't read
            Assert.Contains("\r\n", doc.Text);
            Assert.Equal(doc.Text.Count(c => c == '\n'), doc.Text.Split("\r\n").Length - 1);    // no lone "\n" crept in

            // An inspector edit between, then a second burst after a pause.
            Assert.True(doc.Edit(Vfx3DTextEdit.SetSetting(doc.Text, "puff", "", "maxParticles", Vfx3DValue.Constant(80))));
            shown = doc.ShownText.Replace("x startSpeed", "startSpeed");
            Assert.True(doc.Typed(shown, t + 0.2f));                       // after another edit: a new step
            Assert.Empty(doc.Errors);
            Assert.True(doc.Typed(doc.ShownText + "// end\n", t + 5f));     // after a pause: a new step

            for (var i = 0; i < 4; i++) Assert.True(Undo.DoUndo());
            Assert.Equal(original, System.Text.Encoding.UTF8.GetBytes(doc.Text));
            Assert.False(Undo.DoUndo());
        }
        finally
        {
            Undo.Clear();
            File.Delete(temp);
        }
    }

    [Fact]
    public void WhatIsTypedRightAfterASaveIsNotSavedYet()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"vfx3d_{Guid.NewGuid():N}.vfx3d");
        File.WriteAllText(temp, "emitter \"a\" { startSpeed 4 }\n");
        try
        {
            var doc = new Vfx3DDocument { Path = temp };
            doc.Load();
            Assert.True(doc.Typed(doc.ShownText + "// one\n", 10f));
            Assert.True(doc.IsModified);
            doc.Save();
            Assert.False(doc.IsModified);
            Assert.True(doc.Typed(doc.ShownText + "// two\n", 10.2f));      // the same burst, but the file hasn't it
            Assert.True(doc.IsModified);
            doc.Save();
            Assert.EndsWith("// one\n// two\n", File.ReadAllText(temp));
        }
        finally
        {
            Undo.Clear();
            File.Delete(temp);
        }
    }

    [Fact]
    public void AFileWithErrorsKeepsItsTextAndTheLastGoodPreview()
    {
        var doc = new Vfx3DDocument();
        doc.SetText("emitter \"a\" { startSpeed 4 }\n");
        Assert.Empty(doc.Errors);
        doc.SetText("emitter \"a\" { startSpeed 4; startSped 2 }\n");
        Assert.Single(doc.Errors);
        Assert.Equal(1, doc.Errors[0].Line);
        Assert.Equal(4f, doc.Source.Emitters[0].Get("", "startSpeed")!.A);           // the preview's
        Assert.Equal("emitter \"a\" { startSpeed 4; startSped 2 }\n", doc.Text);
        // An edit keeps the line it can't read.
        doc.SetText(Vfx3DTextEdit.SetSetting(doc.Text, "a", "", "startSpeed", Vfx3DValue.Constant(6)));
        Assert.Equal("emitter \"a\" { startSpeed 6; startSped 2 }\n", doc.Text);
    }
}

public class Vfx3DEveryFileTests
{
    // Every file opens in the editor without an error, its text untouched (save writes the same bytes).
    [Theory]
    [MemberData(nameof(Vfx3DTextEditTests.Samples), MemberType = typeof(Vfx3DTextEditTests))]
    public void OpensWithoutErrorsAndSavesTheSameBytes(string name)
    {
        var path = Vfx3DRuntimeTests.SamplePath(name);
        var original = File.ReadAllBytes(path);
        var temp = Path.Combine(Path.GetTempPath(), $"vfx3d_{Guid.NewGuid():N}.vfx3d");
        File.WriteAllBytes(temp, original);
        try
        {
            var doc = new Vfx3DDocument { Path = temp };
            doc.Load();
            Assert.True(doc.Errors.Count == 0, string.Join("\n", doc.Errors));
            Assert.NotEmpty(doc.Parsed.Emitters);
            doc.Save();
            Assert.Equal(original, File.ReadAllBytes(temp));
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static TheoryData<string> OfTheGame => new(Vfx3DRuntimeTests.GameEffects);

    // The game's own alone: the textures the tests' effects name are in no project.
    [GameEffectTheory]
    [MemberData(nameof(OfTheGame))]
    public void EveryTextureItNamesIsInTheProject(string name)
    {
        var assets = Path.Combine(EngineFolder.Game!, "assets");
        var baked = Vfx3DSource.Parse(Vfx3DRuntimeTests.Sample(name)).Bake();
        foreach (var texture in baked.Textures)
            Assert.True(Directory.GetFiles(assets, texture + ".png", SearchOption.AllDirectories).Length > 0, $"{name}: texture \"{texture}\" is not in assets/");
    }

    // A game's effects are found whatever their names, not by one the tests happen to know.
    [Fact]
    public void AGamesEffectsAreFoundByTheirFolder()
    {
        var game = Directory.CreateTempSubdirectory("noz_game_effects_").FullName;
        try
        {
            Assert.Empty(Vfx3DRuntimeTests.EffectsOf(null));
            Assert.Empty(Vfx3DRuntimeTests.EffectsOf(game));
            var folder = Directory.CreateDirectory(Path.Combine(game, "assets", "vfx")).FullName;
            Assert.Empty(Vfx3DRuntimeTests.EffectsOf(game));
            File.WriteAllText(Path.Combine(folder, "rain.vfx3d"), "");
            File.WriteAllText(Path.Combine(folder, "door_glow.vfx3d"), "");
            Assert.Equal(["door_glow", "rain"], Vfx3DRuntimeTests.EffectsOf(game));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
        Assert.Equal(Vfx3DRuntimeTests.GameEffects, Vfx3DRuntimeTests.GameEffects.Intersect(Vfx3DRuntimeTests.AllEffects()));
        Assert.Contains("sparks", Vfx3DRuntimeTests.AllEffects());
    }

    private sealed class GameEffectTheoryAttribute : TheoryAttribute
    {
        public GameEffectTheoryAttribute()
        {
            if (Vfx3DRuntimeTests.GameEffects.Length == 0) Skip = "Reads a game's effects, and there is no assets/vfx with a .vfx3d around the engine here.";
        }
    }
}
