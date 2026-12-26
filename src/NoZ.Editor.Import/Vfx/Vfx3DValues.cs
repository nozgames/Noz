//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A setting's value as the file says it, kept whole (keys and tangents, gradient keys) so it
//  can be written back and edited; baked to the runtime's sampled tables by Vfx3DSource.
//
//  Every MinMaxCurve setting takes Unity's four forms, every MinMaxGradient its five:
//
//      startSpeed 2                          Constant
//      startSpeed 1 .. 3                     Random Between Two Constants
//      size curve {                          Curve: `key <time 0..1> <value>`, a key a line;
//          multiplier 2                      `multiplier` scales every value (default 1)
//          key 0 0 outTangent=4              tangent=, inTangent=, outTangent= set slopes
//          key 1 1                           (unsaid: smooth, a two-key curve is a line)
//      }
//      size randomBetween { curve { ... } curve { ... } }      Random Between Two Curves
//
//      hollow byStrength 0.9 .. 0.5          Between two by the strength the game plays the effect
//      size byStrength { curve { ... } curve { ... } }         with (0 the first, 1 the second),
//                                            not by chance; colors the same (NoZ's)
//
//      startColor "#FFC080"                  Color ("#RRGGBB", "#RRGGBBAA" or r g b [a] numbers,
//                                            which may go above 1 for glow)
//      startColor "#FFC080" .. "#FF6020"     Random Between Two Colors
//      color gradient {                      Gradient: color keys, and alpha keys in `alpha`
//          key 0 "#FFFFFF"                   (without an alpha block, the color keys' alpha)
//          key 1 "#FF4000"
//          alpha { key 0 1; key 1 0 }
//      }
//      startColor randomBetween { gradient { ... } gradient { ... } }   Two Gradients
//      startColor randomColor { key 0 "#FF0000"; key 1 "#0000FF" }      a color picked along it
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public enum Vfx3DValueKind { None, Number, Numbers, Range, Curve, TwoCurves, Color, TwoColors, Gradient, TwoGradients, RandomColor, Word, Bool, Text }

// A side of a key, as Unity's curve editor names it: unsaid it is Clamped Auto (smooth through
// the neighbours, never overshooting); Free is a written slope, Linear points at the neighbour on
// its side, Constant holds the value (a step), Auto is smooth without the clamp.
public enum Vfx3DTangentMode : byte { ClampedAuto, Free, Linear, Constant, Auto }

public struct Vfx3DKey
{
    public float Time, Value, InTangent, OutTangent;
    public Vfx3DTangentMode In, Out;
    // Unity's Broken: the two sides written apart (`inTangent=` / `outTangent=`), each its own.
    public bool Broken;

    public bool HasIn { readonly get => In == Vfx3DTangentMode.Free; set => In = value ? Vfx3DTangentMode.Free : Vfx3DTangentMode.ClampedAuto; }
    public bool HasOut { readonly get => Out == Vfx3DTangentMode.Free; set => Out = value ? Vfx3DTangentMode.Free : Vfx3DTangentMode.ClampedAuto; }
}

public sealed class Vfx3DCurve
{
    public float Multiplier = 1f;
    public List<Vfx3DKey> Keys = [];

    // A key's slopes (value per unit time, without the multiplier). Unity's Clamped Auto where the
    // file gives none (its curve editor's default): through the neighbours, flat at a peak or
    // trough, and never so steep the curve swings past a neighbour (at most three times the
    // shallower side's slope); an end key leans toward its one neighbour, so two keys make a
    // line. Constant is +infinity (the segment holds its first key's value).
    public (float In, float Out) Slopes(int i)
    {
        var k = Keys[i];
        return (Side(i, k.In, k.InTangent, before: true), Side(i, k.Out, k.OutTangent, before: false));
    }

    // What a key's slopes are as Clamped Auto, whatever it says.
    public float ClampedAuto(int i) => Side(i, Vfx3DTangentMode.ClampedAuto, 0f, before: false);

    private float Between(int a, int b) => Keys[b].Time - Keys[a].Time > 1e-6f ? (Keys[b].Value - Keys[a].Value) / (Keys[b].Time - Keys[a].Time) : 0f;

    private float Side(int i, Vfx3DTangentMode mode, float written, bool before)
    {
        var n = Keys.Count;
        switch (mode)
        {
            case Vfx3DTangentMode.Free: return written;
            case Vfx3DTangentMode.Constant: return float.PositiveInfinity;
            case Vfx3DTangentMode.Linear:
                if (n < 2) return 0f;
                if (before) return i > 0 ? Between(i - 1, i) : Between(0, 1);
                return i < n - 1 ? Between(i, i + 1) : Between(n - 2, n - 1);
        }
        if (n < 2) return 0f;
        if (i == 0) return Between(0, 1);
        if (i == n - 1) return Between(i - 1, i);
        if (mode == Vfx3DTangentMode.Auto) return Between(i - 1, i + 1);
        var b = Between(i - 1, i);
        var a = Between(i, i + 1);
        if (b == 0f || a == 0f || b > 0f != a > 0f) return 0f;
        var limit = 3f * MathF.Min(MathF.Abs(b), MathF.Abs(a));
        return Math.Clamp(Between(i - 1, i + 1), -limit, limit);
    }

    // Hermite between keys (Unity's), held flat before the first and after the last.
    public float Evaluate(float t)
    {
        if (Keys.Count == 0) return 0f;
        if (t <= Keys[0].Time) return Keys[0].Value * Multiplier;
        if (t >= Keys[^1].Time) return Keys[^1].Value * Multiplier;
        var i = 0;
        while (i < Keys.Count - 2 && t > Keys[i + 1].Time) i++;
        var a = Keys[i];
        var b = Keys[i + 1];
        var dt = b.Time - a.Time;
        if (dt <= 1e-6f) return b.Value * Multiplier;
        var s = (t - a.Time) / dt;
        var out0 = Slopes(i).Out;
        var in1 = Slopes(i + 1).In;
        if (float.IsInfinity(out0) || float.IsInfinity(in1)) return a.Value * Multiplier;   // Constant: a step
        var m0 = out0 * dt;
        var m1 = in1 * dt;
        var s2 = s * s; var s3 = s2 * s;
        var v = (2 * s3 - 3 * s2 + 1) * a.Value + (s3 - 2 * s2 + s) * m0 + (-2 * s3 + 3 * s2) * b.Value + (s3 - s2) * m1;
        return v * Multiplier;
    }
}

public sealed class Vfx3DGradient
{
    public List<(float Time, Vector4 Color)> ColorKeys = [];
    public List<(float Time, float Alpha)> AlphaKeys = [];
    public bool HasAlpha;       // an `alpha` block (else alpha comes from the color keys)
    public bool Fixed;          // stepped, not blended

    public Vector4 Evaluate(float t)
    {
        var color = Sample(ColorKeys, t, Fixed);
        if (HasAlpha)
        {
            var alphas = AlphaKeys;
            float a;
            if (alphas.Count == 0) a = 1f;
            else if (t <= alphas[0].Time) a = alphas[0].Alpha;
            else if (t >= alphas[^1].Time) a = alphas[^1].Alpha;
            else
            {
                var i = 0;
                while (i < alphas.Count - 2 && t > alphas[i + 1].Time) i++;
                var span = alphas[i + 1].Time - alphas[i].Time;
                var s = Fixed || span <= 1e-6f ? 1f : (t - alphas[i].Time) / span;
                a = alphas[i].Alpha + (alphas[i + 1].Alpha - alphas[i].Alpha) * s;
            }
            color.W = a;
        }
        return color;
    }

    private static Vector4 Sample(List<(float Time, Vector4 Color)> keys, float t, bool stepped)
    {
        if (keys.Count == 0) return Vector4.One;
        if (t <= keys[0].Time) return keys[0].Color;
        if (t >= keys[^1].Time) return keys[^1].Color;
        var i = 0;
        while (i < keys.Count - 2 && t > keys[i + 1].Time) i++;
        var span = keys[i + 1].Time - keys[i].Time;
        if (stepped) return keys[i + 1].Color;
        return Vector4.Lerp(keys[i].Color, keys[i + 1].Color, span <= 1e-6f ? 1f : (t - keys[i].Time) / span);
    }
}

public sealed class Vfx3DValue
{
    public Vfx3DValueKind Kind;
    public float A, B;
    public float[] Numbers = [];
    public string Text = "";
    public bool Bool;
    public bool ByStrength;             // of a Range and the Two kinds: the play's strength picks, not chance
    public int Index;                   // an enum word's option index
    public Vfx3DCurve? CurveA, CurveB;
    public Vector4 ColorA, ColorB;
    public Vfx3DGradient? GradientA, GradientB;
    public int Line, Column;

    public Vector3 Vector => Numbers.Length >= 3 ? new Vector3(Numbers[0], Numbers[1], Numbers[2]) : Numbers.Length == 1 ? new Vector3(Numbers[0]) : Vector3.Zero;
    public Vector2 Vector2 => Numbers.Length >= 2 ? new Vector2(Numbers[0], Numbers[1]) : Vector2.Zero;

    public static Vfx3DValue Constant(float value) => new() { Kind = Vfx3DValueKind.Number, A = value, B = value };
}

public static class Vfx3DValues
{
    // ---- reading ----

    public static Vfx3DValue? ReadCurve(Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        var v = entry.Values;
        var by = v.Count > 0 && v[0].IsWord("byStrength");
        var value = new Vfx3DValue { Line = entry.Line, Column = entry.Column, ByStrength = by };
        if (by && v.Count == 4) v = v.GetRange(1, 3);
        if (v.Count == 1 && v[0].Kind == Vfx3DTokenKind.Number && entry.Children == null)
        {
            value.Kind = Vfx3DValueKind.Number;
            value.A = value.B = v[0].Number;
            return value;
        }
        if (v.Count == 3 && v[0].Kind == Vfx3DTokenKind.Number && v[1].Kind == Vfx3DTokenKind.Range && v[2].Kind == Vfx3DTokenKind.Number)
        {
            value.Kind = Vfx3DValueKind.Range;
            value.A = v[0].Number;
            value.B = v[2].Number;
            return value;
        }
        if (v.Count == 1 && v[0].IsWord("curve") && entry.Children != null)
        {
            value.Kind = Vfx3DValueKind.Curve;
            value.CurveA = ReadKeys(entry, entry.Children, errors);
            return value.CurveA != null ? value : null;
        }
        if (v.Count == 1 && (by || v[0].IsWord("randomBetween")) && entry.Children != null)
        {
            var multiplier = 1f;
            var curves = new List<Vfx3DCurve>();
            foreach (var child in entry.Children)
            {
                if (Is(child, "multiplier") && child.Values.Count == 1 && child.Values[0].Kind == Vfx3DTokenKind.Number) multiplier = child.Values[0].Number;
                else if (Is(child, "curve") && child.Children != null && ReadKeys(child, child.Children, errors) is { } c) curves.Add(c);
                else Error(errors, child, $"`{child.Name}`: {v[0].Text} holds two `curve {{ ... }}` blocks (and an optional multiplier)");
            }
            if (curves.Count != 2) { Error(errors, entry, $"`{entry.Name} {v[0].Text}` needs exactly two curves"); return null; }
            curves[0].Multiplier *= multiplier;
            curves[1].Multiplier *= multiplier;
            value.Kind = Vfx3DValueKind.TwoCurves;
            value.CurveA = curves[0];
            value.CurveB = curves[1];
            return value;
        }
        Error(errors, entry, $"`{entry.Name}` takes a number, a range `a .. b`, `curve {{ key <t> <v> ... }}` or `randomBetween {{ curve {{ }} curve {{ }} }}`, with `byStrength` before the range or instead of `randomBetween` where the play's strength picks, not `{Join(v)}`");
        return null;
    }

    private static Vfx3DCurve? ReadKeys(Vfx3DEntry owner, List<Vfx3DEntry> children, List<Vfx3DDiagnostic> errors)
    {
        var curve = new Vfx3DCurve();
        foreach (var child in children)
        {
            if (Is(child, "multiplier") && child.Values.Count == 1 && child.Values[0].Kind == Vfx3DTokenKind.Number)
            {
                curve.Multiplier = child.Values[0].Number;
                continue;
            }
            if (!Is(child, "key") || child.Values.Count != 2 || child.Values[0].Kind != Vfx3DTokenKind.Number || child.Values[1].Kind != Vfx3DTokenKind.Number)
            {
                Error(errors, child, "a curve's lines are `key <time 0..1> <value> [tangent=s inTangent=s outTangent=s]` and `multiplier <n>`");
                continue;
            }
            var key = new Vfx3DKey { Time = child.Values[0].Number, Value = child.Values[1].Number };
            foreach (var (name, token) in child.Properties)
            {
                var both = name.Equals("tangent", StringComparison.OrdinalIgnoreCase);
                var isIn = name.Equals("inTangent", StringComparison.OrdinalIgnoreCase);
                var isOut = name.Equals("outTangent", StringComparison.OrdinalIgnoreCase);
                if (!both && !isIn && !isOut) { Error(errors, child, $"unknown key property `{name}=` (tangent, inTangent, outTangent)"); continue; }
                Vfx3DTangentMode mode;
                var slope = 0f;
                if (token.Kind == Vfx3DTokenKind.Number) { mode = Vfx3DTangentMode.Free; slope = token.Number; }
                else if (token.IsWord("linear") && !both) mode = Vfx3DTangentMode.Linear;
                else if (token.IsWord("constant") && !both) mode = Vfx3DTangentMode.Constant;
                else if (token.IsWord("auto") && both) mode = Vfx3DTangentMode.Auto;
                else
                {
                    Error(errors, child, both ? "`tangent=` takes a slope or `auto`" : $"`{name}=` takes a slope, `linear` or `constant`");
                    continue;
                }
                if (both || isIn) { key.In = mode; key.InTangent = slope; }
                if (both || isOut) { key.Out = mode; key.OutTangent = slope; }
                if (!both) key.Broken = true;
            }
            if (key.Time is < 0f or > 1f) Error(errors, child, $"key time {Vfx3DText.Number(key.Time)} is outside 0..1");
            if (curve.Keys.Count > 0 && key.Time < curve.Keys[^1].Time) Error(errors, child, "keys must be in time order");
            curve.Keys.Add(key);
        }
        if (curve.Keys.Count == 0) { Error(errors, owner, $"`{owner.Name}` curve has no keys"); return null; }
        return curve;
    }

    public static Vfx3DValue? ReadColor(Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        var v = entry.Values;
        var by = v.Count > 0 && v[0].IsWord("byStrength");
        var value = new Vfx3DValue { Line = entry.Line, Column = entry.Column, ByStrength = by };
        if (by && v.Count > 1 && v.Exists(t => t.Kind == Vfx3DTokenKind.Range)) v = v.GetRange(1, v.Count - 1);
        if (v.Count == 1 && entry.Children != null && (v[0].IsWord("gradient") || v[0].IsWord("randomColor")))
        {
            var g = ReadGradient(entry, entry.Children, errors);
            if (g == null) return null;
            value.Kind = v[0].IsWord("gradient") ? Vfx3DValueKind.Gradient : Vfx3DValueKind.RandomColor;
            value.GradientA = g;
            return value;
        }
        if (v.Count == 1 && (by || v[0].IsWord("randomBetween")) && entry.Children != null)
        {
            var gradients = new List<Vfx3DGradient>();
            foreach (var child in entry.Children)
                if (Is(child, "gradient") && child.Children != null && ReadGradient(child, child.Children, errors) is { } g) gradients.Add(g);
                else Error(errors, child, $"a color's {v[0].Text} holds two `gradient {{ ... }}` blocks");
            if (gradients.Count != 2) { Error(errors, entry, $"`{entry.Name} {v[0].Text}` needs exactly two gradients"); return null; }
            value.Kind = Vfx3DValueKind.TwoGradients;
            value.GradientA = gradients[0];
            value.GradientB = gradients[1];
            return value;
        }
        var range = v.FindIndex(t => t.Kind == Vfx3DTokenKind.Range);
        if (range >= 0)
        {
            if (TryColor(v.GetRange(0, range), out var a) && TryColor(v.GetRange(range + 1, v.Count - range - 1), out var b))
            {
                value.Kind = Vfx3DValueKind.TwoColors;
                value.ColorA = a;
                value.ColorB = b;
                return value;
            }
        }
        else if (TryColor(v, out var c))
        {
            value.Kind = Vfx3DValueKind.Color;
            value.ColorA = value.ColorB = c;
            return value;
        }
        Error(errors, entry, $"`{entry.Name}` takes a color (\"#RRGGBB\", \"#RRGGBBAA\" or r g b [a]), two colors `a .. b`, `gradient {{ ... }}`, `randomBetween {{ gradient {{ }} gradient {{ }} }}` or `randomColor {{ ... }}`, with `byStrength` before two colors or instead of `randomBetween` where the play's strength picks, not `{Join(v)}`");
        return null;
    }

    private static Vfx3DGradient? ReadGradient(Vfx3DEntry owner, List<Vfx3DEntry> children, List<Vfx3DDiagnostic> errors)
    {
        var g = new Vfx3DGradient();
        foreach (var child in children)
        {
            if (Is(child, "key") && child.Values.Count >= 2 && child.Values[0].Kind == Vfx3DTokenKind.Number && TryColor(child.Values.GetRange(1, child.Values.Count - 1), out var color))
            {
                var time = child.Values[0].Number;
                if (time is < 0f or > 1f) Error(errors, child, $"key time {Vfx3DText.Number(time)} is outside 0..1");
                if (g.ColorKeys.Count > 0 && time < g.ColorKeys[^1].Time) Error(errors, child, "keys must be in time order");
                g.ColorKeys.Add((time, color));
            }
            else if (Is(child, "alpha") && child.Children != null)
            {
                g.HasAlpha = true;
                foreach (var key in child.Children)
                {
                    if (!Is(key, "key") || key.Values.Count != 2 || key.Values[0].Kind != Vfx3DTokenKind.Number || key.Values[1].Kind != Vfx3DTokenKind.Number)
                    {
                        Error(errors, key, "an alpha block's lines are `key <time 0..1> <alpha>`");
                        continue;
                    }
                    if (g.AlphaKeys.Count > 0 && key.Values[0].Number < g.AlphaKeys[^1].Time) Error(errors, key, "keys must be in time order");
                    g.AlphaKeys.Add((key.Values[0].Number, key.Values[1].Number));
                }
            }
            else if (Is(child, "fixed")) g.Fixed = child.Values.Count == 0 || child.Values[0].Kind == Vfx3DTokenKind.Bool && child.Values[0].Number != 0;
            else if (Is(child, "colorSpace")) { }      // accepted (Unity's); keys blend as written
            else Error(errors, child, "a gradient's lines are `key <time> <color>`, `alpha { key <time> <alpha> }` and `fixed #true`");
        }
        if (g.ColorKeys.Count == 0 && g.AlphaKeys.Count == 0) { Error(errors, owner, $"`{owner.Name}` gradient has no keys"); return null; }
        if (g.ColorKeys.Count == 0) g.ColorKeys.Add((0f, Vector4.One));
        return g;
    }

    public static bool TryColor(List<Vfx3DToken> tokens, out Vector4 color)
    {
        color = Vector4.One;
        if (tokens.Count == 1 && tokens[0].Kind == Vfx3DTokenKind.String) return TryHex(tokens[0].Text, out color);
        if (tokens.Count is 3 or 4 && tokens.TrueForAll(t => t.Kind == Vfx3DTokenKind.Number))
        {
            color = new Vector4(tokens[0].Number, tokens[1].Number, tokens[2].Number, tokens.Count == 4 ? tokens[3].Number : 1f);
            return true;
        }
        return false;
    }

    public static bool TryHex(string text, out Vector4 color)
    {
        color = Vector4.One;
        var s = text.StartsWith('#') ? text[1..] : text;
        if (s.Length is not (6 or 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits)) return false;
        if (s.Length == 6) bits = bits << 8 | 0xFF;
        color = new Vector4((bits >> 24 & 0xFF) / 255f, (bits >> 16 & 0xFF) / 255f, (bits >> 8 & 0xFF) / 255f, (bits & 0xFF) / 255f);
        return true;
    }

    private static bool Is(Vfx3DEntry entry, string word) => string.Equals(entry.Name, word, StringComparison.OrdinalIgnoreCase);
    private static string Join(List<Vfx3DToken> tokens) => string.Join(" ", tokens.Select(t => t.ToString()));
    public static void Error(List<Vfx3DDiagnostic> errors, Vfx3DEntry entry, string message) => errors.Add(new(entry.Line, entry.Column, message));

    // ---- writing ----

    public static string Color(Vector4 c)
    {
        var inRange = c.X is >= 0 and <= 1 && c.Y is >= 0 and <= 1 && c.Z is >= 0 and <= 1 && c.W is >= 0 and <= 1;
        static int B(float v) => (int)MathF.Round(v * 255f);
        if (inRange && Exact(c.X) && Exact(c.Y) && Exact(c.Z) && Exact(c.W))
            return c.W >= 1f ? $"\"#{B(c.X):X2}{B(c.Y):X2}{B(c.Z):X2}\"" : $"\"#{B(c.X):X2}{B(c.Y):X2}{B(c.Z):X2}{B(c.W):X2}\"";
        var n = $"{Vfx3DText.Number(c.X)} {Vfx3DText.Number(c.Y)} {Vfx3DText.Number(c.Z)}";
        return c.W == 1f ? n : n + " " + Vfx3DText.Number(c.W);
    }

    // A byte's value as written with 3 decimals (picked colors come back through the text) is
    // still that byte: bytes are 1/255 apart.
    private static bool Exact(float v) => MathF.Abs(MathF.Round(v * 255f) / 255f - v) < 6e-4f;

    // The value's text after its word; blocks end with a newline at `indent`.
    public static void Write(StringBuilder sb, Vfx3DValue value, string indent)
    {
        switch (value.Kind)
        {
            case Vfx3DValueKind.Number: sb.Append(Vfx3DText.Number(value.A)); break;
            case Vfx3DValueKind.Range: sb.Append(value.ByStrength ? "byStrength " : "").Append(Vfx3DText.Number(value.A)).Append(" .. ").Append(Vfx3DText.Number(value.B)); break;
            case Vfx3DValueKind.Numbers: sb.Append(string.Join(" ", value.Numbers.Select(Vfx3DText.Number))); break;
            case Vfx3DValueKind.Bool: sb.Append(value.Bool ? "#true" : "#false"); break;
            case Vfx3DValueKind.Word: sb.Append(value.Text); break;
            case Vfx3DValueKind.Text: sb.Append(Vfx3DText.Quote(value.Text)); break;
            case Vfx3DValueKind.Color: sb.Append(Color(value.ColorA)); break;
            case Vfx3DValueKind.TwoColors: sb.Append(value.ByStrength ? "byStrength " : "").Append(Color(value.ColorA)).Append(" .. ").Append(Color(value.ColorB)); break;
            case Vfx3DValueKind.Curve:
                sb.Append("curve ");
                WriteKeys(sb, value.CurveA!, indent);
                break;
            case Vfx3DValueKind.TwoCurves:
                sb.Append(value.ByStrength ? "byStrength {\n" : "randomBetween {\n");
                sb.Append(indent).Append("    curve ");
                WriteKeys(sb, value.CurveA!, indent + "    ");
                sb.Append('\n').Append(indent).Append("    curve ");
                WriteKeys(sb, value.CurveB!, indent + "    ");
                sb.Append('\n').Append(indent).Append('}');
                break;
            case Vfx3DValueKind.Gradient:
            case Vfx3DValueKind.RandomColor:
                sb.Append(value.Kind == Vfx3DValueKind.Gradient ? "gradient " : "randomColor ");
                WriteGradient(sb, value.GradientA!, indent);
                break;
            case Vfx3DValueKind.TwoGradients:
                sb.Append(value.ByStrength ? "byStrength {\n" : "randomBetween {\n");
                sb.Append(indent).Append("    gradient ");
                WriteGradient(sb, value.GradientA!, indent + "    ");
                sb.Append('\n').Append(indent).Append("    gradient ");
                WriteGradient(sb, value.GradientB!, indent + "    ");
                sb.Append('\n').Append(indent).Append('}');
                break;
        }
    }

    private static void WriteKeys(StringBuilder sb, Vfx3DCurve curve, string indent)
    {
        sb.Append("{\n");
        if (curve.Multiplier != 1f) sb.Append(indent).Append("    multiplier ").Append(Vfx3DText.Number(curve.Multiplier)).Append('\n');
        foreach (var k in curve.Keys)
        {
            sb.Append(indent).Append("    key ").Append(Vfx3DText.Number(k.Time)).Append(' ').Append(Vfx3DText.Number(k.Value));
            sb.Append(Tangents(k));
            sb.Append('\n');
        }
        sb.Append(indent).Append('}');
    }

    // A key's tangent properties as written after its time and value ("" for Clamped Auto).
    public static string Tangents(Vfx3DKey k)
    {
        static string Side(Vfx3DTangentMode mode, float slope) => mode switch
        {
            Vfx3DTangentMode.Linear => "linear",
            Vfx3DTangentMode.Constant => "constant",
            Vfx3DTangentMode.Auto => "auto",
            _ => Vfx3DText.Number(slope),
        };
        if (!k.Broken)
        {
            if (k.In == Vfx3DTangentMode.Free && k.Out == Vfx3DTangentMode.Free && k.InTangent == k.OutTangent) return " tangent=" + Vfx3DText.Number(k.InTangent);
            if (k.In == Vfx3DTangentMode.Auto && k.Out == Vfx3DTangentMode.Auto) return " tangent=auto";
        }
        var text = "";
        // A broken side that is Auto has no word of its own: it is written as the slope it has.
        if (k.In != Vfx3DTangentMode.ClampedAuto) text += " inTangent=" + Side(k.In == Vfx3DTangentMode.Auto ? Vfx3DTangentMode.Free : k.In, k.InTangent);
        if (k.Out != Vfx3DTangentMode.ClampedAuto) text += " outTangent=" + Side(k.Out == Vfx3DTangentMode.Auto ? Vfx3DTangentMode.Free : k.Out, k.OutTangent);
        return text;
    }

    private static void WriteGradient(StringBuilder sb, Vfx3DGradient g, string indent)
    {
        sb.Append("{\n");
        foreach (var (time, color) in g.ColorKeys)
            sb.Append(indent).Append("    key ").Append(Vfx3DText.Number(time)).Append(' ').Append(Color(g.HasAlpha ? color with { W = 1f } : color)).Append('\n');
        if (g.HasAlpha)
        {
            sb.Append(indent).Append("    alpha {\n");
            foreach (var (time, alpha) in g.AlphaKeys)
                sb.Append(indent).Append("        key ").Append(Vfx3DText.Number(time)).Append(' ').Append(Vfx3DText.Number(alpha)).Append('\n');
            sb.Append(indent).Append("    }\n");
        }
        if (g.Fixed) sb.Append(indent).Append("    fixed #true\n");
        sb.Append(indent).Append('}');
    }
}
