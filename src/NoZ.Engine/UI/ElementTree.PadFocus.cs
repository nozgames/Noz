//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Moving through a screen with a gamepad (docs/PadFocus.md). While the application
//  turns it on (PadFocusEnabled: a menu is open and the pad is the device in use), one widget
//  has the pad's focus: it shows as hovered (its own hover style is the visible focus, growing if
//  the style does, and its hover tick plays), A presses it as a click would (and is used up, so the
//  press reaches no one else), and the mouse is left out. The d-pad or the left stick moves the
//  focus to the nearest widget that way on screen (PadNavigation.Next), repeating while held, faster
//  after a while; a new press past the last one up or down goes round to the other end. On a slider,
//  or a widget that asks for it (TakePadSide), left and right change its value instead; the right
//  stick scrolls the list the focus is in, and a focus moved out of a list's view scrolls it in. The
//  targets are the interactive widgets drawn last frame that hold no other widget (a card's button,
//  not the card around it), that aren't disabled, are on screen, and are in the open popup when
//  there is one.
//
//  Where the focus starts and comes back to: a screen says each frame who it is, which widget is its
//  first, and how deep under the first screen it is (PadScreen). A screen newly opened starts on its
//  first widget; gone back to, on the one it was left from. A focus whose widget is gone moves to the
//  nearest there is.
//
//  The arrow keys and Enter do the same where the application says so (PadFocusKeys). Nothing here
//  allocates.
//

using System.Numerics;

namespace NoZ;

public static unsafe partial class ElementTree
{
    public const int MaxPadTargets = 256;
    public const float PadFirstWait = 0.5f;         // s: longer than a menu slides in, too short to be missed
    public const float PadRepeatDelay = 0.35f;
    public const float PadRepeatInterval = 0.11f;
    public const float PadRepeatFastAfter = 1.2f;   // held this long the focus runs
    public const float PadRepeatFast = 0.055f;
    public const float PadSliderInterval = 0.05f;   // a held slider moves this often
    public const float PadSliderSlow = 0.3f;        // ... at first so much of its range a second
    public const float PadSliderFast = 1.2f;        // ... and so much once held PadRepeatFastAfter
    public const int MaxPadScreens = 8;
    public const float PadScrollSpeed = 1100f;      // UI units a second at full right stick
    public const float PadStickNav = 0.5f;          // the left stick past this moves the focus

    private static readonly WidgetId[] _padIds = new WidgetId[MaxPadTargets];
    private static readonly Rect[] _padRects = new Rect[MaxPadTargets];
    private static readonly ushort[] _padElements = new ushort[MaxPadTargets];
    private static readonly bool[] _padSlider = new bool[MaxPadTargets];
    private static int _padCount;
    private static WidgetId _padHovered;
    private static Rect _padLastRect;
    private static readonly WidgetId[] _padScreens = new WidgetId[MaxPadScreens];
    private static readonly WidgetId[] _padScreenFocus = new WidgetId[MaxPadScreens];
    private static bool _padInTurn;
    private static int _padScreenCount;                 // the open one and those under it
    private static WidgetId _padScreen, _padScreenFirst;
    private static int _padScreenDepth = -1;            // what this frame's drawing said, -1 nothing
    internal static int PadScreenDepth => _padScreenDepth;
    private static readonly WidgetId[] _padSides = new WidgetId[MaxPadTargets];
    private static int _padSideCount;
    private static WidgetId _padAdjustId;
    private static int _padAdjust;
    private static float _padAdjustShare;
    private static int _padHeldDir = -1;
    private static bool _padFirstOutside;       // the widget the screen starts on is drawn, outside the window
    private static float _padFirstWaited;       // s, for it to come in
    private static float _padHeldTime, _padNextRepeat;

    // Set by the application each frame (before UI.ProcessInput reads it: last frame's value).
    public static bool PadFocusEnabled { get; set; }
    // The arrow keys move the focus too, and Enter presses it. Where it starts from: StartPadFocus.
    public static bool PadFocusKeys { get; set; }
    // Whether the left stick moves the focus as the d-pad does (off for a screen that shows the sticks).
    public static bool PadStickMoves { get; set; } = true;
    // The focus shows, and neither moves nor presses: the application waits for any button of the pad. The mouse presses
    // nothing either, also while PadFocusEnabled is off.
    public static bool PadFocusHeld { get; set; }
    public static WidgetId PadFocusId { get; private set; }
    public static int PadMoves { get; private set; }
    public static int PadAccepts { get; private set; }
    public static int PadTargetCount => _padCount;
    public static WidgetId PadTargetId(int i) => _padIds[i];
    public static Rect PadTargetRect(int i) => _padRects[i];
    public static bool PadTargetIsSlider(int i) => _padSlider[i];

    // The screen being drawn, each frame: any id of its own, the widget the focus starts on, and how
    // many screens it was opened from (0: the first). Where the focus was on those is kept, and it is
    // back there when they are. inTurn: left and right go through all its widgets in the order they are
    // drawn in, from row to row and from the last to the first.
    public static void PadScreen(WidgetId screen, WidgetId first, int depth = 0, bool inTurn = false)
    {
        _padInTurn = inTurn;
        _padScreen = screen;
        _padScreenFirst = first;
        _padScreenDepth = Math.Min(depth, MaxPadScreens - 1);
    }

    // While the mouse is in use: where the focus shall be when it comes on.
    public static void StartPadFocus(WidgetId id)
    {
        if (!PadFocusEnabled) PadFocusId = id;
    }

    public static bool IsPadFocused(WidgetId id) => PadFocusEnabled && id != WidgetId.None && PadFocusId == id;

    // A slider asks whether the pad moved it this frame: -1, +1, or 0. share: at least so much of
    // its range (0 for a press: one step of its own).
    internal static int TakePadAdjust(WidgetId id, out float share)
    {
        share = 0f;
        if (_padAdjustId != id || _padAdjust == 0) return 0;
        var d = _padAdjust;
        share = _padAdjustShare;
        _padAdjust = 0;
        _padAdjustId = WidgetId.None;
        return d;
    }

    // A widget whose value left and right change (a choice): asked each frame as it is drawn, it
    // keeps them for itself from the next frame on. -1, +1, or 0. share: as a slider's (TakePadAdjust).
    public static int TakePadSide(WidgetId id) => TakePadSide(id, out _);

    public static int TakePadSide(WidgetId id, out float share)
    {
        if (_padSideCount < MaxPadTargets) _padSides[_padSideCount++] = id;
        return TakePadAdjust(id, out share);
    }

    // Was this button of the pad pressed on the focused widget (X: put it back). The press is used up.
    public static bool TakePadPress(WidgetId id, InputCode button)
    {
        if (PadFocusHeld || !IsPadFocused(id) || !Input.WasButtonPressed(button)) return false;
        Input.ConsumeButton(button);
        return true;
    }

    private static void CollectPadTargets()
    {
        _padCount = 0;
        _padFirstOutside = false;
        if (_elements.Length < 2) return;
        CollectPadTargets(0);
    }

    // True when the subtree holds a widget.
    private static bool CollectPadTargets(int index)
    {
        ref var e = ref GetElement(index);
        var holds = false;
        var child = (int)e.FirstChild;
        for (var i = 0; i < e.ChildCount; i++)
        {
            holds |= CollectPadTargets(child);
            child = GetElement(child).NextSibling;
        }

        if (e.Type != ElementType.Widget) return holds;
        if (holds || !e.Data.Widget.IsInteractive || _padCount >= MaxPadTargets) return true;

        var id = e.Data.Widget.Id;
        if (!_widgets.ContainsKey(id)) return true;
        if ((GetWidgetState(id).Flags & WidgetFlags.Disabled) != 0) return true;
        if (_activePopupCount > 0 && !IsInsidePopup(e.Index)) return true;
        if (IsInsideNonInteractivePopup(e.Index)) return true;

        var first = e.ChildCount > 0 ? GetElement(e.FirstChild).Type : ElementType.Widget;
        if (first == ElementType.Scroll) return true;       // a list itself, not something in it

        var rect = WorldRect(ref e);
        if (rect.Width < 1f || rect.Height < 1f) return true;
        if (rect.Right < 0f || rect.Bottom < 0f || rect.X > ScreenSize.X || rect.Y > ScreenSize.Y)
        {
            _padFirstOutside |= id == _padScreenFirst;
            return true;
        }

        _padIds[_padCount] = id;
        _padRects[_padCount] = rect;
        _padElements[_padCount] = e.Index;
        _padSlider[_padCount] = first == ElementType.Track || _padSides.AsSpan(0, _padSideCount).Contains(id);
        _padCount++;
        return true;
    }

    // The ring round the focus, drawn over everything (a selected option's own style can hide its
    // hover; the ring always shows where the focus is). Its look is the application's.
    public static Color PadFocusRingColor { get; set; } = new(1f, 1f, 1f, 0.9f);
    public static float PadFocusRingWidth { get; set; } = 3f;
    public static float PadFocusRingRadius { get; set; } = 10f;
    public static float PadFocusRingMargin { get; set; } = 4f;

    private static void DrawPadFocusRing()
    {
        if (!PadFocusEnabled || PadFocusId == WidgetId.None || !Input.IsGamePad) return;
        var index = FindWidgetElement(0, PadFocusId);
        if (index < 0) return;
        ref var e = ref GetElement(index);
        var m = PadFocusRingMargin;
        var r = new Rect(e.Rect.X - m, e.Rect.Y - m, e.Rect.Width + 2f * m, e.Rect.Height + 2f * m);
        _drawSortGroup++;
        Graphics.SetSortGroup(_drawSortGroup);
        Graphics.ClearScissor();
        DrawTexturedRect(r, e.Transform, null, new Rect(0, 0, 1, 1), Color.Transparent,
            PadFocusRingRadius + m, PadFocusRingWidth, PadFocusRingColor);
    }

    private static int FindWidgetElement(int index, WidgetId id)
    {
        ref var e = ref GetElement(index);
        if (e.Type == ElementType.Widget && e.Data.Widget.Id == id) return index;
        var child = (int)e.FirstChild;
        for (var i = 0; i < e.ChildCount; i++)
        {
            var found = FindWidgetElement(child, id);
            if (found >= 0) return found;
            child = GetElement(child).NextSibling;
        }
        return -1;
    }

    private static Rect WorldRect(ref Element e)
    {
        var a = Vector2.Transform(e.Rect.Position, e.Transform);
        var b = Vector2.Transform(e.Rect.Position + e.Rect.Size, e.Transform);
        return new Rect(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y));
    }

    private static int PadIndexOf(WidgetId id)
    {
        if (id == WidgetId.None) return -1;
        for (var i = 0; i < _padCount; i++)
            if (_padIds[i] == id) return i;
        return -1;
    }

    // Which way the pad asks to move this frame: 0 up, 1 down, 2 left, 3 right, -1 none; held, it
    // repeats after PadRepeatDelay every PadRepeatInterval.
    private static int PadHeldDirection()
    {
        if (Input.IsButtonDownRaw(InputCode.GamepadDpadUp)) return 0;
        if (Input.IsButtonDownRaw(InputCode.GamepadDpadDown)) return 1;
        if (Input.IsButtonDownRaw(InputCode.GamepadDpadLeft)) return 2;
        if (Input.IsButtonDownRaw(InputCode.GamepadDpadRight)) return 3;
        if (PadFocusKeys)
        {
            if (Input.IsButtonDownRaw(InputCode.KeyUp)) return 0;
            if (Input.IsButtonDownRaw(InputCode.KeyDown)) return 1;
            if (Input.IsButtonDownRaw(InputCode.KeyLeft)) return 2;
            if (Input.IsButtonDownRaw(InputCode.KeyRight)) return 3;
            return -1;
        }
        if (!PadStickMoves) return -1;
        var x = Input.GetAxisValue(InputCode.GamepadLeftStickX);
        var y = Input.GetAxisValue(InputCode.GamepadLeftStickY);
        if (MathF.Max(MathF.Abs(x), MathF.Abs(y)) > PadStickNav)
            return MathF.Abs(y) >= MathF.Abs(x) ? (y < 0f ? 0 : 1) : (x < 0f ? 2 : 3);
        return -1;
    }

    // slider: the focus is on one, and a held left or right repeats at its pace. repeats: not a new press.
    private static int PadDirection(bool slider, out bool repeats)
    {
        repeats = false;
        var dir = PadHeldDirection();
        if (PadFocusHeld)
        {
            _padHeldDir = dir;
            _padHeldTime = 0f;
            _padNextRepeat = PadRepeatDelay;
            return -1;
        }
        if (dir < 0)
        {
            _padHeldDir = -1;
            return -1;
        }
        if (dir != _padHeldDir)
        {
            _padHeldDir = dir;
            _padHeldTime = 0f;
            _padNextRepeat = PadRepeatDelay;
            return dir;
        }
        _padHeldTime += Time.DeltaTime;
        if (_padHeldTime < _padNextRepeat) return -1;
        repeats = true;
        var every = slider && dir >= 2 ? PadSliderInterval : _padHeldTime < PadRepeatFastAfter ? PadRepeatInterval : PadRepeatFast;
        _padNextRepeat = MathF.Max(_padNextRepeat + every, _padHeldTime);       // (a long frame is one step, not many)
        return dir;
    }

    // How much of its range a slider held so long moves at a repeat.
    public static float PadSliderShare(float held) =>
        PadSliderInterval * MathEx.Mix(PadSliderSlow, PadSliderFast, Math.Clamp((held - PadRepeatDelay) / (PadRepeatFastAfter - PadRepeatDelay), 0f, 1f));

    // What the drawing said of its screen, into the ones that are open.
    private static void FollowPadScreen()
    {
        var depth = _padScreenDepth;
        _padScreenDepth = -1;
        if (depth < 0)
        {
            _padScreenCount = 0;
            return;
        }
        if (_padScreenCount > depth && _padScreens[depth] == _padScreen)
        {
            if (_padScreenCount > depth + 1)
            {
                _padScreenCount = depth + 1;
                PadFocusId = _padScreenFocus[depth];
            }
            return;
        }
        while (_padScreenCount < depth)
        {
            _padScreens[_padScreenCount] = WidgetId.None;
            _padScreenFocus[_padScreenCount++] = WidgetId.None;
        }
        _padScreens[depth] = _padScreen;
        _padScreenFocus[depth] = WidgetId.None;
        _padScreenCount = depth + 1;
        PadFocusId = WidgetId.None;
        _padFirstWaited = 0f;
    }

    private static readonly Vector2[] PadDirs = [new(0f, -1f), new(0f, 1f), new(-1f, 0f), new(1f, 0f)];

    // From HandleInput, after the mouse's pass: the focus, its move, and its flags.
    private static void HandlePadFocus()
    {
        FollowPadScreen();
        if (!PadFocusEnabled)
        {
            _padCount = 0;
            _padSideCount = 0;
            _padHovered = WidgetId.None;
            _padFirstWaited = 0f;
            // A direction already held when the focus comes on (the press that made the pad the
            // device, or opened the menu) only shows the focus: it moves it once held long.
            _padHeldDir = PadHeldDirection();
            _padHeldTime = 0f;
            _padNextRepeat = PadRepeatDelay;
            return;
        }

        CollectPadTargets();
        _padSideCount = 0;
        if (_padCount == 0)
        {
            PadFocusId = WidgetId.None;
            _padHovered = WidgetId.None;
            return;
        }

        var at = PadIndexOf(PadFocusId);
        if (at >= 0 || !_padFirstOutside || PadFocusId != WidgetId.None && PadFocusId != _padScreenFirst)
            _padFirstWaited = 0f;
        else if ((_padFirstWaited += Time.DeltaTime) <= PadFirstWait)
        {
            // What the screen starts on is still on its way in: nothing else is picked meanwhile. If it never
            // comes (a list scrolled past it, a tiny window) the focus goes to what there is.
            _padHovered = WidgetId.None;
            _padHeldDir = PadHeldDirection();
            _padHeldTime = 0f;
            _padNextRepeat = PadRepeatDelay;
            return;
        }
        if (at < 0 && PadFocusId != WidgetId.None) at = PadNavigation.Nearest(_padRects.AsSpan(0, _padCount), _padLastRect);
        if (at < 0) at = Math.Max(0, PadIndexOf(_padScreenFirst));

        var dir = PadDirection(_padSlider[at], out var repeats);
        if (dir >= 0)
        {
            if (_padSlider[at] && dir >= 2)
            {
                _padAdjustId = _padIds[at];
                _padAdjust = dir == 2 ? -1 : 1;
                _padAdjustShare = repeats ? PadSliderShare(_padHeldTime) : 0f;
            }
            else
            {
                var rects = _padRects.AsSpan(0, _padCount);
                var next = PadNavigation.Next(rects, at, PadDirs[dir]);
                if (_padInTurn && dir >= 2) next = (at + (dir == 2 ? _padCount - 1 : 1)) % _padCount;
                if (next < 0 && dir < 2 && !repeats) next = PadNavigation.Round(rects, at, PadDirs[dir]);
                if (next >= 0 && next != at)
                {
                    at = next;
                    PadMoves++;
                }
            }
        }
        PadFocusId = _padIds[at];
        _padLastRect = _padRects[at];
        if (_padScreenCount > 0) _padScreenFocus[_padScreenCount - 1] = PadFocusId;

        ScrollPadFocusIntoView(at);

        // The focus shows as hovered; A is its click.
        ref var state = ref GetWidgetState(PadFocusId);
        state.Flags |= WidgetFlags.Hovered;
        if (_padHovered != PadFocusId)
        {
            state.Flags |= WidgetFlags.HoverChanged;
            if (_padHovered != WidgetId.None && _widgets.ContainsKey(_padHovered))
                GetWidgetState(_padHovered).Flags |= WidgetFlags.HoverChanged;
            _padHovered = PadFocusId;
        }
        if (PadFocusHeld) return;
        var accept = PadFocusKeys ? InputCode.KeyEnter : InputCode.GamepadA;
        if (Input.WasButtonPressedRaw(accept) && !(PadFocusKeys && Input.IsAltDown()))
        {
            state.Flags |= WidgetFlags.Pressed;
            Input.ConsumeButton(accept);
            PadAccepts++;
        }
        else if (Input.IsButtonDownRaw(accept))
            state.Flags |= WidgetFlags.Down;
    }

    // The list the focus is in: scrolled so the focus shows, and by the right stick.
    private static void ScrollPadFocusIntoView(int at)
    {
        var index = (int)_padElements[at];
        var scroll = -1;
        while (index != 0)
        {
            ref var p = ref GetElement(index);
            if (p.Type == ElementType.Scroll && p.Data.Scroll.State != null) { scroll = index; break; }
            index = p.Parent;
        }
        if (scroll < 0) return;

        ref var se = ref GetElement(scroll);
        ref var st = ref *se.Data.Scroll.State;
        var view = WorldRect(ref se);
        var r = _padRects[at];
        var max = MathF.Max(0f, st.ContentHeight - se.Rect.Height);
        var offset = st.Offset;
        if (r.Bottom > view.Bottom) offset += r.Bottom - view.Bottom + 8f;
        else if (r.Y < view.Y) offset -= view.Y - r.Y + 8f;

        var stick = Input.GetAxisValue(InputCode.GamepadRightStickY);
        if (MathF.Abs(stick) > 0.2f)
            offset += stick * PadScrollSpeed * Time.DeltaTime;
        st.Offset = Math.Clamp(offset, 0f, max);
    }
}

// The pad's step from one widget to the next: of the rectangles whose centre lies that way,
// the one nearest along it, a step across counted three times over (so the next row's button
// straight below beats a nearer one off to the side). -1 when there is none that way.
public static class PadNavigation
{
    public static int Next(ReadOnlySpan<Rect> rects, int from, Vector2 dir) =>
        from < 0 || from >= rects.Length ? rects.Length > 0 ? 0 : -1 : Next(rects, rects[from], from, dir);

    // Past the last one that way: as if it came in from beyond the other end, in the same column.
    public static int Round(ReadOnlySpan<Rect> rects, int from, Vector2 dir)
    {
        var a = rects[from];
        var (top, bottom) = (a.Y, a.Bottom);
        foreach (var r in rects) (top, bottom) = (MathF.Min(top, r.Y), MathF.Max(bottom, r.Bottom));
        return Next(rects, new Rect(a.X, dir.Y > 0f ? top - a.Height - 1f : bottom + 1f, a.Width, a.Height), from, dir);
    }

    // The one whose middle is nearest to where another's was.
    public static int Nearest(ReadOnlySpan<Rect> rects, in Rect to)
    {
        var best = -1;
        var least = float.MaxValue;
        for (var i = 0; i < rects.Length; i++)
        {
            var d = Vector2.DistanceSquared(rects[i].Center, to.Center);
            if (d < least) (best, least) = (i, d);
        }
        return best;
    }

    // What lies beside it, only a little farther that way, comes after all that lie that way.
    private const float Beside = 100_000f;

    private static int Next(ReadOnlySpan<Rect> rects, in Rect a, int from, Vector2 dir)
    {
        var ac = a.Center;
        var across = new Vector2(MathF.Abs(dir.Y), MathF.Abs(dir.X));
        var best = -1;
        var bestScore = float.MaxValue;
        for (var i = 0; i < rects.Length; i++)
        {
            if (i == from) continue;
            var b = rects[i];
            var bc = b.Center;
            var along = Vector2.Dot(bc - ac, dir);
            if (along <= 1f) continue;

            // The gap along the way (edge to edge, 0 when they overlap) and across it.
            var gapAlong = MathF.Max(0f, along - 0.5f * (Vector2.Dot(a.Size, Abs(dir)) + Vector2.Dot(b.Size, Abs(dir))));
            var aLo = Vector2.Dot(a.Position, across);
            var aHi = aLo + Vector2.Dot(a.Size, across);
            var bLo = Vector2.Dot(b.Position, across);
            var bHi = bLo + Vector2.Dot(b.Size, across);
            var gapAcross = MathF.Max(0f, MathF.Max(aLo - bHi, bLo - aHi));
            var centreAcross = MathF.Abs(Vector2.Dot(bc - ac, across));

            var score = gapAlong + 3f * gapAcross + 0.1f * centreAcross + 0.01f * along;
            if (gapAlong == 0f && gapAcross > 0f)
                score += Beside;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    private static Vector2 Abs(Vector2 v) => new(MathF.Abs(v.X), MathF.Abs(v.Y));

    public static readonly Vector2[] Directions = [new(0f, -1f), new(0f, 1f), new(-1f, 0f), new(1f, 0f)];

    // Which rectangles the pad can reach from one by up, down, left and right steps (seen; a
    // breadth-first walk over Next); how many, the start counted. A screen whose every widget is
    // reachable from where its focus starts has nothing only the mouse can reach.
    public static int Reachable(ReadOnlySpan<Rect> rects, int from, Span<bool> seen, Span<int> queue, ReadOnlySpan<bool> sliders = default)
    {
        seen.Clear();
        if (from < 0 || from >= rects.Length) return 0;
        var head = 0;
        var tail = 0;
        queue[tail++] = from;
        seen[from] = true;
        var count = 1;
        while (head < tail)
        {
            var at = queue[head++];
            foreach (var dir in Directions)
            {
                if (dir.X != 0f && !sliders.IsEmpty && sliders[at]) continue;       // its value moves instead
                var next = Next(rects, at, dir);
                if (next < 0 || seen[next]) continue;
                seen[next] = true;
                queue[tail++] = next;
                count++;
            }
        }
        return count;
    }
}
