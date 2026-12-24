//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The `bake_*` keys of a .level's environment block (docs/LevelFormat.md "Environment"):
//  how its baked light is put together (BakeLook). All are optional, all plain numbers, and none
//  needs a new bake: they apply when the level is imported.
//

namespace NoZ.Editor.Graphics3D;

public static class LevelBakeKeys
{
    public static readonly string[] Names = ["bake_sky", "bake_bounce", "bake_bounce_saturation", "bake_lamps", "bake_min"];

    public static bool Set(ref BakeLook look, string key, float value)
    {
        switch (key)
        {
            case "bake_sky": look.SkyStrength = Math.Clamp(value, 0f, 4f); return true;
            case "bake_bounce": look.BounceStrength = Math.Clamp(value, 0f, 8f); return true;
            case "bake_bounce_saturation": look.BounceSaturation = Math.Clamp(value, 0f, 2f); return true;
            case "bake_lamps": look.LampStrength = Math.Clamp(value, 0f, 8f); return true;
            case "bake_min": look.MinLight = Math.Clamp(value, 0f, 1f); return true;
        }
        return false;
    }

    public static void Read(ref BakeLook look, LevelFile level)
    {
        foreach (var node in level.Environment ?? [])
            if (node.ArgCount == 1 && node.Arg(0).TryGetFloat(out var value))
                Set(ref look, node.Name, value);
    }
}
