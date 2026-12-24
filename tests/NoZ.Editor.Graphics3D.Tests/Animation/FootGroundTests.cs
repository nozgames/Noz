//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the feet stand on (FootGround.cs): the drawn floor and not the drawn wall, the collision a
//  game calls solid and no other, the higher of the two, and nothing where there is nothing.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class FootGroundTests : IDisposable
{
    private const uint Solid = 4, Water = 8;

    // A drawn floor at 0.2 from (0,0) to (1,1), and a wall over it at x = 0.5.
    private static Level3D Drawn()
    {
        Vector3[] at =
        [
            new(0f, 0.2f, 0f), new(0f, 0.2f, 1f), new(1f, 0.2f, 1f), new(1f, 0.2f, 0f),
            new(0.5f, 0.2f, 0f), new(0.5f, 2f, 0f), new(0.5f, 2f, 1f),
        ];
        var vertices = Array.ConvertAll(at, p => new MeshVertex3D(p, Vector3.UnitY, default, default, Vector4.One));
        using var stream = new MemoryStream();
        Level3D.Write(stream, vertices, [0u, 1u, 2u, 0u, 2u, 3u, 4u, 5u, 6u], [], [], Vector3.Zero, new Vector3(1f, 2f, 1f));
        stream.Position = 0;
        return Level3D.Read(stream, "floor");
    }

    public FootGroundTests()
    {
        CollisionWorld.Init(16);
        CollisionWorld.AddBox(new Vector3(0f, -1f, 0f), new Vector3(2f, 0.1f, 1f), 1, Solid);
        CollisionWorld.AddBox(new Vector3(0f, 0f, 0f), new Vector3(2f, 0.5f, 1f), 2, Water);
    }

    public void Dispose()
    {
        FootGround.Mode = FootGroundMode.Visible;
        FootGround.Clear();
        CollisionWorld.Shutdown();
    }

    private static float? Height(FootGroundMode mode, float x)
    {
        FootGround.Mode = mode;
        return FootGround.Probe(x, 0.3f, 1f, -1f, out var height, out var normal) && normal.Y > 0.99f ? height : null;
    }

    [Fact]
    public void EachSourceGivesItsOwnGroundAndBothTheHigher()
    {
        FootGround.Build(Drawn(), Solid);
        Assert.Equal(2, FootGround.VisibleTriangles);       // the wall is no ground
        Assert.Equal(0.2f, Height(FootGroundMode.Visible, 0.3f)!.Value, 3);
        Assert.Equal(0.1f, Height(FootGroundMode.Collision, 0.3f)!.Value, 2);     // not the water's top
        Assert.Equal(0.2f, Height(FootGroundMode.Both, 0.3f)!.Value, 3);
        Assert.Null(Height(FootGroundMode.Visible, 1.5f));  // past the drawn floor
        Assert.Equal(0.1f, Height(FootGroundMode.Both, 1.5f)!.Value, 2);
        Assert.Null(Height(FootGroundMode.Both, 5f));
    }

    [Fact]
    public void WhatIsSolidIsTheGames()
    {
        FootGround.Build(null, Solid | Water);
        Assert.Equal(0, FootGround.VisibleTriangles);
        Assert.Equal(0.5f, Height(FootGroundMode.Collision, 0.3f)!.Value, 2);
    }
}
