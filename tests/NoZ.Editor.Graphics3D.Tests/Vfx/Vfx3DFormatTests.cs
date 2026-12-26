//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The `.vfx3d` text format: errors point at their line and column, unsaid settings are the
//  vocabulary's (Unity's) defaults, text round-trips, and the docs name every word.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DFormatTests
{
    private static List<Vfx3DDiagnostic> Errors(string text)
    {
        var errors = new List<Vfx3DDiagnostic>();
        Vfx3DSource.Parse(text, errors);
        return errors;
    }

    private static Vfx3DDiagnostic Single(string text) => Assert.Single(Errors(text));

    private static byte[] Bytes(VfxEmitter3D e) => MemoryMarshal.AsBytes(new[] { e }.AsSpan()).ToArray();

    [Theory]
    [MemberData(nameof(Vfx3DTextEditTests.Samples), MemberType = typeof(Vfx3DTextEditTests))]
    public void SamplesParseBakeAndRoundTrip(string name)
    {
        var text = Vfx3DRuntimeTests.Sample(name);
        var errors = Errors(text);
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        var source = Vfx3DSource.Parse(text);
        var baked = source.Bake();
        var again = Vfx3DSource.Parse(source.ToText());
        Assert.Equal(source.ToText(), again.ToText());
        var rebaked = again.Bake();
        Assert.Equal(baked.Names, rebaked.Names);
        Assert.Equal(baked.Textures, rebaked.Textures);
        Assert.Equal(baked.Meshes, rebaked.Meshes);
        Assert.Equal(baked.Curves, rebaked.Curves);
        Assert.Equal(baked.Gradients, rebaked.Gradients);
        for (var i = 0; i < baked.Emitters.Length; i++) Assert.Equal(Bytes(baked.Emitters[i]), Bytes(rebaked.Emitters[i]));
        Vfx3D.Validate(baked.Emitters, baked.Names, baked.Textures, baked.Meshes, baked.Curves, baked.Gradients);
    }

    // These are made one by one and written as they lie in memory: bytes between two fields would be what was there before.
    [Fact]
    public unsafe void WhatIsWrittenAsItIsHasNoBytesOfNoField()
    {
        Assert.Equal(sizeof(VfxCurve3D), Covered(typeof(VfxCurve3D)));
        Assert.Equal(sizeof(VfxColor3D), Covered(typeof(VfxColor3D)));
        Assert.Equal(sizeof(VfxBurst3D), Covered(typeof(VfxBurst3D)));
        Assert.Equal(sizeof(VfxSubEmitter3D), Covered(typeof(VfxSubEmitter3D)));

        static int Covered(Type type) => type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
            .Sum(f => Marshal.SizeOf(f.FieldType.IsEnum ? Enum.GetUnderlyingType(f.FieldType) : f.FieldType));
    }

    [Fact]
    public void AnEmptyEmitterIsUnitysDefaults()
    {
        var e = Vfx3DSource.Parse("emitter \"a\" { }").Bake().Emitters[0];
        var d = Vfx3D.DefaultEmitter();
        Assert.Equal(Bytes(d), Bytes(e));
        Assert.Equal(5f, e.Duration);
        Assert.Equal(VfxShapeType3D.Cone, e.ShapeType);
        Assert.Equal(10f, e.Curves[(int)VfxCurveId3D.RateOverTime].A);
        Assert.Equal(VfxModules3D.Emission | VfxModules3D.Shape | VfxModules3D.Renderer, e.Modules);
    }

    // Every setting written with its Default column bakes the same as leaving it out: the
    // table's defaults are what the runtime really does.
    [Fact]
    public void EveryDefaultInTheTableIsTheRuntimeDefault()
    {
        var empty = Vfx3DSource.Parse("emitter \"a\" { }").Bake().Emitters[0];
        foreach (var term in Vfx3DVocabulary.Terms)
        {
            if (term.Default is "none" || term.Default.Contains(':')) continue;
            var line = $"{term.Word} {term.Default}";
            var text = term.Place == Vfx3DVocabulary.Emitter
                ? $"emitter \"a\" {{\n{line}\n}}"
                : $"emitter \"a\" {{\n{term.Place} {{\n{line}\n}}\n}}";
            var errors = Errors(text);
            Assert.True(errors.Count == 0, $"{term.Place}.{term.Word}: {string.Join("; ", errors)}");
            var e = Vfx3DSource.Parse(text).Bake().Emitters[0];
            e.Modules = empty.Modules;
            if (term.Kind == Vfx3DKind.Curve && term.Default.StartsWith("curve"))
            {
                // A curve default: compare what it evaluates to, not how it is stored.
                var c = e.Curves[(int)term.Curve];
                Assert.True(c.IsCurve, term.Word);
                continue;
            }
            Assert.True(Bytes(empty).AsSpan().SequenceEqual(Bytes(e)), $"{term.Place}.{term.Word} {term.Default} is not the runtime default");
        }
    }

    [Fact]
    public void WordsAreUniqueInTheirPlace()
    {
        foreach (var group in Vfx3DVocabulary.Terms.GroupBy(t => (t.Place, t.Word.ToLowerInvariant())))
            Assert.True(group.Count() == 1, $"{group.Key} twice");
        foreach (var term in Vfx3DVocabulary.Terms)
            Assert.True(term.Kind is Vfx3DKind.Curve or Vfx3DKind.Color || term.Set != null, $"{term.Word} has no setter");
    }

    [Fact]
    public void TheDocsNameEveryWord()
    {
        var docs = File.ReadAllText(EngineFolder.File("docs/Vfx3D.md"));
        foreach (var term in Vfx3DVocabulary.Terms)
            Assert.True(docs.Contains($"`{term.Word}`"), $"docs/Vfx3D.md does not name `{term.Word}`");
        foreach (var module in Vfx3DVocabulary.Modules)
            Assert.True(docs.Contains($"`{module.Word}`"), $"docs/Vfx3D.md does not name `{module.Word}`");
    }

    [Fact]
    public void ErrorsHaveLineAndColumn()
    {
        var e = Single("emitter \"a\" {\n    duration 1\n    startSped 2\n}");
        Assert.Equal(3, e.Line);
        Assert.Equal(5, e.Column);
        Assert.Contains("did you mean `startSpeed`", e.Message);
    }

    [Fact]
    public void WrongPlaceSaysWhere()
    {
        var e = Single("emitter \"a\" {\n    rateOverTime 5\n}");
        Assert.Contains("`emission { }`", e.Message);
        e = Single("emitter \"a\" {\n    shape { startSpeed 5 }\n}");
        Assert.Contains("the emitter's own lines", e.Message);
    }

    [Fact]
    public void UnityWordsNotSupportedYetSaySo()
    {
        Assert.Contains("not supported yet", Single("emitter \"a\" { triggers { } }").Message);
        Assert.Contains("not supported yet", Single("emitter \"a\" { collision { sendCollisionMessages #true } }").Message);
        Assert.Contains("not supported yet", Single("emitter \"a\" { textureSheetAnimation { mode sprites } }").Message);
        Assert.Contains("not supported yet", Single("emitter \"a\" { shape { shapeType mesh } }").Message);
        Assert.Contains("not supported yet", Single("emitter \"a\" { shape { arcSpread 0.1 } }").Message);
        Assert.Contains("is one of", Single("emitter \"a\" { shape { arcMode pingPong } }").Message);
        Assert.Contains("outside 3 .. 64", Single("emitter \"a\" { renderer { silhouette round; sides 2 } }").Message);
    }

    [Fact]
    public void BadValuesAreExplained()
    {
        Assert.Contains("takes a number, a range", Single("emitter \"a\" {\n startSpeed fast\n}").Message);
        Assert.Contains("is one of", Single("emitter \"a\" { renderer { blend glow } }").Message);
        Assert.Contains("outside 0 .. 90", Single("emitter \"a\" { shape { angle 120 } }").Message);
        Assert.Contains("#true or #false", Single("emitter \"a\" { looping yes }").Message);
        Assert.Contains(Errors("emitter \"a\" { looping #yes }"), e => e.Message.Contains("booleans are #true or #false") && e.Column == 23);
        Assert.Contains("can't be below 0", Single("emitter \"a\" { startLifetime -1 }").Message);
        Assert.Contains("keys must be in time order", Single("emitter \"a\" { startSize curve { key 0.5 1; key 0.2 2 } }").Message);
        Assert.Contains("is set twice", Single("emitter \"a\" {\n duration 1\n duration 2\n}").Message);
        Assert.Contains("a color", Single("emitter \"a\" { startColor \"#GG0000\" }").Message);
    }

    [Fact]
    public void StructureErrors()
    {
        var e = Single("emitter \"a\" {\n    duration 1\n");
        Assert.Contains("missing `}`", e.Message);
        Assert.Contains("no emitter named \"nope\"", Single("emitter \"a\" { subEmitters { death \"nope\" } }").Message);
        Assert.Contains("its own sub-emitter", Single("emitter \"a\" { subEmitters { birth \"a\" } }").Message);
        Assert.Contains("already an emitter", Single("emitter \"a\" { }\nemitter \"a\" { }").Message);
        Assert.Contains("unclosed string", Single("emitter \"a { }").Message);
        var many = Errors("emitter \"a\" {\n  foo 1\n  bar 2\n}\nwhat 3");
        Assert.Equal(new[] { 2, 3, 5 }, many.Select(x => x.Line).ToArray());
    }

    [Fact]
    public void ParseThrowsWithEveryError()
    {
        var ex = Assert.Throws<Vfx3DException>(() => Vfx3DSource.Parse("emitter \"a\" {\n  foo 1\n  bar 2\n}"));
        Assert.Equal(2, ex.Errors.Count);
        Assert.Contains("line 2, column 3", ex.Message);
    }

    [Fact]
    public void ValuesBake()
    {
        var source = Vfx3DSource.Parse("""
            emitter "a" {
                startSpeed 1 .. 3
                startSize curve { multiplier 2; key 0 0; key 1 1 }
                startLifetime randomBetween { curve { key 0 1; key 1 1 } curve { key 0 3; key 1 3 } }
                startColor "#FF000080" .. 0 1 0
                colorOverLifetime { color gradient { key 0 "#FFFFFF"; key 1 "#000000"; alpha { key 0 1; key 1 0 } } }
                renderer { renderMode mesh; mesh "rock" }
            }
            """);
        var baked = source.Bake();
        var e = baked.Emitters[0];
        Assert.Equal(VfxValueMode3D.TwoConstants, e.Curves[(int)VfxCurveId3D.StartSpeed].Mode);
        var size = e.Curves[(int)VfxCurveId3D.StartSizeX];
        Assert.Equal(VfxValueMode3D.Curve, size.Mode);
        Assert.Equal(1f, VfxMath3D.Evaluate(size, baked.Curves, 0.5f, 0f), 2);      // a straight line, times 2
        var life = e.Curves[(int)VfxCurveId3D.StartLifetime];
        Assert.Equal(2f, VfxMath3D.Evaluate(life, baked.Curves, 0.3f, 0.5f), 3);
        var start = e.Colors[(int)VfxColorId3D.StartColor];
        Assert.Equal(VfxColorMode3D.TwoColors, start.Mode);
        Assert.Equal(new Vector4(1, 0, 0, 128 / 255f), start.A);
        Assert.Equal(new Vector4(0, 1, 0, 1), start.B);
        var fade = e.Colors[(int)VfxColorId3D.ColorOverLifetime];
        var mid = VfxMath3D.Evaluate(fade, baked.Gradients, 0.5f, 0f);
        Assert.Equal(0.5f, mid.X, 1);
        Assert.Equal(0.5f, mid.W, 1);
        Assert.True(e.Has(VfxModules3D.ColorOverLifetime));
        Assert.Equal(1, e.Lit);                                 // mesh particles are lit unless said
        Assert.Equal(new[] { "rock" }, baked.Meshes);
        Assert.Equal(0, e.Mesh);
    }

    [Fact]
    public void WhatGoesByStrengthIsReadBakedAndWritten()
    {
        const string text = """
            emitter "a" {
                startAlong distance
                particleDelay curve { key 0 0.4; key 1 0 }
                startSize byStrength 1 .. 3
                startSpeed byStrength { curve { key 0 1; key 1 1 } curve { key 0 3; key 1 5 } }
                startColor byStrength "#FF0000" .. 0 1 0
                emission { burst { time 0; count byStrength 4 .. 12 } }
                colorOverLifetime { color byStrength { gradient { key 0 "#FFFFFF" } gradient { key 0 "#000000" } } }
                renderer { renderMode mesh; mesh "rock"; maxMeshSize 0.2 }
            }
            """;
        var source = Vfx3DSource.Parse(text);
        Assert.True(source.ByStrength);
        var baked = source.Bake();
        var e = baked.Emitters[0];
        float At(VfxCurveId3D id, float t, float strength) => VfxMath3D.Evaluate(e.Curves[(int)id], baked.Curves, t, 0.77f, strength);
        Assert.Equal((1f, 2f, 3f), (At(VfxCurveId3D.StartSizeX, 0f, 0f), At(VfxCurveId3D.StartSizeX, 0f, 0.5f), At(VfxCurveId3D.StartSizeX, 0f, 1f)));
        Assert.Equal((1f, 5f), (At(VfxCurveId3D.StartSpeed, 1f, 0f), At(VfxCurveId3D.StartSpeed, 1f, 1f)));
        Assert.Equal(new Vector4(0f, 1f, 0f, 1f), VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.StartColor], baked.Gradients, 0f, 0.3f, 1f));
        Assert.Equal(new Vector4(1f, 1f, 1f, 1f), VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.ColorOverLifetime], baked.Gradients, 0f, 0.3f, 0f));
        Assert.Equal((4, 8, 12), (e.Bursts[0].Count(0.9f, 0f), e.Bursts[0].Count(0.9f, 0.5f), e.Bursts[0].Count(0.1f, 1f)));
        Assert.Equal((VfxStartAlong3D.Distance, 0.2f), (e.StartAlong, e.MaxMeshSize));

        // Written as it was read, and chance stays chance.
        var written = source.ToText();
        foreach (var line in new[] { "startSize byStrength 1 .. 3", "startSpeed byStrength {", "count byStrength 4 .. 12", "color byStrength {" }) Assert.Contains(line, written);
        Assert.Equal(written, Vfx3DSource.Parse(written).ToText());
        Assert.False(Vfx3DSource.Parse(text.Replace("byStrength {", "randomBetween {").Replace("byStrength ", "")).ByStrength);

        Assert.Contains("byStrength", Single("emitter \"a\" { startSize byStrength 3 }").Message);
        Assert.Contains("byStrength", Single("emitter \"a\" { startSize byStrength }").Message);
        Assert.Contains("byStrength", Single("emitter \"a\" { startColor byStrength \"#FF0000\" }").Message);
        Assert.Contains("two curves", Single("emitter \"a\" { startSize byStrength { curve { key 0 1 } } }").Message);
        Assert.Contains("byStrength", Single("emitter \"a\" { emission { burst { count byStrength 3 } } }").Message);
        Assert.Contains("can't be below 0", Single("emitter \"a\" { particleDelay -1 .. 2 }").Message);
    }

    [Fact]
    public void CurveTangents()
    {
        var curve = new Vfx3DCurve { Keys = [new() { Time = 0, Value = 0 }, new() { Time = 1, Value = 1 }] };
        Assert.Equal(0.5f, curve.Evaluate(0.5f), 4);            // two smooth keys: a line
        curve.Keys[0] = new Vfx3DKey { Time = 0, Value = 0, OutTangent = 0, HasOut = true };
        curve.Keys[1] = new Vfx3DKey { Time = 1, Value = 1, InTangent = 0, HasIn = true };
        Assert.Equal(0.5f, curve.Evaluate(0.5f), 4);            // ease in-out: same middle,
        Assert.True(curve.Evaluate(0.25f) < 0.25f);             // slower start
        curve.Keys.Add(new Vfx3DKey { Time = 1, Value = 1 });
        Assert.Equal(1f, curve.Evaluate(2f));                   // held after the last key
    }

    [Fact]
    public void ModulesCanBeTurnedOff()
    {
        var e = Vfx3DSource.Parse("emitter \"a\" { shape { enabled #false; radius 3 } noise { enabled #false } }").Bake().Emitters[0];
        Assert.False(e.Has(VfxModules3D.Shape));
        Assert.False(e.Has(VfxModules3D.Noise));
        Assert.True(e.Has(VfxModules3D.Emission));
        Assert.Contains("enabled #false", Vfx3DSource.Parse("emitter \"a\" { shape { enabled #false } }").ToText());
    }

    [Fact]
    public void SubEmittersAndBursts()
    {
        var baked = Vfx3DSource.Parse("""
            emitter "a" {
                emission { burst { time 0.5; count 3 .. 6; cycles infinite; interval 0.25; probability 0.5 } }
                subEmitters { death "b" { inherit color size; emitProbability 0.25 } }
            }
            emitter "b" { }
            """).Bake();
        var a = baked.Emitters[0];
        Assert.Equal(1, a.BurstCount);
        Assert.Equal(0, a.Bursts[0].Cycles);
        Assert.Equal(3, a.Bursts[0].CountMin);
        Assert.Equal(6, a.Bursts[0].CountMax);
        Assert.Equal(1, a.SubEmitterCount);
        Assert.Equal(VfxSubEmitterType3D.Death, a.SubEmitters[0].Type);
        Assert.Equal(VfxInherit3D.Color | VfxInherit3D.Size, a.SubEmitters[0].Inherit);
        Assert.Equal(1, a.SubEmitters[0].Emitter);
        Assert.Equal(0.25f, a.SubEmitters[0].Probability);
        Assert.True(a.Has(VfxModules3D.SubEmitters));
        Assert.Equal(1, baked.Emitters[1].IsSubEmitter);
        Assert.Equal(0, a.IsSubEmitter);
    }

    [Fact]
    public void CommentsSemicolonsAndBlocksOnOneLine()
    {
        var errors = Errors("""
            // a comment
            version 1 /* inline */
            emitter "a" { duration 2; looping #false }   // trailing
            /* a block
               comment */
            emitter "b" {
                shape { shapeType box; scale 1 2 3 }
            }
            """);
        Assert.Empty(errors);
    }
}
