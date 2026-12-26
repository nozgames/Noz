//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  poses: what the tool knows of a mesh's skeleton (Skeleton) and the test poses it is bent into (TestPoses); of a rig of the game's
//  own the first draft of these, which somebody then looks at and corrects as any clip.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Poses
{
    public static readonly Call Call = new("poses",
        "What the tool knows of a skeleton: the test poses `rig`, `check` and `ready` bend it into besides its clips, its feet, hips and head, how far its joints go, and what nobody has said yet. A person's comes with the tool. For a rig of the game's own `draft=<file.anim>` writes the first test poses, each joint and each limb both ways as far as its limits or its clips go: look at them, correct them with `clip`, and name them once in art.cfg for all with that skeleton.",
        [
            new("mesh", ParamKind.Text, "the rigged mesh, by name or file", Main: true, Needed: true),
            new("draft", ParamKind.Text, "the .anim to write the first draft to, from the game's folder: not there yet"),
            JointPlaces.Param, Studio.Parent,
        ], Run);

    private static Answer Run(Studio studio, Args args)
    {
        var model = studio.Model(args.Text("mesh")!, args.From, args);
        if (!model.Rigged) throw new ArtException($"`{model.Name}` has no bones");
        var its = Skeleton.Of(studio.Game, model);
        return args.Text("draft") is { Length: > 0 } draft ? Drafted(studio, model, its, draft) : new Answer { Text = Known(studio.Game, model, its, args.List("joints")) };
    }

    private static string Known(Game game, Model model, Skeleton its, string[] asked)
    {
        var (mesh, text) = (model.Skeleton, new StringBuilder());
        string Name(int joint) => joint >= 0 ? mesh.JointNames[joint] : "none";
        text.Append($"{model.Name}: {its.Said}; hips {Name(its.Hips)}, head {Name(its.Head)}, feet {(its.Feet.Length > 0 ? string.Join(", ", its.Feet.Select(f => Name(f.Joint))) : "none")}\n");
        text.Append(JointPlaces.Said(model, asked)).Append('\n');
        if (StiffParts.Of(game, model) is { } parts) return text.Append(parts.Says).ToString();
        var take = TestPoses.Of(game, model);
        if (take == null) text.Append($"test poses: NONE, so it is judged only as its clips bend it. A first draft: poses {model.Name} draft=<file.anim>\n");
        else
        {
            var last = (int)(take.Last / TestPoses.Step);
            text.Append($"test poses, every {TestPoses.Step} frames of the clip `{TestPoses.Called}`: {string.Join(", ", Enumerable.Range(0, last + 1).Select(i => $"{i * TestPoses.Step} {TestPoses.Name(game, model, i * TestPoses.Step)}"))}\n");
            text.Append($"to see them: look {model.Name} clip={TestPoses.Called}\n");
            if (TestPoses.ByLimits(game, model)) text.Append($"these are only its joints' limits, for it has no clips and NO TEST POSES of its own. A first draft: poses {model.Name} draft=<file.anim>\n");
        }
        if (take != null && Unbent(model, take) is { Length: > 0 } still) text.Append($"bent by none of them, so not looked at: {Look.Few(still, 12)}\n");
        if (its.Person) return text.Append("how far its joints go: a person's limits (`check` on its clips, art.cfg [motion] limits)").ToString();
        var joints = Enumerable.Range(0, mesh.JointCount).Where(j => !mesh.JointNames[j].Contains('/') && mesh.Parents[j] >= 0).ToArray();
        foreach (var from in joints.Where(j => its.LimitOf(j) != null).GroupBy(its.FromOf))
            text.Append($"how far its joints go, from {from.Key}: {string.Join(", ", from.Select(j => its.LimitOf(j) is { } l ? Name(j) + (l.Axis != Vector3.Zero ? FormattableString.Invariant($" {l.Min:0}..{l.Max:0}") : FormattableString.Invariant($" {l.Swing:0}")) : ""))}\n");
        string[] none = [.. joints.Where(j => its.LimitOf(j) == null).Select(Name)];
        if (none.Length > 0) text.Append($"NOT KNOWN how far they go, so nobody judges that: {Look.Few(none, 12)}. {(its.Named.Length > 0 ? $"art.cfg [{its.Named}]" : $"art.cfg [{Skeleton.Section}{model.Name}]")} limits = {none[0]} -10..60, ...\n");
        return text.ToString().TrimEnd();
    }

    // The joints with skin that no pose turns.
    private static string[] Unbent(Model model, Take take)
    {
        var mesh = model.Skeleton;
        var (most, skinned) = (new float[mesh.JointCount], TestPoses.Skinned(mesh));
        var (pose, offsets) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount]);
        for (var f = 0f; f <= take.Last; f += TestPoses.Step)
        {
            take.Sample(f / take.Fps, pose, offsets);
            for (var j = 0; j < most.Length; j++) most[j] = MathF.Max(most[j], 1f - MathF.Abs(Quaternion.Dot(mesh.RestPose[j].Rotation, pose[j].Rotation)));
        }
        return [.. Enumerable.Range(0, most.Length).Where(j => skinned[j] && mesh.Parents[j] >= 0 && !mesh.JointNames[j].Contains('/') && most[j] < 1e-4f).Select(j => mesh.JointNames[j])];
    }

    private static Answer Drafted(Studio studio, Model model, Skeleton its, string draft)
    {
        if (its.Person) throw new ArtException($"`{model.Name}` has a person's bones: its test poses come with the tool (`look {model.Name} clip={TestPoses.Called}`)");
        if (its.Poses.Length > 0) throw new ArtException($"art.cfg [{its.Named}] names {its.Poses} already: correct that one with `clip`");
        if (!draft.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase)) draft += AnimFile.Extension;
        var path = Path.GetFullPath(Path.Combine(studio.Game.Root, draft));
        if (File.Exists(path)) throw new ArtException($"{studio.Game.Short(path)} is there already");
        var (text, said) = TestPoses.Draft(studio.Game, model);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        var file = studio.Game.Short(path).Replace('\\', '/');
        return new Answer { Text = $"{file}: {said}. No measure knows whether a joint really bends so: look {model.Name} clip={file}; a pose that is wrong is corrected with `clip`.\nThen in art.cfg, once for all that have this skeleton (names with *, or the parent they stand on):\n   [{Skeleton.Section}{model.Name}]\n   poses = {file}\nWhat else it takes: poses {model.Name}" };
    }
}
