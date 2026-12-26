//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A limb inside another, a hand in the clothes, what he holds through his leg: MeshConvert's scan
//  (ThroughScan) over clips as they play on a mesh, listed by it or not. Only what one sees of it is a fault;
//  skin that folds at a joint is none. And the other hand through what a hand holds (HandThrough): the forearm is
//  a fault, the hand advice, since one that comes to grip a staff may do so for a moment and look well.
//

using MeshConvert;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class ClipThrough
{
    // An arm in the body: the scan's own limit is for cloth and props, a whole hand gone in the belly stays under it. Seen
    // so far 26 at most in clips a user accepted, 42 and more where the hand was gone.
    private const float ArmFail = 34f;

    // A hand in a leg or in the head: small and soon gone it stays under every limit of what one sees of it, 21 with 7 cm of it in the thigh for half a
    // second. So it is told by how deep it is, to be looked at: runs and rolls that a user accepted have it too, for a frame or two.
    private const float Sunk = 0.03f;                   // of the height, 5.4 cm on a person
    private const float Shows = 15f;                    // cm2 seen of it: less is a finger that brushes past
    internal static bool Deep(ThroughPatch patch, float height) =>
        patch is { Kind: "body_through", Crease: false } && patch.Part.StartsWith("hand", StringComparison.Ordinal) && (patch.Other.StartsWith("thigh", StringComparison.Ordinal) || patch.Other.StartsWith("calf", StringComparison.Ordinal) || patch.Other == "head")
        && patch.Depth >= Sunk * height && patch.SeenCm2 >= Shows;

    // How far past its limit; 1 and more is a fault.
    private static float Much(ThroughPatch patch) =>
        patch.Score / (patch is { Kind: "body_through", Crease: false } && (patch.Part.StartsWith("hand", StringComparison.Ordinal) || patch.Part.Contains("arm", StringComparison.Ordinal)) ? ArmFail : ThroughLimits.SeenFail);

    // Of each clip what goes through what, the worst first.
    public static Dictionary<Motion, List<ClipFault>> Of(Model model, IReadOnlyList<Motion> motions, IReadOnlyList<MeshBacks.Sight>? sights = null)
    {
        // Some of them with something in the hand (Held.cs): each kind by itself.
        if (motions.GroupBy(m => m.Model).ToArray() is { Length: > 1 } several) return several.SelectMany(g => Of(g.Key, [.. g], sights)).ToDictionary(p => p.Key, p => p.Value);
        if (motions.Count > 0) model = motions[0].Model;
        Project.Forget();
        try
        {
            var scene = ThroughScan.Scene.Load(model.Settled);
            var clips = motions.Select((m, i) => new ScoreClip { Name = $"{i}", Play = ClipPlayback.Load(scene.Rig, FileOf(m.Take.Reference)) }).ToList();
            var found = motions.ToDictionary(m => m, _ => new List<ClipFault>());
            foreach (var patch in ThroughScan.Run(scene, clips, 1f, apart: true).Patches)
            {
                var colon = patch.Where.LastIndexOf(':');
                var clip = int.Parse(patch.Where[..colon]);
                var time = (float)(int.Parse(patch.Where[(colon + 1)..]) / clips[clip].Fps);
                if (Much(patch) >= 1f) found[motions[clip]].Add(new ClipFault("through", Words(patch), time, time, $"{patch.Part} {patch.Other}", Much(patch)));
                else if (Deep(patch, motions[clip].Height)) found[motions[clip]].Add(new ClipFault("deep", Words(patch), time, time, $"{patch.Part} {patch.Other}", patch.Depth / (Sunk * motions[clip].Height), Advice: true));
            }
            // In a take of the game: what a clip alone shows of it is the mesh's, and `check` tells it once for all of them.
            foreach (var motion in motions.Where(m => m.Taken))
                found[motion].AddRange(Under.Of(model, [(motion.Take.Reference.Name, motion.Take)], sights ?? []).Select(f => new ClipFault("through",
                    FormattableString.Invariant($"{Check.Describe(model, f).Replace($", in {f.Clip} frame {f.Frame:0}", "")}"), f.Frame / motion.Take.Fps, f.Frame / motion.Take.Fps, $"under {f.Faces[0]}", 1f + f.Area / 1e-3f)));
            foreach (var motion in motions.Where(m => m.Taken && SwingThrough.Swings(m.Model)))
                found[motion].AddRange(SwingThrough.Of(motion.Model, [(motion.Take.Reference.Name, motion.Take)]).Select(h => new ClipFault("through",
                    SwingThrough.Says(motion.Model, h).Replace($" in {h.Clip},", ","), h.From / motion.Take.Fps, h.To / motion.Take.Fps, $"swing {h.Row} {h.Limb}", h.Past, h.Worst / motion.Take.Fps)));
            for (var i = 0; i < clips.Count; i++) found[motions[i]].AddRange(Hands(scene, clips[i], motions[i].Take.Reference.Name));
            return found;
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or KdlException or IOException) { throw new ArtException(e.Message); }
    }

    private static IEnumerable<ClipFault> Hands(ThroughScan.Scene scene, ScoreClip clip, string name)
    {
        foreach (var its in HandThrough.Of(scene, clip.Play, name).GroupBy(x => (x.Side, x.Arm, x.Prop)))
        {
            // In and out again within three frames is once.
            var (from, to) = (-1f, -1f);
            foreach (var x in its.Append(new HandThrough("", false, "", float.MaxValue, 0f)))
            {
                if (from >= 0f && x.From > to + 3f)
                {
                    yield return new ClipFault("through", $"the {its.Key.Side} {(its.Key.Arm ? "forearm" : "hand")} goes through the {its.Key.Prop} the other hand holds", (float)(from / clip.Fps), (float)(to / clip.Fps),
                        $"{its.Key.Side} {its.Key.Prop}", Advice: !its.Key.Arm);
                    from = -1f;
                }
                if (from < 0f) from = x.From;
                to = x.To;
            }
        }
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
