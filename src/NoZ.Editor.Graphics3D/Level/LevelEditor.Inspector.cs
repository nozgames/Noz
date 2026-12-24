//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's inspector: the active object's values, or the level's settings (the
//  outliner's Environment row). Every edit is an undo step (EditorInspector's fields record one
//  when a change starts) and changes the level in place.
//
//    object      name (unique), asset and piece, collide; position, yaw (rotation x y z when
//                tilted), scale; a clip's kind and size, a marker's type and size, a light's
//                colour, radius, intensity and flicker. Properties: a mesh's and a marker's as
//                they are; an entity's .meta defaults dimmed with their overrides bright, each
//                override with a revert (back to the default) and each default with an
//                override button; a new one as key=value. A marker the project describes
//                (LevelMarkerKinds) shows what its kinds leave open: each described property
//                as a list to choose from, the yaw when its shape faces somewhere, and no type,
//                size or tilt (the kind gives them).
//    environment the `environment` keys and their values as text (numbers as numbers): the view's
//                scene world follows.
//    light bake  under both the scene's and the environment's (LevelEditor.Bake.cs).
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId InspectName { get; }
        public static partial WidgetId InspectPosition { get; }
        public static partial WidgetId InspectYaw { get; }
        public static partial WidgetId InspectRotation { get; }
        public static partial WidgetId InspectScale { get; }
        public static partial WidgetId InspectSize { get; }
        public static partial WidgetId InspectKind { get; }
        public static partial WidgetId InspectType { get; }
        public static partial WidgetId InspectCollide { get; }
        public static partial WidgetId InspectColor { get; }
        public static partial WidgetId InspectRadius { get; }
        public static partial WidgetId InspectIntensity { get; }
        public static partial WidgetId InspectFlicker { get; }
        public static partial WidgetId InspectTilt { get; }
        public static partial WidgetId InspectProp { get; }
        public static partial WidgetId InspectChoice { get; }
        public static partial WidgetId InspectPropButton { get; }
        public static partial WidgetId InspectNewProp { get; }
        public static partial WidgetId InspectEnv { get; }
        public static partial WidgetId InspectNewEnv { get; }
    }

    private string _newProp = "";
    private string _newEnv = "";
    private string? _nameEdit;
    private LevelObject? _nameEditObject;

    private static readonly string[] ClipKinds = ["solid", "clip", "playerclip", "monsterclip", "slideclip"];

    public override void InspectorUI()
    {
        Table();
        if (_inspectEnvironment)
        {
            EnvironmentInspectorUI();
            BakeInspectorUI();
            return;
        }
        var obj = Find(_document.Active);
        if (obj == null)
        {
            using (EditorInspector.BeginSection("SCENE"))
            {
                if (!EditorInspector.IsSectionCollapsed)
                {
                    var style = EditorStyle.Text.Secondary;
                    using (EditorInspector.BeginProperty("Objects")) UI.Text($"{_objects.Count(o => !o.IsGroup)}", style);
                    using (EditorInspector.BeginProperty("Selected")) UI.Text($"{_document.Selected.Count}", style);
                    using (EditorInspector.BeginProperty("Pieces")) UI.Text($"{_scene.LoadedPieceCount}/{_scene.PieceCount}{(_scene.IsLoading ? " converting" : "")}", style);
                    if (_document.SourceError != null)
                        using (EditorInspector.BeginProperty("Error")) UI.Text(_document.SourceError, style);
                }
            }
            CameraInspectorUI();        // LevelEditor.Camera.cs
            BakeInspectorUI();
            _document.InspectorUI();
            return;
        }
        ObjectInspectorUI(obj);
    }

    private void Changed()
    {
        _document.MarkChanged();
        _version++;
    }

    private void ObjectInspectorUI(LevelObject obj)
    {
        var title = obj.Kind switch
        {
            LevelObjectKind.Group => "GROUP",
            LevelObjectKind.Mesh => "MESH",
            LevelObjectKind.Entity => "ENTITY",
            LevelObjectKind.Clip => "CLIP",
            LevelObjectKind.Light => "LIGHT",
            _ => "MARKER",
        };
        using (EditorInspector.BeginSection(title))
        {
            if (EditorInspector.IsSectionCollapsed) return;

            using (EditorInspector.BeginProperty("Name"))
            {
                if (!ReferenceEquals(_nameEditObject, obj)) { _nameEditObject = obj; _nameEdit = obj.Name; }
                var text = EditorInspector.TextField(WidgetIds.InspectName, _nameEdit ?? obj.Name);
                _nameEdit = text;
                if (UI.HotExit() && text != obj.Name && !Rename(obj, text)) _nameEdit = obj.Name;
                else if (!UI.IsHot() && _nameEdit != obj.Name) _nameEdit = obj.Name;
            }
            if (obj.Kind is LevelObjectKind.Mesh or LevelObjectKind.Entity)
            {
                using (EditorInspector.BeginProperty("Asset")) UI.Text(obj.Asset, EditorStyle.Text.Primary);
                if (obj.Kind == LevelObjectKind.Mesh)
                {
                    var piece = _scene.Piece(obj);
                    if (piece.Problem != null || !piece.Loaded)
                        using (EditorInspector.BeginProperty("Piece")) UI.Text(piece.Problem ?? "converting...", EditorStyle.Text.Secondary);
                    using (EditorInspector.BeginProperty("Collide"))
                    {
                        var collide = UI.Toggle(WidgetIds.InspectCollide, obj.Collide, EditorStyle.Inspector.Toggle);
                        if (collide != obj.Collide)
                        {
                            Undo.Record(_document);
                            obj.Collide = collide;
                            Changed();
                        }
                    }
                }
                else if (_scene.Entity(obj.Asset).Meta is { } meta)
                    using (EditorInspector.BeginProperty("Kind")) UI.Text(meta.Kind.Length > 0 ? meta.Kind : "(none)", EditorStyle.Text.Secondary);
            }
            var family = LevelMarkerKinds.Project.Family(obj);
            if (family != null) ChoicesUI(obj, family);
            if (obj.IsGroup)
            {
                using (EditorInspector.BeginProperty("Objects")) UI.Text($"{LevelEdit.Leaves([obj]).Count}", EditorStyle.Text.Secondary);
                return;
            }

            using (EditorInspector.BeginProperty("Position"))
            {
                var p = EditorInspector.Vector3Field(WidgetIds.InspectPosition, obj.Position, _document, 0.5f, 0.1f, format: "0.####");
                if (p != obj.Position) { obj.Position = LevelEdit.RoundPosition(p); Changed(); }
            }
            var described = LevelMarkerKinds.Project.KindOf(obj);
            if (obj.Kind != LevelObjectKind.Light && described is not { HasFacing: false })
            {
                if (obj.Rotation is { } rotation)
                {
                    using (EditorInspector.BeginProperty("Rotation"))
                    {
                        var r = EditorInspector.Vector3Field(WidgetIds.InspectRotation, rotation, _document, 15f, 1f, format: "0.###");
                        if (r != rotation)
                        {
                            obj.Rotation = new Vector3(LevelEdit.NormalizeDegrees(r.X), LevelEdit.NormalizeDegrees(r.Y), LevelEdit.NormalizeDegrees(r.Z));
                            Changed();
                        }
                    }
                }
                else
                {
                    using (EditorInspector.BeginProperty("Yaw"))
                    {
                        var yaw = EditorInspector.FloatField(WidgetIds.InspectYaw, obj.Yaw, _document, 15f, 1f, format: "0.###");
                        if (yaw != obj.Yaw) { obj.Yaw = LevelEdit.NormalizeDegrees(yaw); Changed(); }
                    }
                }
                if (family == null || obj.Rotation != null)
                using (EditorInspector.BeginProperty("Tilted"))
                {
                    var tilted = UI.Toggle(WidgetIds.InspectTilt, obj.Rotation != null, EditorStyle.Inspector.Toggle);
                    if (tilted != (obj.Rotation != null))
                    {
                        Undo.Record(_document);
                        if (tilted) { obj.Rotation = new Vector3(0f, obj.Yaw, 0f); obj.Yaw = 0f; }
                        else
                        {
                            var pose = LevelObjectPose.Of(obj);
                            LevelEdit.SetOrientation(ref pose, LevelFile.RotationMatrix(obj.Yaw, obj.Rotation));
                            obj.Yaw = pose.Rotation == null ? pose.Yaw : LevelEdit.NormalizeDegrees(obj.Rotation!.Value.Y);
                            obj.Rotation = null;
                        }
                        Changed();
                    }
                }
            }
            switch (obj.Kind)
            {
                case LevelObjectKind.Mesh or LevelObjectKind.Entity:
                    using (EditorInspector.BeginProperty("Scale"))
                    {
                        var s = EditorInspector.Vector3Field(WidgetIds.InspectScale, obj.Scale, _document, 0.1f, 0.01f, format: "0.####");
                        if (s != obj.Scale) { obj.Scale = LevelEdit.RoundPosition(s); Changed(); }
                    }
                    break;
                case LevelObjectKind.Clip:
                    using (EditorInspector.BeginProperty("Kind"))
                    {
                        var name = LevelFile.ClipKindName(obj.ClipKind);
                        if (UI.Button(WidgetIds.InspectKind, name, EditorStyle.Button.Secondary))
                        {
                            var next = ClipKinds[(Array.IndexOf(ClipKinds, name) + 1) % ClipKinds.Length];
                            Undo.Record(_document);
                            obj.ClipKind = LevelFile.ParseClipKind(next) ?? obj.ClipKind;
                            Changed();
                        }
                    }
                    SizeField(obj, "Size");
                    break;
                case LevelObjectKind.Marker when family == null || described is { HasOwnSize: true }:
                    using (EditorInspector.BeginProperty("Type"))
                    {
                        var type = EditorInspector.TextField(WidgetIds.InspectType, obj.MarkerType, _document).Trim().ToLowerInvariant();
                        if (type.Length > 0 && type != obj.MarkerType) { obj.MarkerType = type; Changed(); }
                    }
                    SizeField(obj, "Half size");
                    break;
                case LevelObjectKind.Light:
                    using (EditorInspector.BeginProperty("Color"))
                    {
                        var c = EditorInspector.ColorField(WidgetIds.InspectColor, new Color(obj.Color.X, obj.Color.Y, obj.Color.Z, 1f), _document, showAlpha: false);
                        var v = LevelEdit.RoundPosition(new Vector3(c.R, c.G, c.B));
                        if (v != obj.Color) { obj.Color = v; Changed(); }
                    }
                    obj.Radius = FloatRow("Radius", WidgetIds.InspectRadius, obj.Radius, 0.5f, 0.1f, 0.1f);
                    obj.Intensity = FloatRow("Intensity", WidgetIds.InspectIntensity, obj.Intensity, 0.1f, 0.01f, 0f);
                    obj.Flicker = FloatRow("Flicker", WidgetIds.InspectFlicker, obj.Flicker, 0.1f, 0.01f, 0f, 1f);
                    break;
            }
        }
        if (IsPictureCamera(obj)) CameraInspectorUI();
        if (obj.Kind is LevelObjectKind.Mesh or LevelObjectKind.Entity or LevelObjectKind.Marker)
            PropertiesUI(obj);
    }

    // A described marker's properties, each a list to choose from: a value that is none of the
    // choices (or none yet) shows as it is, in the colour the view draws it with.
    private void ChoicesUI(LevelObject obj, string family)
    {
        var row = 0;
        foreach (var (key, choices) in LevelMarkerKinds.Project.Properties(family))
        {
            var id = WidgetIds.InspectChoice + row++;
            var value = LevelMarkerKinds.Property(obj, key);
            var known = value != null && choices.Contains(value, StringComparer.OrdinalIgnoreCase);
            using (EditorInspector.BeginProperty(LevelMarkerKinds.Label(key)))
                UI.DropDown(id, () => [.. choices.Select(c => PopupMenuItem.Item(LevelMarkerKinds.Label(c), () => Choose(obj.Name, key, c),
                        isChecked: () => string.Equals(c, value, StringComparison.OrdinalIgnoreCase)))],
                    known ? LevelMarkerKinds.Label(value!) : string.IsNullOrEmpty(value) ? "Choose..." : value + " (unknown)",
                    style: known ? null : EditorStyle.DropDown with { ContentColor = MarkerProblemColor, Resolve = null });
        }
    }

    // One undo step; the marker keeps its place, facing and name. One that had no facing to speak
    // of and now has gets what a new one gets.
    private bool Choose(string name, string key, string value)
    {
        if (Find(name) is not { } obj || string.Equals(LevelMarkerKinds.Property(obj, key), value, StringComparison.Ordinal)) return false;
        Undo.Record(_document);
        var faced = LevelMarkerKinds.Project.KindOf(obj) is { HasFacing: true };
        LevelMarkerKinds.SetProperty(obj, key, value);
        if (!faced && obj.Yaw == 0f && obj.Rotation == null && LevelMarkerKinds.Project.KindOf(obj) is { } kind)
            obj.Yaw = LevelEdit.NormalizeDegrees(FacingOf(kind, obj.Position));
        Changed();
        return true;
    }

    private void SizeField(LevelObject obj, string label)
    {
        using (EditorInspector.BeginProperty(label))
        {
            var s = EditorInspector.Vector3Field(WidgetIds.InspectSize, obj.Size, _document, 0.5f, 0.1f, 0.001f, format: "0.####");
            if (s != obj.Size) { obj.Size = LevelEdit.RoundPosition(s); Changed(); }
        }
    }

    private float FloatRow(string label, WidgetId id, float value, float step, float fine, float min, float max = float.MaxValue)
    {
        using (EditorInspector.BeginProperty(label))
        {
            var v = EditorInspector.FloatField(id, value, _document, step, fine, min, max, "0.###");
            if (v == value) return value;
            Changed();
            return LevelFile.RoundPosition(v);
        }
    }

    // ---- properties ----

    private void PropertiesUI(LevelObject obj)
    {
        // A described marker's own are chosen above: only others are listed, and the section only for them.
        var chosen = LevelMarkerKinds.Project.Family(obj) is { } family ? LevelMarkerKinds.Project.Properties(family).Select(p => p.Key).ToList() : null;
        if (chosen != null && obj.Props.All(p => chosen.Contains(p.Name))) return;
        using (EditorInspector.BeginSection("PROPERTIES"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var defaults = obj.Kind == LevelObjectKind.Entity ? _scene.Entity(obj.Asset).Meta?.Properties : null;
            var row = 0;
            if (defaults != null)
            {
                foreach (var (key, value) in defaults)
                {
                    var at = obj.Props.FindIndex(p => p.Name == key);
                    if (at >= 0) PropertyRow(obj, at, row++, revertTo: value);
                    else
                    {
                        using (EditorInspector.BeginProperty(key))
                        using (UI.BeginRow(EditorStyle.Control.Spacing))
                        {
                            using (UI.BeginFlex()) UI.Text(value, EditorStyle.Text.Disabled);
                            if (UI.Button(WidgetIds.InspectPropButton + row * 2, EditorAssets.Sprites.IconEdit, RowIconDimStyle))
                            {
                                Undo.Record(_document);
                                obj.Props.Add(new KdlProperty(key, ParseValue(value)));
                                Changed();
                            }
                            EditorInspector.Tooltip(WidgetIds.InspectPropButton + row * 2, "Override this default (.meta) for this object");
                        }
                        row++;
                    }
                }
            }
            for (var i = 0; i < obj.Props.Count; i++)
            {
                if (defaults != null && defaults.Any(d => d.Key == obj.Props[i].Name)) continue;
                if (chosen != null && chosen.Contains(obj.Props[i].Name)) continue;
                PropertyRow(obj, i, row++, revertTo: null);
            }
            using (EditorInspector.BeginProperty("Add"))
            {
                _newProp = UI.TextInput(WidgetIds.InspectNewProp, _newProp, EditorStyle.Inspector.TextBox);
                if (UI.HotExit() && _newProp.Contains('='))
                {
                    var eq = _newProp.IndexOf('=');
                    var key = _newProp[..eq].Trim();
                    var value = _newProp[(eq + 1)..].Trim();
                    if (key.Length > 0)
                    {
                        Undo.Record(_document);
                        obj.Props.RemoveAll(p => p.Name == key);
                        obj.Props.Add(new KdlProperty(key, ParseValue(value)));
                        Changed();
                    }
                    _newProp = "";
                }
            }
        }
    }

    // A property of the object's own (an override when revertTo is the .meta's default).
    private void PropertyRow(LevelObject obj, int index, int row, string? revertTo)
    {
        var prop = obj.Props[index];
        using (EditorInspector.BeginProperty(prop.Name))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            string text;
            using (UI.BeginFlex())
                text = EditorInspector.TextField(WidgetIds.InspectProp + row, LevelFile.ValueText(prop.Value), _document);
            if (text != LevelFile.ValueText(prop.Value))
            {
                obj.Props[index] = new KdlProperty(prop.Name, ParseValue(text));
                Changed();
            }
            var button = WidgetIds.InspectPropButton + row * 2 + 1;
            if (UI.Button(button, revertTo != null ? EditorAssets.Sprites.IconUndo : EditorAssets.Sprites.IconDelete, RowIconDimStyle))
            {
                Undo.Record(_document);
                obj.Props.RemoveAt(index);
                Changed();
            }
            EditorInspector.Tooltip(button, revertTo != null ? $"Back to the default ({revertTo})" : "Remove");
        }
    }

    // Text as a KDL value: a number, true / false, else a string.
    public static KdlValue ParseValue(string text)
    {
        text = text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return KdlValue.FromNumberText(text);
        if (text is "true" or "#true") return KdlValue.FromBool(true);
        if (text is "false" or "#false") return KdlValue.FromBool(false);
        return KdlValue.FromString(text);
    }

    // ---- environment ----

    private void EnvironmentInspectorUI()
    {
        using (EditorInspector.BeginSection("ENVIRONMENT"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            if (Level.Environment == null)
            {
                using (EditorInspector.BeginProperty("Environment"))
                    if (UI.Button(WidgetIds.InspectNewEnv, "Add", EditorStyle.Button.Secondary))
                    {
                        Undo.Record(_document);
                        Level.Environment = [];
                        Changed();
                    }
                return;
            }
            var keys = Level.Environment;
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                var value = string.Join(' ', key.Args.Select(LevelFile.ValueText));
                using (EditorInspector.BeginProperty(key.Name))
                {
                    var text = EditorInspector.TextField(WidgetIds.InspectEnv + i, value, _document);
                    if (text != value)
                    {
                        keys[i] = EnvironmentKey(key.Name, text);
                        Changed();
                    }
                }
            }
            using (EditorInspector.BeginProperty("Add"))
            {
                _newEnv = UI.TextInput(WidgetIds.InspectNewEnv, _newEnv, EditorStyle.Inspector.TextBox);
                if (UI.HotExit() && _newEnv.Trim().Contains(' '))
                {
                    var text = _newEnv.Trim();
                    var space = text.IndexOf(' ');
                    Undo.Record(_document);
                    keys.RemoveAll(k => k.Name == text[..space]);
                    keys.Add(EnvironmentKey(text[..space], text[(space + 1)..]));
                    Changed();
                    _newEnv = "";
                }
            }
        }
    }

    private static KdlNode EnvironmentKey(string name, string values)
    {
        var node = new KdlNode(name);
        foreach (var token in values.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            node.Args.Add(ParseValue(token));
        return node;
    }
}
