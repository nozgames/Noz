//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where documents sit in the workspace. A document's place in its collection is the
//  `[editor] position` of its .meta. Two rules keep a collection readable:
//
//  Auto-placement (at load, and for a document that appears while the editor runs): a document
//  with no saved position, or one lying on top of another document of its collection (their
//  bounds share at least OverlapShare of the smaller one's area), moves to the nearest free cell
//  of the workspace grid (CellSize apart, centres at CellSize * k + CellOffset). Documents that
//  merely touch or partly overlap stay where they are, so a layout someone made is never
//  reshuffled. Of a pile, the first by path keeps its place. A document without a position starts
//  its search beside the one before it (by name) in the same folder, else below the collection.
//  The new position is not saved (Document.PlacedAt): it is the layout's, not a person's, and the
//  next load places the document the same way; a save after an edit leaves the .meta's position as
//  it was. Moved by hand or by Arrange, its position is saved.
//
//  Arrange: lays a whole collection out in a tidy grid. Documents are grouped by the first folder
//  under their source root (character, level, kit, ...; the document type for files at the root),
//  groups in bands top to bottom in name order with an empty row between them, each group sorted by
//  path and wrapped at a column count that keeps the whole roughly square. Undoable. Workspace
//  command "Arrange Collection" (and the workspace's context menu); script step `arrange <collection>`.
//

using System.Numerics;

namespace NoZ.Editor;

public static class DocumentLayout
{
    public const float CellSize = 2f;
    public const float CellOffset = 0.5f;
    public const float OverlapShare = 0.5f;
    // Space kept free around a placed document.
    public const float Gap = 0.25f;
    private const int MaxSearchRings = 256;
    // Rows a layout wraps at (Arrange keeps rows narrower for a small collection).
    public const int MaxColumns = 16;

    public readonly record struct ArrangeItem(string Group, string Key, Rect Bounds, Vector2 Position);

    // a and b in world space: is one on top of the other (not just touching or partly overlapping)?
    public static bool IsOnTop(Rect a, Rect b)
    {
        var w = MathF.Min(a.Right, b.Right) - MathF.Max(a.Left, b.Left);
        var h = MathF.Min(a.Bottom, b.Bottom) - MathF.Max(a.Top, b.Top);
        var smaller = MathF.Min(a.Width * a.Height, b.Width * b.Height);
        if (smaller <= 0f)
            return Vector2.DistanceSquared(a.Center, b.Center) < 0.0001f;
        if (w <= 0f || h <= 0f)
            return false;
        return w * h >= smaller * OverlapShare;
    }

    public static Vector2 SnapToCell(Vector2 position) => new(SnapToCell(position.X), SnapToCell(position.Y));

    private static float SnapToCell(float value) =>
        MathF.Round((value - CellOffset) / CellSize) * CellSize + CellOffset;

    public static bool IsFree(Rect world, IReadOnlyList<Rect> taken)
    {
        var padded = world.Expand(Gap);
        foreach (var other in taken)
        {
            if (padded.Right > other.Left && padded.Left < other.Right &&
                padded.Bottom > other.Top && padded.Top < other.Bottom)
                return false;
        }
        return true;
    }

    // The free cell nearest `near` for a document of `localBounds`; ties go to the same row, then
    // to the right (reading order).
    public static Vector2 FindFreeCell(Rect localBounds, Vector2 near, IReadOnlyList<Rect> taken)
    {
        var start = SnapToCell(near);
        for (var ring = 0; ring <= MaxSearchRings; ring++)
        {
            var best = start;
            var bestScore = float.MaxValue;
            for (var dy = -ring; dy <= ring; dy++)
            {
                for (var dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring)
                        continue;
                    var p = start + new Vector2(dx, dy) * CellSize;
                    if (!IsFree(localBounds.Translate(p), taken))
                        continue;
                    var score = Vector2.DistanceSquared(p, near) + 0.001f * Math.Abs(dy) + (dx < 0 ? 0.0001f : 0f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = p;
                    }
                }
            }
            if (bestScore < float.MaxValue)
                return best;
        }
        return start;
    }

    // Places the documents of every collection that have no saved position or lie on top of
    // another (see the top of the file). Returns how many moved.
    public static int PlaceAtLoad(IReadOnlyList<Document> documents)
    {
        var moved = 0;
        foreach (var collection in documents.Where(d => d.Loaded).GroupBy(d => d.CollectionId, StringComparer.OrdinalIgnoreCase))
        {
            var docs = collection.OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var placed = new List<Document>(docs.Count);
            var pending = new List<Document>();
            foreach (var doc in docs)
            {
                var world = WorldBounds(doc);
                if (!doc.HasStoredPosition || placed.Any(p => IsOnTop(WorldBounds(p), world)))
                    pending.Add(doc);
                else
                    placed.Add(doc);
            }

            foreach (var doc in pending)
            {
                Place(doc, placed);
                placed.Add(doc);
            }

            if (pending.Count > 0)
                Log.Info($"Workspace: placed {pending.Count} document(s) of '{collection.Key}' in free cells");
            moved += pending.Count;
        }
        return moved;
    }

    // One document that appeared after load: placed if it has no position or lies on top of
    // another document of its collection.
    public static bool PlaceNew(Document doc)
    {
        var others = Project.Documents
            .Where(d => d != doc && d.Loaded && string.Equals(d.CollectionId, doc.CollectionId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var world = WorldBounds(doc);
        if (doc.HasStoredPosition && !others.Any(o => IsOnTop(WorldBounds(o), world)))
            return false;
        Place(doc, others);
        return true;
    }

    private static void Place(Document doc, List<Document> placed)
    {
        var near = doc.HasStoredPosition ? doc.Position : StartFor(doc, placed);
        var taken = placed.Select(WorldBounds).ToList();
        doc.Position = FindFreeCell(doc.Bounds, near, taken);
        doc.PlacedAt = doc.Position;
    }

    // Where a document without a position starts looking: beside its neighbour by name in the
    // same folder, else below the collection's documents, else the first cell.
    private static Vector2 StartFor(Document doc, List<Document> placed)
    {
        if (placed.Count == 0)
            return new Vector2(CellOffset, CellOffset);

        var folder = GetDirectory(doc.Path);
        Document? before = null, after = null;
        var left = float.MaxValue;
        foreach (var other in placed)
        {
            if (!string.Equals(GetDirectory(other.Path), folder, StringComparison.OrdinalIgnoreCase))
                continue;
            left = MathF.Min(left, other.Position.X);
            var order = string.Compare(other.Path, doc.Path, StringComparison.OrdinalIgnoreCase);
            if (order < 0 && (before == null || string.Compare(other.Path, before.Path, StringComparison.OrdinalIgnoreCase) > 0))
                before = other;
            else if (order > 0 && (after == null || string.Compare(other.Path, after.Path, StringComparison.OrdinalIgnoreCase) < 0))
                after = other;
        }
        // After the one before it, wrapping to a new row so a batch of new files makes a block,
        // not one long row.
        if (before != null)
            return before.Position.X + CellSize > left + (MaxColumns - 1) * CellSize + 0.001f
                ? new Vector2(left, before.Position.Y + CellSize)
                : before.Position + new Vector2(CellSize, 0f);
        if (after != null) return after.Position - new Vector2(CellSize, 0f);

        var bounds = WorldBounds(placed[0]);
        foreach (var other in placed)
            bounds = Rect.Union(bounds, WorldBounds(other));
        return new Vector2(bounds.Left + doc.Bounds.Width * 0.5f, bounds.Bottom + CellSize);
    }

    // Tidy positions for `items`, in the same order (see the top of the file).
    public static Vector2[] ComputeArrangement(IReadOnlyList<ArrangeItem> items)
    {
        var result = new Vector2[items.Count];
        if (items.Count == 0)
            return result;

        var min = items[0].Position;
        foreach (var item in items)
            min = Vector2.Min(min, item.Position);
        var origin = SnapToCell(min);
        var columns = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(items.Count * 2f)), 4, MaxColumns);

        var groups = Enumerable.Range(0, items.Count)
            .GroupBy(i => items[i].Group, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        var top = float.NaN;
        foreach (var group in groups)
        {
            var members = group.OrderBy(i => items[i].Key, StringComparer.OrdinalIgnoreCase).ToList();
            var extent = members.Max(i => MathF.Max(items[i].Bounds.Width, items[i].Bounds.Height));
            var cell = CellSize * MathF.Max(1f, MathF.Ceiling((extent + Gap * 2f) / CellSize));
            if (float.IsNaN(top))
                top = origin.Y - cell * 0.5f;
            var left = origin.X - CellSize * 0.5f;
            for (var n = 0; n < members.Count; n++)
            {
                var col = n % columns;
                var row = n / columns;
                var b = items[members[n]].Bounds;
                // The document's bounds centred in its cell.
                var center = new Vector2(left + (col + 0.5f) * cell, top + (row + 0.5f) * cell);
                result[members[n]] = center - b.Center;
            }
            var rows = (members.Count + columns - 1) / columns;
            top += rows * cell + CellSize;
        }
        return result;
    }

    public static string GetGroup(Document doc)
    {
        var relative = GetRelativePath(doc.Path);
        var slash = relative.IndexOf('/');
        return slash > 0 ? relative[..slash] : doc.Def?.Name ?? "";
    }

    public static string GetRelativePath(string path)
    {
        path = path.Replace('\\', '/');
        foreach (var root in Project.SourcePaths)
        {
            var prefix = root.Replace('\\', '/').TrimEnd('/') + "/";
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return path[prefix.Length..];
        }
        return System.IO.Path.GetFileName(path);
    }

    public static IReadOnlyList<Document> GetCollectionDocuments(string collectionId) =>
        Project.Documents
            .Where(d => d.Loaded && string.Equals(d.CollectionId, collectionId, StringComparison.OrdinalIgnoreCase))
            .ToList();

    // Lays out the collection (an id or its name); returns how many documents moved, or -1 for
    // no such collection. One undo step.
    public static int Arrange(string collection)
    {
        var def = CollectionManager.GetById(collection) ??
            CollectionManager.Collections.FirstOrDefault(c => string.Equals(c.Name, collection, StringComparison.OrdinalIgnoreCase));
        if (def == null)
            return -1;

        var docs = GetCollectionDocuments(def.Id);
        var items = docs.Select(d => new ArrangeItem(GetGroup(d), GetRelativePath(d.Path), d.Bounds, d.Position)).ToList();
        var positions = ComputeArrangement(items);

        var moved = 0;
        Undo.BeginGroup();
        for (var i = 0; i < docs.Count; i++)
        {
            if (Vector2.DistanceSquared(docs[i].Position, positions[i]) < 0.000001f)
                continue;
            var edited = docs[i].IsModified;
            Undo.Record(docs[i]);
            docs[i].Position = positions[i];
            // Not edited before: saving writes only the position into its .meta.
            if (!edited)
                docs[i].MarkLayoutOnlyChange();
            moved++;
        }
        Undo.EndGroup();
        Log.Info($"Workspace: arranged '{def.Id}': {docs.Count} document(s), {moved} moved");
        return moved;
    }

    public static Rect? GetCollectionBounds(string collectionId)
    {
        Rect? bounds = null;
        foreach (var doc in GetCollectionDocuments(collectionId))
        {
            var world = WorldBounds(doc);
            bounds = bounds == null ? world : Rect.Union(bounds.Value, world);
        }
        return bounds;
    }

    private static Rect WorldBounds(Document doc) => doc.Bounds.Translate(doc.Position);

    private static string GetDirectory(string path)
    {
        var slash = path.Replace('\\', '/').LastIndexOf('/');
        return slash < 0 ? "" : path[..slash];
    }
}
