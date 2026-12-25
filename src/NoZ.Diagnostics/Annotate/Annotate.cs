//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Annotation mode (docs/Annotate.md): F11 takes the picture on the screen, holds the
//  application, and lets the person draw on it with a red marker and write what is wrong; Enter
//  or Done saves a note an agent can start from (AnnotateNote), Esc drops it. The same for every
//  application: what differs is its AnnotateRecorder.
//
//  One opening, frame by frame:
//
//    N      F11 is down (Begin: used up, nobody else sees it). The recorder hears Opening (a game
//           pauses here, before anything waits for the picture), the frame is drawn as ever and
//           captured (Graphics.CaptureFrameAsync). After it went to the GPU (End) the capture is
//           waited for and the recorder's Record is asked: the picture and the state are of the
//           same frame. ToolFrame.Take: the frames are ours.
//    N+1..  the picture scaled to fit above a bar with the text box and Done (Draw); the
//           recorder's HeldFrame in the application's place.
//    M      Enter, Done or Esc: the frame is drawn still (text typed in the same frame counts),
//           then (End) the recorder is asked what is under the marks, a thread writes the note, and
//           ToolFrame.GiveBack lets the application go on from where it stood.
//
//  Everything runs through the engine's ToolFrame seam. While closed it costs a key test a frame
//  and allocates nothing; what it allocates while open is booked as tooling's (DiagHooks), so an
//  allocation check doesn't report it.
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ.Diagnostics;

public static unsafe class Annotate
{
    public const InputCode Key = InputCode.KeyF11;

    // The interface is laid out in units of a 1080 pixel high window, whatever the application's is.
    private const float BarPadding = 10f;
    private const float PictureMargin = 8f;
    private const float FontSize = 20f;
    private const int PictureLayer = 1;
    private const int MarkLayer = 2;
    private const int NoticeLayer = 4000;
    private const float NoticeSeconds = 1.2f;
    private const int MaxCaptureFrames = 30;

    private static readonly WidgetId BarId = new(1);
    private static readonly WidgetId TextId = new(2);
    private static readonly WidgetId DoneId = new(3);

    private static readonly Color Backdrop = new(0.05f, 0.05f, 0.05f, 1f);
    private static readonly Color BarColor = new(0.11f, 0.11f, 0.11f, 1f);
    private static readonly Color FieldColor = new(0.19f, 0.19f, 0.19f, 1f);
    private static readonly Color DoneColor = new(0.30f, 0.30f, 0.30f, 1f);
    private static readonly Color DoneHoverColor = new(0.40f, 0.40f, 0.40f, 1f);

    private enum Ending { None, Save, Cancel }

    private static AnnotateRecorder? _recorder;
    private static string _root = ".";

    private static Task<CapturedFrame>? _capture;
    private static int _captureFrames;
    private static CapturedFrame? _picture;
    private static Texture? _texture;
    private static Shader? _shader;
    private static AnnotateState _state = new();
    private static DateTime _time;

    private static AnnotateFit _fit;
    private static string _text = "";
    private static readonly List<AnnotateStroke> _strokes = [];
    private static AnnotateStroke? _drawing;
    private static readonly List<Vector2> _moves = [];      // window positions since the last frame
    private static Ending _ending;

    private static MeshVertex[] _vertices = [];
    private static ushort[] _indices = [];

    private static volatile string? _notice;
    private static string? _shownNotice;
    private static float _noticeLeft;
    private static long _frameBytes, _frameWork;
    private static bool _booking;
    private static volatile bool _writing;

    // The picture is up and the application held.
    public static bool IsOpen => ToolFrame.Active && _picture != null;
    // F11 was pressed and the picture isn't up yet.
    public static bool IsOpening => _capture != null;
    public static bool IsAvailable => _recorder != null;
    public static string Text => _text;
    public static int StrokeCount => _strokes.Count + (_drawing != null ? 1 : 0);
    public static (int Width, int Height) PictureSize => _picture is { } p ? (p.Width, p.Height) : default;
    public static AnnotateState State => _state;
    // The last note written (a script waits for the write); Error: why the last one failed.
    public static string? LastNote { get; private set; }
    public static string? Error { get; private set; }
    public static bool IsWriting => _writing;

    // Where they are written (NOZ_NOTES_DIR, else the project's artifacts/notes).
    public static string Notes { get; private set; } = "";

    // root: the project's folder.
    public static void Init(AnnotateRecorder recorder, string root)
    {
        _recorder = recorder;
        _root = Path.GetFullPath(root);
        Notes = AnnotateNote.NotesOf(_root);
        ToolFrame.OnBegin = &Begin;
        ToolFrame.OnDraw = &Draw;
        ToolFrame.OnDrawOver = &DrawOver;
        ToolFrame.OnEnd = &End;
    }

    // As the key does.
    private static void Open()
    {
        if (_recorder == null || ToolFrame.Active || IsOpening) return;
        _recorder.Opening();
        _capture = Graphics.CaptureFrameAsync();
        _captureFrames = 0;
    }

    // ---- the frame ----

    private static void Begin()
    {
        if (!ToolFrame.Active && !AnnotateScript.IsRunning && !Input.WasButtonPressedRaw(Key)) return;

        var booking = _booking;
        if (!booking) BeginBytes();
        AnnotateScript.Step();
        if (ToolFrame.Active)
            ReadInput();
        else if (Input.WasButtonPressedRaw(Key))
        {
            Input.ConsumeButton(Key);
            Open();
        }
        if (!booking) EndBytes();
    }

    // What is allocated in the frame that opens, all the time it is open and in the frame that
    // closes is tooling's work, not the application's.
    private static void BeginBytes()
    {
        _booking = true;
        _frameBytes = GC.GetAllocatedBytesForCurrentThread();
        _frameWork = DiagHooks.WorkBytesTotal;
    }

    // What others booked meanwhile (the capture) is booked already.
    private static void EndBytes()
    {
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - _frameBytes - (DiagHooks.WorkBytesTotal - _frameWork));
        _booking = false;
    }

    private static void End()
    {
        if (_capture == null && !ToolFrame.Active) return;
        // Booked a frame at a time; the span of an open frame runs from here to the next one's End.
        if (_booking) EndBytes();
        BeginBytes();
        if (_capture != null) FinishCapture();
        else if (_ending != Ending.None) Close();
        if (!ToolFrame.Active) EndBytes();
    }

    private static void FinishCapture()
    {
        Graphics.FinishReadbacks();
        var capture = _capture!;
        // Another capture was still on its way when this frame began: ours is the next one's.
        if (!capture.IsCompleted && ++_captureFrames < MaxCaptureFrames) return;
        _capture = null;
        if (!capture.IsCompletedSuccessfully)
        {
            Log.Error($"annotate: no picture: {capture.Exception?.InnerException?.Message ?? "the capture didn't finish"}");
            _recorder!.Closed(false);
            return;
        }

        _picture = capture.Result;
        _time = DateTime.Now;
        _state = Record();
        _texture = Texture.Create(_picture.Width, _picture.Height, _picture.Pixels, TextureFormat.RGBA8, TextureFilter.Linear, "annotate_picture");
        _shader ??= Asset.Get<Shader>(AssetType.Shader, "texture");
        _text = "";
        _strokes.Clear();
        _moves.Clear();
        _drawing = null;
        _ending = Ending.None;
        ToolFrame.Take();
        Graphics.ClearColor = Backdrop;
        UI.ScaleMode = UIScaleMode.ScaleWithScreenSize;
        UI.ReferenceResolution = new Vector2Int(1920, 1080);
        UI.UserScale = 1f;
        Application.Platform.OnEvent += OnPlatformEvent;
    }

    // A recorder that trips over its application's state still leaves the picture and the words.
    private static AnnotateState Record()
    {
        try
        {
            return _recorder!.Record();
        }
        catch (Exception e)
        {
            Log.Error($"annotate: recording the state failed: {e}");
            return new AnnotateState { Place = "(the state could not be recorded: " + e.Message + ")" };
        }
    }

    private static void Close()
    {
        Application.Platform.OnEvent -= OnPlatformEvent;
        var save = _ending == Ending.Save;
        _ending = Ending.None;
        if (save) Save();
        Application.Platform.HideTextbox();
        _texture?.Dispose();
        _texture = null;
        _picture = null;
        _state = new AnnotateState();
        _drawing = null;
        _strokes.Clear();
        ToolFrame.GiveBack();
        _recorder!.Closed(save);
    }

    private static void Save()
    {
        try { _recorder!.Saving(_state); }
        catch (Exception e) { Log.Error($"annotate: {e}"); }
        var marks = new List<AnnotateMark>();
        foreach (var stroke in _strokes)
        {
            var mark = new AnnotateMark { Stroke = stroke };
            var points = stroke.PickPoints();
            var (min, max) = stroke.Box;
            try { _recorder!.PointsOfInterest(min, max, points); }
            catch (Exception e) { Log.Error($"annotate: {e}"); }
            foreach (var point in points)
            {
                var hits = new List<AnnotateHit>();
                try { _recorder!.Pick(point, hits); }
                catch (Exception e) { Log.Error($"annotate: looking under a mark failed: {e}"); }
                mark.Picks.Add((point, hits));
            }
            marks.Add(mark);
        }
        var note = new AnnotateNote
        {
            App = _recorder!.App, Time = _time, Text = _text, State = _state, Marks = marks,
            Width = _picture!.Width, Height = _picture.Height, Rgba = _picture.Pixels,
        };
        // Not a background thread: an application that quits right after still writes it.
        _writing = true;
        new Thread(() => Write(note)) { Name = "annotate" }.Start();
    }

    private static void Write(AnnotateNote note)
    {
        try
        {
            LastNote = note.Write(_root, Notes);
            Error = null;
            Log.Info($"annotate: saved {LastNote}");
            _notice = "Saved";
        }
        catch (Exception e)
        {
            Error = e.Message;
            Log.Error($"annotate: the note could not be written: {e}");
            _notice = "Not saved: " + e.Message;
        }
        _writing = false;
    }

    // ---- input ----

    // Every position the mouse passed, not only where a frame found it.
    private static void OnPlatformEvent(PlatformEvent evt)
    {
        if (evt.Type == PlatformEventType.MouseMove && _drawing != null)
            _moves.Add(evt.MousePosition);
    }

    private static void ReadInput()
    {
        var scope = ToolFrame.Scope;
        Input.ConsumeButton(InputCode.KeyTab);
        if (Input.WasButtonPressed(InputCode.KeyEscape, scope))
        {
            Input.ConsumeButton(InputCode.KeyEscape);
            _ending = Ending.Cancel;
            return;
        }
        // Shift+Enter goes to the text box: a new line.
        if (Input.WasButtonPressed(InputCode.KeyEnter, scope) && !Input.IsShiftDown(scope))
        {
            Input.ConsumeButton(InputCode.KeyEnter);
            Finish();
        }
        // Without marks Ctrl+Z is the text box's.
        if (Input.IsCtrlDown(scope) && !Input.IsShiftDown(scope) && _strokes.Count > 0 && Input.WasButtonPressed(InputCode.KeyZ, scope))
        {
            Input.ConsumeButton(InputCode.KeyZ);
            _strokes.RemoveAt(_strokes.Count - 1);
        }
        ReadMouse();
    }

    private static void Finish()
    {
        EndStroke();
        if (_ending == Ending.None) _ending = Ending.Save;
    }

    private static void ReadMouse()
    {
        var mouse = UI.ScreenToUI(Input.MousePosition);
        if (Input.WasButtonPressed(InputCode.MouseLeft, ToolFrame.Scope))
        {
            EndStroke();
            if (UI.GetElementWorldRect(DoneId).Contains(mouse))
            {
                Input.ConsumeButton(InputCode.MouseLeft);
                Finish();
            }
            else if (!UI.GetElementWorldRect(TextId).Contains(mouse))
            {
                // Used up: the text box keeps the keyboard.
                Input.ConsumeButton(InputCode.MouseLeft);
                if (_fit.Contains(mouse))
                {
                    _drawing = new AnnotateStroke();
                    _drawing.Add(_fit.ToPicture(mouse));
                    _moves.Clear();
                }
            }
        }
        if (_drawing != null)
        {
            foreach (var move in _moves)
                _drawing.Add(_fit.ToPicture(UI.ScreenToUI(move)));
            _moves.Clear();
            _drawing.Add(_fit.ToPicture(mouse));
            if (!Input.IsButtonDownRaw(InputCode.MouseLeft)) EndStroke();
        }
        ToolFrame.MouseTaken = _drawing != null;
    }

    private static void EndStroke()
    {
        if (_drawing == null) return;
        _strokes.Add(_drawing);
        _drawing = null;
        ToolFrame.MouseTaken = false;
    }

    // Window position of a picture point, for scripts.
    internal static Vector2 ToWindow(Vector2 picture) =>
        _fit.ToView(picture) / UI.ScreenSize * Graphics.RenderSize.ToVector2();

    internal static Vector2 DoneButton =>
        UI.GetElementWorldRect(DoneId).Center / UI.ScreenSize * Graphics.RenderSize.ToVector2();

    // ---- drawing ----

    private static void Draw()
    {
        try { _recorder!.HeldFrame(); }
        catch (Exception e) { Log.Error($"annotate: {e}"); }

        Cursor.Set(SystemCursor.Default);
        // The text box has the keyboard from the first frame to the last.
        UI.SetHot(TextId);
        using (UI.BeginColumn(new ContainerStyle { Size = new Size2(Size.Percent(1), Size.Percent(1)) }))
        {
            UI.Flex();
            using (UI.BeginRow(BarId, new ContainerStyle
            {
                Size = new Size2(Size.Percent(1), Size.Fit),
                Padding = new EdgeInsets(BarPadding, BarPadding, BarPadding, BarPadding),
                Background = BarColor,
                Spacing = BarPadding,
            }))
            {
                using (UI.BeginFlex())
                    _text = UI.TextInput(TextId, _text, new TextInputStyle
                    {
                        Height = Size.Fit,
                        MinHeight = FontSize * 2f,
                        MaxHeight = FontSize * 12f,
                        FontSize = FontSize,
                        BackgroundColor = FieldColor,
                        BorderRadius = 4f,
                        Padding = new EdgeInsets(FontSize * 0.4f, 12f, FontSize * 0.4f, 12f),
                        Scope = ToolFrame.Scope,
                    }, multiLine: true);
                var over = UI.GetElementWorldRect(DoneId).Contains(UI.ScreenToUI(Input.MousePosition));
                using (UI.BeginContainer(DoneId, new ContainerStyle
                {
                    Size = new Size2(96f, FontSize * 2f),
                    AlignY = Align.Max,
                    Background = over ? DoneHoverColor : DoneColor,
                    BorderRadius = 4f,
                }))
                    UI.Text("Done", new TextStyle { FontSize = FontSize, Align = new Align2(Align.Center, Align.Center) });
            }
        }

        DrawPicture();
    }

    private static void DrawPicture()
    {
        var size = UI.ScreenSize;
        var bar = UI.GetElementWorldRect(BarId).Height;
        if (bar <= 0f) bar = FontSize * 2f + BarPadding * 2f;
        _fit = new AnnotateFit(new Rect(PictureMargin, PictureMargin, size.X - PictureMargin * 2f, size.Y - bar - PictureMargin * 2f), _picture!.Width, _picture.Height);

        if (_shader == null) return;
        using var _ = Graphics.PushState();
        Graphics.SetCamera(UI.Camera);
        Graphics.SetShader(_shader);
        Graphics.SetColor(Color.White);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(PictureLayer);
        Graphics.SetTexture(_texture);
        Graphics.SetTextureFilter(TextureFilter.Linear);
        Graphics.Draw(_fit.View);

        Graphics.SetBlendMode(BlendMode.Alpha);
        Graphics.SetLayer(MarkLayer);
        Graphics.SetTexture(Graphics.WhiteTexture);
        Graphics.SetColor(AnnotateNote.MarkColor.ToColor());
        foreach (var stroke in _strokes) DrawStroke(stroke);
        if (_drawing != null) DrawStroke(_drawing);
    }

    // A ribbon two vertices a point, and an octagon where it starts, ends or turns sharply, in one
    // draw: the frame's vertices (65536) are enough for a screen full of marks.
    private static void DrawStroke(AnnotateStroke stroke)
    {
        const int Sides = 8;
        const float Sharp = 0.8f;       // the cosine of the turn
        var count = stroke.Points.Count;
        var radius = AnnotateStroke.WidthFor(_picture!.Height) * 0.5f * _fit.Scale;
        if (_vertices.Length < count * (Sides + 4))
        {
            _vertices = new MeshVertex[Math.Max(1024, count * 2) * (Sides + 4)];
            _indices = new ushort[Math.Max(1024, count * 2) * ((Sides - 2) * 3 + 6)];
        }
        int v = 0, n = 0, last = -1;
        for (var i = 0; i < count; i++)
        {
            var p = _fit.ToView(stroke.Points[i]);
            var from = i > 0 ? Direction(stroke.Points[i - 1], stroke.Points[i]) : Vector2.Zero;
            var to = i + 1 < count ? Direction(stroke.Points[i], stroke.Points[i + 1]) : Vector2.Zero;
            var turns = i == 0 || i + 1 == count || Vector2.Dot(from, to) < Sharp;
            if (turns)
            {
                for (var s = 0; s < Sides; s++)
                {
                    var (sin, cos) = MathF.SinCos(s * MathF.Tau / Sides);
                    _vertices[v + s] = Corner(p + new Vector2(cos, sin) * radius);
                    if (s < 2) continue;
                    _indices[n++] = (ushort)v;
                    _indices[n++] = (ushort)(v + s - 1);
                    _indices[n++] = (ushort)(v + s);
                }
                v += Sides;
            }
            // Along the line the ribbon's sides are shared; at a turn it ends and starts again.
            if (i > 0) last = Join(last, p, turns ? from : Vector2.Normalize(from + to), radius, ref v, ref n);
            if (i + 1 < count && turns) last = Side(p, to, radius, ref v);
        }
        Graphics.Draw(_vertices.AsSpan(0, v), _indices.AsSpan(0, n));

        static Vector2 Direction(Vector2 a, Vector2 b) => a == b ? Vector2.UnitX : Vector2.Normalize(b - a);

        static int Side(Vector2 p, Vector2 along, float radius, ref int v)
        {
            var side = new Vector2(-along.Y, along.X) * radius;
            _vertices[v] = Corner(p - side);
            _vertices[v + 1] = Corner(p + side);
            v += 2;
            return v - 2;
        }

        static int Join(int last, Vector2 p, Vector2 along, float radius, ref int v, ref int n)
        {
            var next = Side(p, along, radius, ref v);
            _indices[n++] = (ushort)last;
            _indices[n++] = (ushort)next;
            _indices[n++] = (ushort)(next + 1);
            _indices[n++] = (ushort)last;
            _indices[n++] = (ushort)(next + 1);
            _indices[n++] = (ushort)(last + 1);
            return next;
        }

        static MeshVertex Corner(Vector2 at) => new(at.X, at.Y, 0.5f, 0.5f, Color.White);
    }

    // "Saved", for a moment, over the application's own frame.
    private static void DrawOver()
    {
        if (_notice is { } notice)
        {
            _notice = null;
            _shownNotice = notice;
            _noticeLeft = NoticeSeconds;
        }
        if (_shownNotice == null) return;
        _noticeLeft -= Time.DeltaTime;
        if (_noticeLeft <= 0f || UI.Camera == null)
        {
            _shownNotice = null;
            return;
        }

        // The size it has on a 1080 pixel high window, in the application's own UI units.
        var unit = UI.ScreenSize.Y / 1080f;
        var size = Graphics.MeasureText(_shownNotice, FontSize * unit);
        var pad = new Vector2(16f, 9f) * unit;
        var at = new Vector2((UI.ScreenSize.X - size.X) * 0.5f, UI.ScreenSize.Y - size.Y - 56f * unit);
        using var _ = Graphics.PushState();
        Graphics.SetCamera(UI.Camera);
        Graphics.SetOpacity(Math.Clamp(_noticeLeft / 0.25f, 0f, 1f));
        Graphics.SetBlendMode(BlendMode.Alpha);
        if (_shader != null)
        {
            Graphics.SetLayer(NoticeLayer);
            Graphics.SetShader(_shader);
            Graphics.SetTexture(Graphics.WhiteTexture);
            Graphics.SetColor(BarColor);
            Graphics.Draw(new Rect(at.X - pad.X, at.Y - pad.Y, size.X + pad.X * 2f, size.Y + pad.Y * 2f));
        }
        Graphics.SetLayer(NoticeLayer + 1);
        Graphics.SetColor(Color.White);
        Graphics.MultiplyTransform(Matrix3x2.CreateTranslation(at));
        Graphics.DrawText(_shownNotice, FontSize * unit);
    }
}
