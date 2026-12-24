//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  3D line segments of a constant width in pixels (the line3d shader, in
//  assets/graphics3d/shader): a LineMesh3D holds a set of segments on the GPU, one LineInstance3D a segment
//  (its ends, a colour at each end and its width; 40 bytes) in a resident instance buffer drawn
//  on the shared corner quad (Overlay3D.Quad), built once and drawn every frame with no CPU work;
//  the vertex stage cuts a segment at the near plane, projects its ends and widens it on screen.
//  For wireframes and edit overlays: a segment's colour or width (a selected edge) is one
//  instance to rewrite (Update), before the mesh's first draw of the frame.
//
//  Colour: one colour fills the segment; two (ColorA at A, ColorB at B) blend linearly along it,
//  as Blender's edit-mesh edges in vertex select mode fade from a selected vertex's orange to an
//  unselected one's black. Each end's colour is RGBA8 (unorm), rounded and clamped from Color.
//
//      var lines = LineMesh3D.Create("wire", segments);           // when the segments change
//      lines.Update(index, [instance]);                            // a segment's colour or width
//      Graphics.SetShader(line3d); Graphics.SetBlendMode(BlendMode.Alpha);
//      lines.Draw(viewProjection, view.WithSize(widthPixels));    // every frame (OverlayView3D)
//      lines.Dispose();                                           // after its last frame drew
//
//  Depth (Overlay3D.cs): tested against the scene without writing, the lines pulled toward the
//  eye by the view's depth offset so an edge on a surface draws over it and one behind it is
//  hidden; or see-through (OverlayView3D.SeeThrough: a Wireframe shows its back edges).
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public readonly record struct LineSegment3D(Vector3 A, Vector3 B, Color Color);

[StructLayout(LayoutKind.Sequential)]
public struct LineInstance3D : IVertex
{
    public Vector4 A;           // xyz: one end; w: width in pixels (0: the draw's; negative: hidden, not drawn or picked)
    public Vector4 B;           // xyz: the other end
    public Color32 ColorA;      // A's colour
    public Color32 ColorB;      // B's colour (the same as A's: one colour)

    // A segment's width that hides it (neither drawn nor picked, its place kept).
    public const float HiddenWidth = -1f;

    public LineInstance3D(Vector3 a, Vector3 b, Color color, float widthPixels = 0f)
        : this(a, b, color, color, widthPixels) { }

    // A colour at each end, blended along the segment.
    public LineInstance3D(Vector3 a, Vector3 b, Color colorA, Color colorB, float widthPixels = 0f)
    {
        A = new Vector4(a, widthPixels);
        B = new Vector4(b, 0f);
        ColorA = Pack(colorA);
        ColorB = Pack(colorB);
    }

    // RGBA8 of a colour, each channel clamped to 0..1 and rounded.
    public static Color32 Pack(Color color) => new(Channel(color.R), Channel(color.G), Channel(color.B), Channel(color.A));

    private static byte Channel(float value) => (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);

    public LineInstance3D(in LineSegment3D segment) : this(segment.A, segment.B, segment.Color) { }

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<LineInstance3D>(),
        Attributes =
        [
            new VertexAttribute(5, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<LineInstance3D>(nameof(A))),
            new VertexAttribute(6, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<LineInstance3D>(nameof(B))),
            new VertexAttribute(7, 4, VertexAttribType.UByte, (int)Marshal.OffsetOf<LineInstance3D>(nameof(ColorA)), normalized: true),
            new VertexAttribute(8, 4, VertexAttribType.UByte, (int)Marshal.OffsetOf<LineInstance3D>(nameof(ColorB)), normalized: true),
        ]
    };
}

public sealed class LineMesh3D : IDisposable
{
    public const string ShaderName = "line3d";

    private PersistentInstanceBuffer<LineInstance3D>? _instances;

    public int SegmentCount { get; }

    private LineMesh3D(PersistentInstanceBuffer<LineInstance3D> instances, int segments)
    {
        _instances = instances;
        SegmentCount = segments;
    }

    // The segments on the GPU; null without any.
    public static LineMesh3D? Create(string name, ReadOnlySpan<LineSegment3D> segments)
    {
        if (segments.Length == 0) return null;
        var instances = new LineInstance3D[segments.Length];
        for (var i = 0; i < segments.Length; i++) instances[i] = new LineInstance3D(segments[i]);
        return Create(name, instances);
    }

    public static LineMesh3D? Create(string name, ReadOnlySpan<LineInstance3D> instances)
    {
        if (instances.Length == 0) return null;
        var buffer = new PersistentInstanceBuffer<LineInstance3D>(instances.Length, name);
        buffer.Update(0, instances);
        return new LineMesh3D(buffer, instances.Length);
    }

    // Rewrites segments from `first` (a selection's colours), before this mesh draws this frame.
    public void Update(int first, ReadOnlySpan<LineInstance3D> instances) => _instances?.Update(first, instances);

    public bool CanUpdate => _instances?.CanUpdate ?? false;

    // With the caller's shader (line3d), blend mode and layer. view: the overlay view, its size
    // the lines' width in pixels (OverlayView3D.WithSize).
    public void Draw(in Matrix4x4 viewProjection, in OverlayView3D view, ushort order = 0)
    {
        if (_instances == null) return;
        Graphics.SetDrawParameters(view);
        Graphics.SetViewProjection(viewProjection);
        Graphics.SetMesh(Overlay3D.Quad);
        Graphics.DrawElementsPersistent(Overlay3D.QuadIndexCount, _instances, 0, SegmentCount, order: order);
    }

    // Into a selection pass (SelectBuffer3D) with the select_line3d shader: each instance's id is
    // the view's id base plus its index; depth as Draw's (the same offset, so the ids are where
    // the overlay is drawn).
    public void DrawSelect(in Matrix4x4 viewProjection, in SelectView3D view, ushort order = 0)
    {
        if (_instances == null) return;
        Graphics.SetDrawParameters(view);
        Graphics.SetViewProjection(viewProjection);
        Graphics.SetMesh(Overlay3D.Quad);
        Graphics.DrawElementsPersistent(Overlay3D.QuadIndexCount, _instances, 0, SegmentCount, order: order);
    }

    public void Dispose()
    {
        _instances?.Dispose();
        _instances = null;
    }
}
