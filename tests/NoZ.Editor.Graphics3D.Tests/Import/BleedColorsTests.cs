//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  BleedColors runs rows in parallel. It must still give the same pixels every time,
//  or the exported sprite atlas changes on every import.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class BleedColorsTests
{
    private const int Size = 300;

    private static PixelData<Color32> MakeImage()
    {
        var image = new PixelData<Color32>(Size, Size);
        var rng = new Random(1234);
        for (var i = 0; i < 40; i++)
        {
            var x = rng.Next(Size);
            var y = rng.Next(Size);
            image[x, y] = new Color32((byte)rng.Next(1, 256), (byte)rng.Next(256), (byte)rng.Next(256), 255);
        }
        return image;
    }

    private static Color32[] Reference(int iterations)
    {
        using var image = MakeImage();
        var cur = new Color32[Size * Size];
        for (var i = 0; i < cur.Length; i++) cur[i] = image[i];

        for (var iter = 0; iter < iterations; iter++)
        {
            var next = (Color32[])cur.Clone();
            var changed = false;
            for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var p = cur[y * Size + x];
                if (p.A != 0 || (p.R | p.G | p.B) != 0) continue;
                int r = 0, g = 0, b = 0, n = 0;
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= Size || ny >= Size) continue;
                    var q = cur[ny * Size + nx];
                    if (q.A == 0 && (q.R | q.G | q.B) == 0) continue;
                    r += q.R; g += q.G; b += q.B; n++;
                }
                if (n == 0) continue;
                next[y * Size + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 0);
                changed = true;
            }
            cur = next;
            if (!changed) break;
        }
        return cur;
    }

    [Fact]
    public void ParallelBleedMatchesSequentialReferenceEveryRun()
    {
        var expected = Reference(8);
        for (var run = 0; run < 16; run++)
        {
            using var image = MakeImage();
            image.BleedColors(new RectInt(0, 0, Size, Size));
            var mismatch = -1;
            for (var i = 0; i < expected.Length && mismatch < 0; i++)
                if (!expected[i].Equals(image[i])) mismatch = i;
            Assert.True(mismatch < 0, $"run {run}: pixel {mismatch % Size},{mismatch / Size} differs");
        }
    }
}
