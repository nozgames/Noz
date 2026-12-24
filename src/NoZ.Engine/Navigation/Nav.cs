//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Questions asked of a NavMesh: the nearest polygon and point, the polygons of the shortest
//  way (A* over the polygons, the cost counted to where the straight line to the goal crosses
//  each portal), its corners (the funnel), whether a straight walk over the mesh is clear
//  (raycast), and a random point within a radius. None allocate: they use the mesh's scratch
//  arrays and the caller's buffers. Over a ledge by a drop link: Nav.Drops.cs.
//

using System.Numerics;

namespace NoZ;

public enum NavPathStatus : byte
{
    Failed,
    Complete,
    Partial,        // the goal can't be reached: the way goes to the reachable point nearest it
}

public static unsafe partial class Nav
{
    // What a drop link costs on top of its length (m): a way down the stairs that is not much
    // longer is taken rather than a jump off the ledge.
    public static float DropCost = 1.5f;
    public static bool UseDrops = true;     // false: drop links are left out (tests compare)

    // Seen from above with x right and z up: positive when b is to the left of a.
    public static float Cross2(in Vector3 a, in Vector3 b) => a.X * b.Z - a.Z * b.X;

    private static Vector3 Flat(in Vector3 v) => new(v.X, 0f, v.Z);

    // ------------------------------------------------------------------ nearest

    // Whether a point seen from above is over a polygon.
    public static bool IsOver(in NavMesh mesh, int poly, in Vector3 p)
    {
        ref var pl = ref mesh.Polys[poly];
        var v = mesh.Vertices + pl.FirstVertex;
        for (int i = 0, n = pl.VertexCount; i < n; i++)
        {
            var a = v[i];
            var b = v[i + 1 < n ? i + 1 : 0];
            if (Cross2(b - a, p - a) < -1e-5f) return false;
        }
        return true;
    }

    // The polygon's surface height under a point over it (its triangle fan).
    public static float HeightOver(in NavMesh mesh, int poly, in Vector3 p)
    {
        ref var pl = ref mesh.Polys[poly];
        var v = mesh.Vertices + pl.FirstVertex;
        for (var i = 1; i + 1 < pl.VertexCount; i++)
        {
            Vector3 a = v[0], b = v[i], c = v[i + 1];
            var area = Cross2(b - a, c - a);
            if (MathF.Abs(area) < 1e-8f) continue;
            var u = Cross2(b - p, c - p) / area;
            var w = Cross2(c - p, a - p) / area;
            var t = 1f - u - w;
            if (u < -1e-4f || w < -1e-4f || t < -1e-4f) continue;
            return a.Y * u + b.Y * w + c.Y * t;
        }
        return pl.Center.Y;
    }

    // The closest point of a polygon: straight above or below when over it, else on its
    // nearest edge.
    public static Vector3 ClosestPoint(in NavMesh mesh, int poly, in Vector3 p, out bool over)
    {
        over = IsOver(mesh, poly, p);
        if (over) return new Vector3(p.X, HeightOver(mesh, poly, p), p.Z);

        ref var pl = ref mesh.Polys[poly];
        var v = mesh.Vertices + pl.FirstVertex;
        var best = v[0];
        var bestDistance = float.MaxValue;
        for (int i = 0, n = pl.VertexCount; i < n; i++)
        {
            var a = v[i];
            var b = v[i + 1 < n ? i + 1 : 0];
            var edge = Flat(b - a);
            var lengthSq = edge.LengthSquared();
            var t = lengthSq < 1e-10f ? 0f : Math.Clamp(Vector3.Dot(Flat(p - a), edge) / lengthSq, 0f, 1f);
            var candidate = a + (b - a) * t;
            var d = Vector3.DistanceSquared(candidate, p);
            if (d >= bestDistance) continue;
            bestDistance = d;
            best = candidate;
        }
        return best;
    }

    // The polygon nearest a point within extents (half sizes: x and z across, y up and down),
    // -1 for none. island >= 0 takes only that island's polygons; skipBlocked leaves out the
    // Blocked ones.
    public static int FindNearestPoly(ref NavMesh mesh, in Vector3 p, in Vector3 extents, out Vector3 nearest, int island = -1, bool skipBlocked = false)
    {
        nearest = p;
        if (mesh.PolyCount == 0) return -1;
        var qmin = p - extents;
        var qmax = p + extents;
        if (qmax.X < mesh.Min.X || qmax.Z < mesh.Min.Z || qmin.X > mesh.Max.X || qmin.Z > mesh.Max.Z) return -1;

        if (++mesh.CurrentStamp == int.MaxValue)
        {
            new Span<int>(mesh.Stamp, mesh.PolyCount).Clear();
            mesh.CurrentStamp = 1;
        }
        var stamp = mesh.CurrentStamp;

        mesh.GridRange(qmin, qmax, out var x0, out var z0, out var x1, out var z1);
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var z = z0; z <= z1; z++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var s = z * mesh.GridWidth + x;
                for (int at = mesh.GridStart[s], end = mesh.GridStart[s + 1]; at < end; at++)
                {
                    var poly = mesh.GridPolys[at];
                    if (mesh.Stamp[poly] == stamp) continue;
                    mesh.Stamp[poly] = stamp;
                    ref var pl = ref mesh.Polys[poly];
                    if (pl.Max.X < qmin.X || pl.Min.X > qmax.X || pl.Max.Z < qmin.Z || pl.Min.Z > qmax.Z) continue;
                    if (pl.Max.Y < qmin.Y || pl.Min.Y > qmax.Y) continue;
                    if (island >= 0 && pl.Island != island) continue;
                    if (skipBlocked && (pl.Flags & NavPolyFlags.Blocked) != 0) continue;

                    var closest = ClosestPoint(mesh, poly, p, out _);
                    var dy = MathF.Abs(closest.Y - p.Y);
                    if (dy > extents.Y) continue;
                    var dx = closest.X - p.X;
                    var dz = closest.Z - p.Z;
                    if (MathF.Abs(dx) > extents.X || MathF.Abs(dz) > extents.Z) continue;
                    var d = dx * dx + dz * dz + dy * dy;
                    if (d >= bestDistance) continue;
                    bestDistance = d;
                    best = poly;
                    nearest = closest;
                }
            }
        }
        return best;
    }

    // ------------------------------------------------------------------ A*

    private static void BeginSearch(ref NavMesh mesh)
    {
        if (++mesh.CurrentMark == int.MaxValue)
        {
            new Span<int>(mesh.Mark, mesh.PolyCount).Clear();
            new Span<int>(mesh.Closed, mesh.PolyCount).Clear();
            mesh.CurrentMark = 1;
        }
    }

    private static void HeapUp(ref NavMesh mesh, int index)
    {
        var heap = mesh.Heap;
        var key = mesh.HeapKey;
        while (index > 0)
        {
            var parent = (index - 1) >> 1;
            if (key[parent] <= key[index]) break;
            (heap[parent], heap[index]) = (heap[index], heap[parent]);
            (key[parent], key[index]) = (key[index], key[parent]);
            mesh.HeapIndex[heap[parent]] = parent;
            mesh.HeapIndex[heap[index]] = index;
            index = parent;
        }
    }

    private static void HeapDown(ref NavMesh mesh, int index, int count)
    {
        var heap = mesh.Heap;
        var key = mesh.HeapKey;
        while (true)
        {
            var left = index * 2 + 1;
            if (left >= count) break;
            var smallest = left + 1 < count && key[left + 1] < key[left] ? left + 1 : left;
            if (key[index] <= key[smallest]) break;
            (heap[smallest], heap[index]) = (heap[index], heap[smallest]);
            (key[smallest], key[index]) = (key[index], key[smallest]);
            mesh.HeapIndex[heap[smallest]] = smallest;
            mesh.HeapIndex[heap[index]] = index;
            index = smallest;
        }
    }

    private static int HeapPop(ref NavMesh mesh, ref int count)
    {
        var top = mesh.Heap[0];
        count--;
        if (count > 0)
        {
            mesh.Heap[0] = mesh.Heap[count];
            mesh.HeapKey[0] = mesh.HeapKey[count];
            mesh.HeapIndex[mesh.Heap[0]] = 0;
            HeapDown(ref mesh, 0, count);
        }
        mesh.HeapIndex[top] = -1;
        return top;
    }

    // open: this search reached it before (it is in the heap, its key only gets smaller).
    private static void HeapPut(ref NavMesh mesh, int poly, float key, bool open, ref int count)
    {
        if (open && mesh.HeapIndex[poly] >= 0)
        {
            mesh.HeapKey[mesh.HeapIndex[poly]] = key;
            HeapUp(ref mesh, mesh.HeapIndex[poly]);
            return;
        }
        mesh.Heap[count] = poly;
        mesh.HeapKey[count] = key;
        mesh.HeapIndex[poly] = count;
        HeapUp(ref mesh, count);
        count++;
    }

    // Where a way from `at` toward `to` crosses the portal [from, until]: where the straight
    // line crosses it, else the end that makes the way shorter.
    private static Vector3 Through(in Vector3 from, in Vector3 until, in Vector3 at, in Vector3 to)
    {
        float ex = until.X - from.X, ez = until.Z - from.Z, lx = to.X - at.X, lz = to.Z - at.Z;
        var cross = ex * lz - ez * lx;
        if (MathF.Abs(cross) > 1e-9f)
        {
            var t = ((at.X - from.X) * lz - (at.Z - from.Z) * lx) / cross;
            var u = ((at.X - from.X) * ez - (at.Z - from.Z) * ex) / cross;
            if (t >= 0f && t <= 1f && u >= 0f && u <= 1f) return Vector3.Lerp(from, until, t);
        }
        return Vector3.Distance(at, from) + Vector3.Distance(from, to) <= Vector3.Distance(at, until) + Vector3.Distance(until, to) ? from : until;
    }

    // The polygons of the shortest way from startPoly (at start) to endPoly (at end), into path
    // (and pathLinks: the link from path[i] into path[i + 1], at i), at most maxPath of them from
    // the start. Blocked polygons are gone round. When the goal can't be reached the way ends
    // at the reached polygon nearest it (Partial) and reachedEnd is the point of it nearest end.
    // who goes: a drop with a body under all of it is gone round too (Nav.Drops.cs).
    public static NavPathStatus FindPath(ref NavMesh mesh, int startPoly, in Vector3 start, int endPoly, in Vector3 end,
        int* path, int* pathLinks, int maxPath, out int count, out Vector3 reachedEnd, NavDropper* who = null)
    {
        count = 0;
        reachedEnd = end;
        if (startPoly < 0 || startPoly >= mesh.PolyCount || maxPath <= 0) return NavPathStatus.Failed;

        BeginSearch(ref mesh);
        var mark = mesh.CurrentMark;
        var target = end;       // endPoly -1: no polygon there, the way goes as near as it can
        mesh.Mark[startPoly] = mark;
        mesh.Cost[startPoly] = 0f;
        mesh.Entry[startPoly] = start;
        mesh.Parent[startPoly] = -1;
        mesh.ParentLink[startPoly] = -1;
        mesh.Heap[0] = startPoly;
        mesh.HeapKey[0] = Vector3.Distance(start, target);
        mesh.HeapIndex[startPoly] = 0;
        var heapCount = 1;

        var nearest = startPoly;
        var nearestDistance = Vector3.Distance(start, target);
        var reached = false;
        while (heapCount > 0)
        {
            var current = HeapPop(ref mesh, ref heapCount);
            mesh.Closed[current] = mark;
            if (current == endPoly)
            {
                reached = true;
                break;
            }

            ref var pl = ref mesh.Polys[current];
            var at = mesh.Entry[current];
            for (var l = 0; l < pl.LinkCount; l++)
            {
                var linkIndex = pl.FirstLink + l;
                ref var link = ref mesh.Links[linkIndex];
                var to = link.To;
                if (mesh.Closed[to] == mark) continue;
                if ((mesh.Polys[to].Flags & NavPolyFlags.Blocked) != 0) continue;

                Vector3 through;
                var total = mesh.Cost[current];
                if ((link.Flags & NavLinkFlags.Drop) != 0)
                {
                    if (!UseDrops || (who != null && who->Shut == linkIndex)) continue;
                    if (!DropCrossing(mesh, linkIndex, at, target, who, out var over, out through)) continue;
                    total += Vector3.Distance(at, over) + DropReach(mesh);
                    if (who == null || who->Keep != linkIndex) total += DropCost;
                }
                else
                {
                    through = Through(link.From, link.Until, at, target);
                    total += Vector3.Distance(at, through);
                }
                var open = mesh.Mark[to] == mark;
                if (open && mesh.Cost[to] <= total) continue;

                mesh.Mark[to] = mark;
                mesh.Cost[to] = total;
                mesh.Entry[to] = through;
                mesh.Parent[to] = current;
                mesh.ParentLink[to] = linkIndex;
                var left = Vector3.Distance(through, target);
                if (left < nearestDistance)
                {
                    nearestDistance = left;
                    nearest = to;
                }

                HeapPut(ref mesh, to, total + left, open, ref heapCount);
            }
        }

        var last = reached ? endPoly : nearest;
        if (!reached) reachedEnd = ClosestPoint(mesh, last, target, out _);

        // Back from the end into the scratch, then the first maxPath of them in order.
        var n = 0;
        for (var at = last; at >= 0 && n < mesh.PolyCount; at = mesh.Parent[at]) mesh.Scratch[n++] = at;
        count = Math.Min(n, maxPath);
        for (var i = 0; i < count; i++)
        {
            var poly = mesh.Scratch[n - 1 - i];
            path[i] = poly;
            if (pathLinks != null && i + 1 < n) pathLinks[i] = mesh.ParentLink[mesh.Scratch[n - 2 - i]];
        }
        if (pathLinks != null && count > 0) pathLinks[count - 1] = -1;
        return reached ? NavPathStatus.Complete : NavPathStatus.Partial;
    }

    // ------------------------------------------------------------------ outward

    // The polygons that can be walked to from startPoly (at start), the nearest first: begun here, then one
    // a call of NextOutward (entry: where the way comes into it, distance: how long the way there is, the
    // nearest point of each portal after the last: never shorter than StringPull's, a fifth longer on a
    // winding way), false when there are no more. No path looked for between the calls: they share the scratch.
    public static void BeginOutward(ref NavMesh mesh, int startPoly, in Vector3 start)
    {
        mesh.OutwardCount = 0;
        if (startPoly < 0 || startPoly >= mesh.PolyCount) return;
        BeginSearch(ref mesh);
        mesh.Mark[startPoly] = mesh.CurrentMark;
        mesh.Cost[startPoly] = 0f;
        mesh.Entry[startPoly] = start;
        HeapPut(ref mesh, startPoly, 0f, false, ref mesh.OutwardCount);
    }

    public static bool NextOutward(ref NavMesh mesh, out int poly, out Vector3 entry, out float distance)
    {
        poly = -1;
        entry = default;
        distance = 0f;
        if (mesh.OutwardCount == 0) return false;
        var mark = mesh.CurrentMark;
        poly = HeapPop(ref mesh, ref mesh.OutwardCount);
        mesh.Closed[poly] = mark;
        entry = mesh.Entry[poly];
        distance = mesh.Cost[poly];
        ref var pl = ref mesh.Polys[poly];
        for (var l = 0; l < pl.LinkCount; l++)
        {
            ref var link = ref mesh.Links[pl.FirstLink + l];
            var to = link.To;
            if (mesh.Closed[to] == mark || (mesh.Polys[to].Flags & NavPolyFlags.Blocked) != 0) continue;
            var drop = (link.Flags & NavLinkFlags.Drop) != 0;
            if (drop && !UseDrops) continue;
            var side = Flat(link.Until - link.From);
            var length = side.LengthSquared();
            var t = length > 0f ? Math.Clamp(Vector3.Dot(Flat(entry - link.From), side) / length, 0f, 1f) : 0f;
            var through = Vector3.Lerp(link.From, link.Until, t);
            var total = distance + Vector3.Distance(entry, through) + (drop ? DropCost : 0f);
            var open = mesh.Mark[to] == mark;
            if (open && mesh.Cost[to] <= total) continue;
            mesh.Mark[to] = mark;
            mesh.Cost[to] = total;
            mesh.Entry[to] = through;
            HeapPut(ref mesh, to, total, open, ref mesh.OutwardCount);
        }
        return true;
    }

    // ------------------------------------------------------------------ funnel

    private static bool OnEdge(in Vector3 point, in NavLink link)
    {
        var along = Flat(link.Until - link.From);
        var length = along.LengthSquared();
        var t = length > 0f ? Math.Clamp(Vector3.Dot(Flat(point - link.From), along) / length, 0f, 1f) : 0f;
        return (Flat(point - link.From) - along * t).LengthSquared() < 1e-6f;
    }

    private static bool Same(in Vector3 a, in Vector3 b) => (a - b).LengthSquared() < 1e-8f;

    public const int MaxFunnelLinks = 512;

    // The corners of the way from `from` to `to` through the portals links[0 .. linkCount)
    // (link indices; -1 ends the list early), pulled tight (the funnel): the turns, then
    // `to`, into corners (not `from`), at most maxCorners. Returns how many. At a drop link the
    // way is cut: the point it goes over the ledge and the floor beside it are corners too, and
    // who goes may have to go over a little to the side (Nav.Drops.cs).
    public static int StringPull(in NavMesh mesh, in Vector3 from, in Vector3 to, int* links, int linkCount, Vector3* corners, int maxCorners, NavDropper* who = null)
    {
        if (who != null) who->Blocked = false;
        if (maxCorners <= 0) return 0;
        var drops = stackalloc int[MaxDropsPulled];
        int dropCount = 0, end = 0;
        for (; end < linkCount && links[end] >= 0; end++)
            if ((mesh.Links[links[end]].Flags & NavLinkFlags.Drop) != 0 && dropCount < MaxDropsPulled) drops[dropCount++] = end;
        return dropCount == 0
            ? Funnel(mesh, from, to, links, end, corners, maxCorners)
            : PullOverDrops(mesh, from, to, links, end, drops, dropCount, corners, maxCorners, who);
    }

    private static int Funnel(in NavMesh mesh, in Vector3 from, in Vector3 to, int* links, int linkCount, Vector3* corners, int maxCorners)
    {
        if (maxCorners <= 0) return 0;
        var first = 0;
        var end = 0;
        while (end < linkCount && end < MaxFunnelLinks && links[end] >= 0) end++;
        while (first < end && OnEdge(from, mesh.Links[links[first]])) first++;
        while (end > first && OnEdge(to, mesh.Links[links[end - 1]])) end--;

        var portals = end - first + 1;
        var lefts = stackalloc Vector3[portals];
        var rights = stackalloc Vector3[portals];
        var walker = from;
        for (var k = first; k < end; k++)
        {
            ref var link = ref mesh.Links[links[k]];
            var middle = (link.From + link.Until) * 0.5f;
            var leftIsFrom = Cross2(Flat(middle - walker), Flat(link.From - walker)) > 0f;
            lefts[k - first] = leftIsFrom ? link.From : link.Until;
            rights[k - first] = leftIsFrom ? link.Until : link.From;
            walker = middle;
        }
        lefts[portals - 1] = to;
        rights[portals - 1] = to;

        var count = 0;
        Vector3 apex = from, left = from, right = from;
        int apexAt = 0, leftAt = 0, rightAt = 0;
        for (var i = 0; i < portals; i++)
        {
            Vector3 newLeft = lefts[i], newRight = rights[i];
            if (Cross2(Flat(right - apex), Flat(newRight - apex)) >= 0f)
            {
                if (Same(apex, right) || Cross2(Flat(left - apex), Flat(newRight - apex)) < 0f)
                {
                    right = newRight;
                    rightAt = i;
                }
                else
                {
                    corners[count++] = left;
                    if (count >= maxCorners) return count;
                    apex = right = left;
                    apexAt = rightAt = leftAt;
                    i = apexAt;
                    continue;
                }
            }
            if (Cross2(Flat(left - apex), Flat(newLeft - apex)) <= 0f)
            {
                if (Same(apex, left) || Cross2(Flat(right - apex), Flat(newLeft - apex)) > 0f)
                {
                    left = newLeft;
                    leftAt = i;
                }
                else
                {
                    corners[count++] = right;
                    if (count >= maxCorners) return count;
                    apex = left = right;
                    apexAt = leftAt = rightAt;
                    i = apexAt;
                }
            }
        }
        if (count == 0 || !Same(corners[count - 1], to)) corners[count++] = to;
        return count;
    }

    // ------------------------------------------------------------------ raycast

    // The polygon a walk goes into across an edge at a point of it: joined there through that
    // edge (walking: not a drop), not the one it came from, not blocked; -1 where none is.
    private static int ThroughEdge(in NavMesh mesh, int poly, int edge, in Vector3 crossing, int previous)
    {
        ref var pl = ref mesh.Polys[poly];
        for (var l = 0; l < pl.LinkCount; l++)
        {
            ref var link = ref mesh.Links[pl.FirstLink + l];
            if (link.Edge != edge || link.To == previous || (link.Flags & NavLinkFlags.Drop) != 0 || (mesh.Polys[link.To].Flags & NavPolyFlags.Blocked) != 0) continue;
            var part = Flat(link.Until - link.From);
            var t = part.LengthSquared() < 1e-10f ? 0f : Vector3.Dot(Flat(crossing - link.From), part) / part.LengthSquared();
            if (t >= -0.01f && t <= 1.01f) return link.To;
        }
        return -1;
    }

    // Walks straight over the mesh from `from` (on startPoly) toward `to`. True when an edge of
    // the mesh is in the way: hitFraction is how far along it stops. False when clear: endPoly
    // is the polygon `to` is over.
    public static bool Raycast(in NavMesh mesh, int startPoly, in Vector3 from, in Vector3 to, out float hitFraction, out int endPoly)
    {
        hitFraction = 0f;
        endPoly = startPoly;
        if (startPoly < 0) return true;
        var along = Flat(to - from);
        var length = along.Length();
        if (length < 1e-5f)
        {
            hitFraction = 1f;
            return false;
        }

        var current = startPoly;
        var previous = -1;
        var travelled = 0f;
        for (var step = 0; step <= mesh.PolyCount; step++)
        {
            ref var pl = ref mesh.Polys[current];
            var v = mesh.Vertices + pl.FirstVertex;
            var exit = -1;
            var exitAt = float.MaxValue;
            var next = -1;
            for (int e = 0, n = pl.VertexCount; e < n; e++)
            {
                var a = v[e];
                var b = v[e + 1 < n ? e + 1 : 0];
                var side = Flat(b - a);
                var facing = Cross2(along, side);
                if (facing <= 1e-8f) continue;
                var t = Cross2(Flat(a - from), side) / facing;
                var s = Cross2(Flat(a - from), along) / facing;
                if (t * length < travelled - 1e-4f || s < -1e-4f || s > 1f + 1e-4f) continue;
                var at = MathF.Max(t, travelled / length);
                var tied = exit >= 0 && MathF.Abs(at - exitAt) * length <= 1e-4f;
                if (at >= exitAt && !tied) continue;
                var through = ThroughEdge(mesh, current, e, from + (to - from) * at, previous);
                if (tied && (next >= 0 || through < 0)) continue;
                (exit, exitAt, next) = (e, at, through);
            }

            if (exit < 0 || exitAt >= 1f)
            {
                hitFraction = 1f;
                endPoly = current;
                return false;
            }
            if (next < 0)
            {
                hitFraction = exitAt;
                endPoly = current;
                return true;
            }
            travelled = exitAt * length;
            previous = current;
            current = next;
        }
        endPoly = current;
        hitFraction = 1f;
        return false;
    }

    // ------------------------------------------------------------------ random point

    public static float Random(ref uint seed)
    {
        var s = seed == 0 ? 0x9E3779B9u : seed;
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        seed = s;
        return (s & 0xFFFFFF) / (float)0x1000000;
    }

    // A random point of the mesh within radius of center (seen from above), on polygons joined
    // to startPoly (not blocked); polygons are picked by their area. False when none is found.
    public static bool RandomPointAround(ref NavMesh mesh, int startPoly, in Vector3 center, float radius, ref uint seed, out Vector3 point)
    {
        point = center;
        if (startPoly < 0 || startPoly >= mesh.PolyCount) return false;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            BeginSearch(ref mesh);
            var mark = mesh.CurrentMark;
            var queue = mesh.Scratch;
            int head = 0, tail = 0;
            queue[tail++] = startPoly;
            mesh.Mark[startPoly] = mark;
            var picked = -1;
            var areaSum = 0f;
            while (head < tail)
            {
                var poly = queue[head++];
                ref var pl = ref mesh.Polys[poly];
                areaSum += pl.Area;
                if (Random(ref seed) * areaSum <= pl.Area) picked = poly;
                for (var l = 0; l < pl.LinkCount; l++)
                {
                    var to = mesh.Links[pl.FirstLink + l].To;
                    if (mesh.Mark[to] == mark || (mesh.Polys[to].Flags & NavPolyFlags.Blocked) != 0) continue;
                    ref var tp = ref mesh.Polys[to];
                    var dx = MathF.Max(0f, MathF.Max(tp.Min.X - center.X, center.X - tp.Max.X));
                    var dz = MathF.Max(0f, MathF.Max(tp.Min.Z - center.Z, center.Z - tp.Max.Z));
                    if (dx * dx + dz * dz > radius * radius) continue;
                    mesh.Mark[to] = mark;
                    if (tail < mesh.PolyCount) queue[tail++] = to;
                }
            }
            if (picked < 0) return false;

            // A point of the disc over one of the polygons reached: even over the ground in it.
            for (var tries = 0; tries < 24; tries++)
            {
                var angle = Random(ref seed) * MathF.Tau;
                var distance = MathF.Sqrt(Random(ref seed)) * radius;
                var at = new Vector3(center.X + MathF.Cos(angle) * distance, center.Y, center.Z + MathF.Sin(angle) * distance);
                mesh.GridRange(at, at, out var gx, out var gz, out _, out _);
                var square = gz * mesh.GridWidth + gx;
                for (int g = mesh.GridStart[square], end = mesh.GridStart[square + 1]; g < end; g++)
                {
                    var poly = mesh.GridPolys[g];
                    if (mesh.Mark[poly] != mark || !IsOver(mesh, poly, at)) continue;
                    point = new Vector3(at.X, HeightOver(mesh, poly, at), at.Z);
                    return true;
                }
            }

            // A point in the polygon: a fan triangle by area, then a point in it.
            ref var chosen = ref mesh.Polys[picked];
            var v = mesh.Vertices + chosen.FirstVertex;
            var r = Random(ref seed) * chosen.Area * 2f;
            var tri = 1;
            for (; tri + 1 < chosen.VertexCount; tri++)
            {
                var a2 = Cross2(v[tri] - v[0], v[tri + 1] - v[0]);
                if (r <= a2) break;
                r -= a2;
            }
            tri = Math.Min(tri, chosen.VertexCount - 2);
            var s = Random(ref seed);
            var t = Random(ref seed);
            if (s + t > 1f) { s = 1f - s; t = 1f - t; }
            var p = v[0] + (v[tri] - v[0]) * s + (v[tri + 1] - v[0]) * t;
            if (Flat(p - center).LengthSquared() <= radius * radius)
            {
                point = p;
                return true;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ helpers

    // The length of the way over the mesh between two points (feet), the straight remainder
    // added where the goal can't be reached; float.MaxValue when either point is off the mesh.
    public static float PathDistance(ref NavMesh mesh, in Vector3 from, in Vector3 to, in Vector3 extents)
    {
        var a = FindNearestPoly(ref mesh, from, extents, out var start);
        if (a < 0) return float.MaxValue;
        var b = FindNearestPoly(ref mesh, to, extents, out var end, mesh.Polys[a].Island);
        if (b < 0) b = FindNearestPoly(ref mesh, to, extents * 4f, out end, mesh.Polys[a].Island);
        if (b < 0) return float.MaxValue;
        const int max = 256;
        var path = stackalloc int[max];
        var links = stackalloc int[max];
        var status = FindPath(ref mesh, a, start, b, end, path, links, max, out var count, out var reached);
        if (status == NavPathStatus.Failed) return float.MaxValue;
        var corners = stackalloc Vector3[64];
        var n = StringPull(mesh, start, reached, links, count - 1, corners, 64);
        var length = 0f;
        var at = start;
        for (var i = 0; i < n; i++)
        {
            length += Vector3.Distance(at, corners[i]);
            at = corners[i];
        }
        return length + Vector3.Distance(at, to);
    }
}
