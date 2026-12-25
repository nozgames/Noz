//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a thing stands when its picture is taken: a spot in a level of the game, in all the light the
//  game has there: the level's sun and its shadows, lamps, baked light, fog and look, and what the game
//  adds to its characters by code (art.cfg [look] own_light, shade_reach, own_skin). The level is built from its
//  source by the importer's own code, into <root>/.noz/art/level, when something it is made from has
//  changed. It is not drawn, only its light and shadows are.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Place
{
    public required Level3D Level;
    public required string Name;                        // of the level
    public required string Spot;                        // in words
    public required Vector3 At;
    public required float Sun;                          // where it stands round the spot, degrees from +Z

    // From the thing's own place to where it stands. Its front, and so every view of it, is turned the
    // same way in every picture: the sun 35 degrees to the left of who looks at the front, or from another side of it (Suns).
    public const float Usual = -35f;
    public Matrix4x4 Stand(float front, float from = Usual) => Matrix4x4.CreateRotationY((Sun - from - front) * (MathF.PI / 180f)) * Matrix4x4.CreateTranslation(At);
}

public sealed class Places(Game game) : IDisposable
{
    public const string Studio = "plain";               // light=plain: no level, the sun over the camera's shoulder

    private (string File, List<(string Path, string Mark)> Made, Level3D Level)? _known;

    // `light` as a call gives it: a level, level@spot or @spot; empty: art.cfg's. null: there is no level to
    // stand in, and why.
    public (Place? Place, string Why) Of(string? light)
    {
        if (light == Studio) return (null, "the sun over the camera's shoulder in every view, not the game's light: for the form, not for tones");
        var at = light?.IndexOf('@') ?? -1;
        var spot = at >= 0 ? light![(at + 1)..] : "";
        if (at >= 0) light = light![..at];
        if (game.LevelOf(light) is not { } file)
            return (null, "the engine's own, no level of the game is named (art.cfg [look] level): no tone can be judged in it");
        if (!LevelAssembly.Environment(file).Enabled)
            return (null, $"the engine's own, not the game's ({Path.GetFileName(file.File)} has no `environment`): no tone can be judged in it");
        var level = Built(Path.GetFullPath(file.File));
        var (where, words) = SpotOf(level, spot);
        var sun = -level.Environment.SunDirection;
        return (new Place
        {
            Level = level, Name = level.Name, At = where, Spot = words,
            Sun = MathF.Abs(sun.X) + MathF.Abs(sun.Z) < 1e-4f ? 0f : MathF.Atan2(sun.X, sun.Z) * (180f / MathF.PI),
        }, "");
    }

    // A marker or x,y,z: the call's, else art.cfg's, else the marker nearest the middle of those that
    // somebody starts from.
    private (Vector3, string) SpotOf(Level3D level, string asked)
    {
        var named = asked.Length > 0 ? asked : game.Art.GetString("look", "spot", "");
        if (named.Length > 0)
        {
            var parts = named.Split(',');
            if (parts.Length == 3 && Text.Number(parts[0], out var x) && Text.Number(parts[1], out var y) && Text.Number(parts[2], out var z)) return (new Vector3(x, y, z), named);
            foreach (var marker in level.Markers)
                if (marker.Name.Equals(named, StringComparison.OrdinalIgnoreCase)) return (marker.Position, marker.Name);
            // art.cfg's is the usual level's; another one may not have it.
            if (asked.Length > 0) throw new ArtException($"{level.Name} has no marker `{named}`: {Look.Few([.. level.Markers.Select(m => m.Name)])}, or x,y,z");
        }
        var starts = level.Markers.Where(m => m.Name.Contains("spawn", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (starts.Length == 0) starts = level.Markers;
        if (starts.Length == 0) return (Vector3.Zero, "0,0,0");
        var middle = starts.Aggregate(Vector3.Zero, (sum, m) => sum + m.Position) / starts.Length;
        var nearest = starts.MinBy(m => Vector3.DistanceSquared(m.Position, middle));
        return (nearest.Position, nearest.Name);
    }

    // ---- the level as the game loads it ----

    private Level3D Built(string file)
    {
        if (_known is { } known && known.File == file && IsAsMade(known.Made)) return known.Level;
        var name = Path.GetFileNameWithoutExtension(file);
        var output = Path.Combine(game.Work, "level", name);
        var stamp = output + ".source";
        var tool = $"{file}|{typeof(LevelDocument).Module.ModuleVersionId}";
        var made = Stamped(stamp, tool);
        if (made == null || !File.Exists(output) || !IsAsMade(made))
        {
            Dictionary<string, string>? meshes = null;
            string? Mesh(string asset) => (meshes ??= game.ByName(MeshFile.Extension)).GetValueOrDefault(asset);
            var (pieces, entities) = (LevelDocument.PieceSources, LevelDocument.EntitySources);
            LevelDocument.PieceSources = Mesh;
            LevelDocument.EntitySources = asset => Mesh(asset) is { } mesh && EntityMeta.LoadFile(mesh + ".meta") != null ? mesh : null;
            try
            {
                made = [.. new LevelDocument { Path = file, Name = name }.SourceDependencies.Concat([file, file + ".meta", Path.Combine(game.Root, "editor.cfg")]).Select(p => (p, MeshConvert.FileMark.Of(p)))];
                var bytes = LevelDocument.Build(file, name, file + ".meta", game.Config).Bytes;
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.Delete(stamp);
                File.WriteAllBytes(output, bytes);
                File.WriteAllLines(stamp, made.Select(m => $"{m.Mark}|{m.Path}").Prepend(tool));
            }
            catch (Exception e) when (e is KdlException or InvalidDataException) { throw new ArtException($"the level `{name}` whose light is wanted: {e.Message}"); }
            finally { (LevelDocument.PieceSources, LevelDocument.EntitySources) = (pieces, entities); }
        }
        using var stream = File.OpenRead(output);
        var level = Level3D.Read(stream, name);
        level.CreateRenderMesh();
        Leave();
        _known = (file, made, level);
        return level;
    }

    private static bool IsAsMade(List<(string Path, string Mark)> made) => made.All(m => MeshConvert.FileMark.Of(m.Path) == m.Mark);

    private static List<(string Path, string Mark)>? Stamped(string stamp, string tool)
    {
        if (!File.Exists(stamp)) return null;
        var lines = File.ReadAllLines(stamp);
        return lines.Length > 0 && lines[0] == tool ? [.. lines.Skip(1).Select(l => (l[(l.IndexOf('|') + 1)..], l[..l.IndexOf('|')]))] : null;
    }

    // ---- in the engine ----

    // For the pictures of one call: what a game does when it has loaded a level, and Clear at their end.
    public static void Enter(Place place)
    {
        var level = place.Level;
        Environment3D.Set(level.Environment);
        Lights3D.SetLevelLights(level.Lights, level.Baked?.LampChannel);
        BakedLight3D.Set(level.Baked);
        Shadows3D.SetSceneBounds(level.BoundsMin, level.BoundsMax);
        if (_shadows == level) return;                  // its fixed map is drawn
        Shadows3D.SetStaticScene(level, default, default, level.BoundsMin, level.BoundsMax);
        _shadows = level;
    }

    private static Level3D? _shadows;

    public static void Clear()
    {
        Environment3D.Clear();
        Lights3D.ClearLevelLights();
        BakedLight3D.Set(null);
        BakedLight3D.SampleAt = null;
    }

    // What of the level casts each frame: all of it, or what moves where the rest is in the sun's fixed map.
    public static void Cast(Level3D level)
    {
        foreach (ref readonly var run in level.ShadowRuns.AsSpan())
            if (run.Live || !Shadows3D.StaticActive) Shapes3D.ShadowCaster(level.RenderMesh, run.FirstIndex, run.IndexCount, Matrix4x4.Identity, run.BoundsMin, run.BoundsMax);
    }

    private void Leave()
    {
        if (_known is not { } known) return;
        if (_shadows == known.Level) { Shadows3D.ClearStaticScene(); _shadows = null; }
        known.Level.Dispose();
        _known = null;
    }

    public void Dispose() => Leave();

    // ---- in words ----

    public string Words(Place place)
    {
        var level = place.Level;
        var text = new StringBuilder($"{level.Name} at {place.Spot}, as the game lights it: its sun");
        if (level.Environment.ShadowStrength > 0f) text.Append(" and shadows");
        if (level.Lights.Length > 0) text.Append($", {level.Lights.Length} lamp{(level.Lights.Length == 1 ? "" : "s")}");
        text.Append(level.Baked != null ? ", its baked light" : ", its ambient (no baked light)");
        if (Own > 0f) text.Append(FormattableString.Invariant($", the characters' own light {Own:0.##}"));
        return text.ToString();
    }

    // The light a game gives its characters besides, from the eye's side and above, white.
    public float Own => game.Art.GetFloat("look", "own_light", 0f);
}
