//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// The shared thumbnail storage (ThumbnailAtlas): the render targets stay bounded however many
// thumbnails there are, and a recycled cell never shows another asset's image.
public class ThumbnailAtlasTests
{
    // A thousand thumbnails scrolled past a grid that shows forty at a time, then scrolled back:
    // each thumbnail drawn holds a cell, renders into it once (the cell then holds its id), and
    // must find its own image there whenever it draws.
    [Fact]
    public void ThousandThumbnails_StayOnBoundedPages_AndNeverShowAnotherImage()
    {
        const int thumbnails = 1000;
        const int visible = 40;
        var atlas = new ThumbnailAtlas();
        var cells = new ThumbnailCell[thumbnails];
        var content = new int[atlas.Capacity];       // what each cell's pixels show: a thumbnail id
        Array.Fill(content, -1);
        var renders = 0;
        var frame = 0;
        var maxPages = 0;

        void Show(int first)
        {
            for (var f = 0; f < 20; f++, frame++)       // a few frames on each screenful
            {
                for (var id = first; id < first + visible; id++)
                {
                    // MeshThumbnail.Update: a cell handed on is no longer this one's.
                    if (cells[id].IsValid && !atlas.IsCurrent(cells[id]))
                        cells[id] = default;
                    atlas.Touch(cells[id], frame);
                    if (!cells[id].IsValid)
                    {
                        cells[id] = atlas.Claim(frame);
                        Assert.True(cells[id].IsValid, $"thumbnail {id}: no cell with {visible} on screen");
                        content[cells[id].Index] = id;     // rendered into its cell
                        renders++;
                    }
                }
                // Drawing: every thumbnail with a current cell shows its own image.
                for (var id = 0; id < thumbnails; id++)
                    if (atlas.IsCurrent(cells[id]))
                        Assert.Equal(id, content[cells[id].Index]);
                maxPages = Math.Max(maxPages, atlas.PageCount);
            }
        }

        for (var first = 0; first + visible <= thumbnails; first += visible / 2)
            Show(first);
        for (var first = thumbnails - visible; first >= 0; first -= visible / 2)
            Show(first);

        Assert.True(maxPages <= ThumbnailAtlas.DefaultMaxPages);
        Assert.Equal(ThumbnailAtlas.DefaultMaxPages, atlas.MaxPages);
        // The render targets the thumbnails hold: the pages and the one scratch target, against
        // one each before (1000 here; the D3D12 driver has 128 render texture slots).
        Assert.True(atlas.PageCount + 1 <= 9, $"{atlas.PageCount + 1} render textures");
        Assert.True(atlas.Evictions > 0);
        Assert.True(renders > thumbnails);            // scrolled back: evicted ones rendered again
        Assert.True(atlas.CellsInUse <= atlas.Capacity);
    }

    [Fact]
    public void RecycledCell_IsNoLongerTheFormerOwners()
    {
        var atlas = new ThumbnailAtlas(capacity: 2, keepFrames: 10);
        var a = atlas.Claim(0);
        var b = atlas.Claim(0);
        atlas.Touch(b, 50);

        var c = atlas.Claim(100);                     // a was drawn last at frame 0: its cell goes

        Assert.True(c.IsValid);
        Assert.Equal(a.Index, c.Index);
        Assert.NotEqual(a.Generation, c.Generation);
        Assert.False(atlas.IsCurrent(a));
        Assert.True(atlas.IsCurrent(b));
        Assert.True(atlas.IsCurrent(c));
        Assert.Equal(1, atlas.Evictions);
    }

    [Fact]
    public void CellsOnScreen_AreNeverTaken()
    {
        var atlas = new ThumbnailAtlas(capacity: 3, keepFrames: 10);
        var held = new[] { atlas.Claim(0), atlas.Claim(0), atlas.Claim(0) };
        foreach (var cell in held)
            atlas.Touch(cell, 95);

        Assert.False(atlas.Claim(100).IsValid);       // all drawn within the last 10 frames: wait
        Assert.All(held, cell => Assert.True(atlas.IsCurrent(cell)));
        Assert.True(atlas.Claim(106).IsValid);        // no longer: the oldest goes
    }

    [Fact]
    public void FreedCell_IsReusedBeforeANewPage()
    {
        var atlas = new ThumbnailAtlas();
        var cells = Enumerable.Range(0, ThumbnailAtlas.CellsPerPage).Select(_ => atlas.Claim(0)).ToArray();
        Assert.Equal(1, atlas.PageCount);

        atlas.Free(cells[10]);
        var again = atlas.Claim(1);

        Assert.Equal(10, again.Index);
        Assert.False(atlas.IsCurrent(cells[10]));
        Assert.Equal(1, atlas.PageCount);
        Assert.Equal(2, atlas.Claim(1).Page + 1);     // the page is full: the next cell opens page 2
        Assert.Equal(2, atlas.PageCount);
    }

    // ThumbnailStorage.Limit starts over with a new atlas: a cell of the old one never passes for
    // one of the new (the first cells of both have the same index).
    [Fact]
    public void CellOfAnEarlierAtlas_IsNotCurrentInTheNext()
    {
        var first = new ThumbnailAtlas();
        var old = first.Claim(0);
        var next = new ThumbnailAtlas();
        var fresh = next.Claim(0);

        Assert.Equal(old.Index, fresh.Index);
        Assert.False(next.IsCurrent(old));
        Assert.True(next.IsCurrent(fresh));
    }

    [Fact]
    public void CellUv_StaysInsideItsCell()
    {
        var cell = new ThumbnailCell(ThumbnailAtlas.CellsPerRow + 1, 1);    // second row, second column
        var pixels = cell.Pixels;
        Assert.Equal(new RectInt(ThumbnailAtlas.CellSize, ThumbnailAtlas.CellSize, ThumbnailAtlas.CellSize, ThumbnailAtlas.CellSize), pixels);

        const float page = ThumbnailAtlas.PageSize;
        var uv = cell.Uv;
        Assert.True(uv.Left * page > pixels.X && uv.Right * page < pixels.X + pixels.Width);
        Assert.True(uv.Top * page > pixels.Y && uv.Bottom * page < pixels.Y + pixels.Height);
        Assert.Equal(0, new ThumbnailCell(ThumbnailAtlas.CellsPerPage, 1).Pixels.X);
        Assert.Equal(1, new ThumbnailCell(ThumbnailAtlas.CellsPerPage, 1).Page);
    }

    // D3D12 device-lost recovery makes every render texture again empty (Graphics.DeviceGeneration
    // moves on): no cell is current any more, so every thumbnail claims a cell and renders again.
    [Fact]
    public void ReplacedDevice_EveryCellRendersAgain()
    {
        var atlas = new ThumbnailAtlas(capacity: 4, keepFrames: 10);
        var cells = new[] { atlas.Claim(0), atlas.Claim(0), atlas.Claim(0) };
        foreach (var cell in cells)
            atlas.Touch(cell, 100);                   // all on screen

        Assert.False(atlas.SyncDevice(0));            // same device: nothing changes
        Assert.All(cells, cell => Assert.True(atlas.IsCurrent(cell)));

        Assert.True(atlas.SyncDevice(1));             // replaced
        Assert.All(cells, cell => Assert.False(atlas.IsCurrent(cell)));
        Assert.Equal(0, atlas.CellsInUse);
        Assert.Equal(0, atlas.PageCount);
        Assert.Equal(1, atlas.DeviceResets);

        // Drawn again, each gets a cell at once (on screen or not, the old ones are free) and
        // none passes for its old one.
        var again = cells.Select(_ => atlas.Claim(101)).ToArray();
        Assert.All(again, cell => Assert.True(cell.IsValid));
        Assert.All(cells, cell => Assert.False(atlas.IsCurrent(cell)));
        Assert.Equal(3, atlas.CellsInUse);
        Assert.False(atlas.SyncDevice(1));
        Assert.All(again, cell => Assert.True(atlas.IsCurrent(cell)));
    }

    [Fact]
    public void AtlasMadeAfterAReplacement_KeepsItsCells()
    {
        var atlas = new ThumbnailAtlas(deviceGeneration: 2);
        var cell = atlas.Claim(0);
        Assert.False(atlas.SyncDevice(2));
        Assert.True(atlas.IsCurrent(cell));
    }
}
