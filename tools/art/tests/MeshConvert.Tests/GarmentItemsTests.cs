//
//  The other kinds of worn item (Garment/GarmentHold.cs, GarmentPlace.cs, GarmentEdits.cs,
//  GarmentPairs.cs) on the generated biped: a cap held by the head, sat on the skin with its rim
//  where asked; a tube modelled tilted and off the body, laid along the forearm; its mirror on
//  the other arm; a part moved and flattened by the recipe; the hang between the model's flare
//  and the legs; several items in one kit, item against item; the fault list in `rig doctor`'s
//  form; limits by region; the attribution of skin through cloth to the skin's own bones.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using Xunit;

namespace MeshConvert.Tests;

public abstract class GarmentItemsCases(TunicFixture made)
{
    protected readonly TunicFixture tunic = made;

    protected string Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // An open shell: rings from the top down to `down` degrees from it, `around` corners each.
    protected static (List<Vector3> V, List<int[]> F) Cap(float radius, float down, int rings = 10, int around = 24)
    {
        var v = new List<Vector3> { new(0, radius, 0) };
        for (var r = 1; r <= rings; r++)
        {
            var theta = down * MathF.PI / 180 * r / rings;
            for (var j = 0; j < around; j++)
            {
                var phi = 2 * MathF.PI * j / around;
                v.Add(new Vector3(radius * MathF.Sin(theta) * MathF.Cos(phi), radius * MathF.Cos(theta), radius * MathF.Sin(theta) * MathF.Sin(phi)));
            }
        }
        var f = new List<int[]>();
        for (var j = 0; j < around; j++) f.Add([0, 1 + (j + 1) % around, 1 + j]);
        for (var r = 1; r < rings; r++)
            for (var j = 0; j < around; j++)
            {
                int a = 1 + (r - 1) * around + j, b = 1 + (r - 1) * around + (j + 1) % around;
                f.Add([a, b, b + around, a + around]);
            }
        var low = v.Min(p => p.Y);
        return (v.Select(p => p - new Vector3(0, low, 0)).ToList(), f);
    }

    // An open tube along +y, its base centred on the origin.
    protected static (List<Vector3> V, List<int[]> F) Tube(float radius, float length, int rings = 9, int around = 20)
    {
        var v = new List<Vector3>();
        for (var r = 0; r < rings; r++)
            for (var j = 0; j < around; j++)
            {
                var phi = 2 * MathF.PI * j / around;
                v.Add(new Vector3(radius * MathF.Cos(phi), length * r / (rings - 1), radius * MathF.Sin(phi)));
            }
        var f = new List<int[]>();
        for (var r = 0; r + 1 < rings; r++)
            for (var j = 0; j < around; j++)
            {
                int a = r * around + j, b = r * around + (j + 1) % around;
                f.Add([a, a + around, b + around, b]);
            }
        return (v, f);
    }

    protected static float Radius(Rigged body, string bone, float at)
    {
        var b = body.Need(bone);
        var point = body.Head[b] + (body.Tail[b] - body.Head[b]) * at;
        var axis = Vector3.Normalize(body.Tail[b] - body.Head[b]);
        var near = Enumerable.Range(0, body.Mesh.P.Length).Where(v => body.Dominant(v) == b && MathF.Abs(Vector3.Dot(body.Mesh.P[v] - point, axis)) < 0.02f).ToList();
        return near.Average(v => (body.Mesh.P[v] - point - axis * Vector3.Dot(body.Mesh.P[v] - point, axis)).Length());
    }

    protected static string WritePoses(string folder)
    {
        var path = Path.Combine(folder, "few.poses.kdl");
        File.WriteAllText(path, "pose rest\npose bend {\n    turn LeftForeArm 1 0 0 60\n}\n");
        return path;
    }
}

public class GarmentItemsTests(TunicFixture made) : GarmentItemsCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void ACapHeldByTheHeadSitsOnTheSkinWithItsRimWhereAskedAndKeepsItsShape()
    {
        var body = Rigged.Load(tunic.Body);
        var head = body.Need("Head");
        var headSkin = Enumerable.Range(0, body.Mesh.P.Length).Where(v => body.Dominant(v) == head).Select(v => body.Mesh.P[v]).ToList();
        float top = headSkin.Max(p => p.Y), bottom = headSkin.Min(p => p.Y);
        var width = headSkin.Max(p => p.X) - headSkin.Min(p => p.X);
        var (v, f) = Cap(0.4f * width, 100);
        var folder = Folder("cap");
        var source = Path.Combine(folder, "cap_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, f));
        var item = Path.Combine(folder, "cap.mesh");
        var rim = bottom + 0.55f * (top - bottom);
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, item, "--hold", "Head", "--offset", $"0,{top + 0.05f},0", "--check", "0"]));
        Assert.Equal(0, Program.Main(["garment", "hold", item, "Head", "--rim", rim.ToString(System.Globalization.CultureInfo.InvariantCulture), "--json", Path.Combine(folder, "cap.json")]));
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal("Head", recipe.Hold!.Bone);
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "cap.json")))!;
        Assert.Equal("pass", (string)report["status"]!);
        var fitted = Rigged.Load(item);
        // Its lowest point at the rim asked, its nearest vertex the gap off the skin, nothing under it.
        Assert.InRange(fitted.Mesh.P.Min(p => p.Y), rim - 0.0015f, rim + 0.0015f);
        var skin = new TriSurface(body.Mesh.P, body.Mesh.Tris);
        var nearest = fitted.Mesh.P.Min(p => skin.Signed(p, out _));
        Assert.InRange(nearest, recipe.Gap - 0.0006f, recipe.Gap + 0.0015f);
        // One bone, every vertex; the shape the source's, scaled as one.
        Assert.All(fitted.W, w => Assert.Equal([(head, 1f)], w));
        var src = RigFile.Read(source).Vertices;
        var k = (fitted.File.Vertices[1] - fitted.File.Vertices[0]).Length() / (src[1] - src[0]).Length();
        for (var i = 0; i < src.Count; i += 17)
            Assert.InRange((fitted.File.Vertices[i] - fitted.File.Vertices[0]).Length(), k * (src[i] - src[0]).Length() - 3e-4f, k * (src[i] - src[0]).Length() + 3e-4f);
        // The check measures the held item's rigid shape against the scale it took, and sweeps the bone it is held by.
        var subject = WearSubject.Make(Worn.Read(item)!.Compose(), 0);
        Assert.Contains(GarmentCheck.TouchSweep(subject), p => p.Name == "sweep_Head_nod+" && p.Hard);
        var facts = GarmentCheck.RestFacts(subject);
        Assert.True(facts["rigidShapeChange"]!.GetValue<double>() < 0.0003);
        Assert.Contains("held by Head", (string)facts["hold"]!["text"]!);
        // A run from the recipe is the same to the byte.
        var text = File.ReadAllText(item);
        Assert.Equal(0, Program.Main(["garment", item, "--check", "0"]));
        Assert.Equal(text, File.ReadAllText(item));
    }

    [Fact]
    public void SkinTheItemMayPassByIsMeasuredNeverFailedAndSweptOverItsRange()
    {
        // A long wrap laid along the forearm reaching over the hand, the hand's skin passed by by design.
        var body = Rigged.Load(tunic.Body);
        var bone = body.Need("LeftForeArm");
        var length = (body.Tail[bone] - body.Head[bone]).Length();
        var (v, f) = Tube(1.5f * Radius(body, "LeftForeArm", 0.7f), 0.8f * length);
        var folder = Folder("wrap_hand");
        var source = Path.Combine(folder, "wrap_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, f));
        var item = Path.Combine(folder, "wrap.mesh");
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, item, "--lay", "LeftForeArm", "--touch", "LeftHand*", "--check", "0"]));
        Assert.Equal(0, Program.Main(["garment", "lay", item, "LeftForeArm", "--at", "0.95", "--check", "0"]));
        var subject = WearSubject.Make(Worn.Read(item)!.Compose(), 0);
        var rest = subject.AtRest();
        Assert.True(subject.HasTouch);
        // The hand's skin under the wrap is never counted as under it (a few points may be, where
        // the forearm's skin meets the hand's at the wrist and the push leaves both alone).
        Assert.True(rest.Touch + rest.TouchCrossings > rest.Under + rest.Crossings, $"touch {rest.Touch}+{rest.TouchCrossings}, under {rest.Under}+{rest.Crossings}");
        Assert.True(rest.Under + rest.Crossings <= 8);
        Assert.True(rest.TouchClear < 0);
        Assert.StartsWith("LeftHand", rest.TouchBone);
        var sweep = GarmentCheck.TouchSweep(subject);
        Assert.Contains(sweep, p => p.Name.StartsWith("sweep_LeftHand_a", StringComparison.Ordinal) && p.Hard);
        Assert.Contains("touch mm", GarmentCheck.Table(GarmentCheck.RestFacts(subject), [rest]));
    }

    [Fact]
    public void ATubeModelledTiltedAndOffTheBodyIsLaidAlongTheForearmAndItsMirrorOnTheOther()
    {
        var body = Rigged.Load(tunic.Body);
        var bone = body.Need("LeftForeArm");
        var length = (body.Tail[bone] - body.Head[bone]).Length();
        var (v, f) = Tube(1.7f * Radius(body, "LeftForeArm", 0.5f), 0.55f * length);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.9f);
        var folder = Folder("wrap");
        var source = Path.Combine(folder, "wrap_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v.Select(p => Vector3.Transform(p, turn)).ToList(), f));
        var item = Path.Combine(folder, "wrap_l.mesh");
        var middle = (body.Head[bone] + body.Tail[bone]) * 0.5f;
        // Placed beside the forearm, off it, its middle level with the forearm's.
        var beside = Vector3.Normalize(Vector3.Cross(body.Tail[bone] - body.Head[bone], Vector3.UnitZ));
        var offset = middle + beside * 0.15f - Vector3.Transform(new Vector3(0, 0.55f * length / 2, 0), turn);
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, item, "--lay", "LeftForeArm", "--offset", $"{offset.X},{offset.Y},{offset.Z}", "--json", Path.Combine(folder, "wrap.json")]));
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "wrap.json")))!;
        Assert.Equal("pass", (string)report["status"]!);
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal("LeftForeArm", Assert.Single(recipe.Lays).Bone);
        Assert.Equal(0, recipe.SkinSmooth);
        var fitted = Rigged.Load(item);
        var g = GarmentMesh.Build(fitted.File, fitted.Mesh);
        var (axis, centre) = GarmentPlace.TubeAxis(fitted.Mesh, fitted.Mesh.P, Enumerable.Range(0, fitted.Mesh.P.Length).ToList());
        var along = Vector3.Normalize(body.Tail[bone] - body.Head[bone]);
        Assert.True(MathF.Abs(Vector3.Dot(axis, along)) > MathF.Cos(8 * MathF.PI / 180), $"the tube's axis is {MathF.Acos(MathF.Abs(Vector3.Dot(axis, along))) * 180 / MathF.PI:0} degrees off the forearm");
        Assert.True((centre - middle).Length() < 0.35f * length);
        // Tight round the forearm, its weights the skin's own there.
        var skin = new TriSurface(body.Mesh.P, body.Mesh.Tris);
        var gaps = fitted.Mesh.P.Select(p => skin.Signed(p, out _)).ToList();
        Assert.True(gaps.Min() >= recipe.Min - 1e-4f);
        Assert.InRange(gaps.Average(), recipe.Gap * 0.6f, recipe.Gap * 2.5f);
        var chain = new[] { "LeftArm", "LeftForeArm", "LeftHand" }.Select(body.Need).ToHashSet();
        Assert.True(fitted.W.Count(w => chain.Contains(w[0].Bone)) > 0.95f * fitted.W.Length);
        // The ends against the joints it lies between.
        var lay = report["rest"]!["lays"]![0]!;
        Assert.Equal("LeftForeArm", (string)lay["bone"]!);
        Assert.Contains("LeftHand joint", (string)lay["text"]!);

        // The other side: the same source and recipe mirrored, fitted on its own side.
        var right = Path.Combine(folder, "wrap_r.mesh");
        Assert.Equal(0, Program.Main(["garment", "mirror", item, right]));
        var mirrored = GarmentRecipe.Read(GarmentFiles.RecipePathFor(right));
        Assert.Equal("RightForeArm", Assert.Single(mirrored.Lays).Bone);
        Assert.Equal(-recipe.Offset.X, mirrored.Offset.X, 5);
        var other = Rigged.Load(right);
        Assert.Equal(fitted.File.Vertices.Count, other.File.Vertices.Count);
        Assert.True(other.W.Count(w => body.Short[w[0].Bone].StartsWith("Right", StringComparison.Ordinal)) > 0.95f * other.W.Length);
        var apart = fitted.File.Vertices.Zip(other.File.Vertices).Average(pair => (pair.First - new Vector3(-pair.Second.X, pair.Second.Y, pair.Second.Z)).Length());
        Assert.True(apart < 0.004f, $"the mirror is {apart * 1000:0.0} mm from the left one mirrored, on average");
        // Its faces still look out (the order of each face's corners turned with the mirror).
        var normals = GarmentFit.Normals(other.Mesh, other.Mesh.P, false);
        var outward = Enumerable.Range(0, other.Mesh.P.Length).Count(i => Vector3.Dot(normals[i], other.Mesh.P[i] - skin.Closest(other.Mesh.P[i]).Point) > 0);
        Assert.True(outward > 0.9f * other.Mesh.P.Length);
    }

    [Fact]
    public void APartIsMovedTurnedAndFlattenedByTheRecipeTheSameEveryRun()
    {
        var item = tunic.Copy();
        var before = Rigged.Load(item);
        var g = GarmentMesh.Build(before.File, before.Mesh);
        var pouch = Enumerable.Range(0, before.Mesh.P.Length).Where(v => g.Part[v] == 1).ToList();
        float Depth(Rigged r) => pouch.Max(v => r.Mesh.P[v].X) - pouch.Min(v => r.Mesh.P[v].X);
        Vector3 Middle(Rigged r) => pouch.Aggregate(Vector3.Zero, (s, v) => s + r.Mesh.P[v]) / pouch.Count;
        Assert.Equal(0, Program.Main(["garment", "part", item, "1", "move", "0", "0.03", "0"]));
        Assert.Equal(0, Program.Main(["garment", "part", item, "1", "scale", "0.5", "1", "1"]));
        var after = Rigged.Load(item);
        Assert.True(Middle(after).Y > Middle(before).Y + 0.02f);
        Assert.InRange(Depth(after) / Depth(before), 0.4f, 0.75f);
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal(new Vector3(0.5f, 1, 1), recipe.PartShapes[1].Scale);
        // Still one rigid piece: unbent against the source as reshaped.
        var facts = GarmentCheck.RestFacts(WearSubject.Make(Worn.Read(item)!.Compose(), 0));
        Assert.True(facts["rigidShapeChange"]!.GetValue<double>() < 0.0003);
        var text = File.ReadAllText(item);
        Assert.Equal(0, Program.Main(["garment", item, "--check", "0"]));
        Assert.Equal(text, File.ReadAllText(item));
        Assert.Equal(0, Program.Main(["garment", "part", item, "1", "reset"]));
        Assert.False(GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).PartShapes.ContainsKey(1));
    }

    [Fact]
    public void TheHangFollowsTheLegsByAShare()
    {
        float HemWidth(string item, string follow)
        {
            Assert.Equal(0, Program.Main(["garment", "hang", item, "follow", follow, "--check", "0"]));
            var r = Rigged.Load(item);
            var low = r.Mesh.P.Where(p => p.Y < r.Mesh.Min.Y + 0.04f).ToList();
            return low.Max(p => p.X) - low.Min(p => p.X);
        }
        var item = tunic.Copy();
        var none = HemWidth(item, "0");
        var half = HemWidth(item, "0.5");
        var all = HemWidth(item, "1");
        Assert.True(none > half && half > all, $"hem widths {none:0.###} {half:0.###} {all:0.###}");
        Assert.Equal(1f, GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Follow);
    }

    [Fact]
    public void OwnSkinIsJudgedByItsRegionAndARecipeMayChangeTheLimit()
    {
        var limits = WearLimits.For(null);
        var shoulders = limits.RegionOf("LeftArm");
        Assert.True(shoulders >= 0);
        Assert.Equal(-1, limits.RegionOf("LeftForeArm"));
        Assert.Equal(0.002f * 1.2f, limits.Own(shoulders, 1.2f), 6);
        Assert.Equal(0.01f * 1.2f, limits.Own(-1, 1.2f), 6);
        var row = new WearNumbers { Name = "pose tell", OwnDepth = 0.005f, OwnLimit = limits.Own(shoulders, 1.2f), OwnRegion = "shoulders", OwnBone = "RightArm", OwnOff = 0.0001f };
        Assert.Equal("RightArm skin through in the shoulders (body)", limits.Judge(row, 1.2f, false));
        var recipe = new GarmentRecipe { Limits = [new RegionLimit { Name = "shoulders", Through = 0.005f }] };
        var looser = WearLimits.For(recipe);
        row.OwnLimit = looser.Own(looser.RegionOf("RightArm"), 1.2f);
        Assert.Equal("pass", looser.Judge(row, 1.2f, false));
        // A limb whose skin left its bone by as much as it goes through: the body's weights.
        var limb = new WearNumbers { Name = "pose hold", LimbDepth = 0.02f, LimbBone = "RightForeArm", LimbRoom = 0.05f, LimbSkinOff = 0.025f };
        Assert.Equal("body", limits.LimbWhose(limb, 1.2f));
        limb.LimbSkinOff = 0.002f;
        Assert.Equal("garment", limits.LimbWhose(limb, 1.2f));
    }

    [Fact]
    public void TheNewRecipeNodesReadBackAsWritten()
    {
        var recipe = GarmentRecipe.Read(tunic.First.RecipePath);
        recipe.Turn = new Vector3(0, 15, -5);
        recipe.Hold = new HoldRule { Bone = "Head", Rim = 1.05f };
        recipe.Touch = ["LeftEar*", "RightEar*"];
        recipe.Lays = [new LayRule { Bone = "LeftLeg", At = 0.9f }, new LayRule { Bone = "LeftFoot", At = 0.4f, Roll = 10, Where = GarmentRecipe.ParseSelects("plane 0.02 0.07 0 0.1 -1 0.3") }];
        recipe.Follow = 0.4f;
        recipe.PartShapes[1] = new PartShape { Move = new Vector3(0.01f, 0, 0), Scale = new Vector3(1, 1, 0.6f) };
        recipe.Limits = [new RegionLimit { Name = "shoulders", Through = 0.003f }];
        var text = recipe.Write();
        var again = GarmentRecipe.Parse(text, tunic.First.RecipePath);
        Assert.Equal(text, again.Write());
        Assert.Equal("plane", again.Lays[1].Where[0].Kind);
        Assert.Equal(1.05f, again.Hold!.Rim);
        // The mirror: bones left for right, places across the middle, the band's plane too.
        var mirrored = GarmentEdits.Mirror(again, 0);
        Assert.Equal(["RightEar*", "LeftEar*"], mirrored.Touch);
        Assert.Equal("RightFoot", mirrored.Lays[1].Bone);
        Assert.Equal(new Vector3(0, -15, 5), mirrored.Turn);
        Assert.Equal(new Vector3(-0.01f, 0, 0), mirrored.PartShapes[1].Move);
        Assert.Equal([-0.02f, 0.07f, 0f, -0.1f, -1f, 0.3f], mirrored.Lays[1].Where[0].N);
        Assert.Equal(-10f, mirrored.Lays[1].Roll);
    }
}

public class GarmentItemsKitTests(TunicFixture made) : GarmentItemsCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void AKitOfSeveralItemsIsCheckedItemAgainstItem()
    {
        var body = Rigged.Load(tunic.Body);
        var folder = Folder("kit6");
        var bone = body.Need("LeftForeArm");
        var (v, f) = Tube(1.6f * Radius(body, "LeftForeArm", 0.5f), 0.5f * (body.Tail[bone] - body.Head[bone]).Length());
        var source = Path.Combine(folder, "wrap_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, f));
        var wrap = Path.Combine(folder, "wrap_l.mesh");
        var middle = (body.Head[bone] + body.Tail[bone]) * 0.5f;
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, wrap, "--lay", "LeftForeArm", "--offset", $"{middle.X},{middle.Y},{middle.Z}", "--check", "0"]));
        // A second tube laid over the first: the two cross.
        var over = Path.Combine(folder, "wrap_over.mesh");
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, over, "--lay", "LeftForeArm", "--offset", $"{middle.X},{middle.Y},{middle.Z}", "--check", "0"]));
        Assert.Equal(0, Program.Main(["garment", "lay", over, "LeftForeArm", "--roll", "9", "--check", "0"]));
        var kit = Path.Combine(folder, "dressed.mesh");
        Assert.Equal(0, Program.Main(["garment", "kit", kit, tunic.Body, tunic.Item, wrap, over]));
        var worn = Worn.Read(kit)!.Compose();
        Assert.Equal(3, worn.Items.Count);
        var pairs = GarmentPairs.Run(worn, [], [], 1);
        Assert.Contains(pairs, p => p.Row == "rest" && p.A == 1 && p.B == 2);
        var json = Path.Combine(folder, "kit.json");
        Assert.Equal(2, Program.Main(["garment", "check", kit, "--clips", "none", "--poses", WritePoses(folder), "--json", json]));
        var report = JsonNode.Parse(File.ReadAllText(json))!;
        var itemPairs = report["itemPairs"]!;
        Assert.Contains(itemPairs["pairs"]!.AsArray(), p => (string)p!["a"]! == "wrap_l" && (string)p["b"]! == "wrap_over");
        var fault = itemPairs["faults"]!.AsArray().First(x => (string)x!["kind"]! == "items")!;
        // The fault list's form is `rig doctor`'s: rank, level, blame, kind, where, value, limit, at, text, fix, crop.
        foreach (var key in new[] { "rank", "level", "blame", "kind", "where", "value", "limit", "at", "text", "fix" }) Assert.NotNull(fault[key]);
        Assert.Equal("fail", (string)fault["level"]!);
        Assert.Equal(1, (int)fault["rank"]!);
    }

    // garment try --judge <kit>: each column also worn in the kit, the other items against it.
    [Fact]
    public void ATryJudgedInAKitGivesTheEdgesCrossingEachOtherItem()
    {
        var body = Rigged.Load(tunic.Body);
        var folder = Folder("judge");
        var bone = body.Need("LeftForeArm");
        var (v, f) = Tube(1.6f * Radius(body, "LeftForeArm", 0.5f), 0.5f * (body.Tail[bone] - body.Head[bone]).Length());
        var source = Path.Combine(folder, "wrap_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, f));
        var middle = (body.Head[bone] + body.Tail[bone]) * 0.5f;
        var wrap = Path.Combine(folder, "wrap_l.mesh");
        var over = Path.Combine(folder, "wrap_over.mesh");
        foreach (var item in new[] { wrap, over })
            Assert.Equal(0, Program.Main(["garment", source, tunic.Body, item, "--lay", "LeftForeArm", "--offset", $"{middle.X},{middle.Y},{middle.Z}", "--check", "0"]));
        Assert.Equal(0, Program.Main(["garment", "lay", over, "LeftForeArm", "--roll", "9", "--check", "0"]));
        var kit = Path.Combine(folder, "dressed.mesh");
        Assert.Equal(0, Program.Main(["garment", "kit", kit, tunic.Body, wrap, over]));
        var json = Path.Combine(folder, "try.json");
        Assert.Equal(0, Program.Main(["garment", "try", over, "--judge", kit, "--try", "along: lay bone=LeftForeArm at=0.1", "--rows", "rest", "--poses", WritePoses(folder),
            "--work", Path.Combine(folder, "work"), "--json", json, "--size", "400"]));
        var t = JsonNode.Parse(File.ReadAllText(json))!;
        var now = t["fit"]!["now"]!["items"]!["wrap_l"]!;
        Assert.True((int)now["restCrossings"]! > 0);
        Assert.Equal(0, (double)now["restNearestMm"]!);
        Assert.Equal(1, (int)now["rows"]!);
        var along = t["fit"]!["variants"]!["along"]!["numbers"]!["items"]!["wrap_l"]!;
        Assert.True((int)along["restCrossings"]! < (int)now["restCrossings"]!, $"{along["restCrossings"]} vs {now["restCrossings"]}");
        Assert.NotNull(t["fit"]!["variants"]!["along"]!["againstNow"]!["items"]?["wrap_l"]?["restCrossings"]);
        Assert.Contains("vs l rest x/near", (string)t["text"]!);
        // A kit that does not wear the item is refused.
        var alone = Path.Combine(folder, "alone.mesh");
        Assert.Equal(0, Program.Main(["garment", "kit", alone, tunic.Body, wrap]));
        Assert.Equal(1, Program.Main(["garment", "try", over, "--judge", alone, "--rows", "rest", "--work", Path.Combine(folder, "work2")]));
    }
}
