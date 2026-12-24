//
//  A character's rig as a recipe (<mesh name>.recipe beside the .mesh, KDL): everything `rig`
//  needs besides the mesh, so mesh + recipe -> the rigged mesh, the same every time.
//
//      version 1
//      recipe template=human digits=4
//      joints {
//          Hips 0 0.51 0.012 by=torso                  // the fit rule that placed it
//          LeftArm 0.118 0.92 -0.01 by=set locked=#true   // set by hand or by a command; a refit keeps it
//      }
//      extras {
//          chain LeftEar parent=Head blend=0.35 by=ears { p 0.1 1 0; p 0.2 1.02 -0.01; p 0.3 1.03 -0.03 }
//      }
//      weights {
//          bone LeftArm reach=1.2 falloff=1 smooth=2 priority=1
//          region only="Head Neck LeftEar* RightEar*" { above Neck }
//          edit assign bone=Head weight=1 mode=replace { sphere 0 1.05 0.1 0.05 }
//          edit smooth iterations=2 { bone LeftForeArm 0.2 }
//          edit mirror from=left { all }
//          edit blend bone=LeftArm width=0.06 { sphere 0.14 0.92 -0.08 0.09 }
//      }
//      painted {                                   // weights painted by hand, the last weight step (RigPaint.cs)
//          v 412 0.1035 0.9585 -0.0601 { w mixamorig:LeftArm 0.62; w mixamorig:LeftShoulder 0.38 }
//      }
//      written weights="63698879af5c..."           // what `rig` last wrote, a mark per vertex
//
//  Joints are named as the mesh's bones are, without the prefix (a template's own joint name is
//  accepted wherever a joint is named). A joint the recipe lacks is fitted; `--refit` fits every
//  joint that is not locked. A selection is the vertices inside every one of its shapes:
//  sphere x y z r | box x0 y0 z0 x1 y1 z1 | above <joint|y> | below <joint|y> | bone <name> [min]
//  | side left|right | all.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using NoZ;

using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class RecipeJoint
{
    public string Name = "";
    public Vector3 P;
    public string By = "fit";
    public bool Locked;
}

public sealed class Select
{
    public string Kind = "all";
    public string Name = "";
    public float[] N = [];
}

public sealed class BoneSetting
{
    public string Bone = "";
    public float Reach = 1, Falloff = 1, Priority;
    public int Smooth;
}

public sealed class RegionRule
{
    public List<string> Only = [];
    public List<Select> Where = [];
}

public sealed class WeightEdit
{
    public string Op = "assign";            // assign | smooth | mirror | blend
    public string Bone = "";
    public float Weight = 1;
    public string Mode = "replace";         // replace | add
    public int Iterations = 1;
    public string From = "left";
    public float Width;                     // blend: metres across the joint over which the bone above hands over to the bone
    public List<Select> Where = [];
}

public sealed class Recipe
{
    public string Template = "human";
    public int Digits;                      // per hand, thumb included (0: not fitted yet)
    public List<RecipeJoint> Joints = [];
    public List<ExtraChain> Extras = [];
    public List<BoneSetting> Bones = [];
    public List<RegionRule> Regions = [];
    public List<WeightEdit> Edits = [];
    public List<CopyRule> Copies = [];      // weights copied from a rigged reference (WeightCopy.cs)
    public SortedDictionary<int, PaintedVertex> Painted = [];   // weights painted by hand, by vertex (RigPaint.cs)
    public string Written = "";             // what `rig` last wrote, a mark per vertex (RigPaint.Marks)
    public string Dir = "";                 // the recipe's folder: a copy's reference may be named relative to it

    public RecipeJoint? Find(string name) => Joints.Find(j => j.Name == name);

    // The joint's name as the recipe has it, from that, the mesh's bone name or the template's.
    public static string Resolve(RigTemplate t, string name)
    {
        var bare = name.Contains(':') ? name[(name.LastIndexOf(':') + 1)..] : name;
        foreach (var j in t.Joints)
            if (j.Game.Length > 0 && (string.Equals(j.Game, bare, StringComparison.OrdinalIgnoreCase) || string.Equals(j.Name, bare, StringComparison.OrdinalIgnoreCase)))
                return j.Game;
        return bare;
    }

    public static string Other(string name) =>
        name.StartsWith("Left", StringComparison.Ordinal) ? "Right" + name[4..] : name.StartsWith("Right", StringComparison.Ordinal) ? "Left" + name[5..] : name;

    public void Set(string name, Vector3 p, string by, bool? locked = null)
    {
        var joint = Find(name);
        if (joint == null) Joints.Add(joint = new RecipeJoint { Name = name });
        joint.P = p;
        joint.By = by;
        if (locked != null) joint.Locked = locked.Value;
    }

    // In the template's order, extras' and unknown joints last.
    public void Sort(RigTemplate t)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var j in t.Joints)
            if (j.Game.Length > 0) order[j.Game] = order.Count;
        Joints = Joints.OrderBy(j => order.TryGetValue(j.Name, out var k) ? k : int.MaxValue).ToList();
    }

    public static Recipe Read(string path) => Parse(File.ReadAllText(path), path);

    public static Recipe Parse(string text, string path)
    {
        var document = KdlDocument.Parse(text, path);
        var recipe = new Recipe { Dir = path.Length > 0 ? Path.GetDirectoryName(Path.GetFullPath(path)) ?? "" : "" };
        if (document.Node("recipe") is { } header)
        {
            recipe.Template = header.PropString("template", "human");
            recipe.Digits = header.PropInt("digits", 0);
        }
        foreach (var node in document.Node("joints")?.Children ?? [])
            recipe.Joints.Add(new RecipeJoint
            {
                Name = node.Name, P = new Vector3(node.GetFloat(0), node.GetFloat(1), node.GetFloat(2)),
                By = node.PropString("by", "set"), Locked = node.PropBool("locked", false),
            });
        foreach (var node in document.Node("extras")?.Children ?? [])
        {
            if (node.Name != "chain") continue;
            var chain = new ExtraChain { Name = node.GetString(0), Parent = node.PropString("parent", "Head"), Blend = node.PropFloat("blend", 0.35f), Finder = node.PropString("by", "") };
            foreach (var p in node.ChildrenNamed("p")) chain.Points.Add(new Vector3(p.GetFloat(0), p.GetFloat(1), p.GetFloat(2)));
            if (chain.Points.Count < 2) throw node.Error($"chain {chain.Name}: at least two points (base and tip)");
            recipe.Extras.Add(chain);
        }
        foreach (var node in document.Node("weights")?.Children ?? [])
        {
            switch (node.Name)
            {
                case "bone":
                    recipe.Bones.Add(new BoneSetting
                    {
                        Bone = node.GetString(0), Reach = node.PropFloat("reach", 1), Falloff = node.PropFloat("falloff", 1),
                        Smooth = node.PropInt("smooth", 0), Priority = node.PropFloat("priority", 0),
                    });
                    break;
                case "region":
                    recipe.Regions.Add(new RegionRule { Only = Words(node.PropString("only", "")), Where = Selects(node) });
                    break;
                case "edit":
                    recipe.Edits.Add(new WeightEdit
                    {
                        Op = node.GetString(0), Bone = node.PropString("bone", ""), Weight = node.PropFloat("weight", 1), Mode = node.PropString("mode", "replace"),
                        Iterations = node.PropInt("iterations", 1), From = node.PropString("from", "left"), Width = node.PropFloat("width", 0), Where = Selects(node),
                    });
                    break;
                case "copy":
                    recipe.Copies.Add(CopyRule.Read(node, Selects(node)));
                    break;
                default:
                    throw node.Error($"weights: unknown node {node.Name} (bone, copy, region, edit)");
            }
        }
        foreach (var node in document.Node("painted")?.Children ?? [])
        {
            if (node.Name != "v") throw node.Error($"painted: unknown node {node.Name} (v <index> <x> <y> <z> {{ w <bone> <weight>; ... }})");
            recipe.Painted[node.GetInt(0)] = new PaintedVertex
            {
                At = node.ArgCount >= 4 ? new Vector3(node.GetFloat(1), node.GetFloat(2), node.GetFloat(3)) : Vector3.Zero,
                W = node.ChildrenNamed("w").Select(w => (w.GetString(0), w.GetFloat(1))).ToArray(),
            };
        }
        if (document.Node("written") is { } written) recipe.Written = written.PropString("weights", "");
        return recipe;
    }

    public static List<string> Words(string text) => text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).ToList();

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
            list.Add(select);
        }
        return list;
    }

    // A selection from its command-line form: "sphere 0 1 0 0.1; above Neck".
    public static List<Select> ParseSelects(string text)
    {
        var list = new List<Select>();
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = Words(part);
            var select = new Select { Kind = words[0] };
            var numbers = new List<float>();
            foreach (var word in words.Skip(1))
                if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) numbers.Add(number);
                else select.Name = word;
            select.N = [.. numbers];
            var need = select.Kind switch { "sphere" => 4, "box" => 6, _ => 0 };
            if (select.Kind is not ("sphere" or "box" or "above" or "below" or "bone" or "side" or "all")) throw new ArgumentException($"selection `{part}`: sphere | box | above | below | bone | side | all");
            if (numbers.Count < need) throw new ArgumentException($"selection `{part}`: {select.Kind} takes {need} numbers");
            list.Add(select);
        }
        return list;
    }

    private static string N(float v) => RigMath.Num(v, 5);

    private static string Shapes(List<Select> where)
    {
        if (where.Count == 0) return " { all }";
        return " { " + string.Join("; ", where.Select(s => s.Kind + (s.Name.Length > 0 ? " " + s.Name : "") + string.Concat(s.N.Select(n => " " + N(n))))) + " }";
    }

    public string Write()
    {
        var sb = new StringBuilder();
        sb.Append("// The rig recipe of the .mesh beside it: `MeshConvert rig` makes the rigged mesh from the mesh and this\n");
        sb.Append("// (README, \"rig\"). Edit it as text or with `MeshConvert rig joint|extra|weight`.\n");
        sb.Append("version 1\n");
        sb.Append($"recipe template={Template} digits={Digits}\n");
        sb.Append("joints {\n");
        foreach (var j in Joints)
            sb.Append($"    {j.Name} {N(j.P.X)} {N(j.P.Y)} {N(j.P.Z)} by={RigMath.KdlString(j.By)}{(j.Locked ? " locked=#true" : "")}\n");
        sb.Append("}\n");
        if (Extras.Count > 0)
        {
            sb.Append("extras {\n");
            foreach (var c in Extras)
                sb.Append($"    chain {c.Name} parent={c.Parent} blend={N(c.Blend)}{(c.Finder.Length > 0 ? " by=" + c.Finder : "")} {{ {string.Join("; ", c.Points.Select(p => $"p {N(p.X)} {N(p.Y)} {N(p.Z)}"))} }}\n");
            sb.Append("}\n");
        }
        if (Bones.Count + Copies.Count + Regions.Count + Edits.Count > 0)
        {
            sb.Append("weights {\n");
            foreach (var b in Bones) sb.Append($"    bone {b.Bone} reach={N(b.Reach)} falloff={N(b.Falloff)} smooth={b.Smooth} priority={N(b.Priority)}\n");
            foreach (var c in Copies) sb.Append(c.Write(Shapes(c.Where)));
            foreach (var r in Regions) sb.Append($"    region only=\"{string.Join(' ', r.Only)}\"{Shapes(r.Where)}\n");
            foreach (var e in Edits)
            {
                sb.Append($"    edit {e.Op}");
                if (e.Op == "assign") sb.Append($" bone={e.Bone} weight={N(e.Weight)} mode={e.Mode}");
                if (e.Op == "smooth") sb.Append($" iterations={e.Iterations}{(e.Bone.Length > 0 ? " bone=" + e.Bone : "")}");
                if (e.Op == "mirror") sb.Append($" from={e.From}");
                if (e.Op == "blend") sb.Append($" bone={e.Bone} width={N(e.Width)}");
                sb.Append(Shapes(e.Where)).Append('\n');
            }
            sb.Append("}\n");
        }
        if (Painted.Count > 0)
        {
            sb.Append("// Weights painted by hand (the editor's weight paint): kept through every `rig` run, the last weight step. `rig unpaint` drops them.\n");
            sb.Append("painted {\n");
            foreach (var (v, p) in Painted)
                sb.Append($"    v {v} {RigPaint.Format(p.At.X)} {RigPaint.Format(p.At.Y)} {RigPaint.Format(p.At.Z)} {{ {string.Join("; ", p.W.Select(w => $"w {RigMath.KdlString(w.Bone)} {RigPaint.Format(w.W)}"))} }}\n");
            sb.Append("}\n");
        }
        if (Written.Length > 0)
        {
            sb.Append("// What `rig` last wrote, a mark per vertex: how weights painted by hand are told from the tool's own.\n");
            sb.Append($"written weights=\"{Written}\"\n");
        }
        return sb.ToString();
    }
}
