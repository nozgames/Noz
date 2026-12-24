//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Background windows (PlatformConfig.Background), for games started by tools and tests while
//  someone types elsewhere:
//    - never activatable (WS_EX_NOACTIVATE, given as the window is made),
//    - shown without being activated (SW_SHOWNA),
//    - at the bottom of the z-order (SetWindowPos HWND_BOTTOM, always with SWP_NOACTIVATE),
//    - not minimized: a minimized window has no client area, so nothing would render,
//    - no relative mouse mode or mouse capture (SetRelativeMouseMode / SetMouseCapture refuse),
//    - if it is made the foreground window anyway, it goes back to the bottom and hands the
//      foreground back to the window that had it (TrackForeground, every PollEvents).
//
//  NOZ_REAL_INPUT=1 (environment) makes a background window one that a check can drive with
//  real window messages (PostMessage of WM_KEYDOWN, WM_MOUSEMOVE, WM_LBUTTONDOWN, ...): it is
//  still never activated, but the application is told it has focus, relative mouse mode and
//  capture are allowed, and relative mode leaves the person's cursor alone (no raw input, no
//  clip, no hiding): its motion is the posted WM_MOUSEMOVE positions, one from the next.
//

using static NoZ.Platform.Windows.Win32;

namespace NoZ.Platform.Windows;

public unsafe partial class WindowsPlatform
{
    private bool _background;
    private bool _realInput;
    private nint _otherForeground;  // the last foreground window that was not ours
    private bool _wasForeground;

    public bool HasInputFocus => _window != 0 && GetFocus() == _window;

    public bool IsForegroundWindow => _window != 0 && GetForegroundWindow() == _window;

    // The refresh rate of the monitor the window is on: its device name (MONITORINFOEXW, 104
    // bytes, szDevice at 40) and that device's current mode (DEVMODEW, 220 bytes: dmSize at 68,
    // dmDisplayFrequency at 184). Whole hertz, as the mode lists it (59 or 60 for 59.94).
    public float DisplayRefreshRate
    {
        get
        {
            if (_window == 0) return 0f;
            var info = stackalloc byte[104];
            new Span<byte>(info, 104).Clear();
            *(uint*)info = 104;
            if (GetMonitorInfoExW(MonitorFromWindow(_window, MONITOR_DEFAULTTONEAREST), info) == 0) return 0f;
            var mode = stackalloc byte[220];
            new Span<byte>(mode, 220).Clear();
            *(ushort*)(mode + 68) = 220;
            if (EnumDisplaySettingsW((char*)(info + 40), -1, mode) == 0) return 0f;     // ENUM_CURRENT_SETTINGS
            var hz = *(uint*)(mode + 184);
            return hz > 1 ? hz : 0f;
        }
    }

    private void ShowInBackground(bool show)
    {
        _otherForeground = GetForegroundWindow();
        if (!show) return;

        SendToBottom();
        ShowWindow(_window, SW_SHOWNA);
        SendToBottom();
    }

    private bool RefuseMouseGrab(bool enabled) => enabled && _background && !_realInput && !HasInputFocus;

    // Every PollEvents of a background window: remembers who has the foreground, and if it is
    // us, gives it back.
    private void TrackForeground()
    {
        if (!_background || _window == 0) return;

        var foreground = GetForegroundWindow();
        if (foreground != _window)
        {
            if (foreground != 0) _otherForeground = foreground;
            _wasForeground = false;
            return;
        }

        if (_wasForeground) return;   // tried once already for this activation
        _wasForeground = true;

        if (!_realInput)
        {
            SetRelativeMouseMode(false);
            if (_captureWanted) SetMouseCapture(false);
        }
        SendToBottom();
        var back = _otherForeground != 0 && IsWindow(_otherForeground) != 0 && SetForegroundWindow(_otherForeground) != 0;
        NoZ.Log.Warning(back
            ? "Background window got the foreground; handed it back"
            : "Background window got the foreground and could not hand it back");
    }

    private void SendToBottom()
    {
        if (_window == 0) return;
        if (SetWindowPos(_window, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER) == 0)
            NoZ.Log.Warning($"SetWindowPos(HWND_BOTTOM) failed: {System.Runtime.InteropServices.Marshal.GetLastSystemError()}");
    }
}
