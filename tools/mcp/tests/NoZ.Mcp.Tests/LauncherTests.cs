//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A game in a scratch folder whose engine comes later, or never; and a client that keeps all it is told.
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace NoZ.Mcp.Tests;

public sealed class LauncherTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("mcp_test_").FullName;
    private readonly List<Client> _clients = [];
    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private string Game(string name = "game")
    {
        var root = Directory.CreateDirectory(Path.Combine(_home, name)).FullName;
        foreach (var file in new[] { "mcp.cmd", "mcp.cs" }) File.Copy(Path.Combine(Here(), "..", "..", file), Path.Combine(root, file), true);
        File.WriteAllText(Path.Combine(root, ".gitmodules"), "[submodule \"engine\"]\n\tpath = src/engine\n\turl = nowhere\n");
        File.WriteAllText(Path.Combine(root, "tools.txt"), "read write");
        return root;
    }

    // As git does it: the folder, .git, then the files under a lock, and the index at last.
    private static void CheckOut(string root, bool whole = true)
    {
        var git = Directory.CreateDirectory(Path.Combine(root, "modules")).FullName;
        Directory.CreateDirectory(Path.Combine(root, "src", "engine"));
        File.WriteAllText(Path.Combine(root, "src", "engine", ".git"), "gitdir: ../../modules\n");
        File.WriteAllText(Path.Combine(root, "src", "engine", "serve.cmd"), $"@\"{Path.Combine(AppContext.BaseDirectory, "FakeServer.exe")}\" %*\r\n");
        File.WriteAllText(Path.Combine(git, whole ? "index" : "index.lock"), "");
        if (whole) File.Delete(Path.Combine(git, "index.lock"));
    }

    private Client Start(string root, string program = @"src\engine\serve.cmd mcp")
    {
        var client = new Client(root, program, _home);
        _clients.Add(client);
        return client;
    }

    [Fact]
    public void A_worktree_just_made_is_answered_and_a_call_waits_for_the_engine()
    {
        var root = Game();
        var client = Start(root);
        Assert.Equal("2025-06-18", (string?)client.Ask("initialize", "{\"protocolVersion\":\"2025-06-18\"}").Wait()["result"]!["protocolVersion"]);
        var call = client.Ask("tools/call", "{\"name\":\"read\",\"_meta\":{\"progressToken\":7}}");
        Assert.Contains("src/engine is not checked out", (string)client.Heard("notifications/progress")["params"]!["message"]!);
        CheckOut(root, whole: false);
        Thread.Sleep(1000);
        Assert.False(call.Is);
        CheckOut(root);
        var said = call.Texts();
        Assert.Contains("being checked out", said[0]);
        Assert.Equal("read done: \"content\":[ 1 ünd", said[1]);
        Assert.Equal(["read", "write"], client.Ask("tools/list").Tools());
    }

    [Fact]
    public void The_list_is_the_last_one_and_the_client_hears_of_another()
    {
        var root = Game();
        CheckOut(root);
        using (var first = Start(root))
        {
            first.Ask("initialize", "{}").Wait();
            Assert.Equal(["read", "write"], first.Ask("tools/list").Tools());
        }
        // Another worktree of any game, whose engine is not there yet.
        var next = Game("next");
        File.WriteAllText(Path.Combine(next, "tools.txt"), "read write more");
        var client = Start(next);
        var hello = client.Ask("initialize", "{\"protocolVersion\":\"2024-11-05\"}").Wait()["result"]!;
        Assert.Equal(("how to work", "fake", "2024-11-05"), ((string?)hello["instructions"], (string?)hello["serverInfo"]!["name"], (string?)hello["protocolVersion"]));
        Assert.True((bool)hello["capabilities"]!["tools"]!["listChanged"]!);
        Assert.Equal(["read", "write"], client.Ask("tools/list").Tools());
        CheckOut(next);
        client.Heard("notifications/tools/list_changed");
        Assert.Equal(["read", "write", "more"], client.Ask("tools/list").Tools());
    }

    [Theory]
    [InlineData("write", 75, true)]         // it has begun nothing: another one gets it
    [InlineData("read", 3, true)]           // it only reads: once more
    [InlineData("write", 3, false)]         // nobody knows how far it came
    public void A_server_that_ends_is_started_again(string tool, int code, bool done)
    {
        var root = Game();
        CheckOut(root);
        var client = Start(root);
        client.Ask("initialize", "{}").Wait();
        client.Ask("tools/list").Tools();
        var answer = client.Ask("tools/call", $"{{\"name\":\"{tool}\",\"arguments\":{{\"exit\":{code}}}}}");
        if (done) Assert.Contains($"{tool} done", answer.Texts()[^1]);
        else Assert.Contains("ended (3) before it had answered", answer.Texts()[0]);
        Assert.Equal(done ? 2 : 1, File.ReadAllLines(Path.Combine(root, "ran.txt")).Length);
        Assert.Contains("read done", client.Ask("tools/call", "{\"name\":\"read\"}").Texts()[^1]);
    }

    [Fact]
    public void What_does_not_start_is_told_with_its_reason()
    {
        var root = Game();
        CheckOut(root);
        File.WriteAllText(Path.Combine(root, "broken.cmd"), "@echo it does not build 1>&2\r\n@exit /b 1\r\n");
        var client = Start(root, @".\broken.cmd mcp");
        client.Ask("initialize", "{}").Wait();
        var answer = client.Ask("tools/call", "{\"name\":\"read\"}");
        Assert.Contains("it does not build", answer.Texts()[0]);
        Assert.True((bool)answer.Wait()["result"]!["isError"]!);
    }

    [Fact]
    public void A_client_that_goes_during_the_start_leaves_nothing_running()
    {
        var root = Game();
        CheckOut(root);
        File.WriteAllText(Path.Combine(root, "slow.cmd"), "@powershell -NoProfile -Command \"Set-Content began.tmp $PID; Move-Item began.tmp began.txt; Start-Sleep 300\"\r\n");
        var client = Start(root, @".\slow.cmd mcp");
        client.Ask("initialize", "{}").Wait();
        var began = Path.Combine(root, "began.txt");
        for (var clock = Stopwatch.StartNew(); !File.Exists(began) && clock.Elapsed < TimeSpan.FromSeconds(60);) Thread.Sleep(50);
        using var build = Process.GetProcessById(int.Parse(File.ReadAllText(began)));
        client.Dispose();
        var ended = build.WaitForExit(10000);
        if (!ended) build.Kill();
        Assert.True(ended);
    }

    [Fact]
    public void A_session_starts_all_its_servers_at_once()
    {
        var root = Game();
        CheckOut(root);
        foreach (var asked in Enumerable.Range(0, 4).Select(_ => Start(root)).ToArray().Select(c => c.Ask("initialize", "{}")).ToArray()) Assert.NotNull(asked.Wait()["result"]);
        Assert.Single(Directory.GetFiles(Path.Combine(_home, "noz", "mcp", "bin"), "*.exe", SearchOption.AllDirectories));
    }

    public void Dispose()
    {
        foreach (var client in _clients) client.Dispose();
        for (var i = 0; i < 20; i++)
            try { Directory.Delete(_home, recursive: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    private sealed class Client : IDisposable
    {
        private readonly Process _process;
        private readonly ConcurrentQueue<JsonNode> _all = new();
        private int _id;

        public Client(string root, string program, string home)
        {
            var start = new ProcessStartInfo("cmd.exe", $"/d /c .\\mcp.cmd fake {program}") { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false) };
            start.Environment["LOCALAPPDATA"] = home;
            _process = Process.Start(start)!;
            _process.OutputDataReceived += (_, e) => { if (e.Data != null) _all.Enqueue(JsonNode.Parse(e.Data)!); };
            _process.ErrorDataReceived += (_, _) => { };
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        public Asked Ask(string method, string values = "{}")
        {
            var id = Interlocked.Increment(ref _id);
            _process.StandardInput.Write($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":{values}}}\n");
            _process.StandardInput.Flush();
            return new Asked(() => _all.FirstOrDefault(m => (int?)m["id"] == id && m["method"] == null));
        }

        public JsonNode Heard(string method) => new Asked(() => _all.FirstOrDefault(m => (string?)m["method"] == method)).Wait();

        public void Dispose()
        {
            if (_process.HasExited) return;
            _process.StandardInput.Close();
            if (!_process.WaitForExit(20000)) _process.Kill(entireProcessTree: true);
        }
    }

    private sealed class Asked(Func<JsonNode?> find)
    {
        public bool Is => find() != null;

        public JsonNode Wait()
        {
            for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(30); Thread.Sleep(10))
                if (find() is { } found) return found;
            throw new TimeoutException("no answer in 30 s");
        }

        public string[] Tools() => [.. Wait()["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!)];
        public string[] Texts() => [.. Wait()["result"]!["content"]!.AsArray().Select(t => (string)t!["text"]!)];
    }
}
