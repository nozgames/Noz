//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One import at a time writes a project's assets (ImportLock), whoever starts it: the second waits,
//  says for whom and does what is left; what was cut off is made again. Each import is a process of
//  its own (tests/ImportProgram), held in the middle where a test needs it there.
//

using System.Diagnostics;
using Xunit;

namespace NoZ.Editor.MeshTools.Tests;

public sealed class TwoImportsTests : IDisposable
{
    private const string Palette = "version 2\nsize 1024\ngradient_size 256 8\nfilter linear\n\ngradient 0 wood\n    stop 0 #3a2a18\n    stop 1 #a07848\n";
    private const string Box = """
        version 1
        palette colours
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0
        }
        faces {
            f 0 1 2 3 gradient=wood
            f 3 2 1 0 gradient=wood
        }
        """;

    private static readonly string[] All = ["mesh/barrel", "mesh/crate", "texture/colours"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "noz_two_imports_tests", Guid.NewGuid().ToString("N"));
    private readonly List<Import> _started = [];
    private string Output => Path.Combine(_root, "out");

    public TwoImportsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "assets"));
        File.WriteAllText(Path.Combine(_root, "editor.cfg"), "[editor]\noutput_path = ./out\n\n[source]\nassets\n");
        File.WriteAllText(Path.Combine(_root, "assets", "colours.palette"), Palette);
        File.WriteAllText(Path.Combine(_root, "assets", "crate.mesh"), Box);
        File.WriteAllText(Path.Combine(_root, "assets", "barrel.mesh"), Box);
        // As in a fresh checkout, which has what an import writes beside its sources (a palette's .png).
        Start().Ends(0);
        Directory.Delete(Output, recursive: true);
        File.Delete(ImportStamp.PathFor(Output));
        File.Delete(ImportLock.PathFor(Output));
    }

    public void Dispose()
    {
        foreach (var import in _started) import.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private Import Start(string? root = null, string? stopAt = null)
    {
        var import = new Import(root ?? _root, stopAt);
        _started.Add(import);
        return import;
    }

    // A process whose lines are waited for; no wait is longer than a minute.
    private sealed class Import : IDisposable
    {
        private const int LimitMs = 60_000;
        private readonly Process _process;
        private readonly List<string> _lines = [];
        private bool _ended;

        public Import(string root, string? stopAt)
        {
            var start = new ProcessStartInfo("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "ImportProgram.dll"));
            start.ArgumentList.Add(root);
            if (stopAt != null) start.ArgumentList.Add(stopAt);
            _process = Process.Start(start)!;
            _process.OutputDataReceived += (_, e) =>
            {
                lock (_lines)
                {
                    if (e.Data != null) _lines.Add(e.Data);
                    else _ended = true;
                    Monitor.PulseAll(_lines);
                }
            };
            _process.BeginOutputReadLine();
        }

        public int Id => _process.Id;
        public string Said { get { lock (_lines) return string.Join('\n', _lines); } }
        public string[] Exported { get { lock (_lines) return [.. _lines.Where(l => l.StartsWith("Exported ")).Select(l => l["Exported ".Length..]).Order()]; } }

        private void Until(Func<bool> done, string what)
        {
            var clock = Stopwatch.StartNew();
            lock (_lines)
                while (!done())
                {
                    var left = LimitMs - (int)clock.ElapsedMilliseconds;
                    Assert.True(left > 0 && !_ended && Monitor.Wait(_lines, left) || done(), $"no '{what}' in: {string.Join('\n', _lines)}");
                }
        }

        public void Says(string text) => Until(() => _lines.Any(l => l.Contains(text, StringComparison.Ordinal)), text);

        public Import Goes()
        {
            _process.StandardInput.WriteLine();
            return this;
        }

        public void Ends(int code)
        {
            Until(() => _ended, "end");
            Assert.True(_process.WaitForExit(LimitMs));
            Assert.True(_process.ExitCode == code, Said);
        }

        public void Kill()
        {
            _process.Kill();
            Assert.True(_process.WaitForExit(LimitMs));
        }

        public void Dispose()
        {
            try { _process.Kill(); } catch (InvalidOperationException) { }
            _process.WaitForExit(LimitMs);
            _process.Dispose();
        }
    }

    private void Finished()
    {
        Assert.False(ImportLock.IsUnfinished(Output));
        var again = Start();
        again.Ends(0);
        Assert.Contains("Up to date", again.Said);
    }

    [Fact]
    public void StartedAtOnceEachAssetIsMadeOnce()
    {
        var both = new[] { Start(), Start() };
        foreach (var import in both) import.Ends(0);
        Assert.Equal(All, both.SelectMany(i => i.Exported).Order());
        Finished();
    }

    [Fact]
    public void TheSecondWaitsAndFindsNothingLeft()
    {
        var first = Start(stopAt: "Exported mesh/");
        first.Says("AT");
        Assert.True(ImportLock.IsUnfinished(Output));
        var second = Start();
        second.Says($"Waiting for another import of this project: process {first.Id} (");
        first.Goes().Ends(0);
        second.Ends(0);
        Assert.Equal(All, first.Exported);
        Assert.Empty(second.Exported);
        Assert.Single(second.Said.Split('\n'), l => l.StartsWith("Waiting for"));
        Assert.Contains("Up to date", second.Said);
        Finished();
    }

    // The one that waits goes on when the other is killed; half a file, newer than its source, is made again.
    [Fact]
    public void WhatWasCutOffIsFinishedByTheNext()
    {
        var first = Start(stopAt: "Exported mesh/crate");
        first.Says("AT");
        var second = Start();
        second.Says("Waiting for");
        var crate = Path.Combine(Output, "mesh", "crate");
        var whole = File.ReadAllBytes(crate);
        File.WriteAllBytes(crate, whole[..(whole.Length / 2)]);
        File.SetLastWriteTimeUtc(crate, DateTime.UtcNow.AddMinutes(1));
        first.Kill();
        second.Ends(0);
        Assert.Contains("cut off at mesh/crate", second.Said);
        Assert.Equal(All.Except(first.Exported).Append("mesh/crate").Order(), second.Exported);
        Assert.Equal(whole, File.ReadAllBytes(crate));
        Finished();
    }

    [Fact]
    public void KilledWithNobodyWaitingItStaysUnfinished()
    {
        var first = Start(stopAt: "Exported ");
        first.Says("AT");
        first.Kill();
        Assert.True(Directory.Exists(Output));
        Assert.True(ImportLock.IsUnfinished(Output));
        var next = Start();
        next.Ends(0);
        Assert.Contains(first.Exported[0], next.Exported);
        Assert.Equal(All, All.Where(a => File.Exists(Path.Combine(Output, a))));
        Finished();
    }

    // One folder by two paths: in capitals with a slash at its end, and through a junction or link.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneRootWrittenInTwoWays(bool link)
    {
        if (!link && OperatingSystem.IsLinux()) return;      // (two folders there)
        var other = _root.ToUpperInvariant() + Path.DirectorySeparatorChar;
        if (link)
        {
            other = _root + "-link";
            if (OperatingSystem.IsWindows())
            {
                using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/d", "/c", "mklink", "/J", other, _root]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
                Assert.True(made.WaitForExit(60_000));
            }
            else Directory.CreateSymbolicLink(other, _root);
        }
        try
        {
            var first = Start(stopAt: "Exported mesh/");
            first.Says("AT");
            var second = Start(other);
            second.Says($"process {first.Id} (");
            first.Goes().Ends(0);
            second.Ends(0);
            Assert.Empty(second.Exported);
        }
        finally { if (link) Directory.Delete(other); }
    }

    [Fact]
    public void ALockThatCantBeHadIsAnErrorAndNoWait()
    {
        var path = ImportLock.PathFor(Output);
        File.WriteAllText(path, "");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var import = Start();
            import.Ends(1);
            Assert.Contains("error: Can't import: ", import.Said);
            Assert.Contains(path, import.Said);
            Assert.DoesNotContain("Waiting", import.Said);
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    // What stands in the lock is no path to delete outside the output.
    [Fact]
    public void NothingOutsideTheOutputIsDeleted()
    {
        File.WriteAllText(ImportLock.PathFor(Output), Path.Combine("..", "assets", "crate.mesh"));
        Start().Ends(0);
        Assert.True(File.Exists(Path.Combine(_root, "assets", "crate.mesh")));
    }
}
