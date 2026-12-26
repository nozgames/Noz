//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What code tells of what it draws (Shapes3D.Effect, Aid, Owner): a picture without effects leaves out the
//  first and keeps the second, a painted owner is in one colour, and a frame allocates nothing for it.
//

using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection("Shapes3D's marks")]
public sealed unsafe class Shapes3DMarksTests : IDisposable
{
    private const int Room = 4096;
    private readonly nint _vertices = (nint)NativeMemory.AllocZeroed(Room, (nuint)sizeof(MeshVertex3D));
    private readonly nint _indices = (nint)NativeMemory.AllocZeroed(Room, sizeof(uint));

    private static FieldInfo Field(string name) => typeof(Shapes3D).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!;

    // Shapes3D between Begin and End, without a graphics driver: no shader, so a flush submits nothing.
    public Shapes3DMarksTests()
    {
        Field("_vertices").SetValue(null, Pointer.Box((void*)_vertices, typeof(MeshVertex3D*)));
        Field("_indices").SetValue(null, Pointer.Box((void*)_indices, typeof(uint*)));
        Field("_maxVertices").SetValue(null, Room);
        Field("_maxIndices").SetValue(null, Room);
        Field("_vertexCount").SetValue(null, 0);
        Field("_indexCount").SetValue(null, 0);
        Field("_active").SetValue(null, true);
    }

    public void Dispose()
    {
        (VfxWorld3D.Undrawn, Shapes3D.Painted) = (false, Shapes3D.Nobody);
        Field("_active").SetValue(null, false);
        foreach (var name in new[] { "_vertexCount", "_indexCount", "_batchFirstIndex", "_maxVertices", "_maxIndices" }) Field(name).SetValue(null, 0);
        Field("_vertices").SetValue(null, Pointer.Box(null, typeof(MeshVertex3D*)));
        Field("_indices").SetValue(null, Pointer.Box(null, typeof(uint*)));
        NativeMemory.Free((void*)_vertices);
        NativeMemory.Free((void*)_indices);
    }

    private static int Count => (int)Field("_vertexCount").GetValue(null)!;

    private static int Added(Action draw)
    {
        var before = Count;
        draw();
        return Count - before;
    }

    // What is added inside Keep leaves the frame's shapes as they were, and takes one blend mode only.
    [Fact]
    public void KeptShapes_AreNotTheFrames()
    {
        Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        Shapes3D.SoftStrip(Strip, Vector3.UnitZ);       // the last before Keep, and what is kept is no strip
        var before = Count;
        using var kept = new KeptShapes3D();
        using (Shapes3D.Keep(kept))
        {
            Assert.False((bool)Field("_strips").GetValue(null)!);
            Assert.Throws<InvalidOperationException>(() => Shapes3D.Keep(new KeptShapes3D()));
            Assert.Throws<InvalidOperationException>(() => Shapes3D.SetBlendMode(BlendMode.Additive));
            Assert.Throws<InvalidOperationException>(() => Shapes3D.SoftStrip(Strip, Vector3.UnitZ));
        }
        Assert.Equal(before, Count);
        Assert.True(kept.IsEmpty);
    }

    private static readonly Shapes3D.StripPoint[] Strip = [new(Vector3.Zero, 1f, Color.White), new(Vector3.UnitX, 1f, Color.White)];

    private static void EveryShape()
    {
        Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.One, Vector3.UnitY, Color.White);
        Shapes3D.Box(Matrix4x4.Identity, Color.White);
        Shapes3D.Line(Vector3.Zero, Vector3.UnitX, Color.White);
        Shapes3D.Ring(Vector3.Zero, Vector3.UnitY, 0f, 1f, Color.White, segments: 8);
        Shapes3D.SoftStrip(Strip, Vector3.UnitZ);
    }

    [Fact]
    public void APictureWithoutEffectsLeavesOutWhatIsMarkedAsOne()
    {
        var all = Added(EveryShape);
        Assert.Equal(4 + 4 + 24 + 24 + 32 + 14, all);
        void Marked()
        {
            using (Shapes3D.Effect()) EveryShape();
        }
        Assert.Equal(all, Added(Marked));
        VfxWorld3D.Undrawn = true;
        Assert.Equal(0, Added(Marked));
        Assert.Equal(all, Added(EveryShape));       // after it, and what nobody marked
    }

    // A mark that helps to see is no effect, though it is drawn amid one.
    [Fact]
    public void AnAidStaysInThePicture()
    {
        VfxWorld3D.Undrawn = true;
        Assert.Equal(8, Added(() =>
        {
            using (Shapes3D.Effect())
            {
                Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
                using (Shapes3D.Aid())
                {
                    Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
                    using (Shapes3D.Effect()) Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
                }
                using (Shapes3D.Owner(3)) Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);     // his, and an effect still
            }
            Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        }));
    }

    [Fact]
    public void OnlyTheOwnerAskedForIsPainted()
    {
        Vector4 ColorOf(int owner)
        {
            var at = Count;
            using (Shapes3D.Owner(owner)) Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
            return ((MeshVertex3D*)_vertices)[at].Color0;
        }
        var white = new Vector4(1f);
        Assert.Equal((white, white), (ColorOf(3), ColorOf(Shapes3D.Nobody)));
        Shapes3D.Painted = 3;
        Assert.Equal((new Vector4(1f, 0f, 1f, 1f), white), (ColorOf(3), ColorOf(4)));
        var after = Count;
        Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        Assert.Equal(white, ((MeshVertex3D*)_vertices)[after].Color0);
    }

    [Fact]
    public void MarksAllocateNothing()
    {
        static void Frame()
        {
            for (var i = 0; i < 100; i++)
                using (Shapes3D.Owner(i))
                using (Shapes3D.Effect())
                using (Shapes3D.Aid())
                    Shapes3D.Quad(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Color.White);
        }
        Frame();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Frame();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
