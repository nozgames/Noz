//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Lines that press a key, move the mouse and resize the window as a player does (a game hands its command
//  lines to TryCommand, as to FrameStrip):
//
//      key esc|e|tab|enter|alt+enter|space|shift|backspace|delete|up|down|left|right|f1..f12|<letter|digit>
//      mouse <x> <y> [click]
//      window [<w> <h> | <w>x<h>]
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ.Diagnostics;

public static class DiagInput
{
    public static bool TryCommand(string line, out string reply) =>
        TryKey(line, out reply) || TryMouse(line, out reply) || TryWindow(line, out reply);

    // One press through Input next frame (VirtualKeys), as a real key's.
    private static bool TryKey(string line, out string reply)
    {
        reply = "";
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !parts[0].Equals("key", StringComparison.OrdinalIgnoreCase))
            return false;
        if (parts.Length < 2)
        {
            reply = "usage: key esc|e|tab|enter|alt+enter|space|shift|backspace|delete|up|down|left|right|f1..f12|<letter|digit>";
            return true;
        }
        var name = parts[1].ToLowerInvariant();
        if (name == "alt+enter")
        {
            // Down and up at once, before the game's update: the full screen key (DisplayMode).
            Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyLeftAlt));
            Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyEnter));
            Input.ProcessEvent(PlatformEvent.KeyUp(InputCode.KeyEnter));
            Input.ProcessEvent(PlatformEvent.KeyUp(InputCode.KeyLeftAlt));
            reply = "key alt+enter pressed";
            return true;
        }
        var code = name switch
        {
            "esc" or "escape" => InputCode.KeyEscape,
            "tab" => InputCode.KeyTab,
            "enter" or "return" => InputCode.KeyEnter,
            "space" => InputCode.KeySpace,
            "shift" => InputCode.KeyLeftShift,
            "backspace" => InputCode.KeyBackspace,
            "up" => InputCode.KeyUp,
            "down" => InputCode.KeyDown,
            "left" => InputCode.KeyLeft,
            "right" => InputCode.KeyRight,
            "delete" => InputCode.KeyDelete,
            _ when name.Length is 2 or 3 && name[0] == 'f' && int.TryParse(name.AsSpan(1), out var fn) && fn is >= 1 and <= 12 => InputCode.KeyF1 + (fn - 1),
            _ when name.Length == 1 && name[0] is >= 'a' and <= 'z' && Enum.TryParse<InputCode>("Key" + char.ToUpperInvariant(name[0]), out var letter) => letter,
            _ when name.Length == 1 && name[0] is >= '0' and <= '9' && Enum.TryParse<InputCode>("Key" + name[0], out var digit) => digit,
            _ => InputCode.None,
        };
        if (code == InputCode.None)
        {
            reply = $"key: unknown key '{parts[1]}'";
            return true;
        }
        if (code == Annotate.Key)
            AnnotateScript.Enqueue(["open"], static _ => { });   // heard before the game's own update
        else
            VirtualKeys.Press(code);
        reply = $"key {code} pressed next frame";
        return true;
    }

    // "mouse <x> <y> [click]": the mouse there, in the window's pixels, through the engine's input: what
    // is under it shows it, and a click presses it.
    private static bool TryMouse(string line, out string reply)
    {
        reply = line;
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts[0] != "mouse") return false;
        var click = parts.Length == 4 && parts[3] == "click";
        if (parts.Length != 3 && !click || !int.TryParse(parts[1], out var x) || !int.TryParse(parts[2], out var y))
        {
            reply = "usage: mouse <x> <y> [click]";
            return true;
        }
        VirtualMouse.Move(new Vector2(x, y), click);
        return true;
    }

    // "window <w> <h>" (or <w>x<h>): resize the window to check the UI at other resolutions.
    // The swapchain follows on the next frames; "window" alone reports the current size.
    private static bool TryWindow(string line, out string reply)
    {
        reply = "";
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts[0] != "window") return false;
        int w = 0, h = 0;
        var ok = parts.Length switch
        {
            1 => true,
            2 => parts[1].Split('x', 'X') is [var x, var y] && int.TryParse(x, out w) && int.TryParse(y, out h),
            3 => int.TryParse(parts[1], out w) && int.TryParse(parts[2], out h),
            _ => false,
        };
        if (!ok)
        {
            reply = "usage: window [<w> <h> | <w>x<h>]";
            return true;
        }
        if (parts.Length > 1)
            Application.SetWindowSize(Math.Clamp(w, 320, 8192), Math.Clamp(h, 240, 8192));
        var render = Graphics.RenderSize;
        reply = $"window {Application.WindowSize.X}x{Application.WindowSize.Y} (render {render.X}x{render.Y}, ui {(int)UI.ScreenSize.X}x{(int)UI.ScreenSize.Y})";
        return true;
    }
}
