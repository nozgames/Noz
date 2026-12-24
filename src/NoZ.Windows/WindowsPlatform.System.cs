//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the engine asks of the system besides its window: the clipboard, the mouse's cursor,
//  whether an input method composes (text fields), an address to open, and where files are.
//

using static NoZ.Platform.Windows.Win32;

namespace NoZ.Platform.Windows;

public unsafe partial class WindowsPlatform
{
    // ------------------------------------------------------------ the clipboard

    public void SetClipboardText(string text)
    {
        if (!OpenClipboardSoon()) return;

        try
        {
            EmptyClipboard();

            // The system takes the memory over once it is given: it is freed here only when it
            // was not taken.
            var bytes = (nuint)((text.Length + 1) * sizeof(char));
            var memory = GlobalAlloc(GMEM_MOVEABLE, bytes);
            if (memory == 0) return;

            var target = (char*)GlobalLock(memory);
            if (target == null)
            {
                GlobalFree(memory);
                return;
            }

            text.AsSpan().CopyTo(new Span<char>(target, text.Length));
            target[text.Length] = '\0';
            GlobalUnlock(memory);

            if (SetClipboardData(CF_UNICODETEXT, memory) == 0) GlobalFree(memory);
        }
        finally
        {
            CloseClipboard();
        }
    }

    public string? GetClipboardText()
    {
        if (IsClipboardFormatAvailable(CF_UNICODETEXT) == 0 || !OpenClipboardSoon()) return null;

        try
        {
            var memory = GetClipboardData(CF_UNICODETEXT);
            if (memory == 0) return null;

            var text = (char*)GlobalLock(memory);
            if (text == null) return null;

            try { return new string(text); }
            finally { GlobalUnlock(memory); }
        }
        finally
        {
            CloseClipboard();
        }
    }

    // One program has the clipboard open at a time, and another (a clipboard manager, a remote
    // desktop) often has it for a moment just after it changed.
    private bool OpenClipboardSoon()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (OpenClipboard(_window) != 0) return true;
            Thread.Sleep(1);
        }

        NoZ.Log.Warning("The clipboard could not be opened: another program has it");
        return false;
    }

    // ------------------------------------------------------------ the cursor

    private readonly nint[] _cursors = new nint[Enum.GetValues<SystemCursor>().Length];
    private SystemCursor _currentCursor = SystemCursor.Default;
    private nint _cursorShown;

    // The cursor is the window's while the mouse is over its client area: the system asks which
    // to show each time the mouse moves there (WM_SETCURSOR). None hides it there, and so does
    // relative mode.
    public void SetCursor(SystemCursor cursor)
    {
        if (_currentCursor == cursor) return;
        _currentCursor = cursor;

        var index = (int)cursor;
        if (cursor != SystemCursor.None && _cursors[index] == 0)
        {
            _cursors[index] = LoadCursorW(0, cursor switch
            {
                SystemCursor.Move => IDC_SIZEALL,
                SystemCursor.Crosshair => IDC_CROSS,
                SystemCursor.Wait => IDC_WAIT,
                SystemCursor.ResizeEW => IDC_SIZEWE,
                SystemCursor.ResizeNS => IDC_SIZENS,
                SystemCursor.ResizeNWSE => IDC_SIZENWSE,
                SystemCursor.ResizeNESW => IDC_SIZENESW,
                SystemCursor.Text => IDC_IBEAM,
                _ => IDC_ARROW
            });
        }

        _cursorShown = cursor == SystemCursor.None ? 0 : _cursors[index];

        // At once where the mouse is over the window now; it is otherwise another program's
        // cursor, and not to be touched.
        if (!_relativeGrabbed && IsMouseOverClient()) Win32.SetCursor(_cursorShown);
    }

    private bool IsMouseOverClient()
    {
        if (_window == 0) return false;
        if (GetCapture() == _window) return true;

        WinPoint at;
        if (GetCursorPos(&at) == 0 || WindowFromPoint(at) != _window) return false;

        ScreenToClient(_window, &at);
        return at.X >= 0 && at.Y >= 0 && at.X < WindowSize.X && at.Y < WindowSize.Y;
    }

    // ------------------------------------------------------------ text fields

    // The engine draws its own text fields, and what is typed reaches them as text events
    // (WM_CHAR) whether or not one is shown. An input method (Chinese, Japanese, Korean) only
    // composes for the window while a field is typed into: outside one, its keys are the game's.
    private bool _textboxVisible;
    private bool _inputMethodOff;

    public bool IsTextboxVisible => _textboxVisible;

    public void ShowTextbox(Rect rect, string text, NativeTextboxStyle style)
    {
        _textboxVisible = true;
        SetTextEntry(true);
    }

    public void HideTextbox()
    {
        _textboxVisible = false;
        SetTextEntry(false);
    }

    public void UpdateTextboxRect(Rect rect, int fontSize) { }
    public bool UpdateTextboxText(ref string text) => false;

    private void SetTextEntry(bool on)
    {
        if (_window == 0 || _inputMethodOff == !on) return;
        _inputMethodOff = !on;
        ImmAssociateContextEx(_window, 0, on ? IACE_DEFAULT : 0);
    }

    // ------------------------------------------------------------ the rest

    public void OpenURL(string url)
    {
        fixed (char* open = "open")
        fixed (char* file = url)
            ShellExecuteW(0, open, file, null, null, SW_SHOW);
    }

    public nint GetGraphicsProcAddress(string name) => 0;

    public Stream? OpenAssetStream(AssetType type, string name, string extension, string? libraryPath = null) =>
        DesktopFiles.OpenAssetStream(type, name, extension, libraryPath);

    public Stream? LoadPersistentData(string name, string? appName = null) => DesktopFiles.LoadPersistentData(name, appName);

    public void SavePersistentData(string name, Stream data, string? appName = null) => DesktopFiles.SavePersistentData(name, data, appName);

    public void Log(string message) => System.Diagnostics.Debug.WriteLine(message);
}
