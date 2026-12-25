//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The hole finder (MeshHoles, MeshBacks): on boxes with a known fault, and on ones that look
//  faulty by their edges and aren't.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshHolesTests
{
    private readonly StringBuilder _vertices = new();
    private readonly StringBuilder _faces = new();
    private int _count;

    // A box in metres, its six sides wound outwards: 0 bottom, 1 top, 2 back, 3 front, 4 -X, 5 +X.
    private MeshHolesTests Box(Vector3 min, Vector3 max, int without = -1, bool inside = false, int turned = -1)
    {
        for (var i = 0; i < 8; i++)
            _vertices.Append(FormattableString.Invariant($"    v {((i & 1) != 0 ? max : min).X} {((i & 2) != 0 ? max : min).Y} {((i & 4) != 0 ? max : min).Z}\n"));
        int[][] sides = [[0, 1, 5, 4], [2, 6, 7, 3], [0, 2, 3, 1], [4, 5, 7, 6], [0, 4, 6, 2], [1, 3, 7, 5]];
        for (var s = 0; s < 6; s++)
        {
            if (s == without) continue;
            var corners = sides[s].Select(c => c + _count);
            _faces.Append($"    f {string.Join(' ', inside != (s == turned) ? corners.Reverse() : corners)} gradient=side{s}\n");
        }
        _count += 8;
        return this;
    }

    private MeshFile Mesh(string parts = "") => MeshFile.Parse($"version 1\npalette palette\nvertices {{\n{_vertices}}}\nfaces{parts} {{\n{_faces}}}\n", "box.mesh");
    private List<MeshHoles.Place> Find(float least = 1f) => MeshHoles.Find(Mesh(), least);

    private static readonly Vector3 Zero = Vector3.Zero, One = Vector3.One;

    [Fact]
    public void AClosedBoxHasNone() => Assert.Empty(Box(Zero, One).Find());

    [Fact]
    public void ABoxWithoutAFrontIsAHoleSeenFromTheFront()
    {
        var place = Assert.Single(Box(Zero, One, without: 3).Find());
        Assert.Equal(MeshBackKind.Hole, place.Back.Kind);
        Assert.True(place.Back.From.Z > 0.5f);
        Assert.InRange(place.Back.Area, 0.8f, 1.5f);
        Assert.False(place.Back.OnlyFromBelow);
        Assert.InRange(place.Back.At.X, 0f, 1f);
    }

    // A unit box without some of its sides, a triangle's face its side's number.
    private static MeshBacks Backs(params int[] without)
    {
        Vector3[] at = [new(0, 0, 1), new(1, 0, 1), new(1, 1, 1), new(0, 1, 1), new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
        int[][] sides = [[0, 1, 2, 3], [7, 6, 5, 4], [4, 5, 1, 0], [3, 2, 6, 7], [1, 5, 6, 2], [4, 0, 3, 7]];
        var kept = Enumerable.Range(0, 6).Except(without).ToArray();
        return new MeshBacks(at, [.. kept.SelectMany(s => new[] { sides[s][0], sides[s][1], sides[s][2], sides[s][0], sides[s][2], sides[s][3] })], [.. kept.SelectMany(s => new[] { s, s })]);
    }

    // Eight pixels are drawn at a time, and arrays used again: every pixel has the nearest face over its middle all the same.
    [Theory]
    [InlineData(37)]
    [InlineData(200)]
    public void APictureHasTheNearestFaceAtEveryPixel(int size)
    {
        var random = new Random(5);
        Vector3[] eyes = [Vector3.UnitZ, Vector3.Normalize(new Vector3(1f, 0.4f, -0.7f))];
        // None is seen from its edge: where such a one ends, rounding tells.
        var at = new List<Vector3>();
        while (at.Count < 120)
        {
            Vector3[] its = [.. Enumerable.Range(0, 3).Select(_ => new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()))];
            var normal = Vector3.Cross(its[1] - its[0], its[2] - its[0]);
            if (eyes.All(e => MathF.Abs(Vector3.Dot(normal, e)) > 0.05f * normal.Length())) at.AddRange(its);
        }
        var backs = new MeshBacks([.. at], [.. Enumerable.Range(0, 120)], [.. Enumerable.Range(0, 40)]);
        foreach (var eye in eyes)
        {
            var p = backs.Draw(eye, size)!;
            var (seen, fronts) = (0, new int[40]);
            for (var y = 0; y < p.Height; y++)
                for (var x = 0; x < p.Width; x++)
                {
                    var i = y * p.Width + x;
                    if (p.Face[i] >= 0 && !p.Back[i]) fronts[p.Face[i]]++;
                    var from = p.Place(x, y, 0f);
                    var (face, far, back, edge) = (-1, float.MinValue, false, false);
                    for (var t = 0; t < 40; t++)
                    {
                        var (a, b, c) = (at[t * 3], at[t * 3 + 1], at[t * 3 + 2]);
                        var normal = Vector3.Cross(b - a, c - a);
                        var along = Vector3.Dot(normal, p.Eye);
                        var depth = Vector3.Dot(normal, a - from) / along;
                        var hit = from + p.Eye * depth;
                        var whole = normal.LengthSquared();
                        var least = MathF.Min(Vector3.Dot(Vector3.Cross(b - a, hit - a), normal), MathF.Min(Vector3.Dot(Vector3.Cross(c - b, hit - b), normal), Vector3.Dot(Vector3.Cross(a - c, hit - c), normal))) / whole;
                        edge |= MathF.Abs(least) < 0.02f;
                        if (least < 0f) continue;
                        edge |= MathF.Abs(depth - far) < 0.002f;
                        if (depth > far) (face, far, back) = (t, depth, along < 0f);
                    }
                    if (edge) continue;
                    seen++;
                    Assert.Equal(face, p.Face[i]);
                    if (face >= 0) Assert.Equal(back, p.Back[i]);
                }
            Assert.True(seen > p.Width * p.Height / 20, $"{seen} of {p.Width} x {p.Height}");
            Assert.Equal(fronts, p.Fronts(40));
        }
    }

    [Fact]
    public void APlaceLookedAtCloselySaysWhetherSomethingIsOpen()
    {
        Assert.InRange(Backs().Winding(new Vector3(0.5f), _ => true), 0.99f, 1.01f);
        Assert.InRange(Backs().Winding(new Vector3(0.5f, 0.5f, 2f), _ => true), -0.01f, 0.01f);
        var open = Backs(0);
        var place = open.Find(1e-4f)[0];
        var close = open.LookAt(place);
        Assert.True(close.Room > 0.5f);
        // Beside what one sees of its inside are its own outer sides.
        Assert.All(close.Around, a => Assert.NotEqual(0, a.Face));
    }

    // Is it new, or was as much to be seen from there before?
    [Fact]
    public void WhatAnotherMeshShowsFromTheSameSide()
    {
        var open = Backs(0);
        var place = open.Find(1e-4f)[0];
        Assert.Equal(0f, Backs().Near(open, place, 0.02f));
        Assert.InRange(open.Near(open, place, 0.02f), place.Area * 0.95f, place.Area * 1.05f);
        // The open side is another one: nothing at that place.
        Assert.InRange(Backs(1).Near(open, place, 0.02f), 0f, place.Area * 0.2f);
    }

    [Fact]
    public void ABoxInsideOutIsWoundBackwards()
    {
        var place = Assert.Single(Box(Zero, One, inside: true).Find());
        Assert.Equal(MeshBackKind.Turned, place.Back.Kind);
        Assert.Equal(6, place.Back.Faces.Count);
    }

    [Fact]
    public void OneTurnedSideIsNamed()
    {
        var place = Assert.Single(Box(Zero, One, turned: 5).Find());
        Assert.Equal(MeshBackKind.Turned, place.Back.Kind);
        Assert.Equal("side5", place.Gradients);
    }

    [Fact]
    public void AnOpenBottomIsSeenFromBelowOnly()
    {
        var place = Assert.Single(Box(Zero, One, without: 0).Find());
        Assert.True(place.Back.OnlyFromBelow);
    }

    // As limbs are made: the open end inside the body. Counting open edges would call it a fault.
    [Fact]
    public void AnOpenEndSunkIntoAnotherPieceIsNone() =>
        Assert.Empty(Box(Zero, One).Box(new(0.3f, 0.3f, 0.9f), new(0.7f, 0.7f, 2f), without: 2).Find());

    [Fact]
    public void AnOpenEndThatStopsShortIsAHole()
    {
        // 6 cm short of the body: seen from the side, at a slant, into the open end.
        var places = Box(Zero, One).Box(new(0.3f, 0.3f, 1.06f), new(0.7f, 0.7f, 2f), without: 2).Find();
        Assert.Contains(places, p => p.Back.Kind == MeshBackKind.Hole);
    }

    [Fact]
    public void ClothOfOneLayerIsASheetAndOfTwoIsNone()
    {
        const string v = "version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n}\nfaces {\n    f 0 1 2 3 gradient=a\n";
        Assert.Equal(MeshBackKind.Sheet, Assert.Single(MeshHoles.Find(MeshFile.Parse(v + "}\n", "a.mesh"))).Back.Kind);
        Assert.Empty(MeshHoles.Find(MeshFile.Parse(v + "    f 3 2 1 0 gradient=a\n}\n", "a.mesh")));
    }

    [Fact]
    public void WhatIsNeverDrawnIsNotLookedAt()
    {
        Box(Zero, One, without: 3);
        Assert.Empty(MeshHoles.Find(Mesh(" part=wall role=collision")));
        Assert.Equal("wall", Assert.Single(MeshHoles.Find(Mesh(" part=wall role=both"))).Part);
    }

    [Fact]
    public void ASmallOneIsLeftOut()
    {
        // 2 cm square in a metre: found at 1 cm2, not at 10.
        Box(Zero, One).Box(new(0.4f, 0.4f, 1f), new(0.42f, 0.42f, 1.1f), without: 3);
        Assert.NotEmpty(Find(1f));
        Assert.Empty(Find(10f));
    }

    // On a big mesh a pixel is centimetres: a few of them are the raster's, whatever --least says.
    [Theory]
    [InlineData(0.07f, false)]
    [InlineData(0.4f, true)]
    public void APlaceOfAFewPixelsIsNone(float side, bool told)
    {
        Box(new(-20f, -1f, -20f), new(20f, 0f, 20f)).Box(new(0f, -0.1f, 0f), new(side, 0.2f, side), without: 1);
        Assert.Equal(told, Find(1f).Count > 0);
    }

    [Fact]
    public void WhatAnotherMeshCoversIsNoneWithIt()
    {
        // A head open in front, and the face that is a mesh of its own.
        Box(Zero, One, without: 3);
        var head = Mesh("");
        var face = MeshFile.Parse("version 1\npalette palette\nvertices {\n    v 0 0 1\n    v 1 0 1\n    v 1 1 1\n    v 0 1 1\n}\nfaces {\n    f 0 1 2 3 gradient=a\n}\n", "face.mesh");
        var hole = Assert.Single(MeshHoles.Find(head));
        Assert.Equal(0, hole.Mesh);
        Assert.Empty(MeshHoles.Find(head, face));
    }

    [Fact]
    public void AViewFromBelowSpeaksOnlyWhereNoOtherShowsIt()
    {
        // Open below, its front ending 5 cm above the ground: told by the 5 cm one sees standing before
        // it, not by the whole inside.
        Box(Zero, One, without: 0);
        _vertices.Replace("v 0 0 1\n", "v 0 0.05 1\n").Replace("v 1 0 1\n", "v 1 0.05 1\n");
        var place = Assert.Single(Find());
        Assert.False(place.Back.OnlyFromBelow);
        Assert.InRange(place.Back.Area, 0.02f, 0.08f);
    }

    [Fact]
    public void NeighboursWoundAgainstEachOtherAreCounted()
    {
        Vector3[] positions = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
        Assert.Empty(new MeshBacks(positions, [0, 1, 2, 0, 2, 3], [0, 1]).Against());
        var (at, _, _) = Assert.Single(new MeshBacks(positions, [0, 1, 2, 0, 3, 2], [0, 1]).Against());
        Assert.Equal(new Vector3(0.5f, 0.5f, 0), at);
    }

    [Fact]
    public void AKitsFaceIsNamedByTheFileItIsWrittenIn()
    {
        var mesh = Box(Zero, One, without: 3).Mesh();
        Assert.EndsWith($"first at line {mesh.Groups[0].Faces[0].Line}", MeshHoles.Describe(MeshHoles.Find(mesh)[0]));
        foreach (var face in mesh.Groups[0].Faces) face.File = "items/boot.mesh";
        Assert.EndsWith($"first at line {mesh.Groups[0].Faces[0].Line} of boot.mesh", MeshHoles.Describe(MeshHoles.Find(mesh)[0]));
    }

    private const string Quad = "version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n}\nfaces {\n";

    [Fact]
    public void TheExitCodeSaysFaultOnlyForAFault()
    {
        using var folder = new Folder();
        var closed = folder.Write("closed.mesh", Text(new MeshHolesTests().Box(Zero, One)));
        var open = folder.Write("open.mesh", Text(new MeshHolesTests().Box(Zero, One, without: 3)));
        var below = folder.Write("below.mesh", Text(new MeshHolesTests().Box(Zero, One, without: 0)));
        var cloth = folder.Write("cloth.mesh", Quad + "    f 0 1 2 3 gradient=a\n}\n");
        var against = folder.Write("against.mesh", Quad + "    f 0 1 2 gradient=a\n    f 0 3 2 gradient=a\n}\n");
        var broken = folder.Write("broken.mesh", "version 1\nvertices {\n");

        Assert.Equal(0, MeshHoles.Run([closed]));
        Assert.Equal(1, MeshHoles.Run([open]));
        Assert.Equal(0, MeshHoles.Run([below]));
        Assert.Equal(0, MeshHoles.Run([cloth]));
        Assert.Equal(0, MeshHoles.Run([cloth, "--sheets"]));
        Assert.Equal(1, MeshHoles.Run([against]));
        Assert.Equal(2, MeshHoles.Run([broken, open]));
        Assert.Equal(2, MeshHoles.Run([open, "--with", open + ".gone"]));
        // The other mesh's own neighbours are not this one's fault.
        Assert.Equal(0, MeshHoles.Run([closed, "--with", against]));
    }

    [Fact]
    public void MeshesOfOneNameHaveAPictureEach()
    {
        using var folder = new Folder();
        var text = Text(new MeshHolesTests().Box(Zero, One, without: 3));
        folder.Write("a/wall.mesh", text);
        folder.Write("b/wall.mesh", text);
        folder.Write("c/wall-2.mesh", text);
        var pictures = Path.Combine(folder.Root, "pictures");
        Assert.Equal(1, MeshHoles.Run([folder.Root, "--pictures", pictures]));
        Assert.Equal(["wall-2.holes.png", "wall-3.holes.png", "wall.holes.png"], Directory.GetFiles(pictures).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
    }

    private static string Text(MeshHolesTests box) => $"version 1\npalette palette\nvertices {{\n{box._vertices}}}\nfaces {{\n{box._faces}}}\n";

    private sealed class Folder : IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("noz_mesh_holes_").FullName;

        public string Write(string name, string text)
        {
            var path = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    // ---- a mesh put together from others ----

    private const string Holder = "version 1\npalette palette\nbones {\n    bone root { head 0 0 0; length 1 }\n    bone arm parent=root { head 2 0 0; length 1 }\n}\nprops {\n    prop whole \"whole.mesh\" bone=root\n    prop open \"open.mesh\" bone=arm { rotation 0 180 0 }\n}\n";

    [Fact]
    public void WhatAMeshHoldsIsLookedAtWhereItHoldsIt()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("whole.mesh"), Box(Zero, One).Mesh().Write());
        _vertices.Clear(); _faces.Clear(); _count = 0;
        File.WriteAllText(folder.File("open.mesh"), Box(Zero, One, without: 3).Mesh().Write());
        File.WriteAllText(folder.File("cart.mesh"), Holder);
        var cart = MeshFile.LoadResolved(folder.File("cart.mesh"));
        var place = Assert.Single(MeshHoles.Find(cart));
        Assert.Equal("open", place.Prop);
        Assert.EndsWith("open.mesh", place.File);
        // Turned half round on a bone at x 2: its open front looks back, and it stands between x 1 and 2.
        Assert.True(place.Back.From.Z < -0.5f);
        Assert.InRange(place.Back.At.X, 1f, 2f);
        Assert.Equal(1, MeshHoles.Run([folder.File("cart.mesh")]));

        var whole = new MeshWhole(cart);
        Assert.Equal((0, 11, 6), (whole.Own, whole.Drawn, whole.Props[0].Count));
        Assert.Equal("whole", whole.PropOf(5)?.Name);
        Assert.Equal("open", whole.PropOf(6)?.Name);
        Assert.Equal("arm", Assert.Single(whole.Mesh.WeightsOf(8)!).Bone);
    }

    [Fact]
    public void AMeshWithNothingToLookAtIsNeverSaidToBeSound()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("bones.mesh"), "version 1\npalette palette\nbones {\n    bone root { head 0 0 0; length 1 }\n}\n");
        Assert.Equal(2, MeshHoles.Run([folder.File("bones.mesh")]));
        File.WriteAllText(folder.File("box.mesh"), Box(Zero, One).Mesh().Write());
        Assert.Equal(0, MeshHoles.Run([folder.File("box.mesh"), folder.File("bones.mesh")]));
    }

    // ---- as a game shows it ----

    [Fact]
    public void ACameraIsSaidInWords()
    {
        var sight = MeshSight.Parse("follow", "pitch 5..40 yaw -60..60 distance 6 fov 50");
        Assert.Equal(("follow", 5f, 40f, -60f, 60f, 6f, 50f), (sight.Name, sight.PitchFrom, sight.PitchTo, sight.YawFrom, sight.YawTo, sight.Distance, sight.Fov));
        Assert.All(sight.Of(0f, 1f), s => Assert.True(s.From.Z > 0f && s.From.Y > 0f && MathF.Abs(s.From.Length() - 1f) < 1e-4f));
        Assert.All(sight.Of(180f, 1f), s => Assert.True(s.From.Z < 0f));
        Assert.Single(MeshSight.Parse("", "pitch 90").Of(0f, 1f));
        foreach (var wrong in new[] { "distance 6", "pitch", "pitch high", "pitch 40..5", "pitch 5 roll 3", "pitch 5 distance 0" })
            Assert.Throws<ArgumentException>(() => MeshSight.Parse("", wrong));
    }

    [Fact]
    public void FromAKnownCameraOnlyWhatItSeesIsToldAndHowLargeItIsThere()
    {
        var mesh = Box(Zero, One, without: 3).Mesh();
        MeshBackPlace From(string camera) => Assert.Single(MeshHoles.Find(new MeshWhole(mesh), MeshSight.Parse("", camera))).Back;
        var near = From("pitch 5 yaw 0 distance 5 fov 60");
        var far = From("pitch 5 yaw 0 distance 10 fov 60");
        Assert.False(near.Hidden);
        // 1 m2 in a picture 5.77 m high.
        Assert.InRange(near.Share, 0.025f, 0.035f);
        Assert.InRange(near.Share / far.Share, 3.5f, 4.5f);
    }

    [Fact]
    public void OptionsOfAStateReachTheMesh()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("whole.mesh"), Box(Zero, One).Mesh().Write());
        _vertices.Clear(); _faces.Clear(); _count = 0;
        File.WriteAllText(folder.File("open.mesh"), Box(Zero, One, without: 3).Mesh().Write());
        File.WriteAllText(folder.File("cart.mesh"), Holder);
        var cart = folder.File("cart.mesh");
        Assert.Equal(1, MeshHoles.Run([cart]));
        Assert.Equal(0, MeshHoles.Run([cart, "--without", "arm"]));
        Assert.Equal(1, MeshHoles.Run([cart, "--without", "arm", "--with", cart + ":arm"]));
        Assert.Equal(2, MeshHoles.Run([cart, "--without", "root"]));
        Assert.Equal(2, MeshHoles.Run([cart, "--without", "nobody"]));
        // Its open side looks back (-Z).
        Assert.Equal(0, MeshHoles.Run([cart, "--camera", "pitch 5 yaw -10..10 distance 5"]));
        Assert.Equal(1, MeshHoles.Run([cart, "--camera", "pitch 5 yaw 170..190 distance 5"]));
        Assert.Equal(2, MeshHoles.Run([cart, "--camera", "distance 5"]));
        Assert.Equal(1, MeshHoles.Run([cart, "--camera", "pitch 5 yaw -10..10 distance 5", "--camera", "pitch 5 yaw 170..190 distance 5"]));
    }

    [Fact]
    public void TheCamerasAreTheGamesOwnWhereItNamesThem()
    {
        using var folder = new TempFolder();
        var open = folder.File("open.mesh");
        File.WriteAllText(open, Box(Zero, One, without: 3).Mesh().Write());
        Assert.Equal(1, MeshHoles.Run([open]));
        // Its open side is +Z: from behind it is nobody's fault, and front turns the cameras with the game's things.
        File.WriteAllText(folder.File("art.cfg"), "[camera]\n# from behind\nback = pitch 5 yaw 170..190 distance 5\nahead = pitch 5 yaw -10..10 distance 5\n");
        Assert.Equal(1, MeshHoles.Run([open]));
        Assert.Equal(0, MeshHoles.Run([open, "--camera", "back"]));
        Assert.Equal(1, MeshHoles.Run([open, "--camera", "any"]));
        Assert.Equal(2, MeshHoles.Run([open, "--camera", "nobody"]));
        File.WriteAllText(folder.File("art.cfg"), "[look]\nfront = -z\n[camera]\nback = pitch 5 yaw 170..190 distance 5\n");
        Assert.Equal(1, MeshHoles.Run([open, "--project", folder.File("")]));
    }

    [Fact]
    public void WhatWasThereBeforeIsKnownAgain()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("whole.mesh"), Box(Zero, One).Mesh().Write());
        _vertices.Clear(); _faces.Clear(); _count = 0;
        var openBox = Box(Zero, One, without: 3).Mesh().Write();
        File.WriteAllText(folder.File("open.mesh"), openBox);
        _vertices.Clear(); _faces.Clear(); _count = 0;
        File.WriteAllText(folder.File("aside.mesh"), Box(new(5f, 0f, 0f), new(6f, 1f, 1f), without: 3).Mesh().Write());
        File.WriteAllText(folder.File("cart.mesh"), Holder);
        var cart = folder.File("cart.mesh");
        // The state without the whole box has the hole it had with it, and no other.
        Assert.Equal(1, MeshHoles.Run([cart, "--without", "whole"]));
        Assert.Equal(0, MeshHoles.Run([cart, "--without", "whole", "--since", "whole"]));
        Assert.Equal(1, MeshHoles.Run([cart, "--without", "arm", "--with", folder.File("aside.mesh"), "--since", "whole"]));

        Git("init", "-q"); Git("add", "."); Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a cart");
        Assert.Equal(0, MeshHoles.Run([cart, "--since", "HEAD"]));
        File.WriteAllText(folder.File("whole.mesh"), openBox);
        Assert.Equal(1, MeshHoles.Run([cart, "--since", "HEAD"]));
        Assert.Equal(2, MeshHoles.Run([cart, "--since", "nothing"]));

        void Git(params string[] arguments) => Assert.Equal(0, MeshPast.Git(folder.File(""), arguments).Code);
    }

    // All the clips of a revision at once are what each is by itself; one that is not there is left out, and told of when it is asked for.
    [Fact]
    public void ManyFilesOfARevisionAreWhatEachIsByItself()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.File("clips"));
        // Larger than a pipe holds, with letters of more than a byte, with a mark at its front, empty, with a space in its name.
        (string Name, string Text)[] files = [("clips/a.anim", string.Concat(Enumerable.Range(0, 40000).Select(i => $"r {i} é\n"))), ("clips/b b.anim", "\uFEFFversion 1\r\n"), ("clips/c.anim", ""), ("clips/d.anim", "last")];
        foreach (var (name, text) in files) File.WriteAllText(folder.File(name), text);
        File.WriteAllText(folder.File("a.mesh"), "version 1\n");
        Git("init", "-q"); Git("config", "core.autocrlf", "false"); Git("add", "."); Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "clips");
        foreach (var (name, _) in files) File.WriteAllText(folder.File(name), "another now");

        var (mesh, places) = (folder.File("a.mesh"), new List<string[]>());
        foreach (var many in new[] { true, false })
        {
            var past = new MeshPast(folder.File(many ? "many" : "each"));
            var hash = MeshPast.HashOf(mesh, "HEAD");
            var then = Path.GetDirectoryName(past.Mesh(mesh, hash))!;
            string[] its = [.. files.Select(f => Path.GetFullPath(Path.Combine(then, f.Name)))];
            var none = Path.Combine(then, "clips", "none.anim");
            if (many) past.Others([none, .. its], mesh, hash);
            Assert.Equal(many, File.Exists(its[0]));
            foreach (var path in its) past.Other(path, mesh, hash);
            Assert.Throws<InvalidDataException>(() => past.Other(none, mesh, hash));
            places.Add([.. its.Select(File.ReadAllText)]);
        }
        Assert.Equal(places[1], places[0]);
        Assert.Equal(files[0].Text, places[0][0]);
        Assert.Equal("last", places[0][3]);

        void Git(params string[] arguments) => Assert.Equal(0, MeshPast.Git(folder.File(""), arguments).Code);
    }

    private sealed class TempFolder : IDisposable
    {
        private readonly string _path = Directory.CreateTempSubdirectory("mesh_holes_").FullName;
        public string File(string name) => Path.Combine(_path, name);
        public void Dispose()
        {
            // git writes its own read-only.
            foreach (var file in Directory.EnumerateFiles(_path, "*", SearchOption.AllDirectories)) System.IO.File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_path, recursive: true);
        }
    }

    // The numbers of a few faces from a picture of nothing but where they are are those from the whole picture, whatever stands before them.
    [Fact]
    public void WhatIsAskedOfAFewFacesIsWhatTheWholePictureShows()
    {
        var random = new Random(5);
        var (at, corners) = (new List<Vector3>(), new List<int>());
        for (var t = 0; t < 400; t++)
        {
            var middle = new Vector3(random.NextSingle(), random.NextSingle() * 2f, random.NextSingle());
            for (var e = 0; e < 3; e++)
            {
                corners.Add(at.Count);
                at.Add(middle + 0.15f * new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
            }
        }
        var backs = new MeshBacks([.. at], [.. corners], [.. Enumerable.Range(0, 400).Select(t => t / 2)]);
        var asked = new bool[200];
        foreach (var f in new[] { 3, 4, 90 }) asked[f] = true;
        var some = backs.Fronts(MeshBacks.Views, asked, 4);
        var seen = 0;
        for (var v = 0; v < some.Length; v++)
        {
            var whole = backs.Draw(MeshBacks.Views[v], 0)!;
            var fronts = whole.Fronts(200);
            Assert.Equal(whole.Pixel, some[v].Pixel);
            Assert.Equal(asked.Select((a, f) => a ? fronts[f] : 0), some[v].Fronts);
            seen += some[v].Fronts.Sum();
        }
        Assert.True(seen > 1000, "none of them was seen");
        Assert.All(backs.Fronts(MeshBacks.Views, new bool[200], 4), s => Assert.Equal(0, s.Fronts.Sum()));
    }

    // A close picture leaves out bunches of triangles that lie beside it: with the triangles in an order in which every bunch
    // goes over the whole mesh none is left out, and the picture is the same.
    [Fact]
    public void AClosePictureLeavesOutNothingThatIsInIt()
    {
        var random = new Random(11);
        var (at, order) = (new List<Vector3>(), new List<int>());
        Vector3 Any(float size) => new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * size;
        for (var cell = 0; cell < 100; cell++)
        {
            var middle = Any(2f);
            for (var t = 0; t < 16; t++) { var here = middle + Any(0.2f); at.AddRange([here, here + Any(0.1f), here + Any(0.1f)]); }
        }
        for (var t = 0; t < 1600; t++) order.Add(t % 16 * 100 + t / 16);
        var near = new MeshBacks([.. at], [.. Enumerable.Range(0, 4800)], [.. Enumerable.Range(0, 1600)]);
        var far = new MeshBacks([.. at], [.. order.SelectMany(t => new[] { t * 3, t * 3 + 1, t * 3 + 2 })], [.. order]);
        var (into, seen) = (new MeshBacks.Scratch(), 0);
        foreach (var eye in MeshBacks.Views)
        {
            var place = at[random.Next(at.Count)];
            var (a, b) = (near.Draw(eye, 200, place, 0.15f, into)!, far.Draw(eye, 200, place, 0.15f)!);
            var count = b.Width * b.Height;
            Assert.Equal((b.Width, b.Height, b.Pixel, b.Left, b.Bottom), (a.Width, a.Height, a.Pixel, a.Left, a.Bottom));
            Assert.True(a.Face.AsSpan(0, count).SequenceEqual(b.Face.AsSpan(0, count)));
            Assert.True(a.Back.AsSpan(0, count).SequenceEqual(b.Back.AsSpan(0, count)));
            Assert.True(a.Depth.AsSpan(0, count).SequenceEqual(b.Depth.AsSpan(0, count)));
            seen += b.Face.AsSpan(0, count).Count(-1);
        }
        Assert.InRange(seen, 1, 200 * 200 * MeshBacks.Views.Length - 1);
    }
}
