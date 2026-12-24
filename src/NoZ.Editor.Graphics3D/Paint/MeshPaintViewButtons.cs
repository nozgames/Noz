//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The shading buttons in the mesh editor's paint modes (View3D.ShadingButtons): the same three,
//  meaning what painting needs.
//
//    Wireframe   a toggle of its own: the mesh's edges over the shaded surface (depth-tested, the
//                editor draws them, MeshEditor), never the surface replaced by the wire.
//    Solid       UV paint: the tones (each corner's position along its gradient as grey, unlit,
//                View3D.DrawTones); weight paint: the heat map on the lit grey, as before.
//    Material    UV paint: the colours, as before; weight paint: the heat map, as before.
//
//  Solid and Material stay a two-way choice (one lit); Wireframe is lit while the wire is on.
//  What a mode chooses is kept per kind in the user's settings (Editor3DViewSettings): the wire
//  (WireOver) for both, UV paint's Solid / Material too (MeshPaintShadingKind, Material until
//  chosen); weight paint holds Solid on entering as it always did. Entering holds the mode's
//  shading on the view (HoldShading) without touching the edit modes' kept choice, and leaving
//  releases it: the view shows again what it showed before. Setting the wire or the view while
//  the mode is off only changes what entering will show. While the mode is on the gradients
//  always show (View3D.KeepGradients): flat colours would hide what UV paint paints.
//

namespace NoZ.Editor.Graphics3D;

public sealed class MeshPaintViewButtons
{
    private readonly string _kind;
    // UV paint keeps its Solid / Material choice; weight paint holds Solid on entering.
    private readonly bool _keepsShading;
    private readonly string _solidTooltip;
    private readonly string _materialTooltip;
    private View3D? _view;

    public MeshPaintViewButtons(string kind, bool keepsShading, string solidTooltip, string materialTooltip)
    {
        _kind = kind;
        _keepsShading = keepsShading;
        _solidTooltip = solidTooltip;
        _materialTooltip = materialTooltip;
        Buttons = new View3DShadingButtons
        {
            IsLit = IsLit,
            Press = Press,
            Tooltip = mode => mode switch
            {
                View3DShading.Wireframe => "Wire over the surface",
                View3DShading.Solid => _solidTooltip,
                _ => _materialTooltip,
            },
        };
    }

    public static MeshPaintViewButtons UVPaint() => new(Editor3DViewSettings.MeshPaintShadingKind, keepsShading: true,
        "Tone: the position along the gradient, no colour", "Colour");

    public static MeshPaintViewButtons WeightPaint() => new(Editor3DViewSettings.MeshWeightShadingKind, keepsShading: false,
        "Solid: the heat map on the lit grey", "Material Preview: the heat map");

    public View3DShadingButtons Buttons { get; }
    public bool Active => _view != null;

    public bool Wire
    {
        get => Editor3DViewSettings.GetWireOver(_kind);
        set => Editor3DViewSettings.SetWireOver(_kind, value);
    }

    // The shading entering shows (UV paint's kept choice, weight paint's Solid).
    public View3DShading KeptShading => _keepsShading
        ? Editor3DViewSettings.GetShading(_kind, View3DShading.Material) is View3DShading.Solid ? View3DShading.Solid : View3DShading.Material
        : View3DShading.Solid;

    // The shading the mode shows: the view's while on, else what entering will show.
    public View3DShading Shown => _view?.Shading ?? KeptShading;

    public void Enter(View3D view)
    {
        _view = view;
        view.HoldShading(KeptShading);
        view.ShadingButtons = Buttons;
        view.KeepGradients = true;
    }

    public void Leave()
    {
        if (_view == null) return;
        _view.ReleaseShading();
        if (ReferenceEquals(_view.ShadingButtons, Buttons))
        {
            _view.ShadingButtons = null;
            _view.KeepGradients = false;
        }
        _view = null;
    }

    public bool IsLit(View3DShading mode) => mode == View3DShading.Wireframe ? Wire : Shown == mode;

    public void Press(View3DShading mode)
    {
        if (mode == View3DShading.Wireframe)
        {
            Wire = !Wire;
            return;
        }
        SetShading(mode);
    }

    // Solid or Material: shown at once while the mode is on (held, the kept choice untouched), and
    // kept for UV paint.
    public void SetShading(View3DShading mode)
    {
        if (mode == View3DShading.Wireframe) return;
        if (_keepsShading) Editor3DViewSettings.SetShading(_kind, mode);
        _view?.HoldShading(mode);
    }
}
