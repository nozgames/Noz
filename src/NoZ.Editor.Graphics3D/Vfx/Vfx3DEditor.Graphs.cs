//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The curve and gradient editors, opened under a field by clicking its thumbnail (as Unity's).
//
//    curve      drag a key in time and value (its tangents stay), the chosen key's tangent
//               handles to set its slopes; double-click adds a key; right-click a key for Unity's
//               key menu (Delete Key, Clamped Auto, Auto, Free Smooth, Flat, Broken, Left / Right /
//               Both Tangents > Free, Linear, Constant), the graph for Add Key; the chosen key's
//               time and value typed under the graph, the multiplier, and presets.
//    gradient   colour keys under the bar, alpha keys over it: drag, double-click to add,
//               right-click to take out; the chosen key's location and colour or alpha.
//
//  A drag is one undo step, recorded when the key is grabbed.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId Graph { get; }
        public static partial WidgetId GraphKeyTime { get; }
        public static partial WidgetId GraphKeyValue { get; }
        public static partial WidgetId GraphMultiplier { get; }
        public static partial WidgetId GraphPreset { get; }
        public static partial WidgetId GradientBar { get; }
        public static partial WidgetId GradientLocation { get; }
        public static partial WidgetId GradientColor { get; }
        public static partial WidgetId GradientAlpha { get; }
    }

    private readonly record struct GraphTarget(string Emitter, string Place, string Word, int Which);

    private const float GraphHeight = 140f, BarHeight = 22f, MarkerSize = 9f, KeyPick = 7f;
    private static readonly Color CurveColor = Color.FromRgb(0xE8564A), SecondCurveColor = Color.FromRgb(0x4AA8E8);

    private GraphTarget? _graph;
    private int _graphKey = -1, _graphCurve;
    private bool _graphAlpha, _dragging;
    // A tangent handle being dragged: -1 the in (left) side, 1 the out (right), 0 none.
    private int _dragHandle;
    // The chosen key's handles where they are drawn (graph units: time, value), if it has them.
    private Vector2? _handleIn, _handleOut;
    private (float Lo, float Hi) _graphView;
    private const float HandleLength = 34f, DragStart = 3f;
    // Where the press was and what the key was then: a drag moves it by the mouse's motion (a
    // click alone changes nothing), and records its undo step when it first moves.
    private Vector2 _pressMouse;
    private Vfx3DKey _pressKey;
    private bool _dragMoved;
    private Vfx3DValue? _dragValue;
    private readonly Camera _graphCamera = new() { FlipY = true };

    private bool IsOpen(string emitter, Vfx3DTerm term, int which) =>
        _graph is { } g && g.Emitter == emitter && g.Place == term.Place && g.Word == term.Word && g.Which == which;

    private void Open(string emitter, Vfx3DTerm term, int which)
    {
        if (IsOpen(emitter, term, which)) { _graph = null; return; }
        _graph = new GraphTarget(emitter, term.Place, term.Word, which);
        _graphKey = -1;
        _graphCurve = 0;
        _graphAlpha = false;
        _dragging = false;
    }

    // ---- thumbnails in the field ----

    private void CurveThumbUI(WidgetId id, string emitter, Vfx3DTerm term, Vfx3DValue value)
    {
        var open = IsOpen(emitter, term, 0);
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        var flags = ElementTree.GetWidgetFlags();
        ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
        ElementTree.BeginFill(EditorStyle.Palette.Control, EditorStyle.Control.BorderRadius,
            open || (flags & WidgetFlags.Hovered) != 0 ? 1f : 0f, open ? EditorStyle.Palette.Primary : EditorStyle.Palette.FocusRing);
        var a = value.CurveA;
        var b = value.Kind == Vfx3DValueKind.TwoCurves ? value.CurveB : null;
        var (min, max) = Vfx3DFields.GraphRange(a, b);
        UI.Scene(WidgetId.None, _graphCamera, () => DrawCurves(a, b, min, max, -1, thumb: true), new SceneStyle { SampleCount = 4 });
        ElementTree.EndTree();
        ElementTree.SetLastWidget(id);
        if ((flags & WidgetFlags.Pressed) != 0) Open(emitter, term, 0);
    }

    private void GradientThumbUI(WidgetId id, string emitter, Vfx3DTerm term, Vfx3DValue value, int which)
    {
        var open = IsOpen(emitter, term, which);
        var g = which == 0 ? value.GradientA : value.GradientB;
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        var flags = ElementTree.GetWidgetFlags();
        ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
        ElementTree.BeginFill(EditorStyle.Palette.Control, EditorStyle.Control.BorderRadius,
            open || (flags & WidgetFlags.Hovered) != 0 ? 1f : 0f, open ? EditorStyle.Palette.Primary : EditorStyle.Palette.FocusRing);
        ElementTree.BeginPadding(EdgeInsets.All(3));
        var random = value.Kind == Vfx3DValueKind.RandomColor;
        UI.Scene(WidgetId.None, _graphCamera, () => DrawGradientBar(g, 0f, 1f, random), new SceneStyle { SampleCount = 1 });
        ElementTree.EndTree();
        ElementTree.SetLastWidget(id);
        if ((flags & WidgetFlags.Pressed) != 0) Open(emitter, term, which);
    }

    // ---- the open editor, under its field ----

    private void GraphUI(string emitter, Vfx3DTerm term, Vfx3DValue value)
    {
        using (UI.BeginContainer(new ContainerStyle
        {
            Background = EditorStyle.Palette.Popup, BorderRadius = EditorStyle.Control.BorderRadius,
            Padding = EdgeInsets.All(6), Height = Size.Fit, Margin = EdgeInsets.Bottom(4),
        }))
        using (UI.BeginColumn(new ContainerStyle { Spacing = EditorStyle.Control.Spacing, Height = Size.Fit }))
        {
            if (value.Kind is Vfx3DValueKind.Curve or Vfx3DValueKind.TwoCurves) CurveEditorUI(emitter, term, value);
            else if (value.Kind is Vfx3DValueKind.Gradient or Vfx3DValueKind.TwoGradients or Vfx3DValueKind.RandomColor) GradientEditorUI(emitter, term, value);
            else _graph = null;
        }
    }

    // ---- curve editor ----

    private void CurveEditorUI(string emitter, Vfx3DTerm term, Vfx3DValue said)
    {
        var value = _dragging && _dragValue != null ? _dragValue : said;
        var curves = value.Kind == Vfx3DValueKind.TwoCurves ? new[] { value.CurveA!, value.CurveB! } : new[] { value.CurveA! };
        if (_graphCurve >= curves.Length) _graphCurve = 0;
        if (_graphKey >= curves[_graphCurve].Keys.Count) _graphKey = -1;
        var (min, max) = Vfx3DFields.GraphRange(curves);
        if (_dragging && _graphRange is { } held) (min, max) = held;     // the scale holds still while a key moves
        var pad = (max - min) * 0.08f;
        var lo = min - pad;
        var hi = max + pad;

        ElementTree.BeginTree();
        ElementTree.BeginWidget(WidgetIds.Graph);
        var flags = ElementTree.GetWidgetFlags();
        ElementTree.BeginSize(Size.Default, GraphHeight);
        ElementTree.BeginFill(EditorStyle.Palette.Canvas, EditorStyle.Control.BorderRadius);
        var b = curves.Length > 1 ? curves[1] : null;
        var chosenCurve = _graphCurve;
        var chosenKey = _graphKey;
        Handles(curves[_graphCurve], _graphKey, lo, hi);
        UI.Scene(WidgetId.None, _graphCamera, () => DrawCurves(curves[0], b, lo + pad, hi - pad, chosenKey, thumb: false, chosenCurve), new SceneStyle { SampleCount = 4 });
        ElementTree.EndTree();
        CurveInput(flags, emitter, term, said, lo, hi);

        // The chosen key, the multiplier, the presets.
        var curve = value.Kind == Vfx3DValueKind.TwoCurves && _graphCurve == 1 ? value.CurveB! : value.CurveA!;
        if (_graphKey >= 0 && _graphKey < curve.Keys.Count)
        {
            var key = curve.Keys[_graphKey];
            using (UI.BeginRow(EditorStyle.Control.Spacing))
            {
                UI.Text("Time", EditorStyle.Text.Secondary);
                float t, v;
                using (UI.BeginFlex()) t = EditorInspector.FloatField(WidgetIds.GraphKeyTime, key.Time, Document, step: 0.01f, fineStep: 0.001f, min: 0f, max: 1f, format: "0.###");
                UI.Text("Value", EditorStyle.Text.Secondary);
                using (UI.BeginFlex()) v = EditorInspector.FloatField(WidgetIds.GraphKeyValue, key.Value, Document, step: 0.05f, fineStep: 0.01f, format: "0.###");
                if (t != key.Time || v != key.Value)
                {
                    var copy = Vfx3DFields.Clone(said);
                    var c = _graphCurve == 1 ? copy.CurveB! : copy.CurveA!;
                    Vfx3DFields.MoveKey(c, _graphKey, t, v);
                    _graphKey = c.Keys.FindIndex(k => k.Time == Vfx3DFields.Round(Math.Clamp(t, 0f, 1f))) is var i && i >= 0 ? i : _graphKey;
                    Set(emitter, term, copy);
                }
            }
        }
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            UI.Text("Multiplier", EditorStyle.Text.Secondary);
            using (UI.BeginFlex())
            {
                var m = Vfx3DFields.Round(EditorInspector.FloatField(WidgetIds.GraphMultiplier, curve.Multiplier, Document, step: 0.1f, fineStep: 0.01f, format: "0.###"));
                if (m != curve.Multiplier)
                {
                    var copy = Vfx3DFields.Clone(said);
                    copy.CurveA!.Multiplier = m;
                    if (copy.CurveB != null) copy.CurveB.Multiplier = m;
                    Set(emitter, term, copy);
                }
            }
        }
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            for (var i = 0; i < Vfx3DFields.CurvePresets.Length; i++)
            {
                var name = Vfx3DFields.CurvePresets[i];
                if (PresetButton(WidgetIds.GraphPreset + i, Vfx3DFields.Preset(name)))
                {
                    var copy = Vfx3DFields.Clone(said);
                    var preset = Vfx3DFields.Preset(name, curve.Multiplier, min, max);   // fills the graph's range
                    if (_graphCurve == 1 && copy.CurveB != null) copy.CurveB = preset; else copy.CurveA = preset;
                    _graphKey = -1;
                    Commit(emitter, term, copy);
                }
            }
        }
    }

    // A preset: its curve drawn small (Unity's preset strip).
    private bool PresetButton(WidgetId id, Vfx3DCurve curve)
    {
        ElementTree.BeginFlex();
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        var flags = ElementTree.GetWidgetFlags();
        ElementTree.BeginSize(Size.Default, 22f);
        ElementTree.BeginFill((flags & WidgetFlags.Hovered) != 0 ? EditorStyle.Palette.Active : EditorStyle.Palette.Control, EditorStyle.Control.BorderRadius);
        ElementTree.BeginPadding(EdgeInsets.Symmetric(4, 5));
        UI.Scene(WidgetId.None, _graphCamera, () => DrawCurves(curve, null, 0f, 1f, -1, thumb: true), new SceneStyle { SampleCount = 4 });
        ElementTree.EndTree();
        ElementTree.EndFlex();
        ElementTree.SetLastWidget(id);
        return (flags & WidgetFlags.Pressed) != 0;
    }

    private (float, float)? _graphRange;

    // The chosen key's tangent handles: a fixed length on screen along its slopes (Unity's), none
    // for a Linear or Constant side or past an end.
    private void Handles(Vfx3DCurve curve, int key, float lo, float hi)
    {
        _handleIn = _handleOut = null;
        _graphView = (lo, hi);
        var rect = UI.GetElementWorldRect(WidgetIds.Graph);
        if (key < 0 || key >= curve.Keys.Count || rect.Width <= 0f || hi <= lo) return;
        var k = curve.Keys[key];
        var (sIn, sOut) = curve.Slopes(key);
        Vector2 End(float slope, float sign)
        {
            var d = new Vector2(rect.Width, -slope * rect.Height / (hi - lo));
            d = Vector2.Normalize(d) * HandleLength * sign;
            return new Vector2(k.Time + d.X / rect.Width, k.Value - d.Y / rect.Height * (hi - lo));
        }
        if (key > 0 && k.In is not (Vfx3DTangentMode.Linear or Vfx3DTangentMode.Constant) && float.IsFinite(sIn)) _handleIn = End(sIn, -1f);
        if (key < curve.Keys.Count - 1 && k.Out is not (Vfx3DTangentMode.Linear or Vfx3DTangentMode.Constant) && float.IsFinite(sOut)) _handleOut = End(sOut, 1f);
    }

    private void CurveInput(WidgetFlags flags, string emitter, Vfx3DTerm term, Vfx3DValue said, float lo, float hi)
    {
        var rect = UI.GetElementWorldRect(WidgetIds.Graph);
        if (rect.Width <= 0f) return;
        var mouse = UI.MouseWorldPosition;
        var time = (mouse.X - rect.X) / rect.Width;
        var level = hi - (mouse.Y - rect.Y) / rect.Height * (hi - lo);
        Vector2 Screen(float t, float v) => new(rect.X + t * rect.Width, rect.Y + (hi - v) / (hi - lo) * rect.Height);
        Vector2 Key(Vfx3DKey k) => Screen(k.Time, k.Value);

        // The key under the mouse, on either curve (the chosen curve first).
        (int Curve, int Key) Hit()
        {
            var curves = said.Kind == Vfx3DValueKind.TwoCurves ? new[] { said.CurveA!, said.CurveB! } : new[] { said.CurveA! };
            var best = (-1, -1);
            var bestDistance = KeyPick;
            for (var ci = 0; ci < curves.Length; ci++)
            {
                var c = (ci + _graphCurve) % curves.Length;
                for (var k = 0; k < curves[c].Keys.Count; k++)
                {
                    var d = Vector2.Distance(Key(curves[c].Keys[k]), mouse);
                    if (d < bestDistance) { bestDistance = d; best = (c, k); }
                }
            }
            return best;
        }

        // A handle of the chosen key under the mouse: -1 in, 1 out, 0 none.
        int HitHandle()
        {
            if (_handleOut is { } o && Vector2.Distance(Screen(o.X, o.Y), mouse) < KeyPick) return 1;
            if (_handleIn is { } i && Vector2.Distance(Screen(i.X, i.Y), mouse) < KeyPick) return -1;
            return 0;
        }

        Vfx3DCurve Chosen(Vfx3DValue v, int which) => which == 1 && v.CurveB != null ? v.CurveB : v.CurveA!;

        var hovered = (flags & WidgetFlags.Hovered) != 0;
        if (hovered && Input.WasButtonPressed(InputCode.MouseLeftDoubleClick))
        {
            var (hc, hk) = Hit();
            if (hk < 0 && HitHandle() == 0) AddKeyAt(emitter, term, said, time, level);
            else if (hk >= 0) { _graphCurve = hc; _graphKey = hk; }
            _dragging = false;
            _dragHandle = 0;
            return;
        }
        if ((flags & WidgetFlags.Pressed) != 0)
        {
            var handle = HitHandle();
            var (hc, hk) = handle != 0 ? (_graphCurve, _graphKey) : Hit();
            if (hk >= 0)
            {
                _graphCurve = hc;
                _graphKey = hk;
                _dragging = true;
                _dragMoved = false;
                _dragHandle = handle;
                _dragValue = Vfx3DFields.Clone(said);
                _graphRange = Vfx3DFields.GraphRange(said.CurveA, said.CurveB);
                _pressMouse = mouse;
                _pressKey = Chosen(said, hc).Keys[hk];
                UI.SetCapture(WidgetIds.Graph);
            }
            else _graphKey = -1;
        }
        if (hovered && !_dragging && Input.WasButtonReleased(InputCode.MouseRight))
        {
            var (hc, hk) = Hit();
            if (hk >= 0)
            {
                _graphCurve = hc;
                _graphKey = hk;
                KeyMenu(emitter, term, said, hc, hk);
            }
            else
            {
                var (t, v) = (time, level);
                UI.OpenPopupMenu(WidgetIds.Menu, [PopupMenuItem.Item("Add Key", () => AddKeyAt(emitter, term, said, t, v))], EditorStyle.ContextMenu.Style);
            }
        }
        if (!_dragging) return;
        if (!UI.HasCapture(WidgetIds.Graph) || !Input.IsButtonDownRaw(InputCode.MouseLeft))
        {
            _dragging = false;
            _dragHandle = 0;
            _dragValue = null;
            _graphRange = null;
            return;
        }
        if (!_dragMoved)
        {
            if (Vector2.Distance(mouse, _pressMouse) < DragStart) return;
            _dragMoved = true;
            Undo.Record(Document);
        }
        var drag = Vfx3DFields.Clone(said);
        var curve = Chosen(drag, _graphCurve);
        if (_graphKey < 0 || _graphKey >= curve.Keys.Count) return;
        if (_dragHandle != 0)
        {
            // The slope from the key to the mouse, the handle kept on its side of the key.
            var k = Key(curve.Keys[_graphKey]);
            var dt = (mouse.X - k.X) / rect.Width;
            var dv = -(mouse.Y - k.Y) / rect.Height * (hi - lo);
            dt = _dragHandle > 0 ? MathF.Max(dt, 1e-4f) : MathF.Min(dt, -1e-4f);
            Vfx3DFields.SetSlope(curve, _graphKey, _dragHandle < 0, dv / dt);
        }
        else
        {
            // Shift holds the time (only the value moves).
            var moved = mouse - _pressMouse;
            var t = Input.IsShiftDown() ? _pressKey.Time : _pressKey.Time + moved.X / rect.Width;
            Vfx3DFields.MoveKey(curve, _graphKey, t, _pressKey.Value - moved.Y / rect.Height * (hi - lo));
        }
        _dragValue = drag;
        Set(emitter, term, drag);
    }

    private void AddKeyAt(string emitter, Vfx3DTerm term, Vfx3DValue said, float time, float level)
    {
        var copy = Vfx3DFields.Clone(said);
        var c = _graphCurve == 1 && copy.CurveB != null ? copy.CurveB : copy.CurveA!;
        var at = Vfx3DFields.AddKey(c, time);
        if (at < 0) return;
        Vfx3DFields.MoveKey(c, at, time, level);
        _graphKey = at;
        Commit(emitter, term, copy);
    }

    // Unity's key menu: Delete Key; the key's mode; a side's (or both sides') tangent.
    private void KeyMenu(string emitter, Vfx3DTerm term, Vfx3DValue said, int which, int index)
    {
        var curve = which == 1 && said.CurveB != null ? said.CurveB : said.CurveA!;
        var key = curve.Keys[index];
        var mode = Vfx3DFields.ModeOf(key);
        void Change(Action<Vfx3DCurve> change)
        {
            var copy = Vfx3DFields.Clone(said);
            change(which == 1 && copy.CurveB != null ? copy.CurveB : copy.CurveA!);
            Commit(emitter, term, copy);
        }
        var items = new List<PopupMenuItem>
        {
            PopupMenuItem.Item("Delete Key", () =>
            {
                var copy = Vfx3DFields.Clone(said);
                if (!Vfx3DFields.RemoveKey(which == 1 && copy.CurveB != null ? copy.CurveB : copy.CurveA!, index)) return;
                _graphKey = -1;
                Commit(emitter, term, copy);
            }, enabled: () => curve.Keys.Count > 2),
            PopupMenuItem.Separator(),
        };
        for (var m = 0; m < Vfx3DFields.KeyModeLabels.Length; m++)
        {
            var km = (Vfx3DFields.KeyMode)m;
            items.Add(PopupMenuItem.Item(Vfx3DFields.KeyModeLabels[m], () => Change(c => Vfx3DFields.SetKeyMode(c, index, km)), isChecked: () => mode == km));
        }
        items.Add(PopupMenuItem.Separator());
        foreach (var (label, left, right) in new[] { ("Left Tangent", true, false), ("Right Tangent", false, true), ("Both Tangents", true, true) })
        {
            items.Add(PopupMenuItem.Submenu(label, showChecked: true));
            foreach (var side in Vfx3DFields.SideModes)
            {
                var checkedNow = key.Broken && (!left || key.In == side) && (!right || key.Out == side);
                items.Add(PopupMenuItem.Item(side.ToString(), () => Change(c => Vfx3DFields.SetSideMode(c, index, left, right, side)), level: 1, isChecked: () => checkedNow));
            }
        }
        UI.OpenPopupMenu(WidgetIds.Menu, items.ToArray(), EditorStyle.ContextMenu.Style,
            new PopupStyle { AnchorRect = new Rect(UI.ScreenToUI(Input.MousePosition), Vector2.Zero), ShowChecked = true, ClampToScreen = true });
    }

    // ---- gradient editor ----

    private void GradientEditorUI(string emitter, Vfx3DTerm term, Vfx3DValue said)
    {
        var which = _graph!.Value.Which;
        var said1 = which == 1 ? said.GradientB : said.GradientA;
        if (said1 == null) { _graph = null; return; }
        // As Unity's: colour keys and alpha keys apart. A gradient without an alpha block shows its
        // colour keys' alpha as alpha keys; editing one writes the block.
        var g = AlphaView(said1);
        var keys = _graphAlpha ? g.AlphaKeys.Count : g.ColorKeys.Count;
        if (_graphKey >= keys) _graphKey = -1;

        ElementTree.BeginTree();
        ElementTree.BeginWidget(WidgetIds.GradientBar);
        var flags = ElementTree.GetWidgetFlags();
        ElementTree.BeginSize(Size.Default, BarHeight + MarkerSize * 2 + 4);
        var key = _graphKey;
        var alpha = _graphAlpha;
        UI.Scene(WidgetId.None, _graphCamera, () => DrawGradientEditor(g, key, alpha, said.Kind == Vfx3DValueKind.RandomColor), new SceneStyle { SampleCount = 4 });
        ElementTree.EndTree();
        GradientInput(flags, emitter, term, said, which);

        if (_graphKey < 0)
        {
            UI.Text("Double-click over the bar for an alpha key, under it for a colour key; right-click one to take it out.", Wrapped(EditorStyle.Text.SecondarySmall));
            return;
        }
        var location = _graphAlpha ? g.AlphaKeys[_graphKey].Time : g.ColorKeys[_graphKey].Time;
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            UI.Text("Location", EditorStyle.Text.Secondary);
            using (UI.BeginFlex())
            {
                var l = Vfx3DFields.Round(EditorInspector.FloatField(WidgetIds.GradientLocation, location * 100f, Document, step: 1f, fineStep: 0.1f, min: 0f, max: 100f, format: "0.#") / 100f);
                if (l != location)
                {
                    var copy = Vfx3DFields.Clone(said);
                    var cg = which == 1 ? copy.GradientB! : copy.GradientA!;
                    _graphKey = _graphAlpha ? Vfx3DFields.MoveAlphaKey(cg, _graphKey, l) : Vfx3DFields.MoveColorKey(cg, _graphKey, l);
                    Set(emitter, term, copy);
                }
            }
            UI.Text("%", EditorStyle.Text.Secondary);
        }
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            if (_graphAlpha)
            {
                UI.Text("Alpha", EditorStyle.Text.Secondary);
                var a = g.AlphaKeys[_graphKey].Alpha;
                using (UI.BeginFlex())
                {
                    var v = Vfx3DFields.Round(EditorInspector.FloatField(WidgetIds.GradientAlpha, a, Document, step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.###"));
                    if (v != a)
                    {
                        var copy = Vfx3DFields.Clone(said);
                        var cg = which == 1 ? copy.GradientB! : copy.GradientA!;
                        Vfx3DFields.SplitAlpha(cg);
                        cg.AlphaKeys[_graphKey] = (cg.AlphaKeys[_graphKey].Time, v);
                        Set(emitter, term, copy);
                    }
                }
            }
            else
            {
                UI.Text("Color", EditorStyle.Text.Secondary);
                var c = g.ColorKeys[_graphKey].Color;
                using (UI.BeginFlex())
                {
                    // A colour key's colour only (its alpha is the alpha keys').
                    var picked = ColorSwatch(WidgetIds.GradientColor, c, alpha: false, additive: Additive(_graph!.Value.Emitter, _graph.Value.Place));
                    if (picked != c)
                    {
                        var copy = Vfx3DFields.Clone(said);
                        var cg = which == 1 ? copy.GradientB! : copy.GradientA!;
                        var w = cg.HasAlpha ? 1f : cg.ColorKeys[_graphKey].Color.W;
                        cg.ColorKeys[_graphKey] = (cg.ColorKeys[_graphKey].Time, picked with { W = w });
                        Set(emitter, term, copy);
                    }
                }
            }
        }
    }

    // The gradient with its alpha keys apart (a copy, when the file has no alpha block).
    private static Vfx3DGradient AlphaView(Vfx3DGradient g)
    {
        if (g.HasAlpha) return g;
        var view = Vfx3DFields.Clone(g)!;
        Vfx3DFields.SplitAlpha(view);
        return view;
    }

    private void GradientInput(WidgetFlags flags, string emitter, Vfx3DTerm term, Vfx3DValue said, int which)
    {
        var rect = UI.GetElementWorldRect(WidgetIds.GradientBar);
        if (rect.Width <= 0f) return;
        var g = AlphaView(which == 1 ? said.GradientB! : said.GradientA!);
        var mouse = UI.MouseWorldPosition;
        var inset = MarkerSize * 0.5f;
        var width = rect.Width - inset * 2f;
        var time = Math.Clamp((mouse.X - rect.X - inset) / width, 0f, 1f);
        var overBar = mouse.Y < rect.Y + MarkerSize + 2f + BarHeight * 0.5f;     // the upper half and the alpha strip

        (bool Alpha, int Key) Hit()
        {
            var best = (false, -1);
            var bestDistance = KeyPick;
            for (var k = 0; k < g.AlphaKeys.Count; k++)
            {
                var p = new Vector2(rect.X + inset + g.AlphaKeys[k].Time * width, rect.Y + MarkerSize * 0.5f);
                var d = Vector2.Distance(p, mouse);
                if (d < bestDistance) { bestDistance = d; best = (true, k); }
            }
            for (var k = 0; k < g.ColorKeys.Count; k++)
            {
                var p = new Vector2(rect.X + inset + g.ColorKeys[k].Time * width, rect.Bottom - MarkerSize * 0.5f);
                var d = Vector2.Distance(p, mouse);
                if (d < bestDistance) { bestDistance = d; best = (false, k); }
            }
            return best;
        }

        var hovered = (flags & WidgetFlags.Hovered) != 0;
        if (hovered && Input.WasButtonPressed(InputCode.MouseLeftDoubleClick))
        {
            var (_, hk) = Hit();
            if (hk < 0)
            {
                var copy = Vfx3DFields.Clone(said);
                var cg = which == 1 ? copy.GradientB! : copy.GradientA!;
                _graphAlpha = overBar;
                _graphKey = overBar ? Vfx3DFields.AddAlphaKey(cg, time) : Vfx3DFields.AddColorKey(cg, time);
                Commit(emitter, term, copy);
            }
            _dragging = false;
            return;
        }
        if ((flags & WidgetFlags.Pressed) != 0)
        {
            var (ha, hk) = Hit();
            _graphAlpha = hk >= 0 ? ha : overBar;
            _graphKey = hk;
            if (hk >= 0)
            {
                _dragging = true;
                _dragMoved = false;
                _pressMouse = mouse;
                UI.SetCapture(WidgetIds.GradientBar);
            }
        }
        if (hovered && Input.WasButtonReleased(InputCode.MouseRight))
        {
            var (ha, hk) = Hit();
            if (hk >= 0)
            {
                var copy = Vfx3DFields.Clone(said);
                var cg = which == 1 ? copy.GradientB! : copy.GradientA!;
                if (ha ? Vfx3DFields.RemoveAlphaKey(cg, hk) : Vfx3DFields.RemoveColorKey(cg, hk))
                {
                    _graphKey = -1;
                    Commit(emitter, term, copy);
                }
            }
        }
        if (!_dragging) return;
        if (!UI.HasCapture(WidgetIds.GradientBar) || !Input.IsButtonDownRaw(InputCode.MouseLeft)) { _dragging = false; return; }
        var drag = Vfx3DFields.Clone(said);
        var dg = which == 1 ? drag.GradientB! : drag.GradientA!;
        var current = _graphAlpha ? dg.AlphaKeys[_graphKey].Time : dg.ColorKeys[_graphKey].Time;
        if (!_dragMoved && Vector2.Distance(mouse, _pressMouse) < DragStart) return;
        if (MathF.Abs(Vfx3DFields.Round(time) - current) < 1e-4f) return;
        if (!_dragMoved) { _dragMoved = true; Undo.Record(Document); }
        _graphKey = _graphAlpha ? Vfx3DFields.MoveAlphaKey(dg, _graphKey, time) : Vfx3DFields.MoveColorKey(dg, _graphKey, time);
        Set(emitter, term, drag);
    }

    // ---- drawing (in the scene of a UI element: x 0..1 across, y up) ----

    private void BeginGraphScene(Rect extents)
    {
        _graphCamera.SetExtents(extents);
        _graphCamera.Update();
        Graphics.SetCamera(_graphCamera);
        Graphics.SetTransform(Matrix3x2.Identity);
        Graphics.SetTexture(Graphics.WhiteTexture);
        Graphics.SetShader(EditorAssets.Shaders.Texture);
        Graphics.SetBlendMode(BlendMode.Alpha);
    }

    private static float KeyValue(Vfx3DCurve c, float t)
    {
        var m = c.Multiplier;
        c.Multiplier = 1f;
        var v = c.Evaluate(t);
        c.Multiplier = m;
        return v;
    }

    private void DrawCurves(Vfx3DCurve? a, Vfx3DCurve? b, float min, float max, int chosenKey, bool thumb, int chosenCurve = 0)
    {
        var pad = (max - min) * (thumb ? 0.12f : 0.08f);
        var extents = Rect.FromMinMax(new Vector2(thumb ? -0.02f : 0f, min - pad), new Vector2(thumb ? 1.02f : 1f, max + pad));
        BeginGraphScene(extents);
        var graph = UI.GetElementWorldRect(WidgetIds.Graph);
        var px = new Vector2(extents.Width, extents.Height) / (thumb ? new Vector2(120f, EditorStyle.Control.Height) : new Vector2(graph.Width > 0 ? graph.Width : 260f, GraphHeight));

        // Lines at 0 and 1 (and the quarters, in the editor).
        if (!thumb)
        {
            for (var i = 1; i < 4; i++) Line(new Vector2(i * 0.25f, extents.Y), new Vector2(i * 0.25f, extents.Bottom), 1f, EditorStyle.Palette.Separator, px);
            Line(new Vector2(0, 0), new Vector2(1, 0), 1f, EditorStyle.Palette.Active, px);
            if (max >= 1f) Line(new Vector2(0, 1), new Vector2(1, 1), 1f, EditorStyle.Palette.Separator, px);
        }
        if (a != null && b != null)
        {
            // Between two curves: the band a particle's value is picked from.
            Graphics.SetColor(SecondCurveColor.WithAlpha(0.18f));
            const int Bands = 48;
            for (var i = 0; i < Bands; i++)
            {
                float t0 = i / (float)Bands, t1 = (i + 1) / (float)Bands;
                Graphics.Draw(new Vector2(t0, KeyValue(a, t0)), new Vector2(t0, KeyValue(b, t0)), new Vector2(t1, KeyValue(b, t1)), new Vector2(t1, KeyValue(a, t1)));
            }
        }
        if (b != null) Polyline(b, thumb ? 1.5f : 2f, SecondCurveColor, px);
        if (a != null) Polyline(a, thumb ? 1.5f : 2f, CurveColor, px);
        if (thumb) return;
        for (var ci = 0; ci < 2; ci++)
        {
            var c = ci == 0 ? a : b;
            if (c == null) continue;
            for (var k = 0; k < c.Keys.Count; k++)
            {
                var chosen = ci == chosenCurve && k == chosenKey;
                var p = new Vector2(c.Keys[k].Time, c.Keys[k].Value);
                if (chosen)
                    foreach (var handle in new[] { _handleIn, _handleOut })
                        if (handle is { } h)
                        {
                            Line(p, h, 1f, EditorStyle.Palette.Content.WithAlpha(0.7f), px);
                            Disc(h, 3.5f, EditorStyle.Palette.Content, px);
                        }
                Square(p, chosen ? 9f : 7f, EditorStyle.Palette.Popup, px);
                Square(p, chosen ? 7f : 5f, chosen ? EditorStyle.Palette.Content : ci == 0 ? CurveColor : SecondCurveColor, px);
            }
        }
    }

    private static void Disc(Vector2 center, float radius, Color color, Vector2 px)
    {
        Graphics.SetColor(color);
        const int Sides = 10;
        for (var i = 0; i < Sides; i++)
        {
            var a0 = i * MathF.Tau / Sides;
            var a1 = (i + 1) * MathF.Tau / Sides;
            Graphics.Draw(center, center, center + new Vector2(MathF.Cos(a0) * radius * px.X, MathF.Sin(a0) * radius * px.Y), center + new Vector2(MathF.Cos(a1) * radius * px.X, MathF.Sin(a1) * radius * px.Y));
        }
    }

    private void DrawGradientBar(Vfx3DGradient? g, float y0, float y1, bool random)
    {
        BeginGraphScene(Rect.FromMinMax(new Vector2(0, 0), new Vector2(1, 1)));
        if (g == null) return;
        Checker(0f, 1f, y0, y1, 8);
        GradientQuads(g, 0f, 1f, y0, y1, random);
    }

    private void DrawGradientEditor(Vfx3DGradient g, int chosenKey, bool chosenAlpha, bool random)
    {
        // Units: x 0..1 is the bar (markers hang half a marker outside), y in UI units, up.
        var rect = UI.GetElementWorldRect(WidgetIds.GradientBar);
        var width = rect.Width > 0 ? rect.Width : 260f;
        var height = BarHeight + MarkerSize * 2 + 4;
        var inset = MarkerSize * 0.5f / (width - MarkerSize);
        BeginGraphScene(Rect.FromMinMax(new Vector2(-inset, 0), new Vector2(1 + inset, height)));
        var px = new Vector2((1 + inset * 2) / width, 1f);
        var barBottom = MarkerSize + 2f;
        var barTop = barBottom + BarHeight;
        // Top half: colour with alpha over a checker; bottom half: the colour alone.
        var middle = (barBottom + barTop) * 0.5f;
        Checker(0f, 1f, middle, barTop, 16);
        GradientQuads(g, 0f, 1f, middle, barTop, random);
        GradientQuads(g, 0f, 1f, barBottom, middle, random, opaque: true);

        for (var k = 0; k < g.AlphaKeys.Count; k++)
        {
            var (t, alpha) = g.AlphaKeys[k];
            Marker(t, barTop + 2f + MarkerSize * 0.5f, new Color(alpha, alpha, alpha, 1f), chosenAlpha && k == chosenKey, px);
        }
        for (var k = 0; k < g.ColorKeys.Count; k++)
        {
            var (t, c) = g.ColorKeys[k];
            Marker(t, MarkerSize * 0.5f, Display(c with { W = 1f }), !chosenAlpha && k == chosenKey, px);
        }
    }

    private void Marker(float t, float y, Color color, bool chosen, Vector2 px)
    {
        var size = MarkerSize;
        Graphics.SetColor(chosen ? EditorStyle.Palette.Content : EditorStyle.Palette.Popup);
        Graphics.Draw(new Rect(t - size * 0.5f * px.X, y - size * 0.5f, size * px.X, size));
        Graphics.SetColor(color);
        Graphics.Draw(new Rect(t - (size * 0.5f - 1.5f) * px.X, y - size * 0.5f + 1.5f, (size - 3f) * px.X, size - 3f));
    }

    private static Color Display(Vector4 c) => new(Math.Clamp(c.X, 0f, 1f), Math.Clamp(c.Y, 0f, 1f), Math.Clamp(c.Z, 0f, 1f), Math.Clamp(c.W, 0f, 1f));

    private static void GradientQuads(Vfx3DGradient g, float x0, float x1, float y0, float y1, bool random, bool opaque = false)
    {
        const int Pieces = 48;
        for (var i = 0; i < Pieces; i++)
        {
            var t = (i + 0.5f) / Pieces;
            var c = g.Evaluate(random ? MathF.Floor(t * 12f) / 12f : t);
            if (opaque) c.W = 1f;
            Graphics.SetColor(Display(c));
            Graphics.Draw(new Rect(x0 + (x1 - x0) * i / Pieces, y0, (x1 - x0) / Pieces + 0.0005f, y1 - y0));
        }
    }

    private static void Checker(float x0, float x1, float y0, float y1, int across)
    {
        var w = (x1 - x0) / across;
        var rows = 2;
        var h = (y1 - y0) / rows;
        for (var r = 0; r < rows; r++)
            for (var i = 0; i < across; i++)
            {
                Graphics.SetColor((i + r) % 2 == 0 ? Color.FromRgb(0x9A9A9A) : Color.FromRgb(0x6A6A6A));
                Graphics.Draw(new Rect(x0 + i * w, y0 + r * h, w, h));
            }
    }

    private static void Polyline(Vfx3DCurve c, float width, Color color, Vector2 px)
    {
        const int Pieces = 64;
        Graphics.SetColor(color);
        var prev = new Vector2(0f, KeyValue(c, 0f));
        for (var i = 1; i <= Pieces; i++)
        {
            var t = i / (float)Pieces;
            var p = new Vector2(t, KeyValue(c, t));
            Segment(prev, p, width, px);
            prev = p;
        }
    }

    private static void Line(Vector2 a, Vector2 b, float width, Color color, Vector2 px)
    {
        Graphics.SetColor(color);
        Segment(a, b, width, px);
    }

    private static void Segment(Vector2 a, Vector2 b, float width, Vector2 px)
    {
        // Width in pixels whatever the graph's scale: work in pixels, back to graph units.
        var d = new Vector2((b.X - a.X) / px.X, (b.Y - a.Y) / px.Y);
        var len = d.Length();
        if (len < 1e-4f) return;
        var n = new Vector2(-d.Y, d.X) / len * (width * 0.5f);
        var o = new Vector2(n.X * px.X, n.Y * px.Y);
        Graphics.Draw(a - o, a + o, b + o, b - o);
    }

    private static void Square(Vector2 center, float size, Color color, Vector2 px)
    {
        Graphics.SetColor(color);
        Graphics.Draw(new Rect(center.X - size * 0.5f * px.X, center.Y - size * 0.5f * px.Y, size * px.X, size * px.Y));
    }
}
