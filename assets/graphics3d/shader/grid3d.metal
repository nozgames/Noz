//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An editor's floor grid as a shader on a plane, the Metal twin of grid3d.hlsl: levels of lines
//  from the plane coordinates' screen derivatives, axes in their colours, fades toward the edge
//  and edge-on, depth-tested and pulled toward the eye.

#include "overlay3d.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 viewport;            // byte 80. xy: the target's size in pixels
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
    float4 grid_center;         // xyz: the centre; w: half the extent (m)
    float4 grid_u;              // xyz: the plane's first axis; w: the line spacing (m)
    float4 grid_v;              // xyz: its second axis; w: where the edge fade begins (share of the half extent)
    float4 grid_lines;          // x: line width, y: axis width (pixels); z: unused; w: facing where lines are whole
    float4 grid_levels;         // x: subdivision; y/z: pixels apart where a level starts to show / is whole; w: finest level
    float4 grid_line_color;
    float4 grid_axis_u_color;
    float4 grid_axis_v_color;
    float4 grid_shade;          // x: a major line's alpha over a minor one's (the line colour's); yz: the lines' scroll along u, v (m)
};

struct VertexInput
{
    float2 corner [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 plane;               // metres from the centre along u, v
    float3 world;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    constant Globals& G = globals;
    VertexOutput output;
    float2 plane = input.corner * G.grid_center.w;
    float3 world = G.grid_center.xyz + G.grid_u.xyz * plane.x + G.grid_v.xyz * plane.y;
    output.position = G.projection * float4(overlay_pull(world, G.view_eye, G.view_forward, G.view_depth.x), 1.0);
    output.plane = plane;
    output.world = world;
    return output;
}

static float4 grid_over(float4 top, float4 under)
{
    float a = top.a + under.a * (1.0 - top.a);
    float3 rgb = a > 1e-6 ? (top.rgb * top.a + under.rgb * under.a * (1.0 - top.a)) / a : top.rgb;
    return float4(rgb, a);
}

fragment float4 fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    constant Globals& G = globals;
    float2 co = input.plane;
    float2 per_pixel = max(float2(length(float2(dfdx(co.x), dfdy(co.x))), length(float2(dfdx(co.y), dfdy(co.y)))), 1e-9);
    float footprint = max(per_pixel.x, per_pixel.y);

    float subdivision = G.grid_levels.x;
    float spacing = G.grid_u.w;
    float half_line = G.grid_lines.x * 0.5;
    float first = max(ceil(log(footprint * G.grid_levels.y / spacing) / log(subdivision)), G.grid_levels.w);
    // A level's lines are in the line colour until the level under it shows: then they are the
    // major lines over it, their alpha grid_shade.x times as strong.
    float lines = 0.0;
    float below = 0.0;
    for (int i = 0; i < 3; i++)
    {
        float s = spacing * pow(subdivision, first + float(i));
        float show = smoothstep(G.grid_levels.y, G.grid_levels.z, s / footprint);
        float2 d = abs(fract((co - G.grid_shade.yz) / s + 0.5) - 0.5) * s / per_pixel;     // pixels to the nearest line
        float2 cover = saturate(half_line + 0.5 - d);
        float weight = mix(1.0, G.grid_shade.x, below);
        lines = max(lines, max(cover.x, cover.y) * show * weight);
        below = show;
    }

    float3 to_eye = G.view_eye.w > 0.5 ? normalize(G.view_eye.xyz - input.world) : -G.view_forward.xyz;
    float facing = abs(dot(to_eye, normalize(cross(G.grid_u.xyz, G.grid_v.xyz))));
    lines *= smoothstep(0.0, G.grid_lines.w, facing);

    float half_axis = G.grid_lines.y * 0.5;
    float along_u = saturate(half_axis + 0.5 - abs(co.y) / per_pixel.y);
    float along_v = saturate(half_axis + 0.5 - abs(co.x) / per_pixel.x);
    float4 color = float4(G.grid_line_color.rgb, saturate(G.grid_line_color.a * lines));
    color = grid_over(float4(G.grid_axis_u_color.rgb, G.grid_axis_u_color.a * along_u), color);
    color = grid_over(float4(G.grid_axis_v_color.rgb, G.grid_axis_v_color.a * along_v), color);

    float r = length(co) / G.grid_center.w;
    float t = saturate((r - G.grid_v.w) / max(1.0 - G.grid_v.w, 1e-4));
    color.a *= 1.0 - t * t * (3.0 - 2.0 * t);
    color.a = overlay_fade(color.a, G.view_depth);
    return color;
}
