//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's sockets (MeshSocketOverlay.cs, MeshSocketInstances): the mesh's own sockets
//  as a dot with three axis lines (the active one larger, in the active colour); a held prop's
//  sockets (the fixture's gun/muzzle, gun/grip and the nested gun/magazine/feed) as a small grey
//  dot in a dark ring, no axes, at the frame the prop composes; the highlighted prop socket in
//  the active colour, larger than the own dot, still without axes; hidden sockets draw nothing;
//  the axes keep their length on screen (AxisPixels at the view's pixel size where the socket is).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshSocketOverlayTests
{
    private const int Pixel = 2;
    private static readonly MeshSocketScale Axis = MeshSocketScale.Flat(0.001f);

    private static (MeshFile Mesh, Rig Rig, int[] Joints) Fixture()
    {
        var folder = MeshPropTests.NewFolder();
        var mesh = MeshFile.LoadResolved(MeshPropTests.WriteFixture(folder));
        var rig = RigImporter.BuildRig(mesh, []);
        var joints = mesh.Sockets.Select(s => s.Bone != null ? rig.FindJoint(s.Bone) : -1).ToArray();
        return (mesh, rig, joints);
    }

    private static bool AxesShown(MeshSocketInstances i, int socket)
    {
        for (var a = 0; a < 3; a++)
            if (i.Lines[socket * 3 + a].A.W < 0) return false;
        return true;
    }

    private static bool AxesHidden(MeshSocketInstances i, int socket)
    {
        for (var a = 0; a < 3; a++)
            if (i.Lines[socket * 3 + a].A.W >= 0) return false;
        return true;
    }

    [Fact]
    public void EachLookHasItsStyle()
    {
        Assert.Equal(MeshSocketLook.Own, MeshSocketInstances.LookOf(false, false));
        Assert.Equal(MeshSocketLook.OwnActive, MeshSocketInstances.LookOf(false, true));
        Assert.Equal(MeshSocketLook.Prop, MeshSocketInstances.LookOf(true, false));
        Assert.Equal(MeshSocketLook.PropActive, MeshSocketInstances.LookOf(true, true));

        Assert.True(MeshSocketInstances.HasAxes(MeshSocketLook.Own));
        Assert.True(MeshSocketInstances.HasAxes(MeshSocketLook.OwnActive));
        Assert.False(MeshSocketInstances.HasAxes(MeshSocketLook.Prop));
        Assert.False(MeshSocketInstances.HasAxes(MeshSocketLook.PropActive));

        // Own: yellow at the draw's size, no ring; active: larger, the active colour (Blender's
        // bone_pose_active, as the bones' active).
        Assert.Equal(Color.FromRgb(0x8CFFFF), MeshSocketInstances.ActiveColor);
        var own = MeshSocketInstances.StyleOf(MeshSocketLook.Own);
        Assert.Equal(MeshSocketInstances.DotColor, own.Dot);
        Assert.Equal(0f, own.DotPixels);
        Assert.Equal(0f, own.RingPixels);
        var ownActive = MeshSocketInstances.StyleOf(MeshSocketLook.OwnActive);
        Assert.Equal(MeshSocketInstances.ActiveColor, ownActive.Dot);
        Assert.True(ownActive.DotPixels > MeshSocketInstances.DotPixels);

        // Prop: a grey dot smaller than an own one, in a dark ring a little wider.
        var prop = MeshSocketInstances.StyleOf(MeshSocketLook.Prop);
        Assert.Equal(MeshSocketInstances.PropColor, prop.Dot);
        Assert.True(prop.Dot.R == prop.Dot.G && prop.Dot.G == prop.Dot.B && prop.Dot.R > 0.6f);
        Assert.True(prop.Ring.R < 0.15f && prop.Ring.G < 0.15f && prop.Ring.B < 0.15f);
        Assert.True(prop.DotPixels < MeshSocketInstances.DotPixels);
        Assert.True(prop.RingPixels > prop.DotPixels);

        // Prop active: the active colour, larger than a plain prop socket, still ringed.
        var propActive = MeshSocketInstances.StyleOf(MeshSocketLook.PropActive);
        Assert.Equal(MeshSocketInstances.ActiveColor, propActive.Dot);
        Assert.True(propActive.DotPixels > prop.DotPixels);
        Assert.True(propActive.RingPixels > propActive.DotPixels);
        Assert.Equal(prop.Ring, propActive.Ring);
    }

    [Fact]
    public void OwnSocketsHaveAxesAndPropSocketsAGreyDot()
    {
        var (mesh, rig, joints) = Fixture();
        var palm = mesh.Sockets.FindIndex(s => s.Name == "palm");
        var muzzle = mesh.Sockets.FindIndex(s => s.Name == "gun/muzzle");
        var feed = mesh.Sockets.FindIndex(s => s.Name == "gun/magazine/feed");
        Assert.True(palm >= 0 && muzzle >= 0 && feed >= 0);
        Assert.Null(mesh.Sockets[palm].Prop);
        Assert.Equal("gun", mesh.Sockets[muzzle].Prop);
        Assert.Equal("gun/magazine", mesh.Sockets[feed].Prop);

        var i = new MeshSocketInstances(mesh.Sockets.Count);
        i.Write(mesh.Sockets, rig, joints, rig.RestModel, Axis, -1, default, Pixel);

        for (var s = 0; s < mesh.Sockets.Count; s++)
        {
            if (mesh.Sockets[s].Prop == null)
            {
                // Own: its axes at the draw's width, its dot in the own pass only.
                Assert.True(AxesShown(i, s));
                Assert.Equal(0f, i.Lines[s * 3].A.W);
                Assert.Equal(LineInstance3D.Pack(MeshSocketInstances.AxisX), i.Lines[s * 3].ColorA);
                Assert.Equal(0f, i.Dots[s].Position.W);
                Assert.Equal(MeshSocketInstances.DotColor.ToVector4(), i.Dots[s].Color);
                Assert.True(i.PropDots[s].Position.W < 0);
                Assert.True(i.PropRings[s].Position.W < 0);
            }
            else
            {
                // A prop's: no axes, out of the own pass, a grey dot in a dark ring.
                Assert.True(AxesHidden(i, s));
                Assert.True(i.Dots[s].Position.W < 0);
                Assert.Equal(MeshSocketInstances.PropDotPixels * Pixel, i.PropDots[s].Position.W);
                Assert.Equal(MeshSocketInstances.PropColor.ToVector4(), i.PropDots[s].Color);
                Assert.Equal(MeshSocketInstances.PropRingPixels * Pixel, i.PropRings[s].Position.W);
                Assert.Equal(MeshSocketInstances.PropRingColor.ToVector4(), i.PropRings[s].Color);
            }
        }

        // The prop sockets sit where their prop's frame puts them (as F frames them).
        foreach (var s in new[] { palm, muzzle, feed })
        {
            var at = MeshFrameTarget.Socket(mesh, rig, default, mesh.Sockets[s].Name)!.Value;
            Assert.True(Vector3.Distance(at, i.Model[s].Translation) < 1e-5f);
            var dot = mesh.Sockets[s].Prop != null ? i.PropDots[s].Position : i.Dots[s].Position;
            Assert.True(Vector3.Distance(at, new Vector3(dot.X, dot.Y, dot.Z)) < 1e-5f);
        }
        Assert.True(Vector3.Distance(new Vector3(0.6f, 0.95f, 0), i.Model[feed].Translation) < 1e-4f);
    }

    [Fact]
    public void TheHighlightedPropSocketShowsWithoutAxes()
    {
        var (mesh, rig, joints) = Fixture();
        var palm = mesh.Sockets.FindIndex(s => s.Name == "palm");
        var feed = mesh.Sockets.FindIndex(s => s.Name == "gun/magazine/feed");
        var i = new MeshSocketInstances(mesh.Sockets.Count);

        // A prop socket highlighted: the active colour, larger, ringed, still no axes.
        i.Write(mesh.Sockets, rig, joints, rig.RestModel, Axis, feed, default, Pixel);
        Assert.True(AxesHidden(i, feed));
        Assert.True(i.Dots[feed].Position.W < 0);
        Assert.Equal(MeshSocketInstances.PropActiveDotPixels * Pixel, i.PropDots[feed].Position.W);
        Assert.Equal(MeshSocketInstances.ActiveColor.ToVector4(), i.PropDots[feed].Color);
        Assert.Equal(MeshSocketInstances.PropActiveRingPixels * Pixel, i.PropRings[feed].Position.W);
        // The own socket keeps its plain look.
        Assert.True(AxesShown(i, palm));
        Assert.Equal(MeshSocketInstances.DotColor.ToVector4(), i.Dots[palm].Color);

        // An own socket highlighted: its axes, its dot larger in the active colour.
        i.Write(mesh.Sockets, rig, joints, rig.RestModel, Axis, palm, default, Pixel);
        Assert.True(AxesShown(i, palm));
        Assert.Equal(MeshSocketInstances.ActiveDotPixels * Pixel, i.Dots[palm].Position.W);
        Assert.Equal(MeshSocketInstances.ActiveColor.ToVector4(), i.Dots[palm].Color);
        Assert.Equal(MeshSocketInstances.PropDotPixels * Pixel, i.PropDots[feed].Position.W);
        Assert.Equal(MeshSocketInstances.PropColor.ToVector4(), i.PropDots[feed].Color);
    }

    [Fact]
    public void HiddenSocketsDrawNothing()
    {
        var (mesh, rig, joints) = Fixture();
        var palm = mesh.Sockets.FindIndex(s => s.Name == "palm");
        var feed = mesh.Sockets.FindIndex(s => s.Name == "gun/magazine/feed");
        var hidden = new bool[mesh.Sockets.Count];
        hidden[palm] = hidden[feed] = true;
        var i = new MeshSocketInstances(mesh.Sockets.Count);
        i.Write(mesh.Sockets, rig, joints, rig.RestModel, Axis, feed, hidden, Pixel);
        foreach (var s in new[] { palm, feed })
        {
            Assert.True(AxesHidden(i, s));
            Assert.True(i.Dots[s].Position.W < 0);
            Assert.True(i.PropDots[s].Position.W < 0);
            Assert.True(i.PropRings[s].Position.W < 0);
        }
    }

    [Fact]
    public void TheAxesKeepTheirLengthOnScreen()
    {
        var (mesh, rig, joints) = Fixture();
        var palm = mesh.Sockets.FindIndex(s => s.Name == "palm");
        var i = new MeshSocketInstances(mesh.Sockets.Count);
        float Length() => Vector3.Distance(new Vector3(i.Lines[palm * 3].A.X, i.Lines[palm * 3].A.Y, i.Lines[palm * 3].A.Z),
            new Vector3(i.Lines[palm * 3].B.X, i.Lines[palm * 3].B.Y, i.Lines[palm * 3].B.Z));

        // Orthographic: AxisPixels of the view's pixels, at any depth.
        i.Write(mesh.Sockets, rig, joints, rig.RestModel, MeshSocketScale.Flat(0.002f), -1, default, Pixel);
        Assert.True(MathF.Abs(Length() - MeshSocketInstances.AxisPixels * Pixel * 0.002f) < 1e-5f);

        // Perspective: the pixel's size at the socket's depth, so twice as far, twice as long.
        var at = i.Model[palm].Translation;
        var near = new MeshSocketScale(at + new Vector3(0, 0, 1), -Vector3.UnitZ, true, 0.001f);
        var far = near with { Eye = at + new Vector3(0, 0, 2) };
        i.Write(mesh.Sockets, rig, joints, rig.RestModel, near, -1, default, Pixel);
        var nearLength = Length();
        Assert.True(MathF.Abs(nearLength - MeshSocketInstances.AxisPixels * Pixel * 0.001f) < 1e-5f);
        i.Write(mesh.Sockets, rig, joints, rig.RestModel, far, -1, default, Pixel);
        Assert.True(MathF.Abs(Length() - 2 * nearLength) < 1e-5f);
    }
}
