//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor.Graphics3D;

public static class Graphics3DImport
{
    // The 3D assets and their sources (.mesh, .level, .palette, .vfx3d, textures), for a Project to
    // load and import. An editor calls Graphics3DEditor.RegisterDocumentTypes, which does this too.
    public static void RegisterDocumentTypes()
    {
        Graphics3DModule.RegisterAssetTypes();
        SkinnedMeshDocument.RegisterDef();    // first: a .mesh with bones is skinned
        LevelDocument.RegisterDef();
        MeshDocument.RegisterDef();
        TextureDocument.RegisterDef();
        PaletteTextureDocument.RegisterDef();
        MeshPaletteDocument.RegisterDef();
        Vfx3DDocument.RegisterDef();
    }
}
