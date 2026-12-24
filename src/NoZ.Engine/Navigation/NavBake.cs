//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Bakes a NavMesh from triangle geometry the way Recast does (THIRD-PARTY.md), as one tile with no border:
//
//    1. voxels   every triangle is cut into the columns of a grid (CellSize across, CellHeight
//                up) as the stretch of height it fills there (a span); a span's top can be
//                stood on where its triangle is no steeper than AgentMaxSlope. Solids are
//                filled from their lowest face to their highest per column.
//    2. floors   the top of a walkable span with AgentHeight of room above it is a cell; cells
//                of neighbouring columns within AgentClimb of each other are joined.
//    3. erosion  cells nearer to an edge than AgentRadius are taken away, so an agent's middle
//                can be anywhere on what is left; pieces smaller than MinRegionArea are dropped.
//    4. polygons (NavBake.Polygons.cs) watershed regions, their outlines traced and simplified,
//                cut into triangles and merged into convex polygons of up to six corners, and
//                the portals where polygons share an edge.
//    5. drops    (NavBake.Drops.cs, AgentMaxDrop > 0) one-way links off ledges to the floor
//                below, where an agent can walk off and land.
//
//  Load time only: it allocates freely (managed arrays and lists), the result is native.
//

using System.Diagnostics;
using System.Numerics;

namespace NoZ;

public static partial class NavBake
{
    private const int HighestLevel = 1 << 20;
    private const long MostColumns = 8_000_000;

    private struct Span
    {
        public int Min, Max;
        public float Top;           // the real height of the top (Max is it in cells, rounded up)
        public bool Walkable;
        public int Above;           // the next span up in the column, -1 for none
    }

    // The spans of every column, lowest first, chained through one array (Recast's heightfield).
    private sealed class Field
    {
        public float CellSize, CellHeight, MinNormalY;
        public Vector3 Origin, Size;
        public int Width, Depth, Step;

        public int[] Lowest = [];
        public Span[] Spans = new Span[1024];
        private int _used, _unused = -1;
        public readonly List<int> Touched = new();

        public int SpanCount => _used;

        public void Allocate()
        {
            Lowest = new int[Width * Depth];
            Array.Fill(Lowest, -1);
        }

        // Forgets what was laid (a solid's own field, between solids).
        public void Clear()
        {
            foreach (var c in Touched) Lowest[c] = -1;
            Touched.Clear();
            _used = 0;
            _unused = -1;
        }

        private readonly Vector3[] _a = new Vector3[12], _b = new Vector3[12];
        private readonly Vector3[] _row = new Vector3[12], _rowRest = new Vector3[12], _cell = new Vector3[12];

        public void AddTriangle(in Vector3 a, in Vector3 b, in Vector3 c, bool canWalk = true)
        {
            var normal = Vector3.Cross(b - a, c - a);
            var length = normal.Length();
            var walkable = canWalk && length > 1e-12f && normal.Y / length >= MinNormalY - 1e-4f;
            Lay(a - Origin, b - Origin, c - Origin, walkable);
        }

        // Cuts the triangle into its part in each row of the grid, each of those into its part
        // in each column, and adds what each part spans in height.
        private void Lay(Vector3 a, Vector3 b, Vector3 c, bool walkable)
        {
            var min = Vector3.Min(a, Vector3.Min(b, c));
            var max = Vector3.Max(a, Vector3.Max(b, c));
            if (max.X < 0f || max.Y < 0f || max.Z < 0f || min.X > Size.X || min.Y > Size.Y || min.Z > Size.Z) return;

            var z0 = Math.Clamp((int)MathF.Floor(min.Z / CellSize), -1, Depth - 1);
            var z1 = Math.Clamp((int)MathF.Floor(max.Z / CellSize), 0, Depth - 1);

            // A level triangle spans the same height in every cell it reaches.
            var level = min.Y == max.Y;
            var levelSpan = level ? Reach(min.Y, max.Y, walkable) : default;

            var current = _a;
            var rest = _b;
            current[0] = a;
            current[1] = b;
            current[2] = c;
            var count = 3;
            for (var z = z0; z <= z1 && count >= 3; z++)
            {
                Divide(current, count, _row, out var inRow, rest, out count, (z + 1) * CellSize, 2);
                (current, rest) = (rest, current);
                if (inRow < 3 || z < 0) continue;

                float rowMin = _row[0].X, rowMax = rowMin;
                for (var i = 1; i < inRow; i++)
                {
                    rowMin = MathF.Min(rowMin, _row[i].X);
                    rowMax = MathF.Max(rowMax, _row[i].X);
                }

                var x0 = (int)MathF.Floor(rowMin / CellSize);
                var x1 = (int)MathF.Floor(rowMax / CellSize);
                if (x1 < 0 || x0 >= Width) continue;
                x0 = Math.Clamp(x0, -1, Width - 1);
                x1 = Math.Clamp(x1, 0, Width - 1);

                if (level)
                {
                    for (var x = Math.Max(x0, 0); x <= x1; x++)
                        if (rowMin < (x + 1) * CellSize && rowMax > x * CellSize) Add(x, z, levelSpan);
                    continue;
                }

                Vector3[] from = _row, left = _rowRest;
                var remaining = inRow;
                for (var x = x0; x <= x1 && remaining >= 3; x++)
                {
                    Divide(from, remaining, _cell, out var inCell, left, out remaining, (x + 1) * CellSize, 0);
                    (from, left) = (left, from);
                    if (inCell < 3 || x < 0) continue;

                    float low = _cell[0].Y, high = low;
                    for (var i = 1; i < inCell; i++)
                    {
                        low = MathF.Min(low, _cell[i].Y);
                        high = MathF.Max(high, _cell[i].Y);
                    }
                    if (high < 0f || low > Size.Y) continue;
                    Add(x, z, Reach(low, high, walkable));
                }
            }
        }

        public Span Reach(float low, float high, bool walkable)
        {
            var bottom = Math.Clamp((int)MathF.Floor(MathF.Max(low, 0f) / CellHeight), 0, HighestLevel);
            var top = Math.Clamp((int)MathF.Ceiling(MathF.Min(high, Size.Y) / CellHeight), bottom + 1, HighestLevel + 1);
            return new Span { Min = bottom, Max = top, Top = MathF.Min(high, Size.Y), Walkable = walkable, Above = -1 };
        }

        private static float Axis(in Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        // Cuts a convex polygon in two along a line across one axis.
        private static void Divide(Vector3[] polygon, int count, Vector3[] before, out int beforeCount, Vector3[] after, out int afterCount, float at, int axis)
        {
            Span<float> side = stackalloc float[12];
            for (var i = 0; i < count; i++) side[i] = at - Axis(polygon[i], axis);

            int m = 0, n = 0;
            for (int i = 0, j = count - 1; i < count; j = i, i++)
            {
                if (side[j] >= 0f != side[i] >= 0f)
                {
                    var crossing = polygon[j] + (polygon[i] - polygon[j]) * (side[j] / (side[j] - side[i]));
                    before[m++] = crossing;
                    after[n++] = crossing;
                    if (side[i] > 0f) before[m++] = polygon[i];
                    else if (side[i] < 0f) after[n++] = polygon[i];
                }
                else
                {
                    if (side[i] >= 0f)
                    {
                        before[m++] = polygon[i];
                        if (side[i] != 0f) continue;
                    }
                    after[n++] = polygon[i];
                }
            }
            beforeCount = m;
            afterCount = n;
        }

        // Adds a span to its column, as one with the spans it touches: whether it can be stood
        // on is said by the one whose top is higher, or by either when the tops are within a step.
        public void Add(int x, int z, Span span)
        {
            var column = z * Width + x;
            var at = Lowest[column];
            if (at < 0) Touched.Add(column);
            var below = -1;
            while (at >= 0)
            {
                var other = Spans[at];
                if (other.Min > span.Max) break;
                if (other.Max < span.Min)
                {
                    below = at;
                    at = other.Above;
                    continue;
                }

                if (Math.Abs(other.Max - span.Max) <= Step) span.Walkable |= other.Walkable;
                else if (other.Max > span.Max) span.Walkable = other.Walkable;
                span.Min = Math.Min(span.Min, other.Min);
                span.Max = Math.Max(span.Max, other.Max);
                span.Top = MathF.Max(span.Top, other.Top);

                if (below < 0) Lowest[column] = other.Above;
                else Spans[below].Above = other.Above;
                Spans[at].Above = _unused;
                _unused = at;
                at = other.Above;
            }

            int place;
            if (_unused >= 0)
            {
                place = _unused;
                _unused = Spans[place].Above;
            }
            else
            {
                if (_used == Spans.Length) Array.Resize(ref Spans, _used * 2);
                place = _used++;
            }

            span.Above = at;
            Spans[place] = span;
            if (below < 0) Lowest[column] = place;
            else Spans[below].Above = place;
        }
    }

    // The bake's cells (walkable floors): their columns, heights, room above and the cell
    // walked to toward -x, +z, +x and -z (Next, four a cell, -1 for none).
    private sealed partial class Grid
    {
        public int Width, Depth;
        public float CellSize, CellHeight, SteepestRise;
        public Vector3 Origin;
        public int[] First = [], Cells = [];    // per column z * Width + x
        public int[] X = [], Z = [], Level = [], Ceiling = [];
        public float[] Height = [];
        public bool[] Open = [];
        public int[] Next = [];
        public int[]? Area;                     // per cell its area id (NavBakeGeometry.AddArea), null: none
        public int Count => X.Length;
    }

    public static bool Build(NavBakeGeometry geometry, in NavBakeSettings settingsIn, out NavMesh mesh)
    {
        var total = Stopwatch.GetTimestamp();
        var settings = settingsIn;
        mesh = default;
        var stats = new NavBakeStats { Triangles = geometry.TriangleCount, Solids = geometry.Solids.Count };

        // Bounds of everything.
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in geometry.Loose) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        foreach (var v in geometry.Blocking) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        foreach (var s in geometry.Solids)
            foreach (var v in s) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        if (min.X > max.X)
        {
            Log.Warning("NavBake: no geometry");
            return false;
        }

        var radius = settings.AgentRadius > 0f ? settings.AgentRadius : 0.45f;
        var height = settings.AgentHeight > 0f ? settings.AgentHeight : 1.9f;
        var cellSize = MathF.Max(settings.CellSize > 0f ? settings.CellSize : radius / 3f, 0.02f);
        var size = max - min;
        while ((long)MathF.Ceiling(size.X / cellSize) * (long)MathF.Ceiling(size.Z / cellSize) > MostColumns)
            cellSize *= 1.25f;
        if (cellSize != (settings.CellSize > 0f ? settings.CellSize : radius / 3f))
            Log.Warning($"NavBake: geometry {size.X:0} x {size.Z:0} m is large; cell size raised to {cellSize:0.000} m");
        settings.CellSize = cellSize;
        var cellHeight = settings.CellHeight > 0f ? MathF.Min(settings.CellHeight, cellSize) : cellSize * 0.5f;
        settings.CellHeight = cellHeight;
        var minNormalY = MathF.Cos(Math.Clamp(settings.AgentMaxSlope, 0f, 89f) * (MathF.PI / 180f));

        // A little room round it all, and above the highest top for its room.
        min -= new Vector3(cellSize, cellHeight * 2f, cellSize);
        max += new Vector3(cellSize, height + cellHeight * 2f, cellSize);
        size = max - min;

        var field = new Field
        {
            CellSize = cellSize,
            CellHeight = cellHeight,
            MinNormalY = minNormalY,
            Origin = min,
            Size = size,
            Width = Math.Max(1, (int)MathF.Ceiling(size.X / cellSize)),
            Depth = Math.Max(1, (int)MathF.Ceiling(size.Z / cellSize)),
            Step = (int)MathF.Floor(MathF.Max(0f, settings.AgentClimb) / cellHeight + 1e-3f),
        };
        field.Allocate();
        var room = Math.Max(1, (int)MathF.Ceiling(height / cellHeight - 1e-3f));
        var margin = (int)MathF.Ceiling(radius / cellSize - 1e-3f);

        // ---- 1. voxels ----

        var start = Stopwatch.GetTimestamp();
        var loose = geometry.Loose;
        for (var i = 0; i + 2 < loose.Count; i += 3)
            field.AddTriangle(loose[i], loose[i + 1], loose[i + 2]);
        var blocking = geometry.Blocking;
        for (var i = 0; i + 2 < blocking.Count; i += 3)
            field.AddTriangle(blocking[i], blocking[i + 1], blocking[i + 2], canWalk: false);

        if (geometry.Solids.Count > 0)
        {
            var shell = new Field
            {
                CellSize = cellSize, CellHeight = cellHeight, MinNormalY = minNormalY, Origin = min, Size = size,
                Width = field.Width, Depth = field.Depth, Step = field.Step,
            };
            shell.Allocate();
            for (var s = 0; s < geometry.Solids.Count; s++)
            {
                var solid = geometry.Solids[s];
                var canWalk = geometry.SolidWalkable[s];
                shell.Clear();
                for (var i = 0; i + 2 < solid.Length; i += 3)
                    shell.AddTriangle(solid[i], solid[i + 1], solid[i + 2]);
                foreach (var column in shell.Touched)
                {
                    var lowest = shell.Spans[shell.Lowest[column]];
                    var highest = lowest;
                    while (highest.Above >= 0) highest = shell.Spans[highest.Above];
                    field.Add(column % field.Width, column / field.Width,
                        new Span { Min = lowest.Min, Max = highest.Max, Top = highest.Top, Walkable = canWalk && highest.Walkable, Above = -1 });
                }
            }
        }
        stats.VoxelMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        stats.Columns = field.Touched.Count;
        stats.Spans = field.SpanCount;
        stats.GridWidth = field.Width;
        stats.GridDepth = field.Depth;

        // ---- 2. floors ----

        start = Stopwatch.GetTimestamp();
        var grid = Floors(field, room);
        grid.SteepestRise = cellSize * MathF.Sqrt(MathF.Max(0f, 1f - minNormalY * minNormalY)) / MathF.Max(minNormalY, 1e-3f);
        JoinCells(grid, Math.Max(1, field.Step), room);
        StepsForTheBody(grid, Math.Max(1, field.Step), margin);

        // ---- 3. erosion, small pieces ----

        Erode(grid, margin);
        var smallest = settings.MinRegionArea / (cellSize * cellSize);
        if (smallest > 1f) DropSmallPieces(grid, smallest);
        stats.Cells = grid.Count;
        for (var c = 0; c < grid.Count; c++) if (grid.Open[c]) stats.OpenCells++;
        stats.CellsMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        // ---- 4. polygons ----

        if (geometry.Areas.Count > 0) MarkAreas(grid, geometry, settings.AgentClimb);

        var polygons = new List<Vector3[]>();
        var polygonAreas = new List<int>();
        var portals = new List<(int, int, int, Vector3, Vector3)>();
        grid.Polygons(polygons, polygonAreas, portals, ref stats);

        mesh = NavMesh.Create(polygons, portals, settings, polygonAreas);
        if (settings.AgentMaxDrop > 0f) AddDropLinks(grid, ref mesh, settings, Math.Max(1, field.Step), room);
        stats.TotalMs = Stopwatch.GetElapsedTime(total).TotalMilliseconds;
        mesh.Stats = stats;
        return true;
    }

    // Each cell whose middle is inside an area's box seen from above, with its floor from a climb
    // below the box's bottom up to its top, takes the area's id (the last area added wins).
    private static void MarkAreas(Grid grid, NavBakeGeometry geometry, float climb)
    {
        grid.Area = new int[grid.Count];
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var x = grid.Origin.X + (grid.X[cell] + 0.5f) * grid.CellSize;
            var z = grid.Origin.Z + (grid.Z[cell] + 0.5f) * grid.CellSize;
            var y = grid.Height[cell];
            foreach (var (min, max, id) in geometry.Areas)
                if (x >= min.X && x <= max.X && z >= min.Z && z <= max.Z && y >= min.Y - climb && y <= max.Y)
                    grid.Area[cell] = id;
        }
    }

    // The floors of every column, lowest first: the top of a span that can be stood on (or a
    // low thing on a floor within a step of it: a kerb) with the room above it.
    private static Grid Floors(Field field, int room)
    {
        var columns = field.Width * field.Depth;
        var grid = new Grid
        {
            Width = field.Width,
            Depth = field.Depth,
            CellSize = field.CellSize,
            CellHeight = field.CellHeight,
            Origin = field.Origin,
            First = new int[columns],
            Cells = new int[columns],
        };

        var xs = new List<int>();
        var zs = new List<int>();
        var levels = new List<int>();
        var ceilings = new List<int>();
        var heights = new List<float>();
        var spans = field.Spans;
        for (var column = 0; column < columns; column++)
        {
            grid.First[column] = xs.Count;
            var belowWalkable = false;
            var belowMax = 0;
            for (var at = field.Lowest[column]; at >= 0; at = spans[at].Above)
            {
                var span = spans[at];
                var walkable = span.Walkable;
                if (!walkable && belowWalkable && span.Max - belowMax <= field.Step)
                    walkable = true;
                belowWalkable = span.Walkable;
                belowMax = span.Max;

                var ceiling = span.Above >= 0 ? spans[span.Above].Min : int.MaxValue;
                if (!walkable || ceiling - span.Max < room) continue;

                xs.Add(column % field.Width);
                zs.Add(column / field.Width);
                levels.Add(span.Max);
                ceilings.Add(ceiling);
                heights.Add(field.Origin.Y + span.Top);
            }
            grid.Cells[column] = xs.Count - grid.First[column];
        }

        grid.X = xs.ToArray();
        grid.Z = zs.ToArray();
        grid.Level = levels.ToArray();
        grid.Ceiling = ceilings.ToArray();
        grid.Height = heights.ToArray();
        grid.Open = new bool[grid.X.Length];
        Array.Fill(grid.Open, true);
        grid.Next = new int[grid.X.Length * 4];
        Array.Fill(grid.Next, -1);
        return grid;
    }

    // For each cell, the floor beside it in each direction that can be walked to: within a step
    // of its level, with room for the agent between the two.
    private static void JoinCells(Grid grid, int step, int room)
    {
        for (var cell = 0; cell < grid.Count; cell++)
        {
            int cx = grid.X[cell], cz = grid.Z[cell], level = grid.Level[cell], ceiling = grid.Ceiling[cell];
            for (var direction = 0; direction < 4; direction++)
            {
                var x = cx + (direction == 0 ? -1 : direction == 2 ? 1 : 0);
                var z = cz + (direction == 1 ? 1 : direction == 3 ? -1 : 0);
                if ((uint)x >= (uint)grid.Width || (uint)z >= (uint)grid.Depth) continue;
                var column = z * grid.Width + x;
                for (int other = grid.First[column], end = other + grid.Cells[column]; other < end; other++)
                {
                    var otherLevel = grid.Level[other];
                    if (Math.Abs(otherLevel - level) > step) continue;
                    if (Math.Min(ceiling, grid.Ceiling[other]) - Math.Max(level, otherLevel) < room) continue;
                    grid.Next[cell * 4 + direction] = other;
                    break;
                }
            }
        }
    }

    // Not in Recast (whose agent is a point that climbs any step within the climb): a step up
    // is only joined where the floor across the whole width of the agent beyond it is within
    // the climb too. Coming at a staircase from its side, a point can step onto the first step
    // but a body as wide as the agent stands against the second as well (the Husk's box did).
    // Unjoined both ways.
    private static void StepsForTheBody(Grid grid, int step, int halfWidth)
    {
        if (halfWidth <= 0) return;
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var level = grid.Level[cell];
            for (var direction = 0; direction < 4; direction++)
            {
                var other = grid.Next[cell * 4 + direction];
                if (other < 0 || grid.Level[other] <= level) continue;
                int px = direction is 1 or 3 ? 1 : 0, pz = direction is 0 or 2 ? 1 : 0;
                var blocked = false;
                for (var k = -halfWidth; k <= halfWidth && !blocked; k++)
                {
                    if (k == 0) continue;
                    int x = grid.X[other] + k * px, z = grid.Z[other] + k * pz;
                    if ((uint)x >= (uint)grid.Width || (uint)z >= (uint)grid.Depth) continue;
                    var column = z * grid.Width + x;
                    for (int c = grid.First[column], end = c + grid.Cells[column]; c < end; c++)
                    {
                        var rise = grid.Level[c] - level;
                        if (rise > step && rise <= step * 2) { blocked = true; break; }
                    }
                }
                if (!blocked) continue;
                grid.Next[cell * 4 + direction] = -1;
                var back = (direction + 2) & 3;
                if (grid.Next[other * 4 + back] == cell) grid.Next[other * 4 + back] = -1;
            }
        }
    }

    // How far each cell is from the nearest edge, in half cells (2 to the next cell, 3 across a
    // corner), forward over the grid then back; cells within the agent's radius are closed.
    private static void Erode(Grid grid, int margin)
    {
        if (margin <= 0) return;
        var count = grid.Count;
        var next = grid.Next;
        var distance = new byte[count];
        for (var cell = 0; cell < count; cell++)
        {
            var joined = 0;
            for (var d = 0; d < 4; d++) if (next[cell * 4 + d] >= 0) joined++;
            distance[cell] = joined == 4 ? (byte)255 : (byte)0;
        }

        void Nearer(int cell, int direction, int corner)
        {
            var beside = next[cell * 4 + direction];
            if (beside < 0) return;
            if (distance[beside] + 2 < distance[cell]) distance[cell] = (byte)(distance[beside] + 2);
            var across = next[beside * 4 + corner];
            if (across >= 0 && distance[across] + 3 < distance[cell]) distance[cell] = (byte)(distance[across] + 3);
        }

        for (var cell = 0; cell < count; cell++)
        {
            Nearer(cell, 0, 3);
            Nearer(cell, 3, 2);
        }
        for (var cell = count - 1; cell >= 0; cell--)
        {
            Nearer(cell, 2, 1);
            Nearer(cell, 1, 0);
        }
        for (var cell = 0; cell < count; cell++)
            if (distance[cell] < margin * 2) grid.Open[cell] = false;
    }

    private static void DropSmallPieces(Grid grid, float smallest)
    {
        var count = grid.Count;
        var seen = new bool[count];
        var piece = new int[Math.Max(1, count)];
        for (var start = 0; start < count; start++)
        {
            if (!grid.Open[start] || seen[start]) continue;
            var size = 1;
            piece[0] = start;
            seen[start] = true;
            for (var i = 0; i < size; i++)
            {
                for (var d = 0; d < 4; d++)
                {
                    var other = grid.Next[piece[i] * 4 + d];
                    if (other < 0 || !grid.Open[other] || seen[other]) continue;
                    seen[other] = true;
                    piece[size++] = other;
                }
            }
            if (size < smallest)
                for (var i = 0; i < size; i++) grid.Open[piece[i]] = false;
        }
    }
}
