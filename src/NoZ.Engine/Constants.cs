//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("noz")]
[assembly: InternalsVisibleTo("NoZ.Editor")]
[assembly: InternalsVisibleTo("NoZ.Editor.Import")]
[assembly: InternalsVisibleTo("NoZ.Engine.Tests")]
[assembly: InternalsVisibleTo("NoZ.Editor.Graphics3D.Tests")]

namespace NoZ;

internal static class Constants
{
    public const uint AssetSignature = 0x4E4F5A41; // "NOZA"
}
