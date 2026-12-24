//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a paint dab covers of the surface the view shows, for the brushes of UV paint (MeshPaint)
//  and weight paint (MeshWeightPaint), so they paint wherever the brush is, not only where a
//  vertex is under it:
//
//    areas       each face is split into its corners' areas: the points of the face nearer (in
//                3D) to that corner than to its others (a quad's quarters). A corner's area is
//                what its tone or weight shows on.
//    cover       rays from the eye through points of the dab's disc (a grid of view pixels,
//                Spacing apart, and the dab's centre) find the face that shows there (MeshRayTree
//                over the faces shown) and the corner whose area it is (two or more on a tie: a
//                quad's centre is all four's); a face whose back shows there gives nothing (as
//                a vertex turned away isn't painted). Each corner hit gets the brush's falloff
//                at that point (to the grid's spacing); the brushes take the largest a corner
//                gets in the dab, and the falloff at its vertex when the vertex itself shows
//                under the brush. So a brush inside a
//                big face paints the corners of the part it covers, a corner hidden behind other
//                faces is painted through the part of its face that shows, and on a dense mesh
//                (faces smaller than the brush) it is the vertices under the brush, as before.
//    cache       the view is the stroke's (fixed from BeginStroke), so each grid point's ray is
//                cast once a stroke: a drag casts only the points new under the brush.
//    occluder    something else drawn in the view that hides the surface (weight paint: the body
//                under an item, MeshBodyPreview): a ray that meets it more than a slack before
//                the surface gives nothing.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshBrushCover
{
    public const float SpacingPerRadius = 1f / 8f;      // grid points: about 200 under a dab
    public const float MinSpacing = 2f;                  // view pixels
    private const float TieTolerance = 1e-3f;            // a corner this much farther still ties

    // A grid point's ray: the face that shows there (-1: none) and the corners whose area it is
    // (bits of the face's corners: of a face of more than 64, the first 64 only).
    private readonly record struct Hit(int Face, ulong Corners);

    private MeshRayTree? _tree;
    private MeshRayTree? _occluder;
    private float _occluderSlack;
    private Vector3[] _positions = [];
    private MeshFace[] _faces = [];
    private MeshPaintView _view;
    private Matrix4x4 _inverse;
    private bool _invertible;
    private Vector3 _center;
    private float _reach;
    private float _spacing;
    private readonly Dictionary<long, Hit> _cells = [];

    public int Rays { get; private set; }

    // A stroke's view, over the surface the tree has (the faces shown at these positions).
    public void Begin(MeshRayTree tree, Vector3[] positions, MeshFace[] faces, in MeshPaintView view, Vector3 center, float reach,
        MeshRayTree? occluder = null, float occluderSlack = 0f)
    {
        _tree = tree;
        _occluder = occluder;
        _occluderSlack = occluderSlack;
        _positions = positions;
        _faces = faces;
        _view = view;
        _center = center;
        _reach = reach;
        _invertible = Matrix4x4.Invert(view.ViewProjection, out _inverse);
        _spacing = 0f;
        _cells.Clear();
        Rays = 0;
    }

    // The corners the dab covers, as (face, corner of the face, falloff there): a corner may
    // come more than once (the caller keeps the largest).
    public void Cover(Vector2 at, float radius, MeshPaintFalloff falloff, List<(int Face, int Corner, float Weight)> result)
    {
        result.Clear();
        if (_tree == null || !_invertible) return;
        radius = MathF.Max(1f, radius);
        var spacing = MathF.Max(MinSpacing, radius * SpacingPerRadius);
        if (spacing != _spacing)
        {
            _spacing = spacing;
            _cells.Clear();
        }
        // The centre itself (a click inside a face smaller than the grid still finds it).
        Add(Cast(at), 0f, falloff, result);
        var x0 = (int)MathF.Ceiling((at.X - radius) / spacing);
        var x1 = (int)MathF.Floor((at.X + radius) / spacing);
        var y0 = (int)MathF.Ceiling((at.Y - radius) / spacing);
        var y1 = (int)MathF.Floor((at.Y + radius) / spacing);
        for (var j = y0; j <= y1; j++)
            for (var i = x0; i <= x1; i++)
            {
                var point = new Vector2(i * spacing, j * spacing);
                var d = Vector2.Distance(point, at);
                if (d >= radius) continue;
                var key = ((long)i << 32) | (uint)j;
                if (!_cells.TryGetValue(key, out var hit))
                {
                    hit = Cast(point);
                    _cells[key] = hit;
                }
                Add(hit, d / radius, falloff, result);
            }
    }

    private void Add(Hit hit, float t, MeshPaintFalloff falloff, List<(int Face, int Corner, float Weight)> result)
    {
        if (hit.Face < 0) return;
        var w = MeshPaint.Falloff(t, falloff);
        if (w <= 0f) return;
        var corners = hit.Corners;
        for (var k = 0; corners != 0; k++, corners >>= 1)
            if ((corners & 1) != 0) result.Add((hit.Face, k, w));
    }

    private Hit Cast(Vector2 pixel)
    {
        Rays++;
        if (!Ray(_view, _inverse, pixel, _center, _reach, out var origin, out var direction) ||
            !_tree!.Raycast(origin, direction, float.MaxValue, out var t, out var face))
            return new Hit(-1, 0);
        if (Occluded(origin, direction, t)) return new Hit(-1, 0);
        var v = _faces[face].Vertices;
        // A face turned away from the view (its back shows) isn't painted, as a vertex isn't.
        if (Vector3.Dot(MeshNormals.Newell(_positions, v), direction) >= 0f) return new Hit(-1, 0);
        var point = origin + direction * t;
        var nearest = float.MaxValue;
        foreach (var index in v) nearest = MathF.Min(nearest, Vector3.DistanceSquared(_positions[index], point));
        var limit = nearest * (1f + TieTolerance) * (1f + TieTolerance) + 1e-12f;
        var corners = 0UL;
        for (var k = 0; k < v.Length && k < 64; k++)
            if (Vector3.DistanceSquared(_positions[v[k]], point) <= limit) corners |= 1UL << k;
        // (Its nearest corner past the 64th: no bit for it, nothing kept.)
        return corners == 0 ? new Hit(-1, 0) : new Hit(face, corners);
    }

    // The face that shows at a view pixel, from the front (-1: none, or its back shows there).
    // Not cached (Face paint's rays at faces' nearest points, MeshPaint.FaceDab).
    public int FaceAt(Vector2 pixel)
    {
        if (_tree == null || !_invertible) return -1;
        Rays++;
        if (!Ray(_view, _inverse, pixel, _center, _reach, out var origin, out var direction) ||
            !_tree.Raycast(origin, direction, float.MaxValue, out var t, out var face))
            return -1;
        if (Occluded(origin, direction, t)) return -1;
        return Vector3.Dot(MeshNormals.Newell(_positions, _faces[face].Vertices), direction) < 0f ? face : -1;
    }

    // Whether the occluder is met more than its slack before the surface's hit at t.
    private bool Occluded(Vector3 origin, Vector3 direction, float t) =>
        _occluder != null && t - _occluderSlack > 0f && _occluder.Raycast(origin, direction, t - _occluderSlack, out _, out _);

    // The ray from the eye through a view pixel (inverse: the view's inverse view projection;
    // center and reach: the mesh's bounds' centre and diagonal + 1, for an orthographic view's
    // start behind everything). Shared with the brushes' Sample.
    public static bool Ray(in MeshPaintView view, in Matrix4x4 inverse, Vector2 at, Vector3 center, float reach, out Vector3 origin, out Vector3 direction)
    {
        var x = at.X / view.Pixels.X * 2f - 1f;
        var y = 1f - at.Y / view.Pixels.Y * 2f;
        // A point on the cursor's ray (either depth convention), then the ray from the eye.
        var p = Vector4.Transform(new Vector4(x, y, 0.5f, 1f), inverse);
        var on = new Vector3(p.X, p.Y, p.Z) / p.W;
        if (view.Perspective)
        {
            origin = view.Eye;
            direction = on - view.Eye;
        }
        else
        {
            direction = -view.Toward;
            origin = on - Vector3.Normalize(direction) * (Vector3.Distance(on, center) + reach);
        }
        if (direction.LengthSquared() < 1e-24f || !float.IsFinite(direction.X)) return false;
        direction = Vector3.Normalize(direction);
        return true;
    }
}
