//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// Result of sweeping an axis-aligned box from Start to End through the collision world.
// This is the whole query surface movement code depends on; the backend that produces it
// (the AABB world today, possibly a physics library later) is free to change.
public struct TraceResult
{
    public const int NoHit = -1;

    // 0..1 along the sweep where the box stopped; 1 means nothing was hit.
    public float Fraction;

    // Box origin where the sweep stopped, backed off slightly from the surface.
    public Vector3 EndPos;

    // Surface normal of what was hit (zero when nothing was hit).
    public Vector3 Normal;

    // The box started inside something.
    public bool StartSolid;

    // The box started inside something and never left it; Fraction is 0.
    public bool AllSolid;

    // How sure the hit is (SweepEdge), and where the move touches what it hit (HitSure.Touches).
    internal HitSure Sure;
    internal float Touch;

    // Caller-defined id of the shape that was hit (entity number in the game), NoHit otherwise.
    public int HitId;

    // Contents bits of the shape that was hit.
    public uint Contents;

    public readonly bool Hit => Fraction < 1f;

    public static TraceResult Empty(in Vector3 end) => new()
    {
        Fraction = 1f,
        EndPos = end,
        HitId = NoHit,
        Sure = HitSure.Yes,
    };
}
