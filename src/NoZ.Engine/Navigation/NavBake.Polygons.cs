//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The polygons of a bake's cells, as Recast makes them (one tile, one area): the cells parted
//  into regions grown across the floor from its middles outward (a watershed of how far each
//  cell is from an edge), each region's outline traced along its cells' sides and simplified to
//  within MaxError cells of them, its holes joined to it, and the outline cut into triangles
//  that are merged into convex polygons of up to NavMesh.MaxPolyVertices corners. Where two
//  regions meet their outlines are the same straight lines, so their polygons share whole edges
//  (portals); an edge left unmatched beside another region is joined by overlap as a fallback.
//

using System.Numerics;

namespace NoZ;

public static partial class NavBake
{
    private sealed partial class Grid
    {
        private const float MaxError = 1.3f;
        private const int MergeCells = 400;

        // Not in Recast, which has its detail mesh for heights: an outline is kept within this
        // of its cells' heights too (m), and triangles are merged only into polygons whose
        // corners are within it of one plane, so a polygon's corners say its heights (stairs
        // up to a terrace are polygons of their own, not one with the terrace).
        private const float HeightError = 0.35f;

        private struct OutlinePoint
        {
            public int X, Z;
            public float Y;
            public int Beside;      // what is beside the side from it to the next point: 0 nothing, a region, -1 a hole's bridge
            public bool AreaBorder; // ... and that region is of another area (simplified like a wall, as Recast's area edges)
        }

        private int[] _links = [];

        private int Link(int cell, int direction) => _links[cell * 4 + direction];
        private bool Usable(int cell) => cell >= 0 && Open[cell];

        // Areas (NavBakeGeometry.AddArea): cells of different areas never share a region, so
        // an area's floor gets polygons of its own (blocked and freed at run time). Without
        // areas every usable neighbour is joined, as before.
        private bool SameArea(int a, int b) => Area == null || Area[a] == Area[b];
        private bool Joined(int cell, int to) => Usable(to) && SameArea(cell, to);

        public void Polygons(List<Vector3[]> polygons, List<int> polygonAreas, List<(int, int, int, Vector3, Vector3)> portals, ref NavBakeStats stats)
        {
            var count = Count;
            if (count == 0) return;
            var start = System.Diagnostics.Stopwatch.GetTimestamp();

            _links = new int[count * 4];
            for (var cell = 0; cell < count; cell++)
                for (var d = 0; d < 4; d++)
                {
                    var to = Next[cell * 4 + d];
                    _links[cell * 4 + d] = to >= 0 && Open[to] ? to : -1;
                }

            var region = new int[count];
            var regions = Regions(region);
            stats.Regions = regions;
            stats.RegionsMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start = System.Diagnostics.Stopwatch.GetTimestamp();
            if (regions == 0) return;

            // ---- each region's outlines ----

            var outlines = new List<List<OutlinePoint>>?[regions + 1];
            var flags = new byte[count];
            for (var cell = 0; cell < count; cell++)
            {
                var own = region[cell];
                if (own <= 0 || !Usable(cell)) continue;
                var bits = 0;
                for (var d = 0; d < 4; d++)
                {
                    var to = Link(cell, d);
                    if (!Usable(to) || region[to] != own) bits |= 1 << d;
                }
                flags[cell] = (byte)bits;
            }

            var raw = new List<OutlinePoint>();
            for (var cell = 0; cell < count; cell++)
            {
                while (flags[cell] != 0)
                {
                    var direction = 0;
                    while ((flags[cell] & (1 << direction)) == 0) direction++;
                    raw.Clear();
                    Trace(cell, direction, flags, region, raw);
                    var simplified = Simplify(raw);
                    if (simplified.Count < 3) continue;
                    (outlines[region[cell]] ??= new List<List<OutlinePoint>>()).Add(simplified);
                }
            }

            // ---- the polygons of each region, their corners welded ----

            var corners = new List<OutlinePoint>();
            var cornersAt = new Dictionary<long, List<int>>();
            int Weld(OutlinePoint point)
            {
                var key = ((long)point.Z << 32) | (uint)point.X;
                if (!cornersAt.TryGetValue(key, out var at)) cornersAt[key] = at = new List<int>();
                foreach (var index in at)
                    if (MathF.Abs(corners[index].Y - point.Y) <= CellHeight * 2f) return index;
                at.Add(corners.Count);
                corners.Add(point);
                return corners.Count - 1;
            }

            var regionArea = new int[regions + 1];
            if (Area != null)
                for (var cell = 0; cell < count; cell++)
                    if (region[cell] > 0) regionArea[region[cell]] = Area[cell];

            var besides = new Dictionary<(int, int), int>();
            var made = new List<List<int>>();
            var madeArea = new List<int>();
            for (var id = 1; id <= regions; id++)
            {
                var these = outlines[id];
                if (these == null) continue;
                var outline = JoinHoles(these);
                var welded = new int[outline.Count];
                for (var i = 0; i < outline.Count; i++) welded[i] = Weld(outline[i]);
                for (var i = 0; i < outline.Count; i++)
                {
                    var next = welded[(i + 1) % outline.Count];
                    if (welded[i] != next) besides[(welded[i], next)] = outline[i].Beside;
                }

                var triangles = Triangulate(outline);
                var pieces = new List<List<int>>();
                for (var t = 0; t + 2 < triangles.Count; t += 3)
                {
                    int a = welded[triangles[t]], b = welded[triangles[t + 1]], c = welded[triangles[t + 2]];
                    if (a == b || b == c || a == c) continue;
                    pieces.Add(new List<int> { a, b, c });
                }
                MergePieces(pieces, corners, CellSize);
                made.AddRange(pieces);
                for (var i = 0; i < pieces.Count; i++) madeArea.Add(regionArea[id]);
            }

            // ---- polygons and their portals ----

            var edges = new Dictionary<(int, int), (int Polygon, int Edge)>();
            for (var p = 0; p < made.Count; p++)
            {
                var these = made[p];
                for (var e = 0; e < these.Count; e++) edges[(these[e], these[(e + 1) % these.Count])] = (p, e);
            }

            Vector3 Place(OutlinePoint point) => new(Origin.X + point.X * CellSize, point.Y, Origin.Z + point.Z * CellSize);
            var unmatched = new List<(int Polygon, int Edge)>();
            for (var p = 0; p < made.Count; p++)
            {
                var these = made[p];
                var vertices = new Vector3[these.Count];
                for (var i = 0; i < these.Count; i++) vertices[i] = Place(corners[these[i]]);
                polygons.Add(vertices);
                polygonAreas.Add(madeArea[p]);
                for (var e = 0; e < these.Count; e++)
                {
                    int a = these[e], b = these[(e + 1) % these.Count];
                    if (edges.TryGetValue((b, a), out var other) && other.Polygon != p)
                        portals.Add((p, other.Polygon, e, vertices[e], vertices[(e + 1) % these.Count]));
                    else if (besides.TryGetValue((a, b), out var beside) && beside > 0)
                        unmatched.Add((p, e));
                }
            }

            JoinUnmatched(polygons, unmatched, portals);
            stats.PolygonsMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        // Edges beside another region that found no edge of the same two corners: joined to the
        // edges they lie along (anti-parallel, within 5 cm, overlapping, about the same height),
        // as the polygons of neighbouring tiles are joined.
        private void JoinUnmatched(List<Vector3[]> polygons, List<(int Polygon, int Edge)> unmatched, List<(int, int, int, Vector3, Vector3)> portals)
        {
            const float apart = 0.05f;
            var climb = CellHeight * 8f;
            foreach (var (pa, ea) in unmatched)
            {
                var va = polygons[pa];
                Vector3 a0 = va[ea], a1 = va[(ea + 1) % va.Length];
                var along = new Vector3(a1.X - a0.X, 0f, a1.Z - a0.Z);
                var length = along.Length();
                if (length < 1e-4f) continue;
                along /= length;
                foreach (var (pb, eb) in unmatched)
                {
                    if (pb == pa) continue;
                    var vb = polygons[pb];
                    Vector3 b0 = vb[eb], b1 = vb[(eb + 1) % vb.Length];
                    if (FromLine(b0, a0, along) > apart || FromLine(b1, a0, along) > apart) continue;
                    float t0 = Vector3.Dot(Flat(b0 - a0), along), t1 = Vector3.Dot(Flat(b1 - a0), along);
                    if (t1 >= t0) continue;     // same direction: not across from it
                    var from = MathF.Max(0f, t1);
                    var until = MathF.Min(length, t0);
                    if (until - from < 0.05f) continue;
                    var s = Vector3.Lerp(a0, a1, from / length);
                    var e = Vector3.Lerp(a0, a1, until / length);
                    var mid = (from + until) * 0.5f;
                    var other = Vector3.Lerp(b0, b1, (t0 - mid) / (t0 - t1));
                    if (MathF.Abs(other.Y - (s.Y + e.Y) * 0.5f) > climb) continue;
                    portals.Add((pa, pb, ea, s, e));
                }
            }

            static Vector3 Flat(Vector3 v) => new(v.X, 0f, v.Z);
            static float FromLine(Vector3 point, Vector3 on, Vector3 along)
            {
                var offset = Flat(point - on);
                return (offset - along * Vector3.Dot(offset, along)).Length();
            }
        }

        // ---- regions ----

        // Recast's watershed: the distance of each cell from an edge, regions flooded from the
        // farthest cells inward and grown level by level as the water falls, small ones merged.
        private int Regions(int[] region)
        {
            var count = Count;
            var distance = new int[count];
            var most = DistanceField(distance);
            var since = new int[count];
            var inside = 0;
            for (var cell = 0; cell < count; cell++)
                if (Usable(cell)) inside++;
            if (inside == 0) return 0;

            var byLevel = new int[most + 2];
            for (var cell = 0; cell < count; cell++)
                if (Usable(cell)) byLevel[distance[cell]]++;
            var sorted = new int[inside];
            var at = new int[most + 2];
            for (int level = most, place = 0; level >= 0; level--)
            {
                at[level] = place;
                place += byLevel[level];
            }
            for (var cell = 0; cell < count; cell++)
                if (Usable(cell)) sorted[at[distance[cell]]++] = cell;

            var waiting = new List<int>();
            var stack = new Stack<int>();
            var changed = new List<(int Cell, int Region, int Since)>();
            var next = 1;
            var taken = 0;

            void Grow(int rounds)
            {
                for (var round = 0; rounds <= 0 || round < rounds; round++)
                {
                    changed.Clear();
                    foreach (var cell in waiting)
                    {
                        if (region[cell] != 0) continue;
                        int best = 0, nearest = int.MaxValue;
                        for (var d = 0; d < 4; d++)
                        {
                            var to = Link(cell, d);
                            if (!Joined(cell, to)) continue;
                            var theirs = region[to];
                            if (theirs <= 0 || since[to] + 2 >= nearest) continue;
                            (best, nearest) = (theirs, since[to] + 2);
                        }
                        if (best != 0) changed.Add((cell, best, nearest));
                    }
                    foreach (var (cell, theirs, far) in changed)
                    {
                        region[cell] = theirs;
                        since[cell] = far;
                    }
                    if (changed.Count == 0) break;
                    var kept = 0;
                    for (var i = 0; i < waiting.Count; i++)
                        if (region[waiting[i]] == 0) waiting[kept++] = waiting[i];
                    waiting.RemoveRange(kept, waiting.Count - kept);
                }
            }

            bool Flood(int startCell, int level, int id)
            {
                var floor = level >= 2 ? level - 2 : 0;
                stack.Clear();
                stack.Push(startCell);
                region[startCell] = id;
                since[startCell] = 0;
                var took = 0;
                while (stack.Count > 0)
                {
                    var cell = stack.Pop();
                    var other = false;
                    for (var d = 0; d < 4 && !other; d++)
                    {
                        var to = Link(cell, d);
                        if (!Joined(cell, to)) continue;
                        var theirs = region[to];
                        other = theirs != 0 && theirs != id;
                        if (other) break;
                        var diagonal = Link(to, (d + 1) & 3);
                        if (!Joined(cell, diagonal)) continue;
                        theirs = region[diagonal];
                        other = theirs != 0 && theirs != id;
                    }
                    if (other)
                    {
                        region[cell] = 0;
                        continue;
                    }
                    took++;
                    for (var d = 0; d < 4; d++)
                    {
                        var to = Link(cell, d);
                        if (!Joined(cell, to) || region[to] != 0 || distance[to] < floor) continue;
                        region[to] = id;
                        since[to] = 0;
                        stack.Push(to);
                    }
                }
                return took > 0;
            }

            for (var level = (most + 1) & ~1; level > 0;)
            {
                level = level >= 2 ? level - 2 : 0;
                while (taken < sorted.Length && distance[sorted[taken]] >= level) waiting.Add(sorted[taken++]);
                if (next > 1) Grow(8);
                foreach (var cell in waiting)
                    if (region[cell] == 0 && Flood(cell, level, next)) next++;
                var left = 0;
                for (var i = 0; i < waiting.Count; i++)
                    if (region[waiting[i]] == 0) waiting[left++] = waiting[i];
                waiting.RemoveRange(left, waiting.Count - left);
            }

            Grow(0);

            foreach (var cell in waiting)
            {
                if (region[cell] != 0) continue;
                stack.Clear();
                stack.Push(cell);
                region[cell] = next;
                while (stack.Count > 0)
                {
                    var from = stack.Pop();
                    for (var d = 0; d < 4; d++)
                    {
                        var to = Link(from, d);
                        if (!Joined(from, to) || region[to] != 0) continue;
                        region[to] = next;
                        stack.Push(to);
                    }
                }
                next++;
            }

            return MergeRegions(region, next - 1);
        }

        private int DistanceField(int[] distance)
        {
            const int far = 1 << 20;
            var count = Count;
            for (var cell = 0; cell < count; cell++)
            {
                if (!Usable(cell))
                {
                    distance[cell] = 0;
                    continue;
                }
                var joined = 0;
                for (var d = 0; d < 4; d++)
                    if (Joined(cell, Link(cell, d))) joined++;
                distance[cell] = joined == 4 ? far : 0;
            }

            void Nearer(int cell, int direction, int corner)
            {
                var beside = Link(cell, direction);
                if (!Joined(cell, beside)) return;
                if (distance[beside] + 2 < distance[cell]) distance[cell] = distance[beside] + 2;
                var across = Link(beside, corner);
                if (Joined(cell, across) && distance[across] + 3 < distance[cell]) distance[cell] = distance[across] + 3;
            }

            for (var cell = 0; cell < count; cell++)
            {
                if (!Usable(cell)) continue;
                Nearer(cell, 0, 3);
                Nearer(cell, 3, 2);
            }
            for (var cell = count - 1; cell >= 0; cell--)
            {
                if (!Usable(cell)) continue;
                Nearer(cell, 2, 1);
                Nearer(cell, 1, 0);
            }

            var blurred = new int[count];
            var most = 0;
            for (var cell = 0; cell < count; cell++)
            {
                var own = distance[cell];
                if (!Usable(cell) || own <= 2)
                {
                    blurred[cell] = own;
                    most = Math.Max(most, own);
                    continue;
                }
                var sum = own;
                for (var d = 0; d < 4; d++)
                {
                    var to = Link(cell, d);
                    if (!Joined(cell, to))
                    {
                        sum += own * 2;
                        continue;
                    }
                    sum += distance[to];
                    var across = Link(to, (d + 1) & 3);
                    sum += Joined(cell, across) ? distance[across] : own;
                }
                blurred[cell] = (sum + 5) / 9;
                most = Math.Max(most, blurred[cell]);
            }
            Array.Copy(blurred, distance, count);
            return most;
        }

        // Regions of fewer than MergeCells cells (or that touch no wall) merged into the smallest
        // region beside them, where that leaves no hole and the two are not over each other; then
        // numbered again from 1.
        private int MergeRegions(int[] region, int regions)
        {
            var count = Count;
            var sizes = new int[regions + 1];
            var firsts = new int[regions + 1];
            var into = new int[regions + 1];
            for (var id = 0; id <= regions; id++) into[id] = id;

            var over = new HashSet<long>();
            for (var column = 0; column < First.Length; column++)
            {
                int first = First[column], cells = Cells[column];
                for (var a = first; a < first + cells; a++)
                    for (var b = a + 1; b < first + cells; b++)
                    {
                        int ra = region[a], rb = region[b];
                        if (ra > 0 && rb > 0 && ra != rb) over.Add(((long)Math.Min(ra, rb) << 32) | (uint)Math.Max(ra, rb));
                    }
            }

            int Find(int id)
            {
                while (into[id] != id) id = into[id] = into[into[id]];
                return id;
            }

            bool Over(int a, int b) => over.Contains(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b));

            for (var pass = 0; pass < 64; pass++)
            {
                Array.Clear(sizes);
                Array.Fill(firsts, -1);
                for (var cell = 0; cell < count; cell++)
                {
                    var id = region[cell];
                    if (id <= 0) continue;
                    id = region[cell] = Find(id);
                    sizes[id]++;
                    if (firsts[id] < 0) firsts[id] = cell;
                }

                var besides = new List<int>?[regions + 1];
                for (var id = 1; id <= regions; id++)
                    if (firsts[id] >= 0) besides[id] = Besides(region, firsts[id]);

                var locked = new bool[regions + 1];
                var merged = 0;
                for (var id = 1; id <= regions; id++)
                {
                    var these = besides[id];
                    if (these == null || locked[id]) continue;
                    if (sizes[id] >= MergeCells && these.Contains(0)) continue;

                    var (best, smallest) = (0, int.MaxValue);
                    foreach (var other in these)
                    {
                        if (other <= 0 || other == id || locked[other] || besides[other] == null) continue;
                        if (!SameArea(firsts[id], firsts[other])) continue;
                        if (sizes[other] >= smallest) continue;
                        if (Times(these, other) != 1 || Times(besides[other]!, id) != 1 || Over(id, other)) continue;
                        (best, smallest) = (other, sizes[other]);
                    }
                    if (best == 0) continue;

                    into[id] = best;
                    locked[id] = locked[best] = true;
                    foreach (var pair in new List<long>(over))
                    {
                        int a = (int)(pair >> 32), b = (int)(pair & 0xffffffff);
                        if (a == id) over.Add(((long)Math.Min(best, b) << 32) | (uint)Math.Max(best, b));
                        if (b == id) over.Add(((long)Math.Min(best, a) << 32) | (uint)Math.Max(best, a));
                    }
                    merged++;
                }
                if (merged == 0) break;
            }

            var number = new int[regions + 1];
            var numbered = 0;
            for (var cell = 0; cell < count; cell++)
            {
                var id = region[cell];
                if (id <= 0) continue;
                id = Find(id);
                if (number[id] == 0) number[id] = ++numbered;
                region[cell] = number[id];
            }
            return numbered;
        }

        private static int Times(List<int> list, int value)
        {
            var times = 0;
            foreach (var item in list) if (item == value) times++;
            return times;
        }

        // What is beside a region along its outer outline, in order round it, each stretch once
        // (0: nothing walkable), from its first cell.
        private List<int> Besides(int[] region, int start)
        {
            var own = region[start];
            int Across(int cell, int direction)
            {
                var to = Link(cell, direction);
                return Usable(to) ? region[to] : 0;
            }

            var startDirection = 0;
            while (startDirection < 4 && Across(start, startDirection) == own) startDirection++;
            var list = new List<int>();
            if (startDirection == 4) return list;

            var (cell, direction) = (start, startDirection);
            var current = Across(cell, direction);
            list.Add(current);
            for (var guard = Count * 4 + 8; guard > 0; guard--)
            {
                var across = Across(cell, direction);
                if (across != own)
                {
                    if (across != current)
                    {
                        current = across;
                        list.Add(current);
                    }
                    direction = (direction + 1) & 3;
                }
                else
                {
                    cell = Link(cell, direction);
                    direction = (direction + 3) & 3;
                }
                if (cell == start && direction == startDirection) break;
            }
            if (list.Count > 1 && list[0] == list[^1]) list.RemoveAt(list.Count - 1);
            return list;
        }

        // ---- outlines ----

        // A region's outline traced from a side of a cell, the region kept to the right: a point
        // at the far end of each of its sides on the grid's lattice, and what is beside each side.
        private void Trace(int start, int startDirection, byte[] flags, int[] region, List<OutlinePoint> points)
        {
            var (cell, direction) = (start, startDirection);
            for (var guard = Count * 4 + 8; guard > 0; guard--)
            {
                if ((flags[cell] & (1 << direction)) != 0)
                {
                    int x = X[cell], z = Z[cell];
                    if (direction == 0) z++;
                    else if (direction == 1) (x, z) = (x + 1, z + 1);
                    else if (direction == 2) x++;

                    var to = Link(cell, direction);
                    var beside = Usable(to) ? region[to] : 0;
                    var areaBorder = beside != 0 && !SameArea(cell, to);
                    points.Add(new OutlinePoint { X = x, Z = z, Y = Corner(cell, direction, (direction + 1) & 3), Beside = beside, AreaBorder = areaBorder });
                    flags[cell] &= (byte)~(1 << direction);
                    direction = (direction + 1) & 3;
                }
                else
                {
                    cell = Link(cell, direction);
                    direction = (direction + 3) & 3;
                }
                if (cell == start && direction == startDirection) break;
            }

            // What each point says of the side before it, said of the side from it.
            if (points.Count == 0) return;
            var firstBeside = points[0].Beside;
            var firstBorder = points[0].AreaBorder;
            for (var i = 0; i < points.Count; i++)
            {
                var point = points[i];
                point.Beside = i + 1 < points.Count ? points[i + 1].Beside : firstBeside;
                point.AreaBorder = i + 1 < points.Count ? points[i + 1].AreaBorder : firstBorder;
                points[i] = point;
            }
        }

        // Kept where what is beside it changes, and along a wall the farthest point off the line
        // between two kept ones added until none is more than MaxError cells off. A stretch beside
        // another region is the straight line between its ends, which that region has too; one
        // beside a region of another area is refined like a wall (both sides alike: the stretch is
        // walked in the same order from either), so an area keeps its shape.
        private static List<OutlinePoint> Simplify(List<OutlinePoint> raw)
        {
            var n = raw.Count;
            var kept = new List<int>();
            var connected = false;
            foreach (var point in raw) connected |= point.Beside != 0;
            if (connected)
            {
                for (var i = 0; i < n; i++)
                    if (raw[(i + n - 1) % n].Beside != raw[i].Beside) kept.Add(i);
            }

            var everywhere = kept.Count < 2;
            if (everywhere)
            {
                kept.Clear();
                int low = 0, high = 0;
                for (var i = 1; i < n; i++)
                {
                    var p = raw[i];
                    if (p.X < raw[low].X || (p.X == raw[low].X && p.Z < raw[low].Z)) low = i;
                    if (p.X > raw[high].X || (p.X == raw[high].X && p.Z > raw[high].Z)) high = i;
                }
                if (low == high) return new List<OutlinePoint>();
                kept.Add(Math.Min(low, high));
                kept.Add(Math.Max(low, high));
            }

            const float most = MaxError * MaxError;
            for (var i = 0; i < kept.Count;)
            {
                int a = kept[i], b = kept[(i + 1) % kept.Count];
                if (everywhere || raw[a].Beside == 0 || raw[a].AreaBorder)
                {
                    OutlinePoint from = raw[a], to = raw[b];
                    int at, step, end;
                    if (to.X > from.X || (to.X == from.X && to.Z > from.Z)) (at, step, end) = ((a + 1) % n, 1, b);
                    else
                    {
                        (at, step, end) = ((b + n - 1) % n, n - 1, a);
                        (from, to) = (to, from);
                    }
                    var (farthest, off) = (-1, 0f);
                    var (highest, rise) = (-1, 0f);
                    for (; at != end; at = (at + step) % n)
                    {
                        var d = DistanceSquared(raw[at], from, to);
                        if (d > off) (farthest, off) = (at, d);
                        var h = MathF.Abs(raw[at].Y - HeightAlong(raw[at], from, to));
                        if (h > rise) (highest, rise) = (at, h);
                    }
                    if (farthest >= 0 && off > most)
                    {
                        kept.Insert(i + 1, farthest);
                        continue;
                    }
                    if (highest >= 0 && rise > HeightError)
                    {
                        kept.Insert(i + 1, highest);
                        continue;
                    }
                }
                i++;
            }

            var simplified = new List<OutlinePoint>(kept.Count);
            foreach (var i in kept) simplified.Add(raw[i]);
            for (var i = 0; i < simplified.Count && simplified.Count > 0;)
            {
                var next = simplified[(i + 1) % simplified.Count];
                if (simplified.Count > 1 && next.X == simplified[i].X && next.Z == simplified[i].Z) simplified.RemoveAt(i);
                else i++;
            }
            return simplified;
        }

        // The height of the line from a to b at the point's place along it.
        private static float HeightAlong(OutlinePoint point, OutlinePoint a, OutlinePoint b)
        {
            float dx = b.X - a.X, dz = b.Z - a.Z;
            var length = dx * dx + dz * dz;
            var t = length > 0f ? Math.Clamp(((point.X - a.X) * dx + (point.Z - a.Z) * dz) / length, 0f, 1f) : 0f;
            return a.Y + (b.Y - a.Y) * t;
        }

        private static float DistanceSquared(OutlinePoint point, OutlinePoint a, OutlinePoint b)
        {
            float dx = b.X - a.X, dz = b.Z - a.Z, px = point.X - a.X, pz = point.Z - a.Z;
            var length = dx * dx + dz * dz;
            var t = length > 0f ? Math.Clamp((px * dx + pz * dz) / length, 0f, 1f) : 0f;
            float ox = a.X + dx * t - point.X, oz = a.Z + dz * t - point.Z;
            return ox * ox + oz * oz;
        }

        // A region's outline with its holes joined to it, each by a side to the nearest point of
        // the outline it can be seen from (Recast's). The outline is the largest.
        private static List<OutlinePoint> JoinHoles(List<List<OutlinePoint>> these)
        {
            var outer = 0;
            for (var i = 1; i < these.Count; i++)
                if (Math.Abs(SignedArea(these[i])) > Math.Abs(SignedArea(these[outer]))) outer = i;
            var outline = these[outer];
            if (these.Count == 1) return outline;

            var holes = new List<List<OutlinePoint>>();
            for (var i = 0; i < these.Count; i++)
                if (i != outer) holes.Add(these[i]);

            static int Leftmost(List<OutlinePoint> hole)
            {
                var best = 0;
                for (var i = 1; i < hole.Count; i++)
                    if (hole[i].X < hole[best].X || (hole[i].X == hole[best].X && hole[i].Z < hole[best].Z)) best = i;
                return best;
            }

            holes.Sort((a, b) =>
            {
                OutlinePoint pa = a[Leftmost(a)], pb = b[Leftmost(b)];
                return pa.X != pb.X ? pa.X.CompareTo(pb.X) : pa.Z.CompareTo(pb.Z);
            });

            var candidates = new List<(int Index, long Distance)>();
            for (var h = 0; h < holes.Count; h++)
            {
                var hole = holes[h];
                var corner = Leftmost(hole);
                var joined = -1;
                for (var tries = 0; tries < hole.Count && joined < 0; tries++, corner = (corner + 1) % hole.Count)
                {
                    var p = hole[corner];
                    candidates.Clear();
                    for (var j = 0; j < outline.Count; j++)
                    {
                        if (!InCone(outline, j, p)) continue;
                        long dx = outline[j].X - p.X, dz = outline[j].Z - p.Z;
                        candidates.Add((j, dx * dx + dz * dz));
                    }
                    candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                    foreach (var (j, _) in candidates)
                    {
                        var q = outline[j];
                        var crosses = Crosses(p, q, outline);
                        for (var k = h; k < holes.Count && !crosses; k++) crosses = Crosses(p, q, holes[k]);
                        if (crosses) continue;
                        joined = j;
                        break;
                    }
                    if (joined >= 0) break;
                }
                if (joined < 0) continue;

                var merged = new List<OutlinePoint>(outline.Count + hole.Count + 2);
                for (var i = 0; i <= outline.Count; i++) merged.Add(outline[(joined + i) % outline.Count]);
                merged[^1] = merged[^1] with { Beside = -1 };
                for (var i = 0; i <= hole.Count; i++) merged.Add(hole[(corner + i) % hole.Count]);
                merged[^1] = merged[^1] with { Beside = -1 };
                outline = merged;
            }
            return outline;
        }

        private static long SignedArea(List<OutlinePoint> points)
        {
            long sum = 0;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i, i++) sum += (long)points[i].X * points[j].Z - (long)points[j].X * points[i].Z;
            return sum;
        }

        private static bool Crosses(OutlinePoint p, OutlinePoint q, List<OutlinePoint> outline)
        {
            for (var k = 0; k < outline.Count; k++)
            {
                OutlinePoint a = outline[k], b = outline[(k + 1) % outline.Count];
                if (Same(a, p) || Same(a, q) || Same(b, p) || Same(b, q)) continue;
                if (Intersect(p, q, a, b)) return true;
            }
            return false;
        }

        // ---- triangles and polygons ----

        // Ears cut off one at a time, the one whose new side is the shortest first (Recast's).
        private static List<int> Triangulate(List<OutlinePoint> outline)
        {
            var triangles = new List<int>();
            var left = new List<int>(outline.Count);
            for (var i = 0; i < outline.Count; i++) left.Add(i);
            var ear = new List<bool>(outline.Count);
            for (var i = 0; i < left.Count; i++) ear.Add(false);

            bool IsEar(int i, bool loose)
            {
                var n = left.Count;
                int before = left[(i + n - 1) % n], after = left[(i + 1) % n];
                return Diagonal(outline, left, (i + n - 1) % n, (i + 1) % n, loose) && !Same(outline[before], outline[after]);
            }

            for (var i = 0; i < left.Count; i++) ear[i] = IsEar(i, false);

            while (left.Count > 3)
            {
                var n = left.Count;
                var (best, shortest) = (-1, long.MaxValue);
                for (var loose = 0; loose < 2 && best < 0; loose++)
                {
                    for (var i = 0; i < n; i++)
                    {
                        if (loose == 0 ? !ear[i] : !IsEar(i, true)) continue;
                        OutlinePoint a = outline[left[(i + n - 1) % n]], b = outline[left[(i + 1) % n]];
                        long dx = b.X - a.X, dz = b.Z - a.Z;
                        if (dx * dx + dz * dz < shortest) (best, shortest) = (i, dx * dx + dz * dz);
                    }
                }

                if (best < 0)
                {
                    for (var i = 1; i + 1 < n; i++) { triangles.Add(left[0]); triangles.Add(left[i]); triangles.Add(left[i + 1]); }
                    return triangles;
                }

                triangles.Add(left[(best + n - 1) % n]);
                triangles.Add(left[best]);
                triangles.Add(left[(best + 1) % n]);
                left.RemoveAt(best);
                ear.RemoveAt(best);
                n--;
                var previous = (best + n - 1) % n;
                var following = best % n;
                ear[previous] = IsEar(previous, false);
                ear[following] = IsEar(following, false);
            }
            if (left.Count == 3) { triangles.Add(left[0]); triangles.Add(left[1]); triangles.Add(left[2]); }
            return triangles;
        }

        private static bool Diagonal(List<OutlinePoint> outline, List<int> left, int i, int j, bool loose)
        {
            var n = left.Count;
            OutlinePoint p = outline[left[i]], q = outline[left[j]];
            OutlinePoint before = outline[left[(i + n - 1) % n]], after = outline[left[(i + 1) % n]];
            var inCone = Area2(before, p, after) >= 0
                ? (loose ? Area2(p, q, before) >= 0 && Area2(q, p, after) >= 0 : Area2(p, q, before) > 0 && Area2(q, p, after) > 0)
                : !(Area2(p, q, after) >= 0 && Area2(q, p, before) >= 0);
            if (!inCone) return false;
            for (var k = 0; k < n; k++)
            {
                OutlinePoint a = outline[left[k]], b = outline[left[(k + 1) % n]];
                if (Same(a, p) || Same(a, q) || Same(b, p) || Same(b, q)) continue;
                if (loose ? IntersectProper(p, q, a, b) : Intersect(p, q, a, b)) return false;
            }
            return true;
        }

        private static bool InCone(List<OutlinePoint> outline, int j, OutlinePoint p)
        {
            var n = outline.Count;
            OutlinePoint at = outline[j], before = outline[(j + n - 1) % n], after = outline[(j + 1) % n];
            if (Area2(before, at, after) >= 0) return Area2(at, p, before) > 0 && Area2(p, at, after) > 0;
            return !(Area2(at, p, after) >= 0 && Area2(p, at, before) >= 0);
        }

        private static long Area2(OutlinePoint a, OutlinePoint b, OutlinePoint c) => (long)(c.X - a.X) * (b.Z - a.Z) - (long)(b.X - a.X) * (c.Z - a.Z);
        private static bool Same(OutlinePoint a, OutlinePoint b) => a.X == b.X && a.Z == b.Z;

        private static bool IntersectProper(OutlinePoint a, OutlinePoint b, OutlinePoint c, OutlinePoint d)
        {
            if (Area2(a, b, c) == 0 || Area2(a, b, d) == 0 || Area2(c, d, a) == 0 || Area2(c, d, b) == 0) return false;
            return (Area2(a, b, c) > 0) != (Area2(a, b, d) > 0) && (Area2(c, d, a) > 0) != (Area2(c, d, b) > 0);
        }

        private static bool Between(OutlinePoint a, OutlinePoint b, OutlinePoint c)
        {
            if (Area2(a, b, c) != 0) return false;
            if (a.X != b.X) return (a.X <= c.X && c.X <= b.X) || (a.X >= c.X && c.X >= b.X);
            return (a.Z <= c.Z && c.Z <= b.Z) || (a.Z >= c.Z && c.Z >= b.Z);
        }

        private static bool Intersect(OutlinePoint a, OutlinePoint b, OutlinePoint c, OutlinePoint d) =>
            IntersectProper(a, b, c, d) || Between(a, b, c) || Between(a, b, d) || Between(c, d, a) || Between(c, d, b);

        // Triangles merged into convex polygons: each time the two that share the longest side
        // and make a convex polygon of at most MaxPolyVertices corners together (Recast's).
        // Whether every corner of `other` is within HeightError of the plane through the first
        // three of `piece` (cells across, metres up).
        private static bool OnPlane(List<int> piece, List<int> other, List<OutlinePoint> corners, float cellSize)
        {
            OutlinePoint a = corners[piece[0]], b = corners[piece[1]], c = corners[piece[2]];
            var ab = new Vector3((b.X - a.X) * cellSize, b.Y - a.Y, (b.Z - a.Z) * cellSize);
            var ac = new Vector3((c.X - a.X) * cellSize, c.Y - a.Y, (c.Z - a.Z) * cellSize);
            var n = Vector3.Cross(ab, ac);
            if (MathF.Abs(n.Y) < 1e-6f) return true;
            foreach (var index in other)
            {
                var p = corners[index];
                var y = a.Y - (n.X * (p.X - a.X) * cellSize + n.Z * (p.Z - a.Z) * cellSize) / n.Y;
                if (MathF.Abs(p.Y - y) > HeightError) return false;
            }
            return true;
        }

        private static void MergePieces(List<List<int>> pieces, List<OutlinePoint> corners, float cellSize)
        {
            var sides = new Dictionary<(int, int), (int Piece, int Edge)>();
            while (pieces.Count > 1)
            {
                sides.Clear();
                for (var p = 0; p < pieces.Count; p++)
                {
                    var these = pieces[p];
                    for (var e = 0; e < these.Count; e++) sides[(these[e], these[(e + 1) % these.Count])] = (p, e);
                }

                var (best, bestA, bestB, edgeA, edgeB) = (0L, -1, -1, -1, -1);
                for (var p = 0; p < pieces.Count; p++)
                {
                    var a = pieces[p];
                    for (var e = 0; e < a.Count; e++)
                    {
                        if (!sides.TryGetValue((a[(e + 1) % a.Count], a[e]), out var other) || other.Piece <= p) continue;
                        var b = pieces[other.Piece];
                        if (a.Count + b.Count - 2 > NavMesh.MaxPolyVertices) continue;
                        if (!OnPlane(a, b, corners, cellSize) || !OnPlane(b, a, corners, cellSize)) continue;
                        int na = a.Count, nb = b.Count, eb = other.Edge;
                        if (Area2(corners[a[(e + na - 1) % na]], corners[a[e]], corners[b[(eb + 2) % nb]]) <= 0) continue;
                        if (Area2(corners[b[(eb + nb - 1) % nb]], corners[b[eb]], corners[a[(e + 2) % na]]) <= 0) continue;
                        OutlinePoint from = corners[a[e]], to = corners[a[(e + 1) % na]];
                        long dx = to.X - from.X, dz = to.Z - from.Z;
                        if (dx * dx + dz * dz <= best) continue;
                        (best, bestA, bestB, edgeA, edgeB) = (dx * dx + dz * dz, p, other.Piece, e, eb);
                    }
                }
                if (bestA < 0) return;

                var first = pieces[bestA];
                var second = pieces[bestB];
                var joined = new List<int>(first.Count + second.Count - 2);
                for (var i = 0; i < first.Count - 1; i++) joined.Add(first[(edgeA + 1 + i) % first.Count]);
                for (var i = 0; i < second.Count - 1; i++) joined.Add(second[(edgeB + 1 + i) % second.Count]);
                pieces[bestA] = joined;
                pieces.RemoveAt(bestB);
            }
        }

        // ---- heights ----

        // The height of a corner where cells meet: the mean of them where they are within a
        // slope's rise of each other, else the highest (Recast's corners).
        private float Meet(float own, float a, float b, float c)
        {
            var joined = SteepestRise + CellHeight;
            float sum = own, low = own, high = own;
            var count = 1;
            Span<float> others = [a, b, c];
            foreach (var other in others)
            {
                if (float.IsNaN(other)) continue;
                (sum, count) = (sum + other, count + 1);
                (low, high) = (MathF.Min(low, other), MathF.Max(high, other));
            }
            return high - low > joined ? high : sum / count;
        }

        private float HeightOf(int cell) => Usable(cell) ? Height[cell] : float.NaN;

        private float Corner(int cell, int one, int other)
        {
            int byOne = Link(cell, one), byOther = Link(cell, other);
            var across = Usable(byOne) ? Link(byOne, other) : -1;
            if (!Usable(across) && Usable(byOther)) across = Link(byOther, one);
            return Meet(Height[cell], HeightOf(byOne), HeightOf(byOther), HeightOf(across));
        }
    }
}
