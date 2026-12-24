//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Soft contact shadows under characters: capsule ambient occlusion (The Last of Us' and
//  Unreal's capsule shadows, Genshin Impact's character AO). A game adds a capsule per
//  character each frame (Add: a segment and a radius, roughly the body), before
//  Environment3D.Update, which uploads the nearest MaxCapsules of them to the camera, faded out
//  between FadeStart and FadeEnd metres, as the `capsules` uniform. The world's lit shaders
//  (lit3d, lit3d_textured: draws without Shapes3D.Rim) darken their ambient by them
//  (lighting3d.hlsli env_capsule_occlusion), and LitShare of that on direct light.
//
//  Why the ambient: under the sun the character's real shadow is there already; in the sun's
//  shadow, where the ambient is all the light there is, nothing else grounds a character (no
//  shadow can fall into a shadow). Ambient occlusion is what is missing there, and on the
//  ambient it never doubles the real shadow's darkness, only gives it a contact core. The
//  occlusion follows whatever surface is near (stairs, slopes, a wall beside), never overhangs
//  a ledge (a surface below the ledge is far from the capsule), and characters don't receive it.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ;

[InlineArray(CapsuleShadows3D.MaxCapsules * 2)]
public struct CapsuleData { private Vector4 _e; }

[InlineArray(CapsuleShadows3D.Tiles * 2)]
public struct CapsuleTileMasks { private uint _e; }

[StructLayout(LayoutKind.Sequential)]
public struct CapsuleConstants
{
    public Vector4 Params;          // x: count, y: strength (a scale on each capsule's occlusion; 0 = off), z: reach (radii), w: share on direct light
    public CapsuleData Data;        // per capsule: (a, radius), (b, its own strength 0..1)
    public CapsuleTileMasks TileMasks;  // per screen tile: capsules 0..31, 32..63 reaching into it (bits)
}

public static class CapsuleShadows3D
{
    public const string UniformName = "capsules";
    public const int MaxCapsules = 64;          // lighting3d.hlsli / .metali CAPSULES_MAX
    public const int MaxAdded = 256;
    public const int TilesX = 16;               // CAPSULE_TILES_X
    public const int TilesY = 8;                // CAPSULE_TILES_Y
    public const int Tiles = TilesX * TilesY;

    public const float DefaultStrength = 1.6f;
    public const float DefaultReach = 4f;
    public const float DefaultLitShare = 0f;
    public const float DefaultFadeStart = 30f;
    public const float DefaultFadeEnd = 40f;

    public const bool DefaultEnabled = false;   // one capsule a character reads as a round blob under it; one a shoe does not

    public static bool Enabled { get; set; } = DefaultEnabled;
    public static float Strength { get; set; } = DefaultStrength;
    public static float Reach { get; set; } = DefaultReach;            // in radii: where a capsule's occlusion ends
    public static float LitShare { get; set; } = DefaultLitShare;      // of it on direct light (0: ambient only)
    public static float FadeStart { get; set; } = DefaultFadeStart;    // m from the camera
    public static float FadeEnd { get; set; } = DefaultFadeEnd;

    private struct Capsule
    {
        public Vector3 A, B;
        public float Radius, Strength, Distance;
    }

    [InlineArray(MaxAdded)]
    private struct CapsuleList { private Capsule _e; }

    // Fixed storage, no class constructor (native AOT would run one at first use, in a frame).
    private static CapsuleList _added;
    private static int _addedCount;
    private static CapsuleConstants _constants;

    public static int AddedCount => _addedCount;
    public static int UploadedCount { get; private set; }
    private static int _dropping;       // this frame's so far: added past MaxAdded
    public static ref readonly CapsuleConstants Constants => ref _constants;

    // A capsule this frame: the segment a..b (world, m), radius (m), strength 0..1 (a fading
    // corpse's). Its ends are the centres of its end spheres: a standing body from its feet up
    // is a = feet + radius up, b = head - radius.
    public static void Add(in Vector3 a, in Vector3 b, float radius, float strength = 1f)
    {
        if (radius <= 0f || strength <= 0f)
            return;
        if (_addedCount >= MaxAdded)
        {
            _dropping++;
            return;
        }
        _added[_addedCount++] = new Capsule { A = a, B = b, Radius = radius, Strength = MathF.Min(strength, 1f) };
    }

    // From Environment3D.Update: the nearest MaxCapsules within FadeEnd, each marked in the screen
    // tiles its reach can touch (view, projection: the frame's camera, as the environment's
    // view-projection), then the frame's list is empty again.
    public static void Upload(in Matrix4x4 view, in Matrix4x4 projection, in Vector3 camera, bool active)
    {
        ((Span<uint>)_constants.TileMasks).Clear();
        var count = 0;
        var dropped = _dropping;
        var fadeEnd = MathF.Max(FadeEnd, 0.01f);
        var fadeStart = MathF.Min(FadeStart, fadeEnd - 0.01f);
        if (active && Enabled && Strength > 0f)
        {
            for (var i = 0; i < _addedCount; i++)
            {
                ref var c = ref _added[i];
                c.Distance = SegmentDistance(camera, c.A, c.B);
                if (c.Distance >= fadeEnd)
                    continue;
                _added[count++] = c;
            }
            // The nearest MaxCapsules (a partial selection sort: rarely more than a few past it).
            if (count > MaxCapsules)
            {
                for (var i = 0; i < MaxCapsules; i++)
                {
                    var best = i;
                    for (var j = i + 1; j < count; j++)
                        if (_added[j].Distance < _added[best].Distance)
                            best = j;
                    if (best != i)
                        (_added[i], _added[best]) = (_added[best], _added[i]);
                }
                dropped += count - MaxCapsules;
                count = MaxCapsules;
            }
            for (var i = 0; i < count; i++)
            {
                ref readonly var c = ref _added[i];
                var fade = 1f - Math.Clamp((c.Distance - fadeStart) / (fadeEnd - fadeStart), 0f, 1f);
                _constants.Data[i * 2] = new Vector4(c.A, c.Radius);
                _constants.Data[i * 2 + 1] = new Vector4(c.B, c.Strength * fade);
                MarkTiles(i, c, view, projection);
            }
        }
        _constants.Params = new Vector4(count, active && Enabled ? MathF.Max(Strength, 0f) : 0f,
            MathF.Max(Reach, 1.05f), Math.Clamp(LitShare, 0f, 1f));
        Graphics.SetUniform(UniformName, _constants);
        UploadedCount = count;
        _lastDropped = dropped;
        _dropping = 0;
        _addedCount = 0;
    }

    private static int _lastDropped;
    public static int LastDropped => _lastDropped;      // last frame's: added past MaxAdded, or past the nearest MaxCapsules

    // The tiles a capsule's reach (a sphere round its segment) can touch: the corners of that
    // sphere's box in view space, projected; all of them when a corner is behind the eye.
    private static void MarkTiles(int index, in Capsule c, in Matrix4x4 view, in Matrix4x4 projection)
    {
        var centre = Vector3.Transform((c.A + c.B) * 0.5f, view);
        var r = Vector3.Distance(c.A, c.B) * 0.5f + c.Radius * MathF.Max(Reach, 1.05f);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        var all = false;
        for (var k = 0; k < 8 && !all; k++)
        {
            var corner = centre + new Vector3((k & 1) != 0 ? r : -r, (k & 2) != 0 ? r : -r, (k & 4) != 0 ? r : -r);
            var clip = Vector4.Transform(new Vector4(corner, 1f), projection);
            if (clip.W <= 1e-3f)
            {
                all = true;
                break;
            }
            var x = clip.X / clip.W;
            var y = clip.Y / clip.W;
            minX = MathF.Min(minX, x); maxX = MathF.Max(maxX, x);
            minY = MathF.Min(minY, y); maxY = MathF.Max(maxY, y);
        }
        int tx0 = 0, tx1 = TilesX - 1, ty0 = 0, ty1 = TilesY - 1;
        if (!all)
        {
            if (maxX < -1f || minX > 1f || maxY < -1f || minY > 1f)
                return;     // off screen
            tx0 = Tile(minX, TilesX); tx1 = Tile(maxX, TilesX);
            ty0 = Tile(minY, TilesY); ty1 = Tile(maxY, TilesY);
        }
        var word = index >> 5;
        var bit = 1u << (index & 31);
        for (var ty = ty0; ty <= ty1; ty++)
            for (var tx = tx0; tx <= tx1; tx++)
                _constants.TileMasks[(ty * TilesX + tx) * 2 + word] |= bit;
    }

    private static int Tile(float ndc, int tiles) => Math.Clamp((int)MathF.Floor((ndc * 0.5f + 0.5f) * tiles), 0, tiles - 1);

    private static float SegmentDistance(in Vector3 p, in Vector3 a, in Vector3 b)
    {
        var ab = b - a;
        var t = Math.Clamp(Vector3.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0f, 1f);
        return Vector3.Distance(p, a + ab * t);
    }

    // CPU twin of env_capsule_occlusion (tests, diagnostics): the factors for (ambient, direct).
    public static Vector2 Occlusion(in Vector3 p, in Vector3 n)
    {
        var count = (int)_constants.Params.X;
        if (count == 0 || _constants.Params.Y <= 0f)
            return Vector2.One;
        var reach = _constants.Params.Z;
        var vis = 1f;
        for (var i = 0; i < count; i++)
        {
            var a = _constants.Data[i * 2];
            var b = _constants.Data[i * 2 + 1];
            var a3 = new Vector3(a.X, a.Y, a.Z);
            var ab = new Vector3(b.X, b.Y, b.Z) - a3;
            var t = Math.Clamp(Vector3.Dot(p - a3, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0f, 1f);
            var to = a3 + ab * t - p;
            var d2 = to.LengthSquared();
            var r2 = a.W * a.W;
            var reach2 = r2 * reach * reach;
            if (d2 >= reach2)
                continue;
            var cosine = Math.Clamp(Vector3.Dot(n, to) / MathF.Sqrt(MathF.Max(d2, 1e-8f)), 0f, 1f);
            var window = 1f - d2 / reach2;
            var occlusion = r2 / MathF.Max(d2, r2) * cosine * window * window;
            vis *= 1f - Math.Clamp(occlusion * b.W * _constants.Params.Y, 0f, 1f);
        }
        return new Vector2(vis, 1f + (vis - 1f) * _constants.Params.W);
    }

    public static void ResetSettings()
    {
        Enabled = DefaultEnabled;
        Strength = DefaultStrength;
        Reach = DefaultReach;
        LitShare = DefaultLitShare;
        FadeStart = DefaultFadeStart;
        FadeEnd = DefaultFadeEnd;
    }
}
