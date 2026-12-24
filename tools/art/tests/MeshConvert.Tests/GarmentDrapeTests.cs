//
//  The drape rule and the lean on a known case: a short cape over the generated biped's shoulders,
//  modelled 4 cm in front of where it belongs. With `drape` the cloth lying on an arm follows that
//  arm, the cloth far from every arm follows the body alone, and what lies between takes a share;
//  without it the build is the one it always was. With `lean` the cape is moved back onto the
//  arms' roots by height, and the head's height is left as placed.
//

using System.Numerics;
using MeshConvert.Garment;
using Xunit;

namespace MeshConvert.Tests;

public class GarmentDrapeTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    private const int Around = 32, Rings = 10;

    // A tube from the chest to over the shoulders, wide enough to fall over the arms' roots, open
    // at both ends.
    private string Cape(string name)
    {
        var vertices = new List<Vector3>();
        var faces = new List<int[]>();
        for (var ring = 0; ring < Rings; ring++)
        {
            var y = 1.10f + 0.40f * ring / (Rings - 1);
            for (var j = 0; j < Around; j++)
            {
                var a = 2 * MathF.PI * j / Around;
                vertices.Add(new Vector3(0.36f * MathF.Cos(a), y, 0.15f * MathF.Sin(a) + 0.04f));
            }
        }
        for (var ring = 0; ring + 1 < Rings; ring++)
            for (var j = 0; j < Around; j++)
            {
                int a = ring * Around + j, b = ring * Around + (j + 1) % Around;
                faces.Add([a, a + Around, b + Around, b]);
            }
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "cape_" + name);
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "cape_static.mesh");
        File.WriteAllText(source, MeshConvert.AutoRig.RigBench.StaticText(vertices, faces));
        var item = Path.Combine(folder, "cape.mesh");
        GarmentBuild.Run(new BuildOptions { Item = item, Source = source, Body = tunic.Body });
        return item;
    }

    private static Built Dry(string item, Action<GarmentRecipe> edit, List<string>? log = null) =>
        GarmentBuild.Run(new BuildOptions { Item = item, Dry = true, Edit = (r, _, _) => edit(r), Log = s => log?.Add(s) });

    private static float Share(Built built, int vertex, string part) =>
        built.Weights[vertex].Where(w => built.Body.Short[w.Bone].Contains(part, StringComparison.Ordinal)).Sum(w => w.W);

    [Fact]
    public void OpenClothOverAnArmTakesTheArmsMoveByAShareAndTheRestFollowsTheBody()
    {
        var item = Cape("drape");
        var plain = Dry(item, _ => { });
        var log = new List<string>();
        var draped = Dry(item, r => r.Drape = new DrapeRule { On = 0.03f, Reach = 0.16f }, log);
        Assert.Contains(log, l => l.StartsWith("drape: LeftArm RightArm: ", StringComparison.Ordinal));
        var report = log.First(l => l.StartsWith("drape:", StringComparison.Ordinal));
        Assert.Matches(@"\d+ vertices lie on an arm", report);

        var fit = draped.Fit;
        var onArm = 0;
        for (var v = 0; v < fit.P.Length; v++)
        {
            // Valid weights everywhere.
            Assert.InRange(draped.Weights[v].Sum(w => w.W), 0.999f, 1.001f);
            var p = fit.P[v];
            // Cloth well away from both arms' roots and their bones follows the body alone.
            if (MathF.Abs(p.X) < 0.05f) Assert.Equal(0, Share(draped, v, "Arm"), 3);
            if (Share(draped, v, "Arm") > 0.5f) onArm++;
        }
        Assert.True(onArm > 0, "no cloth follows an arm");
        // Left and right alike (within the ring's own unevenness).
        float Side(string side) => Enumerable.Range(0, fit.P.Length).Sum(v => Share(draped, v, side + "Arm") + Share(draped, v, side + "ForeArm"));
        Assert.InRange(Side("Left") / Side("Right"), 0.97f, 1.03f);
        // The rule changes weights only: the fitted cloth is where it was without it.
        Assert.Equal(plain.Fit.P, draped.Fit.P);
        // Without the rule the build is the one written.
        Assert.Equal(File.ReadAllText(item).Replace("\r", ""), plain.Text.Replace("\r", ""));
    }

    [Fact]
    public void TheLeanMovesTheCapeOntoTheArmsRootsAndLeavesTheHeadAsPlaced()
    {
        var item = Cape("lean");
        var plain = Dry(item, _ => { });
        var leaned = Dry(item, r => r.Lean = 1);
        Assert.Contains(leaned.Fit.Notes, n => n.StartsWith("lean 1: the ridge over the shoulders", StringComparison.Ordinal));
        // Modelled 4 cm forward: the placed cape comes back by about that much at the shoulders.
        var shift = Enumerable.Range(0, plain.Fit.Placed.Length).Where(v => plain.Fit.Placed[v].Y < 1.35f)
            .Average(v => leaned.Fit.Placed[v].Z - plain.Fit.Placed[v].Z);
        Assert.InRange(shift, -0.06f, -0.02f);
        // Heights and widths are the model's.
        for (var v = 0; v < plain.Fit.Placed.Length; v++)
        {
            Assert.Equal(plain.Fit.Placed[v].X, leaned.Fit.Placed[v].X);
            Assert.Equal(plain.Fit.Placed[v].Y, leaned.Fit.Placed[v].Y);
        }
        // Off by default, and read back as written.
        Assert.Equal(0, GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Lean);
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        recipe.Lean = 0.5f;
        recipe.Drape = new DrapeRule { Arms = ["LeftArm", "RightArm"], On = 0.02f, Reach = 0.2f };
        var text = recipe.Write();
        Assert.Contains("lean=0.5", text);
        Assert.Contains("drape arms=\"LeftArm RightArm\" on=0.02 reach=0.2", text);
        var again = GarmentRecipe.Parse(text, GarmentFiles.RecipePathFor(item));
        Assert.Equal(text, again.Write());
        Assert.Equal(0.2f, again.Drape!.Reach);
        // From the command line (2: built, and a row in motion over a limit, as a cape on a stride is).
        Assert.InRange(Program.Main(["garment", "drape", item, "on", "0.04"]), 0, 2);
        Assert.InRange(Program.Main(["garment", "fit", item, "lean", "0.5"]), 0, 2);
        var set = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal(0.04f, set.Drape!.On);
        Assert.Equal(0.16f, set.Drape.Reach);
        Assert.Equal(0.5f, set.Lean);
        Assert.Equal(1, Program.Main(["garment", "drape", item, "reach", "0.01"]));
        Assert.InRange(Program.Main(["garment", "drape", item, "off"]), 0, 2);
        Assert.Null(GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Drape);
    }
}
