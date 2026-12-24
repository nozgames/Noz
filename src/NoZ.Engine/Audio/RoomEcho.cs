//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The room the spatial voices are heard in (SoftwareMixer, Audio.Room): their mix goes through two single echoes, as from the
//  far sides of a hall, into four delay lines that feed each other and lose their highs a little each time round (a feedback
//  delay network, Hadamard mixed), and comes back softly to both ears, not the same to each. What has no place in the world
//  (the menu, the music, a sound at our own ears) has no room either. Runs on the mix thread and allocates nothing.
//

namespace NoZ.Platform;

internal sealed class RoomEcho
{
    private const int Lines = 4;
    private const int LineSize = 4096, LineMask = LineSize - 1;
    private const int EchoSize = 16384, EchoMask = EchoSize - 1;
    // In samples at 44.1 kHz; no two share a factor, so that they never ring together.
    private static readonly int[] Delays = [1693, 2143, 2719, 3299];
    private const int EchoNear = 3947, EchoFar = 6373;         // 90 and 145 ms: 15 and 25 m away and back
    private const float Back = 0.62f;                           // what comes round again: down 60 dB after about 0.9 s
    private const float Damp = 0.42f;                           // the highs lost each time round (a one-pole low-pass)
    private const float LowCut = 0.018f;                        // under about 125 Hz nothing goes in: a hall's rumble hides the ball

    private readonly float[] _lines = new float[Lines * LineSize];
    private readonly float[] _echo = new float[EchoSize];
    private readonly float[] _low = new float[Lines];
    private float _in, _level;
    private int _at;
    private bool _silent = true;

    // In place: the room of what is in output (interleaved stereo), added to it, as loud as level.
    public unsafe void Add(float* output, int frames, float level)
    {
        if (level <= 0f && _level <= 0f)
        {
            if (!_silent)
            {
                Array.Clear(_lines);
                Array.Clear(_echo);
                Array.Clear(_low);
                (_in, _silent) = (0f, true);
            }
            return;
        }
        _silent = false;
        var step = (level - _level) / frames;
        fixed (float* lines = _lines, echo = _echo, low = _low)
        fixed (int* delays = Delays)
        {
            for (var i = 0; i < frames; i++)
            {
                _level += step;
                var dry = (output[i * 2] + output[i * 2 + 1]) * 0.5f;
                _in += LowCut * (dry - _in);
                echo[_at & EchoMask] = dry - _in + 1e-18f;      // never a denormal
                var near = echo[(_at - EchoNear) & EchoMask];
                var far = echo[(_at - EchoFar) & EchoMask];
                var into = (dry - _in) * 0.35f + near * 0.4f + far * 0.3f;

                var a = Read(lines, low, 0, delays[0]);
                var b = Read(lines, low, 1, delays[1]);
                var c = Read(lines, low, 2, delays[2]);
                var d = Read(lines, low, 3, delays[3]);
                var (ab, cd, a_b, c_d) = (a + b, c + d, a - b, c - d);
                var slot = _at & LineMask;
                lines[slot] = into + (ab + cd) * (0.5f * Back);
                lines[LineSize + slot] = into + (a_b + c_d) * (0.5f * Back);
                lines[LineSize * 2 + slot] = into + (ab - cd) * (0.5f * Back);
                lines[LineSize * 3 + slot] = into + (a_b - c_d) * (0.5f * Back);

                output[i * 2] += _level * (near * 0.5f + a + c * 0.8f - d * 0.3f);
                output[i * 2 + 1] += _level * (far * 0.5f + b + d * 0.8f - c * 0.3f);
                _at++;
            }
        }
        _level = level;
    }

    private unsafe float Read(float* lines, float* low, int line, int delay)
    {
        var x = lines[line * LineSize + ((_at - delay) & LineMask)];
        low[line] += (1f - Damp) * (x - low[line]);
        return low[line];
    }
}
