//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Shots over a level's walkable floor (LevelShotCheck.Walk): what is drawn and holds a player stops
//  them. On made-up floors, then on the levels the game around names in its editor.cfg:
//  [level_checks] shots = one, two (shots stop on what is drawn) and walls = one (nobody sees out).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelShotWalkTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const float Eye = 1.6f;
    private static readonly ShotCheckSettings Settings = new();
    private static readonly Vector3[] Feet = [.. Enumerable.Range(-3, 7).SelectMany(x => Enumerable.Range(-3, 7).Select(z => new Vector3(x, 0, z)))];

    private static ImportedSceneNode Box(string name, Vector3 min, Vector3 max, params (string Key, string Value)[] extras)
    {
        Vector3 Corner(int i) => new((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
        return new ImportedSceneNode
        {
            Name = name, World = Matrix4x4.Identity, Extras = extras.ToDictionary(e => e.Key, e => e.Value),
            Vertices = Enumerable.Range(0, 8).Select(i => new MeshVertex3D(Corner(i), Vector3.UnitY, default, default, Vector4.One)).ToArray(),
            Indices = [0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6],
        };
    }

    // A floor and a wall at x = 4 that hold a player, each drawn with the flags given.
    private static List<ImportedSceneNode> Room((string, string)[] floor, (string, string)[] wall) =>
    [
        Box("solid", new(-5, -0.4f, -5), new(5, 0, 5), ("noz_collision", "solid")), Box("wall_col", new(4, 0, -5), new(5, 3, 5), ("noz_collision", "solid")),
        Box("floor", new(-5, -0.4f, -5), new(5, 0, 5), floor), Box("wall", new(4, 0, -5), new(5, 3, 5), wall),
    ];

    private static List<ShotWalkFinding> Walk(List<ImportedSceneNode> nodes) => new LevelShotCheck(nodes).Walk(Feet, Eye, Settings);

    [Fact]
    public void AFloorAndAWallThatStopShotsAreFine() => Assert.Empty(Walk(Room([], [])));

    [Fact]
    public void AFloorAShotFliesThroughIsFound()
    {
        var found = Assert.Single(Walk(Room([("noshot", "true")], [])), f => f.Fault == ShotFault.Passes);
        Assert.Equal((ShotFault.Passes, "floor"), (found.Fault, found.Part));
        Assert.True(float.IsPositiveInfinity(found.Depth));
        Assert.InRange(found.Area, 20f, 100f);
        Assert.Equal(0f, found.At.Y, 3);
        Assert.Equal(Eye, found.Eye.Y, 3);
    }

    [Fact]
    public void AWallAShotFliesThroughIsFound() =>
        Assert.Equal((ShotFault.Passes, "wall"), Walk(Room([], [("noshot", "true")])) is [var f] ? (f.Fault, f.Part) : default);

    // `noshadow` says nothing about shots: a floor casts no shadow anyone sees, and stops them.
    [Fact]
    public void AFloorWithoutAShadowStopsShots() => Assert.Empty(Walk(Room([("noshadow", "true")], [])));

    // Drawn to be shot through: paint on the floor, a banner in the air, grass.
    [Fact]
    public void DecorIsLeftOut()
    {
        var nodes = Room([], []);
        nodes.AddRange([Box("paint", new(-1, 0, -1), new(1, 0.004f, 1), ("noshot", "true")), Box("banner", new(-2, 1, 3), new(0, 2, 3.02f), ("noshot", "true")),
            Box("grass", new(2, 0, 2), new(2.2f, 0.3f, 2.2f), ("noshot", "true"))]);
        Assert.Empty(Walk(nodes));
    }

    [Fact]
    public void AShotSurfaceFarFromWhatIsDrawnIsAir()
    {
        var nodes = Room([], []);
        nodes.Add(Box("stand_in", new(-1, 0, -1), new(0, 1, 0), ("noz_shot", "true")));
        var found = Assert.Single(Walk(nodes));
        Assert.Equal((ShotFault.Air, "stand_in"), (found.Fault, found.Part));
    }

    // A room with walls all round, a piece of cover in it, the wall at -x 3 m high and the others 4.
    private static List<ImportedSceneNode> Closed(bool wall = true)
    {
        var nodes = new List<ImportedSceneNode>();
        void Both(string name, Vector3 min, Vector3 max, bool drawn = true)
        {
            nodes.Add(Box(name + "_col", min, max, ("noz_collision", "solid")));
            if (drawn) nodes.Add(Box(name, min, max));
        }
        Both("floor", new(-6, -0.4f, -6), new(6, 0, 6));
        Both("west", new(-6, 0, -6), new(-5, 3, 6));
        Both("east", new(5, 0, -6), new(6, 4, 6), wall);
        Both("north", new(-6, 0, -6), new(6, 4, -5));
        Both("south", new(-6, 0, 5), new(6, 4, 6));
        nodes.Add(Box("crate_col", new(-1, 0, 1), new(1, 1.4f, 2), ("noz_collision", "solid")));      // wider than its crate: no hole
        nodes.Add(Box("crate", new(-0.7f, 0, 1), new(0.7f, 1.2f, 2)));
        return nodes;
    }

    private static List<HoleFinding> Holes(List<ImportedSceneNode> nodes) => new LevelShotCheck(nodes).Holes(Feet, Eye, Settings);

    [Fact]
    public void AClosedRoomHasNoHoles() => Assert.Empty(Holes(Closed()));

    [Fact]
    public void AWallThatIsNotDrawnIsAHole()
    {
        var hole = Assert.Single(Holes(Closed(wall: false)));
        Assert.Equal("east_col", hole.Part);
        Assert.Equal(5f, hole.At.X, 2);
        Assert.InRange(hole.Area, 20f, 45f);
        Assert.InRange(hole.Max.Y, 3.5f, 4f);
    }

    [Fact]
    public void AWindowInTheWallIsAHole()
    {
        var nodes = Closed(wall: false);
        nodes.AddRange([Box("a", new(5, 0, -6), new(6, 4, 1)), Box("b", new(5, 0, 2), new(6, 4, 6)), Box("sill", new(5, 0, 1), new(6, 1, 2)), Box("head", new(5, 2, 1), new(6, 4, 2))]);
        var hole = Assert.Single(Holes(nodes));
        Assert.InRange(hole.At.Z, 1f, 2f);
        Assert.InRange(hole.Min.Y, 0.95f, 1.3f);
        Assert.InRange(hole.Max.Y, 1.7f, 2.05f);
    }

    // Neither drawn nor solid: one walks out of the room there.
    [Fact]
    public void AMissingWallIsAHole()
    {
        var nodes = Closed();
        nodes.RemoveAll(n => n.Name is "east" or "east_col");
        Assert.Contains(Holes(nodes), h => h.Part == "");
    }

    private static readonly Lazy<Dictionary<string, string>> GameFiles = new(() => Directory.EnumerateFiles(Path.Combine(EngineFolder.Game!, "assets"), "*.*", SearchOption.AllDirectories)
        .Where(f => Path.GetExtension(f) is ".mesh" or ".level").GroupBy(f => Path.GetFileName(f)).ToDictionary(g => g.Key, g => g.First()));

    private static (LevelShotCheck Check, Vector3[] Feet) Load(string name)
    {
        var files = GameFiles.Value;
        var path = files[name + ".level"];
        var level = LevelFile.Load(path);
        var sources = level.All.Where(o => o.Kind == LevelObjectKind.Mesh).Select(o => o.Asset).Distinct().ToDictionary(a => a, a => files[a + ".mesh"]);
        var pieces = sources.Keys.Zip(ScenePieceLibrary.LoadMany([.. sources.Values], default)).ToDictionary(p => p.First, p => p.Second.Piece);
        var assembly = LevelAssembly.Assemble(level, o => pieces[o.Asset], asset => files.GetValueOrDefault(asset + ".mesh"));
        Assert.Empty(assembly.Warnings);
        var config = new EditorConfig(GameConfig());
        return (new LevelShotCheck(assembly.Nodes), LevelBakeInput.Walkable(assembly.Nodes, LevelBuilder.NavConfig(path + ".meta", config)));
    }

    private static PropertySet GameConfig() => PropertySet.LoadFile(Path.Combine(EngineFolder.Game!, "editor.cfg"))!;

    private static string[] Named(string check) =>
        GameConfig().GetString("level_checks", check, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Less of one part than this is a few shots past an edge, not a failure.
    private const float Large = 0.25f;

    // The opposite fault: a shot-only shape that stops shots 0.25 m (ShotCheckSettings.Inset) or more before
    // what is drawn, so the puff hangs in the air.
    private const float LargeAir = 2.75f;

    [GameFact]
    public void ShotsStopOnTheFloorsAndWallsOfTheGamesLevels() => Assert.All(Named("shots"), ShotsStop);

    private void ShotsStop(string name)
    {
        var (check, feet) = Load(name);
        Assert.True(feet.Length > 100, $"{name}: {feet.Length} places to stand");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = check.Walk(feet, Eye, Settings);
        output.WriteLine($"{name}: {feet.Length} places to stand, {found.Count} findings in {clock.ElapsedMilliseconds} ms");
        foreach (var f in found) output.WriteLine($"{f.Fault} {f.Part} {f.Rays} rays {f.Area:0.00} m2 at {f.At} from {f.Eye} depth {f.Depth:0.00}");
        Assert.DoesNotContain(found, f => f.Fault == ShotFault.Passes && f.Area >= Large);
        Assert.DoesNotContain(found, f => f.Fault == ShotFault.Air && f.Area >= LargeAir);
    }

    // Nobody sees out of a room through its walls.
    // Less than this is no wall that is missing: beside a window's arch that stands over its wall's top one sees a
    // sliver of sky through the corner of its backing (0.25 m2 the largest seen).
    private const float LargeHole = 0.3f;

    [GameFact]
    public void NobodySeesOutThroughAWallOfTheGamesLevels() => Assert.All(Named("walls"), NobodySeesOut);

    private void NobodySeesOut(string name)
    {
        var (check, feet) = Load(name);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var found = check.Holes(feet, Eye, Settings);
        output.WriteLine($"{name}: {feet.Length} places to stand, {found.Count} holes in {clock.ElapsedMilliseconds} ms");
        foreach (var f in found) output.WriteLine($"{f.Part} {f.Rays} rays {f.Area:0.00} m2 at {f.At} from {f.Eye}, {f.Min} to {f.Max}");
        Assert.DoesNotContain(found, f => f.Area >= LargeHole);
    }
}
