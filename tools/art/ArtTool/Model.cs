//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .mesh as the game draws it, made in memory from its text (saved or not) by the importers: the
//  vertices the import writes, a rigged one posed at rest or at a clip's frame, its props on their
//  bones. Each triangle knows the face of the source it is made from, so a picture can be of a part
//  or a place, and a fault found in the picture has a face.
//

using System.Collections.Concurrent;
using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// What is drawn in one go: a surface with one texture. Faces: a triangle's face in the model's whole
// (its own first, then its props': MeshWhole), null for what only stands beside it.
public sealed record Surface(string Name, MeshVertex3D[] Vertices, uint[] Indices, string Texture, int[]? Faces)
{
    public Planes? Planes;                              // drawn in its planes' colours, with their names
    public bool Edges;                                  // drawn with its faces' edges (Wires.cs)
    public Numbers? Numbers;                            // drawn with its vertices' and faces' numbers
    public int[]? Corners;                              // each drawn vertex's number in the model's whole; null: not known
    public Leaks? Leaks;                                // drawn by how even its planes are lit (LeakSight.cs)
    public bool Outline;                                // drawn black on light, nothing else of it (Silhouette.cs)
    public Shares? Shares;                              // drawn by how much hangs on a bone (Shares.cs)
    public Model? Model;                                // whose faces and corners these are; null: nobody's that was asked for

    // The triangles of all that have a face in the model.
    public static IEnumerable<(int Face, MeshVertex3D A, MeshVertex3D B, MeshVertex3D C)> Triangles(IEnumerable<Surface> surfaces)
    {
        foreach (var s in surfaces)
            for (var t = 0; t < (s.Faces?.Length ?? 0); t++)
                if (s.Faces![t] is >= 0 and var face) yield return (face, s.Vertices[s.Indices[t * 3]], s.Vertices[s.Indices[t * 3 + 1]], s.Vertices[s.Indices[t * 3 + 2]]);
    }
}

public readonly record struct Box(Vector3 Min, Vector3 Max)
{
    public static readonly Box Empty = new(new Vector3(float.MaxValue), new Vector3(float.MinValue));
    public bool IsEmpty => Min.X > Max.X;
    public Vector3 Middle => (Min + Max) * 0.5f;
    public Vector3 Size => IsEmpty ? Vector3.Zero : Max - Min;
    public Box With(Vector3 p) => new(Vector3.Min(Min, p), Vector3.Max(Max, p));
    public Box With(Box b) => b.IsEmpty ? this : new(Vector3.Min(Min, b.Min), Vector3.Max(Max, b.Max));
    public Box Grown(float by) => new(Min - new Vector3(by), Max + new Vector3(by));
}

// A clip as the game plays it, on one mesh. Frames are the .anim's own.
// Reference: its files, by absolute paths.
// Turns: what the game makes of the arms after it; null: nothing, or it is a take, which was drawn so.
public sealed record Take(SkinnedMesh Mesh, AnimFile File, MeshClipRef Reference, Turns? Turns)
{
    public AnimationClip3D Clip => Mesh.Clips[0];
    public float Fps => File.Fps;
    public float Last => File.EndFrame;

    public void Turn(JointPose[] pose) => Turns?.Apply(Mesh, pose);

    // Its swinging bones, as they hang in each frame; null: it has none, says nothing of them, or this is no motion.
    public Swung? Swung => Mesh.Swing == null || Stands ? null : LazyInitializer.EnsureInitialized(ref _swung, ref _hung, ref _lock, () => Art.Swung.Of(this));
    public bool Stands { get; init; }                   // a row of poses, each for itself (TestPoses)
    // As the game moves him besides: how far its rows' `drawn` is, 0 to 1, and how fast he moves at once as the clip begins, m/s
    // along the mesh's axes. Bones that hang in it as the game drew them stay so.
    public float Drawn { get; private init; }
    public Vector3 Pushed { get; private init; }
    public Take Moved(float drawn, Vector3 pushed)
    {
        if (drawn == Drawn && pushed == Pushed) return this;
        if (_moved is { } known && known.Drawn == drawn && known.Pushed == pushed) return known;
        return _moved = new Take(Mesh, File, Reference, Turns) { Stands = Stands, Drawn = drawn, Pushed = pushed };
    }
    private Take? _moved;
    private Swung? _swung;
    private bool _hung;
    private object? _lock;

    // Every joint's local pose, its props' own clips too, the arms as the game turns them.
    public void Sample(float time, JointPose[] pose, JointPose[] offsets)
    {
        Unswung(time, pose, offsets);
        Swung?.Into(pose, time);
    }

    // ... with what swings at rest.
    public void Unswung(float time, JointPose[] pose, JointPose[] offsets)
    {
        Array.Copy(Mesh.RestPose, pose, pose.Length);
        var index = Mesh.Clips.Length - 1;
        if (Clip.Additive)
        {
            // Offsets, no pose: on the rest, as AnimSampler lays an edit on a pose.
            Clip.Sample(time, loop: false, offsets);
            for (var j = 0; j < pose.Length; j++) pose[j] = AnimSampler.Apply(pose[j], offsets[j].Rotation, offsets[j].Translation);
        }
        else Clip.Sample(time, loop: false, pose);
        for (var i = 0; i < Mesh.Props.Length; i++) Mesh.SamplePropClip(i, index, time, pose);
        Turn(pose);
    }
}

public sealed class Model
{
    public readonly string Name;
    public readonly string File;
    public string Judged => Path.GetFileNameWithoutExtension(JudgedFile);       // the name art.cfg knows it by: its own, or the one a call gives it (Studio.As)
    public string JudgedFile => _as?.File ?? File;
    public UInt128 Place => new KeyOf().Add(_game.Short(File).ToUpperInvariant()).Add(_rest == null ? "" : string.Join('\n', _rest.JointNames)).Done;       // the same mesh's in every worktree, whatever its state
    public readonly MeshFile Source;                    // resolved: a variant on its parent, a kit composed
    public MeshWhole Whole { get; private set; }        // with all it holds, in its state: what every call names and measures
    public float Yaw => _options.Yaw + Front;           // where its front is, in degrees from +Z: the game's, and the import's turn
    public readonly List<MeshDiagnostic> Diagnostics = [];
    private List<MeshFileFault>? _refused;
    public List<MeshFileFault> Refused => _refused ??= MeshFileCheck.Of(Source, File, _palette);     // by the test of a project's mesh files
    private readonly List<string> _absent = [];         // ... where those would lie
    public readonly string[] Found;                     // what a draft names and does not lie beside it: the game's own

    public readonly Turns? Turns;                       // art.cfg [turns] as it was when this was made: with another one it is another Model

    private readonly Game _game;
    private readonly MeshImportOptions _options;
    private readonly MeshPalette? _palette;
    public MeshPalette? Palette => _palette;
    private readonly ImportedMesh? _still;
    private readonly SkinnedMesh? _rest;
    private readonly int[] _faces;
    private readonly int[]? _corners;                   // each drawn vertex's number in Source; null: not known, the import crops it
    private ConcurrentDictionary<string, Lazy<Take>> _clips = new(StringComparer.OrdinalIgnoreCase);
    private (ImportedMesh Mesh, List<int> Sources)? _made;      // the surface at rest: a clip needs it, and changes nothing on it
    private readonly Func<string, string>? _at;         // where a file is as it was at this mesh's revision
    private readonly string? _effectsFault;
    private Model? _as;                                 // the mesh it is a copy of, for this call
    private Model? _like;                               // this one as a copy of that: kept, for what is known of a Model is known of this very one
    private bool _edges;
    private Leaks? _leaks;
    private Shares? _shares;
    private Model? _plays;                              // whose clips it is put into in place of its own (Since)
    private Planes? _planes;
    private Func<string, string>? _dress;
    private Numbers? _numbers;
    private Vector4[]? _colours;                        // of each face of its own, in place of the texture
    private IReadOnlyList<Model> _others = [];          // what stands with it in its state (Whole.Others)
    private Dictionary<string, Model> _props = new(StringComparer.OrdinalIgnoreCase);

    // Where the game's things look at rest (Game.Front), as art.cfg says it at each call.
    public static float Front;

    public bool Rigged => _rest != null;
    public SkinnedMesh Skeleton => _rest ?? throw new ArtException($"`{Name}` has no bones");       // at rest, without its clips
    public IEnumerable<string> Clips => _plays?.Clips ?? Source.Clips.Select(c => c.Name);
    public IEnumerable<string> Played => _plays?.Played ?? Source.Clips.Where(c => Plays.Has(_game, Judged, Source, c)).Select(c => c.Name);     // without those only others play (Plays)
    // Whether it can be bent as this clip does it: one of its own, or the test poses, which no mesh lists.
    public bool CanPlay(string clip) => Clips.Contains(clip, StringComparer.OrdinalIgnoreCase) || Rigged && (clip == TestPoses.Called && TestPoses.Of(_game, this) != null || clip == Twists.Called && Twists.Of(_game, this) != null);
    public IEnumerable<string> Props => Source.PropBindings.Select(p => p.Name);

    // What its size, faces and colours are told of: itself without what it holds, or the whole when it
    // has no surface of its own and is put together from its props.
    public bool Assembled => Whole.Props.Length > 0 && !Source.Groups.Any(g => g.Drawn && g.Faces.Count > 0);
    public MeshFile Body => Assembled ? Whole.Mesh : Source;
    public Vector3[] BodyPoints() => Stage.PointsOf(Pose(props: Assembled));

    // Its file for who reads it by himself (MeshConvert): of one outside the game's folders a copy that names the parent, clips
    // and props found in the game.
    public string Settled
    {
        get
        {
            if (_settled == null) return File;
            var path = Path.Combine(_game.Work, "settled", Held.Length > 0 ? "held" : "", Path.GetFileName(File));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (Held.Length > 0 && System.IO.File.Exists(File + ".meta")) System.IO.File.Copy(File + ".meta", path + ".meta", overwrite: true);
            if (!System.IO.File.Exists(path) || System.IO.File.ReadAllText(path) != _settled) System.IO.File.WriteAllText(path, _settled);
            return path;
        }
    }

    private string? _settled;

    // What a call or art.cfg [held] put in its hands (Held.cs), and the same without; text: this one, readable from any folder.
    public string Held { get; private set; } = "";
    public Model? Bare { get; private set; }
    public Model Holding(string said, string text, Model bare)
    {
        (Held, _settled, Bare) = (said, text, bare);
        return bare._as is { } other ? As(other) : this;
    }

    // text: the mesh as it is meant to be, null: as the file is.
    // at: where a clip's file is as it was at the same revision; null: as they are.
    // parent: whose bones it stands on in place of its own parent's.
    // drafts: a mesh file's text as it is meant to be, null: as the file is; for what it holds and stands on.
    public Model(Game game, string file, string? text = null, Func<string, string>? at = null, string? parent = null, Func<string, string?>? drafts = null)
    {
        using var spent = Spent.On(Spent.Read);
        (File, _game, Turns) = (file, game, Turns.Of(game.Art));
        _at = at;
        Name = Path.GetFileNameWithoutExtension(file);
        var mesh = text == null ? MeshFile.Load(file) : MeshFile.Parse(text, file);
        Found = game.Settle(mesh, parent, _absent);
        if (Found.Length > 0) _settled = mesh.Write();
        Source = MeshFile.Resolve(mesh, drafts == null ? null : path => drafts(path) is { } its ? MeshFile.Parse(its, path) : null);
        Whole = new MeshWhole(Source);
        Diagnostics.AddRange(Source.Diagnostics);
        _options = MeshImportOptions.FromMeta(MetaOf(game));
        _palette = MeshDocument.ResolvePalette(Source.Palette, Source.File, Diagnostics);
        var (faces, corners) = (new List<int>(), new List<int>());
        if (Source.IsRigged)
        {
            // Without its clips, which take most of the time: each is baked when a picture asks for it.
            _rest = Bake([], faces, corners: corners);
            foreach (var prop in Source.PropBindings)
                if (!_props.ContainsKey(prop.File)) _props[prop.File] = new Model(game, prop.File, drafts?.Invoke(prop.File), drafts != null ? at : null, drafts: drafts);
        }
        else
        {
            var imported = MeshImporter.Import(Source, _palette, Name, Diagnostics, corners, null, faces);
            try { imported.Effects = MeshFile.BuildEffects(Source, null); }
            catch (InvalidDataException e) { _effectsFault = e.Message; }       // no import, but the mesh can be looked at
            _still = _options.Apply(imported);
            if (!_options.Texture) _still.Texture = "";
        }
        // A revision's never change.
        if (drafts != null) _stood = new Stood(Source.Clips.SelectMany(c => Source.ClipFiles(Read(c))).Distinct().ToDictionary(f => f, MeshConvert.FileMark.Of));
        _faces = [.. faces];
        if (corners.Count == (_still?.Vertices.Length ?? _rest!.Vertices.Length)) _corners = [.. corners];
    }

    // The same in a state: joints or props hidden, others at its place (State).
    public Model In(string[] without, IReadOnlyList<(Model Model, string[]? Joints)> others, bool[]? gone = null)
    {
        var model = (Model)MemberwiseClone();
        try { model.Whole = new MeshWhole(Whole, without, [.. others.Select(o => new MeshWhole.Other(o.Model.Name, o.Model.Whole, o.Joints))], gone); }
        catch (ArgumentException e) { throw new ArtException(e.Message); }
        model._others = [.. _others, .. others.Select(o => o.Model)];
        return model;
    }

    // The same, judged as another of the game's is: by the clips that one plays, its test poses, needs and approved ones.
    public Model As(Model other)
    {
        lock (_clips)
        {
            if (_like?._as == other) return _like;
            var model = (Model)MemberwiseClone();
            (model._as, model._like) = (other, null);
            return _like = model;
        }
    }

    public bool Trial;                                  // a copy on which a step is tried (Tried)
    public LentRows? Lent;                              // the rows of its `swing` that are another mesh's (Since.Hung); null: none

    // The same in another version's clips, as they are for that one.
    public Model Playing(Model newer)
    {
        var model = (Model)MemberwiseClone();
        (model._plays, model._like) = (newer, null);
        return model;
    }

    // Its faces, corners and weights alone, for who keeps it for long: no clip, no other mesh, and nothing that is known of this one (KeptOf).
    public Model Alone()
    {
        var model = (Model)MemberwiseClone();
        (model._clips, model._props, model._others) = (new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), []);
        (model._as, model._like, model._plays, model._made, model.Bare) = (null, null, null, null, null);
        return model;
    }

    // The same, its planes shown (Planes.cs).
    public Model InPlanes()
    {
        var model = (Model)MemberwiseClone();
        model._planes = new Planes(Whole.Mesh);
        return model;
    }

    // The same, its faces' edges shown (Wires.cs).
    public Model InEdges()
    {
        var model = (Model)MemberwiseClone();
        model._edges = true;
        return model;
    }

    // The same, only how even its planes are lit shown (LeakSight.cs).
    public Model InLeaks()
    {
        var model = (Model)MemberwiseClone();
        model._leaks = new Leaks(Whole.Mesh);
        return model;
    }

    // The same, tinted by how much of it hangs on these bones (Shares.cs).
    public Model InShares(string[] bones)
    {
        if (_corners == null) throw new ArtException($"weights: `{Name}` is cropped by its import, so what is drawn has no vertices in its file");
        var model = (Model)MemberwiseClone();
        model._shares = new Shares(Whole.Mesh, Name, bones);
        return model;
    }

    // The same, each of its own faces in one colour, what it holds white.
    public Model InColours(Vector4[] colours)
    {
        var model = (Model)MemberwiseClone();
        model._colours = colours;
        return model;
    }

    // The same, with the numbers of these of its faces, and of their vertices (Numbers.cs).
    public Model InNumbers(Numbers numbers)
    {
        var model = (Model)MemberwiseClone();
        model._numbers = _corners != null ? numbers : throw new ArtException($"numbers: `{Name}` is cropped by its import, so what is drawn has no numbers in its file");
        return model;
    }

    // A jointed figure in its place (Jointed.cs).
    public bool Figured { get; private set; }
    public Model InFigure()
    {
        if (Figured) return this;
        if (!Rigged) throw new ArtException($"as=figure: `{Name}` has no bones to make a figure from");
        var model = (Model)MemberwiseClone();
        (model.Figured, model._like) = (true, null);
        return model;
    }

    // Its outline alone (Silhouette.cs).
    public bool Outlined { get; private set; }
    public Model InOutline()
    {
        var model = (Model)MemberwiseClone();
        (model.Outlined, model._like) = (true, null);
        return model;
    }

    // The same in the colours of another team (Dress.cs), with all it holds.
    public Model Dressed(Func<string, string>? to)
    {
        var model = (Model)MemberwiseClone();
        model._dress = to;
        return model;
    }

    private List<Surface> Shown(List<Surface> surfaces)
    {
        // A figure has no faces of the mesh to hide, paint or number.
        if (!Figured) surfaces = InLook(surfaces);
        return Outlined ? surfaces.ConvertAll(s => s with { Outline = true }) : surfaces;
    }

    private List<Surface> InLook(List<Surface> surfaces)
    {
        surfaces = InState(surfaces);
        if (_dress != null) surfaces = Dress.In(surfaces, _dress, n => _game.Palette(n));
        if (_leaks != null) surfaces = LeakSight.Show(_leaks, surfaces);
        else if (_shares != null) surfaces = _shares.Show(surfaces);
        return surfaces.ConvertAll(s => s with { Model = this });
    }

    // Shown as it is made: nothing hidden, put on or laid over it.
    public bool Plain => _dress == null && _others.Count == 0;
    // Nor in planes, edges, numbers or colours of a call: one that holds something may take its place.
    public bool Unaltered => Plain && Whole.Hidden == null && _planes == null && !_edges && _leaks == null && _shares == null && _numbers == null && _colours == null && _plays == null;

    private List<Surface> InState(List<Surface> surfaces)
    {
        if (_colours != null && surfaces.Count > 0 && surfaces[0].Faces is { } its) surfaces = Rig.Coloured(surfaces, i => its[i / 3] is >= 0 and var f && f < _colours.Length ? _colours[f] : Vector4.One);
        if (_numbers != null) surfaces[0] = surfaces[0] with { Numbers = _numbers };
        if (_edges) surfaces = [.. surfaces.Select(s => s with { Edges = true })];
        if (_planes != null) surfaces = [.. surfaces.Select(s => s with { Planes = _planes })];
        for (var i = 0; i < _others.Count; i++)
            surfaces.AddRange(_others[i].Pose().Select(s => s with { Faces = Array.ConvertAll(s.Faces!, f => f < 0 ? f : f + Whole.Others[i].First) }));
        if (Whole.Hidden == null) return surfaces;
        return [.. surfaces.Select(s =>
        {
            var kept = Enumerable.Range(0, s.Faces!.Length).Where(t => s.Faces[t] < 0 || !Whole.Hidden[s.Faces[t]]).ToArray();
            return kept.Length == s.Faces.Length ? s : s with { Indices = [.. kept.SelectMany(t => new[] { s.Indices[t * 3], s.Indices[t * 3 + 1], s.Indices[t * 3 + 2] })], Faces = [.. kept.Select(t => s.Faces[t])] };
        }).Where(s => s.Indices.Length > 0)];
    }

    // The asset the game loads, with these clips. rate: another than the game's import has.
    private SkinnedMesh Bake(List<MeshClipRef> clips, List<int>? faces, float rate = 0f, List<int>? corners = null)
    {
        using var spent = Spent.On(clips.Count > 0 ? Spent.Clip : Spent.Drawable);
        var source = Source.Copy();
        source.Clips = clips;
        var imported = _options.Apply(RigImporter.Import(source, _palette, Name, MathF.Max(_options.AnimationRate, rate), faces != null ? Diagnostics : [], corners != null ? (made, sources) => { corners.AddRange(sources); _made = (made, sources); } : null, faces, corners != null ? null : _made));
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents,
            imported.InverseBindMatrices, imported.RestPose, imported.RootTransform, imported.Clips,
            imported.BoundsMin, imported.BoundsMax, _options.Texture ? imported.SharedTexture : null, imported.Ragdoll, imported.Sockets, imported.Props, imported.Cameras, imported.Effects, _options.Shine, swing: imported.Swing);
        stream.Position = 0;
        return SkinnedMesh.Read(stream, Name);
    }

    public Take Take(string clip)
    {
        if (_plays?.Listed(clip) is { } theirs) return Take(_plays.Read(theirs));
        if (_clips.TryGetValue(clip, out var known)) return known.Value;
        if (!Rigged) throw new ArtException($"`{Name}` has no bones, so no clip `{clip}`");
        if (Listed(clip) == null && clip == TestPoses.Called && TestPoses.Of(_game, this) is { } poses) return poses;
        if (Listed(clip) == null && clip == Twists.Called && Twists.Of(_game, this) is { } twists) return twists;
        var reference = Listed(clip) ?? throw new ArtException($"`{Name}` has no clip `{clip}`; it has {(Source.Clips.Count == 0 ? "none" : string.Join(", ", Clips))}");
        return Kept(clip, Read(reference));
    }

    // A clip it doesn't list (Clips.cs): its files, as they are.
    public Take Take(MeshClipRef reference)
    {
        var key = string.Join("|", Source.ClipFiles(reference).Select(f => $"{f} {MeshConvert.FileMark.Of(f)}"));
        return Kept(key, reference);
    }

    // Baked once, whoever asks first; one that can't be is tried again.
    private Take Kept(string key, MeshClipRef reference)
    {
        var its = _clips.GetOrAdd(key, _ => new Lazy<Take>(() => Baked(reference)));
        try { return its.Value; }
        catch { _clips.TryRemove(new(key, its)); throw; }
    }

    // Its clips' files as they were when it was made. The next call sees that one was written since; but what this one has made of it by
    // then goes by the clip's name, and would come back with the file as it was: a mesh that is Mixed is made anew.
    private sealed class Stood(Dictionary<string, string> marks)
    {
        public volatile bool Mixed;
        public void See(string file) { if (marks.TryGetValue(file, out var mark) && mark != MeshConvert.FileMark.Of(file)) Mixed = true; }
    }

    private readonly Stood? _stood;
    public bool Mixed => _stood?.Mixed == true;

    // A message without this PC's folders: a row of `ready` is known by its words, in every checkout.
    public string Homely(string said) => said.Replace(_game.Root + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase).Replace('\\', '/');

    // Of the clips it plays those that can be read; and what is wrong with the others, for the call to say.
    public string[] Readable(out string[] unread)
    {
        string[] clips = [.. Played];
        unread = [];
        if (!Rigged) return clips;
        Bake(clips);
        var (good, bad) = (new List<string>(), new List<string>());
        foreach (var clip in clips)
            try { Take(clip); good.Add(clip); }
            catch (ArtException e) { bad.Add(Homely(e.Message)); }
        unread = [.. bad];
        return [.. good];
    }

    // Many of its clips at once, side by side, before one after the other is asked for. What is wrong with one is told then.
    public void Bake(IEnumerable<string> clips)
    {
        if (Rigged) Parallel.ForEach(clips.Where(c => Listed(c) != null && !_clips.ContainsKey(c)).ToArray(), Art.Skin.Quarter, clip =>
        {
            try { Take(clip); }
            catch { }
        });
    }

    public MeshClipRef? Listed(string clip) => Source.Clips.Find(c => c.Name.Equals(clip, StringComparison.OrdinalIgnoreCase));

    private Take Baked(MeshClipRef reference)
    {
        try
        {
            var (clip, anim) = Sampled(reference);
            foreach (var file in Source.ClipFiles(reference)) _stood?.See(file);
            return new Take(clip != null ? _rest!.Playing(clip) : Bake([reference], null, anim.Travels ? anim.Fps : 0f), anim, reference, anim.Travels ? null : Turns) { Stands = TestPoses.Is(_game, reference) };     // a take is each frame as it was drawn
        }
        catch (Exception e) when (e is KdlException or IOException or InvalidDataException or UnauthorizedAccessException) { throw new ArtException($"clip `{reference.Name}`: {e.Message}"); }
    }

    // The clip on these bones, once for all meshes that have them: no face or weight goes into it. Null, with a prop's own clip beside it or a
    // height the import gives the mesh, which change with more than the bones: baked with the mesh.
    private (AnimationClip3D? Clip, AnimFile File) Sampled(MeshClipRef reference)
    {
        if (Source.PropBindings.Any(p => p.Clip != null) || _options.Height > 0f) return (null, Source.LoadClip(reference));
        var bones = LazyInitializer.EnsureInitialized(ref _bones, () => BonesOf(Source));
        var key = new KeyOf().Add(bones.Key).Add(reference.Name).Add(_options.AnimationRate);
        var files = Source.ClipFiles(reference).Select(f => (Path: f, Mark: MeshConvert.FileMark.Of(f))).ToArray();
        foreach (var (path, mark) in files) key.Add(path).Add(mark);
        var kept = NoZ.Art.Kept.Get("clip", key.Done, () =>
        {
            using var spent = Spent.On(Spent.Clip);
            var anim = Source.LoadClip(reference);
            if (Array.Find(files, f => MeshConvert.FileMark.Of(f.Path) != f.Mark).Path is { } written) throw new IOException($"{Path.GetFileName(written)} was written while it was read: ask again");
            return new Baking(RigImporter.BakeClip(bones.Rig, anim, reference.Name, MathF.Max(_options.AnimationRate, anim.Travels ? anim.Fps : 0f), []), anim);
        }, b => b.Clip.Samples.Length * 40L * 2);
        return (kept.Clip, kept.File);
    }

    private sealed record Baking(AnimationClip3D Clip, AnimFile File);
    private sealed record Bones(NoZ.Editor.Graphics3D.Rig Rig, UInt128 Key);
    private Bones? _bones;

    // Its rig without the skin, and a key of all of it.
    private static Bones BonesOf(MeshFile mesh)
    {
        var bare = mesh.Copy();
        (bare.Vertices, bare.Weights) = ([], []);
        var rig = RigImporter.BuildRig(bare, []);
        var key = new KeyOf().Add(string.Join('\n', rig.BoneNames)).Add(rig.Parents).Add(rig.Deform).Add(rig.Lengths).Add(rig.RestModel).Add(rig.RestPose).Add(rig.InverseBind);
        return new(rig, key.Done);
    }

    // The same clip with its files as they were at this mesh's revision, by absolute
    // paths, so that another mesh can take it as well.
    public MeshClipRef Read(MeshClipRef reference)
    {
        var read = reference.Clone();
        read.Path = _at?.Invoke(Source.ClipPath(reference)) ?? Source.ClipPath(reference);
        read.From = null;
        if (reference.Base is not { } under) return read;
        read.Base = under.Clone();
        read.Base.Path = _at?.Invoke(Source.ClipPath(under)) ?? Source.ClipPath(under);
        read.Base.From = null;
        return read;
    }


    // The files it is made from, to know when it is out of date.
    public IEnumerable<string> Files
    {
        get
        {
            yield return File;
            yield return File + ".meta";
            if (_game.MetaOf(File) is var meta && meta != File + ".meta") yield return meta;
            foreach (var item in Source.ItemPaths) { yield return item; yield return item + ".meta"; }
            if (Source.ParentPath is { } parent) { yield return parent; yield return parent + ".meta"; }
            foreach (var clip in Source.AllClipFiles()) yield return clip;
            foreach (var file in _absent) yield return file;
            foreach (var prop in _props.Values) foreach (var file in prop.Files) yield return file;
        }
    }

    // Its own, else (a variant without one) its parent's.
    private PropertySet MetaOf(Game game)
    {
        foreach (var file in new[] { File, Source.ParentPath })
            if (file != null && game.MetaOf(file) is var meta && System.IO.File.Exists(meta)) return PropertySet.LoadFile(meta) ?? new PropertySet();
        return new PropertySet();
    }

    // Its surfaces at rest or at a clip's frame (the .anim's). props: false leaves out what it holds.
    public List<Surface> Pose(string? clip = null, float frame = 0, bool props = true)
    {
        if (!string.IsNullOrEmpty(clip) && !Rigged) throw new ArtException($"`{Name}` has no bones, so no clip `{clip}`");
        if (_still != null) return Shown([new Surface(Name, _still.Vertices, _still.Indices, _still.Texture, _faces) { Corners = _corners }]);

        if (!string.IsNullOrEmpty(clip) && Take(clip) is var take) return Pose(take, frame / take.Fps, props);
        var pose = new JointPose[_rest!.JointCount];
        Rest(pose);
        return Skinned(_rest, pose, props);
    }

    // The effects it and what it holds carry (`effects`), each where the game plays it: at rest or as a clip begins.
    public List<(MeshEffect Effect, Matrix4x4 At)> Effects(string? clip = null)
    {
        if (_effectsFault != null) throw new ArtException(_effectsFault);
        if (_still != null) return [.. _still.Effects.Select(e => (e, e.FrameIn(Matrix4x4.Identity)))];
        var mesh = _rest!;
        var pose = new JointPose[mesh.JointCount];
        if (string.IsNullOrEmpty(clip)) Rest(pose);
        else
        {
            var take = Take(clip);
            mesh = take.Mesh;
            take.Sample(0f, pose, new JointPose[pose.Length]);
        }
        var world = new Matrix4x4[pose.Length];
        mesh.ComputeWorld(pose, world);
        var effects = new List<(MeshEffect, Matrix4x4)>();
        foreach (var e in mesh.Effects)
            if (e.FrameIn(mesh, Matrix4x4.Identity, world, out var at)) effects.Add((e, at));
        return effects;
    }

    private void Rest(JointPose[] pose)
    {
        Array.Copy(_rest!.RestPose, pose, pose.Length);
        for (var i = 0; i < _rest.Props.Length; i++) _rest.SamplePropClip(i, -1, 0f, pose);
    }

    // In a clip, at a time of it in seconds.
    public List<Surface> Pose(Take take, float time, bool props = true)
    {
        var pose = new JointPose[take.Mesh.JointCount];
        take.Sample(Math.Clamp(time, 0f, take.Clip.Duration), pose, new JointPose[pose.Length]);
        return Skinned(take.Mesh, pose, props);
    }

    // All that is drawn of it, in whatever clip: its skin and what it holds, each on its joints, whose each triangle is, and its colours.
    public UInt128 Drawn
    {
        get
        {
            var key = new KeyOf().Add(_rest == null ? default : TakeKey.Of(_rest, Turns));
            foreach (var s in Pose()) key.Add(s.Vertices).Add(s.Indices).Add(s.Faces ?? []);
            foreach (var held in _rest == null ? [] : Source.PropBindings.Take(_rest.Props.Length).Select(p => _props[p.File]))
                if (held._rest != null) key.Add(TakeKey.Of(held._rest, null)); else key.Add(held._still!.Vertices).Add(held._still.Indices);
            foreach (var f in Whole.Mesh.Faces) key.Add(f.Gradient).Add(f.Tone).Add(f.CornerTones ?? []);
            return key.Done;
        }
    }

    // At rest but for what a call turned (Bend.cs).
    public List<Surface> Pose(JointPose[] pose, bool props) => Skinned(Skeleton, pose, props);

    private List<Surface> Skinned(SkinnedMesh mesh, JointPose[] pose, bool props)
    {
        using var spent = Spent.On(Spent.Pose);
        var world = new Matrix4x4[pose.Length];
        var skin = new Matrix4x4[pose.Length];
        mesh.ComputeSkin(pose, world, skin);

        var surfaces = Figured ? Jointed.Of(mesh, _faces, Yaw, skin) : [new(Name, Skin(mesh.Vertices, skin), mesh.Indices, mesh.Texture ?? "", _faces) { Corners = _corners }];
        // A weapon that is skin of his own.
        if (Figured && Jointed.Armed(mesh) is { Length: > 0 } armed)
            surfaces.Add(new(Name, Skin(mesh.Vertices, skin), [.. armed.SelectMany(t => mesh.Indices.AsSpan(t * 3, 3).ToArray())], mesh.Texture ?? "", [.. armed.Select(t => _faces[t])]));
        if (!props) return Shown(surfaces);
        var first = Source.Vertices.Count;              // of the prop's vertices in the whole
        for (var i = 0; i < mesh.Props.Length; i++)
        {
            var prop = mesh.Props[i];
            var held = _props[Source.PropBindings[i].File];
            var corners = held._corners is { } own ? Array.ConvertAll(own, v => v + first) : null;
            first += Source.PropBindings[i].Mesh.Vertices.Count;
            var faces = Array.ConvertAll(held._faces, f => f < 0 ? f : f + Whole.Props[i].First);
            if (Figured && !Jointed.Holds(mesh, prop.Joint, prop.Name, Held)) continue;
            if (held._rest != null)
            {
                var propSkin = new Matrix4x4[prop.JointCount];
                mesh.ComputePropSkin(i, world, held._rest, propSkin);
                surfaces.Add(new Surface(prop.Name, Skin(held._rest.Vertices, propSkin), held._rest.Indices, held._rest.Texture ?? "", faces) { Corners = corners });
            }
            else surfaces.Add(new Surface(prop.Name, Moved(held._still!.Vertices, mesh.PropMatrix(i, world)), held._still.Indices, held._still.Texture, faces) { Corners = corners });
        }
        return Shown(surfaces);
    }

    public static MeshVertex3D[] Moved(MeshVertex3D[] source, in Matrix4x4 m)
    {
        if (!Matrix4x4.Invert(m, out var inverse)) return source;
        var normals = Matrix4x4.Transpose(inverse);
        var vertices = new MeshVertex3D[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            ref readonly var v = ref source[i];
            vertices[i] = new MeshVertex3D(Vector3.Transform(v.Position, m), Vector3.Normalize(Vector3.TransformNormal(v.Normal, normals)), v.Tangent, v.TexCoord0, v.Color0, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
        }
        return vertices;
    }

    // As lit3d_skinned does it.
    private static MeshVertex3D[] Skin(SkinnedVertex3D[] source, Matrix4x4[] skin)
    {
        var vertices = new MeshVertex3D[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            ref readonly var v = ref source[i];
            var position = Vector3.Zero;
            var normal = SkinnedMesh.SkinNormal(v, skin);
            var total = 0f;
            for (var k = 0; k < 4; k++)
            {
                var w = v.Weights[k];
                if (w <= 0) continue;
                ref readonly var m = ref skin[v.GetJoint(k)];
                position += Vector3.Transform(v.Position, m) * w;
                total += w;
            }
            if (total <= 0) (position, normal) = (v.Position, v.Normal);
            else if (MathF.Abs(total - 1f) > 1e-3f) position /= total;
            normal = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY;
            vertices[i] = new MeshVertex3D(position, normal, Vector4.Zero, v.TexCoord0, v.Color0);
        }
        return vertices;
    }
}
