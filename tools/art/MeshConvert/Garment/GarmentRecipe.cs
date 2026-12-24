//
//  A worn item's recipe (<item name>.recipe beside the item's .mesh, KDL): everything `garment`
//  needs besides the garment as it was modelled (<item name>.source) and the body, so
//  source + body + recipe -> the fitted, weighted item, the same every time.
//
//      version 1
//      garment body="../../guard.mesh"
//      place offset="-0.005 0.39 0" scale=1
//      fit gap=0.006 min=0.003 reach=0.03 smooth=8 iterations=10 coarse=12 blend=0.04 ignore="" [lean=1] {   // lean: depth onto the body's line by height
//          hang { below 0.57 }                  // where it keeps its own shape (a selection)
//      }
//      parts {
//          part 2 rigid=#true                   // a connected part, by size (0 the largest): unbent, one weight
//                                               // set, the garment's own where the part is attached to it:
//                                               // the cloth under the whole of it (a buckle, a plate, a patch)
//          part 1 rigid=#true from=top          // ... the cloth beside its upper third: it hangs from there
//                                               // (a pouch on a belt, a scabbard, a tassel)
//          part 3 rigid=#true { w Hips 0.6; w Spine 0.4 }   // ... exactly these weights
//      }
//      skin smooth=3 rigid=4 {
//          skirt below=0.56 blend=0.05 share=0.85 full=0.1 middle=0.06 root=Hips legs="LeftUpLeg RightUpLeg"
//          drape arms="LeftArm RightArm" on=0.03 reach=0.16  // open cloth over the arms (GarmentDrape.cs)
//          edit assign bone=Hips weight=1 mode=replace { sphere 0 0.5 0.1 0.05 }
//          edit smooth iterations=2 { below 0.5 }
//      }
//      painted { v 412 { w mixamorig:Hips 0.5; w mixamorig:Spine 0.5 } }   // weights set by hand (the editor's weight paint)
//      moved { v 12 0.1 0.52 0.03 }                                          // vertices moved by hand
//      written weights="..." positions="..."    // what the tool last wrote, a mark per vertex
//
//  A selection is the vertices inside every one of its shapes:
//  sphere x y z r | box x0 y0 z0 x1 y1 z1 | above <joint|y> | below <joint|y> | side left|right
//  | part <n> | all. The fit reads a selection on the garment as it is placed, a weight edit on
//  the garment as it is fitted.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.Garment;

public sealed class SkirtRule
{
    public string Below = "Hips";           // a joint or a height
    public float Blend = 0.05f, Share = 0.85f, Full = 0.1f, Middle = 0.06f;
    public string Root = "Hips";
    public List<string> Legs = ["LeftUpLeg", "RightUpLeg"];
}

// The whole item one rigid piece held by one bone (a helmet on the head): placed by `place`, then,
// with `fit`, scaled and moved so it sits on the skin at the fit's gap with its lowest point at
// `rim` (the picture's), every vertex weighted to the bone alone.
public sealed class HoldRule
{
    public string Bone = "";
    public bool Fit = true;
    public float? Rim;                      // the height of the item's lowest point; null: the scale as placed
    // How it is seated with `fit`: auto (a ring round the bone's part, with the part through it, is
    // seated as a ring; else as a cap), cap (lowered from above), ring (round the part at its height).
    public string Seat = "auto";
    public float Under;                     // seat=face: how deep the plate may go under the skin at its nearest (GarmentFace.cs)
}

// An item, or one of its parts, laid along a bone (a wrap round a forearm, a band over a foot): the
// tube's own axis (from its shape) turned onto the bone's by the shortest turn, then `roll`
// degrees about it; its middle at `at` along the bone (0 its head joint, 1 its tail).
public sealed class LayRule
{
    public int Part = -1;                   // -1: the whole item
    public string Bone = "";
    public float? At;                       // null: where `place` puts the item's middle, along the bone
    public float Roll;
    public bool Flip;                       // the tube's other end toward the bone's head
    public List<Select> Where = [];         // a band of the item, read on the garment as modelled (its source's numbers)
}

// A part's shape changed before the fit, about its middle as placed: moved, turned (degrees about
// x, y, z), scaled along x, y, z (a buckle flatter, a pouch along the belt).
public sealed class PartShape
{
    public Vector3 Move, Turn, Scale = Vector3.One;
    public bool IsIdentity => Move == Vector3.Zero && Turn == Vector3.Zero && Scale == Vector3.One;
}

// Own skin through the cloth judged by where it is on the body: the bones' skin, the limit as a
// share of the body's height.
public sealed class RegionLimit
{
    public string Name = "";
    public List<string> Bones = [];         // names, or a prefix with * (LeftEar*)
    public float Through;
    public string Why = "";
}

public sealed class GarmentRecipe
{
    public string Body = "";                // the body's .mesh, from the recipe's folder
    public Vector3 Offset;
    public float Scale = 1;
    public Vector3 Turn;                    // degrees about x, then y, then z, about the source's origin, before the offset
    public HoldRule? Hold;
    public List<string> Touch = [];         // bones whose skin the item may pass by by design (an ear under a helmet's flap)
    public List<OpenRule> Openings = [];    // bones whose skin passes through the item: an opening cut there (GarmentOpen.cs)
    public List<LayRule> Lays = [];
    public float Gap = 0.006f, Min = 0.003f, Reach = 0.03f, Blend = 0.04f;
    public float Follow;                    // the hang: 0 keeps the model's own flare, 1 follows the legs as the rest hugs
    public float Lean;                      // 0..1: the garment's depth middle moved onto the body's, by height (GarmentPlace.Lean)
    public int Smooth = 8, Iterations = 10, Coarse = 12;
    public List<string> Ignore = [];
    public List<List<Select>> Hang = [];
    public SortedDictionary<int, bool> Rigid = [];
    public SortedDictionary<int, PartShape> PartShapes = [];
    public SortedDictionary<int, int> PartOn = [];          // a rigid part carried by another (a button on a pouch): its move, shape and weights
    public SortedDictionary<int, float> PartGap = [];       // a part's own gap off the skin (else the fit's)
    public SortedSet<int> Ropes = [];                       // parts fitted as a rope, strap or belt (`kind=rope`): the centre line laid, the section carried
    public SortedDictionary<int, int> PartRide = [];        // a part that hangs from another (`ride=<m>`): its top edge follows that part, in the fit and in motion
    public float GapOf(int part) => PartGap.TryGetValue(part, out var g) ? g : Gap;
    public List<RegionLimit> Limits = [];   // replace the default region of that name, or add one
    public SortedSet<int> RigidFromTop = [];                                     // parts that hang: weighted by the cloth beside their upper third
    public SortedDictionary<int, (string Bone, float W)[]> RigidWeights = [];    // parts with weights given
    public int SkinSmooth = 3, RigidBones = 4;
    public SkirtRule? Skirt;
    public DrapeRule? Drape;
    public List<WeightEdit> Edits = [];
    public SortedDictionary<int, (string Bone, float W)[]> Painted = [];
    public SortedDictionary<int, Vector3> Moved = [];
    public string WrittenWeights = "", WrittenPositions = "";
    public string WrittenOpened = "";       // an opened item's vertices against its source's (OpenMap); "" when not opened
    // What the tool last wrote beyond the source's vertices (GarmentHand.cs): a mark per face (its
    // corners and line), one of the topology and one of the sharp edges, and the opening's new
    // vertices (where, how weighted). "" in a recipe written before they were kept.
    public string WrittenFaces = "", WrittenTopology = "", WrittenEdges = "", WrittenMadeAt = "", WrittenMadeWeights = "";
    // The faces the tool cut to be planar (Planar.cs): "f:n ...", a face as the build made it before
    // the cut and how many stand in its place; "" when none was cut.
    public string WrittenPlanar = "";
    // Taken as it stands (`garment source`): its source is its own surface in place, nothing reshapes it.
    public bool Adopted;
    public List<string> AdoptedWas = [];    // the settings that shaped it before, for the record (none acts)
    // A mirrored item: the item it was mirrored from (from the recipe's folder) and a mark of that
    // item's .mesh and .source then; a different mark now: this side is stale.
    public string MirrorOf = "", MirrorMark = "";

    public static GarmentRecipe Read(string path) => Parse(File.ReadAllText(path), path);

    public static bool IsGarment(string path) =>
        File.Exists(path) && KdlDocument.Parse(File.ReadAllText(path), path).Node("garment") != null;

    public static GarmentRecipe Parse(string text, string path)
    {
        var document = KdlDocument.Parse(text, path);
        var header = document.Node("garment") ?? throw new InvalidDataException($"{path}: not a garment recipe (no `garment` node)");
        var recipe = new GarmentRecipe { Body = header.PropString("body", "") };
        if (document.Node("adopted") is { } adopted)
        {
            recipe.Adopted = true;
            foreach (var was in adopted.ChildrenNamed("was")) recipe.AdoptedWas.Add(was.GetString(0));
        }
        if (document.Node("mirror") is { } mirror)
        {
            recipe.MirrorOf = mirror.PropString("of", "");
            recipe.MirrorMark = mirror.PropString("mark", "");
        }
        if (document.Node("place") is { } place)
        {
            var o = Recipe.Words(place.PropString("offset", "0 0 0"));
            if (o.Count != 3) throw place.Error("place offset: \"x y z\"");
            recipe.Offset = new Vector3(F(o[0]), F(o[1]), F(o[2]));
            recipe.Scale = place.PropFloat("scale", 1);
            recipe.Turn = Triple(place, "turn", Vector3.Zero);
        }
        if (document.Node("hold") is { } hold)
            recipe.Hold = new HoldRule { Bone = hold.PropString("bone", ""), Fit = hold.PropBool("fit", true), Rim = hold.Prop("rim") is { IsNumber: true } rim ? rim.AsFloat() : null, Seat = hold.PropString("seat", "auto"), Under = hold.PropFloat("under", 0) };
        if (recipe.Hold is { Seat: not ("auto" or "cap" or "ring" or "face") }) throw document.Node("hold")!.Error("hold seat=auto|cap|ring|face");
        if (recipe.Hold is { Under: < 0 }) throw document.Node("hold")!.Error("hold under=<m> (0 or more)");
        if (recipe.Hold is { Bone.Length: 0 }) throw document.Node("hold")!.Error("hold bone=<Bone>");
        if (document.Node("touch") is { } touch)
            for (var k = 0; k < touch.ArgCount; k++) recipe.Touch.Add(touch.GetString(k));
        foreach (var open in document.NodesNamed("open"))
        {
            var rule = new OpenRule
            {
                Bones = Recipe.Words(open.PropString("bones", "")),
                Margin = open.Prop("margin") is { IsNumber: true } margin ? margin.AsFloat() : null,
                Edge = open.Prop("edge") is { IsNumber: true } edge ? edge.AsFloat() : null,
                Smooth = open.Prop("smooth") is { IsNumber: true } smooth ? (int)smooth.AsFloat() : null,
                Swing = open.Prop("swing") is { IsNumber: true } swing ? swing.AsFloat() : null,
            };
            if (rule.Bones.Count == 0) throw open.Error("open bones=\"Bone Bone*\" [margin=<m>] [edge=<m>]");
            if (rule.Margin is < 0 || rule.Edge is < 0) throw open.Error("open: margin and edge are 0 or more");
            recipe.Openings.RemoveAll(o => o.Key == rule.Key);
            recipe.Openings.Add(rule);
        }
        foreach (var lay in document.NodesNamed("lay"))
        {
            recipe.Lays.Add(new LayRule
            {
                Bone = lay.PropString("bone", ""), Part = lay.Prop("part") is { IsNumber: true } part ? (int)part.AsFloat() : -1,
                At = lay.Prop("at") is { IsNumber: true } at ? at.AsFloat() : null, Roll = lay.PropFloat("roll", 0), Flip = lay.PropBool("flip", false),
                Where = lay.PropString("where", "") is { Length: > 0 } where ? ParseSelects(where) : [],
            });
            if (recipe.Lays[^1].Bone.Length == 0) throw lay.Error("lay bone=<Bone> [part=<n>|all] [at=<0..1>] [roll=<degrees>] [flip=#true]");
        }
        if (document.Node("fit") is { } fit)
        {
            recipe.Follow = fit.PropFloat("follow", 0);
            recipe.Lean = fit.PropFloat("lean", 0);
            if (recipe.Lean is < 0 or > 1) throw fit.Error("fit lean=<0..1>");
            recipe.Gap = fit.PropFloat("gap", recipe.Gap);
            recipe.Min = fit.PropFloat("min", recipe.Min);
            recipe.Reach = fit.PropFloat("reach", recipe.Reach);
            recipe.Blend = fit.PropFloat("blend", recipe.Blend);
            recipe.Smooth = fit.PropInt("smooth", recipe.Smooth);
            recipe.Iterations = fit.PropInt("iterations", recipe.Iterations);
            recipe.Coarse = fit.PropInt("coarse", recipe.Coarse);
            recipe.Ignore = Recipe.Words(fit.PropString("ignore", ""));
            foreach (var hang in fit.ChildrenNamed("hang")) recipe.Hang.Add(Selects(hang));
        }
        foreach (var part in document.Node("parts")?.Children ?? [])
            if (part.Name == "part")
            {
                var number = part.GetInt(0);
                if (part.Prop("rigid") != null) recipe.Rigid[number] = part.PropBool("rigid", true);
                var shape = new PartShape { Move = Triple(part, "move", Vector3.Zero), Turn = Triple(part, "turn", Vector3.Zero), Scale = Triple(part, "scale", Vector3.One) };
                if (!shape.IsIdentity) recipe.PartShapes[number] = shape;
                if (part.Prop("on") is { IsNumber: true } on) recipe.PartOn[number] = (int)on.AsFloat();
                if (part.Prop("gap") is { IsNumber: true } gap) recipe.PartGap[number] = gap.AsFloat();
                if (part.Prop("ride") is { IsNumber: true } ride) recipe.PartRide[number] = (int)ride.AsFloat();
                switch (part.PropString("kind", ""))
                {
                    case "": case "cloth": break;
                    case "rope": recipe.Ropes.Add(number); break;
                    default: throw part.Error("part kind: rope (a rope, strap or belt: its centre line laid on the skin, its section carried) | cloth");
                }
                if (recipe.PartRide.TryGetValue(number, out var carrier) && carrier == number) throw part.Error("part ride: another part");
                var from = part.PropString("from", "all");
                if (from is not ("top" or "all")) throw part.Error("part from: all | top");
                if (from == "top") recipe.RigidFromTop.Add(number);
                var given = part.ChildrenNamed("w").Select(w => (w.GetString(0), w.GetFloat(1))).ToArray();
                if (given.Length > 0) recipe.RigidWeights[number] = given;
                if ((from == "top" || given.Length > 0 || recipe.PartOn.ContainsKey(number)) && !recipe.Rigid.ContainsKey(number)) recipe.Rigid[number] = true;
            }
        foreach (var region in document.Node("limits")?.ChildrenNamed("region") ?? [])
            recipe.Limits.Add(new RegionLimit { Name = region.GetString(0), Through = region.PropFloat("through", 0.01f), Bones = Recipe.Words(region.PropString("bones", "")) });
        if (document.Node("skin") is { } skin)
        {
            recipe.SkinSmooth = skin.PropInt("smooth", recipe.SkinSmooth);
            recipe.RigidBones = Math.Clamp(skin.PropInt("rigid", recipe.RigidBones), 1, RigMath.MaxInfluences);
            foreach (var node in skin.Children ?? [])
                switch (node.Name)
                {
                    case "skirt":
                        recipe.Skirt = new SkirtRule
                        {
                            Below = node.Prop("below") is { } below ? (below.IsNumber ? RigMath.Num(below.AsFloat(), 5) : below.AsString()) : "Hips",
                            Blend = node.PropFloat("blend", 0.05f), Share = node.PropFloat("share", 0.85f), Full = node.PropFloat("full", 0.1f),
                            Middle = node.PropFloat("middle", 0.06f), Root = node.PropString("root", "Hips"),
                            Legs = Recipe.Words(node.PropString("legs", "LeftUpLeg RightUpLeg")),
                        };
                        if (recipe.Skirt.Legs.Count != 2) throw node.Error("skirt legs: two bones, the left then the right");
                        break;
                    case "drape":
                        recipe.Drape = new DrapeRule
                        {
                            Arms = node.Prop("arms") != null ? Recipe.Words(node.PropString("arms", "")) : ["LeftArm", "RightArm"],
                            On = node.PropFloat("on", 0.03f),
                            Reach = node.PropFloat("reach", 0.16f),
                        };
                        if (recipe.Drape.Reach < recipe.Drape.On) throw node.Error("drape reach=<m>: at least on");
                        if (recipe.Drape.Arms.Count == 0) throw node.Error("drape arms=\"LeftArm RightArm\": the arm chains' first bones");
                        if (recipe.Drape.On <= 0) throw node.Error("drape on=<m>: above 0");
                        break;
                    case "edit":
                        var edit = new WeightEdit
                        {
                            Op = node.GetString(0), Bone = node.PropString("bone", ""), Weight = node.PropFloat("weight", 1), Mode = node.PropString("mode", "replace"),
                            Iterations = node.PropInt("iterations", 1), Where = Selects(node),
                        };
                        if (edit.Op is not ("assign" or "smooth")) throw node.Error($"edit {edit.Op}: assign | smooth");
                        recipe.Edits.Add(edit);
                        break;
                    default:
                        throw node.Error($"skin: unknown node {node.Name} (skirt, drape, edit)");
                }
        }
        foreach (var v in document.Node("painted")?.Children ?? [])
            recipe.Painted[v.GetInt(0)] = v.ChildrenNamed("w").Select(w => (w.GetString(0), w.GetFloat(1))).ToArray();
        foreach (var v in document.Node("moved")?.Children ?? [])
            recipe.Moved[v.GetInt(0)] = new Vector3(v.GetFloat(1), v.GetFloat(2), v.GetFloat(3));
        if (document.Node("written") is { } written)
        {
            recipe.WrittenWeights = written.PropString("weights", "");
            recipe.WrittenPositions = written.PropString("positions", "");
            recipe.WrittenOpened = written.PropString("opened", "");
            recipe.WrittenMadeAt = written.PropString("madeat", "");
            recipe.WrittenMadeWeights = written.PropString("madew", "");
            recipe.WrittenFaces = written.PropString("faces", "");
            recipe.WrittenTopology = written.PropString("topology", "");
            recipe.WrittenEdges = written.PropString("edges", "");
            recipe.WrittenPlanar = written.PropString("planar", "");
        }
        return recipe;
    }

    private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static Vector3 Triple(KdlNode node, string name, Vector3 fallback)
    {
        if (node.Prop(name) == null) return fallback;
        var words = Recipe.Words(node.PropString(name, ""));
        if (words.Count != 3) throw node.Error($"{name}=\"x y z\"");
        return new Vector3(F(words[0]), F(words[1]), F(words[2]));
    }

    private static string Three(Vector3 v) => $"\"{N(v.X)} {N(v.Y)} {N(v.Z)}\"";

    // The rigid parts' default rule and the hold: every part of a held item is rigid.
    public bool AllRigid => Hold != null;

    private static List<Select> Selects(KdlNode node)
    {
        var list = new List<Select>();
        foreach (var child in node.Children ?? [])
        {
            var select = new Select { Kind = child.Name };
            var numbers = new List<float>();
            for (var k = 0; k < child.ArgCount; k++)
            {
                if (child.Arg(k).IsNumber) numbers.Add(child.GetFloat(k));
                else select.Name = child.GetString(k);
            }
            select.N = [.. numbers];
            Check(select, child.Name);
            list.Add(select);
        }
        return list;
    }

    private static void Check(Select select, string text)
    {
        var need = select.Kind switch { "sphere" => 4, "box" => 6, "plane" => 6, "part" => 1, _ => 0 };
        if (select.Kind is not ("sphere" or "box" or "plane" or "above" or "below" or "side" or "part" or "all")) throw new ArgumentException($"selection `{text}`: sphere | box | plane | above | below | side | part | all");
        if (select.N.Length < need) throw new ArgumentException($"selection `{text}`: {select.Kind} takes {need} numbers");
        if (select.Kind is "above" or "below" && select.Name.Length == 0 && select.N.Length == 0) throw new ArgumentException($"selection `{text}`: {select.Kind} <joint|y>");
    }

    // A selection from its command-line form: "below 0.57; side left".
    public static List<Select> ParseSelects(string text)
    {
        var list = new List<Select>();
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = Recipe.Words(part);
            var select = new Select { Kind = words[0] };
            var numbers = new List<float>();
            foreach (var word in words.Skip(1))
                if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) numbers.Add(number);
                else select.Name = word;
            select.N = [.. numbers];
            Check(select, part);
            list.Add(select);
        }
        return list;
    }

    private static string N(float v) => RigMath.Num(v, 5);

    // A selection in its command-line form ("plane 0 0.07 0 0 -1 0.3; side left").
    public static string SelectText(List<Select> where) =>
        string.Join("; ", where.Select(s => s.Kind + (s.Name.Length > 0 ? " " + s.Name : "") + string.Concat(s.N.Select(n => " " + N(n)))));

    private static string Shapes(List<Select> where) =>
        where.Count == 0 ? "{ all }" : "{ " + string.Join("; ", where.Select(s => s.Kind + (s.Name.Length > 0 ? " " + s.Name : "") + string.Concat(s.N.Select(n => " " + N(n))))) + " }";

    public string Write()
    {
        var sb = new StringBuilder();
        sb.Append("// The garment recipe of the .mesh beside it: `MeshConvert garment` makes the worn item from the garment as\n");
        sb.Append("// modelled (the .source beside it), the body and this (README, \"Worn items\"). Edit it as text\n");
        sb.Append("// or with `MeshConvert garment place|fit|hang|part|skirt|weight|unpaint|unpin`.\n");
        sb.Append("version 1\n");
        sb.Append($"garment body={RigMath.KdlString(Body)}\n");
        if (Adopted)
        {
            sb.Append("// TAKEN AS IT STANDS (`garment source`): the .source is this item's surface as a person left it, in place on the body.\n");
            sb.Append("// Nothing reshapes it any more: no place, turn, scale, part shape, hold fit or rim, lay, hang or opening cut (those\n");
            sb.Append("// commands refuse); every vertex and face stays where it is. What still acts: ");
            sb.Append(Hold is { } held ? $"every vertex weighted to {held.Bone} (hold) where no weight is painted" : "the skin's weights from the body (skin, skirt, weight edits) where no weight is painted");
            sb.Append(Painted.Count > 0 ? $"; {Painted.Count} vertices' weights painted, kept (`garment unpaint` weights them by the rule)" : "");
            sb.Append(Openings.Count > 0 ? "; the open lines are judged by the check, not cut" : "");
            sb.Append(". `was`: what shaped it before, for the record.\n");
            sb.Append("adopted {\n");
            foreach (var was in AdoptedWas) sb.Append($"    was {RigMath.KdlString(was)}\n");
            sb.Append("}\n");
        }
        if (MirrorOf.Length > 0)
        {
            sb.Append("// Mirrored from that item (`garment mirror`); when its .mesh or .source changes, this side is stale (builds and checks say so).\n");
            sb.Append($"mirror of={RigMath.KdlString(MirrorOf)} mark={RigMath.KdlString(MirrorMark)}\n");
        }
        sb.Append($"place offset=\"{N(Offset.X)} {N(Offset.Y)} {N(Offset.Z)}\" scale={N(Scale)}");
        if (Turn != Vector3.Zero) sb.Append($" turn={Three(Turn)}");
        sb.Append('\n');
        if (Hold is { } hold)
        {
            sb.Append($"hold bone={RigMath.KdlString(hold.Bone)}");
            if (!hold.Fit) sb.Append(" fit=#false");
            if (hold.Rim is { } rim) sb.Append($" rim={N(rim)}");
            if (hold.Seat != "auto") sb.Append($" seat={hold.Seat}");
            if (hold.Under != 0) sb.Append($" under={N(hold.Under)}");
            sb.Append('\n');
        }
        if (Touch.Count > 0) sb.Append($"touch {string.Join(' ', Touch.Select(RigMath.KdlString))}\n");
        foreach (var open in Openings)
        {
            sb.Append($"open bones={RigMath.KdlString(open.Key)}");
            if (open.Margin is { } margin) sb.Append($" margin={N(margin)}");
            if (open.Edge is { } edge) sb.Append($" edge={N(edge)}");
            if (open.Smooth is { } smooth) sb.Append($" smooth={smooth}");
            if (open.Swing is { } swing) sb.Append($" swing={N(swing)}");
            sb.Append('\n');
        }
        foreach (var lay in Lays)
        {
            sb.Append($"lay bone={RigMath.KdlString(lay.Bone)} part={(lay.Part < 0 ? "all" : lay.Part.ToString(CultureInfo.InvariantCulture))}");
            if (lay.At is { } at) sb.Append($" at={N(at)}");
            if (lay.Roll != 0) sb.Append($" roll={N(lay.Roll)}");
            if (lay.Flip) sb.Append(" flip=#true");
            if (lay.Where.Count > 0) sb.Append($" where={RigMath.KdlString(SelectText(lay.Where))}");
            sb.Append('\n');
        }
        sb.Append($"fit gap={N(Gap)} min={N(Min)} reach={N(Reach)} smooth={Smooth} iterations={Iterations} coarse={Coarse} blend={N(Blend)}");
        if (Follow != 0) sb.Append($" follow={N(Follow)}");
        if (Lean != 0) sb.Append($" lean={N(Lean)}");
        if (Ignore.Count > 0) sb.Append($" ignore=\"{string.Join(' ', Ignore)}\"");
        if (Hang.Count > 0)
        {
            sb.Append(" {\n");
            foreach (var hang in Hang) sb.Append($"    hang {Shapes(hang)}\n");
            sb.Append('}');
        }
        sb.Append('\n');
        if (Rigid.Count + PartShapes.Count + PartOn.Count + PartGap.Count + Ropes.Count + PartRide.Count > 0)
        {
            sb.Append("parts {\n");
            foreach (var part in Rigid.Keys.Union(PartShapes.Keys).Union(PartOn.Keys).Union(PartGap.Keys).Union(Ropes).Union(PartRide.Keys).OrderBy(p => p))
            {
                sb.Append($"    part {part}");
                if (Rigid.TryGetValue(part, out var rigid)) sb.Append($" rigid={(rigid ? "#true" : "#false")}");
                if (PartShapes.TryGetValue(part, out var shape))
                {
                    if (shape.Move != Vector3.Zero) sb.Append($" move={Three(shape.Move)}");
                    if (shape.Turn != Vector3.Zero) sb.Append($" turn={Three(shape.Turn)}");
                    if (shape.Scale != Vector3.One) sb.Append($" scale={Three(shape.Scale)}");
                }
                if (PartOn.TryGetValue(part, out var on)) sb.Append($" on={on}");
                if (Ropes.Contains(part)) sb.Append(" kind=rope");
                if (PartGap.TryGetValue(part, out var gap)) sb.Append($" gap={N(gap)}");
                if (PartRide.TryGetValue(part, out var ride)) sb.Append($" ride={ride}");
                if (RigidFromTop.Contains(part)) sb.Append(" from=top");
                if (RigidWeights.TryGetValue(part, out var given))
                    sb.Append($" {{ {string.Join("; ", given.Select(w => $"w {w.Bone} {RigMath.Num(w.W, RigMath.WeightDecimals)}"))} }}");
                sb.Append('\n');
            }
            sb.Append("}\n");
        }
        if (Limits.Count > 0)
        {
            sb.Append("limits {\n");
            foreach (var region in Limits)
                sb.Append($"    region {RigMath.KdlString(region.Name)} through={N(region.Through)}{(region.Bones.Count > 0 ? $" bones=\"{string.Join(' ', region.Bones)}\"" : "")}\n");
            sb.Append("}\n");
        }
        sb.Append($"skin smooth={SkinSmooth} rigid={RigidBones}");
        if (Skirt != null || Drape != null || Edits.Count > 0)
        {
            sb.Append(" {\n");
            if (Skirt is { } s)
                sb.Append($"    skirt below={s.Below} blend={N(s.Blend)} share={N(s.Share)} full={N(s.Full)} middle={N(s.Middle)} root={s.Root} legs=\"{string.Join(' ', s.Legs)}\"\n");
            if (Drape is { } d)
                sb.Append($"    drape arms=\"{string.Join(' ', d.Arms)}\" on={N(d.On)} reach={N(d.Reach)}\n");
            foreach (var e in Edits)
            {
                sb.Append($"    edit {e.Op}");
                if (e.Op == "assign") sb.Append($" bone={e.Bone} weight={N(e.Weight)} mode={e.Mode}");
                if (e.Op == "smooth") sb.Append($" iterations={e.Iterations}");
                sb.Append(' ').Append(Shapes(e.Where)).Append('\n');
            }
            sb.Append('}');
        }
        sb.Append('\n');
        if (Painted.Count > 0)
        {
            sb.Append("// Weights set by hand (the editor's weight paint): kept through every fit and skin. `garment unpaint` drops them.\n");
            sb.Append("painted {\n");
            foreach (var (v, weights) in Painted)
                sb.Append($"    v {v} {{ {string.Join("; ", weights.Select(w => $"w {RigMath.KdlString(w.Bone)} {RigMath.Num(w.W, RigMath.WeightDecimals)}"))} }}\n");
            sb.Append("}\n");
        }
        if (Moved.Count > 0)
        {
            sb.Append("// Vertices moved by hand: kept where they were put. `garment unpin` drops them.\n");
            sb.Append("moved {\n");
            foreach (var (v, p) in Moved) sb.Append($"    v {v} {RigMath.Num(p.X, 4)} {RigMath.Num(p.Y, 4)} {RigMath.Num(p.Z, 4)}\n");
            sb.Append("}\n");
        }
        if (WrittenWeights.Length + WrittenPositions.Length + WrittenOpened.Length + WrittenTopology.Length > 0)
        {
            sb.Append("// What the tool last wrote, a mark per vertex: how a change made by hand is told from the tool's own");
            sb.Append(WrittenOpened.Length > 0 ? " (by the source's vertices); opened: the opened item's vertices, each a source vertex or a place on a source edge (a/b/t); madeat, madew: the opening's new vertices" : "");
            sb.Append(WrittenTopology.Length > 0 ? "; faces: a mark per face, topology and edges one each (a command refuses what it cannot carry; `garment source` takes the item as it stands)" : "");
            sb.Append(WrittenPlanar.Length > 0 ? "; planar: the faces cut to be planar (face:faces in its place), the tool's own cut" : "");
            sb.Append(".\n");
            sb.Append($"written weights=\"{WrittenWeights}\" positions=\"{WrittenPositions}\"{(WrittenOpened.Length > 0 ? $" opened=\"{WrittenOpened}\"" : "")}");
            if (WrittenMadeAt.Length > 0) sb.Append($" madeat=\"{WrittenMadeAt}\" madew=\"{WrittenMadeWeights}\"");
            if (WrittenTopology.Length > 0) sb.Append($" faces=\"{WrittenFaces}\" topology=\"{WrittenTopology}\" edges=\"{WrittenEdges}\"");
            if (WrittenPlanar.Length > 0) sb.Append($" planar=\"{WrittenPlanar}\"");
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
