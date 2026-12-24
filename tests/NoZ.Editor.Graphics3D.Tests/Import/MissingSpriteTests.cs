//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A sprite missing from its atlas (its file not imported, or not in the atlas: Sprite.Load
//  logs it once and leaves it without frames) draws nothing: the editor's UI asked for a new
//  icon its stale assets lacked and crashed in Graphics.DrawFlat. Every sprite draw that reads
//  a frame returns before it when the sprite has none.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MissingSpriteTests
{
    private static Sprite Frameless()
    {
        var sprite = new Sprite { Atlas = new Atlas() };
        Assert.Empty(sprite.Frames);
        return sprite;
    }

    [Fact]
    public void ASpriteWithoutFramesDrawsNothing()
    {
        var sprite = Frameless();
        Graphics.DrawFlat(sprite);
        Graphics.DrawFlat(sprite, frame: 3);
        Graphics.Draw(sprite, order: 0);
        Graphics.Draw(sprite, bone: -1, frame: 0);
        Graphics.DrawRaw(sprite);
        Graphics.DrawSliced(sprite, new Rect(0, 0, 10, 10));
        Assert.Equal(Rect.Zero, sprite.UV);
    }
}
