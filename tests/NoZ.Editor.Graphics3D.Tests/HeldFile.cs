//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What differs between the systems the tests run on: a file that can be read and not written, and
//  a fact about Windows alone.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// A save of the file fails for as long as this is held. On Windows another program holds it open;
// elsewhere an open file refuses no write, so it is made read-only.
internal sealed class HeldFile : IDisposable
{
    private readonly string _path;
    private readonly FileStream? _open;

    public HeldFile(string path)
    {
        _path = path;
        if (OperatingSystem.IsWindows()) _open = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        else File.SetAttributes(path, FileAttributes.ReadOnly);
    }

    public void Dispose()
    {
        if (_open != null) _open.Dispose();
        else File.SetAttributes(_path, FileAttributes.Normal);
    }

    // What a write to it throws: "in use" or "denied".
    public static void Refuses(Action save) =>
        Assert.True(Record.Exception(save) is IOException or UnauthorizedAccessException, "the save was not refused");
}

// Runs on Windows only; the reason says why the thing isn't there elsewhere.
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute(string reason)
    {
        if (!OperatingSystem.IsWindows()) Skip = reason;
    }
}
