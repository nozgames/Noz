//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Picking by a selection pass, Blender's select buffer: what can be picked is drawn again, each
//  element as its id (an unsigned integer) into an integer render texture (TextureFormat.R32UInt)
//  with its own depth, and the ids under the cursor or inside a box are read back. It picks
//  exactly what is drawn: the same geometry, the same sizes in pixels, the same depth offset as
//  the overlays (Overlay3D.cs), so an edge or a vertex hidden behind the surface is not picked,
//  and one drawn over it is.
//
//    SelectView3D      the selection shaders' draw parameters: the overlay view (its viewport the
//                      pass's region) and the id base (an element's id is the base plus its
//                      index: LineMesh3D / PointMesh3D instance, FaceMesh3D vertex id).
//    SelectId3D        ids: a kind (1..15) in the top four bits, an index in the rest; 0 is none.
//    SelectBuffer3D    the pass and its target: Begin over a region of the view (in pixels, top
//                      left origin) with the view's projection, draw (FaceMesh3D.DrawSelect with
//                      select_face3d first: it writes the depth the rest test; then
//                      LineMesh3D / PointMesh3D.DrawSelect with select_line3d / select_point3d),
//                      End; a frame or two later TryTakeResult hands over the region's ids
//                      (SelectIds3D). The target is the region only: the projection is cropped to
//                      it, so a click reads a few hundred pixels, a box its own size. One pass is
//                      in flight at a time.
//    SelectIds3D       the ids read back, by view pixel: At, Nearest (a click: the id nearest a
//                      point within a radius, of the kinds asked), Collect (a box: every id in it).
//
//  Blending is off in a selection pass (integer target): the shaders draw a pixel or discard it,
//  where the overlays draw them with a feathered edge (coverage of a half or more is drawn).
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public struct SelectView3D
{
    public OverlayView3D View;
    public Vector4 Select;      // x: the id base (its bits, asuint in the shaders); y: 1 writes ids (0: the faces write 0, depth only)

    public static SelectView3D Create(in OverlayView3D view, uint idBase, bool writeIds = true) => new()
    {
        View = view,
        Select = new Vector4(BitConverter.UInt32BitsToSingle(idBase), writeIds ? 1f : 0f, 0f, 0f),
    };

    public readonly SelectView3D WithSize(float pixels) => this with { View = View.WithSize(pixels) };
}

public static class SelectId3D
{
    public const int KindShift = 28;
    public const uint IndexMask = (1u << KindShift) - 1;

    public static uint Base(int kind) => (uint)kind << KindShift;
    public static uint Make(int kind, int index) => Base(kind) | ((uint)index & IndexMask);
    public static int Kind(uint id) => (int)(id >> KindShift);
    public static int Index(uint id) => (int)(id & IndexMask);
}

// The ids of a region of the view, read back from a selection pass.
public sealed class SelectIds3D(RectInt region, uint[] ids)
{
    public RectInt Region { get; } = region;
    public ReadOnlySpan<uint> Ids => ids;

    // The id at a view pixel (0 outside the region).
    public uint At(int x, int y)
    {
        x -= Region.X;
        y -= Region.Y;
        if ((uint)x >= (uint)Region.Width || (uint)y >= (uint)Region.Height) return 0;
        return ids[y * Region.Width + x];
    }

    // The id of one of `kinds` (a bit per kind) nearest a view pixel within a radius (by distance
    // between pixel centres), or 0.
    public uint Nearest(Vector2 at, float radius, int kinds)
    {
        var best = 0u;
        var bestDistance = radius * radius;
        for (var y = 0; y < Region.Height; y++)
        {
            for (var x = 0; x < Region.Width; x++)
            {
                var id = ids[y * Region.Width + x];
                if (id == 0 || (kinds & (1 << SelectId3D.Kind(id))) == 0) continue;
                var d = new Vector2(Region.X + x + 0.5f, Region.Y + y + 0.5f) - at;
                var distance = d.LengthSquared();
                if (distance > bestDistance) continue;
                if (distance == bestDistance && best != 0) continue;
                bestDistance = distance;
                best = id;
            }
        }
        return best;
    }

    // Every id in the region (a box), each once.
    public void Collect(HashSet<uint> into)
    {
        foreach (var id in ids)
            if (id != 0) into.Add(id);
    }
}

public sealed class SelectBuffer3D : IDisposable
{
    private RenderTexture? _target;
    private RectInt _region;
    private Task<byte[]>? _read;
    private bool _inPass;

    // A pass is drawn or being read back.
    public bool IsBusy => _inPass || _read != null;
    public RectInt Region => _region;

    // The pass over `region` (view pixels, top left origin, clamped to the view): the target is
    // made the region's size and cleared to 0, and regionViewProjection is the view's projection
    // cropped to the region (draw with it). False when busy or nothing of the region is in view.
    public bool Begin(RectInt region, Vector2Int viewPixels, in Matrix4x4 viewProjection, out Matrix4x4 regionViewProjection)
    {
        regionViewProjection = viewProjection;
        if (IsBusy) return false;
        var x0 = Math.Max(region.X, 0);
        var y0 = Math.Max(region.Y, 0);
        var x1 = Math.Min(region.X + region.Width, viewPixels.X);
        var y1 = Math.Min(region.Y + region.Height, viewPixels.Y);
        if (x1 <= x0 || y1 <= y0) return false;
        _region = new RectInt(x0, y0, x1 - x0, y1 - y0);

        if (_target == null || _target.Width != _region.Width || _target.Height != _region.Height)
        {
            _target?.Dispose();
            _target = RenderTexture.Create(_region.Width, _region.Height, 1, TextureFormat.R32UInt, "SelectBuffer3D", depth: true);
        }
        regionViewProjection = viewProjection * Crop(_region, viewPixels);
        Graphics.BeginPass(_target, Color.Transparent);
        Graphics.SetBlendMode(BlendMode.None);
        _inPass = true;
        return true;
    }

    // The overlay view of the pass: the region's size as its viewport (sizes stay in pixels).
    public OverlayView3D RegionView(in OverlayView3D view)
    {
        var v = view;
        v.Viewport.X = _region.Width;
        v.Viewport.Y = _region.Height;
        return v;
    }

    public void End()
    {
        if (!_inPass) return;
        Graphics.EndPass();
        _inPass = false;
        _read = Graphics.ReadRenderTextureAsync(_target!);
    }

    // The ids once read back (true once per pass; result null when the read failed: the frame
    // was not drawn, the device was lost).
    public bool TryTakeResult(out SelectIds3D? result)
    {
        result = null;
        if (_read == null || !_read.IsCompleted) return false;
        var read = _read;
        _read = null;
        if (read.IsCompletedSuccessfully && read.Result.Length == _region.Width * _region.Height * 4)
            result = new SelectIds3D(_region, MemoryMarshal.Cast<byte, uint>(read.Result).ToArray());
        else if (read.Exception is { } e)
            Log.Warning($"SelectBuffer3D: the read back failed: {e.InnerException?.Message ?? e.Message}");
        return true;
    }

    // Clip space onto the region: the region's NDC rectangle stretched over the whole target.
    // Row vectors (System.Numerics): x' = sx x + tx w, y' = sy y + ty w.
    public static Matrix4x4 Crop(RectInt region, Vector2Int viewPixels)
    {
        var sx = viewPixels.X / (float)region.Width;
        var sy = viewPixels.Y / (float)region.Height;
        var cx = (region.X + region.Width * 0.5f) / viewPixels.X * 2f - 1f;
        var cy = 1f - (region.Y + region.Height * 0.5f) / viewPixels.Y * 2f;
        return new Matrix4x4(
            sx, 0f, 0f, 0f,
            0f, sy, 0f, 0f,
            0f, 0f, 1f, 0f,
            -sx * cx, -sy * cy, 0f, 1f);
    }

    public void Dispose()
    {
        _target?.Dispose();
        _target = null;
        _read = null;
    }
}
