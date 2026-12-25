//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The named corners of a form: a vertex may have a name (`v 0.02 1.78 0.11 name=brow_in.L`, docs/MeshFormat.md
//  "Corners"), so that whoever shapes it, a person or a program, says "the brow's inner end" and not a number that
//  the next cut changes. One off the middle ends in .L or .R, its twin on the other side in the other one; one on
//  the middle has neither. `brow_in` alone means the left one where there is no corner of just that name.
//
//  A name follows its vertex through every operator (MeshEdit) and pairs the two in a merge (MeshMatch).
//

namespace NoZ.Editor.Graphics3D;

public static class MeshCorners
{
    public const string Left = ".L", Right = ".R";

    // Letters, digits, _ and -, a letter first; .L or .R may end it.
    public static bool IsName(string name)
    {
        var text = Bare(name);
        return text.Length > 0 && char.IsLetter(text[0]) && text.All(c => char.IsLetterOrDigit(c) || c is '_' or '-');
    }

    public static bool HasSide(string name) => name.EndsWith(Left, StringComparison.Ordinal) || name.EndsWith(Right, StringComparison.Ordinal);
    public static string Bare(string name) => HasSide(name) ? name[..^2] : name;

    // The twin's name; "" for one without a side.
    public static string Other(string name) => !HasSide(name) ? "" : name[..^2] + (name.EndsWith(Left, StringComparison.Ordinal) ? Right : Left);

    // The vertex a name means, or -1.
    public static int Find(MeshFile mesh, string name) => Find(name, mesh.VertexNames.Count, mesh.NameOf);
    public static int Find(MeshEdit edit, string name) => Find(name, edit.VertexCount, v => edit.IsVertexLive(v) ? edit.Name(v) : "");

    private static int Find(string name, int count, Func<int, string> names)
    {
        var left = -1;
        if (name.Length == 0) return -1;
        for (var v = 0; v < count; v++)
        {
            var its = names(v);
            if (its.Length == 0) continue;
            if (its == name) return v;
            if (left < 0 && its.Length == name.Length + 2 && its.StartsWith(name, StringComparison.Ordinal) && its.EndsWith(Left, StringComparison.Ordinal)) left = v;
        }
        return left;
    }

    // As an operator of the editor: another name for a vertex, "" takes it away.
    public static MeshOpResult Rename(MeshFile mesh, MeshSelection selection, int vertex, string name)
    {
        if ((uint)vertex >= (uint)mesh.Vertices.Count) return MeshOpResult.Refused("corner: select one vertex");
        if (name.Length > 0 && !IsName(name)) return MeshOpResult.Refused($"corner: `{name}` is no name (letters, digits, _ and -, a letter first; .L or .R at the end for a side)");
        if (mesh.NameOf(vertex) == name) return MeshOpResult.Refused("corner: the name is as it was");
        if (name.Length > 0 && Enumerable.Range(0, mesh.VertexNames.Count).Any(v => mesh.VertexNames[v] == name)) return MeshOpResult.Refused($"corner: there is a `{name}` already");
        var m = new MeshEdit(mesh, selection);
        m.SetName(vertex, name);
        MeshOps.KeepSelection(m, selection);
        var done = m.Commit();
        return new MeshOpResult(true, name.Length > 0 ? $"corner {name}" : "the corner's name taken away", done.Mesh, done.Topology, done.Selection);
    }
}
