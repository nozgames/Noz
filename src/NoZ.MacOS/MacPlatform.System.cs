//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using static NoZ.Platform.Apple.ObjC;

namespace NoZ.Platform.MacOS;

// What a game asks of the system besides its window: the pasteboard, the mouse's cursor, where
// text is being typed, a link to open, and where its files are.
public unsafe partial class MacPlatform
{
    // ------------------------------------------------------------ the pasteboard

    // The pasteboard's name for plain text (NSPasteboardTypeString).
    private const string PlainText = "public.utf8-plain-text";

    public void SetClipboardText(string text)
    {
        var pool = PoolPush();
        var board = Get(Names.NSPasteboard, Names.generalPasteboard);
        Get(board, Names.clearContents);
        Flag(board, Names.setStringForType, Text(text), Text(PlainText));
        PoolPop(pool);
    }

    public string? GetClipboardText()
    {
        var pool = PoolPush();
        var held = Get(Get(Names.NSPasteboard, Names.generalPasteboard), Names.stringForType, Text(PlainText));
        var text = held != 0 ? Text(held) : null;
        PoolPop(pool);
        return text;
    }

    // ------------------------------------------------------------ the cursor

    private readonly nint[] _cursors = new nint[Enum.GetValues<SystemCursor>().Length];
    private SystemCursor _currentCursor = SystemCursor.Default;
    private bool _cursorHidden;

    // The cursor is the view's while the mouse is over it: the system asks which
    // (ResetCursorRects), and is asked to ask again when it changes. None hides it there, and it
    // is shown again as the mouse leaves. Relative mouse mode hides it wherever it is.
    public void SetCursor(SystemCursor cursor)
    {
        if (_currentCursor == cursor) return;
        _currentCursor = cursor;

        if (_window == 0) return;
        var pool = PoolPush();
        Set(_window, Names.invalidateCursorRectsForView, _view);
        ApplyCursor();
        PoolPop(pool);
    }

    private nint CursorNow()
    {
        var index = (int)_currentCursor;
        if (_cursors[index] != 0) return _cursors[index];

        // The system's own, by the names it gives them. The two diagonal ones have no public name:
        // where the system has them all the same they are used, and the arrow where it has not.
        var named = _currentCursor switch
        {
            SystemCursor.Move => "openHandCursor",
            SystemCursor.Crosshair => "crosshairCursor",
            SystemCursor.ResizeEW => "resizeLeftRightCursor",
            SystemCursor.ResizeNS => "resizeUpDownCursor",
            SystemCursor.ResizeNWSE => "_windowResizeNorthWestSouthEastCursor",
            SystemCursor.ResizeNESW => "_windowResizeNorthEastSouthWestCursor",
            SystemCursor.Text => "IBeamCursor",
            _ => "arrowCursor"
        };

        var selector = Selector(named);
        if (!Flag(Names.NSCursor, Names.respondsToSelector, selector)) selector = Selector("arrowCursor");
        return _cursors[index] = Retain(Get(Names.NSCursor, selector));
    }

    private void ApplyCursor()
    {
        var hidden = _mouseHeld || (_isMouseInWindow && _currentCursor == SystemCursor.None);
        ShowCursor(!hidden);
        if (!hidden && _isMouseInWindow) Set(CursorNow(), Names.set);
    }

    // NSCursor's hide and unhide are counted: each hide here is matched by one unhide.
    private void ShowCursor(bool shown)
    {
        if (shown == !_cursorHidden) return;
        Set(Names.NSCursor, shown ? Names.unhide : Names.hide);
        _cursorHidden = !shown;
    }

    [UnmanagedCallersOnly]
    private static void ResetCursorRects(nint self, nint selector)
    {
        if (s_instance is not { } platform || platform._currentCursor == SystemCursor.None) return;
        Set(self, Names.addCursorRect, GetRect(self, Names.bounds), platform.CursorNow());
    }

    // ------------------------------------------------------------ where text is typed

    // What the system shows of its own while text is typed (an input method's candidates, the
    // list of accents a held key brings up) it puts where the game says the text is going, in
    // the view's pixels from its top left (FirstRectForCharacterRange hands it on).
    private Rect _caret;
    private bool _caretKnown;

    public void UpdateTextboxRect(Rect rect, int fontSize) => TextIsAt(rect);

    private void TextIsAt(Rect rect)
    {
        if (_caretKnown && rect.X == _caret.X && rect.Y == _caret.Y && rect.Width == _caret.Width && rect.Height == _caret.Height) return;

        _caret = rect;
        _caretKnown = true;

        // The system asks again where the text is.
        if (_view == 0) return;
        var pool = PoolPush();
        var context = Get(_view, Names.inputContext);
        if (context != 0) Set(context, Names.invalidateCharacterCoordinates);
        PoolPop(pool);
    }

    // ------------------------------------------------------------ links

    public void OpenURL(string url)
    {
        var pool = PoolPush();
        var link = Get(Names.NSURL, Names.URLWithString, Text(url));
        if (link != 0) Flag(Get(Names.NSWorkspace, Names.sharedWorkspace), Names.openURL, link);
        else NoZ.Log.Warning($"Not a link: {url}");
        PoolPop(pool);
    }

    // ------------------------------------------------------------ the rest of IPlatform

    public INetTransport? CreateUdpTransport(in NetAddress bind) => new UdpTransport(bind);

    public nint GetGraphicsProcAddress(string name) => 0;

    public bool IsMobile => false;

    public void Log(string message) => System.Diagnostics.Debug.WriteLine(message);

    // ------------------------------------------------------------ files

    // The engine's desktop files (DesktopFiles): persistent data in the user's Library/Application
    // Support (.NET's local application data on a Mac), or NOZ_DATA_DIR when it is set.
    public Stream? OpenAssetStream(AssetType type, string name, string extension, string? libraryPath = null) =>
        DesktopFiles.OpenAssetStream(type, name, extension, libraryPath);

    public Stream? LoadPersistentData(string name, string? appName = null) => DesktopFiles.LoadPersistentData(name, appName);

    public void SavePersistentData(string name, Stream data, string? appName = null) => DesktopFiles.SavePersistentData(name, data, appName);
}
