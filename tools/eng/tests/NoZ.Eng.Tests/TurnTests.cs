using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Eng.Tests;

// The line for heavy work (turn.cmd), with a folder and a name of its own: never the PC's real one. Each step waits for what it
// needs to see, so a full PC only makes them slower.
public sealed class TurnTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("noz-turn").FullName, _name = $"NoZTurnTest{Guid.NewGuid():N}";
    readonly List<Process> _started = [];
    readonly string _exe = "";

    string In(string file) => Path.Combine(_root, file);
    string Line => In(@"noz\turn");

    // work.exe say <words>: the words as they came, and how it runs. work.exe <name>: begins, starts a child, and works until
    // somebody writes <name>.go; the child stays behind.
    const string Work = """
        using System; using System.Diagnostics; using System.IO; using System.Threading;
        static class Work { static int Main(string[] a) {
            if (a[0] == "say") {
                Console.WriteLine("[" + string.Join("][", a) + "]");
                var me = Process.GetCurrentProcess();
                Console.WriteLine(me.PriorityClass + " " + (long)me.ProcessorAffinity + " " + Environment.GetEnvironmentVariable("UseSharedCompilation") + " " + Environment.GetEnvironmentVariable("MSBUILDDISABLENODEREUSE"));
                return -5; }
            var at = AppDomain.CurrentDomain.BaseDirectory + a[0];
            var child = Process.Start(new ProcessStartInfo("ping", "-n 3000 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            File.WriteAllText(at + ".tmp", Process.GetCurrentProcess().Id + " " + child.Id);
            File.Move(at + ".tmp", at + ".began");
            while (!File.Exists(at + ".go")) Thread.Sleep(50);
            return 3; } }
        """;

    public TurnTests()
    {
        if (!SampleGame.Windows) return;
        Directory.CreateDirectory(In("noz"));
        File.WriteAllText(In("work.cs"), Work);
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using (var made = Process.Start(new ProcessStartInfo(csc, ["/nologo", "/out:" + In("work.exe"), In("work.cs")]) { CreateNoWindow = true })!) made.WaitForExit();
        Settings("PLACES=2");
        _exe = End(Start("cmd.exe", $"/d /s /c \"\"{Turn("turn.cmd")}\" --where\"")).Out.Trim();
        Assert.True(File.Exists(_exe), _exe);
    }

    public void Dispose()
    {
        foreach (var process in _started)
        {
            try { process.Kill(true); process.WaitForExit(); } catch (InvalidOperationException) { }
            process.Dispose();
        }
        // (A program that was just ended may hold its folder a moment longer.)
        Until(() => { try { Directory.Delete(_root, true); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } });
    }

    static string Turn(string file) => Path.Combine(SampleGame.Here(), file);

    void Settings(string more) => File.WriteAllText(In(@"noz\turn.env"), $"# this PC's\r\nNAME={_name}\r\nINSIDE=TEST_TURN\r\n{more}\r\n");

    Process Start(string program, string arguments, string? inside = null, string folder = "", string? path = null)
    {
        var start = new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = In(folder) };
        start.Environment["LOCALAPPDATA"] = _root;
        start.Environment["PATH"] = SampleGame.Here() + ";" + (path ?? start.Environment["PATH"]);
        start.Environment["TEST_TURN"] = inside;
        // (These tests may run in a turn themselves.)
        foreach (var variable in new[] { "NOZ_TURN", "PSModulePath", "UseSharedCompilation", "MSBUILDDISABLENODEREUSE" }) start.Environment.Remove(variable);
        var process = Process.Start(start)!;
        _started.Add(process);
        return process;
    }

    static (int Code, string Out, string Err) End(Process process)
    {
        var errors = process.StandardError.ReadToEndAsync();
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, said, errors.Result);
    }

    static void Until(Func<bool> seen)
    {
        for (var began = Stopwatch.StartNew(); !seen(); Thread.Sleep(30)) Assert.True(began.Elapsed < TimeSpan.FromMinutes(3), "nothing came of it");
    }

    // A job in the line: when this returns it waits, or it works.
    Process Job(string name, bool works, string options = "", string folder = "")
    {
        var turn = Start(_exe, $"--as {name} {options} \"{In("work.exe")}\" {name}", folder: folder);
        Until(() => works ? Began(name) : Status("waiting").Contains(name));
        return turn;
    }

    bool Began(string name) => File.Exists(In(name + ".began"));
    void Go(string name) => File.WriteAllText(In(name + ".go"), "");

    // The job's program and its child.
    int[] Both(string name) => [.. File.ReadAllText(In(name + ".began")).Split(' ').Select(int.Parse)];

    static bool Alive(int id)
    {
        try { using var process = Process.GetProcessById(id); return !process.HasExited; }
        catch (ArgumentException) { return false; }
    }

    string[] Status(string which)
    {
        using var said = JsonDocument.Parse(End(Start(_exe, "status --json")).Out);
        return [.. said.RootElement.GetProperty(which).EnumerateArray().Select(j => j.GetProperty("as").GetString()!)];
    }

    [Fact]
    public void WhoCameFirstIsNext()
    {
        if (!SampleGame.Windows) return;
        var first = Job("a", true);
        Job("b", true);
        foreach (var name in new[] { "c", "d", "e" }) Job(name, false);
        Assert.Equal(["a", "b"], Status("running"));
        Assert.Equal(["c", "d", "e"], Status("waiting"));
        Assert.Equal(5, Directory.GetFiles(Line, "*.json").Length);

        var next = new Queue<string>(["c", "d", "e"]);
        foreach (var done in new[] { "b", "a", "d", "c" })
        {
            Go(done);
            if (next.TryDequeue(out var name)) Until(() => Began(name));
            Assert.DoesNotContain(next, Began);
        }
        Assert.Equal(3, End(first).Code);
        Until(() => Status("running") is ["e"]);
        Assert.Empty(Status("waiting"));
        // What a job leaves behind ends with it.
        Assert.DoesNotContain(Both("a"), Alive);
    }

    // One folder with many jobs doesn't have the line for itself, and a short job doesn't stand in it.
    [Fact]
    public void AFoldersSecondJobStandsBehindTheOthersFirst()
    {
        if (!SampleGame.Windows) return;
        Settings("PLACES=1\r\nSHORTMAX=0.1");
        foreach (var folder in new[] { "one", "two", "three", "four" }) Directory.CreateDirectory(In(folder + @"\.git\deep"));
        Job("a", true, folder: "one");
        foreach (var name in new[] { "b", "c", "d" }) Job(name, false, folder: name == "c" ? @"one\.git\deep" : "one");
        Job("e", false, folder: "two");
        Job("f", false, folder: "two");
        Job("g", false, folder: "three");
        // (b was next already when the others came, and stays it.)
        Assert.Equal(["b", "e", "g", "c", "f", "d"], Status("waiting"));
        Assert.Contains("a folder's second job stands behind", End(Start(_exe, "status")).Out);

        var small = Job("s", true, "--short", "one");
        Job("t", false, "--short", "one");
        Assert.Equal(["a", "s"], Status("running"));
        Assert.Equal(124, End(small).Code);         // over its limit
        Until(() => Began("t"));
        Assert.Equal(2, End(Start(_exe, "--short --max 1 work.exe say")).Code);

        // The turns come in that order, and one who comes meanwhile for the first time is before the second jobs.
        foreach (var (done, next) in new[] { ("a", "b"), ("b", "e"), ("e", "g"), ("g", "h"), ("h", "c"), ("c", "f"), ("f", "d") })
        {
            if (next == "g") Job("h", false, folder: "four");
            Go(done);
            Until(() => Began(next));
        }
    }

    [Fact]
    public void OneTakenOutOfTheLineCostsItsFolderNothing()
    {
        if (!SampleGame.Windows) return;
        Settings("PLACES=1");
        foreach (var folder in new[] { "one", "two" }) Directory.CreateDirectory(In(folder + @"\.git"));
        Job("a", true, folder: "one");
        Job("b", false, folder: "two");
        Process[] out_ = [Job("c", false, folder: "one"), Job("d", false, folder: "one")];
        Job("e", false, folder: "one");
        Job("f", false, folder: "two");
        Job("g", false, folder: "two");
        Assert.Equal(["b", "c", "f", "d", "g", "e"], Status("waiting"));
        foreach (var process in out_) { process.Kill(); process.WaitForExit(); }
        // The one behind them moves up, and one that comes stands where it would have without them.
        Until(() => Status("waiting") is ["b", "e", "f", "g"]);
        Job("h", false, folder: "one");
        Assert.Equal(["b", "e", "f", "g", "h"], Status("waiting"));
        // One that had its place keeps the round it used.
        Go("a");
        Until(() => Began("b"));
        Go("b");
        Until(() => Began("e"));
        Job("i", false, folder: "one");
        Assert.Equal(["f", "g", "h", "i"], Status("waiting"));
    }

    [Fact]
    public void AKilledOneLeavesNothingAndTheLineGoesOn()
    {
        if (!SampleGame.Windows) return;
        Settings("PLACES=1");
        var working = Job("a", true);
        var waiting = Job("b", false);
        // This one's shell is killed, not the turn: nobody waits for it any more.
        var shell = Start("cmd.exe", $"/d /s /c \"\"{Turn("turn.cmd")}\" --as c \"{In("work.exe")}\" c\"");
        Until(() => Status("waiting") is ["b", "c"]);
        Job("d", false);
        Job("e", false);
        Job("f", false);

        waiting.Kill();         // while it waits
        waiting.WaitForExit();
        Until(() => Directory.GetFiles(Line, "*.waiting.json").Length == 4);       // (no turn has looked: the file goes by itself)
        Assert.False(Began("c"));

        working.Kill();         // while it works, and only the turn itself
        Until(() => Began("c"));
        Until(() => !Both("a").Any(Alive));

        shell.Kill();
        Until(() => Began("d"));
        Until(() => !Both("c").Any(Alive));

        using (var program = Process.GetProcessById(Both("d")[0])) program.Kill();      // the job itself
        Until(() => Began("e"));
        Until(() => !Both("d").Any(Alive));
        Assert.Equal(["e"], Status("running"));
        Assert.Equal(["f"], Status("waiting"));
        Assert.False(File.Exists(In("b.began")));
    }

    [Fact]
    public void ATurnHasALimit()
    {
        if (!SampleGame.Windows) return;
        // (Long enough that the job has begun, on a full PC too.)
        var (code, _, err) = End(Job("a", true, "--max 0.1"));
        Assert.Equal(124, code);
        Assert.Contains("ended after 0.1 min", err);
        Assert.DoesNotContain(Both("a"), Alive);
        Assert.Empty(Status("running"));
    }

    // A script with the same mutexes and no files is in the same line; who is in a turn already asks for none.
    [Fact]
    public void ItSharesThePlacesWithAnotherScript()
    {
        if (!SampleGame.Windows) return;
        // (A mutex is its thread's: no await in here.)
        using var first = new Mutex(true, $@"Global\{_name}0");
        using var second = new Mutex(true, $@"Global\{_name}1");
        var turn = Start(_exe, $"\"{In("work.exe")}\" say");
        Until(() => Directory.GetFiles(Line, "*.waiting.json").Length == 1);
        Assert.Contains("place 1: taken by a script", End(Start(_exe, "status")).Out);
        var (code, said, err) = End(Start(_exe, $"\"{In("work.exe")}\" say", "1"));
        Assert.Equal((-5, ""), (code, err));
        Assert.StartsWith("[say]", said);
        Assert.False(turn.HasExited);
        second.ReleaseMutex();
        (code, _, err) = End(turn);
        Assert.Equal(-5, code);
        Assert.Contains("turn: place 1 after ", err);
        first.ReleaseMutex();
    }

    // A script without an ending, where only Git's `cmd` folder is in PATH, as its installer leaves it.
    [Fact]
    public void AScriptFindsGitsBash()
    {
        if (!SampleGame.Windows) return;
        File.WriteAllText(In("script"), "#!/bin/sh\necho \"[$1]\"\n");
        var git = Path.Combine(Path.GetDirectoryName(MacLockTests.Bash())!, "..", "cmd");
        var (code, said, err) = End(Start(_exe, "./script \"a b\"", path: $"{Environment.SystemDirectory};{Path.GetFullPath(git)}"));
        Assert.Equal((0, "[a b]"), (code, said.Trim()));
        Assert.DoesNotContain("not found", err);
    }

    [Fact]
    public void ThePCSaysHowMuchATurnGets()
    {
        if (!SampleGame.Windows || Environment.ProcessorCount < 2) return;
        Settings("PLACES=1\r\nCORES=1\r\nPRIORITY=Idle");
        // One that a power cut left: its process is another by now.
        File.WriteAllText(Path.Combine(Line, "000007.waiting.json"), $$"""{"ticket":7,"state":"waiting","pid":{{Environment.ProcessId}},"born":"1"}""");
        var got = Regex.Match(End(Start(_exe, $"\"{In("work.exe")}\" say")).Out, @"Idle (\d+) false 1");
        Assert.True(got.Success && long.IsPow2(long.Parse(got.Groups[1].Value)), got.Value);
        Assert.Empty(Directory.GetFiles(Line, "*.json"));
        Assert.Equal(127, End(Start(_exe, "no-such-program")).Code);
        Assert.Equal(2, End(Start(_exe, "")).Code);
    }

    const string Got = "[say][a b][a=6,b=3][x;y][--][--f=1][a & b]";

    [Theory]
    [InlineData("cmd", "turn work.exe say \"a b\" a=6,b=3 x;y -- --f=1 \"a & b\" \"q \\\"r\\\"\" \"\"", Got + "[q \"r\"][]")]
    [InlineData("cmd", "turn inner.cmd say \"a b\" a=6,b=3 x;y -- --f=1 \"a & b\"", Got)]
    // (A quote in a word is lost between PowerShell and any .cmd: written \" it arrives.)
    [InlineData("powershell", "turn .\\work.exe say 'a b' a=6,b=3 'x;y' -- --f=1 'a & b' 'q \\\"r\\\"'", Got + "[q \"r\"]")]
    [InlineData("pwsh", "turn .\\work.exe say 'a b' a=6,b=3 'x;y' -- --f=1 'a & b' 'q \\\"r\\\"'", Got + "[q \"r\"]")]
    [InlineData("bash", "turn ./work.exe say 'a b' a=6,b=3 'x;y' -- --f=1 'a & b' 'q \"r\"' '' 'a&b'", Got + "[q \"r\"][][a&b]")]
    [InlineData("bash", "turn.cmd ./work.exe say 'a b' a=6,b=3 'x;y' -- --f=1 'a & b' 'q \"r\"' ''", Got + "[q \"r\"][]")]
    [InlineData("bash", "turn ./inner.sh say 'a b' a=6,b=3 'x;y' -- --f=1 'a & b' 'q \"r\"' ''", Got + "[q \"r\"][]")]
    public void TheArgumentsArriveAsTheyWereWritten(string shell, string typed, string got)
    {
        if (!SampleGame.Windows || shell == "pwsh" && !(Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Any(p => p.Length > 0 && File.Exists(Path.Combine(p, "pwsh.exe")))) return;
        File.WriteAllText(In("inner.cmd"), "@\"%~dp0work.exe\" %*\r\n");
        File.WriteAllText(In("inner.sh"), "#!/bin/sh\n./work.exe \"$@\"\n");
        File.WriteAllText(In("typed.cmd"), $"@{typed}\r\n");
        File.WriteAllText(In("typed.sh"), $"{typed}\n");
        File.WriteAllText(In("typed.ps1"), $"{typed}\r\nexit $LASTEXITCODE\r\n");
        var (code, said, err) = End(shell switch
        {
            "cmd" => Start("cmd.exe", @"/d /c .\typed.cmd"),
            "bash" => Start(MacLockTests.Bash(), "typed.sh"),
            _ => Start(shell + ".exe", "-NoProfile -ExecutionPolicy Bypass -File typed.ps1"),
        });
        Assert.True(said.StartsWith(got + "\r\n"), said + err);
        Assert.Contains("BelowNormal", said);
        Assert.Equal(shell == "bash" ? 127 : -5, code);        // (what Git Bash makes of any code below zero)
    }
}
