//
//  The clips the game plays while it turns the character (`turns` in art.cfg): how far one cycle of
//  the clip goes round, in degrees, + to his left (the game's yaw growing). Such a clip's planted
//  foot goes round him the other way in the clip and stays put in the world; `rig feet` takes that
//  turn out as it takes a root_speed out (Score/FootScan.cs). In art.cfg and not in the .anim's
//  header: the importer warns on a key it doesn't know and the editor's save drops it.
//

namespace MeshConvert.AutoRig;

public static class ClipTurns
{
    // The turn a clip of this mesh is played with (any character's on its body), or null.
    public static float? Of(string meshPath, string clip)
    {
        var project = Project.Current;
        if (project.Characters.Count == 0) return null;
        foreach (var c in project.OnBody(Garment.Worn.Read(meshPath)?.BodyPath ?? meshPath))
            if (c.Turns.TryGetValue(clip, out var degrees)) return degrees;
        return null;
    }
}
