//
//  `rig through`: what goes through what on the dressed character, in every clip frame (the clips
//  as the game plays them), ranked by what a player sees of it. The surfaces: the whole body (its
//  faces the kit leaves out under the items too), each worn item, each held prop (Score/Held.cs,
//  placed as the game places it). The faults, each a triangle's, found by a cheap test every frame:
//
//    skin_through  a body face under an item at rest (the item along its normal within Reach)
//                  gone past the item's face it was under, by Depth or more
//    hole          a body face the kit leaves out under an item (the cover rule) with the item
//                  moved HoleGap off it: what shows there is no skin at all
//    sunk          an item face outside the body at rest inside it posed
//    cloth_through an item face into another item (a closed one: inside it; an open one: past the
//                  face it was beside at rest) or, under it at rest, out through it
//    body_through  a body face inside a part of the body it shares no bone with (nor their
//                  parents or children): a hand in the thigh, the head in the chest; where the two
//                  meet at a joint within Fold steps of both (a crease) InsideWeight of it counts
//    prop_through  a held prop into the body or an item, or a finger into what the hand holds
//    prop_out      a prop's root, under the skin at rest, out of it (a growth standing off)
//    prop_floor    a prop under the floor (the body's lowest point at rest)
//    grip          a prop in the hand with no part of the hand within GripGap of it (floating)
//    standing_off  a worn piece (one connected part of an item) with no point within StandOff of
//                  the body: a cuff hanging in the air
//
//  Each found triangle is read at its patch's worst frame: what a player sees of the place, as
//  `rig faces` reads it (Views from outside, the drawn surface and the props in the way), at the
//  drawn size. What shows of a face pushed out is the face itself; of one swallowed, the surface
//  that swallowed it, where it went in. A floating grip or piece counts by the air seen beside it
//  (its gap times its girth). Patches per clip and kind, one row a place (the same part near at
//  rest, or the same moment near posed), with the depth (mm at the drawn size) and whose it is:
//  the clip's, the cloth's weights (it parts from the skin it sits on), the cloth's shape (layers
//  too close, a piece off the body at rest), the cover (faces left out where cloth lifts).
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Garment;

namespace MeshConvert.AutoRig;

public static class ThroughLimits
{
    public const float Depth = 0.003f;          // of the height: the least crossing counted
    public const float Reach = 0.05f;           // of the height: how near at rest a face must be to be under / beside another
    public const float HoleGap = 0.02f;         // of the height: an item moved this far off a face it hides
    public const float GripGap = 0.012f;        // of the height: a held prop this far from all of the hand floats
    public const float StandOff = 0.02f;        // of the height: a worn piece this far from all of the body hangs in the air
    public const float InsideWeight = 0.3f;     // the share of a crease at a joint that counts
    public const int Fold = 3;                  // body parts meeting at a joint within this many bones of both
    public const float SeenFail = 60, SeenWarn = 20;
}

public sealed class ThroughPatch
{
    public string Kind = "", Part = "", Other = "", Whose = "";
    public List<int> Tris = [];
    public int FrameCount;
    public string Where = "";
    public float Depth;                     // the deepest (m at the model's size), or the gap
    public float AreaCm2, SeenCm2;
    public float SeenShare => AreaCm2 > 0 ? SeenCm2 / AreaCm2 : 0;
    public bool Crease;                     // two body parts meeting at a joint
    public float Score;
    public string Level = "pass";
    public Fault? Spot;
    public List<string> Also = [];
}

public sealed class ThroughReport
{
    public List<ThroughPatch> Patches = [];
    public int Tris, Frames, Clips, Items, Props;
    public float Scale = 1, H;
    public Dictionary<string, int> Found = [];
    public double Seconds;
    public int Fails => Patches.Count(p => p.Level == "fail");
    public int Warns => Patches.Count(p => p.Level == "warn");
}

public static class ThroughScan
{
    private const int ReadMost = 40;     // triangles of a patch looked at
    public static readonly string[] Kinds = ["skin_through", "hole", "sunk", "cloth_through", "body_through", "prop_through", "prop_out", "prop_floor", "grip", "standing_off"];
    private const int SkinThrough = 0, Hole = 1, Sunk = 2, ClothThrough = 3, BodyThrough = 4, PropThrough = 5, PropOut = 6, PropFloor = 7, Grip = 8, StandingOff = 9;

    // One surface: the body (0), an item, a prop; its triangles a range of the scene's list.
    private sealed class Surface
    {
        public string Name = "";
        public int Kind;                    // 0 body, 1 item, 2 prop
        public int Lo, Hi;                  // its triangles
        public bool Closed;
        public HeldProp? Prop;
    }

    // What a test found for a triangle: how deep, where a player would see it, which way that
    // place faces, the other surface's triangle (global, -1 none) and whether that one swallowed it.
    private readonly record struct Hit(float Depth, Vector3 At, Vector3 Normal, int Other, bool In);

    public sealed class Scene
    {
        public Rigged Rig = new();          // what is drawn: the kit (or the body) with its props joined
        public Rigged Body = new();
        public int BodyVertices;            // the body's file vertices come first in the scene
        public List<(string Name, int Start, int Count, RigFile File)> Items = [];
        public List<string> ItemPaths = [];         // each item's file, in Items' order
        public List<HeldProp> Props = [];
        public bool[]? Hidden;              // per body face: left out under the items (the kit's cover)
        public string[] Cloth = [];         // a character in one mesh: the palette rows (how their names begin) that are what he wears

        public static Scene Load(string path)
        {
            var scene = new Scene();
            var worn = Worn.Read(path);
            Rigged drawn;
            if (worn is { IsKit: true })
            {
                var composed = worn.Compose();
                scene.Body = composed.Body;
                scene.Hidden = composed.Hidden;
                drawn = composed.Kit;
                for (var k = 0; k < composed.Items.Count; k++)
                {
                    scene.Items.Add((Path.GetFileNameWithoutExtension(composed.Items[k].Path), composed.ItemStart[k], composed.Items[k].File.Vertices.Count, composed.Items[k].File));
                    scene.ItemPaths.Add(Path.GetFullPath(composed.Items[k].Path));
                }
            }
            else
            {
                drawn = Rigged.Load(path);
                scene.Body = drawn;
            }
            scene.BodyVertices = scene.Body.File.Vertices.Count;
            scene.Props = Held.Of(path, drawn);
            if (Held.ThrownBy(System.IO.Path.GetFileNameWithoutExtension(path)) is { } thrown)
                foreach (var prop in scene.Props) prop.Thrown |= prop.Name == thrown;
            scene.Rig = Held.With(drawn, scene.Props);
            return scene;
        }
    }

    public static ThroughReport Run(Scene scene, string? only, float scale) => Run(scene, ScoreClips.Load(scene.Rig, only), scale);

    // clips: posed on the scene's rig, listed by the mesh or not. apart: a row a place in each clip, not in all of them together.
    public static ThroughReport Run(Scene scene, List<ScoreClip> clips, float scale, bool apart = false)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rig = scene.Rig;
        var mesh = rig.Mesh;
        var weld = mesh.Weld;

        // The triangles, surface by surface: the body's every face (those the kit leaves out
        // marked), each item's, each prop's; over the scene's welded vertices.
        var tris = new List<(int A, int B, int C)>();
        var hidden = new List<bool>();
        var surfaces = new List<Surface>();
        void Add(Surface s, IReadOnlyList<int[]> faces, int start, bool[]? hiddenFaces)
        {
            s.Lo = tris.Count;
            for (var f = 0; f < faces.Count; f++)
                for (var k = 1; k + 1 < faces[f].Length; k++)
                {
                    int a = weld[faces[f][0] + start], b = weld[faces[f][k] + start], c = weld[faces[f][k + 1] + start];
                    if (a == b || b == c || a == c) continue;
                    tris.Add((a, b, c));
                    hidden.Add(hiddenFaces != null && hiddenFaces[f]);
                }
            s.Hi = tris.Count;
            surfaces.Add(s);
        }
        var skin = scene.Body.File;
        bool IsCloth(int f) => scene.Cloth.Any(c => skin.FaceGradients[f].StartsWith(c, StringComparison.Ordinal));
        var clothed = scene.Cloth.Length > 0;
        if (clothed && scene.Items.Count > 0) throw new ArgumentException("--cloth is for a character in one mesh: this one wears items");
        if (clothed && !Enumerable.Range(0, skin.Faces.Count).Any(IsCloth)) throw new ArgumentException($"--cloth {string.Join(',', scene.Cloth)}: no face of the mesh has such a palette row");
        Add(new Surface { Name = "body", Kind = 0 }, clothed ? [.. skin.Faces.Where((_, f) => !IsCloth(f))] : skin.Faces, 0, scene.Hidden);
        if (clothed) Add(new Surface { Name = "clothes", Kind = 1 }, [.. skin.Faces.Where((_, f) => IsCloth(f))], 0, null);
        foreach (var item in scene.Items) Add(new Surface { Name = item.Name, Kind = 1 }, item.File.Faces, item.Start, null);
        foreach (var prop in scene.Props) Add(new Surface { Name = prop.Name, Kind = 2, Prop = prop }, prop.Faces, prop.Start, null);
        var n = tris.Count;
        var tri = tris.ToArray();
        // The body's height and its lowest point at rest (not a prop's, which may reach past them).
        float lowest = float.MaxValue, highest = float.MinValue;
        for (var t = surfaces[0].Lo; t < surfaces[0].Hi; t++)
            foreach (var v in (int[])[tri[t].A, tri[t].B, tri[t].C]) { lowest = MathF.Min(lowest, mesh.P[v].Y); highest = MathF.Max(highest, mesh.P[v].Y); }
        var h = highest - lowest;
        var surfaceOf = new int[n];
        for (var s = 0; s < surfaces.Count; s++)
        {
            for (var t = surfaces[s].Lo; t < surfaces[s].Hi; t++) surfaceOf[t] = s;
            surfaces[s].Closed = IsClosed(tri, surfaces[s].Lo, surfaces[s].Hi);
        }
        var report = new ThroughReport
        {
            Tris = n, Clips = clips.Count, Frames = clips.Sum(c => c.Play.Frames), Scale = scale, H = h,
            Items = surfaces.Count(s => s.Kind == 1), Props = scene.Props.Count,
        };

        // Per triangle: its corners' weights averaged, its main bone, its part's name.
        var bones = rig.Bones.Count;
        var triWeights = new (int Bone, float W)[n][];
        var main = new int[n];
        var partOf = new string[n];
        for (var t = 0; t < n; t++)
        {
            var weight = new Dictionary<int, float>();
            foreach (var v in (int[])[tri[t].A, tri[t].B, tri[t].C])
                foreach (var (bone, w) in rig.W[v]) weight[bone] = weight.GetValueOrDefault(bone) + w / 3;
            triWeights[t] = [.. weight.Select(kv => (kv.Key, kv.Value))];
            main[t] = weight.Count > 0 ? weight.MaxBy(kv => kv.Value).Key : 0;
            var s = surfaces[surfaceOf[t]];
            partOf[t] = s.Kind == 0 ? PoseTest.Segment(rig, main[t]) : s.Name;
        }
        // The body's regions: a face's main bone (a finger's: its hand); two regions next to each
        // other when one's bone is the other's or its parent.
        var regionBone = new int[bones];
        for (var b = 0; b < bones; b++)
        {
            regionBone[b] = b;
            for (var j = rig.Bones[b].ParentIndex; j >= 0; j = rig.Bones[j].ParentIndex)
                if (rig.Short[j].EndsWith("Hand", StringComparison.Ordinal)) { regionBone[b] = j; break; }
        }
        var regions = new Regions { Of = new int[n] };
        Array.Fill(regions.Of, -1);
        var regionBones = new List<int>();
        var regionTris = new List<List<int>>();
        for (var t = surfaces[0].Lo; t < surfaces[0].Hi; t++)
        {
            var b = regionBone[main[t]];
            var k = regionBones.IndexOf(b);
            if (k < 0) { k = regionBones.Count; regionBones.Add(b); regionTris.Add([]); }
            regions.Of[t] = k;
            regionTris[k].Add(t);
        }
        regions.Tris = [.. regionTris.Select(l => l.ToArray())];
        regions.Adjacent = new bool[regionBones.Count][];
        for (var a = 0; a < regionBones.Count; a++)
        {
            regions.Adjacent[a] = new bool[regionBones.Count];
            for (var b = 0; b < regionBones.Count; b++)
            {
                int ba = regionBones[a], bb = regionBones[b];
                int pa = rig.Bones[ba].ParentIndex, pb = rig.Bones[bb].ParentIndex;
                regions.Adjacent[a][b] = ba == bb || (pa >= 0 && regionBone[pa] == bb) || (pb >= 0 && regionBone[pb] == ba);
            }
        }
        // Per held prop in a hand: the body triangles of that hand (half their weight or more on it or below it).
        var handTris = new Dictionary<int, int[]>();
        var inHand = new Dictionary<int, bool[]>();
        foreach (var s in surfaces.Where(s => s.Prop is { Hand: true }))
        {
            var hand = s.Prop!.Joint;
            while (hand >= 0 && !rig.Short[hand].EndsWith("Hand", StringComparison.Ordinal)) hand = rig.Bones[hand].ParentIndex;
            var below = new bool[bones];
            for (var b = 0; b < bones; b++)
                for (var j = b; j >= 0; j = rig.Bones[j].ParentIndex)
                    if (j == hand) { below[b] = true; break; }
            var list = Enumerable.Range(surfaces[0].Lo, surfaces[0].Hi - surfaces[0].Lo).Where(t => triWeights[t].Where(w => below[w.Bone]).Sum(w => w.W) >= 0.5f).ToArray();
            handTris[surfaces.IndexOf(s)] = list;
            var marks = new bool[n];
            foreach (var t in list) marks[t] = true;
            inHand[surfaces.IndexOf(s)] = marks;
        }
        // Each item's pieces: its connected parts (over shared vertices), those touching at rest
        // (within 1% of the height: a flap under a belt) one piece; with their girth (2 pi x the
        // mean distance of their corners from their main bone).
        var pieceOf = new int[n];
        Array.Fill(pieceOf, -1);
        var shells = new List<(int Surface, List<int> Tris)>();
        foreach (var s in surfaces.Where(s => s.Kind == 1))
        {
            var byVertex = new Dictionary<int, List<int>>();
            for (var t = s.Lo; t < s.Hi; t++)
                foreach (var v in (int[])[tri[t].A, tri[t].B, tri[t].C])
                    (byVertex.TryGetValue(v, out var l) ? l : byVertex[v] = []).Add(t);
            for (var start = s.Lo; start < s.Hi; start++)
            {
                if (pieceOf[start] >= 0) continue;
                var list = new List<int>();
                var queue = new Queue<int>([start]);
                pieceOf[start] = shells.Count;
                while (queue.Count > 0)
                {
                    var t = queue.Dequeue();
                    list.Add(t);
                    foreach (var v in (int[])[tri[t].A, tri[t].B, tri[t].C])
                        foreach (var u in byVertex[v])
                            if (pieceOf[u] < 0) { pieceOf[u] = shells.Count; queue.Enqueue(u); }
                }
                shells.Add((surfaces.IndexOf(s), list));
            }
        }
        var group = Enumerable.Range(0, shells.Count).ToArray();
        int Group(int g) { while (group[g] != g) g = group[g] = group[group[g]]; return g; }
        for (var a = 0; a < shells.Count; a++)
        {
            var surface = new TriSurface(mesh.P, [.. shells[a].Tris.Select(t => tri[t])]);
            for (var b = a + 1; b < shells.Count; b++)
            {
                if (shells[b].Surface != shells[a].Surface || Group(a) == Group(b)) continue;
                if (shells[b].Tris.Any(t => surface.Closest(mesh.P[tri[t].A], 0.01f * h).Found)) group[Group(b)] = Group(a);
            }
        }
        var pieces = new List<(int Surface, List<int> Tris, float Girth)>();
        var pieceIndex = new Dictionary<int, int>();
        for (var k = 0; k < shells.Count; k++)
        {
            var g = Group(k);
            if (!pieceIndex.TryGetValue(g, out var index)) { index = pieceIndex[g] = pieces.Count; pieces.Add((shells[k].Surface, [], 0)); }
            pieces[index].Tris.AddRange(shells[k].Tris);
        }
        for (var k = 0; k < pieces.Count; k++)
        {
            var list = pieces[k].Tris;
            foreach (var t in list) pieceOf[t] = k;
            var bone = list.GroupBy(t => main[t]).MaxBy(g => g.Count())!.Key;
            var radius = list.Average(t => DistanceToSegment(Centre(tri[t], mesh.P), rig.Head[bone], rig.Tail[bone]));
            pieces[k] = (pieces[k].Surface, list, 2 * MathF.PI * radius);
        }

        // At rest: the body faces under an item (the item's face along their normal within Reach:
        // which, where on it, on which side, how far), every face's side of the others.
        var rest = new Frame(surfaces, tri, mesh.P, regions);
        var under = new (int Tri, float U, float V, float W, float Side, float Gap)[n];
        for (var t = 0; t < n; t++) under[t] = (-1, 0, 0, 0, 0, 0);
        var floor = lowest;
        for (var t = surfaces[0].Lo; t < surfaces[0].Hi; t++)
        {
            var c = Centre(tri[t], mesh.P);
            var normal = Normal(tri[t], mesh.P);
            if (normal == Vector3.Zero) continue;
            var best = float.MaxValue;
            for (var s = 1; s < surfaces.Count; s++)
            {
                if (surfaces[s].Kind != 1) continue;
                var hit = rest.Surface(s).Closest(c, ThroughLimits.Reach * h);
                if (!hit.Found || hit.Distance >= best) continue;
                var way = hit.Point - c;
                if (hit.Distance > 0.005f * h && Vector3.Dot(way, normal) < 0.5f * hit.Distance) continue;
                var face = rest.Surface(s).FaceNormal[hit.Tri];
                var side = Vector3.Dot(c - hit.Point, face) >= 0 ? 1f : -1f;
                best = hit.Distance;
                under[t] = (surfaces[s].Lo + hit.Tri, hit.U, hit.V, hit.W, side, hit.Distance);
            }
        }
        // The rest side of each face against each other surface it is near: +1 outside, -1
        // inside, 0 not near (a closed surface: outside).
        var restSide = new Dictionary<(int Tri, int Surface), float>();
        var restBody = new float[n];
        var restRoot = new bool[n];
        for (var s = 1; s < surfaces.Count; s++) rest.Surface(s);
        rest.BuildBody();
        // A finger's side of what its hand holds.
        foreach (var (s, list) in handTris)
            foreach (var t in list)
                if (rest.Surface(s).Signed(Centre(tri[t], mesh.P), out var hit, 0.08f * h) is var d && hit.Found && MathF.Abs(d) >= 0.001f * h)
                    restSide[(t, s)] = MathF.Sign(d);
        Parallel.For(0, n, t =>
        {
            var c = Centre(tri[t], mesh.P);
            var s = surfaceOf[t];
            if (surfaces[s].Kind == 0)
            {
                var d = rest.Body(c, 0.08f * h, out var found, out _, out _, regions.Of[t]);
                restBody[t] = found >= 0 ? d : float.MaxValue;
                return;
            }
            var held = surfaces[s].Prop is { Hand: true } ? inHand[s] : null;
            restBody[t] = rest.Body(c, 0.08f * h, out var bodyTri, out _, out _, skip: held) is var db && bodyTri >= 0 ? db : float.MaxValue;
            // A prop's root is seated in the part it is bound to; what of it lies in another part in the bind pose only is no root (a shield's straps).
            restRoot[t] = surfaces[s].Prop is { } bound && bodyTri >= 0 && regionBones[regions.Of[bodyTri]] == regionBone[bound.Joint];
            for (var o = 1; o < surfaces.Count; o++)
            {
                if (o == s || surfaces[o].Kind != 1) continue;
                var d = rest.Surface(o).Signed(c, out var hit, ThroughLimits.Reach * h);
                if (!hit.Found || rest.Surface(o).OnRim(hit) || MathF.Abs(d) < 0.001f * h) continue;
                lock (restSide) restSide[(t, o)] = MathF.Sign(d);
            }
        });

        // A thrown prop out of the hand (`throws` in art.cfg): not judged at that frame.
        var kitName = Path.GetFileNameWithoutExtension(rig.Path);
        bool[]? Away(string clip, ClipPlayback play, int frame)
        {
            bool[]? away = null;
            for (var s = 0; s < surfaces.Count; s++)
                if (surfaces[s].Prop is { Thrown: true } && Held.Away(kitName, clip, play.Markers, frame, play.Frames - 1)) (away ??= new bool[surfaces.Count])[s] = true;
            return away;
        }
        // Every frame of every clip: what each test finds, per clip (the worst and its frame).
        var kinds = Kinds.Length;
        var clipFound = new int[clips.Count][];
        var clipWorst = new float[clips.Count][];
        var clipAt = new int[clips.Count][];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        // Item faces already through another item at rest.
        var restCross = new HashSet<(int, int)>();
        foreach (var item in surfaces.Where(x => x.Kind == 1))
            for (var t = item.Lo; t < item.Hi; t++)
                for (var o = 1; o < surfaces.Count; o++)
                {
                    if (surfaces[o] == item || surfaces[o].Kind != 1) continue;
                    var other = rest.Surface(o);
                    var (a, b, c) = tri[t];
                    if (other.Segment(mesh.P[a], mesh.P[b]) >= 0 || other.Segment(mesh.P[b], mesh.P[c]) >= 0 || other.Segment(mesh.P[c], mesh.P[a]) >= 0) restCross.Add((t, o));
                }
        var tests = new Tests
        {
            RestCross = restCross,
            Surfaces = surfaces, Tris = tri, Hidden = [.. hidden], SurfaceOf = surfaceOf, Under = under, RestSide = restSide, RestBody = restBody, RestRoot = restRoot, Regions = regions,
            HandTris = handTris, InHand = inHand, Pieces = pieces, PieceOf = pieceOf, Floor = floor, H = h,
        };
        Parallel.For(0, clips.Count, options, ci =>
        {
            var play = clips[ci].Play;
            var found = new int[n * kinds];
            var worst = new float[n * kinds];
            var at = new int[n * kinds];
            var bad = new float[n * kinds];
            for (var f = 0; f < play.Frames; f++)
            {
                tests.Run(new Frame(surfaces, tri, play.Skin(f).P, regions, rest) { Away = Away(clips[ci].Name, play, f) }, bad, null);
                for (var i = 0; i < bad.Length; i++)
                {
                    if (float.IsNaN(bad[i])) continue;
                    found[i]++;
                    if (found[i] == 1 || bad[i] > worst[i]) { worst[i] = bad[i]; at[i] = f; }
                }
            }
            clipFound[ci] = found;
            clipWorst[ci] = worst;
            clipAt[ci] = at;
        });
        for (var k = 0; k < kinds; k++) report.Found[Kinds[k]] = Enumerable.Range(0, n).Count(t => clipFound.Any(found => found[t * kinds + k] > 0));

        // Patches: per clip and kind, found triangles joined over shared vertices, one part.
        var trisOf = new List<int>[mesh.P.Length];
        for (var v = 0; v < trisOf.Length; v++) trisOf[v] = [];
        for (var t = 0; t < n; t++) { trisOf[tri[t].A].Add(t); trisOf[tri[t].B].Add(t); trisOf[tri[t].C].Add(t); }
        var scale2 = scale * scale * 1e4f;
        var found_ = new List<(ThroughPatch Patch, int Clip, int Kind, int Lead, int Frame)>();
        for (var ci = 0; ci < clips.Count; ci++)
        for (var k = 0; k < kinds; k++)
        {
            var found = clipFound[ci];
            var worst = clipWorst[ci];
            var taken = new bool[n];
            for (var start = 0; start < n; start++)
            {
                if (taken[start] || found[start * kinds + k] == 0) continue;
                var patch = new ThroughPatch { Kind = Kinds[k], Part = partOf[start] };
                var queue = new Queue<int>([start]);
                taken[start] = true;
                while (queue.Count > 0)
                {
                    var t = queue.Dequeue();
                    patch.Tris.Add(t);
                    foreach (var v in (int[])[tri[t].A, tri[t].B, tri[t].C])
                        foreach (var u in trisOf[v])
                            if (!taken[u] && found[u * kinds + k] > 0 && partOf[u] == patch.Part) { taken[u] = true; queue.Enqueue(u); }
                }
                var lead = patch.Tris.MaxBy(t => worst[t * kinds + k]);
                patch.Depth = worst[lead * kinds + k];
                var frame = clipAt[ci][lead * kinds + k];
                patch.Where = $"{clips[ci].Name}:{frame}";
                patch.FrameCount = patch.Tris.Max(t => found[t * kinds + k]);
                found_.Add((patch, ci, k, lead, frame));
            }
        }
        // Read: a patch at its worst frame, each frame once, only the faces it needs tested again
        // (with what starts a piece's or a held prop's test). A patch too small to rank even if
        // all of it were seen is not looked at.
        bool Worth((ThroughPatch Patch, int Clip, int Kind, int Lead, int Frame) x)
        {
            if (x.Kind is Grip or StandingOff) return true;
            var posed = clips[x.Clip].Play.Skin(x.Frame);
            var share = x.Patch.FrameCount / (float)Math.Max(1, clips[x.Clip].Play.Frames);
            return x.Patch.Tris.Sum(t => Area(tri[t], posed.P)) * scale2 * (0.25f + 0.75f * share) >= 1;
        }
        // A clip's moments on one thread (its poses are cached per clip), the clips side by side.
        var byClip = found_.GroupBy(x => x.Clip).ToList();
        var read = new List<ThroughPatch>[byClip.Count];
        Parallel.For(0, byClip.Count, options, bc =>
        {
        var mine = read[bc] = [];
        foreach (var moment in byClip[bc].GroupBy(x => x.Frame))
        {
            var (ci, frame) = (byClip[bc].Key, moment.Key);
            var play = clips[ci].Play;
            var posed = play.Skin(frame);
            var worth = moment.Where(Worth).ToList();
            Frame? f = null;
            Hit?[]? hits = null;
            RigMesh? drawn = null;
            if (worth.Count > 0)
            {
                var need = new HashSet<int>();
                foreach (var x in worth)
                    foreach (var t in x.Patch.Tris)
                    {
                        need.Add(t);
                        var s = surfaceOf[t];
                        if (surfaces[s].Kind == 1) need.Add(pieces[pieceOf[t]].Tris[0]);
                        if (surfaces[s].Kind == 2) need.Add(surfaces[s].Lo);
                        if (x.Kind == PropThrough && surfaces[s].Kind == 0)
                            foreach (var (held, hand) in handTris)
                                if (Array.IndexOf(hand, t) >= 0) need.Add(surfaces[held].Lo);
                    }
                f = new Frame(surfaces, tri, posed.P, regions, rest) { Away = Away(clips[ci].Name, play, frame) };
                hits = new Hit?[n * kinds];
                tests.Run(f, new float[n * kinds], hits, [.. need], alone: true);
                drawn = mesh.Moved(posed.P);
            }
            foreach (var x in moment)
            {
                var (patch, _, k, lead, _) = x;
                var looked = hits != null && worth.Contains(x);
                // What is seen: of a face pushed out, the face; of one swallowed, the surface where
                // it went in; of a large patch, at most ReadMost of its triangles evenly spread,
                // their share seen standing for all.
                float area = 0, weighed = 0, crease = 0, sampled = 0, sampledSeen = 0;
                var byView = new float[FaceScan.Views.Length];
                var others = new Dictionary<int, float>();
                var verts = new HashSet<int>();
                var leadHit = looked ? hits![lead * kinds + k] : null;
                var shareFrames = patch.FrameCount / (float)Math.Max(1, play.Frames);
                var hitCount = looked ? patch.Tris.Count(t => hits![t * kinds + k] != null) : 0;
                var stride = Math.Max(1, (hitCount + ReadMost - 1) / ReadMost);
                var index = 0;
                foreach (var t in patch.Tris)
                {
                    verts.Add(tri[t].A); verts.Add(tri[t].B); verts.Add(tri[t].C);
                    if (!looked || hits![t * kinds + k] is not { } hit) continue;
                    var own = Area(tri[t], posed.P);
                    var weight = 1f;
                    if (k == BodyThrough && hit.Other >= 0 && Crease(rig, main[t], main[hit.Other])) { weight = ThroughLimits.InsideWeight; crease += own; }
                    if (k is Grip or StandingOff)
                    {
                        // The air beside it: its gap times its girth, shared over its triangles by area.
                        var whole = k == Grip ? patch.Tris.Sum(u => Area(tri[u], posed.P)) : pieces[pieceOf[t]].Tris.Sum(u => Area(tri[u], posed.P));
                        var girth = k == Grip ? 0.05f * h : pieces[pieceOf[t]].Girth;
                        own = whole > 0 ? hit.Depth * girth * own / whole : 0;
                    }
                    area += own;
                    weighed += own * weight;
                    if (index++ % stride == 0)
                    {
                        sampled += own * weight;
                        sampledSeen += own * weight * Seen(drawn!, hit, tri[t], posed.P, h, byView, own * weight);
                    }
                    if (hit.Other >= 0) others[surfaceOf[hit.Other]] = others.GetValueOrDefault(surfaceOf[hit.Other]) + own;
                }
                var seen = sampled > 0 ? weighed * sampledSeen / sampled : 0;
                patch.AreaCm2 = area * scale2;
                patch.SeenCm2 = seen * scale2;
                patch.Crease = crease > 0.5f * area;
                patch.Other = others.Count > 0 ? OtherName(surfaces[others.MaxBy(kv => kv.Value).Key], leadHit, partOf) : "";
                patch.Whose = Whose(k, lead, leadHit, triWeights, tests, pieces, pieceOf, rest, h);
                patch.Score = patch.SeenCm2 * (0.25f + 0.75f * shareFrames);
                patch.Level = patch.Score >= ThroughLimits.SeenFail ? "fail" : patch.Score >= ThroughLimits.SeenWarn ? "warn" : "pass";
                var centre = Vector3.Zero;
                var restCentre = Vector3.Zero;
                foreach (var v in verts) { centre += posed.P[v]; restCentre += mesh.P[v]; }
                centre /= verts.Count;
                restCentre /= verts.Count;
                var edges = new List<(int, int)>();
                foreach (var t in patch.Tris) { edges.Add((tri[t].A, tri[t].B)); edges.Add((tri[t].B, tri[t].C)); edges.Add((tri[t].C, tri[t].A)); }
                var lookAt = leadHit?.At ?? centre;
                patch.Spot = new Fault
                {
                    Level = patch.Level, Kind = patch.Kind, Joint = patch.Part + (patch.Other.Length > 0 ? $" / {patch.Other}" : ""), Where = patch.Where, Value = patch.Depth * scale * 1000,
                    At = centre, Look = lookAt, Rest = restCentre, Radius = MathF.Max(0.02f * h, verts.Max(v => (posed.P[v] - centre).Length()) * 1.2f), Posed = posed, Edges = edges,
                    Blame = patch.Whose, Text = $"{patch.Kind} {patch.Part}",
                };
                var bestView = byView.Max() > 0 ? FaceScan.Views[Array.IndexOf(byView, byView.Max())] : Vector3.UnitZ;
                patch.Spot.View = new View
                {
                    Name = FormattableString.Invariant($"at:{lookAt.X:0.####},{lookAt.Y:0.####},{lookAt.Z:0.####}:{bestView.X:0.###},{bestView.Y:0.###},{bestView.Z:0.###}:{0.3f * h:0.###}"),
                    Centre = lookAt, Radius = 0.3f * h, Back = bestView,
                };
                mine.Add(patch);
            }
        }
        });
        foreach (var list in read) report.Patches.AddRange(list);
        // One row a place: the same part near at rest (any kind, any clip), or the same moment
        // (clip, within two frames) near posed.
        var kept = new List<ThroughPatch>();
        foreach (var patch in report.Patches.OrderByDescending(p => p.Score))
        {
            var host = kept.FirstOrDefault(k => k.Spot != null && patch.Spot != null && (!apart || k.Where[..k.Where.LastIndexOf(':')] == patch.Where[..patch.Where.LastIndexOf(':')]) && (
                (k.Part == patch.Part && (k.Spot.Rest - patch.Spot.Rest).Length() < MathF.Max(0.06f * h, 0.5f * (k.Spot.Radius + patch.Spot.Radius))) ||
                (SameMoment(k.Where, patch.Where) && (k.Spot.At - patch.Spot.At).Length() < MathF.Max(0.06f * h, k.Spot.Radius + patch.Spot.Radius))));
            if (host != null)
            {
                if (patch.Score > 0) host.Also.Add($"{patch.Kind} {patch.Part} {patch.Where}");
                continue;
            }
            kept.Add(patch);
        }
        report.Patches = kept;
        report.Seconds = watch.Elapsed.TotalSeconds;
        return report;
    }

    private static bool SameMoment(string a, string b)
    {
        var (ia, ib) = (a.LastIndexOf(':'), b.LastIndexOf(':'));
        return ia > 0 && ib > 0 && a[..ia] == b[..ib] && Math.Abs(int.Parse(a[(ia + 1)..]) - int.Parse(b[(ib + 1)..])) <= 2;
    }

    // Two body parts meeting at a joint: a common bone within Fold steps up from both.
    private static bool Crease(Rigged rig, int a, int b)
    {
        var up = new Dictionary<int, int>();
        for (var (j, d) = (a, 0); j >= 0 && d <= ThroughLimits.Fold; j = rig.Bones[j].ParentIndex, d++) up[j] = d;
        for (var (j, d) = (b, 0); j >= 0 && d <= ThroughLimits.Fold; j = rig.Bones[j].ParentIndex, d++)
            if (up.ContainsKey(j)) return true;
        return false;
    }

    private static string OtherName(Surface s, Hit? hit, string[] partOf) => s.Kind == 0 && hit is { Other: >= 0 } h ? partOf[h.Other] : s.Name;

    private static float Overlap((int Bone, float W)[] a, (int Bone, float W)[] b)
    {
        var shared = 0f;
        foreach (var (bone, w) in a)
            foreach (var (other, v) in b)
                if (bone == other) shared += MathF.Min(w, v);
        return shared;
    }

    // Whose a fault is to mend.
    private static string Whose(int kind, int t, Hit? hit, (int Bone, float W)[][] weights, Tests tests, List<(int Surface, List<int> Tris, float Girth)> pieces, int[] pieceOf, Frame rest, float h)
    {
        switch (kind)
        {
            case Hole: return "cover";
            case Grip: return "grip";
            case StandingOff:
                return tests.PieceGap(rest, pieces[pieceOf[t]].Tris) > ThroughLimits.StandOff * h ? "cloth's shape" : "cloth's weights";
            case SkinThrough or Sunk or ClothThrough when hit is { Other: >= 0 } o:
                var overlap = Overlap(weights[t], weights[o.Other]);
                return overlap >= 0.25f ? kind == ClothThrough ? "cloth's shape" : "cloth's weights" : "clip";
            default: return "clip";
        }
    }

    // The body's regions (a bone's skin, a hand with its fingers): Of (per triangle, -1 not the
    // body's), each one's triangles, which are next to which.
    private sealed class Regions
    {
        public int[] Of = [];
        public int[][] Tris = [];
        public bool[][] Adjacent = [];
    }

    // One posed frame's surfaces, built when first asked for; the body as its regions, each its own
    // box tree, so a question about the body looks only where it could be answered.
    private sealed class Frame(List<Surface> surfaces, (int A, int B, int C)[] tris, Vector3[] p, Regions regions, Frame? restFrame = null)
    {
        public readonly Vector3[] P = p;
        public bool[]? Away;                // surfaces not there at this frame (a thrown prop)
        private readonly Frame? rest = restFrame;
        private TriSurface[]? _region;
        private (Vector3 Min, Vector3 Max)[] _regionBox = [];

        public void BuildBody()
        {
            if (_region != null) return;
            var built = new TriSurface[regions.Tris.Length];
            _regionBox = new (Vector3, Vector3)[built.Length];
            for (var k = 0; k < built.Length; k++)
            {
                var list = regions.Tris[k];
                built[k] = rest != null ? rest.Region(k).Moved(P) : new TriSurface(P, [.. list.Select(t => tris[t])]);
                Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
                foreach (var t in list)
                    foreach (var v in (int[])[tris[t].A, tris[t].B, tris[t].C]) { lo = Vector3.Min(lo, P[v]); hi = Vector3.Max(hi, P[v]); }
                _regionBox[k] = (lo, hi);
            }
            _region = built;
        }

        private TriSurface Region(int k)
        {
            BuildBody();
            return _region![k];
        }

        // The body's surface nearest c within max: the signed distance (- inside), its triangle
        // (-1: none), the point and the way out there. `except`: leave out that region and those
        // next to it, and a nearest point on a region's edge; `skip`: triangles left out.
        public float Body(Vector3 c, float max, out int tri, out Vector3 at, out Vector3 normal, int except = -1, bool[]? skip = null)
        {
            BuildBody();
            tri = -1;
            at = c;
            normal = Vector3.Zero;
            var best = max;
            var signed = max;
            for (var k = 0; k < _region!.Length; k++)
            {
                if (except >= 0 && regions.Adjacent[except][k]) continue;
                var (lo, hi) = _regionBox[k];
                if (Vector3.Max(Vector3.Max(lo - c, c - hi), Vector3.Zero).Length() >= best) continue;
                var surface = _region[k];
                var list = regions.Tris[k];
                var hit = surface.Closest(c, best, skip == null ? null : x => !skip[list[x]]);
                if (!hit.Found || hit.Distance >= best || (except >= 0 && surface.OnRim(hit))) continue;
                best = hit.Distance;
                var n = surface.NormalAt(hit);
                signed = Vector3.Dot(c - hit.Point, n) >= 0 ? hit.Distance : -hit.Distance;
                tri = list[hit.Tri];
                at = hit.Point;
                normal = n;
            }
            return signed;
        }
        private readonly TriSurface?[] _surface = new TriSurface?[surfaces.Count];
        private readonly Dictionary<int, TriSurface> _hands = [];
        private (Vector3 Min, Vector3 Max)[]? _box;

        public TriSurface Surface(int s)
        {
            if (_surface[s] is { } built) return built;
            if (rest != null) return _surface[s] = rest.Surface(s).Moved(P);
            var range = tris[surfaces[s].Lo..surfaces[s].Hi];
            return _surface[s] = new TriSurface(P, range);
        }

        public TriSurface Hand(int s, int[] list)
        {
            lock (_hands)
            {
                if (_hands.TryGetValue(s, out var built)) return built;
                return _hands[s] = rest != null ? rest.Hand(s, list).Moved(P) : new TriSurface(P, [.. list.Select(t => tris[t])]);
            }
        }

        public (Vector3 Min, Vector3 Max) Box(int s)
        {
            if (_box == null)
            {
                _box = new (Vector3, Vector3)[surfaces.Count];
                for (var k = 0; k < surfaces.Count; k++)
                {
                    Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
                    for (var t = surfaces[k].Lo; t < surfaces[k].Hi; t++)
                        foreach (var v in (int[])[tris[t].A, tris[t].B, tris[t].C]) { lo = Vector3.Min(lo, P[v]); hi = Vector3.Max(hi, P[v]); }
                    _box[k] = (lo, hi);
                }
            }
            return _box[s];
        }
    }

    // The tests of one frame: bad[t * kinds + kind] = the depth (NaN: fine); hits, when asked, where it shows.
    private sealed class Tests
    {
        public List<Surface> Surfaces = [];
        public (int A, int B, int C)[] Tris = [];
        public bool[] Hidden = [];
        public int[] SurfaceOf = [];
        public (int Tri, float U, float V, float W, float Side, float Gap)[] Under = [];
        public Dictionary<(int Tri, int Surface), float> RestSide = [];
        public float[] RestBody = [];
        public bool[] RestRoot = [];
        public Regions Regions = new();
        public HashSet<(int Tri, int Surface)> RestCross = [];
        public Dictionary<int, int[]> HandTris = [];
        public Dictionary<int, bool[]> InHand = [];
        public List<(int Surface, List<int> Tris, float Girth)> Pieces = [];
        public int[] PieceOf = [];
        public float Floor, H;


        public void Run(Frame f, float[] bad, Hit?[]? hits, int[]? only = null, bool alone = false)
        {
            Array.Fill(bad, float.NaN);
            var kinds = Kinds.Length;
            var (surfaces, tris, h) = (Surfaces, Tris, H);
            var depth = ThroughLimits.Depth * h;
            var p = f.P;
            void Set(int t, int kind, Hit hit)
            {
                var i = t * kinds + kind;
                if (!float.IsNaN(bad[i]) && bad[i] >= hit.Depth) return;
                bad[i] = hit.Depth;
                if (hits != null) hits[i] = hit;
            }
            f.BuildBody();
            for (var s = 1; s < surfaces.Count; s++) f.Surface(s);
            f.Box(0);
            var gate = new object();
            Parallel.For(0, only?.Length ?? tris.Length, new ParallelOptions { MaxDegreeOfParallelism = hits != null && !alone ? Math.Max(1, Environment.ProcessorCount / 2) : 1 }, i =>
            {
                var t = only?[i] ?? i;
                var s = SurfaceOf[t];
                if (f.Away?[s] == true) return;
                var c = Centre(tris[t], p);
                var normal = Normal(tris[t], p);
                var kind = surfaces[s].Kind;
                if (kind == 0)
                {
                    // Under an item: past its face, or the face hidden and the item gone off it.
                    var (other, u, v, w, side, gap) = Under[t];
                    if (other >= 0)
                    {
                        var (a, b, cc) = tris[other];
                        var q = p[a] * u + p[b] * v + p[cc] * w;
                        var face = Normal(tris[other], p);
                        var off = Vector3.Dot(c - q, face) * side;
                        if (off < -depth) lock (gate) Set(t, SkinThrough, new Hit(-off, c, normal, other, false));
                        else if (Hidden[t] && (c - q).Length() - gap > ThroughLimits.HoleGap * h) lock (gate) Set(t, Hole, new Hit((c - q).Length() - gap, c, normal, other, false));
                    }
                    // Inside another part of the body.
                    if (RestBody[t] > -0.002f * h)
                    {
                        var dd = f.Body(c, 0.05f * h, out var part, out var at, out var n, Regions.Of[t]);
                        if (part >= 0 && dd < -depth) lock (gate) Set(t, BodyThrough, new Hit(-dd, at, n, part, true));
                    }
                    return;
                }
                if (kind == 1)
                {
                    // Into the body.
                    if (RestBody[t] > -0.002f * h)
                    {
                        var dd = f.Body(c, 0.08f * h, out var other, out var at, out var n);
                        if (other >= 0 && dd < -depth) lock (gate) Set(t, Sunk, new Hit(-dd, at, n, other, true));
                    }
                    // Into or out through another item.
                    for (var o = 1; o < surfaces.Count; o++)
                    {
                        if (o == s || surfaces[o].Kind != 1) continue;
                        var (lo, hi) = f.Box(o);
                        if (Vector3.Max(Vector3.Max(lo - c, c - hi), Vector3.Zero).Length() > ThroughLimits.Reach * h) continue;
                        var restSide = RestSide.GetValueOrDefault((t, o));
                        var other = f.Surface(o);
                        var dd = other.Signed(c, out var hit, 2 * ThroughLimits.Reach * h);
                        if (!hit.Found || other.OnRim(hit) || MathF.Abs(dd) < depth) continue;
                        var sideNow = MathF.Sign(dd);
                        if (restSide == 0)
                        {
                            if (!surfaces[o].Closed || sideNow > 0) continue;
                            restSide = 1;
                        }
                        if (sideNow == restSide) continue;
                        var into = restSide > 0;
                        var n = other.NormalAt(hit);
                        lock (gate) Set(t, ClothThrough, into ? new Hit(-dd, hit.Point, n, surfaces[o].Lo + hit.Tri, true) : new Hit(dd, c, normal, surfaces[o].Lo + hit.Tri, false));
                    }
                    // An edge through another item's face (two pieces cutting each other, near or
                    // not at rest, open or closed), where it did not at rest: as deep as its
                    // farthest corner is from that item.
                    for (var o = 1; o < surfaces.Count; o++)
                    {
                        if (o == s || surfaces[o].Kind != 1 || RestCross.Contains((t, o))) continue;
                        var (lo, hi) = f.Box(o);
                        if (Vector3.Max(Vector3.Max(lo - c, c - hi), Vector3.Zero).Length() > 0.05f * h) continue;
                        var other = f.Surface(o);
                        var (a, b, cc) = tris[t];
                        var crossed = other.Segment(p[a], p[b]);
                        if (crossed < 0) crossed = other.Segment(p[b], p[cc]);
                        if (crossed < 0) crossed = other.Segment(p[cc], p[a]);
                        if (crossed < 0) continue;
                        var far = MathF.Max(other.Closest(p[a]).Distance, MathF.Max(other.Closest(p[b]).Distance, other.Closest(p[cc]).Distance));
                        if (far < depth) continue;
                        lock (gate) Set(t, ClothThrough, new Hit(far, c, normal, surfaces[o].Lo + crossed, false));
                    }
                    // Hanging in the air: a piece with no point near the body (read once a piece).
                    var piece = Pieces[PieceOf[t]];
                    if (piece.Tris[0] == t)
                    {
                        var g = PieceGap(f, piece.Tris);
                        if (g > ThroughLimits.StandOff * h)
                            lock (gate)
                                foreach (var x in piece.Tris) Set(x, StandingOff, new Hit(g, Centre(tris[x], p), Normal(tris[x], p), -1, false));
                    }
                    return;
                }
                // A held prop: under the floor, into the body or an item, its root out of the skin.
                var prop = surfaces[s].Prop!;
                if (c.Y < Floor - depth) lock (gate) Set(t, PropFloor, new Hit(Floor - c.Y, new Vector3(c.X, Floor, c.Z), Vector3.UnitY, -1, true));
                {
                    var restIn = RestBody[t] < 0;
                    var dd = f.Body(c, 0.08f * h, out var other, out var at, out var n, skip: prop.Hand ? InHand[s] : null);
                    if (other >= 0 && MathF.Abs(dd) >= depth)
                    {
                        if (dd < 0 && !restIn) lock (gate) Set(t, PropThrough, new Hit(-dd, at, n, other, true));
                        else if (dd > 0 && RestRoot[t] && RestBody[t] < -depth) lock (gate) Set(t, PropOut, new Hit(dd, c, normal, other, false));
                    }
                }
                for (var o = 1; o < surfaces.Count; o++)
                {
                    if (surfaces[o].Kind != 1 || !surfaces[o].Closed) continue;
                    var other = f.Surface(o);
                    var dd = other.Signed(c, out var hit, 0.08f * h);
                    if (hit.Found && dd < -depth && RestSide.GetValueOrDefault((t, o), 1) > 0)
                        lock (gate) Set(t, PropThrough, new Hit(-dd, hit.Point, other.NormalAt(hit), surfaces[o].Lo + hit.Tri, true));
                }
                if (!prop.Hand || !HandTris.TryGetValue(s, out var hand) || hand.Length == 0) return;
                // In the fist: the hand's nearest point; a finger inside it (once a prop).
                if (t != surfaces[s].Lo) return;
                var own = f.Surface(s);
                var gapMin = float.MaxValue;
                foreach (var x in hand)
                {
                    var hc = Centre(tris[x], p);
                    var dd = own.Signed(hc, out var hit, 0.2f * h);
                    if (!hit.Found) continue;
                    gapMin = MathF.Min(gapMin, surfaces[s].Closed ? MathF.Max(0, dd) : hit.Distance);
                    if (surfaces[s].Closed && dd < -depth && RestSide.GetValueOrDefault((x, s), 1) > 0)
                        lock (gate) Set(x, PropThrough, new Hit(-dd, hit.Point, own.NormalAt(hit), surfaces[s].Lo + hit.Tri, true));
                }
                if (gapMin > ThroughLimits.GripGap * h && gapMin < float.MaxValue)
                {
                    var handSurface = f.Hand(s, hand);
                    for (var x = surfaces[s].Lo; x < surfaces[s].Hi; x++)
                    {
                        var xc = Centre(tris[x], p);
                        if (!handSurface.Closest(xc, gapMin + 0.02f * h).Found) continue;
                        lock (gate) Set(x, Grip, new Hit(gapMin, xc, Normal(tris[x], p), -1, false));
                    }
                }
            });
        }

        // A worn piece's least distance from the body (0 where it is inside).
        public float PieceGap(Frame f, List<int> list)
        {
            var gap = float.MaxValue;
            foreach (var t in list)
            {
                var dd = f.Body(Centre(Tris[t], f.P), MathF.Min(gap, 0.3f * H), out var hit, out _, out _);
                if (hit < 0) continue;
                gap = MathF.Min(gap, MathF.Max(0, dd));
                if (gap <= 0) break;
            }
            return gap == float.MaxValue ? 0.3f * H : gap;
        }
    }

    private static bool IsClosed((int A, int B, int C)[] tris, int lo, int hi)
    {
        var count = new Dictionary<(int, int), int>();
        for (var t = lo; t < hi; t++)
            foreach (var (u, v) in new[] { (tris[t].A, tris[t].B), (tris[t].B, tris[t].C), (tris[t].C, tris[t].A) })
            {
                var key = u < v ? (u, v) : (v, u);
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        return count.Count > 0 && count.Values.All(c => c >= 2);
    }

    private static Vector3 Centre((int A, int B, int C) t, Vector3[] p) => (p[t.A] + p[t.B] + p[t.C]) / 3;

    private static Vector3 Normal((int A, int B, int C) t, Vector3[] p)
    {
        var n = Vector3.Cross(p[t.B] - p[t.A], p[t.C] - p[t.A]);
        return n.LengthSquared() > 1e-24f ? Vector3.Normalize(n) : Vector3.Zero;
    }

    private static float Area((int A, int B, int C) t, Vector3[] p) => Vector3.Cross(p[t.B] - p[t.A], p[t.C] - p[t.A]).Length() * 0.5f;

    private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var len = ab.LengthSquared();
        var s = len > 0 ? Math.Clamp(Vector3.Dot(p - a, ab) / len, 0, 1) : 0;
        return (p - (a + ab * s)).Length();
    }

    // The share of the views that see where a fault shows: the face itself (a few points on it)
    // or the point it went in at, a little off the surface, facing the eye, nothing drawn between.
    private static float Seen(RigMesh drawn, Hit hit, (int A, int B, int C) tri, Vector3[] p, float h, float[] byView, float area)
    {
        if (hit.Normal == Vector3.Zero) return 0;
        Span<Vector3> points = stackalloc Vector3[4];
        var count = 1;
        points[0] = hit.At;
        if (!hit.In && Area(tri, p) > 4e-4f * h * h)
        {
            var middle = Centre(tri, p);
            points[0] = middle;
            points[1] = (middle + p[tri.A]) * 0.5f;
            points[2] = (middle + p[tri.B]) * 0.5f;
            points[3] = (middle + p[tri.C]) * 0.5f;
            count = 4;
        }
        var lift = 0.003f * h;
        int seen = 0, tried = 0;
        for (var k = 0; k < FaceScan.Views.Length; k++)
        {
            var view = FaceScan.Views[k];
            var facing = Vector3.Dot(hit.Normal, view);
            for (var i = 0; i < count; i++)
            {
                tried++;
                if (facing <= 0.05f) continue;
                var from = points[i] + hit.Normal * lift + view * lift;
                if (drawn.Cast(from, view, 3 * h) != null) continue;
                seen++;
                byView[k] += area / count * facing;
            }
        }
        return tried > 0 ? seen / (float)tried : 0;
    }

    private static string Value(ThroughPatch p, float scale) => p.Kind switch
    {
        "grip" => $"{p.Depth * scale * 1000:0} mm from the hand",
        "standing_off" => $"{p.Depth * scale * 1000:0} mm off the body",
        "hole" => $"the item {p.Depth * scale * 1000:0} mm off faces the kit leaves out",
        "prop_floor" => $"{p.Depth * scale * 1000:0} mm under the floor",
        "prop_out" => $"its root {p.Depth * scale * 1000:0} mm out of the skin",
        _ => $"{p.Depth * scale * 1000:0} mm deep",
    };

    public static string Table(Rigged rig, ThroughReport report, int top = 12)
    {
        var sb = new StringBuilder();
        sb.Append($"through: {report.Fails} fail, {report.Warns} warn; {report.Patches.Count} places over {report.Tris} triangles ({report.Items} items, {report.Props} props) x {report.Frames} frames, {report.Clips} clips, drawn x{report.Scale:0.##} (" +
                  string.Join(", ", report.Found.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key} {kv.Value}")) + $") ({report.Seconds:0.0} s)\n");
        var shown = report.Patches.Where(p => p.Level != "pass").Take(top).ToList();
        foreach (var p in shown)
        {
            var part = p.Part + (p.Other.Length > 0 ? $" / {p.Other}" : "");
            sb.Append($"  {p.Level.ToUpperInvariant(),-4} {p.Kind,-13} {part,-26} {p.Where,-18} {p.SeenCm2,6:0} of {p.AreaCm2,6:0} cm2 seen{(p.Crease ? " (a crease at a joint)" : "")} {p.FrameCount,4} frames  score {p.Score:0}: {Value(p, report.Scale)}; whose: {p.Whose}" +
                      $"{(p.Also.Count > 0 ? $"; also {string.Join(", ", p.Also.Take(3))}{(p.Also.Count > 3 ? $" (+{p.Also.Count - 3})" : "")}" : "")}\n");
            if (p.Spot != null) sb.Append($"         look: {RigDoctor.ShotCommand(rig, p.Spot)}\n");
        }
        if (shown.Count == 0) sb.Append("  nothing through anything would be seen\n");
        return sb.ToString();
    }

    public static JsonObject Json(ThroughReport report, int top = 40) => new()
    {
        ["fails"] = report.Fails, ["warns"] = report.Warns, ["places"] = report.Patches.Count, ["tris"] = report.Tris, ["frames"] = report.Frames, ["clips"] = report.Clips,
        ["items"] = report.Items, ["props"] = report.Props, ["scale"] = report.Scale, ["seconds"] = Math.Round(report.Seconds, 2),
        ["found"] = new JsonObject(report.Found.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
        ["limits"] = new JsonObject
        {
            ["depth"] = ThroughLimits.Depth, ["reach"] = ThroughLimits.Reach, ["holeGap"] = ThroughLimits.HoleGap, ["gripGap"] = ThroughLimits.GripGap, ["standOff"] = ThroughLimits.StandOff,
            ["insideWeight"] = ThroughLimits.InsideWeight, ["score"] = new JsonArray(ThroughLimits.SeenWarn, ThroughLimits.SeenFail), ["ofHeight"] = Math.Round(report.H, 4),
        },
        ["worst"] = new JsonArray([.. report.Patches.Take(top).Select(p => (JsonNode)new JsonObject
        {
            ["level"] = p.Level, ["kind"] = p.Kind, ["part"] = p.Part, ["other"] = p.Other, ["at"] = p.Where, ["tris"] = p.Tris.Count,
            ["depthMm"] = Math.Round(p.Depth * report.Scale * 1000, 1), ["areaCm2"] = Math.Round(p.AreaCm2, 1), ["seenCm2"] = Math.Round(p.SeenCm2, 1),
            ["crease"] = p.Crease, ["frames"] = p.FrameCount, ["score"] = Math.Round(p.Score, 1), ["whose"] = p.Whose,
            ["centre"] = p.Spot is { } spot ? new JsonArray(Math.Round(spot.At.X, 3), Math.Round(spot.At.Y, 3), Math.Round(spot.At.Z, 3)) : null,
            ["also"] = new JsonArray([.. p.Also.Select(a => (JsonNode)a)]),
        })]),
    };
}
