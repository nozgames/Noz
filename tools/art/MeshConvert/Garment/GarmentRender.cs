//
//  The pictures a worn item is looked at by (`MeshConvert garment shot|sheet|sheets`), drawn with
//  the rig pictures' renderer (AutoRig/RigRender.cs) on the body with the item on it, each from a
//  fixed place so two runs compare:
//
//    worn     what the kit draws: the body's faces that show (skin green), the item (cloth brown;
//             a face seen from behind is drawn dark, so the inside of a one-layer shell reads as
//             the inside). Item vertices under the skin are red.
//    gap      the whole body in grey and the item by its distance from the skin: red under it,
//             orange nearer than `min`, green at the gap, blue standing off.
//    weights  body and item by their bones' colours.
//
//  Close-ups are placed from the body's joints: shoulder, armhole, neck, waist, hem (front, back,
//  from below), and one on each rigid part.
//

using System.Numerics;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Garment;

public static class GarmentRender
{
    public static readonly string[] Sides = ["front", "left", "back", "right"];
    public static readonly string[] CloseUps =
    [
        "shoulder_l", "shoulder_r", "shoulder_l_back", "shoulder_r_back", "armhole_l", "armhole_r", "neck", "neck_back",
        "waist", "waist_back", "waist_l", "waist_r", "hem", "hem_back", "hem_under", "hem_under_back",
    ];

    private static Vector3 N(float x, float y, float z) => Vector3.Normalize(new Vector3(x, y, z));

    // The sides an item is looked at from by its own views (`item`, `item_left`, ... `item2_under`).
    public static readonly string[] ItemSides = ["front", "left", "back", "right", "threequarter", "threequarter_back", "top", "under"];

    // An item small against the body (a helmet, a wrap): its sheets look at it, not at the trunk.
    public static bool Small(Composed worn) =>
        worn.Items.Count == 1 && (worn.Items[0].Mesh.Max - worn.Items[0].Mesh.Min).Length() < 0.4f * worn.Body.Mesh.H;

    public static View NamedView(Composed worn, string name, Vector3[]? heads = null, Vector3[]? kitPositions = null)
    {
        var rig = worn.Kit;
        heads ??= rig.Head;
        var h = worn.Body.Mesh.H;
        Vector3 Head(string bone) => rig.Find(bone) is var b and >= 0 ? heads[b] : throw new ArgumentException($"view {name}: this body lacks the bone {bone} it is placed from");
        View Close(Vector3 centre, float radius, Vector3 back) => new() { Name = name, Centre = centre, Radius = radius, Back = back };
        if (name.StartsWith("item", StringComparison.Ordinal))
        {
            // An item from a side, framed on it where it is (posed or at rest): item[<k>][_<side>].
            var rest = name[4..];
            var digits = new string(rest.TakeWhile(char.IsDigit).ToArray());
            var k = digits.Length > 0 ? int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) : 0;
            var side = rest[digits.Length..].TrimStart('_');
            if (side.Length == 0) side = "threequarter";
            if (k >= worn.Items.Count) throw new ArgumentException($"view {name}: the kit wears items 0..{worn.Items.Count - 1}");
            var at = kitPositions ?? rig.Mesh.P;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            for (var i = 0; i < worn.Items[k].File.Vertices.Count; i++)
            {
                var q = at[rig.Mesh.Weld[worn.ItemStart[k] + i]];
                lo = Vector3.Min(lo, q);
                hi = Vector3.Max(hi, q);
            }
            var middle = (lo + hi) * 0.5f;
            var radius = MathF.Max(0.06f * h, 0.75f * (hi - lo).Length());
            var back = side switch
            {
                "front" => Vector3.UnitZ, "back" => -Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX,
                "threequarter" => N(0.6f, 0.25f, 0.75f), "threequarter_back" => N(-0.6f, 0.25f, -0.75f),
                "top" => N(0.05f, 1f, 0.25f), "under" => N(0.05f, -1f, 0.35f),
                _ => throw new ArgumentException($"view {name}: item[<k>]_{string.Join("|", ItemSides)}"),
            };
            return Close(middle, radius, back);
        }
        if (name.StartsWith("open", StringComparison.Ordinal) || name.StartsWith("at_", StringComparison.Ordinal))
            return Opening(worn, name, kitPositions ?? rig.Mesh.P);
        var behind = name.EndsWith("_back", StringComparison.Ordinal);
        var stem = behind ? name[..^5] : name;
        var z = behind ? -1f : 1f;
        if (stem.StartsWith("part", StringComparison.Ordinal) && int.TryParse(stem[4..], out var part))
        {
            // A rigid part, from the side the cloth it sits on faces.
            var subject = WearSubject.Make(worn, 0);
            var own = Enumerable.Range(0, subject.Rig.Mesh.P.Length).Where(v => subject.Garment.Part[v] == part).ToList();
            if (own.Count == 0) throw new ArgumentException($"view {name}: the item has parts 0..{subject.Garment.PartCount - 1}");
            var middle = Vector3.Zero;
            foreach (var v in own) middle += subject.Rig.Mesh.P[v] / own.Count;
            var radius = MathF.Max(0.035f * h, 2.2f * own.Max(v => (subject.Rig.Mesh.P[v] - middle).Length()));
            var skin = new TriSurface(worn.Body.Mesh.P, worn.Body.Mesh.Tris);
            var hit = skin.Closest(middle);
            var way = skin.Outward(middle, hit);
            return Close(middle, radius, Vector3.Normalize(way + new Vector3(0, 0.25f, 0)));
        }
        if (stem.Length > 2 && stem[^2] == '_' && stem[^1] is 'l' or 'r')
        {
            var side = stem[^1] == 'l' ? "Left" : "Right";
            var sign = stem[^1] == 'l' ? 1f : -1f;
            switch (stem[..^2])
            {
                case "shoulder": return Close(Head(side + "Arm"), 0.14f * h, N(0.5f * sign, 0.35f, 0.8f * z));
                case "armhole": return Close(Head(side + "Arm") - Vector3.UnitY * 0.04f * h, 0.13f * h, N(sign, 0.1f, 0.2f * z));
                case "waist": return Close(Head("Spine"), 0.17f * h, behind ? N(0.7f * sign, 0.1f, -0.7f) : N(sign, 0.05f, 0.1f));
            }
        }
        var hips = rig.Find("LeftUpLeg") >= 0 && rig.Find("RightUpLeg") >= 0 ? (Head("LeftUpLeg") + Head("RightUpLeg")) * 0.5f : Head("Hips");
        switch (stem)
        {
            case "neck": return Close(Head("Neck"), 0.15f * h, N(0, 0.55f, z));
            case "waist": return Close(Head("Spine"), 0.17f * h, N(0, 0.05f, z));
            case "waist_top": return Close(Head("Spine"), 0.17f * h, N(0, 1f, -0.3f));
            case "hem": return Close(hips - Vector3.UnitY * 0.1f * h, 0.19f * h, N(0, -0.12f, z));
            case "hem_under": return Close(hips - Vector3.UnitY * 0.1f * h, 0.17f * h, N(0, -1f, 0.45f * z));
        }
        return RigRender.NamedView(rig, name, heads);
    }

    public static readonly string[] OpenSides = ["", "_front", "_back", "_under"];

    // How many openings the worn items have (their recipes' records).
    public static int OpeningCount(Composed worn)
    {
        var count = 0;
        foreach (var item in worn.Items)
        {
            var recipePath = GarmentFiles.RecipePathFor(item.Path);
            if (GarmentRecipe.IsGarment(recipePath) && OpenMap.Parse(GarmentRecipe.Read(recipePath).WrittenOpened) is { IsEmpty: false } map)
                count += GarmentOpen.Groups(item.File.Vertices, item.File.Faces, map, worn.Body.Mesh.H).Count;
        }
        return count;
    }

    // An opening, from outside the item: open<n>[_front|_back|_under] (n from 1, the item's openings
    // left to right along x, framed on the vertices of its cut), or at_<Bone>[_...] (framed on that
    // bone's skin and its children's where it comes within 4% of the body's height of the item: the
    // same place on an item opened or not, so a try's rows compare).
    private static View Opening(Composed worn, string name, Vector3[] at)
    {
        var rig = worn.Kit;
        var h = worn.Body.Mesh.H;
        var suffix = OpenSides.Skip(1).FirstOrDefault(x => name.EndsWith(x, StringComparison.Ordinal)) ?? "";
        var stem = name[..^suffix.Length];
        var region = new List<Vector3>();
        var itemPoints = new List<Vector3>();
        for (var k = 0; k < worn.Items.Count; k++)
            for (var i = 0; i < worn.Items[k].File.Vertices.Count; i++) itemPoints.Add(at[rig.Mesh.Weld[worn.ItemStart[k] + i]]);
        if (itemPoints.Count == 0) throw new ArgumentException($"view {name}: no item");
        if (stem.StartsWith("at_", StringComparison.Ordinal))
        {
            var root = worn.Body.Find(stem[3..]);
            if (root < 0) throw new ArgumentException($"view {name}: no bone {stem[3..]}");
            bool Under(int b) { for (; b >= 0; b = worn.Body.Bones[b].ParentIndex) if (b == root) return true; return false; }
            var near = 0.04f * h;
            for (var v = 0; v < worn.Body.File.Vertices.Count; v++)
            {
                var w = rig.Mesh.Weld[v];
                if (rig.Dominant(w) is var b && b >= 0 && Under(b) && itemPoints.Any(p => (p - at[w]).LengthSquared() < near * near)) region.Add(at[w]);
            }
            if (region.Count == 0) throw new ArgumentException($"view {name}: {stem[3..]}'s skin comes nowhere near the item");
        }
        else
        {
            if (!int.TryParse(stem.Length > 4 ? stem[4..] : "1", System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n))
                throw new ArgumentException($"view {name}: open<n>[_front|_back|_under] or at_<Bone>[...]");
            // The kit's openings in turn: each item's, left to right.
            var seen = 0;
            for (var k = 0; k < worn.Items.Count && region.Count == 0; k++)
            {
                var recipePath = GarmentFiles.RecipePathFor(worn.Items[k].Path);
                if (!GarmentRecipe.IsGarment(recipePath)) continue;
                var map = OpenMap.Parse(GarmentRecipe.Read(recipePath).WrittenOpened);
                if (map.IsEmpty) continue;
                var groups = GarmentOpen.Groups(worn.Items[k].File.Vertices, worn.Items[k].File.Faces, map, h);
                if (n - seen >= 1 && n - seen <= groups.Count) region.AddRange(groups[n - seen - 1].Select(i => at[rig.Mesh.Weld[worn.ItemStart[k] + i]]));
                seen += groups.Count;
            }
            if (region.Count == 0) throw new ArgumentException(seen == 0 ? $"view {name}: no opened item (garment open)" : $"view {name}: the openings are 1..{seen}");
        }
        var centre = region.Aggregate(Vector3.Zero, (a, p) => a + p) / region.Count;
        var middle = itemPoints.Aggregate(Vector3.Zero, (a, p) => a + p) / itemPoints.Count;
        var spread = region.Max(p => (p - centre).Length());
        var outward = centre - middle;
        outward.Y = 0;
        outward = outward.LengthSquared() > 1e-10f ? Vector3.Normalize(outward) : Vector3.UnitZ;
        var across = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, outward));
        var back = suffix switch
        {
            "_front" => outward + 0.9f * across * MathF.Sign(Vector3.Dot(across, Vector3.UnitZ) == 0 ? 1 : Vector3.Dot(across, Vector3.UnitZ)),
            "_back" => outward - 0.9f * across * MathF.Sign(Vector3.Dot(across, Vector3.UnitZ) == 0 ? 1 : Vector3.Dot(across, Vector3.UnitZ)),
            "_under" => outward + new Vector3(0, -1.1f, 0),
            _ => outward + new Vector3(0, 0.15f, 0),
        };
        return new View { Name = name, Centre = centre, Radius = MathF.Max(0.06f * h, 1.8f * spread), Back = Vector3.Normalize(back) };
    }

    // A colour per welded vertex of the kit for a mode, with the body and the item at the given
    // pose (`kitPosed`: the kit's vertices; null: rest).
    public static Vector3[]? Colours(Composed worn, string mode, Posed? kitPosed, GarmentRecipe? recipe)
    {
        if (mode == "weights") return null;
        if (mode == "palette") return PaletteColours(worn.Kit);
        var kit = worn.Kit;
        var colour = (Vector3[])kit.Tint!.Clone();
        var body = kitPosed == null ? worn.Body.Mesh.P : PoseTest.Skin(worn.Body, kitPosed.Move, false).P;
        var at = kitPosed?.P ?? kit.Mesh.P;
        var skin = new TriSurface(body, worn.Body.Mesh.Tris);
        if (mode == "gap")
            for (var v = 0; v < worn.Body.File.Vertices.Count; v++) colour[kit.Mesh.Weld[v]] = new Vector3(0.62f, 0.62f, 0.62f);
        float gap = recipe?.Gap ?? 0.005f * worn.Body.Mesh.H, min = recipe?.Min ?? 0.5f * gap;
        for (var k = 0; k < worn.Items.Count; k++)
            for (var i = 0; i < worn.Items[k].File.Vertices.Count; i++)
            {
                var v = kit.Mesh.Weld[worn.ItemStart[k] + i];
                var d = skin.Signed(at[v], out _);
                if (d < -1e-5f) colour[v] = new Vector3(1f, 0.08f, 0.08f);
                else if (mode == "gap")
                    colour[v] = d < min ? new Vector3(1f, 0.6f, 0.1f)
                        : d < 2 * gap ? Vector3.Lerp(new Vector3(0.95f, 0.9f, 0.2f), new Vector3(0.2f, 0.8f, 0.3f), Math.Clamp((d - min) / MathF.Max(1e-5f, gap - min), 0, 1))
                        : Vector3.Lerp(new Vector3(0.2f, 0.8f, 0.3f), new Vector3(0.2f, 0.4f, 1f), Math.Clamp((d - 2 * gap) / (4 * gap), 0, 1));
            }
        return colour;
    }

    // Each vertex in the colour of its faces' gradients (the project's palette's, at the middle of each
    // gradient, where the converter puts a face's UV): the item and the body as the game colours them.
    public static Vector3[] PaletteColours(Rigged kit)
    {
        var path = Project.Current.Palette;
        if (!File.Exists(path)) throw new ArgumentException($"--mode palette: no {path}");
        var palette = Palette.Load(path);
        var sum = new Vector3[kit.Mesh.P.Length];
        var count = new int[kit.Mesh.P.Length];
        var cache = new Dictionary<string, Vector3>();
        for (var f = 0; f < kit.File.Faces.Count; f++)
        {
            var g = f < kit.File.FaceGradients.Count ? kit.File.FaceGradients[f] : "";
            if (!cache.TryGetValue(g, out var c))
            {
                var (r, gg, b) = palette.Contains(g) ? Colour.LabToSrgbFit(palette.ColourAt(g, 0.5)) : (0.6, 0.6, 0.6);
                cache[g] = c = new Vector3((float)r, (float)gg, (float)b);
            }
            foreach (var v in kit.File.Faces[f])
            {
                sum[kit.Mesh.Weld[v]] += c;
                count[kit.Mesh.Weld[v]]++;
            }
        }
        for (var v = 0; v < sum.Length; v++) sum[v] = count[v] > 0 ? sum[v] / count[v] : new Vector3(0.6f);
        return sum;
    }

    public static Canvas Shot(Composed worn, string view, string mode, Posed? posed, GarmentRecipe? recipe, int width, int height, bool wire, string caption)
    {
        var o = new ShotOptions
        {
            Width = width, Height = height, Positions = posed?.P, Heads = posed?.Heads, Tails = posed?.Tails, Bones = false, Wire = wire, Caption = caption,
            Mode = mode == "weights" ? "weights" : "plain", Colour = Colours(worn, mode, posed, recipe),
        };
        return RigRender.Shot(worn.Kit, NamedView(worn, view, posed?.Heads, posed?.P), o);
    }

    // `worn` drawn as the kit draws it; `whole`: the same items on the whole body (the gap pictures).
    // A small item (a helmet, a wrap) is framed on itself, not on the trunk.
    public static Canvas Sheet(Composed worn, Composed whole, string kind, GarmentRecipe? recipe, List<PoseDef> poses, IReadOnlyList<WearNumbers>? clipRows = null)
    {
        var name = Path.GetFileNameWithoutExtension(worn.Kit.Path);
        var tiles = new List<Canvas>();
        var small = Small(worn);
        int tall = small ? 560 : 760;
        string V(string view) => small ? "item_" + view : view;
        void Try(Func<Canvas> tile)
        {
            try { tiles.Add(tile()); }
            catch (ArgumentException) { }
        }
        switch (kind)
        {
            case "rest":
                foreach (var view in Sides) tiles.Add(Shot(worn, V(view), "worn", null, recipe, 560, tall, true, view));
                foreach (var view in Sides) tiles.Add(Shot(whole, V(view), "gap", null, recipe, 560, tall, true, view + ": distance from the skin"));
                return RigRender.Sheet($"{name}: at rest. Above as the kit draws it; below on the whole body, red under the skin, orange nearer than min, green at the gap, blue standing off", tiles, 4);
            case "closeups":
                foreach (var view in small ? ItemSides.Select(s => "item_" + s) : CloseUps) Try(() => Shot(worn, view, "worn", null, recipe, 520, 520, true, view));
                // Each opening from outside and from under it.
                for (var n = 1; n <= OpeningCount(worn); n++)
                    foreach (var side in new[] { "", "_under" })
                    {
                        var view = $"open{n}{side}";
                        Try(() => Shot(worn, view, "worn", null, recipe, 520, 520, true, view));
                    }
                var subject = WearSubject.Make(worn, 0);
                for (var part = 0; part < subject.Garment.PartCount && tiles.Count < 20 && !small; part++)
                    if (subject.Rigid[part] && subject.Garment.PartFaces[part] >= 20)
                    {
                        var view = "part" + part;
                        Try(() => Shot(worn, view, "worn", null, recipe, 520, 520, true, view + " (rigid)"));
                    }
                return RigRender.Sheet($"{name}: close-ups placed from the joints (red: under the skin; dark: a face seen from behind)", tiles, 4);
            case "weights":
                foreach (var view in Sides) tiles.Add(Shot(worn, V(view), "weights", null, recipe, 560, tall, true, view));
                foreach (var view in small ? new[] { "item_top", "item_under", "item_threequarter", "item_threequarter_back" } : ["armhole_l", "armhole_r", "hem", "hem_back"]) Try(() => Shot(worn, view, "weights", null, recipe, 560, 560, true, view));
                return RigRender.Sheet($"{name}: weights (each vertex its bones' colours mixed by weight; skin and cloth should match where the cloth hugs)", tiles, 4);
            case "poses":
                // Three poses a row, each from the front, three-quarter and behind (a body's own
                // pose file adds the game's poses: one row of them all is too wide to read).
                foreach (var pose in poses)
                {
                    var posed = PoseTest.Apply(worn.Kit, pose);
                    foreach (var view in new[] { "front", "threequarter", "threequarter_back" })
                        tiles.Add(Shot(worn, V(view), "worn", posed, recipe, 400, small ? 400 : 540, false, view == "front" ? pose.Name : $"{pose.Name} {(view == "threequarter" ? "3/4" : "back")}"));
                }
                return RigRender.Sheet($"{name}: the pose test, each pose from the front, three-quarter and behind (red: under the skin)", tiles, 9);
            case "worst":
                // Each clip's worst frame, from the front and from behind.
                foreach (var row in clipRows ?? [])
                    foreach (var back in new[] { false, true })
                    {
                        var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worn.Body.Path))!, Path.GetFileNameWithoutExtension(worn.Body.Path), row.Name + ".anim");
                        if (!File.Exists(path)) continue;
                        var play = ClipPlayback.Load(worn.Kit, path);
                        var posed = play.Skin(Math.Clamp(row.WorstFrame, 0, play.Frames - 1));
                        var root = worn.Kit.Bones.FindIndex(b => b.ParentIndex < 0);
                        var h = worn.Body.Mesh.H;
                        var view = new View { Name = "clip", Back = back ? N(-0.5f, 0.15f, -0.85f) : N(0.5f, 0.15f, 0.85f), Centre = new Vector3(posed.Heads[root].X, worn.Body.Mesh.Min.Y + 0.5f * h, posed.Heads[root].Z), Radius = 0.62f * h };
                        var caption = $"{row.Name} f{row.WorstFrame}: under {row.Under}, seen {row.Seen + row.SeenCrossings}";
                        tiles.Add(RigRender.Shot(worn.Kit, view, new ShotOptions { Width = 360, Height = 440, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Bones = false, Caption = caption, Colour = Colours(worn, "worn", posed, recipe) }));
                    }
                return RigRender.Sheet($"{name}: each clip's worst frame, from the front and from behind (red: under the skin)", tiles, 6);
            case "cover":
                // The body alone: what the kit leaves out of it.
                var shown = new bool[whole.Body.Mesh.P.Length];
                for (var f = 0; f < worn.Hidden.Length; f++)
                    if (!worn.Hidden[f])
                        foreach (var v in worn.Body.File.Faces[f]) shown[worn.Body.Mesh.Weld[v]] = true;
                var paint = shown.Select(on => on ? new Vector3(0.52f, 0.68f, 0.42f) : new Vector3(0.25f, 0.4f, 0.95f)).ToArray();
                foreach (var view in Sides.Concat(["threequarter", "threequarter_back", "neck", "hem_under"]))
                    Try(() => RigRender.Shot(whole.Body, NamedView(whole, view), new ShotOptions { Width = 560, Height = 760, Bones = false, Wire = true, Caption = view, Colour = paint }));
                return RigRender.Sheet($"{name}: the body alone. Blue: the {worn.HiddenCount} of {worn.Hidden.Length} faces the kit leaves out (a vertex all of whose faces are left out)", tiles, 4);
            default:
                throw new ArgumentException($"--kind {kind}: rest | closeups | weights | poses | clips | worst | cover");
        }
    }

    // Every clip as a strip of `count` frames, one under the other.
    public static Canvas Clips(Composed worn, IReadOnlyList<string> clips, int count, string view)
    {
        var strips = clips.Select(path => ClipCheck.Strip(ClipPlayback.Load(worn.Kit, path), null, count, view, Path.GetFileNameWithoutExtension(path), false, 0, -1, 230, 290)).ToList();
        var sheet = new Canvas(strips.Max(s => s.W), strips.Sum(s => s.H), new Rgba32(18, 18, 22));
        var y = 0;
        foreach (var strip in strips)
        {
            sheet.Blit(strip, 0, y);
            y += strip.H;
        }
        return sheet;
    }
}
