//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Materials of a shared palette's colours (lighting3d.hlsli env_material*): how a gradient
//  answers light, as three numbers, 0..1 each: shine (how bright the sun's and the lamps'
//  highlight on a facet turned into it), metal (a metal's highlight takes its colour) and
//  tight (how small the highlight). A material belongs to a gradient of the
//  palette a mesh is painted with, not to the mesh: the slot is found from the pixel's UV on the
//  palette (Columns x Rows gradients), the one lookup the shaders make, in the environment's
//  constants (no texture).
//
//  Only draws that ask (Shapes3D.Shine, w > 0) of a mesh that takes them (Mesh.Shines) have it:
//  every other draw is the picture it was. Every term is one value a facet: a flat facet keeps one
//  tone (noz graphics3d README "Materials").
//
//  The numbers are lines of the .palette (`shine <shine> <metal> <tight>` under a gradient). Its
//  export writes them after the texture's pixels (WriteChunk, Texture.Extra) and Load reads them,
//  at load and when the palette is reloaded; the editor's mesh view sets them itself (Set) from
//  the palette as it is being edited. The switches are read each frame (Environment3D.Update).
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

// The packed slots in the environment's constants: one uint a slot, shine | metal << 8 | tight << 16
// (8 bits each), uint4 env_materials[MaxSlots / 4] in lighting3d.hlsli.
[StructLayout(LayoutKind.Sequential)]
public unsafe struct MaterialSlots
{
    public fixed uint Packed[Materials3D.MaxSlots];
}

public static unsafe class Materials3D
{
    // The palette's slots 0..MaxSlots-1 can have one (a creature's and the materials' groups of
    // the game's palette; its glows need none).
    public const int MaxSlots = 128;

    private static MaterialSlots _slots;
    private static int _count;

    // The palette's grid of gradients: slot = row * Columns + column, row 0 at the top (UV v 0).
    public static int Columns { get; set; } = 4;
    public static int Rows { get; set; } = 128;

    // The switches (all 0 = off: nothing drawn differently). Shine: the sun's and the lamps'
    // highlight, a scale. PowerBroad / PowerTight: the highlight's power at
    // tight 0 and 1. Facets: every material draw shows its facets as ids instead (a check of one
    // tone a facet: tools/pictures/README.md "One tone per flat facet").
    public static float Shine { get; set; }
    public static float PowerBroad { get; set; } = 10f;
    public static float PowerTight { get; set; } = 48f;
    public static bool Facets { get; set; }

    public static int Count => _count;

    public static void Clear()
    {
        _slots = default;
        _count = 0;
    }

    // A slot's material; false when the slot is past MaxSlots.
    public static bool Set(int slot, float shine, float metal, float tight)
    {
        if ((uint)slot >= MaxSlots)
            return false;
        var packed = Pack(shine) | Pack(metal) << 8 | Pack(tight) << 16;
        if (_slots.Packed[slot] == 0 && packed != 0) _count++;
        else if (_slots.Packed[slot] != 0 && packed == 0) _count--;
        _slots.Packed[slot] = packed;
        return true;
    }

    public static void Get(int slot, out float shine, out float metal, out float tight)
    {
        var packed = (uint)slot < MaxSlots ? _slots.Packed[slot] : 0u;
        shine = (packed & 255u) / 255f;
        metal = ((packed >> 8) & 255u) / 255f;
        tight = ((packed >> 16) & 255u) / 255f;
    }

    // The slot of a UV on the palette (as the shaders find it).
    public static int SlotAt(Vector2 uv)
    {
        var column = Math.Clamp((int)(Math.Clamp(uv.X, 0f, 1f) * Columns), 0, Columns - 1);
        var row = Math.Clamp((int)(Math.Clamp(uv.Y, 0f, 1f) * Rows), 0, Rows - 1);
        return row * Columns + column;
    }

    // The chunk a palette's exported texture carries (Texture.Extra): columns, rows, count (ushort
    // each), then a slot (ushort) and its shine, metal and tight (floats) each. None: no chunk.
    public static byte[] WriteChunk(int columns, int rows, IReadOnlyList<(int Slot, float Shine, float Metal, float Tight)> materials)
    {
        if (materials.Count == 0) return [];
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)columns);
        writer.Write((ushort)rows);
        writer.Write((ushort)materials.Count);
        foreach (var m in materials)
        {
            writer.Write((ushort)m.Slot);
            writer.Write(m.Shine);
            writer.Write(m.Metal);
            writer.Write(m.Tight);
        }
        return stream.ToArray();
    }

    // The slots and the grid from a palette's chunk, in place of what was set. Allocates nothing.
    public static void Load(ReadOnlySpan<byte> chunk)
    {
        Clear();
        if (chunk.Length < 6) return;
        Columns = Math.Max((int)MemoryMarshal.Read<ushort>(chunk), 1);
        Rows = Math.Max((int)MemoryMarshal.Read<ushort>(chunk[2..]), 1);
        var count = MemoryMarshal.Read<ushort>(chunk[4..]);
        const int size = 2 + 3 * sizeof(float);
        for (var i = 0; i < count && 6 + (i + 1) * size <= chunk.Length; i++)
        {
            var m = chunk[(6 + i * size)..];
            Set(MemoryMarshal.Read<ushort>(m), MemoryMarshal.Read<float>(m[2..]), MemoryMarshal.Read<float>(m[6..]), MemoryMarshal.Read<float>(m[10..]));
        }
    }

    private static uint Pack(float v) => (uint)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);

    // Environment3D.Build, under an active environment; the editor's Studio light
    // (View3D.StudioConstants).
    public static void WriteConstants(ref Environment3DConstants c)
    {
        if (_count == 0 || (Shine <= 0f && !Facets))
            return;
        c.MaterialOn = new Vector4(MathF.Max(Shine, 0f), 0f, 0f, Facets ? 1f : 0f);
        c.MaterialShape = new Vector4(MathF.Max(PowerBroad, 1f), MathF.Max(PowerTight, 1f), Math.Max(Columns, 1), Math.Max(Rows, 1));
        c.Materials = _slots;
    }
}
