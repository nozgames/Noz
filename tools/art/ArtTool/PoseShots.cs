//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Of `shots`: the test poses by name. `elbows`, `arms`, `knees`, `trunk` as an entry are the pictures one takes of each after a change there, on whatever bones
//  this rig has; `poses:arms_up back34` is one of them by its own name, however many come before it. An art.cfg [shots elbows] goes first.
//

using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class PoseShots
{
    // The pose, the rest of the shot; {bone} is the rig's own.
    private static readonly Dictionary<string, (string Pose, string Shot)[]> Sets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["elbows"] = [("elbows bent 90", "left close={leftforearm}"), ("elbows bent 140", "left close={leftforearm}"), ("elbows bent 140", "back34 close={leftforearm}")],
        ["arms"] = [("arms up", "front"), ("arms up", "back34"), ("arms aside", "back34"), ("arms aside, forearms up", "front34")],
        ["knees"] = [("knees bent 90", "left close={leftleg}"), ("a deep crouch", "left"), ("a deep crouch", "back34")],
        ["trunk"] = [("trunk ahead", "left"), ("trunk turned", "front34"), ("trunk aside", "front")],
    };

    [GeneratedRegex(@"^poses:([A-Za-z]\w*)(?=\s|$)")]
    private static partial Regex ByName();

    public static Args Spelt(Studio studio, IEnumerable<Model> models, Args args)
    {
        if (!args.Has(Ask.Param.Name)) return args;
        var shots = args.Lines(Ask.Param.Name);
        if (!shots.Any(s => Sets.ContainsKey(s.Trim()) || ByName().IsMatch(s.Trim()))) return args;
        if (models.FirstOrDefault(m => m.Rigged) is not { } model) throw new ArtException("shots: a test pose, and no mesh here has bones");
        var names = TestPoses.Names(studio.Game, model);
        return args.With(Ask.Param.Name, shots.SelectMany(s => Of(s.Trim())));

        IEnumerable<string> Of(string shot)
        {
            if (Sets.TryGetValue(shot, out var its))
            {
                string[] all = [.. its.Where(i => names.Contains(i.Pose)).Select(i => $"{TestPoses.Called}:{Array.IndexOf(names, i.Pose) * TestPoses.Step} {Boned(i.Shot)}")];
                return all.Length > 0 ? all : throw new ArtException($"shots: `{shot}` are a person's poses, and this rig has {(names.Length == 0 ? "none" : string.Join(", ", names.Select(Word)))}");
            }
            if (ByName().Match(shot) is not { Success: true } one) return [shot];
            var name = one.Groups[1].Value;
            var at = Array.FindIndex(names, n => Word(n).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (at < 0 && names.Count(n => Word(n).StartsWith(name, StringComparison.OrdinalIgnoreCase)) == 1) at = Array.FindIndex(names, n => Word(n).StartsWith(name, StringComparison.OrdinalIgnoreCase));
            return at >= 0 ? [$"{TestPoses.Called}:{at * TestPoses.Step}{shot[one.Length..]}"] : throw new ArtException($"shots: no test pose is called `{name}`: {string.Join(", ", names.Select(Word))}; or {string.Join(", ", Sets.Keys)} alone, several of them");
        }

        string Boned(string shot) => Regex.Replace(shot, @"\{(\w+)\}", m => model.Skeleton.JointNames.FirstOrDefault(j => ClipNames.Canonical(j) == m.Groups[1].Value) is { } bone ? MeshWhole.LastOf(bone) : "all");
    }

    // As one word: `arms aside, forearms up` is arms_aside_forearms_up.
    private static string Word(string name) => Regex.Replace(name, @"\W+", "_");
}
