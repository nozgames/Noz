//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where the game looks at its things from: art.cfg's
//
//      [camera]
//      match = pitch 64 distance 40 fov 34         a camera of the game, any name (MeshSight)
//      follow = pitch 5..25 distance 7 fov 50
//
//  What none of them shows is no fault, and what is largest in their pictures comes first. A call's
//  `camera` names one of them, says one in the same words, or is `any`: from every side.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Cameras
{
    public static readonly Param Param = new("camera", ParamKind.List, "where it is seen from: a camera of art.cfg [camera] by name, or `pitch 40..64 distance 30 fov 34` (degrees down, metres, degrees), or `any` side (default: every camera of art.cfg)");

    public static MeshSight[] Of(Game game, Args args)
    {
        var named = args.List(Param.Name);
        if (named is ["any"]) return [];
        var keys = game.Art.GetKeys("camera").ToArray();
        if (named.Length == 0) named = keys;
        return [.. named.Select(n =>
        {
            var key = keys.FirstOrDefault(k => k.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (key == null && !n.Contains(' ')) throw new ArtException($"no camera `{n}`: {(keys.Length > 0 ? string.Join(", ", keys) : "art.cfg [camera] names none")}, `any`, or one as `pitch 40..64 distance 30 fov 34`");
            try { return MeshSight.Parse(key ?? "", key == null ? n : game.Art.GetString("camera", key, "")); }
            catch (ArgumentException e) { throw new ArtException(e.Message.Replace("  ", " ")); }
        })];
    }

    public static MeshBacks.Sight[] For(Model model, MeshSight[] cameras)
    {
        if (cameras.Length == 0) return [];
        var box = Box.Empty;
        foreach (var p in Stage.PointsOf(model.Pose())) box = box.With(p);
        return [.. cameras.SelectMany(c => c.Of(model.Yaw, MathF.Max(box.Size.Length(), 1e-3f)))];
    }
}

// A state of a mesh, as the game shows it: `without` joints or props, `with` other meshes at the same
// place or only some joints of them (`worn:torn_deck+torn_back`).
public static class State
{
    public static readonly Param Without = new("without", ParamKind.List, "joints or props that are not there, with what hangs on them, by name (`*` at the end): a plate shot off"),
        With = new("with", ParamKind.List, "other meshes drawn at the same place (a cart's horse), or only some joints of one: worn:torn_deck+torn_back");

    // revision: the others as they were then too; one that was not there yet is left out.
    public static Model Of(Studio studio, Model model, Args args, string? revision = null)
    {
        var (without, with) = (args.List(Without.Name), args.List(With.Name));
        if (without.Length == 0 && with.Length == 0) return model;
        var others = new List<(Model Model, string[]? Joints)>();
        foreach (var item in with)
        {
            var colon = item.LastIndexOf(':');
            var (name, joints) = colon > 1 ? (item[..colon], item[(colon + 1)..].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : (item, null);
            var other = studio.Model(name, args.From);
            if (revision != null && !name.Contains('@'))
                try { other = studio.At(other.File, revision); }
                catch (ArtException) { continue; }
            others.Add((other, joints));
        }
        return model.In(without, others);
    }
}
