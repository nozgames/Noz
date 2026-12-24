//
//  A clip to retarget, from any of its sources: a GLB with an animation (Mesh2Motion's, by
//  --clip name or number when it holds several), an FBX take (Mixamo's), or one of our own
//  clips, an .anim with the .mesh it belongs to (its frames, fps, markers, loop flag and
//  root_speed come along, so frame numbers stay what they were).
//

using System.Numerics;
using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class ClipSource
{
    public SourceClip Clip = new();
    public string Kind = "";                // glb | fbx | anim
    public string Path = "";
    public string Mesh = "";                // an .anim's mesh
    public List<(string Name, double Frame)> Markers = [];
    public bool? Loop;
    public double Fps;                      // above 0: the source's own frames (an .anim)
    public int Frames;
    public double RootSpeed;

    // The .mesh an .anim belongs to: the one named as the folder it is in, beside that folder.
    public static string MeshOf(string animPath)
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(animPath))!;
        return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(folder) ?? ".", System.IO.Path.GetFileName(folder) + ".mesh");
    }

    public static List<(string Name, double Frame)> ReadMarkers(string animPath)
    {
        var markers = new List<(string, double)>();
        foreach (var node in KdlDocument.Parse(File.ReadAllText(animPath), animPath).NodesNamed("markers"))
            foreach (var marker in node.ChildrenNamed("marker"))
                markers.Add((marker.GetString(0), marker.GetDouble(1)));
        return markers;
    }

    // edits false: an .anim's keys alone (a clip made again over its own file, which keeps its
    // edits: applied in the keys too they would count twice).
    public static ClipSource Load(string path, string? mesh = null, string? clip = null, bool edits = true)
    {
        if (!File.Exists(path)) throw new ArgumentException($"no {path}");
        if (path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) return FromAnim(path, mesh ?? MeshOf(path), edits);
        if (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) return new ClipSource { Clip = Fbx.FbxClips.Read(path), Kind = "fbx", Path = path };
        var skin = Glb.LoadSkeleton(path);
        if (skin.Clips.Count == 0) throw new InvalidDataException($"{path}: no animation");
        var chosen = skin.Clips[0];
        if (clip != null)
            chosen = int.TryParse(clip, out var index) && (uint)index < (uint)skin.Clips.Count ? skin.Clips[index]
                : skin.Clips.Find(c => string.Equals(c.Name, clip, StringComparison.OrdinalIgnoreCase))
                  ?? throw new ArgumentException($"--clip {clip}: {path} has {string.Join(", ", skin.Clips.Select(c => c.Name))}");
        return new ClipSource { Clip = SourceClip.FromGlb(skin, chosen), Kind = "glb", Path = path };
    }

    // The clip as the game plays it (its edits applied, GameClip), or its keys alone (edits false).
    public static ClipSource FromAnim(string animPath, string meshPath, bool edits = true)
    {
        if (!File.Exists(meshPath)) throw new ArgumentException($"no {meshPath}: an .anim is read with the .mesh it belongs to (--source-mesh <file>)");
        var bones = RigMath.ReadBones(meshPath);
        var anim = RigMath.ReadAnim(animPath);
        var game = new GameClip(bones, animPath, keysOnly: !edits);
        var fps = anim.Fps > 0 ? anim.Fps : Clips.DefaultFps;
        return new ClipSource
        {
            Kind = "anim", Path = animPath, Mesh = meshPath, Markers = ReadMarkers(animPath), Loop = anim.Loop, Fps = fps, Frames = anim.End + 1, RootSpeed = anim.RootSpeed,
            Clip = new SourceClip
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(animPath),
                Names = bones.Select(b => b.Name).ToArray(),
                Parents = bones.Select(b => b.ParentIndex).ToArray(),
                Rest = bones.Select(b => b.Model).ToArray(),
                Duration = anim.End / fps,
                WorldsAt = (time, into) => game.World(time * fps, into),
            },
        };
    }
}
