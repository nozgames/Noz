//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The marker kinds a project describes (editor.cfg [markers], LevelMarkerKinds): what a line reads
//  as, which kind a marker is, what its properties can be, what an edit does to the file, and what
//  the import says is wrong. The names here are no game's: the engine knows none.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelMarkerKindsTests
{
    private static LevelMarkerKinds Kinds(params string[] lines) =>
        LevelMarkerKinds.Parse(lines.Select(l => l.Split('=', 2)).Select(p => new KeyValuePair<string, string>(p[0].Trim(), p[1].Trim())));

    private static readonly string[] Described =
    [
        "look_out = spot use=look_out shape uparrow size 0.7 1.8 0.7 color #36d9f0 navmesh 0.5",
        "hide = spot use=hide shape wall size 1.2 1.2 0.4 color #b57bff navmesh 0.5 ahead 1.5",
        "gate = gate side=in|out shape box size 2 3 0.5",
    ];

    [Fact]
    public void ALineReads()
    {
        var kinds = Kinds(Described);
        Assert.Empty(kinds.Problems);
        Assert.Equal(["look_out", "hide", "gate"], kinds.Kinds.Select(k => k.Id));      // in their order
        var hide = kinds.Find("hide")!;
        Assert.Equal("Hide", hide.Label);
        Assert.Equal("Look out", kinds.Find("look_out")!.Label);
        Assert.Equal("spot", hide.Marker);
        Assert.Equal(LevelMarkerShape.Wall, hide.Shape);
        Assert.Equal(new Vector3(1.2f, 1.2f, 0.4f), hide.Size);
        Assert.Equal(0xB5 / 255f, hide.Color.R, 3);
        Assert.Equal(0x7B / 255f, hide.Color.G, 3);
        Assert.Equal(1f, hide.Color.B, 3);
        Assert.Equal((0.5f, 1.5f), (hide.Navmesh, hide.Ahead));
        Assert.True(hide.HasFacing);
        Assert.False(kinds.Find("look_out")!.HasFacing);
        Assert.Null(kinds.Find("nothing"));
    }

    [Theory]
    [InlineData("", "starts with the marker's name")]
    [InlineData("use=hide", "starts with the marker's name")]
    [InlineData("spot use=", "has no value")]
    [InlineData("spot shape blob", "`shape`")]
    [InlineData("spot size 1 2", "`size`")]
    [InlineData("spot color purple", "`color`")]
    [InlineData("spot navmesh -1", "`navmesh`")]
    [InlineData("spot tall", "`tall`")]
    public void ALineThatDoesntReadIsLeftOutAndSaysWhy(string value, string says)
    {
        var kinds = Kinds("good = spot use=good", "bad = " + value);
        Assert.Equal(["good"], kinds.Kinds.Select(k => k.Id));
        var problem = Assert.Single(kinds.Problems);
        Assert.StartsWith("bad `", problem);
        Assert.Contains(says, problem);
    }

    [Fact]
    public void AMarkerIsAKindByItsNameAndProperties()
    {
        var kinds = Kinds(Described);
        string? Of(string name, string props) => kinds.KindOf(name, key => LevelMarker.GetProperty(props, key))?.Id;
        Assert.Equal("hide", Of("spot", "use=hide"));
        Assert.Equal("hide", Of("Spot_12", "note=x\nuse=HIDE"));
        Assert.Equal("look_out", Of("spot.003", "use=look_out"));
        Assert.Null(Of("spot_1", "use=dig"));           // described, none of its kinds
        Assert.Null(Of("spot_1", ""));
        Assert.Equal("gate", Of("gate_1", "side=out"));
        Assert.Equal("gate", Of("gate_1", ""));         // one kind, whatever its choice is
        Assert.Equal("spot", kinds.Family("spot_1"));
        Assert.Null(kinds.Family("spotlight"));         // another word
        Assert.Null(kinds.Family("spawn_1"));
    }

    [Fact]
    public void APropertysChoicesAreItsKindsValues()
    {
        var kinds = Kinds(Described);
        var (key, choices) = Assert.Single(kinds.Properties("spot"));
        Assert.Equal("use", key);
        Assert.Equal(["look_out", "hide"], choices);
        Assert.Equal(["in", "out"], Assert.Single(kinds.Properties("gate")).Choices);
        Assert.Empty(kinds.Properties("spawn"));
    }

    [Fact]
    public void WithNothingDescribedNothingIsAKind()
    {
        var kinds = LevelMarkerKinds.Of(null);
        Assert.Empty(kinds.Kinds);
        var marker = new LevelObject { Kind = LevelObjectKind.Marker, Name = "spot_1", Size = Vector3.One };
        Assert.Null(kinds.KindOf(marker));
        Assert.Null(kinds.Family(marker));
        Assert.Empty(kinds.Check([new LevelMarker { Name = "spot_1", EmptyType = "ARROWS", Properties = "" }], null, []));
    }

    private const string Text = """
        version 1
        group markers {
            marker spot_1 { position 1 0 2; yaw 90; props use=hide }
            marker spot_2 { position 4 3 2; props note="keep me" use=look_out }
            marker spawn_1 type=arrows { position -3 0 8; yaw 180; size 0.5 0.5 0.5 }
        }

        """;

    // Place, change its kind, copy: what each does to the file, and an undo's copy of it.
    [Fact]
    public void EditsChangeOnlyTheirOwnLines()
    {
        var kinds = Kinds(Described);
        var text = Text.Replace("\r\n", "\n");
        var level = LevelFile.Parse(text, "test.level");
        Assert.Empty(level.Diagnostics);
        Assert.Equal(text, level.Write());                                  // loaded and saved unchanged
        Assert.Equal("hide", kinds.KindOf(level.Find("spot_1")!)?.Id);

        var before = LevelEdit.Clone(level);
        LevelMarkerKinds.SetProperty(level.Find("spot_1")!, "use", "look_out");
        LevelMarkerKinds.SetProperty(level.Find("spot_2")!, "use", "hide");
        Assert.Equal("look_out", kinds.KindOf(level.Find("spot_1")!)?.Id);
        Assert.Equal(text.Replace("props use=hide", "props use=#").Replace("use=look_out", "use=hide").Replace("use=#", "use=look_out"), level.Write());
        Assert.Equal(90f, level.Find("spot_1")!.Yaw);                       // its place and facing stay
        Assert.Equal(text, before.Write());                                 // what an undo puts back

        // A new one: named after its marker, its properties set, the smallest line.
        var added = kinds.Find("hide")!.NewMarker();
        added.Name = LevelEdit.UniqueName(added.Name, LevelEdit.Names(before));
        added.Position = new Vector3(6, 0, 1);
        before.Objects.Add(added);
        Assert.Equal(text + $"marker {added.Name} {{ position 6 0 1; props use=hide }}\n", before.Write());
        Assert.Equal("in", LevelMarkerKinds.Property(kinds.Find("gate")!.NewMarker(), "side"));     // the first choice

        // A copy is the same kind under its own name, and reads back.
        var copy = Assert.Single(LevelEdit.Duplicate(before, [before.Find("spot_1")!]));
        Assert.NotEqual("spot_1", copy.Name);
        Assert.Equal("hide", kinds.KindOf(copy)?.Id);
        Assert.Equal(90f, copy.Yaw);
        var again = LevelFile.Parse(before.Write(), "again.level");
        Assert.Empty(again.Diagnostics);
        Assert.Equal(before.Write(), again.Write());
        Assert.Equal(3, again.All.Count(o => kinds.KindOf(o)?.Id == "hide"));
    }

    [Fact]
    public void AShapeIsWithinItsBoundsAndAWallIsOnTheSideItFaces()
    {
        var shapes = new LevelMarkerShapes();
        foreach (var kind in Kinds(Described).Kinds)
        {
            shapes.Build(kind);
            Assert.NotEmpty(shapes.Lines);
            var (min, max) = LevelMarkerShapes.Bounds(kind);
            var slack = new Vector3(kind.Shape == LevelMarkerShape.Box ? kind.Size.Z : 1e-3f);      // a box's facing line sticks out
            foreach (var p in shapes.Lines.SelectMany(l => new[] { l.A, l.B }).Concat(shapes.Faces.SelectMany(f => new[] { f.A, f.B, f.C })))
                Assert.True(Vector3.Clamp(p, min - slack, max + slack) == p, $"{kind.Id}: {p} outside {min}..{max}");
        }
        var wall = Kinds(Described).Find("hide")!;
        shapes.Build(wall);
        Assert.All(shapes.Lines.Where(l => l.A.Y > 0.5f || l.B.Y > 0.5f), l => Assert.True(l.A.Z < 0f && l.B.Z < 0f));     // yaw 0 faces -Z
        Assert.False(LevelMarkerShapes.Draws(LevelMarkerShape.Axes));
    }

    // ---- the import's check ----

    private static ImportedSceneNode Box(string name, Vector3 min, Vector3 max)
    {
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            var first = (uint)vertices.Count;
            foreach (var p in (Vector3[])[a, b, c, d]) vertices.Add(new MeshVertex3D(p, normal, default, default, Vector4.One));
            indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }
        Vector3 P(int x, int y, int z) => new(x != 0 ? max.X : min.X, y != 0 ? max.Y : min.Y, z != 0 ? max.Z : min.Z);
        Face(P(0, 1, 1), P(1, 1, 1), P(1, 1, 0), P(0, 1, 0));
        Face(P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1));
        Face(P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1));
        Face(P(1, 0, 0), P(0, 0, 0), P(0, 1, 0), P(1, 1, 0));
        Face(P(1, 0, 1), P(1, 0, 0), P(1, 1, 0), P(1, 1, 1));
        Face(P(0, 0, 0), P(0, 0, 1), P(0, 1, 1), P(0, 1, 0));
        return new ImportedSceneNode { Name = name, World = Matrix4x4.Identity, Vertices = [.. vertices], Indices = [.. indices], Extras = new Dictionary<string, string> { ["noz_collision"] = "solid" } };
    }

    private static LevelMarker Marker(string name, Vector3 at, float yaw, string props) => new()
    {
        Name = name, EmptyType = "ARROWS", Position = at, HalfExtents = Vector3.One, Properties = props,
        Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180f),
    };

    [Fact]
    public void TheImportNamesWhatIsWrong()
    {
        // A floor, a crate on it, and a platform nobody can walk to.
        ImportedSceneNode[] nodes =
        [
            Box("floor", new(-10, -1, -10), new(10, 0, 10)),
            Box("crate", new(-1, 0, -3), new(1, 1.5f, -2)),
            Box("platform", new(5, 4, 5), new(9, 5, 9)),
        ];
        var render = nodes.Select(n => new ImportedSceneNode { Name = n.Name + "_drawn", World = Matrix4x4.Identity, Vertices = n.Vertices, Indices = n.Indices, Extras = new Dictionary<string, string>() });
        LevelMarker[] markers =
        [
            Marker("spot_good", new(0, 0, -1.4f), 0, "use=hide"),
            Marker("spot_against", new(0, 0, -1.8f), 0, "use=hide"),        // the mesh ends a body's width off: near enough
            Marker("spot_up", new(-5, 0, 5), 0, "use=look_out"),
            Marker("spot_wrong_way", new(0, 0, -1.4f), 180, "use=hide"),
            Marker("spot_air", new(-5, 3, 5), 0, "use=look_out"),
            Marker("spot_outside", new(20, 0, 0), 0, "use=look_out"),
            Marker("spot_platform", new(7, 5, 7), 0, "use=look_out"),
            Marker("spot_none", new(0, 0, 5), 0, ""),
            Marker("spot_other", new(0, 0, 5), 0, "use=dig"),
            Marker("spawn_1", new(40, 0, 5), 0, ""),
        ];
        var said = new List<string>();
        var heard = Log.Listener;
        Log.Listener = (level, message) => { if (level == LogLevel.Warning) lock (said) said.Add(message); };
        try
        {
            LevelBuilder.BuildCollectionRules("test_room", [.. nodes, .. render], markers, [], default, [], LevelNavConfig.Default, null, markerKinds: Kinds(Described));
        }
        finally { Log.Listener = heard; }
        said = [.. said.Where(s => s.StartsWith("test_room: sp", StringComparison.Ordinal))];
        Assert.True(said.Count == 6, string.Join("\n", said));
        Assert.Contains("spot_wrong_way (hide) at (0, 0, -1.4) has nothing solid within 1.5 m the way it faces", said[0]);
        Assert.Contains("spot_air (look_out) at (-5, 3, 5) is off the navmesh", said[1]);
        Assert.Contains("spot_outside (look_out)", said[2]);
        Assert.Contains("spot_platform (look_out) at (7, 5, 7) is cut off from the rest of the navmesh", said[3]);
        Assert.Contains("spot_none has no use (look_out, hide)", said[4]);
        Assert.Contains("spot_other has use=dig, which isn't one (look_out, hide)", said[5]);
    }
}
