//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  3D points as round dots of a constant size in pixels (the point3d shader, in
//  assets/graphics3d/shader): a PointMesh3D holds a set of points on the GPU, one PointInstance3D a dot (its
//  position, diameter and colour) in a resident instance buffer drawn on the shared corner quad
//  (Overlay3D.Quad). For mesh editors' vertices: a vertex's colour or size (selected, active) is
//  one instance to rewrite (Update), before the mesh's first draw of the frame. Depth as
//  LineMesh3D's: tested and pulled toward the eye, or see-through (OverlayView3D).
//
//      var dots = PointMesh3D.Create("vertices", points);
//      Graphics.SetShader(point3d); Graphics.SetBlendMode(BlendMode.Alpha);
//      dots.Draw(viewProjection, view.WithSize(diameterPixels));
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public struct PointInstance3D : IVertex
{
    public Vector4 Position;    // xyz: where; w: diameter in pixels (0: the draw's; negative: hidden, not drawn or picked)
    public Vector4 Color;

    // A dot's diameter that hides it (neither drawn nor picked, its place kept).
    public const float HiddenDiameter = -1f;

    public PointInstance3D(Vector3 position, Color color, float diameterPixels = 0f)
    {
        Position = new Vector4(position, diameterPixels);
        Color = color.ToVector4();
    }

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<PointInstance3D>(),
        Attributes =
        [
            new VertexAttribute(5, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<PointInstance3D>(nameof(Position))),
            new VertexAttribute(6, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<PointInstance3D>(nameof(Color))),
        ]
    };
}

public sealed class PointMesh3D : IDisposable
{
    public const string ShaderName = "point3d";

    private PersistentInstanceBuffer<PointInstance3D>? _instances;

    public int PointCount { get; }

    private PointMesh3D(PersistentInstanceBuffer<PointInstance3D> instances, int count)
    {
        _instances = instances;
        PointCount = count;
    }

    // The points on the GPU; null without any.
    public static PointMesh3D? Create(string name, ReadOnlySpan<PointInstance3D> points)
    {
        if (points.Length == 0) return null;
        var buffer = new PersistentInstanceBuffer<PointInstance3D>(points.Length, name);
        buffer.Update(0, points);
        return new PointMesh3D(buffer, points.Length);
    }

    // Rewrites points from `first` (a selection's colours), before this mesh draws this frame.
    public void Update(int first, ReadOnlySpan<PointInstance3D> points) => _instances?.Update(first, points);

    public bool CanUpdate => _instances?.CanUpdate ?? false;

    // With the caller's shader (point3d), blend mode and layer. view: the overlay view, its size
    // the dots' diameter in pixels (OverlayView3D.WithSize).
    public void Draw(in Matrix4x4 viewProjection, in OverlayView3D view, ushort order = 0)
    {
        if (_instances == null) return;
        Graphics.SetDrawParameters(view);
        Graphics.SetViewProjection(viewProjection);
        Graphics.SetMesh(Overlay3D.Quad);
        Graphics.DrawElementsPersistent(Overlay3D.QuadIndexCount, _instances, 0, PointCount, order: order);
    }

    // Into a selection pass (SelectBuffer3D) with the select_point3d shader: each instance's id is
    // the view's id base plus its index; depth as Draw's (the same offset, so the ids are where
    // the overlay is drawn).
    public void DrawSelect(in Matrix4x4 viewProjection, in SelectView3D view, ushort order = 0)
    {
        if (_instances == null) return;
        Graphics.SetDrawParameters(view);
        Graphics.SetViewProjection(viewProjection);
        Graphics.SetMesh(Overlay3D.Quad);
        Graphics.DrawElementsPersistent(Overlay3D.QuadIndexCount, _instances, 0, PointCount, order: order);
    }

    public void Dispose()
    {
        _instances?.Dispose();
        _instances = null;
    }
}
