//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Valve's SDK is the game's, not the engine's: external/steamworks in a folder above. The checks
//  against it are skipped, and said so, where it is not.
//

using System.Runtime.CompilerServices;
using Xunit;

namespace NoZ.Network.Tests;

internal static class SteamSdk
{
    public static readonly string? Folder = Find();

    private static string? Find([CallerFilePath] string here = "")
    {
        for (var dir = Directory.GetParent(here); dir != null; dir = dir.Parent)
        {
            var sdk = Path.Combine(dir.FullName, "external", "steamworks");
            if (Directory.Exists(sdk)) return sdk;
        }
        return null;
    }
}

internal sealed class SteamSdkFactAttribute : FactAttribute
{
    public SteamSdkFactAttribute()
    {
        if (SteamSdk.Folder == null) Skip = "Needs Valve's SDK (external/steamworks), which is a game's.";
    }
}
