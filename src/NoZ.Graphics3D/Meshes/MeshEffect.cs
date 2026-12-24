//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The effects a mesh carries (docs/MeshFormat.md, "Effects"): each a `.vfx3d` effect
//  (Vfx3D, by its asset's name) on a joint, a socket or the mesh's model space, that plays
//  wherever the mesh is drawn (MeshEffectPlayer3D keeps a drawn instance's effects alive). A
//  static Mesh's and a SkinnedMesh's are the same records:
//
//      effect model = Local * world[Joint] * model    (a SkinnedMesh's pose, ComputeWorld's)
//      effect model = Local * RootTransform * model   (Joint -1 on a SkinnedMesh)
//      effect model = Local * model                   (a static Mesh: Joint is always -1)
//
//  Local is the bind's frame (the joint's rest frame, or the socket's frame on it) with the
//  effect's placement applied (scale, rotation, position); a socket's is in it already (Socket
//  names it, for reading). An effect a holder took from one of its props (`<prop>/<effect>`)
//  names that prop (Prop, an index into SkinnedMesh.Props): it plays only where the prop is
//  drawn.
//
//  A manual effect (`auto=#false`, Auto false) is a place and an asset the mesh names for an
//  effect something else starts (a muzzle flash the game plays per shot), or only for authoring
//  it in context: MeshEffectPlayer3D never starts it and a level leaves it out. Game code that
//  wants one finds it by name (Mesh.FindEffect / SkinnedMesh.FindEffect, a prop's as
//  `<prop>/<effect>`), takes its frame (FrameIn) and plays the resolved effect there itself.
//
//  Chunk (optional, last; a file without effects has none, so every file written before this
//  reads and writes as it did, and an older reader stops before it):
//      "EFCT" (uint FourCC), count (int), then per effect: name, asset, socket (strings; socket
//      "" for none), joint (int, -1: none), local (16 floats), prop (int, -1: none),
//      flags (byte: 1 = manual, not Auto)
//  A Mesh has it after its texture name; a SkinnedMesh after its other chunks.
//

using System.Numerics;

namespace NoZ;

public sealed class MeshEffect(string name, string asset, string socket, int joint, Matrix4x4 local, int prop, bool auto = true)
{
    public const uint Tag = 0x54434645;     // "EFCT" little-endian
    public const int MaxEffects = 256;
    private const byte ManualFlag = 1;

    public string Name { get; } = name;         // `wisp`, a prop's `staff/wisp`
    public string Asset { get; } = asset;       // the Vfx3D asset's name
    public string Socket { get; } = socket;     // the socket it was bound by ("": a bone or the model)
    public int Joint { get; } = joint;          // -1: model space
    public Matrix4x4 Local { get; } = local;
    public int Prop { get; } = prop;            // the prop it came through, -1: the mesh's own
    // Plays by itself wherever the mesh is drawn (false: a manual effect, started by its user).
    public bool Auto { get; } = auto;

    // Its frame on a static mesh drawn at model.
    public Matrix4x4 FrameIn(in Matrix4x4 model) => Local * model;

    // Its frame on a skinned mesh drawn at model with its joints posed (world: ComputeWorld's);
    // false when its joint isn't in world.
    public bool FrameIn(SkinnedMesh mesh, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> world, out Matrix4x4 frame)
    {
        if (Joint < 0) frame = Local * mesh.RootTransform * model;
        else if (Joint < world.Length) frame = Local * world[Joint] * model;
        else
        {
            frame = Matrix4x4.Identity;
            return false;
        }
        return true;
    }

    // The same with the frame a joint-less effect is on given (root: where the mesh's model space
    // is: a held prop's PropMatrix; a drawn mesh's own RootTransform otherwise).
    public bool FrameIn(in Matrix4x4 root, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> world, out Matrix4x4 frame)
    {
        if (Joint < 0) frame = Local * root * model;
        else if (Joint < world.Length) frame = Local * world[Joint] * model;
        else
        {
            frame = Matrix4x4.Identity;
            return false;
        }
        return true;
    }

    // The index of the effect named so in a list (ordinal; a prop's `<prop>/<effect>`), -1: none.
    public static int Find(MeshEffect[] effects, string name)
    {
        for (var i = 0; i < effects.Length; i++)
            if (string.Equals(effects[i].Name, name, StringComparison.Ordinal)) return i;
        return -1;
    }

    // The effect asset (Resolve, or the registry on first use); null: not loaded.
    public Vfx3D? Effect { get; set; }
    public bool Resolved { get; set; }

    // Looks the effect up (a resolver, else the asset registry: Asset.Get, no load, no allocation).
    public Vfx3D? Resolve(Func<string, Vfx3D?>? resolver = null)
    {
        if (Resolved) return Effect;
        Effect = resolver != null ? resolver(Asset) : global::NoZ.Asset.Get<Vfx3D>(Vfx3D.Type, Asset);
        Resolved = true;
        return Effect;
    }

    // Every effect of a list resolved (load time; a host that loads effects later resolves again).
    public static void ResolveAll(MeshEffect[] effects, Func<string, Vfx3D?>? resolver = null)
    {
        foreach (var e in effects)
        {
            e.Resolved = false;
            e.Resolve(resolver);
        }
    }

    public static void Write(BinaryWriter writer, IReadOnlyList<MeshEffect> effects, int jointCount, int propCount)
    {
        if (effects.Count > MaxEffects)
            throw new InvalidDataException($"A mesh can have {MaxEffects} effects, not {effects.Count}.");
        writer.Write(Tag);
        writer.Write(effects.Count);
        foreach (var e in effects)
        {
            if (e.Joint < -1 || e.Joint >= jointCount)
                throw new InvalidDataException($"Effect '{e.Name}' is on joint {e.Joint}; the mesh has {jointCount}.");
            if (e.Prop < -1 || e.Prop >= propCount)
                throw new InvalidDataException($"Effect '{e.Name}' names prop {e.Prop}; the mesh has {propCount}.");
            writer.Write(e.Name ?? "");
            writer.Write(e.Asset ?? "");
            writer.Write(e.Socket ?? "");
            writer.Write(e.Joint);
            var m = e.Local;
            writer.Write(m.M11); writer.Write(m.M12); writer.Write(m.M13); writer.Write(m.M14);
            writer.Write(m.M21); writer.Write(m.M22); writer.Write(m.M23); writer.Write(m.M24);
            writer.Write(m.M31); writer.Write(m.M32); writer.Write(m.M33); writer.Write(m.M34);
            writer.Write(m.M41); writer.Write(m.M42); writer.Write(m.M43); writer.Write(m.M44);
            writer.Write(e.Prop);
            writer.Write(e.Auto ? (byte)0 : ManualFlag);
        }
    }

    // After the tag.
    public static MeshEffect[] Read(BinaryReader reader, int jointCount, int propCount)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxEffects)
            throw new InvalidDataException($"Invalid effect count {count}.");
        var effects = new MeshEffect[count];
        for (var i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            var asset = reader.ReadString();
            var socket = reader.ReadString();
            var joint = reader.ReadInt32();
            if (joint < -1 || joint >= jointCount)
                throw new InvalidDataException($"Effect '{name}' is on joint {joint}; the mesh has {jointCount}.");
            var local = new Matrix4x4(
                reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var prop = reader.ReadInt32();
            if (prop < -1 || prop >= propCount)
                throw new InvalidDataException($"Effect '{name}' names prop {prop}; the mesh has {propCount}.");
            var flags = reader.ReadByte();
            effects[i] = new MeshEffect(name, asset, socket, joint, local, prop, (flags & ManualFlag) == 0);
        }
        return effects;
    }
}
