//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ;

public static unsafe partial class ElementTree
{
    private struct WidgetState
    {
        public int Index;
        public Rect Rect;
        public Matrix3x2 Transform;
        public WidgetFlags Flags;
        public Tween Tween;
        public int StateType;
    }

    // A number per widget state type: a widget id drawn as another kind of widget (an inspector
    // that numbers its fields in order shows a text field where a number field was) starts
    // from a clean state instead of reading the old one as its own.
    private static int _stateTypes;
    private static class StateTypeOf<T> where T : unmanaged
    {
        public static readonly int Id = Interlocked.Increment(ref _stateTypes);
    }

    // The state of a widget that was left out (ElementTree.cs), new each time.
    private static class SpareStateOf<T> where T : unmanaged
    {
        private static readonly T* _state = (T*)NativeMemory.Alloc((nuint)sizeof(T));
        public static ref T New()
        {
            *_state = default;
            return ref *_state;
        }
    }

    private static Tween _dummyTween;

    public static ref Tween GetTween(WidgetId id)
    {
        if (_widgets.ContainsKey(id))
            return ref _widgets[id].Ptr->Tween;
        if (_widgetsPrev.ContainsKey(id))
            return ref _widgetsPrev[id].Ptr->Tween;
        _dummyTween = default;
        return ref _dummyTween;
    }

    internal static bool HasCurrentWidget => _currentWidget != 0;
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsValidWidgetId(WidgetId id) => id > 0 && _widgets.ContainsKey(id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsWidgetValid(WidgetId id) => IsValidWidgetId(id);

    private static ref WidgetState GetWidgetState(WidgetId id) =>
        ref Unsafe.AsRef<WidgetState>(_widgets[id].Ptr);

    public static ref T GetWidgetState<T>(WidgetId id) where T : unmanaged
    {
        if (!IsValidWidgetId(id)) return ref SpareStateOf<T>.New();
        return ref *((T*)(_widgets[id].Ptr + 1));
    }

    public static ref T GetWidgetState<T>() where T : unmanaged =>
        ref GetWidgetState<T>(_currentWidget);

    public static WidgetFlags GetWidgetFlags() => GetWidgetFlags(_currentWidget);

    public static WidgetFlags GetWidgetFlags(WidgetId id) => IsValidWidgetId(id)
        ? GetWidgetState(id).Flags
        : WidgetFlags.None;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref Element GetWidget(WidgetId id) =>
        ref GetElement(_widgets[id].Ptr->Index);

    public static bool IsHovered() => ((GetWidgetFlags() & WidgetFlags.Hovered) != 0);
    public static bool IsDisabled() => ((GetWidgetFlags() & WidgetFlags.Disabled) != 0);
    public static bool IsChecked() => ((GetWidgetFlags() & WidgetFlags.Checked) != 0);
    public static bool WasPressed() => ((GetWidgetFlags() & WidgetFlags.Pressed) != 0);
    public static bool IsDown() => ((GetWidgetFlags() & WidgetFlags.Down) != 0);
    public static bool HoverEnter() { var f = GetWidgetFlags(); return ((f & WidgetFlags.HoverChanged) != 0) && ((f & WidgetFlags.Hovered) != 0); }
    public static bool HoverExit() { var f = GetWidgetFlags(); return ((f & WidgetFlags.HoverChanged) != 0) && !((f & WidgetFlags.Hovered) != 0); }
    public static bool HoverChanged() => ((GetWidgetFlags() & WidgetFlags.HoverChanged) != 0);
    public static bool IsHot() => _hotId == _currentWidget;
    public static bool IsHot(WidgetId id) => _hotId == id;

    public static WidgetFlags GetPrevWidgetFlags() =>
        GetPrevWidgetFlags(_currentWidget);

    public static WidgetFlags GetPrevWidgetFlags(WidgetId id) =>
         id > 0 && _widgetsPrev.ContainsKey(id)
            ? Unsafe.AsRef<WidgetState>(_widgetsPrev[id].Ptr).Flags
            : WidgetFlags.None;

    public static void SetWidgetFlag(WidgetId id, WidgetFlags flag)
    {
        if (IsValidWidgetId(id))
            GetWidgetState(id).Flags |= flag;
    }

    public static void SetWidgetFlag(WidgetId id, WidgetFlags flag, bool value)
    {
        if (value) SetWidgetFlag(id, flag);
        else ClearWidgetFlag(id, flag);
    }

    internal static void ClearWidgetFlag(WidgetId id, WidgetFlags flag)
    {
        if (IsValidWidgetId(id))
            GetWidgetState(id).Flags &= ~flag;
    }

    internal static bool IsHovered(WidgetId id)
    {
        if (IsValidWidgetId(id))
            return ((GetWidgetFlags(id) & WidgetFlags.Hovered) != 0);
        return ((GetPrevWidgetFlags(id) & WidgetFlags.Hovered) != 0);
    }
    internal static bool WasPressed(WidgetId id) => ((GetWidgetFlags(id) & WidgetFlags.Pressed) != 0);
    internal static bool IsDown(WidgetId id) => ((GetWidgetFlags(id) & WidgetFlags.Down) != 0);
    internal static bool HoverChanged(WidgetId id)
    {
        if (IsValidWidgetId(id))
            return ((GetWidgetFlags(id) & WidgetFlags.HoverChanged) != 0);
        return ((GetPrevWidgetFlags(id) & WidgetFlags.HoverChanged) != 0);
    }

    internal static bool IsParentRow() => TopType() == ElementType.Row;
    internal static bool IsParentColumn() => TopType() == ElementType.Column;

    internal static Rect GetWidgetWorldRect(WidgetId id)
    {
        if (id <= 0) return Rect.Zero;
        WidgetState state;
        if (_widgets.ContainsKey(id))
            state = Unsafe.AsRef<WidgetState>(_widgets[id].Ptr);
        else if (_widgetsPrev.ContainsKey(id))
            state = Unsafe.AsRef<WidgetState>(_widgetsPrev[id].Ptr);
        else
            return Rect.Zero;
        var topLeft = Vector2.Transform(state.Rect.Position, state.Transform);
        var bottomRight = Vector2.Transform(state.Rect.Position + state.Rect.Size, state.Transform);
        return new Rect(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
    }

    internal static Rect GetWidgetRect(WidgetId id)
    {
        if (id <= 0) return Rect.Zero;
        if (_widgets.ContainsKey(id))
            return Unsafe.AsRef<WidgetState>(_widgets[id].Ptr).Rect;
        if (_widgetsPrev.ContainsKey(id))
            return Unsafe.AsRef<WidgetState>(_widgetsPrev[id].Ptr).Rect;
        return Rect.Zero;
    }

    public static bool HasCapture() =>
        _captureId != 0 && _captureId == _currentWidget;

    internal static void SetHot(WidgetId id)
    {
        if (_hotId != WidgetId.None && _hotId != id)
            ClearWidgetFlag(_hotId, WidgetFlags.Hot);
        _hotId = id;
        SetWidgetFlag(id, WidgetFlags.Hot);
    }

    internal static void ClearHot()
    {
        if (_hotId == WidgetId.None)
            return;

        ClearWidgetFlag(_hotId, WidgetFlags.Hot);
        _hotId = WidgetId.None;
    }

    internal static void ClearHot(WidgetId id)
    {
        ClearWidgetFlag(id, WidgetFlags.Hot);
        if (_hotId == id)
            _hotId = WidgetId.None;
    }

    // In the input, on last frame's widgets: their flags stay as they were, so that this frame sees the widget left (UI.HotExit).
    private static void LeaveHot(WidgetId id)
    {
        if (_hotId == id) _hotId = WidgetId.None;
    }

    public static void SetCapture()
    {
        _captureId = _currentWidget;
        Input.CaptureMouse();
    }

    internal static void SetCaptureById(WidgetId id)
    {
        _captureId = id;
        Input.CaptureMouse();
    }

    internal static bool HasCaptureById(WidgetId id) => _captureId != 0 && _captureId == id;

    public static void ReleaseCapture()
    {
        _captureId = WidgetId.None;
        Input.ReleaseMouseCapture();
    }

    public static Vector2 GetLocalMousePosition()
    {
        //ref var e = ref GetElement(_currentWidget);
        //Matrix3x2.Invert(e.Transform, out var inv);
        //return Vector2.Transform(MouseWorldPosition, inv);
        return Vector2.Zero;
    }

    // Null: left out, for want of room.
    private static UnsafeRef<WidgetState> BeginWidgetInternal(WidgetId id, int stateSize, int stateType, bool interactive = true)
    {
        Debug.Assert(id >= 0);

        stateSize += sizeof(WidgetState);
        // One place in the map stays free: a search for an id that isn't there ends on it.
        if (HasRoom() && _widgets.Count >= MaxWidgets - 1) SetFull("widgets");
        ref var e = ref BeginElement(ElementType.Widget);
        if (IsLeftOut)
        {
            _currentWidget = LeftOutWidget;
            return default;
        }

        var data = AllocData(stateSize);        // (BeginElement saw to the room)
        NativeMemory.Clear(data.Ptr, (nuint)stateSize);
        var state = new UnsafeRef<WidgetState>((WidgetState*)data.Ptr);
        if (_widgetsPrev.ContainsKey(id))
        {
            var prev = _widgetsPrev[id];
            if (prev.Ptr->StateType == stateType)
                NativeMemory.Copy(prev.Ptr, state.Ptr, (nuint)stateSize);
            else
                NativeMemory.Copy(prev.Ptr, state.Ptr, (nuint)sizeof(WidgetState));
        }
        state.Ptr->StateType = stateType;

        // Cleared fresh each frame; reapplied below from current scope state
        state.Ptr->Flags &= ~(WidgetFlags.Changed | WidgetFlags.Disabled | WidgetFlags.Hot);
        if (id != WidgetId.None && _hotId == id) state.Ptr->Flags |= WidgetFlags.Hot;

        e.Data = default;
        e.Data.Widget.Id = id;
        e.Data.Widget.LastFrame = _frame;
        e.Data.Widget.IsInteractive = interactive;

        state.Ptr->Index = e.Index;

        if (UI.IsDisabled())
            state.Ptr->Flags |= WidgetFlags.Disabled;

        _widgets[id] = state;
        _currentWidget = id;
        return state;
    }

    public static ref T BeginWidget<T>(WidgetId id, bool interactive = true) where T : unmanaged =>
        ref StateIn<T>(BeginWidgetInternal(id, sizeof(T), StateTypeOf<T>.Id, interactive));

    private static ref T StateIn<T>(UnsafeRef<WidgetState> widget) where T : unmanaged
    {
        if (widget.IsNull) return ref SpareStateOf<T>.New();
        return ref *((T*)(widget.Ptr + 1));
    }

    public static void BeginWidget(WidgetId id, bool interactive = true)
    {
        Debug.Assert(id >= 0);
        BeginWidgetInternal(id, 0, 0, interactive);
    }

    public static void EndWidget()
    {
        _lastWidgetId = _currentWidget;
        EndElement(ElementType.Widget);

        _currentWidget = WidgetId.None;
        for (int i = _stack.Length - 1; i >= 0; i--)
        {
            // Inside of what was left out: no widget, not the one around it, whose press would be taken for its own.
            if (_stack[i] == LeftOut)
            {
                _currentWidget = LeftOutWidget;
                break;
            }
            ref var e = ref GetElement(_stack[i]);
            if (e.Type == ElementType.Widget)
            {
                _currentWidget = e.Data.Widget.Id;
                break;
            }
        }
    }

    public static void SetLastWidget(WidgetId id) => _lastWidgetId = id;
}
