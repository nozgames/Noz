//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The named corners of a mesh on its sheet: where each has to go, and the one step that brings them there. A corner
//  is where lines meet, and each line says how far it is off the way it faces: together they say how far the corner is
//  off. The front says it across and up, the side to the front; two sides that are twins go the same way.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// By: from where it is to where the sheet has it, in its view; null: no line of the sheet's is near it.
// Across, Up: the lines there say it that way; a line that goes straight on says nothing along itself.
public sealed record SeenCorner(SheetView View, Vector2 At, Vector2? By, bool Across, bool Up);

public sealed class NamedCorner
{
    public required string Name, Mesh;
    public required Vector3 At;                         // in the figure's space
    public required Func<Vector3, Vector3> InFile;      // from there to where its .mesh has it
    public readonly List<SeenCorner> Seen = [];
    public Vector3 By;                                  // from all views together
    public bool Known;
}

public static class SheetNames
{
    private const float Reach = 0.012f, Hidden = 0.006f;
    private const int Told = 24;

    public static List<NamedCorner> Of(Standing standing, SheetFit fit, SheetUnlike unlike, Func<int, bool>? part, bool[]? strict = null)
    {
        var whole = standing.Model.Whole;
        var inside = part == null ? null : Enumerable.Range(0, standing.Faces.Length).Where(part).SelectMany(f => standing.Faces[f].Vertices).ToHashSet();
        // Where the head ends the collar begins: a corner of both is the collar's.
        if (inside != null && strict != null) inside.ExceptWith(Enumerable.Range(0, strict.Length).Where(f => !strict[f]).SelectMany(f => standing.Faces[f].Vertices));
        var found = new List<NamedCorner>();
        void Take(MeshFile mesh, string name, int first, Func<Vector3, Vector3> inFile)
        {
            for (var v = 0; v < Math.Min(mesh.VertexNames.Count, mesh.Vertices.Count); v++)
            {
                if (mesh.NameOf(v).Length == 0 || inside != null && !inside.Contains(first + v)) continue;
                var corner = new NamedCorner { Name = mesh.NameOf(v), Mesh = name, At = standing.FromFile(whole.Mesh.Vertices[first + v]), InFile = inFile };
                foreach (var view in fit.Views)
                {
                    var at = new Vector2(Vector3.Dot(corner.At, view.Flat.Right), corner.At.Y);
                    if (Shows(view.Flat, view.Flat.ToPixel(at), Vector3.Dot(corner.At, view.Flat.Eye) + Hidden)) corner.Seen.Add(Shift(unlike, view, at));
                }
                Together(corner);
                found.Add(corner);
            }
        }
        Take(whole.Holder, standing.Model.Name, 0, standing.InFile);
        var start = whole.Holder.Vertices.Count;
        for (var i = 0; i < whole.Props.Length; i++)
        {
            var mesh = whole.Holder.PropBindings[i].Mesh;
            if (Matrix4x4.Invert(whole.PlaceOf(i), out var into)) Take(mesh, Path.GetFileNameWithoutExtension(whole.Props[i].File), start, p => Vector3.Transform(standing.InFile(p), into));
            start += mesh.Vertices.Count;
        }
        return found;
    }

    // Whether nothing lies before it. At the root of an ear the head's edge takes its very pixel, the next one is the ear's.
    private static bool Shows(Flat flat, Vector2 at, float depth)
    {
        for (var y = Math.Max((int)at.Y - 2, 0); y <= Math.Min((int)at.Y + 2, flat.High - 1); y++)
            for (var x = Math.Max((int)at.X - 2, 0); x <= Math.Min((int)at.X + 2, flat.Wide - 1); x++)
                if (flat.Face[y * flat.Wide + x] >= 0 && flat.Depth[y * flat.Wide + x] <= depth) return true;
        return false;
    }

    private static SeenCorner Shift(SheetUnlike unlike, SheetView view, Vector2 at)
    {
        float xx = 0f, xy = 0f, yy = 0f, xr = 0f, yr = 0f;
        foreach (var m in unlike.Measured)
        {
            if (m.View != view.Name || Vector2.DistanceSquared(m.P, at) is var far && far > Reach * Reach) continue;
            // Only the lines it lies on: one a centimetre behind an outline has nothing to do with it.
            if (MathF.Abs(Vector2.Dot(m.N, at - m.P)) > MathF.Sqrt(far) * 0.35f + 0.002f) continue;
            // Most from half way: at the corner itself the drawn line is already turning, and says neither of its two ways.
            var away = MathF.Sqrt(far) / Reach;
            var w = 4f * away * (1f - away);
            xx += w * m.N.X * m.N.X; xy += w * m.N.X * m.N.Y; yy += w * m.N.Y * m.N.Y; xr += w * m.N.X * m.D; yr += w * m.N.Y * m.D;
        }
        if (xx + yy < 0.5f) return new SeenCorner(view, at, null, false, false);
        // The two ways across its lines, each by itself: along a line that goes straight on nobody can say how far, nothing is taken there.
        var (half, turn) = ((xx + yy) * 0.5f, 0.5f * MathF.Atan2(2f * xy, xx - yy));
        var spread = MathF.Sqrt((xx - yy) * (xx - yy) * 0.25f + xy * xy);
        var (one, other) = (new Vector2(MathF.Cos(turn), MathF.Sin(turn)), new Vector2(-MathF.Sin(turn), MathF.Cos(turn)));
        var by = one * (Vector2.Dot(one, new(xr, yr)) / (half + spread));
        if (half - spread > (xx + yy) * 0.08f) by += other * (Vector2.Dot(other, new(xr, yr)) / (half - spread));
        return new SeenCorner(view, at, by, xx > (xx + yy) * 0.12f, yy > (xx + yy) * 0.12f);
    }

    // The front before the back, and up and down from the side only when neither says it.
    private static void Together(NamedCorner corner)
    {
        foreach (var axis in new[] { 0, 1, 2 })
            foreach (var view in axis == 2 ? new[] { "left", "right" } : axis == 0 ? ["front", "back"] : ["front", "back", "left", "right"])
            {
                if (corner.Seen.Find(s => s.View.Name == view) is not { By: { } by } its || !(axis == 1 ? its.Up : its.Across)) continue;
                corner.By[axis] = axis == 1 ? by.Y : by.X * its.View.Flat.Right[axis];
                corner.Known = true;
                break;
            }
        // The middle stays the middle, whatever a painter's hand did.
        if (MathF.Abs(corner.At.X) < 0.001f && !MeshCorners.HasSide(corner.Name)) corner.By.X = 0f;
    }

    // What is off, the furthest first; the step for all of them. Empty: the mesh has no names here.
    public static List<string> Said(List<NamedCorner> corners, float least)
    {
        var text = new List<string>();
        if (corners.Count == 0) return text;
        foreach (var mesh in corners.GroupBy(c => c.Mesh))
        {
            // The left one speaks for both, half way between what the two sides say.
            var all = mesh.ToDictionary(c => c.Name, StringComparer.Ordinal);
            var rows = new List<(NamedCorner Corner, Vector3 By, bool Both, bool Apart)>();
            foreach (var c in mesh)
            {
                if (!c.Known) continue;
                if (MeshCorners.Other(c.Name) is not { Length: > 0 } other || !all.TryGetValue(other, out var twin) || !twin.Known) { rows.Add((c, c.By, false, false)); continue; }
                if (c.Name.EndsWith(MeshCorners.Right, StringComparison.Ordinal)) continue;
                var its = twin.By * new Vector3(-1f, 1f, 1f);
                rows.Add((c, (c.By + its) * 0.5f, true, Vector3.Distance(c.By, its) > 2f * least));
            }
            var off = rows.Where(r => r.By.Length() >= least).OrderByDescending(r => r.By.Length()).ToArray();
            var lost = mesh.Where(c => !c.Known).Select(c => c.Name).ToArray();
            if (rows.Count == 0)
            {
                text.Add($"named corners: no line of the sheet is near any of the {lost.Length}: {Look.Few(lost, 8)}");
                continue;
            }
            text.Add($"named corners{(corners.Any(c => c.Mesh != mesh.Key) ? " of " + mesh.Key : "")}: {rows.Count - off.Length} of {Steps.Of(rows.Count, "places")} lie within {SheetUnlike.Cm(least)}{(lost.Length > 0 ? $"; no line of the sheet is near {Look.Few(lost, 8)}" : "")}");
            if (off.Length == 0) continue;
            var told = off.Take(Told).ToArray();
            text.Add($"   {string.Join("; ", told.Select(r => $"{(r.Both ? MeshCorners.Bare(r.Corner.Name) : r.Corner.Name)} {Way(r.By)}{(r.Apart ? " (the sheet's two sides differ, half way)" : "")}"))}{(off.Length > Told ? $"; and {off.Length - Told} nearer ones" : "")}");
            foreach (var kind in told.GroupBy(r => r.Both))
                text.Add($"   edit {mesh.Key} do=\"corners{(kind.Key ? " both=on" : "")} {string.Join(' ', kind.Select(r => $"{(kind.Key ? MeshCorners.Bare(r.Corner.Name) : r.Corner.Name)}={Place(r.Corner.InFile(r.Corner.At + r.By))}"))}\"");
        }
        return text;
    }

    // Where it has to go, as one says it.
    private static string Way(Vector3 by)
    {
        var words = new (float By, string Plus, string Minus)[] { (by.Y, "up", "down"), (by.X, "to his left", "to his right"), (by.Z, "ahead", "back") }.OrderByDescending(w => MathF.Abs(w.By)).Where(w => MathF.Abs(w.By) >= MathF.Max(by.Length() * 0.25f, 0.0005f));
        return string.Join(", ", words.Select(w => $"{SheetUnlike.Cm(MathF.Abs(w.By))} {(w.By > 0f ? w.Plus : w.Minus)}"));
    }

    private static string Place(Vector3 p)
    {
        static string N(float v) => (MathF.Round(v, 4) + 0f).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        return $"{N(p.X)},{N(p.Y)},{N(p.Z)}";
    }
}
