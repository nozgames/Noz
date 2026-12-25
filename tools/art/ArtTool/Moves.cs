//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Every pose a mesh is seen in, for whoever asks what of its surface is needed (MeshMotion): each frame of each clip it plays, as
//  the game plays it (Plays, Turns), and its test poses. Of its bones and clips alone, so an edit of its surface doesn't
//  make them anew.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed record Moves(IReadOnlyList<MeshMotionClip> Clips, string[] Missed)
{
    private const int Most = 3;                         // skeletons kept: some ten megabytes each
    private static readonly List<(string Key, Moves Moves)> Known = [];

    public static Moves Of(Game game, Model model)
    {
        if (!model.Rigged) return new([], []);
        var key = KeyOf(game, model);
        lock (Known)
        {
            if (Known.Find(k => k.Key == key) is { Key: not null } known) return known.Moves;
            var made = Make(game, model);
            if (Known.Count >= Most) Known.RemoveAt(0);
            Known.Add((key, made));
            return made;
        }
    }

    private static string KeyOf(Game game, Model model)
    {
        var text = new StringBuilder($"{model.File}|{model.Judged}|{model.Turns?.Said}|{Skeleton.Of(game, model).Poses}");
        foreach (var bone in model.Source.Bones) text.Append(FormattableString.Invariant($"|{bone.Name} {bone.Parent} {bone.Head} {bone.Rotation}"));
        foreach (var file in model.Files.Where(f => f.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase))) text.Append($"|{file} {MeshConvert.FileMark.Of(file)}");
        return text.Append(string.Join(',', model.Played)).ToString();
    }

    private static Moves Make(Game game, Model model)
    {
        string[] played = [.. model.Played];
        var (clips, missed) = (new MeshMotionClip?[played.Length + 1], new string[played.Length + 1]);
        Parallel.For(0, clips.Length, Skin.Quarter, i =>
        {
            try { clips[i] = i < played.Length ? Every(model.Take(played[i]), played[i], 1) : TestPoses.Of(game, model) is { } poses ? Every(poses, TestPoses.Called, TestPoses.Step) : null; }
            catch (ArtException e) { missed[i] = e.Message; }
        });
        return new([.. clips.OfType<MeshMotionClip>()], [.. missed.Where(m => m != null)]);
    }

    private static MeshMotionClip Every(Take take, string name, int step)
    {
        var (mesh, count) = (take.Mesh, (take.Clip.FrameCount + step - 1) / step);
        var (pose, offsets, world) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        var (frames, skins) = (new float[count], new Matrix4x4[count][]);
        for (var i = 0; i < count; i++)
        {
            var time = i * step / take.Clip.SampleRate;
            frames[i] = MathF.Round(time * take.Fps, 1);
            take.Sample(time, pose, offsets);
            mesh.ComputeSkin(pose, world, skins[i] = new Matrix4x4[mesh.JointCount]);
        }
        return new(name, mesh.JointNames, frames, skins);
    }
}
