//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Clipper2Lib;

namespace NoZ.Editor;

public struct AnchorHitResult
{
    public SpritePath Path;
    public int ContourIndex;
    public int AnchorIndex;
    public float DistSqr;
    public Vector2 Position;
}

public struct SegmentHitResult
{
    public SpritePath Path;
    public int ContourIndex;
    public int SegmentIndex;
    public Vector2 Position;
}

public static class SpriteNodeVectorExtensions
{
    #region Path Operations

    public static void CollectVisiblePaths(this SpriteNode node, List<SpritePath> result)
    {
        if (!node.Visible) return;

        if (node is SpritePath path)
        {
            result.Add(path);
            return;
        }

        foreach (var child in node.Children)
            child.CollectVisiblePaths(result);
    }

    public static SpritePath? GetPathWithSelection(this SpriteNode node)
    {
        if (node is SpritePath path && path.HasSelection())
            return path;

        foreach (var child in node.Children)
        {
            var found = child.GetPathWithSelection();
            if (found != null)
                return found;
        }

        return null;
    }

    public static void ForEachEditablePath(this SpriteNode node, Action<SpritePath> action)
    {
        if (!node.Visible || node.Locked) return;

        if (node is SpritePath path)
        {
            action(path);
            return;
        }

        foreach (var child in node.Children)
            child.ForEachEditablePath(action);
    }

    public static bool IsEditable(this SpriteNode node)
    {
        for (var n = (SpriteNode?)node; n != null; n = n.Parent)
            if (!n.Visible || n.Locked) return false;
        return true;
    }

    public static void CollectPathsWithSelection(this SpriteNode node, List<SpritePath> result)
    {
        if (node is SpritePath path && path.HasSelection())
        {
            result.Add(path);
            return;
        }

        foreach (var child in node.Children)
            child.CollectPathsWithSelection(result);
    }

    public static void CollectSelectedGroups(this SpriteNode node, List<SpriteGroup> result)
    {
        if (node is SpriteGroup group && group.IsSelected)
        {
            result.Add(group);
            return;
        }

        foreach (var child in node.Children)
            child.CollectSelectedGroups(result);
    }

    public static void CollectSelectedPaths(this SpriteNode node, List<SpritePath> result)
    {
        if (node is SpritePath path && path.IsSelected)
        {
            result.Add(path);
            return;
        }

        foreach (var child in node.Children)
            child.CollectSelectedPaths(result);
    }

    public static void SelectPathsInRect(this SpriteNode node, Rect rect)
    {
        if (!node.Visible || node.Locked) return;

        if (node is SpritePath path)
        {
            if (path.Bounds.Intersects(rect))
                path.SelectPath();
            return;
        }

        foreach (var child in node.Children)
            child.SelectPathsInRect(rect);
    }

    public static void SelectAnchorsInRect(this SpriteNode node, Rect rect)
    {
        if (!node.Visible || node.Locked) return;

        if (node is SpritePath path)
        {
            path.SelectAnchorsInRect(rect);
            return;
        }

        foreach (var child in node.Children)
            child.SelectAnchorsInRect(rect);
    }

    #endregion
}
