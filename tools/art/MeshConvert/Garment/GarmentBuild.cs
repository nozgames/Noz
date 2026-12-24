//
//  `MeshConvert garment`: the garment as modelled + the body + the recipe -> the worn item, the
//  same every time (GarmentFit.cs, GarmentSkin.cs), and what was changed by hand in the item since
//  the tool last wrote it is never lost:
//
//    - the item's weights that are not the tool's (the editor's weight paint) go into the recipe's
//      `painted` block before anything is computed, and every later fit and skin writes them back
//      as they are. `--painted replace` (or `garment unpaint`) is the one way to drop them.
//    - the item's vertices that are not where the tool put them go into `moved` the same way
//      (`--moved replace`, `garment unpin`).
//    - the item's own text is the base of what is written (its faces, gradients, edges as the
//      editor saved them); only the vertices' positions and weights are replaced. A new source
//      given on the command line replaces that text (a garment converted again).
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Garment;

public sealed class BuildOptions
{
    public string Item = "";
    public string? Source, Body;            // a new source (a static .mesh) and, for a new recipe, the body
    public Vector3? Offset;
    public float? Scale;
    public bool ReplacePainted, ReplaceMoved;
    public bool KeepUnmarked;               // an item with weights and no marks: take them all as painted
    public Action<string> Log = _ => { };
    // Changes to the recipe before the fit (a new item's --box, --hold, --lay, --touch), given the
    // body and the garment as modelled.
    public Action<GarmentRecipe, Rigged, GarmentMesh>? Edit;
    // A look at one stage of the fit (place | coarse | wrap): written beside the item as <item>_<stage>.mesh; the item and its recipe are not touched.
    public string Stop = "";
    // What was changed by hand in the item that a build cannot carry (GarmentHand.cs): refused
    // unless HandDiscard. Guarded: the command compared already (before it touched the recipe).
    public bool HandDiscard, Guarded;
    public HandEdits? Hand;                 // the command's own comparison (made before it changed the recipe)
    // Build in memory only (the item as it would be written: Built.Text); nothing is written.
    public bool Dry;
    // Start the item over from a new model on purpose: the item (final or fitted), its recipe and
    // its source are replaced; whatever was done to it by hand is gone.
    public bool StartOver;
}

public sealed class Built
{
    public string Item = "", RecipePath = "", SourcePath = "", BodyPath = "";
    public GarmentRecipe Recipe = new();
    public Rigged Body = new();
    public Fitted Fit = new();
    public (int Bone, float W)[][] Weights = [];
    public int PaintedTaken, MovedTaken, PaintedDropped, MovedDropped;
    public bool NewRecipe;
    public OpenResult? Opening;              // the recipe's `open` lines applied (null: none)
    public HandEdits? Hand;                  // what was changed by hand in the item before this build
    public string? Stale;                    // a mirrored item whose other side changed since
    public PlanarCut Planar = new();         // the faces the fit bent off their plane, cut (Planar.cs)
    public string Text = "";                 // the item as written (or, Dry, as it would be)
    public double Seconds;
}

public static class GarmentBuild
{
    public const int PaintedExit = 3;

    public static GarmentRecipe Defaults(RigFile source, Rigged body, string recipePath, Vector3 offset, float scale)
    {
        var h = body.Mesh.H;
        var recipe = new GarmentRecipe
        {
            Body = GarmentFiles.Relative(recipePath, body.Path), Offset = offset, Scale = scale,
            Gap = MathF.Round(0.005f * h, 4), Min = MathF.Round(0.0025f * h, 4), Reach = MathF.Round(0.025f * h, 3), Blend = MathF.Round(0.035f * h, 3),
        };
        // A garment that reaches from above the hips to below them hangs from there down.
        if (body.Find("Hips") is var hips and >= 0)
        {
            var line = body.Head[hips].Y;
            float lo = source.Vertices.Min(v => v.Y) * scale + offset.Y, hi = source.Vertices.Max(v => v.Y) * scale + offset.Y;
            if (lo < line - 0.04f * h && hi > line + 0.04f * h)
            {
                recipe.Hang.Add([new Select { Kind = "below", Name = "Hips" }]);
                if (body.Find("LeftUpLeg") >= 0 && body.Find("RightUpLeg") >= 0)
                    recipe.Skirt = new SkirtRule { Blend = MathF.Round(0.04f * h, 3), Full = MathF.Round(0.08f * h, 3), Middle = MathF.Round(0.05f * h, 3) };
            }
        }
        return recipe;
    }

    public static Built Run(BuildOptions o)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var item = Path.GetFullPath(o.Item);
        var built = new Built { Item = item, RecipePath = GarmentFiles.RecipePathFor(item), SourcePath = GarmentFiles.SourcePathFor(item) };
        Directory.CreateDirectory(Path.GetDirectoryName(item)!);

        // ---- a final item (no recipe): never written, unless started over on purpose ----
        if (o.StartOver)
        {
            if (o.Source == null || o.Body == null) throw new ArgumentException("--start-over: give the model and the body (garment <static.mesh> <body.mesh> <item.mesh> --start-over)");
            foreach (var file in new[] { item, built.RecipePath, built.SourcePath, Path.ChangeExtension(item, ".mirrored") })
                if (File.Exists(file)) File.Delete(file);
            o.Log($"start over: {Path.GetFileName(item)} made again from {Path.GetFileName(o.Source)} (the item, its recipe and its source were replaced)");
        }
        if (!o.Dry) GarmentFinal.Refuse(item, "garment");

        // ---- what was changed by hand, before anything is touched ----
        built.Hand = o.Hand ?? (!o.Guarded && !o.Dry ? GarmentHand.Guard(item, o.HandDiscard, o.Log) : null);
        var dropTopology = built.Hand is { Topology: true } && o.HandDiscard;

        // ---- the source ----
        if (o.Source != null)
        {
            var incoming = RigFile.Read(o.Source);
            if (incoming.HasBones || GarmentFiles.Node(incoming.Text, o.Source, "parent") != null)
                throw new ArgumentException($"{o.Source} has a skeleton: the source of a worn item is a static mesh (the garment as modelled)");
            if (File.Exists(built.SourcePath))
            {
                var old = RigFile.Read(built.SourcePath);
                if (old.Vertices.Count != incoming.Vertices.Count || old.Faces.Count != incoming.Faces.Count)
                {
                    if (!o.ReplacePainted || !o.ReplaceMoved)
                        throw new ArgumentException($"{o.Source} is another surface than {Path.GetFileName(built.SourcePath)} ({incoming.Vertices.Count} vertices, {incoming.Faces.Count} faces against {old.Vertices.Count}, {old.Faces.Count}): " +
                                                    "weights painted and vertices moved by hand cannot be carried over. Pass --painted replace --moved replace to start this item again from the new surface.");
                    if (File.Exists(item)) File.Delete(item);
                }
            }
            if (!string.Equals(Path.GetFullPath(o.Source), built.SourcePath, StringComparison.OrdinalIgnoreCase)) File.WriteAllText(built.SourcePath, incoming.Text);
        }
        if (!File.Exists(built.SourcePath))
            throw new ArgumentException($"no {built.SourcePath}: make the item first (MeshConvert garment <static.mesh> <body.mesh> {Path.GetFileName(item)} --offset x,y,z)");
        var source = RigFile.Read(built.SourcePath);

        // ---- the recipe and the body ----
        GarmentRecipe recipe;
        if (File.Exists(built.RecipePath))
        {
            recipe = GarmentRecipe.Read(built.RecipePath);
            if (o.Body != null) recipe.Body = GarmentFiles.Relative(built.RecipePath, o.Body);
            built.BodyPath = GarmentFiles.Resolve(built.RecipePath, recipe.Body);
            built.Body = Rigged.Load(built.BodyPath);
            if (o.Offset is { } offset) recipe.Offset = offset;
            if (o.Scale is { } scale) recipe.Scale = scale;
        }
        else
        {
            if (o.Body == null) throw new ArgumentException($"no {built.RecipePath}: give the body (MeshConvert garment <static.mesh> <body.mesh> {Path.GetFileName(item)})");
            built.BodyPath = Path.GetFullPath(o.Body);
            built.Body = Rigged.Load(built.BodyPath);
            recipe = Defaults(source, built.Body, built.RecipePath, o.Offset ?? Vector3.Zero, o.Scale ?? 1);
            built.NewRecipe = true;
        }
        if (built.Body.Parent.Length > 0) throw new ArgumentException($"{built.BodyPath} is itself a variant: an item is worn on the body that has the skeleton ({built.Body.Parent})");
        built.Recipe = recipe;
        GarmentHand.RefuseConflicts(recipe, item);
        if ((built.Stale = GarmentHand.Stale(item, recipe)) != null) o.Log(built.Stale);

        // ---- what was changed by hand in the item ----
        // (A change of topology dropped on purpose: nothing of the item's own is read, it is written from its source.)
        RigFile? now = File.Exists(item) && !dropTopology ? RigFile.Read(item) : null;
        // An opened item has the source's vertices that stay and those on the cut (its recipe's record).
        var opened = OpenMap.Parse(recipe.WrittenOpened);
        if (now != null && !opened.IsEmpty && now.Vertices.Count != opened.Count)
            throw new ArgumentException($"{item} has {now.Vertices.Count} vertices, its recipe's record of its opening {opened.Count}: the item's surface was edited. " +
                                        $"Make the edit in the source, or take the item as the new source (MeshConvert garment source {Path.GetFileName(item)}).");
        // The faces the last build cut to be planar stand for one face each of the source (`written planar`).
        var cutExtra = now != null && opened.IsEmpty ? Planar.Extra(recipe.WrittenPlanar) : 0;
        if (now != null && opened.IsEmpty && (now.Vertices.Count != source.Vertices.Count || now.Faces.Count - cutExtra != source.Faces.Count))
            throw new ArgumentException($"{item} has {now.Vertices.Count} vertices and {now.Faces.Count} faces{(cutExtra > 0 ? $" ({cutExtra} of them the pieces of faces cut to be planar)" : "")}, its source {source.Vertices.Count} and {source.Faces.Count}: the item's surface was edited. " +
                                        $"Make the edit in the source, or take the item as the new source (MeshConvert garment source {Path.GetFileName(item)}).");
        if (o.ReplacePainted)
        {
            built.PaintedDropped = recipe.Painted.Count;
            recipe.Painted.Clear();
        }
        if (o.ReplaceMoved)
        {
            built.MovedDropped = recipe.Moved.Count;
            recipe.Moved.Clear();
        }
        if (now != null)
        {
            // By the source's vertices (an opened item's cut-away ones have none; its new ones are the tool's alone).
            var weights = OpenMap.BySource(now.Weights(), recipe.WrittenOpened, source.Vertices.Count, []);
            var nowPositions = OpenMap.BySource<Vector3?>(now.Vertices.Select(p => (Vector3?)p).ToList(), recipe.WrittenOpened, source.Vertices.Count, null);
            if (!o.ReplacePainted)
            {
                if (recipe.WrittenWeights.Length == 0 && weights.Any(w => w.Length > 0))
                {
                    if (!o.KeepUnmarked)
                        throw new GarmentPaintedException($"{item} has weights and its recipe no mark of having written them: they may be painted by hand. " +
                                                          "--painted keep takes every vertex's weights as painted (kept from now on), --painted replace skins it again.");
                    for (var v = 0; v < weights.Length; v++)
                        if (weights[v].Length > 0) recipe.Painted[v] = weights[v];
                    built.PaintedTaken = recipe.Painted.Count;
                }
                else
                    foreach (var v in GarmentFiles.Changed(recipe.WrittenWeights, GarmentFiles.Marks(weights.Select(GarmentFiles.WeightKey))))
                    {
                        if (weights[v].Length == 0) continue;
                        recipe.Painted[v] = weights[v];
                        built.PaintedTaken++;
                    }
            }
            if (!o.ReplaceMoved && recipe.WrittenPositions.Length > 0)
                foreach (var v in GarmentFiles.Changed(recipe.WrittenPositions, GarmentFiles.Marks(nowPositions.Select(GarmentFiles.PositionKey))))
                {
                    if (nowPositions[v] is not { } at) continue;
                    recipe.Moved[v] = at;
                    built.MovedTaken++;
                }
        }
        if (built.PaintedTaken > 0) o.Log($"painted: {built.PaintedTaken} vertices' weights in {Path.GetFileName(item)} were set by hand: taken into the recipe and kept ({recipe.Painted.Count} in all)");
        if (built.MovedTaken > 0) o.Log($"moved: {built.MovedTaken} vertices in {Path.GetFileName(item)} were moved by hand: taken into the recipe and kept ({recipe.Moved.Count} in all)");
        if (built.PaintedDropped > 0) o.Log($"painted: {built.PaintedDropped} vertices' hand-set weights dropped (--painted replace)");
        if (built.MovedDropped > 0) o.Log($"moved: {built.MovedDropped} hand-moved vertices dropped (--moved replace)");

        // ---- fit and skin ----
        var garment = GarmentMesh.Build(source);
        o.Edit?.Invoke(recipe, built.Body, garment);
        built.Fit = GarmentFit.Run(garment, built.Body, recipe, o.Log, o.Stop);
        built.Weights = GarmentSkin.Run(built.Fit, built.Body, recipe, o.Log);
        foreach (var note in built.Fit.Notes) o.Log("note: " + note);

        // ---- write ----
        // An item taken as it stands: its places exactly as the source has them (no arithmetic on them).
        var positions = recipe.Adopted ? source.Vertices.ToArray() : built.Fit.Source();
        var named = new (string Bone, float W)[positions.Length][];
        for (var v = 0; v < named.Length; v++)
            named[v] = built.Weights[garment.Mesh.Weld[v]].Select(w => (built.Body.Bones[w.Bone].Name, w.W)).ToArray();
        // A welded twin of a painted vertex keeps its own painted weights.
        foreach (var (v, weights) in recipe.Painted)
            if ((uint)v < (uint)named.Length) named[v] = weights;
        foreach (var (v, at) in recipe.Moved)
            if ((uint)v < (uint)positions.Length) positions[v] = at;
        // An opened item is written from its source again (its own text has other vertices and faces).
        var fresh = now == null || o.Source != null || !opened.IsEmpty || dropTopology;
        // The item's own text with the faces the last build cut put back as the source's, so this
        // build cuts what its own places bend (the same faces again when they are the same).
        if (!fresh && cutExtra > 0)
            now = RigFile.Parse(Planar.Uncut(now!.Text, item, recipe.WrittenPlanar, source.Faces)
                                ?? throw new ArgumentException($"{item}: its faces do not match its recipe's record of the faces cut to be planar (written planar=\"{recipe.WrittenPlanar}\"): the item's surface was edited. " +
                                                               $"Take the item as the new source (MeshConvert garment source {Path.GetFileName(item)})."), item);
        var text = GarmentFiles.ParentFirst(fresh
            ? source.Write($"parent {Worn.Quoted(GarmentFiles.Relative(item, built.BodyPath))}\n", named, positions)
            : now!.Write("", named, positions));
        if (o.Stop.Length > 0 && !o.Dry)
        {
            built.Item = Path.Combine(Path.GetDirectoryName(item)!, Path.GetFileNameWithoutExtension(item) + "_" + o.Stop + ".mesh");
            File.WriteAllText(built.Item, text);
            built.Seconds = watch.Elapsed.TotalSeconds;
            return built;
        }
        // ---- the openings, on the item at rest as fitted and weighted ----
        // (An adopted item is not cut: its opening is its surface's own; the lines are the check's.)
        recipe.WrittenOpened = "";
        if (recipe.Openings.Count > 0 && !recipe.Adopted)
        {
            built.Opening = GarmentOpen.Run(text, item, built.Body, recipe);
            text = built.Opening.Text;
            recipe.WrittenOpened = built.Opening.Map.Write();
            foreach (var line in built.Opening.Lines) o.Log(line);
        }
        // ---- the faces the fit bent off their plane (the editor's `face is not planar`), cut ----
        // Vertices untouched (so weights and places as above); the record lets the next build start
        // from the source's faces again.
        built.Planar = Planar.Cut(text, item);
        text = built.Planar.Text;
        recipe.WrittenPlanar = Planar.Record(built.Planar);
        if (built.Planar.Faces > 0) o.Log("planar: " + built.Planar.Line);
        foreach (var left in built.Planar.Left) o.Log("planar: not cut: " + left);
        var written = RigFile.Parse(text, item);
        recipe.WrittenWeights = GarmentFiles.Marks(OpenMap.BySource(written.Weights(), recipe.WrittenOpened, source.Vertices.Count, []).Select(GarmentFiles.WeightKey));
        recipe.WrittenPositions = GarmentFiles.Marks(OpenMap.BySource<Vector3?>(written.Vertices.Select(p => (Vector3?)p).ToList(), recipe.WrittenOpened, source.Vertices.Count, null).Select(GarmentFiles.PositionKey));
        GarmentHand.Mark(recipe, text, item);
        built.Text = text;
        if (o.Dry)
        {
            built.Seconds = watch.Elapsed.TotalSeconds;
            return built;
        }
        File.WriteAllText(item, text);
        File.WriteAllText(built.RecipePath, recipe.Write());
        GarmentFiles.WriteMeta(item, built.BodyPath, item: true);
        built.Seconds = watch.Elapsed.TotalSeconds;
        return built;
    }
}

public class GarmentPaintedException(string message) : Exception(message);
