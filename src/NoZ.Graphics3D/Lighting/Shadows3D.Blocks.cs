//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the shadow map holds round each block of its texels, so that most pixels leave the filter.
//
//  lighting3d's filter reads 64 depths a pixel and then finds, nearly everywhere, that all of them are
//  behind the receiver (lit) or all before it (in shadow). A small map says so in one read: for each
//  block of 8 x 8 texels a plane that the depths near it lie along and how far from it they are at
//  most (shadow_blocks3d.hlsl). The test is exact, not a guess: it answers only where the filter would
//  answer 0 or 1, so the picture is the same with it and without (`Blocks`).
//
//  Made in two passes, so that no depth is read twice: cells of 8 x 8 texels, then four of them a block.
//
//      fixed map   its cells are drawn when it is (_stillCells). Each frame they are copied, and
//                  those near a moving caster (ShadowLiveMask) narrowed by the depths of what moves.
//      cascades    every frame, from the whole map.
//
//  A shader opts in (lighting3d.hlsli LIGHTING3D_SHADOW_BLOCKS); one that doesn't filters every pixel.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public static unsafe partial class Shadows3D
{
    public const string BlocksShaderName = "shadow_blocks3d";
    private const int BlockTexels = 8;

    // Mirrored by shadow_blocks3d after its 80-byte header.
    [StructLayout(LayoutKind.Sequential)]
    private struct BlockParams
    {
        public Vector4 Source;          // xy: 1 / the map's size; z: its height; w: a BlockPass
        public ShadowLiveMask Focus;
        public ShadowLiveMask Scene;
    }

    private enum BlockPass { Cells, MovingCells, Blocks }

    private static Shader? _blockShader;
    private static bool _blockShaderAsked;
    private static int _blockMapSlot, _blockCellSlot;
    private static RenderMesh _blockMesh;
    private static RenderTexture? _blocks, _cells, _stillCells;
    private static int _stillCellsFor = -1;        // StaticDraws they were made of
    private static bool _blocksReady;

    // Off: every pixel filters (to compare; the same picture, slower).
    public static bool Blocks { get; set; } = true;
    // This frame's shaders read them.
    public static bool BlocksActive => _active && _blocksReady;
    public static nuint BlocksTexture => BlocksActive ? _blocks!.Handle : nuint.Zero;

    // Once there are shadows to draw: the shader, and the targets for the map in use. Makes nothing in
    // a frame that has them.
    private static void PrepareBlocks()
    {
        _blocksReady = false;
        if (!Blocks || !_active) return;
        if (!_blockShaderAsked)
        {
            _blockShaderAsked = true;
            _blockShader = Asset.Load(AssetType.Shader, BlocksShaderName) as Shader;
            if (_blockShader == null) return;
            _blockMapSlot = Shapes3D.FindTextureSlot(_blockShader, "shadow_map");
            _blockCellSlot = Shapes3D.FindTextureSlot(_blockShader, "cells");
            Graphics.PreparePipeline<MeshVertex3D>(_blockShader, BlendMode.None, PipelineTarget.Of(TextureFormat.RGBA32F));
            ReadOnlySpan<MeshVertex3D> vertices =
            [
                new(new Vector3(-1, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
                new(new Vector3(3, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
                new(new Vector3(-1, 3, 0), Vector3.UnitZ, default, default, Vector4.One),
            ];
            ReadOnlySpan<uint> indices = [0u, 1u, 2u];
            _blockMesh = Graphics.CreateMesh<MeshVertex3D>(3, 3, BufferUsage.Static, "Shadows3D blocks", MeshIndexFormat.UInt32);
            Graphics.UpdateMesh(_blockMesh, vertices, indices);
        }
        if (_blockShader == null) return;
        if (_blocks == null)
        {
            _blocks = RenderTexture.Create(_map!.Width / BlockTexels, _map.Height / BlockTexels, format: TextureFormat.RGBA32F, name: "ShadowBlocks");
            _cells = RenderTexture.Create(_blocks.Width, _blocks.Height, format: TextureFormat.RGBA32F, name: "ShadowCells");
            if (_mapStatic)
                _stillCells = RenderTexture.Create(_blocks.Width, _blocks.Height, format: TextureFormat.RGBA32F, name: "ShadowStillCells");
            _stillCellsFor = -1;
        }
        _blocksReady = true;
    }

    private static void DisposeBlocks()
    {
        _blocks?.Dispose();
        _cells?.Dispose();
        _stillCells?.Dispose();
        _blocks = _cells = _stillCells = null;
        _blocksReady = false;
    }

    private static void ShutdownBlocks()
    {
        DisposeBlocks();
        if (_blockMesh.Handle != nuint.Zero) Graphics.DestroyMesh(_blockMesh);
        _blockMesh = default;
        _blockShader = null;
        _blockShaderAsked = false;
    }

    // Render, once both maps are drawn.
    private static void RenderBlocks()
    {
        if (!_blocksReady) return;
        if (_staticActive && _stillCellsFor != _staticDraws)
        {
            _stillCellsFor = _staticDraws;
            DrawBlocks(BlockPass.Cells, _stillCells!, _staticMap!, null);
        }
        DrawBlocks(_staticActive ? BlockPass.MovingCells : BlockPass.Cells, _cells!, _map!, _stillCells);
        DrawBlocks(BlockPass.Blocks, _blocks!, _map!, _cells);
    }

    private static void DrawBlocks(BlockPass pass, RenderTexture target, RenderTexture map, RenderTexture? cells)
    {
        var white = ((ITexture)Graphics.WhiteTexture).Handle;
        Graphics.BeginPass(target, Color.Transparent);
        Graphics.GpuMark(_gpuSection);
        using (Graphics.PushState())
        {
            Graphics.SetSortGroup(0);
            Graphics.SetShader(_blockShader!);
            Graphics.SetBlendMode(BlendMode.None);
            Bind(map.Handle, _blockMapSlot);
            Bind(cells?.Handle ?? white, _blockCellSlot);
            Graphics.SetDrawParameters(new BlockParams
            {
                Source = new Vector4(1f / _map!.Width, 1f / _map.Height, _map.Height, (float)pass),
                Focus = _liveFocus,
                Scene = _liveScene,
            });
            Graphics.SetViewProjection(Matrix4x4.Identity);
            Graphics.SetMesh(_blockMesh);
            Graphics.DrawElements(3);
        }
        Graphics.EndPass();

        static void Bind(nuint texture, int slot)
        {
            Graphics.SetTexture(texture, slot);
            Graphics.SetTextureFilter(TextureFilter.Point, slot);
        }
    }
}
