//
//  `MeshConvert garment ...`: worn items and kits (Garment/; README "Worn items").
//  A garment modelled by itself is fitted to a rigged body at rest and weighted to its bones (an
//  item: a variant of the body with only the garment's surface), items are worn as a kit (a
//  variant that lists them), and both are checked with numbers and looked at in pictures.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string GarmentUsage =
        "  garment <static.mesh> <body.mesh> <item.mesh> [--offset x,y,z] [--scale s]   fit the garment to the body and weight it: the item\n" +
        "          (a variant of the body), its recipe <item>.recipe and its source <item>.source beside it\n" +
        "          a new item: [--box <picture-box.json>] [--hold <Bone>] [--lay <Bone>] [--touch \"Bone,Bone*\"] [--open \"Bone,Bone*\" [--margin m] [--swing deg]]\n" +
        "  garment <item.mesh>                                  again from its source and recipe\n" +
        "          both: [--painted keep|replace] [--moved replace] [--check 0] [--json <file>]; weights painted and vertices moved by hand are kept\n" +
        "          every command that writes the item refuses (exit 3) what was changed by hand that it cannot carry (topology; an opened item's rim,\n" +
        "          gradients, sharp edges): `garment source <item>` takes the item as it stands, --hand discard drops those edits on purpose\n" +
        "  garment place <item> offset <x> <y> <z> | nudge <dx> <dy> <dz> | scale <s> | turn <x> <y> <z> | box <picture-box.json>\n" +
        "  garment hold <item> <Bone> [--fit 0] [--rim <y>|none] [--seat auto|cap|ring|face] [--under <m>] | off     the whole item rigid on one bone, sat on the skin, its lowest point at the rim;\n" +
        "          a ring round the bone's part (goggles' strap round a head) is seated round it at its height, clear by the gap all round (seat auto finds it);\n" +
        "          a face plate (open at the back, in front of the part: a mask) is sized per axis and pushed onto the face to the gap (seat auto finds it);\n" +
        "          --under <m>: the plate may go that deep under the skin at its nearest, to sit nearer the face\n" +
        "  garment touch <item> <Bone|Bone*>... | none            skin the item passes by by design (an ear under a flap): out of the fit, measured, never failed\n" +
        "  garment open <item> <Bone|Bone*>... [--margin m] [--edge m] [--smooth n] [--swing deg] | off [<Bone|Bone*>...]   an opening where those bones' skin passes through\n" +
        "          the item (an ear through a helmet or a hood), the skin grown by the margin (default the fit's gap); within --edge of the item's\n" +
        "          edge (default 1.5% of the body's height; 0 never) it runs out to it; a shell's two walls joined round it; out of the fit, judged\n" +
        "  garment lay <item> <Bone> [--part n|all] [--at 0..1] [--roll deg] [--flip 1] | off [--part n]   a tube along a bone (its own axis onto the bone's)\n" +
        "  garment mirror <item> <out item>                     the other side's item: source and recipe mirrored, fitted on its own side\n" +
        "  garment fit <item> gap|min|reach|blend|smooth|iterations|coarse <value> | ignore <Bone,Bone*|none> | lean <0..1>   lean: the garment's depth\n" +
        "          middle moved onto the body's (trunk, neck, head) by height: a straight model on a body that leans\n" +
        "  garment hang <item> \"<selection>\" | add \"<selection>\" | none | follow <0..1>   where the cloth keeps its own shape; follow: how far toward the legs\n" +
        "  garment part <item> <n> rigid | cloth                       a connected part (0 the largest): unbent with one weight set, or cloth\n" +
        "  garment part <item> <n> from all|top                        its weight set: the cloth under all of it (the default) or beside its upper third (it hangs from there)\n" +
        "  garment part <item> <n> weights <Bone> <w> [...] | weights off   its weight set given outright\n" +
        "  garment part <item> <n> move <dx> <dy> <dz> | turn <x> <y> <z> | scale <sx> <sy> <sz> | reset   its shape before the fit, about its middle (the part list's `centre`)\n" +
        "  garment part <item> <n> rope | kind rope|cloth             a rope, strap or belt: its centre line laid on the skin at half its section + the gap, the section carried whole\n" +
        "  garment part <item> <n> gap <m> | gap off                   that part's own gap off the skin (else the fit's)\n" +
        "  garment part <item> <n> ride <m> | ride off                 it hangs from part m (a strip from a belt): its top edge follows m in the fit and in motion\n" +
        "  garment limit <item> <region> <share> [--bones \"A B*\"] | reset   own skin through the cloth limited by region (default: shoulders 0.002)\n" +
        "  garment skirt <item> off | on | below <joint|y> | blend|share|full|middle <value> | root <Bone> | legs <Left> <Right>\n" +
        "  garment drape <item> off | on [<m>] | reach <m> | arms <Bone> [<Bone> ...]   open cloth over an arm: what lies on an arm\n" +
        "          (within on, 0.03) follows it, what is farther than reach (0.16) from every arm follows the body, what lies between\n" +
        "          takes the arm's move by a share spread over the cloth (recipe: skin { drape arms=\"LeftArm RightArm\" on=0.03 reach=0.16 })\n" +
        "  garment skin <item> smooth|rigid <value>\n" +
        "  garment weight <item> assign <Bone> <weight> [--mode replace|add] | smooth <iterations> | undo | clear   [--where \"<selection>\"]\n" +
        "  garment unpaint <item> [--where \"<selection>\"]       drop weights painted by hand (skinned again there)\n" +
        "  garment unpin <item> [--where \"<selection>\"]         drop vertices moved by hand (fitted again)\n" +
        "  garment source <item>                                take the item as it stands (after a clean-up by hand): its surface, in place, becomes its\n" +
        "          source; nothing of the fit, the part shapes or the opening is applied again; weights kept as painted\n" +
        "  garment accept <item> [--work <folder>]               the item is final (= MeshConvert accept): its recipe, source, a mirror's record and cached checks removed, the .mesh\n" +
        "          and .meta stay as they are; a hand-edited master from then on: nothing rebuilds it (exit 3), the in-place commands change it as it stands\n" +
        "  on a final item, in place: garment reskin <item> [--where \"<selection>\"] [--border 2] | weight <item> assign <Bone> <w> | smooth <n> [--where ...]\n" +
        "          | part <item> <n> weights <Bone> <share> ... | part <item> <n> move|turn|scale <x> <y> <z> | open <item> <Bones> [--margin m] | gradient <item> <old>=<new> [--where ...]\n" +
        "  garment mirror <final item> <out>                    the other side's final item from it as it stands ([--start-over 1] replaces <out>)\n" +
        "  garment <static> <body> <item> --start-over 1        start an item (final or fitted) over from a model, on purpose\n" +
        "  garment colours <item> <coloured.mesh>            each face's gradient from another conversion of the same garment (same faces in\n" +
        "          the same order); nothing else changes: the fit, the weights and what was painted by hand stay\n" +
        "  garment kit <kit.mesh> <body.mesh> <item.mesh>... [--cover 0] [--margin m]   the kit: the body wearing the items\n" +
        "  garment check <item|kit> [--poses <file>] [--clips all|none|a,b] [--step n] [--margin m] [--faults <folder>] [--json <file>] [--report <file.txt>]\n" +
        "          every pose and clip judged against limits; a fault list, worst first, with the command likely to put each right\n" +
        "          (--faults: a close-up of each, <name>_fault_<n>.png, and <name>_faults.png at most --size px, 1024); exit 2 when anything is over a limit\n" +
        "  garment shot <item|kit> <out.png> --view <name> [--mode worn|gap|weights|palette] [--pose <name> | --clip <name> --frame <n>] [--size 720x880] [--wire 1] [--caption 0]\n" +
        "  garment sheet <item|kit> <out.png> --kind rest|closeups|weights|poses|clips|worst|cover [--size 1024: the longest side, 0 as drawn]\n" +
        "  garment sheets <item|kit> <folder> [--size 1024]     every sheet and the check, under fixed names\n" +
        "          selection: sphere x y z r | box x0 y0 z0 x1 y1 z1 | above <joint|y> | below <joint|y> | side left|right | part <n> | all, joined by ;\n";

    // The longest side of a sheet by default (--size: larger, 0 as drawn): a picture a model reads cheaply.
    private const int PictureSize = 1024;

    // Exit codes of every garment command, as the rig's: 0 done (and nothing over a limit), 2 over
    // a limit (check, sheets, a build whose rest fails), 1 an error.
    private static int GarmentCommand(string[] args)
    {
        try
        {
            return GarmentDispatch(args);
        }
        catch (GarmentPaintedException e)
        {
            // What was changed by hand that the command cannot carry, or weights with no marks: exit 3.
            Log.Error(e.Message);
            return GarmentBuild.PaintedExit;
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or NotSupportedException or IOException or KdlException or FormatException)
        {
            Log.Error(e.Message);
            return 1;
        }
    }

    private static int GarmentDispatch(string[] args)
    {
        if (args.Length == 0) throw new ArgumentException("garment:\n" + GarmentUsage);
        // An item with no recipe (a hand-edited master): the verbs with an in-place form act on it as it stands, the others refuse.
        if (GarmentInPlace(args) is { } inPlace) return inPlace;
        return args[0] switch
        {
            "place" or "fit" or "hang" or "part" or "skirt" or "drape" or "skin" or "weight" or "hold" or "touch" or "open" or "lay" or "limit" => GarmentAdjust(args),
            "mirror" => GarmentMirror(args[1..]),
            "unpaint" or "unpin" => GarmentForget(args),
            "source" => GarmentSource(args[1..]),
            "accept" => AcceptCommand(args[1..]),
            "reskin" => GarmentReskin(args[1..]),
            "colours" or "colors" => GarmentColours(args[1..]),
            "kit" => GarmentKit(args[1..]),
            "check" => GarmentCheckCommand(args[1..]),
            "shot" => GarmentShot(args[1..]),
            "sheet" => GarmentSheet(args[1..]),
            "sheets" => GarmentSheets(args[1..]),
            "set" => GarmentSetCommand(args[1..]),
            "try" => GarmentTryCommand(args[1..]),
            "close" => CloseCommand(args[1..]),
            _ => GarmentMake(args),
        };
    }

    private static BuildOptions PaintedOptions(Dictionary<string, string> opts, BuildOptions o)
    {
        switch (Take(opts, "painted"))
        {
            case null: break;
            case "keep": o.KeepUnmarked = true; break;
            case "replace": o.ReplacePainted = true; break;
            default: throw new ArgumentException("--painted keep | replace");
        }
        switch (Take(opts, "moved"))
        {
            case null or "keep": break;
            case "replace": o.ReplaceMoved = true; break;
            default: throw new ArgumentException("--moved keep | replace");
        }
        o.HandDiscard = GarmentHand.Discard(Take(opts, "hand"));
        return o;
    }

    // `said`: what the command changed in the recipe, for the log and the JSON. `json`: the whole
    // result (the item, its recipe, the fit's notes, the hold, the lays, the rest check).
    private static int GarmentBuilt(BuildOptions o, bool check, string? json = null, List<string>? said = null)
    {
        var lines = said ?? [];
        foreach (var line in lines) Log.Info(line);
        o.Log = line => { lines.Add(line); Log.Info(line); };
        Built built;
        try
        {
            built = GarmentBuild.Run(o);
        }
        catch (GarmentPaintedException e)
        {
            Log.Error(e.Message);
            return GarmentBuild.PaintedExit;
        }
        var g = built.Fit.Garment;
        Log.Info($"wrote {built.Item} ({g.File.Vertices.Count} vertices, {g.PartCount} parts, {built.Fit.Rigid.Count(r => r)} rigid; {built.Recipe.Painted.Count} painted, {built.Recipe.Moved.Count} moved vertices kept) and {built.RecipePath}{(built.NewRecipe ? " (new)" : "")} in {built.Seconds:0.0} s");
        var report = new JsonObject
        {
            ["item"] = built.Item, ["recipe"] = built.RecipePath, ["source"] = built.SourcePath, ["body"] = built.BodyPath, ["newRecipe"] = built.NewRecipe,
            ["seconds"] = Math.Round(built.Seconds, 2), ["vertices"] = g.File.Vertices.Count, ["parts"] = g.PartCount, ["rigidParts"] = built.Fit.Rigid.Count(r => r),
            ["painted"] = built.Recipe.Painted.Count, ["moved"] = built.Recipe.Moved.Count, ["paintedTaken"] = built.PaintedTaken, ["movedTaken"] = built.MovedTaken,
            ["log"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray()), ["notes"] = new JsonArray(built.Fit.Notes.Select(n => (JsonNode)n).ToArray()),
        };
        // The faces the fit bent off their plane, cut (Planar.cs): how many, into how many, which.
        report["planarCut"] = built.Planar.Json();
        if (built.Opening is { } opening) report["opening"] = opening.Report;
        if (built.Hand is { Any: true } hand) report["hand"] = hand.Json();
        if (built.Stale != null) report["stale"] = built.Stale;
        if (built.Recipe.Adopted) report["adopted"] = true;
        if (built.Fit.Held is { } held)
            report["held"] = new JsonObject
            {
                ["scale"] = Math.Round(held.Scale, 5), ["offset"] = new JsonArray(Math.Round(held.Offset.X, 5), Math.Round(held.Offset.Y, 5), Math.Round(held.Offset.Z, 5)),
                ["rim"] = Math.Round(held.Rim, 5), ["clearance"] = Math.Round(held.Clearance, 5), ["seat"] = held.Seat,
                ["ring"] = held.Ring is not { } ring ? null : new JsonObject
                {
                    ["why"] = ring.Why, ["ringParts"] = new JsonArray(ring.RingParts.Select(x => (JsonNode)x).ToArray()), ["perAxis"] = ring.PerAxis,
                    ["scaleAcross"] = Math.Round(ring.ScaleAcross, 4), ["scaleDepth"] = Math.Round(ring.ScaleDepth, 4),
                    ["shift"] = new JsonArray(Math.Round(ring.Shift.X, 4), Math.Round(ring.Shift.Y, 4), Math.Round(ring.Shift.Z, 4)),
                    ["itemPlanMm"] = new JsonArray(Math.Round(ring.ItemPlan.Across * 1000, 1), Math.Round(ring.ItemPlan.Depth * 1000, 1)),
                    ["partPlanMm"] = new JsonArray(Math.Round(ring.PartPlan.Across * 1000, 1), Math.Round(ring.PartPlan.Depth * 1000, 1)),
                    ["sidesMm"] = new JsonObject { ["left"] = Math.Round(ring.Sides[0] * 1000, 1), ["right"] = Math.Round(ring.Sides[1] * 1000, 1), ["front"] = Math.Round(ring.Sides[2] * 1000, 1), ["back"] = Math.Round(ring.Sides[3] * 1000, 1) },
                    ["frontMm"] = ring.Front is { } f ? new JsonArray(Math.Round(f.Least * 1000, 1), Math.Round(f.Median * 1000, 1), Math.Round(f.Most * 1000, 1)) : null,
                    ["notes"] = new JsonArray(ring.Notes.Select(x => (JsonNode)x).ToArray()),
                },
            };
        var exit = 0;
        if (check)
        {
            var worn = Worn.Read(built.Item)!.Compose();
            var subject = WearSubject.Make(worn, 0);
            var rest = subject.AtRest();
            rest.Verdict = subject.Limits.Judge(rest, worn.Body.Mesh.H, true);
            var facts = GarmentCheck.RestFacts(subject);
            Log.Info(GarmentCheck.Table(facts, [rest]));
            facts["rows"] = new JsonArray(rest.Json());
            report["rest"] = facts;
            exit = rest.Under + rest.Crossings > 0 ? 2 : 0;
        }
        report["status"] = exit == 0 ? "pass" : "fail";
        if (json != null) File.WriteAllText(json, report.ToJsonString(Indented));
        return exit;
    }

    // A new item's recipe settings from the command line, before its first fit.
    private static Action<GarmentRecipe, Rigged, GarmentMesh>? MakeEdits(Dictionary<string, string> opts, List<string> said)
    {
        var box = Take(opts, "box");
        var hold = Take(opts, "hold");
        var touch = Take(opts, "touch");
        var lay = Take(opts, "lay");
        var open = Take(opts, "open");
        var openMargin = Take(opts, "margin");
        var openSwing = Take(opts, "swing");
        if (box == null && hold == null && touch == null && lay == null && open == null) return null;
        void Say(string line)
        {
            said.Add(line);
            Log.Info(line);
        }
        return (recipe, body, g) =>
        {
            if (touch != null)
            {
                recipe.Touch = touch == "none" ? [] : List(touch);
                Say($"touch: {string.Join(' ', recipe.Touch)}");
            }
            if (hold != null) Say(GarmentEdits.SetHold(recipe, body, hold, true, null));
            if (box != null) Say(GarmentEdits.ApplyBox(recipe, body, g, box));
            if (lay != null) Say(GarmentEdits.SetLay(recipe, body, g, lay, -1, null, 0, false));
            if (open != null)
            {
                var bones = List(open);
                foreach (var name in bones)
                    if (!body.Short.Any(new OpenRule { Bones = [name] }.Names)) throw new ArgumentException($"--open: no bone of {Path.GetFileName(body.Path)} is named {name}");
                var rule = new OpenRule
                {
                    Bones = bones, Margin = openMargin != null ? float.Parse(openMargin, CultureInfo.InvariantCulture) : recipe.Gap,
                    Swing = openSwing != null ? float.Parse(openSwing, CultureInfo.InvariantCulture) : null,
                };
                rule.Edge = rule.EdgeFor(body.Mesh.H);
                recipe.Openings.Add(rule);
                Say($"open: {rule.Key}: opened where their skin passes through, {rule.Margin * 1000:0.#} mm round it (their skin out of the fit)");
            }
        };
    }

    private static int GarmentMake(string[] args)
    {
        var (positional, opts) = Parse(args);
        var o = new BuildOptions();
        if (Take(opts, "offset") is { } offset) o.Offset = Vec(offset, "--offset");
        if (opts.ContainsKey("scale")) o.Scale = (float)Num(opts, "scale", 1);
        var check = Num(opts, "check", 1) != 0;
        var json = Take(opts, "json");
        o.Stop = Take(opts, "stop") ?? "";
        o.StartOver = Num(opts, "start-over", 0) != 0;
        if (o.Stop is not ("" or "place" or "coarse" or "wrap")) throw new ArgumentException("--stop place | coarse | wrap");
        if (o.Stop.Length > 0) check = false;
        var said = new List<string>();
        o.Edit = MakeEdits(opts, said);
        PaintedOptions(opts, o);
        NoMore(opts);
        switch (positional.Count)
        {
            case 1: o.Item = positional[0]; break;
            case 3: (o.Source, o.Body, o.Item) = (positional[0], positional[1], positional[2]); break;
            default: throw new ArgumentException("garment <static.mesh> <body.mesh> <item.mesh> | garment <item.mesh>\n" + GarmentUsage);
        }
        if (o.StartOver && positional.Count != 3) throw new ArgumentException("--start-over 1: garment <static.mesh> <body.mesh> <item.mesh> --start-over 1 (the item made again from that model)");
        // A fresh fit onto a file that is no fitted item (no garment recipe beside it): only on purpose.
        if (positional.Count == 3 && !o.StartOver && File.Exists(o.Item) && !GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(Path.GetFullPath(o.Item))) && !GarmentFinal.Is(o.Item))
            Master.Exists(o.Item, "garment", false, $"MeshConvert garment {positional[0]} {positional[1]} {positional[2]} --start-over 1");
        if (o.Edit != null && positional.Count == 3 && !o.StartOver && File.Exists(GarmentFiles.RecipePathFor(Path.GetFullPath(o.Item))))
            throw new ArgumentException($"--box, --hold, --lay and --touch set a new item's recipe; {Path.GetFileName(o.Item)} has one: use `garment place <item> box`, `garment hold`, `garment lay`, `garment touch`");
        return GarmentBuilt(o, check, json, said);
    }

    private static (GarmentRecipe Recipe, string Path) GarmentRecipeOf(string item)
    {
        var path = GarmentFiles.RecipePathFor(item);
        GarmentFinal.Refuse(item);
        if (!GarmentRecipe.IsGarment(path)) throw new ArgumentException($"no garment recipe {path}: make the item first (MeshConvert garment <static.mesh> <body.mesh> {Path.GetFileName(item)})");
        return (GarmentRecipe.Read(path), path);
    }

    private static int GarmentAdjust(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count < 3) throw new ArgumentException(GarmentUsage);
        var item = positional[1];
        var apply = Num(opts, "apply", 1) != 0;
        var json = Take(opts, "json");
        var checkRest = Num(opts, "check", 1) != 0;
        var o = PaintedOptions(opts, new BuildOptions { Item = item });
        var said = new List<string>();
        o.Hand = GarmentHand.Guard(item, o.HandDiscard, said.Add);
        var (recipe, recipePath) = GarmentRecipeOf(item);
        AdjustRecipe(positional[0], item, positional.Skip(2).ToList(), opts, recipe, recipePath, said);
        NoMore(opts);
        return GarmentWritten(item, recipe, recipePath, said, apply, checkRest, json, o);
    }

    // The recipe written; built again (and its rest checked) unless `apply` is off.
    private static int GarmentWritten(string item, GarmentRecipe recipe, string recipePath, List<string> said, bool apply, bool checkRest, string? json, BuildOptions o)
    {
        foreach (var part in recipe.PartShapes.Where(kv => kv.Value.IsIdentity).Select(kv => kv.Key).ToList()) recipe.PartShapes.Remove(part);
        GarmentHand.RefuseConflicts(recipe, item);
        File.WriteAllText(recipePath, recipe.Write());
        if (!apply)
        {
            foreach (var line in said) Log.Info(line);
            Log.Info($"wrote {recipePath} (not applied: run `MeshConvert garment {item}`)");
            if (json != null) File.WriteAllText(json, new JsonObject { ["item"] = Path.GetFullPath(item), ["recipe"] = recipePath, ["applied"] = false, ["log"] = new JsonArray(said.Select(l => (JsonNode)l).ToArray()) }.ToJsonString(Indented));
            return 0;
        }
        return GarmentBuilt(o, checkRest, json, said);
    }

    // One adjust command (`garment <verb> <item> <rest...> --options`) applied to a recipe in memory.
    private static void AdjustRecipe(string verb, string item, List<string> rest, Dictionary<string, string> opts, GarmentRecipe recipe, string recipePath, List<string> said)
    {
        if (rest.Count == 0) throw new ArgumentException(GarmentUsage);
        GarmentHand.RefuseVerb(recipe, verb, rest, item);
        var where = Take(opts, "where");
        var mode = Take(opts, "mode") ?? "replace";
        var partOption = Take(opts, "part");
        var atOption = Take(opts, "at");
        var roll = (float)Num(opts, "roll", 0);
        var flip = Num(opts, "flip", 0) != 0;
        var fitOption = Num(opts, "fit", 1) != 0;
        var rimOption = Take(opts, "rim");
        var bonesOption = Take(opts, "bones");
        var marginOption = Take(opts, "margin");
        var edgeOption = Take(opts, "edge");
        var smoothOption = Take(opts, "smooth");
        var swingOption = Take(opts, "swing");
        var seatOption = Take(opts, "seat");
        var underOption = Take(opts, "under");
        float Number(int k) => k < rest.Count && float.TryParse(rest[k], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : throw new ArgumentException(GarmentUsage);
        Vector3 Three(int k) => new(Number(k), Number(k + 1), Number(k + 2));
        Rigged Body() => Rigged.Load(GarmentFiles.Resolve(recipePath, recipe.Body));
        GarmentMesh Source() => GarmentMesh.Build(RigFile.Read(GarmentFiles.SourcePathFor(Path.GetFullPath(item))));
        switch (verb)
        {
            case "place":
                switch (rest[0])
                {
                    case "offset": recipe.Offset = new Vector3(Number(1), Number(2), Number(3)); break;
                    case "nudge": recipe.Offset += new Vector3(Number(1), Number(2), Number(3)); break;
                    case "scale": recipe.Scale = Number(1); break;
                    case "turn": recipe.Turn = Three(1); break;
                    case "box":
                        if (rest.Count != 2) throw new ArgumentException("garment place <item> box <picture-box.json>");
                        said.Add(GarmentEdits.ApplyBox(recipe, Body(), Source(), rest[1]));
                        break;
                    default: throw new ArgumentException("garment place <item> offset <x> <y> <z> | nudge <dx> <dy> <dz> | scale <s> | turn <x> <y> <z> | box <picture-box.json>");
                }
                break;
            case "hold":
                if (rest[0] is "off" or "none") { recipe.Hold = null; said.Add("hold: off (the item is cloth again)"); break; }
                said.Add(GarmentEdits.SetHold(recipe, Body(), rest[0], fitOption, rimOption is null or "none" ? null : float.Parse(rimOption, CultureInfo.InvariantCulture), seatOption,
                    underOption == null ? null : float.Parse(underOption, CultureInfo.InvariantCulture)));
                if (rimOption == "none") recipe.Hold!.Rim = null;
                break;
            case "touch":
                recipe.Touch = rest[0] == "none" ? [] : rest.SelectMany(List).ToList();
                said.Add(recipe.Touch.Count == 0 ? "touch: none" : $"touch: {string.Join(' ', recipe.Touch)} (passed by by design: out of the fit, measured and never failed by the check)");
                break;
            case "open":
            {
                if (rest[0] is "off" or "none")
                {
                    var which = rest.Skip(1).SelectMany(List).ToList();
                    var dropped = recipe.Openings.RemoveAll(o => which.Count == 0 || o.Key == string.Join(' ', which) || o.Bones.All(which.Contains));
                    said.Add(dropped == 0 ? "open: there was no such opening" : $"open: off ({dropped} dropped; the item is whole again)");
                    break;
                }
                var bones = rest.SelectMany(List).ToList();
                var body = Body();
                foreach (var name in bones)
                {
                    var probe = new OpenRule { Bones = [name] };
                    if (!body.Short.Any(probe.Names)) throw new ArgumentException($"garment open: no bone of {Path.GetFileName(body.Path)} is named {name}");
                }
                var key = string.Join(' ', bones);
                var rule = recipe.Openings.Find(o => o.Key == key);
                if (rule == null) recipe.Openings.Add(rule = new OpenRule { Bones = bones });
                rule.Margin = marginOption != null ? float.Parse(marginOption, CultureInfo.InvariantCulture) : rule.Margin ?? recipe.Gap;
                rule.Edge = edgeOption != null ? float.Parse(edgeOption, CultureInfo.InvariantCulture) : rule.Edge ?? rule.EdgeFor(body.Mesh.H);
                if (smoothOption != null) rule.Smooth = int.Parse(smoothOption, CultureInfo.InvariantCulture);
                if (swingOption != null) rule.Swing = swingOption is "none" or "off" ? null : float.Parse(swingOption, CultureInfo.InvariantCulture);
                if (rule.Swing is <= 0 or > 180) throw new ArgumentException("garment open: --swing <degrees>, above 0 and at most 180 (none: as the poses say)");
                if (rule.Margin < 0 || rule.Edge < 0 || rule.Smooth < 0) throw new ArgumentException("garment open: --margin, --edge and --smooth are 0 or more");
                said.Add($"open: {key}: the item opened where their skin passes through it, {rule.Margin * 1000:0.#} mm round it; " +
                         (rule.Edge > 0 ? $"within {rule.Edge * 1000:0.#} mm of the item's edge it runs out to it" : "never run out to the item's edge") + " (their skin is out of the fit, and judged by the check)");
                break;
            }
            case "lay":
            {
                var part = partOption is null or "all" ? -1 : int.Parse(partOption, CultureInfo.InvariantCulture);
                if (rest[0] is "off" or "none")
                {
                    recipe.Lays.RemoveAll(l => partOption == null || l.Part == part);
                    said.Add("lay: off");
                    break;
                }
                said.Add(GarmentEdits.SetLay(recipe, Body(), Source(), rest[0], part, atOption == null ? null : float.Parse(atOption, CultureInfo.InvariantCulture), roll, flip, where == null ? null : GarmentRecipe.ParseSelects(where)));
                break;
            }
            case "limit":
            {
                if (rest.Count < 2 && rest[0] != "reset") throw new ArgumentException("garment limit <item> <region> <share of the height> [--bones \"A B C*\"] | reset");
                if (rest[0] == "reset") { recipe.Limits.Clear(); said.Add("limits: the defaults"); break; }
                recipe.Limits.RemoveAll(l => l.Name == rest[0]);
                recipe.Limits.Add(new RegionLimit { Name = rest[0], Through = Number(1), Bones = bonesOption == null ? [] : Recipe.Words(bonesOption) });
                said.Add($"limit: {rest[0]} {Number(1)} of the height");
                break;
            }
            case "fit":
                switch (rest[0])
                {
                    case "gap": recipe.Gap = Number(1); break;
                    case "min": recipe.Min = Number(1); break;
                    case "reach": recipe.Reach = Number(1); break;
                    case "blend": recipe.Blend = Number(1); break;
                    case "smooth": recipe.Smooth = (int)Number(1); break;
                    case "iterations": recipe.Iterations = (int)Number(1); break;
                    case "coarse": recipe.Coarse = (int)Number(1); break;
                    case "lean": recipe.Lean = Math.Clamp(Number(1), 0, 1); break;
                    case "ignore": recipe.Ignore = rest.Count > 1 && rest[1] != "none" ? Recipe.Words(string.Join(' ', rest.Skip(1))) : []; break;
                    default: throw new ArgumentException("garment fit <item> gap|min|reach|blend|smooth|iterations|coarse|lean <value> | ignore <bones|none>");
                }
                break;
            case "hang":
                if (rest[0] == "none") recipe.Hang.Clear();
                else if (rest[0] == "follow") recipe.Follow = Math.Clamp(Number(1), 0, 1);
                else if (rest[0] == "add") recipe.Hang.Add(GarmentRecipe.ParseSelects(string.Join(' ', rest.Skip(1))));
                else recipe.Hang = [GarmentRecipe.ParseSelects(string.Join(' ', rest))];
                break;
            case "part":
                var number = (int)Number(0);
                const string partUsage = "garment part <item> <n> rigid | cloth | rope | kind rope|cloth | gap <m>|off | ride <m>|off | from all|top | weights <Bone> <w> [<Bone> <w> ...] | weights off | move <dx> <dy> <dz> | turn <x> <y> <z> | scale <sx> <sy> <sz> | reset | on <m>|off";
                PartShape Shape() => recipe.PartShapes.TryGetValue(number, out var s) ? s : recipe.PartShapes[number] = new PartShape();
                switch (rest.Count > 1 ? rest[1] : "")
                {
                    case "move": Shape().Move = Three(2); break;
                    case "turn": Shape().Turn = Three(2); break;
                    case "scale":
                        var scale = Three(2);
                        if (scale.X <= 0 || scale.Y <= 0 || scale.Z <= 0) throw new ArgumentException("garment part <item> <n> scale: each above 0");
                        Shape().Scale = scale;
                        break;
                    case "reset": recipe.PartShapes.Remove(number); break;
                    case "on":
                        if (rest.Count == 3 && rest[2] is "off" or "none") { recipe.PartOn.Remove(number); break; }
                        recipe.PartOn[number] = (int)Number(2);
                        recipe.Rigid[number] = true;
                        break;
                    case "rigid": recipe.Rigid[number] = true; recipe.Ropes.Remove(number); break;
                    case "rope" or "kind" when rest.Count == 2 || rest[2] == "rope":
                        recipe.Ropes.Add(number);
                        recipe.Rigid[number] = false;
                        recipe.RigidFromTop.Remove(number);
                        recipe.RigidWeights.Remove(number);
                        recipe.PartOn.Remove(number);
                        said.Add($"part {number}: a rope (strap, belt): its centre line laid on the skin at half its section plus the gap, the section carried whole along it (a channel's open side to the skin)");
                        break;
                    case "gap":
                        if (rest.Count == 3 && rest[2] is "off" or "none") { recipe.PartGap.Remove(number); said.Add($"part {number}: the fit's gap ({recipe.Gap})"); break; }
                        if (Number(2) < 0) throw new ArgumentException("garment part <item> <n> gap <m>: 0 or more");
                        recipe.PartGap[number] = Number(2);
                        said.Add($"part {number}: its own gap {Number(2)} m off the skin (the rest of the item {recipe.Gap})");
                        break;
                    case "ride":
                        if (rest.Count == 3 && rest[2] is "off" or "none") { recipe.PartRide.Remove(number); said.Add($"part {number}: rides nothing"); break; }
                        if ((int)Number(2) == number) throw new ArgumentException("garment part <item> <n> ride <m>: another part");
                        recipe.PartRide[number] = (int)Number(2);
                        recipe.Rigid[number] = false;
                        said.Add($"part {number}: hangs from part {(int)Number(2)}: its top edge follows that part in the fit and in motion, the rest hangs (the hang and skirt rules)");
                        break;
                    case "cloth" or "kind" when rest.Count == 2 || rest[2] == "cloth":
                        recipe.Ropes.Remove(number);
                        recipe.Rigid[number] = false;
                        recipe.RigidFromTop.Remove(number);
                        recipe.RigidWeights.Remove(number);
                        break;
                    case "from":
                        recipe.Rigid[number] = true;
                        if (rest.Count != 3 || rest[2] is not ("top" or "all")) throw new ArgumentException(partUsage);
                        if (rest[2] == "top") recipe.RigidFromTop.Add(number);
                        else recipe.RigidFromTop.Remove(number);
                        break;
                    case "weights":
                        recipe.Rigid[number] = true;
                        if (rest.Count == 3 && rest[2] == "off") { recipe.RigidWeights.Remove(number); break; }
                        if (rest.Count < 4 || rest.Count % 2 != 0) throw new ArgumentException(partUsage);
                        var given = new List<(string Bone, float W)>();
                        for (var k = 2; k < rest.Count; k += 2) given.Add((rest[k], Number(k + 1)));
                        if (given.Count > Rig.RigMath.MaxInfluences || given.Any(w => w.W <= 0)) throw new ArgumentException($"garment part weights: 1 to {Rig.RigMath.MaxInfluences} bones, each weight above 0");
                        recipe.RigidWeights[number] = [.. given];
                        break;
                    default: throw new ArgumentException(partUsage);
                }
                break;
            case "skirt":
                if (rest[0] == "off") { recipe.Skirt = null; break; }
                recipe.Skirt ??= new SkirtRule();
                switch (rest[0])
                {
                    case "on": break;
                    case "below": recipe.Skirt.Below = rest.Count > 1 ? rest[1] : throw new ArgumentException("garment skirt <item> below <joint|y>"); break;
                    case "blend": recipe.Skirt.Blend = Number(1); break;
                    case "share": recipe.Skirt.Share = Number(1); break;
                    case "full": recipe.Skirt.Full = Number(1); break;
                    case "middle": recipe.Skirt.Middle = Number(1); break;
                    case "root": recipe.Skirt.Root = rest[1]; break;
                    case "legs": recipe.Skirt.Legs = rest.Count == 3 ? [rest[1], rest[2]] : throw new ArgumentException("garment skirt <item> legs <Left> <Right>"); break;
                    default: throw new ArgumentException("garment skirt <item> off | on | below <joint|y> | blend|share|full|middle <value> | root <Bone> | legs <Left> <Right>");
                }
                break;
            case "drape":
                if (rest[0] == "off") { recipe.Drape = null; break; }
                recipe.Drape ??= new DrapeRule();
                switch (rest[0])
                {
                    case "on": if (rest.Count > 1) recipe.Drape.On = Number(1); break;
                    case "reach": recipe.Drape.Reach = Number(1); break;
                    case "arms": recipe.Drape.Arms = rest.Count >= 2 ? rest.Skip(1).ToList() : throw new ArgumentException("garment drape <item> arms <Bone> [<Bone> ...]"); break;
                    default: throw new ArgumentException("garment drape <item> off | on [<m>] | reach <m> | arms <Bone> [<Bone> ...]");
                }
                if (recipe.Drape.Reach < recipe.Drape.On) throw new ArgumentException($"garment drape: reach {recipe.Drape.Reach} is under on {recipe.Drape.On}");
                break;
            case "skin":
                switch (rest[0])
                {
                    case "smooth": recipe.SkinSmooth = (int)Number(1); break;
                    case "rigid": recipe.RigidBones = Math.Clamp((int)Number(1), 1, Rig.RigMath.MaxInfluences); break;
                    default: throw new ArgumentException("garment skin <item> smooth|rigid <value>");
                }
                break;
            case "weight":
                var selection = where == null ? [] : GarmentRecipe.ParseSelects(where);
                switch (rest[0])
                {
                    case "assign":
                        if (rest.Count != 3) throw new ArgumentException("garment weight <item> assign <Bone> <weight> [--where \"...\"] [--mode replace|add]");
                        recipe.Edits.Add(new WeightEdit { Op = "assign", Bone = rest[1], Weight = Number(2), Mode = mode, Where = selection });
                        break;
                    case "smooth": recipe.Edits.Add(new WeightEdit { Op = "smooth", Iterations = rest.Count > 1 ? (int)Number(1) : 1, Where = selection }); break;
                    case "undo": if (recipe.Edits.Count > 0) recipe.Edits.RemoveAt(recipe.Edits.Count - 1); break;
                    case "clear": recipe.Edits.Clear(); break;
                    default: throw new ArgumentException("garment weight <item> assign <Bone> <weight> | smooth <iterations> | undo | clear");
                }
                break;
        }
        foreach (var part in recipe.PartShapes.Where(kv => kv.Value.IsIdentity).Select(kv => kv.Key).ToList()) recipe.PartShapes.Remove(part);
    }

    // `garment mirror <item> <out>`: the other side's item, from the same garment mirrored and the
    // recipe mirrored (left bones for right, places across the body's middle), fitted to its own
    // side of the body. Weights painted by hand go over with their bones swapped.
    private static int GarmentMirror(string[] args)
    {
        var (positional, opts) = Parse(args);
        var json = Take(opts, "json");
        var check = Num(opts, "check", 1) != 0;
        var options = PaintedOptions(opts, new BuildOptions());
        var startOver = Num(opts, "start-over", 0) != 0;
        NoMore(opts);
        if (positional.Count != 2) throw new ArgumentException("garment mirror <item.mesh> <out item.mesh> [--painted replace] [--hand discard] [--json file]");
        var item = Path.GetFullPath(positional[0]);
        var output = Path.GetFullPath(positional[1]);
        if (string.Equals(item, output, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("garment mirror: the mirrored item is another file");
        if (GarmentFinal.Is(item)) return GarmentMirrorFinal(item, output, startOver);
        if (GarmentFinal.Is(output) && !startOver) GarmentFinal.Refuse(output, "garment mirror");
        // Onto a file that is no item with a recipe (another asset): only on purpose.
        if (!startOver && File.Exists(output) && !GarmentFinal.Is(output) && !GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(output)))
            Master.Exists(output, "garment mirror", false, "--start-over 1");
        if (GarmentFinal.Is(output)) File.Delete(output);
        // Both sides as a person may have left them: what neither a mirror nor a build can carry is refused.
        var said0 = new List<string>();
        GarmentHand.Guard(item, options.HandDiscard, said0.Add);
        var outHand = File.Exists(output) && GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(output)) ? GarmentHand.Guard(output, options.HandDiscard, said0.Add) : null;
        var (recipe, recipePath) = GarmentRecipeOf(item);
        var bodyPath = GarmentFiles.Resolve(recipePath, recipe.Body);
        var body = Rigged.Load(bodyPath);
        var sourcePath = GarmentFiles.SourcePathFor(item);
        if (!File.Exists(sourcePath)) throw new ArgumentException($"no {sourcePath}: the item has no source to mirror");
        // Take what the item holds by hand first, so the mirror has it.
        var now = RigFile.Read(item);
        var sourceCount = RigFile.Read(sourcePath).Vertices.Count;
        var weights = OpenMap.BySource(now.Weights(), recipe.WrittenOpened, sourceCount, []);
        var positions = OpenMap.BySource<Vector3?>(now.Vertices.Select(p => (Vector3?)p).ToList(), recipe.WrittenOpened, sourceCount, null);
        if (recipe.WrittenWeights.Length > 0)
            foreach (var v in GarmentFiles.Changed(recipe.WrittenWeights, GarmentFiles.Marks(weights.Select(GarmentFiles.WeightKey))))
                if (weights[v].Length > 0) recipe.Painted[v] = weights[v];
        if (recipe.WrittenPositions.Length > 0)
            foreach (var v in GarmentFiles.Changed(recipe.WrittenPositions, GarmentFiles.Marks(positions.Select(GarmentFiles.PositionKey))))
                if (positions[v] is { } at) recipe.Moved[v] = at;
        var mirrored = GarmentEdits.Mirror(recipe, body.Cx);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var dropped = File.Exists(output);
        // The other side's own settings: what its recipe says that the last mirror did not write
        // (<out>.mirrored keeps what it wrote), put back over the new mirror.
        var mirroredPath = Path.ChangeExtension(output, ".mirrored");
        var own = new List<string>();
        if (File.Exists(GarmentFiles.RecipePathFor(output)) && File.Exists(mirroredPath))
        {
            static List<string> Settings(string text) => text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).TakeWhile(l => !l.StartsWith("painted", StringComparison.Ordinal) && !l.StartsWith("moved", StringComparison.Ordinal) && !l.StartsWith("written", StringComparison.Ordinal))
                .Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal) && l != "}" && RecipeLines.Words(l) is { Count: > 0 } w && w[0] is not ("version" or "garment" or "hang" or "edit" or "parts" or "limits" or "adopted" or "was" or "mirror"))
                .Select(l => l.EndsWith(" {", StringComparison.Ordinal) ? l[..^2] : l).ToList();
            var wrote = Settings(File.ReadAllText(mirroredPath)).ToHashSet();
            own = Settings(File.ReadAllText(GarmentFiles.RecipePathFor(output))).Where(l => !wrote.Contains(l)).ToList();
        }
        // The other side's own hand work (weights painted, vertices moved there, not by the mirror):
        // kept over the new mirror, vertex for vertex, when its source keeps the vertices' order.
        var ownPainted = new SortedDictionary<int, (string Bone, float W)[]>();
        var ownMoved = new SortedDictionary<int, Vector3>();
        if (File.Exists(output) && GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(output)) && File.Exists(GarmentFiles.SourcePathFor(output)) && outHand is not { Topology: true })
        {
            var outRecipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(output));
            var outNow = RigFile.Read(output);
            var outCount = RigFile.Read(GarmentFiles.SourcePathFor(output)).Vertices.Count;
            var outWeights = OpenMap.BySource(outNow.Weights(), outRecipe.WrittenOpened, outCount, []);
            var outPlaces = OpenMap.BySource<Vector3?>(outNow.Vertices.Select(p => (Vector3?)p).ToList(), outRecipe.WrittenOpened, outCount, null);
            if (outRecipe.WrittenWeights.Length > 0)
                foreach (var v in GarmentFiles.Changed(outRecipe.WrittenWeights, GarmentFiles.Marks(outWeights.Select(GarmentFiles.WeightKey))))
                    if (outWeights[v].Length > 0) outRecipe.Painted[v] = outWeights[v];
            if (outRecipe.WrittenPositions.Length > 0)
                foreach (var v in GarmentFiles.Changed(outRecipe.WrittenPositions, GarmentFiles.Marks(outPlaces.Select(GarmentFiles.PositionKey))))
                    if (outPlaces[v] is { } at) outRecipe.Moved[v] = at;
            var last = File.Exists(mirroredPath) ? GarmentRecipe.Read(mirroredPath) : new GarmentRecipe();
            foreach (var (v, w) in outRecipe.Painted)
                if (!last.Painted.TryGetValue(v, out var was) || GarmentFiles.WeightKey(was) != GarmentFiles.WeightKey(w)) ownPainted[v] = w;
            foreach (var (v, at) in outRecipe.Moved)
                if (!last.Moved.TryGetValue(v, out var was) || GarmentFiles.PositionKey(was) != GarmentFiles.PositionKey(at)) ownMoved[v] = at;
            if (ownPainted.Count + ownMoved.Count > 0 && outCount != sourceCount)
            {
                if (!options.ReplacePainted)
                    throw new GarmentHandException($"{Path.GetFileName(output)} has {ownPainted.Count} weights painted and {ownMoved.Count} vertices moved on it by hand, and its source has {outCount} vertices against {Path.GetFileName(item)}'s {sourceCount}: they cannot be put back over a new mirror vertex for vertex. " +
                                                   "--painted replace makes the mirror anyway and drops them.");
                ownPainted.Clear();
                ownMoved.Clear();
            }
            if (options.ReplacePainted) ownPainted.Clear();
            if (options.ReplaceMoved) ownMoved.Clear();
        }
        foreach (var file in new[] { output, GarmentFiles.RecipePathFor(output), GarmentFiles.SourcePathFor(output), mirroredPath })
            if (File.Exists(file)) File.Delete(file);
        mirrored.Body = GarmentFiles.Relative(GarmentFiles.RecipePathFor(output), bodyPath);
        mirrored.MirrorOf = GarmentFiles.Relative(GarmentFiles.RecipePathFor(output), item);
        mirrored.MirrorMark = GarmentHand.MirrorMark(item);
        // An item taken as it stands is its own surface in place: mirrored across the body's middle.
        File.WriteAllText(GarmentFiles.SourcePathFor(output), GarmentEdits.MirrorMesh(File.ReadAllText(sourcePath), sourcePath, recipe.Adopted ? body.Cx : 0));
        File.WriteAllText(mirroredPath, mirrored.Write());
        foreach (var (v, w) in ownPainted) mirrored.Painted[v] = w;
        foreach (var (v, at) in ownMoved) mirrored.Moved[v] = at;
        var text = mirrored.Write();
        foreach (var line in own) text = RecipeLines.Apply(text, line).Text;
        File.WriteAllText(GarmentFiles.RecipePathFor(output), text);
        if (ownPainted.Count + ownMoved.Count > 0) said0.Add($"mirror: {Path.GetFileName(output)}'s own hand work kept over the mirror: {ownPainted.Count} weights painted, {ownMoved.Count} vertices moved");
        var said = new List<string>
        {
            $"mirror: {Path.GetFileName(item)} -> {Path.GetFileName(output)}: its source mirrored across x = 0 (faces turned to keep looking out), its recipe across the body's middle (x = {body.Cx:0.####}), " +
            $"left bones for right ({string.Join(", ", new[] { mirrored.Hold?.Bone }.Concat(mirrored.Lays.Select(l => l.Bone)).Concat(mirrored.Touch).Concat(mirrored.Openings.SelectMany(o => o.Bones)).Where(b => b != null).Distinct())}); {mirrored.Painted.Count} painted and {mirrored.Moved.Count} moved vertices go over" +
            (dropped ? $"; the {Path.GetFileName(output)} that was there is replaced" : "") +
            (own.Count > 0 ? $"; its own settings kept over the mirror: {string.Join("; ", own)}" : "") +
            (recipe.Adopted ? $"; {Path.GetFileName(item)} is taken as it stands: its surface mirrored as it stands, across x = {body.Cx:0.####}, not fitted" : ""),
        };
        said.InsertRange(0, said0);
        // A whole recipe for the new item with its own marks: fitted on its own side now (the files
        // it had are gone: nothing of them to compare).
        var o = new BuildOptions { Item = output, Guarded = true };
        if (mirrored.Painted.Count > 0) o.KeepUnmarked = true;
        return GarmentBuilt(o, check, json, said);
    }

    // unpaint | unpin: the hand's work dropped where the selection says (everywhere without one).
    private static int GarmentForget(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException("garment unpaint|unpin <item> [--where \"<selection>\"]");
        var where = Take(opts, "where");
        var discard = GarmentHand.Discard(Take(opts, "hand"));
        NoMore(opts);
        var item = positional[1];
        var hand = GarmentHand.Guard(item, discard, Log.Info);
        var (recipe, recipePath) = GarmentRecipeOf(item);
        if (hand.Topology)
        {
            // Dropped on purpose (--hand discard): only the recipe's own record is changed, the item is written from its source.
            var dropping = positional[0] == "unpaint" ? recipe.Painted.Count : recipe.Moved.Count;
            if (where != null) throw new ArgumentException($"{Path.GetFileName(item)}'s topology was changed by hand: --where cannot be read on it. `garment source` it first, or unpaint|unpin it whole with --hand discard");
            if (positional[0] == "unpaint") recipe.Painted.Clear(); else recipe.Moved.Clear();
            File.WriteAllText(recipePath, recipe.Write());
            Log.Info($"{positional[0]}: {dropping} dropped");
            return GarmentBuilt(new BuildOptions { Item = item, Hand = hand, HandDiscard = true }, true);
        }
        var now = RigFile.Read(item);
        var body = Rigged.Load(GarmentFiles.Resolve(recipePath, recipe.Body));
        // By the source's vertices (an opened item's own are other ones).
        var sourceCount = RigFile.Read(GarmentFiles.SourcePathFor(Path.GetFullPath(item))).Vertices.Count;
        var positions = OpenMap.BySource<Vector3?>(now.Vertices.Select(p => (Vector3?)p).ToList(), recipe.WrittenOpened, sourceCount, null);
        var g = GarmentMesh.Build(now);
        var selected = where == null ? null : GarmentFit.Selected(g, g.Mesh.P, body, GarmentRecipe.ParseSelects(where));
        var itemOf = OpenMap.Parse(recipe.WrittenOpened) is { IsEmpty: false } map ? map.ItemOf(sourceCount) : Enumerable.Range(0, sourceCount).ToArray();
        bool In(int v) => selected == null || ((uint)v < (uint)itemOf.Length && itemOf[v] >= 0 && (uint)itemOf[v] < (uint)g.Mesh.Weld.Length && selected[g.Mesh.Weld[itemOf[v]]]);
        int dropped;
        if (positional[0] == "unpaint")
        {
            // What the file holds that the recipe has not taken yet is taken first, so the rest stays.
            var weights = OpenMap.BySource(now.Weights(), recipe.WrittenOpened, sourceCount, []);
            var marks = GarmentFiles.Marks(weights.Select(GarmentFiles.WeightKey));
            if (recipe.WrittenWeights.Length > 0)
                foreach (var v in GarmentFiles.Changed(recipe.WrittenWeights, marks))
                    if (weights[v].Length > 0) recipe.Painted[v] = weights[v];
            var drop = recipe.Painted.Keys.Where(In).ToList();
            foreach (var v in drop) recipe.Painted.Remove(v);
            recipe.WrittenWeights = marks;
            dropped = drop.Count;
            Log.Info($"unpaint: {dropped} vertices' hand-set weights dropped, {recipe.Painted.Count} kept");
        }
        else
        {
            var marks = GarmentFiles.Marks(positions.Select(GarmentFiles.PositionKey));
            if (recipe.WrittenPositions.Length > 0)
                foreach (var v in GarmentFiles.Changed(recipe.WrittenPositions, marks))
                    if (positions[v] is { } at) recipe.Moved[v] = at;
            var drop = recipe.Moved.Keys.Where(In).ToList();
            foreach (var v in drop) recipe.Moved.Remove(v);
            recipe.WrittenPositions = marks;
            dropped = drop.Count;
            Log.Info($"unpin: {dropped} hand-moved vertices dropped, {recipe.Moved.Count} kept");
        }
        File.WriteAllText(recipePath, recipe.Write());
        return GarmentBuilt(new BuildOptions { Item = item, Hand = hand, HandDiscard = discard }, true);
    }

    // The item's surface as it is now becomes what it is fitted from (after an edit of its shape
    // or its faces in the mesh editor). Its weights stay as the file has them, as painted.
    // The face lines of a .mesh's text in order: where each starts and ends, its vertex indices, its gradient.
    private static List<(int Start, int End, string Indices, string Gradient)> FaceLines(string text)
    {
        var faces = new List<(int, int, string, string)>();
        var block = Rig.RigMath.TopLevelSpans(text).FirstOrDefault(s => s.Name == "faces");
        if (block.Name != "faces") return faces;
        var at = block.Start;
        while (at < block.End)
        {
            var end = text.IndexOf('\n', at);
            if (end < 0 || end > block.End) end = block.End;
            var line = text[at..end].TrimEnd('\r');
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("f ", StringComparison.Ordinal))
            {
                var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var indices = string.Join(' ', tokens.Skip(1).TakeWhile(t => int.TryParse(t, out _)));
                var gradient = tokens.FirstOrDefault(t => t.StartsWith("gradient=", StringComparison.Ordinal)) ?? "";
                faces.Add((at, at + line.Length, indices, gradient));
            }
            at = end + 1;
        }
        return faces;
    }

    // `text` with each face's gradient taken from `from`'s face of the same index; null when the faces differ.
    private static string? Recoloured(string text, List<(int Start, int End, string Indices, string Gradient)> from, out int changed, out string problem)
    {
        changed = 0;
        problem = "";
        var faces = FaceLines(text);
        if (faces.Count != from.Count) { problem = $"{faces.Count} faces against {from.Count}"; return null; }
        // The same corners in the same face (a mirrored item's faces run the other way round).
        static string Corners(string indices) => string.Join(' ', indices.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Order());
        for (var f = 0; f < faces.Count; f++)
            if (faces[f].Indices != from[f].Indices && Corners(faces[f].Indices) != Corners(from[f].Indices)) { problem = $"face {f} is `f {faces[f].Indices}` against `f {from[f].Indices}`"; return null; }
        var sb = new System.Text.StringBuilder(text);
        for (var f = faces.Count - 1; f >= 0; f--)
        {
            if (faces[f].Gradient == from[f].Gradient) continue;
            changed++;
            var line = text[faces[f].Start..faces[f].End];
            string next;
            if (faces[f].Gradient.Length == 0) next = line + " " + from[f].Gradient;
            else
            {
                var i = line.IndexOf(faces[f].Gradient, StringComparison.Ordinal);
                next = from[f].Gradient.Length > 0 ? line[..i] + from[f].Gradient + line[(i + faces[f].Gradient.Length)..] : line[..i].TrimEnd() + line[(i + faces[f].Gradient.Length)..];
            }
            sb.Remove(faces[f].Start, faces[f].End - faces[f].Start).Insert(faces[f].Start, next);
        }
        return sb.ToString();
    }

    private static int GarmentColours(string[] args)
    {
        var (positional, opts) = Parse(args);
        var discard = GarmentHand.Discard(Take(opts, "hand"));
        NoMore(opts);
        if (positional.Count != 2) throw new ArgumentException("garment colours <item.mesh> <coloured.mesh> [--hand discard]");
        var item = Path.GetFullPath(positional[0]);
        var given = Path.GetFullPath(positional[1]);
        if (Worn.Read(item) is not { IsKit: false }) throw new ArgumentException($"{item} is not a worn item");
        var from = FaceLines(File.ReadAllText(given));
        if (from.Count == 0) throw new ArgumentException($"{given} has no faces");
        var hand = GarmentHand.Guard(item, discard, Log.Info);
        if (!hand.Opened && hand.Gradients > 0 && !discard)
            throw new GarmentHandException($"{Path.GetFileName(item)}: {hand.Gradients} faces' gradient was changed by hand since the tool last wrote it; `garment colours` sets every face's gradient from {Path.GetFileName(given)} by face index and would replace them. " +
                                           $"Either take the item as it stands first (MeshConvert garment source {Path.GetFileName(item)}) and then colour it, or drop those gradients on purpose (--hand discard).");
        var adopted = GarmentRecipeOf(item).Recipe.Adopted;
        if (adopted && FaceLines(File.ReadAllText(item)) is var mine && (mine.Count != from.Count || Recoloured(File.ReadAllText(item), from, out _, out _) == null))
            throw new ArgumentException($"{Path.GetFileName(item)} is taken as it stands (`garment source`) with faces of its own ({mine.Count} against {Path.GetFileName(given)}'s {from.Count}, or other corners): colours go over by face index, so another conversion's colouring cannot be laid on it. " +
                                        $"Colour it in the mesh editor, or by name: MeshConvert garment set {Path.GetFileName(item)} \"gradient <old>=<new>\" (or \"gradient all=<new>\").");
        if (GarmentRecipeOf(item).Recipe.WrittenOpened.Length > 0)
        {
            // An opened item: its source's faces take the colours, and the item is opened again from it.
            var sourceFile = GarmentFiles.SourcePathFor(item);
            var recoloured = Recoloured(File.ReadAllText(sourceFile), from, out var inSourceOnly, out var why)
                ?? throw new ArgumentException($"{Path.GetFileName(given)} is not the same garment as {Path.GetFileName(sourceFile)} face by face ({why})");
            File.WriteAllText(sourceFile, recoloured);
            Log.Info($"{Path.GetFileName(item)} is opened: {inSourceOnly} of its source's {from.Count} faces take a new gradient from {Path.GetFileName(given)}; the item is built again from it (the cut's pieces and the strip take their faces' colours)");
            return GarmentBuilt(new BuildOptions { Item = item, Hand = hand, HandDiscard = discard }, false);
        }
        // Faces the tool cut to be planar: coloured as the source's face they stand for, and cut again.
        var record = GarmentRecipeOf(item).Recipe.WrittenPlanar;
        var itemText = File.ReadAllText(item);
        if (record.Length > 0 && File.Exists(GarmentFiles.SourcePathFor(item)))
            itemText = Planar.Uncut(itemText, item, record, RigFile.Read(GarmentFiles.SourcePathFor(item)).Faces)
                       ?? throw new ArgumentException($"{Path.GetFileName(item)}: its faces do not match its recipe's record of the faces cut to be planar: the item's surface was edited (garment source {Path.GetFileName(item)} takes it as it stands)");
        var text = Recoloured(itemText, from, out var changed, out var problem)
            ?? throw new ArgumentException($"{Path.GetFileName(given)} is not the same garment as {Path.GetFileName(item)} face by face ({problem}): colours go over by face index, so both must come from one model with the same converter options. To take a different model: `MeshConvert garment {positional[1]} <body.mesh> {positional[0]}`");
        var newRecord = record;
        if (record.Length > 0)
        {
            var recut = Planar.Cut(text, item);
            text = recut.Text;
            newRecord = Planar.Record(recut);
            if (newRecord != record) Log.Info($"planar: {recut.Line} (the record was {record})");
        }
        File.WriteAllText(item, text);
        // The tool wrote these gradients: its marks of the faces say so (they are not the hand's).
        var (colouredRecipe, colouredRecipePath) = GarmentRecipeOf(item);
        if (colouredRecipe.WrittenTopology.Length > 0 || newRecord != record)
        {
            if (colouredRecipe.WrittenTopology.Length > 0) GarmentHand.Mark(colouredRecipe, text, item);
            colouredRecipe.WrittenPlanar = newRecord;
            File.WriteAllText(colouredRecipePath, colouredRecipe.Write());
        }
        var sourcePath = GarmentFiles.SourcePathFor(item);
        var inSource = 0;
        if (File.Exists(sourcePath) && Recoloured(File.ReadAllText(sourcePath), from, out inSource, out _) is { } source) File.WriteAllText(sourcePath, source);
        var counts = from.GroupBy(f => f.Gradient.Length > 0 ? f.Gradient["gradient=".Length..] : "(none)").OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}");
        Log.Info($"{Path.GetFileName(item)}: {changed} of {from.Count} faces take a new gradient from {Path.GetFileName(given)} ({string.Join(", ", counts)}); {inSource} in its source. Vertices, weights and the recipe are as they were.");
        return 0;
    }

    private static int GarmentSource(string[] args)
    {
        var (positional, opts) = Parse(args);
        NoMore(opts);
        if (positional.Count != 1) throw new ArgumentException("garment source <item.mesh>");
        var item = Path.GetFullPath(positional[0]);
        var (recipe, recipePath) = GarmentRecipeOf(item);
        var now = RigFile.Read(item);
        var weights = now.Weights();
        var text = now.Write("", weights.Select(_ => Array.Empty<(string, float)>()).ToArray(), null);
        var spans = Rig.RigMath.TopLevelSpans(text);
        var parent = spans.FindIndex(s => s.Name == "parent");
        if (parent >= 0) text = text.Remove(spans[parent].Start, spans[parent].End - spans[parent].Start);
        File.WriteAllText(GarmentFiles.SourcePathFor(item), text);
        // Taken as it stands: nothing that shaped it acts again (kept as `was` lines), the opening
        // lines stay for the check (not cut), every vertex's weights are painted, and the marks are
        // of the item as it is now, so the next build finds nothing changed by hand and writes it
        // back as it is.
        var was = GarmentHand.Adopt(recipe);
        recipe.Moved.Clear();
        recipe.Painted.Clear();
        for (var v = 0; v < weights.Length; v++)
            if (weights[v].Length > 0) recipe.Painted[v] = weights[v];
        recipe.WrittenOpened = "";
        recipe.WrittenPlanar = "";          // its faces as they stand, cut ones included, are the source's now
        recipe.WrittenWeights = GarmentFiles.Marks(weights.Select(GarmentFiles.WeightKey));
        recipe.WrittenPositions = GarmentFiles.Marks(now.Vertices.Select(GarmentFiles.PositionKey));
        GarmentHand.Mark(recipe, File.ReadAllText(item), item);
        File.WriteAllText(recipePath, recipe.Write());
        var acts = recipe.Hold is { } hold ? $"its vertices weighted to {hold.Bone} (hold)" : "the skin's weights from the body where none is painted";
        Log.Info($"wrote {GarmentFiles.SourcePathFor(item)} from {item} ({now.Vertices.Count} vertices, {now.Faces.Count} faces): the item is taken as it stands (`adopted` in {Path.GetFileName(recipePath)}); " +
                 $"a build writes it back as it is: no place, fit, part shape, lay, hang or opening cut acts on it again ({(was.Count > 0 ? "no longer acting: " + string.Join("; ", was) : "none acted")}). " +
                 $"Still acting: {acts}; {recipe.Painted.Count} vertices' weights kept as painted (`garment unpaint` to weight them by the rule){(recipe.Openings.Count > 0 ? "; the open lines judged by the check, not cut" : "")}. The item itself is unchanged.");
        return 0;
    }

    // `garment reskin <item>`: a final item's weights taken from the body's skin again (after the
    // body was weighted again); its places, faces and the rest of its text untouched. A held item
    // (every vertex on one bone) keeps its bone and is not written. A fitted item is re-skinned by
    // its build (`garment <item>`).
    private static int GarmentReskin(string[] args)
    {
        var (positional, opts) = Parse(args);
        var smooth = (int)Num(opts, "smooth", 3);
        NoMore(opts);
        if (positional.Count != 1) throw new ArgumentException("garment reskin <final item.mesh> [--smooth n]");
        var item = Path.GetFullPath(positional[0]);
        if (Worn.Read(item) is not { IsKit: false } worn) throw new ArgumentException($"{item} is not a worn item");
        if (!GarmentFinal.Is(item)) throw new ArgumentException($"{Path.GetFileName(item)} has a recipe (it is still fitted): its build takes the weights from the body again (MeshConvert garment {Path.GetFileName(item)}); reskin is for a final item");
        var file = RigFile.Read(item);
        var weights = file.Weights();
        var bones = weights.SelectMany(w => w.Select(x => x.Bone)).Distinct().ToList();
        if (bones.Count == 1 && weights.All(w => w.Length == 1))
        {
            Log.Info($"{Path.GetFileName(item)} is held by {bones[0]} (every vertex on it alone): it keeps its bone; nothing written");
            return 0;
        }
        var body = Rigged.Load(worn.BodyPath);
        var g = GarmentMesh.Build(file);
        var recipe = new GarmentRecipe { Adopted = true, SkinSmooth = smooth };
        for (var p = 0; p < g.PartCount; p++) recipe.Rigid[p] = false;
        var fit = GarmentFit.Run(g, body, recipe, _ => { });
        var skinned = GarmentSkin.Run(fit, body, recipe, _ => { });
        var named = new (string Bone, float W)[file.Vertices.Count][];
        for (var v = 0; v < named.Length; v++) named[v] = skinned[g.Mesh.Weld[v]].Select(w => (body.Bones[w.Bone].Name, w.W)).ToArray();
        var changed = Enumerable.Range(0, named.Length).Count(v => GarmentFiles.WeightKey(named[v]) != GarmentFiles.WeightKey(weights[v]));
        File.WriteAllText(item, file.Write("", named, null));
        Log.Info($"reskinned {Path.GetFileName(item)} from {Path.GetFileName(worn.BodyPath)}'s skin: {changed} of {named.Length} vertices' weights changed (each the skin's under it, smoothed {smooth} passes; weights painted by hand there are replaced); places, faces and everything else as they were");
        return 0;
    }

    // `garment mirror <final item> <other side>`: the other side's final item from this one as it
    // stands (places across the body's middle, bones left for right, faces turned).
    private static int GarmentMirrorFinal(string item, string output, bool startOver)
    {
        if (File.Exists(output) && !startOver)
            throw new GarmentFinalException(GarmentFinal.Is(output) ? GarmentFinal.Message(output, "garment mirror") + $" (`--start-over 1` on the mirror replaces it with the mirror of {Path.GetFileName(item)})"
                : $"{Path.GetFileName(output)} exists: the mirror of the final {Path.GetFileName(item)} writes it new. `--start-over 1` replaces it (and its recipe and source).");
        var worn = Worn.Read(item)!;
        var body = Rigged.Load(worn.BodyPath);
        foreach (var file in new[] { output, GarmentFiles.RecipePathFor(output), GarmentFiles.SourcePathFor(output), Path.ChangeExtension(output, ".mirrored") })
            if (File.Exists(file)) File.Delete(file);
        var text = GarmentEdits.MirrorItem(RigFile.Read(item), body.Cx);
        var spans = Rig.RigMath.TopLevelSpans(text);
        var parent = spans.First(s => s.Name == "parent");
        text = text[..parent.Start] + $"parent {Worn.Quoted(GarmentFiles.Relative(output, worn.BodyPath))}\n" + text[parent.End..].TrimStart('\r', '\n');
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, GarmentFiles.ParentFirst(text));
        if (!File.Exists(output + ".meta") && File.Exists(item + ".meta")) File.Copy(item + ".meta", output + ".meta");
        else GarmentFiles.WriteMeta(output, worn.BodyPath, item: true);
        Log.Info($"mirror: {Path.GetFileName(item)} (final) -> {Path.GetFileName(output)}, final: its places across x = {body.Cx:0.####}, its weights' bones the other side's, its faces turned; no recipe (edit it in the mesh editor)");
        // At rest on its own side: the body is not exactly symmetric, and nothing fits the mirror to it.
        var worn2 = Worn.Read(output)!.Compose();
        var subject = WearSubject.Make(worn2, 0);
        var rest = subject.AtRest();
        if (rest.Under + rest.Crossings == 0) return 0;
        Log.Warning($"{Path.GetFileName(output)} at rest: {rest.Under} points under the skin (deepest {rest.UnderDepth * 1000:0.0} mm), {rest.Crossings} crossings: the body is not symmetric there and a final mirror is not fitted to it. Move those vertices out by hand in the mesh editor");
        return 2;
    }

    private static int GarmentKit(string[] args)
    {
        var (positional, opts) = Parse(args);
        var cover = Num(opts, "cover", 1) != 0;
        var margin = (float)Num(opts, "margin", -1);
        NoMore(opts);
        if (positional.Count < 3) throw new ArgumentException("garment kit <kit.mesh> <body.mesh> <item.mesh>... [--cover 0] [--margin m]");
        var kit = Path.GetFullPath(positional[0]);
        var body = Path.GetFullPath(positional[1]);
        var items = positional.Skip(2).Select(Path.GetFullPath).ToList();
        foreach (var item in items)
            if (Worn.Read(item) is not { IsKit: false } worn || !string.Equals(Path.GetFullPath(worn.BodyPath), body, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"{item} is not a worn item of {Path.GetFileName(body)} (a variant of it with a surface of its own)");
        var palette = GarmentFiles.Node(File.ReadAllText(body), body, "palette")?.GetString(0) ?? "";
        Directory.CreateDirectory(Path.GetDirectoryName(kit)!);
        var text = Worn.KitText(kit, body, items, palette, cover, margin);
        // A kit written again keeps its own clips (layers over the body's and clips of its own) as written.
        if (File.Exists(kit) && GarmentFiles.Block(File.ReadAllText(kit), "clips") is { } clips) text += clips;
        File.WriteAllText(kit, text);
        GarmentFiles.WriteMeta(kit, body, item: false);
        var composed = Worn.Read(kit)!.Compose();
        Log.Info($"wrote {kit}: {Path.GetFileName(body)} wearing {string.Join(", ", items.Select(Path.GetFileName))}; " +
                 $"{composed.HiddenCount} of the body's {composed.Body.File.Faces.Count} faces are under them and left out (margin {composed.Margin:0.###} m), {composed.Kit.File.Faces.Count} faces drawn");
        return 0;
    }

    // `margin`: an item as a kit with that cover margin would draw it (a kit file has its own).
    private static (Composed Worn, Composed Whole, GarmentRecipe? Recipe) GarmentLoad(string path, string? margin = null)
    {
        var read = Worn.Read(path) ?? throw new ArgumentException($"{path} is not a worn item or a kit (a .mesh with `parent`)");
        if (margin != null) read.Margin = float.Parse(margin, System.Globalization.CultureInfo.InvariantCulture);
        var worn = read.Compose();
        var whole = Worn.Compose(worn.Body, worn.Items, false, read.Margin, path);
        var recipePath = GarmentFiles.RecipePathFor(worn.Items[0].Path);
        return (worn, whole, GarmentRecipe.IsGarment(recipePath) ? GarmentRecipe.Read(recipePath) : null);
    }

    // `pictures`: a folder for each fault's close-up (<name>_fault_<n>.png) and their sheet; null: none.
    // The poses a body is checked in: the file given, else `<body>.poses.kdl` beside the body's
    // .mesh (its own poses: `default` and the ones taken from the game), else the built-in set.
    // `worn`: its items' openings' swings bound the turns of their bones (GarmentCheck.WithSwings).
    private static List<PoseDef> PosesFor(string bodyPath, string? given, Composed? worn = null)
    {
        var beside = Path.ChangeExtension(bodyPath, ".poses.kdl");
        var poses = PoseSet.Load(given ?? (File.Exists(beside) ? beside : null));
        return worn == null ? poses : GarmentCheck.WithSwings(poses, worn);
    }

    private static (JsonObject Json, string Text, bool Fail, List<List<WearNumbers>> Clips) GarmentChecked(Composed worn, string? posesPath, string clips, int step, string checkedPath, GarmentRecipe? recipe, string? pictures = null, Func<string, bool>? keep = null, int pictureSize = PictureSize)
    {
        const int MaxPictures = 8;
        var kit = Worn.Read(checkedPath) is { IsKit: true };
        var name = Path.GetFileNameWithoutExtension(checkedPath);
        var poses = PosesFor(worn.Body.Path, posesPath, worn);
        var all = GarmentCheck.Clips(worn.Body.Path);
        var wanted = clips == "all" ? all : clips == "none" ? [] : all.Where(c => List(clips).Contains(Path.GetFileNameWithoutExtension(c))).ToList();
        var json = new JsonObject();
        var text = new System.Text.StringBuilder();
        var fail = false;
        var list = new JsonArray();
        var perItemClips = new List<List<WearNumbers>>();
        // Every item's rows at once, each stance made once (and the item pairs measured at it).
        var subjects = Enumerable.Range(0, worn.Items.Count).Select(k => WearSubject.Make(worn, k)).ToList();
        var tally = worn.Items.Count > 1 ? new PairTally(worn) : null;
        var allRows = GarmentCheck.Rows(worn, subjects, poses, wanted, step, keep,
            tally is { Any: true } ? (row, frame, hard, at) => tally.Add(row, frame, hard, at.Item) : null);
        for (var k = 0; k < worn.Items.Count; k++)
        {
            var subject = subjects[k];
            var facts = GarmentCheck.RestFacts(subject);
            var limits = subject.Limits;
            var height = worn.Body.Mesh.H;
            var rows = allRows[k];
            var clipNames = wanted.Select(Path.GetFileNameWithoutExtension).ToHashSet();
            perItemClips.Add(rows.Where(r => clipNames.Contains(r.Name)).ToList());
            limits.MarkRest(rows, subject);
            for (var r = 0; r < rows.Count; r++) rows[r].Verdict = limits.Judge(rows[r], height, rows[r].Name == "rest");
            facts["rows"] = new JsonArray(rows.Select(r => (JsonNode)r.Json()).ToArray());
            var rest = rows.Find(r => r.Name == "rest");
            // Faces off their plane (the importer warns of each; the editor test ProjectMeshes fails on them) fail the rest too.
            var notPlanar = facts["notPlanar"]?["count"]?.GetValue<int>() ?? 0;
            var restBad = (rest != null && rest.Under + rest.Crossings > 0) || !facts["weights"]!["ok"]!.GetValue<bool>() || (facts["rigidShapeChange"]?.GetValue<double>() ?? 0) > 0.0003 || notPlanar > 0;
            var over = rows.Where(r => r != rest && !r.Hard && r.Verdict != "pass").ToList();
            var bad = restBad || over.Count > 0;
            facts["restStatus"] = restBad ? "fail" : "pass";
            facts["status"] = bad ? "fail" : "pass";
            facts["limits"] = limits.Text(height);
            fail |= bad;
            list.Add(facts);
            text.Append(GarmentCheck.Table(facts, rows));
            text.Append((char)10 + limits.Text(height) + (char)10);
            text.Append($"{(restBad ? "FAIL" : "pass")} at rest (nothing under the skin, no crossings, weights valid, rigid parts unbent, faces planar)." + (char)10);
            text.Append(over.Count == 0
                ? $"pass in motion: {rows.Count(r => !r.Hard && r != rest)} poses and clips within the limits." + (char)10
                : $"FAIL in motion, {over.Count} of {rows.Count(r => !r.Hard && r != rest)} judged rows over a limit: {string.Join(", ", over.Select(r => r.Name))}." + (char)10);
            text.Append((char)10);

            // The fault list: what to read, and to look at, instead of the sheets.
            var item = Path.GetFileName(worn.Items[k].Path);
            var faults = GarmentFaults.List(rows, limits, new FaultContext
            {
                Item = item, Body = Path.GetFileName(worn.Body.Path), Height = height, Margin = worn.Margin, Gap = subject.Recipe?.Gap ?? 0.005f * height, Held = subject.Recipe?.Hold?.Bone ?? "",
                Openings = subject.Recipe?.Openings ?? [], OpenMargin = subject.Recipe?.Gap ?? 0.005f * height,
                KitCommand = kit
                    ? $"MeshConvert garment kit {Path.GetFileName(checkedPath)} {Path.GetFileName(worn.Body.Path)} {string.Join(' ', worn.Items.Select(i => Path.GetFileName(i.Path)))}"
                    : $"MeshConvert garment kit <kit.mesh> {Path.GetFileName(worn.Body.Path)} {item}",
            });
            if (notPlanar > 0) faults.Add(GarmentFaults.NotPlanar(facts["notPlanar"]!.AsObject(), item));
            if (subject.Recipe == null) GarmentFaults.ForFinal(faults, item);
            if (pictures != null && faults.Count > 0)
            {
                Directory.CreateDirectory(pictures);
                var tiles = new List<Canvas>();
                var prefix = worn.Items.Count > 1 ? $"{name}_{Path.GetFileNameWithoutExtension(item)}" : name;
                foreach (var old in Directory.GetFiles(pictures, $"{prefix}_fault_*.png")) File.Delete(old);
                for (var n = 0; n < Math.Min(MaxPictures, faults.Count); n++)
                {
                    var shot = GarmentFaults.Shot(worn, faults[n], n + 1, recipe, poses);
                    faults[n].Picture = $"{prefix}_fault_{n + 1}.png";
                    shot.Save(Path.Combine(pictures, faults[n].Picture));
                    tiles.Add(shot);
                }
                RigRender.Sheet($"{prefix}: the faults, worst first (red: cloth under the skin). {prefix}_check.txt says what each is and what to try", tiles, 4).Save(Path.Combine(pictures, $"{prefix}_faults.png"), pictureSize);
            }
            // The openings close up, from outside and from under each (as the faults are).
            if (pictures != null && facts["open"] is JsonObject open && worn.Items.Count == 1 && GarmentRender.OpeningCount(worn) is var openings and > 0)
            {
                Directory.CreateDirectory(pictures);
                var prefix = name;
                var tiles = new List<Canvas>();
                for (var n = 1; n <= openings; n++)
                    foreach (var side in new[] { "", "_under" })
                        tiles.Add(GarmentRender.Shot(worn, $"open{n}{side}", "worn", null, recipe, 520, 520, true, $"open{n}{side}"));
                var path = Path.Combine(pictures, $"{prefix}_open.png");
                RigRender.Sheet($"{prefix}: its openings from outside and from under ({open["text"]})", tiles, 4).Save(path, pictureSize);
                open["picture"] = Path.GetFullPath(path).Replace('\\', '/');
            }
            facts["faults"] = new JsonArray(faults.Select((f, rank) => (JsonNode)f.Json(rank + 1, pictures)).ToArray());
            text.Append(GarmentFaults.Text(faults, rows.Count(r => !r.Hard)));
            text.Append((char)10);
        }
        json["items"] = list;

        // Item against item: where two of the kit's items touch or cross.
        if (worn.Items.Count > 1)
        {
            var pairs = tally!.Result;
            var pairJson = GarmentPairs.Json(worn, pairs);
            var pairFaults = GarmentPairs.Faults(worn, pairs, name);
            if (pictures != null && pairFaults.Count > 0)
            {
                Directory.CreateDirectory(pictures);
                foreach (var old in Directory.GetFiles(pictures, $"{name}_items_fault_*.png")) File.Delete(old);
                for (var n = 0; n < Math.Min(MaxPictures, pairFaults.Count); n++)
                {
                    pairFaults[n].Picture = $"{name}_items_fault_{n + 1}.png";
                    GarmentFaults.Shot(worn, pairFaults[n], n + 1, recipe, poses).Save(Path.Combine(pictures, pairFaults[n].Picture));
                }
            }
            pairJson["faults"] = new JsonArray(pairFaults.Select((f, rank) => (JsonNode)f.Json(rank + 1, pictures)).ToArray());
            pairJson["status"] = pairFaults.Count == 0 ? "pass" : "fail";
            json["itemPairs"] = pairJson;
            text.Append(GarmentPairs.Text(worn, pairs));
            text.Append(pairFaults.Count == 0 ? "items against items: no fault\n" : GarmentFaults.Text(pairFaults, 0).Replace("faults, worst first", "items against items, faults"));
            text.Append((char)10);
            fail |= pairFaults.Count > 0;
        }
        json["status"] = fail ? "fail" : "pass";
        return (json, text.ToString(), fail, perItemClips);
    }

    private static int GarmentCheckCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        var posesPath = Take(opts, "poses");
        var clips = Take(opts, "clips") ?? "all";
        var step = (int)Num(opts, "step", 1);
        var json = Take(opts, "json");
        var report = Take(opts, "report");
        var coverMargin = Take(opts, "margin");
        var faultsFolder = Take(opts, "faults");
        var pictureSize = (int)Num(opts, "size", PictureSize);
        NoMore(opts);
        if (positional.Count != 1) throw new ArgumentException("garment check <item|kit> [--poses <file>] [--clips all|none|a,b] [--step n] [--margin m] [--faults <folder>] [--json <file>] [--report <file.txt>]");
        var (worn, _, recipe) = GarmentLoad(positional[0], coverMargin);
        var result = GarmentChecked(worn, posesPath, clips, step, positional[0], recipe, faultsFolder, null, pictureSize);
        Log.Info(result.Text);
        if (json != null) File.WriteAllText(json, result.Json.ToJsonString(Indented));
        if (report != null) File.WriteAllText(report, result.Text);
        return result.Fail ? 2 : 0;
    }

    private static int GarmentShot(string[] args)
    {
        var (positional, opts) = Parse(args);
        var view = Take(opts, "view") ?? "front";
        var mode = Take(opts, "mode") ?? "worn";
        var pose = Take(opts, "pose");
        var clip = Take(opts, "clip");
        var frame = (int)Num(opts, "frame", 0);
        var (w, h) = Size(Take(opts, "size"), 720, 880);
        var wire = Num(opts, "wire", 1) != 0;
        var posesPath = Take(opts, "poses");
        var coverMargin = Take(opts, "margin");
        var captioned = Num(opts, "caption", 1) != 0;
        NoMore(opts);
        if (positional.Count != 2) throw new ArgumentException("garment shot <item|kit> <out.png> --view <name> [--mode worn|gap|weights|palette] [--pose <name> | --clip <name> --frame <n>] [--caption 0]");
        if (mode is not ("worn" or "gap" or "weights" or "palette")) throw new ArgumentException("--mode worn | gap | weights | palette");
        var (worn, whole, recipe) = GarmentLoad(positional[0], coverMargin);
        var subject = mode == "gap" ? whole : worn;
        Posed? posed = null;
        if (pose != null) posed = PoseTest.Apply(subject.Kit, PosesFor(worn.Body.Path, posesPath, worn).Find(p => p.Name == pose) ?? throw new ArgumentException($"no pose {pose}"));
        else if (clip != null)
        {
            var play = ClipPlayback.Load(subject.Kit, ClipPlayback.Resolve(worn.Body.Path, clip));
            posed = play.Skin(Math.Clamp(frame, 0, play.Frames - 1));
        }
        GarmentRender.Shot(subject, view, mode, posed, recipe, w, h, wire, captioned ? $"{view} {mode}{(pose != null ? " " + pose : clip != null ? $" {clip} f{frame}" : "")}" : "").Save(positional[1]);
        Log.Info($"wrote {positional[1]}");
        return 0;
    }

    private static Canvas GarmentSheetOf(Composed worn, Composed whole, GarmentRecipe? recipe, string kind, string? posesPath, IReadOnlyList<WearNumbers>? clipRows)
    {
        if (kind is "clips" or "worst" && GarmentCheck.Clips(worn.Body.Path).Count == 0)
            throw new ArgumentException($"--kind {kind}: no clips (.anim) in the folder named after {Path.GetFileName(worn.Body.Path)} beside it");
        if (kind == "clips") return GarmentRender.Clips(worn, GarmentCheck.Clips(worn.Body.Path), 7, "threequarter");
        if (kind == "worst" && clipRows == null)
        {
            var subject = WearSubject.Make(worn, 0);
            clipRows = GarmentCheck.Clips(worn.Body.Path).Select(c => subject.Clip(c)).ToList();
        }
        return GarmentRender.Sheet(worn, whole, kind, recipe, PosesFor(worn.Body.Path, posesPath, worn), clipRows);
    }

    private static int GarmentSheet(string[] args)
    {
        var (positional, opts) = Parse(args);
        var kind = Take(opts, "kind") ?? "rest";
        var posesPath = Take(opts, "poses");
        var coverMargin = Take(opts, "margin");
        var pictureSize = (int)Num(opts, "size", PictureSize);
        NoMore(opts);
        if (positional.Count != 2) throw new ArgumentException("garment sheet <item|kit> <out.png> --kind rest|closeups|weights|poses|clips|worst|cover");
        var (worn, whole, recipe) = GarmentLoad(positional[0], coverMargin);
        GarmentSheetOf(worn, whole, recipe, kind, posesPath, null).Save(positional[1], pictureSize);
        Log.Info($"wrote {positional[1]}");
        return 0;
    }

    private static int GarmentSheets(string[] args)
    {
        var (positional, opts) = Parse(args);
        var posesPath = Take(opts, "poses");
        var step = (int)Num(opts, "step", 1);
        var coverMargin = Take(opts, "margin");
        var pictureSize = (int)Num(opts, "size", PictureSize);
        NoMore(opts);
        if (positional.Count != 2) throw new ArgumentException("garment sheets <item|kit> <folder>");
        var (worn, whole, recipe) = GarmentLoad(positional[0], coverMargin);
        var folder = positional[1];
        Directory.CreateDirectory(folder);
        var name = Path.GetFileNameWithoutExtension(positional[0]);
        var result = GarmentChecked(worn, posesPath, "all", step, positional[0], recipe, folder, null, pictureSize);
        File.WriteAllText(Path.Combine(folder, name + "_check.txt"), result.Text);
        File.WriteAllText(Path.Combine(folder, name + "_check.json"), result.Json.ToJsonString(Indented));
        Log.Info(result.Text);
        var hasClips = GarmentCheck.Clips(worn.Body.Path).Count > 0;
        if (!hasClips) Log.Info($"no clips beside {Path.GetFileName(worn.Body.Path)}: no clip strips and no worst frames");
        foreach (var kind in new[] { "rest", "closeups", "weights", "poses", "clips", "worst", "cover" })
        {
            if (!hasClips && kind is "clips" or "worst") continue;
            var path = Path.Combine(folder, $"{name}_{kind}.png");
            GarmentSheetOf(worn, whole, recipe, kind, posesPath, result.Clips.Count > 0 ? result.Clips[0] : null).Save(path, pictureSize);
            Log.Info($"wrote {path}");
        }
        return result.Fail ? 2 : 0;
    }
}
