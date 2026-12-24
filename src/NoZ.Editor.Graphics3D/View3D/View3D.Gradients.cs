//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Gradient shading: a mesh's faces take their colours from the palette's gradients, dark to light,
//  each corner at its own tone. Off (the toolbar's Gradient Shading button, GradientsToolbarItem),
//  Material Preview shows every face at its gradient's middle (tone 0.5): the flat colours, to see
//  the mesh without the shading painted on it. The light stays. Nothing of the mesh changes: DrawMaterial binds the palette texture's flat twin
//  (MeshPreviewRenderer.GetFlatTexture), so whatever is drawn through the view follows, props, a
//  kit's parts, the camera inset and the editors behind a nested one (View3D.Nested.cs: in the top
//  view's choice); thumbnails and the paint panel's gradients bind their own and never do.
//
//  A view has it when its editor asks (View3DOptions.Gradients: the .mesh editor; a level's pieces
//  have the palette baked into their vertex colours). The choice is one for all of them, kept in the
//  user's settings (Editor3DViewSettings.GradientShading). The button is greyed out, and a press
//  does nothing, where the choice doesn't show: in Solid and Wireframe, and in the paint modes
//  (KeepGradients, MeshPaintViewButtons), which show the gradients whatever it is.
//

namespace NoZ.Editor.Graphics3D;

public sealed partial class View3D
{
    // The editor's mode shows the gradients whatever the choice (UV paint, weight paint).
    public bool KeepGradients { get; set; }

    // Material Preview shows the flat colours (as a backdrop: the top view's, set by BeginBackdrop).
    public bool FlatColors => _backdropFlat ?? (Options.Gradients && !KeepGradients && !Editor3DViewSettings.GradientShading);

    // The button is live: the choice shows in what the view draws.
    public bool GradientsAvailable => Options.Gradients && !KeepGradients && Shading == View3DShading.Material;

    // False where the button isn't live (the choice stays as it is).
    public bool SetGradients(bool on)
    {
        if (!GradientsAvailable) return false;
        Editor3DViewSettings.GradientShading = on;
        return true;
    }

    public bool ToggleGradients() => SetGradients(!Editor3DViewSettings.GradientShading);

    // The button's state, for `view3d expect gradients` and `state`.
    private string GradientsName => !GradientsAvailable ? "disabled" : Editor3DViewSettings.GradientShading ? "on" : "off";

    // `view3d info`'s words.
    private string GradientsText()
    {
        if (!Options.Gradients) return "gradients not offered";
        var text = $"gradients {(Editor3DViewSettings.GradientShading ? "on" : "off")}";
        if (KeepGradients) return text + " (this mode shows them), button greyed out";
        return GradientsAvailable ? text : text + " (Material Preview's), button greyed out";
    }

    private string? GradientsVerb(string name, string[] args)
    {
        if (args.Length < 3)
        {
            Log.Info($"{name}: {GradientsText()}");
            return null;
        }
        bool? done = args[2] switch
        {
            "toggle" => ToggleGradients(),
            "on" or "1" => SetGradients(true),
            "off" or "0" => SetGradients(false),
            _ => null,
        };
        if (done == null) return $"{name}: gradients [on|off|toggle]";
        return done.Value ? null : $"{name}: gradients refused: {GradientsText()}";
    }
}
