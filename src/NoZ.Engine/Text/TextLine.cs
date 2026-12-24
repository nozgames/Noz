//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A line of text formatted into a caller's buffer (usually stackalloc), so per-frame text
//  allocates nothing. Output past the end of the buffer is dropped.
//

namespace NoZ;

public ref struct TextLine
{
    private readonly Span<char> _buffer;
    private int _length;

    public TextLine(Span<char> buffer)
    {
        _buffer = buffer;
        _length = 0;
    }

    public readonly ReadOnlySpan<char> Text => _buffer[.._length];

    public void Add(scoped ReadOnlySpan<char> s)
    {
        var n = Math.Min(s.Length, _buffer.Length - _length);
        s[..n].CopyTo(_buffer[_length..]);
        _length += n;
    }

    public void Add(int value)
    {
        if (value.TryFormat(_buffer[_length..], out var n)) _length += n;
    }

    public void Add(long value)
    {
        if (value.TryFormat(_buffer[_length..], out var n)) _length += n;
    }

    public void Add(float value, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
    {
        if (value.TryFormat(_buffer[_length..], out var n, format, provider)) _length += n;
    }
}
