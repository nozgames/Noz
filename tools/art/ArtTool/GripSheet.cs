//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra held="axe on RightHand" grip=true: a grip judged before there is a clip. The arm is put into the poses that a thing is used in, with its shaft
//  pointing where it has to, and held against recorded people (People.cs): whoever can't get there as a person will bend his wrist in every clip.
//
//  Two uses: a swing (axe, club, sword: the head up and back, then ahead) and a throw or thrust (spear: the point ahead all the time). The shaft may roll as
//  it likes and the elbow go where it is easiest; the best of that is what is judged and shown.
//

using System.Numerics;
using MeshConvert.Hands;
using MeshConvert.Joints;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class GripSheet
{
    public static readonly Param Param = new("grip", ParamKind.Flag, "how what he holds (held=, or the mesh's own) lies in the fist, before there is a clip: the arm carries, raises, strikes and lets go with it, each a picture with how far it is from recorded people, and which turn of the thing in the fist is best for all");

    // Where the palm is from the shoulder, in arm's lengths, and where the shaft's longer end points: out to the arm's side, up, ahead.
    private static readonly (string Use, string Name, Vector3 At, Vector3 Points)[] Poses =
    [
        ("swing", "carry", new(0.15f, -0.70f, 0.35f), new(0.1f, 0.5f, 0.85f)), ("swing", "raised", new(0.25f, 0.45f, -0.05f), new(0f, 0.35f, -0.94f)),
        ("swing", "blow", new(0f, 0.05f, 0.85f), new(0f, 0.80f, 0.60f)), ("swing", "after", new(-0.30f, -0.60f, 0.50f), new(-0.35f, 0.15f, 0.92f)),
        ("throw", "carry", new(0.15f, -0.70f, 0.30f), new(0f, 0.1f, 1f)), ("throw", "raised", new(0.35f, 0.35f, -0.25f), new(0f, 0.15f, 1f)),
        ("throw", "push", new(0.25f, 0.55f, 0.20f), new(0f, 0.1f, 1f)), ("throw", "let go", new(0.20f, 0.75f, 0.45f), new(0f, 0.1f, 1f)),
    ];
    private static readonly float[] Swings = [-150f, -125f, -100f, -75f, -50f, -25f, 0f, 25f, 50f, 75f, 100f, 125f, 150f, 175f];
    private const float Rolls = 20f;

    private readonly record struct Held(float Past, float Off, Matrix4x4[] World);

    public static Answer Run(Studio studio, Model model, string name, Args args)
    {
        foreach (var other in new[] { "clip", "frame", "shots", "bend", "sheet", "each", "neighbour", "film" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `grip`, which has poses of its own");
        if (!model.Rigged) throw new ArtException($"grip: `{name}` has no bones");
        var said = args.Text(Art.Held.Param.Name) ?? model.Played.Select(c => Art.Held.Of(studio.Game, model, c, null)).FirstOrDefault(h => h.Length > 0) ?? "";
        model = Art.Held.In(studio, model, said, args.From);
        if (People.Of(studio.Game, out var why) is not { } people) throw new ArtException($"grip: {why}");
        var work = new ClipWork(studio, model, model.Take(new MeshClipRef { Name = "grip", Path = studio.Kept("grip", $"version 1\nanim fps=30 end={Poses.Length - 1}\n") }), args.From);
        var mesh = model.Take(new MeshClipRef { Name = "grip", Path = studio.Kept("grip", $"version 1\nanim fps=30 end={Poses.Length - 1}\n") });
        var motion = new Motion(studio.Game, model, mesh, "grip");
        var (parents, rest) = (mesh.Mesh.Parents, NaturalArm.Worlds(mesh.Mesh.Parents, mesh.Mesh.RestPose));
        var rig = BodyRig.Find([.. rest.Select((m, j) => new RigBone { Name = mesh.Mesh.JointNames[j], ParentIndex = parents[j], Model = m })]);
        if (rig.Why.Length > 0 || !rig.Arms) throw new ArtException($"grip: `{name}` has {(rig.Why.Length > 0 ? rig.Why : "no arms of a person")}");
        var things = new[] { 1, 0 }.Select(s => HeldThing.Of(motion, rig, rest, s)).OfType<HeldThing>().ToArray();
        var thing = things.FirstOrDefault(t => t.Long) ?? throw new ArtException(things.Length > 0 ? $"grip: `{things[0].Name}` has no shaft: it is about as wide as long" : $"grip: `{name}` holds nothing in a hand that has fingers: held=\"axe on RightHand\"");

        var limb = thing.Side == 0 ? rig.Left : rig.Right;
        var all = Regrip.All(thing, limb.Fingers!, 360f).Select(g => g with { Roll = 0f }).Prepend(Regrip.None).ToArray();
        // Every pose with every turn of it.
        var tried = Parallel.Select([.. Enumerable.Range(0, all.Length * Poses.Length)], i => Best(people, rig, limb, thing, all[i / Poses.Length], Poses[i % Poses.Length], rest));
        Held In(int grip, int pose) => tried[grip * Poses.Length + pose];
        var side = thing.Side == 0 ? "left" : "right";
        var text = $"{name}: {thing.Name} in the {side} hand, its longer end out at the {(Vector3.Dot(thing.Shaft, limb.Fingers!.Radial) > 0f ? "thumb" : "little finger")}'s side; each pose with the shaft rolled and the elbow swung as is easiest, held against {people.Count} recorded clips\n";
        var frames = new List<(int Pose, int Grip)>();
        foreach (var use in Poses.Select(p => p.Use).Distinct())
        {
            int[] poses = [.. Enumerable.Range(0, Poses.Length).Where(p => Poses[p].Use == use)];
            float Cost(int g) => poses.Sum(p => MathF.Max(In(g, p).Past - 0.8f, 0f)) + 0.003f * all[g].Much;
            string Row(int g) => string.Join(", ", poses.Select(p => In(g, p) is var h && h.Past <= 1f ? $"{Poses[p].Name} as people do" : FormattableString.Invariant($"{Poses[p].Name} {In(g, p).Off:0} degrees from people")));
            var best = Enumerable.Range(0, all.Length).MinBy(Cost);
            text += $"to {use}: {Row(0)}{(poses.All(p => In(0, p).Past <= 1f) ? ": the grip holds" : "")}\n";
            if (best != 0 && Cost(best) < 0.7f * Cost(0) && poses.Any(p => In(0, p).Past > 1f))
            {
                var (at, turn) = thing.Turned(all[best].Turn);
                static string S(Vector3 v) => FormattableString.Invariant($"{v.X:0.#####} {v.Y:0.#####} {v.Z:0.#####}");
                text += $"  turned in the fist {all[best].Says}: {Row(best)}; {(said.Length > 0 ? $"held=\"{thing.Name} on {rig.Short[limb.Hand]} at {S(at)} turn {S(turn)}\"" : $"in the mesh `prop {thing.Name}` position {S(at)} rotation {S(turn)}, on the hand's bone")}\n";
            }
            else if (poses.Any(p => In(0, p).Past > 1f)) text += "  no turn of it in the fist does much better: the pose is hard with any\n";
            frames.AddRange(poses.Select(p => (p, 0)));
        }
        work.Lay(mesh.Mesh, [.. frames.Select(f => NaturalArm.Put(limb, parents, mesh.Mesh.RestPose, _ => In(f.Grip, f.Pose).World))]);
        var file = studio.Kept("grip", work.Write("grip"));
        var ask = new System.Text.Json.Nodes.JsonObject { ["mesh"] = name, ["clip"] = file, ["frame"] = string.Join(',', Enumerable.Range(0, frames.Count)), ["view"] = $"front34,{side}" };
        if (said.Length > 0) ask["held"] = said;
        var sheet = Calls.Run(studio, "look", ask, args.From);
        var answer = new Answer { Text = text + $"frames 0 to {frames.Count - 1}: {string.Join(", ", frames.Select(f => $"{Poses[f.Pose].Use} {Poses[f.Pose].Name}"))}" + (sheet.Failed ? $"\nno picture: {sheet.Text}" : "") };
        answer.Pictures.AddRange(sheet.Pictures);
        return answer;
    }

    private static Held Best(People people, BodyRig rig, Limb limb, HeldThing thing, Regrip grip, (string Use, string Name, Vector3 At, Vector3 Points) pose, Matrix4x4[] rest)
    {
        Vector3 Way(Vector3 v) => rig.RightAxis * (limb.Out * v.X) + rig.Up * v.Y + rig.Forward * v.Z;
        var (shoulder, elbow, wrist) = (rest[limb.Upper].Translation, rest[limb.Fore].Translation, rest[limb.Hand].Translation);
        var at = shoulder + Way(pose.At) * (Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist));
        var points = Vector3.Normalize(Way(pose.Points));
        var hand = BodyRig.Turn(rest[limb.Hand]);
        // In the fist it lies turned the other way.
        var shaft = Vector3.Transform(Vector3.Transform(thing.Shaft, Quaternion.Conjugate(grip.Turn)), hand);
        hand = HandMath.Between(Vector3.Normalize(shaft), points) * hand;
        var best = new Held(float.MaxValue, 0f, rest);
        for (var roll = 0f; roll < 360f; roll += Rolls)
        {
            var turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(points, roll * MathF.PI / 180f) * hand);
            foreach (var swing in Swings)
            {
                var world = Grips.Reach(limb, rest, turn, at - Vector3.Transform(thing.Palm, turn), swing);
                if (Grips.Past(people, rig, thing.Side, world, out var off) is var past && past < best.Past) best = new(past, off, world);
            }
        }
        return best;
    }
}
