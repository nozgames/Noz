# NoZ.MacOS: the macOS platform

`MacPlatform` implements `IPlatform` and `IMetalPlatform` on AppKit, and `AppleAudioDriver`
implements `IAudioDriver` on a Core Audio output unit, for macOS on Apple silicon. A game picks
them when `OperatingSystem.IsMacOS()` in its start-up, with the Metal graphics
driver (`src/NoZ.Metal`). Building, deploying and running it on a Mac is the game's own.

No package of bindings and no Apple workload. AppKit is Objective-C, reached through the runtime's
C functions and `objc_msgSend` cast to each message's signature (`../NoZ.Apple/ObjC.cs`, one source
shared with the Metal driver and compiled into each project). Our own classes (the window, its
view, the delegates) are made at run time from `[UnmanagedCallersOnly]` functions. Core Audio is
plain C. So this compiles on Windows and runs on a Mac.

## Files

| File | Contents |
|------|----------|
| `MacPlatform.cs` | The application, the window, the loop (`PollEvents`, `RunLoop`), size and place, full screen, focus, the Metal layer, the delegates' methods, quit (window close, Cmd+Q, SIGTERM/SIGINT/SIGHUP). |
| `MacPlatform.Input.cs` | Keys (by place on the keyboard), modifiers, text and the system's text input (`NSTextInputClient`), mouse buttons, moves and wheel, relative mouse mode, trackpad pinch. |
| `MacPlatform.System.cs` | Pasteboard, cursors, where text is typed, links, UDP (the engine's `UdpTransport`), asset files and persistent data (the engine's `DesktopFiles`, `NOZ_DATA_DIR`). |
| `MacPlatform.Selectors.cs` | Every AppKit class and selector used, looked up once, and our four classes: `NoZApplicationDelegate`, `NoZWindowDelegate`, `NoZWindow`, `NoZView`. |
| `AppleAudioDriver.cs` | The default output unit, fed by the engine's `SoftwareMixer`. |
| `../NoZ.Apple/ObjC.cs` | The Objective-C runtime: classes, selectors, message shapes, `MakeClass`, NSString. |

## Design

- **No `[NSApp run]`.** The engine keeps its own loop. Each frame `PollEvents` takes the waiting
  events (`nextEventMatchingMask:`) and sends each on its way. The view and the delegates only
  note what happened as `PlatformEvent`s in a preallocated list, and `PollEvents` hands them to
  the engine in order. While AppKit holds the thread (a window being sized, a menu open), an
  `NSTimer` in the common run loop modes draws frames through the resize callback.
- **Pools.** Each frame runs inside an autorelease pool of its own (`RunLoop`), and so does each
  `PollEvents`; the Metal driver pushes its own per frame inside that.
- **Points and pixels.** The window is made, sized (`SetWindowSize`, diag `window w h`) and placed
  in points. `WindowSize` is in pixels (`convertRectToBacking:`), which the Metal
  driver sizes the layer's drawable to; `DisplayScale` is the window's `backingScaleFactor`.
  Mouse positions are in pixels from the view's top left.
- **Keys** are known by their place on the keyboard (the system's key codes), as Windows' scan codes
  are, so WASD is the same four keys on any layout. Modifiers come from `flagsChanged:`, each of
  a pair by its own bit; one released while another app had the keyboard is let go of at the
  next event that says it isn't held. What a key types comes as `TextInput`. While a text field is
  open (`ShowTextbox`), keys go through `interpretKeyEvents:`, so dead keys, held-key accents and
  input methods work.
- **Relative mouse mode** (the FPS camera). `SetRelativeMouseMode(true)` is kept as asked, and
  the mouse is held only while the window is the key window of the active app: the
  cursor is warped to the view's middle, hidden, and detached from the mouse
  (`CGAssociateMouseAndMouseCursorPosition(false)`), and each mouse event's `deltaX`/`deltaY`
  comes as `MouseRelativeMove`. Losing the key window lets it go, and the engine hears
  `WindowUnfocus`.
- **Full screen** is the system's own (`toggleFullScreen:`, a space of its own), from
  `SetFullscreen`, the green button or Ctrl+Cmd+F; `IsFullscreen` follows whichever it was. A
  change asked while one is on its way is made after it. `WindowedPosition` and `WindowedSize`
  (points, as `PlatformConfig` takes them) are the window's throughout: save those. A held mouse
  is put in the new middle, that jump left out of its motion.
- **Background windows** (`PlatformConfig.Background`, `--background`). The app is an accessory
  (no Dock icon, no menu bar), the window is put behind every other with `orderBack:` and never
  activates the app, `NoZWindow` can't become the key or main window, relative mode and capture
  are refused, and no `WindowFocus` is sent. The window still draws.
- **Trackpad pinch.** `magnifyWithEvent:` becomes `PinchBegin`, `PinchUpdate` (scale
  `1 + magnification`) and `PinchEnd`.
- **Audio.** Core Audio's default output unit (it follows the output the user picks) asks for
  interleaved stereo float at 44.1 kHz, with a 1024-frame cycle asked of the device. The render
  callback runs on Core Audio's I/O thread and has the engine's `SoftwareMixer` write into the
  unit's buffer: 104 voices, per-voice left and right gains, linear interpolation for pitch, the
  music track with its half-second cross-fade, the Master, Sound and Music volumes, and a soft
  clip above 0.8. `Audio.Muted` (`--mute`) mixes silence with everything still running. Nothing in the callback allocates.
  With no output unit at the start it is asked for again every 2 s, and the voices go on unheard until then (`NoOutput`).
- **Zero allocations per frame.** Events go into preallocated lists, typed ASCII characters use a
  table of strings made once, and the CoreGraphics mouse functions are function pointers looked up
  at start. A game's `--alloc-check` passes on the Mac.

## Not here

- **Gamepads.** No GameController support: a game reads no gamepad input. `PlatformConfig.Gamepads`
  is ignored.
- **Unseen windows.** A window that is covered, minimized or behind a locked screen runs as fast as
  it can; there is no throttle while it isn't seen.
- **Editor.** The editor stays on Windows.
