//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Fits the sun's fixed shadow map to a scene (Shadows3D.SetStaticScene): pure maths, no graphics.
//
//  The sun never moves while a level plays, so one orthographic view of the level from the sun
//  holds every shadow in it at one size of texel, whatever the camera does. What decides how
//  sharp that is, is how much the map has to cover:
//
//      the focus   the part seen up close (a room, given by the game as a box); gets most texels
//      the scene   everywhere a shadow can fall, backdrop included (ShadowedArea), and everywhere
//                  something that moves can be (the reach: it brings its shadow along)
//
//  A level's own bounds are no use for the second: a 400 m ground plane around a 40 m room would
//  spend nearly every texel on floor nothing ever shades. ShadowedArea keeps only the places
//  where the sun's ray crosses two surfaces.
//
//  A backdrop far larger than the room leaves the scene's texels good for the backdrop only. Whoever
//  stands outside the focus would see them up close, so past MaxSpread the focus is all of the
//  reach (Fit): larger texels in the room, small ones everywhere a player gets to.
//
//  The view is turned about the sun's direction (BestAngle): the map's axes need not be the
//  world's, and a turned square around a room can be a fifth smaller. But not to just any angle.
//  A straight edge crosses the texels in steps, and what the filter leaves of them shows as teeth
//  along its shadow (largest on walls, where a steep sun draws a texel out). How much is left
//  depends on the edge's slope in the map, and not simply: at 1 in 1 or 1 in 2 nearly nothing, at
//  1 in 4, or a little off 1 in 2, a third of a texel (EdgeWobble). Most edges in a level run
//  along the world's axes, so the angle is picked for those three as well as for the size.
//
//  Tiles of the map, side by side in one atlas of 1.5 N x N texels (Tiles):
//      0   the focus, N x N
//      1   the focus again, N/2 x N/2: for pixels far enough away to cover several of 0's texels
//      2   the whole scene, N/2 x N/2 (at least twice the focus, so it is always the coarsest)
//

using System.Numerics;

namespace NoZ;

// Which of a tile's Side x Side cells the live map holds anything in: a bit a cell, row by row
// from the tile's first texel. Mirrors two uint4 of env_shadow_live (lighting3d.hlsli).
public unsafe struct ShadowLiveMask
{
    public const int Side = 16;
    public fixed uint Words[Side * Side / 32];

    // The cells a rectangle touches, in tile units (0..1 across the tile, y down).
    public void Mark(float minX, float minY, float maxX, float maxY)
    {
        if (maxX < 0f || maxY < 0f || minX > 1f || minY > 1f)
            return;
        var x0 = Cell(minX);
        var x1 = Cell(maxX);
        var y1 = Cell(maxY);
        for (var y = Cell(minY); y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var i = y * Side + x;
                Words[i >> 5] |= 1u << (i & 31);
            }
    }

    public readonly bool Has(int x, int y) => (Words[(y * Side + x) >> 5] >> ((y * Side + x) & 31) & 1u) != 0;

    private static int Cell(float t) => Math.Clamp((int)MathF.Floor(t * Side), 0, Side - 1);
}

public static unsafe class ShadowSceneFit
{
    public const int TileCount = 3;
    public const int GridSize = 128;                    // ShadowedArea's cells a side
    public const int GridCells = GridSize * GridSize;
    public const float MaxSpread = 3f;                  // the scene's tile to the focus's: wider, and the focus takes in the reach
    private const float MinSeparation = 0.1f;           // m along the sun's ray: closer surfaces shade nothing worth a texel
    private const int AngleSteps = 180;                 // over a quarter turn (a square repeats after that)
    private const float WobbleCost = 0.5f;              // a texel of wobble (over the three axes) counts as a map half as large again
    private const float WallFilter = 2.2f;              // texels, the filter's half width on a wall (lighting3d, shadow_cascade)
    private const float MaxStretch = 4f;                // a surface the sun grazes more than this hardly shows a shadow

    public static int AtlasWidth(int resolution) => resolution + resolution / 2;
    public static int TileResolution(int tile, int resolution) => tile == 0 ? resolution : resolution / 2;
    public static (int X, int Y) TileOrigin(int tile, int resolution) => tile switch
    {
        0 => (0, 0),
        1 => (resolution, 0),
        _ => (resolution, resolution / 2),
    };

    // The sun's view (ShadowCascades.LightView) turned about the light's direction.
    public static Matrix4x4 LightView(in Vector3 sunDirection, float angle) =>
        ShadowCascades.LightView(sunDirection) * Matrix4x4.CreateRotationZ(angle);

    // The turn (0 .. 90 degrees, radians) that makes the square around the points small and keeps
    // the shadows of edges along the world's axes straight.
    public static float BestAngle(in Vector3 sunDirection, ReadOnlySpan<Vector3> points)
    {
        var view = ShadowCascades.LightView(sunDirection);
        var best = 0f;
        var bestCost = float.MaxValue;
        for (var i = 0; i < AngleSteps; i++)
        {
            var angle = i * (MathF.PI * 0.5f / AngleSteps);
            var (sin, cos) = MathF.SinCos(angle);
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (ref readonly var point in points)
            {
                var p = Vector3.Transform(point, view);
                var q = new Vector2(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
                min = Vector2.Min(min, q);
                max = Vector2.Max(max, q);
            }
            var cost = MathF.Max(max.X - min.X, max.Y - min.Y) * (1f + WobbleCost * AxisWobble(view, angle));
            if (cost < bestCost - 1e-3f)
            {
                bestCost = cost;
                best = angle;
            }
        }
        return best;
    }

    // The wobble of the shadows of edges along the world's three axes, summed (a room has them all),
    // in texels as it shows on a surface, in the sun's view (ShadowCascades.LightView) turned by angle.
    public static float AxisWobble(in Matrix4x4 lightView, float angle)
    {
        Span<Vector2> axes = stackalloc Vector2[3];
        axes[0] = new Vector2(lightView.M11, lightView.M12);
        axes[1] = new Vector2(lightView.M21, lightView.M22);
        axes[2] = new Vector2(lightView.M31, lightView.M32);
        var sum = 0f;
        for (var i = 0; i < 3; i++)
        {
            var length = axes[i].Length();
            if (length < 0.1f) continue;        // along the sun's ray: a point in the map
            // It falls on the floor and on walls, each spanned by this axis and another one: how far
            // along that one its shadow moves, for one texel across.
            var across = 1f;
            for (var j = 0; j < 3; j++)
                if (j != i)
                    across = MathF.Min(across, MathF.Abs(axes[i].X * axes[j].Y - axes[i].Y * axes[j].X) / length);
            var stretch = MathF.Min(MaxStretch, 1f / MathF.Max(across, 1e-3f));
            sum += stretch * EdgeWobble(MathF.Atan2(axes[i].Y, axes[i].X) + angle, WallFilter);
        }
        return sum;
    }

    // How far (texels, peak to peak, about) the filtered shadow of a straight edge at angle to the
    // map's rows strays from straight. The map holds the edge sampled at texel centers, which adds
    // copies of it shifted by every whole frequency (a, b): where one comes close to the edge's own
    // direction it stays as a wave along it, 1 / (a, b) strong, as far as the filter (a tent of
    // half width filter) lets its frequency through. One longer than some 16 texels looks straight.
    public static float EdgeWobble(float angle, float filter)
    {
        var (sin, cos) = MathF.SinCos(angle);
        var sum = 0f;
        for (var a = 0; a <= 5; a++)
            for (var b = -5; b <= 5; b++)
            {
                if (a == 0 && b != 1) continue;
                var across = MathF.Abs(-a * sin + b * cos);
                if (across < 0.3f) continue;
                if (Divides(a, b)) continue;      // a harmonic of one already counted
                var along = a * cos + b * sin;
                var pass = Sinc(filter * along * cos) * Sinc(filter * along * sin);
                sum += 2f / (MathF.PI * across) * pass * pass * MathF.Min(1f, MathF.Abs(along) * 16f);
            }
        return sum;
    }

    private static bool Divides(int a, int b)
    {
        for (var k = 2; k <= a; k++)
            if (a % k == 0 && b % k == 0) return true;
        return false;
    }

    private static float Sinc(float x) => MathF.Abs(x) < 1e-4f ? 1f : MathF.Sin(MathF.PI * x) / (MathF.PI * x);

    public static void Corners(in Vector3 min, in Vector3 max, Span<Vector3> corners)
    {
        for (var i = 0; i < 8; i++)
            corners[i] = new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
    }

    // How far from a point the farthest corner of a box is.
    public static float Farthest(in Vector3 from, in Vector3 min, in Vector3 max) =>
        Vector3.Max(Vector3.Abs(from - min), Vector3.Abs(from - max)).Length();

    // Where in the light's view a shadow can fall: the rectangle around the cells in which two
    // surfaces lie apart along the sun's ray. False when there is none (a bare floor). nearest,
    // farthest: GridCells floats each, the caller's. Coarse first, then again over what it found.
    public static bool ShadowedArea(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, in Matrix4x4 lightView,
        float* nearest, float* farthest, out Vector2 min, out Vector2 max)
    {
        min = new Vector2(float.MaxValue);
        max = new Vector2(float.MinValue);
        foreach (var index in indices)
        {
            var p = Vector3.Transform(vertices[(int)index].Position, lightView);
            min = Vector2.Min(min, new Vector2(p.X, p.Y));
            max = Vector2.Max(max, new Vector2(p.X, p.Y));
        }
        if (indices.Length < 3 || max.X - min.X < 1e-3f || max.Y - min.Y < 1e-3f)
            return false;
        return Pass(vertices, indices, lightView, nearest, farthest, ref min, ref max) &&
               Pass(vertices, indices, lightView, nearest, farthest, ref min, ref max);
    }

    private static bool Pass(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, in Matrix4x4 lightView,
        float* nearest, float* farthest, ref Vector2 min, ref Vector2 max)
    {
        new Span<float>(nearest, GridCells).Fill(float.MinValue);
        new Span<float>(farthest, GridCells).Fill(float.MaxValue);
        var cell = (max - min) / GridSize;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = Vector3.Transform(vertices[(int)indices[i]].Position, lightView);
            var b = Vector3.Transform(vertices[(int)indices[i + 1]].Position, lightView);
            var c = Vector3.Transform(vertices[(int)indices[i + 2]].Position, lightView);
            var low = Vector3.Min(a, Vector3.Min(b, c));
            var high = Vector3.Max(a, Vector3.Max(b, c));
            var x0 = Math.Max((int)MathF.Floor((low.X - min.X) / cell.X), 0);
            var y0 = Math.Max((int)MathF.Floor((low.Y - min.Y) / cell.Y), 0);
            var x1 = Math.Min((int)MathF.Floor((high.X - min.X) / cell.X), GridSize - 1);
            var y1 = Math.Min((int)MathF.Floor((high.Y - min.Y) / cell.Y), GridSize - 1);
            if (x0 > x1 || y0 > y1)
                continue;

            // Depth as a plane: the same at a cell's middle for every triangle of one flat floor,
            // however it is cut up. Edge on to the sun there is no such plane: both its ends then.
            var ab = b - a;
            var ac = c - a;
            var area = ab.X * ac.Y - ab.Y * ac.X;
            var edgeOn = MathF.Abs(area) < 1e-5f;
            var dzdx = edgeOn ? 0f : (ab.Z * ac.Y - ab.Y * ac.Z) / area;
            var dzdy = edgeOn ? 0f : (ab.X * ac.Z - ab.Z * ac.X) / area;
            var several = x1 > x0 + 1 || y1 > y0 + 1;
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var mid = new Vector2(min.X + (x + 0.5f) * cell.X, min.Y + (y + 0.5f) * cell.Y);
                    if (several && !Overlaps(a, b, c, area, mid, cell * 0.5f))
                        continue;
                    var k = y * GridSize + x;
                    var z0 = edgeOn ? low.Z : a.Z + (mid.X - a.X) * dzdx + (mid.Y - a.Y) * dzdy;
                    var z1 = edgeOn ? high.Z : z0;
                    nearest[k] = MathF.Max(nearest[k], z1);
                    farthest[k] = MathF.Min(farthest[k], z0);
                }
        }

        int left = GridSize, bottom = GridSize, right = -1, top = -1;
        for (var y = 0; y < GridSize; y++)
            for (var x = 0; x < GridSize; x++)
            {
                var k = y * GridSize + x;
                if (nearest[k] == float.MinValue || nearest[k] - farthest[k] < MinSeparation)
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                bottom = Math.Min(bottom, y);
                top = Math.Max(top, y);
            }
        if (right < 0)
            return false;
        max = new Vector2(min.X + (right + 1) * cell.X, min.Y + (top + 1) * cell.Y);
        min = new Vector2(min.X + left * cell.X, min.Y + bottom * cell.Y);
        return true;
    }

    // A triangle against a cell's box (its bounding boxes already overlap): no edge has the whole
    // box on its outer side.
    private static bool Overlaps(in Vector3 a, in Vector3 b, in Vector3 c, float area, Vector2 mid, Vector2 half)
    {
        var sign = area >= 0f ? 1f : -1f;
        return Edge(a, b) && Edge(b, c) && Edge(c, a);

        bool Edge(in Vector3 p, in Vector3 q)
        {
            var nx = -(q.Y - p.Y) * sign;
            var ny = (q.X - p.X) * sign;
            return (mid.X - p.X) * nx + (mid.Y - p.Y) * ny + MathF.Abs(nx) * half.X + MathF.Abs(ny) * half.Y >= 0f;
        }
    }

    // The whole fit: the sun's view and the tiles in it for a level's casting triangles. box: the
    // focus (hasFocus), or the level's bounds, and the focus is then what is shaded; grown to take
    // in the reach where MaxSpread asks for it. False: nothing is shaded. grid: 2 GridCells.
    public static bool Fit(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, in Vector3 sunDirection, in Vector3 sceneMin, in Vector3 sceneMax,
        in Vector3 reachMin, in Vector3 reachMax, bool hasFocus, ref Vector3 boxMin, ref Vector3 boxMax, int resolution, float* grid, Span<ShadowCascade> tiles,
        out Matrix4x4 lightView, out float angle)
    {
        Span<Vector3> corners = stackalloc Vector3[8];
        while (true)
        {
            Corners(boxMin, boxMax, corners);
            angle = BestAngle(sunDirection, corners);
            lightView = LightView(sunDirection, angle);
            var found = ShadowedArea(vertices, indices, lightView, grid, grid + GridCells, out var areaMin, out var areaMax);
            Across(boxMin, boxMax, lightView, out var focusMin, out var focusMax);
            if (!found) (areaMin, areaMax) = (focusMin, focusMax);
            else if (!hasFocus) (focusMin, focusMax) = (areaMin, areaMax);
            Across(reachMin, reachMax, lightView, out var reachLow, out var reachHigh);
            areaMin = Vector2.Min(areaMin, reachLow);
            areaMax = Vector2.Max(areaMax, reachHigh);
            Tiles(lightView, focusMin, focusMax, areaMin, areaMax, sceneMin, sceneMax, resolution, tiles);

            var (low, high) = hasFocus ? (Vector3.Min(boxMin, reachMin), Vector3.Max(boxMax, reachMax)) : (reachMin, reachMax);
            if (tiles[2].Radius <= MaxSpread * tiles[0].Radius || (low, high) == (boxMin, boxMax))
                return found;
            (boxMin, boxMax, hasFocus) = (low, high, true);
        }
    }

    // The rectangle around a world box in the light's view.
    private static void Across(in Vector3 boxMin, in Vector3 boxMax, in Matrix4x4 lightView, out Vector2 min, out Vector2 max)
    {
        Span<Vector3> corners = stackalloc Vector3[8];
        Corners(boxMin, boxMax, corners);
        min = new Vector2(float.MaxValue);
        max = new Vector2(float.MinValue);
        foreach (ref readonly var corner in corners)
        {
            var p = Vector3.Transform(corner, lightView);
            min = Vector2.Min(min, new Vector2(p.X, p.Y));
            max = Vector2.Max(max, new Vector2(p.X, p.Y));
        }
    }

    // The map's tiles for a light view: focus and area as rectangles in it, sceneMin/Max the
    // world box of all that casts or receives (the depth range). tiles: TileCount of them.
    public static void Tiles(in Matrix4x4 lightView, Vector2 focusMin, Vector2 focusMax, Vector2 areaMin, Vector2 areaMax,
        in Vector3 sceneMin, in Vector3 sceneMax, int resolution, Span<ShadowCascade> tiles)
    {
        areaMin = Vector2.Min(areaMin, focusMin);
        areaMax = Vector2.Max(areaMax, focusMax);

        Span<Vector3> corners = stackalloc Vector3[8];
        Corners(sceneMin, sceneMax, corners);
        var far = float.MaxValue;
        var near = float.MinValue;
        foreach (ref readonly var corner in corners)
        {
            var z = Vector3.Transform(corner, lightView).Z;
            far = MathF.Min(far, z);
            near = MathF.Max(near, z);
        }
        far -= 1f;
        near += 10f;        // things above the level (a jump, a tall enemy)

        Matrix4x4.Invert(lightView, out var toWorld);
        var focusHalf = HalfSize(focusMin, focusMax);
        for (var i = 0; i < TileCount; i++)
        {
            var whole = i == 2;
            var center = whole ? (areaMin + areaMax) * 0.5f : (focusMin + focusMax) * 0.5f;
            var half = focusHalf;
            if (whole)
            {
                // Twice the focus at least; then about the focus's middle when that holds it all.
                half = MathF.Max(HalfSize(areaMin, areaMax), 2f * focusHalf);
                var focusCenter = (focusMin + focusMax) * 0.5f;
                if (Vector2.Max(Vector2.Abs(areaMin - focusCenter), Vector2.Abs(areaMax - focusCenter)) is var reach && MathF.Max(reach.X, reach.Y) <= half)
                    center = focusCenter;
            }
            tiles[i] = new ShadowCascade
            {
                ViewProjection = lightView * Matrix4x4.CreateOrthographicOffCenter(center.X - half, center.X + half, center.Y - half, center.Y + half, -near, -far),
                Center = Vector3.Transform(new Vector3(center, (near + far) * 0.5f), toWorld),
                Radius = half,
                TexelSize = 2f * half / TileResolution(i, resolution),
                DepthRange = near - far,
            };
        }
    }

    private static float HalfSize(Vector2 min, Vector2 max) => MathF.Max(MathF.Max(max.X - min.X, max.Y - min.Y) * 0.5f, 1f);
}
