//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  LineInstance3D's packing (Lines3D.cs, the line3d shader's instance stream): its ends, width
//  and a colour at each end in 40 bytes, each colour RGBA8 unorm; one colour fills both ends.
//

using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Lines3DTests
{
    [Fact]
    public void InstanceIsFortyBytesWithEachEndsColourAfterTheEnds()
    {
        Assert.Equal(40, Marshal.SizeOf<LineInstance3D>());
        Assert.Equal(32, (int)Marshal.OffsetOf<LineInstance3D>(nameof(LineInstance3D.ColorA)));
        Assert.Equal(36, (int)Marshal.OffsetOf<LineInstance3D>(nameof(LineInstance3D.ColorB)));

        var format = LineInstance3D.GetFormatDescriptor();
        Assert.Equal(40, format.Stride);
        Assert.Equal(4, format.Attributes.Length);
        Assert.Equal((5, VertexAttribType.Float, 0), (format.Attributes[0].Location, format.Attributes[0].Type, format.Attributes[0].Offset));
        Assert.Equal((6, VertexAttribType.Float, 16), (format.Attributes[1].Location, format.Attributes[1].Type, format.Attributes[1].Offset));
        Assert.Equal((7, VertexAttribType.UByte, 32, 4, true),
            (format.Attributes[2].Location, format.Attributes[2].Type, format.Attributes[2].Offset, format.Attributes[2].Components, format.Attributes[2].Normalized));
        Assert.Equal((8, VertexAttribType.UByte, 36, 4, true),
            (format.Attributes[3].Location, format.Attributes[3].Type, format.Attributes[3].Offset, format.Attributes[3].Components, format.Attributes[3].Normalized));
    }

    [Fact]
    public void OneColourFillsBothEnds()
    {
        var line = new LineInstance3D(new Vector3(1, 2, 3), new Vector3(4, 5, 6), Color.FromRgb(0xFF9900), 2.5f);
        Assert.Equal(new Vector4(1, 2, 3, 2.5f), line.A);
        Assert.Equal(new Vector4(4, 5, 6, 0f), line.B);
        Assert.Equal(new Color32(0xFF, 0x99, 0x00, 0xFF), line.ColorA);
        Assert.Equal(line.ColorA, line.ColorB);
    }

    [Fact]
    public void EachEndKeepsItsOwnColour()
    {
        var line = new LineInstance3D(Vector3.Zero, Vector3.UnitX, Color.FromRgb(0xFF9900), Color.FromRgb(0x000000));
        Assert.Equal(new Color32(0xFF, 0x99, 0x00, 0xFF), line.ColorA);
        Assert.Equal(new Color32(0, 0, 0, 0xFF), line.ColorB);
        Assert.Equal(0f, line.A.W);
    }

    [Fact]
    public void PackRoundsAndClamps()
    {
        // 0xA3 / 255 * 255 lands a hair under 163: rounded, not truncated.
        Assert.Equal(new Color32(0xFF, 0xA3, 0, 56), LineInstance3D.Pack(new Color(1f, 0xA3 / 255f, 0f, 0.22f)));
        Assert.Equal(new Color32(255, 0, 128, 0), LineInstance3D.Pack(new Color(2f, -1f, 0.5f, 0f)));
    }

    [Fact]
    public void HiddenKeepsItsNegativeWidth()
    {
        var line = new LineInstance3D(Vector3.Zero, Vector3.One, default, LineInstance3D.HiddenWidth);
        Assert.True(line.A.W < 0f);
        Assert.Equal(default, line.ColorA);
    }
}
