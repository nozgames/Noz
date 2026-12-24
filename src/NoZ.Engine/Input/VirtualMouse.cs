//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mouse moved by hand: an agent or a test puts it somewhere in the window and presses its left
//  button. Pump gives the events to Input where the platform's come in, so the UI takes them for a
//  player's; nothing asked for, nothing happens. The real mouse still counts.
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ;

public static class VirtualMouse
{
    private static Vector2 _at;
    private static bool _moves, _clicks, _down;

    // In the window's pixels.
    public static void Move(Vector2 at, bool click)
    {
        _at = at;
        _moves = true;
        _clicks = click;
    }

    // Once a frame, after the platform's events. The button is let go the frame after.
    internal static void Pump()
    {
        if (_down)
        {
            _down = false;
            Input.ProcessEvent(PlatformEvent.MouseUp(InputCode.MouseLeft));
        }
        if (_moves)
        {
            _moves = false;
            Input.ProcessEvent(PlatformEvent.MouseMove(_at));
        }
        else if (_clicks)       // a frame later: what is under it knows of it first
        {
            _clicks = false;
            _down = true;
            Input.ProcessEvent(PlatformEvent.MouseDown(InputCode.MouseLeft));
        }
    }
}
