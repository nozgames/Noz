//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One agent alone has half of the PC, several get along.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class CoresTests
{
    [Theory]
    [InlineData(24, 24f, 12)]       // nobody else works
    [InlineData(24, 18f, 9)]
    [InlineData(24, 3f, 6)]         // everybody does
    [InlineData(64, 64f, 32)]
    [InlineData(8, 8f, 4)]
    [InlineData(8, 0f, 4)]
    [InlineData(2, 2f, 2)]
    public void Loops_take_half_of_what_is_free(int all, float free, int cores) => Assert.Equal(cores, Cores.Of(all, free));
}
