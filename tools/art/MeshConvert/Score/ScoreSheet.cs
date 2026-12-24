//
//  One picture of the worst places a score tool found: a close-up a spot (RigDoctor.Crop: the
//  posed surface, the place marked in red, its rank, kind, part and clip:frame), four across; or
//  plain (Plain: no wire, no red on the surface, a ring round the place), as a player sees it.
//

namespace MeshConvert.AutoRig;

public static class ScoreSheet
{
    public static Canvas Of(Rigged rig, List<Fault> spots, string title, int size = 320, bool plain = false)
    {
        var tiles = new List<Canvas>();
        for (var k = 0; k < spots.Count; k++) tiles.Add(plain ? Plain(rig, spots[k], k + 1, size) : RigDoctor.Crop(rig, spots[k], k + 1, size));
        if (tiles.Count == 0) tiles.Add(RigRender.Shot(rig, RigRender.NamedView(rig, "front"), new ShotOptions { Width = size, Height = size, Caption = "nothing found" }));
        return RigRender.Sheet(title, tiles, Math.Min(4, tiles.Count));
    }

    // The spot as a player would see it: the posed surface without its wire, a ring round the place
    // (off the surface, so the fault itself is not drawn over), from the spot's own view.
    public static Canvas Plain(Rigged rig, Fault fault, int rank, int size = 420)
    {
        var view = RigDoctor.LookFrom(rig, fault);
        var number = FormattableString.Invariant($" {fault.Value:+0.00;-0.00}");
        var o = new ShotOptions
        {
            Width = size, Height = size, Positions = fault.Posed?.P, Heads = fault.Posed?.Heads, Tails = fault.Posed?.Tails, Bones = false, Wire = false, CaptionScale = 2,
            Caption = string.Join('\n', $"{rank} {fault.Level.ToUpperInvariant()} {fault.Joint}", $"{fault.Kind}{number}", fault.Where),
            Rings = [(fault.Look ?? fault.At, size * Math.Clamp(fault.Radius / MathF.Max(1e-4f, view.Radius) * 0.5f, 0.06f, 0.3f))],
        };
        return RigRender.Shot(rig, view, o);
    }
}
