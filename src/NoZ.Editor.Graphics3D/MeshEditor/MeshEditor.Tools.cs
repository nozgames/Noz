//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's tools per mode, in the view's tool column (View3D.Tools.cs, Blender's T
//  panel): one lit, chosen by a click on its button (or its verb), kept per mode for every mesh
//  and across restarts in the user's settings (`view_3d tool_<kind>`; never in a .mesh or .meta).
//
//    1 / 2 / 3   `mesh_edit`: Select (the default: a click picks, a drag boxes, MeshEditor.
//                Select.cs) and Knife (a click starts a cut at the point under it and places it:
//                the knife's modal, MeshEditor.Knife.cs, then as with K; Enter cuts, Esc cancels,
//                the tool stays the Knife for the next cut; Shift / Ctrl presses still select). K
//                starts the knife with either chosen and lights Knife while it runs. G / R / S,
//                the operators and the entity handles are operators, not tools: they work with
//                either.
//    4           `mesh_paint`: Soft, Hard (the brush's falloff: drag raises, Ctrl+drag lowers),
//                Face (whole faces under the brush onto the gradient at Position) and Fill (a click
//                on a face puts its region, the faces joined to it on its gradient that the brush
//                may paint, onto the gradient at Position: MeshPaint.Region; Shift+K is still the
//                Fill action on the selection or every face shown). Shift+drag smooths and S
//                samples with every tool (smoothing under Face and Fill with the Soft or Hard
//                chosen last). Shift+B sets Strength under Soft, Position under Hard, Face and
//                Fill (MeshBrushControl.cs: the colour shown).
//    5           `mesh_weight`: Soft, Hard (the weight brush's falloff, its own: choosing UV paint's
//                never changes it). Ctrl+click samples, Shift+drag smooths, as before.
//    View, 6, 7  `mesh_view`, `mesh_animate`, `mesh_ragdoll`: Select (a click picks a kit's part,
//                a bone, a body or a bone): what they already do, so the column shows the mode.
//
//  Verbs: `view3d tool <name>`, `view3d tools`, `view3d expect tool <name>` (View3D.Tools.cs);
//  `meshpaint falloff soft|hard|face|fill` and `meshweight falloff soft|hard` choose the same.
//

namespace NoZ.Editor.Graphics3D;

internal enum MeshPaintTool { Soft, Hard, Face, Fill }

internal sealed partial class MeshEditor
{
    public const string EditToolKind = "mesh_edit";
    public const string PaintToolKind = "mesh_paint";
    public const string WeightToolKind = "mesh_weight";
    public const string ViewToolKind = "mesh_view";
    public const string AnimateToolKind = "mesh_animate";
    public const string RagdollToolKind = "mesh_ragdoll";

    public const string SelectTool = "select";
    public const string KnifeTool = "knife";

    // UV paint's tool (kept in the settings; Soft until one is chosen).
    internal static MeshPaintTool PaintTool
    {
        get => Editor3DViewSettings.GetTool(PaintToolKind)?.ToLowerInvariant() switch
        {
            "hard" => MeshPaintTool.Hard,
            "face" => MeshPaintTool.Face,
            "fill" => MeshPaintTool.Fill,
            _ => MeshPaintTool.Soft,
        };
        set
        {
            if (value is MeshPaintTool.Soft or MeshPaintTool.Hard) _smoothFalloff = value == MeshPaintTool.Hard ? MeshPaintFalloff.Hard : MeshPaintFalloff.Soft;
            Editor3DViewSettings.SetTool(PaintToolKind, value.ToString().ToLowerInvariant());
        }
    }

    // Smoothing's falloff under Face and Fill: the Soft or Hard chosen last.
    private static MeshPaintFalloff _smoothFalloff = MeshPaintFalloff.Soft;

    // The falloff UV paint's brush uses (Soft / Hard; under Face and Fill, Shift's smoothing).
    internal static MeshPaintFalloff PaintFalloff => PaintTool switch
    {
        MeshPaintTool.Soft => MeshPaintFalloff.Soft,
        MeshPaintTool.Hard => MeshPaintFalloff.Hard,
        _ => _smoothFalloff,
    };

    // Face: the left drag paints whole faces flat (Fill under the brush).
    internal static bool PaintFace => PaintTool == MeshPaintTool.Face;

    // Weight paint's falloff, its own choice (Soft until one is chosen).
    internal static MeshPaintFalloff WeightFalloff
    {
        get => string.Equals(Editor3DViewSettings.GetTool(WeightToolKind), "hard", StringComparison.OrdinalIgnoreCase) ? MeshPaintFalloff.Hard : MeshPaintFalloff.Soft;
        set => Editor3DViewSettings.SetTool(WeightToolKind, value == MeshPaintFalloff.Hard ? "hard" : "soft");
    }

    internal static string PaintToolName(MeshPaintTool tool) => tool.ToString().ToLowerInvariant();

    private View3DToolSet? _editTools, _paintTools, _weightTools, _viewTools, _animateTools, _ragdollTools;

    private void InitTools() => View.Tools = ToolsForMode;

    private View3DToolSet ToolsForMode() => CurrentMode switch
    {
        MeshEditorMode.UVPaint => _paintTools ??= new View3DToolSet
        {
            Kind = PaintToolKind,
            Tools =
            [
                new View3DTool("soft", EditorAssets.Sprites.IconBrushSoft, "Soft Brush")
                    { Hint = "Drag raises the tones, Ctrl+drag lowers, Shift+drag smooths; a soft edge. Shift+B: strength" },
                new View3DTool("hard", EditorAssets.Sprites.IconBrushHard, "Hard Brush")
                    { Hint = "Drag paints toward Position on the gradient, Strength of the way a stroke; Shift+drag smooths; a hard edge. Shift+B: the position (the colour)" },
                new View3DTool("face", EditorAssets.Sprites.IconPaintFace, "Face Paint")
                    { Hint = "Drag puts every face under the brush on the gradient at Position, flat. Shift+B: the position (the colour)" },
                new View3DTool("fill", EditorAssets.Sprites.IconFloodFill, "Fill")
                    { Hint = "Click a face: its region (the faces joined to it on its gradient) onto the gradient at Position. Shift+K fills the selection" },
            ],
            Chosen = name =>
            {
                EndStroke();
                PaintTool = name switch { "hard" => MeshPaintTool.Hard, "face" => MeshPaintTool.Face, "fill" => MeshPaintTool.Fill, _ => MeshPaintTool.Soft };
            },
        },
        MeshEditorMode.WeightPaint => _weightTools ??= new View3DToolSet
        {
            Kind = WeightToolKind,
            Tools =
            [
                new View3DTool("soft", EditorAssets.Sprites.IconBrushSoft, "Soft Brush")
                    { Hint = "Drag draws the bone's weight toward Weight, Shift+drag smooths; a soft edge" },
                new View3DTool("hard", EditorAssets.Sprites.IconBrushHard, "Hard Brush")
                    { Hint = "Drag draws the bone's weight toward Weight, Shift+drag smooths; a hard edge" },
            ],
            Chosen = _ => EndWeightStroke(),
        },
        MeshEditorMode.View => _viewTools ??= SelectOnly(ViewToolKind, "A click picks a kit's part (View shows the model as it is; nothing edits)"),
        MeshEditorMode.Animate => _animateTools ??= SelectOnly(AnimateToolKind, "A click picks a bone; G / R move and turn it on the clip"),
        MeshEditorMode.Ragdoll => _ragdollTools ??= SelectOnly(RagdollToolKind, "A click picks a body or a bone; its handles drag"),
        _ => _editTools ??= new View3DToolSet
        {
            Kind = EditToolKind,
            Tools =
            [
                new View3DTool(SelectTool, EditorAssets.Sprites.IconSelect, "Select Box")
                    { Hint = "A click picks, a drag boxes (Shift adds, Ctrl subtracts)" },
                new View3DTool(KnifeTool, EditorAssets.Sprites.IconKnife, "Knife")
                    { Key = "K", Hint = "A click starts a cut there; click more points, Enter cuts, Esc cancels" },
            ],
            Running = () => IsKnifing ? KnifeTool : null,
            // Select pressed while the knife runs: back to selecting (the cut dropped).
            Chosen = name =>
            {
                if (name == SelectTool && IsKnifing) CancelKnife("cancelled (Select chosen)");
            },
        },
    };

    private static View3DToolSet SelectOnly(string kind, string hint) => new()
    {
        Kind = kind,
        Tools = [new View3DTool(SelectTool, EditorAssets.Sprites.IconPointer, "Select") { Hint = hint }],
    };

    private bool KnifeToolChosen => _editTools?.IsActive(KnifeTool) ?? string.Equals(Editor3DViewSettings.GetTool(EditToolKind), KnifeTool, StringComparison.OrdinalIgnoreCase);

    // The Knife tool's click: the knife started with the point under the cursor as its marker,
    // so the same frame's press (the modal's, View3D.Modal.cs) places it (true: started).
    private bool BeginKnifeAt(System.Numerics.Vector2 at)
    {
        if (!BeginKnife(fromKey: false)) return false;
        SetKnifeSnap(SnapAt(at, held: false));
        return true;
    }
}
