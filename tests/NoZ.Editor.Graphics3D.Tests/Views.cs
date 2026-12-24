//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;

namespace NoZ.Editor.Graphics3D.Tests;

// What Graphics3DEditor.RegisterDocumentTypes sets up in the editor, without a window.
internal static class Views
{
    [ModuleInitializer]
    internal static void Register()
    {
        Graphics3DEditor.RegisterViews();
        MeshMerge.Register();
    }
}
