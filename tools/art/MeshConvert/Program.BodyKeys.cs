//
//  `clip`: what of a clip is here and not in the art tool: `clip guide` (Program.BodyGuide.cs), and the
//  body it drives (Body/, README "Body keys").
//

using MeshConvert.AutoRig;
using MeshConvert.Body;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    public static int ClipCommand(string[] args) => args.Length == 0 ? throw new ArgumentException(BodyGuideUsage) : args[0] switch
    {
        "guide" => ClipGuideCommand(args[1..]),
        // All else this command was is the art tool's.
        _ => throw new ArgumentException($"clip {args[0]}: only guide is here. A clip as text and back: `art.exe clip <mesh>:<clip> words=<file>` and `from=rest do=\"pose <file>\"`. All else is `art.exe clip <mesh>:<clip>` (tools/art/ArtTool/GUIDE.md, Clips): from=<file or mesh:clip>, <mesh>:* from=<mesh> for a set, do=\"smooth\", \"untwist arm_l\", \"plant\", \"loop on\"; `art.exe check <mesh>:<clip>` and `art.exe look <mesh> clip=<clip>`"),
    };

    public const float BuildSlideFailCm = 2f, BuildShortFailCm = 2f;

    public static (BodyRig Rig, Rigged Rigged) BodyOf(string mesh)
    {
        if (!File.Exists(mesh)) throw new ArgumentException($"no {mesh}");
        var rigged = Rigged.Load(mesh);
        return (BodyRig.Of(rigged.Bones, Path.GetFileName(mesh)), rigged);
    }
}
