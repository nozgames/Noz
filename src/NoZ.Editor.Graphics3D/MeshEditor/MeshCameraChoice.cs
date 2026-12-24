//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which of a mesh's cameras the mesh editor looks through (MeshEditor.Cameras.cs): one
//  active camera at a time, like radio buttons, or none (no inset, no camera view). The row's
//  toggle makes its camera active, or none when it already is; the toolbar's camera button
//  turns the inset on for the last active camera (the first one when none was, or it is gone)
//  and off again; numpad 0 with none active makes that same camera active. A camera removed or
//  renamed away stops being active.
//

namespace NoZ.Editor.Graphics3D;

public sealed class MeshCameraChoice
{
    public string? Active { get; private set; }
    public string? Last { get; private set; }

    // The active camera, or null: Active itself only while the mesh still has it.
    public void Keep(MeshFile mesh)
    {
        if (Active != null && mesh.FindCamera(Active) == null) Active = null;
    }

    // One camera active (null: none); false when the mesh has no camera of that name.
    public bool Set(MeshFile mesh, string? name)
    {
        if (name != null && mesh.FindCamera(name) == null) return false;
        Active = name;
        if (name != null) Last = name;
        return true;
    }

    // A row's toggle: its camera active, or none when it was.
    public void Flip(MeshFile mesh, string name) => Set(mesh, Active == name ? null : name);

    // The camera the toolbar and numpad 0 bring back: the last active one, else the first.
    public string? Resume(MeshFile mesh) =>
        Last != null && mesh.FindCamera(Last) != null ? Last : mesh.Cameras.Count > 0 ? mesh.Cameras[0].Name : null;

    // The toolbar's button: none active brings the last back; one active turns it off.
    public void Toggle(MeshFile mesh) => Set(mesh, Active != null ? null : Resume(mesh));

    // Numpad 0: the camera to look through (making Resume's active when none is), or null.
    public string? ForView(MeshFile mesh)
    {
        Keep(mesh);
        if (Active == null) Set(mesh, Resume(mesh));
        return Active;
    }

    // From the editor's memory of a document.
    public void Restore(string? active, string? last)
    {
        Active = active;
        Last = last ?? active;
    }
}
