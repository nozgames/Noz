//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A second view of what the frame has drawn: the scene pass's draws recorded between two marks
//  (DrawMark) recorded again, as they are, into the render texture pass that is open, each with
//  its projection turned by a change (row-vector: the draw's model-view-projection times change).
//  A camera at the same place looking another way, or narrower (a scope's picture), is
//  view * projection -> view * projection': change = inverse(projection) * projection'.
//
//  Nothing is drawn again on the CPU: a copy is a command pointing at the same mesh, indices,
//  textures and draw parameters, in a batch state of the open pass (its target, viewport, no
//  scissor, its uniform override). Left out: the draws of other passes, commands that are not
//  draws (depth copies, GPU marks), and draws whose projection is the identity (full-screen
//  passes: a sky, a composite, which read their own inverse matrices and must be drawn for the
//  view by their owner). Draws that read screen-space textures of the scene (its occlusion, a
//  depth copy) read them where this pass's pixel is: the caller turns those off for the pass
//  (a uniform override).
//
//  The copies keep their sort keys (layer, group, order) and their order among themselves, and
//  sort after what the pass drew before RedrawScene in the same group. Within the budgets only:
//  a redraw stops while a quarter of the batch states or of the global snapshots is still free
//  for the rest of the frame, and says how many draws it left out (LastRedrawSkipped).
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

public static unsafe partial class Graphics
{
    // A point in the frame's recording: the draws recorded from here are after it.
    public static int DrawMark => _commands.Length;

    public static int LastRedrawDrawn { get; private set; }
    public static int LastRedrawSkipped { get; private set; }

    // The scene pass's draws recorded in [from, to) of this frame, again into the open render
    // texture pass (BeginPass) with their projections times change. Returns the draws recorded.
    public static int RedrawScene(int from, int to, in Matrix4x4 change)
    {
        if (_activeRenderTexture is not { } rt)
            throw new InvalidOperationException("RedrawScene needs a render texture pass - call BeginPass first");

        LastRedrawDrawn = 0;
        LastRedrawSkipped = 0;
        from = Math.Max(0, from);
        to = Math.Min(to, _commands.Length);
        if (from >= to)
            return 0;

        var passOrder = _rtPassIndex;
        var viewport = CurrentState.Viewport;      // the pass's (BeginPass: the whole target; a caller may draw into a part of it)
        var uniformOverride = CurrentState.UniformOverride;
        var clearColor = CurrentState.ClearColor;
        var load = CurrentState.LoadPass;
        var batchFloor = _maxBatches / 4;
        var globalsFloor = _maxGlobalSnapshots / 4;

        // The copies' sort keys keep everything but the index bits, which become their own
        // command index: their order among themselves is the originals' (recorded in that
        // order), after what this pass recorded before.
        const long indexMask = 0xFFFF;
        for (var i = from; i < to; i++)
        {
            var cmd = _commands[i];
            if (cmd.PassOrder != byte.MaxValue || cmd.IndexCount == 0)
                continue;
            var state = _batchStates[cmd.BatchState];
            if (state.Op != 0 || state.RenderTextureHandle != 0)
                continue;
            var snapshotIndex = state.GlobalsIndex - _globalsBaseIndex;
            if (snapshotIndex < 0 || snapshotIndex >= _globalsSnapshots.Length)
                continue;
            var snapshot = _globalsSnapshots[snapshotIndex];
            if (snapshot.Projection.IsIdentity)
                continue;
            if (_commands.Length >= _maxDrawCommands ||
                _maxBatches - _batchStates.Length <= batchFloor ||
                _maxGlobalSnapshots - (_globalsBaseIndex + _globalsSnapshots.Length) <= globalsFloor)
            {
                LastRedrawSkipped++;
                continue;
            }

            // The stored projection is the column-vector form (transposed): (M V P change)^T =
            // change^T (M V P)^T.
            var projection = Matrix4x4.Transpose(Matrix4x4.Transpose(snapshot.Projection) * change);
            state.Pass = (byte)RenderPass.RenderTexture;
            state.GlobalsIndex = GetOrAddGlobals(projection, snapshot.DrawParameterIndex);
            state.Viewport = viewport;
            state.ScissorEnabled = false;
            state.Scissor = default;
            state.RenderTextureHandle = rt.Handle;
            state.ClearColor = clearColor;
            state.Load = load;
            state.UniformOverride = uniformOverride;

            cmd.SortKey = (cmd.SortKey & ~indexMask) | (_commands.Length & indexMask);
            cmd.PassOrder = passOrder;
            cmd.BatchState = AddBatchStateCopy(state);
            _commands.Add() = cmd;
            LastRedrawDrawn++;
        }
        _batchStateDirty = true;
        return LastRedrawDrawn;
    }

    // A global snapshot of projection and a draw's own parameters (GetOrAddGlobals with
    // parameters other than the current state's).
    private static ushort GetOrAddGlobals(in Matrix4x4 projection, int drawParameterIndex)
    {
        var saved = CurrentState.DrawParameterIndex;
        CurrentState.DrawParameterIndex = drawParameterIndex;
        var index = GetOrAddGlobals(projection);
        CurrentState.DrawParameterIndex = saved;
        return index;
    }

    // A batch state made elsewhere than from the current state (AddBatchState's lookup).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort AddBatchStateCopy(BatchState candidate)
    {
        var candidateSpan = new ReadOnlySpan<byte>(&candidate, sizeof(BatchState));
        var hash = GraphicsSnapshotIndex.Hash(candidateSpan);
        for (var i = _batchIndex.First(hash); i >= 0; i = _batchIndex.Next(i))
        {
            var existingSpan = new ReadOnlySpan<byte>(Unsafe.AsPointer(ref _batchStates[i]), sizeof(BatchState));
            if (candidateSpan.SequenceEqual(existingSpan))
                return (ushort)i;
        }
        var index = (ushort)_batchStates.Length;
        _batchIndex.Add(hash, _batchStates.Length);
        ref var added = ref _batchStates.Add();
        candidateSpan.CopyTo(new Span<byte>(Unsafe.AsPointer(ref added), sizeof(BatchState)));
        return index;
    }
}
