//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The paint brush's radius or strength set with the mouse, Blender's radial control (its F /
//  Shift+F): B for the radius, Shift+B for the strength, in UV paint (4) and weight paint (5).
//  In UV paint with the Hard, Face or Fill tool (MeshEditor.Tools.cs) Shift+B sets Position, the
//  tone Hard paints toward and Face and Fill paint at, instead (the colour it gives is what
//  matters there): the same circle as the strength's (its radius a share of 200 px), filled with
//  the chosen gradient's colour at the value, a thin strip of the gradient along the radius to the
//  right as the scale, and the value as a number beside the rim (MeshEditor.Paint.cs draws the
//  number as UI, LabelAt); without a gradient the colours go black to white (the tone).
//
//    start       a ring is drawn with its centre left of the cursor, the cursor on its rim: the
//                radius as it is (Radius), or the strength as a share of a 200 px ring
//                (Strength; a faint ring marks 1). The cursor stays where it was pressed.
//    drag        the value follows how far right of the centre the cursor is, live (the brush
//                paints with it at once): left smaller, right larger, down to 0 at the centre
//                and past it (not the distance, which turned back up past the centre and could
//                not go below the cursor's height off it); Shift: a tenth as fast (fine),
//                Ctrl: snapped (5 px, 0.05). The toolbar shows the value.
//    end         a left click, Enter or Space keeps it; a right click or Escape puts back the
//                value it started with. Leaving the paint mode cancels it too. The view still
//                navigates (a modal tool, View3D.Modal.cs).
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal enum MeshBrushControlKind { Radius, Strength, Position }

internal sealed class MeshBrushControl : IView3DModal
{
    public const float StrengthRing = 200f;
    private const int Segments = 64;
    private const int StripSegments = 48;
    private const float ScaleHeight = 5f;     // Position's gradient strip along the radius
    private const float DiscAlpha = 1f;       // opaque: the colour exactly as the faces get it
    private const float LabelGap = 12f;       // Position's number: right of the rim, above the scale
    private static readonly Color RingColor = new(1f, 1f, 1f, 0.9f);
    private static readonly Color RingShadow = new(0f, 0f, 0f, 0.55f);
    private static readonly Color GuideColor = new(1f, 1f, 1f, 0.3f);

    private readonly View3D _view;
    private readonly Func<bool> _alive;
    private Func<float> _get = () => 0f;
    private Action<float> _set = _ => { };
    private MeshBrushControlKind _kind;
    // Position's colour at a tone on the chosen gradient (null: none chosen, the tone's grey).
    private Func<float, Color?> _colourAt = _ => null;
    private string _what = "";
    private Vector2 _center;
    private float _start, _distance, _lastDistance;

    public MeshBrushControl(View3D view, Func<bool> alive)
    {
        _view = view;
        _alive = alive;
    }

    public bool IsActive => _view.Modal == this;
    public MeshBrushControlKind Kind => _kind;
    public string Last { get; private set; } = "none";

    // Starts it at the cursor (false: a transform or another tool is running).
    // colourAt and what: Position's colour at a tone and the gradient's name (the header's).
    public bool Begin(MeshBrushControlKind kind, Func<float> get, Action<float> set, Vector2 at,
        Func<float, Color?>? colourAt = null, string what = "")
    {
        if (!_view.BeginModal(this)) return false;
        _kind = kind;
        _get = get;
        _set = set;
        _colourAt = colourAt ?? (_ => null);
        _what = what;
        _start = get();
        _distance = _lastDistance = kind == MeshBrushControlKind.Radius ? _start : _start * StrengthRing;
        _center = at - new Vector2(_distance, 0f);
        return true;
    }

    // The cursor at `at` (window-free: view pixels), with the modifiers as given: the value
    // follows its offset right of the centre (left of it: the least).
    public void MoveTo(Vector2 at, bool fine, bool snap)
    {
        var distance = at.X - _center.X;
        _distance += (distance - _lastDistance) * (fine ? 0.1f : 1f);
        _lastDistance = distance;
        _distance = MathF.Max(0f, _distance);
        _set(Value(snap));
    }

    private float Value(bool snap)
    {
        if (_kind == MeshBrushControlKind.Radius)
        {
            var radius = snap ? MathF.Round(_distance / 5f) * 5f : _distance;
            return Math.Clamp(radius, MeshEditor.MinBrushRadius, MeshEditor.MaxBrushRadius);
        }
        var strength = _distance / StrengthRing;
        if (snap) strength = MathF.Round(strength / 0.05f) * 0.05f;
        return Math.Clamp(strength, 0f, 1f);
    }

    public void Confirm()
    {
        if (!IsActive) return;
        _view.EndModal(this);
        Last = $"{Name} {Text(_get())}";
    }

    public void Cancel()
    {
        if (!IsActive) return;
        _view.EndModal(this);
        Restore();
    }

    private void Restore()
    {
        _set(_start);
        Last = $"{Name} cancelled ({Text(_start)})";
    }

    public static string KindName(MeshBrushControlKind kind) => kind switch
    {
        MeshBrushControlKind.Radius => "radius",
        MeshBrushControlKind.Position => "position",
        _ => "strength",
    };

    private string Name => KindName(_kind);

    // Where the value's number goes (view pixels: beside Position's circle, right of its rim and
    // above the scale), null for the others.
    public Vector2? LabelAt => IsActive && _kind == MeshBrushControlKind.Position
        ? new Vector2(_center.X + _get() * StrengthRing + LabelGap + 20f, _center.Y - 6f) : null;

    public string ValueText => Text(_get());

    private string Text(float value) => _kind == MeshBrushControlKind.Radius
        ? value.ToString("0", CultureInfo.InvariantCulture) + " px"
        : value.ToString("0.00", CultureInfo.InvariantCulture);

    // ---- IView3DModal ----

    string IView3DModal.HeaderText => _kind == MeshBrushControlKind.Position
        ? $"Brush position {Text(_get())}{(_what.Length > 0 ? " on " + _what : " (no gradient chosen)")}   (Shift fine, Ctrl snap, Esc cancels)"
        : $"Brush {Name} {Text(_get())}   (Shift fine, Ctrl snap, Esc cancels)";

    void IView3DModal.UpdateModal()
    {
        if (!_alive())
        {
            Cancel();
            return;
        }
        var shift = Input.IsShiftDown(InputScope.All);
        var ctrl = Input.IsCtrlDown(InputScope.All);
        MoveTo(_view.MouseViewPixels, shift, ctrl);
        _view.ModalPresses(Press);
    }

    private void Press(InputCode code)
    {
        switch (code)
        {
            case InputCode.MouseLeft or InputCode.KeyEnter or InputCode.KeySpace:
                Confirm();
                break;
            case InputCode.MouseRight or InputCode.KeyEscape:
                Cancel();
                break;
        }
    }

    void IView3DModal.DrawModal()
    {
        var pixel = MathF.Max(1f, View3D.PixelSize);
        var value = _get();
        if (_kind == MeshBrushControlKind.Position)
        {
            DrawPosition(value, pixel);
            return;
        }
        if (_kind == MeshBrushControlKind.Strength)
        {
            Ring(StrengthRing, pixel, GuideColor, shadow: false);
            Ring(value * StrengthRing, pixel, RingColor, shadow: true);
        }
        else
            Ring(value, pixel, RingColor, shadow: true);
        // The centre: a small cross.
        var arm = 4f * pixel;
        _view.DrawPixelLine(_center - new Vector2(arm, 0f), _center + new Vector2(arm, 0f), pixel, RingColor);
        _view.DrawPixelLine(_center - new Vector2(0f, arm), _center + new Vector2(0f, arm), pixel, RingColor);
    }

    // Position: the strength's circle, filled with the gradient's colour at the value (the colour
    // the faces get), its rim white; a faint ring marks 1, and a thin strip of the gradient along
    // the radius to the right is the scale (the rim crosses it at the value, the cursor there).
    private void DrawPosition(float value, float pixel)
    {
        var radius = value * StrengthRing;
        Ring(StrengthRing, pixel, GuideColor, shadow: false);
        // The disc: rows across it, a little over each other.
        if (radius >= 1f)
        {
            var colour = Colour(value).WithAlpha(DiscAlpha);
            var step = 2f * pixel;
            for (var y = -radius + step * 0.5f; y < radius; y += step)
            {
                var half = MathF.Sqrt(MathF.Max(0f, radius * radius - y * y));
                if (half < 0.5f) continue;
                _view.DrawPixelLine(_center + new Vector2(-half, y), _center + new Vector2(half, y), step + 0.5f * pixel, colour);
            }
        }
        // The scale: the gradient from the centre (0) to the faint ring (1), outlined.
        var height = ScaleHeight * pixel;
        var shadow = pixel;
        _view.DrawPixelLine(_center - new Vector2(shadow, 0f), _center + new Vector2(StrengthRing + shadow, 0f), height + 2f * shadow, RingShadow);
        for (var i = 0; i < StripSegments; i++)
        {
            var t0 = (float)i / StripSegments;
            var t1 = (float)(i + 1) / StripSegments;
            _view.DrawPixelLine(_center + new Vector2(t0 * StrengthRing, 0f), _center + new Vector2(t1 * StrengthRing + 0.5f, 0f), height, Colour((t0 + t1) * 0.5f));
        }
        Ring(radius, pixel, RingColor, shadow: true);
    }

    private Color Colour(float t) => _colourAt(Math.Clamp(t, 0f, 1f)) is { } colour ? colour.WithAlpha(1f) : new Color(t, t, t, 1f);

    private void Ring(float radius, float pixel, Color color, bool shadow)
    {
        if (radius < 1f) return;
        for (var pass = shadow ? 0 : 1; pass < 2; pass++)
        {
            var r = radius + (pass == 0 ? pixel : 0f);
            var previous = _center + new Vector2(r, 0f);
            for (var i = 1; i <= Segments; i++)
            {
                var angle = i * MathF.Tau / Segments;
                var next = _center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
                _view.DrawPixelLine(previous, next, pass == 0 ? 3f * pixel : pixel, pass == 0 ? RingShadow : color);
                previous = next;
            }
        }
    }

    // Ended from outside (another tool, the view going away): the value it started with.
    void IView3DModal.CancelModal() => Restore();
}
