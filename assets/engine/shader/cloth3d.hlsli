// Shared by HLSL and Metal, in the game and the level editor's material preview.
// ScenePieceLibrary bakes palette colours before reusing the UV on wind_cloth.
// Move all layers at a given height together so the emblem stays on the cloth.
static float3 cloth_position(float3 pos, float3 normal, float2 uv, float seconds)
{
    if (uv.y == -65536.0)
    {
        float drop = uv.x;
        float phase = (pos.y + drop) * 2.3 + normal.x * 1.6;
        float wave = sin(seconds * 2.2 + phase - drop * 1.65);
        float gust = sin(seconds * 3.7 - phase - drop * 2.6);
        float3 across = float3(normal.z, 0.0, -normal.x);
        pos += drop * ((0.018 + 0.013 * wave + 0.005 * gust) * normal
                     + (0.009 * wave + 0.004 * gust) * across);
    }
    return pos;
}
