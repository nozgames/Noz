//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the importers produce before an asset is written: a static mesh (ImportedMesh, the
//  .mesh importer's output: MeshImporter), a rigged one with its clips (ImportedSkinnedMesh,
//  RigImporter) and a level piece's nodes in world or piece space (ImportedSceneNode,
//  ScenePieceLibrary / LevelAssembly). MeshBounds: the bounds of a set of points.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class ImportedMesh
{
    public MeshChannels Channels { get; init; }
    // The texture the mesh samples (a host fills it in: a .mesh names its palette).
    public string Texture { get; set; } = "";
    public required MeshVertex3D[] Vertices { get; init; }
    public required uint[] Indices { get; init; }
    public required MeshPrimitive[] Primitives { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
    // The effects it carries (a static .mesh's `effects`, model space; MeshFile.BuildEffects).
    public MeshEffect[] Effects { get; set; } = [];
    // A rigged mesh's planes that turn as one (IslandWeights), and a face of each vertex; null: none, or not asked for.
    // The weights are worked out from them and the rig (IslandWeights.Sets).
    public IslandShares? Islands { get; init; }
    public int[] VertexFaces { get; init; } = [];
}

public sealed class ImportedSkinnedMesh
{
    public required SkinnedVertex3D[] Vertices { get; init; }
    public required uint[] Indices { get; init; }
    public required string[] JointNames { get; init; }
    public required int[] Parents { get; init; }
    public required Matrix4x4[] InverseBindMatrices { get; init; }
    public required JointPose[] RestPose { get; init; }
    public required Matrix4x4 RootTransform { get; init; }
    public required AnimationClip3D[] Clips { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
    // The shared texture asset it samples (a .mesh's palette).
    public string? SharedTexture { get; init; }
    // The ragdoll (a native .mesh's `ragdoll`), or null.
    public RagdollData? Ragdoll { get; init; }
    // What swings on it (a native .mesh's `swing`), or null.
    public SwingData? Swing { get; init; }
    // The sockets (a native .mesh's, on its bones).
    public SkinnedMeshSocket[] Sockets { get; init; } = [];
    // The props it holds (a native .mesh's `props`).
    public SkinnedMeshProp[] Props { get; init; } = [];
    // The cameras (a native .mesh's `cameras`).
    public SkinnedMeshCamera[] Cameras { get; init; } = [];
    // The effects it carries (a native .mesh's `effects`, its props' too).
    public MeshEffect[] Effects { get; init; } = [];

    // Model-space positions of the vertices in the rest pose.
    public Vector3[] SkinRestPositions()
    {
        var world = new Matrix4x4[Parents.Length];
        var skin = new Matrix4x4[Parents.Length];
        SkinnedMesh.ComputeSkin(Parents, RootTransform, InverseBindMatrices, RestPose, world, skin);
        var result = new Vector3[Vertices.Length];
        for (var i = 0; i < Vertices.Length; i++)
            result[i] = SkinnedMesh.SkinPosition(Vertices[i], skin);
        return result;
    }

    public ImportedSkinnedMesh WithClips(AnimationClip3D[] clips) => new()
    {
        Vertices = Vertices,
        Indices = Indices,
        JointNames = JointNames,
        Parents = Parents,
        InverseBindMatrices = InverseBindMatrices,
        RestPose = RestPose,
        RootTransform = RootTransform,
        Clips = clips,
        BoundsMin = BoundsMin,
        BoundsMax = BoundsMax,
        SharedTexture = SharedTexture,
        Ragdoll = Ragdoll,
        Swing = Swing,
        Sockets = Sockets,
        Props = Props,
        Cameras = Cameras,
        Effects = Effects,
    };

    public ImportedSkinnedMesh WithVertices(SkinnedVertex3D[] vertices) => new()
    {
        Vertices = vertices,
        Indices = Indices,
        JointNames = JointNames,
        Parents = Parents,
        InverseBindMatrices = InverseBindMatrices,
        RestPose = RestPose,
        RootTransform = RootTransform,
        Clips = Clips,
        BoundsMin = BoundsMin,
        BoundsMax = BoundsMax,
        SharedTexture = SharedTexture,
        Ragdoll = Ragdoll,
        Swing = Swing,
        Sockets = Sockets,
        Props = Props,
        Effects = Effects,
    };

    public ImportedSkinnedMesh With(Matrix4x4 rootTransform, Vector3 boundsMin, Vector3 boundsMax) => new()
    {
        Vertices = Vertices,
        Indices = Indices,
        JointNames = JointNames,
        Parents = Parents,
        InverseBindMatrices = InverseBindMatrices,
        RestPose = RestPose,
        RootTransform = rootTransform,
        Clips = Clips,
        BoundsMin = boundsMin,
        BoundsMax = boundsMax,
        SharedTexture = SharedTexture,
        Ragdoll = Ragdoll,
        Swing = Swing,
        Sockets = Sockets,
        Props = Props,
        Cameras = Cameras,
        Effects = Effects,
    };
}

public sealed class ImportedSceneNode
{
    public required string Name { get; init; }
    public required Matrix4x4 World { get; init; }
    // Custom properties as text (a part's roles and flags: noz_collision, noz_shot, noshot,
    // noshadow, ...), read by LevelBuilder's collection rules.
    public required IReadOnlyDictionary<string, string> Extras { get; init; }
    // World-space geometry for nodes that instance a mesh; null for other nodes (empties).
    public MeshVertex3D[]? Vertices { get; init; }
    public uint[]? Indices { get; init; }
    // Vertices whose color came from a shared texture (noz_texture).
    public int SharedTextureVertices { get; init; }
}

public static class MeshBounds
{
    public static (Vector3 Min, Vector3 Max) Of(ReadOnlySpan<Vector3> points)
    {
        if (points.Length == 0) return (Vector3.Zero, Vector3.Zero);
        var min = points[0];
        var max = points[0];
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return (min, max);
    }
}
