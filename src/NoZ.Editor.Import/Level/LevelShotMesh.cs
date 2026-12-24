//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A collection-rules level's shot mesh (Level3D version 7): the drawn surfaces that stop shots,
//  made at import from the render meshes (every one but `noshot` ones) and a piece's `shot`
//  stand-ins. Welded (positions within WeldMeters are one vertex), without degenerate, tiny
//  (under MinArea) and repeated triangles, so the game's compact collision mesh holds only what
//  a shot can meet.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelShotMesh
{
    public const float WeldMeters = 1e-4f;     // 0.1 mm
    public const float MinArea = 1e-6f;        // m^2: a square millimetre

    private readonly List<Vector3> _positions = [];
    private readonly List<uint> _indices = [];
    private readonly Dictionary<(long, long, long), uint> _weld = [];
    private readonly HashSet<(uint, uint, uint)> _triangles = [];

    public IReadOnlyList<Vector3> Positions => _positions;
    public IReadOnlyList<uint> Indices => _indices;
    public int TriangleCount => _indices.Count / 3;
    public int InputTriangles { get; private set; }
    public int Degenerate { get; private set; }
    public int Tiny { get; private set; }
    public int Repeated { get; private set; }

    public void Add(IReadOnlyList<Vector3> positions, IReadOnlyList<uint> indices)
    {
        var welded = new uint[positions.Count];
        for (var i = 0; i < positions.Count; i++)
            welded[i] = Weld(positions[i]);
        for (var t = 0; t + 2 < indices.Count; t += 3)
        {
            InputTriangles++;
            uint a = welded[indices[t]], b = welded[indices[t + 1]], c = welded[indices[t + 2]];
            if (a == b || b == c || c == a)
            {
                Degenerate++;
                continue;
            }
            var pa = _positions[(int)a];
            var area = Vector3.Cross(_positions[(int)b] - pa, _positions[(int)c] - pa).Length() * 0.5f;
            if (!(area >= MinArea))
            {
                Tiny++;
                continue;
            }
            // Either winding is the same surface to a shot (triangles are two-sided).
            if (!_triangles.Add(Key(a, b, c)))
            {
                Repeated++;
                continue;
            }
            _indices.Add(a);
            _indices.Add(b);
            _indices.Add(c);
        }
    }

    private uint Weld(Vector3 p)
    {
        var key = ((long)MathF.Round(p.X / WeldMeters), (long)MathF.Round(p.Y / WeldMeters), (long)MathF.Round(p.Z / WeldMeters));
        if (_weld.TryGetValue(key, out var index))
            return index;
        index = (uint)_positions.Count;
        _positions.Add(p);
        _weld.Add(key, index);
        return index;
    }

    private static (uint, uint, uint) Key(uint a, uint b, uint c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return (a, b, c);
    }

    public override string ToString() =>
        $"{TriangleCount:N0} shot triangles, {_positions.Count:N0} vertices (of {InputTriangles:N0}: {Degenerate:N0} degenerate, {Tiny:N0} tiny, {Repeated:N0} repeated)";
}
