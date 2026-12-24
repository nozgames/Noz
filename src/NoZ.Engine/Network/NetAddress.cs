//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ;

public enum NetAddressKind : byte
{
    None,
    Loopback,
    IPv4,
    IPv6,
    Steam,
}

// Opaque endpoint. Nothing above a transport looks inside: compare with Equals / EqualsIgnorePort.
// Loopback uses Port as the endpoint id. Steam stores the 64-bit id in the first 8 address bytes.
[StructLayout(LayoutKind.Sequential)]
public struct NetAddress : IEquatable<NetAddress>
{
    [InlineArray(16)]
    public struct AddressBytes
    {
        private byte _element0;
    }

    public NetAddressKind Kind;
    public ushort Port;
    public AddressBytes Bytes;

    public static NetAddress None => default;

    public static NetAddress Loopback(ushort endpoint) => new() { Kind = NetAddressKind.Loopback, Port = endpoint };

    public static NetAddress IPv4(byte a, byte b, byte c, byte d, ushort port)
    {
        var addr = new NetAddress { Kind = NetAddressKind.IPv4, Port = port };
        addr.Bytes[0] = a;
        addr.Bytes[1] = b;
        addr.Bytes[2] = c;
        addr.Bytes[3] = d;
        return addr;
    }

    public static NetAddress IPv6(ReadOnlySpan<byte> bytes16, ushort port)
    {
        var addr = new NetAddress { Kind = NetAddressKind.IPv6, Port = port };
        bytes16[..16].CopyTo(addr.Bytes);
        return addr;
    }

    // Bind addresses for IP transports. AnyIP (0.0.0.0) means every interface; LoopbackIPv4/IPv6
    // mean this machine only (on Windows a loopback-only socket does not trigger a firewall prompt).
    public static NetAddress AnyIP(ushort port) => IPv4(0, 0, 0, 0, port);
    public static NetAddress LoopbackIPv4(ushort port) => IPv4(127, 0, 0, 1, port);

    public static NetAddress LoopbackIPv6(ushort port)
    {
        var addr = new NetAddress { Kind = NetAddressKind.IPv6, Port = port };
        addr.Bytes[15] = 1;
        return addr;
    }

    public static NetAddress Steam(ulong steamId, ushort virtualPort = 0)
    {
        var addr = new NetAddress { Kind = NetAddressKind.Steam, Port = virtualPort };
        MemoryMarshal.Write(addr.Bytes, in steamId);
        return addr;
    }

    public readonly bool IsValid => Kind != NetAddressKind.None;

    public readonly ulong SteamId => Kind == NetAddressKind.Steam ? MemoryMarshal.Read<ulong>(Bytes) : 0;

    public readonly int AddressLength => Kind switch
    {
        NetAddressKind.IPv4 => 4,
        NetAddressKind.IPv6 => 16,
        NetAddressKind.Steam => 8,
        _ => 0
    };

    // 0.0.0.0 or :: (bind to every interface).
    public readonly bool IsAnyIP
    {
        get
        {
            if (Kind != NetAddressKind.IPv4 && Kind != NetAddressKind.IPv6) return false;
            ReadOnlySpan<byte> b = Bytes;
            return b[..AddressLength].IndexOfAnyExcept((byte)0) < 0;
        }
    }

    // Same machine: in-memory loopback, 127.0.0.0/8 or ::1.
    public readonly bool IsLocalHost
    {
        get
        {
            ReadOnlySpan<byte> b = Bytes;
            return Kind switch
            {
                NetAddressKind.Loopback => true,
                NetAddressKind.IPv4 => b[0] == 127,
                NetAddressKind.IPv6 => b[..15].IndexOfAnyExcept((byte)0) < 0 && b[15] == 1,
                _ => false
            };
        }
    }

    public readonly bool EqualsIgnorePort(in NetAddress other)
    {
        if (Kind != other.Kind) return false;
        if (Kind == NetAddressKind.Loopback) return Port == other.Port;
        ReadOnlySpan<byte> a = Bytes;
        ReadOnlySpan<byte> b = other.Bytes;
        return a.SequenceEqual(b);
    }

    public readonly bool Equals(NetAddress other) => Port == other.Port && EqualsIgnorePort(other);
    public override readonly bool Equals(object? obj) => obj is NetAddress other && Equals(other);
    public static bool operator ==(in NetAddress a, in NetAddress b) => a.Equals(b);
    public static bool operator !=(in NetAddress a, in NetAddress b) => !a.Equals(b);

    public override readonly int GetHashCode()
    {
        ReadOnlySpan<byte> bytes = Bytes;
        var lo = MemoryMarshal.Read<ulong>(bytes);
        var hi = MemoryMarshal.Read<ulong>(bytes[8..]);
        return HashCode.Combine(Kind, Port, lo, hi);
    }

    // A player's SteamID: universe Public (1, bits 56..63), account type Individual (1, bits
    // 52..55), a nonzero account number (bits 0..31). Valve's steamclientpublic.h, CSteamID.
    public static bool IsIndividualSteamId(ulong id) =>
        (id >> 56) == 1 && ((id >> 52) & 0xF) == 1 && (uint)id != 0;

    // Debug/UI only: allocates.
    public override readonly string ToString()
    {
        ReadOnlySpan<byte> b = Bytes;
        return Kind switch
        {
            NetAddressKind.None => "none",
            NetAddressKind.Loopback => $"loopback:{Port}",
            NetAddressKind.IPv4 => $"{b[0]}.{b[1]}.{b[2]}.{b[3]}:{Port}",
            NetAddressKind.IPv6 => $"[{new System.Net.IPAddress(b)}]:{Port}",
            NetAddressKind.Steam => $"steam:{SteamId}:{Port}",
            _ => "?"
        };
    }

    // Connect-time only: allocates. Accepts "loopback[:id]", "steam:<SteamID>[:virtual port]",
    // "a.b.c.d[:port]", "[v6][:port]", "host[:port]". A Steam address's port is Steam's virtual
    // port (0 unless given), never defaultPort; its SteamID is the 17-digit number Steam shows
    // (an individual account's, 7656...), checked for its universe and account type.
    public static bool TryParse(string text, ushort defaultPort, out NetAddress address)
    {
        address = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();

        if (text.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = text.AsSpan(6);
            ushort virtualPort = 0;
            var colon = rest.IndexOf(':');
            if (colon >= 0)
            {
                if (!ushort.TryParse(rest[(colon + 1)..], System.Globalization.NumberStyles.None, null, out virtualPort)) return false;
                rest = rest[..colon];
            }
            if (!ulong.TryParse(rest, System.Globalization.NumberStyles.None, null, out var steamId) || !IsIndividualSteamId(steamId))
                return false;
            address = Steam(steamId, virtualPort);
            return true;
        }

        if (text.StartsWith("loopback", StringComparison.OrdinalIgnoreCase))
        {
            ushort id = 0;
            var colon = text.IndexOf(':');
            if (colon >= 0 && !ushort.TryParse(text.AsSpan(colon + 1), out id)) return false;
            address = Loopback(id);
            return true;
        }

        var port = defaultPort;
        var host = text;
        if (text.StartsWith('['))
        {
            var end = text.IndexOf(']');
            if (end < 0) return false;
            host = text[1..end];
            if (end + 1 < text.Length)
            {
                if (text[end + 1] != ':' || !ushort.TryParse(text.AsSpan(end + 2), out port)) return false;
            }
        }
        else
        {
            var colon = text.LastIndexOf(':');
            if (colon >= 0 && text.IndexOf(':') == colon)
            {
                if (!ushort.TryParse(text.AsSpan(colon + 1), out port)) return false;
                host = text[..colon];
            }
        }

        if (!System.Net.IPAddress.TryParse(host, out var ip))
        {
            try
            {
                var entries = System.Net.Dns.GetHostAddresses(host);
                ip = null;
                foreach (var e in entries)
                    if (e.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) { ip = e; break; }
                ip ??= entries.Length > 0 ? entries[0] : null;
                if (ip == null) return false;
            }
            catch
            {
                return false;
            }
        }

        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        Span<byte> raw = stackalloc byte[16];
        if (!ip.TryWriteBytes(raw, out var written)) return false;
        address = written == 4 ? IPv4(raw[0], raw[1], raw[2], raw[3], port) : IPv6(raw, port);
        return true;
    }
}
