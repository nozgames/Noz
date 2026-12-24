//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The hash of the code that makes a level (LevelImportCode): the build took it of the files as they
//  are now, the ones that bake a level's navigation and build its asset are among them, and a change
//  to one gives another number. What an import does with it: ImportStampTests.
//

using System.Security.Cryptography;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelImportCodeTests
{
    private static string[] Lines => LevelImportCode.Sources.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    [Theory]
    [InlineData("src/NoZ.Engine/Navigation", "*.cs")]
    [InlineData("src/NoZ.Engine/Physics3D", "*.cs")]
    [InlineData("src/NoZ.Graphics3D/Levels", "Level*.cs")]
    [InlineData("src/NoZ.Graphics3D/Meshes", "Mesh*.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D/Bake", "*.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D/Level", "LevelAssembly.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D/Level", "LevelBuilder.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D/Level", "LevelFile*.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D/Level", "ScenePieceLibrary*.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D/Mesh", "MeshFile*.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D/Level", "LevelEntityRecord.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D.Anim/Level", "Level*.cs")]
    [InlineData("src/NoZ.Editor.Graphics3D.Kernel/Bake", "*.cs")]
    public void ItHoldsEveryFileThatMakesALevelAsItIsNow(string folder, string files)
    {
        var found = Directory.GetFiles(Path.Combine(EngineFolder.Path, folder), files);
        Assert.NotEmpty(found);
        foreach (var file in found)
            Assert.Contains($"{Path.GetFileName(file)} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}", Lines);
    }

    [Fact]
    public void AChangedFileGivesAnotherNumberAndTheirOrderDoesNot()
    {
        Assert.Equal(LevelImportCode.Hash, LevelImportCode.Of(string.Join('\n', Lines.Reverse())));
        var bake = Lines.Single(l => l.StartsWith("NavBake.Drops.cs ", StringComparison.Ordinal));
        Assert.NotEqual(LevelImportCode.Hash, LevelImportCode.Of(LevelImportCode.Sources.Replace(bake, "NavBake.Drops.cs " + new string('0', 64))));
    }
}
