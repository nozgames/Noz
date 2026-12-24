//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh's cameras (docs/MeshFormat.md, "Cameras"): the `cameras` block writes back byte for
//  byte (near/far only when not the defaults, rotation only when turned); bad lenses and names
//  given twice are reported; a variant inherits its parent's; an import writes the CMRA chunk and
//  the runtime finds a camera by name and gives its frame (on a bone: where the pose puts it) and
//  lens; assets without the chunk load as before. The arms' block reproduces the game's view
//  model (ViewModelMotion.PoseMatrix with the solved aim, mirrored here): the inverse of the
//  camera's rest frame is the arms' local matrix, its projection the game's lens. The active
//  camera is a radio (MeshCameraChoice), and at rest G / R move and turn a camera as a socket.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshCameraTests
{
    private static readonly MeshPalette Palette = RigTests.Palette;

    private const string Cameras = """
        cameras {
            camera eye bone=arm fov=40 { position 0 0.25 0.1; rotation 0 90 0 }
            camera wide fov=70 near=0.05 far=200 { position 0 1.6 2 }
        }

        """;

    // The socket tests' fixture with the cameras where the writer puts them (after the rig).
    private static string Rigged => MeshSocketTests.Rigged.Replace("\r\n", "\n").Replace("\nvertices {", "\n" + Cameras + "vertices {").ReplaceLineEndings("\n");

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_camera_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")));
        return path;
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    private static ImportedSkinnedMesh Import(string text, out List<MeshDiagnostic> diagnostics)
    {
        var folder = NewFolder();
        Write(folder, "turn.anim", """
            version 1
            anim fps=10 end=2
            bone root {
                r 0 0 90 0
                t 0 0 0.5 0
            }

            """);
        var mesh = MeshFile.Load(Write(folder, "camera.mesh", text));
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, Palette, "camera", 10, diagnostics);
    }

    private static SkinnedMesh Asset(ImportedSkinnedMesh imported, bool cameras = true)
    {
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture,
            imported.Ragdoll, imported.Sockets, imported.Props, cameras ? imported.Cameras : null);
        stream.Position = 0;
        return SkinnedMesh.Read(stream, "camera");
    }

    [Fact]
    public void CamerasRoundTrip()
    {
        var mesh = MeshFile.Parse(Rigged, "camera.mesh");
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(Rigged, mesh.Write());
        Assert.Equal(2, mesh.Cameras.Count);
        var eye = mesh.FindCamera("eye")!;
        Assert.Equal("arm", eye.Bone);
        Assert.Equal(40f, eye.FovY);
        Assert.Equal(MeshCamera.DefaultNear, eye.Near);
        Assert.Equal(MeshCamera.DefaultFar, eye.Far);
        Assert.Equal(new Vector3(0, 0.25f, 0.1f), eye.Position);
        Assert.Equal(new Vector3(0, 90, 0), eye.Rotation);
        var wide = mesh.FindCamera("wide")!;
        Assert.Null(wide.Bone);
        Assert.Equal((70f, 0.05f, 200f), (wide.FovY, wide.Near, wide.Far));
        Assert.Equal(Vector3.Zero, wide.Rotation);
        Assert.Null(mesh.FindCamera("none"));

        // A mesh without bones has cameras too; fov is always written.
        var plain = MeshFile.Parse("version 1\ncameras {\n    camera view fov=54 { position 0 0 0 }\n}\n", "plain.mesh");
        Assert.Empty(plain.Diagnostics);
        Assert.Single(plain.Cameras);
        Assert.Contains("camera view fov=54 { position 0 0 0 }", plain.Write());
    }

    [Fact]
    public void BadCamerasAreReported()
    {
        var twice = MeshFile.Parse(Rigged.Replace("camera wide", "camera eye"), "camera.mesh");
        Assert.Contains(twice.Diagnostics, d => d.Message.Contains("eye") && d.Message.Contains("twice"));
        Assert.ThrowsAny<Exception>(() => MeshFile.Parse(Rigged.Replace("fov=70", "fov=0"), "camera.mesh"));
        Assert.ThrowsAny<Exception>(() => MeshFile.Parse(Rigged.Replace("near=0.05 far=200", "near=2 far=1"), "camera.mesh"));
        // As a socket's: an unknown bone fails the import.
        var unknown = Assert.Throws<InvalidDataException>(() => Import(Rigged.Replace("bone=arm fov=40", "bone=leg fov=40"), out _));
        Assert.Contains("leg", unknown.Message);
    }

    [Fact]
    public void AVariantInheritsItsParentsCameras()
    {
        var folder = NewFolder();
        Write(folder, "turn.anim", "version 1\nanim fps=10 end=2\nbone root {\n    r 0 0 90 0\n}\n");
        Write(folder, "parent.mesh", Rigged);
        var variant = MeshFile.Resolve(MeshFile.Load(Write(folder, "variant.mesh", """
            version 1
            parent "parent.mesh"
            palette palette
            vertices {
                v -0.2 0 0 { w root 1 }
                v 0.2 0 0 { w root 1 }
                v 0 1 0 { w arm 1 }
            }
            faces {
                f 0 1 2 gradient=skin
            }

            """)));
        Assert.Empty(variant.Diagnostics);
        Assert.Equal(["eye", "wide"], variant.Cameras.Select(c => c.Name));
        Assert.DoesNotContain("cameras", variant.Own().Write());
        Assert.NotNull(MeshRestEdit.CameraRefusal(variant, "eye"));
    }

    [Fact]
    public void ImportWritesTheCameraChunkAndTheRuntimeFindsIt()
    {
        var imported = Import(Rigged, out var diagnostics);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("camera"));
        Assert.Equal(2, imported.Cameras.Length);
        // No camera geometry (4 vertices, 2 triangles).
        Assert.Equal(4, imported.Vertices.Length);

        var asset = Asset(imported);
        var eye = asset.FindCamera("eye");
        var wide = asset.FindCamera("wide");
        Assert.Equal(0, eye);
        Assert.Equal(1, wide);
        Assert.Equal(-1, asset.FindCamera("none"));
        Assert.Equal(Array.IndexOf(asset.JointNames, "arm"), asset.Cameras[eye].Joint);
        Assert.Equal(-1, asset.Cameras[wide].Joint);
        Assert.Equal((40f, 0.01f, 10f), (asset.Cameras[eye].FovY, asset.Cameras[eye].Near, asset.Cameras[eye].Far));
        Assert.Equal((70f, 0.05f, 200f), (asset.Cameras[wide].FovY, asset.Cameras[wide].Near, asset.Cameras[wide].Far));

        // At rest: the arm's head is (0, 1, 0), its Y along the model's +X, its Z the model's Z;
        // the eye sits 0.25 along the arm and 0.1 to its side, turned 90 degrees about the arm's Y.
        var rest = asset.CameraRestMatrix(eye);
        Near(new Vector3(0.25f, 1f, 0.1f), rest.Translation);
        Near(new Vector3(0, 1.6f, 2), asset.CameraRestMatrix(wide).Translation);
        var mesh = MeshFile.Parse(Rigged, "camera.mesh");
        Near(MeshRestEdit.CameraRest(mesh, mesh.FindCamera("eye")!), rest);

        // In a pose: the root turned 90 degrees about Y and lifted 0.5 (the turn clip, held).
        var local = new JointPose[asset.JointCount];
        asset.FindClip("turn")!.Sample(0f, false, local);
        var world = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(local, world);
        var posed = asset.CameraMatrix(eye, world);
        var root = world[Array.IndexOf(asset.JointNames, "root")];
        Near(Vector3.Transform(rest.Translation, root), posed.Translation, 1e-4f);
        Near(rest * root, posed, 1e-4f);

        // The view is the frame's inverse; the lens is Graphics3D's perspective.
        Near(Matrix4x4.Identity, rest * SkinnedMesh.CameraView(rest), 1e-5f);
        Near(NoZ.Graphics3D.Perspective(40f * MathF.PI / 180f, 16f / 9f, 0.01f, 10f), SkinnedMesh.Projection(asset.Cameras[eye], 16f / 9f));

        // An asset without the chunk loads as before.
        var old = Asset(imported, cameras: false);
        Assert.Empty(old.Cameras);
        Assert.Equal(-1, old.FindCamera("eye"));
        Assert.Equal(imported.Sockets.Length, old.Sockets.Length);
    }

    // ---- the arms ----

    // The game's view model (src/game/client/ViewModelMotion.cs PoseMatrix, mirrored): the arms are
    // drawn at local * cameraToWorld, local = T(-pivot) RZ RY RX T(pivot + offset), the angles the
    // aim SolveAim settles on for the default parts (measured in the game), no base offset.
    private static readonly Vector3 Pivot = new(0.14f, -0.24f, -0.36f);

    private static Matrix4x4 PoseMatrix(Vector3 angles)
    {
        const float d = MathF.PI / 180f;
        return Matrix4x4.CreateTranslation(-Pivot)
            * Matrix4x4.CreateRotationZ(angles.Z * d)
            * Matrix4x4.CreateRotationY(angles.Y * d)
            * Matrix4x4.CreateRotationX(angles.X * d)
            * Matrix4x4.CreateTranslation(Pivot);
    }

    // The first person's one camera in assets/viewmodel/arms.mesh, the eye every gun is seen
    // through (in its file space; arms.mesh.meta turns it 180 degrees about Y at import, yaw = 180).
    internal const string ArmsCameras = """
        cameras {
            camera eye fov=54 { position -0.02149 0.02091 0.0069; rotation -3.3975 -176.4741 0 }
        }

        """;

    [Theory]
    [InlineData("eye", 3.3975f, -3.5259f, 54f)]
    public void TheArmsCamerasAreTheGamesViewModel(string name, float pitch, float yaw, float fov)
    {
        var imported = new MeshImportOptions { Yaw = 180 }.Apply(Import(Rigged.Replace(Cameras.ReplaceLineEndings("\n"), ArmsCameras.ReplaceLineEndings("\n")), out var diagnostics));
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("camera"));
        var asset = Asset(imported);
        var camera = asset.FindCamera(name);
        Assert.True(camera >= 0);

        // The arms drawn by the camera: model -> eye is the game's local matrix.
        var local = PoseMatrix(new Vector3(pitch, yaw, 0));
        Near(local, SkinnedMesh.CameraView(asset.CameraRestMatrix(camera)), 5e-5f);

        // Any model point lands where the game puts it in view space.
        foreach (var p in new[] { new Vector3(0, 0, 0), new Vector3(0.1f, -0.2f, -0.4f), new Vector3(-0.05f, 0.1f, 0.3f) })
        {
            var turned = Vector3.Transform(p, imported.RootTransform);
            Near(Vector3.Transform(turned, local), Vector3.Transform(turned, SkinnedMesh.CameraView(asset.CameraRestMatrix(camera))), 5e-5f);
        }

        // The game's lens: Perspective(fov, aspect, 0.01, 10) (the game then squeezes its depth
        // into 0.9..1 with Graphics3D.DepthRange, which moves no pixel).
        var lens = asset.Cameras[camera];
        Assert.Equal((fov, 0.01f, 10f), (lens.FovY, lens.Near, lens.Far));
        Near(NoZ.Graphics3D.Perspective(fov * MathF.PI / 180f, 16f / 9f, 0.01f, 10f), SkinnedMesh.Projection(lens, 16f / 9f));
    }

    // ---- the editor ----

    [Fact]
    public void OneCameraIsActiveAtATime()
    {
        var mesh = MeshFile.Parse(Rigged, "camera.mesh");
        var choice = new MeshCameraChoice();
        Assert.Null(choice.Active);

        // Numpad 0 with none active: the first camera.
        Assert.Equal("eye", choice.ForView(mesh));
        Assert.Equal("eye", choice.Active);

        // A row's toggle: its camera replaces the active one; again: none.
        choice.Flip(mesh, "wide");
        Assert.Equal("wide", choice.Active);
        choice.Flip(mesh, "wide");
        Assert.Null(choice.Active);

        // The toolbar brings the last active camera back, then turns it off.
        choice.Toggle(mesh);
        Assert.Equal("wide", choice.Active);
        choice.Toggle(mesh);
        Assert.Null(choice.Active);
        Assert.Equal("wide", choice.ForView(mesh));

        // An unknown name changes nothing; a removed camera stops being active and the toolbar
        // falls back to the first.
        Assert.False(choice.Set(mesh, "none"));
        Assert.Equal("wide", choice.Active);
        var without = MeshRestEdit.RemoveCamera(mesh, "wide");
        choice.Keep(without);
        Assert.Null(choice.Active);
        choice.Toggle(without);
        Assert.Equal("eye", choice.Active);

        // No cameras: nothing to look through.
        var empty = MeshRestEdit.RemoveCamera(without, "eye");
        var none = new MeshCameraChoice();
        Assert.Null(none.ForView(empty));
        none.Toggle(empty);
        Assert.Null(none.Active);
    }

    [Fact]
    public void CamerasMoveAndTurnAtRestAsSockets()
    {
        var mesh = MeshFile.Parse(Rigged, "camera.mesh");

        // G on the model-space camera: its position moves by the drag.
        var moved = MeshRestEdit.MoveCamera(mesh, "wide", MeshRestEdit.Delta(Vector3.Zero, Quaternion.Identity, new Vector3(0.5f, 0, -1)));
        Near(new Vector3(0.5f, 1.6f, 1), moved.FindCamera("wide")!.Position);
        Assert.Equal(Vector3.Zero, moved.FindCamera("wide")!.Rotation);
        Assert.Contains("camera wide fov=70 near=0.05 far=200 { position 0.5 1.6 1 }", moved.Write());
        Assert.Equal(new Vector3(0, 1.6f, 2), mesh.FindCamera("wide")!.Position);

        // R about the camera's own eye, 90 degrees about Y: it stays put and looks along -X.
        var eye = new Vector3(0, 1.6f, 2);
        var turned = MeshRestEdit.MoveCamera(mesh, "wide", MeshRestEdit.Delta(eye, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), Vector3.Zero));
        var frame = MeshRestEdit.CameraRest(turned, turned.FindCamera("wide")!);
        Near(eye, frame.Translation, 1e-4f);
        Near(-Vector3.UnitX, Vector3.TransformNormal(-Vector3.UnitZ, frame), 1e-4f);
        Near(new Vector3(0, 90, 0), turned.FindCamera("wide")!.Rotation, 1e-3f);

        // On a bone: the drag is in model space, the stored position in the bone's frame (the arm's
        // Y is the model's +X), so a model +X drag moves it along the arm.
        var along = MeshRestEdit.MoveCamera(mesh, "eye", MeshRestEdit.Delta(Vector3.Zero, Quaternion.Identity, new Vector3(0.1f, 0, 0)));
        Near(new Vector3(0, 0.35f, 0.1f), along.FindCamera("eye")!.Position);
        Near(new Vector3(0.35f, 1f, 0.1f), MeshRestEdit.CameraRest(along, along.FindCamera("eye")!).Translation);

        // Lens, add and remove; names are unique.
        var lens = MeshRestEdit.SetCameraLens(mesh, "eye", 60, 0.02f, 50);
        Assert.Equal((60f, 0.02f, 50f), (lens.FindCamera("eye")!.FovY, lens.FindCamera("eye")!.Near, lens.FindCamera("eye")!.Far));
        Assert.Throws<RestEditException>(() => MeshRestEdit.SetCameraLens(mesh, "eye", 0, 0.01f, 10));
        Assert.Throws<RestEditException>(() => MeshRestEdit.AddCamera(mesh, "eye"));
        Assert.Equal("camera", MeshRestEdit.DefaultCameraName(mesh));
        var added = MeshRestEdit.AddCamera(mesh, "camera");
        var camera = added.FindCamera("camera")!;
        Assert.Equal((MeshCamera.DefaultFovY, Vector3.Zero, Vector3.Zero), (camera.FovY, camera.Position, camera.Rotation));
        Assert.Equal("camera2", MeshRestEdit.DefaultCameraName(added));
        Assert.Null(MeshRestEdit.RemoveCamera(added, "camera").FindCamera("camera"));
        Assert.Throws<RestEditException>(() => MeshRestEdit.RemoveCamera(mesh, "none"));
    }

    // The camera view's crosshair sits where the camera's optical axis meets the view, the 16:9
    // frame's centre, also when the view isn't 16:9 and the frame is letterboxed or pillarboxed;
    // the frame's top edge is the camera's own field of view.
    [Theory]
    [InlineData(1600f, 900f)]
    [InlineData(2000f, 600f)]
    [InlineData(800f, 1000f)]
    [InlineData(1281f, 721f)]
    public void TheCrosshairIsOnTheCamerasAxis(float width, float height)
    {
        var size = new Vector2(width, height);
        var frame = Matrix4x4.CreateFromYawPitchRoll(0.7f, -0.3f, 0f) * Matrix4x4.CreateTranslation(0.2f, 1.5f, -0.4f);
        var lens = new View3DLens("eye", frame, 54f * (MathF.PI / 180f), 0.01f, 100f);
        var viewProjection = lens.View * global::NoZ.Graphics3D.Perspective(View3D.LensViewFieldOfView(lens.FovY, size), size.X / size.Y, lens.Near, lens.Far);
        Vector2 Pixel(Vector3 world)
        {
            var clip = Vector4.Transform(new Vector4(world, 1f), viewProjection);
            return new Vector2((clip.X / clip.W + 1f) * 0.5f * size.X, (1f - clip.Y / clip.W) * 0.5f * size.Y);
        }
        var centre = View3D.LensCrosshairCentre(size);
        var box = View3D.LensFrame(size);
        Assert.Equal(box.Center, centre);
        var axis = Pixel(lens.Eye - lens.Back * 5f);
        Assert.InRange(Vector2.Distance(axis, centre), 0f, 1e-2f);
        var top = Pixel(Vector3.Transform(new Vector3(0f, 5f * MathF.Tan(lens.FovY * 0.5f), -5f), frame));
        Assert.InRange(MathF.Abs(top.Y - box.Y), 0f, 1e-2f);
        Assert.InRange(MathF.Abs(top.X - centre.X), 0f, 1e-2f);
        Assert.True(box.Width / box.Height is > View3D.LensAspect - 1e-3f and < View3D.LensAspect + 1e-3f);
        Assert.True(box.X >= 0f && box.Y >= 0f && box.Right <= size.X + 1e-3f && box.Bottom <= size.Y + 1e-3f);
    }

    // The plus: whole-unit strokes snapped within half a unit of the centre, its arms mirrored
    // about it with the gap clear, the outline around each stroke; the inset's scales with it.
    [Theory]
    [InlineData(800f, 450f, 1f)]
    [InlineData(640.5f, 359.5f, 1f)]
    [InlineData(144.25f, 81.75f, 0.5f)]
    [InlineData(240f, 135f, 0.73f)]
    public void TheCrosshairIsAPlusAboutItsCentre(float x, float y, float scale)
    {
        var centre = new Vector2(x, y);
        Span<Rect> strokes = stackalloc Rect[4];
        Span<Rect> outline = stackalloc Rect[4];
        View3D.LensCrosshair(centre, scale, strokes, outline);
        var drawn = new Vector2(strokes[0].Center.X, strokes[2].Center.Y);
        Assert.InRange(MathF.Abs(drawn.X - x), 0f, 0.5f);
        Assert.InRange(MathF.Abs(drawn.Y - y), 0f, 0.5f);
        for (var i = 0; i < 4; i++)
        {
            var s = strokes[i];
            foreach (var v in new[] { s.X, s.Y, s.Width, s.Height }) Assert.Equal(MathF.Round(v), v);
            Assert.True(s.Width >= 1f && s.Height >= 1f);
            var o = outline[i];
            Assert.True(o.X < s.X && o.Y < s.Y && o.Right > s.Right && o.Bottom > s.Bottom);
            Assert.False(s.Contains(drawn));
        }
        Assert.Equal(drawn.Y - strokes[0].Bottom, strokes[1].Y - drawn.Y, 3);
        Assert.Equal(drawn.X - strokes[2].Right, strokes[3].X - drawn.X, 3);
        Assert.Equal(strokes[0].Size, strokes[1].Size);
        Assert.Equal(strokes[2].Size, new Vector2(strokes[0].Height, strokes[0].Width));
        Assert.True(strokes[0].Height <= View3D.LensCrosshairArm * MathF.Max(scale, 1f) + 0.5f);
        Assert.Equal(1f, View3D.LensInsetCrosshairScale(1000f));
        Assert.Equal(0.5f, View3D.LensInsetCrosshairScale(50f));
        Assert.True(View3D.LensInsetCrosshairScale(200f) is > 0.5f and < 1f);
    }

    // The inset projects what the view draws through the camera, not the orbit: the shading
    // draws place a model in the view's world (Placed: model * the context frame, nested) and
    // project it with WorldViewProjection, so the inset's WorldViewProjection takes the world
    // back into the editor's own space first. Whatever the orbit, the camera sees the same.
    [Fact]
    public void TheInsetProjectsThroughTheCameraInAndOutOfContext()
    {
        var lens = new View3DLens("eye", Matrix4x4.CreateRotationY(3.1f) * Matrix4x4.CreateTranslation(-0.02f, 0.02f, 0.007f), 54f * MathF.PI / 180f, 0.01f, 10f);
        var lensViewProjection = lens.View * lens.Projection(16f / 9f);
        var model = Matrix4x4.CreateRotationX(0.4f) * Matrix4x4.CreateTranslation(0.1f, -0.3f, 0.5f);

        // At the root: the lens's own.
        Near(model * lensViewProjection, model * View3D.LensWorldViewProjection(lensViewProjection, Matrix4x4.Identity));

        // Nested in context (a prop at half size on a hand, turned and moved): placed in the
        // world, then back through the frame's inverse, the camera sees the model as at the root.
        var frame = Matrix4x4.CreateScale(0.5f) * Matrix4x4.CreateFromYawPitchRoll(0.7f, -0.2f, 0.1f) * Matrix4x4.CreateTranslation(1.5f, 0.9f, -2f);
        Assert.True(Matrix4x4.Invert(frame, out var inverse));
        Near(model * lensViewProjection, model * frame * View3D.LensWorldViewProjection(lensViewProjection, inverse), 1e-4f);
    }
}
