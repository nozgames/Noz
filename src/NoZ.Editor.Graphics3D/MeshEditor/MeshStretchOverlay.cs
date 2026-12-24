//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint's stretch overlay (MeshEditor.Stretch.cs): the posed surface coloured by how
//  much the pose deforms it against rest, so bad weights (a shoulder that collapses when the arm is
//  raised) show at a glance and clear as they are fixed.
//
//    MeshStretch         the maths: an edge's ratio is its posed length over its rest length; a
//                        vertex's is the worst of its edges' (the farthest from 1, a halving as
//                        bad as a doubling: max(r, 1/r)), 1 without edges. The marks are the rig
//                        tool's (MeshConvert rig's check): squashed under SquashMark (0.67),
//                        stretched over StretchMark (1.5). Colour: neutral (transparent) within
//                        NeutralBand of 1, then a smooth ramp (smoothstep, pale to strong, alpha
//                        up to RampAlpha) toward the mark, and past it fully saturated (MarkAlpha):
//                        squashed blue, stretched red.
//    MeshStretchMap      the ratios of a mesh's vertices (CPU): rest lengths once per topology,
//                        then Update with the positions shown (the pose's) recomputes every edge;
//                        counts past each mark and the worst vertices.
//    MeshStretchOverlay  the colours drawn over the shaded surface (FaceMesh3D, the face3d
//                        shader: alpha blended, depth-tested, pulled a pixel and a half toward the
//                        eye as the selection's face tint): one vertex per surface corner where
//                        the surface has it (posed), its vertex's colour, only the triangles with
//                        a coloured corner.
//
//  On a character (8,268 vertices, 17,445 edges, 9,199 faces; Debug editor) the ratios take 0.7 to
//  1.0 ms and an update (ratios, colours, upload) 1.6 to 2.9 ms, once per pose change or dab; the
//  first, which makes the GPU mesh, more: `meshweight stretch info` prints the last and worst.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshStretch
{
    public const float SquashMark = 0.67f;
    public const float StretchMark = 1.5f;
    // Within 5 % of rest either way: neutral (nothing drawn).
    public const float NeutralBand = 0.05f;
    public const float RampAlpha = 0.6f;
    public const float MarkAlpha = 0.92f;
    // A rest edge shorter than this has no ratio (a welded or degenerate edge).
    public const float MinRestLength = 1e-6f;

    public static readonly Vector3 SquashColor = new(0.08f, 0.32f, 1f);
    public static readonly Vector3 StretchColor = new(1f, 0.08f, 0.05f);
    // Where the ramp starts: the mark's colour halfway to white.
    public static readonly Vector3 SquashPale = new(0.55f, 0.7f, 1f);
    public static readonly Vector3 StretchPale = new(1f, 0.6f, 0.55f);

    // How far from 1 (1 = rest; 2 and 0.5 both 2).
    public static float Severity(float ratio) => ratio <= 0f ? float.PositiveInfinity : MathF.Max(ratio, 1f / ratio);

    public static bool IsSquashed(float ratio) => ratio < SquashMark;
    public static bool IsStretched(float ratio) => ratio > StretchMark;
    public static bool IsMarked(float ratio) => IsSquashed(ratio) || IsStretched(ratio);

    // The rest length of each edge (0 for one too short to have a ratio).
    public static void RestLengths(ReadOnlySpan<Vector3> rest, ReadOnlySpan<(int A, int B)> edges, Span<float> lengths)
    {
        for (var e = 0; e < edges.Length; e++)
        {
            var (a, b) = edges[e];
            var length = (uint)a < (uint)rest.Length && (uint)b < (uint)rest.Length ? Vector3.Distance(rest[a], rest[b]) : 0f;
            lengths[e] = length >= MinRestLength ? length : 0f;
        }
    }

    // Each vertex's worst edge ratio (ratios: one per vertex, filled).
    public static void Ratios(ReadOnlySpan<Vector3> posed, ReadOnlySpan<(int A, int B)> edges, ReadOnlySpan<float> restLengths, Span<float> ratios)
    {
        ratios.Fill(1f);
        for (var e = 0; e < edges.Length; e++)
        {
            var rest = restLengths[e];
            if (rest <= 0f) continue;
            var (a, b) = edges[e];
            if ((uint)a >= (uint)posed.Length || (uint)b >= (uint)posed.Length || (uint)a >= (uint)ratios.Length || (uint)b >= (uint)ratios.Length) continue;
            var ratio = Vector3.Distance(posed[a], posed[b]) / rest;
            var severity = Severity(ratio);
            if (severity > Severity(ratios[a])) ratios[a] = ratio;
            if (severity > Severity(ratios[b])) ratios[b] = ratio;
        }
    }

    // The overlay's colour for a ratio (rgb, alpha: 0 neutral).
    public static Vector4 Color(float ratio)
    {
        if (!(ratio > 0f)) return new Vector4(SquashColor, MarkAlpha);
        if (IsSquashed(ratio)) return new Vector4(SquashColor, MarkAlpha);
        if (IsStretched(ratio)) return new Vector4(StretchColor, MarkAlpha);
        var squashed = ratio < 1f;
        // In log space: a halving is as far as a doubling.
        var s = MathF.Abs(MathF.Log(ratio));
        var start = MathF.Log(1f + NeutralBand);
        var mark = MathF.Abs(MathF.Log(squashed ? SquashMark : StretchMark));
        if (s <= start) return Vector4.Zero;
        var t = Math.Clamp((s - start) / (mark - start), 0f, 1f);
        t = t * t * (3f - 2f * t);
        var color = squashed ? Vector3.Lerp(SquashPale, SquashColor, t) : Vector3.Lerp(StretchPale, StretchColor, t);
        return new Vector4(color, RampAlpha * t);
    }
}

public sealed class MeshStretchMap
{
    private (int A, int B)[] _edges = [];
    private float[] _restLengths = [];
    private float[] _ratios = [];
    private object? _restKey;
    private object? _edgesKey;

    public ReadOnlySpan<float> Ratios => _ratios;
    public float Ratio(int vertex) => (uint)vertex < (uint)_ratios.Length ? _ratios[vertex] : 1f;
    public int VertexCount => _ratios.Length;
    public int EdgeCount => _edges.Length;
    public int Squashed { get; private set; }
    public int Stretched { get; private set; }
    public int Updates { get; private set; }
    public double LastMs { get; private set; }

    // The rest positions and edges (made again only when either is another array). True when
    // they changed.
    public bool SetRest(List<Vector3> rest, (int A, int B)[] edges)
    {
        if (ReferenceEquals(_restKey, rest) && ReferenceEquals(_edgesKey, edges) && _ratios.Length == rest.Count) return false;
        _restKey = rest;
        _edgesKey = edges;
        _edges = edges;
        if (_restLengths.Length != edges.Length) _restLengths = new float[edges.Length];
        MeshStretch.RestLengths(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rest), edges, _restLengths);
        if (_ratios.Length != rest.Count) _ratios = new float[rest.Count];
        Array.Fill(_ratios, 1f);
        Squashed = Stretched = 0;
        return true;
    }

    // Every vertex's ratio for the positions shown (as many as the rest's).
    public void Update(ReadOnlySpan<Vector3> posed)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        MeshStretch.Ratios(posed, _edges, _restLengths, _ratios);
        int squashed = 0, stretched = 0;
        foreach (var r in _ratios)
        {
            if (MeshStretch.IsSquashed(r)) squashed++;
            else if (MeshStretch.IsStretched(r)) stretched++;
        }
        Squashed = squashed;
        Stretched = stretched;
        Updates++;
        LastMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // The n vertices farthest from rest, worst first (ties: the lower vertex first).
    public int[] Worst(int n)
    {
        var order = new List<int>();
        for (var v = 0; v < _ratios.Length; v++)
            if (MeshStretch.Severity(_ratios[v]) > 1f + 1e-6f) order.Add(v);
        order.Sort((a, b) =>
        {
            var c = MeshStretch.Severity(_ratios[b]).CompareTo(MeshStretch.Severity(_ratios[a]));
            return c != 0 ? c : a.CompareTo(b);
        });
        return [.. order.Take(n)];
    }
}

internal sealed class MeshStretchOverlay : IDisposable
{
    private FaceMesh3D? _faces;
    private FaceVertex3D[] _vertices = [];
    private uint[] _indices = [];

    public int DrawnTriangles { get; private set; }
    public double LastMs { get; private set; }

    // The surface's corners where it shows them, coloured by their vertices' ratios; only the
    // triangles with a coloured corner are kept.
    public void Prepare(MeshEditSurface surface, Mesh mesh, ReadOnlySpan<float> ratios)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var corners = surface.CornerCount;
        var source = mesh.Indices;
        if (_vertices.Length != corners) _vertices = new FaceVertex3D[corners];
        if (_indices.Length < source.Length) _indices = new uint[source.Length];
        for (var c = 0; c < corners; c++)
        {
            var v = surface.CornerVertex(c);
            ref var vertex = ref _vertices[c];
            vertex.Position = surface.CornerPosition(c);
            vertex.Id = 0;
            vertex.Color = MeshStretch.Color((uint)v < (uint)ratios.Length ? ratios[v] : 1f);
        }
        var count = 0;
        for (var i = 0; i + 2 < source.Length; i += 3)
        {
            uint a = source[i], b = source[i + 1], c = source[i + 2];
            if (a >= corners || b >= corners || c >= corners) continue;
            if (_vertices[a].Color.W <= 0f && _vertices[b].Color.W <= 0f && _vertices[c].Color.W <= 0f) continue;
            _indices[count++] = a;
            _indices[count++] = b;
            _indices[count++] = c;
        }
        DrawnTriangles = count / 3;
        if (_faces != null && (_faces.VertexCapacity < corners || _faces.IndexCapacity < source.Length))
        {
            _faces.Dispose();
            _faces = null;
        }
        if (_faces == null)
            _faces = FaceMesh3D.Create("mesh_stretch", _vertices, _indices.AsSpan(0, count), corners, Math.Max(3, source.Length), dynamic: true);
        else
            _faces.Update(_vertices, _indices.AsSpan(0, count));
        LastMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    public void Draw(View3D view)
    {
        if (_faces == null || DrawnTriangles == 0) return;
        view.DrawFaces(_faces, seeThrough: false, depthOffsetPixels: MeshEditOverlay.FaceDepthOffsetPixels);
    }

    public void Dispose()
    {
        _faces?.Dispose();
        _faces = null;
        DrawnTriangles = 0;
    }
}
