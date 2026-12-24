//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// Nothing here is marshalled: every argument is a number or a pointer as the system takes it,
// and the compiler refuses a signature that would need more. The same under Native AOT.
[assembly: DisableRuntimeMarshalling]

namespace NoZ.Platform.Windows;

// Everything the platform calls of Windows: the functions, the structs they take and the
// numbers, as the Windows SDK's headers have them (winuser.h, wingdi.h, imm.h, xinput.h).
// A handle is the pointer it is (nint); a BOOL is an int, zero for no; text is UTF-16 by pointer.
internal static unsafe class Win32
{
    // ------------------------------------------------------------ messages

    public const uint WM_DESTROY = 0x0002, WM_MOVE = 0x0003, WM_SIZE = 0x0005, WM_ACTIVATE = 0x0006, WM_SETFOCUS = 0x0007, WM_KILLFOCUS = 0x0008;
    public const uint WM_PAINT = 0x000F, WM_CLOSE = 0x0010, WM_QUIT = 0x0012, WM_ENDSESSION = 0x0016, WM_ERASEBKGND = 0x0014;
    public const uint WM_SETCURSOR = 0x0020, WM_GETMINMAXINFO = 0x0024, WM_DISPLAYCHANGE = 0x007E, WM_DEVICECHANGE = 0x0219;
    public const uint WM_INPUT = 0x00FF;
    public const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102;
    public const uint WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105, WM_SYSCHAR = 0x0106, WM_UNICHAR = 0x0109;
    public const uint WM_SYSCOMMAND = 0x0112, WM_TIMER = 0x0113;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203;
    public const uint WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
    public const uint WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208;
    public const uint WM_MOUSEWHEEL = 0x020A, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C, WM_MOUSEHWHEEL = 0x020E;
    public const uint WM_ENTERMENULOOP = 0x0211, WM_EXITMENULOOP = 0x0212, WM_CAPTURECHANGED = 0x0215;
    public const uint WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
    public const uint WM_MOUSELEAVE = 0x02A3;
    public const uint WM_DPICHANGED = 0x02E0, WM_GETDPISCALEDSIZE = 0x02E4;

    public const uint UNICODE_NOCHAR = 0xFFFF;
    public const nuint SIZE_MINIMIZED = 1;
    public const nuint SC_KEYMENU = 0xF100;
    public const int HTCLIENT = 1;
    public const int WHEEL_DELTA = 120;
    public const nuint WA_INACTIVE = 0;

    // ------------------------------------------------------------ numbers

    public const uint CS_OWNDC = 0x0020;
    public const uint WS_OVERLAPPED = 0x00000000, WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000;
    public const uint WS_THICKFRAME = 0x00040000, WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000;
    public const uint WS_POPUP = 0x80000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_CLIPSIBLINGS = 0x04000000;
    public const uint WS_EX_NOACTIVATE = 0x08000000;
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const int CW_USEDEFAULT = unchecked((int)0x80000000);

    public const int SW_SHOWMINIMIZED = 2, SW_SHOWMAXIMIZED = 3, SW_SHOWNOACTIVATE = 4, SW_SHOW = 5, SW_SHOWNA = 8;
    public const uint WPF_RESTORETOMAXIMIZED = 2;
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020, SWP_NOOWNERZORDER = 0x0200;
    public const nint HWND_BOTTOM = 1;
    public const uint PM_REMOVE = 1, PM_NOREMOVE = 0;
    public const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;
    public const uint DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    public const uint CF_UNICODETEXT = 13;
    public const uint GMEM_MOVEABLE = 2;
    public const uint MAPVK_VK_TO_VSC_EX = 4;
    public const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_F4 = 0x73, VK_PROCESSKEY = 0xE5, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
    public const uint IMAGE_ICON = 1, LR_DEFAULTSIZE = 0x40, LR_SHARED = 0x8000;
    public const int SM_CXSMICON = 49, SM_CYSMICON = 50;
    public const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
    public const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;
    public const uint USER_TIMER_MINIMUM = 10;
    public const int BlackBrush = 4;
    public const uint IACE_DEFAULT = 0x0010;
    public const uint TME_LEAVE = 0x00000002;

    // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
    public const nint DpiPerMonitorV2 = -4;

    // IDC_*: the system's cursors, by number.
    public const int IDC_ARROW = 32512, IDC_IBEAM = 32513, IDC_WAIT = 32514, IDC_CROSS = 32515;
    public const int IDC_SIZENWSE = 32642, IDC_SIZENESW = 32643, IDC_SIZEWE = 32644, IDC_SIZENS = 32645, IDC_SIZEALL = 32646;

    // Raw input (the mouse's own counts, for relative mouse mode): the generic desktop page's
    // mouse, a RAWINPUT's header and its RAWMOUSE.
    public const ushort HID_USAGE_PAGE_GENERIC = 0x01, HID_USAGE_GENERIC_MOUSE = 0x02;
    public const uint RIDEV_REMOVE = 0x00000001;
    public const uint RID_INPUT = 0x10000003;
    public const uint RIM_TYPEMOUSE = 0;
    public const ushort MOUSE_MOVE_ABSOLUTE = 0x01, MOUSE_VIRTUAL_DESKTOP = 0x02;

    // ------------------------------------------------------------ structs

    [StructLayout(LayoutKind.Sequential)]
    public struct WndClassEx
    {
        public uint Size, Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Msg
    {
        public nint Window;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public WinPoint Point;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WinPoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WinSize { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WinRect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MinMaxInfo { public WinPoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowPlacement
    {
        public uint Length, Flags, ShowCommand;
        public WinPoint MinPosition, MaxPosition;
        public WinRect NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo
    {
        public uint Size;
        public WinRect Monitor, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RawInputHeader
    {
        public uint Type, Size;
        public nint Device;
        public nuint WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RawMouse
    {
        public ushort Flags;
        public ushort Reserved;
        public ushort ButtonFlags, ButtonData;
        public uint RawButtons;
        public int LastX, LastY;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RawInputMouse
    {
        public RawInputHeader Header;
        public RawMouse Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TrackMouseEventInfo
    {
        public uint Size, Flags;
        public nint Track;
        public uint HoverTime;
    }

    // XINPUT_STATE
    [StructLayout(LayoutKind.Sequential)]
    public struct XInputState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    // XINPUT_VIBRATION: the slow heavy motor and the quick light one.
    [StructLayout(LayoutKind.Sequential)]
    public struct XInputVibration
    {
        public ushort Left, Right;
    }

    // ------------------------------------------------------------ functions

    private const string User = "user32.dll", Kernel = "kernel32.dll", Imm = "imm32.dll";

    [DllImport(Kernel)] public static extern nint GetModuleHandleW(char* name);
    [DllImport(Kernel)] public static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport(Kernel)] public static extern void* GlobalLock(nint memory);
    [DllImport(Kernel)] public static extern int GlobalUnlock(nint memory);
    [DllImport(Kernel)] public static extern nint GlobalFree(nint memory);
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint milliseconds);
    [DllImport("gdi32.dll")] public static extern nint GetStockObject(int index);
    [DllImport("gdi32.dll")] public static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] public static extern int DeleteObject(nint obj);
    [DllImport("shell32.dll")] public static extern nint ShellExecuteW(nint window, char* operation, char* file, char* parameters, char* directory, int show);

    [DllImport(User)] public static extern int SetProcessDpiAwarenessContext(nint context);
    [DllImport(User)] public static extern nint GetForegroundWindow();
    [DllImport(User)] public static extern int SetForegroundWindow(nint window);
    [DllImport(User)] public static extern uint SendInput(uint count, void* inputs, int size);
    [DllImport(User)] public static extern nint GetFocus();
    [DllImport(User)] public static extern int IsWindow(nint window);
    [DllImport(User)] public static extern ushort RegisterClassExW(WndClassEx* windowClass);
    [DllImport(User)] public static extern int UnregisterClassW(char* className, nint instance);
    [DllImport(User)] public static extern nint CreateWindowExW(uint exStyle, char* className, char* title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport(User)] public static extern int DestroyWindow(nint window);
    [DllImport(User)] public static extern nint DefWindowProcW(nint window, uint message, nuint wParam, nint lParam);
    [DllImport(User)] public static extern int PeekMessageW(Msg* message, nint window, uint first, uint last, uint remove);
    [DllImport(User)] public static extern int TranslateMessage(Msg* message);
    [DllImport(User)] public static extern nint DispatchMessageW(Msg* message);
    [DllImport(User)] public static extern int PostMessageW(nint window, uint message, nuint wParam, nint lParam);
    [DllImport(User)] public static extern int GetMessageTime();
    [DllImport(User)] public static extern int ShowWindow(nint window, int command);
    [DllImport(User)] public static extern int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport(User)] public static extern int GetClientRect(nint window, WinRect* rect);
    [DllImport(User)] public static extern int GetWindowRect(nint window, WinRect* rect);
    [DllImport(User)] public static extern int ClientToScreen(nint window, WinPoint* point);
    [DllImport(User)] public static extern int ScreenToClient(nint window, WinPoint* point);
    [DllImport(User)] public static extern int GetCursorPos(WinPoint* point);
    [DllImport(User)] public static extern int SetCursorPos(int x, int y);
    [DllImport(User)] public static extern nint WindowFromPoint(WinPoint point);
    [DllImport(User)] public static extern int ClipCursor(WinRect* rect);
    [DllImport(User)] public static extern int GetClipCursor(WinRect* rect);
    [DllImport(User)] public static extern int ValidateRect(nint window, WinRect* rect);
    [DllImport(User)] public static extern uint GetDpiForWindow(nint window);
    [DllImport(User)] public static extern int AdjustWindowRectExForDpi(WinRect* rect, uint style, int menu, uint exStyle, uint dpi);
    [DllImport(User)] public static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport(User)] public static extern nint SetWindowLongPtrW(nint window, int index, nint value);
    [DllImport(User)] public static extern int GetWindowPlacement(nint window, WindowPlacement* placement);
    [DllImport(User)] public static extern int SetWindowPlacement(nint window, WindowPlacement* placement);
    [DllImport(User)] public static extern int IsZoomed(nint window);
    [DllImport(User)] public static extern int IsIconic(nint window);
    [DllImport(User)] public static extern nint MonitorFromRect(WinRect* rect, uint flags);
    [DllImport(User)] public static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport(User)] public static extern nint MonitorFromPoint(WinPoint point, uint flags);
    [DllImport(User)] public static extern int EnumDisplayMonitors(nint dc, WinRect* clip, delegate* unmanaged[Stdcall]<nint, nint, WinRect*, nint, int> callback, nint data);
    [DllImport(User)] public static extern int GetMonitorInfoW(nint monitor, MonitorInfo* info);
    [DllImport(User, EntryPoint = "GetMonitorInfoW")] public static extern int GetMonitorInfoExW(nint monitor, byte* infoEx);
    [DllImport(User)] public static extern int EnumDisplaySettingsW(char* device, int mode, byte* devMode);
    [DllImport(User)] public static extern nuint SetTimer(nint window, nuint id, uint milliseconds, nint procedure);
    [DllImport(User)] public static extern int KillTimer(nint window, nuint id);
    [DllImport(User)] public static extern nint LoadCursorW(nint instance, nint name);
    [DllImport(User)] public static extern nint SetCursor(nint cursor);
    [DllImport(User)] public static extern nint LoadImageW(nint instance, nint name, uint type, int width, int height, uint flags);
    [DllImport(User)] public static extern int GetSystemMetrics(int index);
    [DllImport(User)] public static extern nint SetCapture(nint window);
    [DllImport(User)] public static extern int ReleaseCapture();
    [DllImport(User)] public static extern nint GetCapture();
    [DllImport(User)] public static extern uint GetDoubleClickTime();
    [DllImport(User)] public static extern short GetAsyncKeyState(int key);
    [DllImport(User)] public static extern uint MapVirtualKeyW(uint code, uint type);
    [DllImport(User)] public static extern int TrackMouseEvent(TrackMouseEventInfo* info);
    [DllImport(User)] public static extern int RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);
    [DllImport(User)] public static extern uint GetRawInputData(nint rawInput, uint command, void* data, uint* size, uint headerSize);
    [DllImport(User)] public static extern int OpenClipboard(nint owner);
    [DllImport(User)] public static extern int CloseClipboard();
    [DllImport(User)] public static extern int EmptyClipboard();
    [DllImport(User)] public static extern int IsClipboardFormatAvailable(uint format);
    [DllImport(User)] public static extern nint GetClipboardData(uint format);
    [DllImport(User)] public static extern nint SetClipboardData(uint format, nint memory);

    [DllImport(Imm)] public static extern int ImmAssociateContextEx(nint window, nint context, uint flags);

    // The desktop window manager (dwmapi.h): the title bar's theme and colours. Each number is
    // known from the build named; an older system answers E_INVALIDARG.
    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;   // Windows 10 1809 to 1909
    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;               // Windows 10 2004
    public const uint DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35; // Windows 11 (build 22000)
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint window, uint attribute, void* value, uint size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint window, uint attribute, void* value, uint size);

    // XInput 1.4 (Windows 8 and later, in System32): the first four controllers.
    public const uint ERROR_SUCCESS = 0;
    [DllImport("xinput1_4.dll")] public static extern uint XInputGetState(uint index, XInputState* state);
    [DllImport("xinput1_4.dll")] public static extern uint XInputSetState(uint index, XInputVibration* vibration);

    // HID devices (HidPad): their paths (cfgmgr32), what they are (hid.dll), and their reports, read and
    // written without waiting (kernel32).
    public static readonly nint InvalidHandle = -1;
    public const int ErrorIoPending = 997, HidpSuccess = 0x00110000;
    public static readonly Guid HidInterface = new(0x4D1E55B2, 0xF16F, 0x11CF, 0x88, 0xCB, 0x00, 0x11, 0x11, 0x00, 0x00, 0x30);

    [StructLayout(LayoutKind.Sequential)]
    public struct HidAttributes
    {
        public int Size;
        public ushort Vendor, Product, Version;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IoWait
    {
        public nuint Internal, InternalHigh;
        public ulong Offset;
        public nint Event;
    }

    [DllImport("cfgmgr32.dll")] public static extern uint CM_Get_Device_Interface_List_SizeW(uint* length, Guid* interfaceClass, char* device, uint flags);
    [DllImport("cfgmgr32.dll")] public static extern uint CM_Get_Device_Interface_ListW(Guid* interfaceClass, char* device, char* buffer, uint length, uint flags);
    [DllImport("hid.dll")] public static extern byte HidD_GetAttributes(nint file, HidAttributes* attributes);
    [DllImport("hid.dll")] public static extern byte HidD_GetPreparsedData(nint file, nint* parsed);
    [DllImport("hid.dll")] public static extern byte HidD_FreePreparsedData(nint parsed);
    [DllImport("hid.dll")] public static extern int HidP_GetCaps(nint parsed, ushort* caps);
    [DllImport("hid.dll")] public static extern byte HidD_GetFeature(nint file, void* report, uint length);
    [DllImport(Kernel)] public static extern nint CreateFileW(char* name, uint access, uint share, void* security, uint creation, uint flags, nint template);
    [DllImport(Kernel)] public static extern int ReadFile(nint file, void* buffer, uint length, uint* got, IoWait* overlapped);
    [DllImport(Kernel)] public static extern int WriteFile(nint file, void* buffer, uint length, uint* sent, IoWait* overlapped);
    [DllImport(Kernel)] public static extern int GetOverlappedResult(nint file, IoWait* overlapped, uint* bytes, int wait);
    [DllImport(Kernel)] public static extern int CancelIoEx(nint file, IoWait* overlapped);
    [DllImport(Kernel)] public static extern nint CreateEventW(void* security, int manualReset, int set, char* name);
    [DllImport(Kernel)] public static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport(Kernel)] public static extern int CloseHandle(nint handle);

    // The two halves of a message's lParam, signed: a position may be left of or above the
    // window while the mouse is held.
    public static int LowSigned(nint value) => (short)(value & 0xFFFF);
    public static int HighSigned(nint value) => (short)((value >> 16) & 0xFFFF);
    public static int HighSigned(nuint value) => (short)((value >> 16) & 0xFFFF);
}
