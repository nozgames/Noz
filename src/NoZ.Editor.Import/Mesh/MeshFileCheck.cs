//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What keeps a .mesh file from being taken: the one measure of the test that goes through a project's files (MeshFileTests.ProjectMeshes) and of the
//  art tool, whose `check` and `ready` name the same before the file is handed over. All of it at once, each with its line.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

// Face: which of the mesh's faces it is, -1 where it is none. Says: without the file and the line.
public readonly record struct MeshFileFault(MeshDiagnostic At, int Face)
{
    public string Says => At.Message;
    public bool Bent => Says.StartsWith(MeshImporter.NotPlanar, StringComparison.Ordinal);
    public override string ToString() => At.ToString();
}

public static class MeshFileCheck
{
    // Of the file as it lies there. palette: by its name, null: there is none.
    public static List<MeshFileFault> Of(string file, Func<string, MeshPalette?> palette)
    {
        MeshFile mesh;
        string? unlike;
        try
        {
            var text = File.ReadAllText(file);
            mesh = MeshFile.Parse(text, file);
            unlike = Unlike(file, text, mesh);
            // A variant is imported resolved: its parent's bones under its own surface, and a kit (no surface of its own) as its body and items composed.
            if (mesh.IsVariant) mesh = MeshFile.Resolve(mesh);
        }
        catch (KdlException e) { return [new(new MeshDiagnostic(file, 0, 0, e.Message), -1)]; }
        var found = Of(mesh, file, palette(mesh.Palette));
        if (unlike != null) found.Insert(0, new(new MeshDiagnostic(file, 0, 0, unlike), -1));
        return found;
    }

    // Whether the importer says of a face that it is not planar; how far its worst corner is off, and how large it is.
    public static bool IsBent(List<Vector3> places, int[] corners, out float off, out float across)
    {
        (off, across) = (0f, 0f);
        var normal = MeshNormals.Newell(CollectionsMarshal.AsSpan(places), corners);
        return normal.LengthSquared() > 1e-20f && MeshImporter.Bent(places, corners, Vector3.Normalize(normal), out off, out across);
    }

    public static bool IsBent(List<Vector3> places, int[] corners) => IsBent(places, corners, out _, out _);

    // Written by hand or by a script (`1.0`, `2e-05`, `-0.0`): the next save would change lines nobody touched.
    public static string? Unlike(string file, string text, MeshFile mesh) =>
        mesh.Write() is var back && back != text ? $"does not write back as it reads (`editor mesh format <file>` rewrites it): {FileFormatCommand.FirstDifference(file, text, back)}" : null;

    // Of a mesh that is read and resolved already.
    public static List<MeshFileFault> Of(MeshFile mesh, string file, MeshPalette? palette)
    {
        var said = new List<MeshDiagnostic>(mesh.Diagnostics);
        void Say(string what) => said.Add(new MeshDiagnostic(file, 0, 0, what));
        if (palette == null) Say($"no palette {mesh.Palette}");
        var name = Path.GetFileNameWithoutExtension(file);
        if (mesh.IsRigged)
        {
            // Its sockets are on its bones (its props' come with them), not primitives.
            var rigged = RigImporter.Import(mesh, palette, name, 30, said);
            if (rigged.Sockets.Length < mesh.Sockets.Count(s => s.Prop == null)) Say("sockets lost");
            if (rigged.Props.Count(p => p.Parent < 0) != mesh.Props.Count) Say("props lost");
            if (rigged.Indices.Length == 0 && mesh.Props.Count == 0) Say("nothing to draw");
        }
        else
        {
            var imported = MeshImporter.Import(mesh, palette, name, said);
            if (imported.Primitives.Count(p => p.Material.Length == 0 && p.IndexCount == 3) != mesh.Sockets.Count) Say("sockets lost");
            if (imported.Indices.Length == 0) Say("nothing to draw");
        }
        var faces = new Dictionary<(string, int), int>();
        var at = 0;
        foreach (var face in mesh.Faces) faces.TryAdd((face.File ?? mesh.File, face.Line), at++);
        return [.. said.Distinct().Select(d => new MeshFileFault(d, d.Line > 0 && faces.TryGetValue((d.File, d.Line), out var face) ? face : -1))];
    }
}
