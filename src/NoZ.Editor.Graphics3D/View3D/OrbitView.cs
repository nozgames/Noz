//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The orbit camera of View3D (every 3D document editor's view). The view always has one orbit
//  point (Target), at the centre of the view, Distance in front of the eye, and only explicit
//  actions move it: Frame / FrameSphere (and so View3D's Frame Selected) set it, a pan moves it
//  across the view, a fly carries it with the eye, a look swings it round the eye, and the
//  Unreal wheel carries it ahead once the eye reaches it. Orbiting and the dolly never move it.
//  Its controls come from View3DControls (the editor reads actions, not keys; the scheme is
//  Unreal's or Blender's): the Orbit drag turns the view about the target; with panZoom the Pan
//  drag moves the target across the view (Pan: what was under the mouse stays under it), the
//  Zoom drag dollies the eye along the line to the target (Dolly: Blender's zoom without Zoom to
//  Mouse Position; the distance changes, the lens never does, what is framed stays in the
//  centre), the Look drag turns the camera about the eye (LookBy, Unreal's right button), and the
//  Zoom axis (the wheel) is WheelZoom: Blender's dolly, or with the scheme's WheelThroughTarget
//  (Unreal's) a step forward that never sticks (below). Yaw and pitch are shared by every 3D
//  view (Editor3DViewSettings); the projection is the view's own and not saved: a view starts in
//  perspective. With the scheme's Auto Perspective (on in both) a named view (front, side,
//  top...) turns orthographic and orbiting or looking away from it turns perspective again;
//  ToggleOrthographic (numpad 5) switches by hand and stays. The pitch goes all the way to
//  straight down or up (+-pi/2, the named top and bottom views) in an orbit, so the first pixel
//  of an orbit from a top view turns a pixel's worth (Up stays defined there: it follows the yaw);
//  a look stops LookMaxPitch short of it, as a first-person camera does.
//
//  Look (Unreal's right button held): Unity's SceneViewMotion turn, UnityRadiansPerPoint (0.003
//  radians, 0.172 degrees) per GUI point times LookSensitivity (the saved `view_3d
//  look_sensitivity`, default 1), over the display's scale (PixelScale): LookRadiansPerPixel, 0.115
//  degrees a pixel at 150 %. A raw mouse count in relative mode is RawCountPixels (one) of a
//  pixel, what the cursor moves at Windows' default pointer speed without Enhance Pointer
//  Precision (with it on, the cursor's slow moves are shorter than the counts). It turns the
//  yaw about the world's up and the pitch about the view's right with the eye fixed; the target
//  swings round to stay Distance in front. The turn starts once the mouse has moved ClickPixels
//  from the press (so a right click is a click: TakeClick hands it to a modal tool, the knife's
//  cancel); from then on the mouse is the platform's relative mode (the cursor hidden and held,
//  raw counts, no screen edge), and let go the cursor goes back where the press was. Where
//  relative mode is refused (a background window: scripted runs) the cursor's own moves turn it.
//
//  The wheel (WheelZoom): Blender's dolly (one notch 1.1x nearer or farther, stopping at
//  MinDistance), or with WheelThroughTarget in perspective Unreal's: the eye moves forward or back
//  along the view by the dolly's 10 % of the distance a notch, but never less than the floor
//  (WheelNearShare of that step at FramedDistance, the distance of the last frame: Home's or
//  F's), so the steps stop shrinking near the target at the scale just framed (Home: the scene's;
//  F on a small prop or one vertex: the prop's or the vertex's, so a notch never jumps through
//  what F framed), and never more than the cap (WheelCapRadii frame radii times the camera
//  speed: after a fly has left the target far ahead a notch is no leap). When a step would take
//  the eye nearer the target than WheelPivotShare of the reference, the target is carried ahead
//  by the rest of the step and the zoom goes on through it: forward never sticks, since the eye then stays at least MinDistance
//  from the target and a step is at least the dolly's share of that (1.7 mm, F on one vertex).
//  Orthographic keeps the dolly (its scale).
//  Measured after Home: the arms mesh (radius 0.53 m, framed 1.72 m away) steps 10.7 cm a notch
//  (the cap), never under 1.6 cm, the target carried at 8.6 cm; the courtyard level (radius 36
//  m, framed 129 m away) 7.2 m (the cap), never under 1.2 m, the target carried at 6.4 m. After
//  F the floor is the framed thing's: a 0.25 m prop framed 0.46 m away steps 4.2 cm, never
//  under 4.2 mm; one vertex (MinDistance, 1.8 cm) 1.7 mm.
//
//  The orbit's turn (OrbitRadiansPerPixel): in the Unreal scheme the look's, Unity's Alt + left
//  orbit (0.003 radians a point); in Blender's its turntable, TurntableSensitivity (0.4 degrees)
//  per pixel of the drag. Both are over the display's scale (PixelScale, Blender's UI_SCALE_FAC:
//  View3D.ScaleFactor), so a drag across the same share of the screen turns the view as far on a 4K display at 150 % as on
//  a 1080p one at 100 %, and a pixel's step is as fine as Blender's. The step is an angle, the
//  same at any distance, and what it moves on screen grows with how far a thing is from the
//  target's depth compared with the eye's distance: framed, everything shown is near the target
//  and a pixel moves it a pixel or two; zoomed in close to the target the background (and a
//  surface between the eye and the target) sweeps up to the lens's pixels per radian times the
//  step (20-odd pixels a step at 0.01 radians on a 1900-pixel-tall view), so a coarse step reads
//  as jerky there first.
//
//  Fly (View3DControls' Fly actions): while the view's fly drag is held (IsFlyDrag: the Fly
//  binding's button with exactly its modifiers at the press; Unreal: the plain right button's
//  look, not Alt + right's dolly; Blender: the plain middle button's orbit), the fly keys move the orbit point
//  and the eye together by the same vector (the distance between them kept, the point staying in
//  the centre), Unity's flythrough (SceneViewMotion.GetMovementDirection, default CameraSettings):
//  the target speed starts at FlyStartSpeed (9 m/s) times the camera speed, times the frame's
//  radius over FlySizeRadius (5 m) below a level's size, and grows FlyAcceleration (1.8x) a second
//  while a key is held, here capped at FlyMaxBoost (20x, reached after 5.1 s); Shift 5x; the
//  direction normalized (a diagonal is no faster). The velocity chases the target as Unity's
//  AnimVector3 does when the target moves every frame (rate 4 / FlyEaseSeconds, a 0.1 s time
//  constant) and, the keys let go (the button too), glides to rest over FlyEaseSeconds (0.4 s,
//  the ease-out's (1 - t / 0.4)^4); it is kept in the view's axes, so it turns with a look. A
//  frame, a named view or a transform stops it dead (ResetMotion). Measured from rest (`view3d
//  fly`): the arms mesh (radius 0.53 m, start 0.96 m/s) 1.15 m after 1 s held (1.64 m/s at
//  release, then 0.13 m of glide), 7.4 m after 3 s (5.3 m/s); the courtyard (radius 36 m, start
//  9 m/s) 10.7 m after 1 s (15.3 m/s, 1.2 m of glide), 69 m after 3 s (49.6 m/s). The mouse
//  meanwhile does what the drag does (looks about the eye, or orbits about the moving point); during a look, and from the first fly key
//  until the button is let go, the wheel sets the camera speed instead of zooming (Unity's:
//  CameraSpeedNotch of its 0.01..2 range a notch, linear; saved as `view_3d camera_speed`). An
//  orthographic view turns perspective on the first fly key.
//
//  The lens: Camera.FieldOfView is the vertical angle of the view rectangle (View3D.ViewRect:
//  the part of the workspace the person sees, the viewport between the panels), at that
//  rectangle's aspect (ViewSize), so the view shows exactly what the lens sees at any panel
//  width, in perspective and orthographic alike. Frame / FrameSphere centre the target and back
//  the eye off until the bounds fit the lens's narrower angle (Blender's View All / View
//  Selected: half the largest side of the box, times FrameMargin, as a sphere).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// An orbit view's angles, target, distance and projection (Auto Perspective's orthographic too).
public readonly record struct OrbitState(float Yaw, float Pitch, Vector3 Target, float Distance, bool Perspective, bool AutoOrthographic);

public sealed class OrbitView
{
    // Blender's U.view_rotate_sensitivity_turntable (radians a pixel at UI_SCALE_FAC 1).
    public const float TurntableSensitivity = 0.4f * MathF.PI / 180f;
    // An orbit's pitch reaches straight down or up (the top and bottom views'); a look's stops a
    // degree short.
    public const float MaxPitch = MathF.PI / 2f;
    public const float LookMaxPitch = MaxPitch - MathF.PI / 180f;
    // Unity's SceneViewMotion: a look (FPS) and an Alt + left orbit turn 0.003 radians (0.172
    // degrees) per GUI point the mouse moves (points: pixels over the display's scale).
    public const float UnityRadiansPerPoint = 0.003f;
    // Cursor pixels one raw mouse count is worth (relative mode reads counts): one at Windows'
    // default pointer speed (10 of 20) without Enhance Pointer Precision.
    public const float RawCountPixels = 1f;
    // How far (pixels) the mouse moves from a press before a look starts (else a click).
    public const float ClickPixels = 3f;
    public const float IsometricYaw = MathF.PI / 4;
    public const float IsometricPitch = MathF.PI * .15f;
    public const float WheelZoomStep = 0.1f;
    // Unreal's wheel (WheelThroughTarget): steps stop shrinking at this share of the step at the
    // distance of the last frame (FramedDistance); the target is carried ahead at this share of it.
    public const float WheelNearShare = 0.1f;
    public const float WheelPivotShare = 0.05f;
    public const float DragZoomSpeed = 0.01f;
    // How far a dolly takes the eye, in frame radii (and a metre at least). The nearest is
    // MinDistance, where a point frames.
    public const float MaxDistanceRadii = 1000f;
    // The smallest box a frame fits, half a side in metres: a point, a zero-length edge or a
    // sliver frames as this much round it (with FrameMargin), however big the whole is. Blender's
    // View Selected on a single vertex has a minimum view distance too (its near plane's).
    public const float MinFrameHalfSize = 0.005f;
    // The near plane: a hundredth of the whole's radius, nearer when the eye is closer than ten
    // times that (a tenth of the distance), so nothing framed is ever cut; never under MinNear.
    public const float NearRadii = 0.01f;
    public const float NearDistanceFraction = 0.1f;
    public const float MinNear = 0.0002f;
    // Blender's VIEW3D_MARGIN: how much room a frame leaves round the bounds.
    public const float FrameMargin = 1.4f;
    public const float DefaultFieldOfView = MathF.PI / 4f;
    // Fly, Unity's SceneViewMotion.GetMovementDirection with its default CameraSettings: the
    // target speed starts at FlyStartSpeed (k_FlySpeed) times the camera speed and grows
    // FlyAcceleration (accelerationSpeed 0.8 + 1) times a second while a fly key is held (Unity's
    // is unbounded: here at most FlyMaxBoost times the start); Shift FlyFastFactor
    // (speedModifier); the velocity eases toward it (easingDuration FlyEaseSeconds, below).
    // Unity's speed is absolute; below a level's size the start scales with the frame's radius
    // (FlySizeRadius: a 0.5 m mesh starts near 1 m/s, a courtyard at 9).
    public const float FlyStartSpeed = 9f;
    public const float FlyAcceleration = 1.8f;
    public const float FlyMaxBoost = 20f;
    public const float FlyFastFactor = 5f;
    public const float FlyEaseSeconds = 0.4f;
    public const float FlySizeRadius = 5f;
    // The integration's longest step (seconds), so a fly is the same however frames cut it.
    public const float FlyStepSeconds = 1f / 240f;
    // The camera speed (Unity's CameraSettings.speed 0.01..2, default 1, linear in its
    // speedNormalized); a wheel notch during a fly moves speedNormalized by CameraSpeedNotch
    // (Unity's 0.01 x the ~3 a notch Windows' scroll delta is: about 0.06 of speed).
    public const float CameraSpeedNotch = 0.03f;
    // Unreal's wheel's largest step (WheelStepRange): frame radii (at least WheelMinCap metres)
    // times the camera speed.
    public const float WheelCapRadii = 0.2f;
    public const float WheelMinCap = 0.025f;

    private readonly Camera3D _camera = new() { FieldOfView = DefaultFieldOfView };
    private Vector2 _lastMousePosition;
    private InputCode _dragButton = InputCode.None;
    private View3DAction _dragAction;
    // Where the drag's press was; the mouse has moved ClickPixels from it; the drag did something
    // (moved, flew, set the fly speed): not a click; the platform's relative mode is the look's.
    private Vector2 _dragStart;
    private bool _mouseMoved;
    private bool _dragUsed;
    private bool _relative;
    // A look's button released without the drag doing anything (TakeClick), until the next
    // UpdateInput.
    private InputCode _clicked = InputCode.None;
    // Seconds the fly keys have been held (the acceleration's clock; 0 when none is).
    private float _flyHeld;
    // The fly's velocity in the view's own axes (x right, y up, z forward; m/s), Unity's
    // m_FlySpeed: it turns with the view. Let go, it glides from _glideFrom to rest over
    // FlyEaseSeconds (_glideTime into it).
    private Vector3 _flyVelocity;
    private Vector3 _glideFrom;
    private float _glideTime;
    private bool _gliding;
    // The view rectangle a drag's pan and zoom work in (UpdateInput's).
    private Rect _viewRect;

    public float Yaw { get => Editor3DViewSettings.Yaw; set => Editor3DViewSettings.Yaw = value; }
    public float Pitch { get => Editor3DViewSettings.Pitch; set => Editor3DViewSettings.Pitch = value; }
    public bool Perspective { get; private set; } = true;
    // Orthographic because a named view made it so (Auto Perspective): an orbit ends it.
    private bool _autoOrthographic;
    public float Distance { get; set; } = 1;
    // The far plane is at least this far (a preview with a far floor and a sky).
    public float MinFarClip { get; set; }
    public float Radius { get; private set; } = 0.5f;
    // The framed whole's centre: the far plane takes it in wherever the target has moved to.
    public Vector3 Center { get; private set; }
    // As near as a dolly goes: where a point frames (Frame Selected on one vertex), whatever the
    // whole's size, so a zoom reaches anything Frame Selected can.
    public float MinDistance => MinFrameHalfSize * FrameMargin / MathF.Sin(MathF.Min(HalfAngleY, HalfAngleX));
    public float MaxDistance => MathF.Max(Radius * MaxDistanceRadii, 1f);
    public Vector3 Target { get; set; }
    // The distance at the last frame (Frame, FrameSelection, FrameSphere, Restore): the scale
    // Unreal's wheel steps by near the target.
    public float FramedDistance { get; private set; } = 1f;
    // The drag is the scheme's fly drag (its Fly binding's button with exactly its modifiers at
    // the press: Unreal's plain right-button look, Blender's plain middle orbit), the only drag
    // the fly keys fly in (not Alt + right's dolly).
    public bool IsFlyDrag => IsDragging && _flyDrag;
    private bool _flyDrag;
    public bool IsDragging => _dragButton != InputCode.None;
    public InputCode DragButton => _dragButton;
    // Flying since the first fly key, until the drag's button is let go.
    public bool IsFlying { get; private set; }
    // Unity's camera speed (0.01..2, default 1): the fly's factor, set by the wheel while flying or
    // looking (View3D keeps it as the saved Editor3DViewSettings.CameraSpeed).
    public float CameraSpeed
    {
        get => _cameraSpeed;
        set => _cameraSpeed = Editor3DViewSettings.ClampCameraSpeed(value);
    }
    private float _cameraSpeed = Editor3DViewSettings.CameraSpeedDefault;
    // The look's and the Unreal orbit's factor on Unity's turn (View3D keeps it as the saved
    // Editor3DViewSettings.LookSensitivity).
    public float LookSensitivity
    {
        get => _lookSensitivity;
        set => _lookSensitivity = Editor3DViewSettings.ClampLookSensitivity(value);
    }
    private float _lookSensitivity = 1f;
    // The fly's velocity (view axes: x right, y up, z forward; m/s) and whether it is gliding to
    // rest after the fly keys were let go.
    public Vector3 FlyVelocity => _flyVelocity;
    public bool IsGliding => _gliding;
    public bool IsOrbiting => IsDragging && _dragAction == View3DAction.Orbit;
    public bool IsLooking => IsDragging && _dragAction == View3DAction.Look;
    public Camera3D Camera => _camera;
    public float OrthographicHeight => Perspective ? 0 : Distance * MathF.Tan(_camera.FieldOfView * .5f) * 2;
    public Vector3 Eye => Target + Direction * Distance;
    // The view rectangle's size in pixels (View3D sets it every frame): its aspect is the lens's.
    public Vector2 ViewSize
    {
        get => _viewSize;
        set => _viewSize = value.X >= 1f && value.Y >= 1f && float.IsFinite(value.X) && float.IsFinite(value.Y) ? value : new Vector2(1f, 1f);
    }
    private Vector2 _viewSize = new(1f, 1f);
    public float Aspect => _viewSize.X / _viewSize.Y;
    // The display's scale (Blender's UI_SCALE_FAC: View3D sets View3D.ScaleFactor every frame,
    // 1.5 on a 150 % display): a pixel is 1 / PixelScale of a point, so an orbit and a look turn
    // their per-point angle over it per pixel.
    public float PixelScale
    {
        get => _pixelScale;
        set => _pixelScale = float.IsFinite(value) && value > 0f ? value : 1f;
    }
    private float _pixelScale = 1f;
    // Radians a look turns per pixel (or raw count, RawCountPixels of one): Unity's per point,
    // times LookSensitivity, over the display's scale.
    public float LookRadiansPerPixel => UnityRadiansPerPoint * _lookSensitivity / _pixelScale;
    // Radians an orbit drag turns per pixel: in the Unreal scheme the look's (Unity's Alt + left
    // orbit turns as its look does), in Blender's its turntable's.
    public float OrbitRadiansPerPixel => View3DControls.Navigation == View3DNavigation.Blender
        ? TurntableSensitivity / _pixelScale : LookRadiansPerPixel;
    // The lens's half angles: vertical (the field of view's) and horizontal (the aspect's).
    public float HalfAngleY => _camera.FieldOfView * 0.5f;
    public float HalfAngleX => MathF.Atan(MathF.Tan(HalfAngleY) * Aspect);
    // From the eye, on the plane across the view through the target: half the view's height.
    public float HalfHeight => Distance * MathF.Tan(HalfAngleY);
    public Vector3 Right => Vector3.Cross(Up, Direction);

    // From the target toward the eye.
    public Vector3 Direction
    {
        get
        {
            var cosPitch = MathF.Cos(Pitch);
            return new Vector3(cosPitch * MathF.Sin(Yaw), MathF.Sin(Pitch), cosPitch * MathF.Cos(Yaw));
        }
    }

    // The view's up on screen: Direction turned a quarter turn up (its derivative in pitch), so
    // it follows the yaw through the poles instead of a fixed world axis that the view can look
    // along. Straight down (top, numpad 7) up is -Z, Blender's +Y, with +X on the right as in
    // Blender; straight up (bottom) up is +Z, +X still on the right; level it is +Y.
    public Vector3 Up
    {
        get
        {
            var sinPitch = MathF.Sin(Pitch);
            return new Vector3(-sinPitch * MathF.Sin(Yaw), MathF.Cos(Pitch), -sinPitch * MathF.Cos(Yaw));
        }
    }

    public void Frame(Vector3 min, Vector3 max)
    {
        var size = max - min;
        Target = (min + max) * 0.5f;
        Center = Target;
        Radius = MathF.Max(size.Length() * 0.5f, 0.01f);
        Distance = FitDistance(FitRadius(min, max));
        FramedDistance = Distance;
        ResetMotion();
    }

    // Frame Selected (Blender's View Selected): the selection's box centred and fitted to the lens
    // exactly as Frame fits the whole (FitRadius, FitDistance), so a 1 cm face fills the view as a
    // 1 m one does; only a point or a sliver gets MinFrameHalfSize. The whole's radius and centre
    // stay (Frame's): the far plane still takes in the whole, the near plane follows the distance.
    public void FrameSelection(Vector3 min, Vector3 max)
    {
        Target = (min + max) * 0.5f;
        Distance = FitDistance(FitRadius(min, max));
        FramedDistance = Distance;
        ResetMotion();
    }

    // Centres a sphere, as far away as Frame puts its bounding box.
    public void FrameSphere(Vector3 center, float radius)
    {
        Target = center;
        Center = center;
        Radius = MathF.Max(radius, 0.01f);
        Distance = FitDistance(Radius * FrameMargin);
        FramedDistance = Distance;
        ResetMotion();
    }

    // What a box frames as (Blender's): a sphere of half its largest side, with FrameMargin; a
    // point or a sliver as MinFrameHalfSize's.
    public static float FitRadius(Vector3 min, Vector3 max)
    {
        var size = Vector3.Abs(max - min);
        return MathF.Max(MathF.Max(MathF.Max(size.X, size.Y), size.Z) * 0.5f, MinFrameHalfSize) * FrameMargin;
    }

    // How far from its centre the eye sees a sphere whole in the lens's narrower angle (and
    // orthographic too: its height follows the distance), within MinDistance..MaxDistance.
    public float FitDistance(float radius)
    {
        var half = MathF.Min(HalfAngleY, HalfAngleX);
        var distance = MathF.Max(radius, 1e-4f) / MathF.Sin(half);
        return Math.Clamp(float.IsFinite(distance) ? distance : 1f, MinDistance, MaxDistance);
    }

    // Every drag and fly over, a glide too (Unity's ResetMotion on a LookAt): a frame, a named
    // view, a transform starting.
    public void StopOrbit()
    {
        if (IsDragging) EndDrag(released: false);
        else EndFly();
        ResetMotion();
    }

    // A look's button clicked (pressed and let go without the drag doing anything) since the
    // last UpdateInput: a modal tool's click (View3D.ModalPresses: the knife's right-click
    // cancel), taken once.
    public bool TakeClick(out InputCode button)
    {
        button = _clicked;
        _clicked = InputCode.None;
        return button != InputCode.None;
    }

    // ---- fly ----

    // The fly's starting target speed, metres a second: Unity's k_FlySpeed times the camera
    // speed, times the frame's radius over FlySizeRadius below a level's size; Shift
    // FlyFastFactor. Holding a fly key multiplies it by FlyBoost.
    public float FlySpeed(bool fast) => FlyStartSpeed * _cameraSpeed * FlySizeFactor * (fast ? FlyFastFactor : 1f);

    // The start speed's factor for the scene's size: 1 from FlySizeRadius up (a level: Unity's
    // absolute 9 m/s), the frame's radius over it below (the arms mesh, 0.53 m: 0.106).
    public float FlySizeFactor => MathF.Min(1f, Radius / FlySizeRadius);

    // Unity's acceleration: the target speed's factor after a fly key has been held `held`
    // seconds (FlyAcceleration a second, at most FlyMaxBoost).
    public static float FlyBoost(float held) => MathF.Min(MathF.Pow(FlyAcceleration, MathF.Max(held, 0f)), FlyMaxBoost);

    // Unity's easing (AnimVector3, easingDuration FlyEaseSeconds): while a key is held the target
    // grows every frame and each frame restarts the ease from where the velocity is, so it chases
    // the target at the quartic ease-out's starting rate, 4 / FlyEaseSeconds a second (a tenth of
    // a second's time constant); let go, the target is 0 and holds, so one ease-out runs whole:
    // the velocity falls as (1 - t / FlyEaseSeconds)^4 to rest at FlyEaseSeconds.
    public const float FlyChaseRate = 4f / FlyEaseSeconds;

    // `seconds` of a fly key held toward `move` (view axes, normalized: a diagonal is no faster)
    // from velocity v and `held` seconds held, at start speed `speed`: v and held advanced, the
    // distance moved (view axes) returned. Steps of at most FlyStepSeconds, the target at each
    // step's middle and the chase exact within it, so frames cut it the same.
    public static Vector3 FlyHeldStep(ref Vector3 velocity, ref float held, Vector3 move, float speed, float seconds)
    {
        var moved = Vector3.Zero;
        if (!(seconds > 0f) || !float.IsFinite(seconds)) return moved;
        var direction = move.LengthSquared() > 1e-12f ? Vector3.Normalize(move) : Vector3.Zero;
        var steps = Math.Max(1, (int)MathF.Ceiling(seconds / FlyStepSeconds - 1e-4f));
        var h = seconds / steps;
        var decay = MathF.Exp(-FlyChaseRate * h);
        var share = (1f - decay) / FlyChaseRate;
        for (var i = 0; i < steps; i++)
        {
            var target = direction * (speed * FlyBoost(held + h * 0.5f));
            moved += target * h + (velocity - target) * share;
            velocity = target + (velocity - target) * decay;
            held += h;
        }
        return moved;
    }

    // How far a glide from `from` (m/s) carries between t0 and t1 seconds after the keys were let
    // go (Unity's ease-out: the speed (1 - t / FlyEaseSeconds)^4 of it), the whole glide
    // FlyEaseSeconds / 5 seconds of `from`.
    public static Vector3 FlyGlideDistance(Vector3 from, float t0, float t1)
    {
        const float d = FlyEaseSeconds;
        var a = 1f - Math.Clamp(t0 / d, 0f, 1f);
        var b = 1f - Math.Clamp(t1 / d, 0f, 1f);
        return from * (d / 5f * (a * a * a * a * a - b * b * b * b * b));
    }

    // How far holding a fly key `seconds` from rest carries at start speed `speed` (reports, tests).
    public static float FlyHeldDistance(float seconds, float speed)
    {
        var velocity = Vector3.Zero;
        var held = 0f;
        return FlyHeldStep(ref velocity, ref held, new Vector3(0f, 0f, 1f), speed, seconds).Length();
    }

    // One step of flying: move (x right, y the view's up, z forward; each -1..1) held for
    // `seconds`; nothing held glides to rest (Glide). The eye and the orbit point move together by
    // the same vector (the eye is the target plus the direction times the distance).
    public void Fly(Vector3 move, float seconds, bool fast)
    {
        if (!(seconds > 0f) || !float.IsFinite(seconds)) return;
        if (move == Vector3.Zero)
        {
            Glide(seconds);
            return;
        }
        BeginFly();
        _gliding = false;
        MoveBy(FlyHeldStep(ref _flyVelocity, ref _flyHeld, move, FlySpeed(fast), seconds));
    }

    // No fly key held: the velocity eases out to rest over FlyEaseSeconds (Unity's glide, also
    // after the button is let go); the acceleration starts again at the next key.
    public void Glide(float seconds)
    {
        _flyHeld = 0f;
        if (!(seconds > 0f) || !float.IsFinite(seconds)) return;
        if (!_gliding)
        {
            if (_flyVelocity.LengthSquared() < 1e-12f)
            {
                _flyVelocity = Vector3.Zero;
                return;
            }
            _gliding = true;
            _glideFrom = _flyVelocity;
            _glideTime = 0f;
        }
        var t1 = MathF.Min(_glideTime + seconds, FlyEaseSeconds);
        MoveBy(FlyGlideDistance(_glideFrom, _glideTime, t1));
        _glideTime = t1;
        var left = 1f - t1 / FlyEaseSeconds;
        _flyVelocity = _glideFrom * (left * left * left * left);
        if (t1 >= FlyEaseSeconds) ResetMotion();
    }

    // Stops a fly's motion dead (a frame, a named view: Unity's ResetMotion).
    public void ResetMotion()
    {
        _flyVelocity = Vector3.Zero;
        _gliding = false;
        _glideTime = 0f;
        _flyHeld = 0f;
    }

    // Moves the eye and the orbit point by `local` (view axes: right, up, forward).
    private void MoveBy(Vector3 local)
    {
        if (local == Vector3.Zero) return;
        Target += Right * local.X + Up * local.Y - Direction * local.Z;
    }

    // Flying starts: an orthographic view turns perspective (as orbiting away from a named view).
    public void BeginFly()
    {
        if (IsFlying) return;
        IsFlying = true;
        Perspective = true;
        _autoOrthographic = false;
    }

    // The fly drag over (its button let go): the wheel zooms again; a fly's velocity glides on.
    public void EndFly()
    {
        IsFlying = false;
        _flyHeld = 0f;
    }

    // Wheel notches during a fly or a look (up faster): Unity's speedNormalized moved by
    // CameraSpeedNotch a notch, linear over the camera speed's range, clamped.
    public void StepCameraSpeed(float notches)
    {
        if (!float.IsFinite(notches)) return;
        CameraSpeed = Editor3DViewSettings.CameraSpeedAt(Editor3DViewSettings.CameraSpeedNormalized(_cameraSpeed) + notches * CameraSpeedNotch);
    }

    // Blender's zoom: the eye moves along the line to the target, nearer (factor > 1) or farther
    // (< 1), clamped to MinDistance..MaxDistance; the target and the field of view stay, so what
    // is at the centre stays there. Orthographic too: its height follows the distance, the scale
    // changing about the target.
    public void Dolly(float factor)
    {
        if (!float.IsFinite(factor) || factor <= 0f) return;
        var from = float.IsFinite(Distance) && Distance > 0f ? Distance : MinDistance;
        Distance = Math.Clamp(from / factor, MinDistance, MaxDistance);
    }

    // The wheel (the Zoom axis, notches up forward): with the scheme's WheelThroughTarget in
    // perspective a step forward or back that carries the target ahead (WheelStep), else
    // Blender's dolly toward the target.
    public void WheelZoom(float notches)
    {
        if (!float.IsFinite(notches) || notches == 0f) return;
        if (!View3DControls.WheelThroughTarget || !Perspective)
        {
            Dolly(WheelFactor(notches));
            return;
        }
        var sign = MathF.Sign(notches);
        for (var left = MathF.Min(MathF.Abs(notches), 64f); left > 0f; left -= 1f)
            WheelStep(sign * MathF.Min(left, 1f));
    }

    // Unreal's wheel, one notch (-1..1, up forward): the eye moves along the view by 10 % of the
    // distance (1.1x a notch, as the dolly), within WheelStepRange's floor and cap; forward, a
    // step past WheelPivotShare of the reference carries the target ahead by the rest, so the eye
    // keeps going and the target stays in front of it.
    public void WheelStep(float notch)
    {
        if (!float.IsFinite(notch) || notch == 0f) return;
        var from = float.IsFinite(Distance) && Distance > 0f ? Distance : MinDistance;
        var (floor, cap) = WheelStepRange();
        var n = MathF.Abs(notch);
        if (notch < 0f)
        {
            var back = Math.Clamp(from * (MathF.Pow(1f + WheelZoomStep, n) - 1f), floor * n, cap * n);
            Distance = MathF.Min(from + back, MaxDistance);
            return;
        }
        var step = Math.Clamp(from * (1f - 1f / MathF.Pow(1f + WheelZoomStep, n)), floor * n, cap * n);
        var keep = MathF.Max(WheelReference * WheelPivotShare, MinDistance);
        var distance = MathF.Max(from - step, MathF.Min(from, keep));
        // The eye moves the whole step; the target what the distance didn't take.
        Target -= Direction * (step - (from - distance));
        Distance = distance;
    }

    // The scale Unreal's wheel steps by: the last frame's distance, Home's or F's, so after F on a
    // small prop or a vertex a notch is small (no scene-sized floor: it would jump through it).
    public float WheelReference => FramedDistance;

    // A notch's smallest step (WheelNearShare of the reference's 10 % step: never stuck) and its
    // largest (WheelCapRadii frame radii, at least WheelMinCap, times the camera speed the wheel
    // sets while flying, so a pivot left far ahead by a fly doesn't make a notch a leap; never
    // under the floor).
    public (float Floor, float Cap) WheelStepRange()
    {
        var floor = WheelReference * WheelNearShare * (1f - 1f / (1f + WheelZoomStep));
        return (floor, MathF.Max(MathF.Max(Radius * WheelCapRadii, WheelMinCap) * _cameraSpeed, floor));
    }

    // How far one forward notch moves the eye from here (WheelStep's or the dolly's), for reports.
    public float WheelStepLength()
    {
        var proportional = Distance * (1f - 1f / (1f + WheelZoomStep));
        if (!View3DControls.WheelThroughTarget || !Perspective) return proportional;
        var (floor, cap) = WheelStepRange();
        return Math.Clamp(proportional, floor, cap);
    }

    // Blender's pan: the target moves across the view so that what was at the view point from
    // (on the plane through the target) is at to (both the view rectangle's -1..1, y up).
    public void Pan(Vector2 from, Vector2 to)
    {
        if (!float.IsFinite(from.X) || !float.IsFinite(from.Y) || !float.IsFinite(to.X) || !float.IsFinite(to.Y)) return;
        Target += PointOnTargetPlane(from, Distance) - PointOnTargetPlane(to, Distance);
    }

    // A view point (the view rectangle's -1..1, y up) on the plane across the view through the
    // target, with the eye distance away.
    public Vector3 PointOnTargetPlane(Vector2 viewPoint, float distance)
    {
        var half = distance * MathF.Tan(HalfAngleY);
        return Target + (Right * (viewPoint.X * Aspect) + Up * viewPoint.Y) * half;
    }

    // A screen position (window pixels) as a point of the view: the view rectangle (viewRect, in
    // the workspace) at -1..1, y up, as ToWorkspace maps the view into it.
    public static Vector2 ViewPoint(Vector2 screen, Rect viewRect)
    {
        if (viewRect.Width == 0f || viewRect.Height == 0f) return Vector2.Zero;
        var world = Workspace.Camera.ScreenToWorld(screen);
        var center = viewRect.Center;
        return new Vector2((world.X - center.X) / (viewRect.Width * 0.5f), -(world.Y - center.Y) / (viewRect.Height * 0.5f));
    }

    // Starts and follows the view's drags. leftOrbits: a plain left drag orbits too (an editor
    // without selection). panZoom: Pan, Zoom, Look and the wheel are this view's (else the
    // workspace's); viewRect: the rectangle the view is projected into, for panning.
    public void UpdateInput(bool overScene, bool leftOrbits = false, bool panZoom = false, Rect viewRect = default)
    {
        _clicked = InputCode.None;
        var mouse = Input.MousePosition;
        if (!IsDragging && overScene)
        {
            if (View3DControls.WasDragStarted(View3DAction.Orbit, out var button))
                Begin(View3DAction.Orbit, button, mouse);
            else if (panZoom && View3DControls.WasDragStarted(View3DAction.Pan, out button))
                Begin(View3DAction.Pan, button, mouse);
            else if (panZoom && View3DControls.WasDragStarted(View3DAction.Zoom, out button))
                Begin(View3DAction.Zoom, button, mouse);
            else if (panZoom && View3DControls.WasDragStarted(View3DAction.Look, out button))
                Begin(View3DAction.Look, button, mouse);
            else if (leftOrbits && Input.WasButtonPressed(InputCode.MouseLeft))
                Begin(View3DAction.Orbit, InputCode.MouseLeft, mouse);

            var wheel = panZoom && !IsLooking ? View3DControls.Axis(View3DAction.Zoom) : 0;
            if (wheel is <= -0.5f or >= 0.5f)
                WheelZoom(wheel);
        }
        if (!IsDragging)
        {
            // A fly let go glides to rest (Unity's ease-out), the button let go too.
            Glide(Time.DeltaTime);
            return;
        }
        if (!Input.IsButtonDownRaw(_dragButton))
        {
            EndDrag(released: true);
            return;
        }
        var last = _lastMousePosition;
        var delta = _relative ? Input.RelativeMouseDelta * RawCountPixels : mouse - last;
        if (!_relative) _lastMousePosition = mouse;
        _viewRect = viewRect;
        // A look turns nothing until the mouse has moved ClickPixels from the press (a right
        // click stays a click); then by all of that at once, and from there in relative mode.
        if (!_mouseMoved && !_relative && Vector2.Distance(mouse, _dragStart) > ClickPixels)
        {
            _mouseMoved = true;
            _dragUsed = true;
            if (_dragAction == View3DAction.Look)
            {
                delta = mouse - _dragStart;
                BeginRelativeMouse();
            }
        }
        // Fly: the fly keys on the Fly button's drag move the eye and the orbit point together;
        // during a look, and once flying, the wheel sets the speed (it never zooms during a
        // drag). The mouse goes on doing what the drag does: a look turns about the eye, a
        // Blender middle drag orbits about the moving point.
        var move = _flyDrag ? View3DControls.FlyMove() : Vector3.Zero;
        if (move != Vector3.Zero)
        {
            Fly(move, Time.DeltaTime, View3DControls.IsHeld(View3DAction.FlyFast));
            _dragUsed = true;
        }
        else Glide(Time.DeltaTime);
        if (IsFlying || _dragAction == View3DAction.Look)
        {
            // Whatever modifiers are held (Shift flies fast).
            var wheel = Input.GetAxis(InputCode.MouseScrollY, InputScope.All);
            if (wheel is <= -0.5f or >= 0.5f)
            {
                StepCameraSpeed(wheel);
                _dragUsed = true;
            }
        }
        switch (_dragAction)
        {
            case View3DAction.Orbit:
                if (delta != Vector2.Zero) OrbitBy(delta);
                break;
            case View3DAction.Look:
                if (_mouseMoved && delta != Vector2.Zero) LookBy(delta);
                break;
            case View3DAction.Pan:
                if (delta != Vector2.Zero) Pan(ViewPoint(last, _viewRect), ViewPoint(mouse, _viewRect));
                break;
            case View3DAction.Zoom:
                // Up zooms in toward the target (Blender: Ctrl + middle drag; Unreal: Alt + right).
                if (delta.Y != 0) Dolly(MathF.Exp(-delta.Y * DragZoomSpeed));
                break;
        }
    }

    // The look's mouse in the platform's relative mode (the cursor hidden and held, raw counts):
    // no screen edge stops it. Refused (a background window, a headless run), the cursor's moves.
    private void BeginRelativeMouse()
    {
        if (Application.Platform == null) return;
        Input.SetRelativeMouseMode(true);
        _relative = Input.IsRelativeMouseMode;
    }

    // The drag over: relative mode let go and the cursor back where the press was; a look's
    // button let go without the drag doing anything is a click (TakeClick), else its release is
    // consumed (it was a look, not a click for anyone else: no context menu).
    private void EndDrag(bool released)
    {
        if (_relative)
        {
            _relative = false;
            Input.SetRelativeMouseMode(false);
            Input.SetMousePosition(_dragStart);
            _lastMousePosition = _dragStart;
        }
        if (released && _dragAction == View3DAction.Look)
        {
            if (!_dragUsed) _clicked = _dragButton;
            else Input.ConsumeButton(_dragButton);
        }
        _dragButton = InputCode.None;
        EndFly();
    }

    // One wheel notch's dolly (the wheel's sign: up nearer), the same ratio each way so a notch out
    // undoes a notch in.
    public static float WheelFactor(float wheel) => MathF.Pow(1f + WheelZoomStep, wheel);

    // A drag the view's navigation buttons start (View3D.Navigation.cs), button held as a
    // binding's drag would be.
    public void BeginDrag(View3DAction action, InputCode button) => Begin(action, button, Input.MousePosition);

    private void Begin(View3DAction action, InputCode button, Vector2 mouse)
    {
        _dragAction = action;
        _dragButton = button;
        _flyDrag = View3DControls.Matches(View3DAction.Fly, button);
        _lastMousePosition = mouse;
        _dragStart = mouse;
        _mouseMoved = false;
        _dragUsed = false;
    }

    // Places the camera for this frame; then ViewProjection / ToWorkspace map model space.
    // reach: how far from the eye something drawn must still be (the view's grid).
    // Perspective clips at NearClip..FarClip from the eye; orthographic takes a box FarClip deep on
    // each side of the target (MeshWorkspaceProjection.OrthographicDepth), the eye staying where
    // perspective puts it. The near plane is a hundredth of the whole's radius, or a tenth of the
    // distance once the eye is nearer than ten of those (Frame Selected on a small face, a zoom
    // right in), so it is always well in front of the target and what is framed round it; the far
    // plane is past the whole framed (its centre, wherever a pan or a fly took the target, and
    // four radii round it).
    public void UpdateCamera(float reach = 0f)
    {
        var near = NearDistance;
        _camera.Position = Eye;
        _camera.Target = Target;
        _camera.Up = Up;
        _camera.NearClip = near;
        _camera.FarClip = MathF.Max(FarDistance(), reach);
    }

    public float NearDistance => MathF.Max(MathF.Min(Radius * NearRadii, float.IsFinite(Distance) ? Distance * NearDistanceFraction : float.MaxValue), MinNear);

    // The far plane without the grid's reach: past the whole framed, wherever the target is.
    public float FarDistance()
    {
        var whole = Distance + Vector3.Distance(Target, Center) + Radius * 4f;
        return MathF.Max(MathF.Max(whole, NearDistance + 1f), MinFarClip);
    }

    // Model space to clip space for a mesh drawn in the view rectangle (in the workspace), at
    // ViewSize's aspect.
    public Matrix4x4 ViewProjection(Rect viewRect) =>
        MeshWorkspaceProjection.Create(_camera, Workspace.Camera.ViewMatrix, viewRect, OrthographicHeight, _viewSize);

    // Model space to workspace coordinates (divide x, y by w), for overlays drawn with Gizmos.
    public Matrix4x4 ToWorkspace(Rect viewRect) =>
        MeshWorkspaceProjection.ToWorkspace(_camera, viewRect, OrthographicHeight, _viewSize);

    public bool IsView(float yaw, float pitch) =>
        MathF.Abs(MathF.IEEERemainder(Yaw - yaw, MathF.Tau)) < .0001f && MathF.Abs(Pitch - pitch) < .0001f;

    // A named view: with Auto Perspective it turns orthographic until the next orbit.
    public void SetView(float yaw, float pitch)
    {
        StopOrbit();
        if (View3DControls.AutoPerspective && Perspective)
        {
            Perspective = false;
            _autoOrthographic = true;
        }
        Yaw = yaw;
        Pitch = pitch;
    }

    // An orbit drag's step by the mouse's move (pixels), about the target: OrbitRadiansPerPixel
    // a pixel, at any distance; the pitch up to straight down or up (no snap from a top view).
    public void OrbitBy(Vector2 deltaPixels)
    {
        if (!float.IsFinite(deltaPixels.X) || !float.IsFinite(deltaPixels.Y)) return;
        var step = OrbitRadiansPerPixel;
        OrbitTo(Yaw - deltaPixels.X * step, Math.Clamp(Pitch + deltaPixels.Y * step, -MaxPitch, MaxPitch));
    }

    // A look's step by the mouse's move (pixels or raw counts), about the eye: right turns right,
    // down looks down (LookRadiansPerPixel each), the yaw about the world's up and the pitch
    // about the view's right, stopping LookMaxPitch short of straight up or down (from a top
    // view, already past it, it only comes back). The eye stays; the target swings round it at
    // the same distance. With Auto Perspective a named view's orthographic turns perspective.
    public void LookBy(Vector2 deltaPixels)
    {
        if (!float.IsFinite(deltaPixels.X) || !float.IsFinite(deltaPixels.Y)) return;
        var eye = Eye;
        var pitch = Pitch + deltaPixels.Y * LookRadiansPerPixel;
        pitch = Math.Clamp(pitch, MathF.Min(-LookMaxPitch, Pitch), MathF.Max(LookMaxPitch, Pitch));
        OrbitTo(Yaw - deltaPixels.X * LookRadiansPerPixel, pitch);
        Target = eye - Direction * Distance;
    }

    // An orbit to these angles (radians), a drag's or a script's (`view3d yaw .. pitch ..`): with
    // Auto Perspective, turning away from a named view's angles makes the view perspective again
    // (the named view had made it orthographic); orthographic chosen by hand stays.
    public void OrbitTo(float yaw, float pitch)
    {
        if (_autoOrthographic && !IsView(yaw, pitch))
        {
            Perspective = true;
            _autoOrthographic = false;
        }
        Yaw = yaw;
        Pitch = pitch;
    }

    // By hand (numpad 5, the menu, a script): stays until changed again.
    public void SetPerspective(bool perspective)
    {
        StopOrbit();
        Perspective = perspective;
        _autoOrthographic = false;
    }

    // A named view (front, back, side, right, left, top, bottom, iso, persp) or false.
    public bool SetNamedView(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "front": SetView(0, 0); return true;
            case "back": SetView(MathF.PI, 0); return true;
            case "side": case "right": SetView(MathF.PI / 2, 0); return true;
            case "left": SetView(-MathF.PI / 2, 0); return true;
            case "top": SetView(0, MathF.PI / 2); return true;
            case "bottom": SetView(0, -MathF.PI / 2); return true;
            case "iso": case "isometric": SetView(IsometricYaw, IsometricPitch); return true;
            case "persp": case "perspective": SetPerspective(true); return true;
            case "ortho": case "orthographic": SetPerspective(false); return true;
            default: return false;
        }
    }

    public void ToggleOrthographic() => SetPerspective(!Perspective);

    // Where the view is (View3D's remembered view of a document), and back there.
    public OrbitState State => new(Yaw, Pitch, Target, Distance, Perspective, _autoOrthographic);

    public void Restore(in OrbitState state)
    {
        StopOrbit();
        Yaw = state.Yaw;
        Pitch = state.Pitch;
        Target = state.Target;
        Distance = state.Distance;
        FramedDistance = state.Distance;
        Perspective = state.Perspective;
        _autoOrthographic = state.AutoOrthographic;
    }
}
