//
//  Known hand shapes by a person's angles (degrees: flex, side toward the thumb, roll), for the
//  tests and for `hand check --pose <shape>`: what a sound hand looks like in each.
//

namespace MeshConvert.Hands;

public static class HandShapes
{
    public static readonly string[] Names = ["flat", "fist", "point", "pinch", "grip"];

    public static Func<HandFinger, int, (float, float, float)?> Of(string shape) => (f, k) => shape switch
    {
        "flat" => f.Thumb ? Thumb(k, 10, 35, 5, 5) : (0, 0, 0),
        "fist" => f.Thumb ? Thumb(k, 40, 10, 30, 20) : Long(f, k, 75, 95, 45),
        "point" => f.Thumb ? Thumb(k, 40, 10, 30, 20) : f.Name == "index" ? (0, 0, 0) : Long(f, k, 75, 95, 45),
        "pinch" => f.Thumb ? Thumb(k, 50, 25, 25, 15) : f.Name == "index" ? Long(f, k, 45, 50, 25) : Long(f, k, 35, 45, 28),
        "grip" => f.Thumb ? Thumb(k, 65, 10, 20, 15) : Long(f, k, 50, 65, 35),
        _ => null,
    };

    // A closing finger leans toward the thumb's base: the ulnar fingers more (the cascade).
    private static (float, float, float) Long(HandFinger f, int k, float knuckle, float middle, float end) => k switch
    {
        0 => (knuckle, f.Name switch { "little" => 8, "ring" => 4, _ => 0 } * knuckle / 90, 0),
        1 => (middle, 0, 0),
        _ => (end, 0, 0),
    };

    private static (float, float, float) Thumb(int k, float outOfPalm, float wide, float knuckle, float end) => k switch
    {
        0 => (outOfPalm, wide, 0),
        1 => (knuckle, 0, 0),
        _ => (end, 0, 0),
    };
}
