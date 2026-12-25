//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A limb inside another, a hand in the clothes, what he holds through his leg: MeshConvert's scan
//  (ThroughScan) over clips as they play on a mesh, listed by it or not. Only what one sees of it is a fault;
//  skin that folds at a joint is none.
//

using MeshConvert;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class ClipThrough
{
    // Of each clip what goes through what, the worst first.
    public static Dictionary<Motion, List<ClipFault>> Of(Model model, IReadOnlyList<Motion> motions)
    {
        Project.Forget();
        try
        {
            var scene = ThroughScan.Scene.Load(model.File);
            var clips = motions.Select((m, i) => new ScoreClip { Name = $"{i}", Play = ClipPlayback.Load(scene.Rig, FileOf(m.Take.Reference)) }).ToList();
            var found = motions.ToDictionary(m => m, _ => new List<ClipFault>());
            foreach (var patch in ThroughScan.Run(scene, clips, 1f).Patches.Where(p => p.Level == "fail"))
            {
                var colon = patch.Where.LastIndexOf(':');
                var clip = int.Parse(patch.Where[..colon]);
                var time = (float)(int.Parse(patch.Where[(colon + 1)..]) / clips[clip].Fps);
                found[motions[clip]].Add(new ClipFault("through", Words(patch), time, time, $"{patch.Part} {patch.Other}", patch.Score / ThroughLimits.SeenFail));
            }
            return found;
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or KdlException or IOException) { throw new ArtException(e.Message); }
    }

    private static ClipFile FileOf(MeshClipRef clip) => clip.Base is { } under ? new ClipFile(under.Path, clip.Path) : clip.Path;

    private static string Words(ThroughPatch patch)
    {
        var deep = FormattableString.Invariant($"{patch.Depth * 100f:0.#} cm");
        var (it, other) = (Of(patch.Part), Of(patch.Other));
        var what = patch.Kind switch
        {
            "prop_floor" => $"{it} goes {deep} into the ground",
            "grip" => $"{it} is {deep} from the hand that holds it",
            "prop_out" => $"{it} stands off the body it grows from, {deep}",
            "standing_off" => $"{it} hangs {deep} off the body",
            "hole" => $"{it} lifts off, and there is nothing under it",
            _ => $"{it} goes {deep} into {other}",
        };
        return what + FormattableString.Invariant($", {patch.SeenCm2:0} cm2 of it seen");
    }

    private static string Of(string part)
    {
        var side = part.EndsWith("_l", StringComparison.Ordinal) ? "left " : part.EndsWith("_r", StringComparison.Ordinal) ? "right " : "";
        var name = side.Length > 0 ? part[..^2] : part;
        return $"the {side}{name switch { "upperarm" => "upper arm", "torso" => "body", _ => name }}";
    }
}
