using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.AutoRig;
using MeshConvert.Body;
using MeshConvert.Rig;

namespace MeshConvert.Tests;

// The characters of the tests' project, all by code: a guard and a giant (the generated biped
// slim and broad, rigged, with clips made from body keys), a captain (a kit on the guard: boots, a
// pauldron, a spear he throws, a chain, clips of his own), a hero (another kit), a wolf (a rig that
// is nobody's body) and what they hold.
public static class TestProject
{
    public static string Character(string name) => Path.Combine(TestPaths.Root, "assets", "character", name + ".mesh");
    public static string Clip(string mesh, string clip) => Path.Combine(TestPaths.Root, "assets", "character", mesh, clip + ".anim");
    public static string Prop(string name) => Path.Combine(TestPaths.Root, "assets", "prop", name + ".mesh");

    public static void Build(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "assets", "character"));
        Directory.CreateDirectory(Path.Combine(root, "assets", "prop"));
        Body("guard", 1.7f, 1, "skin_green");
        Body("giant", 2.6f, 1.3f, "skin_olive");
        Boxes(Prop("spear"), "wood_brown", (new(-0.015f, -0.7f, -0.015f), new(0.015f, 0.9f, 0.015f)), (new(-0.04f, 0.9f, -0.01f), new(0.04f, 1.15f, 0.01f)));
        Boxes(Prop("shield"), "wood_pale", (new(-0.35f, -0.5f, 0.05f), new(0.35f, 0.5f, 0.09f)));
        Boxes(Prop("chain"), "metal_iron", [.. Enumerable.Range(0, 8).Select(i => (new Vector3(-0.02f, -0.1f * i - 0.04f, -0.01f), new Vector3(0.02f, -0.1f * i + 0.04f, 0.01f)))]);
        Item("guard", "guard_boot_left", "mixamorig:LeftFoot", "leather_dark", new(0.03f, 0, -0.07f), new(0.16f, 0.24f, 0.25f));
        Item("guard", "guard_boot_right", "mixamorig:RightFoot", "leather_dark", new(-0.16f, 0, -0.07f), new(-0.03f, 0.24f, 0.25f));
        Item("guard", "guard_pauldron", "mixamorig:LeftShoulder", "metal_steel", new(0.1f, 1.36f, -0.09f), new(0.27f, 1.52f, 0.09f));
        Item("guard", "guard_cap", "mixamorig:Head", "cloth_red", new(-0.1f, 1.62f, -0.1f), new(0.1f, 1.74f, 0.12f));

        Directory.CreateDirectory(Path.Combine(root, "assets", "character", "captain"));
        File.WriteAllText(Clip("captain", "idle"), "version 1\nanim fps=24\nedits {\n    bone mixamorig:LeftArm {\n        r 4 0 0 10\n    }\n}\n");
        File.WriteAllText(Clip("captain", "raise"), "version 1\nanim fps=24 end=12 additive=idle\nmarkers {\n    marker guard 8\n}\nedits {\n    bone mixamorig:LeftArm {\n        r 0 0 0 0\n        r 8 0 0 60\n    }\n}\n");
        File.Copy(Clip("guard", "strike"), Clip("captain", "throw"));
        File.WriteAllText(Clip("captain", "throw"), File.ReadAllText(Clip("captain", "throw")).Replace("marker contact", "marker release"));
        File.Copy(Clip("guard", "idle"), Clip("captain", "recover"));
        File.WriteAllText(Character("captain"), """
            version 1
            parent "guard.mesh"
            palette palette
            items margin=0.02 {
                item "guard/items/guard_boot_left.mesh"
                item "guard/items/guard_boot_right.mesh"
                item "guard/items/guard_pauldron.mesh"
            }
            clips {
                hide strike
                clip idle "captain/idle.anim" over=idle
                clip raise "captain/raise.anim"
                clip throw "captain/throw.anim"
                clip recover "captain/recover.anim"
            }
            props {
                prop spear "../prop/spear.mesh" bone=mixamorig:RightHand { position 0 0.08 0.03; rotation 90 0 0 }
                prop chain "../prop/chain.mesh" bone=mixamorig:LeftHand { position 0 0.08 0.03 }
                prop shield "../prop/shield.mesh" bone=mixamorig:LeftForeArm { position 0 0.1 0 }
            }

            """);
        // The captain with his spear up over his shoulder in the clips he stands and goes in, his run doubled over.
        Directory.CreateDirectory(Path.Combine(root, "assets", "character", "bearer"));
        foreach (var clip in (string[])["idle", "walk", "run"])
            File.WriteAllText(Clip("bearer", clip), $"version 1\nanim fps=24\nedits {{\n    bone mixamorig:RightArm {{\n        r 0 0 0 -150\n    }}\n{(clip == "run" ? "    bone mixamorig:Spine {\n        r 0 75 0 0\n    }\n" : "")}}}\n");
        File.WriteAllText(Character("bearer"), """
            version 1
            parent "guard.mesh"
            palette palette
            items margin=0.02 {
                item "guard/items/guard_cap.mesh"
            }
            clips {
                clip idle "bearer/idle.anim" over=idle
                clip walk "bearer/walk.anim" over=walk
                clip run "bearer/run.anim" over=run
            }
            props {
                prop spear "../prop/spear.mesh" bone=mixamorig:RightHand { position 0 0.08 0.03; rotation 0 0 0 }
            }

            """);
        File.WriteAllText(Character("hero"), "version 1\nparent \"guard.mesh\"\npalette palette\nitems margin=0.02 {\n    item \"guard/items/guard_cap.mesh\"\n}\n");
        File.WriteAllText(Character("wolf"), "version 1\npalette palette\nbones {\n    bone Root { head 0 0.6 0; length 0.4 }\n    bone Skull parent=Root { head 0 0.7 0.5; length 0.2 }\n}\n" +
            BoxText("fur_dark", v => v.Z > 0.4f ? "Skull" : "Root", (new(-0.15f, 0.4f, -0.5f), new(0.15f, 0.7f, 0.5f))));
    }

    // ---- meshes ----

    private static string N(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    public static string BoxText(string gradient, Func<Vector3, string>? bone, params (Vector3 Lo, Vector3 Hi)[] boxes)
    {
        var sb = new StringBuilder("vertices {\n");
        foreach (var (lo, hi) in boxes)
            for (var i = 0; i < 8; i++)
            {
                var v = new Vector3((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z);
                sb.Append($"    v {N(v.X)} {N(v.Y)} {N(v.Z)}{(bone == null ? "" : $" {{ w {bone(v)} 1 }}")}\n");
            }
        sb.Append("}\nfaces smooth=#false {\n");
        for (var b = 0; b < boxes.Length; b++)
            foreach (var q in (int[][])[[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]])
                sb.Append($"    f {string.Join(' ', q.Select(i => i + b * 8))} gradient={gradient}\n");
        return sb.Append("}\n").ToString();
    }

    public static void Boxes(string path, string gradient, params (Vector3 Lo, Vector3 Hi)[] boxes) =>
        File.WriteAllText(path, "version 1\npalette palette\n" + BoxText(gradient, null, boxes));

    private static void Item(string body, string name, string bone, string gradient, Vector3 lo, Vector3 hi)
    {
        var path = Path.Combine(TestPaths.Root, "assets", "character", body, "items", name + ".mesh");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"version 1\nparent \"../../{body}.mesh\"\npalette palette\n" + BoxText(gradient, _ => bone, (lo, hi)));
    }

    // ---- a body and its clips ----

    private static void Body(string name, float height, float wide, string skin)
    {
        var biped = BipedGen.Make(new BipedOptions { Height = height, Cell = 0.022f });
        for (var i = 0; i < biped.Vertices.Count; i++) biped.Vertices[i] *= new Vector3(wide, 1, wide);
        var made = TestPaths.Scratch(name + "_static.mesh");
        File.WriteAllText(made, RigBench.StaticText(biped.Vertices, biped.Faces, [.. biped.Faces.Select(_ => skin)]));
        var mesh = Path.Combine(Path.GetDirectoryName(made)!, name + ".mesh");
        AutoRigger.Run(new RigOptions { In = made, Out = mesh });
        // A finished body: its recipe stays behind.
        File.Copy(mesh, Character(name));
        Directory.CreateDirectory(Path.GetDirectoryName(Clip(name, "x"))!);
        var rig = BodyRig.Of(Rigged.Load(Character(name)).Bones, name);
        foreach (var (clip, keys) in Clips(rig, height / 1.7f))
        {
            BodyClip.Write(Clip(name, clip), rig, keys, BodyClip.Build(rig, keys, null, lockFeet: false).World);
            File.WriteAllText(Character(name), RigMath.SetClip(File.ReadAllText(Character(name)).Replace("\r\n", "\n"), clip, $"{name}/{clip}.anim"));
        }
    }

    // Positions are the 1.7 m figure's, times `s`.
    private static IEnumerable<(string, BodyKeys)> Clips(BodyRig rig, float s)
    {
        var still = TestPaths.Scratch("still.anim");
        File.WriteAllText(still, "version 1\nanim fps=24 end=2 loop=#true\nbone mixamorig:Hips {\n    r 0 0 0 0\n}\n");
        var rest = BodyClip.ToKeys(BodyClip.Load(rig, new ClipFile(still)), "", "still", null).Keys;

        BodyKeys Make(string clip, int end, bool loop, double speed, Action<int, Func<string, float[]>> pose)
        {
            var keys = new BodyKeys { Clip = clip, Fps = 24, End = end, Loop = loop, RootSpeed = speed * s, Direction = speed > 0 ? "forward" : null };
            foreach (var track in rest.Tracks)
                keys.Tracks.Add(new BodyTrack { Name = track.Name, Arg = track.Arg, Kinds = track.Kinds, Props = track.Props, Shapes = track.Shapes });
            for (var f = 0; f <= (loop ? end - 1 : end); f++)
            {
                var now = rest.Tracks.ToDictionary(t => t.Name, t => (float[])t.Values[0].Clone());
                foreach (var (hand, side) in (ReadOnlySpan<(string, int)>)[("hand_l", 1), ("hand_r", -1)]) Put(now[hand], new(side * 0.3f, 0.92f, 0.04f), roll: side * -33);
                pose(f, t => now[t]);
                foreach (var track in keys.Tracks) { track.Frames.Add(f); track.Values.Add(now[track.Name]); }
            }
            return keys;
        }
        // The strike's hand in line with its forearm: each frame's turn from rest is the forearm's, solved first.
        BodyKeys Straight(BodyKeys keys)
        {
            var hand = keys.Track("hand_r")!;
            int fore = rig.Bones.FindIndex(b => b.Name.EndsWith("RightForeArm", StringComparison.Ordinal));
            Vector3? near = null;
            var world = BodyClip.Build(rig, keys, null, lockFeet: false).World;
            for (var f = 0; f < hand.Values.Count; f++)
            {
                var turn = BodyMath.ToYpr(Quaternion.Normalize(BodyMath.Rotation(world[f][fore]) * Quaternion.Inverse(rig.RestQ[fore])), near);
                near = turn;
                (hand.Values[f][3], hand.Values[f][4], hand.Values[f][5]) = (turn.X, turn.Y, turn.Z);
            }
            return keys;
        }
        void Put(float[] v, Vector3 at, float yaw = 0, float pitch = 0, float roll = 0) => (v[0], v[1], v[2], v[3], v[4], v[5]) = (at.X * s, at.Y * s, at.Z * s, yaw, pitch, roll);

        yield return ("idle", Make("idle", 48, true, 0, (f, t) =>
        {
            var u = MathF.Sin(f / 48f * MathF.Tau);
            t("hips")[1] -= (0.02f + 0.006f * u) * s;
            t("chest")[1] = 1.5f * u;
        }));
        yield return ("walk", Gait("walk", 24, 1f, 0.55f, 0.06f, 0.1f, 14));
        yield return ("run", Gait("run", 16, 1.6f, 0.4f, 0.09f, 0.2f, 22));
        yield return ("strike", Struck());
        yield return ("fall", Make("fall", 30, false, 0, (f, t) =>
        {
            var u = MathF.Min(1, f / 20f);
            t("hips")[1] -= 0.4f * u * u * s;
            t("hips")[2] -= 0.15f * u * s;
            t("hips")[4] = -35 * u * u;
            t("head")[1] = 25 * u;
        }));

        // Each foot on the ground for `stance` of the cycle, running back under him at `speed`, then forward and up.
        BodyKeys Gait(string clip, int end, float speed, float stance, float drop, float lift, float swing)
        {
            var travel = speed * end / 24f * stance;
            var keys = Make(clip, end, true, speed, (f, t) =>
            {
                var u = f / (float)end;
                foreach (var (foot, at) in (ReadOnlySpan<(string, float)>)[("foot_l", u), ("foot_r", (u + 0.5f) % 1)])
                {
                    var v = t(foot);
                    if (at < stance) v[2] += (0.5f - at / stance) * travel * s;
                    else
                    {
                        var w = (at - stance) / (1 - stance);
                        v[2] += (-0.5f + w * w * (3 - 2 * w)) * travel * s;
                        v[1] += lift * MathF.Sin(w * MathF.PI) * s;
                    }
                }
                var turn = MathF.Cos((u - 0.05f) * MathF.Tau);
                t("hips")[1] -= (drop + 0.012f * MathF.Cos(2 * u * MathF.Tau)) * s;
                t("hips")[0] += 0.02f * MathF.Sin(u * MathF.Tau) * s;
                t("hips")[3] = -5 * turn;
                t("chest")[0] = 8 * turn;
                Put(t("hand_l"), new(0.3f, 0.92f, 0.04f - 0.01f * swing * turn), roll: -33);
                Put(t("hand_r"), new(-0.3f, 0.92f, 0.04f + 0.01f * swing * turn), roll: 33);
            });
            var down = (int)(end * stance);
            keys.Track("foot_l")!.Plants.Add((0, down));
            keys.Track("foot_r")!.Plants.Add((end / 2, Math.Min(end - 1, end / 2 + down)));
            return keys;
        }

        // The right hand up over the shoulder and down in front of him.
        BodyKeys Struck()
        {
            Vector3[] way = [new(-0.3f, 0.92f, 0.04f), new(-0.32f, 1.68f, 0.1f), new(-0.16f, 1.15f, 0.42f), new(-0.3f, 0.92f, 0.04f)];
            int[] at = [0, 10, 14, 26];
            float[] roll = [33, -90, -20, 33];
            var keys = Make("strike", 26, false, 0, (f, t) =>
            {
                var k = Math.Min(2, Array.FindLastIndex(at, a => a <= f));
                var u = (f - at[k]) / (float)(at[k + 1] - at[k]);
                u = u * u * (3 - 2 * u);
                Put(t("hand_r"), Vector3.Lerp(way[k], way[k + 1], u), roll: roll[k] + (roll[k + 1] - roll[k]) * u);
                t("chest")[0] = k == 0 ? -20 * u : k == 1 ? -20 + 45 * u : 25 - 25 * u;
                t("hips")[1] -= 0.03f * s;
            });
            keys.Markers.Add(("contact", 14));
            return Straight(keys);
        }
    }
}
