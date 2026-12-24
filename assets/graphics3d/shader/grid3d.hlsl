//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An editor's floor grid as a shader on a plane (Grid3D, Grid3D.cs), Blender's look: one quad
//  (Overlay3D.Quad) spanning the grid's square, every line drawn by the fragment stage from the
//  plane coordinates and their screen derivatives, so lines keep their width in pixels and are
//  antialiased at any distance and angle.
//
//    levels    lines every spacing * subdivision^k metres; a level shows where its lines are far
//              enough apart on screen (fading in from grid_levels.y to grid_levels.z pixels
//              apart), so finer levels appear as the view closes in and coarser ones carry on
//              further out: the density on screen stays even, near and far in one view too.
//    axes      the lines through the centre in their axis colours, over the others.
//    scroll    grid_shade.yz moves the lines along u, v (a clip's ground speed under the mesh
//              editor's character); the axes, the square and its fade stay.
//    fades     toward the square's edge (from grid_v.w of the half extent, radially) and where
//              the plane is seen edge-on.
//    depth     tested against the scene without writing; pulled toward the eye by the view's
//              depth offset (overlay3d.hlsli), so it shows on a floor it lies on and hides
//              behind what is in front of it, in every view (an orthographic axis view draws it
//              in the plane through the centre across the view axis, Grid3D.cs).
//
//  Draw parameters are GridParams3D: OverlayView3D, then the grid's.

#include "../../engine/shader/noz.hlsli"
#include "overlay3d.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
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
    float4 grid_axis_u_color;   // the axis along u (through the centre, v = 0)
    float4 grid_axis_v_color;   // the axis along v (u = 0)
    float4 grid_shade;          // x: a major line's alpha over a minor one's (the line colour's); yz: the lines' scroll along u, v (m)
};

struct VertexInput
{
    float2 corner : LOC0;       // -1..1
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 plane : TEXCOORD0;   // metres from the centre along u, v
    float3 world : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    float2 plane = input.corner * grid_center.w;
    float3 world = grid_center.xyz + grid_u.xyz * plane.x + grid_v.xyz * plane.y;
    output.position = mul(projection, float4(overlay_pull(world, view_eye, view_forward, view_depth.x), 1.0));
    output.plane = plane;
    output.world = world;
    return output;
}

// Straight-alpha `top` over `under`.
float4 grid_over(float4 top, float4 under)
{
    float a = top.a + under.a * (1.0 - top.a);
    float3 rgb = a > 1e-6 ? (top.rgb * top.a + under.rgb * under.a * (1.0 - top.a)) / a : top.rgb;
    return float4(rgb, a);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float2 co = input.plane;
    // Metres per pixel across a line of each family (how fast u, v change on screen).
    float2 per_pixel = max(float2(length(float2(ddx(co.x), ddy(co.x))), length(float2(ddx(co.y), ddy(co.y)))), 1e-9);
    float footprint = max(per_pixel.x, per_pixel.y);

    float subdivision = grid_levels.x;
    float spacing = grid_u.w;
    float half_line = grid_lines.x * 0.5;
    // The first level whose lines are at least grid_levels.y pixels apart, and the two above it.
    float first = max(ceil(log(footprint * grid_levels.y / spacing) / log(subdivision)), grid_levels.w);
    // A level's lines are in the line colour until the level under it shows: then they are the
    // major lines over it, their alpha grid_shade.x times as strong.
    float lines = 0.0;
    float below = 0.0;
    [unroll]
    for (int i = 0; i < 3; i++)
    {
        float s = spacing * pow(subdivision, first + i);
        float show = smoothstep(grid_levels.y, grid_levels.z, s / footprint);
        float2 d = abs(frac((co - grid_shade.yz) / s + 0.5) - 0.5) * s / per_pixel;     // pixels to the nearest line
        float2 cover = saturate(half_line + 0.5 - d);
        float weight = lerp(1.0, grid_shade.x, below);
        lines = max(lines, max(cover.x, cover.y) * show * weight);
        below = show;
    }

    float3 to_eye = view_eye.w > 0.5 ? normalize(view_eye.xyz - input.world) : -view_forward.xyz;
    float facing = abs(dot(to_eye, normalize(cross(grid_u.xyz, grid_v.xyz))));
    lines *= smoothstep(0.0, grid_lines.w, facing);

    float half_axis = grid_lines.y * 0.5;
    float along_u = saturate(half_axis + 0.5 - abs(co.y) / per_pixel.y);
    float along_v = saturate(half_axis + 0.5 - abs(co.x) / per_pixel.x);
    float4 color = float4(grid_line_color.rgb, saturate(grid_line_color.a * lines));
    color = grid_over(float4(grid_axis_u_color.rgb, grid_axis_u_color.a * along_u), color);
    color = grid_over(float4(grid_axis_v_color.rgb, grid_axis_v_color.a * along_v), color);

    // Toward the square's edge (radially), smoothly from the fade's start.
    float r = length(co) / grid_center.w;
    float t = saturate((r - grid_v.w) / max(1.0 - grid_v.w, 1e-4));
    color.a *= 1.0 - t * t * (3.0 - 2.0 * t);
    color.a = overlay_fade(color.a, view_depth);
    return color;
}
