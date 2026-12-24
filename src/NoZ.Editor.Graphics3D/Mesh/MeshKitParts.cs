//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A kit's parts as the mesh editor treats them in object mode (MeshEditor.KitParts.cs), with no
//  UI or GPU so it is tested:
//
//    parts       the body (`body`), each item (`item:<file name>`), each of the kit's props
//                (`prop:<name>`, the top ones: a prop nested in a prop goes with its holder) and
//                each effect (`effect:<name>`). Body, items and props are picked and selected;
//                every part, effects too, can be hidden. A static mesh's parts are its drawn face
//                groups (`part:<name>`, OfPlain: PickPlain, PlainTriangles, GroupFaces, Excluded
//                for editing one), its props and effects (MeshEditor.PartEdit.cs).
//    hidden      MeshKitHidden: one set per kit (by the kit document's name), shared by the kit's
//                editor and every editor nested in it (an item, the body, a prop), so hiding the
//                pauldron while painting the wrist band hides it in the kit too. Editor view state
//                only: never written into the .mesh, its .meta or the export; kept across editor
//                restarts in the project's per-user file (UserSettings: `.noz/project.cfg`, group
//                `mesh_kit_hidden`, a line per kit with a hidden part: `giant_guard = item:giant_scarf
//                body`), written whenever it changes. A mesh that only holds props keeps its
//                props' eyes here too (`arms = prop:shotgun prop:rifle/suppressor`). The mesh's
//                preview leaves out the props hidden here (MeshDocument): it is drawn again when
//                they change (PropsChanged).
//    selection   MeshKitSelection: Blender's object mode. A click sets it (one part, active), Shift
//                adds a part (active) or, on the active one, takes it out; a click on nothing
//                clears it (Shift: keeps it); select all takes every part shown; hidden parts
//                leave it.
//    faces       Omits: the composed surface's face ranges a hidden body or item leaves out (plus
//                what a nested editor draws itself). Pick: the nearest face a ray meets, as its
//                part, hidden parts skipped. Triangles: a part's triangles where they are drawn.
//    Tab         Tab: with a part selected, Tab opens the active one nested (in the kit's
//                context); nothing selected, Tab leaves as everywhere (a nested editor closes,
//                the root goes back to the workspace).
//    edit        Edit / FromBodyEdit (MeshEditor.KitBody.cs): a mode that edits a surface asked
//                of the kit (1 / 2 / 3, 4, 5) edits the active part when it is an item or a prop
//                (Blender's "edit the active object"), else the body, seamlessly in the kit;
//                from editing the body, View goes back to the kit, Animate and Ragdoll go back
//                to the kit in that mode (its clip layers, its ragdoll overrides), the surface
//                modes stay on the body.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshKitPart
{
    public const string Body = "body";
    private const string ItemPrefix = "item:";
    private const string PropPrefix = "prop:";
    private const string EffectPrefix = "effect:";
    private const string PartPrefix = "part:";

    public static string Item(string name) => ItemPrefix + name;
    public static string Prop(string name) => PropPrefix + name;
    public static string Effect(string name) => EffectPrefix + name;
    public static string Part(string label) => PartPrefix + label;

    // An item's name in the kit: its file's name without `.mesh`.
    public static string ItemName(string path) => System.IO.Path.GetFileNameWithoutExtension(path);

    public static bool IsItem(string part, out string name) => Strip(part, ItemPrefix, out name);
    public static bool IsProp(string part, out string name) => Strip(part, PropPrefix, out name);
    public static bool IsEffect(string part, out string name) => Strip(part, EffectPrefix, out name);
    public static bool IsPart(string part, out string label) => Strip(part, PartPrefix, out label);

    private static bool Strip(string part, string prefix, out string name)
    {
        name = part.StartsWith(prefix, StringComparison.Ordinal) ? part[prefix.Length..] : "";
        return name.Length > 0;
    }

    // A part as written by a person or a script: `body`, `item:<n>`, `part:<n>`, `prop:<n>`,
    // `effect:<n>`, or a bare name looked up among the mesh's (items, parts, props, effects).
    public static string? Parse(string text, IEnumerable<string> parts)
    {
        var known = parts.ToList();
        var exact = known.Find(p => p.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        foreach (var prefix in new[] { ItemPrefix, PartPrefix, PropPrefix, EffectPrefix })
        {
            var match = known.Find(p => p.Equals(prefix + text, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return null;
    }

    // The parts of a resolved kit: the body, its items, its props (top ones) and the effects given.
    public static List<string> Of(MeshFile source, IEnumerable<string>? effects = null)
    {
        var parts = new List<string> { Body };
        if (source.Kit is { } kit)
            foreach (var file in kit.ItemFiles) parts.Add(Item(ItemName(file)));
        foreach (var binding in source.PropBindings)
            if (binding.Parent < 0) parts.Add(Prop(binding.Name));
        if (effects != null)
            foreach (var effect in effects) parts.Add(Effect(effect));
        return parts;
    }

    // Body, items and props are picked and selected; effects only hide.
    public static bool Selectable(string part) => !part.StartsWith(EffectPrefix, StringComparison.Ordinal);

    // ---- a static mesh's parts (its face groups) ----

    // A face group's name as the outliner lists it: its part name, else the mesh's (one group),
    // else `#<index>`. Groups of one name are one part.
    public static string GroupLabel(MeshFile mesh, int index, string meshName) =>
        mesh.Groups[index].Part ?? (mesh.Groups.Count == 1 ? meshName : $"#{index}");

    // A static mesh's parts: its drawn face groups by name (`part:<name>`; the collision and shot
    // parts aren't drawn, so not picked), its props (top ones) and the effects given.
    public static List<string> OfPlain(MeshFile source, string meshName, IEnumerable<string>? effects = null)
    {
        var parts = new List<string>();
        for (var g = 0; g < source.Groups.Count; g++)
        {
            if (!source.Groups[g].Drawn) continue;
            var part = Part(GroupLabel(source, g, meshName));
            if (!parts.Contains(part)) parts.Add(part);
        }
        foreach (var binding in source.PropBindings)
            if (binding.Parent < 0) parts.Add(Prop(binding.Name));
        if (effects != null)
            foreach (var effect in effects) parts.Add(Effect(effect));
        return parts;
    }

    // The faces (in the source's order, groups one after another) of the groups `take` names by
    // their part (`part:<name>`), as runs (first, count pairs).
    public static void GroupFaces(MeshFile source, string meshName, Func<int, string, bool> take, List<int> into)
    {
        into.Clear();
        var f = 0;
        for (var g = 0; g < source.Groups.Count; g++)
        {
            var count = source.Groups[g].Faces.Count;
            if (count > 0 && take(g, Part(GroupLabel(source, g, meshName))))
            {
                if (into.Count >= 2 && into[^2] + into[^1] == f) into[^1] += count;
                else
                {
                    into.Add(f);
                    into.Add(count);
                }
            }
            f += count;
        }
    }

    // Each face of a static mesh, hidden from editing (MeshSelection.SetExcluded): the parts never
    // drawn while the collision view is off, the parts hidden (their eyes), and, editing one part
    // (`editing`: `part:<name>`, null: the whole mesh), every other part.
    public static bool[] Excluded(MeshFile source, string meshName, bool showCollision, Func<string, bool> hidden, string? editing)
    {
        var mask = new bool[source.FaceCount];
        var f = 0;
        for (var g = 0; g < source.Groups.Count; g++)
        {
            var group = source.Groups[g];
            var part = Part(GroupLabel(source, g, meshName));
            var excluded = (!group.Drawn && !showCollision) || hidden(part) || (editing != null && part != editing);
            for (var i = 0; i < group.Faces.Count; i++, f++)
                if (f < mask.Length) mask[f] = excluded;
        }
        return mask;
    }

    // The nearest drawn face of a static mesh a ray meets, as its part; hidden parts skipped.
    public static string? PickPlain(MeshFile source, string meshName, ReadOnlySpan<Vector3> positions, Vector3 origin, Vector3 direction,
        Func<string, bool> hidden, out float distance)
    {
        distance = float.MaxValue;
        string? best = null;
        for (var g = 0; g < source.Groups.Count; g++)
        {
            var group = source.Groups[g];
            if (!group.Drawn) continue;
            var part = Part(GroupLabel(source, g, meshName));
            if (hidden(part)) continue;
            foreach (var face in group.Faces)
            {
                var v = face.Vertices;
                for (var k = 1; k + 1 < v.Length; k++)
                {
                    if ((uint)v[0] >= (uint)positions.Length || (uint)v[k] >= (uint)positions.Length || (uint)v[k + 1] >= (uint)positions.Length) continue;
                    if (RayTriangle(origin, direction, positions[v[0]], positions[v[k]], positions[v[k + 1]]) is { } d && d < distance)
                    {
                        distance = d;
                        best = part;
                    }
                }
            }
        }
        return best;
    }

    // A static mesh's part's triangles (three corners each); false: no such drawn part.
    public static bool PlainTriangles(MeshFile source, string meshName, string part, ReadOnlySpan<Vector3> positions, List<Vector3> into)
    {
        var found = false;
        for (var g = 0; g < source.Groups.Count; g++)
        {
            var group = source.Groups[g];
            if (!group.Drawn || Part(GroupLabel(source, g, meshName)) != part) continue;
            found = true;
            foreach (var face in group.Faces)
            {
                var v = face.Vertices;
                for (var k = 1; k + 1 < v.Length; k++)
                {
                    if ((uint)v[0] >= (uint)positions.Length || (uint)v[k] >= (uint)positions.Length || (uint)v[k + 1] >= (uint)positions.Length) continue;
                    into.Add(positions[v[0]]);
                    into.Add(positions[v[k]]);
                    into.Add(positions[v[k + 1]]);
                }
            }
        }
        return found;
    }

    // ---- the composed surface ----

    // Face ranges (start, count pairs) the kit's surface leaves out: the hidden body and items,
    // plus the item at `omitItem` (-1 none) and the body when `omitBody`; and the body's faces
    // under the items (the editor's composition, MeshKit.CoveredFaces) while the items over them
    // are shown (the item at omitItem is: its editor draws it).
    public static void Omits(MeshKit kit, Func<string, bool> hidden, int omitItem, bool omitBody, List<int> into)
    {
        into.Clear();
        if (omitBody || hidden(Body))
        {
            into.Add(0);
            into.Add(kit.ParentFaceCount);
        }
        else if (kit.KeepsCovered)
        {
            var shown = ShownItems(kit, hidden);
            for (var c = 0; c < kit.CoveredFaces.Length; c++)
            {
                if (!kit.CoverHides(kit.CoveredParentFaces[c], shown)) continue;
                var face = kit.CoveredFaces[c];
                if (into.Count >= 2 && into[^2] + into[^1] == face) into[^1]++;
                else
                {
                    into.Add(face);
                    into.Add(1);
                }
            }
        }
        for (var i = 0; i < kit.ItemFiles.Length; i++)
            if (i == omitItem || hidden(Item(ItemName(kit.ItemFiles[i]))))
            {
                into.Add(kit.ItemFirstFace[i]);
                into.Add(kit.ItemFaceCounts[i]);
            }
    }

    // The kit's items shown (bit i: item i) by the hide set.
    public static ulong ShownItems(MeshKit kit, Func<string, bool> hidden) =>
        kit.ShownItems(i => hidden(Item(ItemName(kit.ItemFiles[i]))));

    // The body's faces under the items drawn now (their items hidden): how many.
    public static int Revealed(MeshKit kit, Func<string, bool> hidden)
    {
        if (!kit.KeepsCovered || hidden(Body)) return 0;
        var shown = ShownItems(kit, hidden);
        var count = 0;
        foreach (var f in kit.CoveredParentFaces)
            if (!kit.CoverHides(f, shown)) count++;
        return count;
    }

    // The part a composed face belongs to: the body, else the item whose faces hold it.
    public static string? FacePart(MeshKit kit, int face)
    {
        if (face < kit.ParentFaceCount) return Body;
        for (var i = 0; i < kit.ItemFiles.Length; i++)
            if (face >= kit.ItemFirstFace[i] && face < kit.ItemFirstFace[i] + kit.ItemFaceCounts[i])
                return Item(ItemName(kit.ItemFiles[i]));
        return null;
    }

    // The nearest face of the composed surface a ray meets (positions: where it is drawn, rest or
    // posed), as its part; hidden parts are skipped. Null: nothing.
    public static string? Pick(MeshFile source, MeshKit kit, ReadOnlySpan<Vector3> positions, Vector3 origin, Vector3 direction,
        Func<string, bool> hidden, out float distance)
    {
        distance = float.MaxValue;
        string? best = null;
        var shown = kit.KeepsCovered ? ShownItems(kit, hidden) : 0UL;
        var f = 0;
        string? part = null;
        var partEnd = -1;
        foreach (var face in source.Faces)
        {
            if (f >= partEnd)
            {
                part = FacePart(kit, f);
                partEnd = PartEnd(kit, f);
            }
            var at = f++;
            if (part == null || hidden(part)) continue;
            // A body face under a shown item isn't drawn: not picked either.
            if (kit.KeepsCovered && at < kit.ParentFaceCount && kit.CoveredParentFace(at) is var covered and >= 0 && kit.CoverHides(covered, shown)) continue;
            var v = face.Vertices;
            for (var k = 1; k + 1 < v.Length; k++)
            {
                if ((uint)v[0] >= (uint)positions.Length || (uint)v[k] >= (uint)positions.Length || (uint)v[k + 1] >= (uint)positions.Length) continue;
                if (RayTriangle(origin, direction, positions[v[0]], positions[v[k]], positions[v[k + 1]]) is { } d && d < distance)
                {
                    distance = d;
                    best = part;
                }
            }
        }
        return best;
    }

    // Where the part holding face f ends (its faces are one run).
    private static int PartEnd(MeshKit kit, int face)
    {
        if (face < kit.ParentFaceCount) return kit.ParentFaceCount;
        for (var i = 0; i < kit.ItemFiles.Length; i++)
            if (face >= kit.ItemFirstFace[i] && face < kit.ItemFirstFace[i] + kit.ItemFaceCounts[i])
                return kit.ItemFirstFace[i] + kit.ItemFaceCounts[i];
        return face + 1;
    }

    // The part's triangles (three corners each) where they are drawn; false: not a surface part.
    public static bool Triangles(MeshFile source, MeshKit kit, string part, ReadOnlySpan<Vector3> positions, List<Vector3> into)
    {
        int first, count;
        if (part == Body)
        {
            first = 0;
            count = kit.ParentFaceCount;
        }
        else if (IsItem(part, out var name))
        {
            var i = Array.FindIndex(kit.ItemFiles, file => ItemName(file).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return false;
            first = kit.ItemFirstFace[i];
            count = kit.ItemFaceCounts[i];
        }
        else return false;
        var f = 0;
        foreach (var face in source.Faces)
        {
            if (f >= first + count) break;
            if (f++ < first) continue;
            var v = face.Vertices;
            for (var k = 1; k + 1 < v.Length; k++)
            {
                if ((uint)v[0] >= (uint)positions.Length || (uint)v[k] >= (uint)positions.Length || (uint)v[k + 1] >= (uint)positions.Length) continue;
                into.Add(positions[v[0]]);
                into.Add(positions[v[k]]);
                into.Add(positions[v[k + 1]]);
            }
        }
        return true;
    }

    // Moller-Trumbore, both faces: the distance along the ray, or null.
    public static float? RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(direction, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f) return null;
        var inv = 1f / det;
        var s = origin - a;
        var u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f) return null;
        var q = Vector3.Cross(s, e1);
        var v = Vector3.Dot(direction, q) * inv;
        if (v < 0f || u + v > 1f) return null;
        var t = Vector3.Dot(e2, q) * inv;
        return t > 0f ? t : null;
    }

    // ---- Tab ----

    public enum TabAction { OpenPart, EditPart, BackToView, Leave }

    // In a kit with a part selected Tab opens the active part; in a static mesh's View it edits
    // the active part (`part:<name>`) in place and opens a prop; editing a part, Tab goes back
    // to View; otherwise it leaves as everywhere.
    public static TabAction Tab(bool hasParts, string? active, bool editingPart = false)
    {
        if (editingPart) return TabAction.BackToView;
        if (!hasParts || active == null) return TabAction.Leave;
        return IsPart(active, out _) ? TabAction.EditPart : TabAction.OpenPart;
    }

    // ---- editing a part's surface ----

    // The modes that edit a surface (a kit has none of its own).
    public static bool EditsSurface(MeshEditorMode mode) =>
        mode is MeshEditorMode.Select or MeshEditorMode.UVPaint or MeshEditorMode.WeightPaint;

    // The part a surface mode asked of a kit edits: the active item or prop, else the body.
    public static string EditTarget(string? active) =>
        active != null && (IsItem(active, out _) || IsProp(active, out _)) ? active : Body;

    public enum BodyEditAction { Stay, BackToKit }

    // A mode asked while the kit's body is edited in it: the surface modes stay on the body,
    // View and the kit's own modes (Animate, Ragdoll) go back to the kit (in that mode).
    public static BodyEditAction FromBodyEdit(MeshEditorMode mode) => EditsSurface(mode) ? BodyEditAction.Stay : BodyEditAction.BackToKit;
}

// The parts of one kit, or the props of a mesh that holds some, hidden in the editor (see the
// top of the file).
public sealed class MeshKitHidden
{
    public const string SettingsGroup = "mesh_kit_hidden";

    private static readonly Dictionary<string, MeshKitHidden> _kits = new(StringComparer.OrdinalIgnoreCase);
    private static bool _registered;

    // Set by the editor: a change is written at once (UserSettings.Save); null in tests.
    public static Action? Changed { get; set; }
    // Set by the editor: the props hidden of this mesh (its document's name) changed.
    public static Action<string>? PropsChanged { get; set; }

    private readonly SortedSet<string> _parts = new(StringComparer.Ordinal);
    private string _propsSeen = "";

    public string Kit { get; }
    public int Revision { get; private set; }
    public IReadOnlyCollection<string> Parts => _parts;
    public int Count => _parts.Count;

    private MeshKitHidden(string kit) => Kit = kit;

    public static MeshKitHidden For(string kit)
    {
        if (!_kits.TryGetValue(kit, out var hidden)) _kits[kit] = hidden = new MeshKitHidden(kit);
        return hidden;
    }

    public bool IsHidden(string part) => _parts.Contains(part);

    public bool Set(string part, bool hidden)
    {
        if (!(hidden ? _parts.Add(part) : _parts.Remove(part))) return false;
        Bump();
        return true;
    }

    public bool Toggle(string part) => Set(part, !IsHidden(part));

    public bool Hide(IEnumerable<string> parts)
    {
        var changed = false;
        foreach (var part in parts) changed |= _parts.Add(part);
        if (changed) Bump();
        return changed;
    }

    public bool ShowAll()
    {
        if (_parts.Count == 0) return false;
        _parts.Clear();
        Bump();
        return true;
    }

    // The props' or effects' hidden names as the kit's own eyes have them: the entries of that
    // kind become exactly those.
    public bool SetProps(IEnumerable<string> names) => SetKind(MeshKitPart.Prop, names, p => MeshKitPart.IsProp(p, out _));
    public bool SetEffects(IEnumerable<string> names) => SetKind(MeshKitPart.Effect, names, p => MeshKitPart.IsEffect(p, out _));

    public IEnumerable<string> Props() => Names(p => (MeshKitPart.IsProp(p, out var n), n));
    public IEnumerable<string> Effects() => Names(p => (MeshKitPart.IsEffect(p, out var n), n));

    private bool SetKind(Func<string, string> part, IEnumerable<string> names, Func<string, bool> isKind)
    {
        var want = new HashSet<string>(names.Select(part), StringComparer.Ordinal);
        var have = _parts.Where(isKind).ToList();
        if (have.Count == want.Count && have.All(want.Contains)) return false;
        foreach (var p in have) _parts.Remove(p);
        foreach (var p in want) _parts.Add(p);
        Bump();
        return true;
    }

    private IEnumerable<string> Names(Func<string, (bool Is, string Name)> kind)
    {
        foreach (var part in _parts)
            if (kind(part) is (true, var name)) yield return name;
    }

    private void Bump()
    {
        Revision++;
        NoteProps();
        Changed?.Invoke();
    }

    private void NoteProps()
    {
        var props = string.Join(' ', Props());
        if (props == _propsSeen) return;
        _propsSeen = props;
        PropsChanged?.Invoke(Kit);
    }

    public override string ToString() => _parts.Count == 0 ? "none" : string.Join(" ", _parts);

    // ---- kept per user (`.noz/project.cfg`) ----

    public static void RegisterSettings()
    {
        if (_registered) return;
        _registered = true;
        UserSettings.Register(LoadSettings, SaveSettings);
        Changed = SaveNow;
        PropsChanged = MeshDocument.InvalidatePreviewOf;
    }

    // A change is written at once (a crash keeps it), as the live capture's settings are.
    private static void SaveNow()
    {
        if (string.IsNullOrEmpty(Project.Path)) return;
        try { UserSettings.Save(); }
        catch (Exception e) { Log.Warning("kit parts: hidden parts not saved: " + e.Message); }
    }

    public static void LoadSettings(PropertySet props)
    {
        foreach (var kit in _kits.Values) kit._parts.Clear();
        foreach (var name in props.GetKeys(SettingsGroup).ToList())
        {
            var kit = For(name);
            foreach (var part in props.GetString(SettingsGroup, name, "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                kit._parts.Add(part);
            kit.Revision++;
        }
        foreach (var kit in _kits.Values) kit.NoteProps();
    }

    public static void SaveSettings(PropertySet props)
    {
        props.ClearGroup(SettingsGroup);
        foreach (var kit in _kits.Values)
            if (kit._parts.Count > 0) props.SetString(SettingsGroup, kit.Kit, string.Join(" ", kit._parts));
    }

    public static void ResetForTests()
    {
        _kits.Clear();
        Changed = null;
        PropsChanged = null;
    }
}

// Blender's object-mode selection of a kit's parts (see the top of the file).
public sealed class MeshKitSelection
{
    private readonly List<string> _parts = [];

    public IReadOnlyList<string> Parts => _parts;
    public string? Active { get; private set; }
    public int Count => _parts.Count;
    public int Revision { get; private set; }

    public bool Contains(string part) => _parts.Contains(part);

    // A click on a part (null: on nothing); extend: Shift held.
    public void Click(string? part, bool extend)
    {
        if (part == null)
        {
            if (!extend) Clear();
            return;
        }
        if (!extend)
        {
            if (_parts.Count == 1 && _parts[0] == part && Active == part) return;
            _parts.Clear();
            _parts.Add(part);
            Active = part;
            Revision++;
            return;
        }
        if (_parts.Contains(part))
        {
            // Shift on the active part takes it out; on another, makes it the active one.
            if (Active == part)
            {
                _parts.Remove(part);
                Active = _parts.Count > 0 ? _parts[^1] : null;
            }
            else Active = part;
        }
        else
        {
            _parts.Add(part);
            Active = part;
        }
        Revision++;
    }

    // Back from editing a part (Tab, the breadcrumb, an outliner Open): it is selected and the
    // active one, the rest of the selection kept.
    public void Returned(string part)
    {
        if (Active == part) return;
        Click(part, extend: _parts.Contains(part));
    }

    public void Clear()
    {
        if (_parts.Count == 0 && Active == null) return;
        _parts.Clear();
        Active = null;
        Revision++;
    }

    public void SelectAll(IEnumerable<string> parts)
    {
        foreach (var part in parts)
            if (!_parts.Contains(part)) _parts.Add(part);
        if (Active == null && _parts.Count > 0) Active = _parts[0];
        Revision++;
    }

    // Parts no longer there or hidden leave the selection.
    public bool Keep(Func<string, bool> keep)
    {
        var removed = _parts.RemoveAll(p => !keep(p));
        if (removed == 0) return false;
        if (Active != null && !_parts.Contains(Active)) Active = _parts.Count > 0 ? _parts[^1] : null;
        Revision++;
        return true;
    }

    public void Restore(IEnumerable<string> parts, string? active)
    {
        _parts.Clear();
        _parts.AddRange(parts);
        Active = active != null && _parts.Contains(active) ? active : _parts.Count > 0 ? _parts[^1] : null;
        Revision++;
    }

    public override string ToString() => _parts.Count == 0 ? "none" : string.Join(" ", _parts.Select(p => p == Active ? p + "*" : p));
}
