//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The sun's fixed shadow map fitted to a scene (ShadowSceneFit), and the mask that says where
//  the live one is worth reading.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public unsafe class ShadowSceneFitTests
{
    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(0.77f, -0.54f, -0.34f));
    private static readonly Vector3 RoomMin = new(-20, 0, -14);
    private static readonly Vector3 RoomMax = new(20, 9, 14);

    private static Vector3[] Corners(Vector3 min, Vector3 max)
    {
        var corners = new Vector3[8];
        ShadowSceneFit.Corners(min, max, corners);
        return corners;
    }

    private static (Vector2 Min, Vector2 Max) Across(Vector3[] points, Matrix4x4 view)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var point in points)
        {
            var p = Vector3.Transform(point, view);
            min = Vector2.Min(min, new Vector2(p.X, p.Y));
            max = Vector2.Max(max, new Vector2(p.X, p.Y));
        }
        return (min, max);
    }

    private static void AddQuad(List<MeshVertex3D> vertices, List<uint> indices, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var first = (uint)vertices.Count;
        foreach (var p in new[] { a, b, c, d })
            vertices.Add(new MeshVertex3D(p, Vector3.UnitY, default, default, Vector4.One));
        indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
    }

    private static bool ShadowedArea(List<MeshVertex3D> vertices, List<uint> indices, Matrix4x4 view, out Vector2 min, out Vector2 max)
    {
        var grid = new float[2 * ShadowSceneFit.GridCells];
        fixed (float* p = grid)
            return ShadowSceneFit.ShadowedArea(vertices.ToArray(), indices.ToArray(), view, p, p + ShadowSceneFit.GridCells, out min, out max);
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(2048)]
    [InlineData(3072)]
    [InlineData(4096)]
    public void TheTilesFillTheAtlasWithoutOverlapping(int resolution)
    {
        var area = 0L;
        for (var i = 0; i < ShadowSceneFit.TileCount; i++)
        {
            var (x, y) = ShadowSceneFit.TileOrigin(i, resolution);
            var size = ShadowSceneFit.TileResolution(i, resolution);
            Assert.True(x >= 0 && y >= 0 && x + size <= ShadowSceneFit.AtlasWidth(resolution) && y + size <= resolution);
            area += (long)size * size;
            for (var j = 0; j < i; j++)
            {
                var (u, v) = ShadowSceneFit.TileOrigin(j, resolution);
                var other = ShadowSceneFit.TileResolution(j, resolution);
                Assert.True(x >= u + other || u >= x + size || y >= v + other || v >= y + size, $"tiles {i} and {j} overlap");
            }
        }
        Assert.Equal((long)ShadowSceneFit.AtlasWidth(resolution) * resolution, area);
    }

    // Every point of the room is in tiles 0 and 1, every point a shadow can fall on in tile 2, and
    // all that casts is between the near and the far plane.
    [Fact]
    public void TheTilesHoldWhatTheyAreFor()
    {
        var room = Corners(RoomMin, RoomMax);
        var view = ShadowSceneFit.LightView(Sun, ShadowSceneFit.BestAngle(Sun, room));
        var (focusMin, focusMax) = Across(room, view);
        var sceneMin = new Vector3(-200, -5, -180);
        var sceneMax = new Vector3(210, 40, 190);
        var areaMin = focusMin - new Vector2(30, 5);
        var areaMax = focusMax + new Vector2(12, 60);
        Span<ShadowCascade> tiles = stackalloc ShadowCascade[ShadowSceneFit.TileCount];
        ShadowSceneFit.Tiles(view, focusMin, focusMax, areaMin, areaMax, sceneMin, sceneMax, 2048, tiles);

        for (var i = 0; i < 2; i++)
            foreach (var corner in room)
            {
                var p = Vector3.Transform(corner, tiles[i].ViewProjection);
                Assert.InRange(p.X, -1.0001f, 1.0001f);
                Assert.InRange(p.Y, -1.0001f, 1.0001f);
            }
        Matrix4x4.Invert(view, out var toWorld);
        foreach (var at in new[] { areaMin, areaMax, new Vector2(areaMin.X, areaMax.Y), new Vector2(areaMax.X, areaMin.Y) })
        {
            var p = Vector3.Transform(Vector3.Transform(new Vector3(at, 0), toWorld), tiles[2].ViewProjection);
            Assert.InRange(p.X, -1.0001f, 1.0001f);
            Assert.InRange(p.Y, -1.0001f, 1.0001f);
        }
        for (var i = 0; i < ShadowSceneFit.TileCount; i++)
            foreach (var corner in Corners(sceneMin, sceneMax))
                Assert.InRange(Vector3.Transform(corner, tiles[i].ViewProjection).Z, 0f, 1f);

        Assert.Equal(tiles[0].TexelSize * 2f, tiles[1].TexelSize, 5);
        Assert.True(tiles[2].TexelSize >= tiles[1].TexelSize, "the whole scene is the coarsest");
        Assert.Equal(2f * tiles[0].Radius / 2048f, tiles[0].TexelSize, 6);
    }

    // A floor with a wall round the middle of it, and perhaps hills far out; the tiles for them.
    private static ShadowCascade[] FitYard(float ground, bool hills, bool hasFocus, Vector3 reachMin, Vector3 reachMax)
    {
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        AddQuad(vertices, indices, new(-ground, 0, ground), new(ground, 0, ground), new(ground, 0, -ground), new(-ground, 0, -ground));
        foreach (var z in new[] { RoomMin.Z, RoomMax.Z })
            AddQuad(vertices, indices, new(RoomMin.X, 0, z), new(RoomMax.X, 0, z), new(RoomMax.X, 6, z), new(RoomMin.X, 6, z));
        if (hills)
            foreach (var x in new[] { -0.8f * ground, 0.8f * ground })
                AddQuad(vertices, indices, new(x, 0, -0.8f * ground), new(x, 0, 0.8f * ground), new(x, 30, 0.8f * ground), new(x, 30, -0.8f * ground));
        var tiles = new ShadowCascade[ShadowSceneFit.TileCount];
        var grid = new float[2 * ShadowSceneFit.GridCells];
        Vector3 sceneMin = new(-ground, 0, -ground), sceneMax = new(ground, 40, ground);
        var (min, max) = hasFocus ? (RoomMin, RoomMax) : (sceneMin, sceneMax);
        fixed (float* p = grid)
            Assert.True(ShadowSceneFit.Fit(vertices.ToArray(), indices.ToArray(), Sun, sceneMin, sceneMax, reachMin, reachMax, hasFocus, ref min, ref max, 4096, p, tiles, out _, out _));
        return tiles;
    }

    private static bool Holds(in ShadowCascade tile, Vector3 p) =>
        Vector3.Transform(p, tile.ViewProjection) is var q && MathF.Max(MathF.Abs(q.X), MathF.Abs(q.Y)) <= 1.0001f;

    // A corridor outside the room, where players start: with the scene's tile about as fine as the
    // room's the room keeps its own; with hills 250 m away it doesn't do, and the fine one has both.
    [Fact]
    public void PlacesOutsideTheRoomAreFineToo()
    {
        Vector3 reachMin = new(-20, 0, -14), reachMax = new(20, 9, 32);
        var start = new Vector3(8, 0, 31);
        var near = FitYard(60f, hills: false, hasFocus: true, reachMin, reachMax);
        Assert.False(Holds(near[0], start));
        Assert.True(Holds(near[2], start) && near[2].Radius <= ShadowSceneFit.MaxSpread * near[0].Radius);

        var far = FitYard(300f, hills: true, hasFocus: true, reachMin, reachMax);
        Assert.True(far[2].TexelSize > 0.15f, $"{far[2].TexelSize} m");
        Assert.True(Holds(far[0], start) && Holds(far[0], RoomMin));
        Assert.True(far[0].TexelSize < 2f * near[0].TexelSize && far[0].TexelSize < Shadows3D.MaxStaticTexel);
    }

    // With no room: a player far out on a floor nothing stands on still has a shadow.
    [Fact]
    public void AnOpenFloorIsInTheMap()
    {
        Vector3 reachMin = new(-90, 0, -90), reachMax = new(90, 6, 90);
        var tiles = FitYard(100f, hills: false, hasFocus: false, reachMin, reachMax);
        foreach (var corner in Corners(reachMin, reachMax)) Assert.True(Holds(tiles[2], corner), $"{corner}");
    }

    // Whatever the sun, what a camera can see of the level is within Farthest of it: a floor 80 m
    // long under a sun 8 degrees up has a tile only a few metres wide that way, and its casters count.
    [Fact]
    public void ALowSunsLongFloorIsWithinReach()
    {
        Vector3 min = new(-40, 0, -6), max = new(40, 4, 6);
        var camera = new Vector3(-39, 1.6f, 0);
        var reach = ShadowSceneFit.Farthest(camera, min, max);
        foreach (var corner in Corners(min, max)) Assert.InRange(Vector3.Distance(camera, corner), 0f, reach + 1e-3f);

        var sun = Vector3.Normalize(new Vector3(MathF.Cos(8f * MathF.PI / 180f), -MathF.Sin(8f * MathF.PI / 180f), 0f));
        var view = ShadowSceneFit.LightView(sun, 0f);
        var (low, high) = Across(Corners(min, max), view);
        Span<ShadowCascade> tiles = stackalloc ShadowCascade[ShadowSceneFit.TileCount];
        ShadowSceneFit.Tiles(view, low, high, low, high, min, max, 2048, tiles);
        Assert.True(4f * tiles[2].Radius < reach, $"tile {tiles[2].Radius} m, reach {reach} m");
    }

    // A point nearer the sun has the smaller depth (the standard 0..1 of env_shadow_matrix).
    [Fact]
    public void NearerTheSunIsSmaller()
    {
        var room = Corners(RoomMin, RoomMax);
        var view = ShadowSceneFit.LightView(Sun, 0.4f);
        var (min, max) = Across(room, view);
        Span<ShadowCascade> tiles = stackalloc ShadowCascade[ShadowSceneFit.TileCount];
        ShadowSceneFit.Tiles(view, min, max, min, max, RoomMin, RoomMax, 2048, tiles);
        var floor = Vector3.Transform(new Vector3(1, 0, 2), tiles[0].ViewProjection);
        var above = Vector3.Transform(new Vector3(1, 0, 2) - Sun * 3f, tiles[0].ViewProjection);
        Assert.Equal(floor.X, above.X, 3);
        Assert.Equal(floor.Y, above.Y, 3);
        Assert.Equal(3f / tiles[0].DepthRange, floor.Z - above.Z, 4);
    }

    // The steps a straight edge leaves, in texels: next to none along the texels and at 1 in 2, plain at 1 in 4
    // and 20 degrees.
    [Fact]
    public void AnEdgesWobbleFollowsItsSlope()
    {
        static float At(float degrees) => ShadowSceneFit.EdgeWobble(degrees * MathF.PI / 180f, 2.2f);
        Assert.True(At(0f) < 0.05f, $"0: {At(0f)}");
        Assert.True(At(26.565f) < 0.5f * At(20f), $"1 in 2: {At(26.565f)}, 20 degrees: {At(20f)}");
        Assert.True(At(26.565f) < 0.5f * At(14.036f), $"1 in 2: {At(26.565f)}, 1 in 4: {At(14.036f)}");
        Assert.Equal(At(30f), At(120f), 3);     // a quarter turn is the same grid
    }

    // The map turned as chosen is not much larger than the tightest one, and no worse for straight
    // edges than it was unturned.
    [Theory]
    [InlineData(0.77f, -0.54f, -0.34f)]
    [InlineData(0.3f, -0.9f, 0.2f)]
    [InlineData(-0.6f, -0.35f, 0.7f)]
    [InlineData(0f, -1f, 0.001f)]
    public void TheAngleIsSmallAndStraight(float x, float y, float z)
    {
        var sun = Vector3.Normalize(new Vector3(x, y, z));
        var room = Corners(RoomMin, RoomMax);
        float Side(float angle)
        {
            var (min, max) = Across(room, ShadowSceneFit.LightView(sun, angle));
            return MathF.Max(max.X - min.X, max.Y - min.Y);
        }
        var best = ShadowSceneFit.BestAngle(sun, room);
        Assert.InRange(best, 0f, MathF.PI * 0.5f);
        var tightest = Enumerable.Range(0, 90).Min(d => Side(d * MathF.PI / 180f));
        Assert.True(Side(best) < 1.5f * tightest, $"{Side(best)} m, tightest {tightest} m");
        var flat = ShadowCascades.LightView(sun);
        Assert.True(Side(best) * (1f + 0.5f * ShadowSceneFit.AxisWobble(flat, best)) <= Side(0f) * (1f + 0.5f * ShadowSceneFit.AxisWobble(flat, 0f)) + 1e-2f);
    }

    // A huge floor around a small wall: only where the wall stands and its shadow falls.
    [Fact]
    public void OpenGroundTakesNoTexels()
    {
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        AddQuad(vertices, indices, new(-300, 0, -300), new(-300, 0, 300), new(300, 0, 300), new(300, 0, -300));
        var view = ShadowSceneFit.LightView(Sun, 0f);
        Assert.False(ShadowedArea(vertices, indices, view, out _, out _), "a bare floor");

        AddQuad(vertices, indices, new(0, 0, -5), new(0, 4, -5), new(0, 4, 5), new(0, 0, 5));
        Assert.True(ShadowedArea(vertices, indices, view, out var min, out var max));
        // Along a sun ray the wall and its shadow are the same place in the map.
        var (wallMin, wallMax) = Across([new(0, 0, -5), new(0, 4, -5), new(0, 4, 5), new(0, 0, 5)], view);
        Assert.True(min.X <= wallMin.X + 0.2f && min.Y <= wallMin.Y + 0.2f && max.X >= wallMax.X - 0.2f && max.Y >= wallMax.Y - 0.2f, $"{min}..{max} holds {wallMin}..{wallMax}");
        Assert.True(max.X - min.X < 30f && max.Y - min.Y < 30f, $"{max - min} m for a 10 m wall");
    }

    [Fact]
    public void TheLiveMaskHoldsTheCellsARectangleTouches()
    {
        var mask = new ShadowLiveMask();
        mask.Mark(0.26f, 0.01f, 0.33f, 0.07f);      // cells 4..5 of rows 0..1
        for (var y = 0; y < ShadowLiveMask.Side; y++)
            for (var x = 0; x < ShadowLiveMask.Side; x++)
                Assert.Equal(x is 4 or 5 && y is 0 or 1, mask.Has(x, y));
        mask.Mark(1.2f, 0f, 1.4f, 1f);              // outside the tile
        mask.Mark(-0.5f, -0.5f, -0.1f, 2f);
        Assert.False(mask.Has(15, 3));
        Assert.False(mask.Has(0, 3));
        mask.Mark(-1e6f, -1e6f, 1e6f, 1e6f);        // somewhere unknown: everywhere
        Assert.True(mask.Has(0, 0) && mask.Has(15, 15) && mask.Has(0, 15) && mask.Has(7, 9));
    }

    // The shaders find a cell's bit as C# sets it, and both take as many cells.
    [Fact]
    public void TheMaskIsTwoUint4()
    {
        Assert.Equal(32, sizeof(ShadowLiveMask));
        Assert.Equal(16, ShadowLiveMask.Side);      // `* 15.999`, `* 16u` in lighting3d.hlsli and .metali
    }
}
