//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  KdlReader/KdlWriter against kdl-org's KDL 2.0.0 test suite (kdl/, see its README): every
//  valid input reads and prints in the suite's normalized form exactly as expected_kdl/<name>;
//  every `_fail` input is refused with a located error. Plus round trips and the version rule.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using NoZ;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class KdlTests
{
    private static string SuiteFolder => Path.Combine(AppContext.BaseDirectory, "kdl");

    [Fact]
    public void SuiteCases()
    {
        var inputs = Path.Combine(SuiteFolder, "input");
        Assert.True(Directory.Exists(inputs), $"kdl-org cases missing: {inputs}");
        var passed = 0;
        var failed = new List<string>();
        foreach (var file in Directory.EnumerateFiles(inputs, "*.kdl").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            if (File.ReadAllBytes(file) is [0xEF, 0xBB, 0xBF, ..] && (text.Length == 0 || text[0] != '\uFEFF'))
                text = "\uFEFF" + text;
            var mustFail = Path.GetFileNameWithoutExtension(file).EndsWith("_fail", StringComparison.Ordinal);
            string? printed = null;
            KdlException? error = null;
            try
            {
                printed = SuitePrint(KdlDocument.Parse(text, name));
            }
            catch (KdlException e)
            {
                error = e;
            }

            if (mustFail)
            {
                if (error == null) failed.Add($"{name}: read, but must be refused: {printed!.Replace("\n", "\\n")}");
                else if (error.Line < 1 || error.Column < 1 || !error.Message.StartsWith(name + "(", StringComparison.Ordinal))
                    failed.Add($"{name}: refused without a location: {error.Message}");
                else passed++;
                continue;
            }

            var expected = File.ReadAllText(Path.Combine(SuiteFolder, "expected_kdl", name)).Replace("\r\n", "\n");
            if (error != null) failed.Add($"{name}: refused: {error.Message}");
            else if (printed != expected) failed.Add($"{name}: printed {printed!.Replace("\n", "\\n")}, expected {expected.Replace("\n", "\\n")}");
            else passed++;
        }
        Assert.True(failed.Count == 0, $"{failed.Count} failed, {passed} passed:\n" + string.Join("\n", failed));
        Assert.True(passed > 300, $"only {passed} cases");
    }

    // A hex, octal or binary number far longer than any value is no number (converting one takes the
    // square of its length).
    [Fact]
    public void AnEndlessNumberIsRefused()
    {
        Assert.Equal("255", KdlValue.NormalizeNumber("0xFF"));
        Assert.NotNull(KdlValue.NormalizeNumber("0x" + new string('f', 1024)));
        Assert.Null(KdlValue.NormalizeNumber("0x" + new string('f', 1025)));
        Assert.Null(KdlValue.NormalizeNumber("0b" + new string('1', 1_000_000)));
    }

    [Fact]
    public void ReadWriteRoundTrip()
    {
        const string text =
            "version 2\n" +
            "mesh keg palette=palette\n" +
            "vertices {\n" +
            "    v -0.0975 0.7339 -0.1536\n" +
            "    v 0x1F 1_000 1.0e10\n" +
            "}\n" +
            "f 0 1 2 g=wood_plank { t 0.2 0.5 0.8 }\n" +
            "flags #true #false #null #inf \"two words\" (u8)12\n" +
            "empty {}\n";
        var document = KdlDocument.Parse(text, "round.kdl");
        Assert.Equal(2, document.ReadVersion(2));
        Assert.Equal(text, document.ToString());

        var mesh = document.Node("mesh")!;
        Assert.Equal("keg", mesh.GetString(0));
        Assert.Equal("palette", mesh.PropString("palette", ""));
        var v = document.Node("vertices")!.Children![0];
        Assert.Equal(-0.0975f, v.GetFloat(0));
        Assert.Equal(new Vector3(31, 1000, 1e10f), new Vector3(document.Node("vertices")!.Children![1].GetFloat(0), document.Node("vertices")!.Children![1].GetFloat(1), document.Node("vertices")!.Children![1].GetFloat(2)));
        var f = document.Node("f")!;
        Assert.True(f.InlineChildren);
        Assert.Equal(0.8f, f.Child("t")!.GetFloat(2));
        Assert.Equal(2, f.GetInt(2));
        var flags = document.Node("flags")!;
        Assert.True(flags.GetBool(0));
        Assert.True(flags.Arg(2).IsNull);
        Assert.True(float.IsPositiveInfinity(flags.GetFloat(3)));
        Assert.Equal("u8", flags.Arg(5).Type);
        Assert.Empty(document.Node("empty")!.Children!);
    }

    [Fact]
    public void BuiltNumbersArePlain()
    {
        foreach (var (value, plain) in new[] { (2.7e-05f, "0.000027"), (1e-10f, "0.0000000001"), (1.5e+20f, "150000000000000000000"), (0.1f, "0.1"), (-3.25f, "-3.25"), (16777216f, "16777216") })
        {
            var written = KdlValue.FromNumber(value).Text;
            Assert.Equal(plain, written);
            Assert.Equal(BitConverter.SingleToUInt32Bits(value), BitConverter.SingleToUInt32Bits(float.Parse(written, CultureInfo.InvariantCulture)));
        }
        Assert.Equal("0.1536", KdlValue.FromNumber(0.15360000729560852, 4).Text);
        Assert.Equal("0", KdlValue.FromNumber(-0.00001, 4).Text);
        Assert.Equal("-2", KdlValue.FromNumber(-2.0, 4).Text);
        Assert.Equal("0.5", KdlValue.FromNumber(0.5f, 3).Text);
    }

    [Fact]
    public void ErrorsAreLocated()
    {
        var error = Assert.Throws<KdlException>(() => KdlDocument.Parse("a 1\nb \"open\n", "x.mesh"));
        Assert.Equal(2, error.Line);
        Assert.Equal(3, error.Column);
        Assert.StartsWith("x.mesh(2,3): ", error.Message);

        var document = KdlDocument.Parse("f 0 one 2\n", "y.mesh");
        var bad = Assert.Throws<KdlException>(() => document.Nodes[0].GetInt(1));
        Assert.Equal("y.mesh(1,5): expected a whole number, found \"one\"", bad.Message);
    }

    [Fact]
    public void NewerVersionIsRefused()
    {
        var document = KdlDocument.Parse("version 3\na 1\n", "z.mesh");
        var error = Assert.Throws<KdlException>(() => document.ReadVersion(2));
        Assert.Contains("version 3", error.Message);

        var none = KdlDocument.Parse("a 1\n", "z.mesh");
        Assert.Equal(1, none.ReadVersion(1));
        Assert.Equal("a 1\n", none.ToString());
    }

    // ---- the suite's normalized printing (its README): properties sorted by name, the last of a
    // repeated name kept; strings bare when they can be; numbers in decimal, exponents as E+n/E-n.

    private static string SuitePrint(KdlDocument document)
    {
        var text = new StringBuilder();
        foreach (var node in document.Nodes) SuitePrint(node, text, 0);
        return text.Length == 0 ? "\n" : text.ToString();
    }

    private static void SuitePrint(KdlNode node, StringBuilder text, int depth)
    {
        text.Append(' ', depth * 4);
        if (node.Type != null) text.Append('(').Append(KdlWriter.String(node.Type)).Append(')');
        text.Append(KdlWriter.String(node.Name));
        foreach (var arg in node.Args) text.Append(' ').Append(SuiteValue(arg));
        var props = new SortedDictionary<string, KdlValue>(StringComparer.Ordinal);
        foreach (var prop in node.Props) props[prop.Name] = prop.Value;
        foreach (var (name, value) in props) text.Append(' ').Append(KdlWriter.String(name)).Append('=').Append(SuiteValue(value));
        if (node.Children is { Count: > 0 } children)
        {
            text.Append(" {\n");
            foreach (var child in children) SuitePrint(child, text, depth + 1);
            text.Append(' ', depth * 4).Append('}');
        }
        text.Append('\n');
    }

    private static string SuiteValue(KdlValue value)
    {
        var type = value.Type != null ? "(" + KdlWriter.String(value.Type) + ")" : "";
        return type + value.Kind switch
        {
            KdlValueKind.String => KdlWriter.String(value.Text),
            KdlValueKind.Bool => value.Bool ? "#true" : "#false",
            KdlValueKind.Null => "#null",
            _ => value.IsKeywordNumber ? "#" + value.Text : SuiteNumber(value.Text),
        };
    }

    private static string SuiteNumber(string text)
    {
        var e = text.IndexOfAny(['e', 'E']);
        if (e < 0)
            return text.Contains('.') ? text : BigInteger.Parse(text, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        var exponent = text[(e + 1)..];
        var sign = exponent[0] is '+' or '-' ? exponent[0] : '+';
        var digits = exponent.TrimStart('+', '-').TrimStart('0');
        return text[..e] + "E" + sign + (digits.Length == 0 ? "0" : digits);
    }
}
