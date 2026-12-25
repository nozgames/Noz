//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two edits of one .mesh put together: mine (the editor's, not saved yet, or an undo step's) and
//  theirs (the file another program wrote), both made from the same base. So a person and an agent
//  can work on one mesh (docs/MeshFormat.md "Two at one mesh").
//
//    what only one side changed    is that side's
//    what both changed             is mine, and theirs is named in Clashes: a vertex moved by both,
//                                  a face coloured by both, a socket put in two places
//    refused (Text null, Why)      where the two surfaces can't be put together without losing some
//                                  of mine or leaving a hole or a double face: both cut the same
//                                  face up, or theirs took away what mine moved or painted
//
//    given back                 faces one side only joined (triangles to quads), where the other changed
//                                  what lay there (MeshMergeJoins.cs)
//
//  The surface: most vertices have no name, only their place in the list, and an edit renumbers them. So each
//  side's vertices are matched with the base's first (Match: the ones left where they were, in
//  order, then what lies between them by nearness), and faces are compared by the vertices they
//  join. A face whose corners changed is one gone and one new. Everything else in the file (rig,
//  sockets, props, effects ...) is merged as text nodes, found by their name and first word.
//

using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public static partial class MeshMerge
{
    public sealed record Result(string? Text, List<string> Clashes, string Why = "")
    {
        public bool Merged => Text != null;
    }

    private sealed class Refusal(string why) : Exception(why);

    private sealed record Face
    {
        public required int[] Corners;      // merged vertex ids, the lowest first
        public required int First;          // which of them its line begins with
        public required string Key;
        public required string Group;
        public required string Gradient;
        public required string Tones;       // one number, or one a corner
        public required string Smooth;
        public required string Plane { get; set; }
        public int[] Written() => [.. Corners[First..], .. Corners[..First]];
        public string Tone(int corner) => Tones.Split(' ') is { Length: > 1 } each ? each[corner] : Tones;
        public bool SameLook(Face other) => Plane == other.Plane && Group == other.Group && Gradient == other.Gradient && Tones == other.Tones && Smooth == other.Smooth;
    }

    private sealed class Side
    {
        public required KdlDocument Document;
        public List<Vector3> Positions = [];
        public List<string> Weights = [];
        public List<string> Names = [];                         // "" for none
        public int[] Ids = [];                                  // merged id of each vertex, in the file's order
        public readonly Dictionary<int, int> IndexOf = [];      // and back
        public readonly List<Face> Faces = [];
        public readonly Dictionary<string, Face> ByKey = [];
        public readonly List<(string Key, KdlNode Node)> Groups = [];
        public readonly HashSet<(int, int)> Sharp = [];

        public bool Has(int id) => IndexOf.ContainsKey(id);
        public Vector3 Position(int id) => Positions[IndexOf[id]];
        public string Weight(int id) => Weights[IndexOf[id]];
        public string Name(int id) => Names[IndexOf[id]];
    }

    // An open mesh whose file another program changed is put together with it (MeshDocument.Merge),
    // and so are its clips' files (MeshDocument.MergeClip, AnimMerge) and an open effect (Vfx3DMerge)
    // or level (LevelMerge).
    public static void Register()
    {
        MeshDocument.Merge = (from, mine, theirs, path) =>
        {
            var result = Merge(from, mine, theirs, path);
            return (result.Text, result.Clashes, result.Why);
        };
        MeshDocument.MergeClip = AnimMerge.Merge;
        Vfx3DDocument.Merge = (from, mine, theirs) =>
        {
            var result = Vfx3DMerge.Merge(from, mine, theirs);
            return (result.Text, result.Clashes, result.Why);
        };
        LevelDocument.Merge = (from, mine, theirs, path) =>
        {
            var result = LevelMerge.Merge(from, mine, theirs, path);
            return (result.Text, result.Clashes, result.Why);
        };
    }

    // The three as texts of the file at `path` (its parent and items are found from there).
    public static Result Merge(string baseText, string mine, string theirs, string path) => Merge(baseText, mine, theirs, path, false);

    // What was done to a mesh (from `before` to `after`) done to one that was made out of it by moving and painting: another
    // face of the same head. A vertex moved in both is moved by both, and what is new goes as far as what it hangs on.
    // A face cut there keeps, in its pieces, the paint it has here.
    public static Result Carry(string before, string variation, string after, string path) => Merge(before, variation, after, path, true);

    private static Result Merge(string baseText, string mine, string theirs, string path, bool carry)
    {
        var clashes = new List<string>();
        try
        {
            var b = Read(baseText, path);
            var m = Read(mine, path);
            var t = Read(theirs, path);
            var (textB, textM, textT) = (KdlWriter.Write(b.Document), KdlWriter.Write(m.Document), KdlWriter.Write(t.Document));
            if (textT == textB || textT == textM) return new Result(textM, clashes);
            if (textM == textB) return new Result(textT, clashes);

            Number(b, m, t, carry);
            var document = new KdlDocument { Version = MeshFile.FormatVersion, NewLine = m.Document.NewLine };
            foreach (var node in MergeLists(Others(b), Others(m), Others(t), "", clashes)) document.Add(node);
            MergeSurface(document, b, m, t, clashes, carry ? new Moved(Moves(b, m, t, false), Moves(b, t, m, true)) : null);
            return new Result(MeshFile.Parse(KdlWriter.Write(document), path).Write(), clashes);
        }
        catch (Exception e) when (e is Refusal or KdlException or InvalidDataException)
        {
            return new Result(null, clashes, e.Message);
        }
    }

    // ---- reading ----

    private static bool IsSurface(KdlNode node) => node.Name is "vertices" or "faces" or "edges";
    private static List<KdlNode> Others(Side side) => [.. side.Document.Nodes.Where(n => !IsSurface(n) && n.Name != KdlDocument.VersionNode)];

    private static Side Read(string text, string path)
    {
        var side = new Side { Document = KdlDocument.Parse(MeshFile.Parse(text, path).Write(), path) };
        foreach (var list in side.Document.Nodes.Where(n => n.Name == "vertices"))
            foreach (var v in list.Children ?? [])
            {
                side.Positions.Add(new Vector3(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2)));
                side.Weights.Add(string.Join("\n", (v.Children ?? []).Select(KdlWriter.WriteNode)));
                side.Names.Add(v.PropString("name", ""));
            }
        return side;
    }

    private static string Text(KdlValue value)
    {
        var text = new StringBuilder();
        KdlWriter.WriteValue(text, value);
        return text.ToString();
    }

    // ---- which vertex is which ----

    // The base's vertices are 0.. in its order; a side's own follow.
    // carry: a side with the same faces of the same corners has the same vertices, however far they moved.
    private static void Number(Side b, Side m, Side t, bool carry)
    {
        var next = b.Positions.Count;
        b.Ids = [.. Enumerable.Range(0, next)];
        foreach (var side in (Side[])[m, t])
        {
            side.Ids = carry && SameFaces(b, side) ? [.. b.Ids] : MeshMatch.Match(b.Positions, side.Positions, i => b.Names[i], i => side.Names[i]);
            for (var i = 0; i < side.Ids.Length; i++)
                if (side.Ids[i] < 0) side.Ids[i] = next++;
        }
        foreach (var side in (Side[])[b, m, t])
        {
            for (var i = 0; i < side.Ids.Length; i++) side.IndexOf[side.Ids[i]] = i;
            ReadFaces(side);
        }
    }

    private static Vector3 Rounded(Vector3 p) => new(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));

    private static bool SameFaces(Side a, Side b)
    {
        static IEnumerable<int> Corners(Side side) => side.Document.Nodes.Where(n => n.Name == "faces").SelectMany(n => n.Children ?? []).SelectMany(f => Enumerable.Range(0, f.ArgCount).Select(f.GetInt).Append(-1));
        return a.Positions.Count == b.Positions.Count && Corners(a).SequenceEqual(Corners(b));
    }

    private sealed record Moved(Dictionary<int, Vector3> ByMine, Dictionary<int, Vector3> ByTheirs);

    // How far `by` moved each vertex of the base; one that only `own` has goes with those it is joined to, the nearer the more.
    // whole: a piece of it that hangs on none of them goes with the nearest, else it stays where it was made.
    private static Dictionary<int, Vector3> Moves(Side b, Side by, Side own, bool whole)
    {
        var moves = b.Ids.Where(by.Has).ToDictionary(id => id, id => by.Position(id) - b.Position(id));
        var near = new Dictionary<int, HashSet<int>>();
        foreach (var (from, to) in own.Faces.SelectMany(Edges))
            foreach (var (one, other) in ((int, int)[])[(from, to), (to, from)])
                if (!moves.ContainsKey(one)) (near.TryGetValue(one, out var its) ? its : near[one] = []).Add(other);
        while (near.Count > 0)
        {
            var next = new List<(int Id, Vector3 Move)>();
            foreach (var (id, its) in near)
            {
                var (sum, all) = (Vector3.Zero, 0f);
                foreach (var other in its)
                    if (moves.TryGetValue(other, out var move))
                    {
                        var share = 1f / MathF.Max(Vector3.Distance(own.Position(id), own.Position(other)), 1e-5f);
                        (sum, all) = (sum + move * share, all + share);
                    }
                if (all > 0f) next.Add((id, sum / all));
            }
            if (next.Count == 0)
            {
                var known = moves.Keys.Where(own.Has).ToArray();
                if (!whole || known.Length == 0) break;
                next.AddRange(near.Keys.Select(id => (id, moves[known.MinBy(k => Vector3.DistanceSquared(own.Position(k), own.Position(id)))])));
            }
            foreach (var (id, move) in next) { moves[id] = move; near.Remove(id); }
        }
        return moves;
    }

    private static void ReadFaces(Side side)
    {
        var seen = new Dictionary<string, int>();
        foreach (var node in side.Document.Nodes)
        {
            if (node.Name == "edges")
                foreach (var sharp in node.Children ?? [])
                    if (sharp.ArgCount == 2) side.Sharp.Add(MeshTopology.Key(Id(sharp.GetInt(0)), Id(sharp.GetInt(1))));
            if (node.Name != "faces") continue;
            var part = node.PropString("part", "");
            var group = $"{part}#{Times(seen, "g " + part)}";
            side.Groups.Add((group, node));
            foreach (var f in node.Children ?? [])
            {
                if (f.ArgCount == 0) continue;
                var corners = new int[f.ArgCount];
                for (var i = 0; i < corners.Length; i++) corners[i] = Id(f.GetInt(i));
                var first = Array.IndexOf(corners, corners.Min());
                corners = [.. corners[first..], .. corners[..first]];
                var tones = f.Child("tone")?.Args.Select(Text).ToArray();
                if (tones?.Length == corners.Length) tones = [.. tones[first..], .. tones[..first]];
                var key = string.Join(' ', corners);
                var twin = Times(seen, "f " + key);
                var face = new Face
                {
                    Corners = corners,
                    First = (corners.Length - first) % corners.Length,
                    Key = twin == 0 ? key : $"{key} #{twin}",
                    Group = group,
                    Gradient = f.PropString("gradient", ""),
                    Tones = tones != null ? string.Join(' ', tones) : f.Prop("tone") is { } tone ? Text(tone) : "",
                    Smooth = f.Prop("smooth") is { } smooth ? Text(smooth) : "",
                    Plane = f.PropString("plane", ""),
                };
                side.Faces.Add(face);
                side.ByKey[face.Key] = face;
            }
        }

        int Id(int index) => (uint)index < (uint)side.Ids.Length ? side.Ids[index] : throw new Refusal($"a face or an edge names vertex {index}, which isn't there");
        static int Times(Dictionary<string, int> seen, string key) => seen[key] = seen.TryGetValue(key, out var n) ? n + 1 : 0;
    }

    // ---- the surface ----

    private static void MergeSurface(KdlDocument document, Side b, Side m, Side t, List<string> clashes, Moved? carried)
    {
        GiveWay(b, m, t, carried != null, clashes);
        RefuseTwoCuts(b, m, t);

        var (faces, pieces) = (new List<Face>(), new HashSet<string>(StringComparer.Ordinal));
        foreach (var mine in m.Faces)
        {
            if (!b.ByKey.TryGetValue(mine.Key, out var old))
            {
                // Carried: two triangles here where the base has their quad take what was done to the quad.
                var whole = carried == null ? null : b.Faces.Find(f => mine.Corners.Length < f.Corners.Length && !m.ByKey.ContainsKey(f.Key) && Array.TrueForAll(mine.Corners, f.Corners.Contains));
                if (whole != null && t.ByKey.TryGetValue(whole.Key, out var done))
                {
                    pieces.Add(whole.Key);
                    faces.Add(Piece(whole, mine, done));
                }
                else faces.Add(mine);
                continue;
            }
            if (t.ByKey.TryGetValue(mine.Key, out var other)) { faces.Add(Look(old, mine, other, clashes)); continue; }
            if (carried == null && !mine.SameLook(old)) throw new Refusal($"theirs took away or cut a face that mine painted ({Where(m, mine)})");
        }
        var cut = carried == null ? [] : b.Faces.Where(f => !t.ByKey.ContainsKey(f.Key) && m.ByKey.ContainsKey(f.Key)).ToList();
        foreach (var other in t.Faces)
        {
            if (m.ByKey.ContainsKey(other.Key)) continue;
            if (!b.ByKey.TryGetValue(other.Key, out var old)) faces.Add(CutFrom(b, cut, t, other) is { } whole ? Look(whole, m.ByKey[whole.Key], other, clashes) : other);
            else if (!other.SameLook(old) && !pieces.Contains(other.Key)) clashes.Add($"a face mine took away was painted by theirs ({Where(t, other)})");
        }

        var used = new HashSet<int>(faces.SelectMany(f => f.Corners));
        var kept = new List<int>();
        foreach (var id in m.Ids)
        {
            if (!b.Has(id) || t.Has(id) || used.Contains(id)) { kept.Add(id); continue; }
            if (carried == null && m.Position(id) != b.Position(id)) throw new Refusal($"theirs took away a vertex that mine moved ({At(m.Position(id))})");
        }
        foreach (var id in t.Ids)
            if (!m.Has(id) && (!b.Has(id) || used.Contains(id))) kept.Add(id);
        foreach (var id in b.Ids)
            if (carried == null && !m.Has(id) && t.Has(id) && !used.Contains(id) && t.Position(id) != b.Position(id))
                clashes.Add($"a vertex mine took away was moved by theirs ({At(t.Position(id))})");

        RefuseBrokenSurface(faces, b, m, t);

        var index = new Dictionary<int, int>();
        var vertices = new KdlNode("vertices") { Children = [] };
        var movedByBoth = 0;
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in kept)
        {
            index[id] = index.Count;
            var position = Three(Position(b), Position(m), Position(t), out var clash);
            if (carried != null)
            {
                // A vertex of the base that one side took away has its place from the other alone, as one that is new there has.
                if ((clash || !m.Has(id)) && t.Has(id) && carried.ByMine.TryGetValue(id, out var move)) position = Rounded(t.Position(id) + move);
                else if (!t.Has(id) && carried.ByTheirs.TryGetValue(id, out move)) position = Rounded(m.Position(id) + move);
            }
            else if (clash && movedByBoth++ < 8) clashes.Add($"a vertex moved by both ({At(m.Position(id))} is mine, {At(t.Position(id))} theirs)");
            var weights = Three(Weight(b), Weight(m), Weight(t), out clash).Text;
            if (clash) clashes.Add($"the weights of a vertex changed by both ({At(position)})");
            var name = Three(Name(b), Name(m), Name(t), out clash).Text;
            if (clash) clashes.Add($"a corner named by both (`{Name(m)?.Text}` is mine, `{Name(t)?.Text}` theirs)");
            var v = new KdlNode("v", KdlValue.FromNumber(position.X), KdlValue.FromNumber(position.Y), KdlValue.FromNumber(position.Z));
            if (name.Length > 0 && named.Add(name)) v.SetProp("name", name);
            else if (name.Length > 0) clashes.Add($"both gave the name `{name}` to a corner: the one at {At(position)} has none now");
            if (weights.Length > 0)
            {
                v.InlineChildren = true;
                foreach (var w in KdlDocument.Parse(weights).Nodes) v.AddChild(w);
            }
            vertices.AddChild(v);

            Vector3? Position(Side side) => side.Has(id) ? side.Position(id) : null;
            Words? Name(Side side) => side.Has(id) ? new Words(side.Name(id)) : null;
            Words? Weight(Side side) => side.Has(id) ? new Words(side.Weight(id)) : null;
        }
        if (movedByBoth > 8) clashes.Add($"and {movedByBoth - 8} more vertices moved by both");
        if (vertices.Children!.Count > 0 || m.Document.Nodes.Exists(n => n.Name == "vertices")) document.Add(vertices);

        foreach (var (group, node) in m.Groups.Concat(t.Groups.Where(g => !m.Groups.Exists(own => own.Key == g.Key))))
        {
            var its = faces.Where(f => f.Group == group).ToList();
            if (its.Count == 0 && !m.Groups.Exists(g => g.Key == group)) continue;
            var old = b.Groups.Find(g => g.Key == group).Node;
            var other = t.Groups.Find(g => g.Key == group).Node;
            var head = Bare(node);
            if (old != null && other != null) MergeProps(head, Bare(old), Bare(node), Bare(other), $"part {node.PropString("part", "(no name)")}", clashes);
            head.Children = [];
            foreach (var face in its) head.AddChild(FaceNode(face, index));
            document.Add(head);
        }

        var edges = new HashSet<(int, int)>(faces.SelectMany(Edges).Select(e => MeshTopology.Key(e.A, e.B)));
        var sharp = new KdlNode("edges") { Children = [] };
        foreach (var edge in m.Sharp.Union(t.Sharp))
        {
            var (inB, inM, inT) = (b.Sharp.Contains(edge), m.Sharp.Contains(edge), t.Sharp.Contains(edge));
            if (inB && !(inM && inT)) continue;         // one side cleared it
            if (!edges.Contains(edge) || !index.TryGetValue(edge.Item1, out var from) || !index.TryGetValue(edge.Item2, out var to)) continue;
            sharp.AddChild(new KdlNode("sharp").AddArg(from).AddArg(to));
        }
        if (sharp.Children!.Count > 0) document.Add(sharp);
    }

    // A face both sides cut up, or one cut up and the other took away: whose pieces are they?
    private static void RefuseTwoCuts(Side b, Side m, Side t)
    {
        foreach (var old in b.Faces)
        {
            if (m.ByKey.ContainsKey(old.Key) || t.ByKey.ContainsKey(old.Key)) continue;
            foreach (var (side, other) in ((Side, Side)[])[(m, t), (t, m)])
                foreach (var face in side.Faces)
                    if (!b.ByKey.ContainsKey(face.Key) && !other.ByKey.ContainsKey(face.Key) && face.Corners.Count(old.Corners.Contains) >= 2)
                        throw new Refusal($"both changed the corners of one face ({Where(b, old)})");
        }
    }

    // No edge may be used twice the same way, or lie open, that wasn't so on either side.
    private static void RefuseBrokenSurface(List<Face> faces, Side b, Side m, Side t)
    {
        var (all, ofM, ofT, ofB) = (Count(faces), Count(m.Faces), Count(t.Faces), Count(b.Faces));
        foreach (var ((from, to), count) in all)
        {
            if (count > 1 && ofM.GetValueOrDefault((from, to)) < 2 && ofT.GetValueOrDefault((from, to)) < 2)
                throw new Refusal($"two faces would lie on one another ({Place(from)})");
            if (all.ContainsKey((to, from))) continue;
            if (Open(ofM) || Open(ofT) || Open(ofB)) continue;
            throw new Refusal($"a hole would open ({Place(from)})");

            bool Open(Dictionary<(int, int), int> of) => of.ContainsKey((from, to)) && !of.ContainsKey((to, from));
        }

        string Place(int id) => At(m.Has(id) ? m.Position(id) : t.Position(id));
        static Dictionary<(int, int), int> Count(List<Face> faces)
        {
            var count = new Dictionary<(int, int), int>();
            foreach (var face in faces)
                foreach (var edge in Edges(face)) count[edge] = count.GetValueOrDefault(edge) + 1;
            return count;
        }
    }

    private static IEnumerable<(int A, int B)> Edges(Face face)
    {
        for (var i = 0; i < face.Corners.Length; i++) yield return (face.Corners[i], face.Corners[(i + 1) % face.Corners.Length]);
    }

    // Which of the faces that theirs cut this new one was a piece of.
    private static Face? CutFrom(Side b, List<Face> cut, Side t, Face piece)
    {
        static Vector3 Middle(Side side, Face face) => face.Corners.Aggregate(Vector3.Zero, (sum, id) => sum + side.Position(id)) / face.Corners.Length;
        var at = Middle(t, piece);
        return cut.Where(f => f.SameLook(piece) || f.Corners.Count(piece.Corners.Contains) >= 2)
            .OrderByDescending(f => f.SameLook(piece)).ThenByDescending(f => f.Plane == piece.Plane).ThenByDescending(f => f.Corners.Count(piece.Corners.Contains)).ThenBy(f => Vector3.Distance(Middle(b, f), at)).FirstOrDefault();
    }

    // A piece of a face, with what was changed on the whole one where the piece looked like it.
    private static Face Piece(Face old, Face mine, Face done)
    {
        string[] tones = [.. mine.Corners.Select((id, k) => (Was: old.Tone(Array.IndexOf(old.Corners, id)), Its: mine.Tone(k), Now: done.Tone(Array.IndexOf(done.Corners, id)))).Select(c => c.Its == c.Was ? c.Now : c.Its)];
        return mine with
        {
            Group = mine.Group == old.Group ? done.Group : mine.Group, Gradient = mine.Gradient == old.Gradient ? done.Gradient : mine.Gradient,
            Smooth = mine.Smooth == old.Smooth ? done.Smooth : mine.Smooth, Plane = mine.Plane == old.Plane ? done.Plane : mine.Plane,
            Tones = tones.Distinct().Count() == 1 ? tones[0] : string.Join(' ', tones),
        };
    }

    // The look of three, on the corners theirs has: a face cut by theirs takes the paint mine gave the whole one.
    private static Face Look(Face old, Face mine, Face other, List<string> clashes)
    {
        mine = other.Key == mine.Key && mine.First == old.First && other.First != old.First ? mine with { First = other.First } : mine;
        if (other.Key == mine.Key && (other.SameLook(old) || other.SameLook(mine))) return mine;
        var clash = false;
        var face = new Face { Corners = other.Corners, First = other.Key == mine.Key ? mine.First : other.First, Key = other.Key, Group = Pick(old.Group, mine.Group, other.Group), Gradient = Pick(old.Gradient, mine.Gradient, other.Gradient),
            Tones = Pick(old.Tones, mine.Tones, other.Tones), Smooth = Pick(old.Smooth, mine.Smooth, other.Smooth), Plane = mine.Plane };
        if (clash) clashes.Add($"a face painted by both (`{mine.Gradient}` {mine.Tones} is mine, `{other.Gradient}` {other.Tones} theirs)");
        clash = false;
        face.Plane = Pick(old.Plane, mine.Plane, other.Plane);
        if (clash) clashes.Add($"a face put in another plane by both (`{mine.Plane}` is mine, `{other.Plane}` theirs)");
        // A tone a corner is of the corners the whole face had.
        if (face.Key != mine.Key && face.Tones == mine.Tones && mine.Tones.Contains(' ')) face.Tones = other.Tones;
        return face;

        string Pick(string was, string a, string b)
        {
            if (a == was) return b;
            clash |= b != was && b != a;
            return a;
        }
    }

    private static KdlNode FaceNode(Face face, Dictionary<int, int> index)
    {
        var f = new KdlNode("f");
        // As it was written: a line that nobody changed stays the line it was.
        for (var i = 0; i < face.Corners.Length; i++) f.AddArg(index[face.Corners[(i + face.First) % face.Corners.Length]]);
        if (face.Gradient.Length > 0) f.SetProp("gradient", face.Gradient);
        if (face.Smooth.Length > 0) f.SetProp("smooth", KdlValue.FromBool(face.Smooth == "#true"));
        if (face.Plane.Length > 0) f.SetProp("plane", face.Plane);
        if (face.Tones.Length == 0) return f;
        var tones = KdlDocument.Parse("tone " + face.Tones).Nodes[0];
        if (tones.ArgCount == 1) f.SetProp("tone", tones.Arg(0));
        else
        {
            var written = new KdlNode(tones.Name);
            for (var i = 0; i < tones.ArgCount; i++) written.Args.Add(tones.Arg((i + face.First) % tones.ArgCount));
            f.AddChild(written);
        }
        return f;
    }

    private readonly record struct Words(string Text);

    // One value of a vertex: a side that isn't there has nothing to say.
    private static T Three<T>(T? old, T? mine, T? other, out bool clash) where T : struct, IEquatable<T>
    {
        clash = false;
        if (mine is not { } a) return other!.Value;
        if (other is not { } b || old is not { } was || b.Equals(was) || b.Equals(a)) return a;
        if (a.Equals(was)) return b;
        clash = true;
        return a;
    }

    private static string At(Vector3 p) => FormattableString.Invariant($"{p.X:0.####} {p.Y:0.####} {p.Z:0.####}");
    private static string Where(Side side, Face face)
    {
        var middle = Vector3.Zero;
        foreach (var id in face.Corners) middle += side.Position(id) / face.Corners.Length;
        return $"round {At(middle)}, {(face.Gradient.Length > 0 ? face.Gradient : "no gradient")}";
    }

    // ---- everything else, as nodes ----

    private static KdlNode Bare(KdlNode node)
    {
        var copy = new KdlNode(node.Name) { Type = node.Type, InlineChildren = node.InlineChildren };
        copy.Args.AddRange(node.Args);
        copy.Props.AddRange(node.Props);
        return copy;
    }

    private static List<(string Key, KdlNode Node)> Keyed(IEnumerable<KdlNode> nodes)
    {
        var seen = new Dictionary<string, int>();
        var keyed = new List<(string, KdlNode)>();
        foreach (var node in nodes)
        {
            var key = node.ArgCount > 0 && node.Arg(0).IsString ? $"{node.Name} {node.GetString(0)}" : node.Name;
            var n = seen[key] = seen.GetValueOrDefault(key) + 1;
            keyed.Add((n == 1 ? key : $"{key} ({n})", node));
        }
        return keyed;
    }

    private static List<KdlNode> MergeLists(IEnumerable<KdlNode> b, IEnumerable<KdlNode> m, IEnumerable<KdlNode> t, string path, List<string> clashes)
    {
        var old = Keyed(b).ToDictionary(n => n.Key, n => n.Node);
        var other = Keyed(t).ToDictionary(n => n.Key, n => n.Node);
        var mine = Keyed(m);
        var result = new List<KdlNode>();
        foreach (var (key, node) in mine)
        {
            var was = old.GetValueOrDefault(key);
            if (other.Remove(key, out var its)) { result.Add(MergeNode(was, node, its, path + key, clashes)); continue; }
            if (was == null) { result.Add(node); continue; }                    // mine alone made it
            if (Same(was, node)) continue;                                      // theirs took it away
            clashes.Add($"{path}{key}: theirs took it away, mine changed it");
            result.Add(node);
        }
        foreach (var (key, node) in Keyed(t))
        {
            if (!other.ContainsKey(key)) continue;
            if (!old.TryGetValue(key, out var was)) result.Add(node);           // theirs alone made it
            else if (!Same(was, node)) clashes.Add($"{path}{key}: mine took it away, theirs changed it");
        }
        return result;
    }

    private static bool Same(KdlNode a, KdlNode b) => KdlWriter.WriteNode(a) == KdlWriter.WriteNode(b);

    private static KdlNode MergeNode(KdlNode? old, KdlNode mine, KdlNode other, string path, List<string> clashes)
    {
        if (Same(mine, other) || (old != null && Same(old, other))) return mine;
        if (old != null && Same(old, mine)) return other;
        old ??= new KdlNode(mine.Name);
        var node = Bare(mine);
        static string Args(KdlNode n) => string.Join(' ', n.Args.Select(Text));
        if (Args(mine) == Args(old))
        {
            node.Args.Clear();
            node.Args.AddRange(other.Args);
        }
        else if (Args(other) != Args(old) && Args(other) != Args(mine)) clashes.Add($"{path}: `{Args(mine)}` is mine, `{Args(other)}` theirs");
        MergeProps(node, old, mine, other, path, clashes);
        if (old.Children != null || mine.Children != null || other.Children != null)
            node.Children = MergeLists(old.Children ?? [], mine.Children ?? [], other.Children ?? [], path + " / ", clashes);
        return node;
    }

    private static void MergeProps(KdlNode into, KdlNode old, KdlNode mine, KdlNode other, string path, List<string> clashes)
    {
        into.Props.Clear();
        foreach (var name in mine.Props.Concat(other.Props).Select(p => p.Name).Distinct())
        {
            var (was, a, b) = (Value(old), Value(mine), Value(other));
            var value = mine.Prop(name);
            if (a == was) value = other.Prop(name);
            else if (b != was && b != a) clashes.Add($"{path}: {name} {a} is mine, {b} theirs");
            if (value is { } keep) into.SetProp(name, keep);

            string Value(KdlNode node) => node.Prop(name) is { } v ? Text(v) : "none";
        }
    }
}
