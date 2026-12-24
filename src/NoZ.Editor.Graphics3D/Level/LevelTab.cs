//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Tab in the level editor, the model (LevelEditor.Nested.cs drives it), as a kit's parts
//  (MeshKitPart.Tab): Blender's object mode with Unity's prefab in a scene.
//
//    Tab         the active object, a placed mesh or an entity (anything with a `.mesh` of its
//                own: `mesh <name> asset=<piece>`, `entity <name> asset=<piece>`), opens its mesh
//                nested at its placement (Open in Context). Anything else active (a marker, a
//                light, a clip box, a group), or nothing, and Tab leaves the level as it leaves
//                every editor (nested: back to the opener; the root: the workspace).
//    back        when the nested editor closes (Tab there, the breadcrumb), the object it was
//                opened from is the active one: already active, nothing changes; selected, it
//                becomes the active one; not selected (opened by `level open`), it alone is.
//    frame       the nested editor's place is the object's own matrix in the level.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal static class LevelTab
{
    public enum TabAction { Leave, Open }
    public enum BackAction { Keep, MakeActive, SelectAlone }

    // A placed object whose mesh opens nested in it.
    public static bool Opens(LevelObject? obj) =>
        obj is { IsGroup: false } && obj.Kind is LevelObjectKind.Mesh or LevelObjectKind.Entity && obj.Asset.Length > 0;

    public static TabAction Tab(LevelObject? active) => Opens(active) ? TabAction.Open : TabAction.Leave;

    public static BackAction Back(string name, bool selected, string? active) =>
        active == name ? BackAction.Keep : selected ? BackAction.MakeActive : BackAction.SelectAlone;

    // Where the object's mesh is nested: its own matrix (false: no such placed object).
    public static bool Frame(LevelObject? obj, out Matrix4x4 frame)
    {
        frame = Matrix4x4.Identity;
        if (obj is not { IsGroup: false }) return false;
        frame = obj.Matrix;
        return true;
    }
}
