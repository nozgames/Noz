//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The inspector's model of a setting, apart from drawing it (so it is tested on its own):
//  what a setting is now (said, or Unity's default when the file says nothing), its form as
//  Unity's inspector names it (a MinMaxCurve's Constant, Curve, Random Between Two Constants,
//  Random Between Two Curves; a MinMaxGradient's Color, Gradient, Random Between Two Colors,
//  Random Between Two Gradients, Random Color) and what it becomes in another form, the
//  drop-downs' words as Unity labels them, which settings Unity's inspector shows for the
//  emitter as it is (an axis only where the axes are apart, a cone's angle only for a cone),
//  the modules by category (the Add Module menu and the stack's icons), and the curve and
//  gradient editors' key edits.
//
//  Values given to the text layer (Vfx3DTextEdit) are new objects; the parsed source is never
//  changed in place.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum Vfx3DCurveMode { Constant, Curve, TwoConstants, TwoCurves, ConstantsByStrength, CurvesByStrength }

public enum Vfx3DColorMode { Color, Gradient, TwoColors, TwoGradients, RandomColor, ColorsByStrength, GradientsByStrength }

public enum Vfx3DCategory { Spawn, Motion, Size, Color, Rotation, Look }

public static class Vfx3DFields
{
    // ---- widget ids ----

    // An inspector field's id from what it edits, not from where it is drawn: the path of names
    // (emitter, module, setting, a burst's or sub-emitter's index, ...) hashed (FNV-1a 64), its
    // low 16 bits left free for the field's parts (id + 1.. its second number, mode menu, reset).
    // A module ticked on or off, a burst added, another row chosen: no field takes over another's
    // id, so a value being typed never lands in the wrong setting.
    public const int FieldParts = 16;

    public static WidgetId FieldId(params ReadOnlySpan<string?> path)
    {
        var h = 14695981039346656037UL;
        foreach (var part in path)
        {
            foreach (var c in part ?? "\u0001")
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            h ^= 0x1F;                  // a separator: ("ab", "c") is not ("a", "bc")
            h *= 1099511628211UL;
        }
        h &= ~0xFFFFUL;
        return new WidgetId(h != 0 ? h : 0x10000UL);
    }

    // ---- values ----

    // The setting as the file says it, else Unity's default (Said false).
    public static (Vfx3DValue Value, bool Said) Get(Vfx3DEmitterSource emitter, Vfx3DTerm term)
    {
        var said = emitter.Settings.FirstOrDefault(s => s.Term == term).Value;
        return said != null ? (said, true) : (Default(term, emitter), false);
    }

    public static Vfx3DValue Default(Vfx3DTerm term, Vfx3DEmitterSource? emitter = null)
    {
        var text = term.Default;
        if (term.Kind is Vfx3DKind.Texture or Vfx3DKind.Mesh) return new Vfx3DValue { Kind = Vfx3DValueKind.Text, Text = "" };
        if (text.Contains(':'))
        {
            // `lit`: on for mesh particles, off otherwise.
            var mesh = emitter?.Get(Vfx3DVocabulary.Renderer, "renderMode") is { Text: "mesh" };
            return new Vfx3DValue { Kind = Vfx3DValueKind.Bool, Bool = mesh };
        }
        var entry = Vfx3DText.Parse(term.Word + " " + text, [])[0];
        return Vfx3DSource.ReadValue(term, entry, []) ?? new Vfx3DValue();
    }

    public static Vfx3DValue Clone(Vfx3DValue v) => new()
    {
        Kind = v.Kind, ByStrength = v.ByStrength, A = v.A, B = v.B, Numbers = (float[])v.Numbers.Clone(), Text = v.Text, Bool = v.Bool, Index = v.Index,
        CurveA = Clone(v.CurveA), CurveB = Clone(v.CurveB), ColorA = v.ColorA, ColorB = v.ColorB,
        GradientA = Clone(v.GradientA), GradientB = Clone(v.GradientB),
    };

    public static Vfx3DCurve? Clone(Vfx3DCurve? c) => c == null ? null : new Vfx3DCurve { Multiplier = c.Multiplier, Keys = [.. c.Keys] };

    public static Vfx3DGradient? Clone(Vfx3DGradient? g) => g == null ? null : new Vfx3DGradient
    {
        ColorKeys = [.. g.ColorKeys], AlphaKeys = [.. g.AlphaKeys], HasAlpha = g.HasAlpha, Fixed = g.Fixed,
    };

    // ---- a MinMaxCurve's form ----

    public static readonly string[] CurveModeLabels = ["Constant", "Curve", "Random Between Two Constants", "Random Between Two Curves", "Two Constants by Strength", "Two Curves by Strength"];

    public static Vfx3DCurveMode CurveMode(Vfx3DValue v) => v.Kind switch
    {
        Vfx3DValueKind.Range => v.ByStrength ? Vfx3DCurveMode.ConstantsByStrength : Vfx3DCurveMode.TwoConstants,
        Vfx3DValueKind.Curve => Vfx3DCurveMode.Curve,
        Vfx3DValueKind.TwoCurves => v.ByStrength ? Vfx3DCurveMode.CurvesByStrength : Vfx3DCurveMode.TwoCurves,
        _ => Vfx3DCurveMode.Constant,
    };

    // A value in another form, as Unity's inspector turns it: a constant made a curve is flat
    // at it (its multiplier the constant, its keys 1, so the graph has room); two constants
    // keep both; a curve made a constant is its first key; two curves start as the one.
    public static Vfx3DValue ToCurveMode(Vfx3DValue v, Vfx3DCurveMode mode)
    {
        if (CurveMode(v) == mode) return Clone(v);
        // Who picks between the two, chance or the play's strength, is all that differs.
        if (mode is Vfx3DCurveMode.ConstantsByStrength or Vfx3DCurveMode.CurvesByStrength)
        {
            var two = ToCurveMode(v, mode == Vfx3DCurveMode.ConstantsByStrength ? Vfx3DCurveMode.TwoConstants : Vfx3DCurveMode.TwoCurves);
            two.ByStrength = true;
            return two;
        }
        var (low, high) = v.Kind switch
        {
            Vfx3DValueKind.Range => (v.A, v.B),
            Vfx3DValueKind.Curve => (Start(v.CurveA!), Start(v.CurveA!)),
            Vfx3DValueKind.TwoCurves => (Start(v.CurveA!), Start(v.CurveB!)),
            _ => (v.A, v.A),
        };
        switch (mode)
        {
            case Vfx3DCurveMode.Constant: return Vfx3DValue.Constant(low);
            case Vfx3DCurveMode.TwoConstants: return new Vfx3DValue { Kind = Vfx3DValueKind.Range, A = low, B = high };
            case Vfx3DCurveMode.Curve:
                return new Vfx3DValue { Kind = Vfx3DValueKind.Curve, CurveA = v.Kind == Vfx3DValueKind.TwoCurves ? Clone(v.CurveA) : Flat(low) };
            default:
                var a = Clone(v.CurveA) ?? Flat(low);
                var b = Clone(v.CurveB ?? v.CurveA) ?? Flat(high);
                return new Vfx3DValue { Kind = Vfx3DValueKind.TwoCurves, CurveA = a, CurveB = b };
        }
    }

    private static float Start(Vfx3DCurve c) => c.Keys.Count > 0 ? c.Keys[0].Value * c.Multiplier : 0f;

    public static Vfx3DCurve Flat(float value) => value == 0f
        ? new Vfx3DCurve { Keys = [new() { Time = 0, Value = 0 }, new() { Time = 1, Value = 0 }] }
        : new Vfx3DCurve { Multiplier = value, Keys = [new() { Time = 0, Value = 1 }, new() { Time = 1, Value = 1 }] };

    // ---- a MinMaxGradient's form ----

    public static readonly string[] ColorModeLabels = ["Color", "Gradient", "Random Between Two Colors", "Random Between Two Gradients", "Random Color", "Two Colors by Strength", "Two Gradients by Strength"];

    public static Vfx3DColorMode ColorMode(Vfx3DValue v) => v.Kind switch
    {
        Vfx3DValueKind.Gradient => Vfx3DColorMode.Gradient,
        Vfx3DValueKind.TwoColors => v.ByStrength ? Vfx3DColorMode.ColorsByStrength : Vfx3DColorMode.TwoColors,
        Vfx3DValueKind.TwoGradients => v.ByStrength ? Vfx3DColorMode.GradientsByStrength : Vfx3DColorMode.TwoGradients,
        Vfx3DValueKind.RandomColor => Vfx3DColorMode.RandomColor,
        _ => Vfx3DColorMode.Color,
    };

    public static Vfx3DValue ToColorMode(Vfx3DValue v, Vfx3DColorMode mode)
    {
        if (ColorMode(v) == mode) return Clone(v);
        if (mode is Vfx3DColorMode.ColorsByStrength or Vfx3DColorMode.GradientsByStrength)
        {
            var two = ToColorMode(v, mode == Vfx3DColorMode.ColorsByStrength ? Vfx3DColorMode.TwoColors : Vfx3DColorMode.TwoGradients);
            two.ByStrength = true;
            return two;
        }
        var (a, b) = v.Kind switch
        {
            Vfx3DValueKind.TwoColors => (v.ColorA, v.ColorB),
            Vfx3DValueKind.Gradient or Vfx3DValueKind.RandomColor => (v.GradientA!.Evaluate(0), v.GradientA!.Evaluate(1)),
            Vfx3DValueKind.TwoGradients => (v.GradientA!.Evaluate(0), v.GradientB!.Evaluate(0)),
            _ => (v.ColorA, v.ColorA),
        };
        var g = v.Kind is Vfx3DValueKind.Gradient or Vfx3DValueKind.RandomColor or Vfx3DValueKind.TwoGradients ? Clone(v.GradientA)! : Solid(a);
        return mode switch
        {
            Vfx3DColorMode.Color => new Vfx3DValue { Kind = Vfx3DValueKind.Color, ColorA = a, ColorB = a },
            Vfx3DColorMode.TwoColors => new Vfx3DValue { Kind = Vfx3DValueKind.TwoColors, ColorA = a, ColorB = b },
            Vfx3DColorMode.Gradient => new Vfx3DValue { Kind = Vfx3DValueKind.Gradient, GradientA = g },
            Vfx3DColorMode.RandomColor => new Vfx3DValue { Kind = Vfx3DValueKind.RandomColor, GradientA = v.Kind == Vfx3DValueKind.TwoColors ? Two(a, b) : g },
            _ => new Vfx3DValue { Kind = Vfx3DValueKind.TwoGradients, GradientA = g, GradientB = v.Kind == Vfx3DValueKind.TwoColors ? Solid(b) : Clone(v.GradientB ?? g)! },
        };
    }

    public static Vfx3DGradient Solid(Vector4 c) => new() { ColorKeys = [(0f, c with { W = 1 }), (1f, c with { W = 1 })], AlphaKeys = [(0f, c.W), (1f, c.W)], HasAlpha = true };

    private static Vfx3DGradient Two(Vector4 a, Vector4 b) => new() { ColorKeys = [(0f, a with { W = 1 }), (1f, b with { W = 1 })], AlphaKeys = [(0f, a.W), (1f, b.W)], HasAlpha = true };

    // ---- words as Unity labels them ----

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["oldestInFront"] = "Oldest in Front", ["youngestInFront"] = "Youngest in Front", ["coneVolume"] = "Cone Volume",
        ["boxShell"] = "Box Shell", ["boxEdge"] = "Box Edge", ["fps"] = "FPS", ["wholeSheet"] = "Whole Sheet", ["singleRow"] = "Single Row",
        ["stretchedBillboard"] = "Stretched Billboard", ["horizontalBillboard"] = "Horizontal Billboard", ["verticalBillboard"] = "Vertical Billboard",
    };

    // `stretchedBillboard` is "Stretched Billboard".
    public static string OptionLabel(string word)
    {
        if (Labels.TryGetValue(word, out var label)) return label;
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < word.Length; i++)
        {
            if (i == 0) sb.Append(char.ToUpperInvariant(word[0]));
            else if (char.IsUpper(word[i])) sb.Append(' ').Append(word[i]);
            else sb.Append(word[i]);
        }
        return sb.ToString();
    }

    // ---- what Unity's inspector shows ----

    // Whether a setting is shown for the emitter as it is now (a setting the file says is
    // always shown, so every line of the file is in the inspector).
    public static bool IsShown(Vfx3DEmitterSource e, Vfx3DTerm term)
    {
        if (e.Settings.Any(s => s.Term == term)) return true;
        bool Flag(string place, string word) => e.Get(place, word)?.Bool ?? false;
        string Word(string place, string word, string unsaid) => e.Get(place, word)?.Text ?? unsaid;
        switch (term.Place)
        {
            case Vfx3DVocabulary.Emitter:
                return term.Word switch
                {
                    "startSizeY" or "startSizeZ" => Flag("", "startSize3D"),
                    "startRotationX" or "startRotationY" => Flag("", "startRotation3D"),
                    "prewarm" => e.Get("", "looping")?.Bool ?? true,
                    _ => true,
                };
            case Vfx3DVocabulary.Shape:
            {
                var shape = Word(Vfx3DVocabulary.Shape, "shapeType", "cone");
                return term.Word switch
                {
                    "angle" => shape is "cone" or "coneVolume",
                    "radius" => shape is "sphere" or "hemisphere" or "cone" or "coneVolume" or "circle" or "edge" or "donut",
                    "radiusThickness" => shape is "sphere" or "hemisphere" or "cone" or "coneVolume" or "circle" or "donut",
                    "arc" => shape is "cone" or "coneVolume" or "circle" or "donut",
                    "arcMode" => shape is "cone" or "coneVolume" or "circle" or "donut" or "sphere" or "hemisphere" or "edge",
                    "arcJitter" => Word(Vfx3DVocabulary.Shape, "arcMode", "random") == "burstSpread",
                    "arcStart" => shape != "edge" && Word(Vfx3DVocabulary.Shape, "arcMode", "random") == "burstSpread",
                    "length" => shape is "coneVolume",
                    "donutRadius" => shape is "donut",
                    _ => true,
                };
            }
            case Vfx3DVocabulary.Limit:
            {
                var separate = Flag(Vfx3DVocabulary.Limit, "separateAxes");
                return term.Word switch
                {
                    "speed" => !separate,
                    "limitX" or "limitY" or "limitZ" or "space" => separate,
                    _ => true,
                };
            }
            case Vfx3DVocabulary.SizeLife:
            case Vfx3DVocabulary.SizeSpeed:
            case Vfx3DVocabulary.RotationLife:
                return term.Word is not ("y" or "z" or "x") || Flag(term.Place, "separateAxes");
            case Vfx3DVocabulary.Noise:
                return term.Word is not ("strengthY" or "strengthZ") || Flag(Vfx3DVocabulary.Noise, "separateAxes");
            case Vfx3DVocabulary.Sheet:
            {
                var time = Word(Vfx3DVocabulary.Sheet, "timeMode", "lifetime");
                var single = Word(Vfx3DVocabulary.Sheet, "animation", "wholeSheet") == "singleRow";
                return term.Word switch
                {
                    "mode" => false,
                    "rowMode" => single,
                    "row" => single && Word(Vfx3DVocabulary.Sheet, "rowMode", "custom") == "custom",
                    "frameOverTime" => time != "fps",
                    "speedRange" => time == "speed",
                    "fps" => time == "fps",
                    _ => true,
                };
            }
            case Vfx3DVocabulary.Renderer:
            {
                var mode = Word(Vfx3DVocabulary.Renderer, "renderMode", "billboard");
                return term.Word switch
                {
                    "velocityScale" or "lengthScale" => mode == "stretchedBillboard",
                    "mesh" or "maxMeshSize" => mode == "mesh",
                    "silhouette" => mode is not ("mesh" or "none"),
                    "hollow" => mode is not ("mesh" or "none") && Word(Vfx3DVocabulary.Renderer, "silhouette", "soft") != "soft",
                    "sides" => mode is not ("mesh" or "none") && Word(Vfx3DVocabulary.Renderer, "silhouette", "soft") == "round",
                    "yieldLeast" or "yieldAge" => Flag(Vfx3DVocabulary.Renderer, "yields"),
                    "yieldCorners" => mode == "mesh" && Flag(Vfx3DVocabulary.Renderer, "yields"),
                    "renderAlignment" or "pivot" => mode is "billboard" or "mesh",
                    _ => true,
                };
            }
            case Vfx3DVocabulary.Trails:
                return term.Word is not ("worldSpace") || Word("", "simulationSpace", "local") == "local";
            case Vfx3DVocabulary.Collision:
                return term.Word is not "collisionQuality" || Word(Vfx3DVocabulary.Collision, "type", "planes") == "world";
        }
        return true;
    }

    // The emitter's own settings shown on its row (where it is) and those of Main (Unity's
    // main module: how it runs and its start values).
    public static bool IsPlacement(Vfx3DTerm term) => term.Place == Vfx3DVocabulary.Emitter && term.Word is "position" or "rotation";

    // ---- modules by category ----

    public static Vfx3DCategory Category(string module) => module switch
    {
        Vfx3DVocabulary.Emission or Vfx3DVocabulary.Shape or Vfx3DVocabulary.SubEmitters => Vfx3DCategory.Spawn,
        Vfx3DVocabulary.Velocity or Vfx3DVocabulary.Limit or Vfx3DVocabulary.Inherit or Vfx3DVocabulary.Force or Vfx3DVocabulary.Noise or Vfx3DVocabulary.Collision => Vfx3DCategory.Motion,
        Vfx3DVocabulary.SizeLife or Vfx3DVocabulary.SizeSpeed => Vfx3DCategory.Size,
        Vfx3DVocabulary.ColorLife or Vfx3DVocabulary.ColorSpeed => Vfx3DCategory.Color,
        Vfx3DVocabulary.RotationLife => Vfx3DCategory.Rotation,
        _ => Vfx3DCategory.Look,
    };

    // The modules an emitter's stack shows: those in use or written, in Unity's order.
    public static IEnumerable<Vfx3DModule> StackModules(Vfx3DEmitterSource e) =>
        Vfx3DVocabulary.Modules.Where(m => m.OnUnlessSaid || e.Modules.Any(x => x.Word == m.Word));

    // What the Add Module menu offers: the modules not written, by category, in Unity's order.
    public static IEnumerable<(Vfx3DCategory Category, Vfx3DModule[] Modules)> AddableModules(Vfx3DEmitterSource e) =>
        Enum.GetValues<Vfx3DCategory>()
            .Select(c => (c, Vfx3DVocabulary.Modules.Where(m => Category(m.Word) == c && !m.OnUnlessSaid && !e.Modules.Any(x => x.Word == m.Word)).ToArray()))
            .Where(x => x.Item2.Length > 0);

    public static string UniqueName(IEnumerable<string> names, string wanted)
    {
        var set = names.ToHashSet();
        if (!set.Contains(wanted)) return wanted;
        var stem = wanted.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd('_');
        if (stem.Length == 0) stem = "emitter";
        for (var i = 2; ; i++)
            if (!set.Contains($"{stem}_{i}")) return $"{stem}_{i}";
    }

    // ---- the curve editor's keys ----

    // A number as a key keeps it: to a thousandth (finer than a pixel of the graph).
    public static float Round(float v) => MathF.Round(v * 1000f) / 1000f;

    // The key at `index` moved to (time, value), kept between its neighbours' times (never onto
    // them: that would make a step). Its tangents stay as they are: a written slope is kept (the
    // curve keeps its ease), the auto ones follow the keys.
    public static void MoveKey(Vfx3DCurve c, int index, float time, float value)
    {
        var keys = c.Keys;
        var min = index > 0 ? keys[index - 1].Time + 0.001f : 0f;
        var max = index < keys.Count - 1 ? keys[index + 1].Time - 0.001f : 1f;
        if (index == 0 && keys.Count > 1 && keys[0].Time == 0f) max = 0f;          // the ends stay at 0 and 1
        if (index == keys.Count - 1 && keys.Count > 1 && keys[^1].Time == 1f) min = 1f;
        keys[index] = keys[index] with { Time = Round(Math.Clamp(time, min, MathF.Max(min, max))), Value = Round(value) };
    }

    // A key added on the curve at `time` (as Unity's double click): its index, -1 if a key is
    // there. It is Clamped Auto, and lies on the curve as it was.
    public static int AddKey(Vfx3DCurve c, float time)
    {
        time = Round(Math.Clamp(time, 0f, 1f));
        if (c.Keys.Any(k => MathF.Abs(k.Time - time) < 0.001f)) return -1;
        var value = Round(c.Multiplier != 0f ? c.Evaluate(time) / c.Multiplier : 0f);
        var index = c.Keys.FindIndex(k => k.Time > time);
        if (index < 0) index = c.Keys.Count;
        c.Keys.Insert(index, new Vfx3DKey { Time = time, Value = value });
        return index;
    }

    // Two keys are left at least.
    public static bool RemoveKey(Vfx3DCurve c, int index)
    {
        if (c.Keys.Count <= 2 || index < 0 || index >= c.Keys.Count) return false;
        c.Keys.RemoveAt(index);
        return true;
    }

    // ---- a key's tangents (Unity's key menu and tangent handles) ----

    public enum KeyMode { ClampedAuto, Auto, FreeSmooth, Flat, Broken }

    public static readonly string[] KeyModeLabels = ["Clamped Auto", "Auto", "Free Smooth", "Flat", "Broken"];
    public static readonly Vfx3DTangentMode[] SideModes = [Vfx3DTangentMode.Free, Vfx3DTangentMode.Linear, Vfx3DTangentMode.Constant];

    // What Unity's key menu ticks for a key.
    public static KeyMode ModeOf(Vfx3DKey k)
    {
        if (k.Broken) return KeyMode.Broken;
        if (k.In == Vfx3DTangentMode.Auto) return KeyMode.Auto;
        if (k.In == Vfx3DTangentMode.Free) return k.InTangent == 0f && k.OutTangent == 0f ? KeyMode.Flat : KeyMode.FreeSmooth;
        return KeyMode.ClampedAuto;
    }

    // A slope as it is written: finite, to a thousandth.
    private static float Slope(float s) => float.IsFinite(s) ? Round(s) : 0f;

    public static void SetKeyMode(Vfx3DCurve c, int index, KeyMode mode)
    {
        var k = c.Keys[index];
        var (sIn, sOut) = c.Slopes(index);
        k = mode switch
        {
            KeyMode.ClampedAuto => k with { In = Vfx3DTangentMode.ClampedAuto, Out = Vfx3DTangentMode.ClampedAuto, InTangent = 0, OutTangent = 0, Broken = false },
            KeyMode.Auto => k with { In = Vfx3DTangentMode.Auto, Out = Vfx3DTangentMode.Auto, InTangent = 0, OutTangent = 0, Broken = false },
            KeyMode.Flat => k with { In = Vfx3DTangentMode.Free, Out = Vfx3DTangentMode.Free, InTangent = 0, OutTangent = 0, Broken = false },
            // Free Smooth keeps the slope the key has (its out side), now as written.
            KeyMode.FreeSmooth => k with { In = Vfx3DTangentMode.Free, Out = Vfx3DTangentMode.Free, InTangent = Slope(float.IsFinite(sOut) ? sOut : sIn), OutTangent = Slope(float.IsFinite(sOut) ? sOut : sIn), Broken = false },
            // Broken is a toggle: off, the key is Free Smooth at its out slope.
            _ when k.Broken => k with { In = Vfx3DTangentMode.Free, Out = Vfx3DTangentMode.Free, InTangent = Slope(sOut), OutTangent = Slope(sOut), Broken = false },
            _ => k with { In = Vfx3DTangentMode.Free, Out = Vfx3DTangentMode.Free, InTangent = Slope(sIn), OutTangent = Slope(sOut), Broken = true },
        };
        c.Keys[index] = k;
        Tidy(c, index);
    }

    // Unity's Left / Right / Both Tangents > Free, Linear, Constant: the key becomes Broken.
    public static void SetSideMode(Vfx3DCurve c, int index, bool left, bool right, Vfx3DTangentMode mode)
    {
        var k = c.Keys[index];
        var (sIn, sOut) = c.Slopes(index);
        // The sides as they are, as Broken keeps them: written where they were auto.
        if (k.In is Vfx3DTangentMode.ClampedAuto or Vfx3DTangentMode.Auto) k = k with { In = Vfx3DTangentMode.Free, InTangent = Slope(sIn) };
        if (k.Out is Vfx3DTangentMode.ClampedAuto or Vfx3DTangentMode.Auto) k = k with { Out = Vfx3DTangentMode.Free, OutTangent = Slope(sOut) };
        if (left) k = k with { In = mode, InTangent = mode == Vfx3DTangentMode.Free ? Slope(sIn) : 0f };
        if (right) k = k with { Out = mode, OutTangent = mode == Vfx3DTangentMode.Free ? Slope(sOut) : 0f };
        c.Keys[index] = k with { Broken = true };
    }

    // A tangent handle dragged: the side's slope (both, unless the key is Broken), written.
    public static void SetSlope(Vfx3DCurve c, int index, bool left, float slope)
    {
        var k = c.Keys[index];
        slope = Slope(slope);
        if (k.Broken)
            k = left ? k with { In = Vfx3DTangentMode.Free, InTangent = slope } : k with { Out = Vfx3DTangentMode.Free, OutTangent = slope };
        else k = k with { In = Vfx3DTangentMode.Free, Out = Vfx3DTangentMode.Free, InTangent = slope, OutTangent = slope };
        c.Keys[index] = k;
        Tidy(c, index);
    }

    // A smooth key whose written slope is what Clamped Auto gives says nothing (no tangent in the
    // file): the file stays as short as the curve allows.
    public static void Tidy(Vfx3DCurve c, int index)
    {
        var k = c.Keys[index];
        if (k.Broken || k.In != Vfx3DTangentMode.Free || k.Out != Vfx3DTangentMode.Free || k.InTangent != k.OutTangent) return;
        if (MathF.Abs(c.ClampedAuto(index) - k.InTangent) < 0.0015f)
            c.Keys[index] = k with { In = Vfx3DTangentMode.ClampedAuto, Out = Vfx3DTangentMode.ClampedAuto, InTangent = 0, OutTangent = 0 };
    }

    // ---- a module as Unity adds it ----

    // What Unity starts a module with where that differs from the word's unsaid value: Size over
    // Lifetime / by Speed a rising line, Color over Lifetime / by Speed a white gradient (so the
    // editor opens on the curve or gradient, not a constant that does nothing).
    public static IEnumerable<(string Word, Vfx3DValue Value)> StartingValues(string module) => module switch
    {
        Vfx3DVocabulary.SizeLife or Vfx3DVocabulary.SizeSpeed => [("size", new Vfx3DValue { Kind = Vfx3DValueKind.Curve, CurveA = Preset("Linear Up") })],
        Vfx3DVocabulary.ColorLife or Vfx3DVocabulary.ColorSpeed => [("color", new Vfx3DValue { Kind = Vfx3DValueKind.Gradient, GradientA = Solid(Vector4.One) })],
        _ => [],
    };

    public static string AddModule(string text, string emitter, string module)
    {
        var had = Vfx3DSource.Parse(text).Emitters.FirstOrDefault(e => e.Name == emitter)?.Modules.Any(m => m.Word == module) ?? true;
        text = Vfx3DTextEdit.AddModule(text, emitter, module);
        if (had) return text;                           // a module written and turned off keeps its values
        foreach (var (word, value) in StartingValues(module))
            text = Vfx3DTextEdit.SetSetting(text, emitter, module, word, value);
        // Unity's + under Planes adds a plane: ours starts with one, the effect's ground.
        if (module == Vfx3DVocabulary.Collision) text = Vfx3DTextEdit.AddPlane(text, emitter);
        return text;
    }

    // A setting set, or taken out with null, as the inspector does it. Collision's Type follows
    // Unity, which keeps the planes list as data under World: planes that say something stay,
    // but the effect's ground the module was given (`plane { }`, all defaults) goes, and comes
    // back when the type returns to Planes with no plane left.
    public static string SetSetting(string text, string emitter, string place, string word, Vfx3DValue? value)
    {
        text = value is { } v ? Vfx3DTextEdit.SetSetting(text, emitter, place, word, v) : Vfx3DTextEdit.RemoveSetting(text, emitter, place, word);
        return place == Vfx3DVocabulary.Collision && string.Equals(word, "type", StringComparison.OrdinalIgnoreCase)
            ? FollowCollisionType(text, emitter) : text;
    }

    public static string FollowCollisionType(string text, string emitter)
    {
        var e = Vfx3DSource.Parse(text).Emitters.FirstOrDefault(x => x.Name == emitter);
        if (e == null || !e.Modules.Any(m => m.Word == Vfx3DVocabulary.Collision)) return text;
        if ((e.Get(Vfx3DVocabulary.Collision, "type")?.Text ?? "planes") == "planes")
            return e.Planes.Count == 0 ? Vfx3DTextEdit.AddPlane(text, emitter) : text;
        for (var i = e.Planes.Count - 1; i >= 0; i--)
            if (e.Planes[i].Position == Vector3.Zero && e.Planes[i].Rotation == Vector3.Zero)
                text = Vfx3DTextEdit.RemovePlane(text, emitter, i);
        return text;
    }

    // A new sub-emitter plays once per parent particle, so it starts as a small one-shot burst
    // (an emitter's defaults, 10 a second over a 5 s loop, would be 50 particles a death).
    public static string AddSubEmitter(string text, string parent, string trigger, string name)
    {
        text = Vfx3DTextEdit.AddEmitter(text, name);
        text = Vfx3DTextEdit.SetSettingText(text, name, Vfx3DVocabulary.Emitter, "duration", "1");
        text = Vfx3DTextEdit.SetSettingText(text, name, Vfx3DVocabulary.Emitter, "looping", "#false");
        text = Vfx3DTextEdit.SetSettingText(text, name, Vfx3DVocabulary.Emitter, "startLifetime", "1");
        text = Vfx3DTextEdit.SetSettingText(text, name, Vfx3DVocabulary.Emitter, "startSpeed", "1");
        text = Vfx3DTextEdit.SetSettingText(text, name, Vfx3DVocabulary.Emission, "rateOverTime", "0");
        text = Vfx3DTextEdit.AddBurst(text, name, "burst { time 0; count 5 }");
        return Vfx3DTextEdit.AddSubEmitter(text, parent, trigger, name);
    }

    public static readonly string[] CurvePresets = ["Linear Up", "Linear Down", "Ease In", "Ease Out", "Bell"];

    public static Vfx3DCurve Preset(string name, float multiplier = 1f) => name switch
    {
        "Linear Down" => new() { Multiplier = multiplier, Keys = [new() { Time = 0, Value = 1 }, new() { Time = 1, Value = 0 }] },
        "Ease In" => new() { Multiplier = multiplier, Keys = [Key(0, 0, 0), Key(1, 1, 2)] },
        "Ease Out" => new() { Multiplier = multiplier, Keys = [Key(0, 0, 2), Key(1, 1, 0)] },
        "Bell" => new() { Multiplier = multiplier, Keys = [new() { Time = 0, Value = 0 }, new() { Time = 0.5f, Value = 1 }, new() { Time = 1, Value = 0 }] },
        _ => new() { Multiplier = multiplier, Keys = [new() { Time = 0, Value = 0 }, new() { Time = 1, Value = 1 }] },
    };

    // A preset fitted to the graph's range (as Unity's fill its graph from bottom to top): its
    // 0..1 keys put at lo..hi, the slopes scaled with them. A curve keyed 0..3 gets 0..3.
    public static Vfx3DCurve Preset(string name, float multiplier, float lo, float hi)
    {
        var c = Preset(name, multiplier);
        var span = hi - lo;
        for (var i = 0; i < c.Keys.Count; i++)
        {
            var k = c.Keys[i];
            k.Value = Round(lo + k.Value * span);
            k.InTangent = Round(k.InTangent * span);
            k.OutTangent = Round(k.OutTangent * span);
            c.Keys[i] = k;
        }
        return c;
    }

    private static Vfx3DKey Key(float t, float v, float tangent) => new() { Time = t, Value = v, InTangent = tangent, OutTangent = tangent, HasIn = true, HasOut = true };

    // The values a graph shows: its keys' (without the multiplier), 0 to 1 at least.
    public static (float Min, float Max) GraphRange(params Vfx3DCurve?[] curves)
    {
        float min = 0f, max = 1f;
        foreach (var c in curves)
        {
            if (c == null) continue;
            foreach (var k in c.Keys)
            {
                min = MathF.Min(min, k.Value);
                max = MathF.Max(max, k.Value);
            }
        }
        return (min, max);
    }

    // ---- the gradient editor's keys ----

    // A gradient with its alpha written as Unity's are: alpha keys of their own (taken from the
    // colour keys' alpha where it had none).
    public static void SplitAlpha(Vfx3DGradient g)
    {
        if (g.HasAlpha) return;
        g.AlphaKeys = g.ColorKeys.Select(k => (k.Time, k.Color.W)).ToList();
        if (g.AlphaKeys.Count == 0) g.AlphaKeys.Add((0f, 1f));
        g.ColorKeys = g.ColorKeys.Select(k => (k.Time, k.Color with { W = 1f })).ToList();
        g.HasAlpha = true;
    }

    // Keys stay in time order: the one moved, its new index.
    public static int MoveColorKey(Vfx3DGradient g, int index, float time)
    {
        var key = g.ColorKeys[index];
        g.ColorKeys.RemoveAt(index);
        return Insert(g.ColorKeys, (Round(Math.Clamp(time, 0f, 1f)), key.Color));
    }

    public static int MoveAlphaKey(Vfx3DGradient g, int index, float time)
    {
        SplitAlpha(g);
        var key = g.AlphaKeys[index];
        g.AlphaKeys.RemoveAt(index);
        return Insert(g.AlphaKeys, (Round(Math.Clamp(time, 0f, 1f)), key.Alpha));
    }

    public static int AddColorKey(Vfx3DGradient g, float time)
    {
        time = Round(Math.Clamp(time, 0f, 1f));
        var c = g.Evaluate(time);
        return Insert(g.ColorKeys, (time, g.HasAlpha ? c with { W = 1f } : c));
    }

    public static int AddAlphaKey(Vfx3DGradient g, float time)
    {
        SplitAlpha(g);
        time = Round(Math.Clamp(time, 0f, 1f));
        return Insert(g.AlphaKeys, (time, Round(g.Evaluate(time).W)));
    }

    // One of each is left at least.
    public static bool RemoveColorKey(Vfx3DGradient g, int index)
    {
        if (g.ColorKeys.Count <= 1) return false;
        g.ColorKeys.RemoveAt(index);
        return true;
    }

    public static bool RemoveAlphaKey(Vfx3DGradient g, int index)
    {
        SplitAlpha(g);
        if (g.AlphaKeys.Count <= 1) return false;
        g.AlphaKeys.RemoveAt(index);
        return true;
    }

    private static int Insert<T>(List<(float Time, T Value)> keys, (float Time, T Value) key)
    {
        var i = keys.FindIndex(k => k.Time > key.Time);
        if (i < 0) i = keys.Count;
        keys.Insert(i, key);
        return i;
    }
}
