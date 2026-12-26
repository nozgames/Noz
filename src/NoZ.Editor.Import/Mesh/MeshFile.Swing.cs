//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What swings on a rigged mesh, and by which numbers (docs/MeshFormat.md, "Swing"): the bodies its cloth and hair stay out of,
//  then a row for each bone, or for all whose name begins so.
//
//      swing {
//          body thigh_l LeftUpLeg radius=0.085 { from 0 -0.05 0; to 0 -0.38 0 }
//          body arm_l LeftArm radius=0.05 pushes=#true { to 0.2 0 0 }
//          bone Swing_Tail_1 rate=1.2 damp=0.4 most=30
//          bone Swing_Tail* rate=1.6 damp=0.4 weight=0.7 follows=0.28 most=70 thick=0.03 past="thigh_l thigh_r" firm=#true
//          bone Jaw rate=4 damp=0.7 most=20 { hinge 1 0 0 }
//      }
//
//  The first row that fits a bone is the bone's. A variant's own rows come before its parent's, one of the same name instead of
//  it; so do its bodies. Nothing in it is passed over: a word it doesn't know is an error here, a name that is nothing in the mesh
//  one at import (RigImporter.BuildSwing), since a misspelt body is a cloth that goes through a leg.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshSwingBody
{
    public string Name = "";
    public string Bone = "";
    public Vector3 From, To;                // m from the bone's head, along the mesh's axes at rest
    public float Radius;
    public bool Pushes;
    public string? File;                    // that it is written in when not the mesh's own (a parent's)
    public int Line, Column;

    public MeshSwingBody Clone() => (MeshSwingBody)MemberwiseClone();
}

public sealed class MeshSwingBone
{
    public string Bone = "";                // a bone's name, or how it begins and a *
    public float Rate, Damp, Most;          // Most: degrees
    public float Weight, Follows = 1f, Thick;
    public const float LeastFollows = -1f;  // under 0 it goes ahead of the body: no further than the body itself moves
    public string[] Past = [];              // bodies by name
    public bool Firm;
    public Vector3 Drawn;                   // degrees
    public Vector3 Hinge;                   // 0: none
    public string? File;
    public int Line, Column;

    public bool Fits(string bone) => Bone.EndsWith('*') ? bone.StartsWith(Bone[..^1], StringComparison.Ordinal) : bone == Bone;
    public MeshSwingBone Clone() => (MeshSwingBone)MemberwiseClone();
}

// Never changed in place (shared by the copies).
public sealed class MeshSwing
{
    public List<MeshSwingBody> Bodies = [];
    public List<MeshSwingBone> Bones = [];
    public int Line, Column;

    public bool IsEmpty => Bodies.Count == 0 && Bones.Count == 0;
}

public sealed partial class MeshFile
{
    // Null: the file has no `swing` node. A resolved variant's: its parent's with its own (OwnSwing) before it.
    public MeshSwing? Swing;
    // A variant's own block, as written.
    public MeshSwing? SwingOverrides;

    // The one the file writes.
    public MeshSwing? OwnSwing => Parent != null ? SwingOverrides : Swing;

    // The same mesh with another block of its own (null: none).
    public MeshFile WithSwing(MeshSwing? swing)
    {
        var mesh = Copy();
        if (Parent == null) mesh.Swing = swing;
        else
        {
            mesh.SwingOverrides = swing;
            if (ParentMesh != null) mesh.Swing = MergeSwing(ParentMesh, swing);
        }
        return mesh;
    }

    private static MeshSwing? MergeSwing(MeshFile parent, MeshSwing? own)
    {
        if (parent.Swing is not { } theirs) return own;
        var bodies = theirs.Bodies.Select(b => own?.Bodies.Find(o => o.Name == b.Name) ?? From(b.Clone())).ToList();
        if (own != null) bodies.AddRange(own.Bodies.Where(o => !theirs.Bodies.Exists(b => b.Name == o.Name)));
        return new MeshSwing
        {
            Line = own?.Line ?? 0,
            Column = own?.Column ?? 0,
            Bodies = bodies,
            Bones = [.. own?.Bones ?? [], .. theirs.Bones.Where(b => own?.Bones.Exists(o => o.Bone == b.Bone) != true).Select(b => { var c = b.Clone(); c.File ??= parent.File; return c; })],
        };

        MeshSwingBody From(MeshSwingBody body) { body.File ??= parent.File; return body; }
    }

    // ---- reading ----

    private void ReadSwing(KdlNode node)
    {
        if (Swing != null) throw node.Error("a second `swing` node: a mesh has one");
        var swing = new MeshSwing { Line = node.Line, Column = node.Column };
        foreach (var row in node.Children ?? [])
            switch (row.Name)
            {
                case "body":
                    var body = ReadSwingBody(row);
                    if (swing.Bodies.Exists(b => b.Name == body.Name)) throw row.Error($"swing body `{body.Name}` is there twice");
                    swing.Bodies.Add(body);
                    break;
                case "bone":
                    var bone = ReadSwingBone(row);
                    if (swing.Bones.Exists(b => b.Bone == bone.Bone)) throw row.Error($"swing bone `{bone.Bone}` is there twice");
                    swing.Bones.Add(bone);
                    break;
                default:
                    throw row.Error($"`{row.Name}` in swing: expected `body name bone radius=r` or `bone name rate=r damp=d most=degrees`");
            }
        Swing = swing;
    }

    private static MeshSwingBody ReadSwingBody(KdlNode node)
    {
        if (node.ArgCount != 2) throw node.Error("a swing body is `body name bone radius=r { from x y z; to x y z }`");
        var body = new MeshSwingBody { Name = node.GetString(0), Bone = node.GetString(1), Line = node.Line, Column = node.Column };
        if (body.Name.Length == 0 || body.Name.Contains(' ')) throw node.Error("a swing body's name is one word, which `past=` says");
        foreach (var prop in node.Props)
            switch (prop.Name)
            {
                case "radius": body.Radius = Finite(node, prop.Value.AsFloat()); break;
                case "pushes": body.Pushes = prop.Value.AsBool(); break;
                default: throw node.Error($"swing body `{body.Name}`: no `{prop.Name}=` (expected radius or pushes)");
            }
        if (!(body.Radius > 0f)) throw node.Error($"swing body `{body.Name}` needs radius= above 0, in metres");
        var to = false;
        foreach (var child in node.Children ?? [])
            switch (child.Name)
            {
                case "from": body.From = ReadVector(child, "a swing body's beginning is `from x y z`, metres from its bone's head along the mesh's axes"); break;
                case "to": (body.To, to) = (ReadVector(child, "a swing body's end is `to x y z`, metres from its bone's head along the mesh's axes"), true); break;
                default: throw child.Error($"`{child.Name}` in swing body `{body.Name}`: expected from or to");
            }
        if (!to) body.To = body.From;       // a ball
        return body;
    }

    private static MeshSwingBone ReadSwingBone(KdlNode node)
    {
        if (node.ArgCount != 1) throw node.Error("a swing bone is `bone name rate=r damp=d most=degrees`, the name a bone's or how it begins and a *");
        var bone = new MeshSwingBone { Bone = node.GetString(0), Line = node.Line, Column = node.Column };
        if (bone.Bone.IndexOf('*') is >= 0 and var star && (star == 0 || star != bone.Bone.Length - 1)) throw node.Error($"swing bone `{bone.Bone}`: a * stands at the end of a name, after how it begins");
        foreach (var prop in node.Props)
            switch (prop.Name)
            {
                case "rate": bone.Rate = Number(); break;
                case "damp": bone.Damp = Number(); break;
                case "weight": bone.Weight = Number(); break;
                case "follows":
                    bone.Follows = Finite(node, prop.Value.AsFloat());
                    if (bone.Follows < MeshSwingBone.LeastFollows) throw node.Error($"swing bone `{bone.Bone}`: follows= goes down to {MeshSwingBone.LeastFollows:0}: under 0 it goes ahead of the body, as far as that moves at the most");
                    break;
                case "most": bone.Most = Number(); break;
                case "thick": bone.Thick = Number(); break;
                case "firm": bone.Firm = prop.Value.AsBool(); break;
                case "past": bone.Past = prop.Value.AsString().Split(' ', StringSplitOptions.RemoveEmptyEntries); break;
                default: throw node.Error($"swing bone `{bone.Bone}`: no `{prop.Name}=` (expected rate, damp, weight, follows, most, thick, past or firm)");

                float Number() => Finite(node, prop.Value.AsFloat()) is >= 0f and var its ? its : throw node.Error($"swing bone `{bone.Bone}`: {prop.Name}= can't be below 0");
            }
        if (!(bone.Rate > 0f)) throw node.Error($"swing bone `{bone.Bone}` needs rate= above 0: how often it swings to and fro in a second");
        if (node.Prop("damp") == null) throw node.Error($"swing bone `{bone.Bone}` needs damp=: 0 swings on for ever, 1 comes back without passing its rest");
        if (bone.Most is not (> 0f and <= 180f)) throw node.Error($"swing bone `{bone.Bone}` needs most= above 0 and up to 180: the degrees it may turn off its rest");
        foreach (var child in node.Children ?? [])
            switch (child.Name)
            {
                case "drawn": bone.Drawn = ReadVector(child, "how far a bone's rest turns when it is drawn is `drawn x y z`, in degrees"); break;
                case "hinge":
                    bone.Hinge = ReadVector(child, "a swing bone's hinge is `hinge x y z`, the way its axis goes in the mesh at rest");
                    if (!(bone.Hinge.Length() > 1e-6f)) throw child.Error($"swing bone `{bone.Bone}`: its hinge is zero");
                    break;
                default: throw child.Error($"`{child.Name}` in swing bone `{bone.Bone}`: expected hinge or drawn");
            }
        return bone;
    }

    // ---- writing ----

    private void WriteSwing(KdlDocument document) => WriteSwing(document, OwnSwing);

    // The block alone, as Write writes it ("" for none).
    public static string SwingText(MeshSwing? swing)
    {
        if (swing is not { IsEmpty: false }) return "";
        var document = new KdlDocument();
        WriteSwing(document, swing);
        return KdlWriter.Write(document);
    }

    private static void WriteSwing(KdlDocument document, MeshSwing? own)
    {
        if (own is not { IsEmpty: false }) return;
        var swing = document.Add(new KdlNode("swing") { Children = [] });
        foreach (var body in own.Bodies)
        {
            var row = new KdlNode("body", KdlValue.FromString(body.Name), KdlValue.FromString(body.Bone));
            row.SetProp("radius", Number(body.Radius));
            if (body.Pushes) row.SetProp("pushes", KdlValue.FromBool(true));
            if (body.From != Vector3.Zero) row.AddChild(Vector("from", body.From));
            if (body.To != body.From) row.AddChild(Vector("to", body.To));
            if (row.Children != null) row.InlineChildren = true;
            swing.AddChild(row);
        }
        foreach (var bone in own.Bones)
        {
            var row = new KdlNode("bone", KdlValue.FromString(bone.Bone));
            row.SetProp("rate", Number(bone.Rate));
            row.SetProp("damp", Number(bone.Damp));
            if (bone.Weight != 0f) row.SetProp("weight", Number(bone.Weight));
            if (bone.Follows != 1f) row.SetProp("follows", Number(bone.Follows));
            row.SetProp("most", Number(bone.Most));
            if (bone.Thick != 0f) row.SetProp("thick", Number(bone.Thick));
            if (bone.Past.Length > 0) row.SetProp("past", KdlValue.FromQuotedString(string.Join(' ', bone.Past)));
            if (bone.Firm) row.SetProp("firm", KdlValue.FromBool(true));
            if (bone.Hinge != Vector3.Zero) row.AddChild(Vector("hinge", bone.Hinge));
            if (bone.Drawn != Vector3.Zero) row.AddChild(Vector("drawn", bone.Drawn));
            if (row.Children != null) row.InlineChildren = true;
            swing.AddChild(row);
        }

        static KdlNode Vector(string name, Vector3 v) => new(name, Number(v.X), Number(v.Y), Number(v.Z));
    }
}
