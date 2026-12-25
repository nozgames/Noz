//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

// Loose boxes: solid boxes put into the world and taken out again while playing (walls players
// build, a bridge that falls), hundreds of them. Each lies under a handle its owner chooses
// (0 .. MaxLoose - 1), so nothing is looked up, and in every square of a grid seen from above that
// it reaches, so a query looks only at the squares its sweep goes over.
//
// Two worlds given the same boxes under the same handles answer every query the same, whatever
// order they came in: a square keeps its boxes by handle. That is what lets a client predict
// against what its server has.
//
// InitLoose once (allocates), then SetLoose and RemoveLoose allocate nothing. Clear (a level
// change) empties it and keeps the grid.
public static unsafe partial class CollisionWorld
{
    private static CollisionShape* _loose;          // by handle; Contents 0: none there
    private static int _looseMax;
    private static int _looseCount;
    private static int* _looseCells;                // the handles in each square, ascending: _loosePerCell a square
    private static int* _looseCellCount;
    private static int* _looseStamp;                // GatherLoose: taken this time
    private static int _looseStampNow;
    private static int _loosePerCell;
    private static Vector2 _looseOrigin;            // x, z of the grid's least corner
    private static float _looseCell = 1f;
    private static int _looseWidth;
    private static int _looseDepth;

    public static int LooseCount => _looseCount;
    public static int MaxLoose => _looseMax;

    // The grid: width x depth squares of `cell` metres from origin (x, z). A box beyond it counts to
    // the squares at its rim. perCell: the most boxes one square holds, over its whole height.
    public static void InitLoose(Vector2 origin, float cell, int width, int depth, int maxBoxes, int perCell)
    {
        FreeLoose();
        _looseOrigin = origin;
        _looseCell = cell;
        _looseWidth = width;
        _looseDepth = depth;
        _looseMax = maxBoxes;
        _loosePerCell = perCell;
        _loose = (CollisionShape*)NativeMemory.AllocZeroed((nuint)maxBoxes, (nuint)sizeof(CollisionShape));
        _looseStamp = (int*)NativeMemory.AllocZeroed((nuint)maxBoxes, sizeof(int));
        _looseCells = (int*)NativeMemory.AllocZeroed((nuint)(width * depth * perCell), sizeof(int));
        _looseCellCount = (int*)NativeMemory.AllocZeroed((nuint)(width * depth), sizeof(int));
        Changed();
    }

    private static void FreeLoose()
    {
        if (_loose != null) NativeMemory.Free(_loose);
        if (_looseStamp != null) NativeMemory.Free(_looseStamp);
        if (_looseCells != null) NativeMemory.Free(_looseCells);
        if (_looseCellCount != null) NativeMemory.Free(_looseCellCount);
        _loose = null;
        _looseStamp = _looseCells = _looseCellCount = null;
        _looseMax = _looseCount = _looseWidth = _looseDepth = 0;
    }

    public static void ClearLoose()
    {
        if (_looseCount == 0) return;
        new Span<CollisionShape>(_loose, _looseMax).Clear();
        new Span<int>(_looseCellCount, _looseWidth * _looseDepth).Clear();
        _looseCount = 0;
        Changed();
    }

    // Puts a box under a handle, in place of what lay there. False when it has no room (too many
    // in one square, no such handle): then nothing lies there.
    public static bool SetLoose(int handle, in Vector3 min, in Vector3 max, int id, uint contents)
    {
        if ((uint)handle >= (uint)_looseMax || contents == 0) return false;
        RemoveLoose(handle);
        LooseRange(min, max, out var x0, out var z0, out var x1, out var z1);
        for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
                if (_looseCellCount[z * _looseWidth + x] >= _loosePerCell)
                {
                    Log.Error($"CollisionWorld: more than {_loosePerCell} loose boxes over one square");
                    return false;
                }
        for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var c = z * _looseWidth + x;
                var list = _looseCells + c * _loosePerCell;
                var at = _looseCellCount[c]++;
                for (; at > 0 && list[at - 1] > handle; at--) list[at] = list[at - 1];
                list[at] = handle;
            }
        _loose[handle] = CollisionShape.Box(min, max, id, contents);
        _looseCount++;
        Changed();
        return true;
    }

    public static void RemoveLoose(int handle)
    {
        if ((uint)handle >= (uint)_looseMax || _loose[handle].Contents == 0) return;
        ref var shape = ref _loose[handle];
        LooseRange(shape.Min, shape.Max, out var x0, out var z0, out var x1, out var z1);
        for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var c = z * _looseWidth + x;
                var list = _looseCells + c * _loosePerCell;
                var count = _looseCellCount[c];
                var at = 0;
                while (at < count && list[at] != handle) at++;
                if (at == count) continue;
                for (; at + 1 < count; at++) list[at] = list[at + 1];
                _looseCellCount[c] = count - 1;
            }
        shape = default;
        _looseCount--;
        Changed();
    }

    public static bool TryGetLoose(int handle, out CollisionShape shape)
    {
        shape = (uint)handle < (uint)_looseMax ? _loose[handle] : default;
        return shape.Contents != 0;
    }

    private static void LooseRange(in Vector3 min, in Vector3 max, out int x0, out int z0, out int x1, out int z1)
    {
        var inv = 1f / _looseCell;
        x0 = Math.Clamp((int)MathF.Floor((min.X - _looseOrigin.X) * inv), 0, _looseWidth - 1);
        x1 = Math.Clamp((int)MathF.Floor((max.X - _looseOrigin.X) * inv), 0, _looseWidth - 1);
        z0 = Math.Clamp((int)MathF.Floor((min.Z - _looseOrigin.Y) * inv), 0, _looseDepth - 1);
        z1 = Math.Clamp((int)MathF.Floor((max.Z - _looseOrigin.Y) * inv), 0, _looseDepth - 1);
    }

    // Clips the running trace against the boxes of the squares its sweep goes over. anyHit: stops at the first hit.
    private static void ClipLoose(ref TraceResult tr, in TraceQuery q, bool anyHit)
    {
        LooseRange(q.SweepMin, q.SweepMax, out var x0, out var z0, out var x1, out var z1);
        // Over three squares or more both ways, those beside the way are left out.
        var slanted = x1 - x0 > 1 && z1 - z0 > 1;
        for (var z = z0; z <= z1; z++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var c = z * _looseWidth + x;
                var count = _looseCellCount[c];
                if (count == 0 || slanted && !SweepOver(q, x, z)) continue;
                var list = _looseCells + c * _loosePerCell;
                for (var i = 0; i < count; i++)
                {
                    BoxTrace.ClipShape(ref tr, q, _loose[list[i]]);
                    if (tr.AllSolid || anyHit && tr.Fraction < 1f) return;
                }
            }
        }
    }

    // Whether a sweep goes over a square, seen from above. The rim's squares reach on without end.
    private static bool SweepOver(in TraceQuery q, int x, int z)
    {
        var enter = 0f;
        var leave = 1f;
        const float pad = BoxTrace.SurfaceEpsilon * 4f;
        var low = _looseOrigin.X + x * _looseCell - q.Maxs.X - pad;
        var high = _looseOrigin.X + (x + 1) * _looseCell - q.Mins.X + pad;
        if (!Between(q.Start.X, q.End.X, x == 0 ? float.MinValue : low, x == _looseWidth - 1 ? float.MaxValue : high, ref enter, ref leave)) return false;
        low = _looseOrigin.Y + z * _looseCell - q.Maxs.Z - pad;
        high = _looseOrigin.Y + (z + 1) * _looseCell - q.Mins.Z + pad;
        return Between(q.Start.Z, q.End.Z, z == 0 ? float.MinValue : low, z == _looseDepth - 1 ? float.MaxValue : high, ref enter, ref leave);
    }

    private static bool Between(float from, float to, float low, float high, ref float enter, ref float leave)
    {
        var d = to - from;
        if (MathF.Abs(d) < 1e-6f) return from >= low && from <= high;
        var a = (low - from) / d;
        var b = (high - from) / d;
        enter = MathF.Max(enter, MathF.Min(a, b));
        leave = MathF.Min(leave, MathF.Max(a, b));
        return enter <= leave;
    }

    // Gather's: each box once, after the level's shapes.
    private static int GatherLoose(in Vector3 min, in Vector3 max, CollisionShape* dst, int n, int capacity)
    {
        if (++_looseStampNow == int.MaxValue)
        {
            new Span<int>(_looseStamp, _looseMax).Clear();
            _looseStampNow = 1;
        }
        LooseRange(min, max, out var x0, out var z0, out var x1, out var z1);
        for (var z = z0; z <= z1; z++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var c = z * _looseWidth + x;
                var list = _looseCells + c * _loosePerCell;
                for (int i = 0, count = _looseCellCount[c]; i < count; i++)
                {
                    var handle = list[i];
                    ref var s = ref _loose[handle];
                    if (_looseStamp[handle] == _looseStampNow || !BoxTrace.Overlaps(min, max, s.Min, s.Max)) continue;
                    _looseStamp[handle] = _looseStampNow;
                    if (n == capacity) return -1;
                    dst[n++] = s;
                }
            }
        }
        return n;
    }

    private static uint LooseContents(in Vector3 point, uint mask)
    {
        uint contents = 0;
        LooseRange(point, point, out var x, out var z, out _, out _);
        var c = z * _looseWidth + x;
        var list = _looseCells + c * _loosePerCell;
        for (var i = 0; i < _looseCellCount[c]; i++)
        {
            ref var s = ref _loose[list[i]];
            if ((s.Contents & mask) != 0 && BoxTrace.ContainsPoint(s, point)) contents |= s.Contents;
        }
        return contents;
    }
}
