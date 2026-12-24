//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Keeps the effects of drawn mesh instances alive (MeshEffect.cs): where a host draws a mesh it
//  calls Update with the instance's key (an entity number, a placement index: anything that
//  stays the same while the instance does), the mesh, its model matrix and, for a SkinnedMesh,
//  its posed joints (ComputeWorld's). Each of the mesh's effects is played once (VfxWorld3D.Play)
//  and moved there every frame after (SetTransform). Once a frame, after every Update, EndFrame
//  stops the effects of the instances that were not updated (the entity is gone or no longer
//  drawn): they stop emitting and what is alive plays out (held particles end: VfxWorld3D.Stop). A host for which an instance not
//  updated means "no longer shown" (an editor's eye) calls EndFrame(kill: true) instead: those
//  are gone at once, particles and trails too; Kill(key, mesh, index) ends one effect the same
//  way. Either forgets the slot, so an Update after it plays the effect fresh.
//
//      player.Update(entity, kegMesh, world);                              // a static mesh
//      player.Update(entity, kit, model, jointWorld, MeshEffectPlayer3D.NoProps);   // a holder
//      player.EndFrame();                                                  // then world.Update
//
//  A looping effect keeps playing while its instance is updated (played again if something
//  ended it: a cleared world, the effect reloaded); a one-shot plays once per appearance of the
//  instance. An effect that came through a prop (MeshEffect.Prop) plays only when the prop's bit
//  is set in drawnProps (bit i: prop i; props past 63 follow bit 63): a host that doesn't draw
//  a holder's props passes NoProps.
//
//  A fixed table (made once): no allocation after the constructor. A play the table or the
//  world's pools can't take is dropped and counted (Dropped, the world's DroppedPlays), tried
//  again after RetryFrames, never logged. An effect whose asset isn't loaded (MeshEffect.Resolve
//  finds none) is counted in Missing and not tried again for that instance.
//

using System.Numerics;

namespace NoZ;

public sealed class MeshEffectPlayer3D
{
    public const ulong AllProps = ulong.MaxValue;
    public const ulong NoProps = 0;
    public const int RetryFrames = 30;

    private struct Slot
    {
        public ulong Key;
        public object Mesh;
        public int Effect;
        public VfxHandle3D Handle;
        public uint Frame;          // the frame it was last updated
        public uint RetryAt;        // a dropped play: the frame to try again
        public bool Done;           // a one-shot that played, or no asset: nothing more to start
    }

    private readonly Slot[] _slots;
    private int _count;
    private int _hint;              // where the next Find looks first (hosts update in the same order)
    private uint _frame = 1;

    public MeshEffectPlayer3D(int capacity = 256, VfxWorld3D? world = null)
    {
        _slots = new Slot[Math.Max(1, capacity)];
        World = world;
    }

    // The world it plays in (null: VfxSystem3D's).
    public VfxWorld3D? World { get; set; }
    // A one-shot played again each time it ends (an editor's preview), not once per appearance.
    public bool ReplayOneShots { get; set; }
    public int Capacity => _slots.Length;
    // Instance effects kept (updated this frame or last).
    public int Count => _count;
    public long Started { get; private set; }
    public long Stopped { get; private set; }
    // Ended at once by Kill or EndFrame(kill: true).
    public long Killed { get; private set; }
    public long Dropped { get; private set; }
    public long Missing { get; private set; }
    // How many of the kept ones are playing now (a walk over the table: diagnostics).
    public int Playing
    {
        get
        {
            var world = CurrentWorld;
            if (world == null) return 0;
            var n = 0;
            for (var i = 0; i < _count; i++)
                if (world.IsPlaying(_slots[i].Handle)) n++;
            return n;
        }
    }

    private VfxWorld3D? CurrentWorld => World ?? VfxSystem3D.World;

    // A static mesh's effects at its model matrix.
    public void Update(ulong key, Mesh mesh, in Matrix4x4 model)
    {
        var effects = mesh.Effects;
        for (var i = 0; i < effects.Length; i++)
            Touch(key, mesh, i, effects[i], effects[i].Local * model);
    }

    // A skinned mesh's effects on its pose: world are its joints in model space (ComputeWorld's;
    // an effect on a joint past world's length isn't posed: left out), model its draw matrix.
    public void Update(ulong key, SkinnedMesh mesh, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> world, ulong drawnProps = AllProps)
    {
        var effects = mesh.Effects;
        for (var i = 0; i < effects.Length; i++)
        {
            var e = effects[i];
            if (!e.Auto || (e.Prop >= 0 && (drawnProps & (1UL << Math.Min(e.Prop, 63))) == 0)) continue;
            if (!e.FrameIn(mesh, model, world, out var at)) continue;
            Touch(key, mesh, i, e, at);
        }
    }

    // A held prop drawn as its own instance (its own skeleton posed on the holder: world its
    // joints in the holder's model space, root its frame there, PropMatrix): its effects, posed on
    // it. Every one of them is its own, so none is a prop's.
    public void Update(ulong key, SkinnedMesh mesh, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> world, in Matrix4x4 root)
    {
        var effects = mesh.Effects;
        for (var i = 0; i < effects.Length; i++)
        {
            var e = effects[i];
            if (!e.Auto || !e.FrameIn(root, model, world, out var at)) continue;
            Touch(key, mesh, i, e, at);
        }
    }

    // Any effect at a frame (a host that works out the frame itself), keyed by (key, owner, index).
    public void Update(ulong key, object owner, int index, MeshEffect effect, in Matrix4x4 transform) =>
        Touch(key, owner, index, effect, transform);

    // A manual effect (auto=#false) its user keeps playing for as long as it calls this every
    // frame (a state's effect: a tell, a stun): played on the first call, moved after, and stopped
    // by the EndFrame of the first frame it isn't called (a one-shot plays once per such run).
    // frame: its place (MeshEffect.FrameIn); owner/index as Update's (the mesh and the effect's
    // index in it). The play's handle: Handle(key, owner, index).
    public void UpdateManual(ulong key, object owner, int index, MeshEffect effect, in Matrix4x4 frame) =>
        Touch(key, owner, index, effect, frame, manual: true);

    private void Touch(ulong key, object mesh, int index, MeshEffect effect, in Matrix4x4 transform, bool manual = false)
    {
        // A manual effect is its user's to start (UpdateManual): never played by Update, no slot taken.
        if (!effect.Auto && !manual) return;
        var world = CurrentWorld;
        if (world == null) return;
        var s = Find(key, mesh, index);
        if (s < 0)
        {
            if (_count >= _slots.Length)
            {
                Dropped++;
                return;
            }
            s = _count++;
            _slots[s] = new Slot { Key = key, Mesh = mesh, Effect = index };
            _hint = _count;
        }
        ref var slot = ref _slots[s];
        slot.Frame = _frame;
        if (world.IsPlaying(slot.Handle))
        {
            world.SetTransform(slot.Handle, transform);
            return;
        }
        if (slot.Done || _frame < slot.RetryAt) return;
        var vfx = effect.Resolve();
        if (vfx == null)
        {
            slot.Done = true;
            Missing++;
            return;
        }
        // A one-shot that played and ended: once per appearance (again: ReplayOneShots).
        if (slot.Handle.IsValid && !vfx.Loops && !ReplayOneShots)
        {
            slot.Done = true;
            return;
        }
        slot.Handle = world.Play(vfx, transform, Vector4.One);
        if (!slot.Handle.IsValid)
        {
            Dropped++;
            slot.RetryAt = _frame + RetryFrames;
            return;
        }
        Started++;
    }

    private int Find(ulong key, object mesh, int index)
    {
        if (_hint < _count && Is(_hint, key, mesh, index)) return _hint++;
        for (var i = 0; i < _count; i++)
        {
            if (!Is(i, key, mesh, index)) continue;
            _hint = i + 1;
            return i;
        }
        return -1;
    }

    private bool Is(int i, ulong key, object mesh, int index)
    {
        ref readonly var slot = ref _slots[i];
        return slot.Key == key && slot.Effect == index && ReferenceEquals(slot.Mesh, mesh);
    }

    // Once a frame after every Update: the effects of instances not updated this frame stop
    // (emitting no more; what is alive plays out), or with kill are gone at once (an editor's
    // hidden ones: nothing lingers).
    public void EndFrame() => EndFrame(kill: false);

    public void EndFrame(bool kill)
    {
        var world = CurrentWorld;
        for (var i = _count - 1; i >= 0; i--)
        {
            if (_slots[i].Frame == _frame) continue;
            End(world, i, kill);
            RemoveSlot(i);
        }
        _frame++;
        _hint = 0;
    }

    // One instance's effect gone now (its particles and trails too) and forgotten: the next
    // Update of it plays it fresh. False: it wasn't kept.
    public bool Kill(ulong key, object mesh, int index)
    {
        var s = Find(key, mesh, index);
        if (s < 0) return false;
        End(CurrentWorld, s, kill: true);
        RemoveSlot(s);
        _hint = 0;
        return true;
    }

    private void End(VfxWorld3D? world, int i, bool kill)
    {
        if (world == null || !world.IsPlaying(_slots[i].Handle)) return;
        if (kill)
        {
            world.Kill(_slots[i].Handle);
            Killed++;
        }
        else
        {
            world.Stop(_slots[i].Handle);
            Stopped++;
        }
    }

    private void RemoveSlot(int i)
    {
        _slots[i] = _slots[--_count];
        _slots[_count] = default;
    }

    // Every kept effect stopped (kill: gone now) and forgotten: a level change, a cleared world.
    public void Clear(bool kill = false)
    {
        var world = CurrentWorld;
        for (var i = 0; i < _count; i++)
        {
            if (world == null) break;
            if (kill) world.Kill(_slots[i].Handle);
            else world.Stop(_slots[i].Handle);
        }
        Array.Clear(_slots, 0, _count);
        _count = 0;
    }

    // Whether the instance's effect (by the mesh's effect index) is playing now.
    public bool IsPlaying(ulong key, object mesh, int index)
    {
        var world = CurrentWorld;
        var s = Find(key, mesh, index);
        return s >= 0 && world != null && world.IsPlaying(_slots[s].Handle);
    }

    // The handle playing the instance's effect (default: none).
    public VfxHandle3D Handle(ulong key, object mesh, int index)
    {
        var s = Find(key, mesh, index);
        return s >= 0 ? _slots[s].Handle : default;
    }

    public void ResetStats()
    {
        Started = Stopped = Killed = Dropped = Missing = 0;
    }
}
