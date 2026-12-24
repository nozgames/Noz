//
//  `MeshConvert garment set` and `garment try`: one call for one iteration of a fit.
//
//    garment set <item> "<line>" ["<line>" ...]   recipe lines (RecipeLines.cs) or adjust commands
//                                                  without the item (`place turn -6 0 0`), applied in
//                                                  order, then the item built (--apply 0: the recipe only)
//    garment try <item> [--set "<line>"]... [--try "<name>: <line>; <line>"]... [--sweep "<line with {}>" --values a,b,c]
//                                                  a COPY of the item per variant with the lines applied,
//                                                  built and checked against the item as it stands, the
//                                                  rows asked for; one montage (a row a variant, a column
//                                                  a view); the item untouched unless --keep
//
//  The item as it stands is checked once and kept (a file per item under the temp folder, dropped
//  when the item, its recipe, its body, the poses or a clip change): `--rows quick` is rest, the rows
//  that failed and the worst of its last full check.
//

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ;
using SixLabors.ImageSharp.PixelFormats;
using Fault = MeshConvert.Garment.Fault;

namespace MeshConvert;

public static partial class Program
{
    private const string GarmentTryUsage =
        "  garment set <item> \"<line>\" [\"<line>\" ...] [--apply 0] [--check 0] [--json <file>]   recipe lines merged into the recipe\n" +
        "          (`fit gap=0.006`, `lay bone=LeftFoot at=0.39 where=\"plane ...\"`, `part 0 scale=\"1 0.9 1\"`, `no hold`) or adjust commands\n" +
        "          without the item (`place turn -6 0 0`, `hold Head --rim 1.06`), or colour lines (`colours <coloured.mesh>`,\n" +
        "          `gradient <old>=<new>` | `gradient all=<new>`: the faces' gradients only), in order; then built\n" +
        "  garment try <item> [--set \"<line>\"]... [--try \"<name>: <line>; <line>\"]... [--sweep \"<line with {}>\" --values a,b,c]\n" +
        "          [--rows quick|rest|all|<row,row*>] [--views a,b,c] [--mode gap|plain|palette|weights|closeups] [--size 1024] [--cell px] [--wire 0]\n" +
        "          [--faults 0] [--keep 0|1|<variant>] [--margin m] [--poses file] [--step n] [--work <dir>] [--out <png>] [--json <file>]\n" +
        "          [--save <dir>] [--expect <dir>] [--judge <kit>]   a copy built per variant and checked against the item as it stands: fit numbers,\n" +
        "          the rows (better, worse, by how much), ranked faults, one montage (a row a variant, a column a view); no lines:\n" +
        "          the item's own look and numbers. The item is untouched unless --keep\n" +
        "          --judge <kit>: a kit that wears the item; each column also worn in it in place of the item: per other item near it, the\n" +
        "          edges crossing it and the nearest distance at rest, and over the rows checked (the rows that cross, the worst)\n";

    // A colour line: the item's (and its source's) face gradients, nothing else.
    //   colours <coloured.mesh>          each face's gradient from another conversion of the garment (garment colours)
    //   gradient <old>=<new> [...]       every face of one gradient to another (all=<new>: every face)
    private static bool IsColourLine(string line) => RecipeLines.Words(line) is { Count: > 1 } w && w[0] is "colours" or "colors" or "gradient";

    private static string ApplyColourLine(string item, string line)
    {
        var words = RecipeLines.Words(line).Select(w => w.Length >= 2 && w[0] == '"' && w[^1] == '"' ? w[1..^1] : w).ToList();
        var files = new[] { item, GarmentFiles.SourcePathFor(item) }.Where(File.Exists).ToList();
        // An opened item's faces are not its source's: the source takes the colours, the build opens it again.
        if (GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(item)) && GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).WrittenOpened.Length > 0) files.Remove(item);
        if (words[0] is "colours" or "colors")
        {
            if (words.Count != 2) throw new ArgumentException("colours <coloured.mesh>");
            var from = FaceLines(File.ReadAllText(words[1]));
            foreach (var f in files)
            {
                var text = Recoloured(File.ReadAllText(f), from, out _, out var problem)
                    ?? throw new ArgumentException($"colours {words[1]}: not the same garment face by face ({problem})");
                File.WriteAllText(f, text);
            }
            return $"colours: the faces' gradients of {Path.GetFileName(words[1])}";
        }
        var swaps = words.Skip(1).Select(w => w.Split('=', 2)).Select(p => p.Length == 2 ? (From: p[0], To: p[1]) : throw new ArgumentException("gradient <old>=<new> [...] | gradient all=<new>")).ToList();
        var changed = 0;
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            var faces = FaceLines(text);
            var sb = new StringBuilder(text);
            for (var k = faces.Count - 1; k >= 0; k--)
            {
                var now = faces[k].Gradient.Length > 0 ? faces[k].Gradient["gradient=".Length..].Trim('"') : "";
                var to = swaps.FirstOrDefault(x => x.From == now || x.From == "all").To;
                if (to == null || to == now) continue;
                var line0 = text[faces[k].Start..faces[k].End];
                var next = faces[k].Gradient.Length > 0 ? line0.Replace(faces[k].Gradient, "gradient=" + to) : line0 + " gradient=" + to;
                sb.Remove(faces[k].Start, faces[k].End - faces[k].Start).Insert(faces[k].Start, next);
                if (f == item) changed++;
            }
            File.WriteAllText(f, sb.ToString());
        }
        return $"gradient: {changed} faces ({string.Join(", ", swaps.Select(x => $"{x.From} -> {x.To}"))})";
    }

    // One line on a recipe in memory: a recipe line (merged), or an adjust command's words.
    private static GarmentRecipe ApplyLine(GarmentRecipe recipe, string recipePath, string item, string line, List<string> said)
    {
        if (RecipeLines.IsRecipeLine(line))
        {
            var (text, what) = RecipeLines.Apply(recipe.Write(), line);
            said.Add("set: " + what);
            return GarmentRecipe.Parse(text, recipePath);
        }
        var words = RecipeLines.Words(line).Select(w => w.Length >= 2 && w[0] == '"' && w[^1] == '"' ? w[1..^1] : w).ToArray();
        if (words.Length == 0) throw new ArgumentException("an empty line");
        if (words[0] is not ("place" or "fit" or "hang" or "part" or "skirt" or "skin" or "weight" or "hold" or "touch" or "open" or "lay" or "limit"))
            throw new ArgumentException($"`{line}`: a recipe line (name key=value ...) or an adjust command: place | fit | hang | part | skirt | skin | weight | hold | touch | open | lay | limit");
        var (positional, opts) = Parse(words);
        AdjustRecipe(positional[0], item, positional.Skip(1).ToList(), opts, recipe, recipePath, said);
        NoMore(opts);
        return recipe;
    }

    private static int GarmentSetCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count < 2) throw new ArgumentException("garment set <item> \"<line>\" [\"<line>\" ...]\n" + GarmentTryUsage);
        var item = positional[0];
        var apply = Num(opts, "apply", 1) != 0;
        var json = Take(opts, "json");
        var checkRest = Num(opts, "check", 1) != 0;
        var o = PaintedOptions(opts, new BuildOptions { Item = item });
        NoMore(opts);
        var said = new List<string>();
        o.Hand = GarmentHand.Guard(item, o.HandDiscard, said.Add);
        var (recipe, recipePath) = GarmentRecipeOf(item);
        foreach (var line in positional.Skip(1).SelectMany(RecipeLines.Split))
            if (IsColourLine(line)) said.Add(ApplyColourLine(item, line));
            else recipe = ApplyLine(recipe, recipePath, item, line, said);
        return GarmentWritten(item, recipe, recipePath, said, apply, checkRest, json, o);
    }

    // ---- try ----

    private sealed class TryVariant
    {
        public string Name = "";
        public List<string> Lines = [];
        public string Item = "";
        public List<string> Said = [];
        public string? Error;
        public double BuildSeconds, CheckSeconds;
        public Composed? Worn, Whole;
        public GarmentRecipe? Recipe;
        public List<JsonObject> Rows = [];
        public JsonObject Facts = new();
        public JsonObject? Items;                   // --judge: the kit's other items against this one
        public List<Fault> Faults = [];
        public List<WearNumbers> Numbers = [];
    }

    // A row's worst measure against its limit (1: at the limit), and which.
    private static (double Score, string What) RowScore(WearNumbers m, WearLimits limits, float h)
    {
        var list = new List<(double, string)>
        {
            (m.OwnDepth / Math.Max(1e-9, m.OwnLimit > 0 ? m.OwnLimit : limits.Through * h), "own skin through"),
            (m.LimbDepth / Math.Max(1e-9, limits.LimbThrough * h), "a limb through"),
            (m.StretchP99 / limits.Stretch, "stretch"),
            (m.RigidChange / limits.Rigid, "rigid bent"),
            (m.Holes > limits.Holes ? 1 + m.Holes : 0, "holes"),
        };
        if (m.Name == "rest") list.Add((m.Under + m.Crossings > 0 ? 1 + 0.01 * (m.Under + m.Crossings) : 0, "under at rest"));
        var worst = list.MaxBy(x => x.Item1);
        return (Math.Round(worst.Item1, 3), worst.Item2);
    }

    private static JsonObject RowJson(WearNumbers m, WearLimits limits, float h)
    {
        var (score, what) = RowScore(m, limits, h);
        var json = m.Json();
        json["score"] = score;
        json["worst"] = what;
        return json;
    }

    // The rows a `--rows` word keeps, given the item's full rows as it stands (null: not known).
    // A row's name without the angle an opening's swing put on it (`pose ears_back@10`): the same row in every variant.
    private static string RowBase(string row) => row.IndexOf('@') is var at and > 0 ? row[..at] : row;

    private static Func<string, bool>? RowFilter(string rows, List<JsonObject>? full, JsonArray? faults)
    {
        var inner = RowFilterExact(rows, full, faults);
        return inner == null ? null : name => inner(name) || inner(RowBase(name));
    }

    private static Func<string, bool>? RowFilterExact(string rows, List<JsonObject>? full, JsonArray? faults)
    {
        switch (rows)
        {
            case "all": return null;
            case "rest": return name => name == "rest";
            case "quick":
            {
                if (full == null) return null;
                var keep = new HashSet<string> { "rest" };
                foreach (var r in full)
                    if ((bool)r["judged"]! && (string)r["verdict"]! != "pass") keep.Add(RowBase((string)r["name"]!));
                foreach (var r in full.Where(r => (bool)r["judged"]!).OrderByDescending(r => (double)r["score"]!).Take(3)) keep.Add(RowBase((string)r["name"]!));
                foreach (var f in faults ?? [])
                {
                    keep.Add(RowBase((string)f!["row"]!));
                    foreach (var also in f["also"]!.AsArray())
                        if (full.FirstOrDefault(r => ((string)also!).StartsWith((string)r["name"]! + " ", StringComparison.Ordinal)) is { } hit) keep.Add((string)hit["name"]!);
                }
                return name => keep.Contains(name);
            }
            default:
            {
                var names = List(rows);
                bool Match(string row, string n) =>
                    n.EndsWith('*') ? row.StartsWith(n[..^1], StringComparison.Ordinal) || row.StartsWith("pose " + n[..^1], StringComparison.Ordinal)
                    : row == n || row == "pose " + n;
                return name => name == "rest" || names.Any(n => Match(name, n));
            }
        }
    }

    // The item's check as it stands, kept between calls (a file under the temp folder, keyed by the
    // item and what it is checked with; dropped when any of their files changes).
    private static class CheckCache
    {
        private static string Folder => Path.Combine(Path.GetTempPath(), "MeshConvert", "checks");

        private static JsonArray Stamps(IEnumerable<string> files) => new(files.Select(f =>
        {
            var info = new FileInfo(f);
            return (JsonNode)new JsonArray(Path.GetFullPath(f), info.Exists ? info.LastWriteTimeUtc.Ticks : 0, info.Exists ? info.Length : -1);
        }).ToArray());

        private static string File(string key) => Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16] + ".json");

        public static JsonObject? Get(string key, IEnumerable<string> files)
        {
            var path = File(key);
            if (!System.IO.File.Exists(path)) return null;
            try
            {
                var node = JsonNode.Parse(System.IO.File.ReadAllText(path))!.AsObject();
                return (string?)node["key"] == key && node["stamps"]!.ToJsonString() == Stamps(files).ToJsonString() ? node : null;
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidOperationException) { return null; }
        }

        public static void Put(string key, IEnumerable<string> files, JsonObject value)
        {
            Directory.CreateDirectory(Folder);
            value["key"] = key;
            value["stamps"] = Stamps(files);
            System.IO.File.WriteAllText(File(key), value.ToJsonString());
        }
    }

    // What the item's check depends on, for the cache.
    private static List<string> CheckFiles(Composed worn, string item, string? posesPath)
    {
        var files = new List<string> { item, GarmentFiles.RecipePathFor(item), worn.Body.Path };
        files.Add(posesPath ?? Path.ChangeExtension(worn.Body.Path, ".poses.kdl"));
        files.AddRange(GarmentCheck.Clips(worn.Body.Path));
        return files;
    }

    // An item's rows (those `keep` holds), judged; its rest facts; its faults.
    private static (List<WearNumbers> Rows, JsonObject Facts, List<Fault> Faults, WearLimits Limits) TryCheck(Composed worn, string checkedAs, string? posesPath, int step, Func<string, bool>? keep)
    {
        var subject = WearSubject.Make(worn, 0);
        var poses = PosesFor(worn.Body.Path, posesPath, worn);
        var rows = GarmentCheck.Rows(worn, [subject], poses, GarmentCheck.Clips(worn.Body.Path), step, keep)[0];
        var h = worn.Body.Mesh.H;
        subject.Limits.MarkRest(rows, subject);
        foreach (var r in rows) r.Verdict = subject.Limits.Judge(r, h, r.Name == "rest");
        var facts = GarmentCheck.RestFacts(subject);
        var faults = GarmentFaults.List(rows, subject.Limits, new FaultContext
        {
            Item = Path.GetFileName(checkedAs), Body = Path.GetFileName(worn.Body.Path), Height = h, Margin = worn.Margin, Gap = subject.Recipe?.Gap ?? 0.005f * h,
            Held = subject.Recipe?.Hold?.Bone ?? "", KitCommand = $"MeshConvert garment kit <kit.mesh> {Path.GetFileName(worn.Body.Path)} {Path.GetFileName(checkedAs)}",
            Openings = subject.Recipe?.Openings ?? [], OpenMargin = subject.Recipe?.Gap ?? 0.005f * h,
        });
        if (subject.Recipe == null) GarmentFaults.ForFinal(faults, Path.GetFileName(checkedAs));
        return (rows, facts, faults, subject.Limits);
    }

    // The fit's numbers a try compares (from the rest facts).
    private static JsonObject FitSummary(JsonObject facts, JsonObject? items = null)
    {
        double? Mm(JsonNode? n) => n == null ? null : Math.Round(n.GetValue<double>() * 1000, 1);
        var s = new JsonObject
        {
            ["nearestMm"] = Mm(facts["nearest"]), ["weightsOk"] = facts["weights"]?["ok"]?.GetValue<bool>(),
            ["notPlanar"] = facts["notPlanar"]?["count"]?.GetValue<int>(), ["throughItself"] = facts["throughItself"]?["count"]?.GetValue<int>(),
            ["rigidShapeChangeMm"] = Mm(facts["rigidShapeChange"]),
        };
        if (facts["hug"] is { } hug)
            s["hug"] = new JsonObject { ["meanMm"] = Mm(hug["mean"]), ["spreadMm"] = Mm(hug["spread"]), ["mostMm"] = Mm(hug["most"]), ["over3Gaps"] = hug["over3Gaps"]!.GetValue<int>(), ["gapMm"] = Mm(hug["gap"]) };
        if (facts["hang"] is { } hang)
            s["hang"] = new JsonObject { ["leastMm"] = Mm(hang["least"]), ["flareWidth"] = hang["flareWidth"]!.GetValue<double>(), ["flareDepth"] = hang["flareDepth"]!.GetValue<double>() };
        if (facts["hold"] is { } hold)
        {
            var h = new JsonObject { ["rim"] = hold["rim"]!.GetValue<double>(), ["scaleAgainstPlaced"] = hold["scaleAgainstPlaced"]!.GetValue<double>() };
            if (hold["standoff"] is JsonObject st && st["regions"] is JsonObject regions)
            {
                foreach (var (k, v) in regions)
                    if (v!["n"]!.GetValue<int>() > 0) h[k + "Mm"] = new JsonArray(v["nearestMm"]!.GetValue<double>(), v["medianMm"]!.GetValue<double>());
                h["regionsText"] = "[nearest, median] mm off the held bone's skin";
                h["restsAt"] = st["contact"]!["at"]!.DeepClone();
            }
            s["hold"] = h;
        }
        if (facts["partFit"] is JsonArray partFit)
            s["parts"] = new JsonArray(partFit.Select(p => (JsonNode)new JsonObject
            {
                ["part"] = p!["part"]!.DeepClone(), ["kind"] = p["kind"]!.DeepClone(), ["medianMm"] = p["medianMm"]!.DeepClone(),
                // A rope's section after the fit against the model's, median: its thickness, its width
                // and its girth (the edges round it); 1 = kept.
                // Not measured when no vertex has 8 of its part within the section's radius (a cord
                // of a few vertices a ring): `clouds` 0.
                ["section"] = p["section"] is not { } sec ? null
                    : sec["heightRatio"] == null ? new JsonObject { ["measured"] = false, ["why"] = $"no vertex with 8 of the part's {sec["vertices"]} within {sec["radiusMm"]} mm (too few a ring)" }
                    : new JsonObject { ["thick"] = sec["heightRatio"]!["median"]!.DeepClone(), ["wide"] = sec["acrossRatio"]?["median"]?.DeepClone(), ["girth"] = sec["girthRatio"]?.DeepClone() },
                ["edges"] = p["openEdges"]?["all"] is { } e ? $"{e["medianMm"]} / {e["mostMm"]}" : null,
            }).ToArray());
        if (items != null) s["items"] = items.DeepClone();
        if (facts["lays"] is JsonArray lays)
            s["lays"] = new JsonArray(lays.Select(l => (JsonNode)new JsonObject { ["bone"] = l!["bone"]!.DeepClone(), ["at"] = l["at"]!.DeepClone(), ["turned"] = l["turned"]!.DeepClone() }).ToArray());
        return s;
    }

    // Numbers of two summaries side by side: b - a for every number both hold.
    private static JsonObject Deltas(JsonObject a, JsonObject b)
    {
        var d = new JsonObject();
        foreach (var (k, vb) in b)
        {
            var va = a[k];
            if (va is JsonValue x && vb is JsonValue y && x.TryGetValue<double>(out var p) && y.TryGetValue<double>(out var q) && Math.Abs(q - p) > 1e-9) d[k] = Math.Round(q - p, 3);
            else if (va is JsonObject oa && vb is JsonObject ob && Deltas(oa, ob) is { Count: > 0 } inner) d[k] = inner;
        }
        return d;
    }

    // `--judge <kit>`: the kit worn with `wornAs` in place of `item`, its other items against it
    // (GarmentPairs, the kit check's numbers) over rest and the rows `keep` holds: per other item
    // near it, the edges crossing at rest and the nearest distance, the rows that cross, the worst.
    private static JsonObject KitItems(string kit, string item, string wornAs, string? margin, string? posesPath, int step, Func<string, bool>? keep)
    {
        var read = Worn.Read(kit)!;
        var at = read.Items.FindIndex(i => string.Equals(Path.GetFullPath(i), item, StringComparison.OrdinalIgnoreCase));
        read.Items[at] = wornAs;
        if (margin != null) read.Margin = float.Parse(margin, CultureInfo.InvariantCulture);
        var worn = read.Compose();
        var poses = PosesFor(worn.Body.Path, posesPath, worn).Where(p => p.Name != "rest" && (keep == null || keep("pose " + p.Name))).ToList();
        var clips = GarmentCheck.Clips(worn.Body.Path).Where(c => keep == null || keep(Path.GetFileNameWithoutExtension(c))).ToList();
        var rows = GarmentPairs.Run(worn, poses, clips, step).Where(r => r.A == at || r.B == at).ToList();
        var result = new JsonObject();
        foreach (var group in rows.GroupBy(r => r.A == at ? r.B : r.A).OrderBy(g => g.Key))
        {
            var rest = group.First(r => r.Row == "rest");
            var judged = group.Where(r => !r.Hard).ToList();
            var worst = judged.OrderByDescending(r => r.Crossings).ThenBy(r => r.Nearest).First();
            var nearest = judged.OrderBy(r => r.Nearest).First();
            static string Stage(PairNumbers r) => r.Frame >= 0 ? $"{r.Row}:{r.Frame}" : r.Row.StartsWith("pose ", StringComparison.Ordinal) ? r.Row[5..] : r.Row;
            static double? Mm(float d) => d == float.MaxValue ? null : Math.Round(d * 1000, 1);
            result[Path.GetFileNameWithoutExtension(worn.Items[group.Key].Path)] = new JsonObject
            {
                // Counts as doubles: a try's againstNow compares numbers read as double.
                ["restCrossings"] = (double)rest.Crossings, ["restNearestMm"] = Mm(rest.Nearest), ["crossingRows"] = (double)judged.Count(r => r.Crossings > 0), ["rows"] = (double)judged.Count,
                ["worstCrossings"] = (double)worst.Crossings, ["worstRow"] = Stage(worst), ["nearestMm"] = Mm(nearest.Nearest), ["nearestRow"] = Stage(nearest),
                ["restAt"] = new JsonArray(Math.Round(rest.At.X, 3), Math.Round(rest.At.Y, 3), Math.Round(rest.At.Z, 3)),
            };
        }
        return result;
    }

    private static string ItemCopy(string item, string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Path.GetFileName(item));
        var (recipe, recipePath) = GarmentRecipeOf(item);
        var body = GarmentFiles.Resolve(recipePath, recipe.Body).Replace('\\', '/');
        recipe.Body = body;
        File.WriteAllText(GarmentFiles.RecipePathFor(copy), recipe.Write());
        File.Copy(GarmentFiles.SourcePathFor(item), GarmentFiles.SourcePathFor(copy), true);
        var text = File.ReadAllText(item);
        var span = Rig.RigMath.TopLevelSpans(text).First(s => s.Name == "parent");
        File.WriteAllText(copy, text[..span.Start] + $"parent {Worn.Quoted(body)}\n" + text[span.End..].TrimStart('\r', '\n'));
        return copy;
    }

    private static int GarmentTryCommand(string[] args)
    {
        var watch = Stopwatch.StartNew();
        var sets = new List<string>();
        var tries = new List<string>();
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] is "--set" or "--try" && i + 1 < args.Length) (args[i] == "--set" ? sets : tries).Add(args[++i]);
            else rest.Add(args[i]);
        }
        var (positional, opts) = Parse([.. rest]);
        if (positional.Count != 1) throw new ArgumentException("garment try <item> ...\n" + GarmentTryUsage);
        var item = Path.GetFullPath(positional[0]);
        if (Worn.Read(item) is not { IsKit: false }) throw new ArgumentException($"{item} is not a worn item (a kit: try its items)");
        var sweep = Take(opts, "sweep");
        var values = Take(opts, "values");
        var rowsOption = Take(opts, "rows") ?? "quick";
        var viewsOption = Take(opts, "views");
        var mode = Take(opts, "mode") ?? "gap";
        var size = (int)Num(opts, "size", 1024);
        var cell = (int)Num(opts, "cell", 0);
        var wire = Num(opts, "wire", 0) != 0;
        var faultShots = (int)Num(opts, "faults", 0);
        var keepOption = Take(opts, "keep") ?? "0";
        var margin = Take(opts, "margin");
        var posesPath = Take(opts, "poses");
        var step = (int)Num(opts, "step", 1);
        var json = Take(opts, "json");
        var save = Take(opts, "save");
        var expect = Take(opts, "expect");
        var work = Path.GetFullPath(Take(opts, "work") ?? Path.Combine(Path.GetTempPath(), "MeshConvert", "try", Path.GetFileNameWithoutExtension(item)));
        var outPng = Take(opts, "out") ?? Path.Combine(work, Path.GetFileNameWithoutExtension(item) + "_try.png");
        var handDiscard = GarmentHand.Discard(Take(opts, "hand"));
        var judge = Take(opts, "judge") is { } j ? Path.GetFullPath(j) : null;
        NoMore(opts);
        if (judge != null && (Worn.Read(judge) is not { IsKit: true } judgeKit || !judgeKit.Items.Any(i => string.Equals(Path.GetFullPath(i), item, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException($"--judge {judge}: not a kit that wears {Path.GetFileName(item)}");
        if (mode is not ("gap" or "plain" or "palette" or "weights" or "closeups")) throw new ArgumentException("--mode gap | plain | palette | weights | closeups");
        if ((sweep == null) != (values == null)) throw new ArgumentException("--sweep \"<line with {}>\" and --values a,b,c go together");

        // ---- the variants ----
        var variants = new List<TryVariant>();
        foreach (var t in tries)
        {
            var colon = t.IndexOf(':');
            var named = colon > 0 && !t[..colon].Contains(' ') && !t[..colon].Contains('=');
            variants.Add(new TryVariant { Name = named ? t[..colon].Trim() : $"t{variants.Count + 1}", Lines = [.. sets, .. RecipeLines.Split(named ? t[(colon + 1)..] : t)] });
        }
        if (sweep != null)
        {
            if (!sweep.Contains("{}")) throw new ArgumentException("--sweep: the line with {} where each value goes");
            foreach (var v in List(values)) variants.Add(new TryVariant { Name = v, Lines = [.. sets, .. RecipeLines.Split(sweep.Replace("{}", v))] });
        }
        if (variants.Count == 0 && sets.Count > 0) variants.Add(new TryVariant { Name = "try", Lines = [.. sets] });
        if (variants.Select(v => v.Name).Distinct().Count() != variants.Count) throw new ArgumentException("two variants with one name");
        foreach (var v in variants)
            if (v.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || v.Name == "now") throw new ArgumentException($"variant name `{v.Name}`: a file name, not `now`");

        // A final item (no recipe) is only looked at: no variant is built from it.
        var final = GarmentFinal.Is(item);
        if (final && (variants.Count > 0 || keepOption != "0")) throw new GarmentFinalException(GarmentFinal.Message(item, "garment try with variants"));
        // What was changed by hand in the item that a build cannot carry: the variants are built
        // from its source without it (the item as it stands keeps it), and --keep refuses.
        var hand = final ? new HandEdits { Item = item } : GarmentHand.Find(item, GarmentRecipeOf(item).Recipe, RigFile.Read(GarmentFiles.SourcePathFor(item)),
            () => GarmentBuild.Run(new BuildOptions { Item = item, Dry = true, Guarded = true, KeepUnmarked = true }).Text);
        if (hand.CannotCarry && keepOption != "0" && !handDiscard) throw new GarmentHandException(hand.Refusal(item) + " (--keep writes the item.)");

        // ---- the item as it stands ----
        var timing = new JsonObject();
        var t0 = watch.Elapsed.TotalSeconds;
        var (nowWorn, nowWhole, nowRecipe) = GarmentLoad(item, margin);
        var key = $"{item}|margin={nowWorn.Margin}|poses={posesPath}|step={step}";
        var files = CheckFiles(nowWorn, item, posesPath);
        var cached = CheckCache.Get(key, files);
        List<JsonObject>? full = cached?["rows"]!.AsArray().Select(r => r!.AsObject()).ToList();
        JsonArray? fullFaults = cached?["faults"]?.AsArray();
        JsonObject nowFacts;
        List<JsonObject> nowRows;
        List<Fault>? nowFaults = null;
        WearLimits nowLimits;
        var h = nowWorn.Body.Mesh.H;
        var nowFromCache = false;
        if (rowsOption is "quick" or "all" && full == null)
        {
            // The full check once; kept for the next try.
            var (rows, facts, faults, limits) = TryCheck(nowWorn, item, posesPath, step, null);
            full = rows.Select(r => RowJson(r, limits, h)).ToList();
            fullFaults = new JsonArray(faults.Select((f, k) => (JsonNode)f.Json(k + 1)).ToArray());
            CheckCache.Put(key, files, new JsonObject { ["rows"] = new JsonArray(full.Select(r => (JsonNode)r.DeepClone()).ToArray()), ["faults"] = fullFaults.DeepClone(), ["facts"] = facts.DeepClone() });
            (nowFacts, nowFaults, nowLimits) = (facts, faults, limits);
        }
        else if (rowsOption is "quick" or "all" && cached != null)
        {
            nowFacts = cached["facts"]!.AsObject();
            nowLimits = WearLimits.For(nowRecipe);
            nowFromCache = true;
        }
        else
        {
            var (rows, facts, faults, limits) = TryCheck(nowWorn, item, posesPath, step, RowFilter(rowsOption, null, null));
            full = rows.Select(r => RowJson(r, limits, h)).ToList();
            (nowFacts, nowFaults, nowLimits) = (facts, faults, limits);
        }
        var keep = RowFilter(rowsOption, full, fullFaults);
        nowRows = full!.Where(r => keep == null || keep((string)r["name"]!)).ToList();
        JsonObject? nowItems = null;
        if (judge != null)
        {
            var j0 = watch.Elapsed.TotalSeconds;
            nowItems = KitItems(judge, item, item, margin, posesPath, step, keep);
            timing["judge"] = Math.Round(watch.Elapsed.TotalSeconds - j0, 2);
        }
        var nowFaultsJson = nowFaults != null ? new JsonArray(nowFaults.Select((f, k) => (JsonNode)f.Json(k + 1)).ToArray()) : (JsonArray)(fullFaults?.DeepClone() ?? new JsonArray());
        timing["now"] = Math.Round(watch.Elapsed.TotalSeconds - t0, 2);

        // ---- each variant: a copy, the lines, a build, the rows ----
        // Side by side: each variant its own files; the body is loaded once (Kept) and only read.
        Parallel.ForEach(variants, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(variants.Count, Environment.ProcessorCount / 4)) }, v =>
        {
            var b0 = watch.Elapsed.TotalSeconds;
            try
            {
                v.Item = ItemCopy(item, Path.Combine(work, v.Name));
                var (recipe, recipePath) = GarmentRecipeOf(v.Item);
                foreach (var line in v.Lines)
                    if (IsColourLine(line)) v.Said.Add(ApplyColourLine(v.Item, line));
                    else recipe = ApplyLine(recipe, recipePath, v.Item, line, v.Said);
                foreach (var part in recipe.PartShapes.Where(kv => kv.Value.IsIdentity).Select(kv => kv.Key).ToList()) recipe.PartShapes.Remove(part);
                File.WriteAllText(recipePath, recipe.Write());
                GarmentBuild.Run(new BuildOptions { Item = v.Item, Log = v.Said.Add, HandDiscard = true });
                v.BuildSeconds = watch.Elapsed.TotalSeconds - b0;
                var c0 = watch.Elapsed.TotalSeconds;
                (v.Worn, v.Whole, v.Recipe) = GarmentLoad(v.Item, margin ?? nowWorn.Margin.ToString("R", CultureInfo.InvariantCulture));
                var (rows, facts, faults, limits) = TryCheck(v.Worn, item, posesPath, step, keep);
                v.Numbers = rows;
                v.Rows = rows.Select(r => RowJson(r, limits, h)).ToList();
                (v.Facts, v.Faults) = (facts, faults);
                if (judge != null) v.Items = KitItems(judge, item, v.Item, margin, posesPath, step, keep);
                v.CheckSeconds = watch.Elapsed.TotalSeconds - c0;
            }
            catch (Exception e) when (e is ArgumentException or InvalidDataException or IOException or KdlException or FormatException or InvalidOperationException or GarmentPaintedException)
            {
                v.Error = e.Message;
                v.BuildSeconds = watch.Elapsed.TotalSeconds - b0;
            }
        });
        timing["variants"] = Math.Round(watch.Elapsed.TotalSeconds - t0 - timing["now"]!.GetValue<double>(), 2);

        // ---- the comparison ----
        var nowFit = FitSummary(nowFacts, nowItems);
        var rowTable = new JsonArray();
        foreach (var r in nowRows)
        {
            var name = (string)r["name"]!;
            JsonObject Brief(JsonObject x) => new()
            {
                ["verdict"] = x["verdict"]!.DeepClone(), ["score"] = x["score"]!.DeepClone(), ["worst"] = x["worst"]!.DeepClone(),
                ["ownMm"] = Math.Round((double)x["ownDepth"]! * 1000, 1), ["limbMm"] = Math.Round((double)x["limbDepth"]! * 1000, 1),
                ["under"] = x["under"]!.DeepClone(), ["crossings"] = x["crossings"]!.DeepClone(), ["holes"] = x["holes"]!.DeepClone(), ["stretchP99"] = x["stretchP99"]!.DeepClone(),
            };
            var row = new JsonObject { ["row"] = name, ["judged"] = r["judged"]!.DeepClone(), ["now"] = Brief(r) };
            var each = new JsonObject();
            foreach (var v in variants)
            {
                var x = v.Rows.Find(y => (string)y["name"]! == name) ?? v.Rows.Find(y => RowBase((string)y["name"]!) == RowBase(name));
                if (x == null) continue;
                var b = Brief(x);
                var by = Math.Round((double)x["score"]! - (double)r["score"]!, 3);
                bool pass(JsonObject o) => (string)o["verdict"]! == "pass";
                b["change"] = pass(x) && !pass(r) ? "better" : !pass(x) && pass(r) ? "worse" : by < -0.02 ? "better" : by > 0.02 ? "worse" : "same";
                b["by"] = by;
                each[v.Name] = b;
            }
            row["variants"] = each;
            rowTable.Add(row);
        }

        // ---- the montage: a row a variant (the item as it stands first), a column a view ----
        var p0 = watch.Elapsed.TotalSeconds;
        var small = GarmentRender.Small(nowWorn);
        // An item with an opening (as it stands or in a variant): each opening's place close up, the
        // same in every row (framed on its bones' skin), from outside and from under, then the item.
        var openRoots = new List<string>();
        foreach (var rules in new[] { nowRecipe?.Openings ?? [] }.Concat(variants.Select(v => v.Recipe?.Openings ?? [])))
            foreach (var rule in rules)
                for (var b = 0; b < nowWorn.Body.Bones.Count; b++)
                    if (rule.Names(nowWorn.Body.Short[b]) && !(nowWorn.Body.Bones[b].ParentIndex is var parent and >= 0 && rule.Names(nowWorn.Body.Short[parent])) && !openRoots.Contains(nowWorn.Body.Short[b]))
                        openRoots.Add(nowWorn.Body.Short[b]);
        var views = viewsOption != null ? List(viewsOption)
            : mode == "closeups" ? (small ? GarmentRender.ItemSides.Select(s => "item_" + s).ToList() : GarmentRender.CloseUps.Take(8).ToList())
            : openRoots.Count > 0 ? [.. openRoots.Take(2).Select(r => "at_" + r), .. openRoots.Take(2).Select(r => "at_" + r + "_under"), small ? "item_threequarter" : "threequarter"]
            : small ? ["item_front", "item_left", "item_back", "item_top"] : ["front", "left", "back", "threequarter"];
        var colour = mode switch { "closeups" or "gap" => "gap", "plain" => "worn", _ => mode };
        var rowsOfPictures = new List<(string Label, Composed Worn, Composed Whole, GarmentRecipe? Recipe, List<Fault> Faults)> { ("now", nowWorn, nowWhole, nowRecipe, nowFaults ?? []) };
        foreach (var v in variants)
            if (v.Worn != null) rowsOfPictures.Add((v.Name, v.Worn, v.Whole!, v.Recipe, v.Faults));
        var columns = views.Count + Math.Max(0, faultShots);
        const int top = 30;
        // --cell: each picture that many pixels square (the file as large as that takes); else all within --size.
        var tile = cell > 0 ? Math.Max(96, cell) : Math.Max(140, Math.Min(size / columns, (size - top) / rowsOfPictures.Count));
        var sheet = new Canvas(columns * tile, top + rowsOfPictures.Count * tile, new Rgba32(18, 18, 22));
        var title = $"{Path.GetFileNameWithoutExtension(item)}: {mode}{(mode is "gap" or "closeups" ? ": red under, orange < min, green at gap, blue off" : "")}";
        sheet.Text(8, 8, title.Length * 12 > sheet.W ? title[..Math.Max(10, sheet.W / 12 - 1)] : title, new Rgba32(255, 255, 255), 2);
        for (var r = 0; r < rowsOfPictures.Count; r++)
        {
            var (label, worn, whole, recipe, faults) = rowsOfPictures[r];
            var verdict = r == 0 ? (nowRows.Any(x => (bool)x["judged"]! && (string)x["verdict"]! != "pass") ? "fail" : "pass")
                : (variants.First(v => v.Name == label).Rows.Any(x => (bool)x["judged"]! && (string)x["verdict"]! != "pass") ? "fail" : "pass");
            for (var c = 0; c < views.Count; c++)
            {
                var caption = c == 0 ? $"{label} {verdict}\n{views[c]}" : views[c];
                Canvas shot;
                try
                {
                    shot = GarmentRender.Shot(colour == "gap" ? whole : worn, views[c], colour, null, recipe, tile, tile, wire, caption);
                }
                catch (ArgumentException e)
                {
                    shot = new Canvas(tile, tile, new Rgba32(38, 40, 46));
                    shot.Text(6, 6, $"{views[c]}: {e.Message}"[..Math.Min(tile / 6 - 2, views[c].Length + 2 + e.Message.Length)], new Rgba32(255, 120, 120));
                }
                sheet.Blit(shot, c * tile, top + r * tile);
            }
            for (var k = 0; k < faultShots && k < faults.Count; k++)
                sheet.Blit(GarmentFaults.Shot(worn, faults[k], k + 1, recipe, PosesFor(worn.Body.Path, posesPath, worn), tile), (views.Count + k) * tile, top + r * tile);
        }
        sheet.Save(outPng);
        timing["pictures"] = Math.Round(watch.Elapsed.TotalSeconds - p0, 2);

        // ---- keep, save, expect ----
        string? kept = null;
        if (keepOption != "0")
        {
            var chosen = keepOption == "1"
                ? variants.Count == 1 ? variants[0] : throw new ArgumentException($"--keep 1 with {variants.Count} variants: --keep <name> ({string.Join(", ", variants.Select(v => v.Name))})")
                : variants.Find(v => v.Name == keepOption) ?? throw new ArgumentException($"--keep {keepOption}: no such variant ({string.Join(", ", variants.Select(v => v.Name))})");
            if (chosen.Error != null) throw new ArgumentException($"--keep {chosen.Name}: it did not build ({chosen.Error})");
            var said = new List<string>();
            var keptHand = GarmentHand.Guard(item, handDiscard, said.Add);
            var (recipe, recipePath) = GarmentRecipeOf(item);
            foreach (var line in chosen.Lines)
                if (IsColourLine(line)) said.Add(ApplyColourLine(item, line));
                else recipe = ApplyLine(recipe, recipePath, item, line, said);
            foreach (var part in recipe.PartShapes.Where(kv => kv.Value.IsIdentity).Select(kv => kv.Key).ToList()) recipe.PartShapes.Remove(part);
            GarmentHand.RefuseConflicts(recipe, item);
            File.WriteAllText(recipePath, recipe.Write());
            GarmentBuild.Run(new BuildOptions { Item = item, Log = said.Add, Hand = keptHand, HandDiscard = handDiscard });
            kept = chosen.Name;
        }
        var expected = new JsonObject();
        foreach (var v in variants.Where(v => v.Error == null))
        {
            var mine = new[] { v.Item, GarmentFiles.RecipePathFor(v.Item) };
            if (save != null)
            {
                var into = Path.Combine(save, v.Name);
                Directory.CreateDirectory(into);
                foreach (var f in mine) File.Copy(f, Path.Combine(into, Path.GetFileName(f)), true);
            }
            if (expect != null)
            {
                var differs = new JsonArray();
                foreach (var f in mine)
                {
                    var other = Path.Combine(expect, v.Name, Path.GetFileName(f));
                    if (!File.Exists(other)) { differs.Add($"{Path.GetFileName(f)}: no {other}"); continue; }
                    var a = File.ReadAllText(other).Replace("\r\n", "\n").Split('\n');
                    var b = File.ReadAllText(f).Replace("\r\n", "\n").Split('\n');
                    var at = Enumerable.Range(0, Math.Max(a.Length, b.Length)).FirstOrDefault(i => i >= a.Length || i >= b.Length || a[i] != b[i], -1);
                    if (at >= 0) differs.Add($"{Path.GetFileName(f)} line {at + 1}: kept `{(at < a.Length ? a[at] : "(end)")}`, now `{(at < b.Length ? b[at] : "(end)")}`");
                }
                expected[v.Name] = differs.Count == 0 ? "same" : differs;
            }
        }

        // ---- the answer ----
        var result = new JsonObject
        {
            ["item"] = item, ["rows"] = rowsOption, ["rowsChecked"] = new JsonArray(nowRows.Select(r => (JsonNode)(string)r["name"]!).ToArray()),
            ["nowFromCache"] = nowFromCache, ["montage"] = Path.GetFullPath(outPng).Replace('\\', '/'), ["montageLayout"] = new JsonObject { ["top"] = top, ["cell"] = tile, ["columns"] = columns, ["rows"] = rowsOfPictures.Count }, ["montageText"] = $"rows: now, {string.Join(", ", variants.Where(v => v.Worn != null).Select(v => v.Name))}; columns: {string.Join(", ", views)}{(faultShots > 0 ? $", then each row's {faultShots} worst faults" : "")}",
            ["fit"] = new JsonObject
            {
                ["now"] = nowFit,
                ["variants"] = new JsonObject(variants.Where(v => v.Error == null).Select(v =>
                {
                    var s = FitSummary(v.Facts, v.Items);
                    return new KeyValuePair<string, JsonNode?>(v.Name, new JsonObject { ["numbers"] = s, ["againstNow"] = Deltas(nowFit, s) });
                })),
            },
            ["table"] = rowTable,
            ["tableText"] = "per row: verdict, score (the worst measure against its limit, 1 = at it), the measure; each variant's change against now: better | worse | same, by (score)",
            ["variants"] = new JsonArray(variants.Select(v => (JsonNode)new JsonObject
            {
                ["name"] = v.Name, ["lines"] = new JsonArray(v.Lines.Select(l => (JsonNode)l).ToArray()), ["status"] = v.Error == null ? "built" : "error", ["error"] = v.Error,
                ["item"] = v.Item.Replace('\\', '/'), ["said"] = new JsonArray(v.Said.Select(l => (JsonNode)l).ToArray()),
                ["buildSeconds"] = Math.Round(v.BuildSeconds, 2), ["checkSeconds"] = Math.Round(v.CheckSeconds, 2),
                ["pass"] = v.Error == null ? !v.Rows.Any(x => (bool)x["judged"]! && (string)x["verdict"]! != "pass") : null,
                ["faults"] = new JsonArray(v.Faults.Take(8).Select((f, k) => (JsonNode)f.Json(k + 1)).ToArray()),
            }).ToArray()),
            ["nowFaults"] = new JsonArray(nowFaultsJson.Take(8).Select(f => f!.DeepClone()).ToArray()),
            ["kept"] = kept,
            ["timing"] = timing,
        };
        if (expect != null) result["expect"] = expected;
        timing["seconds"] = Math.Round(watch.Elapsed.TotalSeconds, 2);

        // The text: the fit's numbers and the rows, a column a variant.
        var sb = new StringBuilder();
        var names = new List<string> { "now" };
        names.AddRange(variants.Where(v => v.Error == null).Select(v => v.Name));
        sb.Append($"garment try {Path.GetFileName(item)}: {variants.Count} variant(s), rows {rowsOption} ({nowRows.Count}){(nowFromCache ? ", the item's own check kept from before" : "")}, {timing["seconds"]} s\n");
        if (hand.Any) result["hand"] = hand.Json();
        if (hand.CannotCarry) sb.Append($"  NOTE: {Path.GetFileName(item)} was changed by hand ({hand.Found()}){(hand.Legacy ? "; told from a build of its recipe by this version of the tool, so part of it may be the tool's own change since" : "")}: \"now\" is the item as it stands, the variants are built from its source without those edits (`garment source` the item first to try on top of them)\n");
        foreach (var v in variants.Where(v => v.Error != null)) sb.Append($"  {v.Name}: ERROR {v.Error}\n");
        string Cell(string s) => s.Length > 18 ? s[..18] : s;
        sb.Append($"{"",-24}" + string.Concat(names.Select(n => $"{Cell(n),-20}")) + "\n");
        JsonObject Fit(string n) => n == "now" ? nowFit : FitSummary(variants.First(v => v.Name == n).Facts, variants.First(v => v.Name == n).Items);
        // The lines whose numbers differ between the columns, again in a block of their own (first):
        // what a sweep changed, without the rest.
        var differing = new StringBuilder();
        var sectionLegend = false;
        void Line(string label, Func<JsonObject, string> get)
        {
            var cells = names.Select(n => Cell(get(Fit(n)))).ToList();
            var line = $"{label,-24}" + string.Concat(cells.Select(c => $"{c,-20}")) + "\n";
            sb.Append(line);
            if (cells.Distinct().Count() > 1) differing.Append(line);
        }
        Line("nearest mm", f => f["nearestMm"]?.ToString() ?? "-");
        if (nowFit["hug"] != null) Line("hug mean/spread/most", f => f["hug"] is { } x ? $"{x["meanMm"]}/{x["spreadMm"]}/{x["mostMm"]}" : "-");
        if (nowFit["hug"] != null) Line("hug over 3 gaps", f => f["hug"]?["over3Gaps"]?.ToString() ?? "-");
        if (nowFit["hold"] != null) Line("hold rim / scale", f => f["hold"] is { } x ? $"{x["rim"]} / {x["scaleAgainstPlaced"]}" : "-");
        foreach (var region in new[] { "top", "front", "back", "left", "right", "lowest" })
            if (nowFit["hold"]?[region + "Mm"] != null) Line($"  {region} mm (near,med)", f => f["hold"]?[region + "Mm"] is JsonArray a ? $"{a[0]}, {a[1]}" : "-");
        if (nowFit["lays"] is JsonArray nl)
            for (var k = 0; k < nl.Count; k++)
            {
                var kk = k;
                Line($"lay {nl[k]!["bone"]} at/turned", f => f["lays"] is JsonArray l && kk < l.Count ? $"{l[kk]!["at"]} / {l[kk]!["turned"]}" : "-");
            }
        if (nowFit["parts"] is JsonArray np)
            foreach (var part in np)
            {
                var k = part!["part"]!.GetValue<int>();
                JsonNode? Of(JsonObject f) => (f["parts"] as JsonArray)?.FirstOrDefault(x => x!["part"]!.GetValue<int>() == k);
                Line($"part {k} off skin med", f => Of(f)?["medianMm"]?.ToString() ?? "-");
                if (names.Any(n => Of(Fit(n))?["section"] != null))
                {
                    sectionLegend = true;
                    Line($"part {k} section t/w/g", f => Of(f)?["section"] is not { } x ? "-" : x["measured"] != null ? "not measured" : $"t{x["thick"]} w{x["wide"]} g{x["girth"]}");
                    Line($"part {k} edges med/most", f => Of(f)?["edges"]?.ToString() ?? "-");
                }
            }
        Line("not planar / thru itself", f => $"{f["notPlanar"]} / {f["throughItself"]}");
        if (sectionLegend) sb.Append("  (section t/w/g: a rope's thickness, width and girth, the edges round it, after the fit against the model's, median; 1 = kept; not measured: too few vertices a ring to read a section, as fit.*.parts[].section.why says)\n");
        if (nowFit["items"] is JsonObject others)
            foreach (var (other, _) in others)
            {
                JsonNode? Of(JsonObject f) => f["items"]?[other];
                // Against the other item, in the kit: edges of either through the other, and the
                // nearest vertex distance.
                var shortName = other.IndexOf('_') is var u and > 0 && u + 1 < other.Length ? other[(u + 1)..] : other;
                if (shortName.Length > 10) shortName = shortName[..10];
                sb.Append($"against {other} in {Path.GetFileName(judge)} (cross: edges of either through the other; near: nearest vertices):\n");
                Line($"vs {shortName} rest x/near", f => Of(f) is { } x ? $"{x["restCrossings"]} / {x["restNearestMm"]} mm" : "-");
                Line($"vs {shortName} rows cross", f => Of(f) is { } x ? $"{x["crossingRows"]} of {x["rows"]}" : "-");
                Line($"vs {shortName} worst x", f => Of(f) is { } x ? $"{x["worstCrossings"]} {x["worstRow"]}" : "-");
                Line($"vs {shortName} nearest", f => Of(f) is { } x ? $"{x["nearestMm"]} mm {x["nearestRow"]}" : "-");
            }
        foreach (var r in rowTable)
        {
            var name = (string)r!["row"]!;
            string Of(string n)
            {
                var x = n == "now" ? r["now"] : r["variants"]![n];
                if (x == null) return "-";
                var v = (string)x["verdict"]! == "pass" ? "pass" : "FAIL";
                return n == "now" ? $"{v} {x["score"]}" : $"{v} {x["score"]} {x["change"]}";
            }
            var rowLine = $"{(name.Length > 23 ? name[..23] : name),-24}" + string.Concat(names.Select(n => $"{Cell(Of(n)),-20}")) + ((bool)r["judged"]! ? "" : " (hard)") + "\n";
            sb.Append(rowLine);
            if (names.Select(n => string.Join(' ', Of(n).Split(' ').Take(2))).Distinct().Count() > 1) differing.Append(rowLine);
        }
        foreach (var v in variants.Where(v => v.Error == null && v.Faults.Count > 0))
            sb.Append($"{v.Name}: {v.Faults.Count} faults, the worst: {v.Faults[0].Stage}: {v.Faults[0].What}\n");
        sb.Append($"montage {result["montage"]} ({result["montageText"]})\n");
        if (variants.Count > 0)
        {
            var header = $"{"",-24}" + string.Concat(names.Select(n => $"{Cell(n),-20}")) + "\n";
            var first = sb.ToString().IndexOf('\n') + 1;
            sb.Insert(first, differing.Length > 0 ? $"what differs between the columns (all of it below):\n{header}{differing}\n" : "nothing differs between the columns in the numbers below\n\n");
        }
        result["differs"] = differing.ToString();
        result["text"] = sb.ToString();
        Log.Info(sb.ToString());
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        var anyFail = variants.Any(v => v.Error != null);
        return anyFail ? 1 : 0;
    }
}
