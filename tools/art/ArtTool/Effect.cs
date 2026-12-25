//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .vfx3d as it plays in the game: made in memory from its text, on the game's ground and in its
//  light, on its owner, seen as the game's camera sees it. art.cfg says how, for all effects and for
//  those of a name; a call can say otherwise:
//
//      [vfx]
//      seen = own, 12, 35/20           from where: the owner's own eyes, or metres away / degrees down / degrees round
//      guide = docs/effects.md         the game's style guide, its palette and the limits of its groups (Style)
//      shapes = any                    a game whose shapes needn't be plain silhouettes
//      fov = 74                        the game camera's, degrees from top to bottom
//      ground = #7FA05A                a colour, a mesh, or an object of the level by its name
//      owner = zebra:idle              whose it is: it stands beside it and is its measure. Several meshes make one
//      eye = 1.62                      how high the owner's eyes are
//      [vfx shot_*]
//      group = own shot                which of the guide's groups it is in: seen from where that is, held to its limits
//      at = 0,1.2,0.4                  where on its owner it plays (front +Z)
//      up = 0,0,1                      where its +Y goes
//      travel = 8,0.4                  metres a second along that way, and for how long
//      tint = #FFDE70                  what the game colours it with
//

using System.Globalization;
using System.Numerics;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

// From where it is seen. Yaw: round the owner from its front.
public sealed record Seen(string Name, float Distance, float Pitch, float Yaw)
{
    public bool Own => Distance <= 0f;
}

public sealed class Setting
{
    public const int GameWidth = 1920, GameHeight = 1080;
    public readonly int Width = GameWidth, Height = GameHeight;

    public static readonly Param[] Params =
    [
        new("seen", ParamKind.List, "an effect: from where, `own` (the owner's eyes) or metres/degrees down/degrees round as 12 or 40/64 (default: art.cfg [vfx])"),
        new("owner", ParamKind.Text, "an effect: whose it is, a mesh or `zebra:idle`, `none`"),
        new("ground", ParamKind.Text, "an effect: what it plays on, a colour as #7FA05A, a mesh, or an object of the level by its name"),
        new("at", ParamKind.Text, "an effect: where on its owner it plays, x,y,z in metres, front +Z"),
        new("up", ParamKind.Text, "an effect: where its +Y goes, x,y,z: 0,0,1 for a shot forward"),
        new("travel", ParamKind.Text, "an effect: it moves along that way, metres a second and for how many seconds, as 8,0.5"),
        new("tint", ParamKind.Text, "an effect: the colour the game plays it with, as #FFDE70"),
    ];

    public readonly Seen[] From;
    public readonly float Fov, Eye, Speed, For;
    public readonly Vector3 At, Up;
    public readonly Vector4 Tint = Vector4.One;
    public readonly Surface[] Owner;
    public readonly string OwnerName;
    public readonly Surface[] Ground;
    public readonly Vector3 Middle;                     // what the camera looks at
    public readonly List<string> Notes = [];
    public readonly Style? Style;                       // the game's guide
    public readonly string Group;
    public readonly GroupRow[] Rows;                    // the group's, in the guide
    public readonly bool Plain;
    public readonly bool Placed;                        // it is known where on its owner it plays

    // What art.cfg says of an effect; a section of its own before what is said for all.
    public static string? Own(PropertySet art, string effect, string key) =>
        art.GetGroups().Where(g => g.StartsWith("vfx ", StringComparison.OrdinalIgnoreCase) && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(g[4..].Trim(), effect))
            .Where(g => art.HasKey(g, key)).Select(g => art.GetString(g, key, "")).FirstOrDefault();

    // like: seen as this moment of the game was, from as far and in a picture as large.
    public Setting(Studio studio, string effect, Args args, Filmed? like = null)
    {
        if (like != null) (Width, Height) = (like.Width, like.Height);
        var art = studio.Game.Art;
        string Said(string key, string otherwise) =>
            args.Text(key) is { Length: > 0 } given ? given : Own(art, effect, key) ?? art.GetString("vfx", key, otherwise);
        float Number(string key, float otherwise) => Said(key, "") is { Length: > 0 } text ? Text.Number(text, out var n) ? n : throw new ArtException($"{key}: `{text}` is not a number") : otherwise;

        var view = args.List("view") is { Length: > 0 } views ? View.Parse(views[0].Replace('/', ',')) : (View?)null;
        Style = Style.Of(studio.Game);
        Group = Own(art, effect, "group") ?? "";
        Rows = Style?.RowsOf(Group) ?? [];
        Plain = !Said("shapes", "plain").Equals("any", StringComparison.OrdinalIgnoreCase);
        From = PlacesOf(Said("seen", "12"));
        // Its group says from where it is judged; the angle is that of the nearest place art.cfg knows.
        var places = like != null ? [.. like.Films.Select(f => f.Seen).Where(s => !float.IsNaN(s.Distance)).Select(s => (s.Name, s.Distance)).Take(4)]
            : !args.Has("seen") && Own(art, effect, "seen") == null ? Rows.SelectMany(r => r.Seen).DistinctBy(s => s.Distance).ToArray() : [];
        if (places.Length > 0)
            From = [.. places.Select(p => p.Distance <= 0f ? SeenOf("own", view)
                : From.Where(f => !f.Own).DefaultIfEmpty(SeenOf("12", view)).MinBy(f => MathF.Abs(f.Distance - p.Distance))! with { Name = FormattableString.Invariant($"{p.Distance:0.##} m"), Distance = p.Distance })];
        Seen[] PlacesOf(string text) => [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => SeenOf(s, view))];
        if (From.Length > 4) throw new ArtException("seen from four places at most");
        if (!art.HasGroup("vfx") && !args.Has("seen")) Notes.Add("art.cfg has no [vfx]: seen from 12 m on a plain ground, alone");
        Fov = Math.Clamp(Number("fov", 60f), 5f, 150f);
        Eye = Number("eye", 1.62f);
        (At, Up) = (Vector(Said("at", "0,0,0"), "at"), Vector(Said("up", "0,1,0"), "up"));
        Placed = args.Has("at") || Own(art, effect, "at") != null || Said("owner", "none") == "none";
        if (Up.LengthSquared() < 1e-6f) throw new ArtException("up: 0,0,0 is no direction");
        Up = Vector3.Normalize(Up);
        if (Said("travel", "") is { Length: > 0 } travel)
        {
            var parts = travel.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length > 2 || !Text.Number(parts[0], out Speed) || !(parts.Length < 2 ? "0.5" : parts[1]).Equals("0") && !Text.Number(parts.Length < 2 ? "0.5" : parts[1], out For)) throw new ArtException($"travel: `{travel}` is not metres a second, seconds");
        }
        if (Said("tint", "") is { Length: > 0 } tint) Tint = ColourOf(tint) ?? throw new ArtException($"tint: `{tint}` is no colour as #FFDE70");

        OwnerName = Said("owner", "none");
        Owner = OwnerName == "none" ? [] : [.. OwnerName.Split([',', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(o => Standing(studio, o, args.From))];
        var box = Box.Empty;
        foreach (var p in Stage.PointsOf(Owner)) box = box.With(p);
        Middle = box.IsEmpty ? At + new Vector3(0f, 0.3f, 0f) : (box.Middle + At) * 0.5f;
        Ground = GroundOf(studio, Said("ground", "#7F8A78"), args);
    }

    private static Seen SeenOf(string text, View? view)
    {
        if (text.Equals("own", StringComparison.OrdinalIgnoreCase)) return new Seen("own view", 0f, 0f, 0f);
        var parts = text.Split('/');
        var numbers = new float[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!Text.Number(i == 0 ? parts[i].TrimEnd('m', ' ') : parts[i], out numbers[i])) throw new ArtException($"seen: `{text}` is not `own` or metres/degrees down/degrees round");
        if (numbers[0] <= 0f) throw new ArtException($"seen: `{text}` is no distance");
        return new Seen(FormattableString.Invariant($"{numbers[0]:0.##} m"), numbers[0], view?.Pitch ?? (numbers.Length > 1 ? numbers[1] : 8f), view?.Yaw ?? (numbers.Length > 2 ? numbers[2] : -60f));
    }

    private static Vector3 Vector(string text, string name)
    {
        var parts = text.Split(',');
        return parts.Length == 3 && Text.Number(parts[0], out var x) && Text.Number(parts[1], out var y) && Text.Number(parts[2], out var z) ? new Vector3(x, y, z) : throw new ArtException($"{name}: `{text}` is not x,y,z");
    }

    public static Vector4? ColourOf(string text) =>
        text.Length == 7 && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? new Vector4((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1f) : null;

    // A mesh, at rest or as a clip begins, its front at +Z.
    private static IEnumerable<Surface> Standing(Studio studio, string name, string from)
    {
        var colon = name.LastIndexOf(':');
        var model = studio.Model(colon > 1 ? name[..colon] : name, from);
        var turn = Matrix4x4.CreateRotationY(-model.Yaw * (MathF.PI / 180f));
        return model.Pose(colon > 1 ? name[(colon + 1)..] : null).Select(s => s with { Vertices = Model.Moved(s.Vertices, turn) });
    }

    private static Surface[] GroundOf(Studio studio, string ground, Args args)
    {
        if (ColourOf(ground) is { } colour)
        {
            const float Far = 300f;
            return [new Surface("ground", [.. new[] { (-Far, Far), (Far, Far), (Far, -Far), (-Far, -Far) }.Select(p => new MeshVertex3D(new Vector3(p.Item1, 0f, p.Item2), Vector3.UnitY, Vector4.Zero, default, colour))], [0, 1, 2, 0, 2, 3], "", null)];
        }
        if (studio.Game.LevelOf(args.Text("light"))?.All.FirstOrDefault(o => o.Kind == LevelObjectKind.Mesh && o.Name.Equals(ground, StringComparison.OrdinalIgnoreCase)) is { } piece)
            return [.. studio.Model(piece.Asset, args.From).Pose().Select(s => s with { Vertices = Model.Moved(s.Vertices, piece.Matrix) })];
        return [.. studio.Model(ground, args.From).Pose()];
    }

    public GameView ViewOf(Seen seen)
    {
        if (seen.Own) return new GameView(new Vector3(0f, Eye, 0f), Vector3.UnitZ, Fov, Width, Height);
        var toEye = new Viewpoint(default, seen.Yaw, seen.Pitch, 1f).ToEye;
        return new GameView(Middle + toEye * seen.Distance, -toEye, Fov, Width, Height);
    }

    // Where it is after so many seconds: +Y along its way, +Z up where that lies flat.
    public Matrix4x4 Place(float time)
    {
        var z = MathF.Abs(Up.Y) < 0.7f ? Vector3.UnitY : Vector3.UnitZ;
        z = Vector3.Normalize(z - Up * Vector3.Dot(z, Up));
        var x = Vector3.Cross(Up, z);
        var at = At + Up * (Speed * MathF.Min(time, For));
        return new Matrix4x4(x.X, x.Y, x.Z, 0f, Up.X, Up.Y, Up.Z, 0f, z.X, z.Y, z.Z, 0f, at.X, at.Y, at.Z, 1f);
    }
}

public sealed class Effect : Shown, ISource
{
    private const float Longest = 12f, Looped = 2f;

    public readonly string Text, File;
    public readonly Vfx3D Asset;
    public readonly Vfx3DSource Source;
    public readonly Setting Setting;
    private readonly Player _player;

    string ISource.Name => Name;
    public float Yaw => 0f;
    public Course Course { get; } = new();

    public Effect(Studio studio, string name, string file, string text, Args args, Filmed? like = null)
    {
        (Name, File, Text, _player) = (name, file, text, studio.Player);
        Stem = Path.GetFileNameWithoutExtension(file);
        var errors = new List<Vfx3DDiagnostic>();
        Source = Vfx3DSource.Parse(text, errors);
        if (errors.Count > 0) throw new ArtException($"{name} is no valid effect:\n- {string.Join("\n- ", errors.Take(8))}{(errors.Count > 8 ? $"\nand {errors.Count - 8} more" : "")}");
        _ = studio.Host;                                // knows what an effect is
        Asset = Source.Bake().ToAsset(Path.GetFileNameWithoutExtension(file));
        Asset.ResolveAssets(_ => null, n => MeshOf(studio, n));
        if (Asset.Textures.Length > 0) Notes.Add($"drawn without its texture {string.Join(", ", Asset.Textures)}");
        if (Asset.MissingAssets().Where(m => m.StartsWith("mesh/", StringComparison.Ordinal)).ToArray() is { Length: > 0 } missing) Notes.Add($"not there: {string.Join(", ", missing)}");
        Setting = new Setting(studio, Path.GetFileNameWithoutExtension(file), args, like);
        (Width, Height, Style, Group, Rows) = (Setting.Width, Setting.Height, Setting.Style, Setting.Group, Setting.Rows);
        Notes.AddRange(Setting.Notes);

        Endless = Asset.Loops && Setting.For <= 0f;
        var world = _player.At(this, 0);
        var step = 0;
        while (step < (Endless ? Looped : Longest) / Step && (step == 0 || Endless || world.InstanceCount + world.ParticleCount + world.TrailCount > 0)) world = _player.At(this, ++step);
        Steps = step;
        Dropped = world.DroppedParticles + world.DroppedPlays + world.DroppedTrails;
        if (Endless) Notes.Add($"it plays until it is stopped: its first {Looped:0} s");
        else if (Steps >= Longest / Step) Notes.Add($"not over after {Longest:0} s");
        Course.Length = Steps * Step;
    }

    private Mesh? MeshOf(Studio studio, string name)
    {
        if (studio.Game.Source(name, MeshFile.Extension) is not { } path) return null;
        var surface = studio.Made(path, null).Pose()[0];
        var mesh = Mesh.Create(name, surface.Vertices, surface.Indices, [], surface.Texture);
        _meshes.Add(mesh);
        return mesh;
    }

    private readonly List<Mesh> _meshes = [];

    public override void Retire(Studio studio)
    {
        foreach (var mesh in _meshes) studio.Host.Retire(mesh);
        _meshes.Clear();
    }

    public Moment At(float time, string label)
    {
        List<Surface> surfaces = [.. Setting.Owner, .. Setting.Ground];
        return new Moment(label, surfaces, [.. Stage.PointsOf(Setting.Owner), Setting.At]) { Effect = () => _player.At(this, StepOf(time)) };
    }

    // Born by the way it goes, and it goes nowhere.
    private bool Still => Setting.For <= 0f && Asset.Emitters.Any(e => VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.RateOverDistance], Asset.Curves, 0f, 1f) > 0f);
    public override bool Unplaced => Still || !Setting.Placed;
    public override string Why => Still
        ? "it is born by the way it goes: give it travel=8 (metres a second)" : "its owner or the ground hides it, or it is too small: say where it plays (at=0,1.2,0.4), or [vfx <name>] in art.cfg";

    public override RectInt OwnerIn(Seen seen) => Sheet.Around(Setting.ViewOf(seen), Stage.PointsOf(Setting.Owner));

    public override Shot Take(Seen seen, float time, RectInt part, float scale, int wide, int high)
    {
        var view = Setting.ViewOf(seen).Of(part, scale);
        var moment = At(time, "");
        // Whole pixels of its own: the part's sides are rounded.
        return new Shot { Surfaces = seen.Own ? Setting.Ground : moment.Surfaces, Game = view with { Crop = new RectInt(view.Crop.X, view.Crop.Y, wide, high) }, Width = wide, Height = high, Effect = moment.Effect };
    }
}

// Plays effects for the pictures, one after the other: the same steps from the same seed each time.
public sealed class Player : IDisposable
{
    private const uint Seed = 0x5EED;
    private VfxWorld3D? _world;
    private Effect? _playing;
    private VfxHandle3D _handle;
    private int _step;

    // The world as it is so many steps after the effect began.
    public VfxWorld3D At(Effect effect, int step)
    {
        _world ??= new VfxWorld3D(16384, 1024, 16, 1024, Seed);
        if (_playing != effect || step < _step)
        {
            _world.Reset(Seed);
            (_playing, _step) = (effect, 0);
            _handle = _world.Play(effect.Asset, effect.Setting.Place(0f), effect.Setting.Tint);
        }
        for (; _step < step; _step++)
        {
            var (before, now) = (_step * Effect.Step, (_step + 1) * Effect.Step);
            if (effect.Setting.For > 0f)
            {
                _world.SetTransform(_handle, effect.Setting.Place(now));
                if (before < effect.Setting.For && now >= effect.Setting.For && effect.Asset.Loops) _world.Stop(_handle);
            }
            _world.Update(Effect.Step);
        }
        return _world;
    }

    public void Dispose() => _world?.Dispose();
}
