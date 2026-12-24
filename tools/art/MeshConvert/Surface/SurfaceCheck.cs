//
//  `surface`: which looks each model gets, and what is reported of it (README "Every model's surface
//  checked"). A model is looked at everywhere the game draws it: a piece in the levels that place
//  it, a worn item on each kit that wears it, a gun in the player's hands and by itself. The
//  folders of a project's assets/ say what a model is: character, level, kit (pieces a level is
//  built of), weapon, prop, vfx; the first-person arms are the file art.cfg names.
//

using System.Text.Json.Nodes;
using MeshConvert.Arms;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert.Surface;

public sealed class SurfaceResult
{
    public Sight Sight = null!;
    public string Where = "";               // how it was looked at, in words
    public string File = "";                // relative to the project
    public SurfaceMesh Mesh => Sight.Mesh;
    public bool Drawn = true;               // false: no level places it, no kit wears it
    public List<int> Turned = [];           // faces
    public List<SeenPlace> Shows = [];      // holes and turned faces a player sees, worst first
    public float Worst => Shows.Where(s => !s.Sheet).Select(s => s.Pixels).DefaultIfEmpty().Max();
    public float WorstSheet => Shows.Where(s => s.Sheet).Select(s => s.Pixels).DefaultIfEmpty().Max();
    public int SameWay => Mesh.Doubled.Count(d => d.SameWay);
    public int BackToBack => Mesh.Doubled.Count(d => !d.SameWay);
    public int Faults => Mesh.Weld.Joined + Turned.Count + Mesh.Crowded.Count + Mesh.Flat.Count + Mesh.Doubled.Count;
    public bool Clean => Faults == 0 && Shows.Count == 0;
}

public sealed class SurfaceCheck
{
    public List<SurfaceResult> Results = [];
    public List<SurfaceLevel> Levels = [];
    public double Seconds;
    public Func<string, Sight> Sights = null!;

    // The `assets` folder a file is in (null: a draft elsewhere, looked at by itself).
    public static string? AssetsOf(string path)
    {
        for (var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)); dir != null; dir = System.IO.Path.GetDirectoryName(dir))
            if (System.IO.Path.GetFileName(dir) == "assets" && Directory.Exists(System.IO.Path.Combine(dir, "level"))) return dir;
        return null;
    }

    // look false: the edges and faces alone, no pictures (a tenth of the time).
    public static SurfaceCheck Run(IReadOnlyList<string> files, bool look, int cores)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var check = new SurfaceCheck();
        var options = new ParallelOptions { MaxDegreeOfParallelism = cores, TaskScheduler = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, cores).ConcurrentScheduler };
        var sights = new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Sight>>(StringComparer.OrdinalIgnoreCase);
        Sight Of(string path) => sights.GetOrAdd(System.IO.Path.GetFullPath(path), p => new(() => new Sight(SurfaceMesh.Read(p)))).Value;
        check.Sights = Of;
        var wanted = files.Select(System.IO.Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Parallel.ForEach(wanted, options, f => Of(f));

        // The kits of the project and what they wear; a kit asked for is its body and items.
        var assets = wanted.Select(AssetsOf).FirstOrDefault(a => a != null);
        var kits = new List<(string Path, Worn Worn)>();
        if (assets != null && Directory.Exists(System.IO.Path.Combine(assets, "character")))
            foreach (var file in Directory.EnumerateFiles(System.IO.Path.Combine(assets, "character"), "*.mesh", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                if (Worn.Read(file) is { IsKit: true } worn) kits.Add((System.IO.Path.GetFullPath(file), worn));
        foreach (var file in wanted.ToList())
            if (kits.Find(k => Same(k.Path, file)) is { Worn: { } worn })
                foreach (var part in worn.Items.Append(worn.BodyPath).Select(System.IO.Path.GetFullPath))
                    if (!wanted.Contains(part, StringComparer.OrdinalIgnoreCase)) wanted.Add(part);
        wanted.RemoveAll(f => Of(f).Mesh.File.Faces.Count == 0);
        var undrawn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var where = wanted.ToDictionary(f => f, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

        if (look)
        {
            var jobs = new List<Action>();
            var drawnBare = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in Project.Current.Characters) drawnBare.Add(System.IO.Path.GetFileNameWithoutExtension(c.Model));
            foreach (var (path, worn) in kits)
            {
                var worns = worn.Items.Append(worn.BodyPath).Select(System.IO.Path.GetFullPath).Where(where.ContainsKey).ToList();
                if (worns.Count == 0) continue;
                foreach (var file in worns) where[file].Add($"on {System.IO.Path.GetFileNameWithoutExtension(path)}");
                jobs.Add(() => SurfaceScenes.Character(path, Of, options));
            }
            var levels = assets == null ? [] : Directory.EnumerateFiles(System.IO.Path.Combine(assets, "level"), "*.level", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(l => (Path: l, Assets: SurfaceLevel.AssetsOf(l))).ToList();
            var byName = wanted.ToLookup(f => System.IO.Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase);
            var guns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var arms = assets == null ? "" : Project.Current.Text("paths", "arms") is { Length: > 0 } named ? Project.Current.At(named) : "";
            foreach (var file in wanted)
            {
                var mesh = Of(file).Mesh;
                var name = mesh.Name;
                var placed = levels.Where(l => l.Assets.Contains(name)).ToList();
                if (placed.Count > 0) where[file].Add("in " + string.Join(", ", placed.Select(l => System.IO.Path.GetFileNameWithoutExtension(l.Path))));
                if (arms.Length > 0 && Same(file, arms))
                {
                    where[file].Add("in the player's view");
                    foreach (var gun in ArmsScene.Guns(arms)) guns.Add(gun);
                    continue;
                }
                var folder = assets == null ? "" : System.IO.Path.GetRelativePath(assets, file).Replace('\\', '/').Split('/')[0];
                if (folder == "weapon" && File.Exists(arms) && System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(file)) == name && ArmsScene.Guns(arms).Contains(name))
                {
                    where[file].Add("in the player's view");
                    guns.Add(name);
                }
                var parent = Worn.Read(file);
                if (folder == "character" && (parent != null || !drawnBare.Contains(name)) && where[file].Count > 0) continue;
                if (placed.Count > 0 && folder is "kit" or "level") continue;
                if (parent == null && folder != "weapon" && mesh.File.Document.Node("bones") != null && MeshClip.Of(file).Count > 0)
                {
                    where[file].Add("in its clips");
                    jobs.Add(() => SurfaceScenes.Character(file, Of, options));
                    continue;
                }
                if (assets != null && (folder is "kit" or "level" || parent != null)) undrawn.Add(file);
                where[file].Add(folder is "kit" or "level" ? "in no level: by itself" : parent != null ? "worn by no kit: by itself" : "by itself");
                jobs.Add(() => SurfaceScenes.Alone(Of(file), (folder is "kit" or "level" or "prop" or "vfx" or "") && SurfaceScenes.Stands(mesh), options));
            }
            foreach (var gun in guns) jobs.Add(() => SurfaceScenes.Arms(arms, gun, Of, options));

            // Every level that places one asked for, its other pieces standing in the way as they do.
            var paths = assets == null ? null : Directory.EnumerateFiles(assets, "*.mesh", SearchOption.AllDirectories).GroupBy(f => System.IO.Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var triangles = new System.Collections.Concurrent.ConcurrentDictionary<Sight, Lazy<(List<(int, int, int)>, List<int>)>>();
            foreach (var (path, placed) in levels)
            {
                if (!placed.Any(a => byName.Contains(a))) continue;
                jobs.Add(() =>
                {
                    var level = SurfaceLevel.Look(path, a => paths!.TryGetValue(a, out var file) ? Of(file) : null, s => triangles.GetOrAdd(s, x => new(() => SurfaceScenes.Triangles(x.Mesh))).Value, options);
                    lock (check.Levels) check.Levels.Add(level);
                });
            }
            Parallel.ForEach(jobs, options, job => job());
        }

        var root = assets == null ? null : System.IO.Path.GetDirectoryName(assets);
        foreach (var file in wanted)
        {
            var sight = Of(file);
            sight.Settle();
            var mesh = sight.Mesh;
            check.Results.Add(new SurfaceResult
            {
                Sight = sight, Where = string.Join("; ", where[file]), File = (root == null ? file : System.IO.Path.GetRelativePath(root, file)).Replace('\\', '/'),
                Turned = [.. Enumerable.Range(0, mesh.Good.Length).Where(f => mesh.Good[f] && mesh.Turned(f) == true)],
                Shows = [.. sight.Places.Where(p => p.Pixels >= Sight.Least).OrderBy(p => p.Sheet)],
                Drawn = !undrawn.Contains(file),
            });
        }
        check.Results = [.. check.Results.OrderByDescending(r => r.Drawn).ThenByDescending(r => r.Worst).ThenByDescending(r => r.WorstSheet).ThenByDescending(r => r.Turned.Count).ThenByDescending(r => r.Faults).ThenBy(r => r.File, StringComparer.Ordinal)];
        check.Seconds = watch.Elapsed.TotalSeconds;
        return check;

        static bool Same(string a, string b) => string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    }

    // ---- the report ----

    public static string Describe(SurfaceResult r, SeenPlace place)
    {
        var mesh = r.Mesh;
        var what = place.Turned ? $"{place.Faces.Count} turned face{(place.Faces.Count == 1 ? "" : "s")} at {SurfaceMesh.P(place.At)}, {mesh.Gradient[place.Faces[0]]}"
            : place.Ring < 0 ? $"the inside, past what covers it, at {SurfaceMesh.P(place.At)}, {mesh.Gradient[place.Faces[0]]}"
            : FormattableString.Invariant($"{(place.Sheet ? "a one-sided sheet's back" : "a hole")} at {SurfaceMesh.P(place.At)}, {mesh.Rings[place.Ring].Edges.Count} edges, {mesh.Rings[place.Ring].Size.X * 100:0.#} x {mesh.Rings[place.Ring].Size.Y * 100:0.#} x {mesh.Rings[place.Ring].Size.Z * 100:0.#} cm, {mesh.Colour(mesh.Rings[place.Ring])}");
        return FormattableString.Invariant($"{place.Pixels:0} px: {what}; {place.From} ({place.Looks} looks)");
    }

    // One line a model.
    public static string Line(SurfaceResult r)
    {
        var mesh = r.Mesh;
        var parts = new List<string>();
        if (r.Shows.Count > 0) parts.Add(Describe(r, r.Shows[0]) + (r.Shows.Count > 1 ? $", and {r.Shows.Count - 1} more places" : ""));
        if (r.Turned.Count > 0 && !(r.Shows.Count > 0 && r.Shows[0].Turned && r.Shows[0].Faces.Count == r.Turned.Count)) parts.Add($"{r.Turned.Count} faces turned ({SurfaceMesh.P(mesh.Centre[r.Turned[0]])})");
        if (mesh.Shells.Count(s => s.Twisted) is var twisted and > 0) parts.Add($"{twisted} parts no winding fits");
        if (mesh.Weld.Joined > 0) parts.Add($"{mesh.Weld.Joined} twins to join");
        if (mesh.Crowded.Count > 0) parts.Add($"{mesh.Crowded.Count} edges with more than two faces ({SurfaceMesh.P(mesh.File.Positions[mesh.Crowded[0].A])})");
        if (mesh.Flat.Count > 0) parts.Add($"{mesh.Flat.Count} faces without area (line {mesh.File.FaceNodes[mesh.Flat[0]].Line})");
        if (r.SameWay > 0) parts.Add($"{r.SameWay} faces doubled ({SurfaceMesh.P(mesh.Centre[mesh.Doubled.First(d => d.SameWay).Other])})");
        if (r.BackToBack > 0) parts.Add($"{r.BackToBack} faces back to back ({SurfaceMesh.P(mesh.Centre[mesh.Doubled.First(d => !d.SameWay).Other])})");
        if (parts.Count == 0) parts.Add("clean");
        return $"{r.File}: {(r.Drawn ? "" : "(" + r.Where + ") ")}{string.Join("; ", parts)}";
    }

    public JsonObject Json()
    {
        static JsonArray At(System.Numerics.Vector3 p) => new(Math.Round(p.X, 4), Math.Round(p.Y, 4), Math.Round(p.Z, 4));
        return new JsonObject
        {
            ["models"] = Results.Count, ["seconds"] = Math.Round(Seconds, 1),
            ["shows"] = Results.Count(r => r.Drawn && r.Worst > 0), ["showsSheet"] = Results.Count(r => r.Drawn && r.WorstSheet > 0), ["withTwins"] = Results.Count(r => r.Mesh.Weld.Joined > 0), ["withTurned"] = Results.Count(r => r.Turned.Count > 0),
            ["withCrowded"] = Results.Count(r => r.Mesh.Crowded.Count > 0), ["withFlat"] = Results.Count(r => r.Mesh.Flat.Count > 0),
            ["withDoubled"] = Results.Count(r => r.SameWay > 0), ["withBackToBack"] = Results.Count(r => r.BackToBack > 0), ["clean"] = Results.Count(r => r.Clean),
            ["levels"] = new JsonArray([.. Levels.OrderBy(l => l.Name, StringComparer.Ordinal).Select(l => (JsonNode)new JsonObject { ["level"] = l.Name, ["eyes"] = l.Places, ["floor"] = l.Walked })]),
            ["meshes"] = new JsonArray([.. Results.Select(r => (JsonNode)new JsonObject
            {
                ["mesh"] = r.File, ["where"] = r.Where, ["drawn"] = r.Drawn, ["looks"] = r.Sight.Count, ["faces"] = r.Mesh.DrawnFaces, ["worstPixels"] = Math.Round(r.Worst), ["worstSheet"] = Math.Round(r.WorstSheet), ["twins"] = r.Mesh.Weld.Joined,
                ["rings"] = r.Mesh.Rings.Count, ["woundEdges"] = r.Mesh.Wound.Count, ["turned"] = r.Turned.Count, ["line"] = Line(r),
                ["shows"] = new JsonArray([.. r.Sight.Places.Where(p => MathF.Max(p.Pixels, p.UnderPixels) >= Sight.Least).Select(p => (JsonNode)new JsonObject
                {
                    ["turned"] = p.Turned, ["sheet"] = p.Sheet, ["pixels"] = Math.Round(p.Pixels), ["from"] = p.From, ["looks"] = p.Looks, ["at"] = At(p.At), ["underPixels"] = Math.Round(p.UnderPixels), ["ring"] = p.Ring,
                    ["edges"] = p.Ring < 0 ? 0 : r.Mesh.Rings[p.Ring].Edges.Count, ["size"] = p.Ring < 0 ? null : At(r.Mesh.Rings[p.Ring].Size), ["colour"] = r.Mesh.Gradient[p.Faces[0]], ["part"] = r.Mesh.File.Parts[p.Faces[0]],
                    ["face"] = p.Faces[0], ["faces"] = p.Faces.Count,
                })]),
                ["turnedFaces"] = Lines(r, r.Turned), ["flat"] = Lines(r, r.Mesh.Flat),
                ["crowded"] = new JsonArray([.. r.Mesh.Crowded.Select(c => (JsonNode)new JsonObject { ["a"] = c.A, ["b"] = c.B, ["faces"] = c.Faces, ["at"] = At(r.Mesh.File.Positions[c.A]) })]),
                ["doubled"] = new JsonArray([.. r.Mesh.Doubled.Select(d => (JsonNode)new JsonObject { ["face"] = d.Face, ["other"] = d.Other, ["sameWay"] = d.SameWay, ["at"] = At(r.Mesh.Centre[d.Other]), ["colours"] = $"{r.Mesh.Gradient[d.Face]} {r.Mesh.Gradient[d.Other]}" })]),
            })]),
        };
        static JsonArray Lines(SurfaceResult r, List<int> faces) => new([.. faces.Select(f => (JsonNode)new JsonObject { ["face"] = f, ["line"] = r.Mesh.File.FaceNodes[f].Line, ["at"] = At(r.Mesh.Centre[f]) })]);
    }
}
