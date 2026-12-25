//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The names in C# code, for unused: the words in quotes, the identifiers, and every name put together while the game
//  runs, as a pattern with holes. $"{biome}_{piece}{(v == 0 ? "" : $"_{letter}")}", "view_" + place, string.Format,
//  string.Join: whatever fills a hole may be any text, so whatever fits the pattern may be meant. Read as text by a small
//  reader of its own (a string can hold code that holds strings), without the compiler.
//

using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Art;

// A name with holes, as it stands in the code at Where.
public sealed class NamePattern
{
    public string Where = "", Says = "";
    public string[] Parts = [];         // what is between the holes; the first and the last may be ""
    public int Letters;                 // of all parts: the more, the surer
    public bool Loose => Letters < 3;   // "{a}_{b}": nearly any name fits
    public bool Exact;                  // "VFX_" alone, in capitals: a mark in a file as often as a name, so only for names in capitals
    public bool Weak;                   // nothing but holes, or a letter or two among them: "{a}{b}", "{w}x{h}"

    private Regex? _fits;
    private Regex Fits_ => _fits ??= new("^" + string.Join("(.*)", Parts.Select(Regex.Escape)) + "$", (Exact ? 0 : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant);

    // A weak one fits every name there is: it counts when the code or the assets know what would fill the first hole or the last.
    public bool Fits(string name, Func<string, bool> known)
    {
        if (!Weak) return Fits_.IsMatch(name);
        for (var i = 1; i < name.Length; i++)
            if ((known(name[..i]) || known(name[i..])) && Fits_.IsMatch(name)) return true;
        return false;
    }
}

public sealed partial class CodeNames
{
    public readonly List<string> Strings = [];                              // a hole in one is a \0
    public readonly List<(string Text, int At)> Words = [];                 // identifiers
    public readonly List<(string Kind, string Name)> Members = [];          // Kind.Name
    public readonly List<NamePattern> Patterns = [];

    private readonly string _code, _file;
    private int _line = 1, _counted;

    // One operand of a chain of +: null is a hole.
    private readonly record struct Piece(List<string?> Parts, int Start, int End, string Call, bool Char);

    private CodeNames(string code, string file) => (_code, _file) = (code, file);

    public static CodeNames Read(string code, string file)
    {
        var names = new CodeNames(code, file);
        names.Span(0, code.Length);
        return names;
    }

    public string Where(int at)
    {
        // (Asked in no strict order: a string inside a string comes before the one around it.)
        if (at < _counted) (_line, _counted) = (1, 0);
        for (; _counted < at; _counted++) if (_code[_counted] == '\n') _line++;
        return $"{_file}:{_line}";
    }

    // ---- the code of a file, or of a hole ----

    private void Span(int from, int to)
    {
        var literals = new List<Piece>();
        var calls = new Stack<string>();
        string word = "", before = "";          // the last identifier, and the one before its point
        for (var i = from; i < to;)
        {
            var c = _code[i];
            if (c == '/' && i + 1 < to && _code[i + 1] == '/') { while (i < to && _code[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < to && _code[i + 1] == '*') { var end = _code.IndexOf("*/", i + 2, to - i - 2, StringComparison.Ordinal); i = end < 0 ? to : end + 2; continue; }
            if (c == '\'')
            {
                var end = i + 1;
                while (end < to && _code[end] != '\'' && _code[end] != '\n') end += _code[end] == '\\' ? 2 : 1;
                end = Math.Min(end + 1, to);
                if (end - i == 3) literals.Add(new([_code[i + 1].ToString()], i, end, Call(), true));
                i = end;
                word = "";
                continue;
            }
            if (c is '"' or '$' or '@' && Literal(i, to, Call()) is { } literal)
            {
                literals.Add(literal);
                i = literal.End;
                word = "";
                continue;
            }
            if (char.IsAsciiLetter(c) || c == '_')
            {
                var end = i + 1;
                while (end < to && (char.IsAsciiLetterOrDigit(_code[end]) || _code[end] == '_')) end++;
                word = _code[i..end];
                Words.Add((word, i));
                if (before.Length > 0) Members.Add((before, word));
                before = "";
                i = end;
                continue;
            }
            if (c == '.') before = word;
            else if (!char.IsWhiteSpace(c)) before = "";
            if (c is '(' or '[' or '{') calls.Push(c == '(' ? word : calls.Count > 0 && c == '[' ? calls.Peek() : "");
            else if (c is ')' or ']' or '}') calls.TryPop(out _);
            if (!char.IsWhiteSpace(c)) word = "";
            i++;
        }
        Chains(literals, from, to);

        string Call() => calls.TryPeek(out var call) ? call : "";
    }

    // "...", @"...", $"...", """...""" and what is mixed of them; null when a $ or @ begins none.
    private Piece? Literal(int start, int to, string call)
    {
        int i = start, dollars = 0;
        var verbatim = false;
        for (; i < to && _code[i] is '$' or '@'; i++) if (_code[i] == '$') dollars++; else verbatim = true;
        if (i >= to || _code[i] != '"') return null;
        var quotes = 0;
        while (i + quotes < to && _code[i + quotes] == '"') quotes++;
        var raw = quotes >= 3;
        if (!raw) quotes = quotes == 2 ? 2 : 1;
        if (quotes == 2) return new([""], start, i + 2, call, false);
        i += quotes;

        var parts = new List<string?>();
        var text = new StringBuilder();
        while (i < to)
        {
            var c = _code[i];
            if (c == '"')
            {
                var run = 1;
                while (i + run < to && _code[i + run] == '"') run++;
                if (raw ? run >= quotes : !(verbatim && run >= 2)) { i += raw ? run : 1; break; }
                text.Append('"', raw ? run : 1);
                i += raw ? run : 2;
                continue;
            }
            if (!raw && !verbatim && c == '\\' && i + 1 < to) { text.Append(_code[i + 1] is '\\' ? '/' : ' '); i += 2; continue; }
            if (!raw && !verbatim && c == '\n') break;          // a string that never ends: this was no string
            if (c == '{')
            {
                var run = 1;
                while (i + run < to && _code[i + run] == '{') run++;
                if (dollars > 0 && !(raw ? run < dollars : run % 2 == 0))
                {
                    text.Append('{', raw ? run - dollars : run / 2);
                    i += run;
                    var end = HoleEnd(i, to);
                    Span(i, end);
                    parts.Add(text.ToString());
                    parts.Add(null);
                    text.Clear();
                    i = Math.Min(end + (raw ? dollars : 1), to);
                    continue;
                }
                // string.Format's {0}, or a template's {name} that somebody replaces.
                if (dollars == 0 && Slot().Match(_code, i, Math.Min(to - i, 64)) is { Success: true } slot)
                {
                    parts.Add(text.ToString());
                    parts.Add(null);
                    text.Clear();
                    i += slot.Length;
                    continue;
                }
                text.Append('{', dollars > 0 && !raw ? run / 2 : run);
                i += run;
                continue;
            }
            if (c == '}' && dollars > 0 && !raw && i + 1 < to && _code[i + 1] == '}') i++;
            text.Append(c);
            i++;
        }
        parts.Add(text.ToString());
        Strings.Add(string.Concat(parts.Select(p => p ?? "\0")));
        return new(parts, start, i, call, false);
    }

    // Where the code in a hole ends: at its }, or stays inside for its brackets and strings.
    private int HoleEnd(int i, int to)
    {
        for (var depth = 0; i < to; i++)
        {
            var c = _code[i];
            if (c is '"' or '$' or '@' && Skipped(i, to) is > 0 and var end) { i = end - 1; continue; }
            if (c == '\'') { i++; while (i < to && _code[i] != '\'') i += _code[i] == '\\' ? 2 : 1; continue; }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']') depth--;
            else if (c == '}' && depth-- == 0) return i;
        }
        return to;
    }

    // The end of the string that begins here, read for nothing but that.
    private int Skipped(int i, int to)
    {
        var (strings, words, members, patterns) = (Strings.Count, Words.Count, Members.Count, Patterns.Count);
        var end = Literal(i, to, "")?.End ?? 0;
        Strings.RemoveRange(strings, Strings.Count - strings);
        Words.RemoveRange(words, Words.Count - words);
        Members.RemoveRange(members, Members.Count - members);
        Patterns.RemoveRange(patterns, Patterns.Count - patterns);
        return end;
    }

    // ---- the names ----

    // Strings with a + between them are one name; what else is added is a hole.
    private void Chains(List<Piece> literals, int from, int to)
    {
        for (var n = 0; n < literals.Count; n++)
        {
            var first = literals[n];
            var parts = new List<string?>();
            if (Before(first.Start, from) == '+') parts.Add(null);
            parts.AddRange(first.Parts);
            var joined = parts[0] == null;
            var text = !first.Char || first.Parts[0] is "_" or "-";        // 'a' + 10 is a number
            var end = first.End;
            while (Next(end, to) is var plus && plus < to && _code[plus] == '+' && !(plus + 1 < to && _code[plus + 1] is '+' or '='))
            {
                joined = true;
                var operand = Next(plus + 1, to);
                if (n + 1 < literals.Count && literals[n + 1].Start == operand) { parts.AddRange(literals[++n].Parts); text |= !literals[n].Char || literals[n].Parts[0] is "_" or "-"; end = literals[n].End; continue; }
                parts.Add(null);
                end = OperandEnd(operand, to);
                while (n + 1 < literals.Count && literals[n + 1].Start < end) { n++; Alone(literals[n]); }
            }
            if (joined && !text) continue;
            if (joined) Add(parts, first.Start, end);
            else Alone(first);
        }
    }

    // Not added to anything here. A part of a name shows it: "_broken", "view_", and "_" given to what joins.
    private void Alone(Piece literal)
    {
        if (literal.Char && literal.Parts[0] is not ("_" or "-")) return;
        if (literal.Parts is ["_" or "-"] && !Joins().IsMatch(literal.Call)) return;
        Add(literal.Parts, literal.Start, literal.End, literal.Parts is [{ } text] && text.Any(char.IsAsciiLetterUpper) && !text.Any(char.IsAsciiLetterLower));
    }

    private void Add(List<string?> pieces, int start, int end, bool exact = false)
    {
        // Of a path the file, without its ending.
        var parts = new List<string?>(pieces);
        for (var i = parts.Count - 1; i >= 0; i--)
            if (parts[i] is { } text && text.LastIndexOfAny(['/', '\\']) is >= 0 and var slash) { parts[i] = text[(slash + 1)..]; parts.RemoveRange(0, i); break; }
        if (parts.Count > 0 && parts[^1] is { } last && Ending().Match(last) is { Success: true } ending) parts[^1] = last[..ending.Index];

        // "_broken" is put behind something, "view_" before something.
        if (parts.Find(p => p != "") is ['_' or '-', ..]) parts.Insert(0, null);
        if (parts.FindLast(p => p != "") is [.., '_' or '-']) parts.Add(null);
        if (!parts.Contains(null)) return;

        var between = new List<string> { "" };
        foreach (var part in parts)
        {
            if (part != null) between[^1] += part;
            else if (between.Count == 1 || between[^1].Length > 0) between.Add("");        // two holes side by side are one
        }
        if (between.Any(p => p.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')))) return;      // no asset's name has that in it
        var letters = between.Sum(p => p.Count(char.IsAsciiLetterOrDigit));
        var weak = letters < 3 && !between.Any(p => p.Contains('_') || p.Contains('-'));
        // One hole and nothing else: the name comes whole from elsewhere, and is found there.
        if (weak && letters == 0 && parts.Count(p => p == null) < 2) return;
        var says = Regex.Replace(_code[start..Math.Min(end, _code.Length)], @"\s+", " ");
        Patterns.Add(new NamePattern { Where = Where(start), Says = says.Length > 100 ? says[..97] + "..." : says, Parts = [.. between], Letters = letters, Weak = weak, Exact = exact });
    }

    private char Before(int i, int from)
    {
        while (--i >= from) if (!char.IsWhiteSpace(_code[i])) return _code[i];
        return '\0';
    }

    private int Next(int i, int to)
    {
        while (i < to && char.IsWhiteSpace(_code[i])) i++;
        return i;
    }

    // An operand of +: up to the next + or whatever ends the sum.
    private int OperandEnd(int i, int to)
    {
        for (var depth = 0; i < to; i++)
        {
            var c = _code[i];
            if (c is '"' or '$' or '@' && Skipped(i, to) is > 0 and var end) { i = end - 1; continue; }
            if (c == '\'') { i++; while (i < to && _code[i] != '\'') i += _code[i] == '\\' ? 2 : 1; continue; }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { if (depth-- == 0) return i; }
            else if (depth == 0 && c is '+' or ',' or ';' or ':' or '?' or '=' or '<' or '>' or '&' or '|') return i;
        }
        return to;
    }

    [GeneratedRegex(@"\G\{\w{1,40}(?:[,:][^{}""\n]{0,20})?\}")]
    private static partial Regex Slot();

    [GeneratedRegex(@"\.[A-Za-z][A-Za-z0-9]*(?:\.meta)?$")]
    private static partial Regex Ending();

    // What puts texts together: Join('_', a, b), Concat(a, "_", b), Append('_'). Split, IndexOf and TrimEnd take apart.
    [GeneratedRegex("^(?:Join|AppendJoin|Concat|Append|Insert|Format|AppendFormat)$")]
    private static partial Regex Joins();
}
