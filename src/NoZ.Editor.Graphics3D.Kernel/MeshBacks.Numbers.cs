//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What every view showed of a mesh (Seeing) as numbers, with the mesh it was seen of, for who keeps it in a file: read again, it is
//  what the next state of that mesh is held against (MeshBacks.Again), in another program too.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshBacks
{
    public sealed partial class Seeing
    {
        public int[] ToNumbers()
        {
            var all = new List<int>();
            void Add<T>(T[] of) where T : unmanaged
            {
                var ints = MemoryMarshal.Cast<T, int>(of.AsSpan());
                all.Add(of.Length);
                all.AddRange(ints);
            }
            Add(Of._positions);
            Add(Of._corners);
            Add(Of._faces);
            Add<int>([.. Frames.Select(f => f != null ? 1 : 0)]);
            Add<Frame>([.. Frames.Select(f => f ?? default)]);
            // Not as they lie in memory: there are gaps.
            Add<int>([.. Backs.Select(b => b.Length)]);
            Add<long>([.. Backs.SelectMany(b => b).SelectMany(b => new long[] { b.Face, b.Pixels, b.X, b.Y, b.Depth })]);
            Add(Fronts);
            Add(Sighted);
            return [.. all];
        }

        // sights: those it was looked at from, as Find was told.
        public static Seeing FromNumbers(int[] numbers, IReadOnlyList<Sight> sights)
        {
            var at = 0;
            T[] Next<T>() where T : unmanaged
            {
                var of = new T[numbers[at++]];
                var ints = MemoryMarshal.Cast<T, int>(of.AsSpan());
                numbers.AsSpan(at, ints.Length).CopyTo(ints);
                at += ints.Length;
                return of;
            }
            var its = new MeshBacks(Next<Vector3>(), Next<int>(), Next<int>());
            var (seen, frames, counts, sums) = (Next<int>(), Next<Frame>(), Next<int>(), Next<long>());
            var (backs, first) = (new BackSum[counts.Length][], 0);
            for (var v = 0; v < backs.Length; first += counts[v++])
            {
                backs[v] = new BackSum[counts[v]];
                for (var i = 0; i < backs[v].Length; i++)
                    if (sums.AsSpan((first + i) * 5, 5) is var b) backs[v][i] = new BackSum((int)b[0], (int)b[1], b[2], b[3], b[4]);
            }
            return new Seeing { Of = its, Eyes = EyesOf(sights), Frames = [.. frames.Select((f, v) => seen[v] != 0 ? f : (Frame?)null)], Backs = backs, Fronts = Next<long>(), Sighted = Next<long>() };
        }
    }

    // All sides a search looks from.
    private static Vector3[] EyesOf(IReadOnlyList<Sight> sights) => [.. Views, .. sights.Select(s => s.From)];
}
