//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which clip is meant, on which mesh. Nothing of the game is written for it.
//
//      run                 a clip the mesh lists, as its draft has it (`clip`), else one its parent mesh does
//      run@HEAD~3          the same as git has it there
//      lion:run            another mesh's (also @revision)
//      drafts/run.anim     a file: from the folder of the call, or the game's
//      jump.fbx  jump.glb  another tool's, of any humanoid skeleton
//      run/sprint.fbx      of this PC's library (Library), by its place there
//      moment:chase        a take: how he moved in a moment of the running game (Cinema), also moment:chase@before
//
//  A clip of a skeleton that rests the same is played as it is, as the game would. Any other goes
//  through MeshConvert's rule for that (ClipPose), as its `clip` writes it.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;
using AnimFile = NoZ.Editor.Graphics3D.AnimFile;

namespace NoZ.Art;

public static class Clips
{
    private static readonly string[] Foreign = [".fbx", ".glb"];

    public static bool IsFile(string clip) => clip.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase) || Foreign.Any(f => clip.EndsWith(f, StringComparison.OrdinalIgnoreCase));

    // note: how it came onto this mesh, when that is not plain.
    public static Take Find(Studio studio, Model model, string clip, string from, out string note, Args? args = null)
    {
        note = "";
        if (Filmed.Means(clip)) return OfMoment(studio, model, clip, args ?? new Args([], from), out note);
        if (!model.Rigged) throw new ArtException($"`{model.Name}` has no bones, so no clip `{clip}`");
        if (model.Listed(clip) != null) return model.Take(clip);
        if (IsFile(clip)) return OfFile(studio, model, Full(studio, clip, from), out note);

        var at = clip.LastIndexOf('@');
        var (name, revision) = at > 0 ? (clip[..at], clip[at..]) : (clip, "");
        var colon = name.IndexOf(':');
        if (colon < 0 && revision.Length > 0 && model.Listed(name) is { } listed)
        {
            // Its file there: the mesh of then need not be read, and may no longer be whole.
            if (listed.Base != null) return studio.Model(model.File + revision, from).Take(name);
            var hash = Studio.HashOf(model.File, revision[1..]);
            var path = model.Source.ClipPath(listed);
            return model.Take(new MeshClipRef { Name = listed.Name, Path = studio.Kept(path, Studio.TextAt(path, hash)) });
        }
        if (colon > 0 || revision.Length > 0)
        {
            var owner = studio.Model((colon > 0 ? name[..colon] : model.File) + revision, from);
            var reference = owner.Listed(name[(colon + 1)..]) ?? (revision.Length == 0 ? Drafted(studio, owner, name[(colon + 1)..]) : null) ?? throw new ArtException($"`{owner.Name}{revision}` has no clip `{name[(colon + 1)..]}`; it has {string.Join(", ", owner.Clips)}");
            return Onto(studio, model, owner, owner.Read(reference), out note);
        }
        if (colon < 0 && revision.Length == 0 && Drafted(studio, model, clip) is { } drafted) return model.Take(drafted);
        for (var parent = model.Source.ParentPath; parent != null;)
        {
            var owner = studio.Made(parent, null);
            if (owner.Listed(clip) is { } reference)
            {
                note = $"`{clip}` is of its parent {owner.Name}, which `{model.Name}` leaves out";
                return Onto(studio, model, owner, owner.Read(reference), out _);
            }
            parent = owner.Source.ParentPath;
        }
        throw new ArtException($"`{model.Name}` has no clip `{clip}`; it has {(model.Clips.Any() ? Look.Few([.. model.Clips], 60) : "none")}. Another mesh's is `lion:run`, a file `drafts/run.anim`");
    }

    // One `clip` has made that the mesh doesn't list yet: its draft, else its file.
    private static MeshClipRef? Drafted(Studio studio, Model model, string name)
    {
        string path;
        try { path = ClipCall.FileOf(model, name); }
        catch (ArtException) { return null; }
        path = studio.Drafts.Now(path);
        return File.Exists(path) ? new MeshClipRef { Name = name, Path = path } : null;
    }

    private static Take OfMoment(Studio studio, Model model, string clip, Args args, out string note)
    {
        var (reel, takes) = studio.Cinema.Takes(clip, args);
        static string Short(string mesh) => mesh[(mesh.LastIndexOf('/') + 1)..];
        var played = takes.FirstOrDefault(t => Short(t.Mesh).Equals(model.Name, StringComparison.OrdinalIgnoreCase)) ?? takes[0];
        var reference = new MeshClipRef { Name = clip, Path = played.File };
        var brought = "";
        var take = Short(played.Mesh).Equals(model.Name, StringComparison.OrdinalIgnoreCase) ? model.Take(reference) : Onto(studio, model, studio.Model(Short(played.Mesh), args.From), reference, out brought);
        note = string.Join("; ", new[] { reel.Words, Short(played.Mesh).Equals(model.Name, StringComparison.OrdinalIgnoreCase) ? "" : $"it is {Short(played.Mesh)}'s motion", brought, played.Note }.Where(n => n.Length > 0));
        return take;
    }

    private static string Full(Studio studio, string file, string from)
    {
        foreach (var folder in new[] { from, studio.Game.Root })
            if (Path.GetFullPath(Path.Combine(folder, file)) is var path && File.Exists(path)) return path;
        if (studio.Library.Find(file) is { } found) return found;
        throw new ArtException($"no clip file `{file}`");
    }

    private static Take OfFile(Studio studio, Model model, string path, out string note)
    {
        note = "";
        if (path.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase))
        {
            // Whose it is: the mesh its folder is called after. A draft anywhere else is this one's.
            var reference = new MeshClipRef { Name = Path.GetFileNameWithoutExtension(path), Path = path };
            var mesh = ClipSource.MeshOf(path);
            if (File.Exists(mesh) && !mesh.Equals(Path.GetFullPath(model.File), StringComparison.OrdinalIgnoreCase)) return Onto(studio, model, studio.Made(mesh, null), reference, out note);
            var anim = Load(path);
            var strange = anim.Bones.Select(b => b.Name).Where(b => model.Source.FindBone(b) < 0).ToArray();
            if (strange.Length > 0 && strange.Length == anim.Bones.Count) throw new ArtException($"{Path.GetFileName(path)} moves no bone of `{model.Name}` (it has {Look.Few(strange, 4)}); a clip of another mesh is `mesh:clip`");
            if (strange.Length > 0) note = $"it also moves {Look.Few(strange, 6)}, which `{model.Name}` hasn't";
            return model.Take(reference);
        }
        return Brought(studio, model, path, null, out note);
    }

    private static AnimFile Load(string path)
    {
        try { return AnimFile.Load(path); }
        catch (Exception e) when (e is KdlException or IOException) { throw new ArtException(e.Message); }
    }

    private static Take Onto(Studio studio, Model model, Model owner, MeshClipRef clip, out string note)
    {
        note = "";
        if (Alike(model.Source, owner.Source)) return model.Take(clip);
        if (clip.Base != null) throw new ArtException($"`{clip.Name}` of {owner.Name} lies over a clip of its parent: name the parent's");
        return Brought(studio, model, clip.Path, BonesOf(owner), out note);
    }

    // The bones of one are in the other and rest the same, so its keys mean the same.
    private static bool Alike(MeshFile a, MeshFile b)
    {
        var (height, other) = (a.Bones.Max(o => o.Head.Y), b.Bones.Max(o => o.Head.Y));
        return MathF.Abs(height - other) < 0.03f * height && b.Bones.Count(o => a.FindBone(o.Name) is var i && (i < 0 || a.Bones[i].Parent != o.Parent || Turn(a.Bones[i].Rotation, o.Rotation) > 2f)) <= b.Bones.Count / 10;
    }

    private static float Turn(Vector3 a, Vector3 b)
    {
        static Quaternion Of(Vector3 r) => Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateRotationX(r.X * (MathF.PI / 180f)) * Matrix4x4.CreateRotationY(r.Y * (MathF.PI / 180f)) * Matrix4x4.CreateRotationZ(r.Z * (MathF.PI / 180f)));
        return 2f * MathF.Acos(MathF.Min(MathF.Abs(Quaternion.Dot(Of(a), Of(b))), 1f)) * (180f / MathF.PI);
    }

    // Put onto the mesh's bones by MeshConvert's rule, kept in the tool's folder until a file of it changes.
    private static Take Brought(Studio studio, Model model, string path, string? sourceMesh, out string note)
    {
        var mesh = BonesOf(model);
        note = $"put onto `{model.Name}` from {(sourceMesh == null ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(sourceMesh))}, another skeleton";
        var stamp = string.Join("|", new[] { path, mesh, sourceMesh }.Where(f => f != null).Select(f => FormattableString.Invariant($"{f} {File.GetLastWriteTimeUtc(f!).Ticks}"))) + "|" + typeof(ClipPose).Module.ModuleVersionId;
        var kept = studio.KeptPath("brought|" + stamp, path);
        if (!File.Exists(kept))
            try
            {
                var run = ClipPose.Import(new ClipImportOptions { Source = path, Mesh = mesh, SourceMesh = sourceMesh, Align = "all", Fps = path.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase) ? 0 : 30, Write = false });
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                RigMath.WriteClip(kept, run.Name, run.Run.Bones, MeshConvert.Rig.Clips.Bases(run.Run.Bones, run.Run.Frames), run.Fps, run.RootSpeed, run.Loop, lossless: true, markers: run.Markers);
                if (path.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase) && Load(path).Travels)
                {
                    var take = Load(kept);
                    take.Travels = true;
                    File.WriteAllText(kept, take.Write());
                }
            }
            catch (Exception e) when (e is ArgumentException or InvalidDataException or KdlException or IOException) { throw new ArtException($"{Path.GetFileName(path)}: {e.Message}"); }
        return model.Take(new MeshClipRef { Name = Path.GetFileNameWithoutExtension(path), Path = kept });
    }

    // The file that has the bones: a variant's are its parent's.
    public static string BonesOf(Model model) => model.Source.ParentPath ?? model.File;
}
