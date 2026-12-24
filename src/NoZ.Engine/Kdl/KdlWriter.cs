//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Writes a KdlDocument as KDL v2 text: `version N` first when the document has one, one node
//  per line, children indented four spaces, the document's line ends (NewLine). Strings are bare when KDL allows it,
//  else quoted with escapes; numbers as their literal (as read, or as built). A node with
//  InlineChildren keeps its block on its line: `f 0 1 2 { t 0.2 0.5 0.8 }`.
//

using System.Globalization;
using System.Text;

namespace NoZ;

public static class KdlWriter
{
    public const string Indent = "    ";

    public static string Write(KdlDocument document)
    {
        var text = new StringBuilder();
        if (document.Version > 0)
            text.Append(KdlDocument.VersionNode).Append(' ').Append(document.Version.ToString(CultureInfo.InvariantCulture)).Append('\n');
        foreach (var node in document.Nodes)
            WriteNode(text, node, 0);
        if (document.NewLine != "\n")
            text.Replace("\n", document.NewLine);
        return text.ToString();
    }

    public static string WriteNode(KdlNode node)
    {
        var text = new StringBuilder();
        WriteNode(text, node, 0);
        return text.ToString();
    }

    public static void WriteNode(StringBuilder text, KdlNode node, int depth)
    {
        for (var i = 0; i < depth; i++) text.Append(Indent);
        WriteNodeLine(text, node, depth);
        text.Append('\n');
    }

    private static void WriteNodeLine(StringBuilder text, KdlNode node, int depth)
    {
        if (node.Type != null) text.Append('(').Append(String(node.Type)).Append(')');
        text.Append(String(node.Name));
        foreach (var arg in node.Args)
            WriteValue(text.Append(' '), arg);
        foreach (var prop in node.Props)
            WriteValue(text.Append(' ').Append(String(prop.Name)).Append('='), prop.Value);
        if (node.Children == null) return;

        if (node.Children.Count == 0)
        {
            text.Append(" {}");
            return;
        }
        if (node.InlineChildren)
        {
            text.Append(" { ");
            for (var i = 0; i < node.Children.Count; i++)
            {
                if (i > 0) text.Append("; ");
                WriteNodeLine(text, node.Children[i], depth + 1);
            }
            text.Append(" }");
            return;
        }
        text.Append(" {\n");
        foreach (var child in node.Children)
            WriteNode(text, child, depth + 1);
        for (var i = 0; i < depth; i++) text.Append(Indent);
        text.Append('}');
    }

    public static void WriteValue(StringBuilder text, KdlValue value)
    {
        if (value.Type != null) text.Append('(').Append(String(value.Type)).Append(')');
        switch (value.Kind)
        {
            case KdlValueKind.String: text.Append(value.Quoted ? Quote(value.Text) : String(value.Text)); break;
            case KdlValueKind.Bool: text.Append(value.Bool ? "#true" : "#false"); break;
            case KdlValueKind.Null: text.Append("#null"); break;
            default: text.Append(value.IsKeywordNumber ? "#" + value.Text : value.Literal ?? value.Text); break;
        }
    }

    // A string as KDL writes it: bare when it is an identifier, else quoted.
    public static string String(string text) => KdlReader.IsIdentifier(text) ? text : Quote(text);

    public static string Quote(string text)
    {
        var quoted = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': quoted.Append("\\\\"); break;
                case '"': quoted.Append("\\\""); break;
                case '\n': quoted.Append("\\n"); break;
                case '\r': quoted.Append("\\r"); break;
                case '\t': quoted.Append("\\t"); break;
                case '\b': quoted.Append("\\b"); break;
                case '\f': quoted.Append("\\f"); break;
                default:
                    if (KdlReader.IsDisallowed(c) || KdlReader.IsNewline(c))
                        quoted.Append("\\u{").Append(((int)c).ToString("x", CultureInfo.InvariantCulture)).Append('}');
                    else
                        quoted.Append(c);
                    break;
            }
        }
        return quoted.Append('"').ToString();
    }
}
