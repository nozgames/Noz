//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a mesh's parts are for (docs/MeshFormat.md, "Parts: collision, shots, emission") and
//  the lamps it carries ("Lights"). A face group (`faces`) has a role:
//
//      render      drawn (the default; every mesh before roles)
//      collision   what players and monsters walk on and bump into in a level, never drawn;
//                  kind=solid|clip|playerclip|monsterclip|slideclip (default solid)
//      both        drawn and colliding with the same triangles (a greybox wall)
//      shot        never drawn, never collides: only stops shots (a stand-in for drawn parts
//                  marked noshot, or more of what stops them)
//
//  and flags for the drawn ones: noshot=#true (drawn, never stops a shot: grass, cloth, decor),
//  noshadow=#true (casts no sun shadow), emission=<strength> (glows: the vertices' emission
//  strength, 1 = unlit, more glows; the colour stays the palette's). A drawn part is what a Mesh
//  asset draws; a level (ScenePieceLibrary) takes every part with its role.
//
//      faces part=fort_wall_4_stone { ... }
//      faces part=fort_wall_4_decor noshot=#true { ... }
//      faces part=fort_wall_4_col_0 role=collision { ... }
//      faces part=fort_cresset_fire emission=1.6 { ... }
//      lights {
//          light lamp { position 0 1.2 0.3; color 1 0.66 0.36; radius 10; intensity 0.9; flicker 0.25 }
//      }
//
//  A light is a level's point light (LevelLight) in the mesh's model space, with the `.level`
//  light's fields and defaults (colour 1 1 1, radius 6, intensity 1, flicker 0). The Mesh asset
//  has no chunk for them: they light a level that places the mesh.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshRole : byte
{
    Render,
    Collision,
    Both,
    Shot,
}

public sealed class MeshLight
{
    public const float DefaultRadius = 6f;
    public const float DefaultIntensity = 1f;

    public string Name = "";
    public Vector3 Position;
    public Vector3 Color = Vector3.One;
    public float Radius = DefaultRadius;
    public float Intensity = DefaultIntensity;
    public float Flicker;
    public int Line;
    public int Column;

    public MeshLight Clone() => (MeshLight)MemberwiseClone();
}

public sealed partial class MeshFile
{
    public List<MeshLight> Lights = [];

    public static string RoleName(MeshRole role) => role switch
    {
        MeshRole.Collision => "collision",
        MeshRole.Both => "both",
        MeshRole.Shot => "shot",
        _ => "render",
    };

    public static MeshRole? ParseRole(string text) => text switch
    {
        "render" => MeshRole.Render,
        "collision" => MeshRole.Collision,
        "both" => MeshRole.Both,
        "shot" => MeshRole.Shot,
        _ => null,
    };

    public static string KindName(LevelCollisionKind kind) => kind switch
    {
        LevelCollisionKind.Clip => "clip",
        LevelCollisionKind.PlayerClip => "playerclip",
        LevelCollisionKind.MonsterClip => "monsterclip",
        LevelCollisionKind.SlideClip => "slideclip",
        _ => "solid",
    };

    public static LevelCollisionKind? ParseKind(string text) => text switch
    {
        "solid" => LevelCollisionKind.Solid,
        "clip" => LevelCollisionKind.Clip,
        "playerclip" => LevelCollisionKind.PlayerClip,
        "monsterclip" => LevelCollisionKind.MonsterClip,
        "slideclip" => LevelCollisionKind.SlideClip,
        _ => null,
    };

    // True when any part is more than drawn (collision, shot-only).
    public bool HasCollisionParts => Groups.Exists(g => g.Role != MeshRole.Render);

    // The group's role and flags from its `faces` node (warnings for what doesn't apply).
    private void ReadGroupRole(KdlNode node, MeshFaceGroup group)
    {
        if (node.Prop("role") is { } role)
        {
            var text = role.AsString();
            if (ParseRole(text) is { } parsed) group.Role = parsed;
            else throw node.Error($"faces role `{text}`: expected render, collision, both or shot");
        }
        if (node.Prop("kind") is { } kind)
        {
            var text = kind.AsString();
            if (ParseKind(text) is { } parsed) group.Kind = parsed;
            else throw node.Error($"faces kind `{text}`: expected solid, clip, playerclip, monsterclip or slideclip");
            if (!group.Collides)
                Warn(node, $"faces kind `{text}` is ignored: only a collision or both part collides");
        }
        group.NoShot = node.PropBool("noshot", false);
        group.NoShadow = node.PropBool("noshadow", false);
        if (node.Prop("emission") is not null)
        {
            group.Emission = node.PropFloat("emission", 0f);
            if (!(group.Emission >= 0f) || !float.IsFinite(group.Emission))
                throw node.Error("faces emission is a strength of 0 or more (1 = unlit, more glows)");
        }
        if (!group.Drawn && (group.NoShot || group.NoShadow || group.Emission > 0f))
            Warn(node, $"a {RoleName(group.Role)} part is never drawn: noshot, noshadow and emission are ignored");
    }

    private static void WriteGroupRole(KdlNode faces, MeshFaceGroup group)
    {
        if (group.Role != MeshRole.Render) faces.SetProp("role", RoleName(group.Role));
        if (group.Collides && group.Kind != LevelCollisionKind.Solid) faces.SetProp("kind", KindName(group.Kind));
        if (group.NoShot) faces.SetProp("noshot", KdlValue.FromBool(true));
        if (group.NoShadow) faces.SetProp("noshadow", KdlValue.FromBool(true));
        if (group.Emission > 0f) faces.SetProp("emission", Number(group.Emission));
    }

    // The same mesh with these groups' roles and flags (as many groups, in order; the faces are
    // the groups' own): what the mesh editor's part fields write.
    public MeshFile WithGroupRoles(IReadOnlyList<MeshFaceGroup> roles)
    {
        if (roles.Count != Groups.Count)
            throw new ArgumentException($"{roles.Count} groups for {Groups.Count}", nameof(roles));
        var groups = new List<MeshFaceGroup>(Groups.Count);
        for (var i = 0; i < Groups.Count; i++)
        {
            var copy = Groups[i].CloneShallow();
            copy.Role = roles[i].Role;
            copy.Kind = roles[i].Kind;
            copy.NoShot = roles[i].NoShot;
            copy.NoShadow = roles[i].NoShadow;
            copy.Emission = roles[i].Emission;
            groups.Add(copy);
        }
        var mesh = Copy();
        mesh.Groups = groups;
        return mesh;
    }

    // ---- lights ----

    private void ReadLights(KdlNode node)
    {
        foreach (var l in node.Children ?? [])
        {
            if (l.Name != "light")
            {
                Warn(l, $"`{l.Name}` in lights is ignored (expected `light name {{ position x y z }}`)");
                continue;
            }
            var light = new MeshLight { Name = l.GetString(0), Line = l.Line, Column = l.Column };
            foreach (var prop in l.Props)
                Warn(l, $"light property `{prop.Name}` is ignored (a light's values are its children)");
            foreach (var child in l.Children ?? [])
            {
                switch (child.Name)
                {
                    case "position":
                        light.Position = Vector3Of(child, "a light position is `position x y z`");
                        break;
                    case "color":
                        light.Color = Vector3Of(child, "a light colour is `color r g b`");
                        break;
                    case "radius":
                        light.Radius = ScalarOf(child, "a light radius is `radius m`");
                        break;
                    case "intensity":
                        light.Intensity = ScalarOf(child, "a light intensity is `intensity x`");
                        break;
                    case "flicker":
                        light.Flicker = ScalarOf(child, "a light flicker is `flicker 0..1`");
                        break;
                    default:
                        Warn(child, $"`{child.Name}` in a light is ignored (expected position, color, radius, intensity or flicker)");
                        break;
                }
            }
            if (!(light.Radius > 0f)) throw l.Error($"light `{light.Name}`: radius must be above 0");
            if (!(light.Intensity >= 0f)) throw l.Error($"light `{light.Name}`: intensity must be 0 or more");
            if (!(light.Flicker >= 0f && light.Flicker <= 1f)) throw l.Error($"light `{light.Name}`: flicker is 0..1");
            if (Lights.Exists(other => other.Name == light.Name))
                Warn(l, $"light `{light.Name}` is named twice");
            Lights.Add(light);
        }
    }

    private static Vector3 Vector3Of(KdlNode node, string message)
    {
        if (node.ArgCount != 3) throw node.Error(message);
        var value = new Vector3(node.GetFloat(0), node.GetFloat(1), node.GetFloat(2));
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z)) throw node.Error(message);
        return value;
    }

    private static float ScalarOf(KdlNode node, string message)
    {
        if (node.ArgCount != 1) throw node.Error(message);
        var value = node.GetFloat(0);
        if (!float.IsFinite(value)) throw node.Error(message);
        return value;
    }

    private void WriteLights(KdlDocument document)
    {
        if (Lights.Count == 0) return;
        var lights = document.Add(new KdlNode("lights") { Children = [] });
        foreach (var light in Lights)
        {
            var l = new KdlNode("light", KdlValue.FromString(light.Name)) { InlineChildren = true };
            l.AddChild(new KdlNode("position", Number(light.Position.X), Number(light.Position.Y), Number(light.Position.Z)));
            if (light.Color != Vector3.One)
                l.AddChild(new KdlNode("color", Number(light.Color.X), Number(light.Color.Y), Number(light.Color.Z)));
            l.AddChild(new KdlNode("radius", Number(light.Radius)));
            if (light.Intensity != MeshLight.DefaultIntensity) l.AddChild(new KdlNode("intensity", Number(light.Intensity)));
            if (light.Flicker != 0f) l.AddChild(new KdlNode("flicker", Number(light.Flicker)));
            lights.AddChild(l);
        }
    }
}
