//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A window where it was last time (WindowPlace, PlatformConfig.Place): the display by its name,
//  the client area's place on that display and its size, maximized or not. Put back only on a
//  display there is now, and wholly inside that display's work area (smaller if the display is now
//  smaller, moved in if it reaches out); with the display gone, the window opens where it would
//  have anyway.
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static NoZ.Platform.Windows.Win32;

namespace NoZ.Platform.Windows;

public unsafe partial class WindowsPlatform
{
    // MONITORINFOEXW: MONITORINFO (40 bytes), then the display's name, 32 characters.
    private const int MonitorInfoExSize = 104, MonitorNameOffset = 40, MonitorNameLength = 32;

    public WindowPlace? GetWindowPlace()
    {
        if (_window == 0) return null;

        // As it comes back from full screen (the placement saved then) or from maximized.
        WindowPlacement placement;
        if (IsFullscreen)
            placement = _windowed;
        else
        {
            placement = new WindowPlacement { Length = (uint)sizeof(WindowPlacement) };
            if (GetWindowPlacement(_window, &placement) == 0) return null;
        }
        var maximized = placement.ShowCommand == SW_SHOWMAXIMIZED
            || (placement.ShowCommand == SW_SHOWMINIMIZED && (placement.Flags & WPF_RESTORETOMAXIMIZED) != 0);

        // The placement's rectangle is in workspace coordinates (from the primary display's work
        // area), the frame's: the desktop's, then the client area inside it.
        var frame = placement.NormalPosition;
        var primary = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        GetMonitorInfoW(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY), &primary);
        frame.Left += primary.Work.Left; frame.Right += primary.Work.Left;
        frame.Top += primary.Work.Top; frame.Bottom += primary.Work.Top;

        var border = new WinRect();
        AdjustWindowRectExForDpi(&border, _style, 0, _exStyle, GetDpiForWindow(_window));

        var info = stackalloc byte[MonitorInfoExSize];
        if (!ReadMonitor(MonitorFromRect(&frame, MONITOR_DEFAULTTONEAREST), info)) return null;
        var display = ((MonitorInfo*)info)->Monitor;

        return new WindowPlace
        {
            Monitor = MonitorName(info),
            X = frame.Left - border.Left - display.Left,
            Y = frame.Top - border.Top - display.Top,
            Width = frame.Width - border.Width,
            Height = frame.Height - border.Height,
            Maximized = maximized,
        };
    }

    // The window where it was (Init, before it is shown): false, and nothing moved, when the
    // display it was on is not there.
    private bool Restore(in WindowPlace place)
    {
        if (place.Width <= 0 || place.Height <= 0) return false;

        var info = stackalloc byte[MonitorInfoExSize];
        if (!FindMonitor(place.Monitor, info))
        {
            NoZ.Log.Info($"The window's display {place.Monitor} is not there: placed as new");
            return false;
        }
        var display = ((MonitorInfo*)info)->Monitor;
        var work = ((MonitorInfo*)info)->Work;

        Place(display.Left + place.X, display.Top + place.Y, place.Width, place.Height);

        // What shows of the frame (without the invisible borders the system sizes by), inside the
        // work area; the client area moved and sized by as much.
        var frame = VisibleFrame();
        var fitted = WindowPlace.FitInside(new RectInt(frame.Left, frame.Top, frame.Width, frame.Height),
            new RectInt(work.Left, work.Top, work.Width, work.Height));
        if (fitted.X != frame.Left || fitted.Y != frame.Top || fitted.Width != frame.Width || fitted.Height != frame.Height)
        {
            var client = WindowPosition;
            Place(client.X + fitted.X - frame.Left, client.Y + fitted.Y - frame.Top,
                WindowSize.X - (frame.Width - fitted.Width), WindowSize.Y - (frame.Height - fitted.Height));
        }
        return true;
    }

    private WinRect VisibleFrame()
    {
        WinRect frame;
        if (DwmGetWindowAttribute(_window, DWMWA_EXTENDED_FRAME_BOUNDS, &frame, (uint)sizeof(WinRect)) != 0 || frame.Width <= 0)
            GetWindowRect(_window, &frame);
        return frame;
    }

    // ------------------------------------------------------------ displays

    private static bool ReadMonitor(nint monitor, byte* info)
    {
        if (monitor == 0) return false;
        new Span<byte>(info, MonitorInfoExSize).Clear();
        *(uint*)info = MonitorInfoExSize;
        return GetMonitorInfoExW(monitor, info) != 0;
    }

    private static string MonitorName(byte* info)
    {
        var name = new ReadOnlySpan<char>(info + MonitorNameOffset, MonitorNameLength);
        var end = name.IndexOf('\0');
        return new string(end >= 0 ? name[..end] : name);
    }

    // The display with that name, its MONITORINFOEXW in `info`.
    private static bool FindMonitor(string? name, byte* info)
    {
        if (string.IsNullOrEmpty(name)) return false;
        var search = new MonitorSearch { Info = info };
        fixed (char* wanted = name)
        {
            search.Name = wanted;
            search.NameLength = name.Length;
            EnumDisplayMonitors(0, null, &MonitorFound, (nint)(&search));
        }
        return search.Found;
    }

    private struct MonitorSearch
    {
        public char* Name;
        public int NameLength;
        public byte* Info;
        public bool Found;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MonitorFound(nint monitor, nint dc, WinRect* rect, nint data)
    {
        var search = (MonitorSearch*)data;
        if (!ReadMonitor(monitor, search->Info)) return 1;

        var name = new ReadOnlySpan<char>(search->Info + MonitorNameOffset, MonitorNameLength);
        var end = name.IndexOf('\0');
        if (end >= 0) name = name[..end];
        if (!name.Equals(new ReadOnlySpan<char>(search->Name, search->NameLength), StringComparison.OrdinalIgnoreCase)) return 1;

        search->Found = true;
        return 0;   // no further
    }
}
