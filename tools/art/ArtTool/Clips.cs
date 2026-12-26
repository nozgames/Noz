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
//      moment:chase        a take: how he moved in a moment of the running game (Cinema), also moment:chase@before;
//                          lion:moment:chase as lion moved in it
//
//  A clip of a skeleton that rests the same is played as it is, as the game would. Any other goes
//  through MeshConvert's rule for that (ClipPose).
//

using System.Numerics;
using System.Text;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using AnimFile = NoZ.Editor.Graphics3D.AnimFile;

namespace NoZ.Art;

public static class Clips
{
    private static readonly string[] Foreign = [".fbx", ".glb"];

    // `fit` of the call `clip`, words in any order.
    public const string FitAbout = "how a clip of another skeleton is put on (also one that rests alike), when the plain way doesn't suit: align=build (back, neck, hands and feet keep how they rest here) or none (every bone does) instead of all (as they rest there), "
        + "keep=Spine,Head or aim=LeftFoot (these bones, against align), feet=fk (the legs turn as there; else each foot is put where it is there), pin=ankle or none (what of a foot is held sideways, else the ball), fps=24 (else 30), "
        + "take=<name or number of one in a .glb with several>, of=lion (whose skeleton a loose .anim has)";

    private static ClipImportOptions Fit(string fit, out string of)
    {
        var o = new ClipImportOptions { Align = "all" };
        of = "";
        foreach (var word in fit.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var at = word.IndexOf('=');
            var (name, value) = at > 0 ? (word[..at], word[(at + 1)..]) : (word, "");
            string[] Bones() => value.Split(',', StringSplitOptions.RemoveEmptyEntries);
            string One(params string[] all) => all.Contains(value) ? value : throw new ArtException($"fit: {name}={value}: {string.Join(", ", all)}");
            switch (name)
            {
                case "align": o.Align = One("all", "build", "none"); break;
                case "feet": o.Feet = One("ik", "fk"); break;
                case "pin": o.FeetPin = One("ball", "ankle", "none"); break;
                case "keep": o.Keep = [.. Bones()]; break;
                case "aim": o.Aim = [.. Bones()]; break;
                case "fps": o.Fps = Text.Number(value, out var fps) && fps is >= 5f and <= 240f ? fps : throw new ArtException($"fit: fps={value}: 5 to 240"); break;
                case "take": o.ClipName = value; break;
                case "of": of = value; break;
                default: throw new ArtException($"fit: what is `{word}`? {FitAbout}");
            }
        }
        return o;
    }

    public static bool IsFile(string clip) => clip.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase) || Foreign.Any(f => clip.EndsWith(f, StringComparison.OrdinalIgnoreCase));

    // note: how it came onto this mesh, when that is not plain.
    public static Take Find(Studio studio, Model model, string clip, string from, out string note, Args? args = null, string fit = "")
    {
        note = "";
        if (Filmed.MeansAny(clip)) return OfMoment(studio, model, clip, args ?? new Args([], from), out note);
        if (!model.Rigged) throw new ArtException($"`{model.Name}` has no bones, so no clip `{clip}`");
        if (model.Listed(clip) != null || clip == TestPoses.Called && TestPoses.Of(studio.Game, model) != null || clip == Twists.Called && Twists.Of(studio.Game, model) != null) return model.Take(clip);
        if (IsFile(clip)) return OfFile(studio, model, Full(studio, clip, from), from, fit, out note);

        var at = clip.LastIndexOf('@');
        var (name, revision) = at > 0 ? (clip[..at], clip[at..]) : (clip, "");
        var colon = name.IndexOf(':');
        if (colon < 0 && revision.Length > 0 && model.Listed(name) is { } listed)
        {
            // Its file there: the mesh of then need not be read, and may no longer be whole.
            if (listed.Base != null) return studio.Model(model.File + revision, from).Take(name);
            Studio.HashOf(studio.Own(model.File).Path, revision[1..]);
            var path = studio.Own(model.Source.ClipPath(listed)).Path;
            return model.Take(new MeshClipRef { Name = listed.Name, Path = studio.Kept(path, Studio.TextAt(path, revision[1..])) });
        }
        if (colon > 0 || revision.Length > 0)
        {
            var owner = studio.Model((colon > 0 ? name[..colon] : model.File) + revision, from);
            var reference = owner.Listed(name[(colon + 1)..]) ?? (revision.Length == 0 ? Drafted(studio, owner, name[(colon + 1)..]) : null) ?? throw new ArtException($"`{owner.Name}{revision}` has no clip `{name[(colon + 1)..]}`; it has {string.Join(", ", owner.Clips)}");
            return Onto(studio, model, owner, owner.Read(reference), out note, fit);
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
        if (args != null && Named(studio, model, clip, args) is var near && near != clip) return model.Take(near);
        throw new ArtException($"`{model.Name}` has no clip `{clip}`; it has {(model.Clips.Any() ? Look.Few([.. model.Clips], 60) : "none")}. Another mesh's is `lion:run`, a file `drafts/run.anim`");
    }

    // The one clip a name is near to, `fast_run` for `run`: a kind of it, else a way of it (`run_back`), else a letter off. Several: nobody knows which
    // is meant. For calls that only look; what is written has to be called by its name.
    public static string? Nearest(Studio studio, Model model, string clip)
    {
        if (model.Listed(clip) != null || clip.Length < 3 || clip.IndexOfAny([':', '*', '@', '/', '\\', '.']) >= 0 || Drafted(studio, model, clip) != null) return null;
        string[] all = [.. model.Clips];
        foreach (var fits in new Func<string, bool>[]
        {
            c => c.Replace("_", "").Equals(clip.Replace("_", ""), StringComparison.OrdinalIgnoreCase), c => c.EndsWith("_" + clip, StringComparison.OrdinalIgnoreCase),
            c => c.StartsWith(clip + "_", StringComparison.OrdinalIgnoreCase), c => clip.Length > 3 && Apart(c.ToLowerInvariant(), clip.ToLowerInvariant()) == 1,
        })
            if (all.Where(fits).ToArray() is { Length: > 0 } some) return some.Length == 1 ? some[0] : null;
        return null;
    }

    // As it is called here: the name itself where there is one, or none near.
    public static string Named(Studio studio, Model model, string clip, Args args)
    {
        if (Nearest(studio, model, clip) is not { } near) return clip;
        args.Said.Add($"`{model.Name}` has no clip `{clip}`: `{near}` was taken, the only one with a name like it");
        return near;
    }

    // Letters to change, add or leave out, up to two.
    private static int Apart(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return 2;
        var from = 0;
        while (from < a.Length && from < b.Length && a[from] == b[from]) from++;
        var (x, y) = (a[from..], b[from..]);
        return x == y ? 0 : x.Length == y.Length && x[1..] == y[1..] || x.Length > y.Length && x[1..] == y || y.Length > x.Length && y[1..] == x ? 1 : 2;
    }

    // The clips a name with `*` means: of the mesh's own those something plays, or the takes of the game's moments.
    // Any other name is itself. left: which it leaves out, and why.
    public static string[] Fitting(Studio studio, Model model, string clip, Args args, StringBuilder left)
    {
        if (!clip.Contains('*')) return [clip];
        if (Filmed.MeansAny(clip))
        {
            var (takes, without) = studio.Cinema.Fitting(clip, model.File, args);
            if (without.Length > 0) left.Append($"not looked at, no take of {model.Name} in them: {Look.Few(without)}\n");
            return takes;
        }
        var fit = model.Clips.Where(c => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(clip, c)).ToArray();
        if (fit.Length == 0) throw new ArtException($"`{model.Name}` has no clip `{clip}`; it has {(model.Clips.Any() ? Look.Few([.. model.Clips], 60) : "none")}");
        var note = Plays.Note(studio.Game, model, clip);
        left.Append(note);
        return fit.Intersect(model.Played).ToArray() is { Length: > 0 } played ? played : throw new ArtException($"only others play what fits `{model.Name}:{clip}`: {note}".TrimEnd());
    }

    // One `clip` has made that the mesh doesn't list yet: its draft, else its file.
    public static MeshClipRef? Drafted(Studio studio, Model model, string name)
    {
        string path;
        try { path = ClipCall.FileOf(model, name); }
        catch (ArtException) { return null; }
        path = studio.Drafts.Now(path);
        return File.Exists(path) ? new MeshClipRef { Name = name, Path = path } : null;
    }

    private static Take OfMoment(Studio studio, Model model, string clip, Args args, out string note)
    {
        var named = Cinema.Split(clip).Mesh;
        var whose = named.Length > 0 ? studio.Model(named, args.From) : model;
        var (reel, takes) = studio.Cinema.Takes(clip, whose.File, args);
        var played = takes.FirstOrDefault(t => t.Of(whose.Name)) ?? (named.Length == 0 ? takes[0] : throw new ArtException($"`{clip}`: {whose.Name} is not in that film; there is a take of {string.Join(", ", takes.Select(t => t.Name))}"));
        var reference = new MeshClipRef { Name = clip, Path = played.File };
        var (own, brought) = (played.Of(model.Name), "");
        var take = own ? model.Take(reference) : Onto(studio, model, studio.Model(played.Name, args.From), reference, out brought);
        note = string.Join("; ", new[] { reel.Words, own ? "" : $"it is {played.Name}'s motion", brought, played.Note }.Where(n => n.Length > 0));
        return take;
    }

    private static string Full(Studio studio, string file, string from)
    {
        foreach (var folder in new[] { from, studio.Game.Root })
            if (Path.GetFullPath(Path.Combine(folder, file)) is var path && File.Exists(path)) return path;
        if (studio.Library.Find(file) is { } found) return found;
        throw new ArtException($"no clip file `{file}`");
    }

    private static Take OfFile(Studio studio, Model model, string path, string from, string fit, out string note)
    {
        note = "";
        if (path.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase))
        {
            // Whose it is: the mesh its folder is called after. A draft anywhere else is this one's.
            var reference = new MeshClipRef { Name = Path.GetFileNameWithoutExtension(path), Path = path };
            Fit(fit, out var of);
            var mesh = of.Length > 0 ? studio.Model(of, from).File : ClipSource.MeshOf(path);
            if (File.Exists(mesh) && !mesh.Equals(Path.GetFullPath(model.File), StringComparison.OrdinalIgnoreCase)) return Onto(studio, model, studio.Made(mesh, null), reference, out note, fit);
            var anim = Load(path);
            var strange = anim.Bones.Select(b => b.Name).Where(b => model.Source.FindBone(b) < 0).ToArray();
            if (strange.Length > 0 && strange.Length == anim.Bones.Count) throw new ArtException($"{Path.GetFileName(path)} moves no bone of `{model.Name}` (it has {Look.Few(strange, 4)}); a clip of another mesh is `mesh:clip`");
            if (strange.Length > 0) note = $"it also moves {Look.Few(strange, 6)}, which `{model.Name}` hasn't";
            return model.Take(reference);
        }
        return Brought(studio, model, path, null, fit, out note);
    }

    private static AnimFile Load(string path)
    {
        try { return AnimFile.Load(path); }
        catch (Exception e) when (e is KdlException or IOException) { throw new ArtException(e.Message); }
    }

    private static Take Onto(Studio studio, Model model, Model owner, MeshClipRef clip, out string note, string fit = "")
    {
        note = "";
        if (fit.Length == 0 && Alike(model.Source, owner.Source)) return model.Take(clip);
        if (clip.Base != null) throw new ArtException($"`{clip.Name}` of {owner.Name} lies over a clip of its parent: name the parent's");
        return Brought(studio, model, clip.Path, BonesOf(owner), fit, out note);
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
    private static readonly object Bringing = new();    // one at a time: two calls may want the same
    private static Take Brought(Studio studio, Model model, string path, string? sourceMesh, string fit, out string note)
    {
        var mesh = BonesOf(model);
        note = $"put onto `{model.Name}` from {(sourceMesh == null ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(sourceMesh))}, another skeleton";
        var stamp = string.Join("|", new[] { path, mesh, sourceMesh }.Where(f => f != null).Select(f => $"{f} {MeshConvert.FileMark.Of(f!)}")) + "|" + fit + "|" + typeof(ClipPose).Module.ModuleVersionId;
        var kept = studio.KeptPath("brought|" + stamp, path);
        var about = Path.ChangeExtension(kept, ".txt");
        lock (Bringing)
            if (!File.Exists(kept) || !File.Exists(about)) try
            {
                var run = Put(mesh, path, sourceMesh, fit);
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                RigMath.WriteClip(kept, run.Name, run.Run.Bones, MeshConvert.Rig.Clips.Bases(run.Run.Bones, run.Run.Frames), run.Fps, run.RootSpeed, run.Loop, lossless: true, markers: run.Markers);
                if (path.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase) && Load(path).Travels)
                {
                    var take = Load(kept);
                    take.Travels = true;
                    File.WriteAllText(kept, take.Write());
                }
                File.WriteAllLines(about, [path, mesh, sourceMesh ?? "", fit,
                    (run.Run.Missing.Count > 0 ? $"; it has nothing for {Look.Few([.. run.Run.Missing.Select(n => n[(n.LastIndexOf(':') + 1)..])], 6)}, which rest{(run.Run.Missing.Count == 1 ? "s" : "")}" : "")
                    + (run.Run.FootReachMiss > 0.01f ? FormattableString.Invariant($"; a leg is {run.Run.FootReachMiss * 100f:0} cm too short for where its foot is there") : "")]);
            }
            catch (Exception e) when (e is ArgumentException or InvalidDataException or KdlException or IOException) { throw new ArtException($"{Path.GetFileName(path)}: {e.Message}"); }
        note += File.ReadAllLines(about)[4];
        return model.Take(new MeshClipRef { Name = Path.GetFileNameWithoutExtension(path), Path = kept });
    }

    private static ClipImported Put(string mesh, string path, string? sourceMesh, string fit)
    {
        var o = Fit(fit, out _);
        (o.Source, o.Mesh, o.SourceMesh) = (path, mesh, sourceMesh);
        if (o.Fps == 0 && !path.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase)) o.Fps = 30;
        return ClipPose.Import(o);
    }

    // One that was put on held against where it came from: its own skeleton over the mesh, the same frames, and how far
    // the bones are off its directions.
    public static (Image<Rgba32> Picture, string Words) Beside(Take take)
    {
        var about = Path.ChangeExtension(take.Reference.Path, ".txt");
        if (!File.Exists(about)) throw new ArtException("source: it rests as this mesh does, so it is played as it is, and there is nothing to hold it against");
        var its = File.ReadAllLines(about);
        var run = Put(its[1], its[0], its[2].Length > 0 ? its[2] : null, its[3]).Run;
        var play = ClipPlayback.Load(Rigged.Load(its[1]), take.Reference.Path);
        var words = ClipCheck.Directions(play, run).Words;
        var path = take.Reference.Path + ".png";
        ClipCheck.Strip(play, run, 8, "threequarter,left", $"{Path.GetFileName(its[0])}: its own skeleton above, {Path.GetFileNameWithoutExtension(its[1])} below").Save(path);
        try { return (Image.Load<Rgba32>(path), words); }
        finally { File.Delete(path); }
    }

    // The file that has the bones: a variant's are its parent's.
    public static string BonesOf(Model model) => model.Source.ParentPath ?? model.File;
}
