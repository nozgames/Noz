//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two edits of one .anim put together, as MeshMerge does for a .mesh: mine (the editor's, not
//  saved yet, or an undo step's) and theirs (the file another program wrote), both made from the
//  same base (docs/MeshFormat.md "Two at one mesh").
//
//    what only one side changed    is that side's, what it took away too
//    what both changed             is mine, and theirs is named in Clashes
//    one took away, one changed    is mine: it stays when mine changed it, goes when mine took it
//                                  away; named too
//    refused (Text null, Why)      a text that doesn't read, or two sides that make no clip
//                                  together (one made it additive, the other gave it base keys)
//
//  A key is known by its bone, its channel (r, t, s) and its frame, in the clip's own keys and in
//  `edits` alike; a key moved to another frame is one gone and one new. A marker is known by its
//  name (one of several of a name: by name and frame), a header value by its name. What theirs has
//  comes first, in its order, then what mine adds.
//

using System.Globalization;

namespace NoZ.Editor.Graphics3D;

public static class AnimMerge
{
    // As many keys as the clashes name; the rest are counted.
    private const int MaxNamedKeys = 8;

    // The three as texts of the file at `path`. A side nobody changed gives the other's text as
    // it is; else the clip in its canonical form (AnimFile.Write).
    public static MeshMerge.Result Merge(string baseText, string mine, string theirs, string path)
    {
        try
        {
            var (b, m, t) = (AnimFile.Parse(baseText, path), AnimFile.Parse(mine, path), AnimFile.Parse(theirs, path));
            var (textB, textM, textT) = (b.Write(), m.Write(), t.Write());
            if (textT == textB || textT == textM) return new MeshMerge.Result(mine, []);
            if (textM == textB) return new MeshMerge.Result(theirs, []);
            var (merged, clashes, why) = Merge(b, m, t);
            return new MeshMerge.Result(merged?.Write(), clashes, why);
        }
        catch (KdlException e)
        {
            return new MeshMerge.Result(null, [], e.Message);
        }
    }

    // The three as read; none of them is changed (the merged one shares what it takes whole).
    public static (AnimFile? Merged, List<string> Clashes, string Why) Merge(AnimFile b, AnimFile m, AnimFile t)
    {
        var clashes = new List<string>();
        var merged = t.Copy();
        merged.Fps = Value("fps", b.Fps, m.Fps, t.Fps, clashes);
        merged.End = Value("end", b.End, m.End, t.End, clashes);
        merged.RootSpeed = Value("root_speed", b.RootSpeed, m.RootSpeed, t.RootSpeed, clashes);
        merged.Loop = Value("loop", b.Loop, m.Loop, t.Loop, clashes);
        merged.Additive = Value("additive", b.Additive, m.Additive, t.Additive, clashes);
        merged.Direction = Value("direction", b.Direction, m.Direction, t.Direction, clashes);
        merged.Markers = Markers(b.Markers, m.Markers, t.Markers, clashes);

        var keys = new List<string>();
        merged.Bones = ReferenceEquals(m.Bones, b.Bones) ? t.Bones : Bones(b.Bones, m.Bones, t.Bones, keys);
        merged.Edits = Edits(b.Edits, m.Edits, t.Edits, keys);
        clashes.AddRange(keys.Take(MaxNamedKeys));
        if (keys.Count > MaxNamedKeys) clashes.Add($"and {keys.Count - MaxNamedKeys} more keys changed by both");

        if (merged.Additive != null && (merged.Additive.Length == 0 || merged.Bones.Count > 0 || merged.End == null))
            return (null, clashes, "one side made the clip additive, the other gave it keys of its own or took its end away");
        // One side made the clip shorter than the other's edits: they stay in the file, unseen.
        if (PastEnd(merged) is var past and > 0 && PastEnd(m) == 0 && PastEnd(t) == 0)
            clashes.Add($"{past} edit key{(past == 1 ? "" : "s")} now past the clip's end (frame {Text(merged.EndFrame)})");
        return (merged, clashes, "");
    }

    private static int PastEnd(AnimFile anim) =>
        anim.Edits.Bones.Sum(bone => bone.Rotation.Count(k => k.Frame > anim.EndFrame) + bone.Translation.Count(k => k.Frame > anim.EndFrame));

    private static T Value<T>(string name, T old, T mine, T theirs, List<string> clashes)
    {
        var same = EqualityComparer<T>.Default;
        if (same.Equals(mine, old)) return theirs;
        if (!same.Equals(theirs, old) && !same.Equals(theirs, mine)) clashes.Add($"{name}: {Text(mine)} is mine, {Text(theirs)} theirs");
        return mine;
    }

    private static string Text<T>(T value) => value switch
    {
        null => "none",
        AnimDirection way => AnimFile.DirectionName(way),
        bool on => on ? "#true" : "#false",
        IFormattable number => number.ToString("0.#####", CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private static List<AnimMarker> Markers(List<AnimMarker> b, List<AnimMarker> m, List<AnimMarker> t, List<string> clashes)
    {
        if (m.SequenceEqual(b)) return t;
        if (t.SequenceEqual(b)) return m;
        var several = new[] { b, m, t }.SelectMany(side => side.GroupBy(marker => marker.Name).Where(g => g.Count() > 1).Select(g => g.Key)).ToHashSet();
        var merged = Items(Keyed(b), Keyed(m), Keyed(t), (key, frame) => frame is { } at ? Text(at) : $"marker {key.Name}", clashes)
            .Select(item => new AnimMarker(item.Key.Name, item.Value)).ToList();
        return InOrder(m) && InOrder(t) ? [.. merged.OrderBy(marker => marker.Frame)] : merged;

        // A marker twice at one place is one.
        List<((string Name, float Frame) Key, float Value)> Keyed(List<AnimMarker> markers) =>
            [.. markers.Select(marker => ((marker.Name, several.Contains(marker.Name) ? marker.Frame : 0f), marker.Frame)).Distinct()];
        static bool InOrder(List<AnimMarker> markers) => markers.Zip(markers.Skip(1)).All(pair => pair.First.Frame <= pair.Second.Frame);
    }

    private static List<AnimBone> Bones(List<AnimBone> b, List<AnimBone> m, List<AnimBone> t, List<string> clashes)
    {
        var merged = new List<AnimBone>();
        foreach (var name in t.Concat(m).Select(bone => bone.Name).Distinct())
        {
            var (old, mine, its) = (Find(b), Find(m), Find(t));
            var bone = new AnimBone
            {
                Name = name,
                Rotation = [.. Keys($"{name} rotation", old?.Rotation, mine?.Rotation, its?.Rotation, clashes)],
                Translation = [.. Keys($"{name} translation", old?.Translation, mine?.Translation, its?.Translation, clashes)],
                Scale = [.. Keys($"{name} scale", old?.Scale, mine?.Scale, its?.Scale, clashes, scale: true)],
            };
            // One without keys says nothing: it stays while both have it.
            if (bone.Rotation.Count + bone.Translation.Count + bone.Scale.Count > 0 || (mine != null && its != null)) merged.Add(bone);

            AnimBone? Find(List<AnimBone> side) => side.Find(x => x.Name == name);
        }
        return merged;
    }

    private static AnimEdits Edits(AnimEdits b, AnimEdits m, AnimEdits t, List<string> clashes)
    {
        if (m.SameAs(b) || m.SameAs(t)) return t;
        if (t.SameAs(b)) return m;
        var merged = new List<AnimEditBone>();
        foreach (var name in t.Bones.Concat(m.Bones).Select(bone => bone.Name).Distinct())
        {
            var (old, mine, its) = (b.Find(name), m.Find(name), t.Find(name));
            var bone = new AnimEditBone(name,
                Keys($"{name} edited rotation", old?.Rotation, mine?.Rotation, its?.Rotation, clashes),
                Keys($"{name} edited translation", old?.Translation, mine?.Translation, its?.Translation, clashes));
            if (!bone.IsEmpty) merged.Add(bone);
        }
        return merged.Count == 0 ? AnimEdits.Empty : new AnimEdits([.. merged]);
    }

    private static AnimKey[] Keys(string channel, IEnumerable<AnimKey>? b, IEnumerable<AnimKey>? m, IEnumerable<AnimKey>? t, List<string> clashes, bool scale = false)
    {
        return [.. Items(Keyed(b), Keyed(m), Keyed(t), Name, clashes).Select(item => item.Value).OrderBy(key => key.Frame)];

        static List<(float Key, AnimKey Value)> Keyed(IEnumerable<AnimKey>? keys) => [.. (keys ?? []).Select(key => (key.Frame, key))];
        string Name(float frame, AnimKey? key) => key is not { } k ? $"{channel} key at frame {Text(frame)}"
            : scale ? Text(k.Value.X) : $"{Text(k.Value.X)} {Text(k.Value.Y)} {Text(k.Value.Z)}";
    }

    // name(key, null): what it is; name(key, value): a side's value.
    private static List<(TKey Key, TValue Value)> Items<TKey, TValue>(List<(TKey Key, TValue Value)> b, List<(TKey Key, TValue Value)> m,
        List<(TKey Key, TValue Value)> t, Func<TKey, TValue?, string> name, List<string> clashes) where TKey : notnull where TValue : struct, IEquatable<TValue>
    {
        var old = b.ToDictionary(item => item.Key, item => item.Value);
        var left = m.ToDictionary(item => item.Key, item => item.Value);
        var merged = new List<(TKey, TValue)>();
        foreach (var (key, its) in t)
        {
            var known = old.TryGetValue(key, out var was);
            if (!left.Remove(key, out var mine))
            {
                if (!known) merged.Add((key, its));                                     // theirs alone made it
                else if (!its.Equals(was)) clashes.Add($"{name(key, null)}: mine took it away, theirs changed it to {name(key, its)}");
                continue;
            }
            if (known && mine.Equals(was)) mine = its;
            else if (!mine.Equals(its) && !(known && its.Equals(was))) clashes.Add($"{name(key, null)}: {name(key, mine)} is mine, {name(key, its)} theirs");
            merged.Add((key, mine));
        }
        foreach (var (key, mine) in m)
        {
            if (!left.ContainsKey(key)) continue;
            if (old.TryGetValue(key, out var was))
            {
                if (mine.Equals(was)) continue;                                         // theirs took it away
                clashes.Add($"{name(key, null)}: theirs took it away, mine changed it to {name(key, mine)}");
            }
            merged.Add((key, mine));
        }
        return merged;
    }
}
