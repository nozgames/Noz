//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Edits of a mesh's own effects (MeshFile.Effects.cs; docs/MeshFormat.md "Effects"), as
//  the mesh editor's rows, fields, G / R / S and `mesheffects` verbs make them: each takes the
//  resolved mesh and gives a new one (a copy with a new `Effects` list; nothing else changes, so
//  a save rewrites the `effects` block alone), checked by binding every effect again (an effect
//  that doesn't bind refuses the edit with its message). A variant's parent's effects and a
//  prop's are their files': refused, the message naming the file.
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshEffectEdit
{
    // Why an effect can't be edited here (null: it can).
    public static string? Refusal(MeshFile mesh, string name)
    {
        if (mesh.Effects.Exists(e => e.Name == name)) return null;
        var binding = Bindings(mesh)?.Find(b => b.Name == name);
        if (binding == null) return $"no effect `{name}`";
        if (binding.Source == MeshEffectSource.Prop) return $"effect `{name}` comes with prop `{binding.Prop}`: edit it in {System.IO.Path.GetFileName(binding.DeclaredIn)}";
        return $"effect `{name}` is the parent's: edit it in {System.IO.Path.GetFileName(binding.DeclaredIn)}";
    }

    // The mesh's effects as bound (null: one doesn't bind).
    public static List<MeshEffectBinding>? Bindings(MeshFile mesh)
    {
        try { return mesh.EffectBindings(); }
        catch (InvalidDataException) { return null; }
    }

    // An own effect's bind frame at rest (model space; without its placement): its bone's rest
    // frame, its socket's, or none (model space).
    public static Matrix4x4 Bind(MeshFile mesh, MeshFileEffect effect)
    {
        if (effect.Bone != null)
            return mesh.FindBone(effect.Bone) is var b and >= 0 ? MeshRestEdit.BoneRest(mesh.Bones[b]) : Matrix4x4.Identity;
        if (effect.Socket != null && mesh.Sockets.Find(s => s.Name == effect.Socket) is { } socket)
            return MeshRestEdit.SocketRest(mesh, socket);
        return Matrix4x4.Identity;
    }

    // Its frame at rest without its scale (what G / R move).
    public static Matrix4x4 Rest(MeshFile mesh, MeshFileEffect effect)
    {
        var offset = Matrix4x4.CreateFromQuaternion(MeshImporter.SocketRotation(effect.Rotation)) * Matrix4x4.CreateTranslation(effect.Position);
        return offset * Bind(mesh, effect);
    }

    public static MeshFile Add(MeshFile mesh, string name, string path, string? bone, string? socket)
    {
        if (NameRefusal(mesh, name) is { } refusal) throw new RestEditException(refusal);
        if (!path.EndsWith(MeshFileEffect.Extension, StringComparison.OrdinalIgnoreCase))
            throw new RestEditException($"`{path}` is not a {MeshFileEffect.Extension} file");
        return With(mesh, effects => effects.Add(new MeshFileEffect { Name = name, Path = path.Replace('\\', '/'), Bone = bone, Socket = socket }));
    }

    public static MeshFile Remove(MeshFile mesh, string name)
    {
        Check(Refusal(mesh, name));
        return With(mesh, effects => effects.RemoveAll(e => e.Name == name));
    }

    // Bound to another bone or socket (both null: model space); its placement kept (relative to the bind).
    public static MeshFile SetBind(MeshFile mesh, string name, string? bone, string? socket)
    {
        Check(Refusal(mesh, name));
        return Change(mesh, name, e =>
        {
            e.Bone = bone;
            e.Socket = socket;
        });
    }

    public static MeshFile SetOffset(MeshFile mesh, string name, Vector3 position, Vector3 rotation)
    {
        Check(Refusal(mesh, name));
        return Change(mesh, name, e =>
        {
            e.Position = MeshRestEdit.RoundPosition(position);
            e.Rotation = MeshRestEdit.RoundAngles(rotation);
        });
    }

    public static MeshFile SetScale(MeshFile mesh, string name, float scale)
    {
        Check(Refusal(mesh, name));
        var rounded = MeshRestEdit.RoundScale(scale);
        if (!float.IsFinite(scale) || !(rounded > 0f))
            throw new RestEditException($"an effect's scale must be above 0 (not {scale.ToString(CultureInfo.InvariantCulture)})");
        return Change(mesh, name, e => e.Scale = rounded);
    }

    // Auto (plays by itself) or manual (`auto=#false`: something else starts it).
    public static MeshFile SetAuto(MeshFile mesh, string name, bool auto)
    {
        Check(Refusal(mesh, name));
        return Change(mesh, name, e => e.Auto = auto);
    }

    // S: its scale times a factor.
    public static MeshFile Scale(MeshFile mesh, string name, float factor) =>
        SetScale(mesh, name, (mesh.Effects.Find(e => e.Name == name)?.Scale ?? 1f) * factor);

    // G / R: its rest frame moved by a model-space transform, kept on its bind.
    public static MeshFile Move(MeshFile mesh, string name, in Matrix4x4 delta)
    {
        Check(Refusal(mesh, name));
        var effect = mesh.Effects.Find(e => e.Name == name)!;
        Matrix4x4.Invert(Bind(mesh, effect), out var unbind);
        var offset = Rest(mesh, effect) * delta * unbind;
        var rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(offset));
        var turns = MathF.Abs(MathF.Abs(Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(delta)).W) - 1f) > 1e-7f;
        return SetOffset(mesh, name, offset.Translation, turns ? RigImporter.ToEulerXyz(rotation, effect.Rotation) : effect.Rotation);
    }

    public static string? NameRefusal(MeshFile mesh, string name)
    {
        if (name.Length == 0 || name.Contains('/') || name.Any(char.IsWhiteSpace)) return $"an effect's name can't be empty or have a `/` or a space in it (`{name}`)";
        if (mesh.Effects.Exists(e => e.Name == name) || Bindings(mesh)?.Exists(b => b.Name == name) == true) return $"there is an effect `{name}` already";
        return null;
    }

    // The file's name, unique among the mesh's effects (`wisp`, `wisp_2`).
    public static string DefaultName(MeshFile mesh, string file)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(file).Replace(' ', '_');
        var name = stem;
        for (var i = 2; NameRefusal(mesh, name) != null; i++) name = $"{stem}_{i}";
        return name;
    }

    private static MeshFile Change(MeshFile mesh, string name, Action<MeshFileEffect> change) =>
        With(mesh, effects =>
        {
            var index = effects.FindIndex(e => e.Name == name);
            var next = effects[index].Clone();
            change(next);
            effects[index] = next;
        });

    // A copy with a new effects list (every other part shared), bound again to check it.
    private static MeshFile With(MeshFile mesh, Action<List<MeshFileEffect>> change)
    {
        var next = mesh.Copy();
        next.Effects = [.. mesh.Effects];
        change(next.Effects);
        try { next.EffectBindings(); }
        catch (InvalidDataException e) { throw new RestEditException(e.Message); }
        return next;
    }

    private static void Check(string? refusal)
    {
        if (refusal != null) throw new RestEditException(refusal);
    }
}
