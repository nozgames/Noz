//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  KDL v2 reader (kdl.dev, specification 2.0.0), held to kdl-org's test suite
//  (tests/NoZ.Editor.Graphics3D.Tests/kdl). Every valid document is read; every invalid one
//  is refused with a KdlException that names the file, line and column. Comments (`//`, nested
//  `/* */`, slashdash `/-`) are skipped and not kept.
//

using System.Globalization;
using System.Text;

namespace NoZ;

public sealed class KdlReader
{
    private const int MaxDepth = 512;

    private readonly string _text;
    private readonly string _file;
    private int _at;
    private int _line = 1;
    private int _lineStart;
    private int _depth;
    private int _commentLine;

    private KdlReader(string text, string file)
    {
        _text = text;
        _file = file;
    }

    public static KdlDocument Read(string text, string file = "")
    {
        var reader = new KdlReader(text, file);
        reader.CheckCharacters();
        var document = new KdlDocument { File = file };
        var firstNewline = text.IndexOf('\n');
        if (firstNewline > 0 && text[firstNewline - 1] == '\r') document.NewLine = "\r\n";
        if (!reader.End && reader.Here == '\uFEFF') reader._at++;
        reader.Nodes(document.Nodes, top: true);
        document.CommentLine = reader._commentLine;
        return document;
    }

    // ---- characters ----

    public static bool IsSpace(char c) =>
        c is '\t' or ' ' or '\u00A0' or '\u1680' or (>= '\u2000' and <= '\u200A') or '\u202F' or '\u205F' or '\u3000';

    public static bool IsNewline(char c) => c is '\n' or '\r' or '\u0085' or '\u000B' or '\u000C' or '\u2028' or '\u2029';

    // Code points a document may only hold escaped inside a quoted string (a BOM only first).
    public static bool IsDisallowed(char c) =>
        c is (>= '\u0000' and <= '\u0008') or (>= '\u000E' and <= '\u001F') or '\u007F' or '\u200E' or '\u200F' or
            (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\uFEFF';

    public static bool IsIdentifierChar(char c) =>
        !IsSpace(c) && !IsNewline(c) && !IsDisallowed(c) &&
        c is not ('\\' or '/' or '(' or ')' or '{' or '}' or ';' or '[' or ']' or '"' or '#' or '=');

    // Whether KDL reads this string bare (an identifier that is no number and no keyword).
    public static bool IsIdentifier(string text)
    {
        if (text.Length == 0 || text is "true" or "false" or "null" or "inf" or "-inf" or "nan") return false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }
            if (char.IsSurrogate(c) || !IsIdentifierChar(c)) return false;
        }
        var at = text[0] is '+' or '-' ? 1 : 0;
        if (at < text.Length && char.IsAsciiDigit(text[at])) return false;
        if (at < text.Length && text[at] == '.' && at + 1 < text.Length && char.IsAsciiDigit(text[at + 1])) return false;
        return true;
    }

    // ---- position ----

    private int Column => _at - _lineStart + 1;
    private bool End => _at >= _text.Length;
    private char Here => _text[_at];

    private KdlException Error(string message) => new(_file, _line, Column, message);
    private KdlException Error(int line, int column, string message) => new(_file, line, column, message);

    private void CheckCharacters()
    {
        int line = 1, start = 0;
        for (var i = 0; i < _text.Length; i++)
        {
            var c = _text[i];
            if (c == '\n' || c == '\r' && (i + 1 >= _text.Length || _text[i + 1] != '\n') || c is '\u0085' or '\u000B' or '\u000C' or '\u2028' or '\u2029')
            {
                line++;
                start = i + 1;
                continue;
            }
            if (char.IsHighSurrogate(c) && i + 1 < _text.Length && char.IsLowSurrogate(_text[i + 1]))
            {
                i++;
                continue;
            }
            if (c == '\uFEFF' && i == 0) continue;
            if (IsDisallowed(c) || char.IsSurrogate(c))
                throw Error(line, i - start + 1, $"character U+{(int)c:X4} is not allowed here (inside a quoted string write it as \\u{{{(int)c:X}}})");
        }
    }

    private int NewlineAt(int at) =>
        at >= _text.Length ? 0 : _text[at] == '\r' && at + 1 < _text.Length && _text[at + 1] == '\n' ? 2 : IsNewline(_text[at]) ? 1 : 0;

    private void NextLine(int length)
    {
        _at += length;
        _line++;
        _lineStart = _at;
    }

    private bool Ahead(string what) => string.CompareOrdinal(_text, _at, what, 0, what.Length) == 0;

    private void SkipSpaces()
    {
        while (!End && IsSpace(Here)) _at++;
    }

    private void SkipRestOfLine()
    {
        Comment();
        while (!End && NewlineAt(_at) == 0) _at++;
    }

    private void EndOfLine()
    {
        var length = NewlineAt(_at);
        if (length > 0) NextLine(length);
    }

    // What an error says was found here.
    private string Found()
    {
        if (End) return "the end of the file";
        if (NewlineAt(_at) > 0) return "the end of the line";
        var end = _at;
        while (end < _text.Length && !char.IsWhiteSpace(_text[end]) && end - _at < 24) end++;
        return "`" + _text[_at..Math.Max(end, _at + 1)] + "`";
    }

    // ---- whitespace and comments ----

    private void Comment()
    {
        if (_commentLine == 0) _commentLine = _line;
    }

    private void BlockComment()
    {
        var (line, column) = (_line, Column);
        Comment();
        _at += 2;
        var depth = 1;
        while (depth > 0)
        {
            if (End) throw Error(line, column, "comment `/*` is never closed with `*/`");
            if (Ahead("/*"))
            {
                depth++;
                _at += 2;
            }
            else if (Ahead("*/"))
            {
                depth--;
                _at += 2;
            }
            else if (NewlineAt(_at) is > 0 and var length) NextLine(length);
            else _at++;
        }
    }

    // node-space: spaces, block comments and `\` line continuations. Whether any was read.
    private bool NodeSpace()
    {
        var start = _at;
        while (!End)
        {
            if (IsSpace(Here)) _at++;
            else if (Ahead("/*")) BlockComment();
            else if (Here == '\\')
            {
                _at++;
                while (!End && (IsSpace(Here) || Ahead("/*")))
                {
                    if (Ahead("/*")) BlockComment();
                    else _at++;
                }
                if (Ahead("//")) SkipRestOfLine();
                if (End) break;
                var length = NewlineAt(_at);
                if (length == 0) throw Error("`\\` outside a string continues the line: only whitespace or a comment may follow it");
                NextLine(length);
            }
            else break;
        }
        return _at > start;
    }

    // line-space (after a slashdash): node-space, newlines and line comments.
    private void LineSpace()
    {
        while (!End)
        {
            if (NodeSpace()) continue;
            if (NewlineAt(_at) is > 0 and var length) NextLine(length);
            else if (Ahead("//"))
            {
                SkipRestOfLine();
                EndOfLine();
            }
            else break;
        }
    }

    // ---- nodes ----

    // Nodes up to a closing `}` (left unread) or the end of the text.
    private void Nodes(List<KdlNode> nodes, bool top)
    {
        while (true)
        {
            SkipSpaces();
            if (End)
            {
                if (!top) throw Error("the file ends inside a block: `}` is missing");
                return;
            }
            if (NewlineAt(_at) is > 0 and var length)
            {
                NextLine(length);
                continue;
            }
            if (Ahead("//"))
            {
                SkipRestOfLine();
                EndOfLine();
                continue;
            }
            if (Ahead("/*"))
            {
                BlockComment();
                continue;
            }
            if (Ahead("/-"))
            {
                Comment();
                _at += 2;
                LineSpace();
                if (End || Here == '}') throw Error("`/-` must be followed by the node it comments out");
                Node();
                continue;
            }
            if (Here == '\\')
            {
                NodeSpace();
                continue;
            }
            if (Here == '}')
            {
                if (top) throw Error("`}` without an open block");
                return;
            }
            if (Here == ';') throw Error("`;` ends a node, but there is no node before it");
            nodes.Add(Node());
        }
    }

    private KdlNode Node()
    {
        var node = new KdlNode { File = _file, Line = _line, Column = Column };
        if (Here == '(')
        {
            node.Type = TypeAnnotation();
            NodeSpace();
        }
        if (End) throw Error("expected a node name, found the end of the file");
        if (!IsStringStart()) throw Error($"expected a node name (an identifier or a quoted string), found {Found()}");
        node.Name = ReadString("a node name");

        var hasBlock = false;
        while (true)
        {
            var spaced = NodeSpace();
            if (End) break;
            if (NewlineAt(_at) is > 0 and var length)
            {
                NextLine(length);
                break;
            }
            if (Ahead("//"))
            {
                SkipRestOfLine();
                EndOfLine();
                break;
            }
            var c = Here;
            if (c == ';')
            {
                _at++;
                break;
            }
            if (c == '}') break;

            if (Ahead("/-"))
            {
                Comment();
                _at += 2;
                LineSpace();
                if (End) throw Error("`/-` must be followed by what it comments out");
                if (Here == '{')
                {
                    Block(new KdlNode { File = _file });
                    hasBlock = true;
                    continue;
                }
                if (hasBlock) throw Error($"`{node.Name}`: arguments and properties must come before the children block");
                ArgumentOrProperty(new KdlNode { File = _file });
                continue;
            }

            if (c == '{')
            {
                if (node.Children != null) throw Error($"`{node.Name}` already has a children block");
                Block(node);
                hasBlock = true;
                continue;
            }

            if (hasBlock)
                throw Error($"`{node.Name}`: {Found()} after the children block; put `;` or a new line before a new node");
            if (!spaced) throw Error($"`{node.Name}`: expected whitespace before {Found()}");
            ArgumentOrProperty(node);
        }
        return node;
    }

    private void Block(KdlNode node)
    {
        if (++_depth > MaxDepth) throw Error($"blocks are nested more than {MaxDepth} deep");
        var (line, column) = (_line, Column);
        _at++;
        var children = new List<KdlNode>();
        Nodes(children, top: false);
        if (End || Here != '}') throw Error(line, column, $"the block of `{node.Name}` is never closed with `}}`");
        _at++;
        _depth--;
        node.InlineChildren = _line == line;
        (node.Children ??= []).AddRange(children);
    }

    private bool IsStringStart() =>
        !End && (Here == '"' || Here == '#' && _at + 1 < _text.Length && _text[_at + 1] is '"' or '#' || IsIdentifierChar(Here));

    private bool NumberAhead()
    {
        var at = _at;
        if (at < _text.Length && _text[at] is '+' or '-') at++;
        return at < _text.Length && char.IsAsciiDigit(_text[at]);
    }

    private bool KeywordAhead() => !End && Here == '#' && !(_at + 1 < _text.Length && _text[_at + 1] is '"' or '#');

    private string TypeAnnotation()
    {
        _at++;
        NodeSpace();
        if (!IsStringStart() || NumberAhead()) throw Error($"a type annotation is a name inside `( )`, found {Found()}");
        var type = ReadString("a type annotation");
        NodeSpace();
        if (End || Here != ')') throw Error($"a type annotation ends with `)`, found {Found()}");
        _at++;
        return type;
    }

    private void ArgumentOrProperty(KdlNode node)
    {
        var (line, column) = (_line, Column);
        if (Here != '(' && IsStringStart() && !NumberAhead() && !KeywordAhead())
        {
            var mark = (_at, _line, _lineStart);
            var name = ReadString("a value");
            NodeSpace();
            if (!End && Here == '=')
            {
                _at++;
                NodeSpace();
                if (End) throw Error($"property `{name}` has no value after `=`");
                node.Props.Add(new KdlProperty(name, Value()));
                return;
            }
            (_at, _line, _lineStart) = mark;
        }
        var argument = Value();
        if (!End && Here == '=') throw Error(line, column, "a property name is a plain identifier or string, without a type annotation");
        node.Args.Add(argument);
    }

    private KdlValue Value()
    {
        string? type = null;
        if (Here == '(')
        {
            type = TypeAnnotation();
            NodeSpace();
            if (End) throw Error("a type annotation must be followed by its value");
        }

        var (line, column) = (_line, Column);
        var c = Here;
        if (c == '#' && !(_at + 1 < _text.Length && _text[_at + 1] is '"' or '#'))
        {
            var start = _at++;
            while (!End && IsIdentifierChar(Here)) _at++;
            var word = _text[start.._at];
            return word switch
            {
                "#true" => new KdlValue { Kind = KdlValueKind.Bool, Bool = true, Text = "true", Type = type, File = _file, Line = line, Column = column },
                "#false" => new KdlValue { Kind = KdlValueKind.Bool, Bool = false, Text = "false", Type = type, File = _file, Line = line, Column = column },
                "#null" => new KdlValue { Kind = KdlValueKind.Null, Text = "null", Type = type, File = _file, Line = line, Column = column },
                "#inf" or "#-inf" or "#nan" => new KdlValue { Kind = KdlValueKind.Number, Text = word[1..], Type = type, File = _file, Line = line, Column = column },
                _ => throw Error(line, column, $"`{word}` is not a KDL keyword (#true, #false, #null, #inf, #-inf, #nan)"),
            };
        }

        if (NumberAhead() ||
            c == '.' && _at + 1 < _text.Length && char.IsAsciiDigit(_text[_at + 1]) ||
            c is '+' or '-' && _at + 2 < _text.Length && _text[_at + 1] == '.' && char.IsAsciiDigit(_text[_at + 2]))
        {
            var start = _at;
            while (!End && IsIdentifierChar(Here)) _at++;
            var literal = _text[start.._at];
            var plain = KdlValue.NormalizeNumber(literal) ?? throw Error(line, column, $"`{literal}` is not a valid number");
            return new KdlValue
            {
                Kind = KdlValueKind.Number, Text = plain, Literal = plain == literal ? null : literal,
                Type = type, File = _file, Line = line, Column = column,
            };
        }

        if (!IsStringStart()) throw Error($"expected a value (a number, a string, #true, #false or #null), found {Found()}");
        var text = ReadString("a value");
        return new KdlValue { Kind = KdlValueKind.String, Text = text, Type = type, File = _file, Line = line, Column = column };
    }

    // ---- strings ----

    // An identifier, a quoted string, a raw string, or a multi-line one of either.
    private string ReadString(string what)
    {
        var c = Here;
        if (c == '"') return Ahead("\"\"\"") ? MultiLine(0) : Quoted();
        if (c == '#')
        {
            var start = _at;
            while (!End && Here == '#') _at++;
            var hashes = _at - start;
            if (End || Here != '"') throw Error("a raw string is written #\"...\"#");
            return Ahead("\"\"\"") ? MultiLine(hashes) : RawLine(hashes);
        }

        var (line, column) = (_line, Column);
        var from = _at;
        while (!End)
        {
            if (char.IsHighSurrogate(Here) && _at + 1 < _text.Length && char.IsLowSurrogate(_text[_at + 1])) _at += 2;
            else if (IsIdentifierChar(Here)) _at++;
            else break;
        }
        var word = _text[from.._at];
        if (word.Length == 0) throw Error($"expected {what}, found {Found()}");
        if (word is "true" or "false" or "null" or "inf" or "-inf" or "nan")
            throw Error(line, column, $"`{word}` is a keyword: write #{word} (or \"{word}\" for the string)");
        if (!IsIdentifier(word)) throw Error(line, column, $"`{word}` can't be written bare (it looks like a number): put it in quotes");
        return word;
    }

    private string Quoted()
    {
        var (line, column) = (_line, Column);
        var read = new StringBuilder();
        _at++;
        while (true)
        {
            if (End) throw Error(line, column, "string is never closed with `\"`");
            if (NewlineAt(_at) > 0) throw Error(line, column, "string is not closed on its line (a multi-line string uses `\"\"\"`)");
            var c = Here;
            if (c == '"')
            {
                _at++;
                return read.ToString();
            }
            if (c != '\\')
            {
                read.Append(c);
                _at++;
                continue;
            }
            Escape(read);
        }
    }

    private void Escape(StringBuilder read)
    {
        _at++;
        if (End) throw Error("string ends in `\\`");
        var c = Here;
        if (IsSpace(c) || NewlineAt(_at) > 0)
        {
            while (!End)
            {
                if (IsSpace(Here)) _at++;
                else if (NewlineAt(_at) is > 0 and var length) NextLine(length);
                else break;
            }
            return;
        }
        _at++;
        switch (c)
        {
            case 'n': read.Append('\n'); break;
            case 'r': read.Append('\r'); break;
            case 't': read.Append('\t'); break;
            case '\\': read.Append('\\'); break;
            case '"': read.Append('"'); break;
            case 'b': read.Append('\b'); break;
            case 'f': read.Append('\f'); break;
            case 's': read.Append(' '); break;
            case 'u':
                if (End || Here != '{') throw Error("a code point escape is \\u{...} with 1 to 6 hex digits");
                var start = ++_at;
                while (!End && Uri.IsHexDigit(Here)) _at++;
                var hex = _text[start.._at];
                if (End || Here != '}' || hex.Length is < 1 or > 6) throw Error("a code point escape is \\u{...} with 1 to 6 hex digits");
                _at++;
                read.Append(CodePoint(hex, _line, Column));
                break;
            default:
                throw Error($"`\\{c}` is not an escape (\\n \\r \\t \\\\ \\\" \\b \\f \\s \\u{{...}}, or \\ before whitespace)");
        }
    }

    private string CodePoint(string hex, int line, int column)
    {
        var code = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (code is >= 0xD800 and <= 0xDFFF || code > 0x10FFFF) throw Error(line, column, $"\\u{{{hex}}} is not a Unicode scalar value");
        return char.ConvertFromUtf32(code);
    }

    private string RawLine(int hashes)
    {
        var (line, column) = (_line, Column - hashes);
        var close = "\"" + new string('#', hashes);
        var start = ++_at;
        while (true)
        {
            if (End || NewlineAt(_at) > 0) throw Error(line, column, $"raw string is not closed on its line with `{close}`");
            if (Ahead(close))
            {
                var text = _text[start.._at];
                _at += close.Length;
                return text;
            }
            _at++;
        }
    }

    // A multi-line string: the lines between the opening `"""` line and the closing one, each
    // with the closing line's indentation removed.
    private string MultiLine(int hashes)
    {
        var (line, column) = (_line, Column - hashes);
        var close = "\"\"\"" + new string('#', hashes);
        _at += 3;
        var first = NewlineAt(_at);
        if (first == 0) throw Error(line, column, "a multi-line string starts on the line after its `\"\"\"`");
        NextLine(first);

        var start = _at;
        while (true)
        {
            if (End) throw Error(line, column, $"multi-line string is never closed with `{close}`");
            if (Ahead(close)) break;
            if (hashes == 0 && Here == '\\')
            {
                _at++;
                if (End) continue;
            }
            if (NewlineAt(_at) is > 0 and var length) NextLine(length);
            else _at++;
        }
        var body = _text[start.._at];
        _at += close.Length;

        if (hashes == 0) body = RemoveEscapedWhitespace(body);
        var lines = SplitLines(body);
        var last = lines[^1];
        if (!last.All(IsSpace)) throw Error(line, column, "the closing `\"\"\"` of a multi-line string must be alone on its line");

        var kept = new List<string>();
        for (var i = 0; i < lines.Count - 1; i++)
        {
            var each = lines[i];
            if (each.All(IsSpace)) kept.Add("");
            else if (!each.StartsWith(last, StringComparison.Ordinal))
                throw Error(line, column, "every line of a multi-line string must start with the closing line's indentation");
            else kept.Add(each[last.Length..]);
        }
        var joined = string.Join("\n", kept);
        return hashes == 0 ? Unescape(joined, line, column) : joined;
    }

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (!IsNewline(c)) continue;
            lines.Add(text[start..i]);
            if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            start = i + 1;
        }
        lines.Add(text[start..]);
        return lines;
    }

    private static string RemoveEscapedWhitespace(string body)
    {
        var read = new StringBuilder();
        for (var i = 0; i < body.Length; i++)
        {
            var c = body[i];
            if (c != '\\')
            {
                read.Append(c);
                continue;
            }
            if (i + 1 < body.Length && (IsSpace(body[i + 1]) || IsNewline(body[i + 1])))
            {
                i++;
                while (i < body.Length && (IsSpace(body[i]) || IsNewline(body[i]))) i++;
                i--;
                continue;
            }
            read.Append(c);
            if (i + 1 < body.Length) read.Append(body[++i]);
        }
        return read.ToString();
    }

    private string Unescape(string text, int line, int column)
    {
        if (!text.Contains('\\')) return text;
        var read = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\')
            {
                read.Append(text[i]);
                continue;
            }
            if (++i >= text.Length) throw Error(line, column, "string ends in `\\`");
            switch (text[i])
            {
                case 'n': read.Append('\n'); break;
                case 'r': read.Append('\r'); break;
                case 't': read.Append('\t'); break;
                case '\\': read.Append('\\'); break;
                case '"': read.Append('"'); break;
                case 'b': read.Append('\b'); break;
                case 'f': read.Append('\f'); break;
                case 's': read.Append(' '); break;
                case 'u':
                    var close = text.IndexOf('}', i);
                    var hex = i + 1 < text.Length && text[i + 1] == '{' && close > i + 1 ? text[(i + 2)..close] : "";
                    if (hex.Length is < 1 or > 6 || !hex.All(Uri.IsHexDigit)) throw Error(line, column, "a code point escape is \\u{...} with 1 to 6 hex digits");
                    read.Append(CodePoint(hex, line, column));
                    i = close;
                    break;
                default:
                    throw Error(line, column, $"`\\{text[i]}` is not an escape (\\n \\r \\t \\\\ \\\" \\b \\f \\s \\u{{...}}, or \\ before whitespace)");
            }
        }
        return read.ToString();
    }
}
