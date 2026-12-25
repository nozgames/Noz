//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ;

//  What a frame can hold is fixed (MaxElements, MaxWidgets, MaxAssets, MaxDataSize). An application that
//  draws more loses the rest and nothing else: the first element without room, and every one begun after it
//  in that frame, is left out (BeginElement gives a spare one that is in no tree, and LeftOut on the stack in
//  its place), its widgets are never pressed, and the log says so once.
public static unsafe partial class ElementTree
{
    private const int MaxElements = 4096;
    private const int MaxDataSize = 256 * 1024;
    private const int EditDataSize = 64 * 1024;             // of it kept for what is typed in a box
    private const int MaxWidgets = 1024;
    private const int MaxElementDepth = 512;

    private const int MaxElementSize = 65535;
    private const int MaxAssets = 1024;
    private const int MaxVertices = 16384;
    private const int MaxIndices = 32768;
    private const int MaxPopups = 4;
    private const ushort LeftOut = ushort.MaxValue;         // on the stack: an element there was no room for
    private static readonly WidgetId LeftOutWidget = new(ulong.MaxValue);

    private static readonly Element* _spareElement = (Element*)NativeMemory.AllocZeroed((nuint)sizeof(Element));
    private static bool _isFull;                            // this frame: what is begun now is left out
    private static bool _saidFull;

    private static readonly byte* _zeroState = (byte*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(256);

    private static NativeArray<byte>[] _data = null!;
    private static NativeArray<Element> _elements;
    private static NativeHashMap<UnsafeRef<WidgetState>> _widgets;
    private static NativeHashMap<UnsafeRef<WidgetState>> _widgetsPrev;
    private static NativeArray<ushort> _stack;    
    private static NativeArray<ushort> _trees;
    private static ushort _frame;
    private static WidgetId _currentWidget;
    internal static WidgetId _lastWidgetId;

    // The objects the elements refer to, and the elements of the open popups.
#if NOZ_DIAGNOSTICS
    // Not readonly: UI.Suspend puts them aside with the rest of the tree (UI.Suspend.cs).
    private static object?[] _assets = new object?[MaxAssets];
    private static int[] _popups = new int[MaxPopups];
#else
    private static readonly object?[] _assets = new object?[MaxAssets];
    private static readonly int[] _popups = new int[MaxPopups];
#endif
    private static int _assetCount;

    // Popup tracking
    private static int _popupCount;
    private static int _activePopupCount;
    internal static bool ClosePopups { get; private set; }
    internal static int CloseFromPopupLevel { get; private set; } = -1;
    internal static int PopupCount => _popupCount;
    internal static int ActivePopupCount => _activePopupCount;

    // Input state
    internal static WidgetId _hotId;
    internal static WidgetId _prevHotId;
    private static WidgetId _captureId;
    private static int _tabNavigationTarget = -1;
    private static bool _enterText;                         // UI.EnterText: the box typed in is left as with Enter

    // Drawing state (self-contained, not shared with UI)
    private static RenderMesh _mesh;
    private static NativeArray<UIVertex> _vertices;
    private static NativeArray<ushort> _indices;
    private static Shader _shader = null!;
    private static Shader _spriteShader = null!;
    private static Shader _textureShader = null!;
    private static float _drawOpacity = 1.0f;

    // The tree itself, which layout and input need; drawing it needs Init.
    internal static void InitTree()
    {
        _elements = new NativeArray<Element>(MaxElements);
        _widgets = new NativeHashMap<UnsafeRef<WidgetState>>(MaxWidgets);
        _widgetsPrev = new NativeHashMap<UnsafeRef<WidgetState>>(MaxWidgets);
        _data = [
            new NativeArray<byte>(MaxDataSize),
            new NativeArray<byte>(MaxDataSize)
        ];

        _stack = new NativeArray<ushort>(MaxElementDepth);
        _trees = new NativeArray<ushort>(MaxElementDepth);
    }

    public static void Init()
    {
        _gpuSection = FrameProfiler.RegisterSection("ui");     // FrameProfiler: before any --perf-log header
        InitTree();
        _vertices = new NativeArray<UIVertex>(MaxVertices);
        _indices = new NativeArray<ushort>(MaxIndices);
        _mesh = Graphics.CreateMesh<UIVertex>(MaxVertices, MaxIndices, BufferUsage.Stream, "ElementTreeMesh");
        _shader = Asset.Get<Shader>(AssetType.Shader, "ui")!;
        _spriteShader = Asset.Get<Shader>(AssetType.Shader, "sprite")!;
        _textureShader = Asset.Get<Shader>(AssetType.Shader, "texture")!;
        Graphics.PreparePipeline<UIVertex>(_shader, BlendMode.Alpha, PipelineTarget.Scene);
        Graphics.PreparePipeline<MeshVertex>(_spriteShader, BlendMode.Alpha, PipelineTarget.Scene);
        Graphics.PreparePipeline<MeshVertex>(_textureShader, BlendMode.Alpha, PipelineTarget.Scene);
    }

    internal static void Shutdown()
    {
        _elements.Dispose();
        _widgets.Dispose();
        _widgetsPrev.Dispose();
        _data[0].Dispose();
        _data[1].Dispose();
        _vertices.Dispose();
        _indices.Dispose();
        Graphics.Driver.DestroyMesh(_mesh.Handle);
    }

    internal static void Begin(Vector2 size)
    {
        ScreenSize = size;

        _frame++;
        _layoutCycleLogged = false;

        _elements.Clear();
        _stack.Clear();
        _trees.Clear();
        _data[_frame & 1].Clear();
        _widgetsPrev.SwapAndClear(ref _widgets);

        _isFull = false;
        _assetCount = 0;
        _currentWidget = WidgetId.None;
        _popupCount = 0;
        _activePopupCount = 0;

        ref var e = ref _elements.Add();
        e = default;
        e.Type = ElementType.Size;
        e.Data.Size = new SizeElement
        {
            Size = new Size2(size.X, size.Y),
            MinWidth = 0,
            MaxWidth = float.MaxValue,
            MinHeight = 0,
            MaxHeight = float.MaxValue,
        };
        _stack.Add(0);
    }

    internal static void End()
    {
        // Interpolated messages are only formatted when the assert fails; "..." + n would
        // build a string every frame in Debug builds.
        Debug.Assert(_stack.Length == 1, $"Mismatched Begin/End calls. Stack length: {_stack.Length}");
        Debug.Assert(_trees.Length == 0, $"Mismatched BeginTree/EndTree calls. Trees length: {_trees.Length}");

        if (_elements.Length < 2) return;

        LayoutAxis(0, 0, ScreenSize.X, 0, -1);
        LayoutAxis(0, 0, ScreenSize.Y, 1, -1);
        UpdateTransforms(0, Matrix3x2.Identity, Matrix3x2.Identity, Vector2.Zero);
    }

    public static void BeginTree()
    {
        _trees.Add((ushort)_stack.Length);
    }

    public static void EndTree()
    {
        Debug.Assert(_trees.Length > 0);
        var stackIndex = _trees[^1];
        _trees.RemoveLast();

        while (_stack.Length > stackIndex)
            EndElement(TopType());
    }

    // The element just begun is.
    private static bool IsLeftOut => _stack[^1] == LeftOut;

    private static ElementType TopType() => IsLeftOut ? _spareElement->Type : GetElement(_stack[^1]).Type;

    // Room for one more element and all that it may refer to.
    private static bool HasRoom()
    {
        if (_isFull) return false;
        if (_elements.Length >= MaxElements) SetFull("elements");
        else if (_assetCount > MaxAssets - 2) SetFull("fonts and images");      // (a scene has two)
        else if (!_data[_frame & 1].CheckCapacity(EditDataSize)) SetFull("text and widget state");
        return !_isFull;
    }

    private static void SetFull(string what)
    {
        _isFull = true;
        if (_saidFull) return;
        _saidFull = true;
        Log.Warning($"UI: more {what} in a frame than it can hold ({_elements.Length} elements, {_widgets.Count} widgets); the rest is left out");
    }

    private static ref Element GetElement(int index) =>
        ref _elements[index];

    private static ref Element BeginElement(ElementType type)
    {
        if (!HasRoom())
        {
            *_spareElement = default;
            _spareElement->Type = type;
            _stack.Add(LeftOut);
            return ref *_spareElement;
        }

        var index = _elements.Length;
        ref var e = ref _elements.Add();
        e.Type = type;
        e.Parent = _stack[^1];
        e.NextSibling = 0;
        e.ChildCount = 0;
        e.FirstChild = 0;
        e.Index = (ushort)index;
        _stack.Add((ushort)index);

        ref var p = ref GetElement(e.Parent);
        p.ChildCount++;
        if (p.FirstChild == 0)
            p.FirstChild = (ushort)index;

        return ref e;
    }

    private static void EndElement(ElementType type)
    {
        Debug.Assert(_stack.Length > 0);
        var index = _stack[^1];
        _stack.RemoveLast();
        if (index == LeftOut) return;

        ref var e = ref GetElement(index);
        e.NextSibling = (ushort)_elements.Length;

        Debug.Assert(e.Type == type);
    }

    private static ushort AddObject(object obj)
    {
        if (IsLeftOut) return 0;
        var index = (ushort)_assetCount;
        _assets[_assetCount++] = obj;
        return index;
    }

    internal static object? GetObject(ushort index) => _assets[index];

    internal static UnsafeSpan<char> AllocString(ReadOnlySpan<char> value)
    {
        var data = AllocString(value.Length);
        if (data.Length > 0) value.CopyTo(data.AsSpan());
        return data;
    }

    // Empty without the room for it.
    internal static UnsafeSpan<char> AllocString(int length)
    {
        if (length <= 0) return UnsafeSpan<char>.Empty;
        var data = AllocData(length * sizeof(char));
        return data.Length == 0 ? UnsafeSpan<char>.Empty : new UnsafeSpan<char>((char*)data.Ptr, length);
    }

    // The text as it was without the room for the change.
    internal static UnsafeSpan<char> InsertText(ReadOnlySpan<char> text, int start, ReadOnlySpan<char> insert)
    {
        var result = AllocString(text.Length + insert.Length);
        if (result.Length == 0) return Same(text);
        if (start > 0)
            text[..start].CopyTo(result.AsSpan(0, start));
        insert.CopyTo(result.AsSpan(start, insert.Length));
        if (start < text.Length)
            text[start..].CopyTo(result.AsSpan(start + insert.Length, text.Length - start));
        return result;
    }

    internal static UnsafeSpan<char> RemoveText(ReadOnlySpan<char> text, int start, int count)
    {
        if (text.Length - count <= 0)
            return UnsafeSpan<char>.Empty;
        var result = AllocString(text.Length - count);
        if (result.Length == 0) return Same(text);
        text[..start].CopyTo(result.AsSpan(0, start));
        text[(start + count)..].CopyTo(result.AsSpan(start, text.Length - start - count));
        return result;
    }

    // A box's text is in the tree's own data already.
    private static UnsafeSpan<char> Same(ReadOnlySpan<char> text) =>
        new((char*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(text)), text.Length);

    internal static UnsafeSpan<byte> AllocData(int count)
    {
        if (count <= 0) return UnsafeSpan<byte>.Empty;
        ref var data = ref _data[_frame & 1];
        if (!data.CheckCapacity(count))
        {
            SetFull("text and widget state");
            return UnsafeSpan<byte>.Empty;
        }
        return data.AddRange(count);
    }
}
