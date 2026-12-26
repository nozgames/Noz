//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

// A polled, unreliable datagram transport. Implementations must not allocate in Send/TryReceive.
public interface INetTransport
{
    NetAddress LocalAddress { get; }

    // Returns false if the packet could not be queued (too large, queue full, socket error).
    bool Send(in NetAddress to, ReadOnlySpan<byte> data);

    // Copies the next waiting packet into buffer. One that can't be given (larger than buffer, from nobody known) is
    // dropped and comes back as true with length 0: whoever reads until there is no more counts it too.
    bool TryReceive(out NetAddress from, Span<byte> buffer, out int length);

    // A transport with connections of its own (Steam) knows when a peer is gone, and why, before
    // our timeout would: the next peer it lost since the last call. A socket never knows: false.
    bool TryGetLost(out NetAddress peer, out NetDisconnectReason reason)
    {
        peer = default;
        reason = NetDisconnectReason.None;
        return false;
    }

    // The peers a transport with connections holds, by number from 0: false past the last one, no address where there is
    // none now. NetServer closes those that have no slot of its own for too long. A socket holds none: false.
    bool TryGetPeer(int index, out NetAddress peer)
    {
        peer = default;
        return false;
    }

    // Done with this peer (dropped, timed out, left): a transport with connections closes its
    // own, telling the peer the reason. A socket has none to close: nothing.
    void ClosePeer(in NetAddress peer, NetDisconnectReason reason)
    {
    }
}

public static class NetConstants
{
    // Upper bound for any datagram we send. Kept under typical MTU and Steam's unreliable fragment size.
    public const int MaxPacketSize = 1200;
    // Receive buffers are a bit larger so oversize junk can be detected and dropped.
    public const int MaxReceiveSize = 1500;
    // The highest reason the other side can tell; what is above it is a newer version's.
    public const NetDisconnectReason LastReason = NetDisconnectReason.ClosedByHost;
}
