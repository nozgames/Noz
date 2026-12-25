using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Xunit;

namespace NoZ.Design.Tests;

// The sample's program, run as an agent's shell and as its MCP client do.
public sealed class ProgramTests
{
    // tools/design, two folders above these tests.
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    static Process Start(TestSite site, params string[] args)
    {
        var info = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetTempPath() };
        info.ArgumentList.Add(Path.Combine(Repo(), "sample", "tools", "DesignSite", "bin", "Debug", "net11.0", "DesignSite.dll"));
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["DESIGN_ROOT"] = site.Dir;
        info.Environment["ORCA_AGENT_SESSION_ID"] = "chat-7";
        return Process.Start(info)!;
    }

    static async Task<(int Code, string Out, string Err)> Run(TestSite site, params string[] args)
    {
        using var p = Start(site, args);
        p.StandardInput.Close();
        var (o, e) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        return (p.ExitCode, await o, await e);
    }

    [Fact]
    public async Task TheToolsWorkFromAShell()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.one", "name: One\narea: a", "Words.");
        var (code, said, _) = await Run(site, "todo", "louder", "please", "--page", "One");
        Assert.Equal(0, code);
        Assert.Contains("+ louder-please: louder please [x.one]", said);
        site.File("ask.json", """{ "question": "Größer?", "pick": "yes", "choices": ["Red", "Blue"] }""");
        Assert.Equal(0, (await Run(site, "ask", "--json", Path.Combine(site.Dir, "ask.json"))).Code);
        var item = site.Items.All().Single(i => i.Kind == Kinds.Question);
        Assert.Equal(("Größer?", "chat-7", 2), (item.Title, item.Chat, item.Choices.Count));
        (code, said, var err) = await Run(site, "finish", "nothing");
        Assert.Equal((1, ""), (code, said));
        Assert.Contains("no nothing", err);
        Assert.Contains("help finish", err);
        // Several ids as one word, and what a tool takes.
        site.Todo("x.one", "softer");
        Assert.Equal(0, (await Run(site, "finish", "louder-please,softer")).Code);
        Assert.False(site.Items.Get("louder-please")!.Item.Open || site.Items.Get("softer")!.Item.Open);
        foreach (var help in new[] { await Run(site, "help", "link"), await Run(site, "link", "--help") })
        {
            Assert.Equal(0, help.Code);
            Assert.Contains("--ids <ids> (or without its name) (several: with commas)", help.Item2);
            Assert.Contains("--to <to>", help.Item2);
        }
        Assert.Equal(2, (await Run(site, "help", "nope")).Code);
    }

    [Fact]
    public async Task TheMcpServerHasTheTools()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.one", "name: One\narea: a", "Words.");
        using var p = Start(site, "mcp");
        async Task<JsonElement> Call(int id, string method, object args)
        {
            await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = args }));
            await p.StandardInput.FlushAsync();
            while (await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)) is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("id", out var i) && i.GetInt32() == id) return doc.RootElement.GetProperty("result").Clone();
            }
            throw new InvalidOperationException("the server ended: " + await p.StandardError.ReadToEndAsync());
        }
        try
        {
            var hello = await Call(1, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1" } });
            Assert.Contains("The design site of Marbles", hello.GetProperty("instructions").GetString());
            await p.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            var tools = (await Call(2, "tools/list", new { })).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToList();
            Assert.Equal(Tools.All.Select(t => t.Name), tools);
            var asked = await Call(3, "tools/call", new { name = "ask", arguments = new { question = "Louder?", pick = "yes", page = "One" } });
            Assert.False(asked.TryGetProperty("isError", out var no) && no.GetBoolean());
            Assert.Contains("+ louder: Louder?", asked.GetProperty("content")[0].GetProperty("text").GetString());
            // The chat it runs in is the one the answer goes to.
            Assert.Equal("chat-7", site.Items.Get("louder")!.Item.Chat);
            var refused = await Call(4, "tools/call", new { name = "ask", arguments = new { question = "Louder?" } });
            Assert.True(refused.GetProperty("isError").GetBoolean());
            Assert.Contains("no pick", refused.GetProperty("content")[0].GetProperty("text").GetString());
        }
        finally
        {
            p.StandardInput.Close();
            if (!p.WaitForExit(60_000)) { p.Kill(); Assert.Fail("the server stayed when its client was gone"); }
        }
    }
}
