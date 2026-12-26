//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An edit's steps, each a line of words on a mesh in memory: Verbs has them all, what each is in a line and what it
//  takes; `guide steps` has the rest of its words. Two more forms: Shapes.cs, Form.cs;
//  join, weld: Join.cs.
//
//  <what> names faces as `close` does (Choice). With the word `points` its places (near:, box:, x>0.1)
//  and vertices:3,7-9, corner:brow_in or ring:LeftUpLeg@0.3 pick vertices, each by its own place, not faces. `last` is what the step before left.
//  both=on does the same to the twin on the other side of the middle: x = 0, or where the mesh has it (MeshMiddle).
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// bones: the skeleton it stands on where that is not its own (a variant's parent's). read: another mesh by its
// name, for its weights. other: the same with all it has. file: the text of a file the maker wrote.
public sealed partial class Steps(MeshFile mesh, MeshPalette? palette, List<MeshBone>? bones = null, Func<string, Rigged>? read = null, Func<string, MeshFile>? other = null, Func<string, string>? file = null)
{
    public MeshFile Mesh = mesh;
    public readonly List<string> Said = [];
    private List<MeshBone> Bones => bones ?? Mesh.Bones;
    // As words name its faces: `bone:` on a variant too, whose bones are its parent's.
    private MeshFile Named()
    {
        if (Mesh.Bones.Count > 0 || Bones.Count == 0) return Mesh;
        var mesh = Mesh.Copy();
        mesh.Bones = Bones;
        return mesh;
    }

    // What each of these faces has on a concept sheet, null as it is: SheetTones.
    public delegate (string Gradient, float Tone, bool Add)?[] OnSheet(MeshFile mesh, string sheet, bool[] faces, out string said);
    public OnSheet? Painted;
    // Every pose it is seen in; null: only its own clips.
    public Func<Moves>? Moved;
    public Func<string, float, Dictionary<string, Matrix4x4>>? Posed;      // each bone's way from rest to a clip's frame
    // Who else names a bone, in words, of those that are to go: BoneUse.
    public Func<string, IReadOnlyCollection<string>, IEnumerable<string>>? Uses;

    private int[] _last = [];
    private bool _none;                                 // the step before was passed over, for it found no face: `last` is nothing, and that is right
    public IReadOnlyList<int> Last => _last;            // what `last` would name now
    public void Before(int[] last) { if (last.All(f => f < Mesh.FaceCount)) _last = last; }    // what the call before left
    public float CentreX;                               // where an empty mesh has its middle: the one's it was made from
    private int[] _took = [];
    private readonly List<LimbRow> _rows = [];          // the rows round limbs it named: each is turned and scaled about its own middle
    private int[] _points = [];                         // the vertices it took, where those were named

    private sealed class Words
    {
        public string Verb = "";
        public readonly List<string> What = [];
        public readonly Dictionary<string, string> Options = new(StringComparer.OrdinalIgnoreCase);
        public string Text = "";

        public string? this[string name] => Options.GetValueOrDefault(name);
        public bool On(string name) => this[name] is { } v && (v is "on" or "1" or "true" or "yes" || (v is "off" or "0" or "false" or "no" ? false : throw new ArtException($"`{Text}`: {name} is on or off")));
        public Vector3? Place(string name) => this[name] is { } v ? Three(v) ?? throw new ArtException($"`{Text}`: {name}={v} is not x,y,z") : null;
        public float? Number(string name) => this[name] is { } v ? Art.Text.Number(v, out var n) ? n : throw new ArtException($"`{Text}`: {name}={v} is not a number") : null;
    }

    // About: what follows the verb, one short line that every maker reads before the first edit. A new step is an entry of its own
    // here and a line in the guide, nothing else.
    private sealed record Verb(string About, string[] Options, Action<Steps, Words> Run);

    private static readonly Dictionary<string, Verb> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["move"] = new("<what> by=x,y,z | by=n (outward) | to=x,y,z [soft=radius [in=<faces>]]",
            ["by", "to", "soft", "in", "both"], (s, w) => s.Move(w)),
        ["rotate"] = new("<what> by=x,y,z (degrees) [about=x,y,z] [back=on]",
            ["by", "about", "back", "both"], (s, w) => s.Rotate(w)),
        ["scale"] = new("<what> by=n|x,y,z [about=x,y,z] [soft=radius [in=<faces>]]",
            ["by", "about", "soft", "in", "both"], (s, w) => s.Scale(w)),
        ["extrude"] = new("<faces> by=n|x,y,z [wall=name] [top=name]: the planes its sides and what is lifted become",
            ["by", "wall", "top", "both"], (s, w) => s.Extrude(w)),
        ["colour"] = new("<faces> gradient=name tone=0..1|+0.1 (lighter)|mean|match [except=<faces>] | sheet=concept.png",
            ["gradient", "tone", "both", "except", "sheet"], (s, w) => s.Colour(w)),
        ["color"] = new("", ["gradient", "tone", "both", "except"], (s, w) => s.Colour(w)),
        ["delete"] = new("<faces> | loose: vertices in no face | bone <name,name*>: bones on which nothing hangs | swing <name>",
            ["both"], (s, w) => { if (w.What is ["bone", _]) s.DeleteBones(w); else if (w.What is ["swing", _]) s.DeleteSwing(w); else if (w.What is ["loose"]) s.DeleteLoose(w); else s.Delete(w); }),
        ["flip"] = new("<faces>: their other side out",
            ["both"], (s, w) => s.Flip(w)),
        ["split"] = new("<faces>: the bent ones among them, over the line across that lies furthest out",
            ["both"], (s, w) => s.Split(w)),
        ["shade"] = new("<faces> smooth=on|off|angle",
            ["smooth", "both"], (s, w) => s.Shade(w)),
        ["sharp"] = new("<faces>: marks their rim | edges=3-4-5,8-9: these, by their vertices",
            ["edges", "both"], (s, w) => s.Sharp(w)),
        ["soften"] = new("<faces>: takes the marks off their edges | edges=3-4-5",
            ["edges", "both"], (s, w) => s.Soften(w)),
        ["cut"] = new("<faces> across=x at=0.1 | line=x,y,z:x,y,z.. view=front: edges along a plane or a drawn line",
            ["across", "at", "line", "view", "through", "snap", "both"], (s, w) => { if (w["line"] != null) s.CutLine(w); else s.Cut(w); }),
        ["straight"] = new("<faces>|border=<plane>/<plane> corners=x,y,z:v12 [view=]: that border straight between these",
            ["corners", "view", "border", "moves", "both"], (s, w) => s.Straight(w)),
        ["fill"] = new("<faces> [to=name] [gradient=] [tone=]: closes the hole they border, in their colour",
            ["buried", "to", "gradient", "tone", "both"], (s, w) => s.Fill(w)),
        ["weld"] = new("<what>|along=<plane>/<plane> [within=0.0005]: vertices at one place become one, those of that border alone",
            ["within", "along", "weights", "both"], (s, w) => s.Weld(w)),
        ["join"] = new("<faces of a piece> to <faces>: its open edge onto theirs, an ear to a head",
            ["to", "within", "moves", "weights", "seam", "open", "both"], (s, w) => s.Join(w)),
        ["tuck"] = new("<points or faces> behind <faces> [by=0.001] [clip=run:12]: a row laid under another surface",
            ["by", "soft", "in", "clip", "far", "both"], (s, w) => s.Tuck(w)),
        ["bridge"] = new("<faces> to <faces>|edge:x,y,z (the open edge nearest there): a band between two open edges, a head to a neck",
            ["to", "gradient", "tone", "name", "both"], (s, w) => s.Bridge(w)),
        ["quads"] = new("<faces|all>: triangles become quads in rows, where it can't be seen",
            ["bend", "flat", "rows", "polygons", "both"], (s, w) => s.Quads(w)),
        ["thin"] = new("<island|faces> | all keep=joints: rows of quads nobody sees out of it, only where asked for",
            ["border", "keep", "to", "within", "rows", "both"], (s, w) => s.Thin(w)),
        ["mirror"] = new("<faces> [replace=on] [bones=on|off]: their copy on the other side",
            ["across", "replace", "bones"], (s, w) => s.Mirror(w)),
        ["take"] = new("<faces there> from=mesh [over=<faces here>] [scale=n|fit]: a part of another mesh, set on the same bones here",
            ["from", "over", "scale", "gradient", "part", "both"], (s, w) => s.Take(w)),
        ["part"] = new("<faces> to=name",
            ["to", "both"], (s, w) => s.Part(w)),
        ["plane"] = new("<faces> to=name [gradient=] [tone=] | by=island|direction | like=mesh: one plane, its border sharp, one colour",
            ["to", "gradient", "tone", "like", "by", "within", "both"], (s, w) => { if (w["like"] != null) s.PlaneLike(w); else if (w["by"] != null) s.PlaneIslands(w); else s.Plane(w); }),
        ["border"] = new("<plane>/<plane> to=LeftForeArm|LeftArm@0.9: where two planes meet round a limb, laid on the row of edges there",
            ["to", "both"], (s, w) => s.Border(w)),
        ["add"] = new("<corner> <corner> <corner>..: a face; a corner is x,y,z, v12 or its name",
            ["gradient", "tone", "part", "turn", "diagonal", "both"], (s, w) => s.Add(w)),
        ["corners"] = new("[new] [on=Bone|surface] [both=on] name=x,y,z ..: a form's named corners, made (`new`) or moved",
            ["on", "lift", "both"], (s, w) => s.Corners(w)),
        ["planes"] = new("[both=on] [part=] name=corner,corner,corner:gradient/tone ..: the faces between them, in the same call",
            ["both", "gradient", "part", "add"], (s, w) => s.Planes(w)),
        ["tube"] = new("along=x,y,z:x,y,z|Bone,Bone rows=0.1x0.08,0.09 to=name gradient=: a sleeve, a lock; sides=4 a box",
            ["along", "rows", "sides", "ends", "to", "gradient", "tone", "on", "part", "turn", "both"], (s, w) => s.Tube(w)),
        ["band"] = new("<bone>@0.85 | along=x,y,z:x,y,z wide=0.06 to=name gradient= [off=0.006]: round a limb, or flat along a path",
            ["along", "over", "ends", "hang", "fade", "wide", "off", "turns", "step", "sides", "to", "gradient", "tone", "part", "both"], (s, w) => s.Band(w)),
        ["profile"] = new("<faces> x=height:half,height:half.. [z=..]: a trunk or a leg brought onto an outline, on one curve",
            ["x", "z", "both"], (s, w) => s.Profile(w)),
        ["rows"] = new("<tube> [by=2] [round=on]: so many rows of quads out of each, on a curve through those there",
            ["by", "round", "both"], (s, w) => s.Rows(w)),
        ["hem"] = new("<a sleeve's outside> longer=10 wider=3 (cm) [even=on]: a sleeve, a leg, a skirt with hem, lining and shares",
            ["longer", "wider", "from", "even", "both"], (s, w) => s.Hem(w)),
        ["cloth"] = new("<faces> off=0.015 to=name [edge=0.008] [gradient=]: a garment off the skin",
            ["off", "edge", "to", "gradient", "tone", "lining", "part", "both"], (s, w) => s.Cloth(w)),
        ["thicken"] = new("<faces> by=0.01 [rim=0.03] [wall=] [back=]: a sheet gets a back and walls, or only so deep",
            ["by", "rim", "wall", "back", "gradient", "tone", "both"], (s, w) => s.Thicken(w)),
        ["weights"] = new("<what> smooth= | even=on | mirror= | from= | like= | to=bone [by=] | fade= | spread= | without= | joint= rows=",
            ["smooth", "even", "layers", "only", "not", "mirror", "from", "to", "between", "like", "limb", "lining", "within", "fade", "over", "centre", "spread", "reach", "whole", "gives", "without", "share", "joint", "rows", "at", "by", "both"], (s, w) => { if (w["joint"] != null) s.WeighJoint(w); else s.Weigh(w); }),
        ["bone"] = new("name on=Head at=x,y,z to=x,y,z: a bone of its own for what swings",
            ["on", "at", "to", "both"], (s, w) => s.Bone(w)),
        ["swing"] = new("bone <Name*> rate= damp= most= [past=+thigh_l] [firm=on] | body <name> on=Bone to=x,y,z radius=: how it swings",
            ["rate", "damp", "weight", "follows", "most", "thick", "past", "firm", "hinge", "drawn", "on", "from", "to", "radius", "pushes", "both"], (s, w) => s.Swing(w)),
        ["set"] = new("island_normals=1 smooth_angle=30 shading=own",
            ["island_normals", "smooth_angle", "shading"], (s, w) => s.Set(w)),
    };

    // Every step in a line, for the call's own text.
    public static string InLines { get; } = string.Join('\n', Verbs.Where(v => v.Value.About.Length > 0).Select(v => $"- {v.Key} {v.Value.About}"));
    // What each is and takes, for whoever holds the guide to it.
    public static IEnumerable<(string Name, string About, string[] Options)> All => Verbs.Where(v => v.Value.About.Length > 0).Select(v => (v.Key, v.Value.About, v.Value.Options));

    // What is wrong in these before any is done: a verb or an option there isn't, by step. Alone each says it when its turn comes.
    public static string[] Wrong(string[] steps) => [.. steps.Select((step, i) =>
    {
        var all = step.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (all.Length == 0) return "";
        if (!Verbs.TryGetValue(all[0], out var verb)) return $"step {i + 1}: no step `{all[0]}`";
        if (all[0].ToLowerInvariant() is "corners" or "planes") return "";
        string[] unknown = [.. all[1..].Where(w => w.IndexOf('=') is > 0 and var e && w[..e].All(c => char.IsAsciiLetter(c) || c == '_') && !verb.Options.Contains(w[..e], StringComparer.OrdinalIgnoreCase)).Select(w => $"`{w[..w.IndexOf('=')]}`")];
        return unknown.Length == 0 ? "" : $"step {i + 1}: `{step.Trim()}`: {all[0].ToLowerInvariant()} has no {string.Join(", ", unknown)}, it takes {string.Join(", ", verb.Options)}";
    }).Where(s => s.Length > 0)];

    public void Do(string text)
    {
        var words = new Words { Text = text.Trim() };
        var all = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (all.Length == 0) throw new ArtException("a step without words");
        words.Verb = all[0].ToLowerInvariant();
        if (!Verbs.TryGetValue(words.Verb, out var verb) && words.Verb is "save" or "undo" or "picture") throw new ArtException($"`{words.Verb}` is no step: beside `do`, `{words.Verb}={(words.Verb == "undo" ? "1" : "true")}`");
        if (verb == null) throw new ArtException($"no step `{all[0]}`: {string.Join(", ", All.Select(v => v.Name))}");
        if (words.Verb is "corners" or "planes") all = [.. all.SelectMany((w, i) => i > 0 && FormFile.Is(w) ? FormFile.Words(file?.Invoke(w) ?? throw new ArtException($"no file `{w}` here"), words.Verb, w) : [w])];
        var since = new List<string>();
        foreach (var given in all[1..])
        {
            var word = Today(words, given, since);
            var equals = word.IndexOf('=');
            // Of corners and planes every other name is one of theirs.
            if (words.Verb is "corners" or "planes" && (equals < 0 || !verb.Options.Contains(word[..equals]))) words.What.Add(word);
            else if (equals > 0 && word[..equals].All(c => char.IsAsciiLetter(c) || c == '_'))
            {
                if (!verb.Options.Contains(word[..equals], StringComparer.OrdinalIgnoreCase)) throw new ArtException($"`{words.Text}`: {words.Verb} has no `{word[..equals]}`, it takes {string.Join(", ", verb.Options)}");
                words.Options[word[..equals]] = word[(equals + 1)..];
            }
            else words.What.Add(word);
        }
        if (words.Verb is not ("corners" or "planes")) End();
        var (count, mesh, doubts) = (Said.Count, Mesh, Doubts.Count);
        _besides = "";
        verb.Run(this, words);
        _none = false;
        KeepIslands(mesh, words);
        if (since.Count > 0) _besides += $"; {string.Join("; ", since.Distinct())}";
        _besides += Behind(mesh);
        if (_besides.Length > 0 && Said.Count > count) Said[^1] += _besides;
        // What a step says after a semicolon is beside what it was told.
        var plain = _besides.Length == 0 && Doubts.Count == doubts && !Said.Skip(count).Any(s => s.Contains(';'));
        // What the words took, so that a wrong pick is seen at once.
        if (_took.Length > 0 && Said.Count > count) Said[^1] += $" ({(words.On("both") ? "both sides: " : "")}{Named(mesh, _took, _points)})";
        (_took, _points) = ([], []);
        // A name that went with its vertex: whoever shapes by names has to know.
        if (mesh.VertexNames.Count > 0 && !ReferenceEquals(mesh.VertexNames, Mesh.VertexNames) && mesh.VertexNames.Where(n => n.Length > 0).Except(Mesh.VertexNames).ToArray() is { Length: > 0 } gone)
        {
            Said[^1] += $"; corners that are gone: {Look.Few(gone, 12)}";
            plain = false;
        }
        _done.Add((text.Trim(), count, Said.Count, plain));
    }

    // Each step with what it said, from and to, and whether all of it went as it was told.
    private readonly List<(string Step, int From, int To, bool Plain)> _done = [];

    // Of many steps: how many went as told, and only of the others what each says.
    public string InShort()
    {
        var plain = _done.Where(d => d.Plain).ToArray();
        var others = _done.Index().Where(d => !d.Item.Plain).Select(d => $"\n  step {d.Index + 1}, `{(d.Item.Step.Length > 60 ? d.Item.Step[..60] + "..." : d.Item.Step)}`: {string.Join("; ", Said.Skip(d.Item.From).Take(d.Item.To - d.Item.From))}").ToArray();
        return $"{(plain.Length == _done.Count ? $"all {_done.Count}" : $"{plain.Length} of {_done.Count}")} steps went as told ({string.Join(", ", plain.GroupBy(d => d.Step.Split(' ')[0]).Select(g => $"{g.Key} {g.Count()}"))})" + (others.Length > 0 ? $"; to know of the others:{string.Concat(others)}" : "");
    }

    // A step that found nothing to do: told, and the mesh is as it was. `last` is then what it was given (what it would have
    // left is there already), or nothing where that is something else.
    public void Pass(string step, IdleException idle)
    {
        _done.Add((step.Trim(), Said.Count, Said.Count + 1, false));
        Said.Add($"NOTHING TO DO for {idle.Message}");
        (_took, _points) = ([], []);
    }

    private IdleException Idle(Words words, string why, int[]? last)
    {
        (_last, _none) = (last ?? [], false);
        return new IdleException($"`{words.Text}`: {why}");
    }

    // ---- what is meant ----

    // The faces one name stands for, a part, a bone or whatever a step takes.
    public bool[] Meant(string term) => new Choice(Named(), term).Faces;

    private static bool IsPoints(string term) =>
        term.Equals("points", StringComparison.OrdinalIgnoreCase) || term.StartsWith("vertices:", StringComparison.OrdinalIgnoreCase) || term.StartsWith("corner:", StringComparison.OrdinalIgnoreCase) || LimbRow.Is(term);

    private bool[] Faces(Words words, out int[] vertices)
    {
        if (words.What.Count == 0) throw new ArtException($"`{words.Text}`: what? Name a part, a gradient, a place, or `all`");
        var points = words.What.Exists(IsPoints);
        var terms = words.What.Where(t => !t.Equals("points", StringComparison.OrdinalIgnoreCase)).ToArray();
        if ((terms.Contains("last", StringComparer.OrdinalIgnoreCase) || terms.Contains("not:last", StringComparer.OrdinalIgnoreCase)) && _last.Length == 0) 
        {
            if (!_none) throw new ArtException($"`{words.Text}`: the step before left nothing to name");
            var idle = Idle(words, "the step before found no face", null);
            _none = true;
            throw idle;
        }
        terms = [.. terms.Select(t => t.Equals("last", StringComparison.OrdinalIgnoreCase) ? "faces:" + string.Join(',', _last) : t.Equals("not:last", StringComparison.OrdinalIgnoreCase) ? "not:faces:" + string.Join(',', _last) : Choice.Spelt(t))];
        try
        {
            terms = [.. terms.Select(t => IsPoints(t) ? Choice.OfOneKind(t) : t)];
            for (var i = 0; i < terms.Length; i++)
                if (terms[i].StartsWith("corner:", StringComparison.OrdinalIgnoreCase))
                {
                    var its = CornersOf(terms[i]);
                    terms[i] = "vertices:" + string.Join(',', its);
                    // One without its twin may be a slip.
                    var others = words.On("both") ? [] : its.Select(v => MeshCorners.Other(Mesh.NameOf(v))).Where(n => n.Length > 0 && MeshCorners.Find(Mesh, n) is >= 0 and var twin && !its.Contains(twin)).ToArray();
                    if (others.Length > 0) _besides += $"; {Look.Few(others, 6)} {(others.Length > 1 ? "stay" : "stays")} as {(others.Length > 1 ? "they are" : "it is")} (both=on takes the other side too)";
                }
            foreach (var term in terms.SelectMany(t => t.Split('+')).Where(FaceRow.IsOne))
            {
                FaceRow.Of(Named(), [.. Mesh.Faces], term, term[(term.IndexOf(':') + 1)..], out var goes);
                _besides += $"; {goes}";
            }
            foreach (var term in terms.SelectMany(t => t.Split('+')).Select(t => t.StartsWith("not:", StringComparison.OrdinalIgnoreCase) ? t[4..] : t).Where(t => t.StartsWith("side:", StringComparison.OrdinalIgnoreCase)))
                _besides += $"; {Drawn.SideOf(term)}";
            _rows.Clear();
            for (var i = 0; i < terms.Length; i++)
                if (LimbRow.Is(terms[i]))
                {
                    var its = LimbRow.Of(Named(), terms[i]);
                    _rows.AddRange(its);
                    terms[i] = "vertices:" + string.Join(',', its.SelectMany(r => r.Vertices).Distinct());
                }
            var places = points ? terms.Where(Choice.IsPlace).ToArray() : [];
            var rest = terms.Except(places).ToArray();
            var faces = new Choice(Named(), rest.Length > 0 ? string.Join(' ', rest) : "all").Faces;
            var used = Used(faces);
            foreach (var term in places)
            {
                var fits = Choice.PlaceOf(term, Mesh.Vertices);
                for (var v = 0; v < used.Length; v++) used[v] = used[v] && fits(v);
            }
            vertices = [.. Enumerable.Range(0, used.Length).Where(v => used[v])];
            if (vertices.Length == 0)
            {
                var why = $"no vertex fits: {Choice.Nearby(Mesh, faces, places)}";
                throw places.Any(p => !p.StartsWith("vertices:", StringComparison.OrdinalIgnoreCase)) ? new NoneException(why) : new ArtException(why);
            }
            (_took, _points) = (Numbers(faces), points ? vertices : []);
            return faces;
        }
        catch (NoneException e)
        {
            var idle = Idle(words, e.Message, null);
            _none = true;
            throw idle;
        }
        catch (ArtException e) { throw new ArtException($"`{words.Text}`: {e.Message}"); }
    }

    // The colours it took and the place: of what was named by points these, not all that hangs on them.
    private static string Named(MeshFile mesh, int[] faces, int[] points)
    {
        var all = mesh.Faces.ToArray();
        var parts = mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        if (points.Length > 0)
        {
            var its = points.ToHashSet();
            faces = [.. faces.Where(f => all[f].Vertices.Any(its.Contains))];
        }
        else points = [.. faces.SelectMany(f => all[f].Vertices).Where(v => (uint)v < (uint)mesh.Vertices.Count).Distinct()];
        var names = faces.Select(f => parts[f]).Where(p => p.Length > 0).Distinct().Take(3).Concat(faces.GroupBy(f => all[f].Gradient).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(3));
        var box = Box.Empty;
        foreach (var v in points) box = box.With(mesh.Vertices[v]);
        return FormattableString.Invariant($"{string.Join(", ", names)}; {Where.Of(mesh, points)}, round {box.Middle.X:0.##},{box.Middle.Y:0.##},{box.Middle.Z:0.##}");
    }

    public static string Of(int count, string thing) => $"{count} {(count != 1 ? thing : thing == "vertices" ? "vertex" : thing[..^1])}";

    private bool[] Used(bool[] faces)
    {
        var used = new bool[Mesh.Vertices.Count];
        var f = 0;
        foreach (var face in Mesh.Faces)
            if (faces[f++])
                foreach (var v in face.Vertices) if ((uint)v < (uint)used.Length) used[v] = true;
        return used;
    }

    // Faces alone, with their twins when `both`. alike: where the halves aren't made of the same faces, the ones that lie there. look: only what looks alike there too.
    private bool[] Faces(Words words, bool alike = false, bool covered = false, bool look = false)
    {
        if (words.What.Exists(IsPoints))
            throw new ArtException($"`{words.Text}`: {words.Verb} takes faces, not points");
        var faces = Faces(words, out _);
        if (!words.On("both")) return faces;
        var result = WithTwins(words, faces, alike, covered);
        return look ? OneLook(faces, result) : result;
    }

    private bool[] WithTwins(Words words, bool[] faces, bool alike, bool covered)
    {
        var twins = Twins();
        var byCorners = new Dictionary<string, int>(StringComparer.Ordinal);
        var all = Mesh.Faces.ToArray();
        for (var f = 0; f < all.Length; f++) byCorners.TryAdd(string.Join(' ', all[f].Vertices.Order()), f);
        var (result, twinned, without) = ((bool[])faces.Clone(), new bool[all.Length], 0);
        for (var f = 0; f < all.Length; f++)
        {
            if (!faces[f]) continue;
            if (all[f].Vertices.All(v => twins[v] >= 0) && byCorners.TryGetValue(string.Join(' ', all[f].Vertices.Select(v => twins[v]).Order()), out var twin)) result[twin] = twinned[f] = true;
            else without++;
        }
        if (without > 0 && alike)
        {
            var there = Alike(faces);
            Lonely(faces, [.. Enumerable.Range(0, all.Length).Where(f => faces[f] && !twinned[f])], there);
            return there;
        }
        // Has most of it none, the other side is cut otherwise; a few that only this side has are done here alone and named.
        if (without > 0 && (covered || without * 2 > faces.Count(f => f))) return Covered(words, faces, result);
        if (without > 0)
        {
            int[] alone = [.. Enumerable.Range(0, all.Length).Where(f => faces[f] && !twinned[f])];
            _besides += $"; {Of(alone.Length, "faces")} without a twin on the other side, done on this one alone: {Check.Listed(alone, 12)}, {Places(alone)}";
        }
        return result;
    }

    // These and, on the other side, each face whose middle lies, mirrored, on one of them: within a centimetre, facing its way and of its gradient.
    private bool[] Alike(bool[] faces)
    {
        const float Reach = 0.01f, Off = 1e-4f;
        var (all, middle, across) = (Mesh.Faces.ToArray(), MeshMiddle.Of(Mesh.Vertices), new Vector3(-1f, 1f, 1f));
        MeshNormals.FaceNormals(Mesh.Vertices.ToArray(), [.. all.Select(f => f.Vertices)], out _, out var normals);
        var (corners, of) = (new List<int>(), new List<int>());
        for (var f = 0; f < all.Length; f++)
            for (var (v, k) = (all[f].Vertices, 1); k + 1 < v.Length; k++)
            {
                corners.AddRange([v[0], v[k], v[k + 1]]);
                of.Add(f);
            }
        var tree = new MeshRayTree(Mesh.Vertices, corners, of);
        var result = (bool[])faces.Clone();
        for (var f = 0; f < all.Length; f++)
        {
            if (faces[f]) continue;
            var (at, way, nearest) = (Choice.Middle(Mesh, all[f]) * across + new Vector3(2f * middle, 0f, 0f), normals[f] * across, Reach);
            foreach (var n in (Vector3[])[way, -way])
                if (tree.Raycast(at + n * Off, -n, nearest, out var far, out var face) && Vector3.Dot(normals[face], way) > 0.5f && all[face].Gradient == all[f].Gradient) (nearest, result[f]) = (far, faces[face]);
        }
        return result;
    }

    private string _besides = "";                       // what a step says beside what it did

    // Where the other side is cut otherwise: with the twins there each face that lies wholly on these, mirrored.
    // One that reaches past them is left, and named.
    private bool[] Covered(Words words, bool[] faces, bool[] twins)
    {
        const float Reach = 0.004f, Off = 1e-4f;
        var (all, middle, across) = (Mesh.Faces.ToArray(), MeshMiddle.Of(Mesh.Vertices), new Vector3(-1f, 1f, 1f));
        var its = Tree(all, faces);
        // Of the parts these are of: hair that lies where a tilted cap would, mirrored, is none of the cap.
        var parts = Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        var own = Enumerable.Range(0, all.Length).Where(f => faces[f]).Select(f => parts[f]).ToHashSet();
        var (result, partly) = ((bool[])twins.Clone(), new List<(int Face, float Share)>());
        for (var f = 0; f < all.Length; f++)
        {
            if (twins[f] || !own.Contains(parts[f]) || !MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count) || Choice.Normal(Mesh, all[f]) * across is var way && way == Vector3.Zero) continue;
            var (hit, tried, centre) = (0, 0, Choice.Middle(Mesh, all[f]));
            foreach (var place in all[f].Vertices.SelectMany((v, k) => new[] { Mesh.Vertices[v], (Mesh.Vertices[v] + Mesh.Vertices[all[f].Vertices[(k + 1) % all[f].Vertices.Length]]) * 0.5f }).SelectMany(p => new[] { Vector3.Lerp(centre, p, 0.9f), Vector3.Lerp(centre, p, 0.5f) }).Append(centre))
            {
                tried++;
                var at = place * across + new Vector3(2f * middle, 0f, 0f);
                foreach (var n in (Vector3[])[way, -way])
                    if (its.Raycast(at + n * Off, -n, Reach, out _, out var face) && Vector3.Dot(Choice.Normal(Mesh, all[face]), way) > 0.7f) { hit++; break; }
            }
            if (hit == tried) result[f] = true;
            else if (hit * 10 > tried) partly.Add((f, hit / (float)tried));
        }
        var left = string.Join(", ", partly.OrderByDescending(p => p.Share).Take(8).Select(p => $"faces:{p.Face} ({p.Share * 100f:0} % on them)"));
        var found = Enumerable.Range(0, all.Length).Count(f => result[f] && !faces[f]);
        // A thing over the middle that is not the same on both sides (a tilted cap) has both its sides already.
        if (found == 0 && Over(faces, middle)) return result;
        if (found == 0) OneSide(words, $"the other side is cut otherwise and no face lies wholly where these are{(left.Length > 0 ? $", only partly {left}" : "")}");
        _besides += $"; the other side is cut otherwise: {Of(found, "faces")} there lie wholly on yours{(left.Length > 0 ? $", left because they reach past: {left}" : "")}";
        return result;
    }

    // Whether these faces go on over the middle to both sides, neither by far the smaller.
    private bool Over(bool[] faces, float middle)
    {
        var (n, left, right) = (0, 0f, 0f);
        foreach (var face in Mesh.Faces)
        {
            if (!faces[n++]) continue;
            var size = Choice.Area(Mesh, face).Length();
            if (Choice.Middle(Mesh, face).X > middle) left += size; else right += size;
        }
        return MathF.Min(left, right) > 0.25f * MathF.Max(left, right);
    }

    // Each vertex's own twin at the other side of the middle, -1: none.
    private int[] Twins() => TwinsOf(Mesh);

    public static int[] TwinsOf(MeshFile mesh)
    {
        var middle = MeshMiddle.Of(mesh.Vertices);
        const float Near = 0.0006f;
        var cells = new Dictionary<(int, int, int), List<int>>();
        static int Cell(float x) => (int)MathF.Floor(x / (Near * 2f));
        for (var v = 0; v < mesh.Vertices.Count; v++)
        {
            var p = mesh.Vertices[v];
            var key = (Cell(p.X), Cell(p.Y), Cell(p.Z));
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = [];
            list.Add(v);
        }
        var twins = new int[mesh.Vertices.Count];
        for (var v = 0; v < twins.Length; v++)
        {
            var p = mesh.Vertices[v] with { X = 2f * middle - mesh.Vertices[v].X };
            twins[v] = -1;
            var nearest = Near;
            for (var i = 0; i < 27; i++)
                if (cells.TryGetValue((Cell(p.X) + i % 3 - 1, Cell(p.Y) + i / 3 % 3 - 1, Cell(p.Z) + i / 9 - 1), out var list))
                    foreach (var other in list)
                        if (Vector3.Distance(mesh.Vertices[other], p) is var d && d <= nearest) (twins[v], nearest) = (other, d);
            // Two of one name are twins wherever they lie.
            if (MeshCorners.Other(mesh.NameOf(v)) is { Length: > 0 } name && mesh.VertexNames.IndexOf(name) is >= 0 and var named) twins[v] = named;
        }
        return twins;
    }

    public static Vector3? Three(string text)
    {
        var parts = text.Split(',');
        return parts.Length == 3 && Text.Number(parts[0], out var x) && Text.Number(parts[1], out var y) && Text.Number(parts[2], out var z) ? new Vector3(x, y, z) : null;
    }

    private Vector3 Middle(int[] vertices)
    {
        var box = Box.Empty;
        foreach (var v in vertices) box = box.With(Mesh.Vertices[v]);
        return box.Middle;
    }

    // Which way each vertex looks, by the faces chosen.
    private Vector3[] Outward(bool[] faces, MeshFile? seen = null)
    {
        var normals = new Vector3[Mesh.Vertices.Count];
        var f = 0;
        foreach (var face in Mesh.Faces)
            if (faces[f++])
            {
                var area = Choice.Area(seen ?? Mesh, face);
                foreach (var v in face.Vertices) normals[v] += area;
            }
        for (var v = 0; v < normals.Length; v++) if (normals[v].LengthSquared() > 1e-20f) normals[v] = Vector3.Normalize(normals[v]);
        return normals;
    }

    // ---- vertices ----

    private void Move(Words words)
    {
        var faces = Faces(words, out var vertices);
        // Outward each goes its own way.
        var its = words["by"] is { } n && Text.Number(n, out _) ? (Of: vertices, Other: 0) : Sides(words, faces, vertices, words.Place("to"));
        Func<int, Vector3, Vector3> to;
        if (words.Place("to") is { } place)
        {
            var by = place - Middle(its.Of);
            to = (_, p) => p + by;
        }
        else if (words["by"] is { } given && Text.Number(given, out var out_))
        {
            var normals = Outward(faces);
            if (words["soft"] != null)
            {
                // What goes along goes its own way out, all its faces counted.
                var (all, own) = (Outward([.. Enumerable.Repeat(true, Mesh.FaceCount)]), vertices.ToHashSet());
                for (var v = 0; v < normals.Length; v++) if (!own.Contains(v)) normals[v] = all[v];
            }
            to = (v, p) => p + normals[v] * out_;
        }
        else
        {
            var by = words.Place("by") ?? throw new ArtException($"`{words.Text}`: move needs by= or to=");
            to = (_, p) => p + by;
        }
        Place(words, faces, vertices, to, "moved", its.Other);
    }

    private void Rotate(Words words)
    {
        var faces = Faces(words, out var vertices);
        var by = (words.Place("by") ?? throw new ArtException($"`{words.Text}`: rotate needs by=x,y,z in degrees")) * (MathF.PI / 180f);
        var its = Sides(words, faces, vertices, words.Place("about"));
        var about = About(words, its.Of);
        var turn = Matrix4x4.CreateRotationX(by.X) * Matrix4x4.CreateRotationY(by.Y) * Matrix4x4.CreateRotationZ(by.Z);
        // Of several axes the turn back is not the one with the signs changed.
        if (words.On("back")) turn = Matrix4x4.Transpose(turn);
        var place = about(its.Of[0]).Middle;
        Place(words, faces, vertices, (v, p) => about(v).Middle is var o ? o + Vector3.Transform(p - o, turn) : p, _rows.Count > 1 ? "turned" : FormattableString.Invariant($"turned about {place.X:0.####},{place.Y:0.####},{place.Z:0.####}"), its.Other);
    }

    private void Scale(Words words)
    {
        var faces = Faces(words, out var vertices);
        var by = words["by"] is { } given && Text.Number(given, out var one) ? new Vector3(one) : words.Place("by") ?? throw new ArtException($"`{words.Text}`: scale needs by=1.1 or by=x,y,z");
        if (by.X <= 0 || by.Y <= 0 || by.Z <= 0) throw new ArtException($"`{words.Text}`: a scale is more than 0; `mirror` turns a side over");
        var its = Sides(words, faces, vertices, words.Place("about"));
        var about = About(words, its.Of);
        // A row round a limb by one number: thicker or thinner, in its own plane.
        var round = words["by"] is { } single && Text.Number(single, out _);
        Place(words, faces, vertices, (v, p) =>
        {
            var (middle, axis) = about(v);
            var off = p - middle;
            var along = round ? axis * Vector3.Dot(off, axis) : Vector3.Zero;
            return middle + along + (off - along) * by;
        }, "scaled", its.Other);
    }

    // both=on of what is named on both sides already: the step is told of one of them, and the other goes as its mirror image, not the same
    // way. Which one: where its place (to=, about=) lies, else the one that much more of it is on, else the left. Of: the vertices a middle
    // is taken of, that side's alone where the two are pieces apart. Other: 0, or the side that goes mirrored.
    private (int[] Of, int Other) Sides(Words words, bool[] faces, int[] vertices, Vector3? place)
    {
        if (!words.On("both")) return (vertices, 0);
        var middle = MeshMiddle.Of(Mesh.Vertices);
        int Side(float x) => MathF.Abs(x - middle) <= OnMiddle ? 0 : MathF.Sign(x - middle);
        var (left, right) = (vertices.Count(v => Side(Mesh.Vertices[v].X) > 0), vertices.Count(v => Side(Mesh.Vertices[v].X) < 0));
        if (left == 0 || right == 0) return (vertices, 0);
        var own = place is { } there && Side(there.X) != 0 ? Side(there.X) : right > left * 2 ? -1 : 1;
        var chosen = vertices.ToHashSet();
        var over = left + right < vertices.Length || Mesh.Faces.Where((_, f) => faces[f]).Any(f => f.Vertices.Any(v => chosen.Contains(v) && Side(Mesh.Vertices[v].X) > 0) && f.Vertices.Any(v => chosen.Contains(v) && Side(Mesh.Vertices[v].X) < 0));
        _besides += $"; named on both sides: the {(own > 0 ? "left" : "right")} as told, the {(own > 0 ? "right" : "left")} as its mirror image";
        return (over || _rows.Count > 0 ? vertices : [.. vertices.Where(v => Side(Mesh.Vertices[v].X) == own)], -own);
    }

    // What a vertex is turned or scaled about: the place told, the middle of all, or its own row's (the nearest one's, of what
    // goes along with soft=).
    private Func<int, (Vector3 Middle, Vector3 Axis)> About(Words words, int[] vertices)
    {
        if (words.Place("about") is { } told) return _ => (told, Vector3.Zero);
        var middle = Middle(vertices);
        if (_rows.Count == 0) return _ => (middle, Vector3.Zero);
        var of = new Dictionary<int, LimbRow>();
        foreach (var row in _rows) foreach (var v in row.Vertices) of.TryAdd(v, row);
        return v =>
        {
            var row = of.GetValueOrDefault(v) ?? RowOf(v);
            return (row.Middle, row.Axis);
        };
    }

    // The row a vertex lies beside: of its own limb the nearest along it.
    private LimbRow RowOf(int v)
    {
        var place = Mesh.Vertices[v];
        return _rows.MinBy(r => (r.Held[v] > 0f ? 0f : 1000f) + r.Along(place) + Vector3.Distance(place, r.Middle) * 1e-3f)!;
    }

    // Vertices that only one side has are done there and told; are they most, the other side is another thing, and nothing is done.
    private void Alone(Words words, IReadOnlyCollection<int> without, int count)
    {
        if (without.Count == 0) return;
        var where = $"{Near(without)}, {Where.Of(Mesh, without)}";
        if (without.Count * 2 > count) OneSide(words, $"{without.Count} of {Of(count, "vertices")} have no twin on the other side, {where}");
        else _besides += $"; {Of(without.Count, "vertices")} without a twin on the other side, done on this one alone: vertices:{Look.Few([.. without.Order().Select(v => $"{v}")], 12)}, {where}";
    }

    // both=on where the other side is no mirror image of this one: refused, for done here alone it would leave the two unlike. With the step for
    // the other side, where bones are named.
    private void OneSide(Words words, string why)
    {
        // Named on both sides, these three do the other as the mirror image, twins or not: the same step told of the other bone would turn it the same way.
        if (words.Verb is "move" or "rotate" or "scale" && System.Text.RegularExpressions.Regex.Match(words.Text, @"\bbone:(\w+)(?=\s)") is { Success: true } its && Bones.Find(b => MeshWhole.LastOf(b.Name).Equals(its.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) is { } one && Opposite(one.Name) is var pair && pair != one.Name)
            throw new ArtException($"`{words.Text}`: {why}: nothing is done. Both, the other as its mirror image: `{words.Text[..(its.Index + its.Length)]},{MeshWhole.LastOf(pair)}{words.Text[(its.Index + its.Length)..]}`");
        var other = System.Text.RegularExpressions.Regex.Replace(words.Text, @"[A-Za-z_]\w*", m => Bones.Find(b => MeshWhole.LastOf(b.Name).Equals(m.Value, StringComparison.OrdinalIgnoreCase)) is { } bone ? MeshWhole.LastOf(Opposite(bone.Name)) : m.Value);
        other = System.Text.RegularExpressions.Regex.Replace(other, @"\s+both=\w+", "");
        var named = words.What.Exists(t => t.StartsWith("bone:", StringComparison.OrdinalIgnoreCase)) && !words.Text.StartsWith(other, StringComparison.Ordinal);
        var here = System.Text.RegularExpressions.Regex.Replace(words.Text, @"\s+both=\w+", "");
        throw new ArtException($"`{words.Text}`: {why}: nothing is done. Each side by a step of its own: `{here}`, and {(named ? $"`{other}`" : "the same of what the other side has there, with x turned round in by= and the places")}");
    }

    // The ball round these vertices, as a step takes it.
    private string Near(IReadOnlyCollection<int> vertices)
    {
        var middle = vertices.Aggregate(Box.Empty, (box, v) => box.With(Mesh.Vertices[v])).Middle;
        return FormattableString.Invariant($"near:{middle.X:0.###},{middle.Y:0.###},{middle.Z:0.###},{vertices.Max(v => Vector3.Distance(Mesh.Vertices[v], middle)) + 0.002f:0.###}");
    }

    // What lies nearer than soft= to what is moved and goes along: beside faces that hang together with it inside that reach. A
    // layer over or under it stays, unless in= names it.
    private bool[] Along(Words words, bool[] chosen, float[] nearest, float reach, bool row)
    {
        if (words["in"] is { } named) return Used(Only(words, named));
        // Beside a row round a limb all its layers go along, by what they hang on.
        if (row) return [.. nearest.Select(_ => true)];
        var at = new List<List<int>>();
        var place = Blame.Weld(Mesh, at);
        var beside = new List<int[]>[at.Count];
        foreach (var face in Mesh.Faces)
        {
            if (!MeshFile.IsFaceUsable(face, chosen.Length)) continue;
            foreach (var v in face.Vertices) (beside[place[v]] ??= []).Add(face.Vertices);
        }
        var goes = (bool[])chosen.Clone();
        var open = new Queue<int>(Enumerable.Range(0, chosen.Length).Where(v => chosen[v]));
        while (open.TryDequeue(out var v))
            foreach (var face in beside[place[v]] ?? [])
                foreach (var next in face)
                    foreach (var one in at[place[next]])
                        if (!goes[one] && nearest[one] < reach) { goes[one] = true; open.Enqueue(one); }
        int[] stay = [.. Enumerable.Range(0, goes.Length).Where(v => !goes[v] && nearest[v] < reach && beside[place[v]] != null)];
        if (stay.Length > 0)
        {
            var its = stay.ToHashSet();
            var parts = Mesh.Groups.Select(g => g.Part ?? "").Distinct().Count() > 1;
            var names = Mesh.Groups.SelectMany(g => g.Faces.Where(f => f.Vertices.Any(its.Contains)).Select(f => parts && g.Part is { Length: > 0 } part ? part : f.Gradient)).GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key).ToArray();
            _besides += $"; {Of(stay.Length, "vertices")} of what does not hang together with it there stay{(stay.Length == 1 ? "s" : "")} ({Look.Few(names, 4)}): in=all takes them along, in=<faces> only those named";
        }
        return goes;
    }

    private void Place(Words words, bool[] faces, int[] vertices, Func<int, Vector3, Vector3> told, string done, int other = 0)
    {
        var positions = Mesh.Vertices.ToArray();
        var across = MeshMiddle.Of(Mesh.Vertices);
        // One on the side that goes mirrored: as its image on the other would go.
        Vector3 to(int v, Vector3 p) => other == 0 || (p.X - across) * other <= OnMiddle ? told(v, p) : Across(told(ImageOf(v), Across(p)));
        Vector3 Across(Vector3 p) => p with { X = 2f * across - p.X };
        int[]? images = null;
        int ImageOf(int v) => (images ??= Twins())[v] is >= 0 and var image ? image : Enumerable.Range(0, positions.Length).MinBy(o => Vector3.DistanceSquared(Mesh.Vertices[o], Across(Mesh.Vertices[v])));
        var chosen = new bool[positions.Length];
        foreach (var v in vertices) chosen[v] = true;
        var count = vertices.Length;
        foreach (var v in vertices) positions[v] = to(v, Mesh.Vertices[v]);

        if (words["in"] != null && words["soft"] == null) throw new ArtException($"`{words.Text}`: in= says what goes along with soft=, which is not there");
        if (words.Number("soft") is { } reach && reach > 0)
        {
            var nearest = new float[positions.Length];
            for (var v = 0; v < positions.Length; v++)
            {
                if (chosen[v]) continue;
                // Beside a row round a limb: along the limb, and its skin alone, not the hand that hangs near it.
                var row = _rows.Count > 0 ? RowOf(v) : null;
                nearest[v] = float.MaxValue;
                if (row != null) nearest[v] = row.Held[v] > 0f ? row.Along(Mesh.Vertices[v]) : float.MaxValue;
                else
                {
                    foreach (var c in vertices) nearest[v] = MathF.Min(nearest[v], Vector3.DistanceSquared(Mesh.Vertices[v], Mesh.Vertices[c]));
                    nearest[v] = MathF.Sqrt(nearest[v]);
                }
            }
            var goes = Along(words, chosen, nearest, reach, _rows.Count > 0);
            for (var v = 0; v < positions.Length; v++)
            {
                var share = 1f - nearest[v] / reach;
                if (chosen[v] || share <= 0f || !goes[v]) continue;
                var row = _rows.Count > 0 ? RowOf(v) : null;
                positions[v] = Vector3.Lerp(Mesh.Vertices[v], to(v, Mesh.Vertices[v]), share * share * (3f - 2f * share) * (row != null ? MathF.Min(row.Held[v], 1f) : 1f));
                count++;
            }
        }

        if (words.On("both"))
        {
            var twins = Twins();
            var middle = MeshMiddle.Of(Mesh.Vertices);
            var moved = (Vector3[])positions.Clone();
            var without = new List<int>();
            for (var v = 0; v < moved.Length; v++)
            {
                if (moved[v] == Mesh.Vertices[v]) continue;
                if (twins[v] < 0) { if (other == 0) without.Add(v); continue; }
                // One on the middle plane stays on it; one that is moved itself keeps its own.
                if (twins[v] == v) positions[v] = moved[v] with { X = Mesh.Vertices[v].X };
                else if (moved[twins[v]] == Mesh.Vertices[twins[v]])
                {
                    // Named twins that don't lie alike stay as different as they are.
                    var (here, own) = (Mesh.Vertices[v], Mesh.Vertices[twins[v]]);
                    var alike = Vector3.Distance(own, here with { X = 2f * middle - here.X }) < OnMiddle * 2f;
                    positions[twins[v]] = alike ? moved[v] with { X = 2f * middle - moved[v].X } : own + (moved[v] - here) * new Vector3(-1f, 1f, 1f);
                    count++;
                }
            }
            Alone(words, without, count);
        }
        for (var v = 0; v < positions.Length; v++)
        {
            if (positions[v] == Mesh.Vertices[v]) continue;
            var p = positions[v];
            if (!float.IsFinite(p.X + p.Y + p.Z)) throw new ArtException($"`{words.Text}`: a vertex would be nowhere");
            positions[v] = Rounded(p);
        }
        Mesh = Mesh.WithVertices(positions);
        // Of what was named by its points: the faces that have one of them.
        var f = 0;
        _last = _points.Length == 0 ? Numbers(faces) : [.. Mesh.Faces.Select(face => (N: f++, face.Vertices)).Where(face => faces[face.N] && face.Vertices.Any(v => chosen[v])).Select(face => face.N)];
        Said.Add($"{Of(count, "vertices")} {done}");
    }

    private static Vector3 Rounded(Vector3 p) => new(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));
    private static int[] Numbers(bool[] faces) => [.. Enumerable.Range(0, faces.Length).Where(f => faces[f])];

    // ---- looks ----

    private void Colour(Words words)
    {
        var faces = Faces(words, covered: true, look: true);
        var gradient = words["gradient"];
        if (words["sheet"] is { } sheet)
        {
            if (gradient != null || words["tone"] != null || words["except"] != null) throw new ArtException($"`{words.Text}`: sheet= says gradient and tone itself");
            var to = (Painted ?? throw new ArtException($"`{words.Text}`: no sheet can be looked at here"))(Mesh, sheet, faces, out var said);
            var n = 0;
            Mesh = Mesh.WithFaces([.. Mesh.Faces.Select(face => to[n++] is not { } its ? face : face.WithColour(its.Gradient, [.. Enumerable.Range(0, face.Vertices.Length).Select(k => its.Add ? face.CornerTone(k) + its.Tone : its.Tone)]))]);
            _last = Numbers(faces);
            Said.Add(said);
            return;
        }
        if (words["tone"] is "mean")
        {
            if (gradient != null) throw new ArtException($"`{words.Text}`: tone=mean keeps each colour apart, so without gradient=");
            Average(words, faces);
            return;
        }
        if (words["except"] != null) throw new ArtException($"`{words.Text}`: except= goes with tone=mean");
        if (gradient != null) CheckGradient(words, gradient);
        var off = new Dictionary<(string Gradient, float Tone), float>();
        var match = words["tone"] is "match" ? AsBright(words, gradient ?? throw new ArtException($"`{words.Text}`: tone=match needs gradient=, the colour that is to be as bright as the one there is"), off) : null;
        var (tone, add) = match != null ? (null, false) : Tone(words);
        if (gradient == null && tone == null) throw new ArtException($"`{words.Text}`: colour needs gradient= or tone=");
        var f = 0;
        Mesh = Mesh.WithFaces([.. Mesh.Faces.Select(face =>
        {
            if (!faces[f++]) return face;
            var tones = new float[face.Vertices.Length];
            for (var k = 0; k < tones.Length; k++) tones[k] = match != null ? match(face.Gradient, face.CornerTone(k)) : tone is { } t ? add ? face.CornerTone(k) + t : t : face.CornerTone(k);
            return face.WithColour(gradient ?? face.Gradient, tones);
        })]);
        Done(faces, match != null ? "coloured as bright as they were" : "coloured");
        if (off.Count > 0) Said[^1] += $"; {gradient} has no tone {string.Join(" and none ", off.GroupBy(o => o.Value < 0f).Select(g => FormattableString.Invariant($"as {(g.Key ? "dark" : "light")} as {Look.Few([.. g.Select(o => FormattableString.Invariant($"{o.Key.Gradient} {o.Key.Tone:0.##}")).Distinct()], 6)} (off by up to {g.Max(o => MathF.Abs(o.Value)) * 100f:0} %)")))}: these came out as near as it goes";
    }

    private const float Unlike = 0.15f;                 // a face's tone and its plane's: more is a mark someone painted, perhaps
    private const float Seam = 0.03f;                   // ... where most of the plane has one tone and this one another

    // One tone for each plane, or island of light where a face is in none, by area; two gradients in one stay two.
    private void Average(Words words, bool[] faces)
    {
        var left = 0;
        foreach (var term in words["except"] is { } except ? System.Text.RegularExpressions.Regex.Split(except, @",(?=\p{L})") : [])
        {
            bool[] its;
            try { its = new Choice(Named(), term).Faces; }
            catch (ArtException e) { throw new ArtException($"`{words.Text}`: except={term}: {e.Message}"); }
            for (var f = 0; f < faces.Length; f++) if (faces[f] && its[f]) { faces[f] = false; left++; }
        }
        Difference.Islands(Mesh, out var of);
        var all = Mesh.Faces.ToArray();
        var regions = Numbers(faces).Where(f => all[f].Plane.Length > 0 || of[f] >= 0).GroupBy(f => (all[f].Plane, Island: all[f].Plane.Length > 0 ? -1 : of[f], all[f].Gradient)).ToArray();
        var made = (MeshFace[])all.Clone();
        var (changed, count) = (0, 0);
        var (marks, painted) = (new List<(float Far, string Said)>(), new List<int>());
        foreach (var region in regions)
        {
            var tone = MeshPlanes.Mean(Mesh, region.Select(f => all[f]));
            var its = region.Where(f => Enumerable.Range(0, all[f].Vertices.Length).Any(k => all[f].CornerTone(k) != tone)).ToArray();
            if (its.Length == 0) continue;
            (changed, count) = (changed + its.Length, count + 1);
            foreach (var f in its) made[f] = all[f].WithColour(all[f].Gradient, [.. all[f].Vertices.Select(_ => tone)]);
            var far = its.Where(f => MathF.Abs(MeshPlanes.Mean(Mesh, [all[f]]) - tone) > Unlike).ToArray();
            // Quieter, but on a plane that is one tone else: a seam or a line somebody drew. What was baked has no tone twice.
            var most = region.GroupBy(f => (int)MathF.Round(MeshPlanes.Mean(Mesh, [all[f]]) * 200f)).Select(g => (Tone: g.Key / 200f, Area: g.Sum(f => Choice.Area(Mesh, all[f]).Length()))).MaxBy(g => g.Area);
            if (most.Area > 0.5f * region.Sum(f => Choice.Area(Mesh, all[f]).Length())) far = [.. far.Union(region.Where(f => MathF.Abs(MeshPlanes.Mean(Mesh, [all[f]]) - most.Tone) > Seam))];
            if (far.Length == 0) continue;
            painted.AddRange(far);
            var tones = far.Select(f => MeshPlanes.Mean(Mesh, [all[f]])).ToArray();
            marks.Add((tones.Max(t => MathF.Abs(t - tone)), FormattableString.Invariant($"{Check.Listed(far)} {region.Key.Gradient} {tones.Min():0.##}{(tones.Max() - tones.Min() > 0.01f ? FormattableString.Invariant($"..{tones.Max():0.##}") : "")} -> {tone:0.##}")));
        }
        if (changed == 0) { Said.Add($"each of these {regions.Length} planes and islands has one tone already"); _last = Numbers(faces); return; }
        Mesh = Mesh.WithFaces([.. made]);
        _last = Numbers(faces);
        Said.Add($"{count} of {regions.Length} planes and islands given their mean tone, {Of(changed, "faces")}{(left > 0 ? $"; {left} left out" : "")}"
            + (marks.Count > 0 ? $"; in {marks.Count} of them faces lost a tone unlike the rest, a seam or a mark painted on purpose? {Look.Few([.. marks.OrderByDescending(m => m.Far).Select(m => m.Said)], 8)}: undo=1, then the same with except={Check.Listed(painted, 400)}" : ""));
    }

    private static (float? Tone, bool Add) Tone(Words words) =>
        words["tone"] is not { } text ? (null, false) : Art.Text.Number(text.TrimStart('+'), out var n) ? (n, text[0] is '+' or '-') : throw new ArtException($"`{words.Text}`: tone={text} is no number (0 dark to 1 light; +0.1 is lighter than it is)");

    private void CheckGradient(Words words, string gradient)
    {
        if (palette == null || palette.Contains(gradient)) return;
        var near = palette.Slots.Keys.Where(k => k.Contains(gradient, StringComparison.OrdinalIgnoreCase) || k.Split('_')[0].Equals(gradient.Split('_')[0], StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        throw new ArtException($"`{words.Text}`: palette {Mesh.Palette} has no gradient `{gradient}`; {(near.Length > 0 ? "near it: " : "it has ")}{Look.Few(near.Length > 0 ? near : [.. palette.Slots.Keys.Order(StringComparer.Ordinal)], 30)}; `list colours` shows them all");
    }

    private void Shade(Words words)
    {
        var faces = Faces(words, covered: true);
        bool? smooth = words["smooth"] switch { "on" or "true" or "1" => true, "off" or "false" or "0" => false, "angle" => null, _ => throw new ArtException($"`{words.Text}`: shade needs smooth=on (up to marked edges), off (flat) or angle (by the mesh's angle)") };
        Change(faces, face => Copy(face, face.Vertices, face.CornerTones, smooth));
        var flat = MeshNormals.ForceFlat && !Mesh.OwnShading ? ", but the game draws every face flat (editor.cfg flat_normals; `set shading=own` keeps this mesh its own marks)" : "";
        Done(faces, smooth == null ? "smooth by the angle" + flat : smooth.Value ? "smooth" + flat : "flat");
    }

    // What the last `thin` was made of, for the picture: its faces, and the pose it shows most in.
    public (bool[] Before, string Clip, float Frame)? Thinned { get; private set; }

    // Rows out of one island or some faces, where neither the shape nor a joint needs them: never of all at once.
    private void Thin(Words words)
    {
        var faces = Faces(words, alike: true);
        var all = words.What.Contains("all", StringComparer.OrdinalIgnoreCase);
        if (words["keep"] is not (null or "joints")) throw new ArtException($"`{words.Text}`: keep=joints leaves the rows where a limb bends; nothing else is known there");
        if (all && words["keep"] == null) throw new ArtException($"`{words.Text}`: the whole mesh only as `thin all keep=joints`, which leaves the rows where a limb bends; else name the island, as thin plane:shin");
        var moved = Moved?.Invoke();
        var options = words["keep"] != null ? Spare.Options(Mesh, Bones, moved) : new MeshThinOptions { Clips = moved?.Clips };
        if (!all || words["border"] != null) options.Border = words.On("border");
        (options.Within, options.To) = (words.Number("within") ?? options.Within, (int)(words.Number("to") ?? 0f));
        options.Rows = words["rows"] switch { null => MeshThinRows.All, "along" => MeshThinRows.Along, "across" => MeshThinRows.Across, _ => throw new ArtException($"`{words.Text}`: rows=along takes only those that run along the island's longer side, rows=across those across it") };
        if (options.Within is <= 0f or > 0.05f) throw new ArtException($"`{words.Text}`: within is metres the surface may be off, 0.002 for two millimetres, 0.05 at most");
        if (moved is { Missed.Length: > 0 }) Doubts.Add($"not looked at: {Look.Few(moved.Missed, 4)}");
        if (options.To < 0) throw new ArtException($"`{words.Text}`: to is how many faces are to be left");
        var selection = new MeshSelection(MeshTopology.Build(Mesh));
        selection.SetModes(MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, Numbers(faces), MeshSelectOp.Set);
        var made = MeshThin.Make(Mesh, selection, faces, options);
        if (!made.Changed) throw Idle(words, $"{made.Say()}{(options.Border ? "" : ". border=on also takes rows that end on an open edge; for those round a limb name all that lies round it, as thin plane:shin_* border=on")}", Numbers(faces));
        Became(made.Mesh);
        _last = [.. made.Selection.SelectedFaces()];
        Thinned = (faces, made.Clip, made.Frame);
        Said.Add($"thin: {made.Say()}{(options.To > 0 && made.FacesAfter > options.To ? $"; not down to {options.To}: more would show" : "")}");
    }

    // Triangles to quads in rows, and the edges between those that nothing needs gone: as far as it can't be seen.
    private void Quads(Words words)
    {
        var faces = Faces(words, alike: true);
        var options = new MeshQuadOptions
        {
            Bent = words.Number("bend") ?? 0f, Flat = words.Number("flat") ?? 0f, Polygons = words.On("polygons"),
            Rows = words["rows"] switch { null or "all" => true, "keep" => false, _ => throw new ArtException($"`{words.Text}`: rows=keep leaves every edge between quads, rows=all takes those out too that were there before and nothing needs") },
            OldRows = words["rows"] == "all",
        };
        if (options.Bent is < 0f or > 60f) throw new ArtException($"`{words.Text}`: bend is 0 to 60 degrees");
        if (options.Flat is < 0f or > 0.01f) throw new ArtException($"`{words.Text}`: flat is metres a point may move, 0.001 for a millimetre, 0.01 at most");
        var selection = new MeshSelection(MeshTopology.Build(Mesh));
        selection.SetModes(MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, Numbers(faces), MeshSelectOp.Set);
        var (rows, before) = (Longest(Mesh), Mesh.Faces.Count(f => f.Vertices.Length == 3));
        var made = MeshQuads.Make(Mesh, selection, faces, options);
        var left = made.Triangles - made.Joined * 2;
        if (!made.Changed) throw Idle(words, made.Triangles == 0 ? "no triangles there" : $"nothing to join: of {made.Triangles} triangles {made.Why()}", Numbers(faces));
        Became(made.Mesh);
        _last = [.. made.Selection.SelectedFaces()];
        var said = $"quads: {made.Triangles} triangles are {made.Joined} quads{(left > 0 ? $" and {left} triangles ({made.Why()})" : "")}";
        if (made.Edges + made.Points > 0) said += $"; {made.Edges} edges and {made.Points} points that nothing needed are gone";
        if (made.Polygons > 0) said += $"; {Of(made.Polygons, "faces")} of more corners";
        if (made.Moved > 0) said += FormattableString.Invariant($"; {Of(made.Moved, "points")} moved by at most {made.Furthest * 1000f:0.0#} mm");
        Said.Add(said + $"; longest rows {rows} -> {Longest(Mesh)}; triangles in the whole mesh {before} -> {Mesh.Faces.Count(f => f.Vertices.Length == 3)}");

        static string Longest(MeshFile mesh) => string.Join("/", MeshQuads.RowsOf(mesh).Take(3).Select(r => r.Length).DefaultIfEmpty(0));
    }

    private void Flip(Words words)
    {
        var faces = Faces(words);
        Change(faces, face => Copy(face, [.. face.Vertices.Reverse()], face.CornerTones is { } t ? [.. t.Reverse()] : null, face.Smooth));
        Done(faces, "turned round");
    }

    private void Change(bool[] faces, Func<MeshFace, MeshFace> to)
    {
        var f = 0;
        Mesh = Mesh.WithFaces([.. Mesh.Faces.Select(face => faces[f++] ? to(face) : face)]);
    }

    private static MeshFace Copy(MeshFace face, int[] vertices, float[]? tones, bool? smooth) =>
        new() { Vertices = vertices, Gradient = face.Gradient, Tone = face.Tone, CornerTones = tones, Smooth = smooth, Plane = face.Plane, Line = face.Line, Column = face.Column, File = face.File };

    private void Done(bool[] faces, string what)
    {
        _last = Numbers(faces);
        Said.Add($"{Of(_last.Length, "faces")} {what}");
    }

    private void Sharp(Words words)
    {
        if (words["edges"] != null) { MarkEdges(words, true); return; }
        var faces = Faces(words);
        var rim = new List<(int A, int B)>();
        foreach (var ((a, b), sides) in Edges())
            if (sides.Count > 1 && sides.Exists(s => faces[s]) && sides.Exists(s => !faces[s])) rim.Add((a, b));
        if (rim.Count == 0) throw Idle(words, "these faces have no rim, nothing else touches them", Numbers(faces));
        var edit = Begin();
        var made = rim.Count(e => !edit.IsSharp(e.A, e.B));
        foreach (var (a, b) in rim) edit.SetSharp(a, b, true);
        Became(edit.Commit());
        _last = Numbers(faces);
        Said.Add($"{made} edges made sharp, {rim.Count - made} were");
    }

    private void Soften(Words words)
    {
        if (words["edges"] != null) { MarkEdges(words, false); return; }
        var faces = Faces(words);
        var edit = Begin();
        var made = 0;
        foreach (var ((a, b), sides) in Edges())
            if (sides.Exists(s => faces[s]) && edit.IsSharp(a, b)) { edit.SetSharp(a, b, false); made++; }
        Became(edit.Commit());
        _last = Numbers(faces);
        Said.Add($"{made} edges no longer sharp");
    }

    private Dictionary<(int, int), List<int>> Edges()
    {
        var edges = new Dictionary<(int, int), List<int>>();
        var f = 0;
        foreach (var face in Mesh.Faces)
        {
            if (MeshFile.IsFaceUsable(face, Mesh.Vertices.Count))
                for (var i = 0; i < face.Vertices.Length; i++)
                {
                    var key = MeshTopology.Key(face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]);
                    if (!edges.TryGetValue(key, out var list)) edges[key] = list = [];
                    list.Add(f);
                }
            f++;
        }
        return edges;
    }

    private void Set(Words words)
    {
        if (words.Options.Count == 0 || words.What.Count > 0) throw new ArtException($"`{words.Text}`: set island_normals=0..1, smooth_angle=degrees or shading=own|project; `off` takes one back");
        var mesh = Mesh.Copy();
        foreach (var (name, value) in words.Options)
        {
            var off = value is "off";
            if (name.Equals("shading", StringComparison.OrdinalIgnoreCase)) mesh.OwnShading = value is "own" || (off || value is "project" ? false : throw new ArtException($"`{words.Text}`: shading is own or project"));
            else if (name.Equals("smooth_angle", StringComparison.OrdinalIgnoreCase)) mesh.SmoothAngle = off ? null : Math.Clamp(words.Number(name)!.Value, 0f, 180f);
            else mesh.IslandNormals = off ? null : Math.Clamp(words.Number(name)!.Value, 0f, 1f);
        }
        Mesh = mesh;
        Said.Add(string.Join(", ", words.Options.Select(o => $"{o.Key} {o.Value}")));
    }

    // A named plane: the faces and all that follows from it (MeshPlanes.Assign).
    private void Plane(Words words)
    {
        var faces = Faces(words, alike: true, look: true);
        var gradient = words["gradient"];
        if (gradient != null) CheckGradient(words, gradient);
        var edit = Begin();
        if (words["to"] is not { Length: > 0 } name)
        {
            if (gradient != null || words["tone"] != null) throw new ArtException($"`{words.Text}`: a colour needs to=name: which plane's?");
            var touched = Numbers(faces).Select(edit.FacePlane).Where(p => p.Length > 0).ToHashSet();
            if (touched.Count == 0) throw Idle(words, "these faces are in no plane: to=name makes one of them", Numbers(faces));
            var closed = MeshPlanes.Close(edit, f => touched.Contains(edit.FacePlane(f)));
            Became(edit.Commit());
            _last = Numbers(faces);
            Said.Add($"{Of(touched.Count, "planes")} closed: {closed}");
            return;
        }
        if (name is "none") name = "";
        float? tone = null;
        if (words["tone"] is { } given)
        {
            // All of it afterwards: what is in it already and what joins.
            var mean = MeshPlanes.Mean(Mesh, Mesh.Faces.Where((face, f) => faces[f] || (name.Length > 0 && face.Plane == name)));
            var (value, add) = given is "mean" ? ((float?)0f, true) : Tone(words);
            tone = Math.Clamp(add ? mean + value!.Value : value!.Value, 0f, 1f);
        }
        var before = Mesh.Faces.ToArray();
        var change = MeshPlanes.Assign(edit, Numbers(faces), name, gradient, tone);
        Became(edit.Commit());
        _last = Numbers(faces);
        // One colour for all of a plane: what wasn't named and took it too is told.
        var after = Mesh.Faces.ToArray();
        int[] others = name.Length == 0 || after.Length != before.Length ? [] : [.. Enumerable.Range(0, after.Length).Where(f => !faces[f] && before[f].Plane == name && (after[f].Gradient != before[f].Gradient || MathF.Abs(after[f].Tone - before[f].Tone) > 0.005f))];
        if (others.Length > 0) Doubts.Add($"`{words.Text}`: a plane is one colour, so the {Of(others.Length, "faces")} {name} had before changed theirs too: {Check.Listed(others)}. For those named alone: to= a name that is free");
        Said.Add(name.Length > 0 ? $"plane {name}: {change}" : $"{Of(change.Faces, "faces")} taken out of their planes");
    }

    private void Part(Words words)
    {
        var faces = Faces(words, covered: true);
        var name = words["to"] is { Length: > 0 } to ? to : throw new ArtException($"`{words.Text}`: part needs to=name");
        var groups = new List<MeshFaceGroup>();
        var taken = new List<(MeshFaceGroup From, MeshFace Face)>();
        var f = 0;
        foreach (var group in Mesh.Groups)
        {
            var kept = group.CloneShallow();
            kept.Faces = [];
            foreach (var face in group.Faces)
                if (faces[f++] && group.Part != name) taken.Add((group, face));
                else kept.Faces.Add(face);
            groups.Add(kept);
        }
        foreach (var from in taken.GroupBy(t => t.From))
        {
            Into(groups, from.Key, name).Faces.AddRange(from.Select(t => t.Face));
        }
        var mesh = Mesh.Copy();
        mesh.Groups = [.. groups.Where(g => g.Faces.Count > 0)];
        Became(mesh);
        _last = [];
        Said.Add($"{Of(taken.Count, "faces")} now in {name}");
    }

    // ---- surface ----

    private MeshEdit Begin() => new(Mesh, new MeshSelection(MeshTopology.Build(Mesh)));

    // left: the faces the next step may call `last`.
    private void Commit(MeshEdit edit, IEnumerable<int> left, string said)
    {
        // Vertices that lost their last face go with it; those that had none stay the file's.
        for (var v = 0; v < edit.VertexCount; v++)
            if (edit.IsVertexLive(v))
            {
                if (edit.VertexFaces(v).Count == 0 && (v >= Mesh.Vertices.Count || HadFace(v)))
                {
                    // A named one stays till the end of the call: planes made after it may have it.
                    if (edit.Name(v).Length > 0) _left.Add(edit.Name(v));
                    else edit.RemoveVertex(v);
                }
                else if (v >= Mesh.Vertices.Count || edit.Position(v) != Mesh.Vertices[v]) edit.SetPosition(v, Rounded(edit.Position(v)));
            }
        foreach (var f in left) edit.SelectFace(f);
        var wanted = left.ToArray();
        var result = edit.Commit();
        Became(result);
        _had = null;
        _last = [.. wanted.Select(f => f < result.FaceMap.Length ? result.FaceMap[f] : -1).Where(f => f >= 0)];
        Said.Add(said);
    }

    private bool[]? _had;
    private bool HadFace(int v)
    {
        if (_had == null || _had.Length != Mesh.Vertices.Count)
        {
            var all = new bool[Mesh.FaceCount];
            Array.Fill(all, true);
            _had = Used(all);
        }
        return _had[v];
    }

    private void Delete(Words words)
    {
        var faces = Faces(words, covered: true);
        var edit = Begin();
        foreach (var f in Numbers(faces)) edit.RemoveFace(f);
        Commit(edit, [], $"{Of(faces.Count(f => f), "faces")} deleted");
    }

    // What the file has beside its surface; other steps leave it, for it is not theirs.
    private void DeleteLoose(Words words)
    {
        int[] loose = [.. Enumerable.Range(0, Mesh.Vertices.Count).Where(v => !HadFace(v))];
        if (loose.Length == 0) throw Idle(words, "every vertex is in a face, none is loose", [.. _last]);
        var edit = Begin();
        foreach (var v in loose) edit.RemoveVertex(v);
        Commit(edit, _last, loose.Length == 1 ? "1 vertex in no face deleted" : $"{loose.Length} vertices in no face deleted");
    }

    private const float SameWall = 3f;                  // degrees

    private void Extrude(Words words)
    {
        var faces = Faces(words);
        var normals = Outward(faces);
        Func<int, Vector3> by;
        if (words["by"] is { } given && Text.Number(given, out var far)) by = v => normals[v] * far;
        else if (words.Place("by") is { } way) by = words.On("both") ? throw new ArtException($"`{words.Text}`: both needs by=n, outward") : _ => way;
        else throw new ArtException($"`{words.Text}`: extrude needs by=0.05 (outward) or by=x,y,z");

        var edit = Begin();
        var chosen = Numbers(faces).Where(edit.IsFaceLive).ToArray();
        var rim = new List<(int A, int B, int Face, float ToneA, float ToneB)>();
        var sides = new List<int>();
        foreach (var f in chosen)
        {
            var corners = edit.FaceVertices(f);
            for (var i = 0; i < corners.Length; i++)
            {
                var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
                edit.EdgeFaces(a, b, sides);
                if (!sides.Exists(s => s != f && faces[s])) rim.Add((a, b, f, edit.CornerTone(f, i), edit.CornerTone(f, (i + 1) % corners.Length)));
            }
        }
        var onRim = rim.SelectMany(r => new[] { r.A, r.B }).ToHashSet();
        var lifted = new Dictionary<int, int>();
        foreach (var v in Used(faces).Select((used, v) => used ? v : -1).Where(v => v >= 0))
        {
            if (onRim.Contains(v))
            {
                lifted[v] = edit.AddVertex(edit.Position(v) + by(v));
                edit.SetWeights(lifted[v], edit.Weights(v));
            }
            else edit.SetPosition(v, edit.Position(v) + by(v));
        }
        foreach (var f in chosen) edit.SetFace(f, [.. edit.FaceVertices(f).Select(v => lifted.GetValueOrDefault(v, v))], edit.CornerTones(f));
        var walls = MeshBent.SplitAll(edit, [.. rim.Select(r => edit.AddFace(r.Face, [r.A, r.B, lifted[r.B], lifted[r.A]], [r.ToneA, r.ToneB, r.ToneB, r.ToneA]))], MeshMiddle.Of(Mesh.Vertices), out var split, out var furthest);
        Commit(edit, [.. chosen, .. walls], $"{Of(chosen.Length, "faces")} extruded, {rim.Count} made at the sides{MeshBent.Say(split, furthest)}{Name("wall", walls)}{Name("top", chosen)}");
        Part([.. _last.Skip(chosen.Length)]);
        _last = [.. _last.Take(chosen.Length)];

        // Walls all round that are lit as one look every way and so none: each corner keeps its own light and every wall has two
        // tones. Then each wall is one by itself.
        void Part(int[] made)
        {
            var (island, count, strength) = Leaks.Find(Mesh);
            var all = Mesh.Faces.ToArray();
            var sums = MeshIslands.Sums(island, count, [.. all.Select(f => MeshFile.IsFaceUsable(f, Mesh.Vertices.Count) ? Choice.Area(Mesh, f) : Vector3.Zero)]);
            var ours = made.Where(f => island[f] >= 0 && strength[f] > 0f && MeshIslands.Normal(sums[island[f]]) == Vector3.Zero).ToHashSet();
            if (ours.Count == 0) return;
            // The two halves of a bent wall stay one.
            var known = MeshNormals.SharpSet(Mesh.SharpEdges);
            var between = Choice.Edges(all).Where(e => e.Value.Count == 2 && e.Value.TrueForAll(ours.Contains) && !known.Contains(e.Key) && Leaks.Angle(Vector3.Normalize(Choice.Area(Mesh, all[e.Value[0]])), Vector3.Normalize(Choice.Area(Mesh, all[e.Value[1]]))) > SameWall).Select(e => e.Key).ToArray();
            if (between.Length == 0) return;
            var mesh = Mesh.Copy();
            mesh.SharpEdges.AddRange(between.Select(e => new MeshEdge(e.Item1, e.Item2, 0, 0)));
            Mesh = mesh;
            _besides += $"; {between.Length} edges between the walls made sharp: as one island they look no way, and each would show two tones";
        }

        // The planes that come of it, each with its border.
        string Name(string option, IReadOnlyCollection<int> its)
        {
            if (words[option] is not { Length: > 0 } plane) return "";
            return its.Count > 0 ? $"; plane {plane}: {MeshPlanes.Assign(edit, its, plane)}" : throw new ArtException($"`{words.Text}`: nothing of these ends, so there is no wall to call {plane}");
        }
    }

    private void Mirror(Words words)
    {
        var faces = Faces(words);
        var axis = Axis(words, "x");
        var middle = axis == 0 ? MeshMiddle.Of(Mesh.Vertices) : 0f;
        var edit = Begin();
        var all = Mesh.Faces.ToArray();
        var chosen = Numbers(faces).Where(edit.IsFaceLive).ToArray();
        var parts = Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        var gone = 0;
        if (words.On("replace"))
        {
            // The other side of the same parts.
            var side = MathF.Sign(chosen.Sum(f => Choice.Middle(Mesh, all[f])[axis] - middle));
            var of = chosen.Select(f => parts[f]).ToHashSet();
            if (side == 0) throw new ArtException($"`{words.Text}`: these faces are on both sides, so which is to be replaced? Add {"xyz"[axis]}>0 or {"xyz"[axis]}<0");
            float Side(int f) => (Choice.Middle(Mesh, all[f])[axis] - middle) * side;
            bool[]? opposite = null;
            // A piece of a part and not all of its side: only what lies where the copy comes, never the rest.
            if (Enumerable.Range(0, all.Length).Any(f => !faces[f] && edit.IsFaceLive(f) && of.Contains(parts[f]) && Side(f) > 1e-4f))
            {
                float Large(IEnumerable<int> which) => which.Sum(f => Choice.Area(Mesh, all[f]).Length());
                var whole = false;
                if (axis == 0) opposite = Enclosed(faces, Alike(faces), f => of.Contains(parts[f]) && Side(f) < -1e-4f, out whole);
                if (opposite == null || !whole && Large(Numbers(opposite).Where(f => !faces[f])) < 0.7f * Large(chosen))
                    throw new ArtException($"`{words.Text}`: what lies there on the other side is too unlike to be told from the rest, so nothing is taken away: `delete` it by name first and mirror without replace=on; or name all of this side, part:{of.First()} {"xyz"[axis]}{(side > 0 ? ">" : "<")}0");
            }
            for (var f = 0; f < all.Length; f++)
                if (!faces[f] && edit.IsFaceLive(f) && of.Contains(parts[f]) && Side(f) < -1e-4f && opposite?[f] != false) { edit.RemoveFace(f); gone++; }
        }
        var at = new Dictionary<(int, int, int), int>();
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 5000f), (int)MathF.Round(p.Y * 5000f), (int)MathF.Round(p.Z * 5000f));
        for (var v = 0; v < edit.VertexCount; v++) if (edit.VertexFaces(v).Count > 0) at.TryAdd(Key(edit.Position(v)), v);
        var known = new HashSet<string>(StringComparer.Ordinal);
        for (var f = 0; f < edit.FaceCount; f++) if (edit.IsFaceLive(f)) known.Add(string.Join(' ', edit.FaceVertices(f).Order()));
        var laid = axis == 0 ? OntoBones(words, faces, v => at.ContainsKey(Key(Rounded(Mesh.Vertices[v] with { X = 2f * middle - Mesh.Vertices[v].X })))) : null;
        var twin = new Dictionary<int, int>();
        int Twin(int v)
        {
            if (twin.TryGetValue(v, out var there)) return there;
            var p = edit.Position(v);
            p[axis] = 2f * middle - p[axis];
            p = Rounded(laid?.Invoke(v, p) ?? p);
            if (!at.TryGetValue(Key(p), out there))
            {
                there = edit.AddVertex(p);
                if (MeshCorners.Other(edit.Name(v)) is { Length: > 0 } name && MeshCorners.Find(edit, name) < 0) edit.SetName(there, name);
                if (edit.Weights(v) is { } weights) edit.SetWeights(there, axis == 0 ? Turned(weights) : weights);
                at[Key(p)] = there;
            }
            return twin[v] = there;
        }
        var made = new List<int>();
        foreach (var f in chosen)
        {
            int[] corners = [.. edit.FaceVertices(f).Select(Twin).Reverse()];
            if (corners.Distinct().Count() < corners.Length || !known.Add(string.Join(' ', corners.Order()))) continue;
            made.Add(edit.AddFace(f, corners, [.. edit.CornerTones(f).Reverse()], after: false));
        }
        foreach (var edge in Mesh.SharpEdges)
            if (twin.TryGetValue(edge.A, out var a) && twin.TryGetValue(edge.B, out var b) && a != b) edit.SetSharp(a, b, true);
        if (made.Count == 0 && gone == 0) throw Idle(words, "all of it is there already on the other side", null);
        Commit(edit, made, $"{Of(made.Count, "faces")} mirrored{(gone > 0 ? $", {gone} replaced" : "")}");
    }

    private static int Axis(Words words, string otherwise) => (words["across"] ?? otherwise).ToLowerInvariant() switch
    {
        "x" => 0, "y" => 1, "z" => 2, var other => throw new ArtException($"`{words.Text}`: across={other} is not x, y or z"),
    };

    // ---- weights ----

    // What lies at one place is weighted alike. Nothing of the shape changes.
    private const float Trace = 0.01f;                  // of a corner's weight: less of a bone is nothing smoothing should leave

    private void Weigh(Words words)
    {
        var faces = Faces(words, out var vertices);
        if (Bones.Count == 0) throw new ArtException($"`{words.Text}`: it has no bones");
        if (words["lining"] != null && words["from"] == null) throw new ArtException($"`{words.Text}`: lining=off goes with from=");
        if (WeighLined(words, faces)) return;
        var spread = words["spread"];
        var (smooth, from, like, to, fade, mirror, share) = (words.Number("smooth"), words["from"], words["like"], words["to"], words["fade"], words.On("mirror"), Math.Clamp(words.Number("share") ?? 1f, 0f, 1f));
        // A number is no bone: how far these weights go on over the surface, less with the way.
        float? along = fade != null && Text.Number(fade, out var metres) ? metres : null;
        if (along != null)
        {
            fade = null;
            if (like == null && from == null && to == null) throw new ArtException($"`{words.Text}`: fade= in metres goes with like=, from= or to=; fade=<bone>,<bone> goes from one bone onto the next");
            if (along is <= 0f or > 1f) throw new ArtException($"`{words.Text}`: fade={words["fade"]} is metres over the surface");
        }
        if ((smooth != null ? 1 : 0) + (from != null ? 1 : 0) + (like != null && from == null ? 1 : 0) + (to != null ? 1 : 0) + (fade != null ? 1 : 0) + (spread != null ? 1 : 0) + (mirror ? 1 : 0) + (words["without"] != null ? 1 : 0) + (words.On("even") ? 1 : 0) != 1) throw new ArtException($"`{words.Text}`: weights needs one of smooth=3 (times), even=on (all round a limb alike), mirror=on, from=<mesh> (with like=<faces of that one> only as those), like=<faces of this mesh>, fade=<bone>,<bone>,.., spread=<bone> reach=0.15, without=<bone>,<bone> or to=<bone>, to=<bone>:0.7,<bone>:0.3");
        if ((words["only"] ?? words["not"]) != null && smooth == null || words["only"] != null && words["not"] != null) throw new ArtException($"`{words.Text}`: only=<bones> or not=<bones>, one of them, goes with smooth=");
        if ((words["over"] ?? words["centre"]) != null && fade == null) throw new ArtException($"`{words.Text}`: over= and centre= go with fade=");
        if ((words["reach"] ?? words["whole"] ?? words["gives"]) != null && spread == null) throw new ArtException($"`{words.Text}`: reach=, whole= and gives= go with spread=");
        if (words["rows"] != null) throw new ArtException($"`{words.Text}`: rows= goes with joint=<bone>");
        if ((words["at"] ?? words["by"]) != null && (to == null || words["by"] == null)) throw new ArtException($"`{words.Text}`: a share by distance is to=<bone> at=<joint> by=8:.5,14:.28,17:0, all three");
        if (words["by"] != null && along != null) throw new ArtException($"`{words.Text}`: by= says itself where it ends, so no fade=");
        if (words["between"] != null && to == null) throw new ArtException($"`{words.Text}`: between= goes with to=");
        if (words["between"] != null && words["by"] != null) throw new ArtException($"`{words.Text}`: between= and by= each say how the share goes: one of them");
        if (words["limb"] != null && from == null && like == null) throw new ArtException($"`{words.Text}`: limb= goes with like= or from=");
        if (words["within"] != null && from == null) throw new ArtException($"`{words.Text}`: within= goes with from=");
        if (smooth is < 1f or > 50f) throw new ArtException($"`{words.Text}`: smooth is 1 to 50 times");
        var at = new List<List<int>>();
        var place = Blame.Weld(Mesh, at);
        var taken = vertices.Select(v => place[v]).Distinct().ToArray();
        var changed = new Dictionary<int, MeshWeight[]?>();       // by place
        int[] twins = mirror || words.On("both") ? Twins() : [];
        // Bones are named of one side: what is named on both takes them on that one, and on the other the bones across.
        if (words.On("both") && (to ?? fade ?? words["without"]) is { } bones) taken = OneSide(words, bones, taken, at, place, twins);
        var less = along is { } beside ? Beside(taken, place, at, beside) : null;
        if (less != null) taken = [.. taken, .. less.Keys];
        var (said, inner) = ("", new Dictionary<int, MeshFace>());
        if (words["layers"] is { } layers && (smooth == null || layers != "apart")) throw new ArtException($"`{words.Text}`: layers=apart goes with smooth=: a cloth and its inner side each by itself");
        if (smooth is { } times)
        {
            var near = Blame.Near(Mesh, place, at.Count);
            var now = at.Select(p => MeshFile.MergeWeights(p.Select(Mesh.WeightsOf))).ToArray();
            for (var n = 0; n < (int)times; n++)
            {
                var next = taken.Select(p => near[p].Count == 0 ? now[p] : MeshFile.LerpWeights(now[p], MeshFile.MergeWeights(near[p].Select(o => now[o]).Where(w => w != null)), now[p] == null ? 1f : 0.5f * share)).ToArray();
                for (var i = 0; i < taken.Length; i++) now[taken[i]] = next[i];
            }
            var some = (words["only"] ?? words["not"]) is { } names ? Given(words, names).Select(w => w.Bone).ToHashSet() : null;
            var none = 0;
            foreach (var p in taken)
            {
                // Of many times something reaches corners far off: so little of a bone holds nothing and only drags.
                var its = (now[p] ?? []).Where(w => w.Weight >= Trace);
                if (some == null) { changed[p] = MeshFile.NormaliseWeights([.. its]) ?? now[p]; continue; }
                // Of some bones alone: what the others hold stays as it is, the rest is shared out anew among these.
                bool Goes(MeshWeight w) => some.Contains(w.Bone) == (words["only"] != null);
                var old = Mesh.WeightsOf(at[p][0]) ?? [];
                MeshWeight[] held = [.. old.Where(w => !Goes(w))], free = [.. its.Where(Goes)];
                var rest = 1f - held.Sum(w => w.Weight);
                if (free.Length == 0 || rest < 0.001f) { none++; continue; }
                var sum = free.Sum(w => w.Weight);
                changed[p] = MeshFile.NormaliseWeights([.. held.Concat(free.Select(w => w with { Weight = w.Weight / sum * rest })).OrderByDescending(w => w.Weight).Take(RigImporter.MaxInfluences)]);
            }
            if (changed.Count == 0) throw Idle(words, $"none of these hangs on {(words["only"] != null ? "" : "anything but ")}{words["only"] ?? words["not"]}", Numbers(faces));
            said = "smoothed" + (none > 0 ? $", {none} hang on none of these bones and stay" : "");
            inner = words["layers"] == "apart" ? [] : Inner(taken, place, at);
        }
        else if (words["without"] is { } off)
        {
            var gone = Given(words, off).Select(w => w.Bone).ToHashSet();
            var (wholly, none) = (new List<int>(), 0);
            var across = gone.Select(Opposite).Concat(gone).ToHashSet();
            foreach (var p in taken)
            {
                var own = Mesh.WeightsOf(at[p][0]) ?? [];
                var its = words.On("both") && OnBoth(p) ? across : gone;
                MeshWeight[] rest = [.. own.Where(w => !its.Contains(w.Bone))];
                if (rest.Length == own.Length) none++;
                else if (rest.Length == 0) wholly.Add(at[p][0]);
                else changed[p] = MeshFile.LerpWeights(own, MeshFile.NormaliseWeights(rest), share);
            }
            var left = wholly.Count > 0 ? $"{Of(wholly.Count, "vertices")} hang on nothing else and stay as they are, {Near(wholly)}: `to=` or `smooth=` first" : "";
            if (changed.Count == 0) throw left.Length > 0 ? new ArtException($"`{words.Text}`: {left}") : Idle(words, $"none of these hangs on {off}", Numbers(faces));
            if (left.Length > 0) Doubts.Add(left);
            said = $"{(share < 1f ? FormattableString.Invariant($"{share * 100f:0.#} % of their share ") : "")}taken off {string.Join(", ", gone.Select(MeshWhole.LastOf))}, the rest made whole{(none > 0 ? $"; {none} did not hang on it" : "")}";
        }
        else if (mirror)
        {
            int[] without = [.. taken.Where(p => twins[at[p][0]] < 0).Select(p => at[p][0])];
            if (without.Length == taken.Length) throw Idle(words, $"none of these {Of(taken.Length, "vertices")} has a twin on the other side", Numbers(faces));
            if (without.Length > 0) _besides += $"; {without.Length} without a twin there {(without.Length > 1 ? "stay as they are" : "stays as it is")}: vertices:{Look.Few([.. without.Order().Select(v => $"{v}")], 12)}, {Near(without)}, {Where.Of(Mesh, without)}";
            foreach (var p in taken)
            {
                if (twins[at[p][0]] < 0) continue;
                var (own, there) = (Mesh.WeightsOf(at[p][0]), Turned(Mesh.WeightsOf(twins[at[p][0]])));
                // On the middle it is the mean of both sides, which a bone without a pair is no part of.
                if (place[twins[at[p][0]]] == p && own?.Any(w => !Pairs.Told(w.Bone)) == true) continue;
                changed[p] = MeshFile.LerpWeights(own, there, place[twins[at[p][0]]] == p ? 0.5f : share);
            }
            said = "weighted as their twins on the other side";
        }
        else if (words.On("even")) said = Evened(words, taken, place, at, share, changed);
        else if (to != null && words["by"] != null) said = ByDistance(words, to, taken, at, changed);
        else if (to != null)
        {
            var set = Given(words, to);
            if (words["between"] is { } two) said = Rising(words, two, set, taken, at, share, changed);
            else
            {
                foreach (var p in taken) changed[p] = MeshFile.LerpWeights(Mesh.WeightsOf(at[p][0]), set, share);
                said = $"weighted {string.Join(" ", set.Select(w => FormattableString.Invariant($"{MeshWhole.LastOf(w.Bone)} {w.Weight:0.##}")))}{(share < 1f ? FormattableString.Invariant($" by {share:0.##}") : "")}";
            }
        }
        else if (spread != null) said = Spread(words, spread, taken, place, at, share, twins, changed);
        else if (fade != null) said = Faded(words, fade, taken, at, share, changed);
        else if (like != null && from == null) said = Alike(words, like, faces, taken, place, at, share, changed);
        else said = Copied(words, from!, like, taken, at, share, changed);

        if (less != null)
        {
            foreach (var (p, much) in less) if (changed.TryGetValue(p, out var its)) changed[p] = MeshFile.LerpWeights(Mesh.WeightsOf(at[p][0]), its, much);
            said += FormattableString.Invariant($", {less.Count} of them beside those named, less and less over {along * 100f:0.#} cm");
        }
        if (words.On("both") && spread == null)
        {
            if (mirror) throw new ArtException($"`{words.Text}`: mirror takes from the other side, so not both");
            foreach (var p in taken)
                if (twins[at[p][0]] >= 0 && changed.TryGetValue(p, out var its) && !OnBoth(p)) changed.TryAdd(place[twins[at[p][0]]], Turned(its));
            foreach (var p in taken) if (OnBoth(p) && changed.TryGetValue(p, out var its)) changed[p] = Halved(its);
            AcrossByPlace(words, taken, [.. taken.Where(p => twins[at[p][0]] < 0)], twins, place, at, changed);
        }
        MeshFile With(IEnumerable<KeyValuePair<int, MeshWeight[]?>> its) => Mesh.WithWeights(its.SelectMany(c => at[c.Key].Select(v => (v, c.Value))).ToDictionary(c => c.v, c => c.Value));
        Mesh = With(changed);
        if (inner.Count > 0)
        {
            var its = inner.Where(i => changed.ContainsKey(i.Key)).ToDictionary(i => i.Key, i => WeightsAt(i.Value, Mesh.Vertices[at[i.Key][0]]));
            Mesh = With(its);
            said += $"; {its.Count} of them on the inner side of the cloth, which goes as the outer one does there (layers=apart: each by itself)";
        }
        _last = Numbers(faces);
        Said.Add($"{Of(changed.Count, "vertices")} {said}");

        // Its own twin: it lies on the middle.
        bool OnBoth(int p) => twins.Length > 0 && twins[at[p][0]] is >= 0 and var twin && place[twin] == p;
    }

    // What lies on the middle of the body is of both sides: half on what was named, half on the bones across.
    private MeshWeight[]? Halved(MeshWeight[]? its) => MeshFile.LerpWeights(its, Turned(its), 0.5f);

    // The share of these bones rises evenly on the straight way from one place to another: none before the first, all behind the second.
    // What else a corner hangs on shares the rest as it did, so that cloth and lining, whatever they were, come out alike.
    private string Rising(Words words, string between, MeshWeight[] set, int[] taken, List<List<int>> at, float share, Dictionary<int, MeshWeight[]?> changed)
    {
        if (Places(words, between).Split(':').Select(Three).ToArray() is not [{ } none, { } whole]) throw new ArtException($"`{words.Text}`: between= is two places, x,y,z:x,y,z or v12:v40: where the share is none, and where it is whole");
        var (from, way) = (none, whole - none);
        if (way.LengthSquared() < 1e-8f) throw new ArtException($"`{words.Text}`: between={between}: both are one place");
        var (its, shares, lone) = (set.Select(w => w.Bone).ToHashSet(), new List<float>(), new List<int>());
        foreach (var p in taken)
        {
            var own = Mesh.WeightsOf(at[p][0]) ?? [];
            var much = Math.Clamp(Vector3.Dot(Mesh.Vertices[at[p][0]] - from, way) / way.LengthSquared(), 0f, 1f) * share;
            var rest = MeshFile.NormaliseWeights([.. own.Where(w => !its.Contains(w.Bone))]);
            if (rest == null && much < 1f)
            {
                // Nothing else holds it: what these bones hang on themselves.
                if (Bones.Find(b => b.Name == set[0].Bone)?.Parent is not { Length: > 0 } parent || its.Contains(parent)) { lone.Add(at[p][0]); continue; }
                rest = [new MeshWeight(parent, 1f)];
            }
            changed[p] = much >= 1f ? set : MeshFile.LerpWeights(rest, set, much);
            shares.Add(much);
        }
        if (changed.Count == 0) throw new ArtException($"`{words.Text}`: these hang on nothing else and {MeshWhole.LastOf(set[0].Bone)} hangs on no bone: `weights .. to=` the other bone first");
        if (lone.Count > 0) Doubts.Add($"`{words.Text}`: {Of(lone.Count, "vertices")} hang on nothing else and stay as they are, {Near(lone)}");
        var steps = shares.Select(s => MathF.Round(s, 2)).Distinct().Order().ToArray();
        return $"weighted {string.Join(", ", set.Select(w => MeshWhole.LastOf(w.Bone)))}, rising evenly: {Look.Few([.. steps.Select(s => FormattableString.Invariant($"{s:0.##}"))], 12)}";
    }

    // What lies beside these over the surface, nearer than so far, and how much it goes along.
    private Dictionary<int, float> Beside(int[] taken, int[] place, List<List<int>> at, float reach)
    {
        var near = Blame.Near(Mesh, place, at.Count);
        var far = taken.ToDictionary(p => p, _ => 0f);
        var open = new PriorityQueue<int, float>(taken.Select(p => (p, 0f)));
        while (open.TryDequeue(out var p, out var way))
        {
            if (way > far[p]) continue;
            foreach (var next in near[p])
                if (way + Vector3.Distance(Mesh.Vertices[at[p][0]], Mesh.Vertices[at[next][0]]) is var on && on < reach && on < far.GetValueOrDefault(next, float.MaxValue)) { far[next] = on; open.Enqueue(next, on); }
        }
        foreach (var p in taken) far.Remove(p);
        return far.ToDictionary(f => f.Key, f => 1f - f.Value / reach is var share ? share * share * (3f - 2f * share) : 0f);
    }

    // Of places on both sides those of the side these bones are of. Bones of neither side are the same for both.
    private int[] OneSide(Words words, string bones, int[] taken, List<List<int>> at, int[] place, int[] twins)
    {
        var middle = MeshMiddle.Of(Mesh.Vertices);
        int Side(float x) => MathF.Abs(x - middle) <= OnMiddle ? 0 : MathF.Sign(x - middle);
        int Of(int p) => Side(Mesh.Vertices[at[p][0]].X);
        if (!taken.Any(p => Of(p) > 0) || !taken.Any(p => Of(p) < 0)) return taken;
        var named = Given(words, bones).Select(w => Bones.Find(b => b.Name == w.Bone)!).Where(b => Opposite(b.Name) != b.Name).ToArray();
        if (named.Length == 0) return taken;
        var (own, all) = (named.Sum(b => Side(b.Head.X)) < 0 ? -1 : 1, taken.ToHashSet());
        int[] lone = [.. taken.Where(p => Of(p) == -own && !(twins[at[p][0]] is >= 0 and var twin && all.Contains(place[twin]))).Select(p => at[p][0])];
        _besides += $"; named on both sides: the {(own > 0 ? "left" : "right")} as told, the other with the bones across";
        if (lone.Length > 0) _besides += $"; {Steps.Of(lone.Length, "vertices")} there without a twin among them left as they are: vertices:{Look.Few([.. lone.Order().Select(v => $"{v}")], 12)}, {Near(lone)}";
        return [.. taken.Where(p => Of(p) != -own)];
    }

    // Head, or Head:0.7,LeftEar:0.3: bones by name, the last word of it is enough.
    private MeshWeight[] Given(Words words, string text)
    {
        var given = text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(one =>
        {
            var colon = one.LastIndexOf(':');
            var (name, much) = colon > 0 && Text.Number(one[(colon + 1)..], out var n) ? (one[..colon], n) : (one, 1f);
            var bone = Bones.Find(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Bones.Find(b => MeshWhole.LastOf(b.Name).Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArtException($"`{words.Text}`: no bone `{name}`: {Look.Few([.. Bones.Select(b => MeshWhole.LastOf(b.Name))], 40)}");
            return much > 0f ? new MeshWeight(bone.Name, much) : throw new ArtException($"`{words.Text}`: a weight is more than 0");
        }).ToArray();
        return MeshFile.NormaliseWeights(given) ?? throw new ArtException($"`{words.Text}`: to= needs a bone");
    }

    // As the nearest place on other faces of this mesh is weighted: a lining as its cloth. Of the corner's own limb
    // only: at a cuff or an arm's hidden top the cloth of the chest may lie nearer than the sleeve.
    private string Alike(Words words, string like, bool[] faces, int[] taken, int[] place, List<List<int>> at, float share, Dictionary<int, MeshWeight[]?> changed)
    {
        var (from, all, far) = (Only(words, like), Mesh.Faces.ToArray(), 0f);
        if (words.What.Exists(IsPoints))
        {
            // Points name no faces: what borders one of them is itself about to change.
            var own = taken.SelectMany(p => at[p]).ToHashSet();
            faces = [.. all.Select(f => f.Vertices.Any(own.Contains))];
        }
        var its = Enumerable.Range(0, all.Length).Where(f => from[f] && !faces[f]).ToArray();
        if (its.Length == 0) throw new ArtException($"`{words.Text}`: like={like} names only the faces that are to be changed");
        var others = its.Select(f => all[f]).ToArray();
        var limbs = words["limb"] == null || words.On("limb") ? Limbs(taken, at) : null;
        int[] main = limbs == null ? [] : [.. others.Select(f => Most(f.Vertices))];
        var none = new List<int>();
        foreach (var p in taken)
        {
            var here = Mesh.Vertices[at[p][0]];
            var bone = limbs?[p] ?? -1;
            var (f, off) = Choice.Nearest(Mesh, others, here, bone < 0 ? null : o => OneLimb(bone, main[o]));
            if (f < 0) { none.Add(at[p][0]); continue; }
            far = MathF.Max(far, off);
            changed[p] = MeshFile.LerpWeights(Mesh.WeightsOf(at[p][0]), WeightsAt(others[f], here), share);
        }
        if (changed.Count == 0) throw new ArtException($"`{words.Text}`: {(limbs == null ? $"{like} has no surface" : $"nothing of {like} hangs on the limb these hang on: limb=off takes the nearest of any")}");
        // Neighbours that went together and take after places that don't: a crack opens between them.
        var near = Blame.Near(Mesh, place, at.Count);
        MeshWeight[] Then(int p) => (changed.TryGetValue(p, out var its) ? its : Mesh.WeightsOf(at[p][0])) ?? [];
        int[] torn = [.. changed.Keys.Where(p => near[p].Any(o => InCommon(Then(p), Then(o)) is var now && now < 0.4f && now < InCommon(Mesh.WeightsOf(at[p][0]) ?? [], Mesh.WeightsOf(at[o][0]) ?? []) - 0.25f)).Select(p => at[p][0])];
        Tears |= torn.Length > 0;
        if (torn.Length > 0) Doubts.Add($"{torn.Length} now hang otherwise than those beside them, which they went with before, and may tear there: {string.Join("; ", Spots(torn, 3).Select(s => s.Said))}; fade=0.05 lets it run out over what lies beside, or undo=1 and `to=<bone> between=<place>:<place>`, a share that rises evenly");
        return FormattableString.Invariant($"weighted as {like} is there, at most {far * 1000f:0.#} mm away")
            + Limbless(limbs)
            + (none.Count == 0 ? "" : $"; {none.Count} found nothing of {like} on their own limb and keep their weights: {string.Join("; ", Spots(none, 3).Select(s => s.Said))} (limb=off: the nearest of any)");
    }

    // How much of two weightings goes with the same bones, 0 to 1.
    private static float InCommon(MeshWeight[] a, MeshWeight[] b) => a.Sum(w => MathF.Min(w.Weight, b.Where(o => o.Bone == w.Bone).Sum(o => o.Weight)));

    private const float Lining = 0.015f, Together = 0.8f;    // m between a cloth and its inner side; so much in common of what hung as one

    // The places of a cloth's inner side among these, each with the face of its outer side it lies on, and hangs as: smoothed by itself each
    // of the two goes its own way, and the one comes through the other. Inner: it looks toward the bone it hangs on, and the skin there is before it.
    private Dictionary<int, MeshFace> Inner(int[] taken, int[] place, List<List<int>> at)
    {
        var (found, all) = (new Dictionary<int, MeshFace>(), Mesh.Faces.ToArray());
        var (ways, by) = (new Vector3[at.Count], new Vector3[all.Length]);
        for (var f = 0; f < all.Length; f++)
        {
            if (!MeshFile.IsFaceUsable(all[f], place.Length)) continue;
            var area = Choice.Area(Mesh, all[f]);
            by[f] = area.LengthSquared() > 1e-20f ? Vector3.Normalize(area) : default;
            foreach (var v in all[f].Vertices) ways[place[v]] += area;
        }
        foreach (var p in taken)
        {
            if (ways[p].LengthSquared() < 1e-20f || Most([at[p][0]]) is not (>= 0 and var bone)) continue;
            var (here, way) = (Mesh.Vertices[at[p][0]], Vector3.Normalize(ways[p]));
            var rod = Vector3.Transform(Vector3.UnitY * Bones[bone].Length, MeshFile.BoneRestRotation(Bones[bone]));
            var on = Bones[bone].Head + rod * Math.Clamp(Vector3.Dot(here - Bones[bone].Head, rod) / MathF.Max(rod.LengthSquared(), 1e-12f), 0f, 1f);
            if (Vector3.Dot(here - on, way) >= 0f) continue;
            var (f, off) = Choice.Nearest(Mesh, all, here, o => Vector3.Dot(by[o], way) < -0.5f && Vector3.Dot(by[o], here - Mesh.Vertices[all[o].Vertices[0]]) < 1e-4f && !Array.Exists(all[o].Vertices, v => place[v] == p));
            if (f >= 0 && off < Lining && InCommon(Mesh.WeightsOf(at[p][0]) ?? [], WeightsAt(all[f], here) ?? []) > Together) found[p] = all[f];
        }
        return found;
    }

    // The bone each of these places hangs on most; -1: none that says what limb it is of. Where all of them hang on one
    // bone alone, that may be what somebody just made: it counts for what lies along that limb.
    private Dictionary<int, int> Limbs(int[] taken, List<List<int>> at)
    {
        var its = taken.ToDictionary(p => p, p => Most([at[p][0]]));
        if (taken.Any(p => Mesh.WeightsOf(at[p][0]) is { Length: > 1 }) || its.Values.Distinct().Count() > 1) return its;
        var rods = new List<(int Bone, Vector3 From, Vector3 To)>();
        for (var b = 0; b < Bones.Count; b++)
        {
            rods.Add((b, Bones[b].Head, Bones[b].Head + Vector3.Transform(Vector3.UnitY * Bones[b].Length, MeshFile.BoneRestRotation(Bones[b]))));
            for (var o = 0; o < Bones.Count; o++) if (Bones[o].Parent == Bones[b].Name && OneLimb(b, o)) rods.Add((b, Bones[b].Head, Bones[o].Head));
        }
        foreach (var p in taken)
        {
            var (bone, here) = (its[p], Mesh.Vertices[at[p][0]]);
            if (bone < 0) continue;
            float Far((int Bone, Vector3 From, Vector3 To) rod)
            {
                var way = rod.To - rod.From;
                return Vector3.Distance(here, rod.From + way * Math.Clamp(Vector3.Dot(here - rod.From, way) / MathF.Max(way.LengthSquared(), 1e-12f), 0f, 1f));
            }
            if (rods.Where(r => OneLimb(bone, r.Bone)).Min(Far) > 2f * rods.Min(Far)) its[p] = -1;
        }
        return its;
    }

    private static string Limbless(Dictionary<int, int>? limbs) => limbs?.Values.Count(b => b < 0) is > 0 and var none
        ? $"; {none} hang on no bone or on one far from them, which tells no limb: they took the nearest of any" : "";

    private int Most(IEnumerable<int> vertices) => vertices.SelectMany(v => Mesh.WeightsOf(v) ?? []).GroupBy(w => w.Bone).MaxBy(g => g.Sum(w => w.Weight)) is { } most ? Pairs.Find(most.Key) : -1;

    // The same bone, or the next of its chain. Where an arm or a leg begins at the trunk, the chain ends.
    private bool OneLimb(int a, int b)
    {
        if (a < 0 || b < 0 || a == b) return a == b;
        return (Bones[a].Parent == Bones[b].Name || Bones[b].Parent == Bones[a].Name) && (Pairs.Side(a) == Pairs.Side(b) || Pairs[a] == BoneSides.Untold || Pairs[b] == BoneSides.Untold);
    }

    private MeshWeight[]? WeightsAt(MeshFace face, Vector3 at, MeshFile? of = null)
    {
        var mesh = of ?? Mesh;
        var best = (Far: float.MaxValue, Weights: (MeshWeight[]?)null);
        foreach (var (i, j, k) in MeshImporter.Triangulate(Mesh.Vertices, face.Vertices, Choice.Normal(Mesh, face)))
        {
            var (a, b, c) = (Mesh.Vertices[face.Vertices[i]], Mesh.Vertices[face.Vertices[j]], Mesh.Vertices[face.Vertices[k]]);
            var on = Choice.OnTriangle(at, a, b, c);
            if (Vector3.Distance(on, at) is var far && far >= best.Far) continue;
            var normal = Vector3.Cross(b - a, c - a);
            var size = MathF.Max(normal.LengthSquared(), 1e-24f);
            var (u, v) = (Math.Clamp(Vector3.Dot(Vector3.Cross(c - b, on - b), normal) / size, 0f, 1f), Math.Clamp(Vector3.Dot(Vector3.Cross(a - c, on - c), normal) / size, 0f, 1f));
            var two = MeshFile.LerpWeights(mesh.WeightsOf(face.Vertices[i]), mesh.WeightsOf(face.Vertices[j]), u + v > 1e-6f ? v / (u + v) : 0f);
            best = (far, MeshFile.LerpWeights(two, mesh.WeightsOf(face.Vertices[k]), Math.Clamp(1f - u - v, 0f, 1f)));
        }
        return best.Weights;
    }

    private (List<MeshBone>? Of, BoneSides All) _sides;
    private BoneSides Pairs => (ReferenceEquals(_sides.Of, Bones) ? _sides : _sides = (Bones, MeshBone.SidesOf(Bones))).All;
    private readonly HashSet<string> _lone = new(StringComparer.Ordinal);       // bones it had to lay on the other side whose pair there cannot be told

    // The other side's bone. Where that cannot be told, the one of what it hangs on, and Finish says so.
    private string Opposite(string bone)
    {
        var at = Pairs.Find(bone);
        if (at < 0) return bone;
        if (Pairs[at] == BoneSides.Untold) _lone.Add(bone);
        return Pairs.Turn(at) is >= 0 and var other ? Bones[other].Name : bone;
    }

    // Two may come to one bone: a lock's and the head's it hangs on.
    private MeshWeight[]? Turned(MeshWeight[]? weights) => weights == null ? null
        : weights.All(w => Pairs.Told(w.Bone)) ? [.. weights.Select(w => w with { Bone = Opposite(w.Bone) })]
        : [.. weights.GroupBy(w => Opposite(w.Bone)).Select(g => new MeshWeight(g.Key, g.Sum(w => w.Weight)))];

    // As another mesh is weighted at that place of its body, laid onto this skeleton, however far beside it that lies
    // (MeshConvert's WeightReach). What the place alone can't say is told as a guess.
    // Bones of the other's own, a coat's hem, that would get a few points of a mesh whose others go where it hangs already. Where
    // much would go to new ones it is a mesh hung for the first time, and they are meant.
    private bool[] Strange(IEnumerable<float[]> given, List<MeshBone> bones)
    {
        var used = Enumerable.Range(0, Mesh.Vertices.Count).SelectMany(v => Mesh.WeightsOf(v) ?? []).Where(w => w.Weight >= Trace).Select(w => w.Bone).ToHashSet(StringComparer.Ordinal);
        var (sums, all) = (new float[bones.Count], 0f);
        foreach (var weights in given) for (var b = 0; b < bones.Count; b++) (sums[b], all) = (sums[b] + weights[b], all + weights[b]);
        var fresh = Enumerable.Range(0, bones.Count).Where(b => sums[b] > 0f && !used.Contains(bones[b].Name)).ToHashSet();
        var few = fresh.Sum(b => sums[b]) < all * 0.1f;
        return [.. Enumerable.Range(0, bones.Count).Select(b => few && fresh.Contains(b))];
    }

    private string Copied(Words words, string from, string? like, int[] taken, List<List<int>> at, float share, Dictionary<int, MeshWeight[]?> changed)
    {
        if (read == null) throw new ArtException($"`{words.Text}`: from= is not for here");
        var within = words.Number("within") ?? float.MaxValue;
        if (within <= 0f) throw new ArtException($"`{words.Text}`: within= is metres, more than 0");
        var (reference, list) = (read(from), Bones);
        int Index(string? name) => list.FindIndex(b => b.Name == name);
        var its = new CopyBones
        {
            Short = [.. list.Select(b => b.Name[(b.Name.LastIndexOf(':') + 1)..])], Head = [.. list.Select(b => b.Head)],
            Tail = [.. list.Select(b => b.Head + Vector3.Transform(Vector3.UnitY * b.Length, MeshFile.BoneRestRotation(b)))],
            Parent = [.. list.Select(b => Index(b.Parent))], Deform = [.. list.Select(b => b.Deform)],
        };
        bool[]? faces = null;
        if (like != null)
        {
            var theirs = MeshFile.Resolve(MeshFile.Load(reference.Path));
            faces = theirs.FaceCount == reference.File.Faces.Count && theirs.FaceCount > 0 ? new Steps(theirs, palette).Only(words, like) : throw new ArtException($"`{words.Text}`: {from} has no surface of its own to name faces of");
        }
        var mesh = RigMesh.Build(Mesh.Vertices, Mesh.Faces.Select(f => f.Vertices));
        var middle = Index(list.Find(b => ClipNames.Canonical(b.Name) == "hips")?.Name) is >= 0 and var hips ? list[hips].Head.X : (mesh.Min.X + mesh.Max.X) * 0.5f;
        var wanted = new bool[mesh.P.Length];
        foreach (var p in taken) wanted[mesh.Weld[at[p][0]]] = true;
        ReachField field;
        var limbs = words.On("limb") ? Limbs(taken, at) : null;
        int[]? held = null;
        if (limbs != null)
        {
            held = new int[mesh.P.Length];
            Array.Fill(held, -1);
            foreach (var p in taken) held[mesh.Weld[at[p][0]]] = limbs[p];
        }
        try { field = WeightReach.Find(reference, mesh, its, middle, wanted, within, faces == null ? null : f => faces[f], held == null ? null : (v, bone) => held[v] < 0 || OneLimb(held[v], bone)); }
        catch (InvalidDataException e) { throw new ArtException($"`{words.Text}`: {e.Message}"); }

        var (none, own, far, doubtful) = (new List<int>(), new List<int>(), new List<(int V, float Off)>(), new List<(int V, string Bone, string Other)>());
        var hang = new Dictionary<string, int>(StringComparer.Ordinal);
        var (strange, odd) = (Strange(taken.Select(p => field.W[mesh.Weld[at[p][0]]]).Where(w => w.Length > 0), list), new List<int>());
        foreach (var p in taken)
        {
            var (first, v) = (at[p][0], mesh.Weld[at[p][0]]);
            if (field.W[v].Length == 0) { none.Add(first); continue; }
            // What hangs on bones the other one hasn't stays on them.
            var his = new float[list.Count];
            foreach (var one in Mesh.WeightsOf(first) ?? []) if (Index(one.Bone) is >= 0 and var b) his[b] += one.Weight;
            if (strange.Any(b => b)) for (var b = 0; b < list.Count; b++) if (strange[b]) field.W[v][b] = 0f;
            if (strange.Any(b => b) && field.W[v].Sum() is var rest)
            {
                if (rest < 0.05f) { odd.Add(first); continue; }
                for (var b = 0; b < list.Count; b++) field.W[v][b] /= rest;
            }
            var kept = Enumerable.Range(0, list.Count).Where(b => !field.Fit.Mapped[b]).Sum(b => his[b]);
            if (kept > 0.99f) { own.Add(first); continue; }
            var there = Enumerable.Range(0, list.Count).Select(b => new MeshWeight(list[b].Name, field.Fit.Mapped[b] ? field.W[v][b] * MathF.Max(1f - kept, 0f) : his[b])).Where(w => w.Weight > 0f).ToArray();
            changed[p] = MeshFile.LerpWeights(Mesh.WeightsOf(first), there, share);
            far.Add((first, field.Far[v]));
            var most = MeshWhole.LastOf(list[Array.IndexOf(field.W[v], field.W[v].Max())].Name);
            hang[most] = hang.GetValueOrDefault(most) + 1;
            if (field.Rival[v] < Either) doubtful.Add((first, most, field.Other[v]));
            else if (field.Far[v] > Afar) doubtful.Add((first, most, ""));
        }
        if (changed.Count == 0)
            throw new ArtException(own.Count > 0 && none.Count == 0 ? $"`{words.Text}`: all of it hangs on bones {from} hasn't: to= first, then from="
                : $"`{words.Text}`: {from} has nothing{(within < float.MaxValue ? $" within {within * 100f:0.#} cm" : " with weights on a bone of this one")} there");
        var said = $"weighted as {from}{(like != null ? $"'s {like}" : "")} is there";
        var (near, beside) = (far.Count(f => f.Off <= 0.01f), far.Count(f => f.Off is > 0.01f and <= Reached));
        said += $": {near} lie within 1 cm of it{(beside > 0 ? $", {beside} within {Reached * 100f:0} cm" : "")}";
        if (far.Where(f => f.Off > Reached).ToArray() is { Length: > 0 } reached)
            said += $", {reached.Length} had to reach farther, the farthest {string.Join("; ", Farthest(reached).Select(f => FormattableString.Invariant($"{f.Off * 100f:0.#} cm at {Mesh.Vertices[f.V].X:0.###},{Mesh.Vertices[f.V].Y:0.###},{Mesh.Vertices[f.V].Z:0.###}")))}";
        said += $"; now hung most on {Look.Few([.. hang.OrderByDescending(h => h.Value).Select(h => $"{h.Key} {h.Value}")], 12)}";
        if (none.Count > 0) said += $"; {none.Count} left as they were, nothing of it is {(within < float.MaxValue ? "so near" : limbs != null ? "on their own limb" : "like them")}: {string.Join("; ", Spots(none, 3).Select(s => s.Said))}";
        said += Limbless(limbs);
        if (strange.Any(b => b)) said += $"; nothing given to {Look.Few([.. Enumerable.Range(0, list.Count).Where(b => strange[b]).Select(b => MeshWhole.LastOf(list[b].Name))], 6)}, on which nothing here hung{(odd.Count > 0 ? $", so {odd.Count} stay as they were" : "")}";
        if (own.Count > 0) said += $"; {own.Count} left on bones {from} hasn't";
        // Joined to what was not named: that kept its weights.
        float[] Now(int v, Dictionary<int, MeshWeight[]?> now) => [.. list.Select(b => (now.TryGetValue(v, out var w) ? w : Mesh.WeightsOf(v))?.Where(x => x.Bone == b.Name).Sum(x => x.Weight) ?? 0f)];
        var (set, whose) = (changed.SelectMany(c => at[c.Key].Select(v => (v, c.Value))).ToDictionary(c => c.v, c => c.Value), new Dictionary<int, int>());
        for (var v = 0; v < Mesh.Vertices.Count; v++) whose.TryAdd(mesh.Weld[v], v);
        int[] torn = [.. changed.Keys.Select(p => at[p][0]).Where(v => mesh.Adj[mesh.Weld[v]].Any(o => !wanted[o] && WeightReach.Alike(Now(v, set), Now(whose[o], set)) < 0.4f))];
        if (torn.Length > 0) Doubts.Add($"{torn.Length} are joined to vertices that were not named and hang otherwise, and may tear there: {string.Join("; ", Spots(torn, 3).Select(s => s.Said))}; `weights points near:... smooth=3`");
        if (doubtful.Count > 0)
        {
            var guess = doubtful.ToDictionary(d => d.V);
            var spots = Spots([.. guess.Keys], 6);
            var lines = spots.Select(s =>
            {
                var (bone, other) = s.Its.Select(v => (guess[v].Bone, guess[v].Other)).GroupBy(d => d).MaxBy(g => g.Count())!.Key;
                return $"{s.Said}: hung on {bone}{(other.Length > 0 ? $", {other} is about as near" : $", more than {Afar * 100f:0} cm off")}";
            }).ToArray();
            var rest = doubtful.Count - spots.Sum(s => s.Its.Length);
            Doubts.Add($"A GUESS at {doubtful.Count} of {Of(far.Count, "vertices")}, look at them bent (`look ... bend=LeftArm:40` or a clip, close=near:...):{string.Concat(lines.Select(l => "\n    " + l))}{(rest > 0 ? $"\n    and {rest} elsewhere" : "")}"
                + $"\n  wrong ones: again with like=<the faces of {from} that are the same cloth>, or `weights points near:... to=<bone>`, then smooth=2");
        }
        return said;
    }

    private const float Either = 1.25f, Afar = 0.06f, Reached = 0.03f;      // another part's surface counts so little farther; metres

    // The three that reached farthest, not side by side.
    private IEnumerable<(int V, float Off)> Farthest((int V, float Off)[] reached)
    {
        for (var (left, n) = (reached, 0); left.Length > 0 && n < 3; n++)
        {
            var most = left.MaxBy(f => f.Off);
            yield return most;
            left = [.. left.Where(f => Vector3.Distance(Mesh.Vertices[f.V], Mesh.Vertices[most.V]) > 0.1f)];
        }
    }

    // Where most of these lie, a hand's breadth each, in the words an edit takes for it.
    private List<(int[] Its, string Said)> Spots(IEnumerable<int> vertices, int most)
    {
        const float Wide = 0.06f;
        var (left, spots) = (vertices.ToList(), new List<(int[], string)>());
        while (left.Count > 0 && spots.Count < most)
        {
            var middle = Mesh.Vertices[left.MaxBy(v => left.Count(o => Vector3.DistanceSquared(Mesh.Vertices[o], Mesh.Vertices[v]) < Wide * Wide))];
            int[] its = [.. left.Where(o => Vector3.DistanceSquared(Mesh.Vertices[o], middle) < Wide * Wide)];
            left.RemoveAll(its.Contains);
            spots.Add((its, FormattableString.Invariant($"{its.Length} at near:{middle.X:0.###},{middle.Y:0.###},{middle.Z:0.###},{Wide}")));
        }
        return spots;
    }

    // New edges so short that a joint's turn tears them.
    private void Slivers(MeshEdit edit, IEnumerable<int> faces)
    {
        var size = MathF.Min(Sliver, Mesh.Vertices.Aggregate(Box.Empty, (box, v) => box.With(v)).Size.Length() * 0.003f);
        var known = Edges().Keys.ToHashSet();
        var found = new HashSet<(int, int)>();
        foreach (var f in faces.Distinct().Where(edit.IsFaceLive))
            for (var (v, k) = (edit.FaceVertices(f), 0); k < v.Length; k++)
                if (MeshTopology.Key(v[k], v[(k + 1) % v.Length]) is var key && !known.Contains(key) && Vector3.Distance(edit.Position(key.Item1), edit.Position(key.Item2)) < size) found.Add(key);
        if (found.Count == 0) return;
        var middle = found.Aggregate(Box.Empty, (box, e) => box.With(edit.Position(e.Item1))).Middle;
        _besides += FormattableString.Invariant($"; {Of(found.Count, "edges")} shorter than {size * 1000f:0.#} mm {(found.Count == 1 ? "is" : "are")} new, about {middle.X:0.###},{middle.Y:0.###},{middle.Z:0.###}: undo=1 and a larger snap= takes the corner beside it instead");
    }

    private const float Sliver = 0.005f;                // m, on a body

    private void Cut(Words words)
    {
        var faces = Faces(words);
        var axis = Axis(words, words["across"] ?? throw new ArtException($"`{words.Text}`: cut needs across=x|y|z and at=, or line=x,y,z:x,y,z view=front"));
        var at = words.Number("at") ?? throw new ArtException($"`{words.Text}`: cut needs at=");
        var edit = Begin();
        var cuts = new Dictionary<(int, int), int>();
        var chosen = Numbers(faces).Where(edit.IsFaceLive).ToArray();
        // A corner so near the cut along one of its edges is on it, when that is asked for: across a row or the middle it has to be exact.
        var near = new HashSet<int>();
        float Side(int v) => near.Contains(v) || edit.Position(v)[axis] - at is var d && MathF.Abs(d) < 1e-4f ? 0f : edit.Position(v)[axis] - at;
        if (words.Number("snap") is { } snap)
            foreach (var f in chosen)
                for (var (v, i) = (edit.FaceVertices(f), 0); i < v.Length; i++)
                {
                    var (a, b) = (edit.Position(v[i]), edit.Position(v[(i + 1) % v.Length]));
                    if ((a[axis] - at) * (b[axis] - at) >= 0f) continue;
                    var (t, size) = ((a[axis] - at) / (a[axis] - b[axis]), Vector3.Distance(a, b));
                    if (MathF.Min(t, 1f - t) * size <= snap) near.Add(t < 0.5f ? v[i] : v[(i + 1) % v.Length]);
                }
        foreach (var f in chosen)
        {
            var corners = edit.FaceVertices(f);
            for (var i = 0; i < corners.Length; i++)
            {
                var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
                if (Side(a) * Side(b) >= 0 || cuts.ContainsKey(MeshTopology.Key(a, b))) continue;
                (a, b) = MeshTopology.Key(a, b);
                var t = Side(a) / (Side(a) - Side(b));
                var sharp = edit.IsSharp(a, b);
                var v = edit.AddVertexBetween(a, b, t, Rounded(Vector3.Lerp(edit.Position(a), edit.Position(b), t)));
                cuts[(a, b)] = v;
                if (sharp) { edit.SetSharp(a, v, true); edit.SetSharp(v, b, true); }
            }
        }
        // Every face on a cut edge takes the new corner, so that nothing opens.
        var corner = new List<int>();
        var tones = new List<float>();
        var split = 0;
        var (touched, left) = (cuts.Keys.SelectMany(e => edit.VertexFaces(e.Item1).Where(f => edit.HasEdge(f, e.Item1, e.Item2))).ToHashSet(), new List<int>());
        foreach (var f in touched.Union(chosen).ToArray())
        {
            (corner, tones) = ([], []);
            var old = edit.FaceVertices(f);
            for (var i = 0; i < old.Length; i++)
            {
                var (a, b) = (old[i], old[(i + 1) % old.Length]);
                corner.Add(a);
                tones.Add(edit.CornerTone(f, i));
                if (!cuts.TryGetValue(MeshTopology.Key(a, b), out var v)) continue;
                corner.Add(v);
                var t = Vector3.Distance(edit.Position(a), edit.Position(v)) / MathF.Max(Vector3.Distance(edit.Position(a), edit.Position(b)), 1e-9f);
                tones.Add(MeshFile.RoundTone(edit.CornerTone(f, i) + (edit.CornerTone(f, (i + 1) % old.Length) - edit.CornerTone(f, i)) * t));
            }
            var on = Enumerable.Range(0, corner.Count).Where(i => Side(corner[i]) == 0f || cuts.ContainsValue(corner[i])).ToArray();
            var crosses = corner.Exists(v => Side(v) > 0) && corner.Exists(v => Side(v) < 0);
            if (!faces[f] || !crosses || on.Length != 2 || on[1] - on[0] == 1 || on[1] - on[0] == corner.Count - 1)
            {
                if (corner.Count > old.Length) edit.SetFace(f, [.. corner], [.. tones]);
                continue;
            }
            edit.SetFace(f, [.. corner[on[0]..(on[1] + 1)]], [.. tones[on[0]..(on[1] + 1)]]);
            left.Add(edit.AddFace(f, [.. corner[on[1]..], .. corner[..(on[0] + 1)]], [.. tones[on[1]..], .. tones[..(on[0] + 1)]]));
            left.Add(f);
            split++;
        }
        // Cut there before, or the place is wrong.
        if (split == 0 && chosen.Any(f => edit.FaceVertices(f) is var v && Enumerable.Range(0, v.Length).Any(i => Side(v[i]) == 0f && Side(v[(i + 1) % v.Length]) == 0f))) throw Idle(words, $"there is an edge along {"xyz"[axis]} = {at} already, and no face of these crosses it", null);
        if (split == 0) throw new ArtException($"`{words.Text}`: no face of these crosses {"xyz"[axis]} = {at}");
        Slivers(edit, left);
        Commit(edit, left, $"{Of(split, "faces")} cut in two");
    }

    private bool[] Only(int[] which)
    {
        var faces = new bool[Mesh.FaceCount];
        foreach (var f in which) faces[f] = true;
        return faces;
    }
}
