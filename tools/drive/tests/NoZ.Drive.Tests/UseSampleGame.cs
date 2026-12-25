//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;

namespace NoZ.Drive.Tests;

static class UseSampleGame
{
    [ModuleInitializer]
    internal static void Set() => Driver.Game = SampleDrive.SampleGame.Game;
}
