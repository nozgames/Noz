//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Desktop persistent data (game.cfg): several game instances on one machine save and load the
//  same file, so a busy file must never throw. Uses its own folder under %LOCALAPPDATA%. DesktopFiles
//  is what both desktop platforms save and load with, so no platform is needed.
//

using System.Text;
using NoZ.Platform;
using Xunit;

namespace NoZ.Engine.Tests;

public class PersistentDataTests
{
    private const string FileName = "test.cfg";

    private static void Save(string app, string text) =>
        DesktopFiles.SavePersistentData(FileName, new MemoryStream(Encoding.UTF8.GetBytes(text)), app);

    private static string? Load(string app)
    {
        using var s = DesktopFiles.LoadPersistentData(FileName, app);
        return s == null ? null : new StreamReader(s).ReadToEnd();
    }

    private static void WithApp(Action<string, string> test)
    {
        var app = "noz-test-" + Guid.NewGuid().ToString("N");
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), app);
        try
        {
            test(app, dir);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void SaveReplacesAndLeavesNoTempFiles() => WithApp((app, dir) =>
    {
        Assert.Null(Load(app));
        Save(app, "one");
        Assert.Equal("one", Load(app));
        Save(app, "two");
        Assert.Equal("two", Load(app));
        Assert.Equal([FileName], Directory.GetFiles(dir).Select(Path.GetFileName));
    });

    [Fact]
    public void BusyFileDoesNotThrow() => WithApp((app, dir) =>
    {
        Save(app, "one");
        var path = Path.Combine(dir, FileName);

        // Another instance has it open for reading: on Windows the save gives up quietly, nothing
        // changes; a Mac replaces an open file, and the save goes through.
        using (File.OpenRead(path))
            Save(app, "two");
        Assert.Equal(OperatingSystem.IsWindows() ? "one" : "two", Load(app));
        Assert.Equal([FileName], Directory.GetFiles(dir).Select(Path.GetFileName));

        // Another instance is writing it: the load reads as no data.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(Load(app));

        Save(app, "three");
        Assert.Equal("three", Load(app));
    });

    [Fact]
    public void ConcurrentSavesDoNotThrow() => WithApp((app, dir) =>
    {
        var texts = Enumerable.Range(0, 8).Select(i => $"writer {i}").ToArray();
        Parallel.For(0, texts.Length, i =>
        {
            for (var n = 0; n < 20; n++)
            {
                Save(app, texts[i]);
                Load(app);
            }
        });
        Assert.Contains(Load(app), texts);
        Assert.Equal([FileName], Directory.GetFiles(dir).Select(Path.GetFileName));
    });
}
