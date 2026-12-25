//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the measures need to know of a skeleton and can't read off it, in one place. A person's is known by its bones' names,
//  whatever its proportions: its limits (PoseLimits) and its test poses (TestPoses) are the tool's. Of any other the game
//  says it once, for all that have that skeleton, in art.cfg:
//
//      [skeleton horse*]                           meshes by name, or the parent they stand on; the last section that fits
//      poses = assets/character/horse_poses.anim   its test poses: a clip like any other, each key a pose, played by nobody
//      feet = forepaw.L, forepaw.R, hindpaw.L      left out: guessed, the ends of limbs whose skin is lowest at rest
//      hips = root                                 what carries the whole of him; left out: guessed
//      head = head
//      limits = cannon.L -10..60, tail_0 25        a hinge from..to about the axis it bends in, or how far a ball goes from rest
//      stiff = on                                  its bones carry stiff parts, a turret or plates: no skin bends, and nothing is asked of any
//
//  Limits the game leaves out are those of its ragdoll's joints. Where neither says one, nobody knows, and whoever measures says so.
//

using System.IO.Enumeration;
using System.Numerics;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Degrees from rest. Axis: a hinge's, in the bone's own frame at rest; zero for a ball, which goes by Swing, and Twist about its length.
public sealed record JointLimit(Vector3 Axis, float Min, float Max, float Swing, float Twist);

public sealed class Skeleton
{
    public const string Section = "skeleton ";
    private static readonly string[] Keys = ["poses", "feet", "hips", "head", "limits", "stiff"];

    public readonly bool Person;                        // the names the tool knows
    public readonly int Hips = -1, Chest = -1, Head = -1;       // joints of the model's skeleton, -1: none
    public readonly (int Joint, int Side)[] Feet;       // side 1 left, -1 right, 0 neither
    public readonly bool Stiff;                         // parts on bones, no skin that bends
    public readonly string Poses = "";                  // the file of its test poses, "": none is named
    public readonly string Said;                        // where it comes from, for whoever reads a row
    public readonly string Named = "";                  // the section it is in, "": none

    private readonly Dictionary<int, (JointLimit Limit, string From)> _limits = [];

    public JointLimit? LimitOf(int joint) => _limits.TryGetValue(joint, out var its) ? its.Limit : null;
    public string FromOf(int joint) => _limits.TryGetValue(joint, out var its) ? its.From : "";

    public static Skeleton Of(Game game, Model model) => new(game, model);

    private Skeleton(Game game, Model model)
    {
        var mesh = model.Skeleton;
        var names = mesh.JointNames;
        var canonical = names.Select(ClipNames.Canonical).ToArray();
        // A prop's own joints are not his.
        var own = names.Select(n => !n.Contains('/')).ToArray();
        int Find(string name) => Array.FindIndex(names, n => MeshWhole.Fits(n, name) || MeshWhole.Fits(MeshWhole.LastOf(n), name));
        int J(params string[] known) => known.Select(k => Array.IndexOf(canonical, k)).FirstOrDefault(j => j >= 0, -1);
        Person = J("hips") >= 0 && (J("leftupleg") >= 0 && J("leftleg") >= 0 && J("rightupleg") >= 0 && J("rightleg") >= 0 || J("leftarm") >= 0 && J("leftforearm") >= 0 && J("rightarm") >= 0 && J("rightforearm") >= 0);

        string Told(string key) => Named.Length > 0 ? game.Art.GetString(Named, key, "") : "";
        string[] whose = [model.Judged, .. model.Source.ParentPath is { } parent ? new[] { Path.GetFileNameWithoutExtension(parent) } : []];
        Named = game.Art.GetGroups().LastOrDefault(g => g.StartsWith(Section, StringComparison.OrdinalIgnoreCase) && g[Section.Length..].Split(',', StringSplitOptions.TrimEntries).Any(p => whose.Any(w => FileSystemName.MatchesSimpleExpression(p, w)))) ?? "";
        if (Named.Length > 0 && game.Art.GetKeys(Named).FirstOrDefault(k => !Keys.Contains(k)) is { } none) throw new ArtException($"art.cfg [{Named}]: `{none}` is none of {string.Join(", ", Keys)}");
        int Bone(string key, string name) => Find(name) is >= 0 and var j ? j : throw new ArtException($"art.cfg [{Named}] {key}: `{model.Name}` has no bone `{name}`");
        static string[] List(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var guessed = new List<string>();
        Poses = Told("poses");
        Stiff = Told("stiff") switch { "" or "off" => false, "on" => true, var other => throw new ArtException($"art.cfg [{Named}] stiff: `{other}` is neither on nor off") };
        Head = Told("head") is { Length: > 0 } head ? Bone("head", head) : J("head");
        Chest = J("spine2", "spine1", "chest", "spine");
        Hips = Told("hips") is { Length: > 0 } hips ? Bone("hips", hips) : J("hips", "pelvis");
        if (Hips < 0)
        {
            // The one most hangs on, of those that branch.
            var below = new int[names.Length];
            for (var j = names.Length - 1; j >= 0; j--) if (own[j] && mesh.Parents[j] >= 0) below[mesh.Parents[j]] += below[j] + 1;
            Hips = Enumerable.Range(0, names.Length).Where(j => own[j] && Children(mesh, own, j).Length > 1).OrderByDescending(j => below[j]).FirstOrDefault(-1);
            guessed.Add("hips");
        }
        if (Told("feet") is { Length: > 0 } feet) Feet = [.. List(feet).Select(f => Bone("feet", f)).Select(j => (j, BoneSides.Side(names[j])))];
        else
        {
            Feet = Guess(mesh, own);
            if (!Person && Feet.Length > 0) guessed.Add("feet");
        }

        foreach (var body in model.Source.Ragdoll?.Bodies ?? [])
            if (body.Joint != MeshJointType.None && Find(body.Bone) is >= 0 and var j)
                _limits[j] = (body.Joint == MeshJointType.Hinge ? new JointLimit(Vector3.Normalize(body.Axis ?? Vector3.UnitX), body.Min ?? -180f, body.Max ?? 180f, 0f, 0f)
                    : new JointLimit(Vector3.Zero, 0f, 0f, body.Swing ?? 180f, MathF.Max(MathF.Abs(body.Min ?? -180f), MathF.Abs(body.Max ?? 180f))), "its ragdoll");
        foreach (var one in List(Told("limits")))
        {
            if (Regex.Match(one, @"^(\S+)\s+(-?\d+(?:\.\d+)?)(?:\.\.(-?\d+(?:\.\d+)?))?$", RegexOptions.CultureInvariant) is not { Success: true } its || !Text.Number(its.Groups[2].Value, out var from))
                throw new ArtException($"art.cfg [{Named}] limits: `{one}`: a hinge as `cannon.L -10..60`, what turns every way as `tail_0 25`");
            var joint = Bone("limits", its.Groups[1].Value);
            var hinge = its.Groups[3].Success && Text.Number(its.Groups[3].Value, out var to) ? to : float.NaN;
            _limits[joint] = (float.IsNaN(hinge) ? new JointLimit(Vector3.Zero, 0f, 0f, from, from) : new JointLimit(HingeOf(mesh, joint), from, hinge, 0f, 0f), "art.cfg");
        }
        Said = (Person ? "a person's bones by their names" : Named.Length > 0 ? $"art.cfg [{Named}]" : "nobody says what it is (art.cfg [skeleton ...])") + (guessed.Count > 0 && !Person ? $"; guessed: {string.Join(", ", guessed)}" : "");
    }

    // Whether every corner hangs on one bone alone, as those of stiff parts do.
    public static bool Parted(SkinnedMesh mesh)
    {
        foreach (ref readonly var v in mesh.Vertices.AsSpan()) if (MathF.Max(MathF.Max(v.Weights.X, v.Weights.Y), MathF.Max(v.Weights.Z, v.Weights.W)) < 0.999f) return false;
        return mesh.Vertices.Length > 0;
    }

    public static int[] Children(SkinnedMesh mesh, bool[] own, int joint) => [.. Enumerable.Range(0, own.Length).Where(j => own[j] && mesh.Parents[j] == joint)];

    // The axis a joint bends about: across the plane its limb lies in at rest, else from side to side. In the bone's own frame.
    public static Vector3 HingeOf(SkinnedMesh mesh, int joint)
    {
        var (world, skin) = (new Matrix4x4[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        mesh.ComputeSkin(mesh.RestPose, world, skin);
        var own = mesh.JointNames.Select(n => !n.Contains('/')).ToArray();
        var axis = Vector3.UnitX;
        if (mesh.Parents[joint] is >= 0 and var up && Children(mesh, own, joint) is { Length: > 0 } down)
        {
            var (a, b) = (world[joint].Translation - world[up].Translation, world[down[0]].Translation - world[joint].Translation);
            var across = Vector3.Cross(a, b);
            // Hardly bent at rest: from side to side, as limbs are.
            if (across.Length() > 0.17f * a.Length() * b.Length()) axis = Vector3.Normalize(across);
            if (axis.X < 0f) axis = -axis;
        }
        Matrix4x4.Decompose(world[joint], out _, out var turn, out _);
        return Vector3.Normalize(Vector3.Transform(axis, Quaternion.Inverse(turn)));
    }

    // By their names; else the ends of limbs whose skin comes nearest to the ground at rest.
    private static (int, int)[] Guess(SkinnedMesh mesh, bool[] own)
    {
        var names = mesh.JointNames.Select(ClipNames.Canonical).ToArray();
        bool Is(int j) => own[j] && new[] { "foot", "paw", "hoof" }.Any(w => names[j].Contains(w, StringComparison.Ordinal) || mesh.JointNames[j].Contains(w, StringComparison.OrdinalIgnoreCase));
        var named = Enumerable.Range(0, names.Length).Where(j => Is(j) && !Above(j).Any(Is)).ToArray();
        if (named.Length > 0) return [.. named.Select(j => (j, BoneSides.Side(mesh.JointNames[j])))];
        var low = new float[names.Length];
        Array.Fill(low, float.MaxValue);
        var (bottom, top) = (float.MaxValue, float.MinValue);
        foreach (ref readonly var v in mesh.Vertices.AsSpan())
        {
            (bottom, top) = (MathF.Min(bottom, v.Position.Y), MathF.Max(top, v.Position.Y));
            for (var k = 0; k < 4; k++) if (v.Weights[k] > 0.5f) low[v.GetJoint(k)] = MathF.Min(low[v.GetJoint(k)], v.Position.Y);
        }
        return [.. Enumerable.Range(0, names.Length).Where(j => own[j] && Children(mesh, own, j).Length == 0 && Above(j).Count() > 1 && low[j] < bottom + 0.05f * (top - bottom)).Select(j => (j, BoneSides.Side(mesh.JointNames[j])))];

        IEnumerable<int> Above(int j) { for (var up = mesh.Parents[j]; up >= 0; up = mesh.Parents[up]) yield return up; }
    }
}
