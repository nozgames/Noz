//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The palette's shine in the mesh view: Material Preview draws the highlight the game does
//  (engine Materials3D, graphics3d README "Materials"), under Studio's own light, from the palette
//  as it is being edited (MeshPaletteDocument's `shine` lines, unsaved ones too), so a value
//  dragged shows at once and the highlight moves over the facets as the view orbits.
//
//    which meshes  the ones the game draws with it: Mesh.Shines, which the import stamps on the
//                  asset from `[mesh] shine` in the .meta and the editors set on what they draw
//                  from the same key (MeshDocument.Shines). There is no list here.
//    the point     as the game's, one for a whole gun: its middle (ShineAt), so every facet is one
//                  tone; the props a gun holds take the gun's.
//    the toggle    the toolbar's Shine button (ShineToolbarItem), on by default, one choice for every
//                  mesh view, kept in the user's settings (Editor3DViewSettings.Shine). Greyed
//                  out where it shows nothing: Solid, Wireframe, a mesh that doesn't shine (its
//                  tooltip says so).
//
//  A view has it when its editor asks (View3DOptions.Shine: the .mesh editor). Thumbnails and
//  pictures never do.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed partial class View3D
{
    // The palette the meshes shown are painted with (null: none, no shine).
    public Func<MeshPaletteDocument?>? ShinePalette { get; set; }

    // Something the editor shows takes the shine (Mesh.Shines).
    public bool HasShine { get; set; }

    // The one point the shining meshes drawn next take their view from, in model space; null:
    // each its own middle.
    public Vector3? ShineAt { get; set; }

    public bool ShowsShine => Options.Shine && Editor3DViewSettings.Shine;

    // The button is live: the choice shows in what the view draws.
    public bool ShineAvailable => Options.Shine && HasShine && Shading == View3DShading.Material;

    // False where the button isn't live (the choice stays as it is).
    public bool SetShine(bool on)
    {
        if (!ShineAvailable) return false;
        Editor3DViewSettings.Shine = on;
        return true;
    }

    public bool ToggleShine() => SetShine(!Editor3DViewSettings.Shine);

    public View3DToolbarItem ShineToolbarItem => _shineItem ??= new(WidgetIds.ShineToggle, EditorAssets.Sprites.IconShine, "Shine")
    {
        OnPress = () => ToggleShine(),
        IsSelected = () => HasShine && ShowsShine,
        IsEnabled = () => ShineAvailable,
        TooltipNow = () => HasShine ? "Show / hide the shine of the palette's colours" : "This mesh doesn't shine in the game",
    };
    private View3DToolbarItem? _shineItem;

    private string ShineName => !ShineAvailable ? "disabled" : Editor3DViewSettings.Shine ? "on" : "off";

    private string ShineText() => !Options.Shine ? "shine not offered"
        : $"shine {(Editor3DViewSettings.Shine ? "on" : "off")}{(!HasShine ? " (nothing here shines), button greyed out" : ShineAvailable ? "" : " (Material Preview's), button greyed out")}";

    private string? ShineVerb(string name, string[] args)
    {
        if (args.Length < 3)
        {
            Log.Info($"{name}: {ShineText()}");
            return null;
        }
        bool? done = args[2] switch
        {
            "toggle" => ToggleShine(),
            "on" or "1" => SetShine(true),
            "off" or "0" => SetShine(false),
            _ => null,
        };
        if (done == null) return $"{name}: shine [on|off|toggle]";
        return done.Value ? null : $"{name}: shine refused: {ShineText()}";
    }

    // Studio's constants with the palette's materials as they are now; without them (the toggle
    // off, no palette) as StudioConstants made them.
    private void AddShine(ref Environment3DConstants constants)
    {
        if (!ShowsShine || !HasShine || ShinePalette?.Invoke() is not { } palette) return;
        SyncShine(palette);
        Materials3D.WriteConstants(ref constants);
    }

    // The engine's slots are the palette's lines, set again when a line changed.
    private static MeshPaletteDocument? _shineOf;
    private static int _shineRevision;

    internal static void SyncShine(MeshPaletteDocument palette)
    {
        Materials3D.Shine = 1f;
        if (ReferenceEquals(_shineOf, palette) && _shineRevision == palette.ShineRevision) return;
        _shineOf = palette;
        _shineRevision = palette.ShineRevision;
        Materials3D.Load(palette.ShineChunk());
    }

    // The preview shader's draw with the shine asked for (Shapes3D.Mesh's, no light of its own:
    // the shader's default).
    private void DrawShining(Mesh mesh, in Matrix4x4 model, float gloss)
    {
        if (mesh.Indices.Length == 0 || !Matrix4x4.Invert(model, out var inverse)) return;
        Graphics.SetDrawParameters(new TexturedLit3DParams
        {
            Lit = new Lit3DParams { NormalToWorld = Matrix4x4.Transpose(inverse), Model = model, Surface = new Vector4(0f, 0f, gloss, 0f) },
            Shine = new Vector4(Vector3.Transform(ShineAt ?? mesh.BoundsCenter, model), 1f),
        });
        Graphics.SetViewProjection(model * WorldViewProjection);
        Graphics.SetMesh(mesh.RenderMesh);
        Graphics.DrawElements(mesh.Indices.Length);
    }
}
