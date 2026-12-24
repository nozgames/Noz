//
//  What a score tool judges, and at what size. A body that a kit wears is judged dressed, as the
//  game draws it: the kit beside it (a .mesh in the same folder whose parent is the body and that
//  has items) that comes first among art.cfg's characters, else the first by name; --bare 1 judges
//  the body alone. The drawn size and the run speed are the character's in art.cfg, else 1 and 0.
//

namespace MeshConvert.AutoRig;

public sealed class ScoreTarget
{
    public string Path = "";            // what is judged: the mesh named, or the kit that wears it
    public string Named = "";           // the mesh named
    public string Note = "";            // "on the kit guard.mesh (also ...); --bare 1 judges the body alone"
    public float Scale = 1;             // the size it is drawn at against the model
    public float Speed;                 // its character's run speed (m/s), 0 with none

    public static ScoreTarget Of(string path, bool bare = false, string? kit = null)
    {
        var target = new ScoreTarget { Path = path, Named = path };
        if (kit != null) { target.Path = kit; target.Note = $"on the kit {System.IO.Path.GetFileName(kit)}"; }
        else if (!bare && Garment.Worn.Read(path) == null)
        {
            var kits = KitsOf(path);
            if (kits.Count > 0)
            {
                var models = Project.Current.Characters.Select(c => System.IO.Path.GetFileName(c.Model)).ToList();
                var chosen = kits.OrderBy(k => models.IndexOf(System.IO.Path.GetFileName(k)) is var i and >= 0 ? i : int.MaxValue).ThenBy(k => k, StringComparer.Ordinal).First();
                target.Path = chosen;
                var others = kits.Where(k => k != chosen).Select(System.IO.Path.GetFileName).ToList();
                target.Note = $"on the kit {System.IO.Path.GetFileName(chosen)}{(others.Count > 0 ? $" (also {string.Join(", ", others)}: --kit <path>)" : "")}; --bare 1 judges the body alone";
            }
        }
        target.Scale = DrawScale(target.Path);
        target.Speed = RunSpeed(target.Path);
        // A body judged bare is still drawn at its kit's size.
        if (target.Scale == 1 && Garment.Worn.Read(path) == null)
            foreach (var worn in KitsOf(path))
                if (DrawScale(worn) is var s and not 1) { target.Scale = s; break; }
        return target;
    }

    // The kits beside a body: .mesh files in its folder whose parent is it and that hold items.
    public static List<string> KitsOf(string body)
    {
        var full = System.IO.Path.GetFullPath(body);
        var folder = System.IO.Path.GetDirectoryName(full) ?? ".";
        var kits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.mesh"))
        {
            if (string.Equals(System.IO.Path.GetFullPath(file), full, StringComparison.OrdinalIgnoreCase)) continue;
            Garment.Worn? worn;
            try { worn = Garment.Worn.Read(file); }
            catch (Exception e) when (e is InvalidDataException or IOException or NoZ.KdlException) { continue; }
            if (worn is { IsKit: true } && string.Equals(System.IO.Path.GetFullPath(worn.BodyPath), full, StringComparison.OrdinalIgnoreCase)) kits.Add(file);
        }
        return kits;
    }

    public static float RunSpeed(string path) => Project.Current.Of(path)?.Speed ?? 0;

    public static float DrawScale(string path) => Project.Current.Of(path)?.Scale ?? 1;
}
