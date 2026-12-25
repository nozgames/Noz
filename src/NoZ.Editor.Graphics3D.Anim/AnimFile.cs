//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A skeletal animation clip as text (`.anim`, KDL v2; docs/MeshFormat.md, "The animation
//  format"): the keys of one clip for the bones of a rigged `.mesh`, which lists it under
//  `clips`. RigImporter bakes it into an AnimationClip3D at the asset's sample rate.
//
//      version 1
//      anim fps=24 end=22 root_speed=0.65
//      markers {
//          marker contact 12
//      }
//      bone mixamorig:Hips {
//          r 0 -2.5 0.4 1.25
//          r 12 3 0.4 1.25
//          t 0 0 0.012 0
//      }
//
//  Keys, one per line, frame first (fractional allowed, the clip starting at frame 0):
//  `r <frame> x y z` the rotation (XYZ Euler degrees, relative to the bone's rest, in the bone's
//  frame: Blender's pose panel), `t <frame> x y z` the offset from the rest position (metres, the
//  bone's frame), `s <frame> k` a uniform scale. Between keys rotations slerp the shortest way,
//  offsets and scales are linear; before the first and after the last key the value holds. A bone
//  or channel without keys is at rest. `end` is the last frame (default: the last key), the clip
//  runs 0..end at `fps`; markers are frames too. `loop=#true` (or #false) says whether the clip
//  loops (left out: not known, taken as not looping); the edits' curves use it (they wrap round
//  a loop's end) and so does the mesh editor's playback, whose loop button sets it (WithLoop
//  rewrites only that header line). The baked clip carries no flag. `root_speed` is the speed
//  (m/s) the clip travels at played at its own rate, measured from its planted feet
//  (ClipGround); WithRootSpeed rewrites only that header value (the mesh editor's Ground row).
//  `direction=forward|back|left|right` is the way it travels (set by hand, never measured; left
//  out: not said, taken as forward); WithDirection rewrites only that value.
//
//  `travels=#true`: the clip is not played in place, he goes over the ground in it as he did in the
//  game (a film's take, docs/Vfx3D.md "Takes"), so a foot that moves while it stands slides.
//
//  `edits { bone <name> { r ...; t ... } }`, last in the file, are the additive edits a person
//  made on top of the keys above (AnimEdits: the format, the offset maths and the curves).
//  WithEdits rewrites only that section of a file's text: every other byte stays as it is.
//  `posed <name> { bone ... }` after them is what the art tool's step `pose` laid into them, as it
//  laid it: nothing plays it.
//
//  Parse throws a KdlException (file(line,col)) when the text isn't a clip; keys out of order or
//  given twice are diagnostics (sorted, the later kept). Write is the canonical form (tools/art/MeshConvert
//  writes the same): a file read and written again
//  unchanged is the same bytes.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public readonly record struct AnimKey(float Frame, Vector3 Value);

public sealed class AnimBone
{
    public string Name = "";
    public List<AnimKey> Rotation = [];   // degrees, XYZ Euler
    public List<AnimKey> Translation = [];
    public List<AnimKey> Scale = [];      // X holds the uniform scale
    public int Line;
    public int Column;
}

public readonly record struct AnimMarker(string Name, float Frame);

public enum AnimDirection { Forward, Back, Left, Right }

public sealed class AnimFile
{
    public const int FormatVersion = 1;
    public const string Extension = ".anim";

    public string File = "";
    public string NewLine = "\n";
    public float Fps = 30;
    public float? End;                          // null: the last key
    public float RootSpeed;
    public string? Additive; // Editor preview base. Bake only local offsets, independent of that clip.
    public bool? Loop;                          // null: the file doesn't say (not looping)
    public bool Travels;                        // he goes over the ground in the clip as in the game: what stands, stands still
    public AnimDirection? Direction;            // null: the file doesn't say (forward)
    public const string PosedNode = "posed";

    public AnimEdits Edits = AnimEdits.Empty;
    public int EditsLine;                       // the `edits` node's line (0: none)
    // Which of the edits a tool laid, by the name of what it laid them from (`posed <name> { bone .. }`): it knows
    // its own keys by them when it lays them again, and those a user has changed since. Nothing plays them.
    public List<(string Name, AnimEdits Keys)> Posed = [];
    // A layer's clip (Layered: a variant's own clip over its parent's): the parent clip's own
    // edits, part of the base under Edits (AnimSampler.Base); never read from or written to a file.
    public AnimEdits BaseEdits = AnimEdits.Empty;
    // A layer's edits as its file has them, where Layered dropped keys past the end (null: Edits).
    public AnimEdits? FileEdits;
    public List<AnimMarker> Markers = [];
    public List<AnimBone> Bones = [];
    public List<MeshDiagnostic> Diagnostics = [];

    public float EndFrame
    {
        get
        {
            if (End is { } end) return end;
            var last = 0f;
            foreach (var bone in Bones)
                foreach (var keys in (List<AnimKey>[])[bone.Rotation, bone.Translation, bone.Scale])
                    if (keys.Count > 0) last = MathF.Max(last, keys[^1].Frame);
            return last;
        }
    }

    public float Duration => EndFrame / Fps;

    public AnimBone? FindBone(string name)
    {
        foreach (var bone in Bones)
            if (bone.Name == name)
                return bone;
        return null;
    }

    // Whether the file is a clip in this format (its first node `version`, then `anim`): a .anim
    // that isn't is another tool's (the 2D sprite animation).
    public static bool IsAnimFile(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            var seen = 0;
            while (reader.ReadLine() is { } line && seen < 2)
            {
                var text = line.Trim();
                if (text.Length == 0 || text.StartsWith("//")) continue;
                var word = text.Split([' ', '\t', '{'], 2)[0];
                if (seen == 0 && word != KdlDocument.VersionNode) return false;
                if (seen == 1) return word == "anim";
                seen++;
            }
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    // Another one with the same values; the lists are shared.
    public AnimFile Copy() => (AnimFile)MemberwiseClone();

    public static AnimFile Load(string path) => Parse(System.IO.File.ReadAllText(path), path);

    public static AnimFile Parse(string text, string file)
    {
        var document = KdlDocument.Parse(text, file);
        document.ReadVersion(FormatVersion);
        var anim = new AnimFile { File = file, NewLine = document.NewLine };
        var sawAnim = false;
        foreach (var node in document.Nodes)
        {
            switch (node.Name)
            {
                case "anim":
                    sawAnim = true;
                    anim.ReadHeader(node);
                    break;
                case "markers":
                    anim.ReadMarkers(node);
                    break;
                case "bone":
                    anim.ReadBone(node);
                    break;
                case AnimEdits.NodeName:
                    if (anim.EditsLine > 0) anim.Warn(node, "a second `edits` section is ignored");
                    else
                    {
                        anim.EditsLine = node.Line;
                        anim.Edits = AnimEdits.Read(node, file, anim.Diagnostics);
                    }
                    break;
                case PosedNode:
                    if (node.ArgCount == 1) anim.Posed.Add((node.GetString(0), AnimEdits.Read(node, file, anim.Diagnostics)));
                    else anim.Warn(node, "`posed` without a name is ignored");
                    break;
                default:
                    anim.Warn(node, $"unknown node `{node.Name}` is ignored (expected anim, markers, bone or edits)");
                    break;
            }
        }
        if (!sawAnim) throw new KdlException(file, 1, 1, "a clip needs `anim fps=<frames per second> [end=<last frame>]`");
        if (anim.Additive != null && (anim.Additive.Length == 0 || anim.Bones.Count != 0 || anim.End == null))
            throw new KdlException(file, 1, 1, "an additive clip needs a preview base, an explicit end and edits only (no absolute bone keys)");
        return anim;
    }

    private void Warn(KdlNode node, string message) => Diagnostics.Add(new MeshDiagnostic(File, node.Line, node.Column, message));

    private void ReadHeader(KdlNode node)
    {
        var fps = node.Prop("fps") ?? throw node.Error("`anim` needs fps=<frames per second>");
        Fps = fps.AsFloat();
        if (!(Fps > 0) || !float.IsFinite(Fps)) throw node.Error("fps must be more than 0");
        if (node.Prop("end") is { } end)
        {
            End = end.AsFloat();
            if (!(End >= 0) || !float.IsFinite(End.Value)) throw node.Error("end must be a frame, 0 or more");
        }
        RootSpeed = node.PropFloat("root_speed", 0);
        if (!float.IsFinite(RootSpeed)) throw node.Error("root_speed must be finite");
        if (node.Prop("loop") is { } loop) Loop = loop.AsBool();
        if (node.Prop("travels") is { } travels) Travels = travels.AsBool();
        Additive = node.Prop("additive")?.AsString();
        if (node.Prop("direction") is { } direction)
            Direction = ParseDirection(direction.AsString()) ?? throw node.Error($"direction must be forward, back, left or right, not `{direction.AsString()}`");
        foreach (var prop in node.Props)
            if (prop.Name is not ("fps" or "end" or "root_speed" or "loop" or "travels" or "additive" or "direction"))
                Warn(node, $"anim property `{prop.Name}` is ignored (expected fps, end, root_speed, loop, travels or direction)");
    }

    private void ReadMarkers(KdlNode node)
    {
        foreach (var m in node.Children ?? [])
        {
            if (m.Name != "marker")
            {
                Warn(m, $"`{m.Name}` in markers is ignored (a marker is `marker name frame`)");
                continue;
            }
            if (m.ArgCount != 2) throw m.Error("a marker is `marker name frame`");
            Markers.Add(new AnimMarker(m.GetString(0), m.GetFloat(1)));
        }
    }

    private void ReadBone(KdlNode node)
    {
        var bone = new AnimBone { Name = node.GetString(0), Line = node.Line, Column = node.Column };
        if (FindBone(bone.Name) != null) Warn(node, $"bone `{bone.Name}` is given twice; its keys are merged");
        foreach (var k in node.Children ?? [])
        {
            switch (k.Name)
            {
                case "r":
                    bone.Rotation.Add(ReadKey(k, 3, "a rotation key is `r frame x y z` (degrees)"));
                    break;
                case "t":
                    bone.Translation.Add(ReadKey(k, 3, "a translation key is `t frame x y z` (metres)"));
                    break;
                case "s":
                    bone.Scale.Add(ReadKey(k, 1, "a scale key is `s frame k` (uniform)"));
                    break;
                default:
                    Warn(k, $"`{k.Name}` in a bone is ignored (keys are r, t or s)");
                    break;
            }
        }
        Order(node, bone.Rotation, "rotation");
        Order(node, bone.Translation, "translation");
        Order(node, bone.Scale, "scale");
        if (FindBone(bone.Name) is { } existing)
        {
            existing.Rotation.AddRange(bone.Rotation);
            existing.Translation.AddRange(bone.Translation);
            existing.Scale.AddRange(bone.Scale);
            Order(node, existing.Rotation, "rotation");
            Order(node, existing.Translation, "translation");
            Order(node, existing.Scale, "scale");
            return;
        }
        Bones.Add(bone);
    }

    private static AnimKey ReadKey(KdlNode k, int values, string usage)
    {
        if (k.ArgCount != values + 1) throw k.Error(usage);
        var frame = k.GetFloat(0);
        var value = values == 3 ? new Vector3(k.GetFloat(1), k.GetFloat(2), k.GetFloat(3)) : new Vector3(k.GetFloat(1), 0, 0);
        if (!float.IsFinite(frame) || !float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            throw k.Error("key values must be finite");
        return new AnimKey(frame, value);
    }

    // Keys by frame; a frame given twice keeps the later key.
    private void Order(KdlNode node, List<AnimKey> keys, string channel)
    {
        var sorted = true;
        for (var i = 1; i < keys.Count; i++)
            if (keys[i].Frame <= keys[i - 1].Frame) sorted = false;
        if (sorted) return;
        Warn(node, $"{channel} keys of `{node.GetString(0)}` are out of order or repeat a frame; sorted, the later kept");
        var byFrame = new SortedDictionary<float, AnimKey>();
        foreach (var key in keys) byFrame[key.Frame] = key;
        keys.Clear();
        keys.AddRange(byFrame.Values);
    }

    // ---- layers ----

    // A layer's text as a new file has it (the editor's first save of a layer): the header with
    // the base's fps (its edits' frames are the base's), then the edits.
    public static string LayerText(float fps, AnimEdits edits, string newLine = "\n")
    {
        var layer = new AnimFile { Fps = fps, NewLine = newLine, Edits = edits };
        return layer.Write();
    }

    // A variant's clip layered on its parent's (MeshFile "own clips", `clip <name> over=<parent
    // clip>`): the parent clip's keys, length, markers, root speed and loop flag, its edits as
    // BaseEdits, and the layer's edits on top (File: the layer's path, where its edits are
    // saved). layer null: none yet (an unsaved one, or its file missing: the caller says which).
    // A layer holds edits alone: keys of its own are an error (InvalidDataException at its first
    // bone, file(line,col)). Edit keys past the base's last frame are dropped (a warning), as a
    // paste drops them; a loop flag or another fps in the layer is a warning (the base's rule).
    public static AnimFile Layered(AnimFile baseClip, AnimFile? layer, string path, string name, string over)
    {
        if (layer is { Bones.Count: > 0 })
        {
            var first = layer.Bones[0];
            throw new InvalidDataException(new MeshDiagnostic(layer.File, first.Line, first.Column,
                $"clip `{name}` is a layer over `{over}` (edits only), but its file keys bone `{first.Name}`: a layer holds an `edits` section alone (make it a clip of its own by leaving out over=)").ToString());
        }
        var anim = new AnimFile
        {
            File = path,
            NewLine = layer?.NewLine ?? baseClip.NewLine,
            Fps = baseClip.Fps,
            End = baseClip.End,
            RootSpeed = baseClip.RootSpeed,
            Loop = baseClip.Loop,
            Travels = baseClip.Travels,
            Direction = baseClip.Direction,
            Additive = baseClip.Additive,
            Markers = baseClip.Markers,
            Bones = baseClip.Bones,
            BaseEdits = baseClip.Edits,
            Diagnostics = [.. baseClip.Diagnostics],
        };
        if (layer == null) return anim;
        anim.Diagnostics.AddRange(layer.Diagnostics);
        anim.EditsLine = layer.EditsLine;
        if (layer.Fps != baseClip.Fps)
            anim.Diagnostics.Add(new MeshDiagnostic(layer.File, 1, 1,
                $"layer `{name}` says fps={layer.Fps:0.###}, `{over}` has {baseClip.Fps:0.###}: its edits' frames are `{over}`'s"));
        if (layer.Loop != null)
            anim.Diagnostics.Add(new MeshDiagnostic(layer.File, 1, 1,
                $"layer `{name}` says loop={(layer.Loop == true ? "#true" : "#false")}, which is ignored: a layer loops as `{over}` does (its parent's flag)"));
        var last = MathF.Floor(anim.EndFrame);
        var dropped = 0;
        var bones = new List<AnimEditBone>();
        foreach (var bone in layer.Edits.Bones)
        {
            var rotation = bone.Rotation.Where(k => k.Frame <= last).ToArray();
            var translation = bone.Translation.Where(k => k.Frame <= last).ToArray();
            dropped += bone.Rotation.Length - rotation.Length + bone.Translation.Length - translation.Length;
            if (rotation.Length + translation.Length > 0) bones.Add(new AnimEditBone(bone.Name, rotation, translation));
        }
        if (dropped == 0) anim.Edits = layer.Edits;
        else
        {
            anim.Edits = new AnimEdits([.. bones]);
            anim.FileEdits = layer.Edits;
            anim.Diagnostics.Add(new MeshDiagnostic(layer.File, layer.EditsLine, 1,
                $"layer `{name}`: {dropped} edit key{(dropped == 1 ? "" : "s")} past `{over}`'s last frame {last:0} dropped"));
        }
        return anim;
    }

    // ---- sampling ----

    // The bone's pose relative to its rest at a frame: rotation, offset, uniform scale.
    public static (Quaternion Rotation, Vector3 Translation, float Scale) Sample(AnimBone bone, float frame)
    {
        var rotation = SampleRotation(bone.Rotation, frame);
        var translation = SampleLinear(bone.Translation, frame, Vector3.Zero);
        var scale = SampleLinear(bone.Scale, frame, Vector3.One).X;
        return (rotation, translation, scale);
    }

    private static (int A, int B, float T) Find(List<AnimKey> keys, float frame)
    {
        if (frame <= keys[0].Frame || keys.Count == 1) return (0, 0, 0);
        if (frame >= keys[^1].Frame) return (keys.Count - 1, keys.Count - 1, 0);
        int lo = 0, hi = keys.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (keys[mid].Frame <= frame) lo = mid; else hi = mid;
        }
        var span = keys[hi].Frame - keys[lo].Frame;
        return (lo, hi, span > 0 ? (frame - keys[lo].Frame) / span : 0);
    }

    private static Vector3 SampleLinear(List<AnimKey> keys, float frame, Vector3 rest)
    {
        if (keys.Count == 0) return rest;
        var (a, b, t) = Find(keys, frame);
        return t <= 0 ? keys[a].Value : Vector3.Lerp(keys[a].Value, keys[b].Value, t);
    }

    private static Quaternion SampleRotation(List<AnimKey> keys, float frame)
    {
        if (keys.Count == 0) return Quaternion.Identity;
        var (a, b, t) = Find(keys, frame);
        var qa = AnimMath.EulerXyz(keys[a].Value);
        if (t <= 0) return qa;
        var qb = AnimMath.EulerXyz(keys[b].Value);
        if (Quaternion.Dot(qa, qb) < 0) qb = -qb;
        return Quaternion.Normalize(Quaternion.Slerp(qa, qb, t));
    }

    // ---- writing ----

    public string Write()
    {
        var document = new KdlDocument { Version = FormatVersion, NewLine = NewLine };
        var header = document.Add(new KdlNode("anim"));
        header.SetProp("fps", Number(Fps));
        if (End is { } end) header.SetProp("end", Number(end));
        if (RootSpeed != 0) header.SetProp("root_speed", Number(RootSpeed));
        if (Loop is { } loop) header.SetProp("loop", KdlValue.FromBool(loop));
        if (Travels) header.SetProp("travels", KdlValue.FromBool(true));
        if (Additive != null) header.SetProp("additive", Additive);
        if (Direction is { } way) header.SetProp("direction", DirectionName(way));
        if (Markers.Count > 0)
        {
            var markers = document.Add(new KdlNode("markers") { Children = [] });
            foreach (var marker in Markers)
                markers.AddChild(new KdlNode("marker", KdlValue.FromString(marker.Name), Number(marker.Frame)));
        }
        foreach (var bone in Bones)
        {
            var b = document.Add(new KdlNode("bone", KdlValue.FromString(bone.Name)) { Children = [] });
            foreach (var key in bone.Rotation)
                b.AddChild(new KdlNode("r", Number(key.Frame), Number(key.Value.X), Number(key.Value.Y), Number(key.Value.Z)));
            foreach (var key in bone.Translation)
                b.AddChild(new KdlNode("t", Number(key.Frame), Number(key.Value.X), Number(key.Value.Y), Number(key.Value.Z)));
            foreach (var key in bone.Scale)
                b.AddChild(new KdlNode("s", Number(key.Frame), Number(key.Value.X)));
        }
        if (!Edits.IsEmpty) document.Add(Edits.Node());
        foreach (var (name, keys) in Posed) document.Add(keys.Fill(new KdlNode(PosedNode, KdlValue.FromString(name)) { Children = [] }));
        return KdlWriter.Write(document);
    }

    // A clip file's text with its `edits` section replaced by these (empty: taken out), every other
    // byte as it was: the section's lines (from its first to the line before the next top-level
    // node, or the end) give way to the new ones; a file without one gets them at its end.
    public static string WithEdits(string text, AnimEdits edits, string file = "")
    {
        var document = KdlDocument.Parse(text, file);
        var newLine = document.NewLine;
        var section = edits.IsEmpty ? "" : edits.Text(newLine);
        var at = document.Nodes.FindIndex(n => n.Name == AnimEdits.NodeName);
        if (at < 0)
        {
            if (section.Length == 0) return text;
            var separator = text.Length == 0 || text.EndsWith('\n') || text.EndsWith('\r') ? "" : newLine;
            return text + separator + section;
        }
        var start = LineOffset(text, document.Nodes[at].Line);
        var end = at + 1 < document.Nodes.Count ? LineOffset(text, document.Nodes[at + 1].Line) : text.Length;
        return string.Concat(text.AsSpan(0, start), section, text.AsSpan(end));
    }

    // A clip file's text with its header's `loop` set (the editor's loop button), every other byte
    // as it was: an existing `loop=#true|#false` on the `anim` line takes the new value, else
    // ` loop=#..` goes at the end of that line (where the converter writes it: after root_speed).
    // The header must sit on one line (the converter's and Write's form).
    public static string WithLoop(string text, bool loop, string file = "")
    {
        var document = KdlDocument.Parse(text, file);
        var header = document.Nodes.Find(n => n.Name == "anim") ?? throw new KdlException(file, 1, 1, "a clip needs `anim fps=<frames per second>`");
        var start = LineOffset(text, header.Line);
        var end = text.IndexOf('\n', start);
        if (end < 0) end = text.Length;
        if (end > start && text[end - 1] == '\r') end--;
        var line = text[start..end];
        var value = loop ? "#true" : "#false";
        var match = LoopProp.Match(line);
        string next;
        if (match.Success)
            next = string.Concat(line.AsSpan(0, match.Groups[1].Index), value, line.AsSpan(match.Groups[1].Index + match.Groups[1].Length));
        else
        {
            if (line.TrimEnd().EndsWith('\\') || line.Contains('{'))
                throw header.Error("the `anim` header must be on one line, without children, to set its loop");
            var content = line.IndexOf("//", StringComparison.Ordinal) is var comment and >= 0 ? comment : line.Length;
            var at = line.AsSpan(0, content).TrimEnd().Length;
            next = string.Concat(line.AsSpan(0, at), " loop=", value, line.AsSpan(at));
        }
        var result = string.Concat(text.AsSpan(0, start), next, text.AsSpan(end));
        if (Parse(result, file).Loop != loop) throw header.Error("the `anim` header's loop couldn't be set");
        return result;
    }

    // A clip file's text with its header's `root_speed` set (the editor's Ground row, its
    // Measure), every other byte as it was: an existing value is replaced (0: it goes), else
    // ` root_speed=..` goes at the end of the `anim` line. The header must sit on one line.
    public static string WithRootSpeed(string text, float speed, string file = "")
    {
        var result = WithHeaderNumber(text, "root_speed", speed, file);
        if (MathF.Abs(Parse(result, file).RootSpeed - speed) > 1e-4f) throw new KdlException(file, 1, 1, "the `anim` header's root_speed couldn't be set");
        return result;
    }

    public static AnimDirection? ParseDirection(string? text) => text?.ToLowerInvariant() switch
    {
        "forward" => AnimDirection.Forward,
        "back" => AnimDirection.Back,
        "left" => AnimDirection.Left,
        "right" => AnimDirection.Right,
        _ => null,
    };

    public static string DirectionName(AnimDirection direction) => direction switch
    {
        AnimDirection.Back => "back",
        AnimDirection.Left => "left",
        AnimDirection.Right => "right",
        _ => "forward",
    };

    // A clip file's text with its header's `direction` set (the editor's Ground row; null takes it
    // out), every other byte as it was. The header must sit on one line.
    public static string WithDirection(string text, AnimDirection? direction, string file = "")
    {
        var result = WithHeaderProp(text, "direction", @"[A-Za-z]+", direction is { } way ? DirectionName(way) : null, file);
        if (Parse(result, file).Direction != direction) throw new KdlException(file, 1, 1, "the `anim` header's direction couldn't be set");
        return result;
    }

    private static string WithHeaderNumber(string text, string name, float value, string file) =>
        WithHeaderProp(text, name, @"[-+0-9.eE]+", value == 0 ? null : value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), file);

    // The header's property `name` (its value matching valuePattern) set to value, or taken out
    // (null); a property not there goes at the end of the `anim` line.
    private static string WithHeaderProp(string text, string name, string valuePattern, string? value, string file)
    {
        var document = KdlDocument.Parse(text, file);
        var header = document.Nodes.Find(n => n.Name == "anim") ?? throw new KdlException(file, 1, 1, "a clip needs `anim fps=<frames per second>`");
        var start = LineOffset(text, header.Line);
        var end = text.IndexOf('\n', start);
        if (end < 0) end = text.Length;
        if (end > start && text[end - 1] == '\r') end--;
        var line = text[start..end];
        var prop = new System.Text.RegularExpressions.Regex($@"(\s*)(?<![\w-]){name}\s*=\s*({valuePattern})(?![\w.-])", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var match = prop.Match(line);
        var number = value ?? "";
        string next;
        if (match.Success)
            next = value == null
                ? string.Concat(line.AsSpan(0, match.Index), line.AsSpan(match.Index + match.Length))
                : string.Concat(line.AsSpan(0, match.Groups[2].Index), number, line.AsSpan(match.Groups[2].Index + match.Groups[2].Length));
        else
        {
            if (value == null) return text;
            if (line.TrimEnd().EndsWith('\\') || line.Contains('{'))
                throw header.Error($"the `anim` header must be on one line, without children, to set its {name}");
            var content = line.IndexOf("//", StringComparison.Ordinal) is var comment and >= 0 ? comment : line.Length;
            var at = line.AsSpan(0, content).TrimEnd().Length;
            next = line[..at] + " " + name + "=" + number + line[at..];
        }
        return string.Concat(text.AsSpan(0, start), next, text.AsSpan(end));
    }

    private static readonly System.Text.RegularExpressions.Regex LoopProp =
        new(@"(?<![\w-])loop\s*=\s*(#true|#false)(?![\w-])", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Where a line (from 1) starts in the text.
    private static int LineOffset(string text, int line)
    {
        var offset = 0;
        for (var l = 1; l < line && offset < text.Length; l++)
        {
            var next = text.IndexOf('\n', offset);
            if (next < 0) return text.Length;
            offset = next + 1;
        }
        return offset;
    }

    private static KdlValue Number(float value) => KdlValue.FromNumber(value == 0 ? 0f : value);
}
