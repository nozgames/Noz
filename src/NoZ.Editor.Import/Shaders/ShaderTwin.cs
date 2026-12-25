//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .metal held against the .hlsl it is the hand-written twin of, as text, so on any machine: what the engine binds
//  by the .hlsl's numbers has to be found at the same numbers here (src/NoZ.Metal/README.md "The binding contract").
//  Wrong there, a shader compiles and draws with another's texture, or with every parameter moved.
//
//  Held: the functions, the bindings by name, kind and number, each field of a constant buffer at its byte, the vertex
//  inputs, what the fragment function writes, and the constants both name. Not held: that both compute the same.
//

using System.Globalization;
using System.Text.RegularExpressions;

namespace NoZ.Editor;

public static partial class ShaderTwin
{
    // What is wrong, a line each; empty: nothing found.
    public static List<string> Check(string hlslPath)
    {
        var metalPath = Msl.SourcePath(hlslPath);
        return File.Exists(metalPath) ? Compare(Dxc.Preprocess(hlslPath), Dxc.Preprocess(metalPath)) : [$"there is no {Path.GetFileName(metalPath)}: the shader will not load on Metal"];
    }

    // Both with their includes in them.
    public static List<string> Compare(string hlsl, string metal)
    {
        (hlsl, metal) = (Comments().Replace(hlsl, " "), Comments().Replace(metal, " "));
        var wrong = new List<string>();

        foreach (var name in new[] { "vs_main", "vs_instanced", "fs_main" })
        {
            var (there, here) = (Regex.IsMatch(hlsl, $@"\b{name}\s*\("), Regex.IsMatch(metal, $@"\b(?:vertex|fragment)\s+\w+\s+{name}\s*\("));
            if (there != here) wrong.Add($"only the {(there ? ".hlsl" : ".metal")} has {name}");
        }
        if (Regex.Match(hlsl, @"\b(\w+)\s+fs_main\s*\(") is { Success: true } wrote && Regex.Match(metal, @"\bfragment\s+(\w+)\s+fs_main\s*\(") is { Success: true } writes
            && Vector().IsMatch(wrote.Groups[1].Value) && Vector().IsMatch(writes.Groups[1].Value) && wrote.Groups[1].Value != writes.Groups[1].Value)
            wrong.Add($"fs_main writes {wrote.Groups[1].Value} in the .hlsl, {writes.Groups[1].Value} here");

        Bindings(hlsl, metal, wrong);
        Inputs(hlsl, metal, wrong);
        Constants(hlsl, metal, wrong);
        return [.. wrong.Distinct()];
    }

    private static void Bindings(string hlsl, string metal, List<string> wrong)
    {
        // By the number Metal has it at. Constant buffers go by their order: the first beside `globals` is 2, the next 3.
        var there = new Dictionary<(string Kind, int At), (string Name, string Type)>();
        var buffers = 2;
        foreach (Match m in Declared().Matches(hlsl))
        {
            var (type, name, at) = (m.Groups[1].Value, m.Groups[2].Value, int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
            if (type == "UNIFORM") there[("buffer", at == 0 ? 0 : buffers++)] = (name, "");
            else if (type.StartsWith("SAMPLER", StringComparison.Ordinal)) there[("sampler", at)] = (name, "sampler");
            else there[("texture", at)] = (name, type switch { "TEXTURE2D_ARRAY" => "texture2d_array<float>", "TEXTURE_DEPTH" => "depth2d<float>", "TEXTURE2D_UINT" => "texture2d<uint>", _ => "texture2d<float>" });
        }
        static Dictionary<string, string> Bodies(MatchCollection all) => all.GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value);
        var (inner, structs, blocks) = (Bodies(Structs().Matches(hlsl)), Bodies(Structs().Matches(metal)), Bodies(Blocks().Matches(hlsl)));
        foreach (Match m in Bound().Matches(metal))
        {
            var (type, name, kind, at) = (Regex.Replace(m.Groups[1].Value, @"\s|,access::\w+", ""), m.Groups[2].Value, m.Groups[3].Value, int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture));
            if (!there.TryGetValue((kind, at), out var its)) { wrong.Add($"{name}: the .hlsl has no {kind} {at}"); continue; }
            // Another name is no fault, the name of another one is.
            if (!Same(its.Name, name) && there.FirstOrDefault(t => t.Key.Kind == kind && Same(t.Value.Name, name)) is { Value.Name: { } } other)
                wrong.Add($"{name}: {kind} {other.Key.At} in the .hlsl, {at} here, where that has {its.Name}");
            else if (kind == "texture" && type != its.Type) wrong.Add($"{name}: {its.Type} by the .hlsl, {type} here");
            else if (kind == "buffer" && blocks.TryGetValue(its.Name, out var block) && structs.TryGetValue(type, out var body)) Fields(name, (block, inner), (body, structs), wrong);
        }
    }

    // Every field that is here has to be in the .hlsl, at the same byte. The .metal may stop early.
    private static void Fields(string name, (string Body, Dictionary<string, string> Structs) hlsl, (string Body, Dictionary<string, string> Structs) metal, List<string> wrong)
    {
        var there = Laid(hlsl.Body, hlsl.Structs, false, out _, out var odd);
        var here = Laid(metal.Body, metal.Structs, true, out _, out var strange);
        if ((odd ?? strange) is { } unknown) { wrong.Add($"{name}: a field of the type {unknown}, whose size isn't known"); return; }
        foreach (var (field, at, each) in here)
        {
            var its = there.FindIndex(t => Same(t.Name, field));
            if (its < 0)
            {
                if (!field.Contains("pad", StringComparison.OrdinalIgnoreCase)) wrong.Add($"{name}.{field}: not in the .hlsl");     // room that Metal has to be told of
            }
            else if (there[its].At != at) { wrong.Add($"{name}.{field}: at byte {there[its].At} in the .hlsl, {at} here"); return; }       // all after it are off as well
            else if (there[its].Each != each) { wrong.Add($"{name}.{field}: every {there[its].Each} bytes in the .hlsl, every {each} here"); return; }
        }
    }

    // Each field at its byte by the rules of its language, a struct's own as name.field, and an array's step; whole: the size and alignment
    // of all of it.
    private static List<(string Name, int At, int Each)> Laid(string body, Dictionary<string, string> structs, bool metal, out (int Size, int Align) whole, out string? unknown)
    {
        unknown = null;
        whole = (0, 4);
        var fields = new List<(string, int, int)>();
        var at = 0;
        foreach (Match m in Field().Matches(body))
        {
            var type = m.Groups[1].Value;
            var packed = type.StartsWith("packed_", StringComparison.Ordinal);
            var plain = Scalar().Match(packed ? type[7..] : type);
            (int Size, int Align) own = default;
            List<(string Name, int At, int Each)>? within = null;
            if (!plain.Success)
            {
                if (!structs.TryGetValue(type, out var other)) { unknown = type; return fields; }
                within = Laid(other, structs, metal, out own, out unknown);
                if (unknown != null) return fields;
            }
            var across = plain.Groups[2].Success ? plain.Groups[2].Value[0] - '0' : 1;
            var rows = plain.Groups[3].Success ? plain.Groups[3].Value[0] - '0' : 0;
            foreach (Match one in Declarator().Matches(m.Groups[2].Value))
            {
                var count = one.Groups[2].Success ? int.Parse(one.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                int align, size, stride;
                if (metal)
                {
                    align = within != null ? own.Align : packed ? 4 : across switch { 1 => 4, 2 => 8, _ => 16 };
                    size = within != null ? own.Size : packed || across < 3 ? across * 4 : 16;
                    if (rows > 0) size *= rows;
                    stride = size;
                }
                else
                {
                    var row = across * 4;
                    size = within != null ? own.Size : rows > 0 ? (rows - 1) * 16 + row : row;
                    align = within != null || rows > 0 || count > 0 || at % 16 + row > 16 ? 16 : 4;
                    stride = (size + 15) / 16 * 16;
                }
                at = (at + align - 1) / align * align;
                fields.Add((one.Groups[1].Value, at, count > 1 ? stride : 0));
                if (within != null) fields.AddRange(within.Select(f => ($"{one.Groups[1].Value}.{f.Name}", at + f.At, f.Each)));
                at += count > 0 ? (count - 1) * stride + size : size;
                whole.Align = Math.Max(whole.Align, align);
            }
        }
        whole.Size = metal ? (at + whole.Align - 1) / whole.Align * whole.Align : at;
        return fields;
    }

    private static void Inputs(string hlsl, string metal, List<string> wrong)
    {
        var there = Locations().Matches(hlsl).ToLookup(m => m.Groups[3].Value, m => (Type: m.Groups[1].Value, Name: m.Groups[2].Value));
        foreach (Match m in Attributes().Matches(metal))
        {
            var (type, name, at) = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
            if (!there.Contains(at)) wrong.Add($"{name}: the .hlsl has no vertex input {at}");
            else if (there[at].All(t => t.Type != type)) wrong.Add($"{name}: vertex input {at} is {there[at].First().Type} {there[at].First().Name} in the .hlsl, {type} here");
        }
    }

    private static void Constants(string hlsl, string metal, List<string> wrong)
    {
        static ILookup<string, (string Name, double Value)> Of(string text) => Named().Matches(text)
            .Select(m => (Name: m.Groups[1].Value + m.Groups[3].Value, Text: (m.Groups[2].Value + m.Groups[4].Value).TrimEnd('f', 'h', 'u')))
            .Where(c => double.TryParse(c.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            .ToLookup(c => Plain(c.Name), c => (c.Name, double.Parse(c.Text, CultureInfo.InvariantCulture)));
        var there = Of(hlsl);
        foreach (var its in Of(metal))
            foreach (var (name, value) in its)
                if (there.Contains(its.Key) && there[its.Key].All(t => t.Value != value))
                    wrong.Add(FormattableString.Invariant($"{name} is {value}, {there[its.Key].First().Name} in the .hlsl {there[its.Key].First().Value}"));
    }

    // VOLUME_TILES is VolumeTiles there.
    private static string Plain(string name) => name.Replace("_", "").ToLowerInvariant();
    private static bool Same(string a, string b) => Plain(a) == Plain(b);

    [GeneratedRegex(@"//[^\n]*|/\*[\s\S]*?\*/")]
    private static partial Regex Comments();
    [GeneratedRegex(@"^(?:float|half|int|uint)[2-4]?$")]
    private static partial Regex Vector();
    [GeneratedRegex(@"^[ \t]*NOZ_(UNIFORM|TEXTURE2D_ARRAY|TEXTURE2D_UINT|TEXTURE2D|TEXTURE_DEPTH|SAMPLER_COMPARISON|SAMPLER)\s*\(\s*(\w+)\s*,\s*(\d+)\s*\)", RegexOptions.Multiline)]
    private static partial Regex Declared();
    [GeneratedRegex(@"((?:texture2d(?:_array)?|depth2d)\s*<[^>]*>|sampler|\w+(?=\s*&))\s*&?\s*(\w+)\s*\[\[\s*(texture|sampler|buffer)\((\d+)\)")]
    private static partial Regex Bound();
    [GeneratedRegex(@"\bstruct\s+(\w+)\s*\{([^}]*)\}")]
    private static partial Regex Structs();
    [GeneratedRegex(@"\bcbuffer\s+(\w+)[^{]*\{([^}]*)\}")]
    private static partial Regex Blocks();
    [GeneratedRegex(@"(\w+)\s+(\w+\s*(?:\[\s*\w+\s*\])?(?:\s*,\s*\w+\s*(?:\[\s*\w+\s*\])?)*)\s*;")]
    private static partial Regex Field();
    [GeneratedRegex(@"(\w+)\s*(?:\[\s*(\d+)\s*\])?")]
    private static partial Regex Declarator();
    [GeneratedRegex(@"^(float|int|uint)([2-4])?(?:x([2-4]))?$")]
    private static partial Regex Scalar();
    [GeneratedRegex(@"(\w+)\s+(\w+)\s*:\s*LOC(\d+)\b")]
    private static partial Regex Locations();
    [GeneratedRegex(@"(\w+)\s+(\w+)\s*\[\[\s*attribute\((\d+)\)")]
    private static partial Regex Attributes();
    [GeneratedRegex(@"^[ \t]*#define[ \t]+(\w+)[ \t]+(-?[\d.][\w.+-]*)[ \t]*\r?$|\b(?:static\s+const|constant)\s+\w+\s+(\w+)\s*=\s*(-?[\d.][\w.+-]*)\s*;", RegexOptions.Multiline)]
    private static partial Regex Named();
}
