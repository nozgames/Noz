//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor closed over a document that can't be saved: a real (hidden) window of the platform is
//  told to close, or that the system shuts down, and asks the editor's application as the engine
//  sets it up. Nothing edited is lost.
//
//  That is Windows. A Mac's window needs the program's first thread, which a test doesn't have: there
//  the application is told what MacPlatform tells it at every end (the window closed, Quit in the
//  menu, a signal), its BeforeQuit. Nothing keeps the editor open there: what can't be saved is kept
//  beside its file, as at a shutdown on Windows.
//

using System.Runtime.InteropServices;
using NoZ.Platform;
using NoZ.Platform.Windows;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(MeshSourceImportTests))]     // the project's documents are shared
public sealed class QuitTests : IDisposable
{
    private const string Was = "version 1\nmarker a type=cube { position 1 0 0; size 1 1 1 }\n";
    private const uint WM_CLOSE = 0x0010, WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016;

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nuint wParam, nint lParam);

    private readonly string _folder = Directory.CreateTempSubdirectory("noz_quit_").FullName;
    private readonly LevelDocument _document;
    private readonly WindowsPlatform? _platform = OperatingSystem.IsWindows() ? new() : null;
    private readonly IApplication _app = EditorApplication.CreateInstance();

    public QuitTests()
    {
        DocumentNotes.Clear();
        Undo.Clear();
        AssetManifest.IsModified = false;
        LevelDocument.RegisterDef();
        var path = Path.Combine(_folder, "quit_level.level");
        File.WriteAllText(path, Was);
        _document = (LevelDocument)Project.Create(path)!;
        _document.LoadFromDisk();
        _document.Loaded = true;
        _document.ShouldExport = false;
        _document.IncrementVersion();
        _document.Level.Find("a")!.Position = new(7, 0, 0);
        _platform?.Init(new PlatformConfig
        {
            Title = "QuitTests", Width = 400, Height = 300, MinWidth = 0, MinHeight = 0, Hidden = true, Gamepads = false,
            WantsToQuit = _app.WantsToQuit, BeforeQuit = _app.BeforeQuit,
        });
    }

    public void Dispose()
    {
        _platform?.Shutdown();
        ConfirmDialog.Close();
        Undo.Clear();
        Project.Remove(_document);
        DocumentNotes.Clear();
        foreach (var file in Directory.GetFiles(_folder)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, recursive: true);
    }

    private string Edited => _document.Level.Write();
    private string[] Unsaved => [.. Directory.GetFiles(_folder, "*" + OutsideFile.UnsavedExtension).Order(StringComparer.Ordinal)];
    // The window is closed; whether the program ends.
    private bool Close()
    {
        if (_platform == null) { _app.BeforeQuit(); return true; }
        SendMessage(_platform.WindowHandle, WM_CLOSE, 0, 0);
        return !_platform.PollEvents();
    }

    // The end that asks nobody: the process may be gone when this returns.
    private void SystemEnds()
    {
        if (_platform == null) _app.BeforeQuit();
        else SendMessage(_platform.WindowHandle, WM_ENDSESSION, 1, 0);
    }

    private void Lock() => File.SetAttributes(_document.Path, FileAttributes.ReadOnly);

    [Fact]
    public void AClosedWindowSavesAndEnds()
    {
        Assert.True(Close());
        Assert.Equal(Edited, File.ReadAllText(_document.Path));
        Assert.Empty(Unsaved);
        Assert.False(ConfirmDialog.IsVisible);
    }

    [WindowsFact("Only Windows' window asks whether the editor wants to quit; elsewhere what can't be saved is kept beside its file (WhatCannotBeSavedIsKept)")]
    public void ItStaysOpenOverWhatCannotBeSavedAndSaysWhy()
    {
        Lock();
        Assert.False(Close());                              // the loop goes on
        Assert.True(_document.IsModified);
        Assert.True(ConfirmDialog.IsVisible);
        Assert.Contains("quit_level: ", ConfirmDialog.Message);
        Assert.Contains("denied", ConfirmDialog.Message);
        Assert.Empty(Unsaved);

        // The file can be written again: closed again, it saves and ends.
        File.SetAttributes(_document.Path, FileAttributes.Normal);
        Assert.True(Close());
        Assert.Equal(Edited, File.ReadAllText(_document.Path));
    }

    [Fact]
    public void WhatCannotBeSavedIsKept()
    {
        Lock();
        SystemEnds();
        Assert.Equal(Was, File.ReadAllText(_document.Path));
        Assert.Equal(Edited, File.ReadAllText(Assert.Single(Unsaved)));
        Assert.False(ConfirmDialog.IsVisible);
    }

    // The process may be gone when the message returns: all is written by then.
    [WindowsFact("The messages Windows sends before it shuts down")]
    public void AShutdownOfTheSystemKeepsItBesideTheFile()
    {
        Lock();
        Assert.NotEqual(0, SendMessage(_platform!.WindowHandle, WM_QUERYENDSESSION, 0, 0));
        SendMessage(_platform.WindowHandle, WM_ENDSESSION, 0, 0);       // called off
        Assert.Empty(Unsaved);
        Assert.True(_platform.PollEvents());

        SendMessage(_platform.WindowHandle, WM_ENDSESSION, 1, 0);
        Assert.Equal(Was, File.ReadAllText(_document.Path));
        Assert.Equal(Edited, File.ReadAllText(Assert.Single(Unsaved)));
        Assert.False(ConfirmDialog.IsVisible);
        Assert.False(_platform.PollEvents());                           // and ends, without asking
    }

    // Only its .meta can't be written: that is kept, the file is saved.
    [Fact]
    public void AMetaThatCannotBeWritten()
    {
        File.WriteAllText(_document.Path + ".meta", "[other]\nkey = 1\n");
        File.SetAttributes(_document.Path + ".meta", FileAttributes.ReadOnly);
        _document.Position = new(3, 4);
        if (_platform != null)
        {
            Assert.False(Close());
            Assert.True(ConfirmDialog.IsVisible);
        }
        SystemEnds();
        Assert.Equal(Edited, File.ReadAllText(_document.Path));
        var meta = PropertySet.LoadFile(Assert.Single(Unsaved))!;
        Assert.Equal(new(3, 4), meta.GetVector2("editor", "position", default));
        Assert.Equal("1", meta.GetString("other", "key", ""));
    }

    // The next start says so, for as long as the file is there; and it is no source.
    [Fact]
    public void WhatWasKeptIsSaidAtTheNextStart()
    {
        Lock();
        SystemEnds();
        Assert.All(Unsaved, f => Assert.Null(Project.ResolveDef(f)));
        DocumentNotes.Clear();
        Project.NoteUnsaved([_folder]);
        var note = DocumentNotes.Shown.Single(n => n.Name == "quit_level.level");
        Assert.Equal(DocumentNoteKind.Kept, note.Kind);
        Assert.Contains("quit_level.level.unsaved", note.Text);
        DocumentNotes.Update();
        Assert.Contains(note, DocumentNotes.Shown);
    }

    // A file another program holds open can't even be read: the state is kept all the same.
    [Fact]
    public void AFileHeldByAnotherProgram()
    {
        using (new FileStream(_document.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            SystemEnds();
        Assert.Contains(Unsaved, f => File.ReadAllText(f) == Edited);
    }
}
