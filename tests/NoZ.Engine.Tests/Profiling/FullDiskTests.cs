//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A log that can't be written (a full or locked disk) ends itself and not the game, and says so once.
//

using System.Reflection;
using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public sealed class FullDiskTests : IDisposable
{
    private readonly string? _path = Log.Path;
    private readonly bool _muted = Log.Muted;
    private readonly Action<LogLevel, string>? _listener = Log.Listener;
    private readonly string _folder = Directory.CreateTempSubdirectory("noz-full").FullName;
    private readonly List<string> _said = [];

    public FullDiskTests()
    {
        Log.Muted = false;
        Log.Listener = (_, text) => _said.Add(text);
    }

    public void Dispose()
    {
        FrameProfiler.StopLog();
        (Log.Path, Log.Muted, Log.Listener) = (_path, _muted, _listener);
        Directory.Delete(_folder, true);
    }

    [Fact]
    public void TheLogGoesOnWithoutItsFile()
    {
        Log.Path = _folder;         // a folder: nothing writes to it as to a file
        for (var i = 0; i < 3; i++) Log.Info($"line {i}");
        Assert.Equal(["line 0", "line 1", "line 2"], _said.Where(s => s.StartsWith("line")));
        Assert.Single(_said, s => s.Contains("written no further"));
    }

    [Fact]
    public void TheProfilersLogEndsAndTheGameGoesOn()
    {
        static FieldInfo Of(string name) => typeof(FrameProfiler).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!;
        FrameProfiler.StartLog(Path.Combine(_folder, "frames.csv"));
        Assert.True(FrameProfiler.Logging);
        ((FileStream)Of("_logFile").GetValue(null)!).Dispose();         // from here on every write fails
        Of("_logLength").SetValue(null, 10);
        FrameProfiler.StopLog();
        Assert.False(FrameProfiler.Logging);
        Assert.Single(_said, s => s.Contains("written no further"));

        FrameProfiler.StartLog(Path.Combine(_folder, "again.csv"));
        Assert.True(FrameProfiler.Logging);
    }
}
