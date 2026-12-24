//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;

// The editor's thumbnails are driven frame by frame in their tests (MeshThumbnail.Update).
[assembly: InternalsVisibleTo("NoZ.Editor.Graphics3D.Tests")]

namespace NoZ.Editor.Graphics3D;

/// <summary>
/// Host-owned material choices. Names refer to exported assets in Project.OutputPath.
/// The shader must accept MeshVertex3D and enable depth testing. An omitted texture
/// binds white so a vertex-color shader needs no game-specific palette.
/// </summary>
public sealed record MeshPreviewSettings(string ShaderName)
{
    /// <summary>Optional host actions appended to mesh inspectors, including derived mesh documents.</summary>
    public Action<MeshDocument>? InspectorActions { get; init; }
    public string? TextureName { get; init; }
    public TextureFilter TextureFilter { get; init; } = TextureFilter.Linear;
    /// <summary>Host textures for preview slots 1 onward (slot 0 is TextureName).</summary>
    public IReadOnlyList<string> AdditionalTextures { get; init; } = [];
}

public static class Graphics3DEditor
{
    /// <summary>Call from the host's RegisterDocumentTypes callback, including headless imports.</summary>
    public static void RegisterDocumentTypes(MeshPreviewSettings previewSettings)
    {
        MeshPreviewRenderer.Configure(previewSettings);
        MeshThumbnail.RegisterScriptVerb();
        MeshPicture.RegisterScriptVerb();
        LiveCapture.RegisterSettings();
        MeshKitHidden.RegisterSettings();
        MeshDocument.InspectorActions = previewSettings.InspectorActions;
        Graphics3DModule.RegisterAssetTypes();
        SkinnedMeshDocument.RegisterDef();    // first: a .mesh with bones is skinned
        LevelDocument.RegisterDef();
        MeshDocument.RegisterDef();
        TextureDocument.RegisterDef();
        PaletteTextureDocument.RegisterDef();
        MeshPaletteDocument.RegisterDef();
        Vfx3DDocument.RegisterDef();
    }

    /// <summary>Call outside the workspace render pass, e.g. EditorApplicationConfig.Update.</summary>
    public static void Update()
    {
        if (!ReferenceEquals(_look, EditorApplication.Config))
        {
            _look = EditorApplication.Config;
            Environment3D.ModelNeutral = _look?.ModelNeutral ?? Environment3D.DefaultModelNeutral;
            Environment3D.SkyGrain = _look?.SkyGrain ?? false;
        }
        MeshPreviewRenderer.Update();
    }

    private static EditorConfig? _look;     // the project whose [look] is set

    /// <summary>Release preview resources before shutting down graphics.</summary>
    public static void Shutdown() => MeshPreviewRenderer.Shutdown();
}
