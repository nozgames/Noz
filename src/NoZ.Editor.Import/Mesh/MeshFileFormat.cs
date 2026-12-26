//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .mesh in the canonical form (MeshFile.Write: the text a file read and written again is, byte
//  for byte), and the proof that a rewrite into it changed nothing but the formatting
//  (docs/MeshFormat.md "The canonical form").
//
//    noz mesh format <mesh|folder>... [--check]   (the editor's executable; `editor mesh format`)
//        every .mesh named (a folder: every .mesh under it) not in the canonical form rewritten
//        into it, each only after SameContent proves the two texts the same mesh; --check writes
//        nothing and exits 1 when one is not canonical.
//    WarnIfNotCanonical                            a warning for a .mesh that is not in it (a file
//        a script wrote by hand), with the first line that differs and the command above: at its
//        export (MeshDocument) and when a level reads it as a piece (ScenePieceLibrary).
//
//  SameContent compares two texts as KDL, not through MeshFile (whose Write is what is being
//  checked): every node's name, arguments and properties with numbers as the floats the reader
//  reads ("4.0" and "4", "-8e-05" and "-0.00008", "0.9900" and "0.99" are the same), a repeated
//  property as its last (as the reader takes it), properties in any order, top-level nodes in
//  any order but in order among those of one name (the face groups, the vertices inside theirs),
//  and only the defaults the format gives a meaning to taken out: a face's `tone=0.5`, a face's
//  `smooth` equal to its group's as written (none, #true and #false are three meanings:
//  MeshFile.FaceShading; a group's `smooth` is never a default), `noshot=#false`,
//  `noshadow=#false`, `role=render`, `kind=solid` and `emission=0`; an `edges`, `sockets`, `lights`, `cameras` or
//  `effects` or `swing` block with nothing in it is no block; nor a swing row's `weight=0`, `follows=1`, `thick=0`, `past=""` and `#false`. The version is not compared: it follows from what is in the file.
//

using System.Globalization;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public static class MeshFileFormat
{
    public const string Usage =
        "noz mesh format <mesh|folder>... [--check]\n" +
        "    every .mesh named (a folder: every .mesh under it) rewritten into the canonical form (MeshFile.Write),\n" +
        "    each only when its content is proved unchanged; --check writes nothing and exits 1 when one is not canonical";

    // The canonical text of `text`, or null when it is already canonical. Throws what Parse throws.
    public static string? Canonical(string text, string path)
    {
        var back = MeshFile.Parse(text, path).Write();
        return back == text ? null : back;
    }

    // A .mesh the editor would not write back as it is (a script wrote it by hand: `4.0`, `2e-05`,
    // blocks out of order): one warning with the first line that differs and the command that
    // rewrites it. Called by an export (MeshDocument) and by a level reading the file as a piece
    // (ScenePieceLibrary.LoadMesh: a kit piece is `export = false`), once a version of the file.
    public static void WarnIfNotCanonical(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            var back = MeshFile.LoadShared(path).Write();
            if (back != text)
                Log.Warning($"{FileFormatCommand.FirstDifference(path, text, back)}: not in the canonical form; `editor mesh format {path}` rewrites it (formatting only)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or KdlException or InvalidDataException) { }
    }

    // Do the two texts hold the same mesh (the rules at the top)? `why`: the first difference.
    public static bool SameContent(string a, string b, string path, out string why)
    {
        var x = Normalized(KdlDocument.Parse(a, path));
        var y = Normalized(KdlDocument.Parse(b, path));
        for (var i = 0; i < Math.Min(x.Count, y.Count); i++)
        {
            if (x[i] == y[i]) continue;
            why = $"`{x[i]}` against `{y[i]}`";
            return false;
        }
        why = x.Count == y.Count ? "" : $"{x.Count} items against {y.Count}";
        return x.Count == y.Count;
    }

    // The document as lines, one a node with its path: the top-level nodes grouped by name (in
    // order of name, in order within one).
    private static List<string> Normalized(KdlDocument document)
    {
        var lines = new List<string>();
        var order = 0;
        foreach (var group in document.Nodes.Where(n => !IsEmptyBlock(n) && n.Name != KdlDocument.VersionNode).Select(n => (Node: n, At: order++)).GroupBy(n => n.Node.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var index = 0;
            foreach (var (node, _) in group)
                Add(lines, node, $"{group.Key}[{index++}]", null);
        }
        return lines;
    }

    // A list block with nothing in it is no block (`edges {}`: no sharp edge).
    private static bool IsEmptyBlock(KdlNode node) =>
        node.Name is "edges" or "sockets" or "lights" or "cameras" or "effects" or "swing" && node.Children is not { Count: > 0 } && node.Args.Count == 0 && node.Props.Count == 0;

    private static void Add(List<string> lines, KdlNode node, string path, KdlNode? parent)
    {
        var sb = new StringBuilder(path);
        if (node.Type != null) sb.Append(" (").Append(node.Type).Append(')');
        foreach (var arg in node.Args) sb.Append(' ').Append(Value(arg));
        var props = new SortedDictionary<string, KdlValue>(StringComparer.Ordinal);
        foreach (var prop in node.Props) props[prop.Name] = prop.Value;       // the last of a name, as the reader
        foreach (var (name, value) in props)
        {
            if (IsDefault(node, parent, name, value)) continue;
            sb.Append(' ').Append(name).Append('=').Append(Value(value));
        }
        lines.Add(sb.ToString());
        if (node.Children == null) return;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var child in node.Children)
        {
            counts.TryGetValue(child.Name, out var n);
            counts[child.Name] = n + 1;
            Add(lines, child, $"{path}/{child.Name}[{n}]", node);
        }
    }

    // A property whose value is the format's default where it stands (the rules at the top).
    private static bool IsDefault(KdlNode node, KdlNode? parent, string name, KdlValue value)
    {
        if (node.Name == "f" && parent?.Name == "faces")
            return name switch
            {
                "tone" => value.TryGetFloat(out var tone) && tone == MeshFile.DefaultTone,
                "smooth" => value.Kind == KdlValueKind.Bool && parent.Prop("smooth") is { Kind: KdlValueKind.Bool } group && group.Bool == value.Bool,
                _ => false,
            };
        if (node.Name == "faces" && parent == null)
            return name switch
            {
                "noshot" or "noshadow" => value.Kind == KdlValueKind.Bool && !value.Bool,
                "role" => value.IsString && value.Text == "render",
                "kind" => value.IsString && value.Text == "solid",
                "emission" => value.TryGetFloat(out var emission) && emission == 0f,
                _ => false,
            };
        if (parent?.Name == "swing")
            return name switch
            {
                "weight" or "thick" => value.TryGetFloat(out var none) && none == 0f,
                "follows" => value.TryGetFloat(out var follows) && follows == 1f,
                "past" => value.IsString && value.Text.Length == 0,
                "firm" or "pushes" => value.Kind == KdlValueKind.Bool && !value.Bool,
                _ => false,
            };
        return false;
    }

    // A value as the reader takes it: a number as its float (and its whole value when it has one).
    private static string Value(KdlValue value)
    {
        if (value.IsNumber && !value.IsKeywordNumber && value.TryGetFloat(out var f))
        {
            var text = f == 0 ? "0" : f.ToString("R", CultureInfo.InvariantCulture);
            return value.IsWholeNumber && value.TryGetLong(out var whole) && whole != (long)f ? text + "#" + whole : text;
        }
        return value.Kind switch
        {
            KdlValueKind.String => "\"" + value.Text + "\"",
            KdlValueKind.Bool => value.Bool ? "#true" : "#false",
            _ => value.Text,
        };
    }

    // `mesh format <mesh|folder>... [--check]`: the exit code (FileFormatCommand).
    public static int Run(string[] args) => FileFormatCommand.Run("mesh", MeshFile.Extension, Usage, args, Canonical, SameContent);
}
