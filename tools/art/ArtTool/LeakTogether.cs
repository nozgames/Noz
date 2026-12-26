//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The steps LeakRows prints are pasted into one call, so they are tried as that: each on what those told before it have made. One that
//  gives a plane a name already handed out, cuts faces another has cut or leaves more pieces than it does alone is held back.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class LeakRows
{
    private readonly Dictionary<string, Together> _together = new(StringComparer.OrdinalIgnoreCase);    // by the file they are done on
    private readonly Dictionary<Leak, string> _said = [];           // a row asked for again is the same row

    private sealed class Together(LeakMend start)
    {
        private const float Worth = 0.5f;                           // so much of what a step mends alone it has to mend after the others
        private const float Slight = 1e-6f;                         // m2

        private readonly List<string> _kept = [];
        private Steps _work = new(start.Mesh.Copy(), null);
        private LeakMend _now = start;
        public readonly HashSet<string> Names = new(StringComparer.Ordinal);
        public int Count => _kept.Count;

        public bool Takes(string step)
        {
            if (Done(new Steps(start.Mesh.Copy(), null), step) is not { } alone) return false;
            var mends = start.OffAll() - alone.OffAll();
            if (mends < -Slight) return false;
            var next = Done(_work, step);
            if (next == null || _now.OffAll() - next.OffAll() < mends * Worth - Slight || next.Leaks.Count - _now.Leaks.Count > alone.Leaks.Count - start.Leaks.Count)
            {
                // What it did can't be taken back out of the steps: those kept are done anew.
                _work = new Steps(start.Mesh.Copy(), null);
                foreach (var one in _kept) Do(_work, one);
                return false;
            }
            _kept.Add(step);
            _now = next;
            Names.UnionWith(next.Mesh.Faces.Select(f => f.Plane));
            return true;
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
