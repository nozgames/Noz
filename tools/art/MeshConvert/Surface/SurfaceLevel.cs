//
//  A level's pieces as they stand in it, seen from where a player can: the floor is walked from the
//  level's markers over what collides (a step or a jump up, any way down, no way through a wall or a
//  clip), up to Eyes places spread over it are taken, and from eye height at each rays go out every
//  way. Where the first thing met shows its back, a hole or a turned face of that piece shows.
//

using System.Numerics;
using NoZ;
using NoZ.Editor.Graphics3D;

namespace MeshConvert.Surface;

public sealed class SurfaceLevel
{
    public const int Eyes = 110, Rays = 80;                 // places; rays along a side of each of a place's six pictures
    private const float EyeHeight = 1.5625f, Cell = 1f, StepUp = 1.4f, Drop = 8f, HeadRoom = 1.6f, Reach = 250f;
    private const int Fine = 24;                            // rays along a side of the closer look

    public string Name = "";
    public int Places, Walked;
    public HashSet<string> Assets = new(StringComparer.OrdinalIgnoreCase);

    public static HashSet<string> AssetsOf(string path) => [.. LevelFile.Load(path).All.Where(o => o.Kind == LevelObjectKind.Mesh).Select(o => o.Asset)];

    public sealed record Piece(string Name, Sight Sight, Matrix4x4 ToWorld, Matrix4x4 ToLocal, bool Mirrored);

    // The pieces a level places, in its order: what SeenFrom.Placed counts.
    public static List<Piece> Pieces(LevelFile level, Func<string, Sight?> sights)
    {
        var pieces = new List<Piece>();
        foreach (var obj in level.All)
            if (obj.Kind == LevelObjectKind.Mesh && sights(obj.Asset) is { } sight && Matrix4x4.Invert(obj.Matrix, out var inverse))
                pieces.Add(new(obj.Name, sight, obj.Matrix, inverse, obj.Matrix.GetDeterminant() < 0));
        return pieces;
    }

    public static SurfaceLevel Look(string path, Func<string, Sight?> sights, Func<Sight, (List<(int A, int B, int C)> Tris, List<int> Face)> triangles, ParallelOptions options)
    {
        var level = LevelFile.Load(path);
        var report = new SurfaceLevel { Name = System.IO.Path.GetFileNameWithoutExtension(path) };
        var placed = Pieces(level, sights);
        List<Vector3> seen = [], solid = [];
        List<int> seenCorners = [], seenFace = [], solidCorners = [], solidFace = [];
        var faceOf = new List<(int Placed, int Face)>();
        foreach (var clip in level.All)
            if (clip.Kind == LevelObjectKind.Clip && clip.ClipKind != LevelCollisionKind.MonsterClip) Box(clip);
        var passes = level.All.Where(o => o.Kind == LevelObjectKind.Mesh && !o.Collide).Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
        for (var k = 0; k < placed.Count; k++)
        {
            var piece = placed[k];
            report.Assets.Add(piece.Sight.Mesh.Name);
            var file = piece.Sight.Mesh.File;
            var (tris, from) = triangles(piece.Sight);
            var start = seen.Count;
            foreach (var p in file.Positions) seen.Add(Vector3.Transform(p, piece.ToWorld));
            var last = -1;
            for (var t = 0; t < tris.Count; t++)
            {
                if (from[t] != last)
                {
                    last = from[t];
                    faceOf.Add((k, last));
                }
                seenCorners.AddRange([start + tris[t].A, start + tris[t].B, start + tris[t].C]);
                seenFace.Add(faceOf.Count - 1);
            }
            if (passes.Contains(piece.Name)) continue;
            start = solid.Count;
            foreach (var p in file.Positions) solid.Add(Vector3.Transform(p, piece.ToWorld));
            for (var f = 0; f < file.Faces.Count; f++)
                for (var c = 1; file.Stops[f] && c + 1 < file.Faces[f].Length; c++)
                {
                    solidCorners.AddRange([start + file.Faces[f][0], start + file.Faces[f][c], start + file.Faces[f][c + 1]]);
                    solidFace.Add(solidFace.Count);
                }
        }
        if (seenFace.Count == 0 || solidFace.Count == 0) return report;
        var view = new MeshRayTree(seen, seenCorners, seenFace);
        var walk = new MeshRayTree(solid, solidCorners, solidFace);
        var eyes = Walk(level, walk, report);
        report.Places = eyes.Count;

        Parallel.ForEach(eyes, options, eye =>
        {
            var looks = new Dictionary<int, Dictionary<int, (float Front, float Back)>>();
            var backs = new Dictionary<int, (Vector3 Way, int Rays)>();
            var random = new Random(unchecked((int)(eye.X * 8) * 73856093 ^ (int)(eye.Y * 8) * 19349663 ^ (int)(eye.Z * 8) * 83492791));
            var texel = 4f / (Rays * Rays) * Sight.Focal * Sight.Focal;
            bool Cast(Vector3 way, float pixels, int only, Dictionary<int, Dictionary<int, (float Front, float Back)>> into)
            {
                if (!view.Raycast(eye, way, Reach, out _, out var hit, out var front)) return false;
                var (at, face) = faceOf[hit];
                if (only >= 0 && at != only) return false;
                front ^= placed[at].Mirrored;
                if (!into.TryGetValue(at, out var faces)) into[at] = faces = [];
                var (f, b) = faces.GetValueOrDefault(face);
                var shows = !front && placed[at].Sight.Mesh.ShowsBack(face);
                faces[face] = front ? (f + pixels, b) : (f, shows ? b + pixels : b);
                if (!shows || only >= 0) return false;
                var back = backs.GetValueOrDefault(at);
                backs[at] = (back.Way + way, back.Rays + 1);
                return true;
            }
            for (var side = 0; side < 6; side++)
                for (var j = 0; j < Rays; j++)
                    for (var i = 0; i < Rays; i++)
                    {
                        float u = (i + random.NextSingle()) / Rays * 2 - 1, v = (j + random.NextSingle()) / Rays * 2 - 1;
                        var way = side switch { 0 => new Vector3(1, u, v), 1 => new(-1, u, v), 2 => new(u, 1, v), 3 => new(u, -1, v), 4 => new(u, v, 1), _ => new Vector3(u, v, -1) };
                        var length = way.Length();
                        Cast(way / length, texel / (length * length * length), -1, looks);
                    }
            // A piece that shows its back over a few rays only: looked at closer, or one ray is a hundred pixels.
            foreach (var (at, (way, rays)) in backs)
            {
                if (rays > 40) continue;
                var middle = Vector3.Normalize(way);
                var closer = new Dictionary<int, Dictionary<int, (float Front, float Back)>>();
                var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(middle.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, middle));
                var up = Vector3.Cross(middle, right);
                var half = 2f / Rays * MathF.Max(1.5f, MathF.Sqrt(rays) * 1.5f);
                var pixels = half * half * 4 / (Fine * Fine) * Sight.Focal * Sight.Focal;
                for (var j = 0; j < Fine; j++)
                    for (var i = 0; i < Fine; i++)
                        Cast(Vector3.Normalize(middle + right * (((i + 0.5f) / Fine * 2 - 1) * half) + up * (((j + 0.5f) / Fine * 2 - 1) * half)), pixels, at, closer);
                var faces = looks[at];
                foreach (var f in faces.Keys.ToList()) faces[f] = (faces[f].Front, 0);
                foreach (var (f, (_, back)) in closer.GetValueOrDefault(at) ?? [])
                    if (back > 0) faces[f] = (faces.GetValueOrDefault(f).Front, back);
            }
            foreach (var (at, faces) in looks)
            {
                var (name, sight, _, toLocal, _) = placed[at];
                var local = Vector3.Transform(eye, toLocal);
                sight.Add(new Look { From = new($"{report.Name}: {name} from {SurfaceMesh.P(eye)}") { Kind = SeenFrom.Kinds.Level, Scene = path, Placed = at, Eye = eye }, Faces = faces, Line = f => (local, sight.Mesh.Centre[f]) });
            }
        });
        return report;

        void Box(LevelObject clip)
        {
            var matrix = LevelFile.Compose(clip.Position, clip.Yaw, clip.Rotation, Vector3.One);
            var start = solid.Count;
            for (var i = 0; i < 8; i++)
                solid.Add(Vector3.Transform(new Vector3((i & 1) != 0 ? 0.5f : -0.5f, (i & 2) != 0 ? 0.5f : -0.5f, (i & 4) != 0 ? 0.5f : -0.5f) * clip.Size, matrix));
            foreach (var corner in (int[])[1, 3, 7, 1, 7, 5, 0, 4, 6, 0, 6, 2, 2, 6, 7, 2, 7, 3, 0, 1, 5, 0, 5, 4, 4, 5, 7, 4, 7, 6, 0, 2, 3, 0, 3, 1]) solidCorners.Add(start + corner);
            for (var t = 0; t < 12; t++) solidFace.Add(solidFace.Count);
        }
    }

    // Eye positions over the floor a player can get to.
    private static List<Vector3> Walk(LevelFile level, MeshRayTree walk, SurfaceLevel report)
    {
        var floors = new Dictionary<(int, int, int), Vector3>();
        var next = new Queue<(int X, int Z, Vector3 At)>();
        void Step(int x, int z, float from, float up)
        {
            var top = new Vector3(x * Cell, from + up, z * Cell);
            if (!walk.Raycast(top, -Vector3.UnitY, up + Drop, out var down, out _)) return;
            var floor = top with { Y = top.Y - down };
            var key = (x, z, (int)MathF.Floor(floor.Y / 0.75f));
            if (floors.ContainsKey(key) || walk.Raycast(floor + Vector3.UnitY * 0.05f, Vector3.UnitY, HeadRoom, out _, out _)) return;
            // What stands here fits between walls.
            foreach (var side in (Vector3[])[Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ])
                if (walk.Raycast(floor + Vector3.UnitY, side, 0.3f, out _, out _)) return;
            floors[key] = floor;
            next.Enqueue((x, z, floor));
        }
        foreach (var marker in level.All.Where(o => o.Kind == LevelObjectKind.Marker))
            Step((int)MathF.Round(marker.Position.X / Cell), (int)MathF.Round(marker.Position.Z / Cell), marker.Position.Y, 1f);
        while (next.Count > 0 && floors.Count < 20000)
        {
            var (x, z, at) = next.Dequeue();
            foreach (var (dx, dz) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
            {
                var way = new Vector3(dx, 0, dz);
                // Clear at the hip or over a low thing at the chest.
                if (walk.Raycast(at + Vector3.UnitY * 1.4f, way, Cell, out _, out _)) continue;
                Step(x + dx, z + dz, at.Y, StepUp);
            }
        }
        report.Walked = floors.Count;
        // Spread: each next one the furthest from those taken.
        var all = floors.Values.OrderBy(p => p.X).ThenBy(p => p.Z).ThenBy(p => p.Y).ToList();
        var eyes = new List<Vector3>();
        if (all.Count == 0) return eyes;
        var off = all.Select(_ => float.MaxValue).ToArray();
        var pick = 0;
        while (eyes.Count < Math.Min(Eyes, all.Count))
        {
            var taken = all[pick];
            eyes.Add(taken + Vector3.UnitY * EyeHeight);
            for (var k = 0; k < all.Count; k++) off[k] = MathF.Min(off[k], Vector3.DistanceSquared(all[k], taken));
            pick = Array.IndexOf(off, off.Max());
        }
        return eyes;
    }
}
