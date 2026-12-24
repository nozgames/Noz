//
//  Hand-edited masters (README "Hand-edited masters"). There is no mark: an asset with
//  no recipe beside it is a hand-edited master. Its file on disk is the one the person edits; a tool
//  changes it only in place (InPlace.cs: the file read as it is, one change written, the rest kept).
//
//    - a worn item: its garment recipe `<item>.recipe` (and source `<item>.source`) while it is fitted
//    - a rigged body: its rig recipe `<mesh>.recipe` while it is rigged by `MeshConvert rig`
//    - any other asset (a converted prop, a sprite, a clip): there is no recipe, so it is a master
//      as soon as it exists
//
//  `MeshConvert accept <asset>` (also `garment accept`, `rig accept`) removes the traces of how it
//  was built: the recipe, the source, a mirror's record, cached checks (and `--work <folder>`, the
//  piece's work folder). Two refusals, both exit code 3 with nothing written:
//
//    - Master: a regenerating command (a build, a fit, a re-rig, a recipe edit that rebuilds) on an
//      asset without its recipe: there is nothing to make it from, and making it again would replace
//      the hand work.
//    - Exists: a generator (a conversion, a fresh fit from a model, a first rig onto another file, an
//      icon, a clip) onto a path that exists inside a project's `assets` folder (InAssets), without
//      its explicit replace option. Elsewhere (work folders) it writes over its own draft.
//

namespace MeshConvert;

// Refused on purpose: exit 3, nothing written.
public sealed class RefusedException(string message) : Exception(message);

public static class Master
{
    public const int Exit = 3;

    public const string InPlaceVerbs =
        "MeshConvert weights <mesh> set|assign|smooth|blend|mirror|copy|skin --where \"<selection>\" (a worn item also: garment reskin|weight|part <n> weights), " +
        "move <mesh> --where ... --move|--turn|--scale (garment part <n> move|turn|scale), gradient <mesh> <old>=<new> [--where], garment open <item> <Bones>, " +
        "garment mirror <item> <other side>, close <mesh> --part <n> (a C's gap bridged; garment close), rig weight assign|smooth|blend|mirror|copy on a body without its recipe, planar <mesh> (faces off their plane cut)";

    // A regenerating command on an asset without its recipe.
    public static string Message(string path, string command, string recipe)
    {
        var name = Path.GetFileName(path);
        return $"{Path.GetFullPath(path)} has no recipe ({recipe}): it is a hand-edited master, the file on disk is the one the person edits, " +
               $"so `{command}`, which would make it again from a recipe, a source or a model, is refused (nothing written). " +
               $"Change it in place, from the file as it is ({InPlaceVerbs}), or in the mesh editor. " +
               $"Read-only commands work as before. To make it again from a model on purpose (only when its owner asks; git keeps the hand work): " +
               $"a worn item: garment <static.mesh> <body.mesh> {name} --start-over 1; a body: rig <in.mesh> {name} --start-over 1.";
    }

    public static RefusedException Refused(string path, string command, string recipe) => new(Message(path, command, recipe));

    // Where masters live: inside a project's `assets` folder, a path segment `assets` whose parent
    // is a project root (it holds `editor.cfg`, the file the editor opens a project by; or a
    // `library` folder beside `assets`, the import's output). Temp and work folders are
    // drafts: a generator writes over its own earlier output there as before.
    public static bool InAssets(string path)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path))!);
        for (; dir != null; dir = dir.Parent)
        {
            if (!string.Equals(dir.Name, "assets", StringComparison.OrdinalIgnoreCase) || dir.Parent is not { } root) continue;
            if (File.Exists(Path.Combine(root.FullName, "editor.cfg")) || Directory.Exists(Path.Combine(root.FullName, "library"))) return true;
        }
        return false;
    }

    // A generator onto a path that exists under a project's assets: refused unless replaced on purpose (`option`).
    public static void Exists(string path, string command, bool replace, string option = "--replace 1")
    {
        if (replace || !File.Exists(path) || !InAssets(path)) return;
        throw new RefusedException($"{Path.GetFullPath(path)} exists: `{command}` would replace it with a new {command} result, and it may hold hand work (a file without a recipe beside it is a hand-edited master), so nothing was written. " +
                                   $"To replace it on purpose (only when its owner asks; git keeps the file as it was): {option}. To change it instead, edit it in place ({InPlaceVerbs}).");
    }

    // ---- accept: the traces of how an asset was built removed ----

    // The files beside `asset` that exist only to build it again or to re-check it.
    public static List<string> Traces(string asset)
    {
        var full = Path.GetFullPath(asset);
        var list = new List<string>();
        foreach (var ext in new[] { ".recipe", ".source", ".mirrored" })
            if (File.Exists(Path.ChangeExtension(full, ext))) list.Add(Path.ChangeExtension(full, ext));
        if (Directory.Exists(full + ".checks")) list.Add(full + ".checks");
        if (Directory.Exists(Path.ChangeExtension(full, ".checks"))) list.Add(Path.ChangeExtension(full, ".checks"));
        return list;
    }

    public static (long Bytes, int Files) Size(string folder)
    {
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
        return (files.Sum(f => new FileInfo(f).Length), files.Length);
    }
}
