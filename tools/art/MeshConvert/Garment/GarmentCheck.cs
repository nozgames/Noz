//
//  The numbers a worn item is judged by (`MeshConvert garment check`), at rest, over the pose
//  test's poses and over every frame of the body's clips. Body and item are posed by the same
//  bone moves, as the game skins them.
//
//    under      item vertices and face middles under the skin: how many, the worst depth, where.
//    crossings  edges of one surface through faces of the other: none means no skin comes through
//               the cloth anywhere and no cloth through the skin.
//    seen       the same two counted only against skin the kit draws (SurfaceCover leaves out the
//               skin well under the item): what a player can see. `under` and `crossings` against
//               the whole body say how well the item follows it.
//    holes      faces the kit leaves out of the body that the pose opens to view (SurfaceCover's
//               rule at the pose's positions, a tenth or more of the face's rays getting away, no
//               cloth within 2% of the body's height behind it): a hole in the skin. The number
//               that says whether the kit's margin is enough.
//    own / limb every under point is under somebody's skin: the wearer's own (bones the item is
//               weighted to by a quarter or more of some vertex) or a limb the garment is not on (a
//               hand through a skirt). `own mm` is the deepest of the first where the kit draws
//               that skin; `limb mm` the deepest of the second and `at` its bone.
//    off mm     at the deepest own point, how far the cloth is from where the skin point it lies
//               over at rest has carried it. Under 0.4% of the height the cloth is following its
//               skin and what comes through is the skin folding: the body's weights. More: the
//               garment's own (the skirt rule, a rigid part's one weight set).
//    verdict    WearLimits: pass, or what is over its limit. A pose marked hard is shown and not
//               judged. The status is pass only when rest and every judged row pass.
//    stretch    the item's edges against their rest length: longest, 99th percentile, shortest.
//    rigid      a rigid part's worst change of the distance between two of its vertices.
//  At rest also the gap where the cloth hugs (mean, spread, least, most), the weights (4 bones at
//  most, summing to 1, bones of the body that move vertices) and the hanging part's flare against
//  the source's.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert.Garment;

public sealed class WearNumbers
{
    public string Name = "";
    public int Frames = 1, WorstFrame;
    public int Under, Crossings, Seen, SeenCrossings;
    public int Holes;                       // body faces the kit leaves out that the pose shows
    public string HolesAt = "";             // some of them: the bone and where the face is at rest
    public float UnderDepth, SeenDepth;
    // Under points by whose skin they are under: the garment's own wearer (bones the item is
    // weighted to: the fit and the weights answer for these) or a limb it is not on (a hand through
    // a skirt: the clip and the garment's shape answer for those). Depths in metres, the own one
    // counted where the kit draws the skin.
    public int Own, Limb;
    public float OwnDepth, LimbDepth;
    // A wholly rigid item on one bone (a held mask): the own skin through it in this row is where it
    // was at rest, carried by the bone (no deeper than at rest): the rest fault, not this row's.
    public bool OwnIsRest;
    public string LimbBone = "";
    // At the deepest limb point: how far the cloth there is from the wearer's own skin in the pose
    // and at rest, and what it is. Near the body: the limb passes that close to it and no garment
    // has room, the clip. Far: the garment stands off there, its shape or its weights.
    public float LimbRoom, LimbRest;
    public string LimbWhat = "";
    // The deepest own point: whose skin, and how far the cloth there is from where the skin point
    // it lies over at rest has carried it (the change of their distance). Near 0: the cloth is
    // where its skin says and the skin itself has folded over it, the body's weights. Large: the
    // cloth has left its skin, the garment's weights (the skirt rule, a rigid part's one set).
    public string OwnBone = "";
    public string OwnWhat = "";             // the deepest own point: the item's part, its place at rest, its weights
    public int OwnPart = -1;
    public bool OwnRigid;
    public float OwnOff;
    // Where each worst thing is, for the fault list and its close-ups: the place in the pose, the
    // way to look at it from, the clip's frame (-1: a pose or rest), the place at rest.
    public Vector3 OwnAt, OwnWay, OwnRestAt, LimbAt, LimbWay, LimbRestAt, HoleAt, HoleWay, StretchPlace, StretchWay, RigidAt, RigidWay;
    public int OwnFrame = -1, LimbFrame = -1, HoleFrame = -1, StretchFrame = -1, RigidFrame = -1;
    public int LimbPart = -1, RigidPart = -1;
    public bool LimbRigid;
    public string OwnSet = "", LimbSet = "", RigidSet = "";    // the weights there, as a command takes them: "Bone w Bone w"
    public bool Hard;                       // a pose marked hard: shown, not judged
    public string Verdict = "pass";
    // The own point judged: the region of the body it is in and that region's limit (metres).
    public string OwnRegion = "";
    public float OwnLimit;
    // At the deepest limb point: how far that limb's skin is from where its bone alone would carry
    // it. As far as it goes through, or farther: the body's weights took the skin there.
    public float LimbSkinOff;
    // Skin the item may pass by by design (the recipe's `touch`): never judged, measured. `Clear`:
    // the item's nearest vertex to that skin, below 0 through it.
    public int Touch, TouchCrossings;
    public float TouchDepth, TouchClear = float.MaxValue;
    public string TouchBone = "";
    public Vector3 UnderAt;
    public string UnderBone = "";
    public string UnderWhat = "";           // the deepest: the item's part, its place at rest, its weights
    // Where the crossings are (an edge through a face, either way): their middle in the pose, the
    // first one's item vertex (its part, place at rest, weights) and the skin's bone there.
    public Vector3 CrossAt, CrossWay;
    public string CrossBone = "", CrossWhat = "";
    public float StretchMax = 1, StretchP99 = 1, SquashMin = 1;
    public int Over15;
    public (int A, int B) StretchEdge = (-1, -1);
    public string StretchBones = "";
    public Vector3 StretchAt;               // the edge's middle at rest
    public float RigidChange;
    public bool[]? UnderVertex;             // per item welded vertex (the worst frame's)

    public JsonObject Json() => new JsonObject()
    {
        ["name"] = Name, ["frames"] = Frames, ["worstFrame"] = WorstFrame,
        ["under"] = Under, ["underDepth"] = Math.Round(UnderDepth, 4), ["underBone"] = UnderBone, ["underWhat"] = UnderWhat,
        ["underAt"] = new JsonArray(Math.Round(UnderAt.X, 3), Math.Round(UnderAt.Y, 3), Math.Round(UnderAt.Z, 3)),
        ["verdict"] = Verdict, ["judged"] = !Hard,
        ["own"] = Own, ["ownDepth"] = Math.Round(OwnDepth, 4), ["ownBone"] = OwnBone, ["ownWhat"] = OwnWhat, ["ownOffAnchor"] = Math.Round(OwnOff, 4), ["limb"] = Limb, ["limbDepth"] = Math.Round(LimbDepth, 4), ["ownFrame"] = OwnFrame, ["limbFrame"] = LimbFrame, ["holeFrame"] = HoleFrame, ["limbBone"] = LimbBone, ["limbRoom"] = Math.Round(LimbRoom, 4), ["limbRest"] = Math.Round(LimbRest, 4), ["limbWhat"] = LimbWhat,
        ["holes"] = Holes, ["holesAt"] = HolesAt, ["crossings"] = Crossings,
        ["crossAt"] = Crossings > 0 ? new JsonArray(Math.Round(CrossAt.X, 3), Math.Round(CrossAt.Y, 3), Math.Round(CrossAt.Z, 3)) : null, ["crossBone"] = CrossBone, ["crossWhat"] = CrossWhat,
        ["seen"] = Seen, ["seenDepth"] = Math.Round(SeenDepth, 4), ["seenCrossings"] = SeenCrossings,
        ["stretchMax"] = Math.Round(StretchMax, 3), ["stretchP99"] = Math.Round(StretchP99, 3), ["squashMin"] = Math.Round(SquashMin, 3), ["over1.5"] = Over15,
        ["stretchEdge"] = new JsonArray(StretchEdge.A, StretchEdge.B), ["stretchBones"] = StretchBones,
        ["stretchAt"] = new JsonArray(Math.Round(StretchAt.X, 3), Math.Round(StretchAt.Y, 3), Math.Round(StretchAt.Z, 3)),
        ["rigidChange"] = Math.Round(RigidChange, 4),
        ["ownRegion"] = OwnRegion, ["ownLimit"] = Math.Round(OwnLimit, 4), ["limbSkinOff"] = Math.Round(LimbSkinOff, 4),
        ["touch"] = Touch, ["touchDepth"] = Math.Round(TouchDepth, 4), ["touchCrossings"] = TouchCrossings, ["touchBone"] = TouchBone,
        ["touchClear"] = TouchClear == float.MaxValue ? null : Math.Round(TouchClear, 4),
    }.WithIf(OwnIsRest, "ownIsRest", true);
}

public static class JsonWith
{
    // The key added only when `when` holds: a field most rows never have stays out of their JSON.
    public static JsonObject WithIf(this JsonObject o, bool when, string key, JsonNode? value)
    {
        if (when) o[key] = value;
        return o;
    }
}

// One item on its body, with what the measures need worked out once.
public sealed class WearSubject
{
    public Composed Worn = new();
    public int Item;
    public Rigged Rig = new();
    public GarmentMesh Garment = new();
    public GarmentRecipe? Recipe;
    public bool[] Rigid = [];
    // The whole item rigid on one bone: held by its recipe, or every vertex on the same one bone.
    public bool OnOneBone => Recipe?.Hold != null || (Rigid.All(r => r) && Rig.W.Length > 0 && Rig.W.All(w => w.Length == 1 && w[0].Bone == Rig.W[0][0].Bone));
    public (int A, int B, int C)[] BodyTris = [];
    public bool[] BodyTriHidden = [];
    public int[][] BodyFaces = [];          // the body's faces as its file has them, over welded vertices
    public int[] BodyTriBone = [];          // the bone that moves each body triangle most
    public bool[] OwnBone = [];             // bones the item is weighted to (a quarter or more of some vertex)
    public SurfaceHit[] Anchor = [];        // per item vertex: the skin point under it at rest
    public (int A, int B)[] BodyEdges = [];
    public bool[] BodyEdgeDrawn = [];
    public (int A, int B)[] Edges = [], ItemTriEdges = [];
    public float[] RestLength = [];
    public List<(int A, int B, float Length)> RigidPairs = [];
    public bool[] TouchTri = [];            // body triangles of the recipe's `touch` bones
    public bool[] BodyEdgeTouch = [];       // body edges only such triangles have
    public bool HasTouch;
    public (int Bone, float W)[][] TriWeights = [];   // each body triangle's corners' weights, averaged
    public int[] TriRegion = [];            // each body triangle's region of WearLimits (-1: none)
    public WearLimits Limits = new();

    // Does an item point with these weights belong to the skin of this triangle: do they share a
    // quarter of their weight (the tunic's shoulder on the upper arm's skin, not its flank on it).
    public float Overlap(int vertex, int tri)
    {
        var shared = 0f;
        foreach (var (bone, w) in Rig.W[vertex])
            foreach (var (b, t) in TriWeights[tri])
                if (b == bone) shared += MathF.Min(w, t);
        return shared;
    }

    public static WearSubject Make(Composed worn, int item)
    {
        var rig = worn.Items[item];
        var body = worn.Body;
        var recipePath = GarmentFiles.RecipePathFor(rig.Path);
        var s = new WearSubject
        {
            Worn = worn, Item = item, Rig = rig, Garment = GarmentMesh.Build(rig.File, rig.Mesh),
            Recipe = GarmentRecipe.IsGarment(recipePath) ? GarmentRecipe.Read(recipePath) : null,
        };
        s.Limits = WearLimits.For(s.Recipe);
        s.Rigid = s.Garment.RigidParts(s.Recipe ?? new GarmentRecipe());
        // The body's triangles by its file's faces, so a hidden face's triangles are known.
        var weld = body.Mesh.Weld;
        var tris = new List<(int, int, int)>();
        var hidden = new List<bool>();
        for (var f = 0; f < body.File.Faces.Count; f++)
        {
            var face = body.File.Faces[f];
            for (var k = 1; k + 1 < face.Length; k++)
            {
                int a = weld[face[0]], b = weld[face[k]], c = weld[face[k + 1]];
                if (a == b || b == c || a == c) continue;
                tris.Add((a, b, c));
                hidden.Add(worn.Hidden[f]);
            }
        }
        s.BodyFaces = body.File.Faces.Select(face => face.Select(v => weld[v]).ToArray()).ToArray();
        s.BodyTris = [.. tris];
        s.BodyTriBone = new int[s.BodyTris.Length];
        var sum = new float[body.Bones.Count];
        for (var t = 0; t < s.BodyTris.Length; t++)
        {
            Array.Clear(sum);
            var (a, b, c) = s.BodyTris[t];
            foreach (var v in new[] { a, b, c })
                foreach (var (bone, w) in body.W[v]) sum[bone] += w;
            s.BodyTriBone[t] = Array.IndexOf(sum, sum.Max());
        }
        s.TriWeights = new (int, float)[s.BodyTris.Length][];
        s.TriRegion = new int[s.BodyTris.Length];
        var touchBone = new bool[body.Bones.Count];
        var touch = s.Recipe?.Touch ?? [];
        // Skin an opening is cut for is judged like any other (an ear through its opening is a fault).
        var opened = s.Recipe?.Openings ?? [];
        for (var b = 0; b < touchBone.Length; b++)
            touchBone[b] = touch.Any(n => n.EndsWith('*') ? body.Short[b].StartsWith(n[..^1], StringComparison.Ordinal) : body.Short[b] == n) && !opened.Any(o => o.Names(body.Short[b]));
        s.HasTouch = touchBone.Any(t => t);
        s.TouchTri = new bool[s.BodyTris.Length];
        var regionOfBone = new int[body.Bones.Count];
        for (var b = 0; b < regionOfBone.Length; b++) regionOfBone[b] = s.Limits.RegionOf(body.Short[b]);
        for (var t = 0; t < s.BodyTris.Length; t++)
        {
            var (a, b, c) = s.BodyTris[t];
            var mixed = new Dictionary<int, float>();
            foreach (var v in new[] { a, b, c })
                foreach (var (bone, w) in body.W[v]) mixed[bone] = mixed.GetValueOrDefault(bone) + w / 3f;
            s.TriWeights[t] = mixed.Select(kv => (kv.Key, kv.Value)).OrderByDescending(x => x.Value).ThenBy(x => x.Key).ToArray();
            s.TriRegion[t] = regionOfBone[s.BodyTriBone[t]];
            s.TouchTri[t] = touchBone[s.BodyTriBone[t]];
        }
        var restSkin = new TriSurface(body.Mesh.P, s.BodyTris);
        s.Anchor = rig.Mesh.P.Select(at => restSkin.Closest(at)).ToArray();
        s.OwnBone = new bool[body.Bones.Count];
        foreach (var weights in rig.W)
            foreach (var (bone, w) in weights)
                if (w >= 0.25f) s.OwnBone[bone] = true;
        s.BodyTriHidden = [.. hidden];
        var drawn = new Dictionary<(int, int), bool>();
        var touched = new Dictionary<(int, int), bool>();
        for (var t = 0; t < s.BodyTris.Length; t++)
        {
            var (a, b, c) = s.BodyTris[t];
            foreach (var (i, j) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = i < j ? (i, j) : (j, i);
                drawn[key] = drawn.GetValueOrDefault(key) || !s.BodyTriHidden[t];
                touched[key] = touched.GetValueOrDefault(key, true) && s.TouchTri[t];
            }
        }
        s.BodyEdges = [.. drawn.Keys.OrderBy(e => e.Item1).ThenBy(e => e.Item2)];
        s.BodyEdgeDrawn = s.BodyEdges.Select(e => drawn[e]).ToArray();
        s.BodyEdgeTouch = s.BodyEdges.Select(e => touched[e]).ToArray();
        var edges = new HashSet<(int, int)>();
        foreach (var face in rig.Mesh.Faces)
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                if (a != b) edges.Add(a < b ? (a, b) : (b, a));
            }
        s.Edges = [.. edges.OrderBy(e => e.Item1).ThenBy(e => e.Item2)];
        s.RestLength = s.Edges.Select(e => (rig.Mesh.P[e.A] - rig.Mesh.P[e.B]).Length()).ToArray();
        s.ItemTriEdges = GarmentFit.Edges(rig.Mesh.Tris);
        for (var part = 0; part < s.Garment.PartCount; part++)
        {
            if (!s.Rigid[part]) continue;
            var own = Enumerable.Range(0, rig.Mesh.P.Length).Where(v => s.Garment.Part[v] == part).ToList();
            if (own.Count < 2) continue;
            var far = own.OrderByDescending(v => (rig.Mesh.P[v] - rig.Mesh.P[own[0]]).LengthSquared()).First();
            for (var k = 0; k < own.Count; k++)
                foreach (var other in new[] { own[0], far, own[(k + 1) % own.Count] })
                    if (other != own[k] && (rig.Mesh.P[own[k]] - rig.Mesh.P[other]).Length() > 1e-4f)
                        s.RigidPairs.Add((own[k], other, (rig.Mesh.P[own[k]] - rig.Mesh.P[other]).Length()));
        }
        return s;
    }

    // A vertex's weights as `garment part ... weights` takes them.
    private string Set(int vertex) => string.Join(" ", Rig.W[vertex].Select(w => $"{Rig.Short[w.Bone]} {w.W.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}"));

    private string BoneAt(Vector3 p, Vector3[] bodyPosed)
    {
        var best = -1;
        var bestD = float.MaxValue;
        for (var v = 0; v < bodyPosed.Length; v++)
        {
            var d = (bodyPosed[v] - p).LengthSquared();
            if (d < bestD) { bestD = d; best = v; }
        }
        return best >= 0 && Worn.Body.Dominant(best) is var bone and >= 0 ? Worn.Body.Short[bone] : "";
    }

    // The item at `item` against the body at `body` (welded vertices of each).
    // `skin`: the body's skin at `body` over BodyTris, when the caller has it (a kit's stance, shared by its items).
    public WearNumbers Measure(string name, Vector3[] body, Vector3[] item, Matrix4x4[]? move = null, TriSurface? skin = null)
    {
        var m = new WearNumbers { Name = name, UnderVertex = new bool[item.Length] };
        skin ??= new TriSurface(body, BodyTris);
        var tris = Rig.Mesh.Tris;
        var gate = new object();
        var deepest = -1;
        int limbBone = -1, ownBone = -1, ownCorner = -1, limbCorner = -1, limbTri = -1, touchBone = -1;
        var limbAt = Vector3.Zero;
        var ownRatio = 0f;
        var touchClear = float.MaxValue;
        var touchNear = -1;
        void Under(Vector3 at, float depth, bool seen, int vertex, int corner, int tri, float overlap)
        {
            var bone = BodyTriBone[tri];
            lock (gate)
            {
                if (TouchTri[tri])
                {
                    // Skin the item may pass by: measured, never a fault.
                    m.Touch++;
                    if (depth > m.TouchDepth) { m.TouchDepth = depth; touchBone = bone; }
                    return;
                }
                m.Under++;
                if (overlap >= 0.25f)
                {
                    m.Own++;
                    var limit = Limits.Own(TriRegion[tri], Worn.Body.Mesh.H);
                    if (seen && depth / limit > ownRatio)
                    {
                        ownRatio = depth / limit;
                        m.OwnDepth = depth;
                        m.OwnLimit = limit;
                        m.OwnRegion = TriRegion[tri] >= 0 ? Limits.Regions[TriRegion[tri]].Name : "";
                        ownBone = bone;
                        ownCorner = corner;
                    }
                }
                else
                {
                    m.Limb++;
                    if (depth > m.LimbDepth) { m.LimbDepth = depth; limbBone = bone; limbAt = at; limbCorner = corner; limbTri = tri; }
                }
                if (vertex >= 0) m.UnderVertex[vertex] = true;
                if (depth > m.UnderDepth) { m.UnderDepth = depth; m.UnderAt = at; deepest = corner; }
                if (!seen) return;
                m.Seen++;
                m.SeenDepth = MathF.Max(m.SeenDepth, depth);
            }
        }
        Parallel.For(0, item.Length + tris.Length, k =>
        {
            Vector3 at;
            if (k < item.Length) at = item[k];
            else
            {
                var (a, b, c) = tris[k - item.Length];
                at = (item[a] + item[b] + item[c]) / 3f;
            }
            var d = skin.Signed(at, out var hit);
            if (hit.Found && k < item.Length && TouchTri[hit.Tri])
                lock (gate)
                    if (d < touchClear) { touchClear = d; touchNear = BodyTriBone[hit.Tri]; }
            if (!hit.Found || d >= -1e-5f) return;
            float overlap;
            if (k < item.Length) overlap = Overlap(k, hit.Tri);
            else
            {
                var (a, b, c) = tris[k - item.Length];
                overlap = (Overlap(a, hit.Tri) + Overlap(b, hit.Tri) + Overlap(c, hit.Tri)) / 3f;
            }
            Under(at, -d, !BodyTriHidden[hit.Tri], k < item.Length ? k : -1, k < item.Length ? k : tris[k - item.Length].A, hit.Tri, overlap);
        });
        int crossings = 0, seenCrossings = 0, touchCrossings = 0;
        // Where they are: (order key, place, the item vertex, the skin triangle), sorted after.
        var crossed = new List<(long Key, Vector3 At, int Vertex, int Tri)>();
        Parallel.For(0, ItemTriEdges.Length, e =>
        {
            var tri = skin.Segment(item[ItemTriEdges[e].A], item[ItemTriEdges[e].B]);
            if (tri < 0) return;
            if (TouchTri[tri]) { Interlocked.Increment(ref touchCrossings); return; }
            Interlocked.Increment(ref crossings);
            if (!BodyTriHidden[tri]) Interlocked.Increment(ref seenCrossings);
            lock (crossed) crossed.Add((e, 0.5f * (item[ItemTriEdges[e].A] + item[ItemTriEdges[e].B]), ItemTriEdges[e].A, tri));
        });
        var cloth = new TriSurface(item, tris);
        Parallel.For(0, BodyEdges.Length, e =>
        {
            var through = cloth.Segment(body[BodyEdges[e].A], body[BodyEdges[e].B]);
            if (through < 0) return;
            if (BodyEdgeTouch[e]) { Interlocked.Increment(ref touchCrossings); return; }
            Interlocked.Increment(ref crossings);
            if (BodyEdgeDrawn[e]) Interlocked.Increment(ref seenCrossings);
            var near = skin.Closest(body[BodyEdges[e].A]);
            lock (crossed) crossed.Add(((long)ItemTriEdges.Length + e, 0.5f * (body[BodyEdges[e].A] + body[BodyEdges[e].B]), tris[through].A, near.Found ? near.Tri : -1));
        });
        if (crossed.Count > 0)
        {
            crossed.Sort((a, b) => a.Key.CompareTo(b.Key));
            var middle = Vector3.Zero;
            foreach (var c in crossed) middle += c.At / crossed.Count;
            // The crossing nearest their middle stands for them (a cluster's middle is on it; two clusters: one of them).
            var first = crossed.OrderBy(c => (c.At - middle).LengthSquared()).ThenBy(c => c.Key).First();
            m.CrossAt = first.At;
            var hit = skin.Closest(first.At);
            m.CrossWay = hit.Found ? skin.Outward(first.At, hit) : Vector3.UnitZ;
            m.CrossBone = first.Tri >= 0 ? Worn.Body.Short[BodyTriBone[first.Tri]] : "";
            var part = Garment.Part[first.Vertex];
            var rest = Rig.Mesh.P[first.Vertex];
            var spread = crossed.Max(c => (c.At - middle).Length());
            m.CrossWhat = $"part {part}{(Rigid[part] ? " (rigid)" : "")} at rest {rest.X:0.###} {rest.Y:0.###} {rest.Z:0.###}: " + string.Join("+", Rig.W[first.Vertex].Select(w => $"{Rig.Short[w.Bone]} {w.W:0.##}")) +
                          $"; {crossed.Count} crossings within {spread * 1000:0} mm of {middle.X:0.###} {middle.Y:0.###} {middle.Z:0.###}";
        }
        m.Crossings = crossings;
        m.SeenCrossings = seenCrossings;
        m.TouchCrossings = touchCrossings;
        if (HasTouch)
        {
            // How near the item comes to the skin it may pass by: of its vertices whose nearest
            // skin is that skin, the least distance (below 0: through it).
            m.TouchClear = touchClear;
            if (touchBone >= 0) m.TouchBone = Worn.Body.Short[touchBone];
            else if (touchNear >= 0) m.TouchBone = Worn.Body.Short[touchNear];
        }
        if (limbTri >= 0 && move != null)
        {
            // Where the limb's skin is against where its bone alone would carry it.
            var (a, b, c) = BodyTris[limbTri];
            var off = 0f;
            foreach (var v in new[] { a, b, c }) off += (body[v] - Vector3.Transform(Worn.Body.Mesh.P[v], move[limbBone])).Length() / 3f;
            m.LimbSkinOff = off;
        }
        if (m.Under > 0) m.UnderBone = BoneAt(m.UnderAt, body);
        if (limbBone >= 0)
        {
            m.LimbBone = Worn.Body.Short[limbBone];
            m.LimbRoom = skin.Closest(limbAt, float.MaxValue, t => OwnBone[BodyTriBone[t]]).Distance;
            m.LimbRest = Anchor[limbCorner].Found ? Anchor[limbCorner].Distance : 0;
            var part = Garment.Part[limbCorner];
            var rest = Rig.Mesh.P[limbCorner];
            m.LimbWhat = $"part {part}{(Rigid[part] ? " (rigid)" : "")} at rest {rest.X:0.###} {rest.Y:0.###} {rest.Z:0.###}: " + string.Join("+", Rig.W[limbCorner].Select(w => $"{Rig.Short[w.Bone]} {w.W:0.##}"));
            m.LimbSet = Set(limbCorner);
            m.LimbPart = part;
            m.LimbRigid = Rigid[part];
            m.LimbAt = limbAt;
            m.LimbRestAt = rest;
            // Seen from outside the wearer: away from the trunk's skin nearest the place.
            var trunk = skin.Closest(limbAt, float.MaxValue, t => OwnBone[BodyTriBone[t]]);
            m.LimbWay = trunk.Found && (limbAt - trunk.Point).LengthSquared() > 1e-10f ? Vector3.Normalize(limbAt - trunk.Point) : skin.Outward(limbAt, skin.Closest(limbAt));
        }
        if (ownBone >= 0)
        {
            m.OwnBone = Worn.Body.Short[ownBone];
            m.OwnPart = Garment.Part[ownCorner];
            m.OwnRigid = Rigid[m.OwnPart];
            var at = Rig.Mesh.P[ownCorner];
            m.OwnWhat = $"part {m.OwnPart}{(m.OwnRigid ? " (rigid)" : "")} at rest {at.X:0.###} {at.Y:0.###} {at.Z:0.###}: " + string.Join("+", Rig.W[ownCorner].Select(w => $"{Rig.Short[w.Bone]} {w.W:0.##}"));
            m.OwnSet = Set(ownCorner);
            m.OwnAt = item[ownCorner];
            m.OwnRestAt = at;
            m.OwnWay = skin.Outward(item[ownCorner], skin.Closest(item[ownCorner]));
            var anchor = Anchor[ownCorner];
            if (anchor.Found)
            {
                var (a, b, c) = BodyTris[anchor.Tri];
                var carried = body[a] * anchor.U + body[b] * anchor.V + body[c] * anchor.W;
                m.OwnOff = MathF.Abs((item[ownCorner] - carried).Length() - anchor.Distance);
            }
        }
        if (deepest >= 0)
        {
            var part = Garment.Part[deepest];
            var rest = Rig.Mesh.P[deepest];
            m.UnderWhat = $"part {part}{(Rigid[part] ? " (rigid)" : "")} at rest {rest.X:0.###} {rest.Y:0.###} {rest.Z:0.###}: " + string.Join("+", Rig.W[deepest].Select(w => $"{Rig.Short[w.Bone]} {w.W:0.##}"));
        }

        var ratios = new float[Edges.Length];
        for (var e = 0; e < Edges.Length; e++)
            ratios[e] = RestLength[e] > 1e-6f ? (item[Edges[e].A] - item[Edges[e].B]).Length() / RestLength[e] : 1;
        if (ratios.Length > 0)
        {
            var sorted = (float[])ratios.Clone();
            Array.Sort(sorted);
            m.StretchMax = sorted[^1];
            m.SquashMin = sorted[0];
            m.StretchP99 = sorted[(int)(0.99f * (sorted.Length - 1))];
            m.Over15 = sorted.Count(r => r > 1.5f);
            var worst = Array.IndexOf(ratios, m.StretchMax);
            m.StretchEdge = Edges[worst];
            m.StretchAt = (Rig.Mesh.P[Edges[worst].A] + Rig.Mesh.P[Edges[worst].B]) * 0.5f;
            string Bones(int v) => string.Join("+", Rig.W[v].Select(w => $"{Rig.Short[w.Bone]} {w.W:0.##}"));
            m.StretchBones = $"{Bones(Edges[worst].A)} | {Bones(Edges[worst].B)} | rest {RestLength[worst] * 1000:0.0} mm";
            m.StretchPlace = (item[Edges[worst].A] + item[Edges[worst].B]) * 0.5f;
            m.StretchWay = skin.Outward(m.StretchPlace, skin.Closest(m.StretchPlace));
        }
        foreach (var (a, b, rest) in RigidPairs)
        {
            var change = MathF.Abs((item[a] - item[b]).Length() / rest - 1);
            if (change <= m.RigidChange) continue;
            m.RigidChange = change;
            m.RigidPart = Garment.Part[a];
            m.RigidSet = Set(a);
            m.RigidAt = item[a];
            m.RigidWay = skin.Outward(item[a], skin.Closest(item[a]));
        }
        return m;
    }

    // The faces the kit leaves out of the body that a pose opens to view: SurfaceCover's rule at
    // the pose's positions says the face shows, a tenth or more of its rays get away past every
    // item worn, and no cloth lies close behind it. A hole in the skin, seen from outside. (Skin a
    // pose pushes out through the cloth is what leaving faces out is for: the cloth shows there
    // instead. And one ray in hundreds that finds a way out along the gap between skin and cloth is
    // a glimpse nobody gets.) `item`: each item's vertices at the pose.
    public int Holes(Vector3[] body, Func<Rigged, Vector3[]> item, WearNumbers into)
    {
        var count = Holes(body, item, out var where, out var at, out var way);
        if (count > into.Holes || into.HolesAt.Length == 0) (into.HolesAt, into.HoleAt, into.HoleWay) = (where, at, way);
        return count;
    }

    public int Holes(Vector3[] body, Func<Rigged, Vector3[]> item, out string where, out Vector3 at, out Vector3 way)
    {
        where = "";
        at = way = Vector3.Zero;
        if (Worn.HiddenCount == 0) return 0;
        var cover = new List<Vector3>();
        var triangles = new List<int>();
        var tris = new List<(int, int, int)>();
        foreach (var worn in Worn.Items)
        {
            var start = cover.Count;
            cover.AddRange(item(worn));
            foreach (var (a, b, c) in worn.Mesh.Tris)
            {
                triangles.Add(start + a);
                triangles.Add(start + b);
                triangles.Add(start + c);
                tris.Add((start + a, start + b, start + c));
            }
        }
        var still = SurfaceCover.HiddenFaces(body, BodyFaces, cover, triangles, 0, Worn.Hidden);
        var cloth = new TriSurface([.. cover], [.. tris]);
        float h = Worn.Body.Mesh.H, behind = 0.02f * h, far = 4 * h;
        var cos = MathF.Cos(SurfaceCover.ConeDegrees * MathF.PI / 180f);
        var open = new bool[still.Length];
        Parallel.For(0, still.Length, f =>
        {
            if (!Worn.Hidden[f] || still[f]) return;
            var face = BodyFaces[f];
            Vector3 centre = Vector3.Zero, normal = Vector3.Zero;
            for (var k = 0; k < face.Length; k++)
            {
                Vector3 a = body[face[k]], b = body[face[(k + 1) % face.Length]];
                centre += a / face.Length;
                normal += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
            }
            if (normal.LengthSquared() < 1e-20f) return;
            normal = Vector3.Normalize(normal);
            if (cloth.Segment(centre + normal * 1e-4f, centre - normal * behind) >= 0) return;
            var axis = MathF.Abs(normal.X) <= MathF.Abs(normal.Y) && MathF.Abs(normal.X) <= MathF.Abs(normal.Z) ? Vector3.UnitX
                : MathF.Abs(normal.Y) <= MathF.Abs(normal.Z) ? Vector3.UnitY : Vector3.UnitZ;
            var t = Vector3.Normalize(Vector3.Cross(normal, axis));
            var b2 = Vector3.Cross(normal, t);
            int away = 0, cast = 0;
            for (var sample = 0; sample <= face.Length; sample++)
            {
                var origin = (sample == 0 ? centre : body[face[sample - 1]] + (centre - body[face[sample - 1]]) * SurfaceCover.CornerPull) + normal * 1e-4f * h;
                for (var i = 0; i < SurfaceCover.Rays; i++)
                {
                    var z = 1f - (i + 0.5f) / SurfaceCover.Rays * (1f - cos);
                    var r = MathF.Sqrt(MathF.Max(0f, 1f - z * z));
                    var direction = normal * z + t * (r * MathF.Cos(i * 2.39996323f)) + b2 * (r * MathF.Sin(i * 2.39996323f));
                    cast++;
                    if (cloth.Segment(origin, origin + direction * far) < 0) away++;
                }
            }
            if (away * 10 >= cast) open[f] = true;
        });
        var faces = Enumerable.Range(0, open.Length).Where(f => open[f]).ToList();
        if (faces.Count > 0)
        {
            var face = BodyFaces[faces[0]];
            for (var k = 0; k < face.Length; k++)
            {
                Vector3 a = body[face[k]], b = body[face[(k + 1) % face.Length]];
                at += a / face.Length;
                way += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
            }
            way = way.LengthSquared() > 1e-20f ? Vector3.Normalize(way) : Vector3.UnitZ;
        }
        where = string.Join("; ", faces.Take(6).Select(f =>
        {
            var centre = Vector3.Zero;
            foreach (var v in BodyFaces[f]) centre += Worn.Body.Mesh.P[v] / BodyFaces[f].Length;
            var bone = Worn.Body.Dominant(BodyFaces[f][0]);
            return $"{(bone >= 0 ? Worn.Body.Short[bone] : "?")} {centre.X:0.###} {centre.Y:0.###} {centre.Z:0.###}";
        }));
        return faces.Count;
    }

    // This item's numbers at a stance of the kit (its skin, its items' places and its holes are
    // the stance's, worked out once for every item).
    public WearNumbers At(WearFrame frame, string name)
    {
        var m = Measure(name, frame.Body, frame.Item(Item), frame.Move, frame.Skin(BodyTris));
        (m.Holes, m.HolesAt, m.HoleAt, m.HoleWay) = frame.Holes(this);
        return m;
    }

    public WearNumbers AtRest() => At(WearFrame.Rest(Worn), "rest");

    public WearNumbers Pose(PoseDef pose) => At(WearFrame.Of(Worn, PoseTest.Apply(Worn.Body, pose)), pose.Name);

    // The worst of a clip's frames (every `step`th), by what is seen, then by what is under.
    public WearNumbers Clip(string animPath, int step = 1)
    {
        var play = ClipPlayback.Load(Worn.Body, animPath);
        var total = new ClipTotal(Path.GetFileNameWithoutExtension(animPath));
        for (var f = 0; f < play.Frames; f += Math.Max(1, step)) total.Add(At(WearFrame.Of(Worn, play.Skin(f)), total.Name), f);
        return total.Done();
    }
}

// One stance of the body (rest, a pose, a clip's frame) and what every item's numbers there share:
// the body's skin, each item where the stance puts it, the holes the whole kit opens. A check of a
// kit makes each stance once for all its items; an item's numbers are the same as made alone.
public sealed class WearFrame
{
    public readonly Composed Worn;
    public readonly Vector3[] Body;
    public readonly Matrix4x4[]? Move;          // null: rest
    private readonly Vector3[]?[] _items;
    private TriSurface? _skin;
    private (int Count, string Where, Vector3 At, Vector3 Way)? _holes;
    private readonly object _gate = new();

    public WearFrame(Composed worn, Vector3[] body, Matrix4x4[]? move)
    {
        Worn = worn;
        Body = body;
        Move = move;
        _items = new Vector3[]?[worn.Items.Count];
    }

    public static WearFrame Rest(Composed worn) => new(worn, worn.Body.Mesh.P, null);

    public static WearFrame Of(Composed worn, Posed posed) => new(worn, posed.P, posed.Move);

    public Vector3[] Item(int k)
    {
        lock (_gate) return _items[k] ??= Move == null ? Worn.Items[k].Mesh.P : PoseTest.Skin(Worn.Items[k], Move, false).P;
    }

    public TriSurface Skin((int A, int B, int C)[] tris)
    {
        lock (_gate) return _skin ??= new TriSurface(Body, tris);
    }

    public (int Count, string Where, Vector3 At, Vector3 Way) Holes(WearSubject s)
    {
        lock (_gate)
        {
            if (_holes is { } known) return known;
            var count = s.Holes(Body, item => Item(Worn.Items.IndexOf(item)), out var where, out var at, out var way);
            _holes = (count, where, at, way);
            return _holes.Value;
        }
    }
}

// A clip's row from its frames' rows: the worst frame by what is seen, then by what is under; the
// worst of each measure over the frames, with the frame it was in.
public sealed class ClipTotal(string name)
{
    private readonly WearNumbers _total = new() { Name = name, Frames = 0 };
    private WearNumbers? _worst;

    public string Name => _total.Name;

    public void Add(WearNumbers m, int f)
    {
        var total = _total;
        if (m.Holes > total.Holes) (total.HolesAt, total.HoleAt, total.HoleWay, total.HoleFrame) = (m.HolesAt, m.HoleAt, m.HoleWay, f);
        total.Holes = Math.Max(total.Holes, m.Holes);
        total.Frames++;
        if (m.StretchMax > total.StretchMax) (total.StretchEdge, total.StretchBones, total.StretchAt, total.StretchPlace, total.StretchWay, total.StretchFrame) = (m.StretchEdge, m.StretchBones, m.StretchAt, m.StretchPlace, m.StretchWay, f);
        if (m.RigidChange > total.RigidChange) (total.RigidPart, total.RigidSet, total.RigidAt, total.RigidWay, total.RigidFrame) = (m.RigidPart, m.RigidSet, m.RigidAt, m.RigidWay, f);
        total.StretchMax = MathF.Max(total.StretchMax, m.StretchMax);
        total.StretchP99 = MathF.Max(total.StretchP99, m.StretchP99);
        total.SquashMin = MathF.Min(total.SquashMin, m.SquashMin);
        total.Over15 = Math.Max(total.Over15, m.Over15);
        total.RigidChange = MathF.Max(total.RigidChange, m.RigidChange);
        if (m.Crossings > total.Crossings) (total.CrossAt, total.CrossWay, total.CrossBone, total.CrossWhat) = (m.CrossAt, m.CrossWay, m.CrossBone, m.CrossWhat);
        total.Crossings = Math.Max(total.Crossings, m.Crossings);
        total.SeenCrossings = Math.Max(total.SeenCrossings, m.SeenCrossings);
        total.Under = Math.Max(total.Under, m.Under);
        total.Own = Math.Max(total.Own, m.Own);
        total.Limb = Math.Max(total.Limb, m.Limb);
        // The own point judged: the frame most over its region's limit.
        if (m.OwnLimit > 0 && (total.OwnLimit <= 0 || m.OwnDepth / m.OwnLimit > total.OwnDepth / total.OwnLimit))
        {
            (total.OwnBone, total.OwnOff, total.OwnWhat, total.OwnPart, total.OwnRigid) = (m.OwnBone, m.OwnOff, m.OwnWhat, m.OwnPart, m.OwnRigid);
            (total.OwnAt, total.OwnWay, total.OwnRestAt, total.OwnSet, total.OwnFrame) = (m.OwnAt, m.OwnWay, m.OwnRestAt, m.OwnSet, f);
            (total.OwnDepth, total.OwnLimit, total.OwnRegion) = (m.OwnDepth, m.OwnLimit, m.OwnRegion);
        }
        if (m.LimbDepth > total.LimbDepth)
        {
            (total.LimbDepth, total.LimbBone, total.LimbRoom, total.LimbRest, total.LimbWhat, total.LimbSkinOff) = (m.LimbDepth, m.LimbBone, m.LimbRoom, m.LimbRest, m.LimbWhat, m.LimbSkinOff);
            (total.LimbAt, total.LimbWay, total.LimbRestAt, total.LimbSet, total.LimbPart, total.LimbRigid, total.LimbFrame) = (m.LimbAt, m.LimbWay, m.LimbRestAt, m.LimbSet, m.LimbPart, m.LimbRigid, f);
        }
        total.Touch = Math.Max(total.Touch, m.Touch);
        total.TouchCrossings = Math.Max(total.TouchCrossings, m.TouchCrossings);
        if (m.TouchDepth > total.TouchDepth) (total.TouchDepth, total.TouchBone) = (m.TouchDepth, m.TouchBone);
        if (m.TouchClear < total.TouchClear) { total.TouchClear = m.TouchClear; if (total.TouchDepth <= 0) total.TouchBone = m.TouchBone; }
        total.Seen = Math.Max(total.Seen, m.Seen);
        total.SeenDepth = MathF.Max(total.SeenDepth, m.SeenDepth);
        if (_worst == null || (m.Holes, m.SeenCrossings + m.Seen, m.UnderDepth, m.Crossings).CompareTo((_worst.Holes, _worst.SeenCrossings + _worst.Seen, _worst.UnderDepth, _worst.Crossings)) > 0)
        {
            _worst = m;
            total.WorstFrame = f;
        }
    }

    public WearNumbers Done()
    {
        if (_worst != null)
        {
            _total.UnderDepth = _worst.UnderDepth;
            _total.UnderAt = _worst.UnderAt;
            _total.UnderBone = _worst.UnderBone;
            _total.UnderWhat = _worst.UnderWhat;
            _total.UnderVertex = _worst.UnderVertex;
        }
        return _total;
    }
}

// What a row is judged by. Lengths are shares of the body's height.
public sealed class WearLimits
{
    public float Through = 0.01f;           // the wearer's own skin, drawn, through the cloth: deeper than this fails
    public float LimbThrough = 0.01f;       // a limb the garment is not on, through it
    public int Holes;                       // left-out faces a pose opens to view
    public float NoRoom = 0.015f;           // a limb through cloth this near the body: the clip leaves no room for a garment
    public float OffAnchor = 0.004f;        // cloth this near where its skin carries it follows the skin: what goes through there is the body's fold
    public float Stretch = 2f;              // the 99th percentile of the item's edges against their rest length
    public float Rigid = 0.3f;              // a rigid part's change of shape
    public List<RegionLimit> Regions = Defaults();

    // Own skin through the cloth judged by where on the body it is. The one limit (1% of the
    // height) is what a fold of the body under loose cloth can take: such skin comes through
    // where the cloth stands off it and is seen edge-on or from inside a hem. Where the cloth lies
    // on top of a rounded limb (the shoulders, the upper arms, the neck under a collar), the skin
    // that comes through is the top of the curve, lit and in every view from the side and above:
    // a fold of depth d over a limb of radius R shows a patch about 2 sqrt(2 R d) wide, 3 mm on
    // a 4 cm upper arm already 3 cm: skin 3 to 8 mm through a tunic's
    // shoulder is plainly visible in close-up. So there
    // the limit is a fifth of it: 0.2% of the height, 2.4 mm on a 1.2 m body.
    public static List<RegionLimit> Defaults() =>
    [
        new()
        {
            Name = "shoulders", Bones = ["LeftShoulder", "RightShoulder", "LeftArm", "RightArm", "Neck"], Through = 0.002f,
            Why = "cloth on top of a rounded limb: what comes through is the lit top of the curve, seen from the side and above",
        },
    ];

    public static WearLimits For(GarmentRecipe? recipe)
    {
        var limits = new WearLimits();
        foreach (var region in recipe?.Limits ?? [])
        {
            var at = limits.Regions.FindIndex(r => r.Name == region.Name);
            var bones = region.Bones.Count > 0 ? region.Bones : at >= 0 ? limits.Regions[at].Bones : [];
            var merged = new RegionLimit { Name = region.Name, Bones = bones, Through = region.Through, Why = at >= 0 ? limits.Regions[at].Why : "the recipe's" };
            if (at >= 0) limits.Regions[at] = merged;
            else limits.Regions.Add(merged);
        }
        return limits;
    }

    public int RegionOf(string bone) =>
        Regions.FindIndex(r => r.Bones.Any(n => n.EndsWith('*') ? bone.StartsWith(n[..^1], StringComparison.Ordinal) : bone == n));

    // The own-skin limit in metres for a region (-1: the one limit).
    public float Own(int region, float height) => (region >= 0 ? Regions[region].Through : Through) * height;

    public string Text(float height) =>
        $"limits: own skin through the cloth {Through * height * 1000:0.0} mm ({Through * 100:0.##}% of the body's height)" +
        string.Concat(Regions.Select(r => $", in the {r.Name} ({string.Join(' ', r.Bones)}) {r.Through * height * 1000:0.0} mm ({r.Through * 100:0.##}%: {r.Why})")) +
        $"; a limb the garment is not on through it {LimbThrough * height * 1000:0.0} mm, " +
        $"holes {Holes}, stretch p99 x{Stretch:0.##}, a rigid part's change of shape {Rigid * 100:0}%. Judged: rest (nothing under the skin at all, no crossings), every pose not marked hard, every clip.";

    // A limb within this of the wearer's own skin, past the cloth: the pose brings it to the body
    // (a hand held to the belly) and only cloth thinner than that would clear it.
    public float ReachesBody = 0.005f;

    public string LimbWhose(WearNumbers m, float height) =>
        m.LimbSkinOff > 0 && m.LimbSkinOff >= m.LimbDepth ? "body"
        : m.LimbRoom <= NoRoom * height || m.LimbRoom - m.LimbDepth <= ReachesBody * height ? "clip" : "garment";

    // A rest fault the bone carries (MarkRest): within this of the depth at rest it is the same.
    public float RestCarried = 0.001f;

    // The rows of a wholly rigid item on one bone (held, or every part rigid on one bone's weights):
    // a row whose own skin through it is no deeper than the item's points under the skin at rest
    // has the rest fault carried into it, not one of its own, and is not judged on it again.
    public void MarkRest(List<WearNumbers> rows, WearSubject subject)
    {
        if (!subject.OnOneBone) return;
        var rest = rows.Find(r => r.Name == "rest");
        if (rest == null || rest.Under == 0) return;
        foreach (var m in rows)
            if (m.OwnDepth > 0 && m.OwnDepth <= rest.UnderDepth + RestCarried) m.OwnIsRest = true;
    }

    // "pass", or what is over its limit, worst first.
    public string Judge(WearNumbers m, float height, bool rest)
    {
        var over = new List<string>();
        if (rest && m.Under + m.Crossings > 0) over.Add("under at rest");
        if (m.Holes > Holes) over.Add("holes");
        var ownLimit = m.OwnLimit > 0 ? m.OwnLimit : Through * height;
        if (m.OwnDepth > ownLimit && !m.OwnIsRest) over.Add($"{m.OwnBone} skin through{(m.OwnRegion.Length > 0 ? $" in the {m.OwnRegion}" : "")} ({(m.OwnOff <= OffAnchor * height ? "body" : "garment")})");
        if (m.LimbDepth > LimbThrough * height) over.Add($"{m.LimbBone} through ({LimbWhose(m, height)})");
        if (m.StretchP99 > Stretch) over.Add("stretch");
        if (m.RigidChange > Rigid) over.Add("rigid bent");
        return over.Count == 0 ? "pass" : string.Join(", ", over);
    }
}

public static class GarmentCheck
{
    private static double R(double v, int digits = 4) => Math.Round(v, digits);

    public const float SweepDegrees = 30;

    // The range of motion an item passes by by design is checked over: each `touch` chain turned
    // 30 degrees each way about the two axes across it (an ear up, down, forward, back), and a held
    // item's bone nodding, turning and tilting (the head with a helmet: its rim against the neck).
    // Hard poses: measured and shown, never judged (they are wider than any clip asks).
    // The pose set with each turn of an opening's bones bound by the opening's `swing` (the
    // items' recipes in a kit: the least swing that names the bone), the pose then named
    // `<pose>@<degrees>`: what the item is expected to meet, said in the row's name.
    public static List<PoseDef> WithSwings(List<PoseDef> poses, Composed worn)
    {
        var body = worn.Body;
        var swing = new float?[body.Bones.Count];
        foreach (var item in worn.Items)
        {
            var recipePath = GarmentFiles.RecipePathFor(item.Path);
            if (!GarmentRecipe.IsGarment(recipePath)) continue;
            foreach (var rule in GarmentRecipe.Read(recipePath).Openings)
                if (rule.Swing is { } degrees)
                    for (var b = 0; b < swing.Length; b++)
                        if (rule.Names(body.Short[b])) swing[b] = MathF.Min(swing[b] ?? float.MaxValue, degrees);
        }
        if (swing.All(x => x == null)) return poses;
        var result = new List<PoseDef>();
        foreach (var pose in poses)
        {
            var bound = (float?)null;
            var copy = new PoseDef { Name = pose.Name, Ground = pose.Ground, Hard = pose.Hard, Moves = pose.Moves };
            foreach (var op in pose.Ops)
            {
                var named = Enumerable.Range(0, body.Bones.Count).Where(b => op.Bone.EndsWith('*') ? body.Short[b].StartsWith(op.Bone[..^1], StringComparison.Ordinal) : body.Short[b] == op.Bone).ToList();
                if (op.Kind == "turn" && named.Count > 0 && named.All(b => swing[b] != null) && named.Min(b => swing[b]!.Value) is var limit && MathF.Abs(op.Degrees) > limit)
                {
                    copy.Ops.Add((op.Kind, op.Bone, op.Axis, MathF.CopySign(limit, op.Degrees)));
                    bound = MathF.Max(bound ?? 0, limit);
                }
                else copy.Ops.Add(op);
            }
            if (bound is { } b2) copy.Name = $"{pose.Name}@{b2:0.##}";
            result.Add(bound != null ? copy : pose);
        }
        return result;
    }

    public static List<PoseDef> TouchSweep(WearSubject s)
    {
        var poses = new List<PoseDef>();
        var body = s.Worn.Body;
        var recipe = s.Recipe;
        if (recipe == null) return poses;
        bool Touch(int b) => b >= 0 && (recipe.Touch.Any(n => n.EndsWith('*') ? body.Short[b].StartsWith(n[..^1], StringComparison.Ordinal) : body.Short[b] == n) || recipe.Openings.Any(o => o.Names(body.Short[b])));
        for (var b = 0; b < body.Bones.Count; b++)
        {
            if (!Touch(b) || Touch(body.Bones[b].ParentIndex)) continue;
            var along = body.Tail[b] - body.Head[b];
            if (along.LengthSquared() < 1e-12f) continue;
            along = Vector3.Normalize(along);
            var first = Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var second = Vector3.Cross(along, first);
            foreach (var (axis, label) in new[] { (first, "a"), (second, "b") })
                foreach (var sign in new[] { 1f, -1f })
                {
                    // An opening's `swing` bounds the sweep of its bones (the row says the angle).
                    var swing = recipe.Openings.Where(o => o.Names(body.Short[b]) && o.Swing != null).Select(o => o.Swing!.Value).DefaultIfEmpty(SweepDegrees).Min();
                    var degrees = MathF.Min(SweepDegrees, swing);
                    var pose = new PoseDef { Name = $"sweep_{body.Short[b]}_{label}{(sign > 0 ? "+" : "-")}{(degrees < SweepDegrees ? $"@{degrees:0.##}" : "")}", Hard = true };
                    pose.Ops.Add(("turn", body.Short[b], axis, sign * degrees));
                    poses.Add(pose);
                }
        }
        if (recipe.Hold is { } hold && body.Find(hold.Bone) is var held and >= 0)
            foreach (var (axis, label, degrees) in new[] { (Vector3.UnitX, "nod", 30f), (Vector3.UnitY, "turn", 50f), (Vector3.UnitZ, "tilt", 20f) })
                foreach (var sign in new[] { 1f, -1f })
                {
                    var pose = new PoseDef { Name = $"sweep_{body.Short[held]}_{label}{(sign > 0 ? "+" : "-")}", Hard = true };
                    pose.Ops.Add(("turn", body.Short[held], axis, sign * degrees));
                    poses.Add(pose);
                }
        return poses;
    }

    // Every item's rows of a check, in the check's order: rest, the poses (rest left out), the
    // item's own sweeps, the clips. Each stance is made once for all the items (WearFrame), so a
    // kit of six costs little more than one item. `keep`: the rows to measure by name ("rest",
    // "pose <name>", a clip's name; null: all). `stance`: every shared stance as it is made (the
    // rest, each pose, each clip frame), for the item-against-item measure.
    public static List<List<WearNumbers>> Rows(Composed worn, IReadOnlyList<WearSubject> subjects, List<PoseDef> poses, IReadOnlyList<string> clips, int step,
                                               Func<string, bool>? keep = null, Action<string, int, bool, WearFrame>? stance = null)
    {
        keep ??= _ => true;
        var rows = subjects.Select(_ => new List<WearNumbers>()).ToList();
        void All(WearFrame frame, string name, bool hard, List<WearNumbers>? into = null, int frameNumber = -1, List<ClipTotal>? totals = null)
        {
            // What the items share first, then the items side by side (each one's numbers are its own).
            if (subjects.Count > 0)
            {
                frame.Skin(subjects[0].BodyTris);
                frame.Holes(subjects[0]);
            }
            var made = new WearNumbers[subjects.Count];
            Parallel.For(0, subjects.Count, k => made[k] = subjects[k].At(frame, totals != null ? totals[k].Name : name));
            for (var k = 0; k < subjects.Count; k++)
            {
                if (totals != null) { totals[k].Add(made[k], frameNumber); continue; }
                made[k].Hard = hard;
                rows[k].Add(made[k]);
            }
            stance?.Invoke(name, frameNumber, hard, frame);
        }
        if (keep("rest")) All(WearFrame.Rest(worn), "rest", false);
        foreach (var pose in poses.Where(p => p.Name != "rest"))
            if (keep("pose " + pose.Name)) All(WearFrame.Of(worn, PoseTest.Apply(worn.Body, pose)), "pose " + pose.Name, pose.Hard);
        for (var k = 0; k < subjects.Count; k++)
            foreach (var pose in TouchSweep(subjects[k]))
            {
                if (!keep("pose " + pose.Name)) continue;
                var m = subjects[k].At(WearFrame.Of(worn, PoseTest.Apply(worn.Body, pose)), "pose " + pose.Name);
                m.Hard = pose.Hard;
                rows[k].Add(m);
            }
        foreach (var clip in clips)
        {
            var name = Path.GetFileNameWithoutExtension(clip);
            if (!keep(name)) continue;
            var play = ClipPlayback.Load(worn.Body, clip);
            var totals = subjects.Select(_ => new ClipTotal(name)).ToList();
            for (var f = 0; f < play.Frames; f += Math.Max(1, step)) All(WearFrame.Of(worn, play.Skin(f)), name, false, null, f, totals);
            for (var k = 0; k < subjects.Count; k++) rows[k].Add(totals[k].Done());
        }
        return rows;
    }

    public static List<string> Clips(string bodyPath)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(bodyPath))!, Path.GetFileNameWithoutExtension(bodyPath));
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.anim").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : [];
    }

    // What holds at rest whatever the pose: the gap, the weights, the rigid parts, the hang.
    public static JsonObject RestFacts(WearSubject s)
    {
        var rig = s.Rig;
        var body = s.Worn.Body;
        var result = new JsonObject
        {
            ["item"] = rig.Path, ["body"] = body.Path, ["vertices"] = rig.File.Vertices.Count, ["faces"] = rig.File.Faces.Count,
            ["bodyFaces"] = body.File.Faces.Count, ["bodyFacesHidden"] = s.Worn.HiddenCount, ["coverMargin"] = R(s.Worn.Margin),
        };
        var parts = new JsonArray();
        for (var p = 0; p < s.Garment.PartCount; p++)
            parts.Add(new JsonObject { ["part"] = p, ["faces"] = s.Garment.PartFaces[p], ["vertices"] = s.Garment.PartVertices[p], ["closed"] = s.Garment.PartClosed[p], ["rigid"] = s.Rigid[p] });
        result["parts"] = parts;

        // ---- weights ----
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var b = 0; b < body.Bones.Count; b++) index[body.Bones[b].Name] = b;
        int over = 0, off = 0, unknown = 0, still = 0, none = 0;
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var weights in rig.File.Weights())
        {
            if (weights.Length == 0) { none++; continue; }
            if (weights.Length > Rig.RigMath.MaxInfluences) over++;
            if (MathF.Abs(weights.Sum(w => w.W) - 1) > 0.0015f) off++;
            foreach (var (bone, _) in weights)
            {
                if (!index.TryGetValue(bone, out var b)) unknown++;
                else if (!body.Bones[b].Deform) still++;
                else used.Add(body.Short[b]);
            }
        }
        result["weights"] = new JsonObject
        {
            ["ok"] = over + off + unknown + still + none == 0, ["unweighted"] = none, ["over4"] = over, ["sumNot1"] = off, ["unknownBone"] = unknown, ["nonDeformBone"] = still,
            ["bones"] = string.Join(' ', used),
        };

        // The faces as written that the editor's importer will call not planar.
        result["notPlanar"] = Measures.NotPlanar(rig.File.Vertices, rig.File.Faces);

        // ---- the gap where it hugs, the hang's flare, the rigid parts against the source ----
        var sourcePath = GarmentFiles.SourcePathFor(rig.Path);
        var skin = new TriSurface(body.Mesh.P, body.Mesh.Tris);
        var distance = new float[rig.Mesh.P.Length];
        // Skin the item passes by by design (`touch`) is not what it is near.
        var touched = s.Recipe != null ? GarmentFit.FitSkin(body, s.Recipe).Touch : null;
        var nearest = float.MaxValue;
        for (var v = 0; v < distance.Length; v++)
        {
            distance[v] = skin.Signed(rig.Mesh.P[v], out var hit);
            if (touched == null || !hit.Found || !touched[hit.Tri]) nearest = MathF.Min(nearest, distance[v]);
        }
        result["nearest"] = R(nearest == float.MaxValue ? 0 : nearest);
        if (s.Recipe is { Adopted: true })
            result["adopted"] = "taken as it stands (`garment source`): its surface is a person's, not fitted; the numbers against the source are against that surface";
        if (s.Recipe != null && GarmentHand.Stale(rig.Path, s.Recipe) is { } stale) result["stale"] = stale;
        if (s.Recipe == null)
        {
            // A final item (accepted: no recipe, no source): what is measured against the model is
            // not computed; a held item's distance off its bone's skin is, from the item itself.
            var bones = rig.W.SelectMany(w => w.Select(x => x.Bone)).Distinct().ToList();
            var heldBy = bones.Count == 1 && rig.W.All(w => w.Length == 1) ? body.Short[bones[0]] : null;
            result["final"] = "final item (no recipe, no source): not computed: the gap where it hugs, the hang's flare against the model's, the rigid parts against the source, " +
                              "the cloth through itself as placed, a held item's size against its model, the openings' facts (the skin through the item is judged as for any limb); " +
                              (heldBy != null ? $"held by {heldBy} (every vertex on it): its distance off that bone's skin from the item itself" : "its own weights as they stand");
            if (heldBy != null)
            {
                JsonObject? standoff = null;
                try { standoff = Measures.ItemStandoff(rig, body, [heldBy]); }
                catch (ArgumentException) { }
                var lowest = rig.Mesh.P.Min(q => q.Y);
                result["hold"] = new JsonObject
                {
                    ["standoff"] = standoff, ["bone"] = heldBy, ["fit"] = null, ["rimAsked"] = null, ["rim"] = R(lowest), ["scaleAgainstPlaced"] = 1.0,
                    ["text"] = $"held by {heldBy} (final, from the item itself): its lowest point at {lowest:0.###} m" + (standoff != null ? $"; off the {heldBy}'s skin: {Measures.StandoffText(standoff)}, resting at {standoff["contact"]!["at"]!.ToJsonString()}" : ""),
                };
            }
        }
        if (s.Recipe != null && File.Exists(sourcePath))
        {
            var source = RigFile.Read(sourcePath);
            // An opened item's vertices against the source's: its record in the recipe.
            var map = OpenMap.Parse(s.Recipe.WrittenOpened);
            if (map.IsEmpty ? source.Vertices.Count == rig.File.Vertices.Count : map.Count == rig.File.Vertices.Count)
            {
                var sourceMesh = GarmentMesh.Build(source);
                var placement = GarmentPlace.Run(sourceMesh, s.Recipe, body);
                var placed = new Vector3[rig.Mesh.P.Length];
                var mine = new int[sourceMesh.Mesh.P.Length];
                Array.Fill(mine, -1);
                var sourcePlaced = Enumerable.Range(0, source.Vertices.Count).Select(v => placement.P[sourceMesh.Mesh.Weld[v]]).ToArray();
                for (var v = rig.File.Vertices.Count - 1; v >= 0; v--)
                {
                    placed[rig.Mesh.Weld[v]] = map.IsEmpty ? sourcePlaced[v] : map.At(v, sourcePlaced);
                    var from = map.IsEmpty ? v : v < map.Kept.Length ? map.Kept[v] : -1;
                    if (from >= 0) mine[sourceMesh.Mesh.Weld[from]] = rig.Mesh.Weld[v];
                }
                // The cloth folded on itself by the fit (through its own triangles where it was not as placed).
                result["throughItself"] = Measures.ThroughItself(rig.Mesh.Tris, placed, rig.Mesh.P);
                if (placement.Lays.Count > 0)
                    result["lays"] = new JsonArray(placement.Lays.Select(l => (JsonNode)GarmentPlace.Ends(body, l, rig.Mesh.P, l.Members.Select(v => mine[v]).Where(v => v >= 0).Distinct())).ToArray());
                if (s.Recipe.Hold is { } hold)
                {
                    var lowest = rig.Mesh.P.Min(q => q.Y);
                    // Its distance off the bone's skin by region, and where it rests.
                    JsonObject? standoff = null;
                    try { standoff = Measures.ItemStandoff(rig, body, [hold.Bone]); }
                    catch (ArgumentException) { }
                    result["hold"] = new JsonObject
                    {
                        ["standoff"] = standoff,
                        ["bone"] = hold.Bone, ["fit"] = hold.Fit, ["rimAsked"] = hold.Rim is { } r ? R(r) : null, ["rim"] = R(lowest),
                        ["scaleAgainstPlaced"] = R(Extent(rig.Mesh.P) / MathF.Max(1e-9f, Extent(placed)), 4),
                        ["text"] = $"held by {hold.Bone}: its lowest point at {lowest:0.###} m{(hold.Rim is { } a ? $" (the picture's {a:0.###} m)" : "")}, {Extent(rig.Mesh.P) / MathF.Max(1e-9f, Extent(placed)):0.###} of the size placed" +
                                   (standoff != null ? $"; off the {hold.Bone}'s skin: {Measures.StandoffText(standoff)}, resting at {standoff["contact"]!["at"]!.ToJsonString()}" : ""),
                    };
                    static float Extent(Vector3[] p) => (p.Aggregate(new Vector3(float.MinValue), Vector3.Max) - p.Aggregate(new Vector3(float.MaxValue), Vector3.Min)).Length();
                }
                if (s.Recipe.Touch.Count > 0) result["touch"] = string.Join(' ', s.Recipe.Touch);
                if (GarmentOpen.Facts(s) is { } openings) result["open"] = openings;
                var hug = GarmentFit.Hug(s.Garment, placed, body, s.Recipe, s.Rigid);
                var gaps = Enumerable.Range(0, hug.Length).Where(v => hug[v] > 0.5f).Select(v => distance[v]).OrderBy(d => d).ToArray();
                if (gaps.Length > 0)
                {
                    var mean = gaps.Average();
                    result["hug"] = new JsonObject
                    {
                        ["vertices"] = gaps.Length, ["gap"] = R(s.Recipe.Gap), ["mean"] = R(mean), ["spread"] = R(Math.Sqrt(gaps.Average(d => (d - mean) * (d - mean)))),
                        ["least"] = R(gaps[0]), ["p05"] = R(gaps[(int)(0.05f * (gaps.Length - 1))]), ["median"] = R(gaps[gaps.Length / 2]), ["p95"] = R(gaps[(int)(0.95f * (gaps.Length - 1))]), ["most"] = R(gaps[^1]),
                        ["over3Gaps"] = gaps.Count(d => d > 3 * s.Recipe.Gap),
                    };
                }
                var hanging = Enumerable.Range(0, hug.Length).Where(v => hug[v] <= 0 && !s.Rigid[s.Garment.Part[v]] && !s.Recipe.Ropes.Contains(s.Garment.Part[v])).ToList();
                result["partFit"] = PartFit(s, placed, distance, skin, touched, map.IsEmpty ? sourceMesh : null);
                if (hanging.Count >= 12)
                {
                    float lo = hanging.Min(v => placed[v].Y), hi = hanging.Max(v => placed[v].Y);
                    var top = hanging.Where(v => placed[v].Y >= hi - 0.2f * (hi - lo)).ToList();
                    var hem = hanging.Where(v => placed[v].Y <= lo + 0.3f * (hi - lo)).ToList();
                    static float Extent(List<int> vs, Vector3[] p, int axis) => vs.Max(v => p[v][axis]) - vs.Min(v => p[v][axis]);
                    var fitted = rig.Mesh.P;
                    result["hang"] = new JsonObject
                    {
                        ["vertices"] = hanging.Count, ["least"] = R(hanging.Min(v => distance[v])),
                        ["flareWidthSource"] = R(Extent(hem, placed, 0) / Extent(top, placed, 0), 3), ["flareWidth"] = R(Extent(hem, fitted, 0) / Extent(top, fitted, 0), 3),
                        ["flareDepthSource"] = R(Extent(hem, placed, 2) / Extent(top, placed, 2), 3), ["flareDepth"] = R(Extent(hem, fitted, 2) / Extent(top, fitted, 2), 3),
                        ["hemWidth"] = R(Extent(hem, fitted, 0), 3), ["hemDepth"] = R(Extent(hem, fitted, 2), 3),
                    };
                }
                // A rigid part's vertex distances against the source's (scaled as placed; a held
                // item fitted to its bone is scaled as one, so against the scale it took).
                var k = 1f;
                if (s.Recipe.Hold is { Fit: true } && s.RigidPairs.Count > 0)
                {
                    var ratios = s.RigidPairs.Select(pair => (rig.Mesh.P[pair.A] - rig.Mesh.P[pair.B]).Length() / MathF.Max(1e-9f, (placed[pair.A] - placed[pair.B]).Length())).OrderBy(x => x).ToList();
                    k = ratios[ratios.Count / 2];
                }
                // A face plate is sized per axis (GarmentFace: wider across than up): where the pairs'
                // own ratios along x, y and z differ by over 1%, against those three scales instead.
                Vector3? axes = null;
                if (s.Recipe.Hold is { Fit: true } && s.RigidPairs.Count > 0)
                {
                    var along = new float[3];
                    for (var axis = 0; axis < 3; axis++)
                    {
                        var r = s.RigidPairs.Select(pair => (Fitted: rig.Mesh.P[pair.A] - rig.Mesh.P[pair.B], Placed: placed[pair.A] - placed[pair.B]))
                            .Where(d => MathF.Abs(d.Placed[axis]) > 0.5f * d.Placed.Length() && MathF.Abs(d.Placed[axis]) > 1e-5f)
                            .Select(d => d.Fitted[axis] / d.Placed[axis]).OrderBy(x => x).ToList();
                        along[axis] = r.Count > 0 ? r[r.Count / 2] : k;
                    }
                    if (along.Max() - along.Min() > 0.01f * k) axes = new Vector3(along[0], along[1], along[2]);
                }
                var worst = 0f;
                foreach (var (a, b, _) in s.RigidPairs)
                    worst = MathF.Max(worst, MathF.Abs((rig.Mesh.P[a] - rig.Mesh.P[b]).Length() - (axes is { } scales ? (scales * (placed[a] - placed[b])).Length() : k * (placed[a] - placed[b]).Length())));
                result["rigidShapeChange"] = R(worst, 5);
            }
        }
        return result;
    }

    // Per part as fitted: its kind, the gap asked and its distance off the skin; the centre its
    // shape is changed about (`part <n> move|turn|scale`); a rope part's section against the model
    // and its open edges off the skin.
    public static JsonArray PartFit(WearSubject s, Vector3[] placed, float[] distance, TriSurface skin, bool[]? touched, GarmentMesh? source)
    {
        var recipe = s.Recipe!;
        var rig = s.Rig;
        var g = s.Garment;
        var centres = source != null && source.PartCount == g.PartCount ? GarmentPlace.PartCentres(source, recipe) : null;
        var border = GarmentRope.Border(rig.Mesh);
        var list = new JsonArray();
        for (var part = 0; part < g.PartCount; part++)
        {
            var members = Enumerable.Range(0, rig.Mesh.P.Length).Where(v => g.Part[v] == part).ToList();
            if (members.Count == 0) continue;
            var d = members.Select(v => distance[v]).OrderBy(x => x).ToArray();
            var kind = recipe.Ropes.Contains(part) ? "rope" : recipe.PartRide.ContainsKey(part) ? "rides" : s.Rigid[part] ? "rigid" : "cloth";
            var row = new JsonObject
            {
                ["part"] = part, ["kind"] = kind, ["gap"] = R(recipe.GapOf(part)), ["gapOwn"] = recipe.PartGap.ContainsKey(part),
                ["nearestMm"] = Math.Round(d[0] * 1000, 1), ["medianMm"] = Math.Round(d[d.Length / 2] * 1000, 1),
                ["centre"] = centres != null ? Measures.J(centres[part]) : null,
                ["centreText"] = centres != null ? "what `garment part <n> move|turn|scale` turns and scales about: its vertices' mean as placed" : "an opened item: its parts are not the model's (see the model's: measure <source> bounds --by part)",
            };
            if (recipe.PartRide.TryGetValue(part, out var carrier)) row["ride"] = carrier;
            if (kind == "rope")
            {
                row["section"] = GarmentRope.Section(placed, rig.Mesh.P, members, rig.Mesh);
                var hasOpen = members.Any(v => border[v]);
                if (hasOpen) row["openEdges"] = GarmentRope.OpenEdges(rig.Mesh.P, members, border, skin, v => rig.Dominant(v) is var b and >= 0 ? rig.Short[b] : "-", 3 * recipe.GapOf(part) + 0.002f, touched == null ? null : t => !touched[t]);
            }
            list.Add(row);
        }
        return list;
    }

    public static string Table(JsonObject facts, IEnumerable<WearNumbers> rows)
    {
        var sb = new StringBuilder();
        sb.Append($"{Path.GetFileName(facts["item"]!.GetValue<string>())} on {Path.GetFileName(facts["body"]!.GetValue<string>())}: {facts["vertices"]} vertices, {facts["faces"]} faces; " +
                  $"the kit leaves out {facts["bodyFacesHidden"]} of the body's {facts["bodyFaces"]} faces (margin {facts["coverMargin"]} m)\n");
        foreach (var part in facts["parts"]!.AsArray())
            sb.Append($"  part {part!["part"]}: {part["faces"]} faces, {(part["closed"]!.GetValue<bool>() ? "closed" : "open")}, {(part["rigid"]!.GetValue<bool>() ? "rigid" : "cloth")}\n");
        if (facts["partFit"] is JsonArray partFit)
            foreach (var p in partFit)
            {
                sb.Append($"  part {p!["part"]} {p["kind"]}{(p["ride"] != null ? $" from part {p["ride"]}" : "")}: gap {Mm(p["gap"])} mm{((bool)p["gapOwn"]! ? " (its own)" : "")}, off the skin {p["nearestMm"]}..{p["medianMm"]} mm (nearest..median), centre {p["centre"]?.ToJsonString() ?? "-"}\n");
                if (p["section"]?["text"] is { } sec) sb.Append($"      section: {sec}\n");
                if (p["openEdges"]?["text"] is { } edges) sb.Append($"      open edges: {edges}\n");
            }
        var w = facts["weights"]!;
        sb.Append($"  weights: {(w["ok"]!.GetValue<bool>() ? "ok" : "FAIL")} (unweighted {w["unweighted"]}, over 4 bones {w["over4"]}, sum not 1 {w["sumNot1"]}, unknown bone {w["unknownBone"]}, non-deform bone {w["nonDeformBone"]}); bones: {w["bones"]}\n");
        sb.Append($"  nearest the skin at rest: {Mm(facts["nearest"])} mm\n");
        if (facts["notPlanar"] is { } planar)
            sb.Append($"  faces: {planar["count"]} not planar (the importer warns of them), {facts["throughItself"]?["count"]?.ToString() ?? "-"} edges of the cloth through itself made by the fit ({facts["throughItself"]?["asPlaced"]?.ToString() ?? "-"} as placed)\n");
        if (facts["hug"] is { } hug)
            sb.Append($"  hug ({hug["vertices"]} vertices, gap asked {Mm(hug["gap"])} mm): mean {Mm(hug["mean"])}, spread {Mm(hug["spread"])}, least {Mm(hug["least"])}, 5% {Mm(hug["p05"])}, median {Mm(hug["median"])}, 95% {Mm(hug["p95"])}, most {Mm(hug["most"])} mm; over 3 gaps: {hug["over3Gaps"]}\n");
        if (facts["hang"] is { } hang)
            sb.Append($"  hang ({hang["vertices"]} vertices): least {Mm(hang["least"])} mm off the skin; hem against its top, width x{hang["flareWidth"]} (source x{hang["flareWidthSource"]}), depth x{hang["flareDepth"]} (source x{hang["flareDepthSource"]}); hem {hang["hemWidth"]} x {hang["hemDepth"]} m\n");
        if (facts["rigidShapeChange"] is { } rigid)
            sb.Append($"  rigid parts against the source: worst change of a vertex distance {rigid.GetValue<double>() * 1000:0.###} mm\n");
        if (facts["hold"] is { } hold) sb.Append($"  {hold["text"]}\n");
        if (facts["lays"] is JsonArray lays)
            foreach (var lay in lays) sb.Append($"  lay{(lay!["part"]!.ToString() == "all" ? "" : $" part {lay["part"]}")}: {lay["text"]} (turned {lay["turned"]} degrees onto it)\n");
        if (facts["touch"] is { } touch) sb.Append($"  touch: {touch} (skin it passes by by design: measured in `touch mm`, its nearest distance, below 0 through it; never a fault)\n");
        if (facts["open"] is { } open) sb.Append($"  open: {open["text"]}\n");
        if (facts["adopted"] is { } adopted) sb.Append($"  adopted: {adopted}\n");
        if (facts["final"] is { } final) sb.Append($"  {final}\n");
        if (facts["stale"] is { } stale) sb.Append($"  MIRROR {stale}\n");
        sb.Append('\n');
        var touchColumn = rows.Any(r => r.TouchClear < float.MaxValue);
        sb.Append($"{"",-22}{"frames",7}{"holes",6}{"own",5}{"mm",6} {"at",-14}{"off mm",7}{"limb",6}{"mm",6} {"at",-14}{"cross",6}{"seen",6}{"p99",6}{"max",6}{"rigid%",8}{(touchColumn ? $"{"touch mm",9} {"at",-10}" : "")}  verdict" + (char)10);
        foreach (var m in rows)
            sb.Append($"{m.Name,-22}{m.Frames,7}{m.Holes,6}{m.Own,5}{m.OwnDepth * 1000,6:0.0} {(m.OwnDepth > 0 ? m.OwnBone : "-"),-14}{m.OwnOff * 1000,7:0.0}{m.Limb,6}{m.LimbDepth * 1000,6:0.0} {(m.Limb > 0 ? m.LimbBone : "-"),-14}{m.Crossings,6}{m.Seen + m.SeenCrossings,6}{m.StretchP99,6:0.00}{m.StretchMax,6:0.00}{m.RigidChange * 100,8:0.0}" +
                      $"{(touchColumn ? $"{(m.TouchClear < float.MaxValue ? (m.TouchClear * 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "-"),9} {(m.TouchBone.Length > 0 ? m.TouchBone : "-"),-10}" : "")}  {(m.Hard ? "(hard, not judged) " : "")}{m.Verdict}" + (char)10);
        return sb.ToString();

        static string Mm(JsonNode? node) => (node!.GetValue<double>() * 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    }
}
