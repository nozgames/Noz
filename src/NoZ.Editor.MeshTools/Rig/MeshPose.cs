//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rigged `.mesh` posed on the CPU (no GPU, no editor state): what the mesh editor's pose view
//  shows and its bones follow (MeshEditor.Anim.cs), and what a weight-paint stroke re-skins.
//
//    rig        RigImporter.BuildRig of the source (the document's cached one,
//               MeshDocument.Rig), so the joints, rest poses, inverse binds and weights are
//               the export's.
//    clips      every `.anim` the mesh lists, read with its fps, end frame and markers (frames)
//               for the panel, and baked by RigImporter.BakeClip at the asset's
//               animation_rate (the .meta's [mesh] animation_rate, as the export) when first
//               shown. Read again when the rig is rebuilt or a clip file changes on disk
//               (RefreshIfChanged), or on Rebake (the document exported).
//    pose       a clip and a time (seconds; the panel speaks source frames: frame = time * fps,
//               or the frame SetFrame was given, exactly): the clip evaluated at that frame by
//               the bake's own AnimSampler (the keys, then the edits: EditsFor, the
//               document's, or the file's; none when EditsOn is off, the compare view), so on a
//               baked frame's time the pose is that baked frame bit for bit; its world and skin
//               matrices from the runtime's static SkinnedMesh.ComputeSkin (identity root: the
//               source's own space, before the [mesh] yaw / height / origin), and every source
//               vertex skinned (Rig.SkinVertex). Rest is the source itself: nothing is
//               skinned and the bones are the rig's model-space rest matrices.
//    hold       the clip shown (clip, frame, playing or paused) is the person's choice; a mode
//               that edits at rest holds it (Hold): rest shows and the clock stops, and when the
//               hold ends the clip shows again at its frame, playing again if it was.
//    props      a held prop's own clip (`prop ... clip=<name>`, MeshPropBinding.Clip) runs on
//               its own clock (PropTime: seconds, advancing whenever a clip is posed, playing or
//               not; HoldPropTime pins it) over the holder clip's pose: after the holder clip is
//               evaluated, the joints the prop's clip keys are its, evaluated the bake's way
//               (RigImporter.PropClipAnim on the holder's rig), unless the holder clip keys
//               the prop's joints itself (it wins, as SkinnedMesh.SamplePropClip). At rest none.
//    reskin     after Rig.UpdateVertex (a weight edit), Reskin(v) skins one vertex again
//               with the pose's skin matrices, so the posed preview follows the stroke.
//    live       a live source's joint poses (SetLive, SetLivePose: the mesh editor's LIVE, a VMC
//               stream retargeted, docs/LiveCapture.md) shown in place of the clip while it is
//               on: every new pose bumps the revision, so the skin, worn items, held props (with
//               their own clips), sockets and effects follow as they do a clip. A mode that holds
//               rest holds it too.
//    takes      the takes recorded for the character (TakesFolder: its `.anim` files, LiveTake)
//               listed after the mesh's own clips, marked IsTake: shown and played like a clip,
//               never the mesh's (a save doesn't write them; the editor refuses edits on them).
//    follow     another pose's joints shown in place of this one's (Follow: a kit drawn as the
//               context of the item or body nested over it, MeshEditor.KitContext.cs): the other
//               rig's model-space joint matrices taken by joint name, a joint the other rig lacks
//               (a kit's prop bones) placed on its parent by its rest pose or its prop clip; rest
//               when the other is at rest. The clip shown, its frame and playback are kept and
//               stop meanwhile; Unfollow gives them back.
//

using System.Diagnostics;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshClipKind { Own, Inherited, Adjusted }

public sealed class MeshPoseClip
{
    private AnimationClip3D? _baked;
    private AnimSampler? _sampler;

    public required string Name { get; init; }
    public required string Path { get; init; }
    public required AnimFile Anim { get; init; }
    public required Rig Rig { get; init; }
    public required float SampleRate { get; init; }
    public DateTime WriteTimeUtc { get; init; }
    public float Fps => Anim.Fps;
    public float EndFrame { get; init; }
    public required AnimMarker[] Markers { get; init; }     // frames
    public float Duration => Fps > 0 ? EndFrame / Fps : 0f;
    // A recorded take (<staging_path>/mocap, LiveTake), not one of the mesh's clips.
    public bool IsTake { get; init; }
    // A variant's clip (MeshFile.Variant.cs "own clips"): its parent's as the parent has it
    // (Inherited), a layer of the variant's edits over the parent's clip (Adjusted), or a clip of
    // its own (Own; also every clip of a mesh that isn't a variant). An inherited or adjusted clip
    // is read as a layer (MeshFile.LoadClipForEditing): Anim's keys and BaseEdits are the parent
    // clip's, its Edits the variant's (none for an inherited one).
    public MeshClipKind Kind { get; init; }
    // The parent clip an inherited or adjusted clip sits on, its file and when it was written.
    public string? BaseName { get; init; }
    public string? BasePath { get; init; }
    public DateTime BaseWriteTimeUtc { get; init; }
    public bool IsLayered => BaseName != null;
    public string? PreviewBase { get; set; } // Session-only override for an additive animation.
    // What baking it said (bones the mesh doesn't have).
    public List<MeshDiagnostic> BakeDiagnostics { get; } = [];
    public bool IsBaked => _baked != null;

    // The runtime clip, baked on first use (opening a mesh reads its clips, baking waits until one
    // is shown).
    public AnimationClip3D Baked => _baked ??= RigImporter.BakeClip(Rig, Anim, Name, SampleRate, BakeDiagnostics);

    // The clip's evaluation (the bake's): the pose at any frame, with any edits.
    public AnimSampler Sampler => _sampler ??= new AnimSampler(Rig, Anim);
}

// A held prop's own clip on the holder's rig (RigImporter.PropClipAnim).
public sealed class MeshPosePropClip
{
    public required string Prop { get; init; }
    public required string Clip { get; init; }
    public required string Path { get; init; }
    public required AnimFile Anim { get; init; }
    public required AnimSampler Sampler { get; init; }
    public required int[] Joints { get; init; }                 // the holder joints it keys
    public required HashSet<string> PropJoints { get; init; }   // the prop's joints (a holder clip keying one wins)
    public DateTime WriteTimeUtc { get; init; }
    public bool Loops => Anim.Loop == true;
    public float Duration => Anim.Duration;

    // Its time on the prop's clock: wrapped when it loops, else held at its end.
    public float TimeAt(float clock)
    {
        var duration = Duration;
        if (!(duration > 0f)) return 0f;
        if (!Loops) return Math.Clamp(clock, 0f, duration);
        var t = clock % duration;
        return t < 0f ? t + duration : t;
    }
}

public sealed class MeshPose
{
    private MeshFile? _source;
    private Rig? _rig;
    private float _sampleRate;
    private JointPose[] _local = [];
    private Matrix4x4[] _world = [];
    private Matrix4x4[] _skin = [];
    private Vector3[] _positions = [];
    private JointPose[] _propLocal = [];
    private string _propClipsKey = "";
    private JointPose[] _liveLocal = [];
    private bool _liveHasPose;
    // Following another pose (Follow): its joints by this rig's joint (-1: not in it), its world
    // matrices, and what they were taken from (the other pose and its revision).
    private bool _followPosed;
    private Matrix4x4[] _followWorld = [];
    private int[] _followMap = [];
    private Rig? _followFrom;
    private Rig? _followTo;
    private object? _followOwner;
    private int _followKey;

    public Rig? Rig => _rig;
    public List<MeshPosePropClip> PropClips { get; } = [];
    // The props' clock (seconds; HoldPropTime pins it at a time, null: it runs).
    private float _propClock;
    public float? PropTimeHeld { get; private set; }
    public float PropTime => PropTimeHeld ?? _propClock;
    // Prop clips evaluated over the last Evaluate (not won by the holder clip).
    public int PropClipsApplied { get; private set; }
    public string? Error { get; private set; }
    public List<MeshPoseClip> Clips { get; } = [];
    public List<MeshDiagnostic> Diagnostics { get; } = [];
    public float SampleRate => _sampleRate;
    public int Bakes { get; private set; }
    public double LastBakeMs { get; private set; }

    // ---- state ----

    // The clip shown (-1: none chosen yet). Shown: a clip is shown (chosen, played, scrubbed; Rest
    // ends it), else rest. Held: the editor's mode shows rest whatever is shown (a mode that edits
    // at rest, MeshEditorModes.ShowsPose): the clip, its frame and its playback are kept, the
    // clock stops, and the pose comes back as it was when the hold ends. Posed: the pose shows
    // (shown, not held); Playing: it runs (it was playing and isn't held); WasPlaying: it was
    // playing, held or not.
    public int ClipIndex { get; private set; } = -1;
    public bool Shown { get; private set; }
    public bool Held { get; private set; }
    public bool Posed => Following ? _followPosed : (Shown || Live) && !Held;
    // Another pose's joints shown in place of this one's (Follow); FollowedJoints: how many of
    // this rig's joints it gave (the rest placed on their parents).
    public bool Following { get; private set; }
    public int FollowedJoints { get; private set; }
    // A live source poses the mesh (SetLive) in place of the clip; LivePoses: poses it gave.
    public bool Live { get; private set; }
    public int LivePoses { get; private set; }
    // The folder of recorded takes listed after the clips (null: none).
    public string? TakesFolder { get; private set; }
    private bool _playing;
    public bool Playing => _playing && !Held && !Following;
    public bool WasPlaying => _playing;
    // Playback loops when the clip shown loops (its `loop` flag: LoopFor's, else the file's) and
    // plays once when it doesn't. Once: this playback plays once whatever the flag says
    // (`meshanim play <clip> once`).
    public bool Loop => !Once && Clip is { } shown && Loops(shown);
    public bool Once { get; set; }
    public float Time { get; private set; }
    // The frame SetFrame gave (whole frames stay whole: an edit key's frame is evaluated on it
    // exactly); null when the time came from seconds.
    private float? _frame;
    // Bumped whenever what Evaluate would give changes (the pose, the rig, the clips).
    public int Revision { get; private set; }
    public int Evaluated { get; private set; } = -1;
    public int Evaluations { get; private set; }
    public double LastEvaluateMs { get; private set; }

    public MeshPoseClip? Clip => (uint)ClipIndex < (uint)Clips.Count ? Clips[ClipIndex] : null;
    public float Frame => Clip is { } clip ? _frame ?? Time * clip.Fps : 0f;

    // The edits the pose shows on a clip (null or unset: the clip file's own); EditsOn false: none
    // (the generated clip alone). Changing either: Invalidate.
    public Func<MeshPoseClip, AnimEdits?>? EditsFor { get; set; }
    public bool EditsOn { get; private set; } = true;

    public void SetEditsOn(bool on)
    {
        if (EditsOn == on) return;
        EditsOn = on;
        Revision++;
    }

    // What Evaluate gives changed outside the pose (the edits): evaluate again.
    public void Invalidate() => Revision++;

    public AnimEdits? EditsOf(MeshPoseClip clip) => EditsFor?.Invoke(clip) ?? clip.Anim.Edits;

    // A layered clip's base edits (its parent clip's own) as shown (null or unset: the parent
    // clip file's): the parent document's unsaved edits. Changing them: Invalidate.
    public Func<MeshPoseClip, AnimEdits?>? BaseEditsFor { get; set; }

    // The clip's sampler with its base edits as shown (SamplerOf before evaluating it directly).
    public AnimSampler SamplerOf(MeshPoseClip clip)
    {
        var sampler = clip.Sampler;
        sampler.BaseEdits = (clip.IsLayered ? BaseEditsFor?.Invoke(clip) : null) ?? clip.Anim.BaseEdits;
        if (clip.Anim.Additive is { } name)
        {
            var index = FindClip(clip.PreviewBase ?? name);
            var basis = index >= 0 && Clips[index].Anim.Additive == null
                ? Clips[index] : Clips.Find(c => c.Anim.Additive == null);
            sampler.PreviewBase = basis != null ? SamplerOf(basis) : null;
            sampler.PreviewEdits = basis != null ? EditsOf(basis) : null;
            sampler.PreviewRest = basis == null;
        }
        return sampler;
    }

    // A clip's loop flag as edited (null or unset: the clip file's own). Changing it: Invalidate.
    public Func<MeshPoseClip, bool?>? LoopFor { get; set; }

    public bool Loops(MeshPoseClip clip) => LoopFor?.Invoke(clip) ?? clip.Anim.Loop == true;

    // The local joint poses of what is shown (after Evaluate; at rest: unset).
    public ReadOnlySpan<JointPose> Local => _local;

    // Model-space joint matrices of what is shown (rest: the rig's rest matrices), skin matrices
    // and the source vertices where the pose puts them (after Evaluate).
    public ReadOnlySpan<Matrix4x4> World => _world;
    public ReadOnlySpan<Matrix4x4> Skin => _skin;
    public Vector3[] Positions => _positions;

    // The rig and clips for this source (the document's rig for it), baked at sampleRate. True
    // when they changed (the pose must be evaluated again).
    public bool Sync(MeshFile source, Rig? rig, string? error, float sampleRate)
    {
        if (ReferenceEquals(source, _source) && ReferenceEquals(rig, _rig) && sampleRate == _sampleRate) return false;
        // A rig made again with the same skeleton (only weights changed: a weight stroke's
        // commit, its undo) keeps the clips; they're baked against the skeleton alone.
        var sameSkeleton = rig != null && _rig != null ? rig.SameSkeleton(_rig) : ReferenceEquals(rig, _rig);
        var rebake = !sameSkeleton || sampleRate != _sampleRate || !SameClips(source);
        _source = source;
        _rig = rig;
        _sampleRate = sampleRate;
        Error = error;
        var joints = rig?.JointCount ?? 0;
        if (_local.Length != joints)
        {
            _local = new JointPose[joints];
            _world = new Matrix4x4[joints];
            _skin = new Matrix4x4[joints];
        }
        if (_liveLocal.Length != joints)
        {
            _liveLocal = new JointPose[joints];
            _liveHasPose = false;
        }
        if (_positions.Length != source.Vertices.Count) _positions = new Vector3[source.Vertices.Count];
        if (rebake) Bake();
        SyncPropClips(rebake || !sameSkeleton);
        Revision++;
        return true;
    }

    // The props' own clips read again if a prop's open document changed their edits (a nested
    // editor animating the prop); true when they were (the pose is evaluated again).
    public bool RefreshPropClips()
    {
        if (_source == null || _rig == null || !_source.PropBindings.Exists(b => b.Clip != null)) return false;
        if (!SyncPropClips(false)) return false;
        Revision++;
        return true;
    }

    // The props' own clips for the source (read again when the props, their clips or the rig
    // changed, their documents' edits, or force).
    private bool SyncPropClips(bool force)
    {
        var key = PropClipsKey(_source, _rig);
        if (!force && key == _propClipsKey) return false;
        _propClipsKey = key;
        PropClips.Clear();
        if (_source == null || _rig == null) return true;
        if (_propLocal.Length != _rig.JointCount) _propLocal = new JointPose[_rig.JointCount];
        foreach (var binding in _source.PropBindings)
        {
            if (binding.Clip == null || binding.Rig == null) continue;
            var reference = binding.Mesh.Clips.Find(c => c.Name == binding.Clip);
            var path = reference != null ? binding.Mesh.ClipPath(reference) : "";
            AnimFile? anim;
            // The prop's document open with edits to the clip (saved or not): those (a nested
            // editor animating the prop shows in the holder at once).
            var edits = (MeshPropImports.FindDocument(binding.File) as MeshDocument)?.ClipEdits(binding.Clip);
            try { anim = RigImporter.PropClipAnim(binding, edits); }
            catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Diagnostics.Add(new MeshDiagnostic(binding.DeclaredIn, binding.Line, binding.Column, $"prop `{binding.Name}` clip `{binding.Clip}`: {e.Message}; left out"));
                continue;
            }
            if (anim == null) continue;
            PropClips.Add(new MeshPosePropClip
            {
                Prop = binding.Name,
                Clip = binding.Clip,
                Path = path,
                Anim = anim,
                Sampler = new AnimSampler(_rig, anim, Diagnostics),
                Joints = RigImporter.KeyedJoints(_rig, anim),
                PropJoints = new HashSet<string>(binding.JointNames, StringComparer.Ordinal),
                WriteTimeUtc = WriteTime(path),
            });
        }
        return true;
    }

    private static string PropClipsKey(MeshFile? source, Rig? rig)
    {
        if (source == null || rig == null) return "";
        var key = new System.Text.StringBuilder();
        foreach (var b in source.PropBindings)
            if (b.Clip != null)
                key.Append(b.Name).Append('|').Append(b.Clip).Append('|').Append(b.File).Append('|')
                    .Append((MeshPropImports.FindDocument(b.File) as MeshDocument)?.ClipEditsRevision ?? -1).Append('|')
                    .Append(b.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('|').AppendJoin(',', b.JointNames).Append(';');
        return key.ToString();
    }

    // Does the holder clip (with its edits as shown) key one of the prop clip's prop's joints?
    public bool HolderKeysProp(MeshPoseClip clip, MeshPosePropClip prop)
    {
        if (RigImporter.AnimKeys(clip.Anim, prop.PropJoints)) return true;
        if (EditsOn && EditsOf(clip) is { } edits)
            foreach (var bone in edits.Bones)
                if (!bone.IsEmpty && prop.PropJoints.Contains(bone.Name)) return true;
        return false;
    }

    // The props' clock pinned at a time (seconds), or running again (null).
    public void HoldPropTime(float? seconds)
    {
        if (PropTimeHeld == seconds) return;
        if (seconds == null) _propClock = PropTimeHeld ?? _propClock;
        PropTimeHeld = seconds;
        Revision++;
    }

    // A clip file changed on disk since it was baked (or one is missing): bake them all again.
    // True when it did.
    public bool RefreshIfChanged()
    {
        if (_source == null || _rig == null) return false;
        var changed = Clips.Count != CountReadable(_source) + CountTakes(_source);
        foreach (var clip in Clips)
        {
            if (changed) break;
            changed = WriteTime(clip.Path) != clip.WriteTimeUtc || (clip.BasePath != null && WriteTime(clip.BasePath) != clip.BaseWriteTimeUtc);
        }
        foreach (var prop in PropClips)
        {
            if (changed) break;
            changed = WriteTime(prop.Path) != prop.WriteTimeUtc;
        }
        if (!changed) return false;
        Bake();
        SyncPropClips(true);
        Revision++;
        return true;
    }

    // Bake again whatever the files say (an export of the document).
    public void Rebake()
    {
        if (_source == null) return;
        Bake();
        SyncPropClips(true);
        Revision++;
    }

    private bool SameClips(MeshFile source)
    {
        if (_source == null || source.Clips.Count != _source.Clips.Count || source.IsResolvedVariant != _source.IsResolvedVariant) return false;
        for (var i = 0; i < source.Clips.Count; i++)
            if (source.Clips[i].Name != _source.Clips[i].Name || source.ClipPath(source.Clips[i]) != _source.ClipPath(_source.Clips[i]) ||
                source.Clips[i].Own != _source.Clips[i].Own || source.Clips[i].Base?.Name != _source.Clips[i].Base?.Name)
                return false;
        return true;
    }

    // The file a clip needs to be listed: its own, a layer's parent clip (a layer not saved yet
    // reads as one without edits).
    private static string ReadablePath(MeshFile source, MeshClipRef reference) =>
        reference.Base is { } over ? source.ClipPath(over) : source.ClipPath(reference);

    private static int CountReadable(MeshFile source)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var reference in source.Clips)
            if (names.Add(reference.Name) && File.Exists(ReadablePath(source, reference)))
                count++;
        return count;
    }

    // The takes Bake lists (files in the folder whose names the mesh's clips don't have).
    private int CountTakes(MeshFile source)
    {
        if (TakesFolder == null || !Directory.Exists(TakesFolder)) return 0;
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(TakesFolder, "*" + AnimFile.Extension))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(file);
            if (!source.Clips.Exists(c => c.Name == name)) count++;
        }
        return count;
    }

    // The takes' folder (null: none); listed again when it changes.
    public void SetTakesFolder(string? folder)
    {
        if (folder == TakesFolder) return;
        TakesFolder = folder;
        if (_source == null || _rig == null) return;
        Bake();
        Revision++;
    }

    private static DateTime WriteTime(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

    private void Bake()
    {
        var chosen = Clip?.Name;
        Clips.Clear();
        Diagnostics.Clear();
        if (_source == null || _rig == null)
        {
            ClipIndex = -1;
            Shown = _playing = false;
            return;
        }
        var clock = Stopwatch.StartNew();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in _source.Clips)
        {
            if (!names.Add(reference.Name)) continue;
            var path = _source.ClipPath(reference);
            // A variant's parent clip (inherited, or under a layer): read as a layer on it.
            var variant = _source.IsResolvedVariant;
            var over = reference.Base ?? (variant && !reference.Own ? reference : null);
            var basePath = over != null ? _source.ClipPath(over) : null;
            AnimFile anim;
            var written = WriteTime(path);
            var baseWritten = basePath != null ? WriteTime(basePath) : default;
            try { anim = _source.LoadClipForEditing(reference); }
            catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Diagnostics.Add(new MeshDiagnostic(_source.File, reference.Line, reference.Column, $"clip `{reference.Name}`: {e.Message}; left out"));
                continue;
            }
            Diagnostics.AddRange(anim.Diagnostics);
            Clips.Add(new MeshPoseClip
            {
                Name = reference.Name,
                Path = path,
                Anim = anim,
                Rig = _rig,
                SampleRate = _sampleRate,
                EndFrame = anim.EndFrame,
                Markers = [.. anim.Markers.OrderBy(m => m.Frame)],
                WriteTimeUtc = written,
                Kind = !variant || (reference.Own && reference.Base == null) ? MeshClipKind.Own : reference.Own ? MeshClipKind.Adjusted : MeshClipKind.Inherited,
                BaseName = over?.Name,
                BasePath = basePath,
                BaseWriteTimeUtc = baseWritten,
            });
        }
        // The takes, after the clips (a name the mesh has is the mesh's).
        if (TakesFolder != null && Directory.Exists(TakesFolder))
            foreach (var path in Directory.EnumerateFiles(TakesFolder, "*" + AnimFile.Extension).Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                if (!names.Add(name)) continue;
                AnimFile anim;
                var written = WriteTime(path);
                try { anim = AnimFile.Load(path); }
                catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException)
                {
                    Diagnostics.Add(new MeshDiagnostic(path, 0, 0, $"take `{name}`: {e.Message}; left out"));
                    continue;
                }
                Clips.Add(new MeshPoseClip
                {
                    Name = name,
                    Path = path,
                    Anim = anim,
                    Rig = _rig,
                    SampleRate = _sampleRate,
                    EndFrame = anim.EndFrame,
                    Markers = [.. anim.Markers.OrderBy(m => m.Frame)],
                    WriteTimeUtc = written,
                    IsTake = true,
                });
            }
        LastBakeMs = clock.Elapsed.TotalMilliseconds;
        Bakes++;
        // The chosen clip by name (it may have moved or gone).
        ClipIndex = chosen == null ? -1 : Clips.FindIndex(c => c.Name == chosen);
        if (ClipIndex < 0)
        {
            Shown = _playing = false;
            _frame = null;
        }
        else
        {
            Time = Math.Min(Time, Clips[ClipIndex].Duration);
            if (_frame > Clips[ClipIndex].EndFrame) _frame = null;
        }
    }

    public int FindClip(string name) => Clips.FindIndex(c => string.Equals(c.Name, name, StringComparison.Ordinal));

    // ---- control ----

    // Pose view on a clip from its start; play: it runs (Advance).
    public bool Choose(int clip, bool play)
    {
        if ((uint)clip >= (uint)Clips.Count) return false;
        ClipIndex = clip;
        Time = 0f;
        _frame = 0f;
        Shown = true;
        _playing = play;
        Revision++;
        return true;
    }

    // The chosen clip at a time (seconds, clamped to it): pose view, paused.
    public bool SetTime(float seconds)
    {
        if (Clip is not { } clip) return false;
        Time = Math.Clamp(seconds, 0f, clip.Duration);
        _frame = null;
        Shown = true;
        _playing = false;
        Revision++;
        return true;
    }

    // The chosen clip at a source frame (clamped to 0..end), held exactly.
    public bool SetFrame(float frame)
    {
        if (Clip is not { } clip || !SetTime(clip.Fps > 0 ? frame / clip.Fps : 0f)) return false;
        _frame = Math.Clamp(frame, 0f, clip.EndFrame);
        return true;
    }

    // Play from where it is (from the start when a one-shot is at its end).
    public bool Play()
    {
        if (Clip is not { } clip) return false;
        if (!Loop && Time >= clip.Duration) Time = 0f;
        Shown = true;
        _playing = true;
        Revision++;
        return true;
    }

    public void Pause() => _playing = false;

    // The live source on or off (on: its last pose shows, the rest until one comes).
    public void SetLive(bool on)
    {
        if (Live == on) return;
        Live = on;
        _liveHasPose = false;
        Revision++;
    }

    // The live source's newest pose (local joint poses, the rig's joints).
    public bool SetLivePose(ReadOnlySpan<JointPose> local)
    {
        if (!Live || local.Length != _liveLocal.Length) return false;
        local.CopyTo(_liveLocal);
        _liveHasPose = true;
        LivePoses++;
        Revision++;
        return true;
    }

    // The mode's hold (see Held). True when it changed.
    public bool Hold(bool held)
    {
        if (Held == held) return false;
        Held = held;
        Revision++;
        return true;
    }

    // Back to rest (the source itself): no clip shown.
    public void Rest()
    {
        if (!Shown && !_playing) return;
        Shown = false;
        _playing = false;
        Revision++;
    }

    // Playback by dt seconds; true when the pose moved. A loop wraps at the clip's end, a
    // one-shot stops on its last frame. The props' clips run on their own clock whenever a clip
    // is posed (playing or not).
    public bool Advance(float dt)
    {
        var clip = AdvanceClip(dt);
        return AdvancePropClock(dt) || clip;
    }

    private bool AdvancePropClock(float dt)
    {
        if (PropClips.Count == 0 || !Posed || (Clip == null && !Live && !Following) || PropTimeHeld != null || !(dt > 0f)) return false;
        _propClock += dt;
        if (_propClock > 3600f) _propClock %= 3600f;
        Revision++;
        return true;
    }

    private bool AdvanceClip(float dt)
    {
        if (!Playing || Clip is not { } clip) return false;
        var duration = clip.Duration;
        if (duration <= 0f)
        {
            _playing = false;
            return false;
        }
        var time = Time + MathF.Max(0f, dt);
        if (time >= duration)
        {
            if (Loop) time %= duration;
            else
            {
                time = duration;
                _playing = false;
            }
        }
        if (time == Time) return false;
        Time = time;
        _frame = null;
        Revision++;
        return true;
    }

    // ---- following another pose ----

    // Another pose's joints in place of this one's: world, the other rig's model-space joint
    // matrices (empty: the other is at rest, so this shows rest); key: what they were made from
    // (owner and revision: the same key is the same joints, nothing evaluated again).
    public void Follow(Rig? from, ReadOnlySpan<Matrix4x4> world, object owner, int key)
    {
        var posed = from != null && world.Length == from.JointCount && world.Length > 0;
        if (Following && _followPosed == posed && ReferenceEquals(_followOwner, owner) && _followKey == key &&
            ReferenceEquals(_followFrom, from) && ReferenceEquals(_followTo, _rig))
            return;
        Following = true;
        _followPosed = posed;
        _followOwner = owner;
        _followKey = key;
        if (posed)
        {
            if (!ReferenceEquals(_followFrom, from) || !ReferenceEquals(_followTo, _rig)) MapFollowed(from!);
            if (_followWorld.Length != world.Length) _followWorld = new Matrix4x4[world.Length];
            world.CopyTo(_followWorld);
        }
        Revision++;
    }

    // This pose's own clip again (its frame and playback as they were).
    public void Unfollow()
    {
        if (!Following) return;
        Following = false;
        _followPosed = false;
        _followOwner = null;
        Revision++;
    }

    private void MapFollowed(Rig from)
    {
        _followFrom = from;
        _followTo = _rig;
        var count = _rig?.JointCount ?? 0;
        if (_followMap.Length != count) _followMap = new int[count];
        var followed = 0;
        for (var j = 0; j < count; j++)
        {
            _followMap[j] = from.FindJoint(_rig!.BoneNames[j]);
            if (_followMap[j] >= 0) followed++;
        }
        FollowedJoints = followed;
    }

    // The followed joints as given, the others on their parents (their rest pose, or their prop
    // clip's), then the skin.
    private void EvaluateFollowed(Rig rig, List<Vector3> source)
    {
        if (!ReferenceEquals(_followTo, rig) && _followFrom != null) MapFollowed(_followFrom);
        rig.RestPose.CopyTo(_local, 0);
        var applied = 0;
        foreach (var prop in PropClips)
        {
            prop.Sampler.Evaluate(prop.TimeAt(PropTime) * prop.Anim.Fps, prop.Anim.Edits, _propLocal, prop.Loops);
            foreach (var j in prop.Joints) _local[j] = _propLocal[j];
            applied++;
        }
        PropClipsApplied = applied;
        var parents = rig.Parents;
        for (var j = 0; j < _world.Length; j++)
        {
            var from = j < _followMap.Length ? _followMap[j] : -1;
            if (from >= 0 && from < _followWorld.Length) _world[j] = _followWorld[from];
            else
            {
                var parent = parents[j];
                _world[j] = _local[j].ToMatrix() * (parent < 0 ? Matrix4x4.Identity : _world[parent]);
            }
            _skin[j] = rig.InverseBind[j] * _world[j];
        }
        for (var v = 0; v < _positions.Length; v++)
            _positions[v] = rig.SkinVertex(source[v], v, _skin);
    }

    // ---- evaluation ----

    // The pose's joints, skin and vertices for the source Sync was given (nothing to do when
    // they are up to date). At rest: the rig's rest matrices and the source's own positions.
    public void Evaluate()
    {
        if (Evaluated == Revision || _source == null) return;
        var clock = Stopwatch.StartNew();
        var rig = _rig;
        var source = _source.Vertices;
        if (rig == null || source.Count != rig.VertexWeights.Length)
        {
            source.CopyTo(_positions);
            for (var j = 0; j < _world.Length; j++) _world[j] = rig?.RestModel[j] ?? Matrix4x4.Identity;
        }
        else if (!Posed || (!Live && !Following && Clip == null))
        {
            rig.RestModel.CopyTo(_world, 0);
            for (var j = 0; j < _skin.Length; j++) _skin[j] = Matrix4x4.Identity;
            source.CopyTo(_positions);
        }
        else if (Following)
            EvaluateFollowed(rig, source);
        else
        {
            var clip = Live ? null : Clip!;
            if (clip != null) SamplerOf(clip).Evaluate(Frame, EditsOn ? EditsOf(clip) : null, _local, Loops(clip));
            else if (_liveHasPose) _liveLocal.CopyTo(_local, 0);
            else rig.RestPose.CopyTo(_local, 0);
            var applied = 0;
            foreach (var prop in PropClips)
            {
                if (clip != null && HolderKeysProp(clip, prop)) continue;
                prop.Sampler.Evaluate(prop.TimeAt(PropTime) * prop.Anim.Fps, prop.Anim.Edits, _propLocal, prop.Loops);
                foreach (var j in prop.Joints) _local[j] = _propLocal[j];
                applied++;
            }
            PropClipsApplied = applied;
            SkinnedMesh.ComputeSkin(rig.Parents, Matrix4x4.Identity, rig.InverseBind, _local, _world, _skin);
            for (var v = 0; v < _positions.Length; v++)
                _positions[v] = rig.SkinVertex(source[v], v, _skin);
        }
        Evaluated = Revision;
        Evaluations++;
        LastEvaluateMs = clock.Elapsed.TotalMilliseconds;
    }

    // One vertex skinned again (its weights changed: Rig.UpdateVertex first), with the
    // pose's skin matrices (at rest: where the source has it).
    public Vector3 Reskin(int vertex)
    {
        if (_source == null || (uint)vertex >= (uint)_positions.Length) return default;
        var position = _source.Vertices[vertex];
        _positions[vertex] = Posed && _rig != null && (Clip != null || Live) ? _rig.SkinVertex(position, vertex, _skin) : position;
        return _positions[vertex];
    }

    // A joint's head and tail where the pose shows it (after Evaluate).
    public Vector3 Head(int joint) => _world[joint].Translation;
    public Vector3 Tail(int joint) => Vector3.Transform(new Vector3(0, _rig?.Lengths[joint] ?? 0f, 0), _world[joint]);

    // The marker on the frame shown (its frame rounds to the shown one's), or null.
    public string? MarkerAtFrame()
    {
        if (Clip is not { } clip) return null;
        var frame = MathF.Round(Frame);
        foreach (var marker in clip.Markers)
            if (MathF.Round(marker.Frame) == frame)
                return marker.Name;
        return null;
    }
}
