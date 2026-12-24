//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Effects (docs/MeshFormat.md, "Effects"): `.vfx3d` particle effects a mesh carries, each
//  bound like a prop, that play wherever the mesh is drawn.
//
//      effects {
//          effect wisp "../vfx/shaman_staff_wisp.vfx3d" socket=effect
//          effect smoke "../vfx/smoke_puff.vfx3d" bone=staff { position 0 1 0; rotation 0 0 0; scale 0.5 }
//          effect fire "../vfx/brazier_fire.vfx3d" { position 0 0.9 0 }
//      }
//
//  socket=<socket> or bone=<bone> (a rigged mesh's), or neither (the mesh's model space; a static
//  mesh's only other form is socket=, its sockets being in model space). The optional placement
//  is a prop's: `position`, `rotation` (degrees, X then Y then Z), uniform `scale`, applied in the
//  bind's frame (the effect's +Y is the socket's +Y). A variant or a kit has its own effects
//  (after its parent's, bound to the bones and sockets it inherits); a holder takes its props'
//  effects as `<prop>/<effect>`, bound through the prop (its bone, its float clip, its scale).
//  `auto=#false` (written only then) makes a manual effect: a place and an asset for an effect
//  something else starts (a muzzle flash the game plays per shot), or only to author it in
//  context; nothing plays it by itself (MeshEffectPlayer3D, a level, the editor's preview).
//
//  Parse keeps what the file says (Effects). EffectBindings gives every effect of a resolved
//  mesh (the parent's, its own, its props'), each with its bind, its frame relative to the
//  bind bone's rest frame (Local) and where it came from; Build makes the MeshEffect records the
//  Mesh and SkinnedMesh assets carry. Errors (InvalidDataException, file(line,col) at the node;
//  one in a prop's file quotes that file's position too): the file missing or not a `.vfx3d`, an
//  unknown bone or socket, a name given twice or the parent's, a bone on a mesh without bones,
//  `scale` not above 0. The export reads the effect's name only (the asset by its file's name),
//  never its content: a .vfx3d changing doesn't make a mesh stale.
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshFileEffect
{
    public const string Extension = ".vfx3d";

    public string Name = "";
    public string Path = "";                // the .vfx3d, relative to the .mesh
    public string? Bone;                    // bound to this bone, or
    public string? Socket;                  // to this socket (neither: model space)
    public Vector3 Position;
    public Vector3 Rotation;                // degrees about X, then Y, then Z (Blender's XYZ Euler)
    public float Scale = 1f;
    public bool Auto = true;                // false (`auto=#false`): a manual effect, started by its user
    public int Line;
    public int Column;

    public bool HasOffset => Position != Vector3.Zero || Rotation != Vector3.Zero;
    public bool HasScale => Scale != 1f;

    // Its placement as a frame relative to the bind's: the scale, the rotation, then the position.
    public Matrix4x4 Placement
    {
        get
        {
            var offset = HasOffset
                ? Matrix4x4.CreateFromQuaternion(MeshImporter.SocketRotation(Rotation)) * Matrix4x4.CreateTranslation(Position)
                : Matrix4x4.Identity;
            return HasScale ? Matrix4x4.CreateScale(Scale) * offset : offset;
        }
    }

    public MeshFileEffect Clone() => (MeshFileEffect)MemberwiseClone();
}

// Where a resolved effect comes from: the file's own `effects`, or a prop's (`<prop>/<effect>`).
public enum MeshEffectSource : byte { Own, Prop }

public sealed class MeshEffectBinding
{
    public required string Name { get; init; }          // `wisp`, `staff/wisp`
    public required string Path { get; init; }          // as its file writes it
    public required string File { get; init; }          // the .vfx3d, absolute
    public required string Asset { get; init; }         // the Vfx3D asset's name (the file's name)
    public string? Bone { get; init; }                  // the bind bone (null: model space)
    public string? Socket { get; init; }                // the socket it was bound by
    public Matrix4x4 Local { get; init; }               // relative to Bone's rest frame (placement in)
    public float Scale { get; init; } = 1f;             // its own scale times its prop's
    public string? Prop { get; init; }                  // the prop it came through (full name)
    public bool Auto { get; init; } = true;             // false: manual (never starts by itself)
    public MeshEffectSource Source { get; init; }
    public bool Inherited { get; init; }                // a variant's parent's (its props' too)
    public required string DeclaredIn { get; init; }    // the file whose `effect` node made it
    public int Line { get; init; }
    public int Column { get; init; }

    public string Bind => Socket != null ? "socket " + Socket : Bone != null ? "bone " + Bone : "model";
}

public sealed partial class MeshFile
{
    // The `effects` node as written (a variant's: its own).
    public List<MeshFileEffect> Effects = [];

    // ---- reading ----

    private void ReadEffects(KdlNode node)
    {
        foreach (var e in node.Children ?? [])
        {
            if (e.Name != "effect")
            {
                Warn(e, $"`{e.Name}` in effects is ignored (expected `effect name \"path.vfx3d\" socket=name`, bone=name or neither)");
                continue;
            }
            if (e.ArgCount != 2) throw e.Error("an effect is `effect name \"path.vfx3d\"` with socket=name, bone=name or neither (model space), the path relative to this .mesh, and an optional `{ position x y z; rotation x y z; scale s }`");
            var effect = new MeshFileEffect
            {
                Name = e.GetString(0),
                Path = e.GetString(1),
                Bone = e.Prop("bone")?.AsString(),
                Socket = e.Prop("socket")?.AsString(),
                Auto = e.Prop("auto")?.AsBool() ?? true,
                Line = e.Line,
                Column = e.Column,
            };
            if (effect.Name.Length == 0 || effect.Name.Contains('/'))
                throw e.Error($"an effect's name can't be empty or have a `/` in it (`{effect.Name}`; a prop's are named `<prop>/<effect>`)");
            if (!effect.Path.EndsWith(MeshFileEffect.Extension, StringComparison.OrdinalIgnoreCase))
                throw e.Error($"effect `{effect.Name}`: `{effect.Path}` is not a {MeshFileEffect.Extension} file");
            if (effect.Bone != null && effect.Socket != null)
                throw e.Error($"effect `{effect.Name}` has bone= and socket=: one of them, or neither (model space)");
            if (effect.Bone is { Length: 0 } || effect.Socket is { Length: 0 })
                throw e.Error($"effect `{effect.Name}` has an empty {(effect.Bone != null ? "bone" : "socket")}=");
            if (Effects.Exists(o => o.Name == effect.Name)) throw e.Error($"effect `{effect.Name}` is named twice");
            foreach (var property in e.Props)
                if (property.Name is not ("bone" or "socket" or "auto"))
                    Warn(e, $"effect property `{property.Name}` is ignored (expected bone, socket or auto)");
            foreach (var child in e.Children ?? [])
            {
                switch (child.Name)
                {
                    case "position":
                        effect.Position = ReadVector(child, "an effect's position is `position x y z` (metres, in the bind's frame)");
                        break;
                    case "rotation":
                        effect.Rotation = ReadVector(child, "an effect's rotation is `rotation x y z` in degrees");
                        break;
                    case "scale":
                        if (child.ArgCount != 1) throw child.Error("an effect's scale is `scale s`: one number, the same on every axis");
                        effect.Scale = child.GetFloat(0);
                        if (!float.IsFinite(effect.Scale) || !(effect.Scale > 0f))
                            throw child.Error($"effect `{effect.Name}`'s scale must be above 0 (is {child.GetFloat(0).ToString(CultureInfo.InvariantCulture)})");
                        break;
                    default:
                        Warn(child, $"`{child.Name}` in an effect is ignored (expected position, rotation or scale)");
                        break;
                }
            }
            Effects.Add(effect);
        }
    }

    // ---- writing ----

    private void WriteEffects(KdlDocument document) => WriteEffects(document, Effects);

    private static void WriteEffects(KdlDocument document, List<MeshFileEffect> list)
    {
        if (list.Count == 0) return;
        var effects = document.Add(new KdlNode("effects") { Children = [] });
        foreach (var effect in list)
        {
            var e = new KdlNode("effect", KdlValue.FromString(effect.Name), KdlValue.FromQuotedString(effect.Path));
            if (effect.Bone != null) e.SetProp("bone", effect.Bone);
            if (effect.Socket != null) e.SetProp("socket", effect.Socket);
            if (!effect.Auto) e.SetProp("auto", KdlValue.FromBool(false));
            if (effect.Position != Vector3.Zero)
                e.AddChild(new KdlNode("position", Number(effect.Position.X), Number(effect.Position.Y), Number(effect.Position.Z)));
            if (effect.Rotation != Vector3.Zero)
                e.AddChild(new KdlNode("rotation", Number(effect.Rotation.X), Number(effect.Rotation.Y), Number(effect.Rotation.Z)));
            if (effect.HasScale)
                e.AddChild(new KdlNode("scale", Number(effect.Scale)));
            if (e.Children != null) e.InlineChildren = true;
            effects.AddChild(e);
        }
    }

    // The `effects` block alone, as Write writes it ("" for none).
    public static string EffectsText(List<MeshFileEffect> effects, string newLine = "\n")
    {
        if (effects.Count == 0) return "";
        var document = new KdlDocument { NewLine = newLine };
        WriteEffects(document, effects);
        return KdlWriter.Write(document);
    }

    // A .mesh file's text with only its `effects` block changed (the editor's save of an effect
    // edit): the block's lines replaced, removed (no effects), or put in where Write puts it when
    // the file had none (after `props`, else `cameras`, `clips`, `bones`; a variant's before its
    // surface; else at the end). Every other byte stays as it was, comments too.
    public static string WithEffectsText(string text, List<MeshFileEffect> effects, string file = "")
    {
        var document = KdlDocument.Parse(text, file);
        var block = EffectsText(effects, document.NewLine);
        var at = document.Nodes.FindIndex(n => n.Name == "effects");
        if (at >= 0)
        {
            var start = LineOffset(text, document.Nodes[at].Line);
            return string.Concat(text.AsSpan(0, start), block, text.AsSpan(NodeEnd(text, start)));
        }
        if (block.Length == 0) return text;
        foreach (var anchor in (string[])["props", "cameras", "clips", "bones"])
        {
            var after = document.Nodes.FindLastIndex(n => n.Name == anchor);
            if (after < 0) continue;
            var end = NodeEnd(text, LineOffset(text, document.Nodes[after].Line));
            return string.Concat(text.AsSpan(0, end), EndsLine(text, end, document.NewLine), block, text.AsSpan(end));
        }
        if (document.Nodes.Exists(n => n.Name == "parent") && !document.Nodes.Exists(n => n.Name == "items"))
        {
            var before = document.Nodes.FindIndex(n => n.Name is "vertices" or "faces" or "edges");
            if (before >= 0)
            {
                var offset = LineOffset(text, document.Nodes[before].Line);
                return string.Concat(text.AsSpan(0, offset), block, text.AsSpan(offset));
            }
        }
        var separator = text.Length == 0 || text.EndsWith('\n') ? "" : document.NewLine;
        return text + separator + block;
    }

    // A new line when the text before `end` doesn't end one (a node on the file's last line).
    private static string EndsLine(string text, int end, string newLine) => end > 0 && text[end - 1] != '\n' ? newLine : "";

    // ---- resolving ----

    private InvalidDataException EffectError(MeshFileEffect effect, string message) =>
        new(new MeshDiagnostic(File, effect.Line, effect.Column, message).ToString());

    // Every effect of the resolved mesh (MeshFile.Resolve): a variant's parent's first (marked
    // Inherited), then its own (the file's `effects`), then its own props' (`<prop>/<effect>`).
    // Throws InvalidDataException at the node of the first that doesn't bind.
    public List<MeshEffectBinding> EffectBindings()
    {
        var result = new List<MeshEffectBinding>();
        if (ParentMesh is { } parent)
            foreach (var inherited in parent.EffectBindings())
                result.Add(Copy(inherited, inherited.Name, inherited.Bone, inherited.Socket, inherited.Local, inherited.Scale, inherited.Prop, true));
        var owner = ParentMesh != null ? $"the parent `{Parent}`" : "the mesh";

        foreach (var effect in Effects)
        {
            if (result.Exists(b => b.Name == effect.Name))
                throw EffectError(effect, $"effect `{effect.Name}`: {owner} has an effect `{effect.Name}` already");
            var path = ResolvePath(File, effect.Path);
            if (!System.IO.File.Exists(path))
                throw EffectError(effect, $"effect `{effect.Name}`: `{effect.Path}` not found ({path})");
            string? bone = null;
            var local = effect.Placement;
            if (effect.Bone != null)
            {
                if (!IsRigged)
                    throw EffectError(effect, $"effect `{effect.Name}` is on bone `{effect.Bone}`, but the mesh has no bones (a static mesh's effects are on a socket or in model space)");
                if (FindBone(effect.Bone) < 0)
                    throw EffectError(effect, $"effect `{effect.Name}` is on bone `{effect.Bone}`, which {owner} doesn't have");
                bone = effect.Bone;
            }
            else if (effect.Socket != null)
            {
                var socket = Sockets.Find(s => s.Name == effect.Socket);
                if (socket == null)
                    throw EffectError(effect, $"effect `{effect.Name}` is on socket `{effect.Socket}`, which {owner} doesn't have");
                if (!IsRigged && socket.Bone != null)
                    throw EffectError(effect, $"effect `{effect.Name}` is on socket `{effect.Socket}`, whose bone `{socket.Bone}` the mesh doesn't have");
                if (socket.Bone != null && FindBone(socket.Bone) < 0)
                    throw EffectError(effect, $"effect `{effect.Name}` is on socket `{effect.Socket}`, whose bone `{socket.Bone}` the mesh doesn't have");
                bone = socket.Bone;
                local = local * socket.Local;
            }
            result.Add(new MeshEffectBinding
            {
                Name = effect.Name,
                Path = effect.Path,
                File = path,
                Asset = System.IO.Path.GetFileNameWithoutExtension(path),
                Bone = bone,
                Socket = effect.Socket,
                Local = local,
                Scale = effect.Scale,
                Auto = effect.Auto,
                Source = MeshEffectSource.Own,
                DeclaredIn = File,
                Line = effect.Line,
                Column = effect.Column,
            });
        }

        // Its own props' effects (a variant's parent's props' came with the parent's), bound
        // through the prop: on the prop's bones (`<prop>/<bone>`, rigid, the prop's scale on the
        // left), or its model space on the prop's bind.
        for (var i = InheritedPropCount; i < PropBindings.Count; i++)
        {
            var prop = PropBindings[i];
            if (prop.Parent >= 0) continue;     // nested: in its holder prop's effects
            List<MeshEffectBinding> effects;
            try { effects = prop.Mesh.EffectBindings(); }
            catch (InvalidDataException e)
            {
                throw new InvalidDataException(new MeshDiagnostic(prop.DeclaredIn, prop.Line, prop.Column, $"prop `{prop.Name}`: {e.Message}").ToString());
            }
            var prefix = prop.Name + "/";
            var scale = prop.Scale != 1f ? Matrix4x4.CreateScale(prop.Scale) : Matrix4x4.Identity;
            foreach (var e in effects)
            {
                var onModel = e.Bone == null;
                result.Add(Copy(e, prefix + e.Name,
                    onModel ? prop.Bone : prefix + e.Bone,
                    e.Socket != null ? prefix + e.Socket : null,
                    onModel ? e.Local * prop.Local : e.Local * scale,
                    e.Scale * prop.Scale,
                    e.Prop != null ? prefix + e.Prop : prop.Name,
                    false));
            }
        }
        return result;
    }

    private static MeshEffectBinding Copy(MeshEffectBinding b, string name, string? bone, string? socket, Matrix4x4 local, float scale, string? prop, bool inherited) => new()
    {
        Name = name,
        Path = b.Path,
        File = b.File,
        Asset = b.Asset,
        Bone = bone,
        Socket = socket,
        Local = local,
        Scale = scale,
        Prop = prop,
        Auto = b.Auto,
        Source = prop != null ? MeshEffectSource.Prop : MeshEffectSource.Own,
        Inherited = inherited,
        DeclaredIn = b.DeclaredIn,
        Line = b.Line,
        Column = b.Column,
    };

    // The MeshEffect records of a resolved mesh: a static mesh's in model space, a rigged one's on
    // its rig's joints (rig: RigImporter.BuildRig of the same mesh), each prop's by its index
    // in PropBindings (SkinnedMesh.Props' order).
    public static MeshEffect[] BuildEffects(MeshFile mesh, Rig? rig)
    {
        var bindings = mesh.EffectBindings();
        var effects = new MeshEffect[bindings.Count];
        for (var i = 0; i < effects.Length; i++)
        {
            var b = bindings[i];
            var joint = -1;
            if (b.Bone != null)
            {
                if (rig == null || (joint = rig.FindJoint(b.Bone)) < 0)
                    throw new InvalidDataException(new MeshDiagnostic(b.DeclaredIn, b.Line, b.Column, $"effect `{b.Name}`'s bone `{b.Bone}` isn't in the rig").ToString());
            }
            var prop = b.Prop != null ? mesh.PropBindings.FindIndex(p => p.Name == b.Prop) : -1;
            effects[i] = new MeshEffect(b.Name, b.Asset, b.Socket ?? "", joint, b.Local, prop, b.Auto);
        }
        if (effects.Length > MeshEffect.MaxEffects)
            throw new InvalidDataException($"{mesh.File}: {effects.Length} effects; a mesh can have {MeshEffect.MaxEffects}");
        return effects;
    }

    // The .vfx3d files a resolved mesh's effects name (for a reader; the export doesn't depend on them).
    public IEnumerable<string> EffectFiles()
    {
        List<MeshEffectBinding> bindings;
        try { bindings = EffectBindings(); }
        catch (InvalidDataException) { yield break; }
        foreach (var b in bindings) yield return b.File;
    }
}
