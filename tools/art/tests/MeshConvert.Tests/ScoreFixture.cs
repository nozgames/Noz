using System.Globalization;
using System.Text;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Tests;

// The generated biped, rigged once, for the score tools' tests (Score/): clips with a known pose
// are written beside it and listed in its `clips`, one copy of the figure a test.
public sealed class ScoreFixture
{
    public readonly string Figure;

    public ScoreFixture()
    {
        var input = TestPaths.Scratch("score_static.mesh");
        File.WriteAllText(input, BipedGen.Make().MeshText());
        Figure = Path.Combine(Path.GetDirectoryName(input)!, "score.mesh");
        AutoRigger.Run(new RigOptions { In = input, Out = Figure });
    }

    // A copy of the figure with these clips: name -> (bone short name -> rotation keys (frame,
    // XYZ degrees in the bone's own frame)), end frame; moves: offset keys (frame, metres in the
    // bone's own rest frame).
    public string With(string name, Dictionary<string, Dictionary<string, (int Frame, float X, float Y, float Z)[]>> clips, int end = 10, float fps = 24,
        Dictionary<string, Dictionary<string, (int Frame, float K)[]>>? scales = null,
        Dictionary<string, Dictionary<string, (int Frame, float X, float Y, float Z)[]>>? moves = null)
    {
        var copy = TestPaths.Scratch(name + ".mesh");
        File.Copy(Figure, copy);
        var rig = Rigged.Load(copy);
        var text = File.ReadAllText(copy).Replace("\r\n", "\n");
        var folder = Path.Combine(Path.GetDirectoryName(copy)!, name);
        Directory.CreateDirectory(folder);
        foreach (var (clip, bones) in clips)
        {
            var anim = new StringBuilder($"version 1\nanim fps={fps.ToString(CultureInfo.InvariantCulture)} end={end}\n");
            var scaled = scales?.GetValueOrDefault(clip) ?? [];
            var moved = moves?.GetValueOrDefault(clip) ?? [];
            foreach (var bone in bones.Keys.Union(scaled.Keys).Union(moved.Keys))
            {
                anim.Append($"bone \"{rig.Bones[rig.Need(bone)].Name}\" {{\n");
                foreach (var (f, x, y, z) in bones.GetValueOrDefault(bone) ?? []) anim.Append(FormattableString.Invariant($"    r {f} {x} {y} {z}\n"));
                foreach (var (f, x, y, z) in moved.GetValueOrDefault(bone) ?? []) anim.Append(FormattableString.Invariant($"    t {f} {x} {y} {z}\n"));
                foreach (var (f, k) in scaled.GetValueOrDefault(bone) ?? []) anim.Append(FormattableString.Invariant($"    s {f} {k}\n"));
                anim.Append("}\n");
            }
            File.WriteAllText(Path.Combine(folder, clip + ".anim"), anim.ToString());
            text = RigMath.SetClip(text, clip, $"{name}/{clip}.anim");
        }
        File.WriteAllText(copy, text);
        return copy;
    }
}
