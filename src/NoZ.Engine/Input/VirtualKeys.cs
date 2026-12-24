//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A key pressed by hand (an agent, a test), as VirtualMouse does it for the mouse: down where the
//  platform's events come in, so the UI and the application take it for a player's, and up again a few
//  frames later, as no finger is quicker: what it switches on in its first frame still hears it.
//

using NoZ.Platform;

namespace NoZ;

public static class VirtualKeys
{
    private const int Frames = 3;
    private static InputCode _wanted, _held;
    private static int _left;

    public static int Pressed { get; private set; }

    public static void Press(InputCode key) => _wanted = key;

    // Once a frame, after the platform's events.
    internal static void Pump()
    {
        if (_held != InputCode.None && (--_left <= 0 || _wanted != InputCode.None))
        {
            Input.ProcessEvent(PlatformEvent.KeyUp(_held));
            _held = InputCode.None;
        }
        if (_wanted == InputCode.None) return;
        Input.ProcessEvent(PlatformEvent.KeyDown(_wanted));
        _held = _wanted;
        _left = Frames;
        _wanted = InputCode.None;
        Pressed++;
    }
}
