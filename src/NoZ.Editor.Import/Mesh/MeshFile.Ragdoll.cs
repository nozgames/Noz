//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The ragdoll of a rigged native `.mesh` (docs/MeshFormat.md, "Ragdoll"): which bones carry
//  a physical body, each a capsule with a mass, and how each body is jointed to its parent body.
//  Optional; a mesh without a `ragdoll` node has none (a game falls back to its own default).
//
//      ragdoll {
//          body mixamorig:Hips { radius 0.08; length 0.1828; mass 7 }
//          body mixamorig:Spine1 { radius 0.08 0.0467; length 0.1573; offset 0 0.0564 0; mass 8; ball swing=25 min=-45 max=37 }
//          body mixamorig:LeftLeg { radius 0.0433 0.0333; mass 1.4; hinge 0.376 0.12 0.919 min=-9.2 max=99.4 }
//      }
//
//  A body is on a bone, by name. Its capsule starts at `offset` (the bone's frame; default its
//  head) and runs `length` along the bone's Y axis (default the bone's length), `radius` at the
//  start and, when a second value is given, another at the end (a tapered capsule). `mass` is in
//  kg. Lengths are the .mesh's model units (metres), as the bones'. A body's parent body is the
//  body on its nearest ancestor bone; a bone without a body follows that same nearest body.
//  `ball [x y z] swing=s min=a max=b` and `hinge x y z min=a max=b` join a body to its parent:
//  degrees, measured from the rest pose, the axis in the body's bone frame at rest (the ball's
//  cone axis, default the bone's Y; the hinge axis); min/max are the twist about the bone's Y
//  for a ball, the turn about the axis for a hinge. No joint: a free ball.
//
//  Parse keeps what the file says and writes it back as read. RigImporter.BuildRagdoll
//  resolves the bones and reports what is wrong: errors (nothing imports) for an unknown bone, a
//  bone with two bodies, a radius or mass not above 0, min above max, a zero axis; warnings for a
//  body that moves no deform bone and a joint on a body that has no parent body.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshJointType : byte { None, Ball, Hinge }

public sealed class MeshRagdollBody
{
    public string Bone = "";
    public float Radius;
    public float? EndRadius;                // null: Radius at both ends
    public float? Length;                   // null: the bone's length
    public Vector3 Offset;                  // the capsule's start, in the bone's frame
    public float Mass;                      // kg
    public MeshJointType Joint;       // None: a free ball (or a root body)
    public Vector3? Axis;                   // ball: the cone axis (null: the bone's Y); hinge: the axis
    public float? Swing;                    // ball, degrees (null: 180)
    public float? Min;                      // degrees (null: -180)
    public float? Max;                      // degrees (null: 180)
    public int Line;
    public int Column;
    public int JointLine;
    public int JointColumn;
    // The .mesh the body was read from when it isn't the mesh's own (a variant's inherited
    // bodies are its parent's): errors name that file. Null: the mesh's.
    public string? File;

    // A copy to change (a body in a ragdoll is never changed in place: undo snapshots share it).
    public MeshRagdollBody Clone() => (MeshRagdollBody)MemberwiseClone();

    // The same values (what the file would say), positions in the file aside.
    public bool SameAs(MeshRagdollBody other) =>
        Bone == other.Bone && Radius == other.Radius && EndRadius == other.EndRadius && Length == other.Length &&
        Offset == other.Offset && Mass == other.Mass && Joint == other.Joint && Axis == other.Axis &&
        Swing == other.Swing && Min == other.Min && Max == other.Max;
}

public sealed class MeshRagdoll
{
    public List<MeshRagdollBody> Bodies = [];
    public int Line;
    public int Column;

    public MeshRagdollBody? FindBody(string bone)
    {
        foreach (var body in Bodies)
            if (body.Bone == bone)
                return body;
        return null;
    }

    public float TotalMass
    {
        get
        {
            var total = 0f;
            foreach (var body in Bodies) total += body.Mass;
            return total;
        }
    }

    // Edits make a new ragdoll (the editor's undo snapshots share the old one): the bodies list
    // is new, the bodies not given are shared.

    // `body` in place of the body on its bone, or added at the end.
    public MeshRagdoll WithBody(MeshRagdollBody body)
    {
        var next = new MeshRagdoll { Line = Line, Column = Column, Bodies = [.. Bodies] };
        var at = next.Bodies.FindIndex(b => b.Bone == body.Bone);
        if (at >= 0) next.Bodies[at] = body;
        else next.Bodies.Add(body);
        return next;
    }

    public MeshRagdoll WithoutBody(string bone) =>
        new() { Line = Line, Column = Column, Bodies = Bodies.Where(b => b.Bone != bone).ToList() };

    // The same bodies and values, in the same order.
    public static bool Same(MeshRagdoll? a, MeshRagdoll? b)
    {
        if (ReferenceEquals(a, b)) return true;
        var ac = a?.Bodies.Count ?? 0;
        var bc = b?.Bodies.Count ?? 0;
        if (ac != bc) return false;
        for (var i = 0; i < ac; i++)
            if (!a!.Bodies[i].SameAs(b!.Bodies[i])) return false;
        return true;
    }
}

public sealed partial class MeshFile
{
    // Null: the file has no `ragdoll` node. Never changed in place (shared by the copies).
    public MeshRagdoll? Ragdoll;

    // ---- reading ----

    private void ReadRagdoll(KdlNode node)
    {
        if (Ragdoll != null)
        {
            Warn(node, "a second `ragdoll` node is ignored");
            return;
        }
        var ragdoll = new MeshRagdoll { Line = node.Line, Column = node.Column };
        foreach (var b in node.Children ?? [])
        {
            if (b.Name != "body")
            {
                Warn(b, $"`{b.Name}` in ragdoll is ignored (expected `body bone {{ radius r; mass m }}`)");
                continue;
            }
            if (b.ArgCount != 1) throw b.Error("a body is `body bone { radius r; mass m }`, on one bone");
            var body = new MeshRagdollBody { Bone = b.GetString(0), Line = b.Line, Column = b.Column };
            foreach (var prop in b.Props)
                Warn(b, $"body property `{prop.Name}` is ignored (a body's values are children: radius, length, offset, mass, ball, hinge)");
            var radius = b.Child("radius") ?? throw b.Error($"body `{body.Bone}` needs `radius r` (or `radius start end`)");
            if (radius.ArgCount is not (1 or 2)) throw radius.Error("a body radius is `radius r` or `radius start end`");
            body.Radius = Finite(radius, radius.GetFloat(0));
            if (radius.ArgCount == 2) body.EndRadius = Finite(radius, radius.GetFloat(1));
            var mass = b.Child("mass") ?? throw b.Error($"body `{body.Bone}` needs `mass kg`");
            if (mass.ArgCount != 1) throw mass.Error("a body mass is `mass kg`");
            body.Mass = Finite(mass, mass.GetFloat(0));
            if (b.Child("length") is { } length)
            {
                if (length.ArgCount != 1) throw length.Error("a body length is `length l`");
                body.Length = Finite(length, length.GetFloat(0));
            }
            if (b.Child("offset") is { } offset)
                body.Offset = ReadVector(offset, "a body offset is `offset x y z`, in the bone's frame");
            foreach (var child in b.Children ?? [])
            {
                switch (child.Name)
                {
                    case "radius" or "mass" or "length" or "offset":
                        break;
                    case "ball" or "hinge":
                        if (body.Joint != MeshJointType.None)
                        {
                            Warn(child, $"body `{body.Bone}` has a second joint; `{child.Name}` is ignored");
                            break;
                        }
                        ReadJoint(child, body);
                        break;
                    default:
                        Warn(child, $"`{child.Name}` in a body is ignored (expected radius, length, offset, mass, ball or hinge)");
                        break;
                }
            }
            ragdoll.Bodies.Add(body);
        }
        Ragdoll = ragdoll;
    }

    private void ReadJoint(KdlNode node, MeshRagdollBody body)
    {
        var hinge = node.Name == "hinge";
        body.Joint = hinge ? MeshJointType.Hinge : MeshJointType.Ball;
        body.JointLine = node.Line;
        body.JointColumn = node.Column;
        if (hinge && node.ArgCount != 3) throw node.Error("a hinge is `hinge x y z min=a max=b`, its axis in the bone's frame");
        if (!hinge && node.ArgCount is not (0 or 3)) throw node.Error("a ball is `ball [x y z] swing=s min=a max=b` (the optional cone axis in the bone's frame)");
        if (node.ArgCount == 3) body.Axis = ReadVector(node, "an axis is x y z");
        foreach (var prop in node.Props)
        {
            switch (prop.Name)
            {
                case "swing" when !hinge:
                    body.Swing = Finite(node, prop.Value.AsFloat());
                    break;
                case "min":
                    body.Min = Finite(node, prop.Value.AsFloat());
                    break;
                case "max":
                    body.Max = Finite(node, prop.Value.AsFloat());
                    break;
                default:
                    Warn(node, $"{node.Name} property `{prop.Name}` is ignored (expected {(hinge ? "min or max" : "swing, min or max")})");
                    break;
            }
        }
    }

    private static float Finite(KdlNode node, float value) =>
        float.IsFinite(value) ? value : throw node.Error("the value must be finite");

    // The same mesh with another ragdoll (null: none): a new MeshFile sharing everything else.
    // A resolved variant takes the whole ragdoll it should have (an edit of the merged one) and
    // keeps it as overrides (MeshFile.Variant.cs, WithMergedRagdoll).
    public MeshFile WithRagdoll(MeshRagdoll? ragdoll)
    {
        if (IsResolvedVariant) return WithMergedRagdoll(ragdoll);
        var mesh = Copy();
        mesh.Ragdoll = ragdoll;
        return mesh;
    }

    // Everything but the ragdoll is the other's (the same lists: no edit but the ragdoll's). A
    // kit owns no surface: its items and palette are all there is to compare.
    public bool SameButRagdoll(MeshFile other) => ReferenceEquals(Props, other.Props) && SameButRagdollAndProps(other);

    // A variant's (or a kit's) own file but its ragdoll overrides, props, effects and own clips is
    // the other's: what a save of those edits rewrites as blocks (the rig is the parent's, never
    // written).
    public bool SameButVariantBlocks(MeshFile other) =>
        Parent != null && Parent == other.Parent && ReferenceEquals(OwnSwing, other.OwnSwing) && (Items != null || other.Items != null
            ? ReferenceEquals(Items, other.Items) && Palette == other.Palette && NewLine == other.NewLine
            : Palette == other.Palette && NewLine == other.NewLine && ReferenceEquals(Vertices, other.Vertices) &&
              ReferenceEquals(Groups, other.Groups) && ReferenceEquals(SharpEdges, other.SharpEdges) && ReferenceEquals(Weights, other.Weights));

    private bool SameButRagdollAndProps(MeshFile other) =>
        !ReferenceEquals(OwnSwing, other.OwnSwing) ? false :
        Items != null || other.Items != null ? ReferenceEquals(Items, other.Items) && Palette == other.Palette && NewLine == other.NewLine :
        Palette == other.Palette && NewLine == other.NewLine && ReferenceEquals(Vertices, other.Vertices) &&
        ReferenceEquals(Groups, other.Groups) && ReferenceEquals(SharpEdges, other.SharpEdges) &&
        ReferenceEquals(Sockets, other.Sockets) && ReferenceEquals(Cameras, other.Cameras) && ReferenceEquals(Bones, other.Bones) &&
        ReferenceEquals(Weights, other.Weights) && ReferenceEquals(Clips, other.Clips);

    // ---- writing ----

    // The `ragdoll` block alone, as Write writes it ("" for none or no bodies).
    public static string RagdollText(MeshRagdoll? ragdoll, string newLine = "\n")
    {
        if (ragdoll is not { Bodies.Count: > 0 }) return "";
        var document = new KdlDocument { NewLine = newLine };
        WriteRagdoll(document, ragdoll);
        return KdlWriter.Write(document);
    }

    // A .mesh file's text with only its ragdoll block changed (the editor's save of a ragdoll
    // edit): the block's lines replaced, removed (no bodies), or put in before the geometry
    // (`vertices`; a kit's `items`) when the file had none. Every other byte stays as it was, comments too.
    public static string WithRagdollText(string text, MeshRagdoll? ragdoll, string file = "")
    {
        var document = KdlDocument.Parse(text, file);
        var block = RagdollText(ragdoll, document.NewLine);
        var at = document.Nodes.FindIndex(n => n.Name == "ragdoll");
        if (at >= 0)
        {
            var start = LineOffset(text, document.Nodes[at].Line);
            return string.Concat(text.AsSpan(0, start), block, text.AsSpan(NodeEnd(text, start)));
        }
        if (block.Length == 0) return text;
        var before = document.Nodes.FindIndex(n => n.Name is "items" or "vertices" or "faces" or "edges" or "sockets");
        if (before >= 0)
        {
            var offset = LineOffset(text, document.Nodes[before].Line);
            return string.Concat(text.AsSpan(0, offset), block, text.AsSpan(offset));
        }
        var separator = text.Length == 0 || text.EndsWith('\n') ? "" : document.NewLine;
        return text + separator + block;
    }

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

    // Past the line on which the node starting at `start` ends: its braces closed (outside
    // strings and comments), then the end of that line.
    private static int NodeEnd(string text, int start)
    {
        var depth = 0;
        var i = start;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                    if (text[i] == '\\') i++;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
                continue;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 2;
                continue;
            }
            else if (c == '{') depth++;
            else if (c == '}') depth--;
            else if (c == '\n' && depth <= 0) return i + 1;
            i++;
        }
        return text.Length;
    }

    private void WriteRagdoll(KdlDocument document)
    {
        if (OwnRagdoll is not { } ragdoll) return;
        WriteRagdoll(document, ragdoll);
    }

    private static void WriteRagdoll(KdlDocument document, MeshRagdoll source)
    {
        var ragdoll = document.Add(new KdlNode("ragdoll") { Children = [] });
        foreach (var body in source.Bodies)
        {
            var b = new KdlNode("body", KdlValue.FromString(body.Bone)) { InlineChildren = true };
            var radius = new KdlNode("radius", Number(body.Radius));
            if (body.EndRadius is { } end) radius.AddArg(Number(end));
            b.AddChild(radius);
            if (body.Length is { } length) b.AddChild(new KdlNode("length", Number(length)));
            if (body.Offset != Vector3.Zero)
                b.AddChild(new KdlNode("offset", Number(body.Offset.X), Number(body.Offset.Y), Number(body.Offset.Z)));
            b.AddChild(new KdlNode("mass", Number(body.Mass)));
            if (body.Joint != MeshJointType.None)
            {
                var joint = new KdlNode(body.Joint == MeshJointType.Hinge ? "hinge" : "ball");
                if (body.Axis is { } axis)
                    joint.AddArg(Number(axis.X)).AddArg(Number(axis.Y)).AddArg(Number(axis.Z));
                if (body.Swing is { } swing && body.Joint == MeshJointType.Ball) joint.SetProp("swing", Number(swing));
                if (body.Min is { } min) joint.SetProp("min", Number(min));
                if (body.Max is { } max) joint.SetProp("max", Number(max));
                b.AddChild(joint);
            }
            ragdoll.AddChild(b);
        }
    }
}
