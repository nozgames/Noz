//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using Xunit;

namespace NoZ.Drive.Tests;

public class ProcessesTests
{
    // A program that ends and leaves one of its own running with its output (a build's helpers do): the
    // caller is told so, and doesn't wait for that one to end.
    [Fact]
    public async Task AProgramLeftRunningDoesNotHoldTheCaller()
    {
        var (exe, args) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", "start", "/b", "ping", "-n", "12", "127.0.0.1" })
            : ("/bin/sh", ["-c", "sleep 11 &"]);
        var clock = Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<ToolException>(() => Processes.RunAsync(exe, args, Path.GetTempPath(), TimeSpan.FromSeconds(60), default, outputWait: TimeSpan.FromSeconds(1)));
        Assert.Contains("still open", e.Message);
        Assert.Contains(Path.GetFileName(exe), e.Message);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 8);
    }

    [Fact]
    public async Task WhatItWroteComesBack()
    {
        var (exe, args) = OperatingSystem.IsWindows() ? ("cmd.exe", new[] { "/c", "echo out& echo err>&2& exit 3" }) : ("/bin/sh", ["-c", "echo out; echo err >&2; exit 3"]);
        var o = await Processes.RunAsync(exe, args, Path.GetTempPath(), TimeSpan.FromSeconds(60), default);
        Assert.Equal((3, "out", "err"), (o.Code, o.Stdout.Trim(), o.Stderr.Trim()));
    }
}
