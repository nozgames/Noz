//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  SurfaceCover (src/NoZ.Engine/Physics3D/SurfaceCover.cs): which faces of a surface are hidden
//  under what is worn over it. A strip a metre tall behind a sheet that ends half way up: the
//  faces well behind the sheet are hidden, those past its edge and the one whose rays get out
//  past it show; the margin keeps the hidden faces next to the opening, measured along the
//  strip's edges; a sheet standing farther off than the rule's reach hides nothing.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class SurfaceCoverTests
{
    private const int Quads = 10;
    private const float StripHeight = 1f;       // the base's height: what the rule's reach is a share of
    private const float Off = 0.01f;            // the sheet in front of the strip

    // A strip of ten quads up Y from 0 to 1 (0.1 wide in Z), facing +X.
    private static (List<Vector3> Positions, List<int[]> Faces) Strip(bool front = true)
    {
        var positions = new List<Vector3>();
        for (var i = 0; i <= Quads; i++)
        {
            positions.Add(new Vector3(0, i * StripHeight / Quads, 0));
            positions.Add(new Vector3(0, i * StripHeight / Quads, 0.1f));
        }
        var faces = new List<int[]>();
        for (var i = 0; i < Quads; i++)
        {
            int a = i * 2, b = i * 2 + 1, c = i * 2 + 3, d = i * 2 + 2;
            faces.Add(front ? [d, c, b, a] : [a, b, c, d]);
        }
        return (positions, faces);
    }

    // A sheet at x over y0 .. y1, a metre past the strip on both sides in Z.
    private static (List<Vector3> Positions, List<int> Triangles) Sheet(float y0, float y1, float x = Off) =>
        ([new(x, y0, -1), new(x, y1, -1), new(x, y1, 1.1f), new(x, y0, 1.1f)], [0, 1, 2, 0, 2, 3]);

    private static bool[] Hidden(float margin, float y0 = -1f, float y1 = 0.5f, bool front = true, float off = Off)
    {
        var (positions, faces) = Strip(front);
        var (cover, triangles) = Sheet(y0, y1, off);
        return SurfaceCover.HiddenFaces(positions, faces, cover, triangles, margin);
    }

    [Fact]
    public void FacesWellUnderTheCoverAreHiddenAndThoseAtItsEdgeShow()
    {
        // The sheet ends at y = 0.5, 0.01 in front (within the rule's reach): a ray at the
        // cone's edge travels a few centimetres at most along the strip before it reaches the
        // sheet (0.017 at 60 degrees), so the quad 0.4 .. 0.5, whose corners are sampled 7 mm
        // from the edge, sees out past it and the quad 0.3 .. 0.4 does not. Margin 0 keeps no ring.
        Assert.True(Off < SurfaceCover.ReachShare * StripHeight);
        Assert.InRange(Off * MathF.Tan(SurfaceCover.ConeDegrees * MathF.PI / 180f), 0.0076f, 0.09f);
        var hidden = Hidden(0f);
        Assert.Equal([true, true, true, true, false, false, false, false, false, false], hidden);
    }

    [Fact]
    public void TheMarginKeepsHiddenFacesNearAnOpening()
    {
        // 0.15 along the strip's edges from the first face that shows (y = 0.4): the vertices at
        // 0.3 are 0.1 away, those at 0.2 are 0.2 away. A face with a corner in reach stays.
        Assert.Equal([true, true, false, false, false, false, false, false, false, false], Hidden(0.15f));
        // Less than one quad: only the face that touches the opening.
        Assert.Equal([true, true, true, false, false, false, false, false, false, false], Hidden(0.05f));
        // More than the strip: everything stays.
        Assert.All(Hidden(2f), face => Assert.False(face));
    }

    [Fact]
    public void ACoverOverEverythingHidesEverythingWhateverTheMargin()
    {
        // Nothing shows, so there is nothing to be near.
        Assert.All(Hidden(0f, -1f, 2f), Assert.True);
        Assert.All(Hidden(0.5f, -1f, 2f), Assert.True);
    }

    [Fact]
    public void ACoverFartherOffThanItsReachHidesNothing()
    {
        // Cover stops a ray only within ReachShare of the base's height above the face's plane:
        // a sheet over everything hides everything just inside that and nothing just past it
        // (cloth standing that far off the skin is not on it).
        var reach = SurfaceCover.ReachShare * StripHeight;
        Assert.All(Hidden(0f, -1f, 2f, off: reach * 0.9f), Assert.True);
        Assert.All(Hidden(0f, -1f, 2f, off: reach * 1.1f), face => Assert.False(face));
    }

    [Fact]
    public void AFaceTurnedAwayFromTheCoverShows()
    {
        // The strip facing the other way: the sheet is behind every face.
        Assert.All(Hidden(0f, -1f, 2f, front: false), face => Assert.False(face));
    }

    [Fact]
    public void TheCoverStopsRaysFromEitherSide()
    {
        // The sheet wound the other way hides the same faces.
        var (positions, faces) = Strip();
        var (cover, _) = Sheet(-1f, 0.5f);
        Assert.Equal(Hidden(0f), SurfaceCover.HiddenFaces(positions, faces, cover, [0, 2, 1, 0, 3, 2], 0f));
    }

    [Fact]
    public void NoCoverOrABadFaceHidesNothing()
    {
        var (positions, faces) = Strip();
        Assert.All(SurfaceCover.HiddenFaces(positions, faces, [], [], 0.1f), face => Assert.False(face));
        // Triangles without area are no cover.
        Assert.All(SurfaceCover.HiddenFaces(positions, faces, [new(0, 1, 0), new(1, 1, 0), new(2, 1, 0)], [0, 1, 2], 0.1f), face => Assert.False(face));
        // A face with an index out of range or with no area is never hidden; the others still are.
        faces[0] = [0, 1, 99, 2];
        faces[1] = [2, 2, 2];
        var (cover, triangles) = Sheet(-1f, 2f);
        var hidden = SurfaceCover.HiddenFaces(positions, faces, cover, triangles, 0f);
        Assert.False(hidden[0]);
        Assert.False(hidden[1]);
        Assert.All(hidden.Skip(2), Assert.True);
    }

    [Fact]
    public void OnlyTheFacesAskedAboutAreAnswered()
    {
        // A mask: the faces left out come back as showing, the others as without it.
        var (positions, faces) = Strip();
        var (cover, triangles) = Sheet(-1f, 0.5f);
        var only = new bool[Quads];
        only[1] = only[2] = only[6] = true;
        Assert.Equal([false, true, true, false, false, false, false, false, false, false],
            SurfaceCover.HiddenFaces(positions, faces, cover, triangles, 0f, only));
    }

    [Fact]
    public void TheDefaultMarginIsAShareOfTheHeight()
    {
        Assert.Equal(SurfaceCover.MarginShare * 2f, SurfaceCover.DefaultMargin([new(0, -0.5f, 0), new(3, 1.5f, 9), new(0, 0, 0)]), 6);
        Assert.Equal(0f, SurfaceCover.DefaultMargin([]));
    }
}
