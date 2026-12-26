//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The numbers of what swings (the mesh's `swing`, docs/MeshFormat.md): a row of it, or a body it stays out of, made or changed.
//
//      swing body thigh_l on=LeftUpLeg from=0,-0.05,0 to=0,-0.38,0 radius=0.085 [pushes=on] [both=on]
//      swing bone Swing_Tail* rate=1.6 damp=0.4 most=70 [weight=] [follows=] [thick=] [past=+thigh_l,-arm_l] [firm=on] [both=on]
//      delete swing Swing_Tail*,thigh_l
//
//  What isn't named stays as it is. In a mesh with a parent a row of the parent's is copied into the file's own and changed there.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // What the mesh had with its parent's, before any step; null: it has no parent, or that says nothing.
    public MeshSwing? Swings;

    private MeshSwing OwnSwing => Mesh.OwnSwing is { } own ? new MeshSwing { Line = own.Line, Column = own.Column, Bodies = [.. own.Bodies], Bones = [.. own.Bones] } : new MeshSwing();

    private void Swing(Words words)
    {
        if (Bones.Count == 0) throw new ArtException($"`{words.Text}`: it has no bones, so nothing of it swings");
        if (words.What is not ["body" or "bone", _]) throw new ArtException($"`{words.Text}`: swing body <name> on=<bone> radius=, or swing bone <name or Name*> rate= damp= most=");
        var own = OwnSwing;
        var (kind, name) = (words.What[0], words.What[1]);
        string[] theirs = kind == "body" ? ["on", "from", "to", "radius", "pushes", "both"] : ["rate", "damp", "weight", "follows", "most", "thick", "past", "firm", "hinge", "drawn", "both"];
        if (words.Options.Keys.Where(o => !theirs.Contains(o, StringComparer.OrdinalIgnoreCase)).ToArray() is { Length: > 0 } other) throw new ArtException($"`{words.Text}`: a {kind} has no {string.Join(", ", other)}, it takes {string.Join(", ", theirs)}");
        if (kind == "body") Body(name, false);
        else Row(name, false);
        if (words.On("both"))
        {
            var star = name.EndsWith('*');
            var twin = BoneSides.Named(star ? name[..^1] : name) ?? throw new ArtException($"`{words.Text}`: with both=on its name says the side, thigh_l, and thigh_r is made too");
            if (kind == "body") Body(twin, true);
            else Row(star ? twin + "*" : twin, true);
        }
        Mesh = Mesh.WithSwing(own);

        void Body(string name, bool twin)
        {
            var known = own.Bodies.Find(b => b.Name == name) ?? Swings?.Bodies.Find(b => b.Name == name);
            var body = known?.Clone() ?? new MeshSwingBody { Name = name };
            body.File = null;
            if (words["on"] is { } on) body.Bone = Given(words, on)[0].Bone is var bone && twin ? Opposite(bone) : bone;
            if (body.Bone.Length == 0) throw new ArtException($"`{words.Text}`: there is no swing body {name} yet: on=<bone>, radius= and where it ends, to=x,y,z from the bone's head");
            var ball = body.To == body.From;
            if (words.Place("from") is { } from) body.From = Side(from);
            if (words.Place("to") is { } to) body.To = Side(to);
            else if (ball) body.To = body.From;
            if (words.Number("radius") is { } radius) body.Radius = radius;
            if (body.Radius is not (> 0f and < 10f)) throw new ArtException($"`{words.Text}`: radius= is in metres, above 0");
            if (words["pushes"] != null) body.Pushes = words.On("pushes");
            if (own.Bodies.FindIndex(b => b.Name == name) is >= 0 and var at) own.Bodies[at] = body;
            else own.Bodies.Add(body);
            Said.Add(FormattableString.Invariant($"swing body {name} {(known == null ? "on" : "changed, on")} {MeshWhole.LastOf(body.Bone)}, {Vector3.Distance(body.From, body.To) * 100f:0.#} cm long, radius {body.Radius * 100f:0.#} cm")
                + (Rows().Any(r => r.Past.Contains(name)) ? "" : $"; no row stays out of it yet: swing bone <name> past=+{name}"));

            Vector3 Side(Vector3 p) => twin ? p with { X = -p.X } : p;
        }

        void Row(string name, bool twin)
        {
            var known = own.Bones.Find(b => b.Bone == name) ?? Swings?.Bones.Find(b => b.Bone == name);
            var row = known?.Clone() ?? new MeshSwingBone { Bone = name };
            row.File = null;
            if (!Bones.Exists(b => row.Fits(b.Name)))
            {
                // Said without what stands before a colon.
                if (Bones.Find(b => MeshWhole.Fits(MeshWhole.LastOf(b.Name), name)) is { } whole && whole.Name.IndexOf(':') is > 0 and var colon) throw new ArtException($"`{words.Text}`: no bone `{name}`; whole it is {whole.Name[..(colon + 1)]}{name}");
                throw new ArtException($"`{words.Text}`: no bone `{name}`: {Look.Few([.. Bones.Select(b => b.Name).Where(b => !Skin.IsPerson(b)).DefaultIfEmpty("it has none beside a body's")], 20)}");
            }
            row.Rate = Number("rate", row.Rate);
            row.Damp = Number("damp", known == null && words["damp"] == null ? 0.4f : row.Damp);
            row.Weight = Number("weight", row.Weight);
            row.Follows = words.Number("follows") ?? row.Follows;
            if (row.Follows < MeshSwingBone.LeastFollows) throw new ArtException($"`{words.Text}`: follows= goes down to {MeshSwingBone.LeastFollows:0}: under 0 it goes ahead of the body, a jaw that shuts in a leap");
            row.Most = Number("most", row.Most);
            row.Thick = Number("thick", row.Thick);
            if (!(row.Rate > 0f) || row.Most is not (> 0f and <= 180f)) throw new ArtException($"`{words.Text}`: a row needs rate=, its swings to and fro a second, and most=, the degrees it turns at the most, up to 180");
            if (words["firm"] != null) row.Firm = words.On("firm");
            if (words.Place("hinge") is { } hinge) row.Hinge = twin ? hinge with { Y = -hinge.Y, Z = -hinge.Z } : hinge;
            if (words.Place("drawn") is { } drawn) row.Drawn = drawn;
            if (words["past"] is { } past)
            {
                var named = past.Split(',', StringSplitOptions.RemoveEmptyEntries);
                var each = named.All(n => n[0] is '+' or '-');
                var its = each ? row.Past.ToList() : [];
                foreach (var one in past == "none" ? [] : named)
                {
                    var body = one.TrimStart('+', '-');
                    if (twin) body = BoneSides.Named(body) ?? body;
                    if (!own.Bodies.Exists(b => b.Name == body) && Swings?.Bodies.Exists(b => b.Name == body) != true) throw new ArtException($"`{words.Text}`: no swing body `{body}`: {(Bodies() is { Length: > 0 } all ? string.Join(", ", all) : "none yet, `swing body` makes one")}");
                    if (one[0] == '-') its.Remove(body);
                    else if (!its.Contains(body)) its.Add(body);
                }
                row.Past = [.. its];
            }
            if (own.Bones.FindIndex(b => b.Bone == name) is >= 0 and var at) own.Bones[at] = row;
            // The first that fits is a bone's: one for fewer bones before those for more.
            else if (own.Bones.FindIndex(b => b.Bone.EndsWith('*') && b.Bone.Length < name.TrimEnd('*').Length + 1 && b.Fits(name.TrimEnd('*'))) is >= 0 and var before) own.Bones.Insert(before, row);
            else own.Bones.Add(row);
            Said.Add(FormattableString.Invariant($"swing bone {name}{(known == null ? "" : " changed")}: rate {row.Rate:0.##}, damp {row.Damp:0.##}, weight {row.Weight:0.##}, follows {row.Follows:0.##}, most {row.Most:0.#}, thick {row.Thick:0.###}")
                + $"{(row.Past.Length > 0 ? $", past {string.Join(", ", row.Past)}" : "")}{(row.Firm ? ", firm" : "")}");

            float Number(string option, float was) => words.Number(option) is { } n ? n >= 0f ? n : throw new ArtException($"`{words.Text}`: {option}= can't be below 0") : was;
        }

        IEnumerable<MeshSwingBone> Rows() => own.Bones.Concat(Swings?.Bones.Where(b => !own.Bones.Exists(o => o.Bone == b.Bone)) ?? []);
        string[] Bodies() => [.. own.Bodies.Concat(Swings?.Bodies ?? []).Select(b => b.Name).Distinct()];
    }

    private void DeleteSwing(Words words)
    {
        var own = OwnSwing;
        var gone = words.What[1].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.On("both")) gone.AddRange(gone.ToArray().Select(n => n.EndsWith('*') ? BoneSides.Named(n[..^1]) + "*" : BoneSides.Named(n)).OfType<string>().Where(n => n != "*"));
        foreach (var name in gone.Distinct())
        {
            if (own.Bones.RemoveAll(b => b.Bone == name) + own.Bodies.RemoveAll(b => b.Name == name) == 0)
                throw new ArtException($"`{words.Text}`: {(Swings != null && (Swings.Bones.Exists(b => b.Bone == name) || Swings.Bodies.Exists(b => b.Name == name)) ? $"`{name}` is {Mesh.Parent}'s, only that file can take it away" : $"no swing body or row `{name}`: {Look.Few([.. own.Bones.Select(b => b.Bone), .. own.Bodies.Select(b => b.Name)], 20)}")}");
            if (Swings?.Bodies.Exists(b => b.Name == name) == true && Mesh.Parent != null) continue;     // the parent's stands there again
            for (var i = 0; i < own.Bones.Count; i++)
                if (own.Bones[i].Past.Contains(name)) { own.Bones[i] = own.Bones[i].Clone(); own.Bones[i].Past = [.. own.Bones[i].Past.Where(p => p != name)]; }
        }
        Mesh = Mesh.WithSwing(own.IsEmpty ? null : own);
        Said.Add($"swing: {string.Join(", ", gone.Distinct())} gone");
    }
}
