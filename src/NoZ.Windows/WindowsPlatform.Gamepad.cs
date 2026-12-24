//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Controllers (PlatformConfig.Gamepads): XInput's four slots, then four for the PlayStation pads,
//  which XInput doesn't know (HidPad). Every one connected is read once a PollEvents, GamepadPick
//  says which is the one in use, and its changes are said as gamepad events (GamepadEvents.Diff, the
//  engine's one conversion, which VirtualGamepad shares). ReadGamepad reads the one in use again, at
//  the moment it is asked. A PlayStation pad that Steam or another program hands on as an Xbox one
//  is there twice: the copy counts, as the player may have set it up, and the pad is left out
//  (GamepadTwins); the pictures stay PlayStation's.
//
//  What may be slow is never done in a frame: asking a slot with no controller (milliseconds), opening
//  a pad and telling the motors. A thread of its own does it (PadWork). It looks for pads when the system
//  says a device came or went, every LookAgainMs while there is none, and seldom otherwise.
//
//  The motors stop by themselves when the frames stop telling them to run (RumbleHoldMs: a hang, a
//  breakpoint, a window being dragged), when the pad in use changes, and when the program ends,
//  by an unhandled exception too. Killed from outside in the middle of a rumble nothing can be done
//  here: Windows stops an Xbox pad's.
//

using System.Diagnostics;
using static NoZ.Platform.Windows.Win32;

namespace NoZ.Platform.Windows;

public unsafe partial class WindowsPlatform
{
    private const int XInputSlots = 4;
    private const int HidSlots = 4;
    private const int GamepadSlots = XInputSlots + HidSlots;
    private const int LookAgainMs = 2000;           // with no pad
    private const int LookSeldomMs = 10000;         // with one: a wireless pad's receiver may say nothing
    private const int SettleMs = 500;               // a new device takes a while to answer
    private const int SettleLooks = 5;
    private const int RumbleHoldMs = 250;

    private bool _gamepads;
    private int _gamepad = -1;                      // the slot in use, -1 none
    private bool _gamepadAway;                      // the window has been without the focus
    private long _gamepadPolledAt;
    private readonly GamepadPick _gamepadPick = new(GamepadSlots);
    private readonly GamepadReport[] _gamepadReports = new GamepadReport[GamepadSlots];
    private readonly bool[] _gamepadThere = new bool[GamepadSlots];
    private readonly bool[] _gamepadCounts = new bool[GamepadSlots];    // there, and not another one's own self
    private readonly GamepadTwins _gamepadTwins = new(XInputSlots, HidSlots);
    private static readonly HidPad?[] _hidPads = new HidPad?[HidSlots];     // set and cleared by the pads' thread
    private readonly List<string> _hidPaths = [];
    private ushort _gamepadButtons;
    private readonly float[] _gamepadAxes = new float[6];
    private readonly PlatformEvent[] _gamepadEvents = new PlatformEvent[GamepadEvents.MaxEvents];

    // Between the frame's thread and the pads'.
    private int _gamepadsFound;                     // a bit a slot: found by the one, cleared by the other when it is gone
    private int _settleLooks;
    private AutoResetEvent? _padWake;
    private Thread? _padThread;
    private volatile bool _padStop;
    private int _rumbleAsked;                       // slot (8 bits), low, high (8 bits each)
    private int _rumbleAskedAt;                     // Environment.TickCount
    private static int _rumbleTold;                 // what the motors last heard; static: the last word at a crash

    private void InitGamepads()
    {
        try
        {
            XInputState state;
            XInputGetState(0, &state);
            _gamepads = true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            NoZ.Log.Warning("XInput is not on this system: no gamepads");
            return;
        }

        FindGamepads();
        AppDomain.CurrentDomain.UnhandledException += StopMotors;
        AppDomain.CurrentDomain.ProcessExit += StopMotors;
        _padWake = new AutoResetEvent(false);
        _padThread = new Thread(PadWork) { IsBackground = true, Name = "gamepads", Priority = ThreadPriority.AboveNormal };
        _padThread.Start();
    }

    private void ShutdownGamepads()
    {
        if (_padThread == null) return;
        _padStop = true;
        _padWake!.Set();
        _padThread.Join(1000);
        _padThread = null;
        StopMotors(null, EventArgs.Empty);
        AppDomain.CurrentDomain.UnhandledException -= StopMotors;
        AppDomain.CurrentDomain.ProcessExit -= StopMotors;
    }

    // WM_DEVICECHANGE: something was plugged in or pulled out.
    private void GamepadsChanged()
    {
        if (_padThread == null) return;
        Volatile.Write(ref _settleLooks, SettleLooks);
        _padWake!.Set();
    }

    // ------------------------------------------------------------ a frame

    private void PollGamepads()
    {
        if (!_gamepads || VirtualGamepad.Connected) return;     // (fed by hand: the real ones are somebody else's)

        var now = Stopwatch.GetTimestamp();
        var seconds = _gamepadPolledAt == 0 ? 0f : (float)Math.Min(1.0, (now - _gamepadPolledAt) / (double)Stopwatch.Frequency);
        _gamepadPolledAt = now;

        var found = Volatile.Read(ref _gamepadsFound);
        for (var slot = 0; slot < GamepadSlots; slot++)
        {
            _gamepadThere[slot] = false;
            if ((found & (1 << slot)) == 0) continue;
            if (ReadSlot(slot, out _gamepadReports[slot]))
                _gamepadThere[slot] = true;
            else
                Interlocked.And(ref _gamepadsFound, ~(1 << slot));
        }

        var before = _gamepad;
        _gamepadTwins.Update(_gamepadReports, _gamepadThere, seconds);
        for (var slot = 0; slot < GamepadSlots; slot++)
            _gamepadCounts[slot] = _gamepadThere[slot] && (slot < XInputSlots || !_gamepadTwins.HasCopy(slot - XInputSlots));
        _gamepad = _gamepadPick.Update(_gamepadReports, _gamepadCounts, seconds);
        if (_gamepad < 0)
        {
            if (before < 0) return;
            // Gone: what it held is let go of, then it is said to be gone.
            SayGamepad(default);
            Note(PlatformEvent.GamepadConnect(false));
            return;
        }
        // (The one in use gone and another there: unplugged and plugged in, so a game can pause.)
        if (before >= 0 && before != _gamepad && !_gamepadThere[before])
        {
            SayGamepad(default);
            Note(PlatformEvent.GamepadConnect(false));
            before = -1;
        }
        if (before < 0) Note(PlatformEvent.GamepadConnect(true));

        // Without the focus nothing of it is said: the engine let go of everything when it lost it.
        // Back again, where the sticks are is said anew, and a button already held is no press.
        if (!Application.HasFocus)
        {
            _gamepadAway = true;
            return;
        }
        if (_gamepadAway)
        {
            _gamepadAway = false;
            _gamepadButtons = _gamepadReports[_gamepad].Buttons;
            _gamepadAxes.AsSpan().Fill(float.NaN);
        }
        SayGamepad(_gamepadReports[_gamepad]);
    }

    public bool ReadGamepad(out GamepadReport report)
    {
        report = default;
        return _gamepad >= 0 && ReadSlot(_gamepad, out report);
    }

    public GamepadKind GamepadKind =>
        _gamepad >= XInputSlots || _gamepad >= 0 && _gamepadTwins.IsCopy(_gamepad) ? GamepadKind.PlayStation : GamepadKind.Xbox;

    private static bool ReadSlot(int slot, out GamepadReport report)
    {
        if (slot >= XInputSlots)
        {
            report = default;
            return _hidPads[slot - XInputSlots] is { } pad && pad.Read(out report);
        }
        XInputState state;
        if (XInputGetState((uint)slot, &state) != ERROR_SUCCESS)
        {
            report = default;
            return false;
        }
        report = new GamepadReport
        {
            Buttons = state.Buttons,
            ThumbLX = state.ThumbLX, ThumbLY = state.ThumbLY,
            ThumbRX = state.ThumbRX, ThumbRY = state.ThumbRY,
            LeftTrigger = state.LeftTrigger, RightTrigger = state.RightTrigger,
        };
        return true;
    }

    // The report through the engine's one conversion (GamepadEvents.Diff, shared with
    // VirtualGamepad), its events into the queue.
    private void SayGamepad(in GamepadReport report)
    {
        var n = GamepadEvents.Diff(ref _gamepadButtons, _gamepadAxes, report, _gamepadEvents);
        for (var i = 0; i < n; i++)
            Note(_gamepadEvents[i]);
    }

    public void SetGamepadRumble(float low, float high)
    {
        if (_padThread == null) return;
        var asked = _gamepad < 0 ? 0 : RumbleWord(_gamepad, low, high);
        Volatile.Write(ref _rumbleAskedAt, Environment.TickCount);
        if (asked == _rumbleAsked) return;
        Volatile.Write(ref _rumbleAsked, asked);
        _padWake!.Set();
    }

    // 0 when nothing runs, whatever the slot.
    private static int RumbleWord(int slot, float low, float high)
    {
        var l = (int)MathF.Round(Math.Clamp(low, 0f, 1f) * 255f);
        var h = (int)MathF.Round(Math.Clamp(high, 0f, 1f) * 255f);
        return l == 0 && h == 0 ? 0 : (slot << 16) | (l << 8) | h;
    }

    // ------------------------------------------------------------ the pads' own thread

    private void PadWork()
    {
        FindHidPads();
        var lookedAt = Environment.TickCount;
        while (!_padStop)
        {
            var asked = Volatile.Read(ref _rumbleAsked);
            if (asked != 0 && Environment.TickCount - Volatile.Read(ref _rumbleAskedAt) > RumbleHoldMs)
            {
                Volatile.Write(ref _rumbleAsked, 0);
                asked = 0;
            }
            TellMotors(asked);
            CloseHidPads(all: false);

            var settling = Volatile.Read(ref _settleLooks) > 0;
            var every = settling ? SettleMs : Volatile.Read(ref _gamepadsFound) == 0 ? LookAgainMs : LookSeldomMs;
            var left = every - (Environment.TickCount - lookedAt);
            if (left <= 0)
            {
                if (settling) Interlocked.Decrement(ref _settleLooks);
                FindGamepads();
                FindHidPads();
                lookedAt = Environment.TickCount;
                left = every;
            }
            _padWake!.WaitOne(asked != 0 ? Math.Min(left, RumbleHoldMs / 2) : left);
        }
        TellMotors(0);
        CloseHidPads(all: true);
    }

    private void FindHidPads()
    {
        // (Said again: a frame may have cleared a slot's bit just as another pad took the slot.)
        for (var i = 0; i < HidSlots; i++)
            if (_hidPads[i] is { Gone: false }) Interlocked.Or(ref _gamepadsFound, 1 << (XInputSlots + i));
        HidPad.Find(_hidPaths);
        foreach (var path in _hidPaths)
        {
            var free = -1;
            for (var i = 0; i < HidSlots; i++)
                if (_hidPads[i] == null) { if (free < 0) free = i; }
                else if (_hidPads[i]!.Path == path) { free = HidSlots; break; }
            if (free is < 0 or HidSlots || HidPad.Open(path, _padWake!) is not { } pad) continue;
            NoZ.Log.Info($"gamepad: {pad.Model}, {(pad.Bluetooth ? "Bluetooth" : "cable")}");
            Volatile.Write(ref _hidPads[free], pad);
            Interlocked.Or(ref _gamepadsFound, 1 << (XInputSlots + free));
        }
    }

    private static void CloseHidPads(bool all)
    {
        for (var i = 0; i < HidSlots; i++)
        {
            if (_hidPads[i] is not { } pad || !all && !pad.Gone) continue;
            Volatile.Write(ref _hidPads[i], null);
            pad.Close();
        }
    }

    // The empty slots asked: slow, so never from a frame.
    private void FindGamepads()
    {
        XInputState state;
        for (var slot = 0; slot < XInputSlots; slot++)
            if ((Volatile.Read(ref _gamepadsFound) & (1 << slot)) == 0 && XInputGetState((uint)slot, &state) == ERROR_SUCCESS)
                Interlocked.Or(ref _gamepadsFound, 1 << slot);
    }

    private static void TellMotors(int word)
    {
        var told = Interlocked.Exchange(ref _rumbleTold, word);
        if (told == word) return;
        // Another pad now, or none: the last one's stop.
        if (told != 0 && (word == 0 || told >> 16 != word >> 16)) WriteMotors(told >> 16, 0, 0);
        if (word != 0) WriteMotors(word >> 16, (word >> 8) & 0xFF, word & 0xFF);
    }

    private static void WriteMotors(int slot, int low, int high)
    {
        if (slot >= XInputSlots)
        {
            _hidPads[slot - XInputSlots]?.Rumble(low, high);
            return;
        }
        var vibration = new XInputVibration { Left = (ushort)(low * 257), Right = (ushort)(high * 257) };
        XInputSetState((uint)slot, &vibration);
    }

    private static void StopMotors(object? sender, EventArgs e) => TellMotors(0);
}
