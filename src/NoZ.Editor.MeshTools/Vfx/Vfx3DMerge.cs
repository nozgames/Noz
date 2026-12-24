//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two edits of one .vfx3d put together, without an editor: the text both started from, mine (the
//  editor's) and theirs (an agent's, on disk).
//
//    known by    an emitter by its name (one renamed is found by what it holds), a module and a
//                setting by its word, a burst by its time or place, a plane by its place, a
//                sub-emitter line by its trigger and emitter. A value (a range, a curve, a
//                gradient) is one thing.
//    one side    changed it, added it or took it away: that is taken
//    both        changed it differently: mine, and it is named. One took away what the other
//                changed: what mine did with it, and it is named. Two different emitters added with
//                one name: both stay, theirs gets another name.
//    refused     a text with errors, or a result with some (a sub-emitter whose emitter theirs took away)
//
//  The text is the two put together line by line, so the comments, order and spacing of both stay,
//  then made to say exactly what the above gives (Vfx3DTextEdit.Rewrite).
//

namespace NoZ.Editor.Graphics3D;

public static class Vfx3DMerge
{
    private const string EmitterWord = "emitter";
    private static readonly string[] Lists = ["burst", "plane", "birth", "death"];

    private sealed class Refusal(string why) : Exception(why);

    public static MeshMerge.Result Merge(string baseText, string mine, string theirs)
    {
        var clashes = new List<string>();
        try
        {
            var from = Read(baseText, "the file as it was");
            var my = Read(mine, "the edited effect");
            var its = Read(theirs, "the changed file");
            var wanted = MergeFile(from, my, its, clashes);
            var newLine = Vfx3DTextEdit.NewLine(theirs);
            foreach (var start in new[] { ThreeWay.Lines(baseText, mine, theirs).Replace("\n", newLine), theirs, "" })
            {
                string text;
                try { text = Vfx3DTextEdit.Rewrite(start, wanted, newLine); }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException) { continue; }
                var errors = new List<Vfx3DDiagnostic>();
                Vfx3DSource.Parse(text, errors);
                if (!Vfx3DTextEdit.Parse(text).Select(Vfx3DTextEdit.Says).SequenceEqual(wanted.Select(Vfx3DTextEdit.Says))) continue;
                if (errors.Count > 0) throw new Refusal(errors[0].Message);
                return new(text, clashes);
            }
            throw new Refusal("the result can't be written");
        }
        catch (Refusal e) { return new(null, clashes, e.Message); }
    }

    private static List<Vfx3DEntry> Read(string text, string what)
    {
        var errors = new List<Vfx3DDiagnostic>();
        Vfx3DSource.Parse(text, errors);
        if (errors.Count > 0) throw new Refusal($"{what} has an error: {errors[0]}");
        return Vfx3DTextEdit.Parse(text);
    }

    // ---- the file: its emitters ----

    private static List<Vfx3DEntry> MergeFile(List<Vfx3DEntry> from, List<Vfx3DEntry> mine, List<Vfx3DEntry> theirs, List<string> clashes)
    {
        string[] kb = [.. from.Select(FileKey)], km = Keys(from, mine), kt = Keys(from, theirs);
        // Two different emitters of one name, both new.
        for (var i = 0; i < theirs.Count; i++)
        {
            var at = Array.IndexOf(km, kt[i]);
            if (!IsEmitter(theirs[i]) || at < 0 || kb.Contains(kt[i]) || Likeness(mine[at], theirs[i]) >= 0.5f) continue;
            var name = NameOf(theirs[i]);
            var free = name;
            for (var n = 2; mine.Concat(theirs).Any(e => IsEmitter(e) && NameOf(e) == free); n++) free = $"{name}_{n}";
            clashes.Add($"emitter \"{name}\": both added one; theirs is now \"{free}\"");
            theirs = Renamed(theirs, name, free);
            kt[i] = FileKey(theirs[i]);
        }

        // A sub-emitter line names its emitter by its key while they are put together, so it
        // follows a rename on either side.
        var names = new Dictionary<string, string>();       // key -> its name in the result
        foreach (var key in kb.Concat(km).Concat(kt).Distinct())
        {
            string? was = Name(from, kb, key), my = Name(mine, km, key), its = Name(theirs, kt, key);
            if (was == null && my == null && its == null) continue;
            if (my != null && its != null && was != null && my != was && its != was && my != its)
                clashes.Add($"emitter \"{was}\": the name \"{my}\" is mine, \"{its}\" theirs");
            names[key] = my == null ? its ?? was! : its == null || my != was ? my : its;
        }
        var (b, m, t) = (ByKey(from, kb), ByKey(mine, km), ByKey(theirs, kt));
        var merged = MergeList(b, kb, m, km, t, kt, "", clashes);

        // The names again. A line for an emitter mine took away goes with it.
        var there = merged.Select(x => x.Key).ToHashSet();
        var result = new List<Vfx3DEntry>();
        foreach (var (key, entry) in merged)
        {
            var e = Copy(entry);
            if (IsEmitter(e)) SetName(e, names[key]);
            foreach (var module in e.Children ?? [])
            {
                if (!Is(module.Name, Vfx3DVocabulary.SubEmitters) || module.Children == null) continue;
                module.Children.RemoveAll(line =>
                {
                    if (!IsSub(line) || line.Values.Count == 0) return false;
                    var target = line.Values[0].Text;
                    if (names.TryGetValue(target, out var name)) SetName(line, name);
                    if (there.Contains(target) || km.Contains(target)) return false;
                    clashes.Add($"emitter \"{names.GetValueOrDefault(key)}\" {line.Name} \"{names.GetValueOrDefault(target, target)}\": mine took that emitter away, so the line goes");
                    return true;
                });
            }
            result.Add(e);
        }
        return result;
    }

    private static bool IsEmitter(Vfx3DEntry e) => Is(e.Name, EmitterWord) && e.Values.Count > 0;
    private static bool IsSub(Vfx3DEntry e) => Is(e.Name, "birth") || Is(e.Name, "death");
    private static string NameOf(Vfx3DEntry e) => e.Values[0].Text;
    private static void SetName(Vfx3DEntry e, string name) => e.Values[0] = e.Values[0] with { Kind = Vfx3DTokenKind.String, Text = name };
    private static string FileKey(Vfx3DEntry e) => IsEmitter(e) ? $"{EmitterWord}:{NameOf(e)}" : e.Name.ToLowerInvariant();
    private static string? Name(List<Vfx3DEntry> list, string[] keys, string key) =>
        Array.IndexOf(keys, key) is var i and >= 0 && IsEmitter(list[i]) ? NameOf(list[i]) : null;

    // The keys of a side's entries: the base's where it is the same one, renamed or not.
    private static string[] Keys(List<Vfx3DEntry> from, List<Vfx3DEntry> side)
    {
        string[] old = [.. from.Select(FileKey)], keys = [.. side.Select(FileKey)];
        var gone = Enumerable.Range(0, old.Length).Where(i => IsEmitter(from[i]) && !keys.Contains(old[i])).ToList();
        for (var i = 0; i < keys.Length; i++)
        {
            if (!IsEmitter(side[i]) || old.Contains(keys[i])) continue;
            var e = side[i];
            var was = gone.Select(g => (Index: g, Like: Likeness(from[g], e))).Where(x => x.Like >= 0.5f).OrderByDescending(x => x.Like).FirstOrDefault((-1, 0f)).Item1;
            if (was < 0) continue;
            keys[i] = old[was];
            gone.Remove(was);
        }
        return keys;
    }

    // How much of two emitters is the same, 0 to 1: their lines, a module's one by one.
    private static float Likeness(Vfx3DEntry a, Vfx3DEntry b)
    {
        List<string> x = Lines(a), y = Lines(b);
        if (x.Count + y.Count == 0) return 1f;
        var same = 0;
        foreach (var line in x)
            if (y.Remove(line)) same++;
        return 2f * same / (x.Count + y.Count + same);

        static List<string> Lines(Vfx3DEntry e) =>
            [.. (e.Children ?? []).SelectMany(c => Vfx3DVocabulary.Module(c.Name) != null && c.Children is { Count: > 0 } ? c.Children.Select(l => c.Name + " " + Vfx3DTextEdit.Says(l)) : [Vfx3DTextEdit.Says(c)])];
    }

    private static List<Vfx3DEntry> Renamed(List<Vfx3DEntry> file, string name, string next)
    {
        var copy = file.Select(Copy).ToList();
        foreach (var e in copy.Where(IsEmitter))
        {
            if (NameOf(e) == name) SetName(e, next);
            foreach (var line in Subs(e).Where(l => l.Values[0].Text == name)) SetName(line, next);
        }
        return copy;
    }

    private static List<Vfx3DEntry> ByKey(List<Vfx3DEntry> file, string[] keys)
    {
        var copy = file.Select(Copy).ToList();
        var key = new Dictionary<string, string>();
        for (var i = 0; i < copy.Count; i++)
            if (IsEmitter(copy[i])) key[NameOf(copy[i])] = keys[i];
        foreach (var line in copy.Where(IsEmitter).SelectMany(Subs))
            if (key.TryGetValue(line.Values[0].Text, out var to)) SetName(line, to);
        for (var i = 0; i < copy.Count; i++)
            if (IsEmitter(copy[i])) SetName(copy[i], keys[i]);
        return copy;
    }

    private static IEnumerable<Vfx3DEntry> Subs(Vfx3DEntry emitter) =>
        (emitter.Children ?? []).Where(c => Is(c.Name, Vfx3DVocabulary.SubEmitters)).SelectMany(c => c.Children ?? []).Where(l => IsSub(l) && l.Values.Count > 0);

    // ---- a block ----

    private static List<(string Key, Vfx3DEntry Entry)> MergeList(List<Vfx3DEntry> from, string[] kb, List<Vfx3DEntry> mine, string[] km,
        List<Vfx3DEntry> theirs, string[] kt, string path, List<string> clashes)
    {
        var merged = new List<(string, Vfx3DEntry)>();
        // An entry one side took away is asked about too: after those that are there.
        foreach (var key in ThreeWay.Order([.. kb], [.. km], [.. kt]).Concat(kb).Distinct())
        {
            Vfx3DEntry? Of(List<Vfx3DEntry> list, string[] keys) => Array.IndexOf(keys, key) is var i and >= 0 ? list[i] : null;
            if (MergeEntry(Of(from, kb), Of(mine, km), Of(theirs, kt), key, path, clashes) is { } entry) merged.Add((key, entry));
        }
        return merged;
    }

    private static Vfx3DEntry? MergeEntry(Vfx3DEntry? from, Vfx3DEntry? mine, Vfx3DEntry? theirs, string key, string path, List<string> clashes)
    {
        string? was = from == null ? null : Vfx3DTextEdit.Says(from), my = mine == null ? null : Vfx3DTextEdit.Says(mine), its = theirs == null ? null : Vfx3DTextEdit.Says(theirs);
        if (my == was) return theirs;
        if (its == was || my == its) return mine;
        var name = path + Label(mine ?? theirs!, key);
        if (mine == null) { clashes.Add($"{name}: mine took it away, theirs changed it"); return null; }
        if (theirs == null) { clashes.Add($"{name}: theirs took it away, mine changed it"); return mine; }
        var list = Lists.Any(w => Is(w, mine.Name));
        if (!IsEmitter(mine) && !list && Vfx3DVocabulary.Module(mine.Name) == null)
        {
            clashes.Add($"{name}: `{Short(mine)}` is mine, `{Short(theirs)}` theirs");
            return mine;
        }
        // A block of settings, each put together by itself. What stands before the block (a
        // sub-emitter line's emitter) is matched already.
        var children = MergeList(from?.Children ?? [], BlockKeys(from, from), mine.Children ?? [], BlockKeys(from, mine), theirs.Children ?? [], BlockKeys(from, theirs), name + " ", clashes);
        var entry = Copy(mine);
        if (from != null && Is(mine.Name, from.Name)) entry.Name = theirs.Name;     // birth, death
        entry.Children = mine.Children == null && theirs.Children == null ? null : [.. children.Select(c => c.Entry)];
        entry.Open = entry.Children == null ? -1 : 0;
        return entry;
    }

    private static string Label(Vfx3DEntry e, string key) =>
        IsEmitter(e) ? $"emitter \"{key[(EmitterWord.Length + 1)..]}\"" : key.StartsWith('#') ? $"{e.Name} {int.Parse(key[1..key.IndexOf(' ')]) + 1}" : e.Name;

    private static string Short(Vfx3DEntry e)
    {
        var text = Vfx3DTextEdit.Line(e);
        text = text.Length > e.Name.Length ? text[(e.Name.Length + 1)..] : text;
        return text.Length > 48 ? text[..45] + "..." : text;
    }

    // The keys of a block's lines: a setting's word; of a list (bursts, planes, sub-emitters) the
    // place in the base's list of the line it is.
    private static string[] BlockKeys(Vfx3DEntry? from, Vfx3DEntry? side)
    {
        var lines = side?.Children ?? [];
        var old = (from?.Children ?? []).Where(IsListed).ToList();
        var keys = lines.Select(l => l.Name.ToLowerInvariant()).ToArray();
        var listed = Enumerable.Range(0, lines.Count).Where(i => IsListed(lines[i])).ToList();
        var left = Enumerable.Range(0, old.Count).ToList();

        // The same line, then one that says the same of what it is known by, then what is left in order.
        void Pair(Func<Vfx3DEntry, Vfx3DEntry, bool> same)
        {
            foreach (var i in listed.ToArray())
            {
                var at = left.FindIndex(o => same(old[o], lines[i]));
                if (at < 0) continue;
                keys[i] = $"#{left[at]} {(IsSub(lines[i]) ? "sub" : lines[i].Name.ToLowerInvariant())}";
                left.RemoveAt(at);
                listed.Remove(i);
            }
        }
        Pair((a, b) => Vfx3DTextEdit.Says(a) == Vfx3DTextEdit.Says(b));
        Pair((a, b) => (Is(a.Name, b.Name) || (IsSub(a) && IsSub(b))) && KnownBy(a) is { } known && known == KnownBy(b));
        Pair((a, b) => Is(a.Name, b.Name) && !IsSub(a));
        // Added: by what it says, so the same line added by both is one.
        var added = new Dictionary<string, int>();
        foreach (var i in listed)
        {
            var says = Vfx3DTextEdit.Says(lines[i]);
            var n = added[says] = added.GetValueOrDefault(says) + 1;
            keys[i] = $"+{says} {n}";
        }
        return keys;
    }

    private static bool IsListed(Vfx3DEntry e) => Lists.Any(w => Is(w, e.Name));

    private static string? KnownBy(Vfx3DEntry e) =>
        IsSub(e) ? e.Values.FirstOrDefault().Text :
        Is(e.Name, "burst") ? e.Children?.Find(c => Is(c.Name, "time")) is { } time ? Vfx3DTextEdit.Says(time) : "" : null;

    private static Vfx3DEntry Copy(Vfx3DEntry e) => new()
    {
        Name = e.Name, Values = [.. e.Values], Properties = [.. e.Properties], Children = e.Children?.Select(Copy).ToList(), Open = e.Open, Close = e.Close,
    };

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
