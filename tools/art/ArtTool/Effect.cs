//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .vfx3d as it plays in the game: made in memory from its text, on the game's ground and in its
//  light, on its owner, seen as the game's camera sees it. art.cfg says how, for all effects and for
//  those of a name; a call can say otherwise:
//
//      [vfx]
//      seen = own, 12, 35/20 fov 34    from where: the owner's own eyes, or metres away / degrees down / degrees round,
//                                      through a lens of its own where that camera has another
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
//      turn = 180                      degrees round that way: one made with its front at -Z
//                                      (at, up and turn only where its owner's own `effects` don't name it: a mesh says
//                                      itself where its effects play, how they are turned and how large)
//      travel = 8,0.4                  metres a second along that way, and for how long
//      travel = 0,0,8,0.4              ... or whichever way: metres a second to its owner's left, up and ahead
//      travel = 0,0,8,0.4,owner        its owner goes that way and the camera with him: a boost, a trail, dust
//      tint = #FFDE70                  what the game colours it with
//      strength = 0.5                  what the game plays it with, for a file that says `byStrength`; unsaid 1
//

using System.Globalization;
using System.Numerics;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

// From where it is seen. Yaw: round the owner from its front.
// Fov: the lens it is seen through there, 0: the game's one.
public sealed record Seen(string Name, float Distance, float Pitch, float Yaw, float Fov = 0f)
{
    public bool Own => Distance <= 0f;
}

public sealed class Setting
{
    public const int GameWidth = 1920, GameHeight = 1080;
    public readonly int Width = GameWidth, Height = GameHeight;

    public static readonly Param[] Params =
    [
        new("seen", ParamKind.List, "an effect: from where, `own` (the owner's eyes) or metres/degrees down/degrees round as 12 or 40/64, with a lens of its own as `40/64 fov 34` (default: art.cfg [vfx])"),
        new("owner", ParamKind.Text, "an effect: whose it is, a mesh or `zebra:idle`, `none`"),
        new("ground", ParamKind.Text, "an effect: what it plays on, a colour as #7FA05A, a mesh, or an object of the level by its name"),
        new("at", ParamKind.Text, "an effect: where on its owner it plays, x,y,z in metres, front +Z (default: where its owner's `effects` have it, else art.cfg). In `look` of a picture this tool made, `mesh=0066`: pixels in it, x,y, more with `;`: which face lies there, its plane, bones and place at rest, and what lies behind it"),
        new("up", ParamKind.Text, "an effect: where its +Y goes, x,y,z: 0,0,1 for a shot forward"),
        new("turn", ParamKind.Text, "an effect: degrees it is turned round that way, 180 for one made with its front at -Z"),
        new("travel", ParamKind.Text, "an effect: it moves along that way, metres a second and for how many seconds, as 8,0.5; another way as x,y,z,seconds: 0,0,8,0.5 is ahead. With `owner` after it, 0,0,8,0.5,owner, its owner goes too and the camera with him (a boost, dust): what it leaves in the world stays behind"),
        new("tint", ParamKind.Text, "an effect: the colour the game plays it with, as #FFDE70"),
        new("strength", ParamKind.List, "an effect: the strength the game plays it with, 0 to 1, for a file that says `byStrength` (unsaid 1); several, `strength=0,1`: a row for each"),
    ];

    public readonly Seen[] From;
    public readonly float Fov, Eye, Turn, For;
    public readonly Vector3 At, Up, Travel;             // Travel: metres a second, for so long (For)
    public readonly bool Carried;                       // its owner and the camera go along
    public readonly Vector4 Tint = Vector4.One;
    public readonly float Strength;
    public readonly Surface[] Owner;
    public readonly string OwnerName;
    public readonly Surface[] Ground;
    public readonly Vector3 Middle;                     // what the camera looks at
    public readonly List<string> Notes = [];
    public readonly Style? Style;                       // the game's guide
    public readonly string Group;
    public readonly GroupRow[] Rows;                    // the group's, in the guide
    public readonly bool Plain;
    public readonly bool StrengthSaid;
    public readonly bool Placed;                        // it is known where on its owner it plays
    private readonly Vector3 _z;                        // where its +Z goes
    private readonly float _size = 1f;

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
            From = [.. places.Select(p => p.Distance <= 0f ? From.FirstOrDefault(f => f.Own) ?? SeenOf("own", view)
                : From.Where(f => !f.Own).DefaultIfEmpty(SeenOf("12", view)).MinBy(f => MathF.Abs(f.Distance - p.Distance))! with { Name = FormattableString.Invariant($"{p.Distance:0.##} m"), Distance = p.Distance })];
        Seen[] PlacesOf(string text) => [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => SeenOf(s, view))];
        if (From.Length > 4) throw new ArtException("seen from four places at most");
        if (!art.HasGroup("vfx") && !args.Has("seen")) Notes.Add("art.cfg has no [vfx]: seen from 12 m on a plain ground, alone");
        Fov = Math.Clamp(Number("fov", 60f), 5f, 150f);
        Eye = Number("eye", 1.62f);

        OwnerName = Said("owner", "none");
        var owners = OwnerName == "none" ? [] : OwnerName.Split([',', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(o => Standing(studio, o, args.From, effect)).ToArray();
        Owner = [.. owners.SelectMany(o => o.Surfaces)];
        // As its owner's own `effects` have it, as the game plays it; what the call says of it goes before that.
        var lines = owners.SelectMany(o => o.Lines).ToArray();
        if (lines.Length > 0)
        {
            var (line, frame) = lines[0];
            At = args.Has("at") ? Vector(args.Text("at")!, "at") : frame.Translation;
            _size = new Vector3(frame.M21, frame.M22, frame.M23).Length();
            Up = new Vector3(frame.M21, frame.M22, frame.M23) / _size;
            _z = Vector3.Normalize(new Vector3(frame.M31, frame.M32, frame.M33));
            Turn = args.Has("turn") ? Number("turn", 0f) : 0f;
            Placed = true;
            Notes.Add($"as its owner's effect `{line.Name}` has it{(_size is < 0.999f or > 1.001f ? FormattableString.Invariant($", size {_size:0.###}") : "")}" +
                (lines.Length > 1 ? $"; it is there {lines.Length} times ({string.Join(", ", lines.Select(l => l.Line.Name))}), shown once" : ""));
        }
        else
        {
            At = Vector(Said("at", "0,0,0"), "at");
            Turn = Number("turn", 0f);
            Placed = args.Has("at") || Own(art, effect, "at") != null || OwnerName == "none";
        }
        if (lines.Length == 0 || args.Has("up"))
        {
            Up = Vector(lines.Length == 0 ? Said("up", "0,1,0") : args.Text("up")!, "up");
            if (Up.LengthSquared() < 1e-6f) throw new ArtException("up: 0,0,0 is no direction");
            Up = Vector3.Normalize(Up);
            _z = MathF.Abs(Up.Y) < 0.7f ? Vector3.UnitY : Vector3.UnitZ;
        }
        _z = Vector3.Normalize(_z - Up * Vector3.Dot(_z, Up));
        _z = Vector3.Transform(_z, Quaternion.CreateFromAxisAngle(Up, Turn * (MathF.PI / 180f)));
        if (Said("travel", "") is { Length: > 0 } travel)
        {
            var parts = travel.Split(',', StringSplitOptions.TrimEntries);
            if (Carried = parts[^1].Equals("owner", StringComparison.OrdinalIgnoreCase)) parts = parts[..^1];
            if (parts.Length == 0) throw new ArtException("travel: `owner` comes after the way: 0,0,8,0.5,owner");
            var n = new float[parts.Length];
            for (var i = 0; i < n.Length; i++)
                if (n.Length > 4 || !Text.Number(parts[i], out n[i])) throw new ArtException($"travel: `{travel}` is not metres a second and seconds as 8,0.5, or x,y,z and seconds as 0,0,8,0.5; `owner` after it when he goes too");
            Travel = n.Length > 2 ? new Vector3(n[0], n[1], n[2]) : Up * n[0];
            For = n.Length is 2 or 4 ? n[^1] : 0.5f;
        }
        if (Said("tint", "") is { Length: > 0 } tint) Tint = ColourOf(tint) ?? throw new ArtException($"tint: `{tint}` is no colour as #FFDE70");
        Strength = Number("strength", 1f);
        if (Strength is not (>= 0f and <= 1f)) throw new ArtException($"strength: `{Said("strength", "")}` is not 0 to 1");
        StrengthSaid = Said("strength", "").Length > 0;

        var box = Box.Empty;
        foreach (var p in Stage.PointsOf(Owner)) box = box.With(p);
        Middle = box.IsEmpty ? At + new Vector3(0f, 0.3f, 0f) : (box.Middle + At) * 0.5f;
        Ground = GroundOf(studio, Said("ground", "#7F8A78"), args);
    }

    private static Seen SeenOf(string text, View? view)
    {
        var (fov, lens) = (0f, text.IndexOf(" fov ", StringComparison.OrdinalIgnoreCase));
        if (lens > 0)
        {
            if (!Text.Number(text[(lens + 5)..].Trim(), out fov) || fov is < 5f or > 150f) throw new ArtException($"seen: `{text}`: fov is 5 to 150 degrees");
            text = text[..lens].Trim();
        }
        if (text.Equals("own", StringComparison.OrdinalIgnoreCase)) return new Seen("own view", 0f, 0f, 0f, fov);
        var parts = text.Split('/');
        var numbers = new float[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!Text.Number(i == 0 ? parts[i].TrimEnd('m', ' ') : parts[i], out numbers[i])) throw new ArtException($"seen: `{text}` is not `own` or metres/degrees down/degrees round");
        if (numbers[0] <= 0f) throw new ArtException($"seen: `{text}` is no distance");
        return new Seen(FormattableString.Invariant($"{numbers[0]:0.##} m"), numbers[0], view?.Pitch ?? (numbers.Length > 1 ? numbers[1] : 8f), view?.Yaw ?? (numbers.Length > 2 ? numbers[2] : -60f), fov);
    }

    private static Vector3 Vector(string text, string name)
    {
        var parts = text.Split(',');
        return parts.Length == 3 && Text.Number(parts[0], out var x) && Text.Number(parts[1], out var y) && Text.Number(parts[2], out var z) ? new Vector3(x, y, z) : throw new ArtException($"{name}: `{text}` is not x,y,z");
    }

    public static Vector4? ColourOf(string text) =>
        text.Length == 7 && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? new Vector4((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, 1f) : null;

    // A mesh, at rest or as a clip begins, its front at +Z, and where it has the effect.
    private static (IEnumerable<Surface> Surfaces, (MeshEffect Line, Matrix4x4 At)[] Lines) Standing(Studio studio, string name, string from, string effect)
    {
        var colon = name.LastIndexOf(':');
        var model = studio.Model(colon > 1 ? name[..colon] : name, from);
        var turn = Matrix4x4.CreateRotationY(-model.Yaw * (MathF.PI / 180f));
        var clip = colon > 1 ? name[(colon + 1)..] : null;
        return (model.Pose(clip).Select(s => s with { Vertices = Model.Moved(s.Vertices, turn) }),
            [.. model.Effects(clip).Where(e => e.Effect.Asset.Equals(effect, StringComparison.OrdinalIgnoreCase)).Select(e => (e.Effect, e.At * turn))]);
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

    public float FovOf(Seen seen) => seen.Fov > 0f ? seen.Fov : Fov;

    // How far it has gone after so many seconds, and how far its owner and the camera have.
    private Vector3 Way(float time) => Travel * MathF.Min(time, For);
    public Vector3 Along(float time) => Carried ? Way(time) : default;

    public Surface[] OwnerAt(float time) => Along(time) is var way && way == default ? Owner : [.. Owner.Select(s => s with { Vertices = Model.Moved(s.Vertices, Matrix4x4.CreateTranslation(way)) })];

    public GameView ViewOf(Seen seen, float time = 0f)
    {
        var along = Along(time);
        if (seen.Own) return new GameView(along + new Vector3(0f, Eye, 0f), Vector3.UnitZ, FovOf(seen), Width, Height);
        var toEye = new Viewpoint(default, seen.Yaw, seen.Pitch, 1f).ToEye;
        return new GameView(along + Middle + toEye * seen.Distance, -toEye, FovOf(seen), Width, Height);
    }

    // Where it is after so many seconds: +Y along `up`, +Z up where that lies flat, then turned round +Y; or as its owner has it.
    public Matrix4x4 Place(float time)
    {
        var (x, y, z) = (Vector3.Cross(Up, _z) * _size, Up * _size, _z * _size);
        var at = At + Way(time);
        return new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, at.X, at.Y, at.Z, 1f);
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
        if (Source.ByStrength && !Setting.StrengthSaid) Notes.Add("it goes by the strength it is played with (`byStrength`), here at 1: strength=0,1 shows both ends");
        if (!Source.ByStrength && Setting.StrengthSaid) Notes.Add("nothing in it goes by the strength it is played with (`byStrength`)");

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
        var mesh = studio.Host.Hold(Mesh.Create(name, surface.Vertices, surface.Indices, [], surface.Texture));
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
        var owner = Setting.OwnerAt(time);
        List<Surface> surfaces = [.. owner, .. Setting.Ground];
        return new Moment(label, surfaces, [.. Stage.PointsOf(owner), Setting.At + Setting.Along(time)]) { Effect = () => _player.At(this, StepOf(time)) };
    }

    // Born by the way it goes, and it goes nowhere.
    private bool Still => Setting.For <= 0f && Asset.Emitters.Any(e => VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.RateOverDistance], Asset.Curves, 0f, 1f) > 0f);
    public override bool Unplaced => Still || !Setting.Placed;
    public override string Why => Still
        ? "it is born by the way it goes: give it travel=8 (metres a second)" : "its owner or the ground hides it, or it is too small: say where it plays (at=0,1.2,0.4), or [vfx <name>] in art.cfg";

    public override RectInt OwnerIn(Seen seen) => Sheet.Around(Setting.ViewOf(seen), Stage.PointsOf(Setting.Owner));

    public override Shot Take(Seen seen, float time, RectInt part, float scale, int wide, int high)
    {
        var view = Setting.ViewOf(seen, time).Of(part, scale);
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
            _handle = _world.Play(effect.Asset, effect.Setting.Place(0f), effect.Setting.Tint, strength: effect.Setting.Strength);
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
