//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

// How the room of Audio.Room sounds (RoomEcho): its size by the two single echoes, how long it rings and how dull. The
// defaults are a big hall. Values out of range are held to what the room can do.
public sealed record RoomShape
{
    public float EchoNear { get; init; } = 0.0895f;     // seconds to the near side and back: 15 m away (up to 0.37)
    public float EchoFar { get; init; } = 0.14451f;     // to the far side: 25 m
    public float Back { get; init; } = 0.62f;           // what comes round again: down 60 dB after about 0.9 s (0 to 0.95)
    public float Damp { get; init; } = 0.42f;           // the highs lost each time round (0 to 0.95)
    public float LowCut { get; init; } = 0.018f;        // what is kept out below, a one-pole share a sample: under about 125 Hz (0 to 1)
}
