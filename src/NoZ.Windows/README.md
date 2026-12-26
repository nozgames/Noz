# NoZ.Windows

The engine's own desktop platform for Windows: a Win32 `IPlatform` (`WindowsPlatform`) and a
WASAPI `IAudioDriver` (`WasapiAudioDriver`), written against the system itself. No packages and
no native libraries: `Win32.cs` declares every function it calls with arguments that need no
marshalling (`DisableRuntimeMarshalling`), COM (WASAPI) is called by vtable index through
`delegate* unmanaged`, and the window procedure is an `UnmanagedCallersOnly` function pointer,
so it is the same under Native AOT.

```csharp
Platform = new WindowsPlatform(),
AudioBackend = new WasapiAudioDriver(),
Graphics = new GraphicsConfig { Driver = new D3D12GraphicsDriver() },   // takes WindowHandle (the HWND)
```

## Files

| File | What |
|------|------|
| `WindowsPlatform.cs` | The window (class, styles, dark title bar, placement, per-monitor DPI v2, full screen as a borderless window), the message loop, the window procedure, frames drawn from a timer while the system holds the thread (moving/sizing, `SetResizeCallback`), Ctrl+C / console close as a quit, the frame limiter (`SetPowerMode`) |
| `WindowsPlatform.Input.cs` | Keys by scan code (position: WASD on any layout), AltGr, Alt+F4, both-Shift release; text from `WM_CHAR`/`WM_UNICHAR` (ASCII strings cached, no allocation); mouse buttons with click counts, wheel, capture, enter/leave; **relative mouse mode** |
| `WindowsPlatform.Background.cs` | `PlatformConfig.Background` windows and `NOZ_REAL_INPUT` |
| `WindowsPlatform.Place.cs` | A window opened where it was (`PlatformConfig.Place`, `GetWindowPlace`) |
| `WindowsPlatform.Gamepad.cs` | XInput's four slots and four for PlayStation pads (`PlatformConfig.Gamepads`): the pad in use (`GamepadPick`) as a `GamepadReport`, turned into events by the engine's `GamepadEvents.Diff` (the conversion the diagnostics' fake pad shares), and read again when asked (`ReadGamepad`); one found or lost is a `GamepadConnected` / `GamepadDisconnected` event, every button let go first. A thread of its own looks for new pads and tells the motors ([PadFocus.md](../../docs/PadFocus.md) has the rumble's maths) |
| `HidPad.cs` | A PlayStation pad through HID: found by its path, opened shared, a thread that waits for each report (`SonyPad` reads it), its motors, gone when the reading fails |
| `WindowsPlatform.System.cs` | Clipboard, cursors, input method on/off for text fields, `OpenURL`, asset and persistent-data files (`DesktopFiles` in the engine) |
| `WasapiAudioDriver.cs` | Shared-mode event-driven stream on the default output, fed by its own thread from the engine's `SoftwareMixer` |
| `Win32.cs` | The bindings |

## Events

The window procedure only notes events into a preallocated list; `PollEvents` hands them to the
engine in order after the queue is empty, so nothing the engine throws passes through system
code. Wheel and relative motion are summed per poll into one event each. Nothing on the
per-frame path allocates; every import is bound at `Init` (`PrelinkImports`) so a JIT run's
first key or click does not allocate a stub mid-game.

`PumpMessages` reads and answers the queue as `PollEvents` does but delivers nothing: the
start (`Application.Init`, the D3D12 driver's `Init`) calls it between its long steps, so the
window, shown first, never goes unanswered while the rest is made (docs/EditorStartup.md);
what it noted reaches the engine at the first frame's `PollEvents`.

Sizes and positions are client-area pixels; `DisplayScale` is `GetDpiForWindow / 96`.

## Full screen

`SetFullscreen(true)` (an application calls `Application.SetFullscreen`, done between two frames)
takes the frame off the window and lays it over the whole display it is mostly on
(`MonitorFromWindow`), task bar included. The display's mode is never changed and DXGI's own
Alt+Enter is off (`MakeWindowAssociation` in the D3D12 driver), so the swap chain only changes
size, with the same flags. The window is not topmost: it stays behind when it loses the focus.
The engine hears one `Resize` each way. `SetFullscreen(false)` puts back the window's placement,
maximized or not. If the displays change or the shell moves the window, it covers the display it
is on again at the next `PollEvents`. `WindowedPosition` and `WindowedSize` are the window's
throughout: save those. A saved place on no display (unplugged since) opens in the middle of one
that is there. `PlatformConfig.Fullscreen` starts full screen.

Alt+Enter is the engine's (`Input.FullscreenKey`, for an application that wants it): eaten before
anything reads Enter, and counted once however long it is held. `FullscreenWindowTests`
(`tests/NoZ.Engine.Tests/Platform`) checks all this with a real window on a desktop of its own, unseen.

## Title bar

`PlatformConfig.DarkCaption` (from `ApplicationConfig`) makes the title bar dark, with the
system's own buttons (`DwmSetWindowAttribute`, `DWMWA_USE_IMMERSIVE_DARK_MODE`, 20, or 19 on
Windows 10 before 2004; nothing on older systems). `CaptionColor` then paints the bar and the
window's border in that colour from Windows 11 (`DWMWA_CAPTION_COLOR` / `DWMWA_BORDER_COLOR`), so
a strip of the same colour at the top of the client area reads as one with it (the editor uses
its toolbar's `EditorStyle.Palette.Panel`). Both are set
right after `CreateWindowExW`, before the window is first shown, so it never shows light; what the
system refuses is left out quietly. On a Mac, `DarkCaption` gives the window the dark appearance.

`BackgroundColor` is the window class's fill (a solid brush; black when unset), what the window
shows before its first frame is presented: the editor's workspace grey.

## Relative mouse mode

`SetRelativeMouseMode(true)` registers the mouse for raw input (`WM_INPUT`, the device's own
counts, no pointer acceleration; absolute devices such as remote desktop are turned into
deltas), hides the cursor over the client area and clips it to one pixel at the client's
centre. The clip is taken again whenever the window is the foreground one and the system let
it go (activation changes, moves, resizes). Absolute `MouseMove` events are not sent while
relative. Losing focus turns relative mode off (as before).

## Background windows

`PlatformConfig.Background` (`--background`): the window has `WS_EX_NOACTIVATE`, is shown with
`SW_SHOWNA` at the bottom of the z-order, refuses relative mode and capture, never tells the
application it has focus, and if it becomes the foreground window anyway it hands the
foreground back (`TrackForeground`). It still renders and screenshots work.

`NOZ_REAL_INPUT=1` (environment) on a background run: the window is still never activated,
but the application is told it has focus, relative mode and capture are allowed, and relative
mode leaves the real cursor alone (no raw input, no clip, no hiding): motion is the difference
between posted `WM_MOUSEMOVE` positions. A check can then drive the game with real window
messages (`PostMessage` of `WM_KEYDOWN`/`WM_KEYUP` with scan codes in lParam, `WM_MOUSEMOVE`,
`WM_LBUTTONDOWN`, ...), proving the platform's input path end to end.

## The window where it was

`PlatformConfig.Place` (an application's `WindowPlace`, saved from `GetWindowPlace` as it
closed): the window opens on that display by its name, at that place and size, maximized if it
was, wholly inside the display's work area; with the display gone, as if there were no place. An
application that saves only `WindowedPosition` and `WindowedSize` gives X, Y, Width and Height
instead.

## Audio

`SoftwareMixer` (engine, `src/NoZ.Engine/Audio/SoftwareMixer.cs`) mixes 104 voices at 44.1 kHz
stereo float with per-voice left/right gains, linear-interpolated pitch, one music track that
cross-fades (0.5 s) into the next or out when stopped, Master/Sound/Music volumes and a soft
clip. `Audio.Muted` mixes as usual and writes silence. The WASAPI stream is opened at 44.1 kHz
with `AUTOCONVERTPCM` so the system converts to the device's rate; 40 ms buffer; the default
device is re-checked about once a second (no allocation) and the stream reopened when it
changes or fails; with no device it retries every 2 s, and the voices go on unheard until then (`NoOutput`).

## Not here

Touch, pen and trackpad pinch events are not produced (on Windows a precision touchpad pinch
arrives as Ctrl+wheel, which passes through as wheel; touch screens arrive as the mouse).
There is no system file dialog here (the editor has its own, `NativeFileDialog`).
