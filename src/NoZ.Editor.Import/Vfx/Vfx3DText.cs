//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The `.vfx3d` file's syntax (KDL-like): a file is entries, an
//  entry a line: its word, then values (numbers, "strings", #true/#false, words, `..`) and
//  properties (`name=value`), then optionally a `{ ... }` block of entries. Entries end at a
//  newline, `;` or `}`. `//` and `/* */` are comments. Every token keeps its line and column
//  so errors point at what is wrong.
//
//  Every entry also keeps where it is in the text (its word's offset, its end, its braces), so
//  the editor can change one line of a file and leave the rest of it as it was (Vfx3DTextEdit).
//
//  This file knows nothing of effects: Vfx3DSource gives the entries their meaning through
//  the vocabulary (Vfx3DVocabulary).
//

using System.Globalization;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public enum Vfx3DTokenKind { Word, Number, String, Bool, Range }

public readonly record struct Vfx3DToken(Vfx3DTokenKind Kind, string Text, float Number, int Line, int Column, int Offset = 0, int End = 0)
{
    public bool IsWord(string word) => Kind == Vfx3DTokenKind.Word && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Kind switch
    {
        Vfx3DTokenKind.String => $"\"{Text}\"",
        Vfx3DTokenKind.Range => "..",
        _ => Text,
    };
}

public sealed class Vfx3DEntry
{
    public string Name = "";
    public int Line, Column;
    public List<Vfx3DToken> Values = [];
    public List<(string Name, Vfx3DToken Value)> Properties = [];
    public List<Vfx3DEntry>? Children;

    // Where it is in the text: its word's offset, the offset just past its last token (its `}`
    // with a block), its braces' offsets (-1: none; an unclosed block's `}` is -1 and its End the
    // text's length).
    public int Start, End, Open = -1, Close = -1;
    public Vfx3DEntry? Parent;

    public bool HasProperty(string name) => Properties.Exists(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}

public readonly record struct Vfx3DDiagnostic(int Line, int Column, string Message)
{
    public override string ToString() => Line > 0 ? $"line {Line}, column {Column}: {Message}" : Message;
}

public sealed class Vfx3DException(IReadOnlyList<Vfx3DDiagnostic> errors)
    : FormatException(string.Join(Environment.NewLine, errors.Select(e => e.ToString())))
{
    public IReadOnlyList<Vfx3DDiagnostic> Errors { get; } = errors;
}

public static class Vfx3DText
{
    private enum Kind { Word, Number, String, Bool, Range, Open, Close, End, Property, Eof }

    private readonly record struct Token(Kind Kind, string Text, float Number, int Line, int Column, int Offset, int End);

    public static List<Vfx3DEntry> Parse(string text, List<Vfx3DDiagnostic> errors)
    {
        var tokens = Lex(text, errors);
        var at = 0;
        var entries = ParseEntries(tokens, ref at, errors, null, text.Length);
        return entries;
    }

    private static List<Vfx3DEntry> ParseEntries(List<Token> tokens, ref int at, List<Vfx3DDiagnostic> errors, Vfx3DEntry? parent, int length)
    {
        var nested = parent != null;
        var entries = new List<Vfx3DEntry>();
        while (true)
        {
            var token = tokens[at];
            if (token.Kind == Kind.End) { at++; continue; }
            if (token.Kind == Kind.Eof)
            {
                if (nested)
                {
                    errors.Add(new(token.Line, token.Column, "missing `}`: a block was not closed"));
                    parent!.End = length;
                }
                return entries;
            }
            if (token.Kind == Kind.Close)
            {
                if (nested)
                {
                    parent!.Close = token.Offset;
                    parent.End = token.End;
                    at++;
                    return entries;
                }
                errors.Add(new(token.Line, token.Column, "unexpected `}`"));
                at++;
                continue;
            }
            if (token.Kind != Kind.Word)
            {
                errors.Add(new(token.Line, token.Column, $"expected a setting's word, found {Describe(token)}"));
                SkipLine(tokens, ref at);
                continue;
            }

            var entry = new Vfx3DEntry { Name = token.Text, Line = token.Line, Column = token.Column, Start = token.Offset, End = token.End, Parent = parent };
            at++;
            while (true)
            {
                var t = tokens[at];
                if (t.Kind is Kind.End or Kind.Eof or Kind.Close or Kind.Open) break;
                at++;
                if (t.Kind == Kind.Property)
                {
                    var value = tokens[at];
                    if (value.Kind is Kind.Word or Kind.Number or Kind.String or Kind.Bool)
                    {
                        entry.Properties.Add((t.Text, ToPublic(value)));
                        entry.End = value.End;
                        at++;
                    }
                    else errors.Add(new(t.Line, t.Column, $"`{t.Text}=` needs a value"));
                    continue;
                }
                entry.Values.Add(ToPublic(t));
                entry.End = t.End;
            }
            if (tokens[at].Kind == Kind.Open)
            {
                entry.Open = tokens[at].Offset;
                entry.End = length;
                at++;
                entry.Children = ParseEntries(tokens, ref at, errors, entry, length);
            }
            entries.Add(entry);
        }
    }

    private static void SkipLine(List<Token> tokens, ref int at)
    {
        while (tokens[at].Kind is not (Kind.End or Kind.Eof or Kind.Close)) at++;
    }

    private static Vfx3DToken ToPublic(Token t) => new(t.Kind switch
    {
        Kind.Number => Vfx3DTokenKind.Number,
        Kind.String => Vfx3DTokenKind.String,
        Kind.Bool => Vfx3DTokenKind.Bool,
        Kind.Range => Vfx3DTokenKind.Range,
        _ => Vfx3DTokenKind.Word,
    }, t.Text, t.Number, t.Line, t.Column, t.Offset, t.End);

    private static string Describe(Token t) => t.Kind switch
    {
        Kind.Number => $"the number {t.Text}",
        Kind.String => $"the string \"{t.Text}\"",
        Kind.Open => "`{`",
        Kind.Range => "`..`",
        Kind.Property => $"`{t.Text}=`",
        _ => $"`{t.Text}`",
    };

    private static List<Token> Lex(string text, List<Vfx3DDiagnostic> errors)
    {
        var tokens = new List<Token>();
        int i = 0, line = 1, lineStart = 0;
        while (i < text.Length)
        {
            var c = text[i];
            var column = i - lineStart + 1;
            var at = i;
            if (c == '\n')
            {
                tokens.Add(new(Kind.End, "", 0, line, column, at, at));
                i++; line++; lineStart = i;
                continue;
            }
            if (char.IsWhiteSpace(c) || c == '﻿') { i++; continue; }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                i += 2;
                while (i < text.Length && !(text[i] == '*' && i + 1 < text.Length && text[i + 1] == '/'))
                {
                    if (text[i] == '\n') { line++; lineStart = i + 1; }
                    i++;
                }
                if (i >= text.Length) errors.Add(new(line, column, "unclosed `/*` comment"));
                i += 2;
                continue;
            }
            if (c == ';') { tokens.Add(new(Kind.End, ";", 0, line, column, at, at + 1)); i++; continue; }
            if (c == '{') { tokens.Add(new(Kind.Open, "{", 0, line, column, at, at + 1)); i++; continue; }
            if (c == '}') { tokens.Add(new(Kind.Close, "}", 0, line, column, at, at + 1)); i++; continue; }
            if (c == '.' && i + 1 < text.Length && text[i + 1] == '.') { tokens.Add(new(Kind.Range, "..", 0, line, column, at, at + 2)); i += 2; continue; }
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                var closed = false;
                while (i < text.Length && text[i] != '\n')
                {
                    if (text[i] == '"') { closed = true; i++; break; }
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        var e = text[i + 1];
                        sb.Append(e switch { 'n' => '\n', 't' => '\t', _ => e });
                        i += 2;
                        continue;
                    }
                    sb.Append(text[i++]);
                }
                if (!closed) errors.Add(new(line, column, "unclosed string"));
                tokens.Add(new(Kind.String, sb.ToString(), 0, line, column, at, i));
                continue;
            }
            if (c == '#')
            {
                var start = i++;
                while (i < text.Length && char.IsLetter(text[i])) i++;
                var word = text[start..i];
                if (word is "#true" or "#false") tokens.Add(new(Kind.Bool, word[1..], word == "#true" ? 1 : 0, line, column, at, i));
                else errors.Add(new(line, column, $"`{word}`: booleans are #true or #false (colors are strings: \"#RRGGBB\")"));
                continue;
            }
            if (char.IsDigit(c) || (c is '-' or '+' or '.') && i + 1 < text.Length && (char.IsDigit(text[i + 1]) || text[i + 1] == '.' && c != '.' && i + 2 < text.Length && char.IsDigit(text[i + 2])))
            {
                var start = i;
                if (c is '-' or '+') i++;
                while (i < text.Length && char.IsDigit(text[i])) i++;
                if (i < text.Length && text[i] == '.' && !(i + 1 < text.Length && text[i + 1] == '.'))
                {
                    i++;
                    while (i < text.Length && char.IsDigit(text[i])) i++;
                }
                if (i < text.Length && text[i] is 'e' or 'E' && i + 1 < text.Length && (char.IsDigit(text[i + 1]) || text[i + 1] is '-' or '+'))
                {
                    i += 2;
                    while (i < text.Length && char.IsDigit(text[i])) i++;
                }
                var s = text[start..i];
                if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && float.IsFinite(number))
                    tokens.Add(new(Kind.Number, s, number, line, column, at, i));
                else errors.Add(new(line, column, $"`{s}` is not a number"));
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                var word = text[start..i];
                if (i < text.Length && text[i] == '=')
                {
                    i++;
                    tokens.Add(new(Kind.Property, word, 0, line, column, at, i));
                }
                else tokens.Add(new(Kind.Word, word, 0, line, column, at, i));
                continue;
            }
            errors.Add(new(line, column, $"unexpected character `{c}`"));
            i++;
        }
        tokens.Add(new(Kind.End, "", 0, line, text.Length - lineStart + 1, text.Length, text.Length));
        tokens.Add(new(Kind.Eof, "", 0, line, text.Length - lineStart + 1, text.Length, text.Length));
        return tokens;
    }

    public static string Number(float value)
    {
        if (value == MathF.Round(value) && MathF.Abs(value) < 1e7f) return ((int)value).ToString(CultureInfo.InvariantCulture);
        return value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    public static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
