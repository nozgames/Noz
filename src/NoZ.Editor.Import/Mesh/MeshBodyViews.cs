//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's Body switch of a variant (MeshBodyPreview draws it), as its .meta keeps it.
//

namespace NoZ.Editor.Graphics3D;

public enum MeshBodyView { Off, Full, Worn }

public static class MeshBodyViews
{
    // The .meta key ([editor] show_parent = off|full|worn).
    public const string MetaGroup = "editor";
    public const string MetaKey = "show_parent";

    public static string Name(MeshBodyView view) => view switch
    {
        MeshBodyView.Full => "full",
        MeshBodyView.Worn => "worn",
        _ => "off",
    };

    public static MeshBodyView? Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "off" or "none" or "false" or "0" => MeshBodyView.Off,
        "full" or "on" or "true" or "1" => MeshBodyView.Full,
        "worn" => MeshBodyView.Worn,
        _ => null,
    };

    // The outliner's worn / full link: the other of the two (off stays off: the eye shows it).
    public static MeshBodyView Other(MeshBodyView view) => view switch
    {
        MeshBodyView.Full => MeshBodyView.Worn,
        MeshBodyView.Worn => MeshBodyView.Full,
        _ => MeshBodyView.Off,
    };

    public static MeshBodyView FromMeta(PropertySet? meta) =>
        Parse(meta?.GetString(MetaGroup, MetaKey, "")) ?? MeshBodyView.Off;

    public static void WriteTo(PropertySet meta, MeshBodyView view)
    {
        if (view == MeshBodyView.Off) meta.RemoveKey(MetaGroup, MetaKey);
        else meta.SetString(MetaGroup, MetaKey, Name(view));
    }
}
