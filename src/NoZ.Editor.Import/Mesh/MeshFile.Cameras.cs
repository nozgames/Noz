//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh's cameras (docs/MeshFormat.md, "Cameras"): named views of the mesh, each a frame in
//  model space (or on a bone) in the socket notation, looking along its local -Z with +Y up, with
//  a vertical field of view and near and far planes. What a first-person view model is drawn
//  from: the game draws the arms from the camera's frame, the editor shows the mesh through it.
//
//      cameras {
//          camera rifle fov=54 { position 0.0254 0.0236 -0.0138; rotation -3.3975 -176.4741 0 }
//          camera shotgun fov=40 near=0.01 far=10 { position ...; rotation ... }
//      }
//
//  fov is the vertical angle in degrees (default 54), near and far are metres (defaults 0.01 and
//  10), bone= puts it on a bone like a socket. Rotation is degrees about X, then Y, then Z (the
//  socket's, Blender's XYZ Euler). A variant inherits its parent's cameras and can't have its own.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshCamera
{
    public const float DefaultFovY = 54f;
    public const float DefaultNear = 0.01f;
    public const float DefaultFar = 10f;
    public const float MinFovY = 1f;
    public const float MaxFovY = 170f;

    public string Name = "";
    // The bone it is on (null: model space at rest), as a socket's.
    public string? Bone;
    public Vector3 Position;
    public Vector3 Rotation;                // degrees about X, then Y, then Z
    public float FovY = DefaultFovY;        // vertical, degrees
    public float Near = DefaultNear;
    public float Far = DefaultFar;
    // The file it is written in when not the mesh's own (a variant's cameras are its parent's).
    public string? File;
    public int Line;
    public int Column;

    // Its frame relative to its bone's (or the model's): the rotation, then the position.
    public Matrix4x4 Local => Matrix4x4.CreateFromQuaternion(MeshImporter.SocketRotation(Rotation)) * Matrix4x4.CreateTranslation(Position);

    public MeshCamera Clone() => (MeshCamera)MemberwiseClone();
}

public sealed partial class MeshFile
{
    public List<MeshCamera> Cameras = [];

    public MeshCamera? FindCamera(string name) => Cameras.Find(c => c.Name == name);

    private void ReadCameras(KdlNode node)
    {
        foreach (var c in node.Children ?? [])
        {
            if (c.Name != "camera")
            {
                Warn(c, $"`{c.Name}` in cameras is ignored (expected `camera name fov=54 {{ position x y z; rotation x y z }}`)");
                continue;
            }
            var camera = new MeshCamera
            {
                Name = c.GetString(0),
                Bone = c.Prop("bone")?.AsString(),
                FovY = c.PropFloat("fov", MeshCamera.DefaultFovY),
                Near = c.PropFloat("near", MeshCamera.DefaultNear),
                Far = c.PropFloat("far", MeshCamera.DefaultFar),
                Line = c.Line,
                Column = c.Column,
            };
            foreach (var prop in c.Props)
                if (prop.Name is not ("bone" or "fov" or "near" or "far"))
                    Warn(c, $"camera property `{prop.Name}` is ignored (expected fov, near, far or bone)");
            if (!(camera.FovY >= MeshCamera.MinFovY && camera.FovY <= MeshCamera.MaxFovY))
                throw c.Error($"camera `{camera.Name}`: fov is the vertical angle in degrees, {MeshCamera.MinFovY}..{MeshCamera.MaxFovY}");
            if (!(camera.Near > 0f) || !(camera.Far > camera.Near) || !float.IsFinite(camera.Far))
                throw c.Error($"camera `{camera.Name}`: near must be above 0 and far beyond near");
            if (c.Child("position") is { } position)
            {
                if (position.ArgCount != 3) throw position.Error("a camera position is `position x y z`");
                camera.Position = new Vector3(position.GetFloat(0), position.GetFloat(1), position.GetFloat(2));
            }
            if (c.Child("rotation") is { } rotation)
            {
                if (rotation.ArgCount != 3) throw rotation.Error("a camera rotation is `rotation x y z` in degrees");
                camera.Rotation = new Vector3(rotation.GetFloat(0), rotation.GetFloat(1), rotation.GetFloat(2));
            }
            Cameras.Add(camera);
        }
    }

    // A name given twice, or a bone named on a mesh without bones; a rigged mesh's unknown bone is
    // its rig's error (RigImporter.BuildCameras).
    private void ValidateCameras()
    {
        if (Parent != null) return;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var camera in Cameras)
        {
            if (!names.Add(camera.Name))
                Warn(camera.Line, camera.Column, $"camera `{camera.Name}` is named twice");
            if (camera.Bone != null && Bones.Count == 0)
                Warn(camera.Line, camera.Column, $"camera `{camera.Name}` names bone `{camera.Bone}` but the mesh has no bones; it is in model space");
        }
    }

    private void WriteCameras(KdlDocument document)
    {
        if (Parent != null || Cameras.Count == 0) return;
        var cameras = document.Add(new KdlNode("cameras") { Children = [] });
        foreach (var camera in Cameras)
            cameras.AddChild(WriteCamera(camera));
    }

    public static KdlNode WriteCamera(MeshCamera camera)
    {
        var c = new KdlNode("camera", KdlValue.FromString(camera.Name)) { InlineChildren = true };
        if (camera.Bone != null) c.SetProp("bone", camera.Bone);
        c.SetProp("fov", Number(camera.FovY));
        if (camera.Near != MeshCamera.DefaultNear) c.SetProp("near", Number(camera.Near));
        if (camera.Far != MeshCamera.DefaultFar) c.SetProp("far", Number(camera.Far));
        c.AddChild(new KdlNode("position", Number(camera.Position.X), Number(camera.Position.Y), Number(camera.Position.Z)));
        if (camera.Rotation != Vector3.Zero)
            c.AddChild(new KdlNode("rotation", Number(camera.Rotation.X), Number(camera.Rotation.Y), Number(camera.Rotation.Z)));
        return c;
    }
}
