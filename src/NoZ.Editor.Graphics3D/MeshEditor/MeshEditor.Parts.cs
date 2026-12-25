//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A static mesh's parts and what each is for (docs/MeshFormat.md, "Parts: collision,
//  shots, emission"; MeshFile.Parts.cs): the outliner's PARTS section, the inspector's PART
//  fields and the collision view.
//
//    PARTS       a row a face group (its part name, else the mesh's): its name and its eye (as
//                the EFFECTS rows'), no role words (the row's tooltip and the inspector have
//                them); a click selects the part (MeshEditor.PartEdit.cs; Shift adds), a double
//                click edits it, the eye hides it (not drawn, not picked). The active part is the
//                inspector's. The header's eye is the collision view: off (the default), the parts never drawn (collision, shot) are hidden
//                as H hides faces (MeshSelection.SetExcluded: not picked, not selected, Alt+H
//                leaves them); on, they show as translucent faces in their kind's colour (the
//                level editor's clip colours; shot parts red) with their outline, and edit as
//                any face. The drawn surface never has them (the export leaves them out).
//    PART        Role (render, collision, both, shot: a click steps to the next), Kind (solid,
//                clip, playerclip, monsterclip, slideclip; collision and both), No shot, No shadow and
//                Emission (drawn parts). Each change is one undo step.
//
//  The view state (the eye, the chosen part) is the editor's, never written to the file.
//
//  Script verb (agents, tests):
//    meshpart list | collision on|off | select <part>|none |
//        set <part> role render|collision|both|shot | kind solid|clip|playerclip|monsterclip|slideclip |
//        noshot on|off | noshadow on|off | emission <x> |
//        expect role <part> <role> | expect kind <part> <kind> | expect collision on|off |
//        expect hidden <n> (faces the view hides) | expect overlay <n> (collision triangles drawn)
//    A part is named as the outliner lists it (its name, or #<index>).
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId OutlinerCollisionEye { get; }
        public static partial WidgetId PartRole { get; }
        public static partial WidgetId PartKind { get; }
        public static partial WidgetId PartNoShot { get; }
        public static partial WidgetId PartNoShadow { get; }
        public static partial WidgetId PartEmission { get; }
    }

    private const string PartsSection = "parts";
    public static readonly Color ShotPartColor = Color.FromRgb(0xFF4D4D);
    private const float CollisionFaceAlpha = 0.28f;
    private const float CollisionLinePixels = 1.5f;
    private const float CollisionBehindFade = 0.55f;

    private static readonly MeshRole[] Roles = [MeshRole.Render, MeshRole.Collision, MeshRole.Both, MeshRole.Shot];
    private static readonly LevelCollisionKind[] Kinds = [LevelCollisionKind.Solid, LevelCollisionKind.Clip, LevelCollisionKind.PlayerClip, LevelCollisionKind.MonsterClip, LevelCollisionKind.SlideClip];

    private bool _showCollision;
    private int _chosenPart = -1;
    private FaceMesh3D? _collisionFaces;
    private LineMesh3D? _collisionLines;
    private LineInstance3D[] _collisionScratch = [];
    private MeshFile? _collisionSource;
    private int _collisionTriangles;

    // The parts section: a static mesh's (a rigged one's groups are its skin).
    private bool HasPartsSection => !IsRigged && _document.SourceError == null;

    private static string PartLabel(MeshFile mesh, int index, string meshName) =>
        mesh.Groups[index].Part ?? (mesh.Groups.Count == 1 ? meshName : $"#{index}");

    private static string RoleTag(MeshFaceGroup group)
    {
        var tag = MeshFile.RoleName(group.Role);
        if (group.Collides && group.Kind != LevelCollisionKind.Solid) tag += " " + MeshFile.KindName(group.Kind);
        if (group.Drawn && group.NoShot) tag += ", noshot";
        if (group.Drawn && group.Emission > 0f) tag += string.Create(CultureInfo.InvariantCulture, $", glow {group.Emission:0.##}");
        return tag;
    }

    private static Color PartColor(MeshFaceGroup group) =>
        group.Role == MeshRole.Shot ? ShotPartColor : LevelEditor.ClipColor(group.Kind);

    // ---- the collision view ----

    // What the edit view leaves out each frame: MeshEditor.PartEdit.cs (ApplyCollisionView).

    private void SetCollisionView(bool on)
    {
        if (_showCollision == on) return;
        _showCollision = on;
        _excludedKey = default;
    }

    // The parts never drawn, translucent in their kind's colour with their outline (collision view on).
    private void DrawCollision()
    {
        _collisionTriangles = 0;
        if (!_showCollision || IsRigged || !_document.Source.HasCollisionParts) return;
        var source = _document.Source;
        if (!ReferenceEquals(source, _collisionSource))
        {
            _collisionSource = source;
            BuildCollisionOverlay(source);
        }
        if (_collisionFaces == null) return;
        _collisionTriangles = _collisionFaces.IndexCount / 3;
        View.DrawFaces(_collisionFaces, seeThrough: true, order: 4, behindFade: CollisionBehindFade);
        View.DrawLines(_collisionLines, CollisionLinePixels * View3D.PixelSize, seeThrough: true, order: 5, behindFade: CollisionBehindFade);
    }

    private void BuildCollisionOverlay(MeshFile source)
    {
        var vertices = new List<FaceVertex3D>();
        var indices = new List<uint>();
        var lines = new List<LineInstance3D>();
        var positions = source.Vertices;
        var f = 0;
        for (var g = 0; g < source.Groups.Count; g++)
        {
            var group = source.Groups[g];
            var color = PartColor(group);
            var chosen = g == _chosenPart;
            var fill = color with { A = chosen ? CollisionFaceAlpha * 1.6f : CollisionFaceAlpha };
            foreach (var face in group.Faces)
            {
                var id = f++;
                if (group.Drawn || !MeshFile.IsFaceUsable(face, positions.Count)) continue;
                var v = face.Vertices;
                var first = (uint)vertices.Count;
                foreach (var index in v) vertices.Add(new FaceVertex3D(positions[index], id, fill));
                for (var k = 1; k + 1 < v.Length; k++)
                {
                    indices.Add(first);
                    indices.Add(first + (uint)k);
                    indices.Add(first + (uint)k + 1);
                }
                for (var k = 0; k < v.Length; k++)
                    lines.Add(new LineInstance3D(positions[v[k]], positions[v[(k + 1) % v.Length]], chosen ? Color.White : color));
            }
        }
        if (_collisionFaces != null && (vertices.Count > _collisionFaces.VertexCapacity || indices.Count > _collisionFaces.IndexCapacity))
        {
            MeshPreviewRenderer.Retire(_collisionFaces);
            _collisionFaces = null;
        }
        if (indices.Count > 0)
        {
            var vs = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(vertices);
            var ix = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(indices);
            if (_collisionFaces == null) _collisionFaces = FaceMesh3D.Create("mesh_collision_faces", vs, ix, vertices.Count * 2, indices.Count * 2, dynamic: true);
            else _collisionFaces.Update(vs, ix);
        }
        else if (_collisionFaces != null)
        {
            MeshPreviewRenderer.Retire(_collisionFaces);
            _collisionFaces = null;
        }

        if (_collisionLines != null && (lines.Count > _collisionScratch.Length || !_collisionLines.CanUpdate))
        {
            MeshPreviewRenderer.Retire(_collisionLines);
            _collisionLines = null;
        }
        if (_collisionLines == null && lines.Count == 0) return;
        if (_collisionLines == null) _collisionScratch = new LineInstance3D[Math.Max(64, lines.Count * 2)];
        for (var i = 0; i < _collisionScratch.Length; i++)
            _collisionScratch[i] = i < lines.Count ? lines[i] : new LineInstance3D(Vector3.Zero, Vector3.Zero, Color.Transparent, LineInstance3D.HiddenWidth);
        if (_collisionLines == null) _collisionLines = LineMesh3D.Create("mesh_collision_lines", _collisionScratch);
        else _collisionLines.Update(0, _collisionScratch);
    }

    private void DisposeCollision()
    {
        if (_collisionFaces != null) MeshPreviewRenderer.Retire(_collisionFaces);
        if (_collisionLines != null) MeshPreviewRenderer.Retire(_collisionLines);
        _collisionFaces = null;
        _collisionLines = null;
    }

    // ---- the outliner ----

    private void PartsOutlinerUI()
    {
        if (!HasPartsSection) return;
        var source = _document.Source;
        if (Section(PartsSection, () =>
        {
            if (EditorOutliner.Eye(WidgetIds.OutlinerCollisionEye, _showCollision)) SetCollisionView(!_showCollision);
        }))
        {
            for (var g = 0; g < source.Groups.Count; g++)
            {
                var group = source.Groups[g];
                if (!NextRow(out var ids)) continue;
                var label = PartLabel(source, g, Document.Name);
                _rowIds[$"{PartsSection}/{label}"] = ids;
                var part = MeshKitPart.Part(label);
                _rowIds["kit:" + part] = ids;
                var hide = MeshKitHidden.For(Document.Name);
                var eyeHidden = hide.IsHidden(part);
                var off = !group.Drawn && !_showCollision;
                var chosen = HasPlainParts ? _kitSelection.Contains(part) : g == _chosenPart;
                var row = EditorOutliner.BeginTreeRow(ids, 1, null, label, chosen, off || eyeHidden, eye: !eyeHidden, foldColumn: false);
                EditorOutliner.EndTreeRow(ref row);
                EditorInspector.Tooltip(ids.Eye, eyeHidden ? $"Show {label}" : $"Hide {label} (H hides the selected parts, Alt+H shows them all)");
                EditorInspector.Tooltip(ids.Row, $"{label}: {RoleTag(group)}, {group.Faces.Count} faces" +
                    (off ? " (the collision view shows it)" : "") + (HasPlainParts ? " (click: select, double click or Tab: edit it)" : ""));
                if (row.EyeToggled) hide.Toggle(part);
                else if (!HasPlainParts)
                {
                    if (row.Pressed) ChoosePart(g == _chosenPart ? -1 : g);
                }
                else if (row.DoubleClicked) EditPlainPart(part, null);
                else if (row.Pressed)
                {
                    var extend = Input.IsShiftDown(InputScope.All);
                    _kitSelection.Click(part, extend);
                    // Editing a part: another row's click edits that one.
                    if (!IsViewing && _partEdit != null && !extend) _partEdit = part;
                }
            }
        }
        EndSection();
        EditorInspector.Tooltip(WidgetIds.OutlinerCollisionEye, _showCollision
            ? "Hide the collision and shot parts (the collision view)"
            : "Show the collision and shot parts (the collision view): translucent, in their kind's colour, editable");
    }

    private void ChoosePart(int index)
    {
        _chosenPart = index;
        _collisionSource = null;            // the chosen part's outline
    }

    // ---- the inspector ----

    private void PartInspectorUI()
    {
        if (!HasPartsSection) return;
        var source = _document.Source;
        if ((uint)_chosenPart >= (uint)source.Groups.Count) return;
        var group = source.Groups[_chosenPart];
        using (EditorInspector.BeginSection("PART  " + PartLabel(source, _chosenPart, Document.Name).ToUpperInvariant()))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var readOnly = IsVariant;
            if (readOnly)
                using (EditorInspector.BeginProperty("Read-only")) UI.Text("the parent's part", EditorStyle.Text.Secondary);
            using (UI.BeginEnabled(!readOnly))
            {
                using (EditorInspector.BeginProperty("Role"))
                    if (UI.Button(WidgetIds.PartRole, MeshFile.RoleName(group.Role), EditorStyle.Button.Secondary) && !readOnly)
                        SetPart(_chosenPart, p => p.Role = Roles[(Array.IndexOf(Roles, p.Role) + 1) % Roles.Length]);
                EditorInspector.Tooltip(WidgetIds.PartRole, "render: drawn; collision: what players and monsters bump into, never drawn; both: drawn and colliding; shot: only stops shots, standing in for the drawn parts");
                if (group.Collides)
                {
                    using (EditorInspector.BeginProperty("Kind"))
                        if (UI.Button(WidgetIds.PartKind, MeshFile.KindName(group.Kind), EditorStyle.Button.Secondary) && !readOnly)
                            SetPart(_chosenPart, p => p.Kind = Kinds[(Array.IndexOf(Kinds, p.Kind) + 1) % Kinds.Length]);
                    EditorInspector.Tooltip(WidgetIds.PartKind, "solid blocks everything, shots too; clip players and monsters; playerclip players; monsterclip monsters; slideclip players, who slide off its top");
                }
                if (group.Drawn)
                {
                    using (EditorInspector.BeginProperty("No shot"))
                    {
                        var noShot = UI.Toggle(WidgetIds.PartNoShot, group.NoShot, EditorStyle.Inspector.Toggle);
                        if (noShot != group.NoShot && !readOnly) SetPart(_chosenPart, p => p.NoShot = noShot);
                    }
                    using (EditorInspector.BeginProperty("No shadow"))
                    {
                        var noShadow = UI.Toggle(WidgetIds.PartNoShadow, group.NoShadow, EditorStyle.Inspector.Toggle);
                        if (noShadow != group.NoShadow && !readOnly) SetPart(_chosenPart, p => p.NoShadow = noShadow);
                    }
                    float emission;
                    using (EditorInspector.BeginProperty("Emission"))
                        emission = EditorInspector.FloatField(WidgetIds.PartEmission, group.Emission, _document, 0.1f, 0.01f, 0f, 64f, "0.##");
                    EditorInspector.Tooltip(WidgetIds.PartEmission, "How much the part glows (0: lit as any; 1: unlit; more: glows), its hue the palette's");
                    if (emission != group.Emission && !readOnly) SetPart(_chosenPart, p => p.Emission = emission, record: false);
                }
            }
        }
    }

    // One part's role or flags changed: one undo step (record false: the field recorded it).
    private bool SetPart(int index, Action<MeshFaceGroup> change, bool record = true)
    {
        var source = _document.Source;
        if ((uint)index >= (uint)source.Groups.Count || IsVariant) return false;
        var roles = source.Groups.Select(g => g.CloneShallow()).ToList();
        change(roles[index]);
        var a = roles[index];
        var b = source.Groups[index];
        if (a.Role == b.Role && a.Kind == b.Kind && a.NoShot == b.NoShot && a.NoShadow == b.NoShadow && a.Emission == b.Emission) return false;
        if (record) Undo.Record(_document);
        _document.SetParts(source.WithGroupRoles(roles));
        _collisionSource = null;
        return true;
    }

    // ---- script verb ----

    private static MeshEditor? _partEditor;
    private static bool _partVerbRegistered;

    private void RegisterPartVerb()
    {
        _partEditor = this;
        if (_partVerbRegistered) return;
        _partVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshpart", RunPartVerb);
    }

    private const string PartUsage = "meshpart: list | collision on|off | select <part>|none | set <part> role <role>|kind <kind>|noshot on|off|noshadow on|off|emission <x> | " +
        "expect role <part> <role> | expect kind <part> <kind> | expect collision on|off | expect hidden <n> | expect overlay <n>";

    private int FindPart(string name)
    {
        var source = _document.Source;
        for (var g = 0; g < source.Groups.Count; g++)
            if (string.Equals(PartLabel(source, g, Document.Name), name, StringComparison.OrdinalIgnoreCase)) return g;
        return name.StartsWith('#') && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < source.Groups.Count ? i : -1;
    }

    private string PartsText()
    {
        var source = _document.Source;
        var parts = new List<string>();
        for (var g = 0; g < source.Groups.Count; g++)
            parts.Add($"{PartLabel(source, g, Document.Name)} ({RoleTag(source.Groups[g])}, {source.Groups[g].Faces.Count} faces)");
        return $"{parts.Count} parts: {string.Join("; ", parts)}; collision view {(_showCollision ? "on" : "off")}, lights {source.Lights.Count}";
    }

    private static string? RunPartVerb(string[] args)
    {
        var editor = _partEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshpart: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return PartUsage;
        if (!editor.HasPartsSection) return "meshpart: a rigged mesh's groups are its skin (no part roles)";
        switch (args[1].ToLowerInvariant())
        {
            case "list" or "info":
                Log.Info("meshpart: " + editor.PartsText());
                return null;
            case "collision" when args.Length > 2:
                editor.SetCollisionView(args[2] is "on" or "1");
                return null;
            case "select" when args.Length > 2:
            {
                if (args[2] is "none" or "-")
                {
                    editor._kitSelection.Clear();
                    editor.ChoosePart(-1);
                    return null;
                }
                var index = editor.FindPart(args[2]);
                if (index < 0) return $"meshpart: no part `{args[2]}` ({editor.PartsText()})";
                // The part selected (MeshEditor.PartEdit.cs), which chooses it for the inspector.
                editor._kitSelection.Click(MeshKitPart.Part(PartLabel(editor._document.Source, index, editor.Document.Name)), extend: false);
                editor.ChoosePart(index);
                return null;
            }
            case "set" when args.Length > 4:
            {
                var index = editor.FindPart(args[2]);
                if (index < 0) return $"meshpart: no part `{args[2]}` ({editor.PartsText()})";
                var value = args[4].ToLowerInvariant();
                switch (args[3].ToLowerInvariant())
                {
                    case "role":
                        if (MeshFile.ParseRole(value) is not { } role) return $"meshpart: role `{value}` (render, collision, both or shot)";
                        editor.SetPart(index, p => p.Role = role);
                        return null;
                    case "kind":
                        if (MeshFile.ParseKind(value) is not { } kind) return $"meshpart: kind `{value}` (solid, clip, playerclip, monsterclip or slideclip)";
                        editor.SetPart(index, p => p.Kind = kind);
                        return null;
                    case "noshot":
                        editor.SetPart(index, p => p.NoShot = value is "on" or "1" or "true");
                        return null;
                    case "noshadow":
                        editor.SetPart(index, p => p.NoShadow = value is "on" or "1" or "true");
                        return null;
                    case "emission":
                        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var emission) || emission < 0f)
                            return $"meshpart: emission `{value}` (0 or more)";
                        editor.SetPart(index, p => p.Emission = emission);
                        return null;
                }
                return PartUsage;
            }
            case "expect" when args.Length > 2:
                return editor.ExpectPart(args);
        }
        return PartUsage;
    }

    private string? ExpectPart(string[] args)
    {
        var source = _document.Source;
        switch (args[2].ToLowerInvariant())
        {
            case "role" or "kind" when args.Length > 4:
            {
                var index = FindPart(args[3]);
                if (index < 0) return $"meshpart: expected part `{args[3]}`, there is none ({PartsText()})";
                var group = source.Groups[index];
                var actual = args[2] == "role" ? MeshFile.RoleName(group.Role) : MeshFile.KindName(group.Kind);
                return actual == args[4].ToLowerInvariant() ? null : $"meshpart: expected {args[2]} {args[4]} on `{args[3]}`, it is {actual}";
            }
            case "collision" when args.Length > 3:
            {
                var on = args[3] is "on" or "1";
                return on == _showCollision ? null : $"meshpart: expected the collision view {args[3]}, it is {(_showCollision ? "on" : "off")}";
            }
            case "hidden" when args.Length > 3:
            {
                var hidden = _document.BoundSelection().ExcludedFaces.Count(x => x);
                return hidden.ToString(CultureInfo.InvariantCulture) == args[3] ? null : $"meshpart: expected {args[3]} faces the view hides, it hides {hidden}";
            }
            case "overlay" when args.Length > 3:
                return _collisionTriangles.ToString(CultureInfo.InvariantCulture) == args[3] ? null : $"meshpart: expected {args[3]} collision triangles drawn, {_collisionTriangles} were";
        }
        return PartUsage;
    }
}
