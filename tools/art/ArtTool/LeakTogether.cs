//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The steps LeakRows prints are pasted into one call, so they are tried as that: each on what those told before it have made. One that
//  gives a plane a name already handed out, cuts faces another has cut or leaves more pieces than it does alone is held back. A border at a
//  fold mends nothing at rest: it is judged in the pose it is for, and so is every step after it. Steps that each part an island of
//  their own and leave all the others do together what each does alone: those are not done again.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class LeakRows
{
    private readonly Dictionary<string, Together> _together = new(StringComparer.OrdinalIgnoreCase);    // by the file they are done on
    private readonly Dictionary<Leak, string> _said = [];           // a row asked for again is the same row

    public sealed class Together(LeakMend start)
    {
        private const float Worth = 0.5f;                           // so much of what a step mends alone it has to mend after the others
        private const float Slight = 1e-6f;                         // m2

        // A plane that folds: which way its faces look there, by their numbers before the first step, and how much of it may stay off its light.
        private readonly record struct Fold(Dictionary<int, Vector3> Posed, float Most);

        private readonly List<string> _kept = [];
        private readonly List<Fold> _folds = [];                    // those the steps kept have mended
        private Steps _work = new(start.Mesh.Copy(), null);
        private LeakMend _now = start;
        public readonly HashSet<string> Names = new(StringComparer.Ordinal);
        public int Count => _kept.Count;
        private readonly List<string> _apart = [];                  // of those kept, all so far, that part an island of their own: not in _work yet
        private readonly HashSet<int> _parted = [];

        // What a step does by itself: how much is off its light then, how many islands there are, and the one island it parts, -1: it reaches others or moves numbers.
        public sealed record Alone(float Off, int Count, int Island);

        // null: it can't be done.
        public static Alone? Of(LeakMend start, string step, int island)
        {
            if (Done(new Steps(start.Mesh.Copy(), null), step) is not { } made) return null;
            var (was, now) = (start.Leaks.Of, made.Leaks.Of);
            var same = was.Length == now.Length && start.Mesh.Vertices.Count == made.Mesh.Vertices.Count;
            var (to, from) = (new int[start.Leaks.Count], new int[made.Leaks.Count]);
            Array.Fill(to, -1);
            Array.Fill(from, -1);
            for (var f = 0; same && f < was.Length; f++)
            {
                if (was[f] < 0 || now[f] < 0) { same = was[f] == now[f]; continue; }
                if (from[now[f]] < 0) from[now[f]] = was[f];
                if (was[f] != island && to[was[f]] < 0) to[was[f]] = now[f];
                same = from[now[f]] == was[f] && (was[f] == island || to[was[f]] == now[f]);
            }
            return new(made.OffAll(), made.Leaks.Count, same ? island : -1);
        }

        // posed: of a plane that folds, off: how much of it is off its light there. known: what it does alone, of one that doesn't fold.
        public bool Takes(string step, Dictionary<int, Vector3>? posed = null, float off = 0f, Alone? known = null)
        {
            if (posed == null && known is { Island: >= 0 } its && _apart.Count == _kept.Count && !_parted.Contains(its.Island))
            {
                if (start.OffAll() - its.Off < -Slight) return false;
                _kept.Add(step);
                _apart.Add(step);
                _parted.Add(its.Island);
                Names.UnionWith(System.Text.RegularExpressions.Regex.Matches(step, " to=([^ ;]+)").Select(m => m.Groups[1].Value));
                return true;
            }
            if (_apart.Count > 0 && _apart.Count == _kept.Count)
            {
                foreach (var kept in _apart) Do(_work, kept);
                _now = new LeakMend(_work.Mesh);
                _apart.Clear();
                Names.UnionWith(_now.Mesh.Faces.Select(f => f.Plane));
            }
            var one = new Steps(start.Mesh.Copy(), null);
            if (Done(one, step) is not { } alone) return false;
            // Its step was measured by its two halves; done it may leave a little more.
            Fold? fold = posed == null ? null : new Fold(posed, MathF.Max(off * 0.5f, Off(posed, one, alone)) + Slight);
            var mends = start.OffAll() - alone.OffAll();
            if (mends < -Slight) return false;
            var next = Done(_work, step);
            if (next == null || _now.OffAll() - next.OffAll() < mends * Worth - Slight || next.Leaks.Count - _now.Leaks.Count > alone.Leaks.Count - start.Leaks.Count
                || _folds.Append(fold ?? default).Any(f => f.Posed != null && Off(f.Posed, _work, next) > f.Most))
            {
                // What it did can't be taken back out of the steps: those kept are done anew.
                _work = new Steps(start.Mesh.Copy(), null);
                foreach (var kept in _kept) Do(_work, kept);
                return false;
            }
            _kept.Add(step);
            if (fold is { } mended) _folds.Add(mended);
            _now = next;
            Names.UnionWith(next.Mesh.Faces.Select(f => f.Plane));
            return true;
        }

        // How much of a plane is off its light in its pose, after these steps: a piece of a face looks as the face did.
        private static float Off(Dictionary<int, Vector3> posed, Steps work, LeakMend made)
        {
            var parts = new Dictionary<int, List<Vector3>>();
            var all = made.Mesh.Faces.ToArray();
            foreach (var (face, way) in posed)
            {
                int[] its = [.. work.Now(face).Where(f => made.Leaks.Of[f] >= 0)];
                var sizes = its.Select(f => Choice.Area(made.Mesh, all[f]).Length()).ToArray();
                var size = MathF.Max(sizes.Sum(), 1e-12f);
                for (var i = 0; i < its.Length; i++) (parts.TryGetValue(made.Leaks.Of[its[i]], out var there) ? there : parts[made.Leaks.Of[its[i]]] = []).Add(way * (sizes[i] / size));
            }
            return parts.Values.Sum(LeakMend.OffPosed);
        }

        private static LeakMend? Done(Steps work, string step)
        {
            try { Do(work, step); }
            catch (ArtException) { return null; }
            return new LeakMend(work.Mesh);
        }

        private static void Do(Steps work, string step)
        {
            foreach (var one in step.Split(';', StringSplitOptions.TrimEntries)) work.Do(one);
        }
    }
}
