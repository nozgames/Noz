//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text;

namespace NoZ.Editor;

// The Metal Shading Language beside a shader: every X.hlsl has a hand-written X.metal next to
// it (shared declarations in noz.metali and lighting3d.metali, mirroring the .hlsli files).
// The editor compiles nothing for Metal: the export stores the source, its `#include "..."`
// lines inlined like Dxc.Preprocess, and the Metal driver compiles it when the shader loads.
// Bindings still come from the .hlsl's NOZ_* declarations, so the .metal uses the same
// numbers (see noz.metali).
public static class Msl
{
    public const string Extension = ".metal";
    public const string IncludeExtension = ".metali";

    public static string SourcePath(string hlslPath) => System.IO.Path.ChangeExtension(hlslPath, Extension);

    // The UTF-8 source to store, or nothing (with a warning) where the shader has no .metal yet.
    // Line ends are stored as LF whatever the checkout has, so the asset's bytes depend only on
    // the source's text.
    public static byte[] Pack(string hlslPath)
    {
        var path = SourcePath(hlslPath);
        if (!File.Exists(path))
        {
            Log.Warning($"Shader {System.IO.Path.GetFileName(hlslPath)} has no {System.IO.Path.GetFileName(path)}: it will not load on Metal.");
            return [];
        }
        return Encoding.UTF8.GetBytes(Dxc.Preprocess(path).Replace("\r\n", "\n"));
    }
}
