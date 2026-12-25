//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's controls (View3D, every 3D document editor): named actions, each bound to
//  input codes with exact modifiers (KeyBinding: the key or button, Ctrl, Alt, Shift). The
//  editor reads actions, never keys, so a control scheme is a table. Two schemes differ only in
//  navigation (the editing keys below are Blender's in both); the one in use is the saved setting
//  Editor3DViewSettings.Navigation (`view_3d navigation unreal|blender`), switched by the
//  "Navigation: Unreal" / "Navigation: Blender" commands or `view3d navigation <scheme>`
//  (SetNavigation; Sync applies a setting loaded or changed elsewhere):
//
//    Unreal (ApplyUnreal, the default; Unreal Editor's viewport navigation, perspective views)
//      Look        hold the right button: the mouse turns the camera about the eye (FPS look,
//                  OrbitView.LookBy, Unity's 0.003 radians a point: 0.115 degrees a pixel at
//                  150 %); while held the fly keys fly (Unity's flythrough: 9 m/s times the
//                  camera speed, below a level's size times the frame's radius over 5 m, 1.8x a
//                  second held, Shift 5x, a 0.4 s glide to rest once let go) and the wheel sets
//                  the camera speed (Unity's 0.01..2, shown in the view). A right click (released
//                  without moving) is a click: a modal tool's (the knife's cancel,
//                  OrbitView.TakeClick), not a look.
//      Pan         middle drag, Alt + middle drag (what is under the mouse stays under it)
//      Orbit       Alt + left drag, about the orbit point (turntable at the look's angle a
//                  pixel, Unity's Alt + left orbit)
//      Zoom        Alt + right drag (dolly toward the orbit point); the wheel moves the eye
//                  forward and back and never sticks at the point: reached, it is carried ahead
//                  (WheelThroughTarget, OrbitView.WheelZoom)
//    Blender (ApplyBlender; Blender 4/5's 3D viewport keymap)
//      Orbit       middle drag, Alt + left drag (Emulate 3 Button Mouse)
//      Pan         Shift + middle drag, Alt + Shift + left drag
//      Zoom        Ctrl + middle drag, Ctrl + Alt + left drag, the wheel (dolly toward the orbit
//                  point, stopping at OrbitView.MinDistance)
//      Fly         the fly keys while the middle button is held (the mouse goes on orbiting);
//                  the orbit turns Blender's 0.4 degrees a pixel over the display scale, the fly
//                  is the Unreal scheme's (Unity's)
//
//  Both: Home frames all, F (and numpad .) the selection, the numpad views with Auto Perspective
//  (orthographic, and perspective again on the first orbit or look). Key actions become the
//  editor's Commands (their shortcuts are the bindings); drag actions (Orbit, Pan, Zoom, Look)
//  start on a button binding; Zoom also reads an axis binding (the wheel). Plain left drag is
//  always box select (or a brush), never the camera.
//
//  Selection (Blender's 3D View and Mesh keymaps): Select (a click: the nearest element under the
//  cursor) and SelectExtend (Shift: toggle, or make active), SelectBox / SelectBoxExtend /
//  SelectBoxSubtract (a left drag: Blender's default Select Box tool, new / Shift add / Ctrl
//  subtract), SelectAll (A), SelectLinked (Ctrl+A: first the patch of the selection's colour, again
//  every island the selection touches, Blender's
//  Ctrl+L), DeselectAll (Alt+A), InvertSelection (Ctrl+I), and the mesh select
//  modes (1 / 2 / 3; with Shift added to or taken from the others). Hide (H: the selection),
//  HideUnselected (Shift+H), Reveal (Alt+H: everything, selected). Redo also on Blender's
//  Ctrl+Shift+Z (the editor's Ctrl+Z / Ctrl+Y stay).
//
//  Transform (View3D.Transform.cs, Blender's keys): Grab (G), Rotate (R), Scale (S) start one,
//  and pressed during one switch to that mode. While one runs, keys and buttons go through the
//  modal actions (ModalMatches: a binding's key with the modifiers it names held, others
//  ignored; IsHeld for a held one): TransformConfirm (left button, Enter, Space),
//  TransformCancel (right button, Escape), TransformAxisX/Y/Z (X, Y, Z: lock to the axis, with
//  Shift the plane across it; again: the other orientation; a third time: free) and TransformSnap (Ctrl held: snap to increments; on the mesh editor's G, onto the
//  vertex under the cursor). Typed values' keys (digits, period,
//  minus, Backspace) are fixed. ToggleOrientation (L) cycles what X / Y / Z lock to: the world's
//  axes, the selection's own, its normal (Global / Local / Normal, Editor3DViewSettings.Orientation),
//  before a transform and during one (the lock in force switches in place); a mode without the
//  one chosen falls back (IView3DTransformTarget.HasLocalFrames, HasNormalFrames).
//  ToggleProportional (W; Blender's O) turns proportional editing on and off (Editor3DViewSettings.Proportional),
//  before a transform and during one, where the editor's mode has it
//  (IView3DTransformTarget.HasProportional: the mesh editor's 1 / 2 / 3); during a transform the
//  wheel (up: larger), BrushSmaller / BrushLarger ([ / ]) and Page Down / Page Up change its size.
//
//  Mesh operators (MeshOps, MeshEditor.Ops.cs; Blender's keys, one direct key per job, no
//  menus): Delete (X, Delete), Dissolve (Shift+X, Ctrl+X), Quads (Alt+J, Blender's Tris to Quads), Thin (Shift+J), ThinBorder (Ctrl+J), MergeCenter (M), MergeFirst
//  (Shift+M), MergeByDistance (Alt+M), RotateEdge (Ctrl+E), MakeFace (Shift+F: F is FrameSelected), MarkSharp
//  (Shift+E: Blender's Mark Sharp, there in the Ctrl+E menu; Shift+E is Blender's crease key, the
//  nearest familiar spot); inert outside the select modes (paint, weight paint, Animate, Ragdoll,
//  View, a transform or the knife: Shift+F does nothing there, F still frames). (No merge key of
//  its own for a grab: Ctrl held during the mesh editor's G snaps onto a vertex, and every
//  confirmed G / R / S auto merges.)
//
//  UV paint (the mesh editor's paint mode, MeshEditor.Paint.cs): PaintMode (4) enters it;
//  in it the left button raises the tones (Paint), Ctrl lowers them (PaintLower, Blender's
//  brush invert), Shift smooths (PaintSmooth), S samples the gradient and tone under the cursor
//  (PaintSampleKey, Blender's sample key; S scales nothing while painting); PaintFill (Shift+K,
//  the add-on's) fills; BrushSmaller / BrushLarger ([ / ]) change the radius
//  by a tenth; BrushRadiusControl / BrushStrengthControl (B / Shift+B, Blender's F / Shift+F)
//  set the radius / strength with the mouse (MeshBrushControl.cs); PaintMask (M, Merge's
//  key in the select modes, taken by the paint modes before the commands) turns the selection
//  mask on and off (the brushes paint only the selected faces; weight paint too).
//
//  Weight paint (a rigged mesh's, MeshEditor.Weight.cs): WeightMode (5) enters it; in it
//  Paint draws the active bone's weight, PaintSmooth smooths it, PaintSample (Ctrl+click) picks
//  a bone (the one under the cursor, else the strongest on the mesh there) and samples its weight;
//  BrushSmaller / BrushLarger and B / Shift+B as in UV paint; WeightStretch (T) shows the stretch overlay,
//  MarkerNext / MarkerPrevious (Up / Down) hold the clip shown at its next / previous marker.
//
//  View mode (the mesh editor's, MeshEditor.View.cs): ViewMode (the grave / tilde key, left
//  of 1) shows the model as it is, without the edit overlay; pressed again it goes back to the
//  mode it came from (1 to 7 leave it for theirs).
//
//  Ragdoll mode (a rigged mesh's, MeshEditor.Ragdoll.cs): RagdollMode (7) enters it; in it
//  AddObject (Shift+A) adds a body on the selected bone, Delete (X, Delete) deletes the selected
//  body, Scale (S) scales its radius.
//
//  Pose view (a rigged mesh playing or holding a clip, MeshEditor.Anim.cs; View, UV and
//  weight paint): PosePlay (Space) plays and pauses, PoseRest (Escape) goes back to the rest pose.
//  Knife (the mesh editor's modal cut tool, MeshEditor.Knife.cs; Blender's): Knife (K)
//  starts it; while it runs (View3D.Modal.cs: navigation still works) KnifeCut (left click) places
//  a point at the marker, KnifeConfirm (Enter, Space) applies, KnifeCancel (Escape, right click)
//  changes nothing, KnifeUndo (Backspace, Ctrl+Z) takes the last point back; exact modifiers
//  (Matches).
//
//  Fly: while the view's fly drag is held (one started on the Fly binding, its button with exactly
//  its modifiers: Unreal's plain right button, the look, not Alt + right's dolly; Blender's plain
//  middle, the orbit, not Shift + middle's pan; OrbitView.IsFlyDrag), FlyForward / FlyBack / FlyLeft / FlyRight / FlyUp / FlyDown (W S A D E Q)
//  move the eye and the orbit point together, FlyFast (Shift) faster, and the wheel sets the fly
//  speed instead of zooming (OrbitView.Fly; in Blender's from the first fly key on). The fly keys
//  are the view's while the button is held (consumed before the editor's own keys and commands
//  see them: no S scale, A select all, Shift+D or E fires), the editor's again once they are let
//  go.
//
//  Grid: ToggleGrid (Ctrl+', the 2D workspace's grid key, which a 3D editor's command takes over
//  while it is open: CommandManager) shows or hides the view's floor grid, as the toolbar's grid
//  button (View3D.GridToolbarItem).
//
//  Axes: what the X / Y / Z keys mean (Axis): the engine's own, X right, Y up, Z toward the
//  front view's eye, under both schemes, as the grid and the navigation gizmo colour them.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum View3DAction
{
    Orbit,              // drag
    Pan,                // drag
    Zoom,               // drag (up zooms in) or axis (the wheel)
    FrameAll,
    FrameSelected,      // the selection, or all without one (a view without selection: all)
    ViewFront,
    ViewBack,
    ViewRight,
    ViewLeft,
    ViewTop,
    ViewBottom,
    ToggleOrthographic,
    ToggleEditMode,
    ToggleWireframe,    // Wireframe shading, and back to the shading before it
    ToggleXRay,         // the shown shading's X-ray (View3D.XRay.cs)
    ToggleGrid,         // the view's floor grid shown or hidden (View3D.ShowGrid)
    Select,             // click
    SelectExtend,       // click
    SelectBox,          // drag
    SelectBoxExtend,    // drag
    SelectBoxSubtract,  // drag
    SelectAll,
    SelectLinked,       // the selection's colour joined to it, again every island it touches (Blender's Select Linked)
    SelectLoop,         // the selected edges on along their loops, a face's row of quads
    SelectRing,         // ... over the quads to their opposite sides; the row across
    DeselectAll,
    InvertSelection,
    SelectVertexMode,
    SelectEdgeMode,
    SelectFaceMode,
    ToggleVertexMode,   // the mode on top of the others, or off (never the last)
    ToggleEdgeMode,
    ToggleFaceMode,
    Hide,               // the selection hidden
    HideUnselected,     // everything else hidden
    Reveal,             // everything hidden shown, selected
    Redo,               // Blender's Ctrl+Shift+Z (the editor's own Ctrl+Y stays)
    Grab,               // a transform (View3D.Transform.cs); during one, its mode
    Rotate,
    Scale,
    TransformConfirm,   // modal (during a transform)
    TransformCancel,
    TransformAxisX,
    TransformAxisY,
    TransformAxisZ,
    TransformSnap,      // held
    ToggleOrientation,  // X / Y / Z: Global, Local, Normal in turn (also during a transform)
    ToggleProportional, // proportional editing on / off (also during a transform)
    Delete,             // mesh operators (MeshOps): by the select mode
    Dissolve,
    Quads,              // the selected faces' triangles to quads, or all
    Thin,               // rows of quads out of the selected faces
    ThinBorder,         // ... the points of open edges too
    MergeCenter,
    MergeFirst,
    MergeByDistance,    // the selected vertices on one spot joined (MeshWeld)
    RotateEdge,
    MakeFace,
    MarkSharp,          // the selected edges sharp, or cleared when all of them are
    NamePlane,          // the selected faces a new plane (MeshPlanes)
    JoinPlane,          // ... or the active face's
    PaintMode,          // UV paint mode (the mesh editor; 1 / 2 / 3 go back to selecting)
    WeightMode,         // weight paint mode (a rigged mesh; 1 / 2 / 3 / 4 leave it)
    ViewMode,           // View mode (the mesh editor): the model as it is; again: back to the mode before
    Paint,              // drag: UV paint raises the tones, weight paint draws the weight
    PaintLower,         // drag: UV paint lowers the tones
    PaintSmooth,        // drag: smooth
    PaintSample,        // click: weight paint's bone and weight under the cursor
    PaintSampleKey,     // key: UV paint's gradient and tone under the cursor
    PaintFill,          // the selected faces (none: every face shown) on the chosen gradient at Position
    PaintMask,          // UV and weight paint: the selection mask on / off (MeshEditor.PaintMask.cs)
    BrushSmaller,
    BrushLarger,
    BrushRadiusControl,   // the brush's radius with the mouse (Blender's F)
    BrushStrengthControl, // the brush's strength with the mouse (Blender's Shift+F)
    PosePlay,           // pose view (a rigged mesh's clip): play / pause
    PoseRest,           // pose view: back to the rest pose (editing)
    Knife,              // the knife (the mesh editor's modal cut tool, MeshEditor.Knife.cs)
    KnifeCut,           // modal: a cut point at the marker
    KnifeConfirm,       // modal: apply the cuts
    KnifeCancel,        // modal: change nothing
    KnifeUndo,          // modal: the last point off
    Duplicate,          // objects (the level editor): copies, straight into a move
    AddObject,          // the add browser at the mouse
    CopyObjects,        // the selection as text on the clipboard
    PasteObjects,       // at the point under the mouse
    PasteInPlace,
    GroupObjects,
    RenameObject,
    AnimateMode,        // Animate mode (the mesh editor, a rigged mesh): additive edits on a clip
    AnimateCompare,     // Animate: the edits on / off in the view (the generated clip alone)
    FrameNext,          // Animate: one frame on / back
    FramePrevious,
    EditNext,           // Animate: the next / previous frame with an edit
    EditPrevious,
    ZeroRotation,       // Animate: a "no change" rotation / translation key at the frame; at the
    ZeroTranslation,    // Bind Pose: a prop's, socket's or effect's offset rotation / position to 0 0 0
    CopyEdits,          // Animate: the selected bone's edit track (none selected: every bone's) copied
    PasteEdits,         // Animate: pasted onto the same-named bones of the clip shown
    RagdollMode,        // Ragdoll mode (the mesh editor, a rigged mesh): the bodies and joints
    RagdollReplay,      // Ragdoll's impact test: the last shots again from the same pose
    RagdollSlowMotion,  // Ragdoll's impact test: 0.25x time, or back
    WeightStretch,      // weight paint: the stretch overlay on / off (MeshEditor.Stretch.cs)
    MarkerNext,         // weight paint: the clip shown held at its next / previous marker
    MarkerPrevious,
    Fly,                // the drag the fly keys fly in, button and exact modifiers (Unreal: right; Blender: middle)
    FlyForward,         // held while flying: along the view
    FlyBack,
    FlyLeft,            // across it
    FlyRight,
    FlyUp,              // along the view's up
    FlyDown,
    FlyFast,            // held: faster
    ViewCamera,         // look through the editor's active camera (View3D.Lens.cs), and back
    Look,               // drag: the camera turns about the eye (Unreal's right button)
    Count
}

public static class View3DControls
{
    private static readonly List<KeyBinding>[] _bindings = CreateTable();

    public const string UnrealScheme = "unreal";
    public const string BlenderScheme = "blender";

    public static string Scheme { get; private set; } = "";
    // Changes with every Clear and Bind: what was worked out from the table (tooltips) is stale.
    public static int Revision { get; private set; }
    // The wheel moves the eye forward and carries the orbit point ahead once it gets there
    // (Unreal's, OrbitView.WheelZoom); off: Blender's dolly toward the point (OrbitView.Dolly).
    public static bool WheelThroughTarget { get; set; }
    // Editor3DViewSettings.NavigationRevision the table was last applied for (-1: never).
    private static int _appliedRevision = -1;
    // What the X, Y and Z keys (and the transform's header) mean: the engine's axes (Y up).
    private static readonly Vector3[] _axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
    public static Vector3 Axis(int index) => _axes[index];
    // A named view (numpad 1/3/7) turns the view orthographic and orbiting away from it turns it
    // perspective again (Blender's Preferences > Navigation > Auto Perspective, on by default).
    public static bool AutoPerspective { get; set; }

    static View3DControls() => Sync();

    // The saved scheme (Editor3DViewSettings.Navigation) applied, when it was set or loaded since
    // the table was last applied for it (a test's ApplyBlender stays until the setting changes).
    public static void Sync()
    {
        if (_appliedRevision == Editor3DViewSettings.NavigationRevision) return;
        _appliedRevision = Editor3DViewSettings.NavigationRevision;
        Apply(Editor3DViewSettings.Navigation);
    }

    public static void Apply(View3DNavigation navigation)
    {
        if (navigation == View3DNavigation.Blender) ApplyBlender();
        else ApplyUnreal();
    }

    // The scheme chosen (a command, `view3d navigation`): saved with the editor's settings and
    // applied now.
    public static void SetNavigation(View3DNavigation navigation)
    {
        Editor3DViewSettings.Navigation = navigation;
        _appliedRevision = Editor3DViewSettings.NavigationRevision;
        Apply(navigation);
    }

    public static View3DNavigation Navigation => Scheme == BlenderScheme ? View3DNavigation.Blender : View3DNavigation.Unreal;

    private static List<KeyBinding>[] CreateTable()
    {
        var table = new List<KeyBinding>[(int)View3DAction.Count];
        for (var i = 0; i < table.Length; i++) table[i] = [];
        return table;
    }

    public static IReadOnlyList<KeyBinding> Bindings(View3DAction action) => _bindings[(int)action];

    public static void Clear()
    {
        foreach (var list in _bindings) list.Clear();
        Scheme = "";
        Revision++;
        WheelThroughTarget = false;
        _axes[0] = Vector3.UnitX;
        _axes[1] = Vector3.UnitY;
        _axes[2] = Vector3.UnitZ;
        AutoPerspective = false;
    }

    public static void Bind(View3DAction action, InputCode code, bool ctrl = false, bool alt = false, bool shift = false)
    {
        _bindings[(int)action].Add(new KeyBinding(code, ctrl, alt, shift));
        Revision++;
    }

    // Blender 4/5's navigation (the 3D viewport keymap): the middle button orbits, Shift pans,
    // Ctrl zooms, the wheel dollies; fly on the middle button.
    public static void ApplyBlender()
    {
        Clear();
        Scheme = BlenderScheme;
        Bind(View3DAction.Orbit, InputCode.MouseMiddle);
        Bind(View3DAction.Pan, InputCode.MouseMiddle, shift: true);
        Bind(View3DAction.Zoom, InputCode.MouseMiddle, ctrl: true);
        Bind(View3DAction.Zoom, InputCode.MouseScrollY);
        // Blender's "Emulate 3 Button Mouse" preference: Alt + left stands for the middle button.
        Bind(View3DAction.Orbit, InputCode.MouseLeft, alt: true);
        Bind(View3DAction.Pan, InputCode.MouseLeft, alt: true, shift: true);
        Bind(View3DAction.Zoom, InputCode.MouseLeft, ctrl: true, alt: true);
        // Unity's flythrough keys, on the middle button (Unity's is the right one, which Blender
        // leaves to menus and cancelling).
        Bind(View3DAction.Fly, InputCode.MouseMiddle);
        BindEditing();
    }

    // Unreal Editor's viewport navigation (perspective): hold the right button to look about the
    // eye and fly with the fly keys (the wheel then sets the speed), middle drag pans, Alt + left
    // orbits about the orbit point, Alt + right dollies, the wheel moves forward and back through
    // the orbit point. Plain left stays box select (Unreal's left drag moves the camera; editing
    // needs it here).
    public static void ApplyUnreal()
    {
        Clear();
        Scheme = UnrealScheme;
        WheelThroughTarget = true;
        Bind(View3DAction.Look, InputCode.MouseRight);
        Bind(View3DAction.Fly, InputCode.MouseRight);
        Bind(View3DAction.Pan, InputCode.MouseMiddle);
        Bind(View3DAction.Pan, InputCode.MouseMiddle, alt: true);
        Bind(View3DAction.Orbit, InputCode.MouseLeft, alt: true);
        Bind(View3DAction.Zoom, InputCode.MouseRight, alt: true);
        Bind(View3DAction.Zoom, InputCode.MouseScrollY);
        BindEditing();
    }

    // What both schemes share: the frame and view keys and every editing key (Blender's), and
    // the fly keys.
    private static void BindEditing()
    {
        AutoPerspective = true;
        Bind(View3DAction.FrameAll, InputCode.KeyHome);
        // Frame Selected (Blender's View Selected): the selection, or all without one. F, the 2D
        // workspace's frame key, and Blender's numpad period; Make Face is Shift+F.
        Bind(View3DAction.FrameSelected, InputCode.KeyF);
        Bind(View3DAction.FrameSelected, InputCode.KeyNumpadPeriod);
        Bind(View3DAction.ViewFront, InputCode.KeyNumpad1);
        Bind(View3DAction.ViewBack, InputCode.KeyNumpad1, ctrl: true);
        Bind(View3DAction.ViewRight, InputCode.KeyNumpad3);
        Bind(View3DAction.ViewLeft, InputCode.KeyNumpad3, ctrl: true);
        Bind(View3DAction.ViewTop, InputCode.KeyNumpad7);
        Bind(View3DAction.ViewBottom, InputCode.KeyNumpad7, ctrl: true);
        Bind(View3DAction.ToggleOrthographic, InputCode.KeyNumpad5);
        Bind(View3DAction.ViewCamera, InputCode.KeyNumpad0);
        Bind(View3DAction.ToggleEditMode, InputCode.KeyTab);
        Bind(View3DAction.ToggleWireframe, InputCode.KeyZ, shift: true);
        Bind(View3DAction.ToggleXRay, InputCode.KeyZ, alt: true);
        // The grid: Ctrl+', the 2D workspace's own grid key (Blender has none; its overlay menu).
        Bind(View3DAction.ToggleGrid, InputCode.KeyQuote, ctrl: true);
        Bind(View3DAction.Select, InputCode.MouseLeft);
        Bind(View3DAction.SelectExtend, InputCode.MouseLeft, shift: true);
        Bind(View3DAction.SelectBox, InputCode.MouseLeft);
        Bind(View3DAction.SelectBoxExtend, InputCode.MouseLeft, shift: true);
        Bind(View3DAction.SelectBoxSubtract, InputCode.MouseLeft, ctrl: true);
        Bind(View3DAction.SelectAll, InputCode.KeyA);
        // Blender's Select Linked is Ctrl+L; here Ctrl+A, beside A (the left hand's cluster).
        Bind(View3DAction.SelectLinked, InputCode.KeyA, ctrl: true);
        Bind(View3DAction.SelectLoop, InputCode.KeyL, shift: true);
        Bind(View3DAction.SelectRing, InputCode.KeyL, alt: true);
        Bind(View3DAction.DeselectAll, InputCode.KeyA, alt: true);
        Bind(View3DAction.InvertSelection, InputCode.KeyI, ctrl: true);
        Bind(View3DAction.SelectVertexMode, InputCode.Key1);
        Bind(View3DAction.SelectEdgeMode, InputCode.Key2);
        Bind(View3DAction.SelectFaceMode, InputCode.Key3);
        Bind(View3DAction.ToggleVertexMode, InputCode.Key1, shift: true);
        Bind(View3DAction.ToggleEdgeMode, InputCode.Key2, shift: true);
        Bind(View3DAction.ToggleFaceMode, InputCode.Key3, shift: true);
        Bind(View3DAction.Hide, InputCode.KeyH);
        Bind(View3DAction.HideUnselected, InputCode.KeyH, shift: true);
        Bind(View3DAction.Reveal, InputCode.KeyH, alt: true);
        Bind(View3DAction.Redo, InputCode.KeyZ, ctrl: true, shift: true);
        Bind(View3DAction.Grab, InputCode.KeyG);
        Bind(View3DAction.Rotate, InputCode.KeyR);
        Bind(View3DAction.Scale, InputCode.KeyS);
        // Blender's Transform Modal Map.
        Bind(View3DAction.TransformConfirm, InputCode.MouseLeft);
        Bind(View3DAction.TransformConfirm, InputCode.KeyEnter);
        Bind(View3DAction.TransformConfirm, InputCode.KeySpace);
        Bind(View3DAction.TransformCancel, InputCode.MouseRight);
        Bind(View3DAction.TransformCancel, InputCode.KeyEscape);
        Bind(View3DAction.TransformAxisX, InputCode.KeyX);
        Bind(View3DAction.TransformAxisY, InputCode.KeyY);
        Bind(View3DAction.TransformAxisZ, InputCode.KeyZ);
        Bind(View3DAction.TransformSnap, InputCode.KeyLeftCtrl);
        // Local / Global axes: L (Blender cycles them on a second X / Y / Z press; here the
        // same key again frees the axis, so the orientation has a key of its own).
        Bind(View3DAction.ToggleOrientation, InputCode.KeyL);
        // Proportional editing: W (Blender's O; W alone, the fly keys are W only while flying);
        // during a transform the wheel, [ / ] and Page Up / Page Down change its size.
        Bind(View3DAction.ToggleProportional, InputCode.KeyW);
        // Mesh operators, one direct key each (no menus): X / Delete delete, Shift+X (and
        // Blender's Ctrl+X) dissolve, Alt+J triangles to quads, Shift+J / Ctrl+J rows out, M / Shift+M / Alt+M merge at the centre / the first selected / by distance,
        // Ctrl+E rotate edge, Shift+F make face (F frames the selection), Shift+E mark / clear sharp.
        Bind(View3DAction.Delete, InputCode.KeyX);
        Bind(View3DAction.Delete, InputCode.KeyDelete);
        Bind(View3DAction.Dissolve, InputCode.KeyX, shift: true);
        Bind(View3DAction.Dissolve, InputCode.KeyX, ctrl: true);
        Bind(View3DAction.Quads, InputCode.KeyJ, alt: true);
        Bind(View3DAction.Thin, InputCode.KeyJ, shift: true);
        Bind(View3DAction.ThinBorder, InputCode.KeyJ, ctrl: true);
        Bind(View3DAction.MergeCenter, InputCode.KeyM);
        Bind(View3DAction.MergeFirst, InputCode.KeyM, shift: true);
        Bind(View3DAction.MergeByDistance, InputCode.KeyM, alt: true);
        Bind(View3DAction.RotateEdge, InputCode.KeyE, ctrl: true);
        Bind(View3DAction.MakeFace, InputCode.KeyF, shift: true);
        Bind(View3DAction.MarkSharp, InputCode.KeyE, shift: true);
        Bind(View3DAction.NamePlane, InputCode.KeyP);
        Bind(View3DAction.JoinPlane, InputCode.KeyP, shift: true);
        Bind(View3DAction.PaintMode, InputCode.Key4);
        Bind(View3DAction.WeightMode, InputCode.Key5);
        // The key left of 1 (grave / tilde): View mode, and back.
        Bind(View3DAction.ViewMode, InputCode.KeyTilde);
        Bind(View3DAction.Paint, InputCode.MouseLeft);
        Bind(View3DAction.PaintSmooth, InputCode.MouseLeft, shift: true);
        Bind(View3DAction.PaintLower, InputCode.MouseLeft, ctrl: true);
        Bind(View3DAction.PaintSample, InputCode.MouseLeft, ctrl: true);
        Bind(View3DAction.PaintSampleKey, InputCode.KeyS);
        Bind(View3DAction.PaintFill, InputCode.KeyK, shift: true);
        // M: the paint modes' selection mask (Merge's key, inert while painting; taken there first).
        Bind(View3DAction.PaintMask, InputCode.KeyM);
        Bind(View3DAction.BrushSmaller, InputCode.KeyLeftBracket);
        Bind(View3DAction.BrushLarger, InputCode.KeyRightBracket);
        // B / Shift+B: Blender's F / Shift+F radial control (F frames here), UV and weight paint.
        Bind(View3DAction.BrushRadiusControl, InputCode.KeyB);
        Bind(View3DAction.BrushStrengthControl, InputCode.KeyB, shift: true);
        // Pose view (MeshEditor.Anim.cs): Space plays / pauses (Blender's animation
        // playback key; it confirms a transform only while one runs, and pose view has none),
        // Escape returns to rest.
        Bind(View3DAction.PosePlay, InputCode.KeySpace);
        Bind(View3DAction.PoseRest, InputCode.KeyEscape);
        // Blender's knife (K) and its modal map: left click cuts, Enter / Space confirm, Escape /
        // right click cancel; Backspace or Ctrl+Z takes the last point back.
        Bind(View3DAction.Knife, InputCode.KeyK);
        Bind(View3DAction.KnifeCut, InputCode.MouseLeft);
        Bind(View3DAction.KnifeConfirm, InputCode.KeyEnter);
        Bind(View3DAction.KnifeConfirm, InputCode.KeySpace);
        Bind(View3DAction.KnifeCancel, InputCode.KeyEscape);
        Bind(View3DAction.KnifeCancel, InputCode.MouseRight);
        Bind(View3DAction.KnifeUndo, InputCode.KeyBackspace);
        Bind(View3DAction.KnifeUndo, InputCode.KeyZ, ctrl: true);
        // Object mode (the level editor): Shift+D duplicate and move (Ctrl+D as the 2D editors'),
        // Shift+A add, Ctrl+C / Ctrl+V copy and paste (Ctrl+Shift+V in place), Ctrl+G group, F2
        // rename; X / Delete delete (Delete above), H / Shift+H / Alt+H hide (above).
        Bind(View3DAction.Duplicate, InputCode.KeyD, shift: true);
        Bind(View3DAction.Duplicate, InputCode.KeyD, ctrl: true);
        Bind(View3DAction.AddObject, InputCode.KeyA, shift: true);
        Bind(View3DAction.CopyObjects, InputCode.KeyC, ctrl: true);
        Bind(View3DAction.PasteObjects, InputCode.KeyV, ctrl: true);
        Bind(View3DAction.PasteInPlace, InputCode.KeyV, ctrl: true, shift: true);
        Bind(View3DAction.GroupObjects, InputCode.KeyG, ctrl: true);
        Bind(View3DAction.RenameObject, InputCode.KeyF2);
        // Animate mode (MeshEditor.AnimEdit.cs): 6 after the other modes; C compares the
        // clip with and without its edits; Left / Right step a frame and Up / Down jump to the
        // next / previous edit (Blender's timeline keys); Alt+R / Alt+G key "no change" on a clip
        // and at the Bind Pose put the selected prop, socket or effect back on its bind (its
        // rotation / offset 0 0 0; Blender's clear rotation / location; MeshEditor.RigKeys.cs);
        // G / R, Space and X / Delete are the keys above.
        Bind(View3DAction.AnimateMode, InputCode.Key6);
        Bind(View3DAction.AnimateCompare, InputCode.KeyC);
        Bind(View3DAction.FrameNext, InputCode.KeyRight);
        Bind(View3DAction.FramePrevious, InputCode.KeyLeft);
        Bind(View3DAction.EditNext, InputCode.KeyUp);
        Bind(View3DAction.EditPrevious, InputCode.KeyDown);
        Bind(View3DAction.ZeroRotation, InputCode.KeyR, alt: true);
        Bind(View3DAction.ZeroTranslation, InputCode.KeyG, alt: true);
        // Ctrl+C / Ctrl+V copy a bone's edits (none selected: every bone's) and paste them onto
        // the same bones of the clip shown (MeshEditor.AnimCopy.cs).
        Bind(View3DAction.CopyEdits, InputCode.KeyC, ctrl: true);
        Bind(View3DAction.PasteEdits, InputCode.KeyV, ctrl: true);
        // Ragdoll mode (MeshEditor.Ragdoll.cs): 7 after Animate; Shift+A (AddObject) adds a
        // body on the selected bone, X / Delete (Delete) deletes the selected body, S scales its
        // radius (the transform's Scale). Its impact test: Space arms / resets, P replays the
        // last shots, T toggles slow motion.
        Bind(View3DAction.RagdollMode, InputCode.Key7);
        Bind(View3DAction.RagdollReplay, InputCode.KeyP);
        Bind(View3DAction.RagdollSlowMotion, InputCode.KeyT);
        // Weight paint (MeshEditor.Stretch.cs): T the stretch overlay (Ragdoll's T is its
        // own mode's), Up / Down hold the clip at its next / previous marker (Animate's Up / Down
        // jump between its edits the same way).
        Bind(View3DAction.WeightStretch, InputCode.KeyT);
        Bind(View3DAction.MarkerNext, InputCode.KeyUp);
        Bind(View3DAction.MarkerPrevious, InputCode.KeyDown);
        // The fly keys (Unity's and Unreal's), on the scheme's Fly button.
        Bind(View3DAction.FlyForward, InputCode.KeyW);
        Bind(View3DAction.FlyBack, InputCode.KeyS);
        Bind(View3DAction.FlyLeft, InputCode.KeyA);
        Bind(View3DAction.FlyRight, InputCode.KeyD);
        Bind(View3DAction.FlyUp, InputCode.KeyE);
        Bind(View3DAction.FlyDown, InputCode.KeyQ);
        Bind(View3DAction.FlyFast, InputCode.KeyLeftShift);
    }

    private static readonly View3DAction[] FlyKeys =
    [
        View3DAction.FlyForward, View3DAction.FlyBack, View3DAction.FlyLeft, View3DAction.FlyRight,
        View3DAction.FlyUp, View3DAction.FlyDown,
    ];

    // A view drag on this button flies with the fly keys.
    public static bool IsFlyButton(InputCode button)
    {
        if (button == InputCode.None) return false;
        foreach (var binding in _bindings[(int)View3DAction.Fly])
            if (binding.Key == button) return true;
        return false;
    }

    // The fly keys held (whatever the modifiers: Shift is FlyFast): x right, y up, z forward.
    public static Vector3 FlyMove()
    {
        static float Held(View3DAction action)
        {
            foreach (var binding in _bindings[(int)action])
                if (binding.Key.IsKeyboard() && Input.IsButtonDownRaw(binding.Key)) return 1f;
            return 0f;
        }
        return new Vector3(Held(View3DAction.FlyRight) - Held(View3DAction.FlyLeft), Held(View3DAction.FlyUp) - Held(View3DAction.FlyDown),
            Held(View3DAction.FlyForward) - Held(View3DAction.FlyBack));
    }

    // The fly keys held are the view's: consumed, so no command or editor key sees them until
    // they are let go.
    public static void ConsumeFlyKeys()
    {
        foreach (var action in FlyKeys)
            foreach (var binding in _bindings[(int)action])
                if (binding.Key.IsKeyboard() && Input.IsButtonDownRaw(binding.Key)) Input.ConsumeButton(binding.Key);
    }

    // A drag action's mouse bindings in words, for tooltips ("Alt+Right drag, wheel"): its first
    // button binding (an alternative, Blender's Alt + left emulation, left out) and the wheel;
    // empty without either.
    public static string DescribeMouse(View3DAction action)
    {
        string? drag = null;
        var wheel = false;
        foreach (var binding in _bindings[(int)action])
        {
            if (binding.Key.IsAxis()) wheel |= binding.Key == InputCode.MouseScrollY;
            else if (drag == null && binding.Key.IsMouse()) drag = Modifiers(binding) + ButtonName(binding.Key) + " drag";
        }
        if (drag != null && wheel) return drag + ", wheel";
        return drag ?? (wheel ? "wheel" : "");
    }

    // An action's first mouse button binding in words ("Right", "Shift+Middle"), or empty.
    public static string DescribeButton(View3DAction action)
    {
        foreach (var binding in _bindings[(int)action])
            if (binding.Key.IsMouse() && !binding.Key.IsAxis()) return Modifiers(binding) + ButtonName(binding.Key);
        return "";
    }

    private static string Modifiers(KeyBinding binding) =>
        (binding.Ctrl ? "Ctrl+" : "") + (binding.Alt ? "Alt+" : "") + (binding.Shift ? "Shift+" : "");

    private static string ButtonName(InputCode code) => code switch
    {
        InputCode.MouseLeft => "Left",
        InputCode.MouseRight => "Right",
        InputCode.MouseMiddle => "Middle",
        _ => code.ToString(),
    };

    // The key bindings of an action, as Command shortcuts (null: none).
    public static KeyBinding[]? Shortcuts(View3DAction action)
    {
        var keys = new List<KeyBinding>();
        foreach (var binding in _bindings[(int)action])
            if (binding.Key.IsKeyboard()) keys.Add(binding);
        return keys.Count > 0 ? [.. keys] : null;
    }

    // A key action pressed this frame with exactly its modifiers (an editor that takes a key only
    // in some state, rather than as a command that always would): the key is consumed.
    public static bool WasKeyPressed(View3DAction action) => WasKeyPressed(action, repeat: false);

    // repeat: the key held down repeats it too (the keyboard's repeat: stepping frames).
    public static bool WasKeyPressed(View3DAction action, bool repeat)
    {
        foreach (var binding in _bindings[(int)action])
        {
            if (!binding.Key.IsKeyboard() || !ModifiersMatch(binding) || !Input.WasButtonPressed(binding.Key, repeat, InputScope.All)) continue;
            Input.ConsumeButton(binding.Key);
            return true;
        }
        return false;
    }

    // A mouse action's button (and exactly its modifiers) pressed this frame, as
    // WasDragStarted; for a click action, whether this press is it.
    public static bool WasPressed(View3DAction action, out InputCode button) => WasDragStarted(action, out button);

    // A drag action's button pressed this frame with exactly its modifiers: the button to follow.
    public static bool WasDragStarted(View3DAction action, out InputCode button)
    {
        foreach (var binding in _bindings[(int)action])
        {
            if (!binding.Key.IsMouse() || binding.Key.IsAxis()) continue;
            if (!ModifiersMatch(binding) || !Input.WasButtonPressed(binding.Key, InputScope.All)) continue;
            button = binding.Key;
            return true;
        }
        button = InputCode.None;
        return false;
    }

    // The sum of an action's axis bindings (with exactly their modifiers) this frame.
    public static float Axis(View3DAction action)
    {
        var value = 0f;
        foreach (var binding in _bindings[(int)action])
            if (binding.Key.IsAxis() && ModifiersMatch(binding))
                value += Input.GetAxis(binding.Key);
        return value;
    }

    // A modal action (during a transform) for a key or button pressed: the binding's key with
    // the modifiers it names held, others ignored (so Ctrl held to snap doesn't stop X).
    public static bool ModalMatches(View3DAction action, InputCode code)
    {
        foreach (var binding in _bindings[(int)action])
            if (binding.Key == code && ModifiersHeld(binding)) return true;
        return false;
    }

    // A key or button pressed with exactly an action binding's modifiers (a modal tool's keys:
    // Ctrl+Z is not Ctrl+Shift+Z).
    public static bool Matches(View3DAction action, InputCode code)
    {
        foreach (var binding in _bindings[(int)action])
            if (binding.Key == code && ModifiersMatch(binding)) return true;
        return false;
    }

    // A held action (a modifier: snap): its key, either side's, is down.
    public static bool IsHeld(View3DAction action)
    {
        foreach (var binding in _bindings[(int)action])
            if (Input.IsButtonDownRaw(binding.Key) || (Twin(binding.Key) is var twin && twin != InputCode.None && Input.IsButtonDownRaw(twin)))
                return true;
        return false;
    }

    private static InputCode Twin(InputCode code) => code switch
    {
        InputCode.KeyLeftShift => InputCode.KeyRightShift,
        InputCode.KeyRightShift => InputCode.KeyLeftShift,
        InputCode.KeyLeftCtrl => InputCode.KeyRightCtrl,
        InputCode.KeyRightCtrl => InputCode.KeyLeftCtrl,
        InputCode.KeyLeftAlt => InputCode.KeyRightAlt,
        InputCode.KeyRightAlt => InputCode.KeyLeftAlt,
        _ => InputCode.None,
    };

    private static bool ModifiersHeld(KeyBinding binding) =>
        (!binding.Ctrl || Input.IsCtrlDown(InputScope.All)) &&
        (!binding.Alt || Input.IsAltDown(InputScope.All)) &&
        (!binding.Shift || Input.IsShiftDown(InputScope.All));

    private static bool ModifiersMatch(KeyBinding binding) =>
        binding.Ctrl == Input.IsCtrlDown(InputScope.All) &&
        binding.Alt == Input.IsAltDown(InputScope.All) &&
        binding.Shift == Input.IsShiftDown(InputScope.All);
}
