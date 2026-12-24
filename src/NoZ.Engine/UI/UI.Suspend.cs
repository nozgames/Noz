//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The application's UI set aside for a tool that draws one of its own in its place (ToolFrame,
//  annotation mode). A widget's state (a scroll offset, a focused text field, an open popup)
//  lives only as long as it is drawn every frame, so frames drawn without the application's UI
//  would lose all of it: Suspend puts its buffers aside whole and gives the tool fresh ones,
//  Resume puts them back, and the application's next frame follows its last one.
//
//  Between frames only (never between Begin and End). Tooling: it allocates, and a shipping build
//  (no NOZ_DIAGNOSTICS) has none of it.
//

#if NOZ_DIAGNOSTICS

using System.Numerics;

namespace NoZ;

public static partial class UI
{
    private struct SuspendedUI
    {
        public ushort Frame;
        public WidgetId PrevHotId;
        public int HotOriginalHash, HotCurrentHash, DisabledDepth;
        public float UserScale;
        public UIScaleMode? ScaleMode;
        public Vector2Int? ReferenceResolution;
        public Vector2 MouseWorldPosition;
        public bool PopupVisible;
    }

    private static SuspendedUI _suspended;

    public static bool IsSuspended { get; private set; }

    public static void Suspend()
    {
        if (IsSuspended) throw new InvalidOperationException("UI.Suspend: suspended already");
        IsSuspended = true;
        _suspended = new SuspendedUI
        {
            Frame = _frame,
            PrevHotId = _prevHotId,
            HotOriginalHash = _hotOriginalHash,
            HotCurrentHash = _hotCurrentHash,
            DisabledDepth = _disabledDepth,
            UserScale = UserScale,
            ScaleMode = ScaleMode,
            ReferenceResolution = ReferenceResolution,
            MouseWorldPosition = MouseWorldPosition,
            PopupVisible = PopupHelper.Suspend(),
        };
        _prevHotId = WidgetId.None;
        _hotOriginalHash = _hotCurrentHash = _disabledDepth = 0;
        ElementTree.Suspend();
    }

    public static void Resume()
    {
        if (!IsSuspended) return;
        IsSuspended = false;
        ElementTree.Resume();
        _frame = _suspended.Frame;
        _prevHotId = _suspended.PrevHotId;
        _hotOriginalHash = _suspended.HotOriginalHash;
        _hotCurrentHash = _suspended.HotCurrentHash;
        _disabledDepth = _suspended.DisabledDepth;
        UserScale = _suspended.UserScale;
        ScaleMode = _suspended.ScaleMode;
        ReferenceResolution = _suspended.ReferenceResolution;
        MouseWorldPosition = _suspended.MouseWorldPosition;
        PopupHelper.Resume(_suspended.PopupVisible);
        _suspended = default;
    }
}

public static unsafe partial class ElementTree
{
    // Everything a tree keeps from one frame to the next.
    private struct TreeState
    {
        public NativeArray<byte>[] Data;
        public NativeArray<Element> Elements;
        public NativeHashMap<UnsafeRef<WidgetState>> Widgets, WidgetsPrev;
        public NativeArray<ushort> Stack, Trees;
        public object?[] Assets;
        public int[] Popups;
        public EditableTextHelper TextHelper;
        public int AssetCount, PopupCount, ActivePopupCount, CloseFromPopupLevel, TabTarget;
        public bool ClosePopups;
        public ushort Frame, NextSibling;
        public WidgetId CurrentWidget, LastWidgetId, HotId, PrevHotId, CaptureId, HoveredWidget;
        public Vector2 ScreenSize, MouseWorldPosition;
    }

    private static TreeState _suspendedTree;

    private static TreeState State
    {
        get => new()
        {
            Data = _data, Elements = _elements, Widgets = _widgets, WidgetsPrev = _widgetsPrev, Stack = _stack, Trees = _trees,
            Assets = _assets, Popups = _popups, TextHelper = _editableTextHelper,
            AssetCount = _assetCount, PopupCount = _popupCount, ActivePopupCount = _activePopupCount, CloseFromPopupLevel = CloseFromPopupLevel,
            TabTarget = _tabNavigationTarget, ClosePopups = ClosePopups, Frame = _frame, NextSibling = _nextSibling,
            CurrentWidget = _currentWidget, LastWidgetId = _lastWidgetId, HotId = _hotId, PrevHotId = _prevHotId, CaptureId = _captureId,
            HoveredWidget = _hoveredWidget, ScreenSize = ScreenSize, MouseWorldPosition = MouseWorldPosition,
        };
        set
        {
            (_data, _elements, _widgets, _widgetsPrev, _stack, _trees) = (value.Data, value.Elements, value.Widgets, value.WidgetsPrev, value.Stack, value.Trees);
            (_assets, _popups, _editableTextHelper) = (value.Assets, value.Popups, value.TextHelper);
            (_assetCount, _popupCount, _activePopupCount, CloseFromPopupLevel) = (value.AssetCount, value.PopupCount, value.ActivePopupCount, value.CloseFromPopupLevel);
            (_tabNavigationTarget, ClosePopups, _frame, _nextSibling) = (value.TabTarget, value.ClosePopups, value.Frame, value.NextSibling);
            (_currentWidget, _lastWidgetId, _hotId, _prevHotId, _captureId) = (value.CurrentWidget, value.LastWidgetId, value.HotId, value.PrevHotId, value.CaptureId);
            (_hoveredWidget, ScreenSize, MouseWorldPosition) = (value.HoveredWidget, value.ScreenSize, value.MouseWorldPosition);
        }
    }

    internal static void Suspend()
    {
        _suspendedTree = State;
        State = new TreeState
        {
            Data = [new NativeArray<byte>(MaxDataSize), new NativeArray<byte>(MaxDataSize)],
            Elements = new NativeArray<Element>(MaxElements),
            Widgets = new NativeHashMap<UnsafeRef<WidgetState>>(MaxWidgets),
            WidgetsPrev = new NativeHashMap<UnsafeRef<WidgetState>>(MaxWidgets),
            Stack = new NativeArray<ushort>(MaxElementDepth),
            Trees = new NativeArray<ushort>(MaxElementDepth),
            Assets = new object?[MaxAssets],
            Popups = new int[MaxPopups],
            TextHelper = new EditableTextHelper(),
            CloseFromPopupLevel = -1,
            TabTarget = -1,
        };
    }

    internal static void Resume()
    {
        _elements.Dispose();
        _widgets.Dispose();
        _widgetsPrev.Dispose();
        _data[0].Dispose();
        _data[1].Dispose();
        _stack.Dispose();
        _trees.Dispose();
        State = _suspendedTree;
        _suspendedTree = default;
    }
}

#endif
