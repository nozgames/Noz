//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which open edge one looks in by: a wide sleeve or a skirt is seen into from every side, in every clip past other faces of its hem, and is one
//  opening all the same. A face that is missing has an edge of its own, and is a place of its own.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Openings
{
    private const int Meant = 8;                        // corners: an opening of fewer is a face that is missing
    private const float Near = 0.12f;                   // of the height: 21 cm on a person, from the hem to the end of the lining

    private readonly MeshFile _mesh;
    private readonly int[] _piece;                      // of each face: what hangs together with it, by the places of its corners
    private readonly Rim[] _rims;
    private readonly float _near;

    public Openings(Model model)
    {
        _mesh = model.Source;
        var faces = _mesh.Faces.ToArray();
        _rims = [.. Rim.Of(_mesh).Where(r => r.Closed && r.Vertices.Distinct().Count() > 2)];
        var (at, above) = (new Dictionary<Vector3, int>(), Enumerable.Range(0, faces.Length).ToArray());
        int Top(int f) { while (above[f] != f) f = above[f] = above[above[f]]; return f; }
        for (var f = 0; f < faces.Length; f++)
            foreach (var v in faces[f].Vertices)
                if (!at.TryAdd(_mesh.Vertices[v], f)) above[Top(f)] = Top(at[_mesh.Vertices[v]]);
        _piece = [.. above.Select((_, f) => Top(f))];
        var (low, high) = (float.MaxValue, float.MinValue);
        foreach (var p in _mesh.Vertices) (low, high) = (MathF.Min(low, p.Y), MathF.Max(high, p.Y));
        _near = Near * MathF.Max(high - low, 0f);
    }

    // -1: nobody knows by which.
    public int Of(Finding f)
    {
        if (f.What != Faults.Hole || f.Rim.Length == 0) return -1;
        var pieces = f.Rim.Where(r => r < _piece.Length).Select(r => _piece[r]).ToHashSet();
        var (best, far) = (-1, _near);
        for (var r = 0; r < _rims.Length; r++)
            if (pieces.Contains(_piece[_rims[r].Faces[0]]) && _rims[r].Vertices.Min(v => Vector3.Distance(_mesh.Vertices[v], f.At)) is var its && its < far) (best, far) = (r, its);
        return best >= 0 && _rims[best].Vertices.Distinct().Count() >= Meant ? best : -1;
    }

    // Takes away of these, the largest first, every other look into an opening that one of them is told of. Of that one: how many.
    public static Dictionary<Finding, int> One(Model model, List<Finding> found)
    {
        var more = new Dictionary<Finding, int>();
        if (found.Count(f => f is { Fault: true, What: Faults.Hole, Rim.Length: > 0 }) < 2) return more;
        var (openings, first) = (new Openings(model), new Dictionary<int, Finding>());
        found.RemoveAll(f =>
        {
            if (!f.Fault || openings.Of(f) is not (>= 0 and var its) || first.TryAdd(its, f)) return false;
            more[first[its]] = more.GetValueOrDefault(first[its]) + 1;
            return true;
        });
        return more;
    }
}
