//
//  `concept sheet|over|parts|diff`: a character's concept against our body and our mesh (Concept/,
//  README "Concept sheets").
//
//    concept sheet <mesh> --out <png> [--scale s] [--ids <png>]
//        the body (or kit) from the front, his left and the back on one floor line at 300 px a metre:
//        the sheet a concept is painted on, at the size the character is to be.
//    concept over <mesh|sheet.png> <concept.png> [--scale s] [--skin green|#rrggbb[:tol]] [--out png]
//        does the painted figure lie on our body: the skin both show, per view, after the shift that
//        lays it best. FAIL under 85% kept in a view; LOOK past 3 cm of shift.
//    concept parts <part_map.png> [--concept <png>] [--legend ...] [--scale s]
//        each piece of a part map (one flat colour a piece): its box per view in metres of the body,
//        the concept's colour under it as the nearest palette gradient and tone.
//    concept diff <mesh> <part_map.png> [--concept <png>] [--scale s] [--map item=piece,...] [--out png]
//        our mesh's parts against the part map: the figure's outline and each piece's per view.
//

using System.Text.Json.Nodes;
using MeshConvert.Concept;
using NoZ;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert;

public static partial class Program
{
    private const string ConceptUsage =
        "MeshConvert concept sheet <mesh> --out <png> [--scale 1] [--ids <png>] [--pose p | --clip c@f] [--palette p]   (front, left, back on one floor line, 300 px a metre, 2016x960)\n" +
        "MeshConvert concept over <mesh|sheet.png> <concept.png> [--scale 1] [--skin green|#rrggbb[:tol]] [--out <png>] [--json file]   (the concept's skin on ours per view; FAIL under 85%)\n" +
        "MeshConvert concept parts <part_map.png> [--concept <png>] [--legend name=#rrggbb,...|file] [--scale 1] [--palette p] [--json file]   (each piece's box in metres and its palette colour)\n" +
        "MeshConvert concept diff <mesh> <part_map.png> [--concept <png>] [--legend ...] [--map item=piece,...] [--scale 1] [--out <png>] [--json file]   (our parts against the part map's)\n";

    public const float ConceptKeptFail = 0.85f, ConceptShiftLookCm = 3f;
    public const float ConceptFigureFail = 0.75f, ConceptFigureLook = 0.85f, ConceptPieceLook = 0.6f, ConceptMapLook = 0.95f;

    private static int ConceptCommand(string[] args)
    {
        if (args.Length == 0) throw new ArgumentException(ConceptUsage);
        return args[0] switch
        {
            "sheet" => ConceptSheetCommand(args[1..]),
            "over" => ConceptOverCommand(args[1..]),
            "parts" => ConceptPartsCommand(args[1..]),
            "diff" => ConceptDiffCommand(args[1..]),
            _ => throw new ArgumentException($"unknown concept command {args[0]}\n" + ConceptUsage),
        };
    }

    private static ConceptLayout LayoutOf(Dictionary<string, string> opts) => new() { Scale = (float)Num(opts, "scale", 1) };

    private static ConceptFigure FigureOf(string mesh, Dictionary<string, string> opts)
    {
        if (!File.Exists(mesh)) throw new ArgumentException($"no {mesh}");
        return ConceptFigure.Load(mesh, Take(opts, "pose"), Take(opts, "clip"), Take(opts, "palette"));
    }

    // Each part of the figure a flat colour (the body grey, the items round the hue wheel).
    private static Picture IdPicture(int[] part, int w, int h, int parts)
    {
        var px = new Rgb24[part.Length];
        for (var i = 0; i < px.Length; i++)
        {
            var p = part[i];
            if (p < 0) { px[i] = new Rgb24(255, 255, 255); continue; }
            if (p == 0) { px[i] = new Rgb24(150, 150, 150); continue; }
            var (r, g, b) = Colour.LabToSrgbFit(new Lab(62, 60 * Math.Cos(p * 2.399), 60 * Math.Sin(p * 2.399)));
            px[i] = new Rgb24((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }
        return Picture.Of(px, w, h);
    }

    private static void Rows(List<(string Level, string Text)> rows)
    {
        foreach (var (level, text) in rows) Log.Info($"{level} {text}");
    }

    private static int Verdict(List<(string Level, string Text)> rows, JsonObject result, string? json)
    {
        var fail = rows.Any(r => r.Level == "FAIL");
        var look = rows.Any(r => r.Level == "LOOK");
        result["verdict"] = fail ? "FAIL" : look ? "LOOK" : "PASS";
        result["rows"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject { ["level"] = r.Level, ["text"] = r.Text }).ToArray());
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return fail ? 2 : 0;
    }

    private static int ConceptSheetCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(ConceptUsage);
        var output = Take(opts, "out") ?? throw new ArgumentException("concept sheet: --out <png>");
        var ids = Take(opts, "ids");
        var layout = LayoutOf(opts);
        var figure = FigureOf(positional[0], opts);
        NoMore(opts);
        if (Master.InAssets(output) || (ids != null && Master.InAssets(ids))) throw new ArgumentException("concept sheet: a sheet is a picture to paint on, not an asset: write it outside assets/");
        var (colour, part) = layout.Draw(figure);
        Picture.Of(colour, layout.W, layout.H).Save(output);
        if (ids != null) IdPicture(part, layout.W, layout.H, figure.Parts.Count).Save(ids);
        var counts = new int[figure.Parts.Count];
        foreach (var p in part) if (p >= 0) counts[p]++;
        Log.Info($"PASS wrote {output}: {layout.W}x{layout.H}, {layout.Px} px a metre, scale {layout.Scale}, front / left / back on one floor line {layout.Floor} m up");
        for (var i = 0; i < figure.Parts.Count; i++) Log.Info($"  {figure.Parts[i],-28} {counts[i],7} px");
        var result = new JsonObject
        {
            ["sheet"] = Path.GetFullPath(output), ["ids"] = ids == null ? null : Path.GetFullPath(ids), ["width"] = layout.W, ["height"] = layout.H,
            ["pxPerMetre"] = layout.Px, ["scale"] = layout.Scale, ["parts"] = new JsonArray(figure.Parts.Select(p => (JsonNode)p).ToArray()),
        };
        return Verdict([], result, null);
    }

    // Our sheet: drawn from a mesh, or a picture already drawn.
    private static Picture OursOf(string path, ConceptLayout layout, Dictionary<string, string> opts)
    {
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return Picture.Load(path, layout.W, layout.H, nearest: false);
        var (colour, _) = layout.Draw(FigureOf(path, opts));
        return Picture.Of(colour, layout.W, layout.H);
    }

    private static Func<Rgb24, bool> SkinOf(string? spec)
    {
        if (spec == null || spec == "green") return ConceptChecks.Green;
        var bits = spec.Split(':');
        var (r, g, b) = Colour.HexToSrgb(bits[0]);
        var tol = bits.Length > 1 ? int.Parse(bits[1], System.Globalization.CultureInfo.InvariantCulture) : 40;
        var c = new Rgb24((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        return p => Math.Abs(p.R - c.R) + Math.Abs(p.G - c.G) + Math.Abs(p.B - c.B) <= tol;
    }

    private static int ConceptOverCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(ConceptUsage);
        var layout = LayoutOf(opts);
        var skin = SkinOf(Take(opts, "skin"));
        var output = Take(opts, "out");
        var json = Take(opts, "json");
        var ours = OursOf(positional[0], layout, opts);
        NoMore(opts);
        var concept = Picture.Load(positional[1], ours.W, ours.H, nearest: false);
        var views = ConceptChecks.Over(ours, concept, layout, skin);
        var rows = new List<(string, string)>();
        var aspect = (float)concept.Source.W / concept.Source.H;
        var sheetAspect = (float)ours.W / ours.H;
        if (MathF.Abs(aspect / sheetAspect - 1) > 0.03f)
            rows.Add(("LOOK", $"the concept is {concept.Source.W}x{concept.Source.H} (aspect {aspect:0.000}), the sheet {sheetAspect:0.000}: it was stretched to lie on it"));
        foreach (var v in views)
        {
            var level = v.SkinConcept == 0 || v.SkinOurs == 0 ? "LOOK" : v.Kept < ConceptKeptFail ? "FAIL" : v.ShiftCm > ConceptShiftLookCm ? "LOOK" : "PASS";
            rows.Add((level, v.SkinConcept == 0 ? $"{v.View}: the concept shows no skin here (--skin)" : v.SkinOurs == 0 ? $"{v.View}: our sheet shows no skin here (--skin)"
                : $"{v.View}: skin kept in place {v.Kept * 100:0}% (limit {ConceptKeptFail * 100:0}) after a shift of {v.Dx},{v.Dy} px = {v.ShiftCm:0.0} cm (look past {ConceptShiftLookCm}); feet at row {v.FeetOurs} ours, {v.FeetConcept} the concept's"));
        }
        Rows(rows);
        if (output != null)
        {
            // The concept at half over ours, our skin's outline green and the concept's magenta.
            var px = new Rgb24[ours.Px.Length];
            for (var i = 0; i < px.Length; i++)
            {
                Rgb24 a = ours.Px[i], b = concept.Px[i];
                px[i] = new Rgb24((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));
                if (skin(a) && !skin(b)) px[i] = new Rgb24(40, 170, 60);
                else if (skin(b) && !skin(a)) px[i] = new Rgb24(200, 50, 200);
            }
            Picture.Stack([("ours", ours), ("the concept", concept), ("both: green our skin alone, magenta the concept's alone", Picture.Of(px, ours.W, ours.H))]).Save(output, 1600);
            Log.Info($"  picture {output}");
        }
        var result = new JsonObject
        {
            ["concept"] = Path.GetFullPath(positional[1]), ["conceptSize"] = new JsonArray(concept.Source.W, concept.Source.H), ["scale"] = layout.Scale,
            ["views"] = new JsonArray(views.Select(v => (JsonNode)new JsonObject
            {
                ["view"] = v.View, ["kept"] = Math.Round(v.Kept, 3), ["dx"] = v.Dx, ["dy"] = v.Dy, ["shiftCm"] = Math.Round(v.ShiftCm, 2),
                ["feetOurs"] = v.FeetOurs, ["feetConcept"] = v.FeetConcept,
            }).ToArray()),
            ["picture"] = output == null ? null : Path.GetFullPath(output),
        };
        return Verdict(rows, result, json);
    }

    private static int ConceptPartsCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(ConceptUsage);
        var layout = LayoutOf(opts);
        var conceptPath = Take(opts, "concept");
        var legend = ConceptChecks.Legend(Take(opts, "legend"));
        var palette = Palette.Load(Take(opts, "palette") ?? ConceptFigure.DefaultPalette());
        var json = Take(opts, "json");
        NoMore(opts);
        var map = Picture.Load(positional[0], layout.W, layout.H, nearest: true);
        var concept = conceptPath == null ? null : Picture.Load(conceptPath, layout.W, layout.H, nearest: false);
        var pieces = ConceptChecks.Parts(map, concept, layout, legend, palette);
        var rows = new List<(string, string)>();
        if (concept != null)
        {
            // The part map must cover the concept's figure: what is painted and what is mapped.
            var labels = ConceptChecks.Labels(map, legend);
            var bg = Array.FindIndex(legend, l => l.Name == "bg");
            var mapped = Mask.Where(map.W, map.H, (x, y) => labels[y * map.W + x] != bg);
            var figure = new Mask(map.W, map.H);
            foreach (var (_, x0, x1) in layout.Columns(map.W)) ConceptChecks.Figure(concept, x0, x1, figure);
            var iou = Mask.Iou(mapped, figure, 0, map.W);
            rows.Add((iou < ConceptMapLook ? "LOOK" : "PASS", $"the part map covers the concept's figure: outline {iou:0.00} (look under {ConceptMapLook})"));
        }
        if (pieces.Count == 0) rows.Add(("FAIL", "no piece of the legend found on the part map (--legend)"));
        Rows(rows);
        foreach (var p in pieces)
        {
            var line = $"  {p.Name,-10}";
            foreach (var v in p.Views) line += $" | {v.View} across {v.Across0:0.00}..{v.Across1:0.00} up {v.Up0:0.00}..{v.Up1:0.00}";
            if (p.Gradient.Length > 0) line += $" | {p.Hex} ~ {p.Gradient} {p.Tone:0.00} (dE {p.DeltaE:0})";
            Log.Info(line);
        }
        var result = new JsonObject
        {
            ["partMap"] = Path.GetFullPath(positional[0]), ["scale"] = layout.Scale,
            ["pieces"] = new JsonArray(pieces.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name, ["gradient"] = p.Gradient, ["tone"] = Math.Round(p.Tone, 2), ["deltaE"] = Math.Round(p.DeltaE, 1), ["hex"] = p.Hex,
                ["views"] = new JsonArray(p.Views.Select(v => (JsonNode)new JsonObject
                {
                    ["view"] = v.View, ["across"] = new JsonArray(Math.Round(v.Across0, 3), Math.Round(v.Across1, 3)), ["up"] = new JsonArray(Math.Round(v.Up0, 3), Math.Round(v.Up1, 3)), ["pixels"] = v.Pixels,
                }).ToArray()),
            }).ToArray()),
        };
        return Verdict(rows, result, json);
    }

    private static int ConceptDiffCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(ConceptUsage);
        var layout = LayoutOf(opts);
        var conceptPath = Take(opts, "concept");
        var legend = ConceptChecks.Legend(Take(opts, "legend"));
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in List(Take(opts, "map")))
        {
            var bits = pair.Split('=');
            if (bits.Length != 2) throw new ArgumentException($"--map {pair}: item=piece");
            map[bits[0].Trim()] = bits[1].Trim();
        }
        var output = Take(opts, "out");
        var json = Take(opts, "json");
        var figure = FigureOf(positional[0], opts);
        NoMore(opts);
        var partMap = Picture.Load(positional[1], layout.W, layout.H, nearest: true);
        var (colour, part) = layout.Draw(figure);
        var pieceOf = figure.Parts.Select(p => ConceptChecks.PieceOf(p, legend, map)).ToArray();
        var (fig, pieces, diff) = ConceptChecks.Diff(part, pieceOf, partMap, layout, legend);
        var rows = new List<(string, string)>
        {
            (fig < ConceptFigureFail ? "FAIL" : fig < ConceptFigureLook ? "LOOK" : "PASS", $"the figure's outline against the part map's: {fig:0.00} (fail under {ConceptFigureFail}, look under {ConceptFigureLook})"),
        };
        foreach (var p in pieces)
        {
            var parts = figure.Parts.Where((_, i) => pieceOf[i] == p.Piece).ToList();
            if (p.Views.Count == 0) { rows.Add(("LOOK", $"{p.Piece}: ours has it ({string.Join(", ", parts)}), the part map shows none")); continue; }
            var worst = p.Views.Min(v => v.Iou);
            var text = $"{p.Piece}: {string.Join(" ", p.Views.Select(v => $"{v.View} {v.Iou:0.00}"))}" + (parts.Count == 0 ? "  (no part of ours is this piece: --map)" : $"  ({string.Join(", ", parts)})");
            rows.Add((parts.Count == 0 || worst < ConceptPieceLook ? "LOOK" : "PASS", text));
        }
        var unmatched = figure.Parts.Where((p, i) => i > 0 && pieceOf[i] == "skin").ToList();
        if (unmatched.Count > 0) rows.Add(("PASS", $"counted as skin (no piece of the legend in the name; --map to say otherwise): {string.Join(", ", unmatched)}"));
        Rows(rows);
        if (output != null)
        {
            var rowsOut = new List<(string, Picture)> { ("ours", Picture.Of(colour, layout.W, layout.H)) };
            if (conceptPath != null) rowsOut.Add(("the concept", Picture.Load(conceptPath, layout.W, layout.H, nearest: false)));
            rowsOut.Add(("grey both, red ours alone, blue the concept's alone", diff));
            Picture.Stack(rowsOut).Save(output, 1600);
            Log.Info($"  picture {output}");
        }
        var result = new JsonObject
        {
            ["mesh"] = Path.GetFullPath(positional[0]), ["partMap"] = Path.GetFullPath(positional[1]), ["scale"] = layout.Scale, ["figure"] = Math.Round(fig, 3),
            ["pieces"] = new JsonArray(pieces.Select(p => (JsonNode)new JsonObject
            {
                ["piece"] = p.Piece, ["views"] = new JsonObject(p.Views.Select(v => new KeyValuePair<string, JsonNode?>(v.View, Math.Round(v.Iou, 3)))),
                ["parts"] = new JsonArray(figure.Parts.Where((_, i) => pieceOf[i] == p.Piece).Select(x => (JsonNode)x).ToArray()),
            }).ToArray()),
            ["picture"] = output == null ? null : Path.GetFullPath(output),
        };
        return Verdict(rows, result, json);
    }
}
