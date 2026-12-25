//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a sheet's views lie on the mesh: as art.cfg [sheet] says (MeshConvert's ConceptLayout, the one place that
//  reads it), else guessed from the crown and the feet and then laid where most of the outline agrees, which a part
//  that is wrong does not move. A view drawn a little larger than the others, or beside its middle, is found the same
//  way, taken out, and said: that is the painter's, not the mesh's.
//

using System.Numerics;
using MeshConvert.Concept;

namespace NoZ.Art;

// One view of the sheet on one side of the mesh. Px: the sheet's pixels a metre.
public sealed class SheetView
{
    public required string Name;                        // front, left, back, right
    public required RectInt Figure;                     // on the sheet
    public required Flat Flat;
    public required List<Loop> Ours;                    // the mesh's outline, metres
    public List<Loop> Slits = [];                       // the same with the slits a sheet is too coarse for
    public required List<Loop> Theirs;                  // the sheet's, its pixels
    public float Px, Middle, Floor;
    public float Off;                                   // half of the outline is nearer than this, metres

    public Vector2 ToMetres(Vector2 pixel) => new((pixel.X - Middle) / Px, (Floor - pixel.Y) / Px);
    public Vector2 ToPixel(Vector2 metres) => new(Middle + metres.X * Px, Floor - metres.Y * Px);
    public Loop[] TheirsInMetres() => [.. Theirs.Select(l => new Loop([.. l.P.Select(ToMetres)], [.. l.N.Select(n => new Vector2(n.X, -n.Y))]))];
}

public sealed class SheetFit
{
    public const float SizeOff = 0.006f, ShiftOff = 0.004f;     // a view's size against the others', and metres beside its place, from which on it is said
    private const float Poor = 0.02f;                   // half of the outline is further off: too unlike to lie by its outline

    public readonly List<SheetView> Views = [];
    public readonly List<string> Words = [];            // where the views lie, and what of that is a guess
    public float Cut = float.MinValue;                 // a sheet of a head ends here, metres up: below it there is nothing to compare
    public bool Bust;                                   // a sheet of a head: its figures end far above the floor
    public bool Guessed, Lost;                          // Lost: a guess the outlines say nothing for

    // Points of all a sheet's outlines, found by place.
    public sealed class Near
    {
        private readonly Dictionary<(int, int), List<(Vector2 P, Vector2 N)>> _cells = [];
        private readonly float _cell;

        public Near(IEnumerable<Loop> loops, float cell)
        {
            _cell = cell;
            foreach (var loop in loops)
                for (var i = 0; i < loop.P.Length; i++)
                {
                    var key = Key(loop.P[i]);
                    if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = [];
                    list.Add((loop.P[i], loop.N[i]));
                }
        }

        private (int, int) Key(Vector2 p) => ((int)MathF.Floor(p.X / _cell), (int)MathF.Floor(p.Y / _cell));

        // The nearest point that faces the same way, not further than `most`.
        public (Vector2 P, Vector2 N)? Of(Vector2 p, Vector2 n, float most, float alike = 0.4f)
        {
            var (x, y) = Key(p);
            var best = most * most;
            (Vector2, Vector2)? found = null;
            for (var ring = 0; ring <= (int)MathF.Ceiling(most / _cell) && (ring - 1) * _cell * MathF.Abs(ring - 1) * _cell < best; ring++)
                for (var j = -ring; j <= ring; j++)
                    for (var i = -ring; i <= ring; i += Math.Abs(j) == ring || ring == 0 ? 1 : 2 * ring)
                        if (_cells.TryGetValue((x + i, y + j), out var list))
                            foreach (var (q, m) in list)
                                if (Vector2.DistanceSquared(p, q) is var d && d < best && Vector2.Dot(n, m) >= alike) (best, found) = (d, (q, m));
            return found;
        }
    }

    public SheetFit(SheetPicture sheet, PropertySet art, Standing standing, IReadOnlyList<Flat.Palette> palettes, Func<int, bool>? part, ConceptLayout? layout = null)
    {
        if (sheet.Figures.Count == 0) throw new ArtException("sheet: nothing but paper in it");
        try { layout ??= ConceptLayout.Read(art, Path.GetFileNameWithoutExtension(sheet.Path), sheet.Wide, sheet.High); }
        catch (ArgumentException e) { throw new ArtException(e.Message); }
        if (layout != null) Placed(sheet, layout, standing, palettes);
        else Guess(sheet, standing, palettes, part);
        if (Views.All(v => v.Off >= Poor * 0.6f)) Turned(sheet, standing, palettes);
    }

    // A mesh made elsewhere may look another way than the sheet's front, or stand between two ways. Told by turning
    // it round and laying its outlines on the figures; without art.cfg they are taken as front, left, back.
    private void Turned(SheetPicture sheet, Standing standing, IReadOnlyList<Flat.Palette> palettes)
    {
        var figures = Guessed ? sheet.Figures.Take(3).Select((f, i) => (Figure: f, Name: ConceptLayout.Names[i])).ToArray() : [.. Views.Select(v => (v.Figure, v.Name))];
        var theirs = figures.Select(f => sheet.Outlines(f.Figure)).ToArray();
        const int Step = 15;
        var off = new float[360 / Step];
        Parallel.For(0, off.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            var turned = standing.Turned(i * Step);
            // A palette remembers what it was asked: one each.
            var plain = palettes.Select(_ => new Flat.Palette(null)).ToArray();
            for (var f = 0; f < figures.Length; f++) off[i] += Lay(figures[f].Figure, theirs[f], InMetres(new Flat(turned, figures[f].Name, 200f, plain)), standing.Box).Off / figures.Length;
        });
        var best = Array.IndexOf(off, off.Min());
        if (best == 0 || off[best] > off[0] * 0.65f) return;
        var side = (best * Step) switch { 90 => "+x", 180 => "-z", 270 => "-x", var other => $"{other}" };
        Words.Add(FormattableString.Invariant($"THE MESH STANDS TURNED: with its side {best * Step} degrees from the front, toward its left, ahead its outlines lie {off[best] * 100:0.0} cm from the sheet's, as it is {off[0] * 100:0.0} cm. A model that looks to +z made anew: `MeshConvert glb ... --front {side}`{(off[(best + off.Length / 2) % off.Length] < off[best] * 1.1f ? "; its opposite side fits as well, an outline alone cannot tell the two" : "")}"));
    }

    public const float Every = 0.003f;
    public const float LeastLoop = 0.06f;               // metres: a smaller gap is looked for in the other's, and not told of

    private static SheetView ViewOf(SheetPicture sheet, string name, RectInt figure, Standing standing, IReadOnlyList<Flat.Palette> palettes, float px, List<Loop> theirs)
    {
        var flat = new Flat(standing, name, Math.Clamp(px * 2f, 700f, 1200f), palettes);
        return new SheetView { Name = name, Figure = figure, Flat = flat, Ours = InMetres(flat, 1.5f / px), Slits = InMetres(flat), Theirs = theirs };
    }

    public static List<Loop> InMetres(Flat flat, float slit = 0f) => [.. flat.Outline(Every, slit).Select(l => new Loop([.. l.P.Select(flat.ToMetres)], [.. l.N.Select(n => new Vector2(n.X, -n.Y))]))];

    // ---- as art.cfg says ----

    private void Placed(SheetPicture sheet, ConceptLayout layout, Standing standing, IReadOnlyList<Flat.Palette> palettes)
    {
        var made = new List<(SheetView View, (float Px, float Middle, float Floor)? Best)>();
        var bust = false;                               // a sheet of a head
        foreach (var at in layout.Views)
        {
            var its = sheet.Figures.Where(f => f.X < at.X1 && f.X + f.Width > at.X0).ToArray();
            if (its.Length == 0) { Words.Add($"[{layout.Section}] {at.Name}: no figure between columns {at.X0:0} and {at.X1:0} of this sheet"); continue; }
            var figure = its.MinBy(f => MathF.Abs(f.X + f.Width * 0.5f - at.Middle));
            var view = ViewOf(sheet, at.Name, figure, standing, palettes, at.Px, sheet.Outlines(figure));
            (view.Px, view.Middle, view.Floor) = (at.Px, at.Middle, at.Floor);
            var cut = view.ToMetres(new Vector2(0, figure.Y + figure.Height)).Y;
            bust |= cut > figure.Height / at.Px * 0.5f;
            if (cut > standing.Box.Min.Y + standing.Box.Size.Y * 0.08f)
            {
                Cut = MathF.Max(Cut, cut);
                view.Ours = Above(view.Ours, cut + 0.01f);
                view.Slits = Above(view.Slits, cut + 0.01f);
                // The line it is cut off by is no outline.
                view.Theirs = [.. view.Theirs.Select(l => Kept(l, i => l.N[i].Y < 0.7f || l.P[i].Y < figure.Y + figure.Height - 0.012f * at.Px)).Where(l => l.P.Length > 8)];
            }
            var fit = Settle(view, view.Ours, at.Px, at.Middle, at.Floor);
            made.Add((view, fit.Off < Poor ? (fit.Px, fit.Middle, fit.Floor) : null));
            Views.Add(view);
        }
        if (Views.Count == 0) throw new ArtException(string.Join("; ", Words));
        Words.Insert(0, FormattableString.Invariant($"the views lie as art.cfg [{layout.Section}] says: {string.Join(", ", Views.Select(v => $"{v.Name} at column {v.Middle:0}"))}, {Views[0].Px:0.#} pixels a metre, floor at row {Views[0].Floor:0}"));

        if (Cut > float.MinValue) Words.Add(FormattableString.Invariant($"the sheet ends {Cut:0.00} m up: the mesh is compared above that alone"));

        Bust = bust;
        // What most views agree on is the mesh's own size; what one has alone is the sheet's.
        var sizes = made.Where(m => m.Best != null).Select(m => (m.View, Size: m.Best!.Value.Px / m.View.Px)).ToArray();
        if (sizes.Length == 0) { Words.Add("the outlines are too unlike to see whether a view is drawn larger or beside its place"); Measure(); return; }
        // A head alone has too little outline to tell its size from its form: as large as it is written, unlike it is the mesh's.
        if (bust) sizes = [];
        var common = Common(sizes);
        if (MathF.Abs(common - 1f) >= SizeOff)
            Words.Add(FormattableString.Invariant($"all of the mesh is about {MathF.Abs(common - 1f) * 100:0.0} % too {(common > 1f ? "small" : "large")} for the sheet ({MathF.Abs(common - 1f) * standing.Box.Size.Y * 100:0.0} cm of its height): that is among the differences below. Is it the sheet that is larger: pixels = {Views[0].Px * common:0.#}"));
        foreach (var (view, best) in made)
        {
            if (best is not { } its) continue;
            var (own, was) = (bust ? 1f : its.Px / view.Px / common, (view.Px, view.Middle, view.Floor));
            var larger = MathF.Abs(own - 1f) >= SizeOff;
            var px = larger ? view.Px * own : view.Px;
            // Held at its size, where does it lie best?
            var fit = Settle(view, view.Ours, px, bust ? view.Middle : its.Middle, bust ? view.Floor : its.Floor, held: true);
            var (aside, up) = ((fit.Middle - view.Middle) / px, (view.Floor - fit.Floor) / px);
            var beside = MathF.Abs(aside) >= ShiftOff;
            var higher = MathF.Abs(up) >= ShiftOff;
            if (!larger && !beside && !higher) continue;
            var before = OffOf(view, view.Ours);
            (view.Px, view.Middle, view.Floor) = (px, beside || larger ? fit.Middle : view.Middle, higher || larger ? fit.Floor : view.Floor);
            // Nothing is taken out that does not make it fit clearly better; of a first draft nobody can say whose doing it is.
            if (OffOf(view, view.Ours) is var after && (after > before - MathF.Max(0.0007f, before * 0.2f) || after > (bust ? 0.003f : Poor))) { (view.Px, view.Middle, view.Floor) = was; continue; }
            Words.Add(Aside(view, larger ? own : 1f, beside ? aside : 0f, higher ? up : 0f, FormattableString.Invariant($"[{layout.Section}] {view.Name} = {view.Middle:0.#}, {view.Px:0.#}, {view.Floor:0.#}")));
        }
        Measure();
    }

    private static string Aside(SheetView view, float size, float aside, float up, string line)
    {
        var what = new List<string>();
        if (size != 1f) what.Add(FormattableString.Invariant($"drawn {MathF.Abs(size - 1f) * 100:0.0} % {(size > 1f ? "larger" : "smaller")} than the others"));
        if (aside != 0f) what.Add(FormattableString.Invariant($"{MathF.Abs(aside) * 100:0.0} cm further {(view.Name switch { "front" => aside > 0f ? "to his left" : "to his right", "back" => aside > 0f ? "to his right" : "to his left", "left" => aside > 0f ? "back" : "ahead", _ => aside > 0f ? "ahead" : "back" })}"));
        if (up != 0f) what.Add(FormattableString.Invariant($"{MathF.Abs(up) * 100:0.0} cm {(up > 0f ? "higher" : "lower")}"));
        return $"the {view.Name} view is {string.Join(", ", what)}: the sheet's doing, taken out below ({line})";
    }

    private static float Common((SheetView View, float Size)[] sizes)
    {
        if (sizes.Length == 0) return 1f;
        var sorted = sizes.Select(s => s.Size).Order().ToArray();
        return sorted.Length > 2 ? sorted[sorted.Length / 2] : sizes[0].Size;
    }

    private void Measure()
    {
        foreach (var view in Views) view.Off = OffOf(view, view.Ours);
    }

    // ---- without it ----

    private void Guess(SheetPicture sheet, Standing standing, IReadOnlyList<Flat.Palette> palettes, Func<int, bool>? part)
    {
        Guessed = true;
        var flats = ConceptLayout.Names.ToDictionary(n => n, n => new Flat(standing, n, 250f, palettes));
        var tries = new List<(int Figure, string Name, Laid Laid, float Unlike)>();
        var loops = sheet.Figures.Select(sheet.Outlines).ToArray();
        for (var f = 0; f < sheet.Figures.Count; f++)
            foreach (var (name, flat) in flats)
            {
                var ours = InMetres(flat);
                var whole = Lay(sheet.Figures[f], loops[f], ours, standing.Box);
                if (part != null && Only(flat, ours, part) is { Count: > 0 } some && whole.Off > 0.012f && Lay(sheet.Figures[f], loops[f], some, BoxOf(some), head: true) is var head && head.Off < whole.Off * 0.6f) whole = head;
                tries.Add((f, name, whole, whole.Off * 100f + Unlike(sheet, flat, whole) * 0.04f));
            }
        // Each figure is the side it is most like, each side the figure most like it; the first of two alike.
        var kept = tries.GroupBy(t => t.Figure).Select(g => g.MinBy(t => t.Unlike)).GroupBy(t => t.Name).Select(g => g.Where(t => t.Unlike < g.Min(o => o.Unlike) + 0.15f).MinBy(t => t.Figure)).OrderBy(t => t.Figure).ToArray();
        var top = kept.Where(k => k.Laid.Part).ToArray();
        // One size for all, but for a view that is clearly drawn at another.
        var sizes = kept.Select(k => (View: (SheetView)null!, Size: k.Laid.Px)).ToArray();
        var common = kept.Length > 2 ? Common(sizes) : sizes[0].Size;
        foreach (var k in kept)
        {
            var view = ViewOf(sheet, k.Name, sheet.Figures[k.Figure], standing, palettes, k.Laid.Px, loops[k.Figure]);
            var ours = k.Laid.Part && part != null ? Only(view.Flat, view.Ours, part) : view.Ours;
            var fit = k.Laid.Off < Poor ? Settle(view, ours, k.Laid.Px, k.Laid.Middle, k.Laid.Floor) : (k.Laid.Px, k.Laid.Middle, k.Laid.Floor, k.Laid.Off);
            (view.Px, view.Middle, view.Floor, view.Off) = fit;
            if (k.Laid.Part) view.Ours = ours;
            Views.Add(view);
        }
        common = Common([.. Views.Select(v => (v, v.Px))]);
        // Of a part one view alone shows too little to know its size and floor: what most of them say is tried on all.
        if (top.Length > 0 && Views.Count > 2)
        {
            var ground = Views.Select(v => v.Floor).Order().ToArray()[Views.Count / 2];
            foreach (var view in Views)
                if (Settle(view, view.Ours, common, view.Middle, ground, held: true) is var fit && fit.Off < MathF.Max(view.Off * 1.5f, 0.005f)) (view.Px, view.Middle, view.Floor, view.Off) = fit;
        }
        var apart = Views.Count > 1 && Views.Any(v => MathF.Abs(v.Px / common - 1f) >= SizeOff);
        foreach (var view in Views)
        {
            if (MathF.Abs(view.Px / common - 1f) < SizeOff && view.Off < Poor) (view.Px, view.Middle, view.Floor, view.Off) = Settle(view, view.Ours, common, view.Middle, view.Floor, held: true);
            else if (Views.Count > 1 && view.Off < Poor) Words.Add(Aside(view, view.Px / common, 0f, 0f, FormattableString.Invariant($"{view.Name} = {view.Middle:0.#}, {view.Px:0.#}, {view.Floor:0.#}")));
        }
        var floor = Views[0].Floor;
        var lines = string.Join("\n", Views.Select(v => FormattableString.Invariant($"  {v.Name} = {v.Middle:0.#}") + (MathF.Abs(v.Px / common - 1f) >= SizeOff || MathF.Abs(v.Floor - floor) > 0.003f * common ? FormattableString.Invariant($", {v.Px:0.#}, {v.Floor:0.#}") : "")));
        Lost = Views.All(v => v.Off >= Poor);
        var by = Lost ? "by feet and crown alone, the outlines are too unlike for more" : top.Length > 0 ? "a sheet of a part: laid where that part's outline fits best (`look sheet=<it> whole=<the sheet of the whole figure>`, without a mesh, knows it better)" : "by feet and crown, then where most of the outline agrees";
        Words.Insert(0, FormattableString.Invariant($"where the views lie is A GUESS, {by}. If the picture says it is right, write it into art.cfg, else correct it there:\n  [sheet]\n  size = {sheet.Wide}x{sheet.High}\n  pixels = {common:0.#}\n  floor = {floor:0.#}\n{lines}"));
        if (apart && Views.Count == 2) Words.Add("with two views nobody can tell which of the two is drawn at the wrong size: the first is taken as right");
        foreach (var f in Enumerable.Range(0, sheet.Figures.Count).Where(f => kept.All(k => k.Figure != f)))
            Words.Add($"figure {f + 1} from the left is one more {tries.Where(t => t.Figure == f).MinBy(t => t.Unlike).Name} view: not compared");
        if (Views[0].Name != "front" && Views.All(v => v.Name != "front")) Words.Add($"no view is like the mesh's front; the first is most like its {Views[0].Name}: if it is meant to be the front, the mesh stands turned");
    }

    private readonly record struct Laid(float Px, float Middle, float Floor, float Off, bool Part);

    public static List<Loop> Only(Flat flat, List<Loop> loops, Func<int, bool> part)
    {
        var some = new List<Loop>();
        foreach (var loop in loops)
        {
            var kept = Enumerable.Range(0, loop.P.Length).Where(i => flat.Near(flat.ToPixel(loop.P[i])) is >= 0 and var at && part(flat.Face[at])).ToArray();
            if (kept.Length > 8) some.Add(new Loop([.. kept.Select(i => loop.P[i])], [.. kept.Select(i => loop.N[i])]));
        }
        return some;
    }

    private static Loop Kept(Loop loop, Func<int, bool> keep) => Enumerable.Range(0, loop.P.Length).Where(keep).ToArray() is var its && its.Length == loop.P.Length ? loop : new Loop([.. its.Select(i => loop.P[i])], [.. its.Select(i => loop.N[i])]);
    private static List<Loop> Above(List<Loop> loops, float y) => [.. loops.Select(l => Kept(l, i => l.P[i].Y > y)).Where(l => l.P.Length > 8)];

    private static Box BoxOf(List<Loop> loops)
    {
        var box = Box.Empty;
        foreach (var p in loops.SelectMany(l => l.P)) box = box.With(new Vector3(p, 0f));
        return box;
    }

    // Tried at a few sizes and places by how far the mesh's outline is from the sheet's.
    private static Laid Lay(RectInt figure, List<Loop> theirs, List<Loop> ours, Box box, bool head = false)
    {
        var points = ours.SelectMany(l => l.P).ToArray();
        points = [.. points.Where((_, i) => i % Math.Max(points.Length / 260, 1) == 0)];
        float left = points.Min(p => p.X), right = points.Max(p => p.X), high = points.Max(p => p.Y), low = points.Min(p => p.Y);
        // How far each place round the figure is from its outline, in steps of a two hundredth of its height.
        var step = MathF.Max(figure.Height / 200f, 1f);
        const int Pad = 40;
        var (w, h) = ((int)(figure.Width / step) + 2 * Pad, (int)(figure.Height / step) + 2 * Pad);
        var far = new float[w * h];
        Array.Fill(far, 1e6f);
        foreach (var p in theirs.SelectMany(l => l.P))
            if (((int)((p.X - figure.X) / step) + Pad, (int)((p.Y - figure.Y) / step) + Pad) is var (i, j) && i >= 0 && j >= 0 && i < w && j < h) far[j * w + i] = 0f;
        for (var pass = 0; pass < 2; pass++)
            for (var n = 0; n < far.Length; n++)
            {
                var at = pass == 0 ? n : far.Length - 1 - n;
                var (x, y, d) = (at % w, at / w, pass == 0 ? -1 : 1);
                void By(int i, int j, float cost) { if (i >= 0 && j >= 0 && i < w && j < h) far[at] = MathF.Min(far[at], far[j * w + i] + cost); }
                By(x + d, y, 1f); By(x, y + d, 1f); By(x + d, y + d, 1.414f); By(x - d, y + d, 1.414f);
            }
        var first = figure.Height / (high - low);
        Laid best = new(first, figure.X + figure.Width * 0.5f - (left + right) * 0.5f * first, figure.Y + figure.Height + low * first, float.MaxValue, head);
        for (var size = head ? 0.36f : 0.92f; size < 1.085f; size += head ? 0.03f : 0.02f)
        {
            var px = first * size;
            var middle = figure.X + figure.Width * 0.5f - (left + right) * 0.5f * px;
            var crown = figure.Y + high * px;           // the floor's row by the crown; a part's sheet is cut off below
            var foot = figure.Y + figure.Height + low * px;
            foreach (var floor in head ? [crown - 0.01f * px, crown, crown + 0.01f * px] : new[] { foot, (foot + crown) * 0.5f, crown })
                for (var aside = -0.14f; aside <= 0.141f; aside += 0.01f)
                {
                    var (sum, at) = (0f, middle + aside * px);
                    foreach (var p in points)
                    {
                        var (i, j) = ((int)((at + p.X * px - figure.X) / step) + Pad, (int)((floor - p.Y * px - figure.Y) / step) + Pad);
                        sum += i < 0 || j < 0 || i >= w || j >= h ? 0.06f : MathF.Min(far[j * w + i] * step / px, 0.06f);
                    }
                    if (sum / points.Length < best.Off) best = new Laid(px, at, floor, sum / points.Length, head);
                }
        }
        return best;
    }

    // How unlike the colours are, 0 to 60: what tells a front from a back.
    private static float Unlike(SheetPicture sheet, Flat flat, Laid laid)
    {
        var (sum, count) = (0f, 0);
        for (var y = 4; y < flat.High; y += 5)
            for (var x = 4; x < flat.Wide; x += 5)
            {
                if (flat.Face[y * flat.Wide + x] < 0) continue;
                var m = flat.ToMetres(new Vector2(x, y));
                var (i, j) = ((int)(laid.Middle + m.X * laid.Px), (int)(laid.Floor - m.Y * laid.Px));
                if (i < 0 || j < 0 || i >= sheet.Wide || j >= sheet.High) continue;
                var d = sheet.Lab[j * sheet.Wide + i] - flat.Lab[y * flat.Wide + x];
                sum += MathF.Min(new Vector3(d.X * 0.5f, d.Y, d.Z).Length(), 60f);
                count++;
            }
        return count == 0 ? 60f : sum / count;
    }

    // ---- laid by the outline ----

    // From a place near the right one to where most of the outline lies on the other's. Heights are told by what is
    // level, the middle by what is upright; what is far off has less and less to say.
    private static (float Px, float Middle, float Floor, float Off) Settle(SheetView view, List<Loop> ours, float px, float middle, float floor, bool held = false)
    {
        var near = new Near(view.Theirs, MathF.Max(px * 0.01f, 2f));
        var (p, n) = (ours.SelectMany(l => l.P).ToArray(), ours.SelectMany(l => l.N).ToArray());
        var hit = new (bool Is, float X, float Y)[p.Length];
        for (var pass = 0; pass < 24; pass++)
        {
            var trust = MathF.Max(0.02f * MathF.Pow(0.8f, pass), 0.0025f) * px;
            Match(near, p, n, hit, px, middle, floor);
            // Rows: floor - y * px. How much of it is another size, how much another floor.
            double ww = 0, wy = 0, wyy = 0, wr = 0, wyr = 0, sw = 0, sr = 0;
            for (var i = 0; i < p.Length; i++)
            {
                if (!hit[i].Is || MathF.Abs(n[i].Y) < 0.6f) continue;
                var r = hit[i].Y;
                var w = 1.0 / (1.0 + r * r / (trust * trust)) / (1.0 + r * r / (trust * trust));
                ww += w; wy += w * -p[i].Y; wyy += w * p[i].Y * p[i].Y; wr += w * r; wyr += w * -p[i].Y * r;
            }
            var det = ww * wyy - wy * wy;
            if (ww < 1e-6) break;
            var bigger = held || det < 1e-6 * ww * ww ? 0.0 : (ww * wyr - wy * wr) / det;
            var lower = (wr - wy * bigger) / ww;
            for (var i = 0; i < p.Length; i++)
            {
                if (!hit[i].Is || MathF.Abs(n[i].X) < 0.6f) continue;
                var r = hit[i].X - p[i].X * (float)bigger;
                var w = 1.0 / (1.0 + r * r / (trust * trust)) / (1.0 + r * r / (trust * trust));
                sw += w; sr += w * r;
            }
            var aside = sw > 1e-6 ? sr / sw : 0;
            (px, floor, middle) = (px + (float)bigger, floor + (float)lower, middle + (float)aside);
            if (pass > 10 && Math.Abs(bigger) < 0.002 && Math.Abs(lower) < 0.002 && Math.Abs(aside) < 0.002) break;
        }
        var (was, wasMiddle, wasFloor) = (view.Px, view.Middle, view.Floor);
        (view.Px, view.Middle, view.Floor) = (px, middle, floor);
        var off = OffOf(view, ours);
        (view.Px, view.Middle, view.Floor) = (was, wasMiddle, wasFloor);
        return (px, middle, floor, off);
    }

    // How far each point is from the sheet's outline along its row and along its column, in the sheet's pixels.
    private static void Match(Near near, Vector2[] p, Vector2[] n, (bool, float, float)[] hit, float px, float middle, float floor) =>
        Parallel.For(0, p.Length, i =>
        {
            var at = new Vector2(middle + p[i].X * px, floor - p[i].Y * px);
            var normal = new Vector2(n[i].X, -n[i].Y);
            if (near.Of(at, normal, 0.06f * px, 0.7f) is not { } its) { hit[i] = default; return; }
            var d = Vector2.Dot(its.P - at, its.N);
            hit[i] = (true, MathF.Abs(its.N.X) > 0.3f ? d / its.N.X : 0f, MathF.Abs(its.N.Y) > 0.3f ? d / its.N.Y : 0f);
        });

    // Half of the outline lies nearer than this to the sheet's, in metres.
    private static float OffOf(SheetView view, List<Loop> ours)
    {
        var near = new Near(view.Theirs, MathF.Max(view.Px * 0.01f, 2f));
        var all = ours.SelectMany(l => l.P.Zip(l.N)).ToArray();
        if (all.Length == 0) return 1f;
        var off = new float[all.Length];
        Parallel.For(0, all.Length, i =>
        {
            var at = view.ToPixel(all[i].First);
            off[i] = near.Of(at, new Vector2(all[i].Second.X, -all[i].Second.Y), 0.06f * view.Px) is { } its ? MathF.Abs(Vector2.Dot(its.P - at, its.N)) / view.Px : 0.06f;
        });
        Array.Sort(off);
        return off[off.Length / 2];
    }
}
