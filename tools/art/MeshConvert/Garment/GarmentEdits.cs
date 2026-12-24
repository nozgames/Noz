//
//  The recipe changes the commands make by meaning (`garment place box`, `hold`, `lay`, `touch`,
//  `mirror`): each says in its log line what it set, so a run's output is its own record.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Garment;

public static class GarmentEdits
{
    private static string N(float v) => RigMath.Num(v, 4);

    // The item as modelled, its height (its source's).
    public static float Height(GarmentMesh g) => g.Mesh.P.Max(p => p.Y) - g.Mesh.P.Min(p => p.Y);

    // Offset and scale from a picture box; a held item's rim from its bottom; each lay's place
    // along its bone from where the box puts the item.
    public static string ApplyBox(GarmentRecipe recipe, Rigged body, GarmentMesh g, string boxPath)
    {
        var (offset, scale, bottom, min, max) = GarmentPlace.FromBox(boxPath, body, Height(g));
        recipe.Offset = offset;
        recipe.Scale = scale;
        var said = $"place from {Path.GetFileName(boxPath)}: box {N(min.X)} {N(min.Y)} {N(min.Z)} .. {N(max.X)} {N(max.Y)} {N(max.Z)} on the body; offset {N(offset.X)} {N(offset.Y)} {N(offset.Z)}, scale {N(scale)}";
        if (recipe.Hold is { } hold)
        {
            hold.Rim = MathF.Round(bottom, 4);
            said += $"; the rim at {N(bottom)}";
        }
        foreach (var lay in recipe.Lays) lay.At = null;
        if (recipe.Lays.Count > 0)
        {
            var placed = GarmentPlace.Run(g, recipe, body);
            foreach (var frame in placed.Lays)
            {
                frame.Rule.At = MathF.Round(frame.At, 3);
                said += $"; laid at {N(frame.At)} along {body.Short[frame.Bone]}";
            }
        }
        return said;
    }

    public static string SetHold(GarmentRecipe recipe, Rigged body, string bone, bool fit, float? rim, string? seat = null, float? under = null)
    {
        body.Need(bone);
        if (seat is not (null or "auto" or "cap" or "ring" or "face")) throw new ArgumentException("garment hold --seat auto|cap|ring|face");
        if (under is < 0) throw new ArgumentException("garment hold --under <m>: 0 or more");
        recipe.Hold = new HoldRule { Bone = bone, Fit = fit, Rim = rim ?? recipe.Hold?.Rim, Seat = seat ?? recipe.Hold?.Seat ?? "auto", Under = under ?? recipe.Hold?.Under ?? 0 };
        recipe.Hang.Clear();
        recipe.Skirt = null;
        recipe.Drape = null;
        recipe.Lays.Clear();
        return $"hold: the whole item rigid on {bone}{(fit ? ", sat on the skin at the fit's gap" : ", as placed")}{(recipe.Hold.Rim is { } r ? $", its lowest point at {N(r)}" : "")}; no hang, no skirt";
    }

    // A tube (or a part of one) laid along a bone. The first lay makes the item tight: a small gap,
    // weights exactly the skin's.
    public static string SetLay(GarmentRecipe recipe, Rigged body, GarmentMesh g, string bone, int part, float? at, float roll, bool flip, List<Select>? where = null)
    {
        body.Need(bone);
        if (part >= g.PartCount) throw new ArgumentException($"lay --part {part}: the item has parts 0..{g.PartCount - 1}");
        var said = new StringBuilder();
        if (recipe.Lays.Count == 0)
        {
            var h = body.Mesh.H;
            recipe.Gap = MathF.Round(0.0025f * h, 4);
            recipe.Min = MathF.Round(0.001f * h, 4);
            recipe.SkinSmooth = 0;
            recipe.Hang.Clear();
            recipe.Skirt = null;
            recipe.Drape = null;
            said.Append($"tight: gap {N(recipe.Gap)}, min {N(recipe.Min)}, skin smooth 0 (weights exactly the skin's), no hang; ");
        }
        recipe.Hold = null;
        where ??= [];
        // The same band again, or another band on the same bone for the same part: replaced (a band's
        // selection is changed by laying it again with the new one).
        recipe.Lays.RemoveAll(l => l.Part == part && (GarmentRecipe.SelectText(l.Where) == GarmentRecipe.SelectText(where) || l.Bone == bone));
        var rule = new LayRule { Bone = bone, Part = part, At = at, Roll = roll, Flip = flip, Where = where };
        recipe.Lays.Add(rule);

        var placed = GarmentPlace.Run(g, recipe, body);
        var frame = placed.Lays.First(l => l.Rule == rule);
        rule.At = MathF.Round(frame.At, 3);
        said.Append($"lay {(where.Count > 0 ? $"the band {GarmentRecipe.SelectText(where)}" : part < 0 ? "the item" : $"part {part}")} along {bone} at {N(frame.At)} (turned {frame.Turned:0.#} degrees onto it{(roll != 0 ? $", rolled {N(roll)}" : "")})");
        return said.ToString();
    }

    // ---- mirror ----

    public static string Side(string name) =>
        name.StartsWith("Left", StringComparison.Ordinal) ? "Right" + name[4..]
        : name.StartsWith("Right", StringComparison.Ordinal) ? "Left" + name[5..]
        : name.Contains(":Left", StringComparison.Ordinal) ? name.Replace(":Left", ":Right", StringComparison.Ordinal)
        : name.Contains(":Right", StringComparison.Ordinal) ? name.Replace(":Right", ":Left", StringComparison.Ordinal)
        : name;

    private static Vector3 X(Vector3 v) => new(-v.X, v.Y, v.Z);

    // A rotation mirrored across x = 0 (turns about x kept, about y and z reversed).
    private static Vector3 Turn(Vector3 degrees) => new(degrees.X, -degrees.Y, -degrees.Z);

    private static List<Select> Selects(List<Select> where, float cx) => where.Select(s =>
    {
        var m = new Select { Kind = s.Kind, Name = s.Name, N = (float[])s.N.Clone() };
        switch (s.Kind)
        {
            case "sphere": m.N[0] = 2 * cx - s.N[0]; break;
            case "box": (m.N[0], m.N[3]) = (2 * cx - s.N[3], 2 * cx - s.N[0]); break;
            case "plane": m.N[0] = 2 * cx - s.N[0]; m.N[3] = -s.N[3]; break;
            case "side": m.Name = s.Name == "left" ? "right" : s.Name == "right" ? "left" : s.Name; break;
            case "above" or "below": m.Name = Side(s.Name); break;
        }
        return m;
    }).ToList();

    // The other side's recipe: bones left for right, places across the body's middle line.
    public static GarmentRecipe Mirror(GarmentRecipe r, float cx)
    {
        (string, float)[] Weights((string Bone, float W)[] set) => set.Select(w => (Side(w.Bone), w.W)).ToArray();
        var m = new GarmentRecipe
        {
            Body = r.Body, Offset = new Vector3(2 * cx - r.Offset.X, r.Offset.Y, r.Offset.Z), Scale = r.Scale, Turn = Turn(r.Turn),
            Hold = r.Hold == null ? null : new HoldRule { Bone = Side(r.Hold.Bone), Fit = r.Hold.Fit, Rim = r.Hold.Rim, Seat = r.Hold.Seat, Under = r.Hold.Under },
            Touch = r.Touch.Select(Side).ToList(),
            Openings = r.Openings.Select(o => new OpenRule { Bones = o.Bones.Select(Side).ToList(), Margin = o.Margin, Edge = o.Edge, Smooth = o.Smooth, Swing = o.Swing }).ToList(),
            Lays = r.Lays.Select(l => new LayRule { Bone = Side(l.Bone), Part = l.Part, At = l.At, Roll = -l.Roll, Flip = l.Flip, Where = Selects(l.Where, 0) }).ToList(),
            Gap = r.Gap, Min = r.Min, Reach = r.Reach, Blend = r.Blend, Follow = r.Follow, Lean = r.Lean, Smooth = r.Smooth, Iterations = r.Iterations, Coarse = r.Coarse,
            Ignore = r.Ignore.Select(Side).ToList(),
            Hang = r.Hang.Select(h => Selects(h, cx)).ToList(),
            Rigid = new SortedDictionary<int, bool>(r.Rigid),
            PartShapes = new SortedDictionary<int, PartShape>(r.PartShapes.ToDictionary(kv => kv.Key, kv => new PartShape { Move = X(kv.Value.Move), Turn = Turn(kv.Value.Turn), Scale = kv.Value.Scale })),
            PartOn = new SortedDictionary<int, int>(r.PartOn),
            PartGap = new SortedDictionary<int, float>(r.PartGap),
            Ropes = new SortedSet<int>(r.Ropes),
            PartRide = new SortedDictionary<int, int>(r.PartRide),
            Limits = r.Limits.Select(l => new RegionLimit { Name = l.Name, Through = l.Through, Bones = l.Bones.Select(Side).ToList(), Why = l.Why }).ToList(),
            RigidFromTop = new SortedSet<int>(r.RigidFromTop),
            RigidWeights = new SortedDictionary<int, (string Bone, float W)[]>(r.RigidWeights.ToDictionary(kv => kv.Key, kv => Weights(kv.Value))),
            SkinSmooth = r.SkinSmooth, RigidBones = r.RigidBones,
            Skirt = r.Skirt == null ? null : new SkirtRule
            {
                Below = r.Skirt.Below, Blend = r.Skirt.Blend, Share = r.Skirt.Share, Full = r.Skirt.Full, Middle = r.Skirt.Middle, Root = Side(r.Skirt.Root),
                Legs = [Side(r.Skirt.Legs[1]), Side(r.Skirt.Legs[0])],
            },
            Drape = r.Drape == null ? null : new DrapeRule { Arms = r.Drape.Arms.Select(Side).ToList(), On = r.Drape.On, Reach = r.Drape.Reach },
            Edits = r.Edits.Select(e => new WeightEdit { Op = e.Op, Bone = Side(e.Bone), Weight = e.Weight, Mode = e.Mode, Iterations = e.Iterations, Where = Selects(e.Where, cx) }).ToList(),
            Painted = new SortedDictionary<int, (string Bone, float W)[]>(r.Painted.ToDictionary(kv => kv.Key, kv => Weights(kv.Value))),
            Moved = new SortedDictionary<int, Vector3>(r.Moved.ToDictionary(kv => kv.Key, kv => new Vector3(2 * cx - kv.Value.X, kv.Value.Y, kv.Value.Z))),
            // An item taken as it stands is mirrored as it stands: its source (in place on the body)
            // across the body's middle, not placed (Program.Garment.cs: GarmentMirror).
            Adopted = r.Adopted,
            AdoptedWas = r.AdoptedWas.Select(w => "the other side's: " + w).ToList(),
        };
        if (r.Adopted) m.Offset = Vector3.Zero;
        return m;
    }

    // A static .mesh's text mirrored across x = cx (0: the garment as modelled; the body's middle:
    // an item's surface in place): every x mirrored and every face's corners in the other order, so
    // its faces still look out. Vertex and face order kept.
    public static string MirrorMesh(string text, string path, float cx = 0)
    {
        var file = RigFile.Parse(text, path);
        var positions = file.Vertices.Select(v => new Vector3(cx == 0 ? -v.X : 2 * cx - v.X, v.Y, v.Z)).ToArray();
        return TurnFaces(file.Write("", file.Vertices.Select(_ => Array.Empty<(string, float)>()).ToArray(), positions));
    }

    // A final item mirrored as it stands (`garment mirror` from an item with no recipe): its places
    // across x = cx, its weights' bones the other side's, its faces turned; parent and the rest kept.
    public static string MirrorItem(RigFile file, float cx)
    {
        var positions = file.Vertices.Select(v => new Vector3(cx == 0 ? -v.X : 2 * cx - v.X, v.Y, v.Z)).ToArray();
        var weights = file.Weights().Select(w => w.Select(x => (Side(x.Bone), x.W)).ToArray()).ToArray();
        return TurnFaces(file.Write("", weights, positions, weights.Select(_ => true).ToArray()));
    }

    // Every face's corners in the other order (its faces then look the other way: after a mirror, out again).
    public static string TurnFaces(string written)
    {
        var lines = written.Split('\n');
        var inFaces = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (!line.StartsWith(' ') && !line.StartsWith('\t')) inFaces = trimmed.StartsWith("faces", StringComparison.Ordinal);
            if (!inFaces || !trimmed.StartsWith("f ", StringComparison.Ordinal)) continue;
            var indent = line[..(line.Length - trimmed.Length)];
            var words = trimmed.TrimEnd('\r').Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
            var corners = words.TakeWhile(w => int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)).ToList();
            var rest = words.Skip(corners.Count);
            corners.Reverse();
            lines[i] = indent + "f " + string.Join(' ', corners.Concat(rest)) + (line.EndsWith('\r') ? "\r" : "");
        }
        return string.Join('\n', lines);
    }
}
