//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two edits of one .level put together, without an editor: the text both started from, mine (the
//  editor's) and theirs (an agent's, on disk).
//
//    known by    an object by its name, unique in the file (one renamed is found by what it is and
//                where it stands), its values each by itself (a position is one, yaw and rotation
//                are one, every property of `props`), an environment setting by its word
//    groups      which group an object is in is a value of the object; the order in the file is
//                theirs, or mine when only mine moved something
//    one side    changed it, added it or took it away: that is taken
//    both        changed it differently: mine, and it is named. One took away what the other
//                changed: what mine did with it, and it is named. Two different objects added with
//                one name: both stay, theirs gets another name.
//    refused     a text that doesn't read
//
//  The result is the canonical text (LevelFile.Write).
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class LevelMerge
{
    private sealed class Side
    {
        public required LevelFile File;
        public readonly Dictionary<string, LevelObject> Objects = new(StringComparer.Ordinal);   // by key
        public readonly Dictionary<string, string> Parents = new(StringComparer.Ordinal);        // key -> its group's, "" at the top
        public readonly Dictionary<string, List<string>> Lists = new(StringComparer.Ordinal);    // a group's key ("": the top) -> its children's
    }

    private readonly record struct Field(string Name, Func<LevelObject, string> Text, Action<LevelObject, LevelObject> Copy);

    private static readonly Field[] Fields =
    [
        new("asset", o => o.Asset, (to, o) => to.Asset = o.Asset),
        new("collide", o => o.Collide ? "#true" : "#false", (to, o) => to.Collide = o.Collide),
        new("kind", o => LevelFile.ClipKindName(o.ClipKind), (to, o) => to.ClipKind = o.ClipKind),
        new("type", o => o.MarkerType, (to, o) => to.MarkerType = o.MarkerType),
        new("position", o => Text(o.Position), (to, o) => to.Position = o.Position),
        new("rotation", o => o.Rotation is { } r ? Text(r) : Text(o.Yaw), (to, o) => (to.Yaw, to.Rotation) = (o.Yaw, o.Rotation)),
        new("scale", o => Text(o.Scale), (to, o) => to.Scale = o.Scale),
        new("size", o => Text(o.Size), (to, o) => to.Size = o.Size),
        new("color", o => Text(o.Color), (to, o) => to.Color = o.Color),
        new("radius", o => Text(o.Radius), (to, o) => to.Radius = o.Radius),
        new("intensity", o => Text(o.Intensity), (to, o) => to.Intensity = o.Intensity),
        new("flicker", o => Text(o.Flicker), (to, o) => to.Flicker = o.Flicker),
        new("locked", o => o.Locked ? "#true" : "#false", (to, o) => to.Locked = o.Locked),
    ];

    private static string Text(float v) => v.ToString(CultureInfo.InvariantCulture);
    private static string Text(Vector3 v) => $"{Text(v.X)} {Text(v.Y)} {Text(v.Z)}";

    public static MeshMerge.Result Merge(string baseText, string mine, string theirs, string path)
    {
        var clashes = new List<string>();
        LevelFile[] files;
        try { files = [LevelFile.Parse(baseText, path), LevelFile.Parse(mine, path), LevelFile.Parse(theirs, path)]; }
        catch (KdlException e) { return new(null, clashes, e.Message); }

        var b = Read(files[0], null);
        var m = Read(files[1], b);
        var added = files[1].All.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
        FreeNames(files[2], b, m, added, clashes);
        var t = Read(files[2], b);

        var merged = new Dictionary<string, LevelObject>(StringComparer.Ordinal);
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in b.Objects.Keys.Concat(m.Objects.Keys).Concat(t.Objects.Keys).Distinct(StringComparer.Ordinal))
            if (MergeObject(key, b, m, t, clashes) is { } obj)
            {
                merged[key] = obj;
                string? my = m.Parents.GetValueOrDefault(key), its = t.Parents.GetValueOrDefault(key);
                parents[key] = my == null || its == null ? (my ?? its)! : Pick(b.Parents.GetValueOrDefault(key), my, its, $"{key} group", clashes)!;
            }
        // A name one side gave to a new object and the other to a renamed one.
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, obj) in merged.OrderBy(x => m.Objects.ContainsKey(x.Key) ? 0 : 1))
        {
            var name = obj.Name;
            obj.Name = LevelEdit.UniqueName(name, used);
            if (obj.Name != name) clashes.Add($"{name}: both gave something this name; theirs is now {obj.Name}");
        }
        Place(merged, parents, m);

        var file = new LevelFile { File = path, NewLine = files[2].NewLine, Environment = MergeEnvironment(files[0].Environment, files[1].Environment, files[2].Environment, clashes) };
        file.Objects = Children("");
        return new(file.Write(), clashes);

        List<LevelObject> Children(string group)
        {
            List<string> Of(Side side) => [.. (side.Lists.GetValueOrDefault(group) ?? []).Where(k => parents.GetValueOrDefault(k) == group)];
            var order = ThreeWay.Order(Of(b), Of(m), Of(t));
            // One whose group is gone: at the end of the top.
            var there = order.ToHashSet(StringComparer.Ordinal);
            order.AddRange(parents.Where(p => p.Value == group && !there.Contains(p.Key)).Select(p => p.Key));
            var list = new List<LevelObject>();
            foreach (var key in order)
            {
                if (!merged.TryGetValue(key, out var obj)) continue;
                if (obj.IsGroup) obj.Children = Children(key);
                list.Add(obj);
            }
            return list;
        }
    }

    // ---- which object is which ----

    // Keyed by the base's names: an object renamed keeps its key.
    private static Side Read(LevelFile file, Side? from)
    {
        var side = new Side { File = file };
        var names = LevelEdit.Names(file);
        var gone = from?.Objects.Where(o => !names.Contains(o.Key)).ToList() ?? [];
        void Walk(List<LevelObject> list, string group)
        {
            var keys = side.Lists[group] = [];
            foreach (var obj in list)
            {
                var key = obj.Name;
                if (from != null && !from.Objects.ContainsKey(key))
                {
                    var was = gone.FindIndex(g => IsSame(g.Value, obj));
                    if (was >= 0)
                    {
                        key = gone[was].Key;
                        gone.RemoveAt(was);
                    }
                }
                side.Objects[key] = obj;
                side.Parents[key] = group;
                keys.Add(key);
                if (obj.Children != null) Walk(obj.Children, key);
            }
        }
        Walk(file.Objects, "");
        return side;
    }

    // What a renamed object still is: a group with something of the same in it, else the same thing at the same place.
    private static bool IsSame(LevelObject a, LevelObject b) =>
        a.Kind == b.Kind && (a.IsGroup
            ? a.Children!.Any(c => b.Children!.Exists(d => d.Name == c.Name))
            : a.Asset == b.Asset && a.ClipKind == b.ClipKind && a.MarkerType == b.MarkerType && a.Position == b.Position);

    // Theirs' new objects whose name mine gave to another new one get a free name.
    private static void FreeNames(LevelFile theirs, Side from, Side mine, HashSet<string> used, List<string> clashes)
    {
        used.UnionWith(from.Objects.Keys);
        var its = LevelEdit.Names(theirs);
        foreach (var obj in theirs.All.ToArray())
        {
            if (from.Objects.ContainsKey(obj.Name) || !mine.Objects.TryGetValue(obj.Name, out var other)) continue;
            if (obj.IsGroup && other.IsGroup || !obj.IsGroup && Same(obj, other)) continue;
            var name = obj.Name;
            used.UnionWith(its);
            obj.Name = LevelEdit.UniqueName(name, used);
            clashes.Add($"{name}: both added one; theirs is now {obj.Name}");
        }
    }

    private static bool Same(LevelObject a, LevelObject b) =>
        a.Kind == b.Kind && a.Name == b.Name && Fields.All(f => f.Text(a) == f.Text(b)) && SameProps(a, b);

    private static bool SameProps(LevelObject a, LevelObject b) =>
        a.Props.Count == b.Props.Count && a.Props.All(p => b.Props.Exists(q => q.Name == p.Name && ValueText(q) == ValueText(p)));

    // As written: a string "5" isn't the number 5.
    private static string ValueText(KdlProperty prop) => KdlWriter.WriteNode(new KdlNode("p", prop.Value)).Trim()[2..];

    // ---- an object ----

    private static LevelObject? MergeObject(string key, Side b, Side m, Side t, List<string> clashes)
    {
        LevelObject? from = b.Objects.GetValueOrDefault(key), mine = m.Objects.GetValueOrDefault(key), theirs = t.Objects.GetValueOrDefault(key);
        if (mine == null || theirs == null)
        {
            var left = mine ?? theirs;
            if (from == null) return left;
            if (left == null) return null;
            var changed = !Same(from, left) || b.Parents[key] != (mine != null ? m : t).Parents[key];
            if (changed) clashes.Add(mine == null ? $"{key}: mine took it away, theirs changed it" : $"{key}: theirs took it away, mine changed it");
            return changed ? mine : null;
        }
        if (mine.Kind != theirs.Kind)
        {
            if (from != null && mine.Kind == from.Kind && Same(from, mine)) return theirs;
            if (from == null || theirs.Kind != from.Kind || !Same(from, theirs)) clashes.Add($"{key}: another kind of object on each side; mine stays");
            return mine;
        }
        from ??= new LevelObject { Kind = mine.Kind };
        var obj = LevelEdit.CloneObject(mine);
        obj.Name = Pick(from.Name, mine.Name, theirs.Name, $"{key} name", clashes)!;
        foreach (var field in Fields)
            if (Pick(field.Text(from), field.Text(mine), field.Text(theirs), $"{key} {field.Name}", clashes) != field.Text(mine))
                field.Copy(obj, theirs);
        obj.Props.Clear();
        var props = ThreeWay.Order(Names(from), Names(mine), Names(theirs));
        foreach (var name in props)
        {
            string? Of(LevelObject o) => o.Props.FindIndex(p => p.Name == name) is var i and >= 0 ? ValueText(o.Props[i]) : null;
            string? its = Of(theirs), my = Of(mine);
            if (Pick(Of(from), my, its, $"{key} props {name}", clashes) is { } value)
                obj.Props.Add((value == my ? mine : theirs).Props.Find(p => p.Name == name));
        }
        return obj;

        static List<string> Names(LevelObject o) => [.. o.Props.Select(p => p.Name)];
    }

    // A value three ways; null: not there.
    private static string? Pick(string? from, string? mine, string? theirs, string what, List<string> clashes)
    {
        if (mine == from) return theirs;
        if (theirs != from && theirs != mine) clashes.Add($"{what}: {Said(mine)} is mine, {Said(theirs)} theirs");
        return mine;

        static string Said(string? value) => value == null ? "taken away" : value.Length == 0 ? "none" : $"`{value}`";
    }

    // Every object in a group that is there, and no group inside itself (each side moved one of two
    // groups into the other: mine's places then).
    private static void Place(Dictionary<string, LevelObject> merged, Dictionary<string, string> parents, Side mine)
    {
        foreach (var key in parents.Keys.ToArray())
            if (parents[key].Length > 0 && !(merged.TryGetValue(parents[key], out var group) && group.IsGroup)) parents[key] = "";
        foreach (var key in parents.Keys.ToArray())
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var at = key;
            while (at.Length > 0 && seen.Add(at)) at = parents[at];
            if (at.Length == 0) continue;
            foreach (var inside in seen)
                parents[inside] = mine.Parents.TryGetValue(inside, out var its) && (its.Length == 0 || parents.ContainsKey(its)) ? its : "";
        }
    }

    // ---- the environment ----

    private static List<KdlNode>? MergeEnvironment(List<KdlNode>? from, List<KdlNode>? mine, List<KdlNode>? theirs, List<string> clashes)
    {
        List<string> Names(List<KdlNode>? list) => [.. (list ?? []).Select(n => n.Name)];
        var merged = new List<KdlNode>();
        foreach (var name in ThreeWay.Order(Names(from), Names(mine), Names(theirs)))
        {
            KdlNode? Of(List<KdlNode>? list) => list?.Find(n => n.Name == name);
            string? Said(List<KdlNode>? list) => Of(list) is { } node ? KdlWriter.WriteNode(node).Trim() : null;
            string? my = Said(mine), its = Said(theirs);
            if (Pick(Said(from), my, its, $"environment {name}", clashes) is { } value) merged.Add((value == my ? Of(mine) : Of(theirs))!);
        }
        return merged.Count == 0 && (mine == null || theirs == null) ? null : merged;
    }
}
