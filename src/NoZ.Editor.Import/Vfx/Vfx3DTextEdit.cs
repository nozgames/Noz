//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor's changes to a `.vfx3d` file, made to its text: the text is the only state, so
//  every change rewrites just the lines it is about and leaves everything else as it was
//  (comments, blank lines, order, spacing, lines the editor does not understand). The editor
//  reads the text again after each change.
//
//  A change is made of a few primitives on entries found by their place in the parse tree (a
//  path of child indices): replace an entry's values, insert a child, remove an entry, and lay
//  a one-line block out on lines ("explode") when a line would otherwise get too long or a
//  multi-line value goes into it. Each primitive parses the text again, so offsets never go
//  stale. Setting a value reconciles the new value with the one written: a curve whose key
//  moved changes that key's numbers only, a key added is a line added, and comments inside the
//  value stay. New lines go where Unity's order puts them (Vfx3DVocabulary), indented like
//  their neighbours, with the file's line endings; a one-line block stays on one line while it
//  fits.
//
//      startSize 0.03 .. 0.07          // a setting: its values replaced
//      sizeOverLifetime {
//          size curve { key 0 1; key 0.7 0.8; key 1 0 }    // one key's numbers replaced
//      }
//      shape { shapeType circle; radius 0.7 }             // inserted inline: `; arc 180`
//

using System.Text;

namespace NoZ.Editor.Graphics3D;

public static class Vfx3DTextEdit
{
    private const int MaxLine = 100;

    // ---- the file's settings ----

    // An emitter's setting (place "" its own lines, else a module's word) set to `value`: the
    // line changed where it is, else inserted in Unity's order (its module added if need be).
    public static string SetSetting(string text, string emitter, string place, string word, Vfx3DValue value) =>
        SetEntry(text, emitter, place, word, word + " " + WriteValue(value));

    // The same with the value as text (what follows the word): `0.5 .. 1`, `curve { ... }`.
    public static string SetSettingText(string text, string emitter, string place, string word, string valueText) =>
        SetEntry(text, emitter, place, word, word + " " + valueText);

    public static string RemoveSetting(string text, string emitter, string place, string word)
    {
        var entries = Parse(text);
        var path = SettingPath(entries, emitter, place, word);
        return path == null ? text : Remove(text, path, comments: false);
    }

    private static string SetEntry(string text, string emitter, string place, string word, string entryText)
    {
        var fragment = Fragment(entryText);
        var entries = Parse(text);
        var path = SettingPath(entries, emitter, place, word);
        if (path != null) return Reconcile(text, path, fragment);
        if (place != Vfx3DVocabulary.Emitter && ModulePath(entries, emitter, place) == null)
        {
            text = AddModule(text, emitter, place);
            entries = Parse(text);
        }
        var parent = place == Vfx3DVocabulary.Emitter ? EmitterPath(entries, emitter) : ModulePath(entries, emitter, place);
        if (parent == null) return text;
        var block = At(entries, parent);
        var rank = Rank(place, word);
        return InsertChild(text, parent, InsertIndex(block, place, rank), fragment);
    }

    // Where a line of rank `rank` goes among a block's children: after the last one that comes
    // before it in Unity's order.
    private static int InsertIndex(Vfx3DEntry block, string place, int rank)
    {
        var children = block.Children ?? [];
        var index = 0;
        for (var i = 0; i < children.Count; i++)
            if (Rank(place, children[i].Name) is var r && r >= 0 && r < rank) index = i + 1;
        return index;
    }

    // Unity's order of a block's lines: `enabled` first, then the vocabulary's settings, then
    // modules (on an emitter) or bursts and sub-emitter lines (in a module); -1: not known.
    private static int Rank(string place, string word)
    {
        if (Is(word, "enabled")) return 0;
        var i = 1;
        foreach (var term in Vfx3DVocabulary.Of(place))
        {
            if (Is(term.Word, word)) return i;
            i++;
        }
        if (place == Vfx3DVocabulary.Emitter)
            for (var m = 0; m < Vfx3DVocabulary.Modules.Count; m++)
                if (Is(Vfx3DVocabulary.Modules[m].Word, word)) return 1000 + m;
        if (Is(word, "burst") || Is(word, "birth") || Is(word, "death") || Is(word, "plane")) return 2000;
        return -1;
    }

    // ---- modules ----

    public static string AddModule(string text, string emitter, string module)
    {
        var entries = Parse(text);
        if (ModulePath(entries, emitter, module) is { } existing)
        {
            // Written and turned off: turned on.
            var block = At(entries, existing);
            var enabled = ChildIndex(block, "enabled");
            return enabled >= 0 ? Remove(text, [.. existing, enabled], comments: false) : text;
        }
        var path = EmitterPath(entries, emitter);
        if (path == null) return text;
        var word = Vfx3DVocabulary.Module(module)?.Word ?? module;
        return InsertChild(text, path, InsertIndex(At(entries, path), Vfx3DVocabulary.Emitter, Rank(Vfx3DVocabulary.Emitter, word)), Fragment(word + " { }"));
    }

    public static string RemoveModule(string text, string emitter, string module)
    {
        var path = ModulePath(Parse(text), emitter, module);
        return path == null ? text : Remove(text, path, comments: false);
    }

    // A module's tick (Unity's): off writes `enabled #false`, on takes it away (and an empty
    // block of a module that is on unless said, so `shape { }` does not linger).
    public static string SetModuleEnabled(string text, string emitter, string module, bool enabled)
    {
        var entries = Parse(text);
        var def = Vfx3DVocabulary.Module(module);
        var path = ModulePath(entries, emitter, module);
        if (enabled)
        {
            if (path == null) return def is { OnUnlessSaid: true } ? text : AddModule(text, emitter, module);
            var block = At(entries, path);
            var at = ChildIndex(block, "enabled");
            if (at < 0) return text;
            text = Remove(text, [.. path, at], comments: false);
            entries = Parse(text);
            block = At(entries, path);
            if (def is { OnUnlessSaid: true } && (block.Children == null || block.Children.Count == 0) && !HasComment(text, block))
                text = Remove(text, path, comments: false);
            return text;
        }
        if (path == null)
        {
            text = AddModule(text, emitter, module);
            entries = Parse(text);
            path = ModulePath(entries, emitter, module)!;
        }
        var b = At(entries, path);
        var e = ChildIndex(b, "enabled");
        if (e >= 0) return Reconcile(text, [.. path, e], Fragment("enabled #false"));
        return InsertChild(text, path, 0, Fragment("enabled #false"));
    }

    // ---- emitters ----

    public static string AddEmitter(string text, string name)
    {
        var nl = NewLine(text);
        var sb = new StringBuilder(text);
        var end = text.TrimEnd();
        sb.Length = end.Length;
        if (end.Length > 0) sb.Append(nl).Append(nl);
        sb.Append("emitter ").Append(Vfx3DText.Quote(name)).Append(" {").Append(nl).Append('}').Append(nl);
        return sb.ToString();
    }

    // An emitter taken out with the comment lines just over it, and the sub-emitter lines of
    // other emitters that name it.
    public static string RemoveEmitter(string text, string name)
    {
        foreach (var (path, _) in SubEmitterLines(Parse(text), name).Reverse())
            text = Remove(text, path, comments: false);
        var at = EmitterPath(Parse(text), name);
        return at == null ? text : Remove(text, at, comments: true);
    }

    public static string RenameEmitter(string text, string oldName, string newName)
    {
        var entries = Parse(text);
        var splices = new List<Splice>();
        var emitter = EmitterPath(entries, oldName);
        if (emitter == null) return text;
        var token = At(entries, emitter).Values[0];
        splices.Add(new(token.Offset, token.End - token.Offset, Vfx3DText.Quote(newName)));
        foreach (var (_, line) in SubEmitterLines(entries, oldName))
            splices.Add(new(line.Values[0].Offset, line.Values[0].End - line.Values[0].Offset, Vfx3DText.Quote(newName)));
        return Apply(text, splices);
    }

    // A copy of an emitter's lines (and its comments) after it, named `newName`.
    public static string DuplicateEmitter(string text, string name, string newName)
    {
        var entries = Parse(text);
        var path = EmitterPath(entries, name);
        if (path == null) return text;
        var e = At(entries, path);
        var nl = NewLine(text);
        var start = LineStart(text, e.Start);
        var end = AfterLine(text, e.End);
        if (end == text.Length && !text.EndsWith('\n'))
        {
            text += nl;
            end = text.Length;
        }
        text = text.Insert(end, nl + text[start..end]);
        entries = Parse(text);
        var copyIndex = path[0] + 1;
        var token = entries[copyIndex].Values[0];
        return Apply(text, [new(token.Offset, token.End - token.Offset, Vfx3DText.Quote(newName))]);
    }

    // ---- bursts (emission) ----

    public static string AddBurst(string text, string emitter, string burstText = "burst { time 0; count 30 }")
    {
        var entries = Parse(text);
        if (ModulePath(entries, emitter, Vfx3DVocabulary.Emission) == null)
        {
            text = AddModule(text, emitter, Vfx3DVocabulary.Emission);
            entries = Parse(text);
        }
        var path = ModulePath(entries, emitter, Vfx3DVocabulary.Emission)!;
        var block = At(entries, path);
        return InsertChild(text, path, InsertIndex(block, Vfx3DVocabulary.Emission, 2001), Fragment(burstText));
    }

    public static string RemoveBurst(string text, string emitter, int index)
    {
        var path = LinePath(Parse(text), emitter, Vfx3DVocabulary.Emission, index, "burst");
        return path == null ? text : Remove(text, path, comments: false);
    }

    private static readonly string[] BurstOrder = ["time", "count", "cycles", "interval", "probability"];

    // A burst's line (time, count, cycles, interval, probability) set, or taken out with null.
    public static string SetBurstField(string text, string emitter, int index, string word, string? valueText) =>
        SetLineField(text, LinePath(Parse(text), emitter, Vfx3DVocabulary.Emission, index, "burst"), BurstOrder, word, valueText);

    // ---- collision planes ----

    public static string AddPlane(string text, string emitter, string planeText = "plane { }")
    {
        var entries = Parse(text);
        if (ModulePath(entries, emitter, Vfx3DVocabulary.Collision) == null)
        {
            text = AddModule(text, emitter, Vfx3DVocabulary.Collision);
            entries = Parse(text);
        }
        var path = ModulePath(entries, emitter, Vfx3DVocabulary.Collision)!;
        var block = At(entries, path);
        return InsertChild(text, path, InsertIndex(block, Vfx3DVocabulary.Collision, 2001), Fragment(planeText));
    }

    public static string RemovePlane(string text, string emitter, int index)
    {
        var path = LinePath(Parse(text), emitter, Vfx3DVocabulary.Collision, index, "plane");
        return path == null ? text : Remove(text, path, comments: false);
    }

    private static readonly string[] PlaneOrder = ["position", "rotation"];

    // A plane's line (position, rotation) set, or taken out with null.
    public static string SetPlaneField(string text, string emitter, int index, string word, string? valueText) =>
        SetLineField(text, LinePath(Parse(text), emitter, Vfx3DVocabulary.Collision, index, "plane"), PlaneOrder, word, valueText);

    // ---- sub-emitters ----

    public static string AddSubEmitter(string text, string emitter, string trigger, string target)
    {
        var entries = Parse(text);
        if (ModulePath(entries, emitter, Vfx3DVocabulary.SubEmitters) == null)
        {
            text = AddModule(text, emitter, Vfx3DVocabulary.SubEmitters);
            entries = Parse(text);
        }
        var path = ModulePath(entries, emitter, Vfx3DVocabulary.SubEmitters)!;
        var block = At(entries, path);
        return InsertChild(text, path, block.Children?.Count ?? 0, Fragment(trigger + " " + Vfx3DText.Quote(target)));
    }

    public static string RemoveSubEmitter(string text, string emitter, int index)
    {
        var path = LinePath(Parse(text), emitter, Vfx3DVocabulary.SubEmitters, index, "birth", "death");
        return path == null ? text : Remove(text, path, comments: false);
    }

    // A sub-emitter line's trigger (birth, death) and emitter.
    public static string SetSubEmitter(string text, string emitter, int index, string trigger, string target)
    {
        var entries = Parse(text);
        var path = LinePath(entries, emitter, Vfx3DVocabulary.SubEmitters, index, "birth", "death");
        if (path == null) return text;
        var e = At(entries, path);
        var splices = new List<Splice>();
        if (e.Values.Count > 0)
            splices.Add(new(e.Values[0].Offset, e.Values[0].End - e.Values[0].Offset, Vfx3DText.Quote(target)));
        if (!Is(e.Name, trigger)) splices.Add(new(e.Start, e.Name.Length, trigger));
        return Apply(text, splices);
    }

    private static readonly string[] SubEmitterOrder = ["inherit", "emitProbability"];

    public static string SetSubEmitterField(string text, string emitter, int index, string word, string? valueText) =>
        SetLineField(text, LinePath(Parse(text), emitter, Vfx3DVocabulary.SubEmitters, index, "birth", "death"), SubEmitterOrder, word, valueText);

    private static string SetLineField(string text, int[]? path, string[] order, string word, string? valueText)
    {
        if (path == null) return text;
        var entries = Parse(text);
        var line = At(entries, path);
        var at = ChildIndex(line, word);
        if (valueText == null)
        {
            if (at < 0) return text;
            text = Remove(text, [.. path, at], comments: false);
            // A sub-emitter line left with an empty block: the block goes.
            var e = At(Parse(text), path);
            if (e.Open >= 0 && e.Close >= 0 && e.Children is { Count: 0 } && !HasComment(text, e) && !Is(e.Name, "burst") && !Is(e.Name, "plane"))
                text = Apply(text, [new(e.Values.Count > 0 ? e.Values[^1].End : e.Start + e.Name.Length, e.End - (e.Values.Count > 0 ? e.Values[^1].End : e.Start + e.Name.Length), "")]);
            return text;
        }
        var fragment = Fragment(word + " " + valueText);
        if (at >= 0) return Reconcile(text, [.. path, at], fragment);
        var rank = Array.FindIndex(order, w => Is(w, word));
        var index = 0;
        var children = line.Children ?? [];
        for (var i = 0; i < children.Count; i++)
            if (Array.FindIndex(order, w => Is(w, children[i].Name)) is var r && r >= 0 && r < rank) index = i + 1;
        return InsertChild(text, path, index, fragment);
    }

    // ---- the file's own lines ----

    // A top-level line (`previewRadius`): set, inserted after `version`, or taken out (null).
    public static string SetTop(string text, string word, string? valueText)
    {
        var entries = Parse(text);
        var at = entries.FindIndex(e => Is(e.Name, word));
        if (valueText == null) return at < 0 ? text : Remove(text, [at], comments: false);
        var fragment = Fragment(word + " " + valueText);
        if (at >= 0) return Reconcile(text, [at], fragment);
        var nl = NewLine(text);
        var version = entries.FindIndex(e => Is(e.Name, "version"));
        var position = version >= 0 ? AfterLine(text, entries[version].End) : 0;
        if (version < 0)
        {
            // After the leading comment lines.
            var first = entries.Count > 0 ? LineStart(text, entries[0].Start) : text.Length;
            position = first;
        }
        var line = Render(fragment.Entry, "", "    ", nl, MaxLine) + nl;
        if (position >= text.Length && text.Length > 0 && !text.EndsWith('\n')) line = nl + line;
        return text.Insert(position, line);
    }

    // ---- a whole file ----

    // What an entry says, whatever its spacing and comments; and as one line.
    internal static string Says(Vfx3DEntry e) => Signature(e);
    internal static string Line(Vfx3DEntry e) => e.Name + OneLine(e);

    // The text made to say `wanted`, changing only what differs (Vfx3DMerge puts two edits together
    // with it). From the last to the first, so what stands before stays where it is.
    internal static string Rewrite(string text, List<Vfx3DEntry> wanted, string nl)
    {
        static string Key(Vfx3DEntry e) => e.Name.ToLowerInvariant() + (Is(e.Name, "emitter") && e.Values.Count > 0 ? " " + e.Values[0].Text : "");
        var keys = wanted.Select(Key).ToList();
        var have = Parse(text);
        var next = keys.Count;
        for (var i = have.Count - 1; i >= 0; i--)
        {
            // Not wanted, there twice, or out of order (written anew where it goes).
            var at = keys.LastIndexOf(Key(have[i]));
            if (at < 0 || at >= next) text = Remove(text, [i], comments: Is(have[i].Name, "emitter"));
            else next = at;
        }
        for (var i = 0; i < wanted.Count; i++)
        {
            have = Parse(text);
            if (i < have.Count && Key(have[i]) == keys[i])
            {
                text = Reconcile(text, [i], FragmentOf(wanted[i]));
                continue;
            }
            var emitter = Is(wanted[i].Name, "emitter");
            var line = Render(wanted[i], "", IndentUnit(text), nl, emitter ? 0 : MaxLine);
            if (i == 0) text = text.Insert(have.Count > 0 ? LineStart(text, have[0].Start) : text.Length, line + nl + (emitter ? nl : ""));
            else
            {
                var at = AfterLine(text, have[i - 1].End);
                text = text.Insert(at, (at > 0 && text[at - 1] != '\n' ? nl : "") + (emitter ? nl : "") + line + nl);
            }
        }
        return text;
    }

    // ---- finding things ----

    public static List<Vfx3DEntry> Parse(string text) => Vfx3DText.Parse(text, []);

    public static int[]? EmitterPath(List<Vfx3DEntry> entries, string name)
    {
        for (var i = 0; i < entries.Count; i++)
            if (Is(entries[i].Name, "emitter") && entries[i].Values.Count > 0 && entries[i].Values[0].Kind == Vfx3DTokenKind.String && entries[i].Values[0].Text == name)
                return [i];
        return null;
    }

    public static int[]? ModulePath(List<Vfx3DEntry> entries, string emitter, string module)
    {
        var path = EmitterPath(entries, emitter);
        if (path == null) return null;
        var at = ChildIndex(At(entries, path), module);
        return at < 0 ? null : [.. path, at];
    }

    public static int[]? SettingPath(List<Vfx3DEntry> entries, string emitter, string place, string word)
    {
        var parent = place == Vfx3DVocabulary.Emitter ? EmitterPath(entries, emitter) : ModulePath(entries, emitter, place);
        if (parent == null) return null;
        var block = At(entries, parent);
        if (place == Vfx3DVocabulary.Emitter && Vfx3DVocabulary.Module(word) != null) return null;
        var at = ChildIndex(block, word);
        return at < 0 ? null : [.. parent, at];
    }

    // The index-th line of a module named one of `names` (bursts, sub-emitter lines).
    public static int[]? LinePath(List<Vfx3DEntry> entries, string emitter, string module, int index, params string[] names)
    {
        var path = ModulePath(entries, emitter, module);
        if (path == null) return null;
        var children = At(entries, path).Children ?? [];
        var n = 0;
        for (var i = 0; i < children.Count; i++)
        {
            if (!names.Any(x => Is(x, children[i].Name))) continue;
            if (n++ == index) return [.. path, i];
        }
        return null;
    }

    private static IEnumerable<(int[] Path, Vfx3DEntry Line)> SubEmitterLines(List<Vfx3DEntry> entries, string target)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (!Is(entries[i].Name, "emitter") || entries[i].Children == null) continue;
            var children = entries[i].Children!;
            for (var m = 0; m < children.Count; m++)
            {
                if (!Is(children[m].Name, Vfx3DVocabulary.SubEmitters) || children[m].Children == null) continue;
                var lines = children[m].Children!;
                for (var l = 0; l < lines.Count; l++)
                    if ((Is(lines[l].Name, "birth") || Is(lines[l].Name, "death")) && lines[l].Values.Count > 0 && lines[l].Values[0].Text == target)
                        yield return ([i, m, l], lines[l]);
            }
        }
    }

    public static Vfx3DEntry At(List<Vfx3DEntry> entries, int[] path)
    {
        var e = entries[path[0]];
        for (var i = 1; i < path.Length; i++) e = e.Children![path[i]];
        return e;
    }

    private static int ChildIndex(Vfx3DEntry block, string word) => block.Children?.FindIndex(c => Is(c.Name, word)) ?? -1;

    // ---- the primitives ----

    private readonly record struct Splice(int Start, int Length, string With);

    private sealed record FragmentText(Vfx3DEntry Entry, string Source);

    private static FragmentText Fragment(string text)
    {
        var errors = new List<Vfx3DDiagnostic>();
        var entries = Vfx3DText.Parse(text, errors);
        if (entries.Count != 1 || errors.Count > 0) throw new ArgumentException($"not one line: {text} ({string.Join("; ", errors)})");
        return new(entries[0], text);
    }

    private static string WriteValue(Vfx3DValue value)
    {
        var sb = new StringBuilder();
        Vfx3DValues.Write(sb, value, "");
        return sb.ToString();
    }

    private static string Apply(string text, List<Splice> splices)
    {
        var sb = new StringBuilder(text);
        foreach (var s in splices.OrderByDescending(s => s.Start))
        {
            sb.Remove(s.Start, s.Length);
            sb.Insert(s.Start, s.With);
        }
        return sb.ToString();
    }

    // The entry at `path` made to say what `fragment` says, changing only what differs.
    private static string Reconcile(string text, int[] path, FragmentText fragment)
    {
        var entries = Parse(text);
        var old = At(entries, path);
        var neu = fragment.Entry;
        var nameEnd = old.Start + old.Name.Length;

        if ((old.Open >= 0) != (neu.Open >= 0) || old.Open >= 0 && old.Close < 0)
        {
            // Constant to curve and back: the value after the word is written anew.
            var oneLine = !AloneOnLine(text, old);
            var indent = Indent(text, old.Start);
            var rendered = RenderTail(neu, indent, IndentUnit(text), NewLine(text), oneLine ? int.MaxValue : MaxLine - indent.Length);
            if (oneLine && rendered.Contains('\n') && old.Parent != null)
                return Reconcile(Explode(text, path[..^1]), path, fragment);
            return Apply(text, [new(nameEnd, old.End - nameEnd, rendered)]);
        }

        if (Head(old) != Head(neu))
        {
            var headEnd = old.Open >= 0 ? old.Open : old.End;
            var newHead = HeadText(neu);
            var with = newHead.Length > 0 ? " " + newHead + (old.Open >= 0 ? " " : "") : old.Open >= 0 ? " " : "";
            text = Apply(text, [new(nameEnd, headEnd - nameEnd, with)]);
        }
        if (old.Open < 0) return text;
        return ReconcileChildren(text, path, neu.Children!);
    }

    // A block's children made to be `wanted`: the ones that match stay as written, those that
    // changed in place are reconciled, the rest removed or inserted. From the last to the
    // first, so the indices of those before stay right.
    private static string ReconcileChildren(string text, int[] path, List<Vfx3DEntry> wanted)
    {
        var have = At(Parse(text), path).Children!;
        var a = have.Select(Signature).ToArray();
        var b = wanted.Select(Signature).ToArray();

        // Longest common subsequence of the lines' signatures.
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        // Runs between matches: (old from, old to, new from, new to).
        var runs = new List<(int A0, int A1, int B0, int B1)>();
        int x = 0, y = 0, ra = 0, rb = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y])
            {
                if (ra < x || rb < y) runs.Add((ra, x, rb, y));
                x++; y++;
                ra = x; rb = y;
            }
            else if (y >= b.Length || x < a.Length && lcs[x + 1, y] >= lcs[x, y + 1]) x++;
            else y++;
        }
        if (ra < a.Length || rb < b.Length) runs.Add((ra, a.Length, rb, b.Length));

        for (var r = runs.Count - 1; r >= 0; r--)
        {
            var (a0, a1, b0, b1) = runs[r];
            // Pair the run's lines by name where they line up: changed in place.
            var paired = Math.Min(a1 - a0, b1 - b0);
            var pairs = new List<(int Old, int New)>();
            for (var k = 0; k < paired; k++)
                if (Is(have[a0 + k].Name, wanted[b0 + k].Name)) pairs.Add((a0 + k, b0 + k));
                else break;
            var oldLeft = a0 + pairs.Count;
            var newLeft = b0 + pairs.Count;
            // Inserted lines (after the paired ones), then removed, then the pairs: back to front.
            for (var j = b1 - 1; j >= newLeft; j--)
                text = InsertChild(text, path, a1, FragmentOf(wanted[j]), after: a1 - 1 >= 0 ? a1 - 1 : -1);
            for (var i = a1 - 1; i >= oldLeft; i--)
                text = Remove(text, [.. path, i], comments: false);
            for (var k = pairs.Count - 1; k >= 0; k--)
                text = Reconcile(text, [.. path, pairs[k].Old], FragmentOf(wanted[pairs[k].New]));
        }
        return text;
    }

    private static FragmentText FragmentOf(Vfx3DEntry e) => new(e, "");

    // What an entry says, whatever its spacing and comments.
    private static string Signature(Vfx3DEntry e)
    {
        var sb = new StringBuilder(e.Name.ToLowerInvariant());
        sb.Append(' ').Append(Head(e));
        if (e.Children != null)
        {
            sb.Append('{');
            foreach (var c in e.Children) sb.Append(Signature(c)).Append(';');
            sb.Append('}');
        }
        return sb.ToString();
    }

    private static string Head(Vfx3DEntry e) => HeadText(e);

    private static string HeadText(Vfx3DEntry e)
    {
        var parts = new List<string>();
        foreach (var t in e.Values) parts.Add(Token(t));
        foreach (var (name, value) in e.Properties) parts.Add(name + "=" + Token(value));
        return string.Join(" ", parts);
    }

    private static string Token(Vfx3DToken t) => t.Kind switch
    {
        Vfx3DTokenKind.String => Vfx3DText.Quote(t.Text),
        Vfx3DTokenKind.Bool => "#" + t.Text,
        Vfx3DTokenKind.Range => "..",
        _ => t.Text,
    };

    // An entry as text, at `indent`: on one line if it fits in `width` (or it has no block),
    // else its block's lines each on a line.
    private static string Render(Vfx3DEntry e, string indent, string unit, string nl, int width) =>
        e.Name + RenderTail(e, indent, unit, nl, width);

    private static string RenderTail(Vfx3DEntry e, string indent, string unit, string nl, int width)
    {
        var head = HeadText(e);
        var sb = new StringBuilder();
        if (head.Length > 0) sb.Append(' ').Append(head);
        if (e.Children == null) return sb.ToString();
        var one = OneLine(e);
        if (e.Name.Length + one.Length <= width || e.Children.Count == 0)
            return one;
        sb.Append(" {").Append(nl);
        foreach (var c in e.Children)
            sb.Append(indent).Append(unit).Append(Render(c, indent + unit, unit, nl, width - unit.Length)).Append(nl);
        sb.Append(indent).Append('}');
        return sb.ToString();
    }

    private static string OneLine(Vfx3DEntry e)
    {
        var head = HeadText(e);
        var sb = new StringBuilder();
        if (head.Length > 0) sb.Append(' ').Append(head);
        if (e.Children == null) return sb.ToString();
        if (e.Children.Count == 0) return sb.Append(" { }").ToString();
        sb.Append(" { ");
        for (var i = 0; i < e.Children.Count; i++)
        {
            if (i > 0) sb.Append("; ");
            sb.Append(e.Children[i].Name).Append(OneLine(e.Children[i]));
        }
        return sb.Append(" }").ToString();
    }

    // `fragment` inserted as the child of the block at `parent` that comes at `index` (after
    // the child `after`, -1: first). A one-line block takes it inline while the line fits; an
    // emitter's or a module's empty block, or a line that would get too long, is laid out on
    // lines first.
    private static string InsertChild(string text, int[] parent, int index, FragmentText fragment, int after = int.MinValue)
    {
        var entries = Parse(text);
        var block = At(entries, parent);
        var nl = NewLine(text);
        var unit = IndentUnit(text);
        if (after == int.MinValue) after = index - 1;
        var children = block.Children ?? [];

        var structural = block.Parent == null || block.Parent.Parent == null && Vfx3DVocabulary.Module(block.Name) != null;     // an emitter's or a module's block
        if (block.Open < 0)
        {
            // A line given a block (a burst's or a sub-emitter's): on the line where it fits.
            var compact0 = fragment.Entry.Name + OneLine(fragment.Entry);
            if (!structural && AfterLine(text, block.End) - LineStart(text, block.Start) + compact0.Length + 6 <= MaxLine)
                return Apply(text, [new(block.End, 0, " { " + compact0 + " }")]);
            var indent0 = Indent(text, block.Start);
            var line = Render(fragment.Entry, indent0 + unit, unit, nl, MaxLine - indent0.Length - unit.Length);
            return Apply(text, [new(block.End, 0, " {" + nl + indent0 + unit + line + nl + indent0 + "}")]);
        }
        if (block.Close < 0) throw new InvalidOperationException("the block is not closed");

        var oneLine = !text.AsSpan(block.Open, block.Close - block.Open).Contains('\n');
        if (oneLine)
        {
            var compact = fragment.Entry.Name + OneLine(fragment.Entry);
            var lineLength = AfterLine(text, block.Close) - LineStart(text, block.Start);
            if (children.Count == 0 && structural || lineLength + compact.Length + 2 > MaxLine)
                return InsertChild(Explode(text, parent), parent, index, fragment, after);
            if (children.Count == 0)
                return Apply(text, [new(block.Open + 1, block.Close - block.Open - 1, " " + compact + " ")]);
            if (after >= 0) return Apply(text, [new(children[after].End, 0, "; " + compact)]);
            return Apply(text, [new(children[0].Start, 0, compact + "; ")]);
        }

        // On lines: indented like the block's other lines.
        var indent = ChildIndent(text, block, unit);
        var rendered = Render(fragment.Entry, indent, unit, nl, MaxLine - indent.Length);
        int position;
        if (after >= 0)
        {
            var prev = children[after];
            if (!EndsLine(text, prev.End))
                return InsertChild(Explode(text, parent), parent, index, fragment, after);
            position = AfterLine(text, prev.End);
        }
        else if (children.Count > 0 && !StartsLine(text, children[0].Start) || children.Count == 0 && !EndsLine(text, block.Open + 1))
            return InsertChild(Explode(text, parent), parent, index, fragment, after);
        else position = AfterLine(text, block.Open + 1);
        var insert = indent + rendered + nl;
        if (position > 0 && text[position - 1] != '\n') insert = nl + insert;
        return text.Insert(position, insert);
    }

    // The entry at `path` taken out: its whole lines where it is alone on them (with the
    // comment lines just over it when `comments`), else just it and its separator.
    private static string Remove(string text, int[] path, bool comments)
    {
        var entries = Parse(text);
        var e = At(entries, path);
        if (AloneOnLine(text, e))
        {
            var start = LineStart(text, e.Start);
            var end = AfterLine(text, e.End);
            if (comments)
                while (start > 0)
                {
                    var prev = LineStart(text, start - 1);
                    var line = text[prev..start].Trim();
                    if (!line.StartsWith("//")) break;
                    start = prev;
                }
            // A blank line left on both sides: one goes.
            var blankBefore = start == 0 || IsBlankLine(text, LineStart(text, start - 1), start);
            var blankAfter = end >= text.Length || IsBlankLine(text, end, AfterLine(text, end));
            if (blankBefore && blankAfter && end < text.Length) end = AfterLine(text, end);
            else if (blankBefore && end >= text.Length && start > 0) start = LineStart(text, start - 1);
            return text.Remove(start, end - start);
        }
        var siblings = e.Parent?.Children ?? entries;
        var i = path[^1];
        var next = i + 1 < siblings.Count ? siblings[i + 1] : null;
        var prevSibling = i > 0 ? siblings[i - 1] : null;
        if (next != null && SameLine(text, e.End, next.Start))
            return text.Remove(e.Start, next.Start - e.Start);
        if (prevSibling != null && SameLine(text, prevSibling.End, e.Start))
            return text.Remove(prevSibling.End, e.End - prevSibling.End);
        // Alone in a one-line block: `{ }` left.
        if (e.Parent is { Open: >= 0, Close: >= 0 } p && SameLine(text, p.Open, p.Close))
            return Apply(text, [new(p.Open + 1, p.Close - p.Open - 1, " ")]);
        var end2 = e.End;
        while (end2 < text.Length && (text[end2] == ' ' || text[end2] == '\t' || text[end2] == ';')) end2++;
        return text.Remove(e.Start, end2 - e.Start);
    }

    // A block's children each put on a line of their own (and its `}` on its own), keeping
    // every child's text and any comment between them as they were.
    private static string Explode(string text, int[] path)
    {
        var entries = Parse(text);
        var block = At(entries, path);
        if (block.Open < 0 || block.Close < 0) return text;
        // A block inside another's one line (a gradient's alpha keys): the line it is on is laid
        // out instead (the caller tries again: on its own line the block may well fit), so no
        // block is on lines inside a block that is not.
        if (path.Length > 1 && !StartsLine(text, block.Start))
        {
            var exploded = Explode(text, path[..^1]);
            if (exploded != text) return exploded;
        }
        var nl = NewLine(text);
        var unit = IndentUnit(text);
        var indent = Indent(text, block.Start);
        var inner = indent + unit;
        var children = block.Children ?? [];
        var splices = new List<Splice>();
        var prevEnd = block.Open + 1;
        foreach (var c in children)
        {
            var gap = text[prevEnd..c.Start];
            if (!gap.Contains('\n'))
            {
                var kept = gap.Replace(";", "").Trim();
                splices.Add(new(prevEnd, c.Start - prevEnd, (kept.Length > 0 ? " " + kept : "") + nl + inner));
            }
            prevEnd = c.End;
        }
        var tail = text[prevEnd..block.Close];
        if (!tail.Contains('\n'))
        {
            var kept = tail.Replace(";", "").Trim();
            splices.Add(new(prevEnd, block.Close - prevEnd, (kept.Length > 0 ? " " + kept : "") + nl + indent));
        }
        return Apply(text, splices);
    }

    // ---- lines ----

    public static string NewLine(string text) => text.Contains("\r\n") ? "\r\n" : "\n";

    private static string IndentUnit(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith('\t')) return "\t";
            if (line.StartsWith(' ') && line.TrimStart().Length > 0) return "    ";
        }
        return "    ";
    }

    private static string ChildIndent(string text, Vfx3DEntry block, string unit)
    {
        foreach (var c in block.Children ?? [])
            if (StartsLine(text, c.Start)) return Indent(text, c.Start);
        return Indent(text, block.Start) + unit;
    }

    private static int LineStart(string text, int offset)
    {
        var i = Math.Min(offset, text.Length);
        while (i > 0 && text[i - 1] != '\n') i--;
        return i;
    }

    // Just past the newline ending the line `offset` is on (the text's end on its last line).
    private static int AfterLine(string text, int offset)
    {
        var i = offset;
        while (i < text.Length && text[i] != '\n') i++;
        return i < text.Length ? i + 1 : i;
    }

    private static string Indent(string text, int offset)
    {
        var start = LineStart(text, offset);
        var i = start;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
        return text[start..i];
    }

    private static bool StartsLine(string text, int offset)
    {
        for (var i = offset - 1; i >= 0 && text[i] != '\n'; i--)
            if (text[i] != ' ' && text[i] != '\t') return false;
        return true;
    }

    // Nothing but spaces, `;` and a comment after `offset` on its line.
    private static bool EndsLine(string text, int offset)
    {
        var i = offset;
        while (i < text.Length && text[i] != '\n')
        {
            var c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') return true;
            if (c is not (' ' or '\t' or '\r' or ';')) return false;
            i++;
        }
        return true;
    }

    private static bool AloneOnLine(string text, Vfx3DEntry e) => StartsLine(text, e.Start) && EndsLine(text, e.End);

    private static bool SameLine(string text, int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        return !text.AsSpan(a, b - a).Contains('\n');
    }

    private static bool IsBlankLine(string text, int start, int end) => text[start..Math.Min(end, text.Length)].Trim().Length == 0;

    private static bool HasComment(string text, Vfx3DEntry e) => e.Open >= 0 && e.Close > e.Open && text[(e.Open + 1)..e.Close].Contains("/");

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
