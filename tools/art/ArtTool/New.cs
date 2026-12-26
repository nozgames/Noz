//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  new <name>: the start of a mesh that is not there yet. Out of another one, without some of its parts or with
//  only some of them: its bones or its parent, its clips, colours and weights are there from the first. Or empty, lit
//  as the approved ones are; empty like another one, on its bones if it has some, when all of that is left out. It is written at once, beside the one it comes from, and from there on an edit's.
//

using System.Text;
using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class New
{
    public static readonly Call Call = new("new",
        "Begins a mesh. From another one (from=zebra), without some of it (without=head,hoodie) or with only some of it (only=head): what is named as in an edit; its skeleton, clips, weights and colours come along. Without from= an empty one, shaded as the approved ones; with all of `from` left out (without=<its part>) an empty one like it, on its bones if it has some. "
        + "It is a file at once, beside the other one; `edit` goes on with it. Says which open edges are left, to be named in a `join`. Several names begin as many alike.",
        [
            new("name", ParamKind.List, "what it is to be called; several with commas (a face for every mood)", Main: true, Needed: true),
            new("from", ParamKind.Text, "the mesh it begins as"),
            new("without", ParamKind.List, "parts, bones, planes or gradients that are left out: head,plane:scarf*"),
            new("only", ParamKind.List, "nothing but these"),
            new("hold", ParamKind.List, "what it holds in the stead of what `from` does, by the prop's name: hold=face:okapi_calm (that mesh first)"),
            new("in", ParamKind.Text, "the folder, when it is not that of `from`"),
            new("replace", ParamKind.Flag, "begins it once more over one of that name, as long as that is in no commit: with then=[\"edit mesh=okapi do=okapi.steps\"] a whole try from its start"),
            new("picture", ParamKind.Flag, "false: words only"),
            Then.Param,
            new("out", ParamKind.Text, "the .png to write"),
        ], Run);

    // One that is there already is only begun anew where nobody else can have it yet, and when that is asked for.
    private static void Free(Game game, Args args, string there)
    {
        var said = $"there is a {Path.GetFileNameWithoutExtension(there)} already: {game.Short(there)}";
        if (!args.Flag("replace")) throw new ArtException($"{said}. `edit` changes it; replace=on begins it once more");
        if (Studio.Git(Path.GetDirectoryName(there)!, "log", "-1", "--all", "--format=%h", "--", Path.GetFileName(there)) is not (0, var log, _) || log.Trim().Length > 0)
            throw new ArtException($"{said}, and it is committed: replace= is for one that is in no commit yet; `edit` changes it");
    }

    private static Answer Run(Studio studio, Args args)
    {
        var game = studio.Game;
        var names = args.List("name");
        foreach (var name in names)
        {
            if (name.Length == 0 || name.IndexOfAny([.. Path.GetInvalidFileNameChars(), ' ', '.', '@', ':', '*']) >= 0) throw new ArtException($"`{name}` is no name for a mesh: letters, digits and _");
            if (game.Source(name, MeshFile.Extension) is { } there) Free(game, args, there);
        }
        var (without, only) = (args.List("without"), args.List("only"));
        if (without.Length > 0 && only.Length > 0) throw new ArtException("without= or only=, not both");
        var text = new StringBuilder();
        string made, folder, meta = "";
        var middle = 0f;                                              // of an empty one: that of the mesh it is made from
        MeshFile? mesh = null;
        List<HashSet<System.Numerics.Vector3>> before = [];           // its open edges as they were
        if (args.Text("from") is { Length: > 0 } from)
        {
            var model = studio.Model(from, args.From);
            var (path, revision) = studio.Split(from, args.From);
            folder = Path.GetDirectoryName(path)!;
            if (File.Exists(path + ".meta")) meta = File.ReadAllText(path + ".meta");
            var source = MeshFile.Parse(revision == null ? File.ReadAllText(studio.Drafts.Of(path).Current) : model.Source.Write(), path);
            if (source.FaceCount == 0) throw new ArtException($"{from} has no surface of its own{(source.IsKit ? ", it wears items: name one of them, or its body" : "")}");
            var work = new Steps(source, game.Palette(model.Source.Palette), model.Source.Bones);
            // All that is wrong at once.
            var chosen = new List<(string Name, bool[] Faces)>();
            var wrong = new List<string>();
            foreach (var one in without.Concat(only))
                try { chosen.Add((one, work.Meant(one))); }
                // Its own name is all of it, also where its part has another one.
                catch (ArtException) when (one.Equals(Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)) { chosen.Add((one, [.. Enumerable.Repeat(true, source.FaceCount)])); }
                catch (ArtException e) { wrong.Add(e.Message); }
            if (wrong.Count > 0) throw new ArtException(string.Join('\n', wrong));
            if (chosen.Count > 0)
            {
                int[] gone = [.. Enumerable.Range(0, source.FaceCount).Where(f => chosen.Exists(c => c.Faces[f]) == (only.Length == 0))];
                if (gone.Length == source.FaceCount)
                {
                    if (source.Parent != null) throw new ArtException($"nothing of it would be left but what {Path.GetFileNameWithoutExtension(source.Parent)} has: an empty one on its bones is from={Path.GetFileNameWithoutExtension(source.Parent)}");
                    work.Mesh = Emptied(source);
                    middle = MeshMiddle.Of(source.Vertices);
                }
                else if (gone.Length > 0) { work.Do("delete faces:" + string.Join(',', gone)); work.Finish(); }
                text.Append(gone.Length == source.FaceCount ? $"empty, with the palette {source.Palette} of {from}{Shading(work.Mesh)}{(source.IsRigged ? ", its bones and clips" : "")}\n" : $"left out {Steps.Of(gone.Length, "faces")} of {source.FaceCount}\n");
            }
            // A bone for what swings that is left out by its name goes as well, where nothing else hangs on it, turns it or names it.
            string[] swings = [.. work.Mesh.Bones.Concat(work.Mesh.OwnBones).Select(b => MeshWhole.LastOf(b.Name)).Distinct().Reverse().Where(b => !Skin.IsPerson(b) && without.Any(w => (w.StartsWith("bone:", StringComparison.OrdinalIgnoreCase) ? w[5..] : w) is var name && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(name, b, false)))];
            var away = new List<string>();
            foreach (var bone in swings)
            {
                var bare = new Steps(work.Mesh, game.Palette(model.Source.Palette), model.Source.Bones) { Swings = model.Source.Parent != null ? model.Source.Swing : null, Uses = (b, going) => BoneUse.Of(game, path, source, b, going) };
                try { bare.Do("delete bone " + bone); bare.Finish(); }
                catch (ArtException) { continue; }
                work.Mesh = bare.Mesh;
                away.Add(bone);
            }
            if (away.Count > 0) text.Append($"and the {(away.Count > 1 ? "bones" : "bone")} {Look.Few([.. away], 20)}, on which nothing else hung\n");
            foreach (var one in args.List("hold"))
            {
                var colon = one.IndexOf(':');
                if (colon <= 0 || work.Mesh.Props.FindIndex(p => p.Name == one[..colon]) is not (>= 0 and var at))
                    throw new ArtException($"hold={one}: prop:mesh, and {from} {(work.Mesh.Props.Count > 0 ? $"holds {string.Join(", ", work.Mesh.Props.Select(p => $"{p.Name} ({Path.GetFileNameWithoutExtension(p.Path)})"))}" : "holds nothing of its own")}");
                var held = studio.Split(one[(colon + 1)..], args.From).Path;
                var file = Path.GetRelativePath(folder, held).Replace('\\', '/');
                work.Mesh = work.Mesh.Copy();
                work.Mesh.Props = [.. work.Mesh.Props];
                var prop = work.Mesh.Props[at];
                work.Mesh.Props[at] = new MeshProp { Name = prop.Name, Path = file, Bone = prop.Bone, Socket = prop.Socket, Clip = prop.Clip, Position = prop.Position, Rotation = prop.Rotation, Scale = prop.Scale };
                text.Append($"holds {file} as {prop.Name}\n");
            }
            var others = work.Mesh.Props.Where(p => !args.List("hold").Any(h => h.StartsWith(p.Name + ":", StringComparison.Ordinal))).ToArray();
            if (others.Length > 0) text.Append($"it holds what {from} does: {string.Join(", ", others.Select(p => $"{p.Name} ({Path.GetFileNameWithoutExtension(p.Path)})"))}; its own: hold=<prop>:<mesh>\n");
            before = [.. Rim.Of(source).Where(r => r.Closed).Select(r => r.Vertices.Select(v => source.Vertices[v]).ToHashSet())];
            mesh = work.Mesh;
            made = mesh.Write();
        }
        else
        {
            if (without.Length + only.Length > 0) throw new ArtException("without= and only= need from=, the mesh it begins as");
            // As the game's others without bones have it.
            var meshes = game.Meshes().ToArray();
            folder = args.Has("in") ? "" : meshes.GroupBy(f => Path.GetDirectoryName(f)!).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? throw new ArtException("this game has no meshes yet: say the folder, in=assets/props");
            var beside = args.Text("in") is { } at ? meshes.Where(f => MeshFile.SamePath(Path.GetDirectoryName(f)!, Path.GetFullPath(Path.Combine(game.Root, at)))).ToArray() : [];
            var palette = (beside.Length > 0 ? beside : meshes).Take(12).Select(f => KdlDocument.Parse(File.ReadAllText(f), f).Node("palette")).Where(n => n != null).GroupBy(n => n!.GetString(0)).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault()
                ?? throw new ArtException("no mesh of this game names a palette: begin from one, from=");
            // Lit as the accepted ones are, else as most of those it lies beside: planes that the light goes over softly look like another game's.
            var near = beside.Length > 0 ? beside : meshes;
            var approved = Approved.Kinds(game).Values.SelectMany(k => k).Where(n => !n.Contains(':')).Select(n => game.Source(n, MeshFile.Extension)).OfType<string>().Distinct().ToArray();
            var like = (approved.Intersect(beside).ToArray() is { Length: > 0 } there ? there : approved.Length > 0 ? approved : [.. near.Take(12)]).Select(Read).OfType<MeshFile>().Where(m => m.FaceCount > 0)
                .GroupBy(m => (m.IslandNormals, SmoothAngle: AngleOf(m), m.OwnShading)).OrderByDescending(g => g.Count()).FirstOrDefault();
            var empty = new MeshFile { Palette = palette, IslandNormals = like?.Key.IslandNormals, SmoothAngle = like?.Key.SmoothAngle, OwnShading = like?.Key.OwnShading ?? false };
            made = empty.Write();
            text.Append($"empty, colours of the palette {palette}{(Shading(empty) is { Length: > 0 } shading ? $"{shading} as {Look.Few([.. like!.Select(m => Path.GetFileNameWithoutExtension(m.File))], 3)}" : "")}\n");
        }
        if (args.Text("in") is { } where)
        {
            folder = Path.GetFullPath(Path.Combine(game.Root, where));
            if (!Directory.Exists(folder)) throw new ArtException($"there is no folder {where}");
        }
        // `from` may lie outside of the game's folders, where no name finds the new one: from here on by its file.
        string[] paths = [.. names.Select(n => Path.Combine(folder, n + MeshFile.Extension))];
        foreach (var there in paths.Where(File.Exists)) Free(game, args, there);
        foreach (var path in paths)
        {
            // What it names relative to its folder (its parent, clips, props) goes with it only there.
            if (mesh != null && !MeshFile.SamePath(folder, Path.GetDirectoryName(mesh.File)!)) throw new ArtException($"in= is for an empty one: {Path.GetFileName(mesh.File)} names its parent and clips from its own folder");
            if (File.Exists(path)) studio.Drafts.Of(path).Drop();
            File.WriteAllText(path, made);
            // How it is imported comes along, but not its place on the editor's table.
            if (meta.Length > 0) File.WriteAllText(path + ".meta", string.Join('\n', meta.ReplaceLineEndings("\n").Split('\n').Where(l => !l.StartsWith("position", StringComparison.Ordinal))));
            studio.Drafts.Of(path).New(made, middle);
            studio.Drafts.Saved(path);
        }
        text.Insert(0, $"{string.Join(", ", paths.Select(game.Short))}: new\n");
        var ready = $"ready {game.Again(paths[0], Path.GetFileNameWithoutExtension(paths[0]))}";
        if (mesh is null or { FaceCount: 0 }) return new Answer { Text = text.Append($"`edit` makes its form: tube, corners and planes; at the end `{ready}`").ToString() };

        var rims = Rim.Of(mesh).Where(r => r.Closed && r.Vertices.Length > 2 && !(r.Vertices.Select(v => mesh.Vertices[v]).ToArray() is var its && before.Exists(b => b.IsSupersetOf(its)))).OrderByDescending(r => r.Vertices.Length).ToArray();
        text.Append($"it is finished when `{ready}` says so: what is still open, each with its step\n");
        if (rims.Length > 0)
        {
            text.Append("open edges now, each with the words that name the faces at it:\n");
            foreach (var rim in rims.Take(8))
            {
                var box = Box.Empty;
                foreach (var v in rim.Vertices) box = box.With(mesh.Vertices[v]);
                text.Append(FormattableString.Invariant($"- {Where.Of(mesh, rim.Vertices)}: {rim.Vertices.Length} corners, near:{box.Middle.X:0.###},{box.Middle.Y:0.###},{box.Middle.Z:0.###},{box.Size.Length() * 0.5f + 0.005f:0.###}\n"));
            }
            if (rims.Length > 8) text.Append($"- and {rims.Length - 8} more\n");
        }
        if (args.Has("picture") && !args.Flag("picture")) return new Answer { Text = text.ToString().TrimEnd() };
        var seen = Look.Run(studio, args.Only("size", "light", "out").With("mesh", new JsonArray(paths[0])));
        seen.Text = text + seen.Text;
        return seen;
    }

    // What it is, without its surface.
    private static MeshFile Emptied(MeshFile mesh)
    {
        var bare = mesh.Copy();
        (bare.SmoothAngle, bare.IslandNormals) = (AngleOf(mesh), mesh.IslandNormals ?? mesh.Groups.FirstOrDefault(g => g.Faces.Count > 0)?.IslandNormals);
        (bare.Vertices, bare.VertexLines, bare.Weights, bare.VertexNames, bare.Groups, bare.SharpEdges) = ([], [], [], [], [], []);
        return bare;
    }

    private static float? AngleOf(MeshFile mesh) => mesh.SmoothAngle ?? mesh.Groups.FirstOrDefault(g => g.Faces.Count > 0)?.SmoothAngle;

    private static string Shading(MeshFile mesh) =>
        (mesh.IslandNormals is { } island ? FormattableString.Invariant($", island_normals={island:0.##}") : "") + (mesh.SmoothAngle is { } angle ? FormattableString.Invariant($", smooth_angle={angle:0.##}") : "") + (mesh.OwnShading ? ", shading=own" : "");

    private static MeshFile? Read(string file)
    {
        try { return MeshFile.Load(file); }
        catch (Exception e) when (e is KdlException or InvalidDataException or IOException) { return null; }
    }
}
