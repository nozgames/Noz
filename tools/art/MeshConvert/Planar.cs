//
//  Faces the editor's importer calls not planar (`face is not planar`: a corner off the face's plane
//  by more than a tenth of its size and 0.1 mm, Geometry.OffPlane) cut into planar faces in a .mesh's
//  text (Geometry.CutPlanar, the converter's own cut): no vertex added or moved, so weights stay;
//  each piece is the face's line again with its own corners (its gradient, tone, smooth, the group it
//  is in, everything else on the line kept; a per-corner `{ tone ... }` goes with its corners), and
//  the sharp edges, all on the face's border, stay as they are. Every other line byte for byte.
//
//    MeshConvert planar <mesh> [--dry 1]   in place, on any .mesh with a surface of its own
//    GarmentBuild                          the last step of every build of a worn item (its recipe
//                                          keeps a record, `written planar=`, so the next build cuts
//                                          the same faces from its source again)
//    InPlace.Write                         the faces an in-place edit bent (move, open, close)
//
//  A worn item with a recipe keeps the record of the cut in its recipe (`written planar="f:n ..."`:
//  the face as the build made it before the cut, and how many faces stand in its place) and the
//  marks of the new faces, so the cut is the tool's own output, never taken for a hand edit.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert;

public sealed class PlanarFace
{
    public int Face;                        // its index among the file's faces as they were
    public int[] Corners = [];
    public float Off, Size;                 // metres: the worst corner off its plane, its box's diagonal
    public Vector3 At;
    public int Pieces;                      // the faces written in its place
    public int Line;                        // 1-based line in the file as it was

    public JsonObject Json() => new()
    {
        ["face"] = Face, ["line"] = Line, ["corners"] = Corners.Length, ["offMm"] = Math.Round(Off * 1000, 2), ["sizeMm"] = Math.Round(Size * 1000, 1),
        ["at"] = new JsonArray(Math.Round(At.X, 4), Math.Round(At.Y, 4), Math.Round(At.Z, 4)), ["into"] = Pieces,
    };

    public string Text => string.Create(CultureInfo.InvariantCulture,
        $"face {Face} (line {Line}, {Corners.Length} corners) at ({At.X:0.###} {At.Y:0.###} {At.Z:0.###}): a corner {Off * 1000:0.0} mm off its plane, {Size * 1000:0} mm across -> {Pieces} faces");
}

public sealed class PlanarCut
{
    public string Text = "";
    public List<PlanarFace> Cut = [];
    public List<string> Left = [];          // failing faces not cut, and why
    public int Faces => Cut.Count;
    public int Into => Cut.Sum(c => c.Pieces);
    public string Line => Cut.Count == 0 ? "no face is off its plane: nothing cut" : $"{Faces} faces cut into {Into} planar (the editor's `face is not planar`; vertices and weights as they were)";

    public JsonObject Json() => new()
    {
        ["faces"] = Faces, ["into"] = Into, ["list"] = new JsonArray(Cut.Select(c => (JsonNode)c.Json()).ToArray()),
        ["left"] = new JsonArray(Left.Select(l => (JsonNode)l).ToArray()),
    };
}

public static partial class Planar
{
    [GeneratedRegex(@"^f((?:[ \t]+[0-9]+)+)(.*)$")]
    private static partial Regex FaceLine();

    // The faces of `text` the importer would call not planar, cut (`which`: of those, the ones to
    // cut, by face index; null: all of them). Positions as written.
    public static PlanarCut Cut(string text, string path, Func<int, IReadOnlyList<Vector3>, bool>? which = null)
    {
        var file = RigFile.Parse(text, path);
        var result = new PlanarCut { Text = text };
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var edits = new List<(int Start, int End, string With)>();
        var f = -1;
        foreach (var (name, start, end) in RigMath.TopLevelSpans(text))
        {
            if (name != "faces") continue;
            var at = text.IndexOf('\n', start) + 1;
            while (at > 0 && at < end)
            {
                var stop = text.IndexOf('\n', at);
                if (stop < 0 || stop > end) stop = end;
                var line = text[at..stop].TrimEnd('\r');
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("f ", StringComparison.Ordinal))
                {
                    f++;
                    var corners = file.Faces[f];
                    if (corners.Length > 3)
                    {
                        var points = corners.Select(v => file.Vertices[v]).ToList();
                        if (Geometry.OffPlane(points) && (which == null || which(f, points)))
                        {
                            var lineNo = 1 + text.AsSpan(0, at).Count('\n');
                            var pieces = Pieces(line, corners, points, newline, out var why);
                            if (pieces == null) result.Left.Add($"face {f} (line {lineNo}): {why}");
                            else
                            {
                                var (off, size, centre) = Measures.Planarity(points);
                                result.Cut.Add(new PlanarFace { Face = f, Corners = corners, Off = off, Size = size, At = centre, Pieces = pieces.Count, Line = lineNo });
                                edits.Add((at, at + line.Length, string.Join(newline, pieces)));
                            }
                        }
                    }
                }
                at = stop + 1;
            }
        }
        if (edits.Count == 0) return result;
        var sb = new StringBuilder(text);
        foreach (var (start, end, with) in edits.OrderByDescending(e => e.Start)) sb.Remove(start, end - start).Insert(start, with);
        result.Text = sb.ToString();
        return result;
    }

    // One face line as the lines of its planar pieces; null (and why) when the line holds what a
    // piece cannot be given (a child other than one `tone` a corner, or a child over several lines).
    private static List<string>? Pieces(string line, int[] corners, List<Vector3> points, string newline, out string why)
    {
        why = "";
        var indent = line[..(line.Length - line.TrimStart().Length)];
        var match = FaceLine().Match(line.TrimStart());
        if (!match.Success || match.Groups[1].Value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Length != corners.Length)
        {
            why = "its line is not `f <corners> ...` as read";
            return null;
        }
        var rest = match.Groups[2].Value;
        string[]? tones = null;
        string head = rest, tail = "";
        var brace = rest.IndexOf('{');
        if (brace >= 0)
        {
            var close = rest.LastIndexOf('}');
            if (close < brace)
            {
                why = "its child block goes on past the line";
                return null;
            }
            var words = rest[(brace + 1)..close].Split([' ', '\t', ';'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != corners.Length + 1 || words[0] != "tone")
            {
                why = "its child block holds more than one `tone` a corner";
                return null;
            }
            tones = words[1..];
            head = rest[..brace].TrimEnd();
            tail = rest[(close + 1)..];
        }
        var cut = new List<int[]>();
        Geometry.CutPlanar(points, Enumerable.Range(0, corners.Length).ToArray(), cut);
        var lines = new List<string>();
        foreach (var piece in cut)
        {
            var normal = Geometry.Newell(piece.Select(k => points[k]).ToList());
            if (normal.LengthSquared() < 1e-20f) continue;          // a piece without area as written: left out, as the converter does
            var sb = new StringBuilder(indent).Append('f');
            foreach (var k in piece) sb.Append(' ').Append(corners[k].ToString(CultureInfo.InvariantCulture));
            sb.Append(head);
            if (tones != null)
            {
                sb.Append(" { tone");
                foreach (var k in piece) sb.Append(' ').Append(tones[k]);
                sb.Append(" }").Append(tail);
            }
            lines.Add(sb.ToString());
        }
        if (lines.Count == 0)
        {
            why = "no piece of it has an area as written";
            return null;
        }
        return lines;
    }

    // ---- a worn item's record of the cut (its recipe's `written planar=`) ----

    // "f:n f:n ...": the face as the build made it before any cut, and how many faces stand in its place.
    public static SortedDictionary<int, int> ParseRecord(string record)
    {
        var map = new SortedDictionary<int, int>();
        foreach (var word in record.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = word.Split(':');
            if (pair.Length != 2 || !int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out var face) || !int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1)
                throw new InvalidDataException($"written planar=\"{record}\": `{word}` is not <face>:<faces>");
            map[face] = n;
        }
        return map;
    }

    public static string WriteRecord(SortedDictionary<int, int> map) => string.Join(' ', map.Select(kv => $"{kv.Key.ToString(CultureInfo.InvariantCulture)}:{kv.Value.ToString(CultureInfo.InvariantCulture)}"));

    // The record of a cut of faces as the build made them (no cut before it).
    public static string Record(PlanarCut cut) => WriteRecord(new SortedDictionary<int, int>(cut.Cut.ToDictionary(c => c.Face, c => c.Pieces)));

    // The record after `cut` (made on a text already cut by `record`): each face cut now is the
    // face it was before any cut, or a piece of one (its count grows by the new pieces less one).
    public static string Merge(string record, PlanarCut cut)
    {
        var old = ParseRecord(record);
        var merged = new SortedDictionary<int, int>(old);
        var now = cut.Cut.ToDictionary(c => c.Face, c => c.Pieces);
        int p = 0, c = 0;
        var left = now.Count;
        while (left > 0)
        {
            var span = old.TryGetValue(p, out var n) ? n : 1;
            for (var k = 0; k < span; k++, c++)
                if (now.TryGetValue(c, out var pieces))
                {
                    merged[p] = merged.GetValueOrDefault(p, 1) - 1 + pieces;
                    left--;
                }
            p++;
            if (p > 10_000_000) throw new InvalidDataException("written planar: the record does not match the item's faces");
        }
        return WriteRecord(merged);
    }

    // The faces the record stands for put back as the build made them before the cut: each
    // record's run of pieces one face again, with `original`'s corners (the source's face of that
    // index) and the first piece's line. Null when the text's faces do not match the record.
    public static string? Uncut(string text, string path, string record, IReadOnlyList<int[]> original)
    {
        var map = ParseRecord(record);
        if (map.Count == 0) return text;
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var file = RigFile.Parse(text, path);
        var lines = new List<(int Start, int End, string Line)>();
        foreach (var (name, start, end) in RigMath.TopLevelSpans(text))
        {
            if (name != "faces") continue;
            var at = text.IndexOf('\n', start) + 1;
            while (at > 0 && at < end)
            {
                var stop = text.IndexOf('\n', at);
                if (stop < 0 || stop > end) stop = end;
                var line = text[at..stop].TrimEnd('\r');
                if (line.TrimStart().StartsWith("f ", StringComparison.Ordinal)) lines.Add((at, at + line.Length, line));
                at = stop + 1;
            }
        }
        var edits = new List<(int Start, int End, string With)>();
        int c = 0, p = 0;
        while (c < lines.Count)
        {
            var n = map.GetValueOrDefault(p, 1);
            if (n > 1 || map.ContainsKey(p))
            {
                if (c + n > lines.Count || (uint)p >= (uint)original.Count) return null;
                var corners = original[p];
                var used = new HashSet<int>();
                var tones = new Dictionary<int, string>();
                for (var k = 0; k < n; k++)
                {
                    foreach (var v in file.Faces[c + k]) used.Add(v);
                    var piece = lines[c + k].Line;
                    var brace = piece.IndexOf('{');
                    if (brace >= 0)
                    {
                        var words = piece[(brace + 1)..piece.LastIndexOf('}')].Split([' ', '\t', ';'], StringSplitOptions.RemoveEmptyEntries);
                        if (words.Length > 0 && words[0] == "tone" && words.Length == file.Faces[c + k].Length + 1)
                            for (var j = 0; j < file.Faces[c + k].Length; j++) tones.TryAdd(file.Faces[c + k][j], words[j + 1]);
                    }
                }
                if (!used.SetEquals(corners)) return null;
                var first = lines[c].Line;
                var indent = first[..(first.Length - first.TrimStart().Length)];
                var match = FaceLine().Match(first.TrimStart());
                if (!match.Success) return null;
                var rest = match.Groups[2].Value;
                var open = rest.IndexOf('{');
                var sb = new StringBuilder(indent).Append('f');
                foreach (var v in corners) sb.Append(' ').Append(v.ToString(CultureInfo.InvariantCulture));
                if (open >= 0)
                {
                    if (!corners.All(tones.ContainsKey)) return null;
                    sb.Append(rest[..open].TrimEnd()).Append(" { tone");
                    foreach (var v in corners) sb.Append(' ').Append(tones[v]);
                    sb.Append(" }").Append(rest[(rest.LastIndexOf('}') + 1)..]);
                }
                else sb.Append(rest);
                edits.Add((lines[c].Start, lines[c + n - 1].End, sb.ToString()));
                c += n;
            }
            else c++;
            p++;
        }
        if (p != original.Count) return null;
        var result = new StringBuilder(text);
        foreach (var (start, end, with) in edits.OrderByDescending(e => e.Start)) result.Remove(start, end - start).Insert(start, with);
        return result.ToString();
    }

    // The faces a cut adds beyond those it stands for (a record's runs less one each).
    public static int Extra(string record) => ParseRecord(record).Values.Sum(n => n - 1);

    // Why a cut of a worn item with a recipe cannot be recorded as the tool's: its faces in `text`
    // are not those the tool last wrote (changed by hand); null when they are, or it has no recipe.
    public static string? HandTopology(string item, string text)
    {
        var recipePath = GarmentFiles.RecipePathFor(Path.GetFullPath(item));
        if (!GarmentRecipe.IsGarment(recipePath)) return null;
        var recipe = GarmentRecipe.Read(recipePath);
        if (recipe.WrittenTopology.Length == 0 || GarmentHand.TopologyMark(GarmentHand.Read(text)) == recipe.WrittenTopology) return null;
        return $"{Path.GetFileName(item)}'s faces were changed by hand since the tool last wrote it, so a cut cannot be told from them: take the item as it stands first (MeshConvert garment source {Path.GetFileName(item)}), " +
               $"or build it again from its recipe (MeshConvert garment {Path.GetFileName(item)}, which cuts what it bends itself)";
    }

    // A cut made on a worn item outside its build (`planar`, an edit in place): its recipe takes the
    // record and the marks of the new faces (the other faces' marks as they were, so a hand edit of
    // one is still told), so the next command sees the cut as the tool's own. `before`: the text the
    // cut was made on. Null when the item has no garment recipe; else what was done, or why not
    // (the item's faces were changed by hand since the tool last wrote it: nothing recorded).
    public static string? Record(string item, string before, PlanarCut cut)
    {
        item = Path.GetFullPath(item);
        var recipePath = GarmentFiles.RecipePathFor(item);
        if (cut.Faces == 0 || !GarmentRecipe.IsGarment(recipePath)) return null;
        var recipe = GarmentRecipe.Read(recipePath);
        var was = GarmentHand.Read(before);
        if (HandTopology(item, before) is { } hand) return "not recorded: " + hand;
        var now = GarmentHand.Read(cut.Text);
        var newMarks = GarmentHand.FaceMarks(now);
        if (recipe.WrittenFaces.Length == was.Faces.Count * 6)
        {
            var pieces = cut.Cut.ToDictionary(c => c.Face, c => c.Pieces);
            var sb = new StringBuilder();
            var n = 0;
            for (var b = 0; b < was.Faces.Count; b++)
            {
                if (pieces.TryGetValue(b, out var k)) { sb.Append(newMarks, n * 6, k * 6); n += k; }
                else { sb.Append(recipe.WrittenFaces, b * 6, 6); n++; }
            }
            recipe.WrittenFaces = sb.ToString();
        }
        else if (recipe.WrittenTopology.Length > 0) recipe.WrittenFaces = newMarks;
        if (recipe.WrittenTopology.Length > 0) recipe.WrittenTopology = GarmentHand.TopologyMark(now);
        recipe.WrittenPlanar = Merge(recipe.WrittenPlanar, cut);
        File.WriteAllText(recipePath, recipe.Write());
        return $"recorded in {Path.GetFileName(recipePath)} (written planar=\"{recipe.WrittenPlanar}\" and the new faces' marks): the cut is the tool's own; the next build cuts the same faces from the source again";
    }
}
