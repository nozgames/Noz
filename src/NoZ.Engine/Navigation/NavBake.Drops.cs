//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Drop links (bake step 5, AgentMaxDrop > 0): one-way links off a ledge down onto the floor
//  below it, so a way from a platform to the floor beside it can step off the edge instead of
//  going round by the stairs. Not in Recast (whose off-mesh links are placed by hand); like
//  Unity's generated drop-down links.
//
//  Found on the bake's cells, before erosion: a cell with no floor joined to it on one side
//  (a ledge) whose neighbouring column has a floor lower by more than the climb and at most
//  AgentMaxDrop, with nothing in that column between it and the agent's height above the ledge
//  (no wall, railing or monsterclip in the way), and no floor of its own near the ledge's level.
//  The ledge cell's open polygon is the nearest one inward of it (erosion took the ledge itself),
//  the landing's the nearest one outward of the column below. The ledge cells of one polygon's
//  edge that land on one polygon, side by side, become one link through that part of the edge less
//  the agent's radius at either end, if that is at least MinDropWidth long (an agent at the edge
//  steps straight out over it, NavCrowd). A cell missing between them (a post on the ledge, a beam
//  out from it) makes two. Links are added after the walking ones of each polygon; islands
//  stay as walking joins them.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

public static unsafe partial class NavBake
{
    public const float MinDropWidth = 0.4f;
    private const float CellsApart = 1.6f;      // ledge cells further apart along the edge than this have one missing between them (side by side on an edge at 45 degrees: 1.4)

    private static void AddDropLinks(Grid grid, ref NavMesh mesh, in NavBakeSettings settings, int step, int room)
    {
        if (mesh.PolyCount == 0) return;
        var maxDrop = (int)MathF.Ceiling(settings.AgentMaxDrop / grid.CellHeight);
        var radius = settings.AgentRadius > 0f ? settings.AgentRadius : 0.45f;
        var cell = grid.CellSize;
        var search = new Vector3(cell * 2f, grid.CellHeight * 4f, cell * 2f);

        // (upper polygon, its edge, lower polygon): its ledge cells, as fractions along the edge.
        var drops = new Dictionary<(int, int, int), List<float>>();
        for (var u = 0; u < grid.Count; u++)
        {
            var level = grid.Level[u];
            for (var d = 0; d < 4; d++)
            {
                if (grid.Next[u * 4 + d] >= 0) continue;
                int dx = d == 0 ? -1 : d == 2 ? 1 : 0, dz = d == 1 ? 1 : d == 3 ? -1 : 0;
                int x = grid.X[u] + dx, z = grid.Z[u] + dz;
                if ((uint)x >= (uint)grid.Width || (uint)z >= (uint)grid.Depth) continue;

                // The floor below: the highest one more than a step down and within the drop;
                // none near the ledge's own level (a floor there, or a solid top: not a ledge).
                var column = z * grid.Width + x;
                var below = -1;
                var blocked = false;
                for (int c = grid.First[column], end = c + grid.Cells[column]; c < end; c++)
                {
                    var other = grid.Level[c];
                    if (other >= level - step) { if (other <= level + room) blocked = true; continue; }
                    if (level - other > maxDrop) continue;
                    if (below < 0 || other > grid.Level[below]) below = c;
                }
                if (blocked || below < 0) continue;
                if (grid.Ceiling[below] < level + room) continue;       // something over the drop

                var direction = new Vector3(dx, 0f, dz);
                var ledge = new Vector3(grid.Origin.X + (grid.X[u] + 0.5f) * cell, grid.Height[u], grid.Origin.Z + (grid.Z[u] + 0.5f) * cell);
                var landing = new Vector3(grid.Origin.X + (x + 0.5f) * cell, grid.Height[below], grid.Origin.Z + (z + 0.5f) * cell);

                var upper = Nav.FindNearestPoly(ref mesh, ledge - direction * radius, search, out var on);
                if (upper < 0) continue;
                var lower = Nav.FindNearestPoly(ref mesh, landing + direction * radius, search, out var at);
                if (lower < 0 || lower == upper || on.Y - at.Y < (step + 0.5f) * grid.CellHeight) continue;

                var edge = FacingEdge(ref mesh, upper, on, direction, out var t);
                if (edge < 0 || WalkedThrough(ref mesh, upper, edge, on)) continue;
                var key = (upper, edge, lower);
                if (!drops.TryGetValue(key, out var cells)) drops[key] = cells = [];
                cells.Add(t);
            }
        }

        // The links: each polygon's walking ones, then its drops.
        var added = new List<NavLink>[mesh.PolyCount];
        foreach (var ((upper, edge, lower), cells) in drops)
        {
            ref var pl = ref mesh.Polys[upper];
            var a = mesh.Vertices[pl.FirstVertex + edge];
            var b = mesh.Vertices[pl.FirstVertex + (edge + 1) % pl.VertexCount];
            var length = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            // A ledge cell stands for the cell's width of the edge; the agent's middle crosses it
            // a radius in from either end, so all of its width goes over where it is clear.
            if (length < 1e-4f) continue;
            cells.Sort();
            for (int first = 0, i = 1; i <= cells.Count; i++)
            {
                if (i < cells.Count && (cells[i] - cells[i - 1]) * length < cell * CellsApart) continue;
                var from = MathF.Max(0f, cells[first] - cell * 0.5f / length) + radius / length;
                var until = MathF.Min(1f, cells[i - 1] + cell * 0.5f / length) - radius / length;
                first = i;
                if ((until - from) * length < MinDropWidth) continue;
                (added[upper] ??= []).Add(new NavLink
                {
                    To = lower,
                    Edge = edge,
                    From = Vector3.Lerp(a, b, from),
                    Until = Vector3.Lerp(a, b, until),
                    Flags = NavLinkFlags.Drop,
                });
            }
        }

        var dropCount = 0;
        foreach (var list in added) dropCount += list?.Count ?? 0;
        if (dropCount == 0) return;
        var links = (NavLink*)NativeMemory.Alloc((nuint)(mesh.LinkCount + dropCount), (nuint)sizeof(NavLink));
        var next = 0;
        for (var p = 0; p < mesh.PolyCount; p++)
        {
            ref var pl = ref mesh.Polys[p];
            var first = next;
            for (var l = 0; l < pl.LinkCount; l++) links[next++] = mesh.Links[pl.FirstLink + l];
            if (added[p] != null)
                foreach (var link in added[p]) links[next++] = link;
            pl.FirstLink = first;
            pl.LinkCount = next - first;
        }
        NativeMemory.Free(mesh.Links);
        mesh.Links = links;
        mesh.LinkCount = next;
        mesh.DropLinkCount = dropCount;
    }

    // The edge of a polygon nearest a point of it that faces outward along direction (seen from
    // above), and where along it the point is (0..1); -1 for none.
    private static int FacingEdge(ref NavMesh mesh, int poly, in Vector3 point, in Vector3 direction, out float t)
    {
        t = 0f;
        ref var pl = ref mesh.Polys[poly];
        var v = mesh.Vertices + pl.FirstVertex;
        var best = -1;
        var bestDistance = float.MaxValue;
        for (int e = 0, n = pl.VertexCount; e < n; e++)
        {
            var a = v[e];
            var b = v[e + 1 < n ? e + 1 : 0];
            var along = new Vector2(b.X - a.X, b.Z - a.Z);
            var length = along.Length();
            if (length < 1e-4f) continue;
            // Corners go round with the inside on the left: outward is to the right.
            var outward = new Vector2(along.Y, -along.X) / length;
            if (outward.X * direction.X + outward.Y * direction.Z < 0.7f) continue;
            var s = Math.Clamp(((point.X - a.X) * along.X + (point.Z - a.Z) * along.Y) / (length * length), 0f, 1f);
            var distance = new Vector2(a.X + along.X * s - point.X, a.Z + along.Y * s - point.Z).Length();
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = e;
            t = s;
        }
        return bestDistance < 1f ? best : -1;
    }

    // Whether a walking link already goes through that edge by the point.
    private static bool WalkedThrough(ref NavMesh mesh, int poly, int edge, in Vector3 point)
    {
        ref var pl = ref mesh.Polys[poly];
        for (var l = 0; l < pl.LinkCount; l++)
        {
            ref var link = ref mesh.Links[pl.FirstLink + l];
            if (link.Edge != edge) continue;
            var along = new Vector2(link.Until.X - link.From.X, link.Until.Z - link.From.Z);
            var length2 = along.LengthSquared();
            var s = length2 > 1e-8f ? ((point.X - link.From.X) * along.X + (point.Z - link.From.Z) * along.Y) / length2 : 0f;
            if (s > -0.05f && s < 1.05f) return true;
        }
        return false;
    }
}
