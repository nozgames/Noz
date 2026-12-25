//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Drive.Tests;

// The `test` tool's logic: suites, filters, TRX and build output read down.
public class TestToolTests
{
    const string Trx = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testName="A.Tests.Fast" outcome="Passed" duration="00:00:00.0100000" />
            <UnitTestResult testName="A.Tests.Slow" outcome="Passed" duration="00:00:12.5000000" />
            <UnitTestResult testName="A.Tests.Skipped" outcome="NotExecuted" duration="00:00:00" />
            <UnitTestResult testName="A.Tests.Broken" outcome="Failed" duration="00:00:01.0000000">
              <Output><ErrorInfo>
                <Message>Assert.Equal() Failure: Values differ
        Expected: 3
        Actual:   4
        line four
        line five
        line six
        line seven</Message>
                <StackTrace>   at Xunit.Assert.Equal(Int32 expected, Int32 actual)
           at A.Code.Thing() in E:\root\tools\A\Code.cs:line 40
           at A.Tests.Broken() in E:\root\tools\A\tests\ATests.cs:line 12</StackTrace>
              </ErrorInfo></Output>
            </UnitTestResult>
          </Results>
        </TestRun>
        """;

    [Fact]
    public void TrxReadDown()
    {
        var s = TrxSummary.Parse(TestPaths.Here(Trx), TestPaths.Here(@"E:\root"), most: 15, lines: 3);
        Assert.Equal((4, 2, 1, 1), (s.Total, s.Passed, s.Failed, s.Skipped));
        var f = s.Failures.Single()!;
        Assert.Equal("A.Tests.Broken", f["test"]!.GetValue<string>());
        Assert.StartsWith("Assert.Equal() Failure", f["message"]!.GetValue<string>());
        Assert.Contains("(+4 lines)", f["message"]!.GetValue<string>());
        // The first frame with a line, and the test's own frame after it.
        Assert.Equal(TestPaths.Here(@"tools\A\Code.cs:40 (from tools\A\tests\ATests.cs:12)"), f["at"]!.GetValue<string>());
        Assert.Equal("A.Tests.Slow", s.Slowest[0]!["test"]!.GetValue<string>());
    }

    // A run cut off at its limit says what it was in: named by xunit as going on, and not ended since.
    [Fact]
    public void ACutOffRunNamesTheTestsItWasIn()
    {
        const string log = "  Passed Sample.Tests.A.Quick [12 ms]\r\n" +
            "[xUnit.net 00:00:05.48] Sample.Tests: [Long Running Test] 'Sample.Tests.A.Ends(name: \"hall\")', Elapsed: 00:00:05\r\n" +
            "[xUnit.net 00:00:09.00] Sample.Tests: [Long Running Test] 'Sample.Tests.A.Fails', Elapsed: 00:00:05\r\n" +
            "  Passed Sample.Tests.A.Ends(name: \"hall\") [9 s]\r\n" +
            "  Failed Sample.Tests.A.Fails [1 m 6 s]\r\n" +
            "[xUnit.net 00:01:20.00] Sample.Tests: [Long Running Test] 'Sample.Tests.A.Ends(name: \"pit\")', Elapsed: 00:00:05\r\n" +
            "[xUnit.net 00:01:25.00] Sample.Tests: [Long Running Test] 'Sample.Tests.B.Hangs', Elapsed: 00:00:05\r\n" +
            "[xUnit.net 00:02:25.00] Sample.Tests: [Long Running Test] 'Sample.Tests.A.Ends(name: \"pit\")', Elapsed: 00:01:10\r\n" +
            "Aborting test run: test run timeout of 150000 milliseconds exceeded.\r\n";
        Assert.Equal([("Sample.Tests.A.Ends(name: \"pit\")", 70), ("Sample.Tests.B.Hangs", 5)], Driver.StillRunning(log));
        Assert.Empty(Driver.StillRunning("  Passed Sample.Tests.A.Quick [12 ms]\n"));
    }

    // A run stopped by its timeout writes no TRX file: what had ended, and what was running, stands in the log.
    [Fact]
    public void ARunCutOffTellsWhatItHad()
    {
        const string log = """
            [xUnit.net 00:00:00.83]   Starting:    A.Tests (parallel test collections = on [24 threads], stop on fail = off)
            [xUnit.net 00:00:02.95] A.Tests: [Long Running Test] 'A.Tests.Slow', Elapsed: 00:00:02
              Passed A.Tests.Slow [1 m 3 s]
              Passed A.Tests.Fast(level: "a b") [7 ms]
            [xUnit.net 00:00:04.10]     A.Tests.Broken [FAIL]
              Skipped A.Tests.Skipped
              Failed A.Tests.Broken [1 s]
              Error Message:
               Assert.Equal() Failure: Values differ
            Expected: 3
            Actual:   4
            line four
              Stack Trace:
                 at A.Code.Thing() in E:\root\tools\A\Code.cs:line 40
               at A.Tests.Broken() in E:\root\tools\A\tests\ATests.cs:line 12
              Standard Output Messages:
             said on the way
            [xUnit.net 00:00:07.00] A.Tests: [Long Running Test] 'A.Tests.Stuck(n: 1)', Elapsed: 00:00:02
            [xUnit.net 00:00:09.00] A.Tests: [Long Running Test] 'A.Tests.Stuck(n: 1)', Elapsed: 00:00:04
            """;
        Assert.Equal([("A.Tests.Stuck(n: 1)", 4)], Driver.StillRunning(log));
        foreach (var text in new[] { log, log.Replace("\r", "").Replace("\n", "\r\n") })
        {
            var s = TrxSummary.FromLog(TestPaths.Here(text), TestPaths.Here(@"E:\root"), most: 15, lines: 3);
            Assert.Equal((4, 2, 1, 1), (s.Total, s.Passed, s.Failed, s.Skipped));
            var f = s.Failures.Single()!;
            Assert.Equal("A.Tests.Broken", f["test"]!.GetValue<string>());
            Assert.StartsWith("Assert.Equal() Failure", f["message"]!.GetValue<string>().Trim());
            Assert.Contains("(+1 lines)", f["message"]!.GetValue<string>());
            Assert.Equal(TestPaths.Here(@"tools\A\Code.cs:40 (from tools\A\tests\ATests.cs:12)"), f["at"]!.GetValue<string>());
            Assert.Equal(63.0, s.Slowest[0]!["seconds"]!.GetValue<double>());
        }
        Assert.Equal(0, TrxSummary.FromLog("", "", 15, 3).Total);
    }

    [Theory]
    [InlineData("Door", "FullyQualifiedName~Door")]
    [InlineData("Door,Key", "FullyQualifiedName~Door|FullyQualifiedName~Key")]
    [InlineData("FullyQualifiedName~X&Category!=Slow", "FullyQualifiedName~X&Category!=Slow")]
    public void Filters(string given, string expected) => Assert.Equal(expected, Driver.FilterExpression(given));

    [Fact]
    public void SuitesByName()
    {
        var root = GameRoot.Resolve(TestRoots.Make());
        Assert.Equal(["game"], Driver.SuitesFor(root, "game").Select(s => s.Name));
        Assert.DoesNotContain("e2e", Driver.SuitesFor(root, "unit").Select(s => s.Name));
        Assert.Equal(Driver.Game.Suites.Length, Driver.SuitesFor(root, "all").Count);
        Assert.Equal(["drive", "game"], Driver.SuitesFor(root, "drive, game").Select(s => s.Name));
        Assert.Throws<ToolException>(() => Driver.SuitesFor(root, "nosuch"));
        var project = Path.Combine(root.Path, "x", "My.Tests.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        File.WriteAllText(project, "<Project />");
        Assert.Equal("My.Tests", Driver.SuitesFor(root, "x").Single().Name);
    }

    [Fact]
    public void BuildErrorsAreErrors()
    {
        var log = "E:\\r\\tools\\A\\X.cs(3,5): error CS1002: ; expected [E:\\r\\tools\\A\\A.csproj]\n" +
                  "E:\\r\\tools\\A\\X.cs(3,5): error CS1002: ; expected [E:\\r\\tools\\A\\A.csproj]\n" +
                  "E:\\r\\tools\\A\\Y.cs(9,1): warning CS0168: unused [E:\\r\\tools\\A\\A.csproj::TargetFramework=net11.0]\n";
        var (errors, warnings) = Driver.BuildDiagnostics(TestPaths.Here(log), TestPaths.Here(@"E:\r"));
        Assert.Equal([TestPaths.Here(@"tools\A\X.cs(3,5): error CS1002: ; expected")], errors);
        Assert.Single(warnings);
    }
}

// Cli.LookLine writes to Instances.StateDir. Other fixtures replace and delete it.
[Collection("state")]
public class PictureBudgetTests
{
    static string Png(string dir, string name, int w, int h)
    {
        var path = Path.Combine(dir, name);
        using var image = new Image<Rgba32>(w, h, new Rgba32(200, 40, 40));
        image.SaveAsPng(path);
        return path;
    }

    [Fact]
    public void SheetsStayWithinTheBudget()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sample-pictures-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Equal(1024, Pictures.DefaultMax);
            Assert.Equal((1, 2, 2, 3, 3), (Pictures.Columns(1), Pictures.Columns(2), Pictures.Columns(4), Pictures.Columns(6), Pictures.Columns(9)));
            // Six crops and a whole sheet: one picture, no side over the limit, the crops in equal cells.
            var paths = Enumerable.Range(0, 6).Select(k => Png(dir, $"c{k}.png", 620, 620)).Append(Png(dir, "sheet.png", 2270, 1562)).ToList();
            var sheet = Pictures.Sheet(paths, Path.Combine(dir, "out.png"), Pictures.DefaultMax);
            var info = Image.Identify(sheet);
            Assert.True(Math.Max(info.Width, info.Height) <= 1024, $"{info.Width}x{info.Height}");
            var capped = Pictures.Cap(File.ReadAllBytes(paths[^1]), 1024, out var w, out var h);
            Assert.Equal((1024, 705), (w, h));
            Assert.Equal((1024, 705), (Image.Identify(capped).Width, Image.Identify(capped).Height));
        }
        finally { Directory.Delete(dir, true); }
    }

    // From a shell the pictures of one answer come as one file at the budget's size.
    [Fact]
    public void ShellGetsOneCappedPicture()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sample-pictures-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var r = new ToolResult();
            Pictures.Attach(r, Png(dir, "a.png", 2000, 1000), 1024);
            Pictures.Attach(r, Png(dir, "b.png", 600, 600), 1024);
            var line = Cli.LookLine("x", r)!;
            var m = Regex.Match(line, @"^look: (.+\.png) \((\d+)x(\d+)");
            Assert.True(m.Success, line);
            Assert.True(File.Exists(m.Groups[1].Value));
            Assert.True(Math.Max(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) <= 1024);
            File.Delete(m.Groups[1].Value);
            Assert.Null(Cli.LookLine("x", new ToolResult()));
        }
        finally { Directory.Delete(dir, true); }
    }

    // Pieces of one picture (a montage cut within the cap) come to a shell as a look
    // line each, at the size MCP shows them: never shrunk together into one sheet.
    [Fact]
    public void ShellGetsMontagePiecesApart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sample-pictures-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            const int top = 30, cell = 320;
            var montage = Png(dir, "montage.png", 5 * cell, top + 3 * cell);
            var pieces = Pictures.Montage(montage, top, cell, 3, 5, 1024);
            Assert.Equal(2, pieces.Count);
            var r = new ToolResult { LookApart = true };
            foreach (var p in pieces) Pictures.Attach(r, p, 1024);
            var lines = Cli.LookLine("x", r)!.Split(Environment.NewLine);
            Assert.Equal(2, lines.Length);
            for (var k = 0; k < 2; k++)
            {
                var m = Regex.Match(lines[k], @"^look: (.+\.png) \((\d+)x(\d+): piece (\d) of 2");
                Assert.True(m.Success, lines[k]);
                Assert.Equal(pieces[k], m.Groups[1].Value);
                var info = Image.Identify(pieces[k]);
                Assert.Equal((info.Width, info.Height), (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)));
            }
            Assert.Equal(top + 3 * cell, int.Parse(Regex.Match(lines[0], @"x(\d+):").Groups[1].Value));
            // Without the flag several pictures are still one sheet.
            var one = new ToolResult();
            foreach (var p in pieces) Pictures.Attach(one, p, 1024);
            Assert.Single(Cli.LookLine("x", one)!.Split(Environment.NewLine));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AWideMontageIsShownInPiecesAtItsCellSize()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sample-montage-test-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            const int top = 30, cell = 320, rows = 4, columns = 5;
            var path = Path.Combine(dir, "montage.png");
            using (var image = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(columns * cell, top + rows * cell))
            {
                for (var r = 0; r < rows; r++)
                    for (var c = 0; c < columns; c++)
                        image[c * cell + 5, top + r * cell + 5] = new SixLabors.ImageSharp.PixelFormats.Rgba32((byte)(r * 40), (byte)(c * 40), 200);
                SixLabors.ImageSharp.ImageExtensions.SaveAsPng(image, path);
            }
            var pieces = Pictures.Montage(path, top, cell, rows, columns, 1024);
            Assert.Equal(4, pieces.Count);
            foreach (var piece in pieces)
            {
                using var p = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(piece);
                Assert.True(p.Width <= 1024 && p.Height <= 1024, $"{p.Width}x{p.Height}");
                Assert.Equal(0, (p.Height - top) % cell);
            }
            // The cell at row 3, column 4 is the last piece's, in its first row and second column.
            using (var last = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(pieces[3]))
                Assert.Equal(new SixLabors.ImageSharp.PixelFormats.Rgba32(120, 160, 200), last[cell + 5, top + 5]);
            Assert.Equal([path], Pictures.Montage(path, top, cell, rows, columns, 4096));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void RepeatedListOptionsAppend()
    {
        var a = Cli.ParseArgs(Driver.Find("picture")!, ["a.png", "--paths", "b.png", "--paths", "c.png"]);
        Assert.Equal(["a.png", "b.png", "c.png"], a["paths"]!.AsArray().Select(x => x!.GetValue<string>()));
    }
}

// The README's code map names every tool the driver has, and the game's own not.
public class CodeMapTests
{
    [Fact]
    public void EveryToolIsInTheCodeMap()
    {
        var readme = File.ReadAllText(Path.Combine(TestRepo.Root(), "README.md"));
        var at = readme.IndexOf("## Code map", StringComparison.Ordinal);
        Assert.True(at >= 0, "README.md has no \"## Code map\" section");
        var end = readme.IndexOf("\n## ", at + 5, StringComparison.Ordinal);
        var map = readme[at..(end < 0 ? readme.Length : end)];
        var mapped = Regex.Matches(map, @"^\|\s*`([a-z_0-9]+)`", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();
        var missing = Driver.All.Select(t => t.Name).Except(Driver.Game.Tools().Select(t => t.Name)).Where(n => !mapped.Contains(n)).ToList();
        Assert.True(missing.Count == 0, "tools missing from the README's code map: " + string.Join(", ", missing));
        var stale = mapped.Where(n => Driver.Find(n) == null).ToList();
        Assert.True(stale.Count == 0, "the code map names tools that do not exist: " + string.Join(", ", stale));
    }

    [Fact]
    public void HelpListsToolNames() => Assert.Equal(Driver.All.Select(t => t.Name), BuildNote.HelpTools(Cli.Help(null)));
}

// The server sends pictures as MCP image content over stdio (what an agent calling the tool sees inline).
public class McpImageTests
{
    [Fact]
    public async Task PictureToolSendsAnImageOverStdio()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sample-mcp-image-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        var png = Path.Combine(dir, "big.png");
        using (var image = new Image<Rgba32>(2400, 1200, new Rgba32(10, 120, 200))) image.SaveAsPng(png);
        var psi = new ProcessStartInfo(Driver.DotnetExe())
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false),
        };
        psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "SampleDrive.dll"));
        psi.ArgumentList.Add("mcp");
        using var p = Process.Start(psi)!;
        _ = p.StandardError.ReadToEndAsync();
        try
        {
            async Task<JsonObject> Rpc(int id, string method, JsonObject? @params)
            {
                await p.StandardInput.WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params ?? new JsonObject() }.ToJsonString());
                await p.StandardInput.FlushAsync();
                while (true)
                {
                    var line = await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)) ?? throw new Exception("server closed");
                    var msg = JsonNode.Parse(line)!.AsObject();
                    if (msg["id"]?.GetValue<int>() == id) return msg;
                }
            }
            await Rpc(1, "initialize", new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "t", ["version"] = "1" } });
            await p.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            var names = (await Rpc(2, "tools/list", null))["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
            foreach (var t in new[] { "test", "picture", "hello" }) Assert.Contains(t, names);
            var call = await Rpc(3, "tools/call", new JsonObject { ["name"] = "picture", ["arguments"] = new JsonObject { ["paths"] = new JsonArray(png, png), ["root"] = TestRoots.Make() } });
            var content = call["result"]!["content"]!.AsArray();
            var image = content.Single(c => c!["type"]!.GetValue<string>() == "image")!;
            Assert.Equal("image/png", image["mimeType"]!.GetValue<string>());
            var info = Image.Identify(Convert.FromBase64String(image["data"]!.GetValue<string>()));
            Assert.True(Math.Max(info.Width, info.Height) <= Pictures.DefaultMax, $"{info.Width}x{info.Height}");
        }
        finally
        {
            p.StandardInput.Close();
            if (!p.WaitForExit(5000)) p.Kill(true);
            Directory.Delete(dir, true);
        }
    }
}

static class TestRepo
{
    // tools/drive, of the engine on its own or in a game.
    public static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            foreach (var engine in new[] { "", "src/noz/" })
                if (Path.Combine(d.FullName, engine, "tools/drive") is var at && File.Exists(Path.Combine(at, "Drive.slnx"))) return at;
        throw new Exception("repo root not found");
    }
}

// A Windows path (or text holding some) as this system writes it: E:\a\b is /a/b on a Mac.
static class TestPaths
{
    public static string Here(string windows) => OperatingSystem.IsWindows() ? windows : windows.Replace(@"E:\", "/").Replace('\\', '/');
}
