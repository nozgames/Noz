//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A form out of named corners, in two steps:
//
//      corners [new] [on=Head] [both=on] crown=0,1.92,0.02 brow_in=0.02,1.78,0.11 jaw=0.05,1.6,?
//      planes [both=on] [part=head] forehead=crown,brow_in,brow_out:skin/0.7 cheek=brow_out,jaw,nose:skin/0.6
//
//  The same names again move the corners (not with `new`: then a name that is there is refused), and a plane named again takes the place of the one of that name; twice
//  in one step it is one plane of two polygons. All that is
//  wrong in the corners and the planes that follow one another is said at once: what is wrong in the first ones
//  is kept until the last of them has been read.
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // A new corner with one number left open: it is worked out by the planes that have it.
    private sealed record Unknown(Vector3 At, int Axis, MeshWeight[]? Weights, bool Both);

    private readonly List<string> _wrong = [];                              // in the corners and planes so far
    private readonly Dictionary<string, Unknown> _unknown = new(StringComparer.Ordinal);
    private readonly HashSet<string> _broken = new(StringComparer.Ordinal);     // corners told as wrong already
    private readonly int _faces = mesh.FaceCount;
    private readonly MeshFile _first = mesh;                                // before the first step
    private readonly HashSet<string> _left = new(StringComparer.Ordinal);       // there before, whose last face went in this call
    private readonly HashSet<string> _loose = new(StringComparer.Ordinal);      // made here, in no plane yet
    private readonly HashSet<string> _hung = new(StringComparer.Ordinal);       // made here, weighted as what lies beside them

    private const float OnMiddle = 0.0005f;

    public bool Tears;                                  // neighbours that went together hang unlike each other now
    public readonly List<string> Doubts = [];           // what was done and is perhaps not what was meant, a line each
    public bool Told { get; private set; }              // what is wrong is said by names, whichever step it is in

    // Before any other step, and after the last one.
    public void End()
    {
        foreach (var name in _unknown.Keys) _wrong.Add($"corner {name}: its depth is left open (?), and no plane after it has it");
        _unknown.Clear();
        Told = _wrong.Count > 0;
        if (Told) throw new ArtException($"{Of(_wrong.Count, "things")} wrong in the corners and planes:\n  {string.Join("\n  ", _wrong)}");
        _broken.Clear();
        var loose = _loose.Where(n => MeshCorners.Find(Mesh, n) is >= 0 and var v && !HadFace(v)).ToArray();
        if (loose.Length > 0 && Said.Count > 0) Said[^1] += $"; in no plane yet: {Look.Few(loose, 12)}";
        _loose.Clear();
        _hung.Clear();
    }

    // Once, after the last step: a named corner that lost its last face and got none since goes too.
    public void Finish()
    {
        End();
        if (Mesh.FaceCount == 0 && _faces > 0) throw new ArtException("no face would be left");
        int[] gone = [.. _left.Select(n => MeshCorners.Find(Mesh, n)).Where(v => v >= 0 && !HadFace(v)).Distinct()];
        _left.Clear();
        if (gone.Length > 0)
        {
            var edit = Begin();
            foreach (var v in gone) edit.RemoveVertex(v);
            Said[^1] += $"; corners that are gone: {Look.Few([.. gone.Select(Mesh.NameOf)], 12)}";
            Became(edit.Commit());
            _had = null;
        }
        TellIslands();
        if (Bones.Count == 0) return;
        foreach (var bone in _lone.Order(StringComparer.Ordinal))
            Doubts.Add($"which bone is {MeshWhole.LastOf(bone)}'s pair on the other side cannot be told: {(Opposite(bone) is var stands && stands != bone ? $"what hangs on it hangs on {MeshWhole.LastOf(stands)} there" : "there it hangs on the same one")}");
        if (Astray.Told(_first, Mesh, Pairs) is { } across) Doubts.Add(across);
    }

    private static string[] Close(string name, IEnumerable<string> names) =>
        [.. names.Distinct().Where(n => n.Length > 0).Select(n => (Name: n, Far: Slips(MeshCorners.Bare(name).ToLowerInvariant(), MeshCorners.Bare(n).ToLowerInvariant())))
            .Where(n => n.Far <= (name.Length > 3 ? 2 : 1) || name.Length > 2 && n.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).OrderBy(n => n.Far).ThenBy(n => n.Name, StringComparer.Ordinal).Select(n => n.Name).Take(6)];

    // How many letters one has to change, add or take away to make the one word the other.
    private static int Slips(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++) (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[b.Length];
    }

    private IEnumerable<string> CornerNames() => Mesh.VertexNames.Where(n => n.Length > 0).Concat(_unknown.Keys);

    // The vertices `corner:brow_in,lid*` means, by their names.
    private int[] CornersOf(string term)
    {
        var found = new List<int>();
        foreach (var word in term[(term.IndexOf(':') + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            // Said again before the next name, `corner:a,corner:b`, is as good.
            var name = word.StartsWith("corner:", StringComparison.OrdinalIgnoreCase) ? word[7..] : word;
            int[] its = name.EndsWith('*') ? [.. Enumerable.Range(0, Mesh.VertexNames.Count).Where(v => Mesh.VertexNames[v].StartsWith(name[..^1], StringComparison.Ordinal) && Mesh.VertexNames[v].Length > 0)]
                : MeshCorners.Find(Mesh, name) is >= 0 and var one ? [one] : [];
            if (its.Length == 0) throw new ArtException(NoCorner(Mesh, name));
            found.AddRange(its);
        }
        return [.. found.Distinct()];
    }

    public static string NoCorner(MeshFile mesh, string name)
    {
        var names = mesh.VertexNames.Where(n => n.Length > 0).ToArray();
        if (names.Length == 0) return $"no corner `{name}`: this mesh has no named corners (`corners {name}=x,y,z` names one)";
        var near = Close(name.TrimEnd('*'), names);
        return $"no corner `{name}`: {(near.Length > 0 ? "near it " + string.Join(", ", near) : "there is " + Look.Few([.. names.Order(StringComparer.Ordinal)], 30))}";
    }

    // Which side of the middle is its left: +X, unless the game's things look the other way.
    private static bool IsLeft(float off) => off * Choice.Direction("left", "left").X > 0f;

    // ---- corners ----

    private void Corners(Words words)
    {
        if (words.What.Count == 0) throw new ArtException($"`{Short(words)}`: name=x,y,z for each corner");
        var surface = words["on"]?.Equals("surface", StringComparison.OrdinalIgnoreCase) == true;
        var weights = !surface && words["on"] is { } on ? Given(words, on) : null;
        var lift = words.Number("lift") ?? 0f;
        if (words["lift"] != null && !surface) throw new ArtException($"`{Short(words)}`: lift= goes with on=surface");
        var both = words.On("both");
        var fresh = words.What.Remove("new");
        var under = surface ? Beneath(words) : null;
        var middle = Mesh.Vertices.Count == 0 ? CentreX : MeshMiddle.Of(Mesh.Vertices);
        var edit = Begin();
        MeshFace[] all = [.. Mesh.Faces];
        _skin = null;
        var (made, moved, given) = (0, new Dictionary<int, Vector3>(), new HashSet<string>(StringComparer.Ordinal));
        foreach (var word in words.What)
        {
            var equals = word.IndexOf('=');
            if (equals <= 0) { _wrong.Add($"`{word}`: a corner is name=x,y,z"); continue; }
            var (name, text) = (word[..equals], word[(equals + 1)..]);
            if (!MeshCorners.IsName(name)) { Wrong(name, $"`{name}` is no name: letters, digits, _ and -, a letter first; .L or .R at the end for a side"); continue; }
            if (!given.Add(name)) { Wrong(name, $"corner {name} is given twice"); continue; }
            var numbers = text.Split(',');
            if (surface && numbers.Length == 2) numbers = [.. numbers, "?"];
            if (surface && numbers.Length == 3 && numbers[2].Trim() == "?")
            {
                if (!Text.Number(numbers[0], out var x) || !Text.Number(numbers[1], out var y)) { Wrong(name, $"corner {name}={text}: with on=surface x and y are numbers"); continue; }
                if (under!(x, y) is not { } z) { Wrong(name, $"corner {name}={text}: no surface is there as seen from the front"); continue; }
                numbers[2] = FormattableString.Invariant($"{z + lift * Ahead:R}");
            }
            var known = MeshCorners.Find(edit, name);
            if (fresh && known >= 0)
            {
                var there = edit.Position(known);
                Wrong(name, FormattableString.Invariant($"corner {edit.Name(known)} is there already, at {there.X:0.####},{there.Y:0.####},{there.Z:0.####}: take another name, or leave out `new` to move it"));
                continue;
            }
            // Of one that is there each number left open stays; of a new one its planes can say one.
            var (at, open) = (Vector3.Zero, -1);
            var fault = numbers.Length != 3 ? $"{numbers.Length} numbers" : "";
            for (var k = 0; k < 3 && fault.Length == 0; k++)
            {
                if (numbers[k].Trim() == "?" && known >= 0) at[k] = edit.Position(known)[k];
                else if (numbers[k].Trim() == "?" && open < 0) open = k;
                else if (numbers[k].Trim() == "?") fault = "only one of the three can be left open in a new corner";
                else if (Text.Number(numbers[k], out var number)) at[k] = number;
                else fault = $"`{numbers[k]}` is no number";
            }
            if (fault.Length > 0) { Wrong(name, $"corner {name}={text}: x,y,z in metres is meant, {fault}"); continue; }

            // Which one it is, and its side.
            if (both && at.X == 0f && open != 0 && MathF.Abs(middle) < 0.02f) at.X = middle;
            var side = open == 0 || MathF.Abs(at.X - middle) < OnMiddle ? "" : IsLeft(at.X - middle) ? MeshCorners.Left : MeshCorners.Right;
            if (both && open == 0) { Wrong(name, $"corner {name}: with both=on its x can't be left open, it says the side"); continue; }
            if (both && known >= 0 && MeshCorners.HasSide(edit.Name(known)) == (side.Length == 0))
            {
                Wrong(name, side.Length == 0 ? $"corner {name} has two sides in the mesh; to have one on the middle, take another name" : $"corner {name} lies on the middle in the mesh and x={at.X:0.####} would make two of it: leave its x, or take another name");
                continue;
            }
            if (both && side.Length > 0 && MeshCorners.HasSide(name) && !name.EndsWith(side, StringComparison.Ordinal)) { Wrong(name, $"corner {name} at x={at.X:0.####} lies on the other side"); continue; }
            var full = known >= 0 ? edit.Name(known) : both && !MeshCorners.HasSide(name) ? name + side : name;
            _broken.Remove(name);
            if (known >= 0)
            {
                Put(known, at, weights);
                if (both && side.Length > 0) Put(Twin(known, full), at with { X = 2f * middle - at.X }, Turned(weights));
                continue;
            }
            if (open >= 0) { _unknown[full] = new(at, open, weights, both && side.Length > 0); continue; }
            Make(full, at, weights);
            if (both && side.Length > 0) Make(MeshCorners.Other(full), at with { X = 2f * middle - at.X }, Turned(weights ?? edit.Weights(edit.VertexCount - 1)));
            if (weights == null && both && side.Length > 0 && _hung.Contains(full)) _hung.Add(MeshCorners.Other(full));
        }
        Became(edit.Commit());
        _had = null;
        var far = moved.Select(m => (Name: Mesh.NameOf(m.Key), By: Vector3.Distance(m.Value, Mesh.Vertices[m.Key]))).OrderByDescending(m => MathF.Round(m.By, 4)).ThenBy(m => m.Name, StringComparer.Ordinal).ToArray();
        var told = Look.Few([.. far.Select(m => $"{m.Name} {(m.By < 0.01f ? FormattableString.Invariant($"{m.By * 1000f:0.#} mm") : FormattableString.Invariant($"{m.By * 100f:0.#} cm"))}")], 16);
        // A short name taken twice moves the first one's corner far away: seen here, or not before the picture.
        if (made > 0 && far.Length > 0 && far[0].By > 0.05f) Doubts.Add($"{far[0].Name} was there already and moved with a call that makes new ones: is that meant? `corners new ...` refuses a name that is there");
        Said.Add($"corners: {made} new{(moved.Count > 0 ? $", {moved.Count} moved: {told}" : "")}{(_unknown.Count > 0 ? $", {_unknown.Count} to be laid on their planes" : "")}{Hung(_hung.Where(n => given.Contains(n) || given.Contains(MeshCorners.Bare(n))))}");
        var its = moved.Keys.ToHashSet();
        _last = [.. Enumerable.Range(0, all.Length).Where(f => all[f].Vertices.Any(its.Contains))];
        (_took, _points) = (_last, _last.Length > 0 ? [.. its] : []);

        void Wrong(string name, string said) { _wrong.Add(said); _broken.Add(name); }
        void Make(string name, Vector3 at, MeshWeight[]? weights)
        {
            NewCorner(edit, all, name, at, weights);
            made++;
        }
        void Put(int v, Vector3 at, MeshWeight[]? weights)
        {
            if (v < 0) return;
            at = Rounded(at);
            if (at != edit.Position(v)) moved.TryAdd(v, edit.Position(v));
            edit.SetPosition(v, at);
            if (weights != null) edit.SetWeights(v, weights);
        }
        int Twin(int v, string name) => MeshCorners.Find(edit, MeshCorners.Other(name)) is >= 0 and var twin ? twin : Array.IndexOf(Twins(), v);
    }

    private static float Ahead => Choice.Direction("front", "front").Z < 0f ? -1f : 1f;

    // The foremost surface at x, y. What hangs on the corners this step moves is no ground for them, but where nothing else is.
    private Func<float, float, float?> Beneath(Words words)
    {
        var names = words.What.Where(w => w.Contains('=')).Select(w => MeshCorners.Find(Mesh, w[..w.IndexOf('=')])).Where(v => v >= 0).ToHashSet();
        foreach (var v in names.ToArray()) if (MeshCorners.Other(Mesh.NameOf(v)) is { Length: > 0 } other && MeshCorners.Find(Mesh, other) is >= 0 and var twin) names.Add(twin);
        MeshRayTree? Of(Func<MeshFace, bool> which)
        {
            var (corners, of, f) = (new List<int>(), new List<int>(), 0);
            foreach (var face in Mesh.Faces)
            {
                if (which(face) && MeshFile.IsFaceUsable(face, Mesh.Vertices.Count))
                    for (var k = 1; k + 1 < face.Vertices.Length; k++) { corners.AddRange([face.Vertices[0], face.Vertices[k], face.Vertices[k + 1]]); of.Add(f); }
                f++;
            }
            return of.Count > 0 ? new MeshRayTree(Mesh.Vertices, corners, of) : null;
        }
        var (ground, all) = (Of(f => !f.Vertices.Any(names.Contains)), names.Count > 0 ? Of(_ => true) : null);
        const float From = 100f;
        return (x, y) =>
        {
            foreach (var tree in new[] { ground, all })
                if (tree?.Raycast(new Vector3(x, y, From * Ahead), new Vector3(0f, 0f, -Ahead), 2f * From, out var far, out _) == true) return (From - far) * Ahead;
            return null;
        };
    }

    // Weighted as told, else as the surface nearest to it is.
    private void NewCorner(MeshEdit edit, MeshFace[] all, string name, Vector3 at, MeshWeight[]? weights)
    {
        var v = edit.AddVertex(Rounded(at));
        edit.SetName(v, name);
        if (weights == null && Bones.Count > 0) _hung.Add(name);
        edit.SetWeights(v, weights ?? (Bones.Count > 0 ? Beside(all, at, Vector3.Zero) : null));
        _loose.Add(name);
    }

    // As the surface beside a place is weighted. A hand hangs beside the hip and is hardly ever meant: it answers only
    // where nothing else is nearly as near. facing: how the new surface faces there, once that is known: then another
    // that faces it (the trunk beside a sleeve) and one that would lie over it count as farther.
    private MeshWeight[]? Beside(MeshFace[] all, Vector3 at, Vector3 facing)
    {
        var (hands, fresh, normals, middles) = _skin ??= SkinOf(all);
        bool Turned(int f) => facing != Vector3.Zero && Vector3.Dot(normals[f], facing) < WeightReach.Facing;
        bool Over(int f) => facing != Vector3.Zero && Vector3.Dot(at - middles[f], normals[f]) < 0f;
        var best = (Face: -1, Counts: float.MaxValue);
        for (var kind = 0; kind < 8; kind++)
        {
            var (hand, turned, over) = ((kind & 1) > 0, (kind & 2) > 0, (kind & 4) > 0);
            if (facing == Vector3.Zero && (turned || over)) continue;
            var (face, far) = Choice.Nearest(Mesh, all, at, f => hands[f] == hand && !fresh[f] && Turned(f) == turned && Over(f) == over);
            var counts = far * (hand ? 3f : 1f) * (over && !turned ? 1f + WeightReach.Under : 1f) + (turned ? 0.1f : 0f);
            if (face >= 0 && counts < best.Counts) best = (face, counts);
        }
        // Nothing but what this call made: as that is.
        if (best.Face < 0) best.Face = Choice.Nearest(Mesh, all, at).Face;
        return best.Face >= 0 ? WeightsAt(all[best.Face], at) : null;
    }

    // Of each face, for one step: whether it is a hand's or made in this call, its normal and its middle.
    private (bool[] Hands, bool[] Fresh, Vector3[] Normals, Vector3[] Middles)? _skin;

    private (bool[], bool[], Vector3[], Vector3[]) SkinOf(MeshFace[] all)
    {
        var hands = Bones.Where(b => WeightCopy.IsHand(ClipNames.Canonical(b.Name))).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        bool[] on = [.. Enumerable.Range(0, Mesh.Vertices.Count).Select(v => Mesh.WeightsOf(v) is { Length: > 0 } w && hands.Contains(w.MaxBy(x => x.Weight).Bone))];
        return ([.. all.Select(f => f.Vertices.All(v => on[v]))], [.. all.Select(f => f.Vertices.Any(v => _hung.Contains(Mesh.NameOf(v))))], [.. all.Select(f => Choice.Normal(Mesh, f))], [.. all.Select(f => Choice.Middle(Mesh, f))]);
    }

    // The bones these hang on, to be seen before anything bends.
    private string Hung(IEnumerable<string> names)
    {
        var bones = names.Select(n => MeshCorners.Find(Mesh, n)).Where(v => v >= 0).Select(v => Mesh.WeightsOf(v)).OfType<MeshWeight[]>().Where(w => w.Length > 0).GroupBy(w => MeshWhole.LastOf(w.MaxBy(x => x.Weight).Bone)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}").ToArray();
        return bones.Length > 0 ? $"; hung as what lies beside them: {Look.Few(bones, 8)}" : "";
    }

    // Now that their planes say how they face.
    private void HangAgain(MeshFace[] all, IEnumerable<string> names)
    {
        var (sums, wanted) = (new Dictionary<int, Vector3>(), names.Where(_hung.Contains).Select(n => MeshCorners.Find(Mesh, n)).Where(v => v >= 0).ToHashSet());
        if (wanted.Count == 0) return;
        foreach (var face in Mesh.Faces)
            foreach (var v in face.Vertices)
                if (wanted.Contains(v)) sums[v] = sums.GetValueOrDefault(v) + Choice.Area(Mesh, face);
        _skin = null;
        var its = new Dictionary<int, MeshWeight[]?>();
        foreach (var (v, sum) in sums)
        {
            // Two sides alike: the left one says it for both.
            if (Mesh.NameOf(v).EndsWith(MeshCorners.Right, StringComparison.Ordinal) && MeshCorners.Find(Mesh, MeshCorners.Other(Mesh.NameOf(v))) is >= 0 and var left && wanted.Contains(left)) continue;
            if (sum.LengthSquared() < 1e-16f) continue;
            its[v] = Beside(all, Mesh.Vertices[v], Vector3.Normalize(sum));
            if (Mesh.NameOf(v).EndsWith(MeshCorners.Left, StringComparison.Ordinal) && MeshCorners.Find(Mesh, MeshCorners.Other(Mesh.NameOf(v))) is >= 0 and var right && wanted.Contains(right)) its[right] = Turned(its[v]);
        }
        _skin = null;
        Mesh = Mesh.WithWeights(its);
        Said[^1] += Hung(wanted.Select(Mesh.NameOf));
    }

    // ---- planes ----

    private void Planes(Words words)
    {
        if (words.What.Count == 0) throw new ArtException($"`{Short(words)}`: name=corner,corner,corner:gradient/tone for each plane");
        var (both, add) = (words.On("both"), words.On("add"));
        var middle = MeshMiddle.Of(Mesh.Vertices);
        // Beside a plane that is there: of its colour, unless told, and then all of it would have two.
        var there = add ? Mesh.Faces.Where(f => f.Plane.Length > 0).GroupBy(f => f.Plane, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (g.First().Gradient, Tone: MeshPlanes.Mean(Mesh, g)), StringComparer.Ordinal) : [];
        var written = new List<(string Name, string[] Corners, string Gradient, float Tone)>();
        var (colours, bare) = (new Dictionary<string, (string Gradient, float Tone)>(StringComparer.Ordinal), new List<string>());
        foreach (var word in words.What)
        {
            var equals = word.IndexOf('=');
            if (equals <= 0) { _wrong.Add($"`{word}`: a plane is name=corner,corner,corner:gradient/tone"); continue; }
            var (name, text) = (word[..equals], word[(equals + 1)..]);
            // The same name again is one more polygon of that plane, of its colour.
            var again = colours.TryGetValue(name, out var told);
            var (gradient, tone, count) = (again ? told.Gradient : "", again ? told.Tone : MeshFile.DefaultTone, _wrong.Count);
            if (text.LastIndexOf(':') is >= 0 and var colon)
            {
                var colour = text[(colon + 1)..].Split('/');
                text = text[..colon];
                gradient = colour[0];
                if (colour.Length > 2 || colour.Length == 2 && (!Text.Number(colour[1], out tone) || tone is < 0f or > 1f)) _wrong.Add($"plane {name}: `{string.Join('/', colour)}` is no colour, it is gradient/tone, the tone from 0 (dark) to 1");
            }
            if (!again && there.TryGetValue(name, out var old))
            {
                if (gradient.Length == 0) (gradient, tone) = old;
                else if (gradient != old.Gradient || MathF.Abs(tone - old.Tone) > 0.005f) _wrong.Add(FormattableString.Invariant($"plane {name} is there in {old.Gradient}/{old.Tone:0.##}, not {gradient}/{tone:0.##}: with add=on leave the colour out, or take another name"));
            }
            gradient = gradient.Length > 0 ? gradient : words["gradient"] ?? "";
            if (again && (gradient, tone) != told) { _wrong.Add(FormattableString.Invariant($"plane {name} is given two colours, {told.Gradient}/{told.Tone:0.##} and {gradient}/{tone:0.##}: a plane has one, say it once")); continue; }
            colours[name] = (gradient, tone);
            if (gradient.Length == 0) { if (!again) bare.Add(name); }
            else if (!again)
                try { CheckGradient(words, gradient); }
                catch (ArtException e) { _wrong.Add($"plane {name}: {e.Message[(e.Message.IndexOf("`: ", StringComparison.Ordinal) + 3)..]}"); }
            string[] corners = [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            var full = new List<string>();
            foreach (var corner in corners)
            {
                if (_broken.Contains(corner)) { full.Add(""); continue; }               // told already
                if (Named(corner) is { } its) full.Add(its);
                else
                {
                    var near = Close(corner, CornerNames());
                    _wrong.Add($"plane {name}: no corner `{corner}`{(near.Length > 0 ? $"; near it {string.Join(", ", near)}" : CornerNames().Any() ? "" : ": there are none, make them with `corners`, or v12 for a vertex there is")}");
                }
            }
            if (corners.Length < 3) _wrong.Add($"plane {name} has {Of(corners.Length, "corners")}, it needs three");
            foreach (var twice in full.Where(c => c.Length > 0).GroupBy(c => c).Where(g => g.Count() > 1)) _wrong.Add($"plane {name} has the corner {twice.Key} twice");
            if (_wrong.Count == count) written.Add((name, [.. full], gradient, tone));
        }
        if (bare.Count > 0) _wrong.Add($"{(bare.Count > 1 ? "planes" : "plane")} {Look.Few([.. bare], 12)} {(bare.Count > 1 ? "have" : "has")} no colour: `:gradient/tone` after the corners, or gradient= for all");
        // With a corner missing somewhere the rest can't be judged.
        if (_wrong.Count > 0) { _unknown.Clear(); return; }

        var edit = Begin();
        MeshFace[] all = [.. Mesh.Faces];
        _skin = null;
        Lay(edit, all, written, middle);
        if (_wrong.Count > 0) return;

        int At(string name) => Find(edit, name);
        // Of a vertex without a name the one opposite it, by its place.
        int[] twins = both && written.Exists(w => w.Corners.Any(c => Number(c) >= 0)) ? Twins() : [];
        string Across(string corner) => MeshCorners.Other(corner) is { Length: > 0 } named_ ? named_ : Number(corner) is >= 0 and var v && MeshCorners.Find(Mesh, corner) < 0 ? twins[v] >= 0 ? $"v{twins[v]}" : $"the twin of {corner}" : corner;
        var planes = new List<MeshForm.Plane>();
        foreach (var (name, corners, gradient, tone) in written)
        {
            planes.Add(new(name, [.. corners.Select(At)], gradient, tone));
            if (!both) continue;
            int[] twin = [.. corners.Select(c => At(Across(c)))];
            if (twin.Contains(-1)) { _wrong.Add($"plane {name}: {string.Join(", ", corners.Where((_, k) => twin[k] < 0).Select(Across))} is missing for the other side"); continue; }
            if (!twin.ToHashSet().SetEquals(planes[^1].Corners)) planes.Add(planes[^1] with { Corners = twin });
        }

        // One of a name that is there goes; without both only that of the same side.
        var part = words["part"];
        var parts = Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        var (gone, like) = (new List<int>(), part != null ? Array.LastIndexOf(parts, part) : -1);
        if (!add) foreach (var plane in planes)
        {
            var side = Side(plane.Corners.Average(v => edit.Position(v).X));
            foreach (var f in Enumerable.Range(0, all.Length).Where(f => edit.IsFaceLive(f) && all[f].Plane == plane.Name && (both || Side(Choice.Middle(Mesh, all[f]).X) == side))) { edit.RemoveFace(f); gone.Add(f); }
        }
        // The old ones of a name, and whether the new ones are somewhere else: then it was perhaps meant for another plane.
        string[] replaced = [.. gone.Select(f => all[f].Plane).Distinct()];
        foreach (var name in replaced)
        {
            var old = gone.Where(f => all[f].Plane == name).ToArray();
            var corners = old.SelectMany(f => all[f].Vertices).ToHashSet();
            if (!planes.Where(p => p.Name == name).SelectMany(p => p.Corners).Any(corners.Contains))
                Doubts.Add($"`{Short(words)}`: there was a plane {name} elsewhere, and its {Of(old.Length, "faces")} are gone now ({Where.Of(Mesh, [.. corners])}): `undo`, then another name, or add=on for both");
        }
        var sheet = gone.Count > 0 ? Backed(edit, all, parts, gone) : [];
        foreach (var f in sheet) edit.RemoveFace(f);
        if (like < 0 && part == null) like = gone.Count > 0 ? gone[0] : planes.SelectMany(p => p.Corners).SelectMany(edit.VertexFaces).DefaultIfEmpty(-1).First();
        var made = MeshForm.Add(edit, planes, like, _wrong);
        if (made == null) return;
        foreach (var plane in planes) foreach (var v in plane.Corners) _loose.Remove(edit.Name(v));
        var open = Open(edit, made.Faces);
        var names = planes.Select(p => p.Name).Distinct().Count();
        var said = $"{Of(planes.Count, "planes")} made{(both || names == planes.Count ? "" : $" of {Of(names, "names")}")}{(gone.Count > 0 ? $" in the place of {Of(gone.Count, "faces")}; there before and replaced: {Look.Few(replaced, 12)} (add=on keeps the old faces)" : "")}{(sheet.Length > 0 ? $", and of the {Of(sheet.Length, "faces")} of their thickness: `thicken` again" : "")}";
        if (made.Bent.Count > 0) said += $"; not flat: {Look.Few([.. made.Bent.OrderByDescending(b => MathF.Round(b.By, 4)).ThenBy(b => edit.Name(b.Corner).EndsWith(MeshCorners.Right, StringComparison.Ordinal)).DistinctBy(b => b.Plane).Select(b => FormattableString.Invariant($"{b.Plane} by {b.By * 1000f:0.#} mm at {MeshForm.Called(edit, b.Corner)}"))], 10)}";
        said += made.Split;
        string[] named = [.. planes.SelectMany(p => p.Corners).Distinct().Select(edit.Name)];
        Commit(edit, made.Faces, said + open);
        HangAgain([.. Mesh.Faces], named);
        if (part != null && like < 0) IntoPart(words, part, made.Faces.Length);

        int Side(float x) => MathF.Abs(x - middle) < 1e-4f ? 0 : MathF.Sign(x - middle);
        string? Named(string corner) => _unknown.ContainsKey(corner) ? corner : _unknown.ContainsKey(corner + MeshCorners.Left) ? corner + MeshCorners.Left
            : MeshCorners.HasSide(corner) && _unknown.TryGetValue(MeshCorners.Other(corner), out var twin) && twin.Both ? corner : MeshCorners.Find(Mesh, corner) is >= 0 and var v ? Mesh.NameOf(v)
            : Number(corner) is >= 0 and var n && n < Mesh.Vertices.Count ? Mesh.NameOf(n) is { Length: > 0 } its ? its : $"v{n}" : null;
    }

    // `v12`, a vertex there is, for a corner; -1: it is no such word.
    private static int Number(string corner) => corner.Length > 1 && corner[0] is 'v' or 'V' && int.TryParse(corner[1..], out var v) && v >= 0 ? v : -1;
    private static int Find(MeshEdit edit, string corner) => MeshCorners.Find(edit, corner) is >= 0 and var v ? v : Number(corner) is >= 0 and var n && edit.IsVertexLive(n) ? n : -1;

    // The back and the walls `thicken` gave these faces: of no plane, as it leaves them, the back so near behind that no limb is as thin, the walls
    // from the one to the other and nowhere else. Without walls it is none of its.
    private int[] Backed(MeshEdit edit, MeshFace[] all, string[] parts, List<int> gone)
    {
        const float Thickest = 0.025f;
        var (fronts, own) = (gone.SelectMany(f => all[f].Vertices).ToHashSet(), gone.Select(f => parts[f]).ToHashSet());
        var its = gone.ToHashSet();
        int[] free = [.. Enumerable.Range(0, all.Length).Where(f => edit.IsFaceLive(f) && !its.Contains(f) && all[f].Plane.Length == 0 && own.Contains(parts[f]) && MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count))];
        int[] backs = [.. free.Where(f => !all[f].Vertices.Any(fronts.Contains) && Choice.Nearest(Mesh, all, Choice.Middle(Mesh, all[f]), its.Contains) is var (front, off) && front >= 0 && off <= Thickest
            && Vector3.Dot(Choice.Normal(Mesh, all[f]), Choice.Normal(Mesh, all[front])) < -0.5f)];
        var behind = backs.SelectMany(f => all[f].Vertices).ToHashSet();
        int[] walls = [.. free.Where(f => all[f].Vertices.All(v => fronts.Contains(v) || behind.Contains(v)) && all[f].Vertices.Any(fronts.Contains) && all[f].Vertices.Any(behind.Contains))];
        return walls.Length > 0 ? [.. backs, .. walls] : [];
    }

    // The corners with a number left open, each onto the plane that says it best, those with the most known first.
    private void Lay(MeshEdit edit, MeshFace[] all, List<(string Name, string[] Corners, string Gradient, float Tone)> planes, float middle)
    {
        while (_unknown.Count > 0)
        {
            var best = (Name: "", Share: 0.15f, Value: 0f);
            foreach (var (name, its) in _unknown)
                foreach (var plane in planes)
                {
                    if (!plane.Corners.Contains(name)) continue;
                    var known = plane.Corners.Select(c => Find(edit, c)).Where(v => v >= 0).Select(edit.Position).ToArray();
                    if (known.Length < 3) continue;
                    var (centre, area) = (known.Aggregate(Vector3.Zero, (a, b) => a + b) / known.Length, Vector3.Zero);
                    for (var k = 0; k < known.Length; k++) area += Vector3.Cross(known[k] - centre, known[(k + 1) % known.Length] - centre);
                    if (area.LengthSquared() < 1e-16f) continue;
                    var normal = Vector3.Normalize(area);
                    // Seen along its own plane a corner could be anywhere on it.
                    if (MathF.Abs(normal[its.Axis]) <= best.Share) continue;
                    var off = its.At - centre;
                    off[its.Axis] = 0f;
                    best = (name, MathF.Abs(normal[its.Axis]), centre[its.Axis] - Vector3.Dot(off, normal) / normal[its.Axis]);
                }
            if (best.Name.Length == 0) break;
            var one = _unknown[best.Name];
            _unknown.Remove(best.Name);
            var at = one.At;
            at[one.Axis] = best.Value;
            NewCorner(edit, all, best.Name, at, one.Weights);
            if (one.Both) NewCorner(edit, all, MeshCorners.Other(best.Name), at with { X = 2f * middle - at.X }, Turned(one.Weights ?? edit.Weights(edit.VertexCount - 1)));
            if (one.Weights == null && one.Both && _hung.Contains(best.Name)) _hung.Add(MeshCorners.Other(best.Name));
        }
        foreach (var name in _unknown.Keys) _wrong.Add($"corner {name}: its {"xyz"[_unknown[name].Axis]} is left open, and none of its planes has three other corners that say it: give the number");
        _unknown.Clear();
    }

    // The edges of these that nothing else touches, as the corners they run along.
    private static string Open(MeshEdit edit, int[] made)
    {
        var next = new Dictionary<int, int>();
        foreach (var f in made)
            for (var (v, k) = (edit.FaceVertices(f), 0); k < v.Length; k++)
                if (edit.EdgeFaceCount(v[k], v[(k + 1) % v.Length]) == 1) next[v[k]] = v[(k + 1) % v.Length];
        if (next.Count == 0) return "; closed all round";
        var lines = new List<string>();
        while (next.Count > 0)
        {
            var start = next.Keys.Except(next.Values).DefaultIfEmpty(next.Keys.First()).First();
            var line = new List<int> { start };
            for (var at = start; next.Remove(at, out var to); at = to) line.Add(to);
            var round = line[^1] == start;
            lines.Add($"{(round ? "round " : "")}{Look.Few([.. (round ? line.Skip(1) : line).Select(v => MeshForm.Called(edit, v))], 14)}");
        }
        return $"; open {Of(lines.Count, "edges")}: {string.Join(" | ", lines.Take(6))}{(lines.Count > 6 ? $" and {lines.Count - 6} more" : "")}";
    }

    private static string Short(Words words) => words.Text.Length > 60 ? words.Text[..60] + "..." : words.Text;
}
