//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// What a 3D document shows in the workspace before its thumbnail is drawn (MeshThumbnail.Look):
// a document framed from the project tree, or coming into view, used to draw its type's icon in
// full white for the frames its thumbnail took (a white flash on every mesh shown the first
// time). While an image is coming it is a dim stand-in now, and a thumbnail drawn the first time
// starts reading its geometry in that draw, not a frame later; the white icon stays for a
// document with nothing to show.
public class ThumbnailLookTests : IDisposable
{
    private readonly MeshDocument _document = new() { Path = Path.Combine(Path.GetTempPath(), "thumbnail_look.mesh"), Name = "thumbnail_look" };
    private static readonly Rect Bounds = new(-1, -1, 2, 2);

    public void Dispose() => _document.Dispose();

    private static ThumbnailGeometry Triangle() => MeshThumbnail.FromMesh(
        [
            new MeshVertex3D(Vector3.Zero, Vector3.UnitY, Vector4.Zero, Vector2.Zero, Vector4.One),
            new MeshVertex3D(Vector3.UnitX, Vector3.UnitY, Vector4.Zero, Vector2.Zero, Vector4.One),
            new MeshVertex3D(Vector3.UnitZ, Vector3.UnitY, Vector4.Zero, Vector2.Zero, Vector4.One),
        ],
        [0, 1, 2]);

    [Fact]
    public void FirstDraw_StartsReadingAtOnce_AndWaitsDim()
    {
        var reads = 0;
        var pending = new TaskCompletionSource<ThumbnailGeometry?>();
        var thumbnail = new MeshThumbnail(_document, _ => { reads++; return pending.Task; });

        Assert.Equal(ThumbnailLook.Waiting, thumbnail.Look);    // never drawn: an image is coming
        Assert.False(thumbnail.DrawWorkspace(Bounds));          // no image: the document draws the stand-in
        Assert.Equal(1, reads);                                 // started in the draw itself
        Assert.True(thumbnail.IsLoading);
        Assert.Equal(ThumbnailLook.Waiting, thumbnail.Look);

        Assert.False(thumbnail.DrawWorkspace(Bounds));          // drawn again while reading: once
        Assert.Equal(1, reads);
        pending.SetResult(null);
    }

    [Fact]
    public void ReadGeometry_WaitingForItsRender_StaysDim()
    {
        var thumbnail = new MeshThumbnail(_document, _ => Task.FromResult<ThumbnailGeometry?>(Triangle()));
        thumbnail.DrawWorkspace(Bounds);
        thumbnail.Update(null!, mayRender: false);              // collected, its render not allowed yet

        Assert.True(thumbnail.IsLoading);
        Assert.Equal(ThumbnailLook.Waiting, thumbnail.Look);
    }

    [Fact]
    public void NothingToShow_DrawsTheIcon()
    {
        var empty = new MeshThumbnail(_document, _ => Task.FromResult<ThumbnailGeometry?>(null));
        empty.DrawWorkspace(Bounds);
        empty.Update(null!, mayRender: false);
        Assert.Equal(ThumbnailLook.Icon, empty.Look);

        var broken = new MeshThumbnail(_document, _ => Task.FromException<ThumbnailGeometry?>(new IOException("unreadable")));
        broken.DrawWorkspace(Bounds);
        broken.Update(null!, mayRender: false);
        Assert.Equal(ThumbnailLook.Icon, broken.Look);

        // The document changes (a re-export): an image may come again.
        broken.Invalidate();
        Assert.Equal(ThumbnailLook.Waiting, broken.Look);
    }

    [Fact]
    public void DisposedDocument_NeitherReadsNorWaits()
    {
        var reads = 0;
        var thumbnail = new MeshThumbnail(_document, _ => { reads++; return Task.FromResult<ThumbnailGeometry?>(Triangle()); });
        _document.Dispose();

        Assert.False(thumbnail.DrawWorkspace(Bounds));
        Assert.Equal(0, reads);
        Assert.Equal(ThumbnailLook.Icon, thumbnail.Look);
    }
}
