//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's topology operators, as plain functions of a MeshFile and its selection
//  (bound to its topology): each returns the new mesh, topology and selection, or a refusal with
//  its reason and nothing changed (the editor logs it). Blender's operators, one direct key each,
//  no options (README "Mesh operators"). Written on MeshEdit (the working copy, renumbering and
//  attribute keeping); what an operator does by the select mode is the selection's primary kind
//  (the lowest mode on).
//
//    Delete (X)          vertices: them and every face using them (the other corners stay, loose
//                        when no face has them). Edges: them, the faces using them, and the
//                        vertices no face uses any more. Faces: them, and the vertices only they
//                        used (Blender's Delete Faces: an edge or corner another face has stays).
//                        Nothing is selected after.
//    Dissolve (Shift+X)  vertices: each one's faces joined into one face without it (a vertex on
//                        the boundary leaves it too); a vertex between two edges just leaves its
//                        faces; a loose vertex goes. Edges: the two faces of each edge joined,
//                        across selected edges only (one edge at a time, in index order: a join
//                        that would leave an unselected edge inside the face, close a ring or a
//                        hole, or touch itself is skipped and that edge stays), then the
//                        dissolved edges' ends left between two edges leave their faces
//                        (Blender's default Dissolve Vertices). Faces: each connected region of
//                        selected faces one face with its outline; vertices inside a region go.
//                        The joined face is the active face's (if it is in the region) else the
//                        largest one's: its gradient, smooth flag, group and place in the file;
//                        the corners keep the tones they had when any face had per-corner tones,
//                        else the face's tone. It begins at the corner from which it is drawn
//                        nearest to the old surface (MeshDrawn: a bent quad keeps its diagonal);
//                        what moves all the same is told. Refused (nothing changes) when a region would have
//                        a hole, touch itself at a corner, close a solid, wind its faces both
//                        ways, cross an edge with a third face, or a face would keep under 3
//                        corners.
//    Merge (M / Shift+M) the selected vertices become one: at their centre (rounded to 0.1 mm,
//                        the lowest index kept), or at the first one selected (the select
//                        history; unknown, as after a box: the active vertex; neither: refused).
//                        A face's corners that meet become one; a face pinched in two by it
//                        becomes the two faces; faces left with under 3 corners go, and faces
//                        that end up on the same corners as another go (edges that meet are one
//                        edge, so they merge by themselves).
//    Merge by distance   (Alt+M) each selected vertex joined with the selected ones on its spot (within
//                        WeldDistance), along seams: a mesh that came in with its vertices split is
//                        whole again. What may join and what may not (weights that differ, other
//                        parts, a third face on an edge, surfaces that only touch) is MeshWeld's,
//                        as MeshConvert's `weld` has it. The lowest index stays, where it is and
//                        with its weights; a joined edge that was hard only because it was open is
//                        marked sharp; the selection is kept.
//    Rotate (Ctrl+E)     each selected edge between exactly two faces moves to the next corner
//                        along both (Blender's Rotate Edge CW: each end steps back along the
//                        joined outline), the faces keeping their corner counts and the corners
//                        their tones; a sharp mark moves with it. A boundary or non-manifold edge,
//                        one whose turn would make an existing edge, a degenerate or a flipped
//                        face is skipped (all skipped: refused).
//    Face (Shift+F)      3 or more selected vertices that aren't a face already become a new
//                        n-gon whose corner order follows the mesh (MeshFaceLoop.cs): the boundary
//                        edges between them are its sides, their chains joined end to start by
//                        the shortest closing sides, loose vertices by their shortest tour; a
//                        side with two faces already or a loop crossing itself is refused; wound
//                        to agree with the faces it shares edges with (else the faces around its
//                        corners, else away from the mesh's middle). It takes the gradient, smooth flag and
//                        tones of a neighbour (the active face if it is one, else the first face
//                        sharing an edge, else a corner, else the nearest). Two vertices: refused,
//                        the format has no loose edges.
//    Sharp (Shift+E)     the selected edges (as the selection flushes them: in vertex mode the edges
//                        with both ends selected, in face mode the selected faces' edges) marked
//                        sharp, or cleared when every one of them already is (a mixed selection is
//                        marked). Only the marks change; the selection stays as it was.
//    Quads (Alt+J)       the selected faces' triangles, or all that show with nothing selected, become
//                        quads as far as that can't be seen (MeshQuads: which, and why the rest stay).
//    Thin (Shift+J)      rows of quads out of the selected faces, where neither the shape nor a frame of its clips
//                        needs them (MeshThin); their border keeps its points. ThinBorder (Ctrl+J): its points go as
//                        well, on both sides at once, through the islands beside it.
//    Weld (auto merge)   a G / R / S's commit (always on, Blender's Auto Merge): the move, then each
//                        moved vertex that landed on a vertex that didn't move (FindWelds: within
//                        WeldDistance, visible, not already that close before the move) welded
//                        into it, as Merge rebuilds faces (collapsed ones go); the selection kept,
//                        a merged vertex's place taken by its target.
//    Knife (K)           a chain of cut points (vertices, or points on edges that become new
//                        vertices) splits each face a segment crosses in two along it (MeshKnife.cs:
//                        the rules); refused when it has fewer than two points or a segment is
//                        invalid. The cut edges are selected after.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshMergeAt
{
    Center,
    First,
}

public readonly record struct MeshOpResult(bool Changed, string Message, MeshFile? Mesh = null, MeshTopology? Topology = null, MeshSelection? Selection = null)
{
    public static MeshOpResult Refused(string message) => new(false, message);
}

public static class MeshOps
{
    private sealed class Refusal(string message) : Exception(message);

    private static MeshOpResult Run(MeshFile mesh, MeshSelection selection, Func<MeshEdit, string> op)
    {
        if (!ReferenceEquals(selection.Topology, MeshTopology.Empty) && selection.Topology.VertexCount != mesh.Vertices.Count)
            throw new ArgumentException("the selection isn't bound to the mesh", nameof(selection));
        var edit = new MeshEdit(mesh, selection);
        try
        {
            var message = op(edit);
            var result = edit.Commit();
            return new MeshOpResult(true, message, result.Mesh, result.Topology, result.Selection);
        }
        catch (Refusal refusal)
        {
            return MeshOpResult.Refused(refusal.Message);
        }
    }

    // ---- delete ----

    public static MeshOpResult Delete(MeshFile mesh, MeshSelection selection) => Run(mesh, selection, m =>
    {
        var t = selection.Topology;
        var faces = new SortedSet<int>();
        var vertices = new SortedSet<int>();       // to remove when no face is left on them
        var removeVertices = new List<int>();      // to remove whatever
        switch (selection.Primary)
        {
            case MeshElementKind.Vertex:
                foreach (var v in selection.SelectedVertices())
                {
                    removeVertices.Add(v);
                    foreach (var f in m.VertexFaces(v)) faces.Add(f);
                }
                if (removeVertices.Count == 0) throw new Refusal("delete: no vertices selected");
                break;
            case MeshElementKind.Edge:
                var any = false;
                foreach (var e in selection.SelectedEdges())
                {
                    any = true;
                    foreach (var f in t.EdgeFaces(e)) faces.Add(f);
                    vertices.Add(t.Edges[e].A);
                    vertices.Add(t.Edges[e].B);
                }
                if (!any) throw new Refusal("delete: no edges selected");
                break;
            default:
                foreach (var f in selection.SelectedFaces()) faces.Add(f);
                if (faces.Count == 0) throw new Refusal("delete: no faces selected");
                break;
        }
        foreach (var f in faces)
        {
            foreach (var v in m.FaceVertices(f)) vertices.Add(v);
            m.RemoveFace(f);
        }
        foreach (var v in removeVertices) m.RemoveVertex(v);
        var loose = 0;
        if (selection.Primary != MeshElementKind.Vertex)
            foreach (var v in vertices)
                if (m.IsVertexLive(v) && m.VertexFaces(v).Count == 0)
                {
                    m.RemoveVertex(v);
                    loose++;
                }
        return $"deleted {removeVertices.Count + loose} vertices, {faces.Count} faces";
    });

    // ---- quads ----

    public static MeshOpResult Thin(MeshFile mesh, MeshSelection selection) => Thin(mesh, selection, null);
    public static MeshOpResult ThinBorder(MeshFile mesh, MeshSelection selection) => Thin(mesh, selection, new MeshThinOptions { Border = true });

    public static MeshOpResult Thin(MeshFile mesh, MeshSelection selection, MeshThinOptions? options)
    {
        if (selection.FaceCount == 0) return MeshOpResult.Refused("thin: no faces selected");
        var faces = new bool[selection.Topology.FaceCount];
        for (var f = 0; f < faces.Length; f++) faces[f] = !selection.IsFaceHidden(f) && selection.IsFaceSelected(f);
        var made = MeshThin.Make(mesh, selection, faces, options);
        return made.Changed ? new MeshOpResult(true, made.Say(), made.Mesh, made.Topology, made.Selection) : MeshOpResult.Refused($"thin: {made.Say()}");
    }

    public static MeshOpResult Quads(MeshFile mesh, MeshSelection selection) => Quads(mesh, selection, null);

    public static MeshOpResult Quads(MeshFile mesh, MeshSelection selection, MeshQuadOptions? options)
    {
        var all = selection.VertexCount == 0;
        if (!all && selection.FaceCount == 0) return MeshOpResult.Refused("quads: no faces selected (nothing selected: the whole mesh)");
        var faces = new bool[selection.Topology.FaceCount];
        for (var f = 0; f < faces.Length; f++) faces[f] = !selection.IsFaceHidden(f) && (all || selection.IsFaceSelected(f));
        var made = MeshQuads.Make(mesh, selection, faces, options);
        var left = made.Triangles - made.Joined * 2;
        var why = left > 0 ? $"; {left} triangles stay: {made.Why()}" : "";
        if (!made.Changed) return MeshOpResult.Refused(made.Triangles == 0 ? "quads: no triangles there" : $"quads: nothing to join{why}");
        return new MeshOpResult(true, $"{made.Joined * 2} triangles joined to {made.Joined} quads{(made.Points + made.Edges > 0 ? $", {made.Edges} edges and {made.Points} points that nothing needed gone" : "")}{why}", made.Mesh, made.Topology, made.Selection);
    }

    // ---- dissolve ----

    public static MeshOpResult Dissolve(MeshFile mesh, MeshSelection selection) => selection.Primary switch
    {
        MeshElementKind.Vertex => DissolveVertices(mesh, selection),
        MeshElementKind.Edge => DissolveEdges(mesh, selection),
        _ => DissolveFaces(mesh, selection),
    };

    public static MeshOpResult DissolveVertices(MeshFile mesh, MeshSelection selection) => Run(mesh, selection, m =>
    {
        var active = selection.Active.Kind == MeshElementKind.Face ? selection.Active.Index : -1;
        var neighbours = new HashSet<int>();
        var count = 0;
        var joined = new List<int>();
        var from = new Dictionary<int, HashSet<int>>();
        foreach (var v in selection.SelectedVertices())
        {
            if (!m.IsVertexLive(v)) continue;
            count++;
            var faces = new List<int>(m.VertexFaces(v));
            if (faces.Count == 0)
            {
                m.RemoveVertex(v);
                continue;
            }
            m.Neighbours(v, neighbours);
            if (neighbours.Count == 2)
            {
                // Between two edges: it leaves its faces.
                if (!LeaveFaces(m, v, from)) throw new Refusal($"dissolve: vertex {v} is a corner of a triangle; dissolving it would leave a face with 2 corners");
                m.RemoveVertex(v);
                continue;
            }
            var face = JoinRegion(m, faces, active, dropVertex: v, what: $"the faces around vertex {v}", from);
            joined.Add(face);
            m.RemoveVertex(v);
        }
        if (count == 0) throw new Refusal("dissolve: no vertices selected");
        foreach (var f in joined)
            if (m.IsFaceLive(f)) m.SelectFace(f);
        return $"dissolved {count} vertices{Settled(m, mesh, from)}";
    });

    public static MeshOpResult DissolveEdges(MeshFile mesh, MeshSelection selection) => Run(mesh, selection, m =>
    {
        var t = selection.Topology;
        var active = selection.Active.Kind == MeshElementKind.Face ? selection.Active.Index : -1;
        var edges = new List<int>(selection.SelectedEdges());
        if (edges.Count == 0) throw new Refusal("dissolve: no edges selected");
        var selectedEdges = new HashSet<int>(edges);
        // Faces joined across selected edges only, one edge at a time (in index order): a join
        // goes ahead only when the joined faces still make one valid face, so an unselected
        // edge never ends up inside one, and a ring never closes on itself (the edge stays).
        var setOf = new int[t.FaceCount];
        var members = new List<int>?[t.FaceCount];
        for (var f = 0; f < setOf.Length; f++) setOf[f] = f;
        List<int> Members(int set) => members[set] ??= [set];
        string? reason = null;
        foreach (var e in edges)
        {
            var faces = t.EdgeFaces(e);
            if (faces.Length > 2) throw new Refusal($"dissolve: edge {t.Edges[e].A}-{t.Edges[e].B} has {faces.Length} faces (non-manifold)");
            if (faces.Length != 2) continue;
            var a = setOf[faces[0]];
            var b = setOf[faces[1]];
            if (a == b) continue;
            var joined = new List<int>(Members(a));
            joined.AddRange(Members(b));
            var problem = JoinProblem(t, joined, selectedEdges);
            if (problem != null)
            {
                reason ??= $"edge {t.Edges[e].A}-{t.Edges[e].B}: {problem}";
                continue;
            }
            if (Members(a).Count < Members(b).Count) (a, b) = (b, a);
            foreach (var f in Members(b)) setOf[f] = a;
            Members(a).AddRange(Members(b));
            members[b] = null;
        }
        // Dissolved: the selected edges now inside a joined face; kept: the rest between two faces.
        var ends = new SortedSet<int>();
        var keptEnds = new HashSet<int>();
        int dissolved = 0, kept = 0;
        foreach (var e in edges)
        {
            var faces = t.EdgeFaces(e);
            if (faces.Length != 2) continue;
            var (ea, eb) = t.Edges[e];
            if (setOf[faces[0]] == setOf[faces[1]])
            {
                dissolved++;
                ends.Add(ea);
                ends.Add(eb);
            }
            else
            {
                kept++;
                keptEnds.Add(ea);
                keptEnds.Add(eb);
            }
        }
        var regions = new List<List<int>>();
        foreach (var list in members)
            if (list != null && list.Count >= 2) regions.Add(list);
        if (regions.Count == 0)
            throw new Refusal(reason != null ? $"dissolve: {reason}" : "dissolve: no selected edge is between two faces");
        var from = new Dictionary<int, HashSet<int>>();
        var joinedFaces = JoinRegions(m, regions, active, from);
        // Blender's Dissolve Vertices: the dissolved edges' ends left between two edges leave
        // their faces (not the ends of an edge that stays).
        var neighbours = new HashSet<int>();
        foreach (var v in ends)
        {
            if (!m.IsVertexLive(v) || keptEnds.Contains(v)) continue;
            if (m.VertexFaces(v).Count == 0)
            {
                m.RemoveVertex(v);
                continue;
            }
            m.Neighbours(v, neighbours);
            if (neighbours.Count == 2 && LeaveFaces(m, v, from)) m.RemoveVertex(v);
        }
        foreach (var f in joinedFaces)
            if (m.IsFaceLive(f)) m.SelectFace(f);
        return $"dissolved {dissolved} edges into {joinedFaces.Count} faces" + (kept > 0 ? $"; kept {kept} ({reason})" : "") + Settled(m, mesh, from);
    });

    // Why faces (of the topology) joined into one would not make a valid face: an unselected
    // edge or a non-manifold one inside, faces wound both ways, a corner where the outline
    // touches itself, a hole or ring (more than one outline), a closed solid; null when they would.
    private static string? JoinProblem(MeshTopology t, List<int> faces, HashSet<int> selectedEdges)
    {
        var inSet = new HashSet<int>(faces);
        var next = new Dictionary<int, int>();
        foreach (var f in faces)
        {
            var v = t.FaceVertices[f];
            for (var k = 0; k < v.Length; k++)
            {
                var a = v[k];
                var b = v[(k + 1) % v.Length];
                var e = t.FindEdge(a, b);
                var shared = t.EdgeFaces(e);
                var inside = 0;
                var other = -1;
                foreach (var g in shared)
                    if (inSet.Contains(g))
                    {
                        inside++;
                        if (g != f) other = g;
                    }
                if (inside == 1)
                {
                    if (!next.TryAdd(a, b)) return $"the joined face would touch itself at vertex {a}";
                    continue;
                }
                if (shared.Length > 2) return $"edge {a}-{b} is non-manifold";
                if (!selectedEdges.Contains(e)) return $"unselected edge {a}-{b} would end up inside the joined face";
                if (other >= 0 && DirectedIn(t.FaceVertices[other], a, b)) return $"the faces either side of {a}-{b} face opposite ways";
            }
        }
        if (next.Count == 0) return "the faces close a solid";
        var start = next.Keys.First();
        var at = start;
        var steps = 0;
        do
        {
            at = next[at];
            steps++;
        }
        while (at != start && steps <= next.Count);
        if (steps != next.Count) return "the joined faces would go all the way round (a ring or a hole)";
        return steps < 3 ? "the joined face would have under 3 corners" : null;
    }

    private static bool DirectedIn(int[] face, int a, int b)
    {
        for (var k = 0; k < face.Length; k++)
            if (face[k] == a && face[(k + 1) % face.Length] == b) return true;
        return false;
    }

    public static MeshOpResult DissolveFaces(MeshFile mesh, MeshSelection selection) => Run(mesh, selection, m =>
    {
        var t = selection.Topology;
        var active = selection.Active.Kind == MeshElementKind.Face ? selection.Active.Index : -1;
        var regions = new UnionFind(t.FaceCount);
        var selected = 0;
        foreach (var f in selection.SelectedFaces())
        {
            selected++;
            foreach (var e in t.FaceEdges[f])
                foreach (var g in t.EdgeFaces(e))
                    if (g != f && selection.IsFaceSelected(g)) regions.Union(f, g);
        }
        if (selected == 0) throw new Refusal("dissolve: no faces selected");
        var from = new Dictionary<int, HashSet<int>>();
        var joined = JoinRegions(m, regions, t.FaceCount, active, from, onlySelected: selection);
        if (joined.Count == 0) throw new Refusal("dissolve: select two or more faces that share an edge");
        foreach (var f in joined)
            if (m.IsFaceLive(f)) m.SelectFace(f);
        if (active >= 0 && joined.Contains(active)) m.SetActiveFace(active);
        return $"dissolved {selected} faces into {joined.Count}{Settled(m, mesh, from)}";
    });

    // The joined faces drawn as near to the old ones as they can be, and what is off all the same, in words.
    private static string Settled(MeshEdit m, MeshFile old, Dictionary<int, HashSet<int>> from) =>
        MeshDrawn.Settle(m, old, from) is (> 0 and var faces, var furthest) ? FormattableString.Invariant($"; the surface of {faces} of them moves, by up to {furthest * 1000f:0.0#} mm") : "";

    // Every region (union-find sets) of 2 or more faces joined; the joined faces.
    private static List<int> JoinRegions(MeshEdit m, UnionFind regions, int faceCount, int active, Dictionary<int, HashSet<int>> from, MeshSelection? onlySelected = null)
    {
        var sets = new Dictionary<int, List<int>>();
        for (var f = 0; f < faceCount; f++)
        {
            if (!regions.IsJoined(f)) continue;
            if (onlySelected != null && !onlySelected.IsFaceSelected(f)) continue;
            var root = regions.Find(f);
            if (!sets.TryGetValue(root, out var list)) sets[root] = list = [];
            list.Add(f);
        }
        return JoinRegions(m, sets.Values, active, from);
    }

    private static List<int> JoinRegions(MeshEdit m, IEnumerable<List<int>> regions, int active, Dictionary<int, HashSet<int>> from)
    {
        var joined = new List<int>();
        foreach (var region in regions)
            if (region.Count >= 2)
            {
                region.Sort();
                joined.Add(JoinRegion(m, region, active, dropVertex: -1, what: $"faces {string.Join(',', region.Take(8))}{(region.Count > 8 ? ",.." : "")}", from));
            }
        return joined;
    }

    // A vertex taken out of every face it is in (between two edges); false (nothing changed)
    // when a face would keep under 3 corners.
    private static bool LeaveFaces(MeshEdit m, int v, Dictionary<int, HashSet<int>> from)
    {
        foreach (var f in m.VertexFaces(v))
            if (m.FaceVertices(f).Length <= 3) return false;
        foreach (var f in new List<int>(m.VertexFaces(v)))
        {
            from.TryAdd(f, [f]);
            var corners = m.FaceVertices(f);
            var at = Array.IndexOf(corners, v);
            var tones = m.CornerTones(f);
            m.SetFace(f, RemoveAt(corners, at), RemoveAt(tones, at));
        }
        return true;
    }

    private static T[] RemoveAt<T>(T[] array, int index)
    {
        var result = new T[array.Length - 1];
        Array.Copy(array, 0, result, 0, index);
        Array.Copy(array, index + 1, result, index, array.Length - index - 1);
        return result;
    }

    // Faces joined into one along their outline (BM_faces_join's rules): the face that stays
    // (the active one if among them, else the largest) takes the outline; the others go, and so
    // do vertices no face has any more. dropVertex: a vertex the outline leaves out too.
    private static int JoinRegion(MeshEdit m, List<int> region, int active, int dropVertex, string what, Dictionary<int, HashSet<int>> from)
    {
        var inRegion = new HashSet<int>(region);
        var next = new Dictionary<int, (int To, int Face, int Corner)>();
        var shared = new List<int>();
        foreach (var f in region)
        {
            var v = m.FaceVertices(f);
            for (var k = 0; k < v.Length; k++)
            {
                var a = v[k];
                var b = v[(k + 1) % v.Length];
                m.EdgeFaces(a, b, shared);
                var inside = 0;
                var other = -1;
                foreach (var g in shared)
                {
                    if (!inRegion.Contains(g)) continue;
                    inside++;
                    if (g != f) other = g;
                }
                if (inside == 1)
                {
                    if (!next.TryAdd(a, (b, f, k)))
                        throw new Refusal($"dissolve: {what} meet at vertex {a} only; joined they would touch themselves there");
                }
                else if (inside == 2)
                {
                    if (shared.Count > 2) throw new Refusal($"dissolve: edge {a}-{b} has {shared.Count} faces (non-manifold)");
                    if (m.HasDirectedEdge(other, a, b)) throw new Refusal($"dissolve: {what} don't all face the same way (edge {a}-{b})");
                }
                else
                    throw new Refusal($"dissolve: edge {a}-{b} has {inside} of the faces (non-manifold)");
            }
        }
        if (next.Count == 0) throw new Refusal($"dissolve: {what} close a solid; there is no outline to make a face of");

        var keep = active >= 0 && inRegion.Contains(active) ? active : Largest(m, region);
        // The outline from the kept face's first corner on it (the file changes least).
        var start = -1;
        foreach (var v in m.FaceVertices(keep))
            if (next.ContainsKey(v) && v != dropVertex) { start = v; break; }
        if (start < 0)
            foreach (var v in next.Keys)
                if (v != dropVertex && (start < 0 || v < start)) start = v;
        if (start < 0) throw new Refusal($"dissolve: {what} have no outline left");

        var loop = new List<int>();
        var sources = new List<(int Face, int Corner)>();
        var at = start;
        do
        {
            var (to, face, corner) = next[at];
            if (at != dropVertex)
            {
                loop.Add(at);
                sources.Add((face, corner));
            }
            at = to;
            if (loop.Count > next.Count) throw new Refusal($"dissolve: {what} have a broken outline");
        }
        while (at != start);
        var walked = loop.Count + (next.ContainsKey(dropVertex) ? 1 : 0);
        if (walked != next.Count) throw new Refusal($"dissolve: {what} would leave a hole inside the joined face");
        if (loop.Count < 3) throw new Refusal($"dissolve: {what} would make a face with {loop.Count} corners");

        var anyCornerTones = false;
        foreach (var f in region) anyCornerTones |= m.HasCornerTones(f);
        var tones = new float[loop.Count];
        for (var i = 0; i < tones.Length; i++)
            tones[i] = anyCornerTones ? m.CornerTone(sources[i].Face, sources[i].Corner) : m.FaceTone(keep);

        var of = new HashSet<int>();
        foreach (var f in region)
            if (from.Remove(f, out var its)) of.UnionWith(its);
            else of.Add(f);
        from[keep] = of;
        var touched = new SortedSet<int>();
        foreach (var f in region)
        {
            foreach (var v in m.FaceVertices(f)) touched.Add(v);
            if (f != keep) m.RemoveFace(f);
        }
        m.SetFace(keep, [.. loop], tones);
        foreach (var v in touched)
            if (v != dropVertex && m.IsVertexLive(v) && m.VertexFaces(v).Count == 0) m.RemoveVertex(v);
        return keep;
    }

    private static int Largest(MeshEdit m, List<int> faces)
    {
        var best = -1;
        var bestArea = -1f;
        foreach (var f in faces)
        {
            var area = m.FaceArea(f);
            if (area > bestArea || (area == bestArea && f < best))
            {
                best = f;
                bestArea = area;
            }
        }
        return best;
    }

    private sealed class UnionFind
    {
        private readonly int[] _parent;
        private readonly bool[] _joined;

        public UnionFind(int count)
        {
            _parent = new int[count];
            _joined = new bool[count];
            for (var i = 0; i < count; i++) _parent[i] = i;
        }

        public int Find(int i)
        {
            while (_parent[i] != i) i = _parent[i] = _parent[_parent[i]];
            return i;
        }

        public void Union(int a, int b)
        {
            _joined[a] = _joined[b] = true;
            a = Find(a);
            b = Find(b);
            if (a != b) _parent[Math.Max(a, b)] = Math.Min(a, b);
        }

        public bool IsJoined(int i) => _joined[i];
    }

    // ---- merge ----

    public static MeshOpResult Merge(MeshFile mesh, MeshSelection selection, MeshMergeAt at) => Run(mesh, selection, m =>
    {
        var vertices = new List<int>(selection.SelectedVertices());
        if (vertices.Count < 2) throw new Refusal("merge: select two or more vertices");
        int target;
        Vector3 position;
        if (at == MeshMergeAt.First)
        {
            target = selection.FirstSelected;
            if (target < 0 && selection.Active.Kind == MeshElementKind.Vertex) target = selection.Active.Index;
            if (target < 0 || !selection.IsVertexSelected(target))
                throw new Refusal("merge at first: which vertex was selected first isn't known (a box select has no order) and there is no active vertex; click the one to merge at");
            position = m.Position(target);
        }
        else
        {
            target = vertices[0];
            var sum = Vector3.Zero;
            foreach (var v in vertices) sum += m.Position(v);
            sum /= vertices.Count;
            position = new Vector3(MeshFile.RoundPosition(sum.X), MeshFile.RoundPosition(sum.Y), MeshFile.RoundPosition(sum.Z));
        }
        var into = new Dictionary<int, int>();
        foreach (var v in vertices)
            if (v != target) into[v] = target;
        var removedFaces = WeldVertices(m, into);
        m.SetPosition(target, position);
        m.SelectVertex(target);
        m.SetActiveVertex(target);
        return $"merged {vertices.Count} vertices{(removedFaces > 0 ? $", {removedFaces} faces collapsed" : "")}";
    });

    // weights: what vertices that become one are weighted then; none: those that differ are refused.
    public static MeshOpResult MergeByDistance(MeshFile mesh, MeshSelection selection, float distance = WeldDistance, Func<IReadOnlyList<int>, MeshWeight[]?>? weights = null, bool walls = false) => Run(mesh, selection, m =>
    {
        // The faces the operators work on, with what MeshWeld needs of each.
        var smooth = new bool[mesh.FaceCount];
        var minDot = new float[mesh.FaceCount];
        mesh.FaceShading(smooth, minDot);
        var faces = new List<int>();
        var body = new List<int>();
        var fused = new List<bool>();
        var bodies = new Dictionary<(string?, MeshRole), int>();
        var noAngle = MeshNormals.MinDot(180f);
        var flat = 0;
        foreach (var group in mesh.Groups)
        {
            var key = (group.Part, group.Role);
            if (!bodies.TryGetValue(key, out var id)) bodies[key] = id = bodies.Count;
            foreach (var face in group.Faces)
            {
                var f = flat++;
                if (!m.IsFaceLive(f)) continue;
                faces.Add(f);
                body.Add(id);
                // The file's flags, not the project's flat normals: the mark is for the file.
                fused.Add((face.Smooth ?? group.Smooth) == true && minDot[f] <= noAngle);
            }
        }
        var allowed = new bool[m.VertexCount];
        var selected = 0;
        foreach (var v in selection.SelectedVertices())
        {
            allowed[v] = true;
            selected++;
        }
        if (selected < 2) throw new Refusal("merge by distance: select two or more vertices");
        var plan = MeshWeld.Plan(new MeshWeldInput
        {
            Positions = mesh.Vertices, Faces = [.. faces.Select(m.FaceVertices)], Body = body, Fused = fused, Allowed = allowed, Distance = distance, Walls = walls,
            Weights = weights == null && (mesh.IsRigged || mesh.Weights.Count > 0) ? v => m.Weights(v) is { } w ? [.. w.Select(x => (x.Bone, x.Weight))] : [] : null,
        });
        var left = plan.Refused.Count == 0 ? "" : $"; {plan.Refused.Count} places left: " +
            string.Join(", ", plan.Refused.GroupBy(r => r.Reason).OrderBy(g => g.Key).Select(g => FormattableString.Invariant($"{g.Count()} {MeshWeld.Describe(g.Key)} (the first at {g.First().At.X:0.###},{g.First().At.Y:0.###},{g.First().At.Z:0.###})")));
        if (plan.Joined == 0) throw new Refusal($"merge by distance: no vertex to join{left}");

        var into = new Dictionary<int, int>();
        for (var v = 0; v < plan.Into.Length; v++)
            if (plan.Into[v] != v)
            {
                into[v] = plan.Into[v];
                m.SetWeights(v, m.Weights(plan.Into[v]));       // the kept one's, not an average
            }
        if (weights != null)
            foreach (var joined in into.GroupBy(i => i.Value).Select(g => (int[])[g.Key, .. g.Select(i => i.Key)]).ToArray())
            {
                // All of them: a commit gives the kept one the average.
                var its = weights(joined);
                foreach (var v in joined) m.SetWeights(v, its);
            }
        var loose = plan.Vanished.SelectMany(f => m.FaceVertices(faces[f])).ToHashSet();
        var removedFaces = WeldVertices(m, into);
        foreach (var v in loose)
            if (m.IsVertexLive(v) && m.VertexFaces(v).Count == 0) m.RemoveVertex(v);
        foreach (var (a, b) in plan.Creases)
            if (!m.IsSharp(a, b)) m.SetSharp(a, b, true);
        KeepSelection(m, selection);
        return $"joined {plan.Joined} vertices{(removedFaces > 0 ? $", {removedFaces} faces collapsed" : "")}{(plan.Creases.Count > 0 ? $", {plan.Creases.Count} joined edges marked sharp" : "")}{left}";
    });

    // A loop with a vertex in it twice split there into two loops, until none has.
    private static void Split(List<(int Vertex, float Tone)> corners, List<List<(int Vertex, float Tone)>> pieces)
    {
        for (var i = 0; i < corners.Count; i++)
            for (var j = i + 1; j < corners.Count; j++)
            {
                if (corners[i].Vertex != corners[j].Vertex) continue;
                Split(corners.GetRange(i, j - i), pieces);
                var rest = corners.GetRange(j, corners.Count - j);
                rest.AddRange(corners.GetRange(0, i));
                Split(rest, pieces);
                return;
            }
        pieces.Add(corners);
    }

    // Vertices welded into others (into: vertex -> the vertex it becomes, never itself merged
    // away): every face of a merged vertex on the kept ones (corners that meet become one, a face
    // pinched in two becomes the two faces, one left under 3 corners goes), the merged vertices
    // removed into their targets (what named them names the target), then faces on the same
    // corners as another one go (the later). The faces removed.
    public static int WeldVertices(MeshEdit m, IReadOnlyDictionary<int, int> into)
    {
        var faces = new SortedSet<int>();
        foreach (var v in into.Keys)
            foreach (var f in m.VertexFaces(v)) faces.Add(f);

        var removedFaces = 0;
        foreach (var f in faces)
        {
            var corners = new List<(int Vertex, float Tone)>();
            var v = m.FaceVertices(f);
            for (var k = 0; k < v.Length; k++)
            {
                var vertex = into.TryGetValue(v[k], out var to) ? to : v[k];
                if (corners.Count > 0 && corners[^1].Vertex == vertex) continue;
                corners.Add((vertex, m.CornerTone(f, k)));
            }
            while (corners.Count > 1 && corners[^1].Vertex == corners[0].Vertex) corners.RemoveAt(corners.Count - 1);
            var pieces = new List<List<(int Vertex, float Tone)>>();
            Split(corners, pieces);
            pieces.RemoveAll(piece => piece.Count < 3);
            if (pieces.Count == 0)
            {
                m.RemoveFace(f);
                removedFaces++;
                continue;
            }
            m.SetFace(f, [.. pieces[0].Select(c => c.Vertex)], [.. pieces[0].Select(c => c.Tone)]);
            for (var i = pieces.Count - 1; i >= 1; i--)
                m.AddFace(f, [.. pieces[i].Select(c => c.Vertex)], [.. pieces[i].Select(c => c.Tone)]);
        }
        foreach (var (v, target) in into)
            m.RemoveVertex(v, mergeInto: target);

        // Faces now on the same corners as another: the later one goes.
        var around = new SortedSet<int>();
        foreach (var target in into.Values)
            foreach (var f in m.VertexFaces(target)) around.Add(f);
        var seen = new HashSet<string>();
        foreach (var f in around)
        {
            var key = string.Join(',', m.FaceVertices(f).Order());
            if (seen.Add(key)) continue;
            m.RemoveFace(f);
            removedFaces++;
        }
        return removedFaces;
    }

    // ---- weld (auto merge) ----

    // Within this of another vertex a moved vertex has landed on it: 0.01 mm, a hundredth of
    // Blender's Auto Merge default (1 mm), which welded hand moves that only came near another
    // vertex (the user's word, 2026-12-20: a vertex dropped beside another must stay beside it).
    // A move lands on the 0.1 mm grid (MeshFile.RoundPosition), so only a vertex put exactly on
    // another (a typed move onto a vertex on that grid, a Ctrl snap) welds. FindWelds' cells are
    // twice this wide and its search stays exact at any coordinate (a point's cell only grows
    // with it; past 128 m from the origin two floats within the distance are the same float).
    public const float WeldDistance = 0.00001f;

    // Where the moved vertices (at `positions`) landed on vertices that didn't move: each moved
    // vertex onto the nearest unmoved, visible vertex used by a face within `distance` (ties: the
    // lowest index). With `before` (every vertex where the move began), a pair already within
    // the distance there isn't one (vertices that were already together, such as a generated
    // mesh's split seams, stay apart). With `mesh`, two vertices without a bone in
    // common are never a pair (ShareBone: a rigged mesh's rigid parts stay apart, such as a plate
    // on a hull). A spatial hash of the moved vertices, the unmoved ones
    // near them looked up in it: linear in the vertices, no allocation per vertex.
    public static Dictionary<int, int> FindWelds(MeshSelection selection, IReadOnlyList<Vector3> positions, IReadOnlyCollection<int> moved,
        IReadOnlyList<Vector3>? before = null, float distance = WeldDistance, MeshFile? mesh = null)
    {
        var t = selection.Topology;
        var welds = new Dictionary<int, int>();
        if (moved.Count == 0 || !(distance > 0f)) return welds;
        var count = t.VertexCount;
        var movedList = new int[moved.Count];
        var isMoved = new bool[count];
        var n = 0;
        foreach (var v in moved)
        {
            if ((uint)v >= (uint)count || isMoved[v]) continue;
            isMoved[v] = true;
            movedList[n++] = v;
        }
        var onFace = new bool[count];
        for (var f = 0; f < t.FaceCount; f++)
            foreach (var v in t.FaceVertices[f]) onFace[v] = true;

        // The moved vertices by cell, cells twice the distance wide (a chain through next[], heads
        // in the map): what is within the distance of a point is in the one or two cells per
        // axis its reach touches. Unmoved vertices outside the moved ones' bounds are skipped.
        var inverse = 0.5f / distance;
        (long, long, long) Cell(Vector3 p) => ((long)MathF.Floor(p.X * inverse), (long)MathF.Floor(p.Y * inverse), (long)MathF.Floor(p.Z * inverse));
        var heads = new Dictionary<(long, long, long), int>(n);
        var next = new int[n];
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < n; i++)
        {
            var p = positions[movedList[i]];
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
            var cell = Cell(p);
            next[i] = heads.TryGetValue(cell, out var head) ? head : -1;
            heads[cell] = i;
        }
        min -= new Vector3(distance);
        max += new Vector3(distance);

        var best = new int[n];
        var bestDistance = new float[n];
        Array.Fill(best, -1);
        Array.Fill(bestDistance, distance);
        var reach = new Vector3(distance);
        for (var u = 0; u < count; u++)
        {
            if (isMoved[u] || !onFace[u]) continue;
            var p = positions[u];
            if (p.X < min.X || p.Y < min.Y || p.Z < min.Z || p.X > max.X || p.Y > max.Y || p.Z > max.Z) continue;
            if (selection.IsVertexHidden(u)) continue;
            var (x0, y0, z0) = Cell(p - reach);
            var (x1, y1, z1) = Cell(p + reach);
            for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                    for (var z = z0; z <= z1; z++)
                    {
                        if (!heads.TryGetValue((x, y, z), out var i)) continue;
                        for (; i >= 0; i = next[i])
                        {
                            var v = movedList[i];
                            var d = Vector3.Distance(p, positions[v]);
                            // u ascends: the first at a distance is the lowest index.
                            if (d > bestDistance[i] || (d == bestDistance[i] && best[i] >= 0)) continue;
                            if (before != null && Vector3.Distance(before[v], before[u]) <= distance) continue;
                            if (mesh != null && !ShareBone(mesh, u, v)) continue;
                            best[i] = u;
                            bestDistance[i] = d;
                        }
                    }
        }
        for (var i = 0; i < n; i++)
            if (best[i] >= 0) welds[movedList[i]] = best[i];
        return welds;
    }

    // Whether a weld of the two keeps both with the bones that move them: they have a bone in
    // common, or neither is weighted. A mesh without bones: always.
    public static bool ShareBone(MeshFile mesh, int a, int b)
    {
        if (!mesh.IsRigged) return true;
        var wa = mesh.WeightsOf(a);
        var wb = mesh.WeightsOf(b);
        var weighted = Weighted(wb);
        if (!Weighted(wa)) return !weighted;
        if (!weighted) return false;
        foreach (var w in wa!)
        {
            if (w.Weight <= 0f) continue;
            foreach (var other in wb!)
                if (other.Weight > 0f && other.Bone == w.Bone) return true;
        }
        return false;

        static bool Weighted(MeshWeight[]? weights)
        {
            if (weights != null)
                foreach (var w in weights)
                    if (w.Weight > 0f) return true;
            return false;
        }
    }

    // A transform's commit with Auto Merge: every vertex at `positions` (the move), then each
    // vertex of `into` welded into its vertex (WeldVertices: the faces it collapses go). The
    // selection is the one before with the merged vertices replaced by what they merged into.
    public static MeshOpResult Weld(MeshFile mesh, MeshSelection selection, IReadOnlyList<Vector3> positions, IReadOnlyDictionary<int, int> into) => Run(mesh, selection, m =>
    {
        if (positions.Count != m.VertexCount) throw new ArgumentException($"{positions.Count} positions for {m.VertexCount} vertices", nameof(positions));
        if (into.Count == 0) throw new Refusal("weld: no vertex landed on another");
        foreach (var (v, target) in into)
            if (v == target || into.ContainsKey(target) || !m.IsVertexLive(v) || !m.IsVertexLive(target))
                throw new Refusal($"weld: can't weld vertex {v} into {target}");
        for (var v = 0; v < positions.Count; v++)
            if (m.Position(v) != positions[v]) m.SetPosition(v, positions[v]);
        var removedFaces = WeldVertices(m, into);
        KeepSelection(m, selection);
        return $"moved and welded {into.Count} vertices{(removedFaces > 0 ? $", {removedFaces} faces collapsed" : "")}";
    });

    // ---- rotate edge ----

    public static MeshOpResult RotateEdges(MeshFile mesh, MeshSelection selection) => Run(mesh, selection, m =>
    {
        var t = selection.Topology;
        var edges = new List<(int A, int B)>();
        if (selection.Primary == MeshElementKind.Face)
        {
            // Face mode: the edges between two selected faces.
            for (var e = 0; e < t.Edges.Length; e++)
            {
                var faces = t.EdgeFaces(e);
                if (faces.Length == 2 && selection.IsFaceSelected(faces[0]) && selection.IsFaceSelected(faces[1])) edges.Add(t.Edges[e]);
            }
        }
        else
            foreach (var e in selection.SelectedEdges()) edges.Add(t.Edges[e]);
        if (edges.Count == 0) throw new Refusal("rotate: no edges selected");

        var shared = new List<int>();
        var rotated = 0;
        string? why = null;
        foreach (var (a, b) in edges)
        {
            var reason = RotateEdge(m, a, b, shared);
            if (reason == null) rotated++;
            else why ??= reason;
        }
        if (rotated == 0) throw new Refusal($"rotate: {why}");
        var skipped = edges.Count - rotated;
        return $"rotated {rotated} edges{(skipped > 0 ? $", {skipped} skipped ({why})" : "")}";
    });

    // Blender's BM_edge_rotate, clockwise; null when done, else why not.
    private static string? RotateEdge(MeshEdit m, int a, int b, List<int> shared)
    {
        m.EdgeFaces(a, b, shared);
        if (shared.Count == 0) return $"edge {a}-{b} is gone";
        if (shared.Count == 1) return $"edge {a}-{b} is on the boundary (one face)";
        if (shared.Count > 2) return $"edge {a}-{b} has {shared.Count} faces (non-manifold)";
        int f1, f2;
        if (m.HasDirectedEdge(shared[0], a, b) && m.HasDirectedEdge(shared[1], b, a)) (f1, f2) = (shared[0], shared[1]);
        else if (m.HasDirectedEdge(shared[1], a, b) && m.HasDirectedEdge(shared[0], b, a)) (f1, f2) = (shared[1], shared[0]);
        else return $"the faces of edge {a}-{b} face opposite ways";

        // f1 from b round to a: b c .. p a; f2 from a round to b: a d .. q b.
        var v1 = StartAt(m.FaceVertices(f1), m.CornerTones(f1), b, out var t1);
        var v2 = StartAt(m.FaceVertices(f2), m.CornerTones(f2), a, out var t2);
        var p = v1[^2];
        var q = v2[^2];
        if (p == q || Array.IndexOf(v1, q) >= 0 || Array.IndexOf(v2, p) >= 0) return $"edge {a}-{b}: its faces share another corner";
        if (m.EdgeFaceCount(p, q) > 0) return $"edge {a}-{b}: turned it would be edge {p}-{q}, which exists";
        // f1' = q b c .. p (a out, q in), f2' = p a d .. q (b out, p in).
        int[] n1 = [q, .. v1[..^1]];
        float[] n1Tones = [t2[^2], .. t1[..^1]];
        int[] n2 = [p, .. v2[..^1]];
        float[] n2Tones = [t1[^2], .. t2[..^1]];
        var before = Vector3.Normalize(m.FaceNormal(f1)) + Vector3.Normalize(m.FaceNormal(f2));
        foreach (var polygon in (ReadOnlySpan<int[]>)[n1, n2])
        {
            var normal = Normal(m, polygon);
            if (normal.LengthSquared() < 1e-14f) return $"edge {a}-{b}: turned it would make a face with no area";
            if (Vector3.Dot(normal, before) <= 0f) return $"edge {a}-{b}: turned it would fold a face over";
        }
        Keep(m.FaceVertices(f1)[0], ref n1, ref n1Tones);
        Keep(m.FaceVertices(f2)[0], ref n2, ref n2Tones);
        m.SetFace(f1, n1, n1Tones);
        m.SetFace(f2, n2, n2Tones);
        if (m.IsSharp(a, b))
        {
            m.SetSharp(a, b, false);
            m.SetSharp(p, q, true);
        }
        m.SelectEdge(p, q);
        m.SetActiveEdge(p, q);
        return null;
    }

    private static Vector3 Normal(MeshEdit m, int[] polygon)
    {
        var positions = new Vector3[polygon.Length];
        var indices = new int[polygon.Length];
        for (var i = 0; i < polygon.Length; i++)
        {
            positions[i] = m.Position(polygon[i]);
            indices[i] = i;
        }
        return MeshNormals.Newell(positions, indices);
    }

    private static int[] StartAt(int[] vertices, float[] tones, int start, out float[] startTones)
    {
        var at = Array.IndexOf(vertices, start);
        var result = new int[vertices.Length];
        startTones = new float[vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            result[i] = vertices[(at + i) % vertices.Length];
            startTones[i] = tones[(at + i) % vertices.Length];
        }
        return result;
    }

    // The loop turned to start where the face did, when that corner is still in it.
    private static void Keep(int first, ref int[] vertices, ref float[] tones)
    {
        var at = Array.IndexOf(vertices, first);
        if (at <= 0) return;
        var v = StartAt(vertices, tones, first, out var t);
        vertices = v;
        tones = t;
    }

    // ---- sharp ----

    public static MeshOpResult ToggleSharp(MeshFile mesh, MeshSelection selection) => Run(mesh, selection, m =>
    {
        var t = selection.Topology;
        var edges = new List<int>(selection.SelectedEdges());
        if (edges.Count == 0) throw new Refusal("sharp: no edges selected");
        var mark = false;
        foreach (var e in edges)
            if (!m.IsSharp(t.Edges[e].A, t.Edges[e].B))
            {
                mark = true;
                break;
            }
        foreach (var e in edges) m.SetSharp(t.Edges[e].A, t.Edges[e].B, mark);
        KeepSelection(m, selection);
        return $"{(mark ? "marked" : "cleared")} {edges.Count} sharp";
    });

    // The selection after is the one before (no vertex or face is renumbered): its primary kind
    // and the active element.
    internal static void KeepSelection(MeshEdit m, MeshSelection selection)
    {
        var t = selection.Topology;
        switch (selection.Primary)
        {
            case MeshElementKind.Vertex:
                foreach (var v in selection.SelectedVertices()) m.SelectVertex(v);
                break;
            case MeshElementKind.Edge:
                foreach (var e in selection.SelectedEdges()) m.SelectEdge(t.Edges[e].A, t.Edges[e].B);
                break;
            case MeshElementKind.Face:
                foreach (var f in selection.SelectedFaces()) m.SelectFace(f);
                break;
        }
        var active = selection.Active;
        switch (active.Kind)
        {
            case MeshElementKind.Vertex: m.SetActiveVertex(active.Index); break;
            case MeshElementKind.Edge: m.SetActiveEdge(t.Edges[active.Index].A, t.Edges[active.Index].B); break;
            case MeshElementKind.Face: m.SetActiveFace(active.Index); break;
        }
    }

    // ---- knife ----

    public static MeshOpResult Knife(MeshFile mesh, MeshSelection selection, IReadOnlyList<MeshKnifePoint> points) => Run(mesh, selection, m =>
    {
        if (points.Count < 2) throw new Refusal("knife: place two or more points (a cut is a segment between two)");
        var knife = new MeshKnife(selection.Topology, selection);
        for (var i = 0; i < points.Count; i++)
            if (knife.Add(points[i]) is { } reason)
                throw new Refusal($"knife: point {i + 1} ({points[i]}): {reason}");
        return knife.Apply(m);
    });

    // ---- make face ----

    public static MeshOpResult MakeFace(MeshFile mesh, MeshSelection selection) => Run(mesh, selection, m =>
    {
        var vertices = new List<int>(selection.SelectedVertices());
        if (vertices.Count == 0) throw new Refusal("face: no vertices selected");
        if (vertices.Count == 1) throw new Refusal("face: select 3 or more vertices");
        if (vertices.Count == 2)
            throw new Refusal("face: two vertices would make a loose edge, and the .mesh format keeps faces only; select 3 or more vertices");
        var set = new HashSet<int>(vertices);
        foreach (var f in m.VertexFaces(vertices[0]))
            if (m.FaceVertices(f).Length == set.Count && m.FaceVertices(f).All(set.Contains))
                throw new Refusal($"face: those vertices are already face {f}");

        var loop = MeshFaceLoop.Order(m, vertices, out var why) ?? throw new Refusal(why);
        // Wound as the faces it shares edges with (they go the other way along each).
        var agree = 0;
        var disagree = 0;
        var shared = new List<int>();
        for (var i = 0; i < loop.Length; i++)
        {
            var a = loop[i];
            var b = loop[(i + 1) % loop.Length];
            m.EdgeFaces(a, b, shared);
            foreach (var f in shared)
            {
                if (m.HasDirectedEdge(f, a, b)) disagree++;
                else agree++;
            }
        }
        var normal = Normal(m, loop);
        if (normal.LengthSquared() < 1e-14f) throw new Refusal("face: the vertices lie on a line; the face would have no area");
        if (agree + disagree > 0)
        {
            if (disagree > agree) Array.Reverse(loop);
        }
        else
        {
            // No shared edge: as the faces around its corners face, else away from the mesh's middle.
            var around = Vector3.Zero;
            foreach (var v in loop)
                foreach (var f in m.VertexFaces(v))
                    if (m.FaceNormal(f) is var n && n.LengthSquared() > 1e-20f) around += Vector3.Normalize(n);
            if (around.LengthSquared() < 1e-12f)
            {
                var middle = Vector3.Zero;
                var live = 0;
                for (var v = 0; v < m.VertexCount; v++)
                    if (m.IsVertexLive(v)) { middle += m.Position(v); live++; }
                var centre = Vector3.Zero;
                foreach (var v in loop) centre += m.Position(v);
                around = centre / loop.Length - middle / Math.Max(live, 1);
            }
            if (Vector3.Dot(normal, around) < 0f) Array.Reverse(loop);
        }

        var template = Neighbour(m, selection, loop);
        var tones = new float[loop.Length];
        for (var i = 0; i < loop.Length; i++)
        {
            tones[i] = MeshFile.DefaultTone;
            if (template < 0) continue;
            var corner = Array.IndexOf(m.FaceVertices(template), loop[i]);
            // A corner the neighbour doesn't have: its tone (its corners' mean, to 0.001).
            tones[i] = corner >= 0 ? m.CornerTone(template, corner)
                : m.HasCornerTones(template) ? MathF.Round(m.CornerTones(template).Average() * 1000f) / 1000f
                : m.FaceTone(template);
        }
        var face = m.AddFace(template, loop, tones, after: false);
        m.SelectFace(face);
        m.SetActiveFace(face);
        return $"made a face of {loop.Length} corners";
    });

    // The face whose attributes a new face takes: the active face if it shares an edge or a corner
    // with it, else the first sharing an edge, else a corner, else the nearest.
    private static int Neighbour(MeshEdit m, MeshSelection selection, int[] loop)
    {
        var shared = new List<int>();
        var byEdge = new SortedSet<int>();
        var byCorner = new SortedSet<int>();
        for (var i = 0; i < loop.Length; i++)
        {
            m.EdgeFaces(loop[i], loop[(i + 1) % loop.Length], shared);
            foreach (var f in shared) byEdge.Add(f);
            foreach (var f in m.VertexFaces(loop[i])) byCorner.Add(f);
        }
        var active = selection.Active.Kind == MeshElementKind.Face ? selection.Active.Index : -1;
        if (active >= 0 && (byEdge.Contains(active) || byCorner.Contains(active))) return active;
        if (byEdge.Count > 0) return byEdge.Min;
        if (byCorner.Count > 0) return byCorner.Min;
        var centre = Vector3.Zero;
        foreach (var v in loop) centre += m.Position(v);
        centre /= loop.Length;
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var f = 0; f < m.FaceCount; f++)
        {
            if (!m.IsFaceLive(f)) continue;
            var d = Vector3.DistanceSquared(m.FaceCenter(f), centre);
            if (d < bestDistance) { best = f; bestDistance = d; }
        }
        return best;
    }
}
