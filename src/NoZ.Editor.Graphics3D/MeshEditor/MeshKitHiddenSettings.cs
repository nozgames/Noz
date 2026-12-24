//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A kit's hidden parts (MeshKitHidden) kept in the user's settings.
//

namespace NoZ.Editor.Graphics3D;

internal static class MeshKitHiddenSettings
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        UserSettings.Register(MeshKitHidden.LoadSettings, MeshKitHidden.SaveSettings);
        MeshKitHidden.Changed = SaveNow;
        MeshKitHidden.PropsChanged = MeshDocument.InvalidatePreviewOf;
    }

    // A change is written at once (a crash keeps it), as the live capture's settings are.
    private static void SaveNow()
    {
        if (string.IsNullOrEmpty(Project.Path)) return;
        try { UserSettings.Save(); }
        catch (Exception e) { Log.Warning("kit parts: hidden parts not saved: " + e.Message); }
    }
}
