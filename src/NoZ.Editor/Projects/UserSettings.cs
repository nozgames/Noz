//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public static class UserSettings
{
    public const string Path = ".noz/project.cfg";

    // An extension's own settings (kept in the same file, under its own groups): registered at
    // start, before the project loads; read by Load, written by Save.
    private static readonly List<(Action<PropertySet> Load, Action<PropertySet> Save)> _extensions = [];

    public static void Register(Action<PropertySet> load, Action<PropertySet> save) => _extensions.Add((load, save));

    public static PropertySet? LoadPropertySet() =>
        PropertySet.LoadFile(System.IO.Path.Combine(Project.Path, Path));

    public static void Load()
    {
        var props = LoadPropertySet();
        if (props == null)
            return;

        CollectionManager.LoadUserSettings(props);
        Workspace.LoadUserSettings(props);
        VectorSpriteEditor.LoadUserSettings(props);
        EditorApplication.LoadUserSettings(props);
        foreach (var extension in _extensions) extension.Load(props);
    }

    public static void Save()
    {
        var props = new PropertySet();
        Workspace.SaveUserSettings(props);
        CollectionManager.SaveUserSettings(props);
        VectorSpriteEditor.SaveUserSettings(props);
        EditorApplication.SaveUserSettings(props);
        foreach (var extension in _extensions) extension.Save(props);
        props.Save(System.IO.Path.Combine(Project.Path, Path));
    }
}
