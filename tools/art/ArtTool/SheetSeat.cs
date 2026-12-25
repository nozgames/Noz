//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a head sits: a sheet's own 0 is its figure's ankles, not the skeleton the game's characters share. The chin
//  and the nose of its side view are held against those of the approved characters with a face like it, and the shift is given.
//

using System.Numerics;

namespace NoZ.Art;

public static class SheetSeat
{
    private const float Row = 0.002f;                   // metres from one height to the next
    private const int Most = 5;                         // approved ones told of

    // Places of a face from the side: forward and up.
    public readonly record struct Marks(Vector2 Throat, Vector2 Chin, Vector2 Nose);

    // front: how far forward the figure goes at a height, NaN where it has nothing.
    public static Marks? Of(Func<float, float> front, float low, float high)
    {
        var n = (int)((high - low) / Row);
        if (n < 20) return null;
        var line = new float[n];
        for (var i = 0; i < n; i++) line[i] = front(low + i * Row);
        Vector2 At(int i) => new(line[i], low + i * Row);
        // Up from the chest: back to the throat, out to the chin, then the first place that stands out over it.
        var throat = 0;
        var k = 0;
        for (; k < n; k++)
        {
            if (float.IsNaN(line[k])) return null;
            if (line[k] < line[throat]) throat = k;
            else if (line[k] > line[throat] + 0.012f) break;
        }
        var chin = k;
        for (; k < n && !float.IsNaN(line[k]); k++)
            if (line[k] > line[chin] + 0.0015f) chin = k;
            else if (k - chin > (int)(0.012f / Row)) break;
        if (k >= n || float.IsNaN(line[k])) return null;
        var nose = chin;
        for (k = chin; k < n && (k - chin) * Row < 0.16f && !float.IsNaN(line[k]); k++)
            if (line[k] > line[nose]) nose = k;
            else if (line[nose] > line[chin] + 0.004f && line[k] < line[nose] - 0.004f) return new Marks(At(throat), At(chin), At(nose));
        return null;
    }

    // Of an approved character, as it stands at rest.
    private static Marks? Of(Model model)
    {
        var mesh = model.Whole.Mesh;
        if (mesh.Bones.FindIndex(b => Where.Said(b.Name) == "head") is not (>= 0 and var head)) return null;
        var standing = new Standing(model);
        var joint = standing.FromFile(mesh.Bones[head].Head).Y;
        var flat = new Flat(standing, "left", 500f, [.. standing.Surfaces.Select(_ => new Flat.Palette(null))]);
        return Of(y =>
        {
            var row = (int)flat.ToPixel(new Vector2(0f, y)).Y;
            if (row >= 0 && row < flat.High)
                for (var x = 0; x < flat.Wide; x++) if (flat.Face[row * flat.Wide + x] >= 0) return -flat.ToMetres(new Vector2(x, row)).X;
            return float.NaN;
        }, joint - 0.05f, standing.Box.Max.Y);
    }

    // sign: +1 for a view whose front is to the picture's right. shifted: the view's column when it is moved so far forward.
    public static string Said(Studio studio, SheetPicture sheet, RectInt figure, Func<Vector2, Vector2> metres, float sign, Func<float, string> shifted, float low, float high, string from)
    {
        if (Of(y =>
            {
                // The row of that height: the view is upright, so any column says it.
                var a = metres(new Vector2(0, figure.Y)).Y;
                var row = figure.Y + (int)((a - y) / (a - metres(new Vector2(0, figure.Y + 1)).Y));
                if (row < 0 || row >= sheet.High) return float.NaN;
                for (var i = 0; i < figure.Width; i++)
                {
                    var x = sign > 0f ? figure.X + figure.Width - 1 - i : figure.X + i;
                    if (x >= 0 && x < sheet.Wide && sheet.Figure[row * sheet.Wide + x]) return metres(new Vector2(x + 0.5f, row)).X * sign;
                }
                return float.NaN;
            }, low + 0.004f, high) is not { } its) return "where this head sits on the game's skeleton is not told: its side view shows no throat, chin and nose one after the other. Look at it worn (`look <the body> clip=run`) before the other faces are made";
        var all = new List<(string Name, Marks Marks)>();
        foreach (var name in Approved.Kinds(studio.Game).Values.SelectMany(k => k).Where(n => !n.Contains(':')).Select(n => Approved.Split(n).Clip).Distinct().Take(12))
        {
            try { if (studio.Model(name, from) is { Rigged: true } model && Of(model) is { } marks) all.Add((name, marks)); }
            catch (ArtException) { }                    // one that is no longer there says nothing
        }
        // Those with a face like it: a muzzle's nose is somewhere else.
        static float Out(Marks m) => m.Nose.X - m.Chin.X;
        var found = all.Where(m => MathF.Abs(Out(m.Marks) - Out(its)) < 0.03f).OrderBy(m => MathF.Abs(Out(m.Marks) - Out(its))).Take(Most).Select(m => (m.Name, Nose: m.Marks.Nose - its.Nose, Chin: m.Marks.Chin - its.Chin)).ToArray();
        if (found.Length == 0) return "";
        // The throat is told of no one: a collar hides it.
        // The middle one of them: a single one that stoops or leans pulls at no average.
        var each = found.Select(f => (f.Nose.X + f.Chin.X) * 0.5f).Order().ToArray();
        var by = (each[(each.Length - 1) / 2] + each[each.Length / 2]) * 0.5f;
        string Way(Vector2 d) => FormattableString.Invariant($"{MathF.Abs(d.X) * 100:0.0} cm {(d.X > 0f ? "ahead" : "back")} and {MathF.Abs(d.Y) * 100:0.0} {(d.Y > 0f ? "higher" : "lower")}");
        var beside = $"beside its own, the approved with a face like it have: {string.Join("; ", found.Select(f => $"{f.Name} the nose {Way(f.Nose)}, the chin {Way(f.Chin)}"))}";
        return MathF.Abs(by) < 0.008f ? beside + ". It sits as theirs do"
            : FormattableString.Invariant($"{beside}. THE SHEET'S 0 IS NOT THE GAME'S SKELETON: with {shifted(by)} in art.cfg all of it lies {MathF.Abs(by) * 100:0.0} cm further {(by > 0f ? "ahead" : "back")}, in the middle of theirs, which are {(each[^1] - each[0]) * 100:0.0} cm apart. Do it before the first corner is made, and look at it worn before the other faces");
    }
}
