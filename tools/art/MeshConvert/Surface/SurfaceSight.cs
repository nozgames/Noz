//
//  What is seen of a model's faces from outside, front and back: pictures of it drawn into a depth
//  buffer (the game's size: pixels of a ScreenHeight px tall screen at FovY), each pixel whose
//  nearest surface shows its back counted. The game draws both sides of a face and lights the back
//  as the front, so a back that shows is a hole's inside, or a face turned the wrong way.
//
//    Look      one picture's (or one level eye's) count: per face the pixels its front and back show
//    Sight     every look at one mesh: which open shell's faces are the turned ones (Settle), then
//              each hole's and each turned face's worst look
//
//  A back pixel belongs to the ring of its shell the look goes in through: the one whose middle
//  the line from the eye to the face passes nearest, for its size.
//

using System.Numerics;

namespace MeshConvert.Surface;

// Where a look was from: in words, and what SurfaceShot needs to draw it again.
public sealed record SeenFrom(string Text, bool Under = false)
{
    public enum Kinds { Alone, Character, Arms, Level }

    public Kinds Kind;
    public string Scene = "";               // the kit's, the arms' or the level's file
    public string Clip = "";                // a character's clip ("": at rest), a gun's
    public int Frame, Placed;               // the level's placement
    public Vector3 Eye;                     // a level's eye; else the way towards the camera
}

public sealed class Look
{
    public SeenFrom From = new("");
    public Dictionary<int, (float Front, float Back)> Faces = [];
    public Func<int, (Vector3 Eye, Vector3 At)> Line = f => default;    // in the mesh's rest space
}

public sealed class SeenPlace
{
    public int Ring = -1;                   // -1: no ring of its own (what an item covers)
    public bool Turned;
    public List<int> Faces = [];
    public float Pixels, UnderPixels;       // the worst look; the worst from underneath
    public string From = "", UnderFrom = "";
    public SeenFrom? Look;                  // the worst one, and the face that showed most in it
    public int LookFace;
    public bool Sheet;                      // the back of a one-sided sheet (cloth, a leaf), not the inside of a thing
    public int Looks;                       // that show Least pixels or more
    public Vector3 At;
}

public sealed class Sight(SurfaceMesh mesh)
{
    public const float ScreenHeight = 1440, FovY = 74;                  // a first-person game's hip view on a 1440p screen
    public static readonly float Focal = ScreenHeight / 2 / MathF.Tan(FovY * MathF.PI / 360);
    public const float Least = 30;                                      // pixels: under this nobody sees it
    public const float TurnedShare = 0.02f;                             // an open sheet whose front is under this share of what shows is turned

    public readonly SurfaceMesh Mesh = mesh;
    public int Count;
    public readonly double[] Front = new double[mesh.File.Faces.Count], Back = new double[mesh.File.Faces.Count];
    private readonly List<(SeenFrom From, int Ring, int Patch, float Pixels, int Face)> _records = [];
    public List<SeenPlace> Places = [];

    public void Add(Look look)
    {
        var sums = new Dictionary<(int Ring, int Patch), (float Pixels, int Face, float Most)>();
        foreach (var (f, (_, back)) in look.Faces)
        {
            if (back <= 0) continue;
            var key = (RingOf(f, look), Mesh.PatchOf[f]);
            var sum = sums.GetValueOrDefault(key);
            sums[key] = back > sum.Most ? (sum.Pixels + back, f, back) : (sum.Pixels + back, sum.Face, sum.Most);
        }
        lock (_records)
        {
            Count++;
            // What stands on the floor is not judged by its underside.
            foreach (var (f, (front, back)) in look.From.Under ? [] : look.Faces)
            {
                Front[f] += front;
                Back[f] += back;
            }
            foreach (var ((ring, patch), sum) in sums) _records.Add((look.From, ring, patch, sum.Pixels, sum.Face));
        }
    }

    private int RingOf(int face, Look look)
    {
        var shell = Mesh.Shells[Mesh.ShellOf[face]];
        if (shell.Rings.Count <= 1) return shell.Rings.Count == 1 ? shell.Rings[0].Index : -1;
        var (eye, at) = look.Line(face);
        var d = at - eye;
        var length2 = MathF.Max(d.LengthSquared(), 1e-12f);
        var best = -1;
        var least = float.MaxValue;
        foreach (var ring in shell.Rings)
        {
            var t = Math.Clamp(Vector3.Dot(ring.At - eye, d) / length2, 0, 1);
            var off = Vector3.Distance(eye + d * t, ring.At) - ring.Radius;
            if (off < least) (least, best) = (off, ring.Index);
        }
        return best;
    }

    // Which faces of each open shell are turned, then the places.
    // Which way a flat shell faces and how far along (cm); null: not flat.
    private (int, int, int, int)? PlaneOf(SurfaceShell shell)
    {
        var n = Mesh.Normal[shell.Faces[0]];
        var at = Vector3.Dot(n, Mesh.Centre[shell.Faces[0]]);
        foreach (var f in shell.Faces)
            if (Vector3.Dot(n, Mesh.Normal[f]) < 0.9999f || MathF.Abs(Vector3.Dot(n, Mesh.Centre[f]) - at) > 1e-3f) return null;
        return ((int)MathF.Round(n.X * 100), (int)MathF.Round(n.Y * 100), (int)MathF.Round(n.Z * 100), (int)MathF.Round(at * 100));
    }

    public void Settle()
    {
        var sheets = new Dictionary<(int, int, int, int), (double Right, double Wrong, List<SurfaceShell> Shells)>();
        foreach (var shell in Mesh.Shells)
        {
            if (shell.Flip != null || shell.Twisted) continue;
            double right = 0, wrong = 0;            // with the faces of Parity false taken as right
            foreach (var f in shell.Faces)
            {
                right += Mesh.Parity[f] ? Back[f] : Front[f];
                wrong += Mesh.Parity[f] ? Front[f] : Back[f];
            }
            // Flat sheets in one plane, facing one way, are one thing laid in pieces (a ceiling): judged together.
            if (!shell.Wound && shell.Lean == null && PlaneOf(shell) is { } plane)
            {
                var (r, w, shells) = sheets.GetValueOrDefault(plane, (0, 0, []));
                shells.Add(shell);
                sheets[plane] = (r + right, w + wrong, shells);
                continue;
            }
            if (right + wrong == 0)                     // nobody sees either side
            {
                if (shell.Wound) shell.Flip = shell.Lean;
                continue;
            }
            if (shell.Wound) shell.Flip = right >= wrong;
            else if (shell.Lean != true && wrong > 0 && right < TurnedShare * (right + wrong)) shell.Flip = false;     // the whole sheet
            else shell.Flip = true;
        }
        foreach (var (right, wrong, shells) in sheets.Values)
            if (right + wrong > 0)
                foreach (var shell in shells) shell.Flip = right >= TurnedShare * (right + wrong);
        var places = new Dictionary<(bool Turned, int Key), (SeenPlace Place, Dictionary<SeenFrom, (float Pixels, float Most, int Face)> Looks, float Most, int Face)>();
        foreach (var (from, ring, patch, pixels, face) in _records)
        {
            var turned = Mesh.Turned(face) == true;
            var key = (turned, turned ? Mesh.ShellOf[face] : ring);
            if (!places.TryGetValue(key, out var entry)) entry = (new SeenPlace { Ring = turned ? -1 : ring, Turned = turned }, new(ReferenceEqualityComparer.Instance), 0, face);
            var (sum, most, seen) = entry.Looks.GetValueOrDefault(from);
            entry.Looks[from] = pixels > most ? (sum + pixels, pixels, face) : (sum + pixels, most, seen);
            if (pixels > entry.Most) (entry.Most, entry.Face) = (pixels, face);
            places[key] = entry;
        }
        foreach (var ((turned, key), (place, looks, _, face)) in places)
        {
            foreach (var (from, (pixels, _, shown)) in looks)
            {
                if (pixels >= Least && !from.Under) place.Looks++;
                if (from.Under ? pixels > place.UnderPixels : pixels > place.Pixels)
                    if (from.Under) (place.UnderPixels, place.UnderFrom) = (pixels, from.Text);
                    else (place.Pixels, place.From, place.Look, place.LookFace) = (pixels, from.Text, from, shown);
            }
            place.Faces = turned ? [.. Mesh.Shells[key].Faces.Where(f => Mesh.Turned(f) == true)] : [face];
            place.At = !turned && place.Ring >= 0 ? Mesh.Rings[place.Ring].At : Mesh.Centre[face];
            place.Sheet = !turned && place.Ring >= 0 && Mesh.IsSheet(Mesh.ShellOf[face]);
            Places.Add(place);
        }
        Places = [.. Places.OrderByDescending(p => p.Pixels).ThenByDescending(p => p.UnderPixels)];
    }
}

// A depth buffer over triangles in camera space (x right, y up, the camera looking down -z).
public sealed class SurfacePicture
{
    public int W, H;
    private float[] _z = [];
    private int[] _t = [];
    public bool[] Back = [];                // per triangle: turned away

    public int Hit(int x, int y) => _t[y * W + x];

    private void Clear(int w, int h)
    {
        W = w;
        H = h;
        if (_z.Length < w * h) (_z, _t) = (new float[w * h], new int[w * h]);
        Array.Fill(_z, float.MinValue, 0, w * h);
        Array.Fill(_t, -1, 0, w * h);
    }

    // scale: pixels a metre (ortho) or the focal length in pixels. Returns per triangle its front's and back's pixels.
    public void Draw(Vector3[] p, IReadOnlyList<(int A, int B, int C)> tris, float scale, bool perspective, int w, int h, float cx, float cy, Dictionary<int, (float Front, float Back)> into, Func<int, int> face, float weight = 1)
    {
        Clear(w, h);
        const float near = 0.02f;
        var back = Back = new bool[tris.Count];
        var corners = new Vector3[8];
        for (var t = 0; t < tris.Count; t++)
        {
            var (ia, ib, ic) = tris[t];
            Vector3 a = p[ia], b = p[ib], c = p[ic];
            if (!perspective)
            {
                back[t] = Fill(t, new(a.X * scale + cx, a.Y * scale + cy, a.Z), new(b.X * scale + cx, b.Y * scale + cy, b.Z), new(c.X * scale + cx, c.Y * scale + cy, c.Z));
                continue;
            }
            if (a.Z > -near && b.Z > -near && c.Z > -near) continue;
            var count = 0;
            void Edge(Vector3 u, Vector3 v)
            {
                if (u.Z <= -near) corners[count++] = u;
                if (u.Z <= -near != v.Z <= -near) corners[count++] = Vector3.Lerp(u, v, (-near - u.Z) / (v.Z - u.Z));
            }
            Edge(a, b);
            Edge(b, c);
            Edge(c, a);
            // 1 / -z is straight across the picture, and the larger the nearer.
            for (var k = 0; k < count; k++) corners[k] = new(corners[k].X / -corners[k].Z * scale + cx, corners[k].Y / -corners[k].Z * scale + cy, 1 / -corners[k].Z);
            for (var k = 1; k + 1 < count; k++) back[t] |= Fill(t, corners[0], corners[k], corners[k + 1]);
        }
        var pixels = new int[tris.Count];
        for (var i = 0; i < w * h; i++)
            if (_t[i] >= 0) pixels[_t[i]]++;
        for (var t = 0; t < pixels.Length; t++)
        {
            if (pixels[t] == 0 || face(t) is not (>= 0 and var f)) continue;
            var (front, behind) = into.GetValueOrDefault(f);
            into[f] = back[t] ? (front, behind + pixels[t] * weight) : (front + pixels[t] * weight, behind);
        }
    }

    private bool Fill(int t, Vector3 a, Vector3 b, Vector3 c)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-9f) return false;
        int x0 = Math.Max(0, (int)MathF.Ceiling(MathF.Min(a.X, MathF.Min(b.X, c.X)) - 0.5f)), x1 = Math.Min(W - 1, (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) - 0.5f));
        int y0 = Math.Max(0, (int)MathF.Ceiling(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - 0.5f)), y1 = Math.Min(H - 1, (int)MathF.Floor(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) - 0.5f));
        var inv = 1 / area;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                var wa = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) * inv;
                var wb = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) * inv;
                var wc = 1 - wa - wb;
                if (wa < 0 || wb < 0 || wc < 0) continue;
                var z = wa * a.Z + wb * b.Z + wc * c.Z;
                var i = y * W + x;
                // What lies behind within a hair doesn't win by rounding: a back needs to be clearly nearer.
                if (z <= _z[i] + (area < 0 ? 1e-5f : 0)) continue;
                _z[i] = z;
                _t[i] = t;
            }
        return area < 0;
    }
}
