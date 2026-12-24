//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the overlay shaders share (line3d, point3d, grid3d; OverlayView3D in Overlay3D.cs). Their
//  globals start, after projection and time (byte 80), with the view:
//
//      float4 viewport;        xy: the target's size in pixels; z: size in pixels; w: 1 see-through
//      float4 view_eye;        xyz: the camera; w: 1 perspective, 0 orthographic
//      float4 view_forward;    xyz: where it looks; w: world size of a pixel (per metre of depth in perspective)
//      float4 view_depth;      x: depth offset in pixels toward the eye; y: fade (the share of
//                              alpha taken away: an X-ray view's overlays where the scene hides them)
//
//  overlay_line_corner / overlay_point_corner place a corner of a segment's or a dot's quad (the
//  overlay shaders and their selection twins, select_line3d / select_point3d, share them, so a
//  selection pass draws exactly where the overlay does).
//
//  The shaders test depth without writing it. A depth-tested overlay is pulled toward the eye by
//  the depth offset, along the eye ray (the same pixel on screen, nearer): an edge on a surface
//  draws over it, one behind it stays hidden. A see-through one lies on the near plane (clip
//  depth = w under reversed-Z), in front of everything. An editor's X-ray draws an overlay twice
//  instead, tested as usual and again where it is behind the scene (DepthMode.Behind) with a
//  fade (view_depth.y), so what the scene hides shows dimmer.
//
//  A segment or dot whose size is negative (seg_a.w, p.w) is hidden: not drawn, not picked.

#ifndef NOZ_OVERLAY3D_HLSLI
#define NOZ_OVERLAY3D_HLSLI

// The world size of a pixel at a point.
float overlay_pixel_size(float3 world, float4 eye, float4 forward)
{
    if (eye.w > 0.5)
        return forward.w * max(dot(world - eye.xyz, forward.xyz), 0.0);
    return forward.w;
}

// The point pulled toward the eye by `pixels` of its pixel size: in perspective a share of the
// way to the eye (its depth shrinks by that share, as a pixel's size grows with depth), in
// orthographic a constant step against the view. Both are affine, so a pulled triangle is the
// triangle pulled.
float3 overlay_pull(float3 world, float4 eye, float4 forward, float pixels)
{
    if (eye.w > 0.5)
        return world + (eye.xyz - world) * min(pixels * forward.w, 0.5);
    return world - forward.xyz * (pixels * forward.w);
}

// A clip position with its depth on the near plane (see-through).
float4 overlay_see_through(float4 clip)
{
    clip.z = clip.w;
    return clip;
}

// Outside the depth range: a hidden segment's or dot's corners (clipped).
static const float4 OVERLAY_CLIPPED = float4(0.0, 0.0, -2.0, 1.0);

// An overlay's alpha after the view's fade (view_depth.y).
float overlay_fade(float alpha, float4 depth)
{
    return alpha * saturate(1.0 - depth.y);
}

// A corner of a segment's quad (corner x: -1 end a, +1 end b; y: -1 / +1, which side; segment
// a.w: width in pixels, 0: viewport.z). The near plane cuts the segment; the ends are projected
// and each corner pushed sideways, and a little past its end, by half the width in pixels, so
// the width holds at any distance; a pixel of feather each side. across: x pixels from the
// middle line, y half the width. Both ends behind the near plane: outside the depth range.
struct OverlayLineCorner
{
    float4 position;
    float2 across;
    float end;                  // where this corner's end lies along the segment: 0 a, 1 b
};

OverlayLineCorner overlay_line_corner(float2 corner, float4 seg_a, float4 seg_b, float4x4 projection,
    float4 viewport, float4 eye, float4 forward, float4 depth)
{
    OverlayLineCorner output;
    if (seg_a.w < 0.0)
    {
        output.position = OVERLAY_CLIPPED;
        output.across = 0;
        output.end = 0.0;
        return output;
    }
    float3 wa = seg_a.xyz;
    float3 wb = seg_b.xyz;
    bool see_through = viewport.w > 0.5;
    if (!see_through)
    {
        wa = overlay_pull(wa, eye, forward, depth.x);
        wb = overlay_pull(wb, eye, forward, depth.x);
    }
    float4 a = mul(projection, float4(wa, 1.0));
    float4 b = mul(projection, float4(wb, 1.0));
    // This corner's end first; the near plane (reversed-Z: inside where z <= w) cuts the segment.
    if (corner.x > 0.0)
    {
        float4 t = a; a = b; b = t;
    }
    float na = a.w - a.z;
    float nb = b.w - b.z;
    if (na < 0.0 && nb < 0.0)
    {
        output.position = float4(0.0, 0.0, -2.0, 1.0);
        output.across = 0;
        output.end = 0.0;
        return output;
    }
    // This end's share of the way to the other: more than 0 where the near plane cut it.
    float cut = na < 0.0 ? na / (na - nb) : 0.0;
    if (na < 0.0) a = lerp(a, b, cut);
    if (nb < 0.0) b = lerp(b, a, nb / (nb - na));

    float2 half_size = viewport.xy * 0.5;
    float2 pa = a.xy / a.w * half_size;
    float2 pb = b.xy / b.w * half_size;
    float2 dir = pb - pa;
    float len = length(dir);
    dir = len > 1e-5 ? dir / len : float2(1.0, 0.0);
    float2 normal = float2(-dir.y, dir.x);
    float half_width = (seg_a.w > 0.0 ? seg_a.w : viewport.z) * 0.5;
    float extent = half_width + 1.0;
    // The side flips with the end (the direction does): both ends' +1 corners lie on one side.
    float side = corner.y * -corner.x;
    // Sideways, and back from the other end by half the width: joined edges meet without a notch.
    float2 offset = normal * side * extent - dir * half_width;
    output.position = float4((pa + offset) / half_size * a.w, a.z, a.w);
    if (see_through) output.position = overlay_see_through(output.position);
    output.across = float2(corner.y * extent, half_width);   // across the line, the same sign at both ends
    output.end = corner.x > 0.0 ? 1.0 - cut : cut;
    return output;
}

// A corner of a dot's quad (corner -1..1; p.w: diameter in pixels, 0: viewport.z), centred on the
// projected point and a pixel of feather wider. local: xy pixels from the centre, z the radius.
// Behind the near plane (reversed-Z: z > w) the dot is outside the depth range: clipped.
struct OverlayPointCorner
{
    float4 position;
    float3 local;
};

OverlayPointCorner overlay_point_corner(float2 corner, float4 p, float4x4 projection,
    float4 viewport, float4 eye, float4 forward, float4 depth)
{
    OverlayPointCorner output;
    if (p.w < 0.0)
    {
        output.position = OVERLAY_CLIPPED;
        output.local = 0;
        return output;
    }
    bool see_through = viewport.w > 0.5;
    float3 world = see_through ? p.xyz : overlay_pull(p.xyz, eye, forward, depth.x);
    float4 clip = mul(projection, float4(world, 1.0));
    float radius = (p.w > 0.0 ? p.w : viewport.z) * 0.5;
    float extent = radius + 1.0;
    clip.xy += corner * extent / (viewport.xy * 0.5) * clip.w;
    output.position = see_through && clip.z <= clip.w ? overlay_see_through(clip) : clip;
    output.local = float3(corner * extent, radius);
    return output;
}

#endif
