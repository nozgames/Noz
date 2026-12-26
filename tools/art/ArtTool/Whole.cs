//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How clean the whole of a body is, in three numbers: planes that are not one even tone at rest, how much of it they are, and places where a
//  border isn't clean. `ready mend=` asks them after each step: one that mends its own place and cuts the rest to pieces is put back.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public readonly record struct Whole(int Planes, float Area, int Borders)
{
    private const float More = 1.02f;                   // of the area: less is the measure's own noise

    public static Whole Of(Model model, IReadOnlyList<MeshBacks.Sight> sights)
    {
        var leaks = new LeakRows(model, sights).Find([]).Where(l => l.Kind != LeakKind.Runs).ToArray();
        return new(leaks.Length, leaks.Sum(l => l.Area), new RoughRows(model, null).Told.Count);
    }

    // In words, "": it is no worse. More planes with less of them off their light is a large one that was parted.
    public string WorseThan(Whole was) => string.Join(", ", new[]
    {
        Planes > was.Planes && Area >= was.Area || Area > was.Area * More + 1e-4f ? FormattableString.Invariant($"planes that are not one even tone {was.Planes} -> {Planes}, {was.Area * 1e4f:0} -> {Area * 1e4f:0} cm2") : "",
        Borders > was.Borders ? $"places where a border isn't clean {was.Borders} -> {Borders}" : "",
    }.Where(s => s.Length > 0));
}
