//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The importer (MeshImporter, MeshNormals.Fans) against the frozen reference it replaced
//  (MeshImportReference): the same vertices (bit for bit), indices, primitives, bounds,
//  source vertices, diagnostics and corner normals, on every .mesh of the host project, the
//  prop fixtures, hand-made edge cases (non-manifold edges, sharp edges, flat and smooth faces,
//  `smooth=` overrides, degenerate faces, coincident vertices, fans that cancel, -0) and seeded
//  random meshes, all with the smooth angle off (`smooth_angle 180`: the reference predates
//  sharp edges by angle, which MeshNormalsTests and FansAreCollectFansLists cover). The
//  editor's live surface (MeshEditSurface) is held to the same normals, angle and all.
//  NOZ_MESH_IMPORT_PERF=1 times both on the project's meshes (Release for the numbers).
//

using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshImportIdentityTests(ITestOutputHelper output)
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "skin"), (5, "wood_brown"), (36, "stone_grey")]);

    private static void AssertSame(MeshFile mesh, MeshPalette? palette, string label)
    {
        mesh = WithoutAngle(mesh);
        var oldDiagnostics = new List<MeshDiagnostic>();
        var newDiagnostics = new List<MeshDiagnostic>();
        var oldSources = new List<int>();
        var newSources = new List<int>();
        var before = MeshImportReference.Import(mesh, palette, "m", oldDiagnostics, oldSources);
        var after = MeshImporter.Import(mesh, palette, "m", newDiagnostics, newSources);

        Assert.True(oldDiagnostics.SequenceEqual(newDiagnostics), $"{label}: diagnostics differ");
        Assert.Equal(before.Channels, after.Channels);
        Assert.Equal(before.Texture, after.Texture);
        Assert.True(MemoryMarshal.AsBytes(before.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(after.Vertices.AsSpan())),
            $"{label}: vertices differ ({before.Vertices.Length} before, {after.Vertices.Length} after)");
        Assert.True(before.Indices.AsSpan().SequenceEqual(after.Indices), $"{label}: indices differ");
        Assert.Equal(before.Primitives, after.Primitives);
        Assert.True(Bits(before.BoundsMin) == Bits(after.BoundsMin) && Bits(before.BoundsMax) == Bits(after.BoundsMax), $"{label}: bounds differ");
        Assert.True(oldSources.SequenceEqual(newSources), $"{label}: source vertices differ");

        var oldNormals = MeshImportReference.CornerNormals(mesh);
        var newNormals = MeshImporter.ExportCornerNormals(mesh);
        Assert.True(MemoryMarshal.AsBytes(oldNormals.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(newNormals.AsSpan())),
            $"{label}: corner normals differ");
    }

    // The same mesh smoothed across every edge not marked (the reference's rule), without island normals
    // (MeshIslandNormalsTests).
    private static MeshFile WithoutAngle(MeshFile mesh)
    {
        var copy = mesh.Copy();
        copy.SmoothAngle = 180f;
        copy.IslandNormals = null;
        copy.Groups = [.. mesh.Groups.Select(g => { var c = g.CloneShallow(); c.SmoothAngle = null; c.IslandNormals = null; return c; })];
        return copy;
    }

    private static (uint, uint, uint) Bits(Vector3 v) => (BitConverter.SingleToUInt32Bits(v.X), BitConverter.SingleToUInt32Bits(v.Y), BitConverter.SingleToUInt32Bits(v.Z));

    private static IEnumerable<string> ProjectMeshFiles()
    {
        var root = FindProjectRoot();
        if (root != null)
            foreach (var file in Directory.GetFiles(Path.Combine(root, "assets"), "*" + MeshFile.Extension, SearchOption.AllDirectories))
                yield return file;
        foreach (var file in Directory.GetFiles(MeshPropTests.FixtureFolder, "*" + MeshFile.Extension))
            yield return file;
        yield return EngineFolder.Figure;
    }

    private static Dictionary<string, MeshPalette> ProjectPalettes()
    {
        var root = FindProjectRoot();
        if (root == null) return [];
        return Directory.GetFiles(Path.Combine(root, "assets"), "*.palette", SearchOption.AllDirectories)
            .Select(p => MeshPalette.Load(p)).ToDictionary(p => p.Name);
    }

    // A project mesh as the frozen reference reads it: it predates parts (MeshFile.Parts.cs), so
    // the parts never drawn (collision, shot) go, as the importer leaves them out, and drawn parts
    // lose their emission, which the reference doesn't write. What's left is held bit for bit.
    private static MeshFile ReferenceSubset(MeshFile mesh)
    {
        mesh.Groups.RemoveAll(g => !g.Drawn);
        foreach (var group in mesh.Groups) group.Emission = 0f;
        return mesh;
    }

    [Fact]
    public void ProjectMeshesImportAsBefore()
    {
        var palettes = ProjectPalettes();
        var count = 0;
        foreach (var file in ProjectMeshFiles())
        {
            var mesh = ReferenceSubset(MeshFile.Parse(File.ReadAllText(file), file));
            palettes.TryGetValue(mesh.Palette, out var palette);
            AssertSame(mesh, palette ?? Palette, file);
            AssertSame(mesh, null, file + " (no palette)");
            count++;
        }
        Assert.True(count >= 4);
    }

    // Faces by hand: v = vertex indices, smooth = the face's own `smooth=` (null: the group's).
    private static MeshFace Face(int[] v, bool? smooth = null, string gradient = "stone_grey", float[]? tones = null) =>
        new() { Vertices = v, Smooth = smooth, Gradient = gradient, CornerTones = tones, Line = 1, Column = 1 };

    private static MeshFile Mesh(List<Vector3> vertices, bool groupSmooth, params MeshFace[] faces)
    {
        var mesh = new MeshFile { File = "edge.mesh", Palette = "palette", Vertices = vertices };
        mesh.Groups.Add(new MeshFaceGroup { Smooth = groupSmooth, Faces = [.. faces] });
        return mesh;
    }

    [Fact]
    public void EdgeCasesImportAsBefore()
    {
        // A fan of four triangles about a centre, a fin on one of its edges (three faces: not
        // manifold), a flat face, a sharp edge, a `smooth=#false` face in a smooth group.
        List<Vector3> fanPoints =
        [
            new(0, 0, 0), new(1, 0.2f, 0), new(0, 0.3f, 1), new(-1, 0.1f, 0), new(0, -0.2f, -1), new(0.5f, 1, 0.5f), new(0.5f, -1, 0.5f),
        ];
        var fan = Mesh(fanPoints, true,
            Face([0, 1, 2]), Face([0, 2, 3]), Face([0, 3, 4]), Face([0, 4, 1]), Face([0, 2, 5]), Face([1, 6, 0], false));
        AssertSame(fan, Palette, "fan");
        fan.SharpEdges.Add(new MeshEdge(0, 3, 1, 1));
        fan.SharpEdges.Add(new MeshEdge(5, 6, 2, 1));      // not an edge of any face
        fan.SharpEdges.Add(new MeshEdge(0, 99, 3, 1));     // out of range
        fan.SharpEdges.Add(new MeshEdge(-1, 0, 4, 1));
        fan.SharpEdges.Add(new MeshEdge(2, 2, 5, 1));      // one vertex
        AssertSame(fan, Palette, "fan, sharp");
        fan.Groups[0].Smooth = false;
        fan.Groups[0].Faces[2].Smooth = true;
        AssertSame(fan, Palette, "fan, flat group");

        // Degenerate faces: a repeated vertex, an index out of range, a line, too few corners.
        List<Vector3> line = [new(0, 0, 0), new(1, 0, 0), new(2, 0, 0), new(0, 1, 0)];
        AssertSame(Mesh(line, true, Face([0, 1, 2]), Face([0, 1, 1]), Face([0, 1, 7]), Face([0, 1]), Face([0, 1, 3]), Face([1, 0, 3])), Palette, "degenerate");

        // A fan that cancels: the same triangle both ways round (the fallback is each face's own normal).
        List<Vector3> tri = [new(0, 0, 0), new(1, 0, 0), new(0, 0, 1)];
        AssertSame(Mesh(tri, true, Face([0, 1, 2]), Face([0, 2, 1])), Palette, "cancelling");

        // Coincident vertices: a split seam welds by position; -0 and 0 weld too.
        List<Vector3> seam = [new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1), new(-0f, 0, 0), new(1, -0f, 1), new(2, 0, 0), new(2, 0, 1)];
        AssertSame(Mesh(seam, true, Face([0, 3, 2, 1]), Face([4, 5, 7, 6]), Face([1, 5, 6], true, "wood_brown", [0, 0.5f, 1])), Palette, "seam");

        // A concave n-gon (ear clipping) and a non-planar quad (a diagnostic).
        List<Vector3> star = [];
        for (var i = 0; i < 10; i++)
        {
            var r = i % 2 == 0 ? 1f : 0.4f;
            star.Add(new Vector3(r * MathF.Cos(i * MathF.PI / 5), 0, r * MathF.Sin(i * MathF.PI / 5)));
        }
        star.AddRange([new(0, 0, 0), new(1, 0, 0), new(1, 1, 1), new(0, 0, 1)]);
        AssertSame(Mesh(star, false, Face([9, 8, 7, 6, 5, 4, 3, 2, 1, 0]), Face([10, 11, 12, 13])), Palette, "star");

        // An unknown gradient and a face without one.
        AssertSame(Mesh(tri, false, Face([0, 1, 2], gradient: "nope"), Face([0, 2, 1], gradient: "")), Palette, "gradients");
    }

    // Seeded random meshes: a bumpy grid of quads, triangles and n-gons with duplicated seam
    // vertices, fins, folded pairs, degenerate faces, random smooth flags and sharp edges.
    [Fact]
    public void RandomMeshesImportAsBefore()
    {
        for (var seed = 1; seed <= 60; seed++)
            AssertSame(RandomMesh(seed), seed % 3 == 0 ? null : Palette, $"seed {seed}");
    }

    private static MeshFile RandomMesh(int seed)
    {
        var random = new Random(seed);
        var size = 3 + random.Next(9);
        var mesh = new MeshFile { File = "random.mesh", Palette = "palette" };
        int At(int x, int z) => x * (size + 1) + z;
        for (var x = 0; x <= size; x++)
            for (var z = 0; z <= size; z++)
            {
                var y = random.Next(4) == 0 ? 0f : (float)Math.Round(random.NextDouble() * 0.6, 2);
                mesh.Vertices.Add(new Vector3(x * 0.5f, y, z * 0.5f));
            }
        string[] gradients = ["stone_grey", "wood_brown", "skin"];
        var groups = 1 + random.Next(3);
        for (var g = 0; g < groups; g++)
            mesh.Groups.Add(new MeshFaceGroup { Smooth = random.Next(2) == 0, Part = g == 0 ? null : $"part{g}" });
        MeshFace Random(int[] v)
        {
            bool? smooth = random.Next(4) switch { 0 => true, 1 => false, _ => null };
            float[]? tones = random.Next(5) == 0 ? [.. v.Select(_ => (float)Math.Round(random.NextDouble(), 3))] : null;
            return new MeshFace { Vertices = v, Smooth = smooth, Gradient = gradients[random.Next(gradients.Length)], Tone = (float)Math.Round(random.NextDouble(), 3), CornerTones = tones, Line = 1 };
        }
        void Add(int[] v) => mesh.Groups[random.Next(groups)].Faces.Add(Random(v));
        for (var x = 0; x < size; x++)
            for (var z = 0; z < size; z++)
            {
                int a = At(x, z), b = At(x, z + 1), c = At(x + 1, z + 1), d = At(x + 1, z);
                switch (random.Next(10))
                {
                    case 0: Add([a, b, c]); Add([a, c, d]); break;
                    case 1:
                        // A seam: the quad on its own copies of the corners (weld by position).
                        var start = mesh.Vertices.Count;
                        foreach (var i in (int[])[a, b, c, d]) mesh.Vertices.Add(mesh.Vertices[i]);
                        Add([start, start + 1, start + 2, start + 3]);
                        break;
                    case 2:
                        // A pentagon with a midpoint on one side.
                        var mid = mesh.Vertices.Count;
                        mesh.Vertices.Add((mesh.Vertices[a] + mesh.Vertices[b]) * 0.5f);
                        Add([a, mid, b, c, d]);
                        break;
                    default: Add([a, b, c, d]); break;
                }
            }
        // Fins (a third face on an edge), folded pairs, degenerate faces.
        for (var i = 0; i < size; i++)
        {
            var e = random.Next(size);
            var top = mesh.Vertices.Count;
            mesh.Vertices.Add(new Vector3(e * 0.5f, 1, 0.25f));
            switch (random.Next(4))
            {
                case 0: Add([At(e, 0), At(e + 1, 0), top]); break;
                case 1: Add([At(e, 0), top, At(e + 1, 0)]); Add([At(e, 0), At(e + 1, 0), top]); break;
                case 2: Add([At(e, 0), At(e, 0), top]); break;
                default: Add([At(e, 0), At(e + 1, 0), mesh.Vertices.Count + 5]); break;
            }
        }
        // Sharp edges: grid edges, and a few that aren't edges at all.
        var sharpCount = random.Next(2 * size);
        for (var i = 0; i < sharpCount; i++)
        {
            var x = random.Next(size);
            var z = random.Next(size);
            mesh.SharpEdges.Add(random.Next(5) == 0
                ? new MeshEdge(At(x, z), At(x + 1, z + 1), 1, 1)
                : random.Next(2) == 0 ? new MeshEdge(At(x, z), At(x + 1, z), 1, 1) : new MeshEdge(At(x, z + 1), At(x, z), 1, 1));
        }
        return mesh;
    }

    // MeshNormals.Fans gives every smooth corner CollectFan's own list.
    [Fact]
    public void FansAreCollectFansLists()
    {
        for (var seed = 1; seed <= 30; seed++)
        {
            var mesh = RandomMesh(seed);
            var faceVertices = mesh.Faces.Select(f => f.Vertices).ToArray();
            var smooth = mesh.Groups.SelectMany(g => g.Faces.Select(f => MeshFile.FaceSmooth(g, f))).ToArray();
            var span = CollectionsMarshal.AsSpan(mesh.Vertices);
            MeshNormals.FaceNormals(span, faceVertices, out var usable, out var normals);
            var faceStart = new int[faceVertices.Length + 1];
            for (var f = 0; f < faceVertices.Length; f++) faceStart[f + 1] = faceStart[f] + faceVertices[f].Length;
            var sharp = MeshNormals.SharpSet(mesh.SharpEdges);
            // The angle's rule too: none, 30 degrees, and a different angle per face.
            var minDot = (seed % 3) switch
            {
                0 => [],
                1 => Enumerable.Repeat(MeshNormals.MinDot(30f), faceVertices.Length).ToArray(),
                _ => faceVertices.Select((_, f) => MeshNormals.MinDot(10f + 17f * (f % 7))).ToArray(),
            };
            var fans = MeshNormals.Fans(mesh.Vertices.Count, faceVertices, smooth, sharp, usable, faceStart, normals, minDot);
            var edgeFaces = MeshNormals.EdgeFaces(faceVertices, usable);
            var fanFaces = new List<int>();
            var fanCorners = new List<int>();
            for (var f = 0; f < faceVertices.Length; f++)
                for (var k = 0; k < faceVertices[f].Length; k++)
                {
                    var fan = fans.CornerFan[faceStart[f] + k];
                    if (!usable[f] || !smooth[f])
                    {
                        Assert.Equal(-1, fan);
                        continue;
                    }
                    fanFaces.Clear();
                    fanCorners.Clear();
                    MeshNormals.CollectFan(f, k, faceVertices, smooth, edgeFaces, sharp, fanFaces, fanCorners, normals, minDot);
                    var range = fans.FanStart[fan]..fans.FanStart[fan + 1];
                    Assert.Equal(fanFaces, fans.FanFaces[range]);
                    Assert.Equal(fanCorners, fans.FanCorners[range]);
                }
        }
    }

    // The editor's surface shades with the importer's normals (the same fans and sums).
    [Fact]
    public void EditSurfaceNormalsAreTheImports()
    {
        for (var seed = 1; seed <= 20; seed++)
        {
            var mesh = RandomMesh(seed);
            using var surface = new MeshEditSurface(upload: false);
            surface.Prepare(mesh, new MeshSelection(MeshTopology.Build(mesh)), 0, "s");
            var normals = MeshImporter.ExportCornerNormals(mesh);
            Assert.True(surface.CornerCount > 0);
            for (var c = 0; c < surface.CornerCount; c++)
                Assert.Equal(Bits(normals[surface.ExportCorner(c)]), Bits(surface.CornerNormal(c)));
        }
    }

    // The figure (a rigged body: one smooth group, its sharp edges marked) is drawn by the mesh
    // editor as the import shades it: at rest the import's corner normals bit for bit, posed (a
    // clip's frame, as Animate pushes it) the import's normals of the posed shape within the fans
    // found at rest; and smooth, not flat, either way.
    [Fact]
    public void TheFigureShadesInTheEditorAsImported()
    {
        var mesh = MeshFile.Load(EngineFolder.Figure);
        using var surface = new MeshEditSurface(upload: false);
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        surface.Prepare(mesh, selection, 0, "figure");
        var imported = MeshImporter.ExportCornerNormals(mesh);
        Assert.True(surface.CornerCount > 1000);
        for (var c = 0; c < surface.CornerCount; c++)
            Assert.Equal(Bits(imported[surface.ExportCorner(c)]), Bits(surface.CornerNormal(c)));
        Assert.True(SmoothShare(surface) > 0.5f, $"at rest {SmoothShare(surface):P0} of the corners off their face's normal");

        // Posed: a frame of the walk, through the surface's preview as Animate pushes it.
        var rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 30);
        Assert.True(pose.Choose(pose.FindClip("walk"), play: false));
        Assert.True(pose.SetFrame(6));
        pose.Evaluate();
        Assert.True(pose.Posed);
        var posed = (Vector3[])pose.Positions.Clone();
        Assert.Equal(mesh.Vertices.Count, posed.Length);
        surface.SetPositions(posed);
        surface.Prepare(mesh, selection, 0, "figure");

        // The import's normals for the posed shape, its fans found at rest (the editor keeps them
        // through a pose; MeshEditSurface.Build).
        var faceVertices = mesh.Groups.SelectMany(g => g.Faces).Select(f => f.Vertices).ToList();
        var smooth = new bool[faceVertices.Count];
        var minDot = new float[faceVertices.Count];
        mesh.FaceShading(smooth, minDot);
        var faceStart = new int[faceVertices.Count + 1];
        for (var f = 0; f < faceVertices.Count; f++) faceStart[f + 1] = faceStart[f] + faceVertices[f].Length;
        var rest = CollectionsMarshal.AsSpan(mesh.Vertices);
        MeshNormals.FaceNormals(rest, faceVertices, out var usable, out var restNormals);
        var fans = MeshNormals.Fans(rest.Length, faceVertices, smooth, MeshNormals.SharpSet(mesh.SharpEdges), usable, faceStart, restNormals, minDot);
        MeshNormals.FaceNormals(posed, faceVertices, out _, out var posedNormals);
        var expected = new Vector3[faceStart[^1]];
        MeshNormals.CornerNormals(posed, faceVertices, smooth, usable, posedNormals, faceStart, fans, expected);
        var moved = 0;
        for (var c = 0; c < surface.CornerCount; c++)
        {
            var want = expected[surface.ExportCorner(c)];
            var got = surface.CornerNormal(c);
            Assert.True(Vector3.Dot(want, got) > 0.99999f, $"corner {c} (export {surface.ExportCorner(c)}): {got} for {want}");
            if (Vector3.Dot(imported[surface.ExportCorner(c)], got) < 0.999f) moved++;
        }
        Assert.True(moved > surface.CornerCount / 10, $"the pose moved only {moved} of {surface.CornerCount} normals");
        Assert.True(SmoothShare(surface) > 0.5f, $"posed {SmoothShare(surface):P0} of the corners off their face's normal");

        // The share of corners whose normal is not their face's own (flat shading would be none).
        static float SmoothShare(MeshEditSurface surface)
        {
            var off = 0;
            var faces = surface.Source!.Groups.SelectMany(g => g.Faces).Select(f => f.Vertices).ToArray();
            var positions = new Vector3[surface.CornerCount];
            for (var c = 0; c < surface.CornerCount; c++) positions[c] = surface.CornerPosition(c);
            for (var f = 0; f < faces.Length; f++)
            {
                var first = surface.FaceFirstCorner(f);
                if (first < 0) continue;
                var n = faces[f].Length;
                var face = Vector3.Zero;
                for (var k = 0; k < n; k++)
                    face += Vector3.Cross(positions[first + k], positions[first + (k + 1) % n]);
                face = Vector3.Normalize(face);
                for (var k = 0; k < n; k++)
                    if (Vector3.Dot(face, surface.CornerNormal(first + k)) < 0.9999f) off++;
            }
            return off / (float)surface.CornerCount;
        }
    }

    // Every face written smooth=#true in the project shades as it did before 2026-12-20, when a
    // face with no flag was flat: smooth to its marked edges, no angle, its unflagged neighbours
    // not blended in (MeshFile.FaceShading, MeshNormals.WithinAngle). Nothing authored smooth
    // changes look. Island normals light a plane in one tone and are newer: its faces are left out
    // (MeshIslandNormalsTests).
    [Fact]
    public void SmoothTrueFacesShadeAsBefore()
    {
        var checkedMeshes = 0;
        foreach (var file in ProjectMeshFiles())
        {
            MeshFile mesh;
            try { mesh = MeshFile.LoadResolved(file); }
            catch (Exception) { continue; }
            if (ShadesAsBefore(mesh, file)) checkedMeshes++;
        }
        Assert.True(checkedMeshes > 0 || FindProjectRoot() == null);
    }

    // False: no face of it is marked smooth.
    private static bool ShadesAsBefore(MeshFile mesh, string file)
    {
        var faceVertices = new List<int[]>();
        var marked = new List<bool>();
        var drawn = new List<bool>();
        foreach (var g in mesh.Groups)
            foreach (var f in g.Faces)
            {
                faceVertices.Add(f.Vertices);
                marked.Add((f.Smooth ?? g.Smooth) == true);
                drawn.Add(g.Drawn);
            }
        if (!marked.Contains(true)) return false;
        var planes = mesh.FaceIslands();
        var now = MeshImporter.ExportCornerNormals(mesh);
        var faceStart = new int[faceVertices.Count + 1];
        for (var i = 0; i < faceVertices.Count; i++) faceStart[i + 1] = faceStart[i] + faceVertices[i].Length;
        var span = CollectionsMarshal.AsSpan(mesh.Vertices);
        MeshNormals.FaceNormals(span, faceVertices, out var usable, out var normals);
        for (var f = 0; f < drawn.Count; f++) if (!drawn[f]) usable[f] = false;
        if (mesh.Kit is { } kit)
            foreach (var f in kit.CoveredFaces)
                if ((uint)f < (uint)usable.Length) usable[f] = false;
        // Before: only the smooth=#true faces smooth, no angle.
        var before = new Vector3[faceStart[^1]];
        MeshNormals.CornerNormals(span, faceVertices, marked, MeshNormals.SharpSet(mesh.SharpEdges), usable, normals, faceStart, before,
            (mesh.SmoothAngle ?? mesh.ParentMesh?.SmoothAngle) is { } set ? marked.Select(_ => MeshNormals.MinDot(set)).ToArray() : default);
        for (var f = 0; f < faceVertices.Count; f++)
            if (marked[f] && usable[f] && !(planes?[f] > 0f))
                for (var k = 0; k < faceVertices[f].Length; k++)
                {
                    var c = faceStart[f] + k;
                    Assert.True(Vector3.Dot(now[c], before[c]) > 0.99999f, $"{file}: face {f} corner {k} {now[c]}, before {before[c]}");
                }
        return true;
    }

    // A plane lit in one tone does not, and isn't held to it; the faces beside it are.
    [Fact]
    public void PlanesNeedNotShadeAsBefore()
    {
        var mesh = RandomMesh(1);
        foreach (var group in mesh.Groups) group.Smooth = true;
        mesh.SmoothAngle = null;
        Assert.True(ShadesAsBefore(mesh, "without planes"));
        var before = MeshImporter.ExportCornerNormals(mesh);
        mesh.Groups[^1].IslandNormals = 1f;
        Assert.False(before.AsSpan().SequenceEqual(MeshImporter.ExportCornerNormals(mesh)));
        Assert.True(ShadesAsBefore(mesh, "one group in planes"));
    }

    [Fact]
    public void Benchmark()
    {
        if (Environment.GetEnvironmentVariable("NOZ_MESH_IMPORT_PERF") != "1") return;
        var palettes = ProjectPalettes();
        var names = (Environment.GetEnvironmentVariable("NOZ_MESH_IMPORT_PERF_FILES") ?? "rifle,arms,figure,keg").Split(',');
        var files = ProjectMeshFiles().Where(f => names.Contains(Path.GetFileNameWithoutExtension(f))).ToList();
        var all = ProjectMeshFiles().Where(f => f.Contains(Path.Combine("", "assets", ""))).ToList();
        // Cold: the first import in this process (the JIT; whichever runs first pays for the code
        // they share, so NOZ_MESH_IMPORT_PERF_NEWFIRST=1 runs the new one first).
        var newFirst = Environment.GetEnvironmentVariable("NOZ_MESH_IMPORT_PERF_NEWFIRST") == "1";
        output.WriteLine("mesh            faces   old cold   old ms (normals)   old MB   new cold   new ms (normals)   new MB   new phases");
        foreach (var file in files.Append("ALL"))
        {
            var meshes = (file == "ALL" ? all : [file]).Select(f => (Mesh: MeshFile.Parse(File.ReadAllText(f), f), File: f)).ToList();
            var faces = meshes.Sum(m => m.Mesh.FaceCount);
            double newNormals = 0, newCold = 0;
            var now = newFirst ? Measure(meshes, palettes, false, out newNormals, out newCold) : default;
            var old = Measure(meshes, palettes, true, out var oldNormals, out var oldCold);
            if (!newFirst) now = Measure(meshes, palettes, false, out newNormals, out newCold);
            output.WriteLine(FormattableString.Invariant(
                $"{Path.GetFileNameWithoutExtension(file),-14} {faces,6}   {oldCold,8:0.0}   {old.Ms,7:0.0} ({oldNormals,6:0.0})   {old.Mb,6:0.0}   {newCold,8:0.0}   {now.Ms,7:0.0} ({newNormals,6:0.0})   {now.Mb,6:0.0}   {(file == "ALL" ? "" : MeshImporter.LastTimes.ToString())}"));
        }
    }

    private static (double Ms, double Mb) Measure(List<(MeshFile Mesh, string File)> meshes, Dictionary<string, MeshPalette> palettes, bool reference,
        out double normalsMs, out double coldMs)
    {
        // Cold: the first run; warm: the best of ten after it, the allocation of the last.
        var first = Stopwatch.StartNew();
        Run();
        coldMs = first.Elapsed.TotalMilliseconds;
        var best = double.MaxValue;
        long bytes = 0;
        normalsMs = 0;
        for (var i = 0; i < 10; i++)
        {
            GC.Collect();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            var normals = Run();
            var ms = watch.Elapsed.TotalMilliseconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (ms < best) { best = ms; normalsMs = normals; }
        }
        return (best, bytes / (1024.0 * 1024.0));

        double Run()
        {
            var normals = 0.0;
            foreach (var (mesh, file) in meshes)
            {
                palettes.TryGetValue(mesh.Palette, out var palette);
                var sources = mesh.IsRigged ? new List<int>() : null;
                if (reference)
                {
                    MeshImportReference.Import(mesh, palette, "m", [], sources);
                    // The reference's corner normals alone (the part the fans replaced).
                    var watch = Stopwatch.StartNew();
                    MeshImportReference.CornerNormals(mesh);
                    normals += watch.Elapsed.TotalMilliseconds;
                }
                else
                {
                    MeshImporter.Import(mesh, palette, "m", [], sources);
                    normals += MeshImporter.LastTimes.Fans;
                }
            }
            return normals;
        }
    }

    private static string? FindProjectRoot()
    {
        var dir = EngineFolder.Game;
        return dir;
    }
}
