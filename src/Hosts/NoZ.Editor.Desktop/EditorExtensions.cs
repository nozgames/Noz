//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The optional engine extensions this editor host carries (NoZ.Editor.Graphics3D: Mesh, Texture,
//  Palette and Vfx3D documents), registered the same way for the GUI and headless imports.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Editor;

internal static class EditorExtensions
{
    // Mesh thumbnails and previews draw with the graphics3d lit textured shader when the
    // project exports it (src/noz/assets/graphics3d in the project's sources).
    public const string MeshPreviewShader = "lit3d_textured";

    public static void RegisterDocumentTypes() =>
        Graphics3DEditor.RegisterDocumentTypes(new MeshPreviewSettings(MeshPreviewShader));

    public static void Update() => Graphics3DEditor.Update();

    public static void Shutdown() => Graphics3DEditor.Shutdown();
}
