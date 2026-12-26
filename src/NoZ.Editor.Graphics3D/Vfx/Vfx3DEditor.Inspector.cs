//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The inspector: the chosen row's settings, a field for each as Unity draws it. A setting the
//  file does not say is at Unity's default: its row is dim, and editing it writes its line; the
//  reset arrow of a said one takes the line out. Lines the editor can't read are listed as they
//  are, with the file's errors.
//
//  Undo: a field records one step when its change starts (a drag, a typed value, a picker) and
//  rewrites the text while it lasts; a choice from a menu is one queued edit.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId AddBurst { get; }
        public static partial WidgetId AddSub { get; }
        public static partial WidgetId AddPlane { get; }
        public static partial WidgetId PlaybackTime { get; }
        public static partial WidgetId Strength { get; }
    }

    private const float LabelFlex = 0.4f, ValueFlex = 0.6f;

    private static readonly ButtonStyle SmallButton = EditorStyle.Inspector.SectionButton with
    {
        ContentColor = EditorStyle.Palette.SecondaryText, IconSize = EditorStyle.Icon.SmallSize,
    };

    public override void InspectorUI()
    {
        _fieldIds.Clear();
        ErrorsUI();
        var e = ChosenEmitter;
        if (e == null) EffectUI();
        else if (_module == null) EmitterUI(e);
        else if (_module == "") MainUI(e);
        else ModuleUI(e, Vfx3DVocabulary.Module(_module)!);
        PreviewStatsUI();
    }

    // ---- the effect, the emitter, Main, a module ----

    private void EffectUI()
    {
        using (EditorInspector.BeginSection("EFFECT", EditorAssets.Sprites.AssetIconVfx))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var said = Vfx3DTextEdit.Parse(Document.Text).Any(x => x.Name == "previewRadius");
            var radius = Document.Parsed.PreviewRadius;
            var id = Vfx3DFields.FieldId("effect", "previewRadius");
            Property("Preview Radius", said, id, () =>
            {
                var value = EditorInspector.FloatField(id, radius, Document, step: 0.1f, fineStep: 0.01f, min: 0.05f);
                if (value != radius) Document.Apply(Vfx3DTextEdit.SetTop(Document.Text, "previewRadius", Vfx3DText.Number(Vfx3DFields.Round(value))));
            }, () => Queue(t => Vfx3DTextEdit.SetTop(t, "previewRadius", null)));
            if (_shader == null) UI.Text("Import the graphics3d shader assets to preview this effect.", Wrapped(EditorStyle.Text.Secondary));
        }
        UnreadUI(null, null);
    }

    private void EmitterUI(Vfx3DEmitterSource e)
    {
        var name = e.Name;
        using (EditorInspector.BeginSection("EMITTER", EditorAssets.Sprites.AssetIconVfx))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var id = Vfx3DFields.FieldId("emitter", "name");     // one per row: typing a new name keeps it
            Property("Name", true, id, () =>
            {
                var text = EditorInspector.TextField(id, name);
                if (text != name && text.Trim().Length > 0)
                {
                    var to = Vfx3DFields.UniqueName(Document.Parsed.Emitters.Select(x => x.Name).Where(n => n != name), text.Trim().Replace("\"", ""));
                    Queue(t => Vfx3DTextEdit.RenameEmitter(t, name, to));
                    RenamedEmitter(name, to);
                    Choose(to, null);
                }
            }, null);
            foreach (var term in Vfx3DVocabulary.Of(Vfx3DVocabulary.Emitter).Where(Vfx3DFields.IsPlacement))
                SettingUI(e, term);
            foreach (var parent in Document.Parsed.Emitters)
                foreach (var sub in parent.SubEmitters.Where(s => s.Emitter == name))
                    UI.Text($"Started by \"{parent.Name}\" at each particle's {(sub.Type == VfxSubEmitterType3D.Birth ? "birth" : "death")}", EditorStyle.Text.Secondary);
        }
        UnreadUI(e, null);
    }

    private void MainUI(Vfx3DEmitterSource e)
    {
        using (EditorInspector.BeginSection("MAIN", EditorAssets.Sprites.IconInfo))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            foreach (var term in Vfx3DVocabulary.Of(Vfx3DVocabulary.Emitter))
                if (!Vfx3DFields.IsPlacement(term) && Vfx3DFields.IsShown(e, term)) SettingUI(e, term);
        }
        UnreadUI(e, "");
    }

    private void ModuleUI(Vfx3DEmitterSource e, Vfx3DModule module)
    {
        var on = e.Uses(module);
        using (EditorInspector.BeginSection(module.Label.ToUpperInvariant(), CategoryIcon(Vfx3DFields.Category(module.Word)), isActive: on))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            if (!on) UI.Text("Off: the file says `enabled #false`. Tick it in the stack to turn it on.", Wrapped(EditorStyle.Text.Secondary));
            using (UI.BeginOpacity(on ? 1f : 0.5f))
            using (UI.BeginColumn(new ContainerStyle { Spacing = EditorStyle.Control.Spacing, Height = Size.Fit }))
            {
                foreach (var term in Vfx3DVocabulary.Of(module.Word))
                    if (Vfx3DFields.IsShown(e, term)) SettingUI(e, term);
                if (module.Word == Vfx3DVocabulary.Emission) BurstsUI(e);
                if (module.Word == Vfx3DVocabulary.SubEmitters) SubEmittersUI(e);
                if (module.Word == Vfx3DVocabulary.Collision) PlanesUI(e);
            }
        }
        UnreadUI(e, module.Word);
    }

    // ---- a row: the label (dim at the default), the value, the reset arrow ----

    // The fields drawn this frame by label (script verbs find them: vfx hoverfield).
    private readonly Dictionary<string, WidgetId> _fieldIds = [];
    private static readonly Dictionary<string, WidgetId> _buttons = new()
    {
        ["addburst"] = WidgetIds.AddBurst, ["addsub"] = WidgetIds.AddSub, ["addplane"] = WidgetIds.AddPlane, ["addemitter"] = WidgetIds.AddEmitter,
        ["preset0"] = WidgetIds.GraphPreset, ["preset1"] = WidgetIds.GraphPreset + 1, ["preset2"] = WidgetIds.GraphPreset + 2,
        ["preset3"] = WidgetIds.GraphPreset + 3, ["preset4"] = WidgetIds.GraphPreset + 4,
        ["keytime"] = WidgetIds.GraphKeyTime + 1, ["keyvalue"] = WidgetIds.GraphKeyValue + 1, ["multiplier"] = WidgetIds.GraphMultiplier + 1,
        ["location"] = WidgetIds.GradientLocation + 1, ["alpha"] = WidgetIds.GradientAlpha + 1, ["color"] = WidgetIds.GradientColor,
        ["stand"] = WidgetIds.Stand, ["play"] = WidgetIds.Play, ["restart"] = WidgetIds.Restart, ["repeat"] = WidgetIds.Repeat,
        ["speed"] = WidgetIds.Speed, ["texttoggle"] = WidgetIds.TextToggle,
    };

    private void Property(string label, bool said, WidgetId id, Action content, Action? reset)
    {
        _fieldIds.TryAdd(label, id);
        ElementTree.BeginSize(Size.Default, Size.Fit, 0, float.MaxValue, EditorStyle.Control.Height, float.MaxValue);
        ElementTree.BeginRow(EditorStyle.Control.Spacing);
        ElementTree.BeginFlex(LabelFlex);
        // A long label in a narrow inspector ends in ... before its value (Minimum Vertex Distance).
        var labelStyle = said ? EditorStyle.Text.Primary : EditorStyle.Text.Secondary;
        ElementTree.BeginClip();
        ElementTree.Text(label, UI.DefaultFont, labelStyle.FontSize, labelStyle.Color, new Align2(Align.Min, Align.Center), TextOverflow.Ellipsis);
        ElementTree.EndClip();
        ElementTree.EndFlex();
        ElementTree.BeginFlex(ValueFlex);
        ElementTree.BeginSize(Size.Default, Size.Fit, 0, float.MaxValue, EditorStyle.Control.Height, float.MaxValue);
        using (UI.BeginOpacity(said ? 1f : 0.55f))
            content();
        ElementTree.EndSize();
        ElementTree.EndFlex();
        if (said && reset != null)
        {
            if (UI.Button(id + (Vfx3DFields.FieldParts - 1), EditorAssets.Sprites.IconUndo, SmallButton)) reset();
        }
        else UI.Spacer(SmallButton.Width.Value);
        ElementTree.EndRow();
        ElementTree.EndSize();
    }

    private static TextStyle Wrapped(TextStyle style) => style with { Overflow = TextOverflow.Wrap };

    // ---- a setting ----

    private void SettingUI(Vfx3DEmitterSource e, Vfx3DTerm term)
    {
        var (value, said) = Vfx3DFields.Get(e, term);
        var emitter = e.Name;
        var id = Vfx3DFields.FieldId(emitter, term.Place, term.Word);
        Property(term.Label, said, id, () => ValueUI(id, emitter, term, value),
            () => Queue(t => Vfx3DFields.SetSetting(t, emitter, term.Place, term.Word, null)));
        if (_graph != null && _graph.Value.Place == term.Place && _graph.Value.Word == term.Word && _graph.Value.Emitter == emitter)
            GraphUI(emitter, term, value);
    }

    // While a field's change lasts (the undo step recorded when it started) the text follows it.
    private void Set(string emitter, Vfx3DTerm term, Vfx3DValue value) =>
        Document.Apply(Vfx3DFields.SetSetting(Document.Text, emitter, term.Place, term.Word, value));

    // A choice (a menu, a toggle): one undo step, applied in Update.
    private void Commit(string emitter, Vfx3DTerm term, Vfx3DValue value) =>
        Queue(t => Vfx3DFields.SetSetting(t, emitter, term.Place, term.Word, value));

    private void ValueUI(WidgetId id, string emitter, Vfx3DTerm term, Vfx3DValue value)
    {
        switch (term.Kind)
        {
            case Vfx3DKind.Curve: CurveValueUI(id, emitter, term, value); break;
            case Vfx3DKind.Color: ColorValueUI(id, emitter, term, value); break;
            case Vfx3DKind.Float:
            case Vfx3DKind.Int:
            {
                var v = Number(id, value.A, term);
                if (v != value.A) Set(emitter, term, Vfx3DValue.Constant(v));
                break;
            }
            case Vfx3DKind.Bool:
            {
                var v = UI.Toggle(id, value.Bool, EditorStyle.Inspector.Toggle);
                if (v != value.Bool) Commit(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.Bool, Bool = v });
                break;
            }
            case Vfx3DKind.Enum:
            {
                var options = term.Options;
                UI.DropDown(id, () => options.Select((o, i) => PopupMenuItem.Item(Vfx3DFields.OptionLabel(o),
                    () => Commit(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.Word, Text = o, Index = i }),
                    isChecked: () => i == value.Index)).ToArray(), Vfx3DFields.OptionLabel(value.Text));
                break;
            }
            case Vfx3DKind.Vector3:
            case Vfx3DKind.Euler:
            {
                var v = value.Vector;
                var r = EditorInspector.Vector3Field(id, v, Document, step: term.Kind == Vfx3DKind.Euler ? 5f : 0.1f, fineStep: term.Kind == Vfx3DKind.Euler ? 1f : 0.01f, format: "0.###");
                if (r != v) Set(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.Numbers, Numbers = [Vfx3DFields.Round(r.X), Vfx3DFields.Round(r.Y), Vfx3DFields.Round(r.Z)] });
                break;
            }
            case Vfx3DKind.Vector2:
            {
                var v = value.Vector2;
                Vector2 r;
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    using (UI.BeginFlex()) r.X = EditorInspector.FloatField(id, v.X, Document, step: 0.1f, fineStep: 0.01f, format: "0.###");
                    using (UI.BeginFlex()) r.Y = EditorInspector.FloatField(id + 2, v.Y, Document, step: 0.1f, fineStep: 0.01f, format: "0.###");
                }
                if (r != v) Set(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.Numbers, Numbers = [Vfx3DFields.Round(r.X), Vfx3DFields.Round(r.Y)] });
                break;
            }
            case Vfx3DKind.Texture:
            case Vfx3DKind.Mesh:
            {
                // A browser with thumbnails and a search (the project's textures or meshes).
                var type = term.Kind == Vfx3DKind.Texture ? AssetType.Texture : Mesh.Type;
                string? picked;
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    if (value.Text.Length > 0 && Project.Find(type, value.Text) is { } chosen)
                        using (UI.BeginContainer(new ContainerStyle { Width = EditorStyle.Control.Height, Height = EditorStyle.Control.Height }))
                            chosen.DrawThumbnail();
                    using (UI.BeginFlex())
                        picked = AssetBrowser.Show(id, type, value.Text, emptyLabel: "None");
                }
                if (picked == null || picked == value.Text) break;
                if (picked.Length == 0) Queue(t => Vfx3DTextEdit.RemoveSetting(t, emitter, term.Place, term.Word));
                else Commit(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.Text, Text = picked });
                break;
            }
        }
    }

    private float Number(WidgetId id, float value, Vfx3DTerm term)
    {
        var whole = term.Kind == Vfx3DKind.Int;
        var big = !float.IsInfinity(term.Max) && term.Max - term.Min <= 1.01f;
        var r = EditorInspector.FloatField(id, value, Document,
            step: whole ? 1f : big ? 0.05f : 0.1f, fineStep: whole ? 1f : 0.01f,
            min: float.IsNegativeInfinity(term.Min) ? float.MinValue : term.Min,
            max: float.IsPositiveInfinity(term.Max) ? float.MaxValue : term.Max,
            format: whole ? "0" : "0.###");
        return whole ? MathF.Round(r) : Vfx3DFields.Round(r);
    }

    // ---- MinMaxCurve: Constant, Curve, Random Between Two Constants, Random Between Two Curves ----

    private void CurveValueUI(WidgetId id, string emitter, Vfx3DTerm term, Vfx3DValue value)
    {
        var mode = Vfx3DFields.CurveMode(value);
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            switch (mode)
            {
                case Vfx3DCurveMode.Constant:
                {
                    using (UI.BeginFlex())
                    {
                        var v = Number(id, value.A, term);
                        if (v != value.A) Set(emitter, term, Vfx3DValue.Constant(v));
                    }
                    break;
                }
                case Vfx3DCurveMode.TwoConstants:
                case Vfx3DCurveMode.ConstantsByStrength:
                {
                    float a, b;
                    using (UI.BeginFlex()) a = Number(id, value.A, term);
                    using (UI.BeginFlex()) b = Number(id + 2, value.B, term);
                    if (a != value.A || b != value.B) Set(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.Range, ByStrength = value.ByStrength, A = a, B = b });
                    break;
                }
                default:
                    using (UI.BeginFlex())
                        CurveThumbUI(id + 4, emitter, term, value);
                    break;
            }
            var labels = Vfx3DFields.CurveModeLabels;
            UI.DropDown(id + 8, () => labels.Select((label, i) => PopupMenuItem.Item(label,
                () => Commit(emitter, term, Vfx3DFields.ToCurveMode(value, (Vfx3DCurveMode)i)), isChecked: () => (int)mode == i)).ToArray(),
                style: ModeDropDown);
        }
    }

    private static readonly DropDownStyle ModeDropDown = EditorStyle.DropDown with
    {
        Width = 18, Padding = EdgeInsets.Zero, ArrowSize = 8f, Color = Color.Transparent,
    };

    // ---- MinMaxGradient: Color, Gradient, Random Between Two Colors / Gradients, Random Color ----

    private void ColorValueUI(WidgetId id, string emitter, Vfx3DTerm term, Vfx3DValue value)
    {
        var mode = Vfx3DFields.ColorMode(value);
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            switch (mode)
            {
                case Vfx3DColorMode.Color:
                    using (UI.BeginFlex())
                    {
                        var c = ColorSwatch(id, value.ColorA, additive: Additive(emitter, term.Place));
                        if (c != value.ColorA) Set(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.Color, ColorA = c, ColorB = c });
                    }
                    break;
                case Vfx3DColorMode.TwoColors:
                case Vfx3DColorMode.ColorsByStrength:
                {
                    Vector4 a, b;
                    using (UI.BeginFlex()) a = ColorSwatch(id, value.ColorA, additive: Additive(emitter, term.Place));
                    using (UI.BeginFlex()) b = ColorSwatch(id + 2, value.ColorB, additive: Additive(emitter, term.Place));
                    if (a != value.ColorA || b != value.ColorB) Set(emitter, term, new Vfx3DValue { Kind = Vfx3DValueKind.TwoColors, ByStrength = value.ByStrength, ColorA = a, ColorB = b });
                    break;
                }
                case Vfx3DColorMode.TwoGradients:
                case Vfx3DColorMode.GradientsByStrength:
                    using (UI.BeginFlex()) GradientThumbUI(id + 4, emitter, term, value, 0);
                    using (UI.BeginFlex()) GradientThumbUI(id + 5, emitter, term, value, 1);
                    break;
                default:
                    using (UI.BeginFlex()) GradientThumbUI(id + 4, emitter, term, value, 0);
                    break;
            }
            var labels = Vfx3DFields.ColorModeLabels;
            UI.DropDown(id + 8, () => labels.Select((label, i) => PopupMenuItem.Item(label,
                () => Commit(emitter, term, Vfx3DFields.ToColorMode(value, (Vfx3DColorMode)i)), isChecked: () => (int)mode == i)).ToArray(),
                style: ModeDropDown);
        }
    }

    // A color button with the picker's HDR intensity: values above 1 glow (additive). additive:
    // the colour's emitter (or trail) blends additively, the picker shows it clipped as well.
    private Vector4 ColorSwatch(WidgetId id, Vector4 color, bool alpha = true, bool additive = false)
    {
        var shown = alpha ? color : color with { W = 1f };
        var picked = EditorInspector.ColorField(id, new Color(shown.X, shown.Y, shown.Z, shown.W), Document, showAlpha: alpha, hdr: true, fillWidth: true, clipPreview: additive);
        var result = new Vector4(Vfx3DFields.Round(picked.R), Vfx3DFields.Round(picked.G), Vfx3DFields.Round(picked.B), alpha ? Vfx3DFields.Round(picked.A) : color.W);
        return result == new Vector4(Vfx3DFields.Round(color.X), Vfx3DFields.Round(color.Y), Vfx3DFields.Round(color.Z), alpha ? Vfx3DFields.Round(color.W) : color.W) ? color : result;
    }

    // Whether a colour of this place is added to the scene: the trail's blend for Trails' colours,
    // the renderer's for the rest.
    private bool Additive(string emitter, string place)
    {
        var e = Document.Parsed.Emitters.FirstOrDefault(x => x.Name == emitter);
        var trail = place == Vfx3DVocabulary.Trails;
        return (e?.Get(trail ? Vfx3DVocabulary.Trails : Vfx3DVocabulary.Renderer, "blend")?.Text ?? "alpha") == "additive";
    }

    // ---- bursts (Emission) ----

    private void BurstsUI(Vfx3DEmitterSource e)
    {
        var emitter = e.Name;
        ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            using (UI.BeginFlex()) UI.Text("Bursts", EditorStyle.Text.Primary);
            if (UI.Button(WidgetIds.AddBurst, EditorAssets.Sprites.IconAdd, SmallButton))
                Queue(t => Vfx3DTextEdit.AddBurst(t, emitter));
        }
        ElementTree.EndSize();
        for (var i = 0; i < e.Bursts.Count; i++)
        {
            var b = e.Bursts[i];
            var index = i;
            var n = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var id = Vfx3DFields.FieldId(emitter, "burst", n);
            using (UI.BeginContainer(new ContainerStyle { Background = EditorStyle.Palette.Control, BorderRadius = EditorStyle.Control.BorderRadius, Padding = EdgeInsets.All(3), Height = Size.Fit }))
            using (UI.BeginColumn(new ContainerStyle { Spacing = 2, Height = Size.Fit }))
            {
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    using (UI.BeginFlex()) UI.Text($"Burst {i + 1}", EditorStyle.Text.Secondary);
                    if (UI.Button(id + 14, EditorAssets.Sprites.IconDelete, SmallButton)) Queue(t => Vfx3DTextEdit.RemoveBurst(t, emitter, index));
                }
                BurstNumber("Time", Vfx3DFields.FieldId(emitter, "burst", n, "time"), b.Time, true, 0f, float.MaxValue, false, v => Vfx3DText.Number(v), "time", emitter, index);
                var countId = Vfx3DFields.FieldId(emitter, "burst", n, "count");
                Property("Count", true, countId, () =>
                {
                    // Unity's: a constant, or Random Between Two Constants (the mode arrow); ours: between two by the play's strength.
                    var range = b.CountRange;
                    var by = b.CountByStrength ? "byStrength " : "";
                    float min, max;
                    using (UI.BeginRow(EditorStyle.Control.Spacing))
                    {
                        using (UI.BeginFlex()) min = MathF.Round(EditorInspector.FloatField(countId, b.CountMin, Document, step: 1f, fineStep: 1f, min: 0f, format: "0"));
                        if (range) using (UI.BeginFlex()) max = MathF.Round(EditorInspector.FloatField(countId + 2, b.CountMax, Document, step: 1f, fineStep: 1f, min: 0f, format: "0"));
                        else max = min;
                        UI.DropDown(countId + 8, () => [
                            PopupMenuItem.Item("Constant", () => Queue(t => Vfx3DTextEdit.SetBurstField(t, emitter, index, "count", $"{b.CountMin}")), isChecked: () => !range),
                            PopupMenuItem.Item("Random Between Two Constants", () => Queue(t => Vfx3DTextEdit.SetBurstField(t, emitter, index, "count", $"{b.CountMin} .. {b.CountMax}")), isChecked: () => range && !b.CountByStrength),
                            PopupMenuItem.Item("Two Constants by Strength", () => Queue(t => Vfx3DTextEdit.SetBurstField(t, emitter, index, "count", $"byStrength {b.CountMin} .. {b.CountMax}")), isChecked: () => b.CountByStrength),
                        ], style: ModeDropDown);
                    }
                    if (min != b.CountMin || max != b.CountMax)
                        Document.Apply(Vfx3DTextEdit.SetBurstField(Document.Text, emitter, index, "count", range ? $"{by}{min:0} .. {max:0}" : $"{min:0}"));
                }, null);
                var cyclesId = Vfx3DFields.FieldId(emitter, "burst", n, "cycles");
                Property("Cycles", b.Cycles != 1, cyclesId, () =>
                {
                    using (UI.BeginRow(EditorStyle.Control.Spacing))
                    {
                        var infinite = b.Cycles == 0;
                        if (!infinite)
                            using (UI.BeginFlex())
                            {
                                var c = MathF.Round(EditorInspector.FloatField(cyclesId, b.Cycles, Document, step: 1f, fineStep: 1f, min: 1f, format: "0"));
                                if (c != b.Cycles) Document.Apply(Vfx3DTextEdit.SetBurstField(Document.Text, emitter, index, "cycles", c == 1 ? null : $"{c:0}"));
                            }
                        else using (UI.BeginFlex()) UI.Text("Infinite", EditorStyle.Text.Primary);
                        if (UI.Button(cyclesId + 4, "∞", SmallButton with { Width = Size.Fit, FontSize = EditorStyle.Text.Size }, isSelected: infinite))
                            Queue(t => Vfx3DTextEdit.SetBurstField(t, emitter, index, "cycles", infinite ? null : "infinite"));
                    }
                }, () => Queue(t => Vfx3DTextEdit.SetBurstField(t, emitter, index, "cycles", null)));
                if (b.Cycles != 1)
                    BurstNumber("Interval", Vfx3DFields.FieldId(emitter, "burst", n, "interval"), b.Interval, b.Interval != 0.01f, 0.001f, float.MaxValue, true, v => Vfx3DText.Number(v), "interval", emitter, index);
                BurstNumber("Probability", Vfx3DFields.FieldId(emitter, "burst", n, "probability"), b.Probability, b.Probability != 1f, 0f, 1f, true, v => Vfx3DText.Number(v), "probability", emitter, index);
            }
        }
    }

    private void BurstNumber(string label, WidgetId id, float value, bool said, float min, float max, bool removable, Func<float, string> text, string word, string emitter, int index)
    {
        Property(label, said, id, () =>
        {
            var v = Vfx3DFields.Round(EditorInspector.FloatField(id, value, Document, step: 0.05f, fineStep: 0.01f, min: min, max: max, format: "0.###"));
            if (v != value) Document.Apply(Vfx3DTextEdit.SetBurstField(Document.Text, emitter, index, word, text(v)));
        }, removable ? () => Queue(t => Vfx3DTextEdit.SetBurstField(t, emitter, index, word, null)) : null);
    }

    // ---- collision planes ----

    private void PlanesUI(Vfx3DEmitterSource e)
    {
        var emitter = e.Name;
        if ((e.Get(Vfx3DVocabulary.Collision, "type")?.Text ?? "planes") != "planes") return;
        ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            using (UI.BeginFlex()) UI.Text("Planes", EditorStyle.Text.Primary);
            if (e.Planes.Count < Vfx3D.MaxPlanes && UI.Button(WidgetIds.AddPlane, EditorAssets.Sprites.IconAdd, SmallButton))
                Queue(t => Vfx3DTextEdit.AddPlane(t, emitter));
        }
        ElementTree.EndSize();
        if (e.Planes.Count == 0)
            UI.Text("No planes: nothing to collide with. + adds the effect's ground.", Wrapped(EditorStyle.Text.Secondary));
        for (var i = 0; i < e.Planes.Count; i++)
        {
            var plane = e.Planes[i];
            var index = i;
            var n = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var id = Vfx3DFields.FieldId(emitter, "plane", n);
            using (UI.BeginContainer(new ContainerStyle { Background = EditorStyle.Palette.Control, BorderRadius = EditorStyle.Control.BorderRadius, Padding = EdgeInsets.All(3), Height = Size.Fit }))
            using (UI.BeginColumn(new ContainerStyle { Spacing = 2, Height = Size.Fit }))
            {
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    using (UI.BeginFlex()) UI.Text($"Plane {i + 1}", EditorStyle.Text.Secondary);
                    if (UI.Button(id + 14, EditorAssets.Sprites.IconDelete, SmallButton)) Queue(t => Vfx3DTextEdit.RemovePlane(t, emitter, index));
                }
                PlaneVector("Position", Vfx3DFields.FieldId(emitter, "plane", n, "position"), plane.Position, "position", emitter, index, 0.1f, 0.01f);
                PlaneVector("Rotation", Vfx3DFields.FieldId(emitter, "plane", n, "rotation"), plane.Rotation, "rotation", emitter, index, 5f, 1f);
            }
        }
    }

    private void PlaneVector(string label, WidgetId id, Vector3 value, string word, string emitter, int index, float step, float fineStep)
    {
        Property(label, value != Vector3.Zero, id, () =>
        {
            var r = EditorInspector.Vector3Field(id, value, Document, step: step, fineStep: fineStep, format: "0.###");
            r = new Vector3(Vfx3DFields.Round(r.X), Vfx3DFields.Round(r.Y), Vfx3DFields.Round(r.Z));
            if (r != value)
                Document.Apply(Vfx3DTextEdit.SetPlaneField(Document.Text, emitter, index, word,
                    r == Vector3.Zero ? null : $"{Vfx3DText.Number(r.X)} {Vfx3DText.Number(r.Y)} {Vfx3DText.Number(r.Z)}"));
        }, () => Queue(t => Vfx3DTextEdit.SetPlaneField(t, emitter, index, word, null)));
    }

    // ---- sub-emitter lines ----

    private static readonly (string Word, VfxInherit3D Flag)[] Inherits =
        [("color", VfxInherit3D.Color), ("size", VfxInherit3D.Size), ("rotation", VfxInherit3D.Rotation), ("lifetime", VfxInherit3D.Lifetime)];

    private void SubEmittersUI(Vfx3DEmitterSource e)
    {
        var emitter = e.Name;
        var others = Document.Parsed.Emitters.Where(x => x.Name != emitter).Select(x => x.Name).ToArray();
        ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            using (UI.BeginFlex()) UI.Text("Sub Emitters", EditorStyle.Text.Primary);
            if (UI.Button(WidgetIds.AddSub, EditorAssets.Sprites.IconAdd, SmallButton))
            {
                // To an emitter that is no one's sub-emitter yet, else a new one.
                var used = Document.Parsed.Emitters.SelectMany(x => x.SubEmitters).Select(s => s.Emitter).ToHashSet();
                var target = others.FirstOrDefault(n => !used.Contains(n));
                if (target == null)
                {
                    target = Vfx3DFields.UniqueName(Document.Parsed.Emitters.Select(x => x.Name), emitter + "_sub");
                    var created = target;
                    Queue(t => Vfx3DFields.AddSubEmitter(t, emitter, "death", created));
                    BeginRename(created);                       // named first, as a new emitter is
                }
                else Queue(t => Vfx3DTextEdit.AddSubEmitter(t, emitter, "death", target));
            }
        }
        ElementTree.EndSize();
        for (var i = 0; i < e.SubEmitters.Count; i++)
        {
            var s = e.SubEmitters[i];
            var index = i;
            var n = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var id = Vfx3DFields.FieldId(emitter, "sub", n);
            var trigger = s.Type == VfxSubEmitterType3D.Birth ? "birth" : "death";
            using (UI.BeginContainer(new ContainerStyle { Background = EditorStyle.Palette.Control, BorderRadius = EditorStyle.Control.BorderRadius, Padding = EdgeInsets.All(3), Height = Size.Fit }))
            using (UI.BeginColumn(new ContainerStyle { Spacing = 2, Height = Size.Fit }))
            {
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    using (UI.BeginFlex(0.4f))
                        UI.DropDown(id, () => new[] { "birth", "death" }.Select(w => PopupMenuItem.Item(Vfx3DFields.OptionLabel(w),
                            () => Queue(t => Vfx3DTextEdit.SetSubEmitter(t, emitter, index, w, s.Emitter)), isChecked: () => w == trigger)).ToArray(),
                            Vfx3DFields.OptionLabel(trigger));
                    using (UI.BeginFlex(0.6f))
                        UI.DropDown(id + 1, () => others.Select(n => PopupMenuItem.Item(n,
                            () => Queue(t => Vfx3DTextEdit.SetSubEmitter(t, emitter, index, trigger, n)), isChecked: () => n == s.Emitter)).ToArray(),
                            s.Emitter);
                    if (UI.Button(id + 14, EditorAssets.Sprites.IconDelete, SmallButton)) Queue(t => Vfx3DTextEdit.RemoveSubEmitter(t, emitter, index));
                }
                var inheritId = Vfx3DFields.FieldId(emitter, "sub", n, "inherit");
                Property("Inherit", s.Inherit != 0, inheritId, () =>
                {
                    using (UI.BeginRow(2))
                        for (var k = 0; k < Inherits.Length; k++)
                        {
                            var (word, flag) = Inherits[k];
                            var has = (s.Inherit & flag) != 0;
                            if (UI.Button(inheritId + 2 + k, Vfx3DFields.OptionLabel(word), SmallButton with { Width = Size.Fit, FontSize = EditorStyle.Text.Size - 1, Padding = EdgeInsets.LeftRight(3) }, isSelected: has))
                            {
                                var next = has ? s.Inherit & ~flag : s.Inherit | flag;
                                var words = Inherits.Where(x => (next & x.Flag) != 0).Select(x => x.Word).ToArray();
                                Queue(t => Vfx3DTextEdit.SetSubEmitterField(t, emitter, index, "inherit", words.Length == 0 ? null : string.Join(' ', words)));
                            }
                        }
                }, () => Queue(t => Vfx3DTextEdit.SetSubEmitterField(t, emitter, index, "inherit", null)));
                var probabilityId = Vfx3DFields.FieldId(emitter, "sub", n, "emitProbability");
                Property("Emit Probability", s.Probability != 1f, probabilityId, () =>
                {
                    var v = Vfx3DFields.Round(EditorInspector.FloatField(probabilityId, s.Probability, Document, step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.###"));
                    if (v != s.Probability) Document.Apply(Vfx3DTextEdit.SetSubEmitterField(Document.Text, emitter, index, "emitProbability", Vfx3DText.Number(v)));
                }, () => Queue(t => Vfx3DTextEdit.SetSubEmitterField(t, emitter, index, "emitProbability", null)));
            }
        }
    }

    // ---- what the editor can't read, and the file's errors ----

    // The chosen block's lines that aren't settings the editor knows, shown as they are (kept in
    // the file by every edit).
    private void UnreadUI(Vfx3DEmitterSource? e, string? module)
    {
        var entries = Vfx3DTextEdit.Parse(Document.Text);
        List<Vfx3DEntry>? lines;
        if (e == null) lines = entries.Where(x => !Is(x.Name, "version") && !Is(x.Name, "previewRadius") && !Is(x.Name, "emitter")).ToList();
        else
        {
            var path = module == null || module == "" ? Vfx3DTextEdit.EmitterPath(entries, e.Name) : Vfx3DTextEdit.ModulePath(entries, e.Name, module);
            if (path == null) return;
            var block = Vfx3DTextEdit.At(entries, path).Children ?? [];
            lines = module switch
            {
                null => [],
                "" => block.Where(x => Vfx3DVocabulary.Module(x.Name) == null && !Vfx3DVocabulary.Of(Vfx3DVocabulary.Emitter).Any(t => Is(t.Word, x.Name))).ToList(),
                Vfx3DVocabulary.Emission => block.Where(x => !Is(x.Name, "enabled") && !Is(x.Name, "burst") && !Vfx3DVocabulary.Of(module).Any(t => Is(t.Word, x.Name))).ToList(),
                Vfx3DVocabulary.SubEmitters => block.Where(x => !Is(x.Name, "enabled") && !Is(x.Name, "birth") && !Is(x.Name, "death")).ToList(),
                Vfx3DVocabulary.Collision => block.Where(x => !Is(x.Name, "enabled") && !Is(x.Name, "plane") && !Vfx3DVocabulary.Of(module).Any(t => Is(t.Word, x.Name))).ToList(),
                _ => block.Where(x => !Is(x.Name, "enabled") && !Vfx3DVocabulary.Of(module).Any(t => Is(t.Word, x.Name))).ToList(),
            };
        }
        if (lines.Count == 0) return;
        using (EditorInspector.BeginSection("NOT READ", EditorAssets.Sprites.IconInfo))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            UI.Text("Kept in the file as written; edit them in the text.", Wrapped(EditorStyle.Text.Secondary));
            foreach (var line in lines)
            {
                var text = Document.Text[line.Start..Math.Min(line.End, Document.Text.Length)].Split('\n')[0].TrimEnd('\r');
                if (text.Length > 60) text = text[..57] + "...";
                UI.Text($"{line.Line}:  {text}", EditorStyle.Text.Disabled);
            }
        }
    }

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void ErrorsUI()
    {
        var errors = Document.Errors;
        if (errors.Count == 0) return;
        using (EditorInspector.BeginSection($"ERRORS ({errors.Count})", EditorAssets.Sprites.IconInfo, isActive: true))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            UI.Text("The preview plays the last version without errors. Fix these in the text (Ctrl+T); the editor keeps it as it is.", Wrapped(EditorStyle.Text.Secondary));
            for (var i = 0; i < Math.Min(errors.Count, 12); i++)
                UI.Text($"line {errors[i].Line}:  {errors[i].Message}", Wrapped(EditorStyle.Text.Primary with { Color = EditorStyle.ErrorColor }));
            if (errors.Count > 12) UI.Text($"and {errors.Count - 12} more", EditorStyle.Text.Secondary);
        }
    }

    private void PreviewStatsUI()
    {
        using (EditorInspector.BeginSection("PREVIEW", EditorAssets.Sprites.IconPlay, defaultCollapsed: false))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            // Unity's Playback Time: typed or scrubbed, the preview pauses there.
            Property("Playback Time", true, WidgetIds.PlaybackTime, () =>
            {
                var t = EditorInspector.FloatField(WidgetIds.PlaybackTime, _age, null, step: 0.01f, fineStep: 0.001f, min: 0f, max: MaxSeek, format: "0.000");
                if (MathF.Abs(t - _age) > 0.0001f) Seek(t);
            }, null);
            // What a game plays it with (Play's strength), where the file has something that goes by it.
            if (Document.Source.ByStrength)
                Property("Strength", _strength != 1f, WidgetIds.Strength, () =>
                    SetStrength(EditorInspector.FloatField(WidgetIds.Strength, _strength, null, step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.##")),
                    () => SetStrength(1f));
            UI.Text($"Particles {_world.ParticleCount}   peak {_world.PeakParticles}", EditorStyle.Text.Secondary);
            UI.Text($"Emitters {_world.RunCount}   trails {_world.TrailCount}", EditorStyle.Text.Secondary);
            if (_world.Collisions > 0)
                UI.Text($"Collisions {_world.Collisions}", EditorStyle.Text.Secondary);
            // What was dropped, only the kinds that were (a pool or maxParticles full).
            var dropped = DroppedText();
            if (dropped.Length > 0)
                UI.Text("Dropped: " + dropped, Wrapped(EditorStyle.Text.Primary with { Color = EditorStyle.ErrorColor }));
        }
    }

    private string DroppedText()
    {
        var parts = new List<string>(4);
        if (_world.DroppedParticles > 0) parts.Add($"particles {_world.DroppedParticles}");
        if (_world.DroppedTrails > 0) parts.Add($"trails {_world.DroppedTrails}");
        if (_world.DroppedTrailStrips > 0) parts.Add($"trail draws {_world.DroppedTrailStrips}");
        if (_world.DroppedPlays > 0) parts.Add($"plays {_world.DroppedPlays}");
        return string.Join(", ", parts);
    }
}
