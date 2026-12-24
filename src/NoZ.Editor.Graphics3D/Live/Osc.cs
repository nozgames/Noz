//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  OSC 1.0 over UDP (docs/LiveCapture.md): what the VMC protocol rides on. A packet is a
//  message (address, type tags, arguments) or a bundle (`#bundle`, a time tag, then elements each
//  a big-endian int32 size and a message or a nested bundle). Strings are NUL-terminated and
//  padded to 4 bytes; int32 and float32 big endian. Type tags read: s, f, i (and the payload-free
//  T, F, N, I; d and h are read and skipped); a tag it doesn't know ends that message's arguments.
//  Parsing never throws: a bad packet or element is counted and skipped.
//

using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public readonly struct OscArg
{
    public readonly char Tag;
    public readonly float Float;
    public readonly int Int;
    public readonly string? String;

    public OscArg(float value) { Tag = 'f'; Float = value; Int = 0; String = null; }
    public OscArg(int value) { Tag = 'i'; Int = value; Float = value; String = null; }
    public OscArg(string value) { Tag = 's'; String = value; Float = 0; Int = 0; }

    public float AsFloat => Tag == 'i' ? Int : Float;

    public override string ToString() => Tag switch
    {
        's' => "\"" + String + "\"",
        'i' => Int.ToString(CultureInfo.InvariantCulture),
        _ => Float.ToString("R", CultureInfo.InvariantCulture),
    };
}

public sealed class OscMessage(string address, OscArg[] args)
{
    public string Address { get; } = address;
    public OscArg[] Args { get; } = args;

    public string? StringAt(int i) => i < Args.Length && Args[i].Tag == 's' ? Args[i].String : null;
    public bool TryFloat(int i, out float value)
    {
        value = 0;
        if (i >= Args.Length || Args[i].Tag is not ('f' or 'i')) return false;
        value = Args[i].AsFloat;
        return true;
    }

    public override string ToString() => Args.Length == 0 ? Address : Address + " " + string.Join(' ', Args.Select(a => a.ToString()));
}

public static class Osc
{
    public const int MaxDepth = 8;

    // The packet's messages in order (a bundle's in its order, nested ones in place); errors: the
    // elements that could not be read. bundle: the packet was a bundle.
    public static List<OscMessage> Parse(ReadOnlySpan<byte> packet, out int errors, out bool bundle)
    {
        var messages = new List<OscMessage>();
        errors = 0;
        bundle = packet.Length >= 8 && packet[0] == (byte)'#';
        ParseElement(packet, messages, ref errors, 0);
        return messages;
    }

    private static void ParseElement(ReadOnlySpan<byte> data, List<OscMessage> into, ref int errors, int depth)
    {
        if (data.Length == 0 || depth > MaxDepth) { errors++; return; }
        if (data[0] == (byte)'#')
        {
            ParseBundle(data, into, ref errors, depth);
            return;
        }
        if (data[0] != (byte)'/') { errors++; return; }
        if (ParseMessage(data) is { } message) into.Add(message);
        else errors++;
    }

    private static void ParseBundle(ReadOnlySpan<byte> data, List<OscMessage> into, ref int errors, int depth)
    {
        var at = 0;
        if (!ReadString(data, ref at, out var tag) || tag != "#bundle" || at + 8 > data.Length) { errors++; return; }
        at += 8;                                                    // the time tag (not used: arrival time is)
        while (at < data.Length)
        {
            if (at + 4 > data.Length) { errors++; return; }
            var size = BinaryPrimitives.ReadInt32BigEndian(data[at..]);
            at += 4;
            if (size <= 0 || size > data.Length - at || (size & 3) != 0) { errors++; return; }
            ParseElement(data.Slice(at, size), into, ref errors, depth + 1);
            at += size;
        }
    }

    private static OscMessage? ParseMessage(ReadOnlySpan<byte> data)
    {
        var at = 0;
        if (!ReadString(data, ref at, out var address)) return null;
        if (at >= data.Length) return new OscMessage(address, []);  // an old sender's message without tags
        if (!ReadString(data, ref at, out var tags) || tags.Length == 0 || tags[0] != ',') return null;
        var args = new List<OscArg>(tags.Length - 1);
        for (var k = 1; k < tags.Length; k++)
        {
            switch (tags[k])
            {
                case 'f':
                    if (at + 4 > data.Length) return null;
                    args.Add(new OscArg(BinaryPrimitives.ReadSingleBigEndian(data[at..])));
                    at += 4;
                    break;
                case 'i':
                    if (at + 4 > data.Length) return null;
                    args.Add(new OscArg(BinaryPrimitives.ReadInt32BigEndian(data[at..])));
                    at += 4;
                    break;
                case 's' or 'S':
                    if (!ReadString(data, ref at, out var text)) return null;
                    args.Add(new OscArg(text));
                    break;
                case 'd' or 'h' or 't':
                    if (at + 8 > data.Length) return null;
                    if (tags[k] == 'd') args.Add(new OscArg((float)BinaryPrimitives.ReadDoubleBigEndian(data[at..])));
                    at += 8;
                    break;
                case 'T': args.Add(new OscArg(1)); break;
                case 'F': args.Add(new OscArg(0)); break;
                case 'N' or 'I': break;
                default:
                    return new OscMessage(address, [.. args]);
            }
        }
        return new OscMessage(address, [.. args]);
    }

    // A NUL-terminated string padded to 4 bytes; false: no NUL before the end.
    private static bool ReadString(ReadOnlySpan<byte> data, ref int at, out string text)
    {
        text = "";
        if (at >= data.Length) return false;
        var end = data[at..].IndexOf((byte)0);
        if (end < 0) return false;
        text = Encoding.UTF8.GetString(data.Slice(at, end));
        at += (end + 4) & ~3;
        if (at > data.Length) at = data.Length;
        return true;
    }

    // ---- writing (the test sender) ----

    public static byte[] Message(string address, params OscArg[] args)
    {
        var out_ = new List<byte>(64);
        WriteMessage(out_, address, args);
        return [.. out_];
    }

    public static byte[] Bundle(IEnumerable<byte[]> elements)
    {
        var data = new List<byte>(1024);
        WriteString(data, "#bundle");
        for (var k = 0; k < 7; k++) data.Add(0);
        data.Add(1);                                                // time tag 1: immediately
        Span<byte> size = stackalloc byte[4];
        foreach (var element in elements)
        {
            BinaryPrimitives.WriteInt32BigEndian(size, element.Length);
            data.AddRange(size.ToArray());
            data.AddRange(element);
        }
        return [.. data];
    }

    private static void WriteMessage(List<byte> data, string address, OscArg[] args)
    {
        WriteString(data, address);
        var tags = new StringBuilder(",");
        foreach (var a in args) tags.Append(a.Tag);
        WriteString(data, tags.ToString());
        Span<byte> four = stackalloc byte[4];
        foreach (var a in args)
        {
            switch (a.Tag)
            {
                case 's': WriteString(data, a.String ?? ""); break;
                case 'i': BinaryPrimitives.WriteInt32BigEndian(four, a.Int); data.AddRange(four.ToArray()); break;
                default: BinaryPrimitives.WriteSingleBigEndian(four, a.Float); data.AddRange(four.ToArray()); break;
            }
        }
    }

    private static void WriteString(List<byte> data, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        data.AddRange(bytes);
        var pad = 4 - (bytes.Length & 3);
        for (var k = 0; k < pad; k++) data.Add(0);
    }
}
