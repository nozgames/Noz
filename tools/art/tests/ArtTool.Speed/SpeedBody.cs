//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A person as heavy as a game's: ten thousand quads on eighteen bones, in planes with sharp edges, a belt over the trunk, twenty
//  clips. Made by code, so that everybody's table is of the same body.
//

using System.Numerics;
using System.Text;

namespace ArtTool.Speed;

public static class SpeedBody
{
    public const string Name = "walker";

    private static readonly (string Name, string? Parent, Vector3 Head)[] Bones =
    [
        ("Hips", null, new(0, 1, 0)), ("Spine", "Hips", new(0, 1.1f, 0)), ("Spine1", "Spine", new(0, 1.2f, 0)), ("Spine2", "Spine1", new(0, 1.3f, 0)), ("Neck", "Spine2", new(0, 1.5f, 0)), ("Head", "Neck", new(0, 1.6f, 0)),
        ("LeftArm", "Spine2", new(0.2f, 1.45f, 0)), ("LeftForeArm", "LeftArm", new(0.2f, 1.2f, 0)), ("LeftHand", "LeftForeArm", new(0.2f, 0.95f, 0)),
        ("RightArm", "Spine2", new(-0.2f, 1.45f, 0)), ("RightForeArm", "RightArm", new(-0.2f, 1.2f, 0)), ("RightHand", "RightForeArm", new(-0.2f, 0.95f, 0)),
        ("LeftUpLeg", "Hips", new(0.1f, 0.95f, 0)), ("LeftLeg", "LeftUpLeg", new(0.1f, 0.5f, 0)), ("LeftFoot", "LeftLeg", new(0.1f, 0.05f, 0)),
        ("RightUpLeg", "Hips", new(-0.1f, 0.95f, 0)), ("RightLeg", "RightUpLeg", new(-0.1f, 0.5f, 0)), ("RightFoot", "RightLeg", new(-0.1f, 0.05f, 0)),
    ];

    private static readonly (string Part, string[] Bones, float Radius, float Before, int Rows, int Sides)[] Limbs =
    [
        ("trunk", ["Hips", "Spine", "Spine1", "Spine2", "Neck", "Head"], 0.12f, 0.06f, 56, 48),
        ("arm_l", ["LeftArm", "LeftForeArm", "LeftHand"], 0.045f, 0f, 48, 32), ("arm_r", ["RightArm", "RightForeArm", "RightHand"], 0.045f, 0f, 48, 32),
        ("leg_l", ["LeftUpLeg", "LeftLeg", "LeftFoot"], 0.07f, 0f, 56, 32), ("leg_r", ["RightUpLeg", "RightLeg", "RightFoot"], 0.07f, 0f, 56, 32),
    ];

    public const int Clips = 20;

    // Its files by their paths under a game's root. parts: a smaller one, rows and sides over so much.
    public static Dictionary<string, string> Files(int parts = 1, int clips = Clips)
    {
        var files = new Dictionary<string, string> { [$"assets/{Name}.mesh"] = Mesh(parts, clips) };
        for (var c = 0; c < clips; c++) files[$"assets/{Name}/move{c:00}.anim"] = Clip(c);
        return files;
    }

    private static string Mesh(int parts, int clips)
    {
        var text = new StringBuilder("version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nbones {\n");
        foreach (var (name, parent, head) in Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append("}\nclips {\n");
        for (var c = 0; c < clips; c++) text.Append($"    clip move{c:00} \"{Name}/move{c:00}.anim\"\n");
        text.Append("}\nvertices {\n");
        var (faces, sharp, count) = (new StringBuilder(), new StringBuilder("edges {\n"), 0);
        foreach (var limb in Limbs) Tube(limb.Part, limb.Bones, limb.Radius, limb.Before, limb.Rows / parts, limb.Sides / parts, "green");
        // Worn over the trunk, open above and below.
        Tube("belt", ["Hips", "Spine"], 0.128f, 0.02f, 8 / parts, 48 / parts, "red", closed: false);
        return text.Append("}\n").Append(faces).Append(sharp).Append("}\n").ToString();

        void Tube(string part, string[] bones, float radius, float before, int rows, int sides, string gradient, bool closed = true)
        {
            var heads = bones.Select(b => Bones.First(x => x.Name == b).Head).ToArray();
            var way = Vector3.Normalize(heads[^1] - heads[0]);
            var from = heads[0] - way * before;
            var length = Vector3.Distance(heads[0], heads[^1]) + before + (closed ? 0.1f : 0f);
            var first = count;
            for (var row = 0; row <= rows; row++)
                for (var side = 0; side < sides; side++)
                {
                    // Six planes round it: each side of a prism, so that it has edges.
                    var (along, turn) = (row * length / rows - before, side * MathF.Tau / sides);
                    var off = MathF.IEEERemainder(turn, MathF.Tau / 6f);
                    var p = from + way * (row * length / rows) + radius * MathF.Cos(MathF.PI / 6f) / MathF.Cos(MathF.Abs(off)) * new Vector3(MathF.Sin(turn), 0f, MathF.Cos(turn));
                    text.Append(FormattableString.Invariant($"    v {p.X:0.#####} {p.Y:0.#####} {p.Z:0.#####} {{ {Weights(bones, heads, along)} }}\n"));
                    count++;
                }
            int A(int r, int s) => first + r * sides + s % sides;
            for (var plane = 0; plane < 6; plane++)
            {
                faces.Append($"faces part={part} {{\n");
                for (var side = 0; side < sides; side++)
                {
                    if ((int)MathF.Floor((side + 0.5f) * 6f / sides + 0.5f) % 6 != plane) continue;
                    for (var row = 0; row < rows; row++)
                    {
                        int[] face = way.Y < 0f ? [A(row, side), A(row + 1, side), A(row + 1, side + 1), A(row, side + 1)] : [A(row, side), A(row, side + 1), A(row + 1, side + 1), A(row + 1, side)];
                        faces.Append($"    f {string.Join(' ', face)} gradient={gradient} plane={part}_{plane}\n");
                    }
                }
                faces.Append("}\n");
            }
            for (var side = 0; side < sides; side++)
                if ((int)MathF.Floor((side + 0.5f) * 6f / sides + 0.5f) % 6 != (int)MathF.Floor((side - 0.5f) * 6f / sides + 0.5f) % 6)
                    for (var row = 0; row < rows; row++) sharp.Append($"    sharp {A(row, side)} {A(row + 1, side)}\n");
            if (!closed) return;
            var ring = Enumerable.Range(0, sides).ToArray();
            int[] top = [.. ring.Select(s => first + s)], end = [.. ring.Select(s => first + rows * sides + s)];
            faces.Append($"faces part={part} {{\n    f {string.Join(' ', way.Y < 0f ? top : top.Reverse())} gradient=red plane={part}_ends\n    f {string.Join(' ', way.Y < 0f ? end.Reverse() : end)} gradient=red plane={part}_ends\n}}\n");
            foreach (var its in new[] { top, end }) for (var s = 0; s < sides; s++) sharp.Append($"    sharp {its[s]} {its[(s + 1) % sides]}\n");
        }
    }

    private static string Weights(string[] bones, Vector3[] heads, float along)
    {
        var on = new Dictionary<string, float> { [bones[0]] = 1f };
        for (var b = 1; b < bones.Length; b++)
        {
            var over = MathF.Min(0.08f, 0.49f * Vector3.Distance(heads[b], heads[b - 1]));
            var share = Math.Clamp((along - Vector3.Distance(heads[b], heads[0]) + over) / (2f * over), 0f, 1f);
            if (share <= 0f) break;
            (on[bones[b - 1]], on[bones[b]]) = (1f - share, share);
        }
        return string.Join("; ", on.Where(w => w.Value > 0.001f).Select(w => FormattableString.Invariant($"w {w.Key} {w.Value:0.###}")));
    }

    // A second or two of legs, arms and trunk, each clip with a measure of its own.
    private static string Clip(int n)
    {
        var (text, end) = (new StringBuilder(), 30 + n % 4 * 10);
        text.Append($"version 1\nanim fps=30 end={end} loop=#true\n");
        var much = 0.35f + n * 0.03f;
        void Bone(string name, Func<float, Vector3> turn)
        {
            text.Append($"bone {name} {{\n");
            for (var f = 0; f <= end; f += 5)
                if (turn(f * MathF.Tau / end) is var r) text.Append(FormattableString.Invariant($"    r {f} {r.X * much:0.##} {r.Y * much:0.##} {r.Z * much:0.##}\n"));
            text.Append("}\n");
        }
        foreach (var (side, sign) in new[] { ("Left", 1f), ("Right", -1f) })
        {
            Bone(side + "UpLeg", t => new(45f * sign * MathF.Sin(t), 0, sign * 6f));
            Bone(side + "Leg", t => new(40f + 40f * sign * MathF.Cos(t), 0, 0));
            Bone(side + "Arm", t => new(-50f * sign * MathF.Sin(t), 0, sign * (20f + n * 3f)));
            Bone(side + "ForeArm", t => new(-50f - 30f * MathF.Sin(t), sign * n * 3f, 0));
        }
        Bone("Spine", t => new(8f, 14f * MathF.Sin(t), 0));
        Bone("Spine2", t => new(4f, -20f * MathF.Sin(t), 0));
        Bone("Head", t => new(0, 12f * MathF.Sin(t), 0));
        return text.ToString();
    }

    // What a game needs besides: a palette, settings, a camera, git.
    public static readonly Dictionary<string, string> Game = new()
    {
        ["editor.cfg"] = "[editor]\noutput_path = ./artifacts/assets\nsave_path = ./assets\n\n[source]\nassets\n",
        ["art.cfg"] = "[camera]\nplay = pitch 0..12 distance 3 fov 74\nabove = pitch 20..50 distance 5 fov 74\n",
        ["assets/paint.palette"] = "version 2\nsize 1024\ngradient_size 256 8\nfilter linear\n\ngradient 0 red\n  stop 0 #400000\n  stop 1 #ff2020\n\ngradient 1 green\n  stop 0 #004000\n  stop 1 #20ff20\n",
    };
}
