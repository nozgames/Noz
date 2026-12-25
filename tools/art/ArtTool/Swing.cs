//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A bone of the mesh's own and the weights that lead onto it, for what swings: a lock, a tail, a loose strap.
//
//      bone Swing_Lock on=Head at=x,y,z to=x,y,z [both=on]      a new one; the same name again moves it
//      weights <faces> fade=Head,Swing_Lock [over=0.05]         from the first bone onto the next, from where that one begins on
//
//  In a mesh with a parent it goes into the file's own `bones` (docs/MeshFormat.md, "Variants"): the parent's stay as they are.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private void Bone(Words words)
    {
        if (Bones.Count == 0) throw new ArtException($"`{words.Text}`: it has no bones: a thing without a skeleton doesn't swing by one");
        if (words.What.Count != 1) throw new ArtException($"`{words.Text}`: bone name on=Head at=x,y,z to=x,y,z");
        var name = words.What[0];
        if (!char.IsAsciiLetter(name[0]) || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or ':' or '-'))) throw new ArtException($"`{words.Text}`: `{name}` is no name for a bone: letters, digits and _");
        var own = Mesh.Parent != null ? Mesh.OwnBones : Mesh.Bones;
        var list = own.ToList();
        var known = own.Find(b => b.Name == name);
        if (known == null && Bones.Exists(b => b.Name == name)) throw new ArtException($"`{words.Text}`: {name} is a bone of {Mesh.Parent}, only that file can change it; take another name");
        var (at, to) = (words.Place("at"), words.Place("to"));
        var parent = words["on"] is { } on ? Given(words, on)[0].Bone : known?.Parent;
        if (known == null && (at == null || to == null || parent == null)) throw new ArtException($"`{words.Text}`: a new bone needs on=<the bone it hangs on>, at=x,y,z where it begins and to=x,y,z where it ends");
        if (known != null && at == null && to == null && words["on"] == null) throw new ArtException($"`{words.Text}`: at=, to= or on=: what is to be another?");
        for (var up = parent; up != null; up = Bones.Find(b => b.Name == up)?.Parent)
            if (up == name) throw new ArtException($"`{words.Text}`: {parent} hangs on {name} itself");
        var tail = known == null ? Vector3.Zero : known.Head + Vector3.Transform(Vector3.UnitY * known.Length, MeshFile.BoneRestRotation(known));
        // Moved by its beginning alone it keeps its way and length.
        var (start, end) = (at ?? known!.Head, to ?? tail + (at is { } moved ? moved - known!.Head : Vector3.Zero));
        if (Vector3.Distance(start, end) < 0.002f) throw new ArtException($"`{words.Text}`: it begins and ends at one place");

        Put(name, parent, start, end);
        var twin = "";
        if (words.On("both"))
        {
            var middle = MeshMiddle.Of(Mesh.Vertices);
            twin = OtherName(name) ?? throw new ArtException($"`{words.Text}`: with both=on its name says the side: {name}.L, and {name}.R is made too");
            Put(twin, parent == null ? null : Blame.OtherSide(parent, Bones), start with { X = 2f * middle - start.X }, end with { X = 2f * middle - end.X });
        }
        var mesh = Mesh.Copy();
        bones = [.. Bones.Where(b => !list.Exists(o => o.Name == b.Name)), .. list];
        if (Mesh.Parent != null) mesh.OwnBones = list;
        else mesh.Bones = list;
        Mesh = mesh;
        var used = Enumerable.Range(0, Mesh.Vertices.Count).Any(v => Mesh.WeightsOf(v)?.Any(w => w.Bone == name) == true);
        Said.Add(FormattableString.Invariant($"bone {name}{(twin.Length > 0 ? $" and {twin}" : "")} {(known == null ? "on" : "moved, on")} {MeshWhole.LastOf(parent ?? "nothing")}, {Vector3.Distance(start, end) * 100f:0.#} cm long")
            + (used ? "" : $"; nothing hangs on it yet: weights <faces> fade={MeshWhole.LastOf(parent ?? "")},{name}"));

        void Put(string name, string? parent, Vector3 start, Vector3 end)
        {
            var bone = list.Find(b => b.Name == name) is { } old ? old.Clone() : new MeshBone { Name = name };
            // Its Y runs along it, its Z to the front as far as that goes: the same for its twin.
            var y = Vector3.Normalize(end - start);
            var front = Choice.Direction("front", "front");
            if (MathF.Abs(Vector3.Dot(front, y)) > 0.95f) front = Vector3.UnitY;
            var z = Vector3.Normalize(front - y * Vector3.Dot(front, y));
            var x = Vector3.Cross(y, z);
            var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f));
            (bone.Parent, bone.Head, bone.Rotation, bone.Length, bone.RestRotation) = (parent, Rounded(start), RigImporter.ToEulerXyz(turn), Vector3.Distance(start, end), null);
            var i = list.FindIndex(b => b.Name == name);
            if (i >= 0) list[i] = bone;
            else list.Add(bone);
        }
    }

    // The name of the other side's, whether there is such a bone or not. Null: it names no side.
    private static string? OtherName(string bone)
    {
        foreach (var (a, b) in new[] { ("Left", "Right"), ("left", "right"), ("_L", "_R"), ("_l", "_r"), (".L", ".R"), (".l", ".r") })
            foreach (var (from, to) in new[] { (a, b), (b, a) })
                if (a.Length > 2 ? bone.Contains(from, StringComparison.Ordinal) : bone.EndsWith(from, StringComparison.Ordinal)) return a.Length > 2 ? bone.Replace(from, to) : bone[..^from.Length] + to;
        return null;
    }

    // Each place by how far it lies along the next bone: at its beginning still wholly on the one before.
    private string Faded(Words words, string fade, int[] taken, List<List<int>> at, float share, Dictionary<int, MeshWeight[]?> changed)
    {
        var line = fade.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(one => Given(words, one)[0].Bone).Select(name => Bones.Find(b => b.Name == name)!).ToArray();
        if (line.Length < 2 || line.Distinct().Count() < line.Length) throw new ArtException($"`{words.Text}`: fade=Head,Swing_Lock: from one bone to the next, two or more");
        var over = words.Number("over");
        if (over is < 0.001f or > 5f) throw new ArtException($"`{words.Text}`: over={words["over"]} is in metres, how far along the next bone it takes to be wholly on it");
        var (first, between, last) = (0, 0, 0);
        foreach (var p in taken)
        {
            MeshWeight[] its = [new(line[0].Name, 1f)];
            foreach (var bone in line[1..])
            {
                var along = Vector3.Dot(Mesh.Vertices[at[p][0]] - bone.Head, Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(bone)));
                var t = Math.Clamp(along / (over ?? MathF.Max(bone.Length * 0.5f, 0.001f)), 0f, 1f);
                if (t > 0f) its = t >= 1f ? [new(bone.Name, 1f)] : MeshFile.LerpWeights(its, [new(bone.Name, 1f)], t)!;
            }
            if (its.Length > 1) between++;
            else if (its[0].Bone == line[0].Name) first++;
            else last++;
            changed[p] = MeshFile.LerpWeights(Mesh.WeightsOf(at[p][0]), its, share);
        }
        if (between + last == 0) throw new ArtException($"`{words.Text}`: none of them lies along {MeshWhole.LastOf(line[1].Name)}, all would stay on {MeshWhole.LastOf(line[0].Name)}: is it the right bone, and does it run the way they do?");
        return $"faded from {MeshWhole.LastOf(line[0].Name)} to {MeshWhole.LastOf(line[^1].Name)}: {first} wholly on the first, {between} between, {last} on {(line.Length > 2 ? "a later one" : "the second")}";
    }
}
