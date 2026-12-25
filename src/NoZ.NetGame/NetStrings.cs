//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Text;
using System.Text;

namespace NoZ;

// Short texts by number that every client must know (Quake 3's configstrings): names, what the host chose. All of
// them go in the gamestate, for who comes later, and a change goes to everybody as a reliable command,
// "cs <number> <text>". Both sides have one of these.
public sealed class NetStrings
{
    private const string Command = "cs ";

    private readonly char[] _text;
    private readonly int[] _lengths;

    public readonly int MaxChars;
    public int Count => _lengths.Length;
    public int Changes { get; private set; }

    public NetStrings(int count, int maxChars = 128)
    {
        if (count is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(count));        // a byte in the gamestate
        MaxChars = maxChars;
        _text = new char[count * maxChars];
        _lengths = new int[count];
    }

    public ReadOnlySpan<char> this[int number] =>
        (uint)number < (uint)_lengths.Length ? _text.AsSpan(number * MaxChars, _lengths[number]) : default;

    public void Clear() => Array.Clear(_lengths);

    // False: nothing changed. The server then tells nobody.
    public bool Set(int number, ReadOnlySpan<char> text)
    {
        if ((uint)number >= (uint)_lengths.Length) return false;
        if (text.Length > MaxChars) text = text[..MaxChars];
        if (this[number].SequenceEqual(text)) return false;
        text.CopyTo(_text.AsSpan(number * MaxChars));
        _lengths[number] = text.Length;
        Changes++;
        return true;
    }

    // The change as a reliable command, for NetServer.QueueReliable: its length.
    public int WriteCommand(int number, Span<byte> into)
    {
        Span<char> buffer = stackalloc char[MaxChars + 8];
        var line = new TextLine(buffer);
        line.Add(Command);
        line.Add(number);
        line.Add(" ");
        line.Add(this[number]);
        return Encoding.UTF8.GetBytes(line.Text, into);
    }

    // The client's side. False: another command, or nothing a server sends. number: which one it was.
    public bool ReadCommand(ReadOnlySpan<byte> command, out int number)
    {
        number = -1;
        if (!command.StartsWith("cs "u8)) return false;
        command = command[3..];
        var space = command.IndexOf((byte)' ');
        var digits = space < 0 ? command : command[..space];
        if (!Utf8Parser.TryParse(digits, out int n, out var used) || used != digits.Length || (uint)n >= (uint)_lengths.Length) return false;
        var bytes = space < 0 ? default : command[(space + 1)..];
        if (Encoding.UTF8.GetCharCount(bytes) > MaxChars) return false;
        Span<char> text = stackalloc char[MaxChars];
        Set(n, text[..Encoding.UTF8.GetChars(bytes, text)]);
        number = n;
        return true;
    }

    // ------------------------------------------------------------------ in the gamestate: u8 how many, then u8 number and text of those that aren't empty

    public void Write(ref MessageWriter w)
    {
        w.WriteByte((byte)(_lengths.Length - _lengths.AsSpan().Count(0)));
        for (var i = 0; i < _lengths.Length; i++)
        {
            if (_lengths[i] == 0) continue;
            w.WriteByte((byte)i);
            w.WriteString(this[i]);
        }
    }

    public bool Read(ref MessageReader r)
    {
        Clear();
        Changes++;
        var count = r.ReadByte();
        for (var i = 0; i < count && !r.Overflowed; i++)
        {
            int number = r.ReadByte();
            if (number >= _lengths.Length) return false;
            var length = r.ReadString(_text.AsSpan(number * MaxChars, MaxChars));
            if (length < 0) return false;
            _lengths[number] = length;
        }
        return !r.Overflowed;
    }
}
