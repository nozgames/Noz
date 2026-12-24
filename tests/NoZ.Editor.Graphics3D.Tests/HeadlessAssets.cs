//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Reflection;
using System.Runtime.CompilerServices;
using NoZ;

namespace NoZ.Editor.Graphics3D.Tests;

// The engine's asset types, which Application.Init registers (a palette's export writes a texture, a
// sprite's draw reads one), and the 3D module's (a mesh, an effect) are known before the first test, so no test depends on another having
// made them known.
internal static class HeadlessAssets
{
    [ModuleInitializer]
    internal static void Init()
    {
        if (Asset.GetDef(AssetType.Texture) == null)
            typeof(Application).GetMethod("RegisterAssetTypes", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
        Graphics3DModule.RegisterAssetTypes();
    }
}
