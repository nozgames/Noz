//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public static class EditorCursor
{
    private static SpriteCursor? _cursor;
    private static SystemCursor _systemCursor;

    internal static void Init()
    {
        Cursor.Shader = EditorAssets.Shaders.Sprite;
    }

    public static void SetArrow() => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorArrow));
    public static void SetMove() => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorMove));
    public static void SetScale() => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorScale));
    public static void SetScale(float rotation) => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorScale, rotation: rotation));

    internal static void SetScale(SpritePathHandle handle, float selectionRotation)
    {
        var rotation = handle switch
        {
            SpritePathHandle.ScaleTop or SpritePathHandle.ScaleBottom => selectionRotation + MathF.PI / 2f,
            SpritePathHandle.ScaleLeft or SpritePathHandle.ScaleRight => selectionRotation,
            SpritePathHandle.ScaleTopLeft or SpritePathHandle.ScaleBottomRight => selectionRotation + MathF.PI / 4f,
            SpritePathHandle.ScaleTopRight or SpritePathHandle.ScaleBottomLeft => selectionRotation - MathF.PI / 4f,
            _ => selectionRotation,
        };
        SetScale(rotation);
    }

    public static void SetRotate() => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorRotate));
    public static void SetRotate(float rotation) => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorRotate, rotation: rotation));

    internal static void SetRotate(SpritePathHandle handle, float selectionRotation)
    {
        var rotation = handle switch
        {
            SpritePathHandle.RotateBottomRight => selectionRotation,
            SpritePathHandle.RotateBottomLeft => selectionRotation + MathF.PI / 2f,
            SpritePathHandle.RotateTopLeft => selectionRotation + MathF.PI,
            SpritePathHandle.RotateTopRight => selectionRotation - MathF.PI / 2f,
            _ => selectionRotation,
        };
        SetRotate(rotation);
    }

    public static void SetDropper() => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorDropper));

    public static void SetPen() => SetSprite(new SpriteCursor(EditorAssets.Sprites.CursorPen));

    public static void SetCrosshair() => SetSystem(SystemCursor.Crosshair);

    // The cursor the workspace's scene got last frame (for automation: a screenshot doesn't show
    // it): a sprite cursor's name or a SystemCursor.
    private static SpriteCursor? _sceneCursor;
    private static SystemCursor _sceneSystemCursor;
    public static string SceneCursor => _sceneCursor is { } cursor ? cursor.Sprite.Name : _sceneSystemCursor.ToString();

    public static void Begin()
    {
        (_sceneCursor, _sceneSystemCursor) = (_cursor, _systemCursor);
        if (_cursor.HasValue)
            ElementTree.BeginCursor(_cursor.Value);
        else
            ElementTree.BeginCursor(_systemCursor);
    }

    public static void End()
    {
        ElementTree.EndCursor();
        SetArrow();
    }

    private static void SetSprite(SpriteCursor cursor)
    {
        _cursor = cursor;
        _systemCursor = SystemCursor.None;
    }

    public static void SetSystem(SystemCursor cursor)
    {
        _cursor = null;
        _systemCursor = cursor;
    }    
}
