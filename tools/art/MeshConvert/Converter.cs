//
//  A generated model (GLB, or an FBX with its polygons) to a .mesh on the project's palette. A GLB's
//  faces are triangles; an FBX's quads and n-gons stay the faces they are through every step and are
//  written as polygons.
//
//   1. Geometry (Geometry.cs): weld, drop collapsed faces, consistent winding, turned by --front
//      and --view, faces deleted by --cut (Cut.cs), placement by kind, smooth by angle (sharp edges).
//   2. Per-face colours: the base colour texture (capped to the kind's 512 px)
//      at 9 points inside each face, CIE Lab, the median (a polygon: 9 points in each of its
//      triangles, weighed by the triangle's area); or (--project) the concept views
//      projected onto the faces. One median pass over each face's vertex ring.
//   3. Over-clustered (Clustering.ClusterLab), each cluster's paint from the concept views
//      (nearest concept cluster of its family), each cluster a palette row (PaletteMatch.Assign:
//      the concept's material hints first), clusters on one row grouped into materials.
//   4. Every face takes its nearest material, a majority filter (--passes) and small patches merged
//      (--min-region); its gradient is its material's row's (a split row by the face's tone, the
//      row's u shaded by the mesh's cavity).
//   5. Written as canonical .mesh text (MeshText), with a .meta and a report.
//

using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using NoZ;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert;

public sealed class ConvertOptions
{
    public string Glb = "";
    public string Fbx = "";                 // an FBX model instead of Glb (Fbx/FbxModel.cs): its polygons are kept
    public string Name = "";
    public string Out = "";
    public string Work = "";
    public string Kind = "prop";            // prop | weapon | character
    public double Height;
    public double Length;
    public double Grip = 0.25;
    public string Orient = "gun";           // weapon: gun (barrel along -Z) | melee (handle along +Y)
    public string Front = "+z";             // where the model's front is as the file has it (+z | +x | -x | -z): turned to +Z first.
                                            // Many generators' models face +x.
    public int Materials = 6;
    public double Merge = 7.0;
    public double Cavity = 0.4;
    public string Rows = "";                // the colour match's rows (PaletteMatch.cs); none: the palette's own gradients
    public string Palette = "";
    public string Report = "";
    public List<string> Prefer = [];
    public double Penalty = 5.0;
    public List<string> Reference = [];
    public bool Project;
    public int Median = 1;
    public List<string> Hints = [];
    public bool LargeAccents;
    public int Over = 14;
    public double OverMinShare = 0.004;
    public int Passes = 3;
    public double MinRegion = 0.003;
    public int TextureCap = 512;
    public double SmoothAngle = Geometry.SmoothAngle;
    public double FeatureShade = 0.8;       // how much of --cavity a small feature gets
    public bool StripPrefix;                // character: mixamorig:Hips -> Hips
    public double Fps = Rig.Clips.DefaultFps;   // character: the clips' frame rate
    public bool Clips = true;               // character: write the GLB's animations as clips
    public string Paint = "";               // --paint: gradients given to places and connected parts by rule (Paint.cs)
    public string Cut = "";                 // --cut: faces deleted by rule before the colours (Cut.cs: caps, spikes, places, parts)
    public bool Quads = true;               // --quads 0: the faces as they came; else triangles joined to quads where it can't be seen (MeshQuads)
    public string View = "front";           // --view: the side of the character the model's one picture showed (front | left | back | right)
}

public static class Converter
{
    public const double Family = 12.0;
    public const double Match = 25.0;
    public const string Meta = "[editor]\nexport = true\ncollection = meshes\n";

    // The glow rows: the palette's emissive gradients (`glow_*`). A prop lands on one by its colour
    // (a flame, a lamp). A character does not: yellowish skin, pale ears and nails are no lamps, so
    // for a character a glow row is left out of the colour match like the body rows are for a prop,
    // unless the caller names it (--hints, --prefer); eyes get theirs by place (--paint).
    public static bool IsGlowRow(string row) => row.StartsWith("glow_", StringComparison.Ordinal);

    // The parts listed in the log and the report: the largest.
    public const int PartsListed = 32;

    private static void Info(string text) => Log.Info("[to_mesh] " + text);

    public static JsonObject Run(ConvertOptions o)
    {
        if (o.Kind is not ("prop" or "weapon" or "character")) throw new ArgumentException($"--kind {o.Kind}: prop, weapon or character");
        if (o.Kind == "weapon" && o.Length <= 0) throw new ArgumentException("--kind weapon needs --length");
        var palette = Palette.Load(o.Palette);
        var rows = o.Rows.Length > 0 ? PaletteRows.Load(o.Rows) : PaletteRows.OfPalette(palette);
        var rowsFile = o.Rows.Length > 0 ? o.Rows : o.Palette;
        // A character's palette has the body rows a prop never lands on (skin, fur, eyes), and not
        // the glow rows, unless one is asked for by name (IsGlowRow).
        var leftOut = o.Kind == "character" ? rows.Names.Where(r => IsGlowRow(r) && !o.Hints.Contains(r) && !o.Prefer.Contains(r)).ToHashSet() : rows.Body;
        var samples = rows.Allowed(leftOut);
        var prefer = (o.Prefer.Count > 0 ? o.Prefer.ToHashSet() : rows.Prefer.GetValueOrDefault(o.Kind, [])).Where(rows.Names.Contains).ToHashSet();
        var unknown = o.Hints.Where(h => !rows.Names.Contains(h)).ToList();
        if (unknown.Count > 0) throw new ArgumentException($"--hints: no rows {string.Join(", ", unknown)} in {rowsFile}");
        var paintRules = o.Paint.Length > 0 ? Paint.Parse(o.Paint, palette, rows) : [];
        var cutRules = o.Cut.Length > 0 ? MeshConvert.Cut.Parse(o.Cut) : [];
        var view = o.View.ToLowerInvariant() switch { "front" or "" => "front", "left" => "left", "back" => "back", "right" => "right", _ => throw new ArgumentException("--view: front, left, back or right") };

        // 1. Geometry.
        var fbx = o.Fbx.Length > 0;
        var model = fbx ? Fbx.FbxModel.Load(o.Fbx) : SourceModel.FromGlb(Glb.Load(o.Glb));
        foreach (var note in model.Notes) Info("note: " + note);
        var mesh = model.Mesh;
        var weld = Geometry.Weld(mesh);
        var front = o.Front.ToLowerInvariant() switch
        {
            "+z" or "z" => "+z", "+x" or "x" => "+x", "-x" => "-x", "-z" => "-z",
            var a when double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var deg) && double.IsFinite(deg) =>
                deg.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new ArgumentException("--front: +z, +x, -x, -z, or an angle in degrees from +z toward +x (the art tool's `look <mesh> sheet=` says it)"),
        };
        if (double.TryParse(front, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var frontDeg) && frontDeg % 360 == 0) front = "+z";
        if (front != "+z")
        {
            // The model about Y, its front to +Z, before anything is placed: everything after
            // (the concept views, a weapon's barrel, the game) takes +Z for the front.
            if (o.Kind == "character" && model.Skin != null) throw new ArgumentException("--front: a rigged character is turned by its thighs");
            for (var i = 0; i < mesh.Positions.Count; i++) mesh.Positions[i] = TurnFront(mesh.Positions[i], front);
            Info($"turned about Y: the file's {(Fronts.Contains(front) ? front : $"side {front} degrees from +z toward +x")} is the front, now +Z");
        }
        if (view != "front")
        {
            // A model made from one picture takes that picture as its front: turned so the
            // pictured side faces where it is on the character (left: +X, back: -Z, right: -X).
            if (o.Kind == "character" && model.Skin != null) throw new ArgumentException("--view: a rigged character is turned by its thighs");
            for (var i = 0; i < mesh.Positions.Count; i++) mesh.Positions[i] = TurnToView(mesh.Positions[i], view);
            Info($"turned about Y: the picture showed the character's {view}, so its front now faces {ViewFacing(view)}");
        }
        var listParts = !mesh.Triangles || paintRules.Count > 0 || cutRules.Count > 0;
        var placement = "";

        // 1b. --cut, on the model as it would be placed without the cut; and the openings, caps
        // and spikes a rule is written from (before it, and after).
        JsonObject? cutReport = null;
        var cutWarnings = new List<string>();
        if (listParts)
        {
            var preview = new PolyMesh
            {
                Positions = [.. mesh.Positions], Corners = mesh.Corners, CornerUvs = mesh.CornerUvs, FaceStart = mesh.FaceStart,
                FaceMaterial = mesh.FaceMaterial, Source = mesh.Source,
            };
            PlaceMesh(preview, o, model, out _, out _);
            var at = preview.Positions.Select(p => new Vector3(MeshText.RoundPosition(p.X), MeshText.RoundPosition(p.Y), MeshText.RoundPosition(p.Z))).ToList();
            var (partsBefore, partOfBefore) = Paint.Parts(mesh, at);
            var loopsBefore = MeshConvert.Cut.Loops(mesh, at, null, out _);
            var fansBefore = MeshConvert.Cut.Fans(mesh, at, partOfBefore);
            var websBefore = MeshConvert.Cut.Webs(mesh, at, partOfBefore);
            var lipsBefore = MeshConvert.Cut.LipCandidates(mesh, at, partOfBefore, fansBefore);
            var before = MeshConvert.Cut.Describe(cutRules.Count > 0 ? "before the cut" : "openings", loopsBefore, fansBefore, Info, mesh, at, partOfBefore, websBefore, lipsBefore);
            cutReport = new JsonObject { ["before"] = before };
            if (cutRules.Count > 0)
            {
                // The parts as `part x y z` finds them, before the cut.
                var partsList = new JsonArray();
                Info($"before the cut: {partsBefore.Count} connected part{(partsBefore.Count == 1 ? "" : "s")}" + (partsBefore.Count > PartsListed ? $", the {PartsListed} largest:" : ":"));
                foreach (var part in partsBefore.Take(PartsListed))
                {
                    Paint.FindAt(mesh, at, partOfBefore, part);
                    Info($"  part {part.Index}: {part.Faces.Count} faces, box {Fmt4(part.Lo)} {Fmt4(part.Hi)}, at {Fmt4(part.At)}");
                    partsList.Add(new JsonObject
                    {
                        ["index"] = part.Index, ["faces"] = part.Faces.Count, ["vertices"] = part.Vertices,
                        ["boundsMin"] = new JsonArray(Math.Round(part.Lo.X, 4), Math.Round(part.Lo.Y, 4), Math.Round(part.Lo.Z, 4)),
                        ["boundsMax"] = new JsonArray(Math.Round(part.Hi.X, 4), Math.Round(part.Hi.Y, 4), Math.Round(part.Hi.Z, 4)),
                        ["at"] = new JsonArray(Math.Round(part.At.X, 4), Math.Round(part.At.Y, 4), Math.Round(part.At.Z, 4)),
                    });
                }
                before["parts"] = partsList;
                before["partsTotal"] = partsBefore.Count;
                // A `colour` word reads the uncut model's colour clusters (a run without --cut prints them).
                int[]? faceCluster = null;
                var preClusters = new List<string>();
                if (cutRules.Any(r => r.What.Colours.Count > 0))
                {
                    var c = SampleFaces(mesh, model.Materials, o.TextureCap);
                    if (o.Median > 0) c = Clustering.MedianFilter(c, VertexRing(mesh), o.Median);
                    var a = Enumerable.Range(0, mesh.FaceCount).Select(f => mesh.FaceArea(f)).ToArray();
                    var (cc, _) = Clustering.ClusterLab(c, a, o.Over, o.Merge, o.OverMinShare);
                    preClusters = cc.Select(Colour.LabToHex).ToList();
                    faceCluster = c.Select(x => Paint.NearestCluster(x, cc)).ToArray();
                }
                var faces = mesh.FaceCount;
                var (remove, ruleReport) = MeshConvert.Cut.Select(cutRules, mesh, at, partsBefore, partOfBefore, fansBefore, faceCluster, preClusters, Info, cutWarnings, websBefore);
                var vertices = mesh.Positions.Count;
                var droppedVertices = MeshConvert.Cut.RemoveFaces(mesh, remove);
                if (mesh.FaceCount == 0) throw new ArgumentException("--cut took every face");
                Info($"cut {faces - mesh.FaceCount} of {faces} faces, {droppedVertices} of {vertices} vertices dropped");
                cutReport["rules"] = ruleReport;
                cutReport["faces"] = new JsonObject { ["before"] = faces, ["after"] = mesh.FaceCount, ["cut"] = faces - mesh.FaceCount };
                cutReport["vertices"] = new JsonObject { ["before"] = vertices, ["after"] = mesh.Positions.Count, ["dropped"] = droppedVertices };
            }
        }

        var (scale, place) = PlaceMesh(mesh, o, model, out placement, out var placeNotes);
        Rig.CharacterRig? rig = null;
        if (o.Kind == "character")
        {
            var notes = new List<string>(placeNotes);
            if (model.Skin != null) rig = Rig.Character.Bones(model.Skin, place, o.StripPrefix, notes);
            foreach (var note in notes) Info("note: " + note);
            Info("character " + placement);
        }
        if (placement.Length > 0 && o.Kind != "character") Info("placed as a " + placement);
        var edges = Geometry.Edges(mesh);
        var sharp = Geometry.SharpEdges(mesh, edges, o.SmoothAngle);
        var (lo, hi) = mesh.Bounds();
        Info($"{o.Name}: " + (mesh.Triangles ? $"{model.SourceTriangles} triangles"
                 : $"{model.SourceFaces} faces ({model.SourceQuads} quads, {model.SourceTriangles} triangles, {model.SourceNgons} n-gons)") +
             $", welded {weld.Vertices} -> {weld.After} vertices ({weld.Merged} merged, distance {Geometry.WeldDistance:g})" +
             (weld.Collapsed + weld.Duplicates > 0 ? $", {weld.Collapsed} collapsed and {weld.Duplicates} duplicate faces removed" : "") +
             (weld.Reduced > 0 ? $", {weld.Reduced} polygons left with fewer corners" : "") +
             (weld.Flipped > 0 ? $", {weld.Flipped} faces wound inward turned" : "") +
             $"; scaled {scale:0.0000}, bounds {Fmt(lo)} .. {Fmt(hi)}; smooth by angle {o.SmoothAngle:g} deg ({sharp.Count} hard edges of {edges.Count})");
        // The vertices as they are written (0.1 mm): what --paint's places and the planar check measure.
        var written = new List<Vector3>(mesh.Positions.Count);
        foreach (var p in mesh.Positions)
            written.Add(new Vector3(MeshText.RoundPosition(p.X), MeshText.RoundPosition(p.Y), MeshText.RoundPosition(p.Z)));
        var (parts, partOf) = Paint.Parts(mesh, written);
        if (cutReport != null && cutRules.Count > 0)
        {
            // After the cut, on the model as written: the loops it left (the openings), and the
            // parts in the list below.
            var loopsAfter = MeshConvert.Cut.Loops(mesh, written, null, out _);
            var fansAfter = MeshConvert.Cut.Fans(mesh, written, partOf);
            cutReport["after"] = MeshConvert.Cut.Describe("after the cut", loopsAfter, fansAfter, Info, mesh, written, partOf, MeshConvert.Cut.Webs(mesh, written, partOf),
                MeshConvert.Cut.LipCandidates(mesh, written, partOf, fansAfter));
            cutReport["warnings"] = new JsonArray(cutWarnings.Select(w => (JsonNode?)w).ToArray());
        }

        // 2. Per-face colours.
        var nf = mesh.FaceCount;
        var area = new double[nf];
        for (var f = 0; f < nf; f++) area[f] = mesh.FaceArea(f);
        var colour = SampleFaces(mesh, model.Materials, o.TextureCap);
        var refs = o.Reference.Where(File.Exists).ToList();
        var projected = new bool[nf];
        var projection = new JsonObject();
        (Lab, Lab, double) texStats = default, refStats = default;
        if (refs.Count > 0)
        {
            texStats = Clustering.Stats(colour, area);
            var refLab = ReferencePixels(refs);
            refStats = Clustering.Stats(refLab);
            Info($"colour transfer: texture L {texStats.Item1.L:0.0}+-{texStats.Item2.L:0.0} C {texStats.Item3:0.0} -> " +
                 $"concept L {refStats.Item1.L:0.0}+-{refStats.Item2.L:0.0} C {refStats.Item3:0.0}");
            var plan = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(refs[0]))!, "mv_plan.json");
            if (o.Project && File.Exists(plan))
            {
                var (plab, done, perView) = ProjectConcept(mesh, plan);
                for (var f = 0; f < nf; f++)
                {
                    projected[f] = done[f];
                    colour[f] = done[f] ? plab[f] : Clustering.Transfer(colour[f], texStats, refStats);
                }
                var share = Enumerable.Range(0, nf).Where(f => done[f]).Sum(f => area[f]) / area.Sum();
                projection["projected"] = Math.Round(share, 4);
                projection["views"] = new JsonObject(perView.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
                Info($"concept projected onto {done.Count(d => d)} of {nf} faces ({share:P0} of the area)");
            }
            else if (o.Project) Info($"no {plan}: colours from the texture");
        }
        if (o.Median > 0)
        {
            colour = Clustering.MedianFilter(colour, VertexRing(mesh), o.Median);
            Info($"median filter: {o.Median} pass(es) over each face's vertex ring");
        }

        // 3. Clusters -> rows -> materials.
        var (centres, shares) = Clustering.ClusterLab(colour, area, o.Over, o.Merge, o.OverMinShare);
        var paint = centres.ToList();
        if (refs.Count > 0)
        {
            var moved = projected.Any(p => p) ? centres : centres.Select(c => Clustering.Transfer(c, texStats, refStats)).ToList();
            var (p, refCentres, refShares) = ConceptPaint(centres, moved, refs, o.Merge, o.OverMinShare);
            paint = p;
            Info("concept clusters: " + string.Join(", ", refCentres.Select((c, i) => $"{Colour.LabToHex(c)} {refShares[i]:P0}")));
        }
        var (clusterRows, costs) = PaletteMatch.Assign(paint, shares, samples, o.Hints, prefer, o.Penalty, o.LargeAccents);
        var us = new List<double>();
        for (var i = 0; i < paint.Count; i++)
            us.Add(PaletteMatch.UOnRow(paint[i], clusterRows[i], samples, o.Hints.Contains(clusterRows[i])).U);
        var (matOf, matRows) = PaletteMatch.Group(clusterRows, us, shares, o.Materials);
        var materials = new List<(string Name, string Row, double U, List<Lab> Refs)>();
        var report = new JsonArray();
        var used = new Dictionary<string, int>();
        for (var m = 0; m < matRows.Count; m++)
        {
            var row = matRows[m];
            var members = Enumerable.Range(0, centres.Count).Where(i => matOf[i] == m).ToList();
            var share = members.Sum(i => shares[i]);
            var mp = members.Aggregate(new Lab(0, 0, 0), (acc, i) => acc + paint[i] * shares[i]) * (1.0 / Math.Max(share, 1e-12));
            var (u, dist) = PaletteMatch.UOnRow(mp, row, samples, o.Hints.Contains(row));
            used[row] = used.GetValueOrDefault(row) + 1;
            var name = used[row] == 1 ? row : $"{row}_{used[row]}";
            var refHex = members.Select(i => Colour.LabToHex(centres[i])).ToList();
            // The material's reference colours go through their hex, as the report prints them.
            materials.Add((name, row, Math.Round(u, 3), refHex.Select(Colour.HexToLab).ToList()));
            var gradient = rows.GradientOf(o.Name, row, Math.Round(u, 3));
            report.Add(new JsonObject
            {
                ["material"] = name, ["texture"] = refHex[0], ["paint"] = Colour.LabToHex(mp), ["share"] = Math.Round(share, 4),
                ["row"] = row, ["u"] = Math.Round(u, 3), ["deltaE"] = Math.Round(dist, 1), ["clusters"] = members.Count,
                ["hinted"] = o.Hints.Contains(row), ["gradient"] = gradient,
            });
            Info($"{name,-14} paint {Colour.LabToHex(mp)} {share,6:P1} ({members.Count} clusters: {string.Join(' ', refHex)}) -> row {row} u {u:0.00} (dE {dist:0.0}) -> {gradient}");
        }
        var clusters = new JsonArray();
        for (var i = 0; i < centres.Count; i++)
        {
            Info($"  cluster {Colour.LabToHex(centres[i])} paint {Colour.LabToHex(paint[i])} {shares[i],6:P1} -> {clusterRows[i]} u {us[i]:0.00} (cost {costs[i]:0.0})");
            clusters.Add(new JsonObject
            {
                ["texture"] = Colour.LabToHex(centres[i]), ["paint"] = Colour.LabToHex(paint[i]), ["share"] = Math.Round(shares[i], 4),
                ["row"] = clusterRows[i], ["u"] = Math.Round(us[i], 3), ["cost"] = Math.Round(costs[i], 1),
            });
        }

        // 4. Faces -> materials -> gradients.
        var label = Classify(colour, materials.Select(m => m.Refs).ToList());
        var neighbours = Neighbours(mesh, edges);
        // (A patch's size is in triangles: a polygon counts as the triangles it draws as, so a
        // quad mesh keeps the patches its triangles would.)
        var faceTriangles = mesh.Triangles ? null : Enumerable.Range(0, nf).Select(f => mesh.Size(f) - 2).ToArray();
        var minRegion = o.MinRegion >= 1 ? (int)o.MinRegion : Math.Max(6, (int)Math.Round(o.MinRegion * (faceTriangles?.Sum() ?? nf)));
        var changed = Smooth(label, neighbours, o.Passes, minRegion, faceTriangles);
        Info($"smoothing changed {changed} faces of {nf} (passes {o.Passes}, min region {minRegion}{(faceTriangles != null ? " triangles" : "")})");
        var faceU = FaceTones(mesh, edges, label, materials.Select(m => m.Row).ToList(), materials.Select(m => m.U).ToList(), area, o.Cavity, o.FeatureShade);
        var faceGradient = new string[nf];
        for (var f = 0; f < nf; f++)
        {
            var g = rows.GradientOf(o.Name, materials[label[f]].Row, faceU[f])
                    ?? throw new InvalidDataException($"row {materials[label[f]].Row} has no gradient on the shared palette");
            if (!palette.Contains(g)) throw new InvalidDataException($"gradient {g} is not in {o.Palette}");
            faceGradient[f] = g;
        }
        if (o.Kind == "character" && leftOut.Count > 0)
            Info($"a character: the glow rows ({string.Join(", ", leftOut.Order(StringComparer.Ordinal))}) are not matched by colour alone " +
                 "(--hints <row> lets one in; --paint gives eyes their gradient by place)");

        // 4b. Gradients by rule (--paint), then the connected parts with what they are on: what the
        // next rule is written from (a model with polygons, a character, or rules given).
        var paintReport = paintRules.Count > 0
            ? Paint.Apply(paintRules, mesh, written, parts, partOf, faceGradient, colour, centres.Select(Colour.LabToHex).ToList(), Info) : null;
        var partsReport = new JsonArray();
        if (listParts || o.Kind == "character")
        {
            Info($"{parts.Count} connected part{(parts.Count == 1 ? "" : "s")} (index: faces, the box it lies in, a point `part x y z` finds it by, its gradients)" +
                 (parts.Count > PartsListed ? $", the {PartsListed} largest:" : ":"));
            foreach (var part in parts.Take(PartsListed))
            {
                Paint.FindAt(mesh, written, partOf, part);
                var on = part.Faces.GroupBy(f => faceGradient[f]).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
                Info($"  part {part.Index}: {part.Faces.Count} faces, box {Fmt4(part.Lo)} {Fmt4(part.Hi)}, at {Fmt4(part.At)}: " +
                     string.Join(", ", on.Select(g => $"{g.Key} {g.Count()}")));
                partsReport.Add(new JsonObject
                {
                    ["index"] = part.Index, ["faces"] = part.Faces.Count, ["vertices"] = part.Vertices,
                    ["boundsMin"] = new JsonArray(Math.Round(part.Lo.X, 4), Math.Round(part.Lo.Y, 4), Math.Round(part.Lo.Z, 4)),
                    ["boundsMax"] = new JsonArray(Math.Round(part.Hi.X, 4), Math.Round(part.Hi.Y, 4), Math.Round(part.Hi.Z, 4)),
                    ["at"] = new JsonArray(Math.Round(part.At.X, 4), Math.Round(part.At.Y, 4), Math.Round(part.At.Z, 4)),
                    ["gradients"] = new JsonObject(on.Select(g => KeyValuePair.Create(g.Key, (JsonNode?)g.Count()))),
                });
            }
        }

        // 5. The .mesh.
        var text = new MeshText { Palette = palette.Name };
        text.Vertices.AddRange(written);
        JsonObject? rigReport = null;
        if (rig != null)
        {
            text.Bones = rig.Bones;
            var (weights, weightStats) = Rig.Character.Weights(mesh, model.Weights, rig.Bones);
            text.Weights = weights;
            var clipReports = new JsonArray();
            if (o.Clips)
                foreach (var (clipName, clipPath, clipResult) in Rig.Character.OwnClips(model.Skin!, rig, o.Out, o.Name, o.Fps))
                {
                    text.Clips.Add((clipName, clipPath));
                    clipReports.Add(Rig.Character.Report(clipResult));
                }
            rigReport = new JsonObject
            {
                ["bones"] = rig.Bones.Count, ["root"] = rig.Bones[0].Name, ["weights"] = weightStats, ["clips"] = clipReports,
                ["strip_prefix"] = o.StripPrefix, ["fps"] = o.Fps,
            };
            Info($"rig: {rig.Bones.Count} bones (root {rig.Bones[0].Name}), {weightStats["unweighted"]} unweighted vertices, " +
                 $"{weightStats["verticesOver4"]} with more than 4 weights; {text.Clips.Count} clip(s)");
        }
        var group = new MeshGroup();       // smooth, the default (sharp edges below)
        var writtenEdges = new HashSet<(int, int)>();
        var dropped = 0;
        var gradients = new Dictionary<string, int>();
        int triangles = 0, outTriangles = 0, outQuads = 0, outNgons = 0, nonPlanar = 0, planarCut = 0, planarPieces = 0;
        var polygon = new List<Vector3>();
        var pieces = new List<int[]>();
        // One face of the file: left out when it has no area as written (corners rounded onto a
        // line).
        bool Write(int[] vertices, string gradient)
        {
            var size = vertices.Length;
            var normal = Vector3.Zero;
            for (var k = 1; k + 1 < size; k++)
                normal += Vector3.Cross(text.Vertices[vertices[k]] - text.Vertices[vertices[0]], text.Vertices[vertices[k + 1]] - text.Vertices[vertices[0]]);
            if (normal.LengthSquared() < 1e-20f) return false;
            group.Faces.Add(new MeshFace { Vertices = vertices, Gradient = gradient });
            gradients[gradient] = gradients.GetValueOrDefault(gradient) + 1;
            for (var k = 0; k < size; k++)
            {
                int a = vertices[k], b = vertices[(k + 1) % size];
                writtenEdges.Add(a < b ? (a, b) : (b, a));
            }
            triangles += size - 2;
            if (size == 3) outTriangles++;
            else if (size == 4) outQuads++;
            else outNgons++;
            return true;
        }
        for (var f = 0; f < nf; f++)
        {
            var size = mesh.Size(f);
            var vertices = new int[size];
            for (var k = 0; k < size; k++) vertices[k] = mesh.V(f, k);
            if (size > 3)
            {
                // A polygon the editor's importer would call not planar (Geometry.OffPlane, its own
                // check on the vertices as written) is never written: it is cut into faces the
                // importer accepts (Geometry.CutPlanar; a quad into two triangles on its flatter
                // diagonal), each on the polygon's gradient.
                polygon.Clear();
                foreach (var v in vertices) polygon.Add(text.Vertices[v]);
                if (Geometry.OffPlane(polygon))
                {
                    pieces.Clear();
                    Geometry.CutPlanar(polygon, vertices, pieces);
                    var wrote = 0;
                    foreach (var piece in pieces)
                        if (Write(piece, faceGradient[f])) wrote++;
                    if (wrote == 0) dropped++;
                    planarCut++;
                    planarPieces += wrote;
                    continue;
                }
            }
            if (!Write(vertices, faceGradient[f])) dropped++;
        }
        // What the importer would still report: none, by the cut above (counted, not assumed).
        foreach (var face in group.Faces)
        {
            if (face.Vertices.Length <= 3) continue;
            polygon.Clear();
            foreach (var v in face.Vertices) polygon.Add(text.Vertices[v]);
            if (Geometry.OffPlane(polygon)) nonPlanar++;
        }
        text.Groups.Add(group);
        text.SharpEdges.AddRange(sharp.Where(e => writtenEdges.Contains(e)));
        // The importer finds edges sharp by its own angle too (30 degrees unless the mesh says):
        // another angle is written so that a softer one is not cut at 30.
        if (o.SmoothAngle != Geometry.SmoothAngle) text.SmoothAngle = (float)o.SmoothAngle;
        if (dropped > 0) Info($"{dropped} faces without area as written left out");
        if (planarCut > 0) Info($"{planarCut} polygons with a corner over {Geometry.NonPlanarTolerance:P0} of their size off their plane (the editor's `face is not planar`) cut into {planarPieces} planar faces (a quad along its flatter diagonal)");
        if (nonPlanar > 0) Info($"{nonPlanar} polygons are still not planar: the editor imports them with a `face is not planar` warning each");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.Out))!);
        var fileText = WeldFile.Fresh(text.Write(), o.Out, Info);
        var (vertexCount, faceCount, sharpCount, joined) = (text.Vertices.Count, group.Faces.Count, text.SharpEdges.Count, 0);
        if (o.Quads && NoZ.Editor.Graphics3D.MeshQuads.Make(NoZ.Editor.Graphics3D.MeshFile.Parse(fileText, o.Out)) is { Changed: true } quads)
        {
            var made = quads.Mesh;
            fileText = made.Write();
            (vertexCount, faceCount, sharpCount, joined) = (made.Vertices.Count, made.FaceCount, made.SharpEdges.Count, quads.Joined);
            (outTriangles, outQuads) = (made.Faces.Count(f => f.Vertices.Length == 3), made.Faces.Count(f => f.Vertices.Length == 4));
            (outNgons, triangles) = (faceCount - outTriangles - outQuads, made.Faces.Sum(f => f.Vertices.Length - 2));
            Info($"{joined * 2} triangles joined to {joined} quads where it can't be seen, {quads.Edges} edges and {quads.Points} points gone that nothing needed; triangles left: {(quads.Left.Count > 0 ? quads.Why() : "none")} (--quads 0: as they came)");
        }
        File.WriteAllText(o.Out, fileText);
        File.WriteAllText(o.Out + ".meta", o.Kind == "character" ? Rig.Character.Meta : Meta);
        Info($"wrote {o.Out} (" + (mesh.Triangles && joined == 0 ? $"{faceCount} triangles"
                 : $"{faceCount} faces: {outQuads} quads, {outTriangles} triangles, {outNgons} n-gons; {triangles} triangles drawn") +
             $", {vertexCount} vertices, {sharpCount} sharp edges): " +
             string.Join(", ", gradients.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));

        var result = new JsonObject
        {
            ["mesh"] = Path.GetFullPath(o.Out), [fbx ? "fbx" : "glb"] = Path.GetFullPath(fbx ? o.Fbx : o.Glb), ["kind"] = o.Kind, ["triangles"] = triangles,
            ["vertices"] = vertexCount, ["sharpEdges"] = sharpCount, ["joined"] = joined, ["scale"] = Math.Round(scale, 5),
            ["boundsMin"] = new JsonArray(Math.Round(lo.X, 4), Math.Round(lo.Y, 4), Math.Round(lo.Z, 4)),
            ["boundsMax"] = new JsonArray(Math.Round(hi.X, 4), Math.Round(hi.Y, 4), Math.Round(hi.Z, 4)),
            ["weld"] = new JsonObject
            {
                ["vertices"] = weld.Vertices, ["after"] = weld.After, ["merged"] = weld.Merged, ["faces"] = weld.Faces,
                ["facesAfter"] = weld.FacesAfter, ["collapsed"] = weld.Collapsed, ["duplicates"] = weld.Duplicates, ["flipped"] = weld.Flipped,
            },
            ["materials"] = report, ["clusters"] = clusters, ["projection"] = projection,
            ["hints"] = new JsonArray(o.Hints.Select(h => (JsonNode?)h).ToArray()),
            ["large_accents"] = o.LargeAccents,
            ["gradients"] = new JsonObject(gradients.OrderByDescending(kv => kv.Value).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
            ["options"] = new JsonObject
            {
                ["materials"] = o.Materials, ["merge"] = o.Merge, ["cavity"] = o.Cavity, ["passes"] = o.Passes, ["min_region"] = minRegion,
                ["median"] = o.Median, ["over"] = o.Over, ["project"] = o.Project, ["texture_cap"] = o.TextureCap, ["smooth_angle"] = o.SmoothAngle,
                ["height"] = o.Height, ["length"] = o.Length, ["grip"] = o.Grip, ["orient"] = o.Orient, ["reference"] = new JsonArray(refs.Select(r => (JsonNode?)r).ToArray()),
            },
            ["smoothed"] = changed, ["facesWithoutArea"] = dropped, ["placement"] = placement,
        };
        if (rigReport != null) result["rig"] = rigReport;
        if (front != "+z") result["front"] = front;
        if (!mesh.Triangles)
        {
            // A model with polygons: the faces as written (`triangles` above is what they draw as),
            // as the file had them, and what the weld did to polygons.
            result["faces"] = faceCount;
            result["polygons"] = new JsonObject { ["triangles"] = outTriangles, ["quads"] = outQuads, ["ngons"] = outNgons };
            result["source"] = new JsonObject
            {
                ["meshes"] = model.Meshes, ["faces"] = model.SourceFaces, ["triangles"] = model.SourceTriangles, ["quads"] = model.SourceQuads, ["ngons"] = model.SourceNgons,
            };
            result["weld"]!["reduced"] = weld.Reduced;
            // nonPlanar: polygons written that the editor's importer would report (none: they are
            // cut); planarCut: how many were cut for it, and the faces written in their place.
            result["nonPlanar"] = nonPlanar;
            result["planarCut"] = new JsonObject { ["polygons"] = planarCut, ["faces"] = planarPieces };
            result["notes"] = new JsonArray(model.Notes.Select(n => (JsonNode?)n).ToArray());
        }
        // The connected parts and the paint rules' takes: with polygons or rules (a GLB's report
        // without rules is as it was).
        if (listParts)
        {
            result["parts"] = partsReport;
            result["partsTotal"] = parts.Count;
        }
        if (paintReport != null) result["paint"] = paintReport;
        if (cutReport != null) result["cut"] = cutReport;
        if (view != "front") result["view"] = view;
        if (o.Report.Length > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.Report))!);
            File.WriteAllText(o.Report, result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        return result;
    }

    private static string Fmt(Vector3 v) => $"({v.X:0.000}, {v.Y:0.000}, {v.Z:0.000})";

    public static readonly string[] Fronts = ["+z", "+x", "-x", "-z"];

    // --front: the file's front (+z, +x, -x, -z) turned about Y to +Z.
    // Or an angle: the side that many degrees from +z toward +x (90: +x) turned to +Z.
    public static Vector3 TurnFront(Vector3 p, string front) => front switch
    {
        "+x" => new Vector3(-p.Z, p.Y, p.X),
        "-x" => new Vector3(p.Z, p.Y, -p.X),
        "-z" => new Vector3(-p.X, p.Y, -p.Z),
        "+z" => p,
        _ => TurnAngle(p, double.Parse(front, System.Globalization.CultureInfo.InvariantCulture)),
    };

    public static Vector3 TurnAngle(Vector3 p, double degrees)
    {
        var a = -degrees * Math.PI / 180;
        float cos = (float)Math.Cos(a), sin = (float)Math.Sin(a);
        return new Vector3(p.X * cos + p.Z * sin, p.Y, -p.X * sin + p.Z * cos);
    }

    // --view: the model's front (+Z, after --front) turned about Y to the side of the character
    // its one picture showed; the picture's right stays the viewer's right.
    public static Vector3 TurnToView(Vector3 p, string view) => view switch
    {
        "left" => new Vector3(p.Z, p.Y, -p.X),      // +Z -> +X: the character's left
        "right" => new Vector3(-p.Z, p.Y, p.X),     // +Z -> -X
        "back" => new Vector3(-p.X, p.Y, -p.Z),     // +Z -> -Z
        _ => p,
    };

    public static string ViewFacing(string view) => view switch { "left" => "+X", "right" => "-X", "back" => "-Z", _ => "+Z" };

    // Placement by kind (a prop to its height, a weapon by its length and grip, a character by its
    // thighs and height); returns the scale and the placement (a character's, for its bones).
    private static (double Scale, Matrix4x4 Place) PlaceMesh(PolyMesh mesh, ConvertOptions o, SourceModel model, out string placement, out List<string> notes)
    {
        notes = [];
        if (o.Kind == "character")
        {
            var place = Rig.Character.Place(mesh, model.Skin, o.Height, out placement);
            if (model.Skin == null)
                notes.Add(o.Fbx.Length > 0 ? "a static character mesh: the fbx command reads no rig"
                    : "the GLB has no skin: a static character mesh (rig it, then convert the rigged GLB)");
            return (Math.Round(Vector3.TransformNormal(Vector3.UnitX, place).Length(), 6), place);
        }
        placement = "";
        return (o.Kind == "weapon" ? Geometry.PlaceWeapon(mesh, o.Length, o.Grip, o.Orient, out placement) : Geometry.PlaceProp(mesh, o.Height), Matrix4x4.Identity);
    }

    // As a --paint rule takes it: `x y z`, to 0.1 mm.
    private static string Fmt4(Vector3 v) => FormattableString.Invariant($"{v.X:0.####} {v.Y:0.####} {v.Z:0.####}");

    // ---- per-face colours ----

    // Each face's texture at 9 points (the UV centroid, the corners and edge
    // midpoints pulled 0.6 toward it), Lab, the per-channel median. The texture is capped to `cap`
    // px first. The UVs' v is flipped to run up the image. A polygon is sampled so in each of its
    // triangles (as the editor's importer cuts it), each sample weighing its triangle's area: the
    // per-channel weighted median.
    public static Lab[] SampleFaces(PolyMesh mesh, IReadOnlyList<ModelMaterial> materials, int cap)
    {
        var images = new Dictionary<ModelMaterial, (float[] Px, int W, int H)>();
        foreach (var m in materials)
        {
            if (m.BaseColor == null) continue;
            var image = m.BaseColor;
            if (cap > 0 && Math.Max(image.Width, image.Height) > cap)
            {
                var s = cap / (double)Math.Max(image.Width, image.Height);
                image = image.Clone(c => c.Resize(Math.Max(1, (int)Math.Round(image.Width * s)), Math.Max(1, (int)Math.Round(image.Height * s)), KnownResamplers.Box));
            }
            var px = new float[image.Width * image.Height * 3];
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        var i = (y * rows.Width + x) * 3;
                        px[i] = row[x].R / 255f;
                        px[i + 1] = row[x].G / 255f;
                        px[i + 2] = row[x].B / 255f;
                    }
                }
            });
            images[m] = (px, image.Width, image.Height);
            Info($"texture {m.Name} {m.BaseColor.Width}x{m.BaseColor.Height}" + (image != m.BaseColor ? $" -> {image.Width}x{image.Height}" : ""));
        }
        var result = new Lab[mesh.FaceCount];
        Span<double> l = stackalloc double[9], a = stackalloc double[9], b = stackalloc double[9];
        Span<Vector2> pts = stackalloc Vector2[9];
        var cut = new List<(int, int, int)>();
        var polygon = new List<Vector3>();
        var samples = new List<(Lab Lab, double Weight)>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var first = mesh.Start(f);
            var size = mesh.Size(f);
            var material = mesh.FaceMaterial[f] >= 0 ? materials[mesh.FaceMaterial[f]] : null;
            // The 9 points of the triangle of corners k0, k1, k2 into l, a, b.
            void Sample(int k0, int k1, int k2, Span<double> l, Span<double> a, Span<double> b, Span<Vector2> pts)
            {
                // v up from the image's bottom.
                var c0 = FlipV(mesh.CornerUvs[first + k0]);
                var c1 = FlipV(mesh.CornerUvs[first + k1]);
                var c2 = FlipV(mesh.CornerUvs[first + k2]);
                var mid = (c0 + c1 + c2) / 3f;
                pts[0] = mid;
                pts[1] = mid + (c0 - mid) * 0.6f;
                pts[2] = mid + (c1 - mid) * 0.6f;
                pts[3] = mid + (c2 - mid) * 0.6f;
                pts[4] = mid + ((c0 + c1) * 0.5f - mid) * 0.6f;
                pts[5] = mid + ((c1 + c2) * 0.5f - mid) * 0.6f;
                pts[6] = mid + ((c2 + c0) * 0.5f - mid) * 0.6f;
                pts[7] = mid;
                pts[8] = mid;
                for (var s = 0; s < 9; s++)
                {
                    double r, g, bl;
                    if (material != null && images.TryGetValue(material, out var img))
                    {
                        var xi = Math.Clamp((int)(PaletteMatch.PyMod(pts[s].X, 1.0) * img.W), 0, img.W - 1);
                        var yi = Math.Clamp((int)(PaletteMatch.PyMod(pts[s].Y, 1.0) * img.H), 0, img.H - 1);
                        var i = ((img.H - 1 - yi) * img.W + xi) * 3;
                        (r, g, bl) = (img.Px[i], img.Px[i + 1], img.Px[i + 2]);
                    }
                    else if (material != null)
                        (r, g, bl) = (Math.Clamp(material.BaseColorFactor.X, 0, 1), Math.Clamp(material.BaseColorFactor.Y, 0, 1), Math.Clamp(material.BaseColorFactor.Z, 0, 1));
                    else
                        (r, g, bl) = (0.5, 0.5, 0.5);
                    var lab = Colour.SrgbToLab(r, g, bl);
                    l[s] = lab.L; a[s] = lab.A; b[s] = lab.B;
                }
            }

            if (size == 3)
            {
                Sample(0, 1, 2, l, a, b, pts);
                result[f] = new Lab(Clustering.Median(l), Clustering.Median(a), Clustering.Median(b));
                continue;
            }
            polygon.Clear();
            for (var k = 0; k < size; k++) polygon.Add(mesh.Positions[mesh.Corners[first + k]]);
            cut.Clear();
            Geometry.Triangulate(polygon, mesh.FaceNormal(f), cut);
            samples.Clear();
            foreach (var (k0, k1, k2) in cut)
            {
                Sample(k0, k1, k2, l, a, b, pts);
                var area = Vector3.Cross(polygon[k1] - polygon[k0], polygon[k2] - polygon[k0]).Length() * 0.5;
                for (var s = 0; s < 9; s++) samples.Add((new Lab(l[s], a[s], b[s]), area));
            }
            result[f] = new Lab(WeightedMedian(samples, c => c.L), WeightedMedian(samples, c => c.A), WeightedMedian(samples, c => c.B));
        }
        return result;
    }

    // The value half the weight lies under (between two values where it lies exactly on their
    // border, as a median of an even count); every sample counts the same when none has weight.
    private static double WeightedMedian(List<(Lab Lab, double Weight)> samples, Func<Lab, double> channel)
    {
        var total = samples.Sum(s => s.Weight);
        var equal = !(total > 0);
        if (equal) total = samples.Count;
        var sorted = samples.Select(s => (Value: channel(s.Lab), Weight: equal ? 1.0 : s.Weight)).OrderBy(s => s.Value).ToList();
        var half = total * 0.5;
        var sum = 0.0;
        for (var i = 0; i < sorted.Count; i++)
        {
            sum += sorted[i].Weight;
            if (sum > half + total * 1e-12) return sorted[i].Value;
            if (sum >= half - total * 1e-12)
            {
                // Exactly half: between this value and the next that has weight.
                for (var j = i + 1; j < sorted.Count; j++)
                    if (sorted[j].Weight > 0) return (sorted[i].Value + sorted[j].Value) * 0.5;
                return sorted[i].Value;
            }
        }
        return sorted.Count > 0 ? sorted[^1].Value : double.NaN;
    }

    private static Vector2 FlipV(Vector2 uv) => new(uv.X, 1f - uv.Y);

    // The concept views' object pixels (unlike the median border
    // colour by over 28/255 in a channel), at most 60000 a view.
    public static List<Lab> ReferencePixels(IEnumerable<string> paths)
    {
        var all = new List<Lab>();
        foreach (var path in paths)
        {
            using var image = Image.Load<Rgb24>(path);
            int w = image.Width, h = image.Height;
            var px = new byte[w * h * 3];
            image.CopyPixelDataTo(px);
            var border = new List<int>();
            for (var x = 0; x < w; x++) { border.Add(x); border.Add((h - 1) * w + x); }
            for (var y = 0; y < h; y++) { border.Add(y * w); border.Add(y * w + w - 1); }
            var bg = new double[3];
            for (var k = 0; k < 3; k++)
            {
                var v = border.Select(i => px[i * 3 + k] / 255.0).ToArray();
                bg[k] = Clustering.Median(v);
            }
            var fg = new List<int>();
            for (var i = 0; i < w * h; i++)
            {
                var diff = 0.0;
                for (var k = 0; k < 3; k++) diff = Math.Max(diff, Math.Abs(px[i * 3 + k] / 255.0 - bg[k]));
                if (diff > 28 / 255.0) fg.Add(i);
            }
            if (fg.Count > 60000)
            {
                var rng = new Random(0);
                for (var i = 0; i < 60000; i++)
                {
                    var j = i + rng.Next(fg.Count - i);
                    (fg[i], fg[j]) = (fg[j], fg[i]);
                }
                fg.RemoveRange(60000, fg.Count - 60000);
            }
            foreach (var i in fg)
                all.Add(Colour.SrgbToLab(px[i * 3] / 255.0, px[i * 3 + 1] / 255.0, px[i * 3 + 2] / 255.0));
        }
        return all;
    }

    // Each texture cluster's colour in the concept: the concept's pixels
    // clustered the same way, each (moved) cluster matched to the nearest concept cluster of its
    // family within MATCH, else its moved colour kept.
    private static (List<Lab> Paint, List<Lab> RefCentres, List<double> RefShares) ConceptPaint(List<Lab> centres, List<Lab> moved,
        List<string> refs, double merge, double minShare)
    {
        var lab = ReferencePixels(refs);
        var (refCentres, refShares) = Clustering.ClusterLab(lab, Enumerable.Repeat(1.0, lab.Count).ToArray(), Math.Max(centres.Count + 2, 14), merge, minShare);
        var paint = new List<Lab>();
        foreach (var m in moved)
        {
            var best = 0;
            var bestD = double.MaxValue;
            for (var j = 0; j < refCentres.Count; j++)
            {
                var r = refCentres[j];
                var d = Math.Sqrt(PaletteMatch.Sq(0.4 * (r.L - m.L)) + PaletteMatch.Sq(r.A - m.A) + PaletteMatch.Sq(r.B - m.B));
                if (d < bestD) { bestD = d; best = j; }
            }
            paint.Add(bestD < Match && PaletteMatch.HueDistance(refCentres[best], m) < Family ? refCentres[best] : m);
        }
        return (paint, refCentres, refShares);
    }

    // The views of a mv_plan.json (--project), from the object: camera forward and image right per view, in
    // .mesh space (the front faces +Z, Y up).
    private static readonly Dictionary<string, (Vector3 Forward, Vector3 Right)> ViewAxes = new()
    {
        ["front"] = (new Vector3(0, 0, -1), new Vector3(1, 0, 0)),
        ["left"] = (new Vector3(-1, 0, 0), new Vector3(0, 0, -1)),
        ["back"] = (new Vector3(0, 0, 1), new Vector3(-1, 0, 0)),
        ["right"] = (new Vector3(1, 0, 0), new Vector3(0, 0, 1)),
    };
    private const float ProjectMinFacing = 0.3f;

    // Each face's colour in the view its normal faces most, where the
    // view sees its sample points (registered by bounding box), the median of those on the object.
    private static (Lab[] Lab, bool[] Done, Dictionary<string, int> PerView) ProjectConcept(PolyMesh mesh, string planPath)
    {
        var plan = JsonNode.Parse(File.ReadAllText(planPath))!;
        var views = new Dictionary<string, (Image<Rgb24> Image, double X, double Y, double W, double H)>();
        foreach (var item in plan["items"]!.AsArray())
        {
            var outName = Path.GetFileName((string)item!["out"]!);
            var view = Path.GetFileNameWithoutExtension(outName).Replace("mv_", "");
            var file = Path.Combine(Path.GetDirectoryName(planPath)!, outName);
            if (!ViewAxes.ContainsKey(view) || !File.Exists(file)) continue;
            var dst = item["dst"]!.AsArray();
            views[view] = (Image.Load<Rgb24>(file), (double)dst[0]!, (double)dst[1]!, (double)dst[2]!, (double)dst[3]!);
        }
        var nf = mesh.FaceCount;
        var result = new Lab[nf];
        var done = new bool[nf];
        var perView = new Dictionary<string, int>();
        var tree = new RayTree(mesh);
        var corners = new List<Vector3>();
        var names = views.Keys.ToList();
        var loUp = mesh.Positions.Min(p => p.Y);
        var hiUp = mesh.Positions.Max(p => p.Y);
        var extent = names.ToDictionary(v => v, v => (mesh.Positions.Min(p => Vector3.Dot(p, ViewAxes[v].Right)), mesh.Positions.Max(p => Vector3.Dot(p, ViewAxes[v].Right))));
        var pts = new List<Vector3>();
        for (var f = 0; f < nf; f++)
        {
            // The face's centre, then its corners and its edges' middles pulled 0.6 toward it.
            var n = mesh.FaceNormal(f);
            var size = mesh.Size(f);
            corners.Clear();
            for (var k = 0; k < size; k++) corners.Add(mesh.Positions[mesh.V(f, k)]);
            var mid = mesh.FaceCentre(f);
            pts.Clear();
            pts.Add(mid);
            for (var k = 0; k < size; k++) pts.Add(mid + (corners[k] - mid) * 0.6f);
            for (var k = 0; k < size; k++) pts.Add(mid + ((corners[k] + corners[(k + 1) % size]) * 0.5f - mid) * 0.6f);
            foreach (var view in names.OrderByDescending(v => Vector3.Dot(n, -ViewAxes[v].Forward)))
            {
                var (fwd, right) = ViewAxes[view];
                if (Vector3.Dot(n, -fwd) < ProjectMinFacing) break;
                var (image, x0, y0, w, h) = views[view];
                var (loH, hiH) = extent[view];
                var got = new List<Lab>();
                foreach (var p in pts)
                {
                    if (tree.Hits(p + n * 1e-3f, -fwd, 10f)) continue;
                    var u = x0 + (Vector3.Dot(p, right) - loH) / Math.Max(hiH - loH, 1e-9) * w;
                    var v = y0 + (hiUp - p.Y) / Math.Max(hiUp - loUp, 1e-9) * h;
                    var xi = (int)Math.Clamp(u, 0, image.Width - 1);
                    var yi = (int)Math.Clamp(v, 0, image.Height - 1);
                    var px = image[xi, yi];
                    if (Math.Max(px.R, Math.Max(px.G, px.B)) > 24)
                        got.Add(Colour.SrgbToLab(px.R / 255.0, px.G / 255.0, px.B / 255.0));
                }
                if (got.Count < 3) continue;
                result[f] = new Lab(Clustering.Median(got.Select(g => g.L).ToArray()), Clustering.Median(got.Select(g => g.A).ToArray()),
                    Clustering.Median(got.Select(g => g.B).ToArray()));
                done[f] = true;
                perView[view] = perView.GetValueOrDefault(view) + 1;
                break;
            }
        }
        foreach (var v in views.Values) v.Image.Dispose();
        return (result, done, perView);
    }

    // Per face the faces sharing a vertex with it (positions welded at
    // 1e-5), itself included, sorted.
    public static int[][] VertexRing(PolyMesh mesh)
    {
        var id = new Dictionary<(long, long, long), int>();
        var vid = new int[mesh.Positions.Count];
        for (var i = 0; i < vid.Length; i++)
        {
            var p = mesh.Positions[i];
            var key = ((long)Math.Round(p.X / 1e-5), (long)Math.Round(p.Y / 1e-5), (long)Math.Round(p.Z / 1e-5));
            if (!id.TryGetValue(key, out var v)) id[key] = v = id.Count;
            vid[i] = v;
        }
        var ofVertex = new List<int>[id.Count];
        for (var f = 0; f < mesh.FaceCount; f++)
            for (int k = 0, size = mesh.Size(f); k < size; k++)
                (ofVertex[vid[mesh.V(f, k)]] ??= []).Add(f);
        var ring = new int[mesh.FaceCount][];
        var set = new SortedSet<int>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            set.Clear();
            for (int k = 0, size = mesh.Size(f); k < size; k++)
                foreach (var g in ofVertex[vid[mesh.V(f, k)]]) set.Add(g);
            ring[f] = set.ToArray();
        }
        return ring;
    }

    // ---- faces -> materials ----

    // The nearest material (reference colours, lightness weighted 0.6).
    public static int[] Classify(Lab[] colour, List<List<Lab>> refs)
    {
        var label = new int[colour.Length];
        for (var f = 0; f < colour.Length; f++)
        {
            var best = double.MaxValue;
            for (var m = 0; m < refs.Count; m++)
                foreach (var r in refs[m])
                {
                    var d = PaletteMatch.Sq(0.6 * (colour[f].L - r.L)) + PaletteMatch.Sq(colour[f].A - r.A) + PaletteMatch.Sq(colour[f].B - r.B);
                    if (d < best) { best = d; label[f] = m; }
                }
        }
        return label;
    }

    // Faces sharing an edge, per face, sorted.
    public static int[][] Neighbours(PolyMesh mesh, List<(int A, int B, List<int> Faces)> edges)
    {
        var sets = new SortedSet<int>[mesh.FaceCount];
        for (var f = 0; f < sets.Length; f++) sets[f] = [];
        foreach (var (_, _, faces) in edges)
            foreach (var f in faces)
                foreach (var g in faces)
                    if (g != f) sets[f].Add(g);
        return sets.Select(s => s.ToArray()).ToArray();
    }

    // `passes` majority passes, then patches under
    // minRegion faces take what borders them most. Returns the faces changed. With `size`, a face
    // counts that much toward its patch (a polygon: its triangles).
    public static int Smooth(int[] label, int[][] neighbours, int passes, int minRegion, int[]? size = null)
    {
        var start = (int[])label.Clone();
        for (var p = 0; p < passes; p++)
        {
            var next = (int[])label.Clone();
            for (var f = 0; f < label.Length; f++)
            {
                var nb = neighbours[f];
                if (nb.Length < 2) continue;
                var (top, n) = MostCommon(nb.Select(g => label[g]));
                var own = nb.Count(g => label[g] == label[f]);
                if (top != label[f] && n * 2 >= nb.Length && n > own + 1) next[f] = top;
            }
            Array.Copy(next, label, label.Length);
        }
        if (minRegion > 1)
            foreach (var (value, region, border) in Regions(label, neighbours))
                if ((size == null ? region.Count : region.Sum(f => size[f])) < minRegion && border.Count > 0)
                {
                    var (top, _) = MostCommon(border);
                    foreach (var f in region) label[f] = top;
                }
        return label.Where((l, i) => l != start[i]).Count();
    }

    // Counter.most_common(1): the most frequent, ties to the first seen.
    private static (int Value, int Count) MostCommon(IEnumerable<int> values)
    {
        var counts = new Dictionary<int, int>();
        var order = new List<int>();
        foreach (var v in values)
        {
            if (!counts.ContainsKey(v)) { counts[v] = 0; order.Add(v); }
            counts[v]++;
        }
        var best = order[0];
        foreach (var v in order)
            if (counts[v] > counts[best]) best = v;
        return (best, counts[best]);
    }

    // Connected patches of one label, found before any is changed, with the
    // labels across their border in the order the walk meets them.
    private static List<(int Value, List<int> Region, List<int> Border)> Regions(int[] label, int[][] neighbours)
    {
        var seen = new bool[label.Length];
        var result = new List<(int, List<int>, List<int>)>();
        for (var f0 = 0; f0 < label.Length; f0++)
        {
            if (seen[f0]) continue;
            var region = new List<int> { f0 };
            var stack = new List<int> { f0 };
            var border = new List<int>();
            seen[f0] = true;
            while (stack.Count > 0)
            {
                var f = stack[^1];
                stack.RemoveAt(stack.Count - 1);
                foreach (var g in neighbours[f])
                {
                    if (label[g] == label[f0])
                    {
                        if (seen[g]) continue;
                        seen[g] = true;
                        region.Add(g);
                        stack.Add(g);
                    }
                    else border.Add(label[g]);
                }
            }
            result.Add((label[f0], region, border));
        }
        return result;
    }

    // Each face's tone on its row, as the ramp gave its corners and the lock
    // read them back (the mean of its corners): per vertex the area-weighted centre u of the
    // materials of its faces on that row, darker in creases (cavity * featureShade), clipped to
    // 0.04..0.96. It only picks between the gradients of a split row (glow_orange: ember or fire).
    public static double[] FaceTones(PolyMesh mesh, List<(int A, int B, List<int> Faces)> edges, int[] label, List<string> rows,
        List<double> materialU, double[] area, double cavityStrength, double featureShade)
    {
        var nv = mesh.Positions.Count;
        var cav = SmoothVertex(Cavity(mesh, edges), edges, 1);
        var faceU = new double[mesh.FaceCount];
        foreach (var row in rows.Distinct())
        {
            var wsum = new double[nv];
            var centre = new double[nv];
            for (var f = 0; f < mesh.FaceCount; f++)
            {
                if (rows[label[f]] != row) continue;
                for (int k = 0, size = mesh.Size(f); k < size; k++)
                {
                    var v = mesh.V(f, k);
                    wsum[v] += area[f];
                    centre[v] += area[f] * materialU[label[f]];
                }
            }
            for (var f = 0; f < mesh.FaceCount; f++)
            {
                if (rows[label[f]] != row) continue;
                var u = 0.0;
                var size = mesh.Size(f);
                for (var k = 0; k < size; k++)
                {
                    var v = mesh.V(f, k);
                    var cv = centre[v] / Math.Max(wsum[v], 1e-12);
                    u += Math.Clamp(cv - cavityStrength * cav[v] * featureShade, 0.04, 0.96);
                }
                faceU[f] = u / size;
            }
        }
        return faceU;
    }

    // + in creases, - on ridges (the neighbours' centroid along the normal
    // over the mean edge length), scaled by its 95th percentile, -1..1.
    public static double[] Cavity(PolyMesh mesh, List<(int A, int B, List<int> Faces)> edges)
    {
        var nv = mesh.Positions.Count;
        var normals = Geometry.VertexNormals(mesh);
        var deg = new double[nv];
        var cen = new Vector3[nv];
        var lengths = new double[nv];
        foreach (var (a, b, _) in edges)
        {
            deg[a]++; deg[b]++;
            cen[a] += mesh.Positions[b];
            cen[b] += mesh.Positions[a];
            var l = Vector3.Distance(mesh.Positions[a], mesh.Positions[b]);
            lengths[a] += l; lengths[b] += l;
        }
        var c = new double[nv];
        for (var i = 0; i < nv; i++)
        {
            var d = Math.Max(deg[i], 1);
            var centroid = cen[i] / (float)d;
            c[i] = Vector3.Dot(centroid - mesh.Positions[i], normals[i]) / Math.Max(lengths[i] / d, 1e-6);
        }
        var scale = Clustering.Percentile(c.Select(Math.Abs), 95);
        if (scale == 0) scale = 1.0;
        return c.Select(v => Math.Clamp(v / scale, -1.0, 1.0)).ToArray();
    }

    private static double[] SmoothVertex(double[] values, List<(int A, int B, List<int> Faces)> edges, int passes, double keep = 0.5)
    {
        var nv = values.Length;
        var deg = new double[nv];
        foreach (var (a, b, _) in edges) { deg[a]++; deg[b]++; }
        for (var p = 0; p < passes; p++)
        {
            var acc = new double[nv];
            foreach (var (a, b, _) in edges) { acc[a] += values[b]; acc[b] += values[a]; }
            var next = (double[])values.Clone();
            for (var i = 0; i < nv; i++)
                if (deg[i] > 0) next[i] = values[i] * keep + acc[i] / deg[i] * (1 - keep);
            values = next;
        }
        return values;
    }
}
