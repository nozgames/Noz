//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//
//  What of a vector sprite is under the pointer: its anchors and segments (within the editor's
//  reach, EditorStyle.SpritePath), its paths.
//

using System.Numerics;
using Clipper2Lib;

namespace NoZ.Editor;

public static class SpriteHitTest
{
    public static AnchorHitResult? HitTestAnchor(this SpriteNode node, Vector2 point, bool onlySelected = false, HashSet<SpritePath>? exclude = null)
    {
        static void Recursive(SpriteNode node, Vector2 point, bool onlySelected, HashSet<SpritePath>? exclude, ref AnchorHitResult? best)
        {
            if (!node.Visible || node.Locked) return;
            if (node is SpritePath path)
            {
                if (onlySelected && !path.IsSelected) return;
                if (exclude != null && exclude.Contains(path)) return;
                var (contourIndex, anchorIndex, distSqr, pos) = path.HitTestAnchor(point, EditorStyle.SpritePath.AnchorHitRadius);
                if (anchorIndex >= 0 && (!best.HasValue || distSqr < best.Value.DistSqr))
                    best = new AnchorHitResult { Path = path, ContourIndex = contourIndex, AnchorIndex = anchorIndex, DistSqr = distSqr, Position = pos };
                return;
            }

            for (var i = 0; i < node.Children.Count; i++)
                Recursive(node.Children[i], point, onlySelected, exclude, ref best);
        }

        AnchorHitResult? best = null;
        Recursive(node, point, onlySelected, exclude, ref best);
        return best;
    }

    public static int HitTestAnchor(this SpriteNode node, Vector2 point, List<AnchorHitResult> results, bool onlySelected = false)
    {
        static int Recursive(SpriteNode node, Vector2 point, List<AnchorHitResult> results, bool onlySelected)
        {
            if (!node.Visible || node.Locked) return 0;
            var count = 0;

            if (node is SpritePath path)
            {
                if (onlySelected && !path.IsSelected) return 0;
                var (contourIndex, anchorIndex, distSqr, pos) = path.HitTestAnchor(point, EditorStyle.SpritePath.AnchorHitRadius);
                if (anchorIndex >= 0)
                {
                    results.Add(new AnchorHitResult { Path = path, ContourIndex = contourIndex, AnchorIndex = anchorIndex, DistSqr = distSqr, Position = pos });
                    count++;
                }
                return count;
            }

            for (var i = 0; i < node.Children.Count; i++)
                count += Recursive(node.Children[i], point, results, onlySelected);
            return count;
        }

        return Recursive(node, point, results, onlySelected);
    }

    public static SegmentHitResult? HitTestSegment(this SpriteNode node, Vector2 point, bool onlySelected = false)
    {
        static void Recursive(SpriteNode node, Vector2 point, bool onlySelected, ref SegmentHitResult? best, ref float bestDistSqr)
        {
            if (!node.Visible || node.Locked) return;

            if (node is SpritePath path)
            {
                if (onlySelected && !path.IsSelected) return;
                var (contourIndex, segmentIndex, distSqr, pos) = path.HitTestSegment(point, EditorStyle.SpritePath.SegmentHitRadius);
                if (segmentIndex >= 0 && distSqr < bestDistSqr)
                {
                    bestDistSqr = distSqr;
                    best = new SegmentHitResult { Path = path, ContourIndex = contourIndex, SegmentIndex = segmentIndex, Position = pos };
                }
                return;
            }

            for (var i = 0; i < node.Children.Count; i++)
                Recursive(node.Children[i], point, onlySelected, ref best, ref bestDistSqr);
        }

        SegmentHitResult? best = null;
        var bestDistSqr = float.MaxValue;
        Recursive(node, point, onlySelected, ref best, ref bestDistSqr);
        return best;
    }

    public static SpritePath? HitTestPath(this SpriteNode node, Vector2 point)
    {
        static SpritePath? Recursive(SpriteNode node, Vector2 point)
        {
            if (!node.Visible || node.Locked) return null;

            if (node is SpritePath path)
                return HitTestPathWithStroke(path, point) ? path : null;

            for (var i = 0; i < node.Children.Count; i++)
            {
                var hit = Recursive(node.Children[i], point);
                if (hit != null)
                    return hit;
            }

            return null;
        }

        return Recursive(node, point);
    }

    public static int HitTestPath(this SpriteNode node, Vector2 point, List<SpritePath> results)
    {
        static int Recursive(SpriteNode node, Vector2 point, List<SpritePath> results)
        {
            if (!node.Visible || node.Locked) return 0;
            var count = 0;

            if (node is SpritePath path)
            {
                if (HitTestPathWithStroke(path, point))
                {
                    results.Add(path);
                    count++;
                }
                return count;
            }

            for (var i = 0; i < node.Children.Count; i++)
                count += Recursive(node.Children[i], point, results);
            return count;
        }

        return Recursive(node, point, results);
    }

    private static bool HitTestPathWithStroke(SpritePath path, Vector2 point)
    {
        if (!path.HitTestPath(point))
            return false;

        // Subtract paths have no visible fill or stroke but must still be selectable
        if (path.IsSubtract)
            return true;

        // Filled paths: any point inside the contour is a hit
        if (path.FillColor.A > 0)
            return true;

        // Stroke-only paths: exclude the empty interior (inside contracted boundary)
        if (path.StrokeColor.A > 0 && path.StrokeWidth > 0)
        {
            var contracted = path.GetContractedPaths();
            if (contracted is { Count: > 0 })
            {
                var p = new PointD(point.X, point.Y);
                foreach (var cp in contracted)
                {
                    if (Clipper.PointInPolygon(p, cp) != PointInPolygonResult.IsOutside)
                        return false;
                }
            }
            return true;
        }

        // No fill, no stroke — nothing visible to hit
        return false;
    }
}
