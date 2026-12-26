//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check for effects. Broken is a fact in any style: refused particles, nothing to see. Unlike the
//  approved ones is what the game's guide says (Style): shapes, palette, the limits of its group, too
//  weak as well as too strong, and the version that was approved. What nobody has judged is named.
//

using System.Numerics;
using System.Text;
using NoZ.Diagnostics;

namespace NoZ.Art;

public sealed class Judged
{
    public readonly List<string> Broken = [], Unlike = [], See = [], Unknown = [];
    public Film? Worst;                                 // where the first of them is seen
    public bool Unseen;                                 // nothing to judge: art.cfg doesn't say where it plays or how it goes
    public bool Good => Broken.Count == 0 && Unlike.Count == 0;

    public void Is(List<string> what, string words, Film? film = null)
    {
        what.Add(words);
        Worst ??= film;
    }
}

public static class EffectCheck
{
    private const int Told = 5, ToldOfMany = 2, Pictured = 4;
    private const float Same = 0.012f;                  // of a colour's 1, any channel: rounded, no other colour
    private const float Burnt = 0.3f, Bright = 1.2f, Stroke = 1f / 3f, Speck = 3f, Fills = 0.25f;

    public static Answer Run(Studio studio, string[] names, Args args)
    {
        foreach (var other in new[] { "with", "without", "camera", "beside", "since", "clip", "poses" })
            if (args.Has(other)) throw new ArtException($"`{other}` is for meshes; `compare` says what is different in an effect, art.cfg [vfx <name>] group which approved ones it is held against");
        var several = names.Length > 1;
        var (text, good, unseen, missed, broken) = (new StringBuilder(), new List<string>(), new List<string>(), 0, 0);
        var (unjudged, strong) = (new List<string>(), new List<string>());
        var pictured = new List<(string Name, Film Now, Film? Approved)>();
        var used = new List<Shown>();
        if (names.All(Filmed.Means)) EffectSheet.Refuse(args);
        var opened = new List<Shown>();
        // The game's moments in one start of it; a file that can't be read stops no other.
        if (names.Where(Filmed.Means).ToArray() is { Length: > 0 } moments) opened.AddRange(Shown.Open(studio, moments, args));
        foreach (var name in names.Where(n => !Filmed.Means(n)))
            try { opened.AddRange(Shown.Open(studio, [name], args)); }
            catch (Exception e) when (several) { Missed(name, e); }
        several |= opened.Count > 1;
        foreach (var effect in opened)
        {
            var (at, seen, was) = (text.Length, pictured.Count, (missed, broken));
            try { One(effect); }
            catch (Exception e) when (several)
            {
                text.Length = at;
                pictured.RemoveRange(seen, pictured.Count - seen);
                (missed, broken) = was;
                unseen.Remove(effect.Name);
                Missed(effect.Name, e);
            }
        }

        // One that can't be looked at takes no other along.
        void Missed(string name, Exception e) { text.Append($"{name}: {Unforeseen.Tell($"check {name}", e).Replace("\n- ", " ")}\n"); missed++; }

        void One(Shown effect)
        {
            var name = effect.Name;
            used.Add(effect);
            var films = Strength.Films(studio, [effect], args.Text("light"));
            var judged = Of(effect, films);
            if (effect is Filmed made) Played(studio, made, judged, args);
            var approved = effect is Effect file ? Against(studio, file, films, judged, args) : [];
            if (approved.Count > 0) used.Add(approved[0].Shown);

            if (judged.Broken.Count > 0) broken++;
            if (judged.Unseen) missed++;
            if (judged.Unseen && several) unseen.Add(name);
            if (judged.Good && judged.Unseen && several) return;
            if (judged.Good && several) { (effect is Filmed ? strong : effect.Rows.Length > 0 ? good : unjudged).Add(judged.See.Count > 0 ? $"{name} (look at it: {judged.See[0]})" : name); return; }
            text.Append($"{name}: {(judged.Broken.Count > 0 ? "broken" : judged.Unseen ? "NOT SEEN, only its file is looked at" : judged.Unlike.Count > 0 ? "" : "nothing broken")}{(judged.Unlike.Count > 0 ? $"{(judged.Broken.Count > 0 || judged.Unseen ? "; " : "")}unlike the approved ones in {Steps.Of(judged.Unlike.Count, "things")}" : "")}\n");
            var most = several ? ToldOfMany : Told;
            foreach (var one in judged.Broken.Take(most)) text.Append($"- {one}\n");
            if (judged.Broken.Count > most) text.Append($"and {judged.Broken.Count - most} more that are broken{(several ? $": check {name}" : $": {string.Join("; ", judged.Broken.Skip(most))}")}\n");
            most = Math.Max(most - judged.Broken.Count, 1);
            if (judged.Unlike.Count > 0) text.Append($"unlike the approved ones{(effect.Style is { } style ? $" ({style.File}{(effect.Rows.Length > 0 ? $", {effect.Group}" : "")})" : "")}:\n");
            foreach (var one in judged.Unlike.Take(most)) text.Append($"- {one}\n");
            if (judged.Unlike.Count > most) text.Append($"and {judged.Unlike.Count - most} more{(several ? $": check {name}" : $": {string.Join("; ", judged.Unlike.Skip(most))}")}\n");
            if (judged.Worst is { } worst) pictured.Add((name, worst, approved.Find(f => f.Seen.Name == worst.Seen.Name)));
            if (several && judged.See.Count + judged.Unknown.Count > 0) text.Append($"held back: {judged.See.Count} to look at, {judged.Unknown.Count} not known: check {name}\n");
            if (several) return;
            if (judged.See.Count > 0) text.Append($"look at it: {string.Join("; ", judged.See)}\n");
            if (judged.Unknown.Count > 0) text.Append($"not known: {string.Join("; ", judged.Unknown)}\n");
            foreach (var film in films) text.Append(film.Line()).Append('\n');
            foreach (var note in EffectSheet.Notes(studio, [effect], args)) text.Append(note).Append('\n');
            if (judged.Worst == null) pictured.Add((name, films[0], approved.Find(f => f.Seen.Name == films[0].Seen.Name)));
        }
        if (good.Count > 0) text.Append($"nothing broken, nothing unlike: {Look.Few([.. good], 60)}\n");
        if (unjudged.Count > 0) text.Append($"nothing broken, how strong not judged (in no group of a guide): {Look.Few([.. unjudged], 60)}\n");
        if (strong.Count > 0) text.Append($"moments with nothing broken and nothing unlike in what the film can say; `check` one for what isn't judged of it: {Look.Few([.. strong], 60)}\n");
        if (unseen.Count > 0) text.Append($"NOT SEEN, only their files looked at: art.cfg doesn't say where they play (`[vfx <name>] at = 0,1,0`) or how they move (`travel = 8,0.5`): {Look.Few([.. unseen], 60)}\n");
        var answer = new Answer { Text = text.ToString().TrimEnd(), Failed = opened.Count == 0, Code = missed > 0 ? 2 : broken > 0 ? 1 : 0 };
        if (args.Flag("picture") && pictured.Count > 0) answer.Pictures.Add(EffectSheet.Held(studio, [.. pictured.Take(Pictured)], args));
        EffectSheet.Retire(studio, used);
        return answer;
    }

    // Beside the version that was approved, when there is one and it is another.
    private static List<Film> Against(Studio studio, Effect effect, List<Film> films, Judged judged, Args args)
    {
        if (effect.Approved is not { } commit) return [];
        Effect approved;
        try { approved = studio.Effect($"{effect.File}@{commit}", args.Has("strength") ? args.With("strength", FormattableString.Invariant($"{effect.Setting.Strength}")) : args); }
        catch (ArtException e) { judged.Unknown.Add($"how strong the approved one is: {e.Message.Split('\n')[0]}"); return []; }
        if (approved.Source.ToText() == effect.Source.ToText() || judged.Unseen) return [];
        var before = Strength.Films(studio, [approved], args.Text("light"));
        for (var i = 0; i < films.Count; i++)
            if (Strength.Judge(before[i], films[i], out var words) != Strength.Verdict.Alike) judged.Is(judged.Unlike, $"approved in {commit}: {words}", films[i]);
        return before;
    }

    // All that is seen without the approved version.
    public static Judged Of(Shown effect, List<Film> films)
    {
        var judged = new Judged();
        if (effect.Dropped > 0) judged.Is(judged.Broken, $"{effect.Dropped} particles or trails were refused, it asks for more than it may have");
        if (films.All(f => f.Course.Largest <= 0f) && effect.Unplaced)
        {
            judged.Unseen = true;
            judged.Unknown.Add("how it looks, nothing of it is seen: " + effect.Why);
        }
        else if (films.All(f => f.Course.Largest <= 0f)) judged.Is(judged.Broken, "nothing of it is seen: " + effect.Why, films[0]);
        else foreach (var film in films)
        {
            if (film.Course.Largest <= 0f) judged.Is(effect.Rows.Length > 0 ? judged.Broken : judged.See, $"nothing of it is seen {From(film)}", film);
            if (!film.Seen.Own && effect is Effect { Setting.Owner.Length: > 0 } && film.Course.Owner <= 0f) judged.Unknown.Add($"its size {From(film)}: its owner is not to be seen from there");
        }
        if (effect is Effect file) MadeOf(file, films, judged);
        Grouped(effect, judged);
        var open = new List<(string What, string From)>();
        foreach (var film in films) Held(film, judged, open);
        foreach (var same in open.GroupBy(o => o.What)) judged.Unknown.Add($"whether {same.Key} {(same.Key.Contains(',') ? "are" : "is")} right {string.Join(" and ", same.Select(o => o.From).Distinct())}, nobody has judged it");
        return judged;
    }

    private static string From(Film film) => film.Seen.Own ? "in one's own view" : $"from {film.Seen.Name}";

    // The effects a moment played, each by its file as it is now; what the game drew by itself nobody has judged.
    private static void Played(Studio studio, Filmed film, Judged judged, Args args)
    {
        foreach (var note in film.Notes) judged.Unknown.Add($"how far its numbers hold: {note}");
        foreach (var name in film.Plays)
        {
            if (studio.Game.Source(name, ".vfx3d") == null) { judged.Unknown.Add($"{name}, which it plays: its file is not in the game's sources"); continue; }
            Effect effect;
            try { effect = studio.Effect(name + ".vfx3d", args); }
            catch (ArtException e) { judged.Unknown.Add($"{name}, which it plays: {e.Message.Split('\n')[0]}"); continue; }
            var made = new Judged();
            MadeOf(effect, [], made);
            foreach (var one in made.Broken) judged.Is(judged.Broken, $"{name}: {one}");
            foreach (var one in made.Unlike) judged.Is(judged.Unlike, $"{name}: {one}");
            foreach (var one in made.See) judged.See.Add($"{name}: {one}");
            effect.Retire(studio);
        }
        judged.Unknown.Add($"shapes and colours of what the game's code draws{(film.Plays.Length > 0 ? " beside them" : ", and that is all of it")}: look at the picture");
        foreach (var place in film.Rows.SelectMany(r => r.Seen).DistinctBy(s => s.Distance))
            if (!film.Films.Any(f => (f.Seen.Own ? 0f : f.Seen.Distance) == place.Distance)) judged.Unknown.Add($"how it is from {place.Name}, where its group is judged: the film has no such view");
    }

    // How strong it may be: a group of the guide says it.
    private static void Grouped(Shown effect, Judged judged)
    {
        if (effect.Style is not { } guide) judged.Unknown.Add("its shapes, colours and strength: art.cfg names no guide (`[vfx] guide = docs/effects.md`)");
        else if (effect.Rows.Length == 0)
            judged.Unknown.Add(guide.Groups.Count == 0 ? $"how strong it may be, {guide.File} has no table of groups" : $"how strong it may be, {(effect.Group.Length == 0 ? "art.cfg gives it no" : $"the guide has no group `{effect.Group}`; art.cfg: a known")} `[vfx {(effect is Filmed film ? Filmed.Prefix + film.Moment : effect.Stem)}] group`: {Look.Few([.. guide.Groups.Select(g => g.Group).Distinct()], 20)}");
    }

    // ---- the limits of its group ----

    private static void Held(Film film, Judged judged, List<(string, string)> unjudged)
    {
        var effect = film.Shown;
        foreach (var row in effect.Rows.Where(r => r.Fits(film.Seen)))
        {
            foreach (var cell in row.Unread) if (!judged.Unknown.Contains(Unread(cell))) judged.Unknown.Add(Unread(cell));
            if (film.Course.Largest <= 0f) continue;
            var open = new List<string>();
            Hold("size", row.Size, row.Size?.Unit == Unit.Picture ? film.Course.Largest * 100f : film.ByOwner ? film.Size : null,
                v => row.Size!.Unit == Unit.Picture ? FormattableString.Invariant($"{v:0.0##} % of the picture") : FormattableString.Invariant($"{v:0.0#} x its owner"), "too small", "too big");
            Hold("stands", row.Stands, film.Course.Stands, Film.Ms, "too short", "too long");
            if (!effect.Endless) Hold("gone after", row.Gone, film.Gone, Film.Ms, "too soon", "too late");
            if (!film.Seen.Own) Hold("hides its owner", row.Hides, film.ByOwner ? film.Course.Hides : null, Film.Ms, "too short", "too long");
            if (open.Count > 0) unjudged.Add((string.Join(", ", open), From(film)));

            void Hold(string what, Limit? limit, float? value, Func<float, string> text, string less, string more)
            {
                if (limit == null) { if (!row.Unread.Any(u => u.StartsWith(what.Split(' ')[0], StringComparison.Ordinal))) open.Add(what); return; }
                if (value is not { } number) { judged.Unknown.Add($"{what} {From(film)}: its limit is in owners and it has none here (owner=)"); return; }
                if (limit.Weak(number)) judged.Is(judged.Unlike, $"{less} {From(film)}: {what} {text(number)}, the least is {(limit.Above ? "above " : "")}{text(limit.Least!.Value)}", film);
                else if (limit.Strong(number)) judged.Is(judged.Unlike, $"{more} {From(film)}: {what} {text(number)}, the most is {(limit.Below ? "below " : "")}{text(limit.Most!.Value)}", film);
                else if (limit.Least == null && limit.Most == null) open.Add(what);
            }
        }
        string Unread(string cell) => $"the guide's row `{effect.Group}` can't be read at {cell}";
    }

    // ---- what it is made of ----

    private const int FewestRays = 4, MostRays = 14;    // fewer have no way round, more fill it anyhow

    // A burst of a few rays, long shapes along their way, thrown sideways round a circle at random angles: the widest empty
    // angle it has on the average, against the one of an even burst. Null: no such.
    private static (int Rays, float Likely, float Even)? Gaps(in VfxEmitter3D e)
    {
        if (!e.Has(VfxModules3D.Emission) || !e.Has(VfxModules3D.Shape) || e.ArcMode != VfxArcMode3D.Random || e.Arc < 180f) return null;
        if (e.ShapeType != VfxShapeType3D.Circle && !(e.ShapeType is VfxShapeType3D.Cone or VfxShapeType3D.ConeVolume && e.Angle >= 45f)) return null;
        if (e.RenderMode != VfxRenderMode3D.StretchedBillboard && !(e.RenderMode == VfxRenderMode3D.Billboard && e.Alignment == VfxAlignment3D.Velocity)) return null;
        if (e.RandomizeDirection >= 0.5f) return null;
        var rays = 0;
        for (var b = 0; b < e.BurstCount; b++) rays = Math.Max(rays, e.Bursts[b].CountMax);
        rays = Math.Min(rays, e.MaxParticles);
        if (rays is < FewestRays or > MostRays) return null;
        // The longest of n pieces a circle is cut into at random is 1 + 1/2 + ... + 1/n times the even one.
        var longest = 0f;
        for (var n = 1; n <= rays; n++) longest += 1f / n;
        return (rays, e.Arc / rays * longest, e.Arc / rays);
    }

    // A trail, particles left behind on a way (by the metre, or meshes that a game lets out one by one and that stay there), that makes room for what the game keeps clear and still covers it: what is
    // missing in its `renderer`. Null: it is none, or covers nothing.
    private static string? Covers(Vfx3D asset, in VfxEmitter3D e)
    {
        if (e.Yields == 0 || !e.Has(VfxModules3D.Emission) || e.SimulationSpace != VfxSpace3D.World) return null;
        if (VfxFacts.Most(asset, e.Curves[(int)VfxCurveId3D.RateOverDistance]) <= 0f && !(e.RenderMode == VfxRenderMode3D.Mesh && VfxFacts.Most(asset, e.Curves[(int)VfxCurveId3D.StartSpeed]) <= 0f)) return null;
        var words = new List<string>();
        if (e.YieldLeast > 0f) words.Add("yieldLeast 0");
        if (e.YieldAge.Y > 0f) words.Add("yieldAge 0 0");
        if (e.RenderMode == VfxRenderMode3D.Mesh && e.YieldCorners == 0) words.Add("yieldCorners #true");
        return words.Count > 0 ? string.Join("; ", words) : null;
    }

    private static void MadeOf(Effect effect, List<Film> films, Judged judged)
    {
        var (asset, setting) = (effect.Asset, effect.Setting);
        var not = new Dictionary<string, List<string>>();
        void Add(string what, string emitter) { if (!not.TryGetValue(what, out var list)) not[what] = list = []; if (!list.Contains(emitter)) list.Add(emitter); }
        var (foreign, families, glow, white) = (new Dictionary<string, List<string>>(), new List<string>(), 0f, false);
        var (strokes, specks, chance, covers) = (new List<string>(), new List<string>(), new List<string>(), new List<string>());
        // How many pixels a metre is from the nearest place.
        var nearest = setting.From.Where(s => !s.Own).MinBy(s => s.Distance * MathF.Tan(setting.FovOf(s) * MathF.PI / 360f));
        var near = nearest?.Distance ?? 0f;
        var pixels = nearest != null ? setting.Height / (2f * near * MathF.Tan(setting.FovOf(nearest) * MathF.PI / 360f)) : 0f;

        for (var i = 0; i < asset.Emitters.Length; i++)
        {
            ref readonly var e = ref asset.Emitters[i];
            var name = asset.EmitterNames[i];
            if (e.RenderMode != VfxRenderMode3D.None)
            {
                if (e.RenderMode == VfxRenderMode3D.Mesh) Add("a mesh", name);
                else if (e.Texture >= 0) Add("a texture", name);
                else if (e.Silhouette == VfxSilhouette3D.Soft) Add("a soft round and no silhouette", name);
                if (e.SoftParticles.Y > 0f) Add("a soft edge", name);
                if (e.Lit != 0) Add("light on it", name);
                if (e.Blend == VfxBlend3D.Additive) Add("light added to the picture", name);
                var sizes = VfxFacts.SizesOf(asset, e);
                var life = VfxFacts.Most(asset, e.Curves[(int)VfxCurveId3D.StartLifetime]);
                var colours = VfxFacts.ColoursOf(asset, e, trail: false);
                // A flash may go at once; what drifts or lies about shrinks, opens or thins.
                if (life is > 0.25f and < 10f && VfxFacts.Left(asset, e) is > Stroke and var left && colours[10].W > 0.3f) strokes.Add($"{name} at {left * 100f:0} %");
                if (Gaps(e) is { } gaps) chance.Add(FormattableString.Invariant($"{name}, {gaps.Rays} of them, an empty {gaps.Likely:0} degrees as a rule and {gaps.Even:0} if even"));
                if (Covers(asset, e) is { } missing) covers.Add($"{name}, `{missing}`");
                if (sizes.AcrossMost > 0f && pixels > 0f && sizes.AcrossMost * pixels < Speck) specks.Add(name);
                Colours(colours, name, e.OwnColor != 0);
            }
            if (!e.Has(VfxModules3D.Trails)) continue;
            if (e.TrailTexture >= 0) Add("a texture", name);
            else if (e.TrailFlat == 0) Add("a trail with soft sides", name);
            if (e.TrailBlend == VfxBlend3D.Additive) Add("light added to the picture", name);
            Colours(VfxFacts.ColoursOf(asset, e, trail: true), name, e.OwnColor != 0);

            void Colours(Vector4[] colours, string name, bool own)
            {
                foreach (var c in colours)
                {
                    if (c.W is > 0.02f and < 0.98f) Add("half see-through", name);
                    if (c.W < 0.02f) continue;
                    var (top, low) = (MathF.Max(c.X, MathF.Max(c.Y, c.Z)), MathF.Min(c.X, MathF.Min(c.Y, c.Z)));
                    glow = MathF.Max(glow, top);
                    white |= low >= 0.88f;
                    if (setting.Style is not { Palette.Count: > 0 } style) continue;
                    // Brighter than 1 it is the palette's colour times so much.
                    float Away(Tone tone)
                    {
                        var (value, colour) = (tone.Value, c);
                        if (top > 1f) (value, colour) = (value / MathF.Max(value.X, MathF.Max(value.Y, value.Z)), colour / top);
                        return MathF.Max(MathF.Abs(value.X - colour.X), MathF.Max(MathF.Abs(value.Y - colour.Y), MathF.Abs(value.Z - colour.Z)));
                    }
                    var tone = style.Palette.MinBy(Away)!;
                    if (Away(tone) < Same)
                    {
                        if (!style.Neutral(tone.Family) && !families.Contains(tone.Family)) families.Add(tone.Family);
                    }
                    // Grey, for the game to colour as it plays.
                    else if (own || setting.Tint == Vector4.One || top - low > 0.01f)
                    {
                        var shown = c / MathF.Max(top, 1f) * 255f;
                        var hex = $"#{(int)MathF.Round(shown.X):X2}{(int)MathF.Round(shown.Y):X2}{(int)MathF.Round(shown.Z):X2}";
                        if (!foreign.TryGetValue(name, out var list)) foreign[name] = list = [];
                        if (!list.Contains(hex)) list.Add(hex);
                    }
                }
            }
        }

        if (setting.Style is { } guide)
        {
            if (setting.Plain)
                foreach (var (what, who) in not) judged.Is(judged.Unlike, $"not a plain shape in one whole colour, {what}: {Look.Few([.. who], 4)}");
            if (foreign.Count > 0) judged.Is(judged.Unlike, $"colours the palette doesn't have: {Look.Few([.. foreign.Select(f => $"{f.Key} {string.Join(' ', f.Value.Take(2))}{(f.Value.Count > 2 ? $" and {f.Value.Count - 2} between" : "")}")], 4)}");
            if (families.Count > 2) judged.Is(judged.Unlike, $"{families.Count} families of colour, {string.Join(", ", families)}: one and an accent are the most");
            if (guide.Palette.Count == 0) judged.Unknown.Add($"its colours, {guide.File} has no table of them (| Colour | value | Family | Kept for |)");
        }

        if (strokes.Count > 0) judged.See.Add($"gone at a stroke instead of shrinking: {Look.Few([.. strokes], 3)} of its size");
        if (chance.Count > 0) judged.See.Add($"rays thrown at angles left to chance, they clump: {Look.Few([.. chance], 3)}; `arcMode burstSpread` in its `shape`, with some `arcJitter`");
        if (covers.Count > 0) judged.See.Add($"a trail that yields and still covers what it follows, seen along its way: {Look.Few([.. covers], 3)} in its `renderer`");
        // Meshes born near the eye: what holds a billboard to half the picture leaves them alone.
        if (films.Where(f => f.Course.Largest >= Fills).MaxBy(f => f.Course.Largest) is { } full
            && Enumerable.Range(0, asset.Emitters.Length).Where(i => asset.Emitters[i].RenderMode == VfxRenderMode3D.Mesh && asset.Emitters[i].MaxMeshSize <= 0f).Select(i => asset.EmitterNames[i]).ToArray() is { Length: > 0 } meshes)
            judged.See.Add($"{full.Course.Largest * 100f:0} % of the picture {From(full)}, with meshes of any size on it: {Look.Few(meshes, 3)}; `maxMeshSize 0.2` in its `renderer` holds each to a fifth of the picture's height");
        if (specks.Count > 0) judged.See.Add($"under {Speck:0} pixels from {near:0.#} m: {Look.Few([.. specks], 3)}");
        if (glow > Bright) judged.See.Add(FormattableString.Invariant($"it glows, colours up to {glow:0.#} times white"));
        if (!white && films.Select(f => f.Course.White).DefaultIfEmpty(0f).Max() is >= Burnt and var burnt) judged.See.Add($"{burnt * 100f:0} % of it is burnt out to white, and no colour in it is white");
    }
}
