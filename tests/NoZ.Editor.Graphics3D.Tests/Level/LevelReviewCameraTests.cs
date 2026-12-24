//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level's qa_* markers as views (LevelReviewCamera): what a game photographs and `level shots
//  marker` measures through.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelReviewCameraTests
{
    private static List<LevelReviewCamera> Read(string nodes, List<string> problems)
    {
        var assembly = LevelAssembly.Assemble(LevelFile.Parse($"version 1\n{nodes}\n", "test.level"), _ => null, _ => null);
        return LevelReviewCamera.Of(assembly.Markers, 1.5f, problems);
    }

    [Fact]
    public void ReviewMarkersAreReadAsTheyStand()
    {
        var problems = new List<string>();
        var eyes = Read("""
            marker qa_b { position 1 2 3; yaw 90; props fov=54 pitch=-2 }
            marker qa_a { position 4 0 5 }
            marker place { position 0 0 0 }
            marker qa_steep { position 0 0 0; props pitch=90 }
            marker qa_wide { position 0 0 0; props fov=131 }
            """, problems);
        Assert.Equal(["qa_a", "qa_b"], eyes.Select(e => e.Name));
        Assert.Equal(new LevelReviewCamera("qa_a", new(4, 1.5f, 5), 0, 0, 62), eyes[0]);
        Assert.Equal((new Vector3(1, 3.5f, 3), -2f, 54f), (eyes[1].Eye, eyes[1].Pitch, eyes[1].FieldOfView));
        Assert.Equal(90f, eyes[1].Yaw, 3);
        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, p => p.Contains("qa_steep"));
    }

    private static LevelReviewCamera? Picture(string nodes, List<string> problems) =>
        LevelReviewCamera.Picture(LevelAssembly.Assemble(LevelFile.Parse($"version 1\n{nodes}\n", "test.level"), _ => null, _ => null).Markers, problems);

    // Its position is the eye, no height added, and it is no review view.
    [Fact]
    public void ThePictureCameraStandsWhereItsMarkerDoes()
    {
        const string nodes = "marker camera_portal { position 1 2 3; yaw 90; props fov=54 pitch=-2 }\nmarker qa_a { position 4 0 5 }";
        var problems = new List<string>();
        var camera = Picture(nodes, problems)!.Value;
        Assert.Equal((new Vector3(1, 2, 3), -2f, 54f), (camera.Eye, camera.Pitch, camera.FieldOfView));
        Assert.Equal(90f, camera.Yaw, 3);
        Assert.Equal(["qa_a"], Read(nodes, problems).Select(e => e.Name));
        Assert.Empty(problems);

        Assert.Null(Picture("marker qa_a { position 4 0 5 }", problems));
        Assert.Empty(problems);
        Assert.Null(Picture("marker camera_portal { position 1 2 3; props fov=200 }", problems));
        Assert.Contains("camera_portal", Assert.Single(problems));
    }

    // Yaw 0 looks along -Z and turns left, a positive pitch looks up.
    [Theory]
    [InlineData(0, 0, 0, 0, -1)]
    [InlineData(0, 90, -1, 0, 0)]
    [InlineData(30, 180, 0, 0.5f, 0.8660254f)]
    public void ForwardFollowsYawAndPitch(float pitch, float yaw, float x, float y, float z) =>
        Assert.True(Vector3.Distance(new(x, y, z), new LevelReviewCamera("", default, pitch, yaw, 62).Forward) < 1e-5f);

    [Theory]
    [InlineData(4, 1, -9)]
    [InlineData(-3, 7, 2)]
    [InlineData(0.5f, -2, 12)]
    public void ACloseUpHasThePointInTheMiddle(float x, float y, float z)
    {
        var from = new LevelReviewCamera("qa_a", new(1, 1.5f, 2), 5, 40, 70);
        var point = new Vector3(x, y, z);
        var close = from.CloseUp(point, 1.6f, 0.2f);
        Assert.Equal((from.Name, from.Eye), (close.Name, close.Eye));
        Assert.True(Vector3.Distance(Vector3.Normalize(point - from.Eye), close.Forward) < 1e-5f);
        // 1.6 m across is a third of the picture's width.
        var width = 2 * Vector3.Distance(point, from.Eye) * MathF.Tan(close.FieldOfView * MathF.PI / 360) * 16 / 9;
        Assert.Equal(1.6f * 3, width, 2);
    }

    [Fact]
    public void ACloseUpIsNeverNarrowerOrWiderThanIsUseful()
    {
        var from = new LevelReviewCamera("", default, 0, 0, 120);
        Assert.Equal(LevelReviewCamera.MinFieldOfView, from.CloseUp(new(0, 0, -50), 0.15f, 0.15f).FieldOfView);
        Assert.Equal(LevelReviewCamera.DefaultFieldOfView, from.CloseUp(new(0, 0, -1), 5, 5).FieldOfView);
    }

    [Fact]
    public void AProjectNamesItsMarkersItself()
    {
        try
        {
            (LevelReviewCamera.Prefix, LevelReviewCamera.PictureName) = ("look_", "cover");
            const string nodes = "marker cover { position 1 2 3 }\nmarker look_a { position 4 0 5 }\nmarker qa_a { position 4 0 5 }\nmarker camera_portal { position 4 0 5 }";
            var problems = new List<string>();
            Assert.Equal(["look_a"], Read(nodes, problems).Select(e => e.Name));
            Assert.Equal(new Vector3(1, 2, 3), Picture(nodes, problems)!.Value.Eye);
            Assert.Empty(problems);
        }
        finally
        {
            (LevelReviewCamera.Prefix, LevelReviewCamera.PictureName) = (LevelReviewCamera.DefaultPrefix, LevelReviewCamera.DefaultPictureName);
        }
    }
}
