//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A KDL v2 document (kdl.dev, specification 2.0.0): its top-level nodes. Load-time only (it
//  allocates freely). Convention for NoZ text formats: a file's kind is its extension (no node
//  says what the file is), and an optional first node `version N` gives the version of its form.
//  ReadVersion takes that node out (Version remembers it, so the writer puts it back first) and
//  refuses a version newer than the reader knows.
//

namespace NoZ;

public sealed class KdlException(string file, int line, int column, string message)
    : Exception(Format(file, line, column, message))
{
    public string File { get; } = file;
    public int Line { get; } = line;
    public int Column { get; } = column;
    public string Reason { get; } = message;

    private static string Format(string file, int line, int column, string message) =>
        line > 0 ? $"{file}({line},{column}): {message}" : $"{file}: {message}";
}

public sealed class KdlDocument
{
    public const string VersionNode = "version";

    public List<KdlNode> Nodes { get; } = [];
    public string File { get; set; } = "";
    public int Version { get; set; }
    // The line end the file used (LF or CRLF, from its first line end); the writer keeps it.
    public string NewLine { get; set; } = "\n";
    // The line of the first comment read (`//`, `/*` or `/-`; 0: none). Comments aren't kept, so
    // what rewrites a file somebody may have commented asks first.
    public int CommentLine { get; set; }

    public static KdlDocument Parse(string text, string file = "") => KdlReader.Read(text, file);

    public static KdlDocument Load(string path) => KdlReader.Read(System.IO.File.ReadAllText(path), path);

    // The form's version: the leading `version N` node's N (taken out of Nodes), else 1.
    // Throws when the file says a version newer than `newest`.
    public int ReadVersion(int newest)
    {
        if (Version == 0 && Nodes.Count > 0 && Nodes[0] is { Name: VersionNode, Children: null, Props.Count: 0, Args.Count: 1 } first)
        {
            var version = first.Args[0];
            if (!version.TryGetInt(out var number) || number < 1)
                throw version.Error("a version is a whole number, 1 or more");
            Version = number;
            Nodes.RemoveAt(0);
        }
        if (Version > newest)
            throw new KdlException(File, 1, 1, $"this file is version {Version}; this reader knows up to version {newest}");
        return Version == 0 ? 1 : Version;
    }

    public KdlNode? Node(string name)
    {
        foreach (var node in Nodes)
            if (node.Name == name)
                return node;
        return null;
    }

    public IEnumerable<KdlNode> NodesNamed(string name)
    {
        foreach (var node in Nodes)
            if (node.Name == name)
                yield return node;
    }

    public KdlNode Add(KdlNode node)
    {
        Nodes.Add(node);
        return node;
    }

    public override string ToString() => KdlWriter.Write(this);

    public void Save(string path) => System.IO.File.WriteAllText(path, KdlWriter.Write(this));
}
