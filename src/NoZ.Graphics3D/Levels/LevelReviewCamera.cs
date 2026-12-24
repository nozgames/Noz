//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level's review views: each marker whose name begins with Prefix (qa_) is a spot a player stands on
//  (its position is the feet, its yaw where they look) with an optional `pitch` (up is positive) and vertical field of
//  view `fov` in its properties, degrees. What photographs them (the game) and what measures
//  through them (the editor's `level shots`) read them here, so both see the same view. How high
//  the eye is above the feet is the project's: editor.cfg `[review] eye_height`, metres.
//
//  A level's picture camera is the one marker named PictureName (camera_portal), the same properties but placed at the
//  eye itself: what the level's picture is taken from (Picture; docs/LevelFormat.md "The
//  picture camera").
//
//  A project with other names sets both as it starts, and in editor.cfg `[review] views` and `picture`.
//
//  For tools and diagnostics: it allocates.
//

using System.Globalization;
using System.Numerics;

namespace NoZ;

public readonly record struct LevelReviewCamera(string Name, Vector3 Eye, float Pitch, float Yaw, float FieldOfView)
{
    public const string DefaultPrefix = "qa_", DefaultPictureName = "camera_portal";
    public static string Prefix { get; set; } = DefaultPrefix;
    public static string PictureName { get; set; } = DefaultPictureName;
    public const string ConfigSection = "review", EyeHeightKey = "eye_height";
    public const float DefaultFieldOfView = 62f;
    public const float MinFieldOfView = 10f, MaxFieldOfView = 130f;
    public const float MaxPitch = 89f;

    private const float Deg = 180f / MathF.PI;

    public Vector3 Forward
    {
        get
        {
            var (yaw, pitch) = (Yaw / Deg, Pitch / Deg);
            return new Vector3(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
        }
    }

    // From eye with `point` in the middle of the picture.
    public static LevelReviewCamera LookingAt(string name, Vector3 eye, Vector3 point, float fieldOfView)
    {
        var to = point - eye;
        return new LevelReviewCamera(name, eye, MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()) * Deg, MathF.Atan2(-to.X, -to.Z) * Deg, fieldOfView);
    }

    // The same eye turned to a width x height (m) at `point`, which fills about a third of a 16:9 picture.
    public LevelReviewCamera CloseUp(Vector3 point, float width, float height)
    {
        var tall = 3f * MathF.Max(height, width * 9f / 16f);
        var angle = 2f * MathF.Atan2(tall * 0.5f, Vector3.Distance(Eye, point)) * Deg;
        return LookingAt(Name, Eye, point, Math.Clamp(angle, MinFieldOfView, DefaultFieldOfView));
    }

    // Every review marker's view, by name. One that doesn't read is left out and said why.
    public static List<LevelReviewCamera> Of(IEnumerable<LevelMarker> markers, float eyeHeight, List<string> problems)
    {
        var cameras = new List<LevelReviewCamera>();
        foreach (var marker in markers.OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            if (!marker.Name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (Read(marker, eyeHeight, problems) is { } camera) cameras.Add(camera);
        }
        return cameras;
    }

    // The level's picture camera, or null: no such marker, or one that doesn't read (said why).
    public static LevelReviewCamera? Picture(IEnumerable<LevelMarker> markers, List<string> problems)
    {
        foreach (var marker in markers)
            if (marker.Name.Equals(PictureName, StringComparison.OrdinalIgnoreCase))
                return Read(marker, 0f, problems);
        return null;
    }

    private static LevelReviewCamera? Read(in LevelMarker marker, float eyeHeight, List<string> problems)
    {
        if (View(marker.GetProperty("pitch"), marker.GetProperty("fov")) is var (pitch, fov))
            return new LevelReviewCamera(marker.Name, marker.Position + Vector3.UnitY * eyeHeight, pitch, marker.Yaw, fov);
        problems.Add($"Invalid pitch or fov on {marker.Name}");
        return null;
    }

    // A camera marker's `pitch` and `fov` as written (null: absent, the default), or null: no view.
    public static (float Pitch, float FieldOfView)? View(string? pitchText, string? fovText)
    {
        var pitch = Number(pitchText, 0f);
        var fov = Number(fovText, DefaultFieldOfView);
        return !float.IsFinite(pitch) || MathF.Abs(pitch) > MaxPitch || !float.IsFinite(fov) || fov is < MinFieldOfView or > MaxFieldOfView
            ? null : (pitch, fov);

        static float Number(string? text, float otherwise) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : otherwise;
    }
}
