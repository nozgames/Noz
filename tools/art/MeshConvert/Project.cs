//
//  What the tool knows of the game it works for: `art.cfg` in the project's root, beside editor.cfg,
//  in editor.cfg's own format. Every entry is optional; a command that can't do without one says
//  which is missing (Need). README "art.cfg" lists the entries with an example.
//
//  The root is the nearest folder with an art.cfg, up from the working directory; without one the
//  nearest with an editor.cfg; without that the same two up from the tool's own folder. Paths in the
//  file are from the root.
//

using System.Globalization;
using System.Numerics;
using NoZ;

namespace MeshConvert;

// One [character <id>]: who the game draws with a model, how big, and what its code adds to the file.
public sealed class ProjectCharacter
{
    public string Id = "", Name = "", Model = "";       // Model: from the root
    public float Height;                                // m, at rest; 0: as built
    public float Scale = 1;                             // drawn at this size against the model
    public float Speed;                                 // m/s, its run
    public bool Player;                                 // the measure of a line-up
    public string Aims = "";                            // the gun it holds at the shoulder as the first-person arms hold it
    public ProjectWeapon? Weapon;                       // put in the fist by the game's code
    public bool Weighed = true;                         // that weapon counts in `rig heft`
    public string Throws = "", CarriesHigh = "";        // props
    public string[] EmptyIn = [], Staged = [];          // clips with the thrown prop gone; props drawn in one stage of a fight only
    public Dictionary<string, float> Turns = [];        // clip -> degrees the game turns it a cycle, + to its left

    public string Short => Id[(Id.LastIndexOf('.') + 1)..];
    public float DrawnHeight => Height * Scale;
}

public sealed record ProjectWeapon(string Name, string Mesh, string Bone, Vector3 Offset);

// One [gun <name>]: what the game's code knows of a first-person gun beside its mesh.
public sealed class ProjectGun
{
    public string Name = "";
    public string Tube = "";                            // the ending of the clips whose support hand holds a round tube (a sleeve, a pump) and not a fore-end
    public float Relief;                                // m, the eye behind the sight in the aim; 0: no aim is looked at
    public float Converge;                              // m, where its shots meet the crosshair; 0: [arms] converge
    public (Vector3 Aim, Vector3 Front)? Optic;         // the fitted sight's own two points on the rail
    public List<(string Part, string Bone)> Mounted = [];                       // parts its mesh has no prop line for
    public List<(string Hold, string Part, string Bone)> Holds = [];            // a clip's ending -> the part worn in it ("" a prop of the gun; a bone: in the place of that bone's own)
    public List<(string In, string Bone)> Hidden = [];                          // a word in the clip's name ("" any other) -> the bone not drawn
}

public sealed class Project
{
    public const string FileName = "art.cfg";

    public string Root = "";
    public string? Path;                                // art.cfg, null without one
    public List<ProjectCharacter> Characters = [];
    public Dictionary<string, ProjectGun> Guns = new(StringComparer.Ordinal);
    private PropertySet _set = new();
    private readonly Dictionary<string, string?> _bodies = new(StringComparer.OrdinalIgnoreCase);

    // ---- which project ----

    // Set by a caller that knows it (a test); else found from the working directory, once a command.
    public static Project? Fixed;
    private static Project? _found;
    private static readonly Lock Gate = new();

    public static Project Current
    {
        get
        {
            if (Fixed != null) return Fixed;
            lock (Gate) return _found ??= Find();
        }
    }

    // A command starts: another folder or a changed file counts from here on.
    public static void Forget() { lock (Gate) _found = null; }

    public static Project Find()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            foreach (var name in new[] { FileName, "editor.cfg" })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                    if (File.Exists(System.IO.Path.Combine(dir.FullName, name))) return Load(dir.FullName);
        return new Project { Root = Directory.GetCurrentDirectory() };
    }

    public static Project Load(string root)
    {
        var project = new Project { Root = root };
        var path = System.IO.Path.Combine(root, FileName);
        if (!File.Exists(path)) return project;
        project.Path = path;
        project._set = PropertySet.LoadFile(path) ?? new PropertySet();
        foreach (var group in project._set.GetGroups())
        {
            if (group.StartsWith("character ", StringComparison.Ordinal)) project.Characters.Add(project.ReadCharacter(group));
            if (group.StartsWith("gun ", StringComparison.Ordinal)) { var gun = project.ReadGun(group); project.Guns[gun.Name] = gun; }
        }
        return project;
    }

    private ProjectCharacter ReadCharacter(string group)
    {
        var id = group["character ".Length..].Trim();
        var c = new ProjectCharacter
        {
            Id = id, Model = Text(group, "model"), Name = Text(group, "name"), Height = Number(group, "height", 0), Scale = Number(group, "scale", 1), Speed = Number(group, "speed", 0),
            Player = Yes(group, "player", false), Aims = Text(group, "aims"), Weighed = Yes(group, "weighed", true), Throws = Text(group, "throws"), CarriesHigh = Text(group, "carries_high"),
            EmptyIn = Words(group, "empty_in"), Staged = Words(group, "staged"),
        };
        if (c.Model.Length == 0) throw Bad(group, "model", "a character needs its .mesh");
        if (c.Name.Length == 0) c.Name = c.Short;
        var weapon = Words(group, "weapon");
        if (weapon.Length is not (0 or 3 or 6)) throw Bad(group, "weapon", "<name> <file.mesh> <bone> [x y z]");
        if (weapon.Length > 0) c.Weapon = new ProjectWeapon(weapon[0], weapon[1], weapon[2], weapon.Length == 6 ? Point(group, "weapon", weapon, 3) : Vector3.Zero);
        foreach (var turn in List(group, "turns"))
        {
            var words = turn.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 2) throw Bad(group, "turns", "<clip> <degrees a cycle>, ...");
            c.Turns[words[0]] = Float(group, "turns", words[1]);
        }
        return c;
    }

    private ProjectGun ReadGun(string group)
    {
        var gun = new ProjectGun { Name = group["gun ".Length..].Trim(), Tube = Text(group, "tube_hold"), Relief = Number(group, "eye_relief", 0), Converge = Number(group, "converge", 0) };
        var optic = Words(group, "optic");
        if (optic.Length is not (0 or 6)) throw Bad(group, "optic", "x y z of the rear point, x y z of the front one");
        if (optic.Length > 0) gun.Optic = (Point(group, "optic", optic, 0), Point(group, "optic", optic, 3));
        foreach (var part in List(group, "mounted"))
        {
            var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 2) throw Bad(group, "mounted", "<part> <bone>, ...");
            gun.Mounted.Add((words[0], words[1]));
        }
        foreach (var key in _set.GetKeys(group))
        {
            var words = Words(group, key);
            if (key.StartsWith("hold ", StringComparison.Ordinal))
            {
                if (words.Length is not (1 or 2)) throw Bad(group, key, "<part> [<bone it replaces>]");
                gun.Holds.Add((key["hold ".Length..].Trim(), words[0], words.Length > 1 ? words[1] : ""));
            }
            if (key == "hidden" || key.StartsWith("hidden ", StringComparison.Ordinal))
            {
                if (words.Length != 1) throw Bad(group, key, "<bone>");
                gun.Hidden.Add((key["hidden".Length..].Trim(), words[0]));
            }
        }
        // The one for any other clip last.
        gun.Hidden = [.. gun.Hidden.OrderBy(h => h.In.Length == 0)];
        return gun;
    }

    // ---- reading ----

    private string Where => Path ?? System.IO.Path.Combine(Root, FileName);

    private ArgumentException Bad(string group, string key, string what) => new($"{Where}: [{group}] {key}: {what}");

    public string Text(string group, string key, string otherwise = "") => _set.GetString(group, key, otherwise).Trim() is { Length: > 0 } text ? text : otherwise;

    // An entry a command can't do without.
    public string Need(string group, string key, string whatFor)
    {
        var text = Text(group, key);
        return text.Length > 0 ? text : throw new ArgumentException($"{whatFor}: {(Path == null ? $"no {FileName} in {Root} or above it" : Path + " says none")}; it is `{key} = ...` under [{group}] (tools/art/MeshConvert/README.md \"{FileName}\")");
    }

    public string[] Words(string group, string key) => Text(group, key).Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);

    public string[] List(string group, string key) => Text(group, key).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // The keys of a group that are entries, not a comment's line.
    public IEnumerable<string> Keys(string group) => _set.GetKeys(group).Where(k => !k.StartsWith('#') && !k.StartsWith("//", StringComparison.Ordinal));

    private bool Yes(string group, string key, bool otherwise) => Text(group, key) switch
    {
        "" => otherwise, "true" or "1" => true, "false" or "0" => false, var other => throw Bad(group, key, $"true or false, not {other}"),
    };

    public float Number(string group, string key, float otherwise) => Text(group, key) is { Length: > 0 } text ? Float(group, key, text) : otherwise;

    private float Float(string group, string key, string text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : throw Bad(group, key, $"{text} is not a number");

    private Vector3 Point(string group, string key, string[] words, int at) => new(Float(group, key, words[at]), Float(group, key, words[at + 1]), Float(group, key, words[at + 2]));

    // ---- paths ----

    public string At(string path) => System.IO.Path.GetFullPath(System.IO.Path.Combine(Root, path));

    public string Palette => System.IO.Path.Combine(Root, Text("paths", "palette", System.IO.Path.Combine("assets", "texture", "palette.palette")));

    // The colour match's rows; null: each of the palette's gradients is one (PaletteRows.OfPalette).
    public string? PaletteRows => Text("paths", "palette_rows") is { Length: > 0 } rows ? System.IO.Path.Combine(Root, rows) : null;

    public string Icons => System.IO.Path.Combine(Root, Text("paths", "icons", System.IO.Path.Combine("assets", "texture", "ui")));

    public string Arms(string whatFor) => At(Need("paths", "arms", whatFor));

    // ---- characters ----

    public ProjectCharacter? ById(string id) => Characters.Find(c => c.Id == id);

    // Whose model this file is, by its name (a draft elsewhere under the same name too).
    public ProjectCharacter? Of(string mesh) => Characters.Find(c => Same(c.Model, mesh));

    // Those drawn on a body: its own model, or a kit that wears it.
    public IEnumerable<ProjectCharacter> OnBody(string body) => Characters.Where(c => Same(c.Model, body) || BodyOf(c) is { } worn && Same(worn, body));

    private string? BodyOf(ProjectCharacter c)
    {
        lock (_bodies)
        {
            if (_bodies.TryGetValue(c.Model, out var body)) return body;
            var file = System.IO.Path.Combine(Root, c.Model);
            return _bodies[c.Model] = File.Exists(file) ? Garment.Worn.Read(file)?.BodyPath : null;
        }
    }

    private static bool Same(string a, string b) => string.Equals(System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);

    // ---- guns ----

    private static readonly ProjectGun Plain = new();

    public ProjectGun Gun(string name) => Guns.GetValueOrDefault(name) ?? Plain;

    public float Converge(string gun) => Gun(gun).Converge is > 0 and var own ? own : Number("arms", "converge", 17);
}
