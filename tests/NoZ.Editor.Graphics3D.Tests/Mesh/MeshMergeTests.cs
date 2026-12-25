//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two at one mesh: MeshMerge (three texts into one) and the document that takes in what another
//  program wrote while it is edited (MeshDocument.Outside.cs).
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshMergeTests : IDisposable
{
    private const string File0 = "grid.mesh";
    private readonly string _folder = Directory.CreateTempSubdirectory("noz_merge_").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    // n by n squares, a height a vertex so that no two places are alike.
    private static string Grid(int n, string extra = "")
    {
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var z = 0; z <= n; z++)
            for (var x = 0; x <= n; x++) text.Append(FormattableString.Invariant($"    v {x} {(x * 7 + z * 3) % 5 * 0.05f} {z}\n"));
        text.Append("}\nfaces {\n");
        for (var z = 0; z < n; z++)
            for (var x = 0; x < n; x++)
            {
                int V(int vx, int vz) => vz * (n + 1) + vx;
                text.Append($"    f {V(x, z)} {V(x, z + 1)} {V(x + 1, z + 1)} {V(x + 1, z)} gradient=stone tone=0.5\n");
            }
        return MeshFile.Parse(text.Append("}\n").Append(extra).ToString(), File0).Write();
    }

    private static MeshFile Parse(string text) => MeshFile.Parse(text, File0);

    private static string Move(string text, int vertex, Vector3 by)
    {
        var mesh = Parse(text);
        var positions = mesh.Vertices.ToList();
        positions[vertex] += by;
        return mesh.WithVertices(positions).Write();
    }

    private static string Op(string text, MeshElementKind kind, int[] elements, Func<MeshFile, MeshSelection, MeshOpResult> op)
    {
        var mesh = Parse(text);
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(kind == MeshElementKind.Face ? MeshSelectModes.Face : MeshSelectModes.Vertex);
        selection.Apply(kind, elements, MeshSelectOp.Set);
        var result = op(mesh, selection);
        return result.Mesh?.Write() ?? text;
    }

    private static string Paint(string text, int face, string gradient, string tone) =>
        ReplaceFace(text, face, line => line.Replace("gradient=stone", $"gradient={gradient}").Replace("tone=0.5", $"tone={tone}"));

    private static string ReplaceFace(string text, int face, Func<string, string> change)
    {
        var lines = text.Split('\n');
        var at = lines.Select((line, i) => (line, i)).Where(l => l.line.TrimStart().StartsWith("f ")).ElementAt(face).i;
        lines[at] = change(lines[at]);
        return string.Join('\n', lines);
    }

    // What nobody touched is the line it was: a face begins with the corner it was written with, its tones with it.
    [Fact]
    public void AMergeChangesOnlyTheLinesOfWhatWasChanged()
    {
        var from = ReplaceFace(Grid(4), 5, _ => "    f 12 7 6 11 gradient=stone { tone 0.1 0.2 0.3 0.4 }");
        from = Parse(from).Write();
        var merged = MeshMerge.Merge(from, Move(from, 1, new(0f, 0.3f, 0f)), Move(from, 24, new(0f, 0.3f, 0f)), File0);
        var (was, now) = (from.Split('\n'), merged.Text!.Split('\n'));
        Assert.Contains(was, l => l.Contains("f 12 7 6 11"));
        Assert.Equal(2, was.Zip(now).Count(l => l.First != l.Second));
        Assert.Equal(was.Length, now.Length);
    }

    // The surface whatever its order: every face by its corners' places and its colour.
    private static List<string> Surface(string text)
    {
        var mesh = Parse(text);
        return [.. mesh.Groups.SelectMany(g => g.Faces).Select(f =>
        {
            var corners = f.Vertices.Select(v => FormattableString.Invariant($"{mesh.Vertices[v].X:0.###},{mesh.Vertices[v].Y:0.###},{mesh.Vertices[v].Z:0.###}")).ToList();
            var first = corners.IndexOf(corners.Min(StringComparer.Ordinal)!);
            return string.Join(' ', corners.Skip(first).Concat(corners.Take(first))) + $" {f.Gradient} {f.Tone:0.###}";
        }).Order(StringComparer.Ordinal)];
    }

    private static MeshMerge.Result Merge(string b, string mine, string theirs) => MeshMerge.Merge(b, mine, theirs, File0);

    // ---- the merge ----

    [Fact]
    public void WhatOneSideAloneChangedIsTaken()
    {
        var b = Grid(4);
        var mine = Paint(Move(b, 6, new Vector3(0, 0.3f, 0)), 0, "wood", "0.8");
        var theirs = Paint(Move(b, 18, new Vector3(0, -0.2f, 0)), 15, "metal", "0.2");
        var both = Paint(Paint(Move(Move(b, 6, new Vector3(0, 0.3f, 0)), 18, new Vector3(0, -0.2f, 0)), 0, "wood", "0.8"), 15, "metal", "0.2");
        var result = Merge(b, mine, theirs);
        Assert.Empty(result.Clashes);
        Assert.Equal(both, result.Text);
        Assert.Equal(theirs, Merge(b, b, theirs).Text);
        Assert.Equal(mine, Merge(b, mine, b).Text);
    }

    [Fact]
    public void WhatBothChangedIsMineAndNamed()
    {
        var b = Grid(4);
        var mine = Paint(Move(b, 6, new Vector3(0, 0.3f, 0)), 3, "wood", "0.8");
        var theirs = Paint(Move(b, 6, new Vector3(0, -0.4f, 0)), 3, "metal", "0.5");
        var result = Merge(b, mine, theirs);
        Assert.Equal(mine, result.Text);
        Assert.Equal(2, result.Clashes.Count);
        // One moved the tone, the other the gradient: both hold.
        var tone = Merge(b, Paint(b, 3, "stone", "0.9"), Paint(b, 3, "metal", "0.5"));
        Assert.Empty(tone.Clashes);
        Assert.Equal(Paint(b, 3, "metal", "0.9"), tone.Text);
    }

    [Fact]
    public void AVertexAddedOrTakenAwayDoesNotMixUpTheOthers()
    {
        var b = Grid(4);
        // Theirs takes the first square's corner away: every index after it is one less.
        var theirs = Op(b, MeshElementKind.Vertex, [0], MeshOps.Delete);
        Assert.Equal(24, Parse(theirs).Vertices.Count);
        var mine = Move(b, 18, new Vector3(0.1f, 0.5f, 0.1f));
        var result = Merge(b, mine, theirs);
        Assert.Empty(result.Clashes);
        Assert.Equal(Surface(Move(theirs, 17, new Vector3(0.1f, 0.5f, 0.1f))), Surface(result.Text!));
    }

    [Fact]
    public void BothCuttingOneFaceIsRefused()
    {
        var b = Grid(2);
        string Cut(int a, int c) => ReplaceFace(b, 0, line =>
        {
            var v = line.Trim().Split(' ')[1..5];
            var rest = " gradient=stone tone=0.5";
            return a == 0 ? $"    f {v[0]} {v[1]} {v[2]}{rest}\n    f {v[0]} {v[2]} {v[3]}{rest}" : $"    f {v[1]} {v[2]} {v[3]}{rest}\n    f {v[1]} {v[3]} {v[0]}{rest}";
        });
        var result = Merge(b, Cut(0, 2), Cut(1, 3));
        Assert.False(result.Merged);
        Assert.Contains("one face", result.Why);
        Assert.True(Merge(b, Cut(0, 2), Cut(0, 2)).Merged);
    }

    [Fact]
    public void WhatMineMovedOrPaintedIsNeverTakenAway()
    {
        var b = Grid(3);
        var theirs = Op(b, MeshElementKind.Vertex, [0], MeshOps.Delete);
        Assert.False(Merge(b, Move(b, 0, new Vector3(0, 1, 0)), theirs).Merged);
        Assert.False(Merge(b, Paint(b, 0, "wood", "0.5"), theirs).Merged);
        Assert.True(Merge(b, Paint(b, 8, "wood", "0.5"), theirs).Merged);
    }

    [Fact]
    public void TheRestOfTheFileIsMergedByName()
    {
        string With(string palette, string tip, string more) =>
            Grid(2, $"sockets {{\n    socket tip {{ position {tip} }}\n    socket side {{ position 0.25 0.5 0 }}\n{more}}}\n").Replace("palette palette", $"palette {palette}");
        var b = With("one", "0 1 0", "");
        var mine = With("one", "0 2 0", "    socket mine { position 1 0 0 }\n");
        var theirs = With("two", "0 1 0", "    socket theirs { position 0 0 1 }\n").Replace("0.25 0.5 0", "0.25 0.75 0");
        var result = Merge(b, mine, theirs);
        Assert.Empty(result.Clashes);
        Assert.Equal(With("two", "0 2 0", "    socket mine { position 1 0 0 }\n    socket theirs { position 0 0 1 }\n").Replace("0.25 0.5 0", "0.25 0.75 0"), result.Text);
        var clash = Merge(b, mine, With("one", "0 3 0", ""));
        Assert.Equal(mine, clash.Text);
        Assert.Contains("socket tip", Assert.Single(clash.Clashes));
    }

    // Two halves of one grid edited at random, the squares between them left alone: merging the
    // two is the same surface as making the one's edits and then the other's.
    [Fact]
    public void EditsOnTwoHalvesAreTheSameAsOneAfterTheOther()
    {
        const int n = 10;
        for (var seed = 0; seed < 150; seed++)
        {
            var b = Grid(n);
            var mine = Edit(b, new Random(seed * 2), x => x < n / 2f - 1.01f);
            var theirs = Edit(b, new Random(seed * 2 + 1), x => x > n / 2f + 1.01f);
            var expected = Edit(mine, new Random(seed * 2 + 1), x => x > n / 2f + 1.01f);
            var result = Merge(b, mine, theirs);
            Assert.True(result.Merged, $"seed {seed}: {result.Why}");
            Assert.True(result.Clashes.Count == 0, $"seed {seed}: {string.Join("; ", result.Clashes)}");
            Assert.True(Surface(expected).SequenceEqual(Surface(result.Text!)), $"seed {seed}: another surface");
            Assert.Equal(Parse(expected).Vertices.Count, Parse(result.Text!).Vertices.Count);
        }
    }

    // Picks by place, so the same seed makes the same edits whatever the indices are.
    private static string Edit(string text, Random random, Func<float, bool> inside)
    {
        for (var step = 0; step < 6; step++)
        {
            var mesh = Parse(text);
            var vertices = Enumerable.Range(0, mesh.Vertices.Count).Where(v => inside(mesh.Vertices[v].X))
                .OrderBy(v => mesh.Vertices[v].X).ThenBy(v => mesh.Vertices[v].Z).ThenBy(v => mesh.Vertices[v].Y).ToList();
            if (vertices.Count < 6) break;
            var pick = vertices[random.Next(vertices.Count)];
            var by = new Vector3(0, random.NextSingle() * 0.6f - 0.3f, random.NextSingle() * 0.3f);
            text = random.Next(5) switch
            {
                0 => Op(text, MeshElementKind.Vertex, [pick], MeshOps.Delete),
                1 => Op(text, MeshElementKind.Vertex, [pick], MeshOps.Dissolve),
                _ => Move(text, pick, by),
            };
        }
        return text;
    }

    // Anywhere on one mesh, over one another: put together or refused, but never a file that
    // doesn't read, and never without what mine moved.
    [Fact]
    public void EditsOverOneAnotherNeverLoseMine()
    {
        var (merged, refused) = (0, 0);
        for (var seed = 0; seed < 200; seed++)
        {
            var b = Grid(6);
            var mine = Edit(b, new Random(seed * 2), _ => true);
            var theirs = Edit(b, new Random(seed * 2 + 1), _ => true);
            var result = Merge(b, mine, theirs);
            if (!result.Merged) { refused++; continue; }
            merged++;
            var places = Parse(result.Text!).Vertices.ToHashSet();
            var old = Parse(b).Vertices.ToHashSet();
            foreach (var place in Parse(mine).Vertices)
                Assert.True(old.Contains(place) || places.Contains(place), $"seed {seed}: mine's vertex at {place} is gone");
        }
        Assert.True(merged > 20 && refused > 20, $"{merged} merged, {refused} refused: too one-sided to judge");
    }

    // ---- one of the two makes quads of it ----

    // Triangles, bent a little along x, so that rows go one way only.
    private static string Triangles(int n)
    {
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var z = 0; z <= n; z++)
            for (var x = 0; x <= n; x++) text.Append(FormattableString.Invariant($"    v {x} {x * x * 0.1f} {z}\n"));
        text.Append("}\nfaces {\n");
        for (var z = 0; z < n; z++)
            for (var x = 0; x < n; x++)
            {
                int V(int vx, int vz) => vz * (n + 1) + vx;
                text.Append($"    f {V(x, z + 1)} {V(x + 1, z + 1)} {V(x + 1, z)} gradient=stone tone=0.5\n");
                text.Append($"    f {V(x, z + 1)} {V(x + 1, z)} {V(x, z)} gradient=stone tone=0.5\n");
            }
        return MeshFile.Parse(text.Append("}\n").ToString(), File0).Write();
    }

    private static string Quads(string text, bool rows = false) => MeshQuads.Make(Parse(text), null, new MeshQuadOptions { Rows = rows }).Mesh.Write();

    private static int Corners(string text, int corners) => Parse(text).Groups.Sum(g => g.Faces.Count(f => f.Vertices.Length == corners));

    [Fact]
    public void QuadsKeepTheCornerTheyAreCutFrom()
    {
        var b = Triangles(4);
        var quads = Quads(b);
        Assert.Equal((0, 16), (Corners(quads, 3), Corners(quads, 4)));
        // Moved and painted by one, joined by the other: in any order the file has each quad as it was written.
        var mine = Move(b, 7, new Vector3(0, 0.02f, 0));
        foreach (var result in (MeshMerge.Result[])[Merge(b, mine, quads), Merge(b, quads, mine)])
        {
            Assert.Empty(result.Clashes);
            Assert.Equal(Written(Move(quads, 7, new Vector3(0, 0.02f, 0))), Written(result.Text!));
        }
        // A quad that one side only cuts from another corner.
        var turned = ReplaceFace(quads, 3, line =>
        {
            var w = line.Trim().Split(' ');
            return $"    f {w[2]} {w[3]} {w[4]} {w[1]} {string.Join(' ', w[5..])}";
        });
        Assert.Equal(Written(Paint(turned, 3, "wood", "0.5")), Written(Merge(quads, Paint(quads, 3, "wood", "0.5"), turned).Text!));

        static List<string> Written(string text) => [.. Parse(text).Groups.SelectMany(g => g.Faces).Select(f => string.Join(' ', f.Vertices) + f.Gradient).Order(StringComparer.Ordinal)];
    }

    // Another face of the same head, longer and with a spot of its own: it gets the quads, but for where the spot is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuadsAreCarriedToWhatIsMovedAndPainted(bool rows)
    {
        var b = Triangles(4);
        var longer = Parse(b);
        for (var v = 0; v < longer.Vertices.Count; v++) longer.Vertices[v] *= new Vector3(1f, 1f, 1.1f);
        var (quads, moved) = (Quads(b, rows), longer.Write());
        var result = MeshMerge.Carry(b, moved, quads, File0);
        Assert.True(result.Merged, result.Why);
        Assert.Equal((0, rows ? 4 : 16), (Corners(result.Text!, 3), Corners(result.Text!, 4)));
        Assert.Equal(4.4f, Parse(result.Text!).Vertices.Max(v => v.Z), 0.001f);
        // Its paint, and a bump where the quads have no point.
        result = MeshMerge.Carry(b, Paint(moved, 10, "wood", "0.8"), quads, File0);
        Assert.Equal(1, Parse(result.Text!).Faces.Count(f => f.Gradient == "wood" && f.Vertices.Length == 3));
        result = MeshMerge.Carry(b, Move(moved, 12, new Vector3(0f, 0.5f, 0f)), quads, File0);
        Assert.Contains(Parse(result.Text!).Vertices, v => MathF.Abs(v.Y - 0.9f) < 0.001f);
    }

    // Two triangles that another face still has where this one has their quad: what is done to the quad is done to them.
    [Fact]
    public void WhatIsDoneToAQuadIsCarriedToItsTriangles()
    {
        var (triangles, quads) = (Triangles(4), Quads(Triangles(4), false));
        var painted = Parse(Paint(quads, 3, "wood", "0.5"));
        var edit = new MeshEdit(painted, new MeshSelection(MeshTopology.Build(painted)));
        edit.SetFacePlane(3, "brow");
        var result = MeshMerge.Carry(quads, triangles, edit.Commit().Mesh.Write(), File0);
        Assert.True(result.Merged, result.Why);
        Assert.Empty(result.Clashes);
        var its = Parse(result.Text!).Faces.Where(f => f.Gradient == "wood").ToArray();
        Assert.Equal(2, its.Length);
        Assert.All(its, f => Assert.Equal((3, "brow", 0.5f), (f.Vertices.Length, f.Plane, f.CornerTone(0))));
        Assert.Equal(2, Parse(result.Text!).Faces.Count(f => f.Plane == "brow"));
    }

    // The point that one names is one the other's rows need no more; another had its name before.
    [Fact]
    public void AJoinGivesWayToANameAndNamesStayWithTheirPoints()
    {
        var b = Parse(Triangles(4)).WithNames(new Dictionary<int, string> { [24] = "chin" }).Write();
        var (quads, named) = (Quads(b, true), Parse(b).WithNames(new Dictionary<int, string> { [12] = "brow" }).Write());
        foreach (var result in (MeshMerge.Result[])[Merge(b, named, quads), Merge(b, quads, named)])
        {
            Assert.True(result.Merged, result.Why);
            var made = Parse(result.Text!);
            foreach (var (name, v) in ((string, int)[])[("brow", 12), ("chin", 24)])
                Assert.Equal(Parse(b).Vertices[v], made.Vertices[MeshCorners.Find(made, name)]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AJoinGivesWayToWhatTheOtherSideDid(bool rows)
    {
        var b = Triangles(4);
        var quads = Quads(b, rows);
        Assert.Equal(rows ? 4 : 16, Corners(quads, 4));
        var painted = Paint(b, 10, "wood", "0.8");
        var cut = Op(b, MeshElementKind.Face, [10], MeshOps.Delete);
        var moved = Move(b, 12, new Vector3(0, 0.5f, 0));
        foreach (var (edit, name) in ((string, string)[])[(painted, "painted"), (cut, "cut"), (moved, "moved")])
            foreach (var result in (MeshMerge.Result[])[Merge(b, edit, quads), Merge(b, quads, edit)])
            {
                Assert.True(result.Merged, $"{name}: {result.Why}");
                Assert.Contains("apart again", Assert.Single(result.Clashes));
                // Rows that share points that are gone come apart together: all of these do.
                Assert.Equal(!rows, Corners(result.Text!, 4) > 0);
                var (faces, places) = (Parse(result.Text!), Parse(edit));
                // All of the edit is there: its paint, its hole, its point.
                Assert.Equal(places.Groups.SelectMany(g => g.Faces).Count(f => f.Gradient == "wood"), faces.Groups.SelectMany(g => g.Faces).Count(f => f.Gradient == "wood"));
                Assert.Equal(Area(places), Area(faces), 0.001f);
                if (name == "moved") Assert.Contains(places.Vertices[12], faces.Vertices);
            }

        static float Area(MeshFile mesh) => mesh.Groups.SelectMany(g => g.Faces).Sum(f => MathF.Abs(MeshNormals.Newell(mesh.Vertices, f.Vertices).Y)) / 2f;
    }

    // Any edits beside quads made of the whole: never refused, and nothing of the edits is lost.
    [Fact]
    public void QuadsGoWithAnyEdit()
    {
        for (var seed = 0; seed < 120; seed++)
        {
            var b = Triangles(6);
            var quads = Quads(b, seed % 2 == 0);
            var edit = Edit(b, new Random(seed), _ => true);
            var result = seed % 3 == 0 ? Merge(b, quads, edit) : Merge(b, edit, quads);
            Assert.True(result.Merged, $"seed {seed}: {result.Why}");
            var (made, wanted) = (Parse(result.Text!), Parse(edit));
            var places = made.Vertices.ToHashSet();
            var old = Parse(b).Vertices.ToHashSet();
            foreach (var place in wanted.Vertices) Assert.True(old.Contains(place) || places.Contains(place), $"seed {seed}: the vertex at {place} is gone");
            Assert.Equal(Newell(wanted), Newell(made), 0.01f);
        }

        // The surface seen from above, whatever its faces are.
        static float Newell(MeshFile mesh) => mesh.Groups.SelectMany(g => g.Faces).Sum(f => MeshNormals.Newell(mesh.Vertices, f.Vertices).Y) / 2f;
    }

    // ---- the document ----

    private MeshDocument Open(string text)
    {
        var path = Path.Combine(_folder, File0);
        File.WriteAllText(path, text);
        var document = new MeshDocument { Path = path, Name = "grid", ShouldExport = false };
        document.Load();
        return document;
    }

    private static void Write(MeshDocument document, string text)
    {
        File.WriteAllText(document.Path, text);
        // Two writes within one tick of the clock are told apart all the same.
        File.SetLastWriteTimeUtc(document.Path, File.GetLastWriteTimeUtc(document.Path).AddSeconds(1));
    }

    // As the editor: a snapshot first, then the change.
    private static MeshDocument Step(MeshDocument document, int vertex, Vector3 by)
    {
        var snapshot = new MeshDocument();
        snapshot.Clone(document);
        document.IncrementVersion();
        var positions = document.Source.Vertices.ToList();
        positions[vertex] += by;
        document.SetVertexPositions(positions);
        return snapshot;
    }

    private static readonly Vector3 Up = new(0, 0.7f, 0);
    private static readonly Vector3 Side = new(0.3f, 0, 0.1f);

    [Fact]
    public void AnUnsavedEditOutlivesTheFileBeingWritten()
    {
        var b = Grid(4);
        using var document = Open(b);
        Step(document, 6, Up);
        document.BoundSelection().Apply(MeshElementKind.Vertex, [6, 18], MeshSelectOp.Set);
        var theirs = Op(b, MeshElementKind.Vertex, [0], MeshOps.Delete);
        Write(document, theirs);
        document.Reload();
        Assert.True(document.IsModified);
        Assert.Equal(Surface(Move(theirs, 5, Up)), Surface(document.Source.Write()));
        // The selection is on the same two vertices, one place down the list.
        Assert.Equal([5, 17], document.BoundSelection().SelectedVertices());

        document.Save();
        Assert.False(document.IsModified);
        Assert.Equal(Surface(Move(theirs, 5, Up)), Surface(File.ReadAllText(document.Path)));
        Assert.False(File.Exists(document.Path + OutsideFile.Extension));
    }

    [Fact]
    public void ASaveTakesInAChangeNoReloadBrought()
    {
        var b = Grid(4);
        using var document = Open(b);
        Step(document, 6, Up);
        Write(document, Move(b, 18, Side));
        document.Save();
        Assert.Equal(Move(Move(b, 6, Up), 18, Side), File.ReadAllText(document.Path).ReplaceLineEndings("\n"));
        // Its own save is no change by another program.
        Step(document, 7, Up);
        document.Save();
        Assert.Equal(Move(Move(Move(b, 6, Up), 18, Side), 7, Up), File.ReadAllText(document.Path).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void WhatDoesNotFitIsKeptBesideTheSave()
    {
        var b = Grid(4);
        using var document = Open(b);
        Step(document, 0, Up);
        var theirs = Op(b, MeshElementKind.Vertex, [0], MeshOps.Delete);
        Write(document, theirs);
        document.Reload();
        Assert.Equal(Move(b, 0, Up), document.Source.Write());
        Assert.NotEqual("", document.OutsideNote);
        document.Save();
        Assert.Equal(Move(b, 0, Up), File.ReadAllText(document.Path).ReplaceLineEndings("\n"));
        Assert.Equal(theirs, File.ReadAllText(document.Path + OutsideFile.Extension));
        Assert.Equal("", document.OutsideNote);
    }

    [Fact]
    public void ABrokenFileTakesNothingAway()
    {
        var b = Grid(4);
        using var document = Open(b);
        Step(document, 6, Up);
        Write(document, "vertices {\n    v 1 2");
        document.Reload();
        Assert.Null(document.SourceError);
        Assert.Equal(Move(b, 6, Up), document.Source.Write());
        // Written whole, it is taken in.
        Write(document, Move(b, 18, Side));
        document.Reload();
        Assert.Equal(Move(Move(b, 6, Up), 18, Side), document.Source.Write());
    }

    [Fact]
    public void AnUndoTakesBackWhatWasDoneHereOnly()
    {
        var b = Grid(4);
        using var document = Open(b);
        var first = Step(document, 6, Up);
        document.Save();
        Write(document, Move(Move(b, 6, Up), 18, Side));
        document.Reload();                                      // nothing unsaved: taken as it is
        var second = Step(document, 7, Up);
        Write(document, Move(Move(Move(b, 6, Up), 18, Side), 12, Side));
        document.Reload();                                      // unsaved: put together

        var after = new MeshDocument();                         // what a redo goes back to
        after.Clone(document);
        document.Clone(second);
        Assert.Equal(Move(Move(Move(b, 6, Up), 18, Side), 12, Side), document.Source.Write());
        document.Clone(first);
        Assert.Equal(Move(Move(b, 18, Side), 12, Side), document.Source.Write());
        document.Clone(after);
        Assert.Equal(Move(Move(Move(Move(b, 6, Up), 18, Side), 7, Up), 12, Side), document.Source.Write());
    }

    [Fact]
    public void TheFileWaitsForADragToEnd()
    {
        var b = Grid(4);
        using var document = Open(b);
        var dragging = true;
        document.InHand = () => dragging;
        Write(document, Move(b, 18, Side));
        document.Reload();
        document.TakeWaitingReload();
        Assert.Equal(b, document.Source.Write());
        Step(document, 6, Up);
        dragging = false;
        document.TakeWaitingReload();
        Assert.Equal(Move(Move(b, 6, Up), 18, Side), document.Source.Write());
    }
}
