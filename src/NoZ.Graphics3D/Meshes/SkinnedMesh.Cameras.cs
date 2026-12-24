//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A skinned mesh's cameras (docs/MeshFormat.md, "Cameras"): named views of the mesh, each a
//  frame on a joint (or in the asset's bind space) looking along its local -Z with +Y up, with a
//  vertical field of view (degrees) and near and far planes. A first-person view model's camera
//  is where the eye is: draw the model with the inverse of the camera's frame on the eye, and its
//  projection.
//
//      camera model = Local * world[Joint]          (Joint -1: Local * RootTransform)
//      model -> eye = Invert(camera model)          (CameraView)
//      eye -> clip  = Projection(camera, aspect)    (reversed-Z, as Graphics3D.Perspective)
//
//  So a view model drawn as the eye sees it: point * Invert(CameraRestMatrix) * cameraToWorld.
//  Find a camera by name once at load (FindCamera gives an index) and use the index per frame;
//  nothing allocates.
//
//  Chunk (optional, after PROP; older files have none, older readers stop before it):
//      "CMRA" (uint FourCC), count (int), then per camera: name (string), joint (int, -1: none),
//      local (16 floats), fov (float, vertical degrees), near, far (floats)
//

using System.Numerics;

namespace NoZ;

public readonly struct SkinnedMeshCamera(string name, int joint, Matrix4x4 local, float fovY, float near, float far)
{
    public string Name { get; } = name;
    // The joint it follows (-1: none, the asset's bind space).
    public int Joint { get; } = joint;
    // Its frame relative to the joint's: it looks along -Z, +Y up.
    public Matrix4x4 Local { get; } = local;
    public float FovY { get; } = fovY;              // vertical, degrees
    public float Near { get; } = near;
    public float Far { get; } = far;

    public float FovYRadians => FovY * (MathF.PI / 180f);
}

public sealed partial class SkinnedMesh
{
    public const int MaxCameras = 64;
    private const uint CamerasTag = 0x41524D43;     // "CMRA" little-endian

    public SkinnedMeshCamera[] Cameras { get; private set; } = [];

    // The camera's index, or -1. Load time: compares strings; keep the index.
    public int FindCamera(string name)
    {
        for (var i = 0; i < Cameras.Length; i++)
            if (Cameras[i].Name == name)
                return i;
        return -1;
    }

    // The camera's model-space frame in a pose (world: ComputeWorld's joint matrices).
    public Matrix4x4 CameraMatrix(int camera, ReadOnlySpan<Matrix4x4> world)
    {
        var c = Cameras[camera];
        return c.Joint < 0 ? c.Local * RootTransform : c.Local * world[c.Joint];
    }

    // The same at rest (the rest pose's joint matrices worked out along the parents).
    public Matrix4x4 CameraRestMatrix(int camera)
    {
        var c = Cameras[camera];
        if (c.Joint < 0) return c.Local * RootTransform;
        var m = c.Local;
        for (var j = c.Joint; j >= 0; j = Parents[j])
            m *= RestPose[j].ToMatrix();
        return m * RootTransform;
    }

    // Model space to the camera's eye space (it looks along -Z): the inverse of its frame.
    public static Matrix4x4 CameraView(in Matrix4x4 cameraMatrix) =>
        Matrix4x4.Invert(cameraMatrix, out var view) ? view : Matrix4x4.Identity;

    // The camera's lens at an aspect (width over height): reversed-Z, as Graphics3D.Perspective.
    public static Matrix4x4 Projection(in SkinnedMeshCamera camera, float aspect) =>
        Graphics3D.Perspective(camera.FovYRadians, aspect, camera.Near, camera.Far);

    private static void WriteCameras(BinaryWriter writer, IReadOnlyList<SkinnedMeshCamera> cameras, int jointCount)
    {
        if (cameras.Count > MaxCameras)
            throw new InvalidDataException($"A skinned mesh can have {MaxCameras} cameras, not {cameras.Count}.");
        writer.Write(CamerasTag);
        writer.Write(cameras.Count);
        foreach (var camera in cameras)
        {
            if (camera.Joint < -1 || camera.Joint >= jointCount)
                throw new InvalidDataException($"Camera '{camera.Name}' is on joint {camera.Joint}; the skeleton has {jointCount}.");
            writer.Write(camera.Name ?? "");
            writer.Write(camera.Joint);
            Write(writer, camera.Local);
            writer.Write(camera.FovY);
            writer.Write(camera.Near);
            writer.Write(camera.Far);
        }
    }

    // After the tag.
    private static SkinnedMeshCamera[] ReadCameras(BinaryReader reader, int jointCount)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxCameras)
            throw new InvalidDataException($"Invalid camera count: {count}.");
        var cameras = new SkinnedMeshCamera[count];
        for (var i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            var joint = reader.ReadInt32();
            if (joint < -1 || joint >= jointCount)
                throw new InvalidDataException($"Camera '{name}' is on joint {joint}; the skeleton has {jointCount}.");
            var local = ReadMatrix(reader);
            var fov = reader.ReadSingle();
            var near = reader.ReadSingle();
            var far = reader.ReadSingle();
            if (!(fov > 0f && fov < 180f) || !(near > 0f) || !(far > near))
                throw new InvalidDataException($"Camera '{name}' has an invalid lens (fov {fov}, near {near}, far {far}).");
            cameras[i] = new SkinnedMeshCamera(name, joint, local, fov, near, far);
        }
        return cameras;
    }
}
