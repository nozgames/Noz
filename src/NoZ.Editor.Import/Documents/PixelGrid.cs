//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor;

// The grid of the project's pixels, which a document's position and a vector sprite's anchors keep to.
public static class PixelGrid
{
    public static float? PixelsPerUnitOverride { get; set; }
    public static float PixelsPerUnit => PixelsPerUnitOverride ?? Project.Config.PixelsPerUnit;

    public static Vector2 Snap(Vector2 position)
    {
        var ppu = PixelsPerUnit;
        return new Vector2(
            MathF.Round(position.X * ppu) / ppu,
            MathF.Round(position.Y * ppu) / ppu
        );
    }
}
