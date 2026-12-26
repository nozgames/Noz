//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game puts in somebody's hand by its code, in the calls about his clips: a mesh as a prop on a bone or a
//  socket, with no mesh file made for it. For one call `held="sword on RightHand"`, or kept in art.cfg:
//
//      [held]
//      zebra:blow* = sword on RightHand            by mesh and clip, or `zebra` for all of its clips; the first that fits
//      zebra:guard = sword on RightHand; shield on LeftForeArm at 0 0.1 0.05 turn 0 90 0
//
//  `at` (metres) and `turn` (degrees) are in the bone's own frame, as a prop's in a `.mesh`. On a hand without them it lies in
//  the grip: its origin in the palm, its longest side out at the thumb, its front where the fingers point.
//

using System.IO.Enumeration;
using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Body;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Held
{
    public const string Section = "held";

    public static readonly Param Param = new("held", ParamKind.Text, "a mesh he holds in this call, on a bone or a socket: held=\"sword on RightHand\", more with `;`; `at 0 0.1 0.05 turn 0 90 0 scale 1` in the bone's frame, without them it lies in the grip. `none`: without what art.cfg [held] gives him");

    // For this clip: what the call says, else art.cfg. "": nothing.
    public static string Of(Game game, Model model, string clip, Args? args)
    {
        if (args?.Text(Param.Name) is { Length: > 0 } said) return said.Equals("none", StringComparison.OrdinalIgnoreCase) ? "" : said;
        if (clip.Length == 0) return "";
        var name = $"{model.Judged}:{clip.Split('@')[0]}";
        return game.Art.GetKeys(Section).FirstOrDefault(k => FileSystemName.MatchesSimpleExpression(k.Contains(':') ? k.Trim() : k.Trim() + ":*", name)) is { } key ? game.Art.GetString(Section, key, "").Trim() : "";
    }

    public static Model In(Studio studio, Model model, string said, string from)
    {
        if (said.Length == 0 || model.Held == said) return model;
        if (model.Held.Length > 0) model = model.Bare ?? model;
        if (!model.Rigged) throw new ArtException($"held: `{model.Name}` has no bones to hold it on");
        var own = MeshFile.Parse(studio.Drafts.Of(model.File).Unsaved ?? File.ReadAllText(model.File), model.File);
        foreach (var one in said.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var prop = PropOf(studio, model, one, from);
            // One that he holds by his own file is his.
            if (model.Source.PropBindings.Exists(p => p.Name == prop.Name)) throw new ArtException($"held: `{model.Name}` holds `{prop.Name}` already, by its own file");
            own.Props.Add(prop);
        }
        // Read from another folder too (Settled).
        string At(string path) => path.Length == 0 ? path : Path.GetFullPath(MeshFile.ResolvePath(model.File, path));
        if (own.Parent != null) own.Parent = At(own.Parent);
        foreach (var prop in own.Props) prop.Path = At(prop.Path);
        foreach (var item in own.Items?.Items ?? []) item.Path = At(item.Path);
        foreach (var clip in own.Clips.Concat(own.OwnClips).Distinct()) clip.Path = At(clip.Path);
        foreach (var effect in own.Effects) effect.Path = At(effect.Path);
        var text = own.Write();
        return studio.Made(model.File, text).Holding(said, text, model);
    }

    private static MeshProp PropOf(Studio studio, Model model, string line, string from)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3 || words[1] != "on") throw new ArtException($"held: `{line}`: what, and on which bone or socket: sword on RightHand");
        var file = studio.Game.Mesh(words[0], from);
        var prop = new MeshProp { Name = Path.GetFileNameWithoutExtension(file), Path = file };
        var bones = model.Source.Bones;
        var canonical = words[2] switch { "hand_l" => "lefthand", "hand_r" => "righthand", var word => ClipNames.Canonical(word) };
        if (model.Source.Sockets.Find(s => s.Name.Equals(words[2], StringComparison.OrdinalIgnoreCase)) is { } socket) prop.Socket = socket.Name;
        else if (bones.Find(b => b.Name == words[2]) is { } named) prop.Bone = named.Name;
        else if (bones.Find(b => ClipNames.Canonical(b.Name) == canonical) is { } like) prop.Bone = like.Name;
        else throw new ArtException($"held: `{model.Name}` has no bone and no socket `{words[2]}`{(model.Source.Sockets.Count > 0 ? $"; its sockets: {Look.Few([.. model.Source.Sockets.Select(s => s.Name)], 12)}" : "")}");
        var (placed, at) = (false, 3);
        while (at < words.Length)
        {
            var (word, much) = (words[at], words[at] == "scale" ? 1 : 3);
            var numbers = new float[much];
            for (var i = 0; i < much; i++)
                if (word is not ("at" or "turn" or "scale") || at + 1 + i >= words.Length || !Text.Number(words[at + 1 + i], out numbers[i])) throw new ArtException($"held: `{line}`: after the bone come `at x y z` in metres, `turn x y z` in degrees, `scale s`");
            if (word == "scale") prop.Scale = numbers[0] > 0f ? numbers[0] : throw new ArtException($"held: `{line}`: a scale is above 0");
            else
            {
                placed = true;
                var three = new Vector3(numbers[0], numbers[1], numbers[2]);
                if (word == "at") prop.Position = three; else prop.Rotation = three;
            }
            at += 1 + much;
        }
        if (!placed && prop.Bone != null) Grip(studio, model, prop);
        return prop;
    }

    // Into the palm of a hand that has knuckles; on any other bone it stays as it is.
    private static void Grip(Studio studio, Model model, MeshProp prop)
    {
        var bones = model.Source.Bones;
        var hand = bones.FindIndex(b => b.Name == prop.Bone);
        var side = ClipNames.Canonical(prop.Bone!) switch { "lefthand" => "left", "righthand" => "right", _ => "" };
        if (side.Length == 0) return;
        Vector3? Knuckle(params string[] names) => names.Select(n => bones.Find(b => ClipNames.Canonical(b.Name) == $"{side}hand{n}1")).FirstOrDefault(b => b != null)?.Head;
        if (Knuckle("index") is not { } index || Knuckle("pinky", "ring") is not { } small) return;
        var wrist = bones[hand].Head;
        var knuckles = Knuckle("middle") ?? (index + small) * 0.5f;
        var (along, size) = (Vector3.Normalize(knuckles - wrist), Vector3.Distance(knuckles, wrist));
        var faces = Vector3.Normalize(BodyMath.Across(Vector3.Cross(index - wrist, small - wrist) * (side == "left" ? -1f : 1f), along));
        var thumb = Vector3.Normalize(BodyMath.Across(index - small, along));
        thumb = Vector3.Normalize(BodyMath.Across(thumb, faces));
        var box = Box.Empty;
        foreach (var v in studio.Model(prop.Path, studio.Game.Root).Source.Vertices) box = box.With(v);
        // Its longest side, the way it reaches furthest from its origin.
        var axis = new[] { Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX }.MaxBy(a => Vector3.Dot(box.Size, a));
        if (Vector3.Dot(box.Max, axis) < -Vector3.Dot(box.Min, axis)) axis = -axis;
        var front = MathF.Abs(axis.Z) > 0.5f ? Vector3.UnitY : Vector3.UnitZ;
        var world = Quaternion.Normalize(BodyMath.FromFrames(axis, front, thumb, along));
        var back = Quaternion.Conjugate(MeshFile.BoneRestRotation(bones[hand]));
        prop.Rotation = RigImporter.ToEulerXyz(Quaternion.Normalize(back * world));
        prop.Position = Vector3.Transform(along * (size * 0.7f) + faces * (size * 0.3f), back);
    }
}
