//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The film's facts.json (MomentFilm.cs): each moment's particles and what its pictures say, view by view,
//  and what every effect of the game is made of, emitter by emitter.
//

using System.Globalization;
using System.Text.Json;

namespace NoZ.Diagnostics;

internal static class MomentFacts
{
    public static void Write(string path, MomentRun run, string? place)
    {
        using var file = File.Create(path);
        using var json = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("place", place);
        json.WriteStartObject("moments");
        foreach (var r in run.Results) Moment(json, r);
        json.WriteEndObject();
        json.WriteStartArray("notes");
        foreach (var note in run.Notes) json.WriteStringValue(note);
        json.WriteEndArray();
        json.WriteStartObject("effects");
        foreach (var effect in Asset.GetAllOfType(Vfx3D.Type).OfType<Vfx3D>().OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            json.WriteStartArray(effect.Name);
            for (var i = 0; i < effect.Emitters.Length; i++) Emitter(json, effect, i);
            json.WriteEndArray();
        }
        json.WriteEndObject();
        json.WriteEndObject();
    }

    private static void Number(this Utf8JsonWriter json, string name, float value, int places = 3) => json.WriteNumber(name, Math.Round(value, places));

    private static void Moment(Utf8JsonWriter json, MomentRun.Result r)
    {
        json.WriteStartObject(r.Moment.Name);
        json.WriteBoolean("came", r.Cued);
        json.WriteNumber("peak", r.Peak);
        json.Number("peak_at", r.PeakAt);
        json.WriteNumber("trails", r.Trails);
        json.Number("gone", r.Gone);
        json.WriteBoolean("loops", r.Loops);
        json.WriteNumber("dropped", r.Dropped);
        json.WriteStartObject("effects");
        foreach (var (name, seen) in r.Effects)
        {
            json.WriteStartObject(name);
            json.WriteNumber("plays", seen.Plays);
            json.WriteNumber("peak", seen.Peak);
            json.Number("first", seen.First);
            json.Number("last", seen.Last);
            json.WriteEndObject();
        }
        json.WriteEndObject();
        if (r.Moment.Motion) json.WriteBoolean("motion", true);
        if (r.Sound is var (first, seconds))
        {
            json.WriteStartObject("sound");
            json.WriteString("file", r.Moment.Name + ".wav");
            json.Number("first", first, 4);
            json.Number("seconds", seconds, 4);
            json.WriteEndObject();
        }
        json.WriteStartArray("takes");
        foreach (var take in r.Take?.Written ?? [])
        {
            json.WriteStartObject();
            json.WriteString("mesh", take.Mesh);
            json.WriteString("file", take.File);
            json.Number("from", take.From);
            json.Number("seconds", take.Seconds);
            json.WriteString("note", take.Note);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartObject("views");
        foreach (var view in r.Moment.Views) View(json, r, view.Name);
        json.WriteEndObject();
        json.WriteEndObject();
    }

    private static void View(Utf8JsonWriter json, MomentRun.Result r, string view)
    {
        var c = MomentPictures.Over(r.Of(view), MomentFilm.Step);
        json.WriteStartObject(view);
        json.Number("largest", c.Largest, 6);
        json.Number("largest_at", c.LargestAt);
        json.Number("stands", c.Stands);
        json.Number("sum", c.Sum, 6);
        json.Number("seen_until", c.SeenUntil);
        if (r.Moment.Owner != null)
        {
            json.Number("owner", c.Owner, 6);
            json.Number("times_owner", c.TimesOwner);
            json.Number("hides", c.Hides);
        }
        json.Number("white", c.White);
        json.Number("middle", c.Middle);
        json.Number("before", r.Before.GetValueOrDefault(view), 6);
        // Every step that was measured, a picture kept of it or not: seconds, seen, and what it covers of its owner.
        json.WritePropertyName("course");
        json.WriteRawValue("[" + string.Join(", ", r.Of(view).Select(t => string.Create(CultureInfo.InvariantCulture, $"[{t.At:0.####}, {t.Numbers.Seen:0.######}, {t.Numbers.Covers:0.###}]"))) + "]");
        json.WriteStartArray("pictures");
        lock (r.Shots)
            foreach (var s in r.Shots.Where(s => s.View == view && s.File != null).OrderBy(s => s.At))
            {
                json.WriteStartObject();
                json.Number("at", s.At, 4);
                json.WriteString("file", s.File);
                json.Number("seen", s.Numbers.Seen, 6);
                if (r.Moment.Owner != null)
                {
                    json.Number("owner", s.Numbers.Owner, 6);
                    json.Number("covers", s.Numbers.Covers);
                }
                json.Number("white", s.Numbers.White);
                json.Number("middle", s.Numbers.Middle);
                json.WriteStartArray("box");
                foreach (var v in (ReadOnlySpan<int>)[s.Numbers.Box.X, s.Numbers.Box.Y, s.Numbers.Box.Width, s.Numbers.Box.Height]) json.WriteNumberValue(v);
                json.WriteEndArray();
                json.WriteEndObject();
            }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    // ---- what an effect is made of ----

    private static void Emitter(Utf8JsonWriter json, Vfx3D effect, int index)
    {
        ref readonly var e = ref effect.Emitters[index];
        static string? Named(string[] names, int i) => i >= 0 ? names[i] : null;
        json.WriteStartObject();
        json.WriteString("name", effect.EmitterNames[index]);
        json.WriteString("mode", e.RenderMode.ToString());
        json.WriteString("silhouette", e.Silhouette.ToString());
        json.WriteString("mesh", e.RenderMode == VfxRenderMode3D.Mesh ? Named(effect.Meshes, e.Mesh) : null);
        json.WriteString("texture", Named(effect.Textures, e.Texture));
        json.WriteString("blend", e.Blend.ToString());
        json.WriteBoolean("lit", e.Lit != 0);
        json.WriteBoolean("loops", e.Looping != 0);
        json.WriteBoolean("soft", e.SoftParticles.Y > 0f);
        json.WriteBoolean("camera_fade", e.CameraFade.Y > 0f);
        json.Number("life", VfxFacts.Most(effect, e.Curves[(int)VfxCurveId3D.StartLifetime]));
        Sizes(json, effect, e);
        var bursts = 0;
        for (var b = 0; b < e.BurstCount; b++) bursts += e.Bursts[b].CountMax * Math.Max(1, e.Bursts[b].Cycles);
        json.WriteNumber("burst", bursts);
        json.WriteNumber("most", e.MaxParticles);
        json.Number("opens", VfxFacts.Opens(effect, e));
        json.WriteStartArray("colours");
        if (e.RenderMode != VfxRenderMode3D.None) Colours(json, effect, e, trail: false);
        json.WriteEndArray();
        if (e.Has(VfxModules3D.Trails))
        {
            json.WriteStartObject("trail");
            json.WriteBoolean("flat", e.TrailFlat != 0);
            json.WriteString("texture", Named(effect.Textures, e.TrailTexture));
            json.WriteString("blend", e.TrailBlend.ToString());
            json.WriteStartArray("colours");
            Colours(json, effect, e, trail: true);
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndObject();
    }

    private static void Sizes(Utf8JsonWriter json, Vfx3D effect, in VfxEmitter3D e)
    {
        var s = VfxFacts.SizesOf(effect, e);
        json.WriteStartArray("size");
        foreach (var v in (ReadOnlySpan<float>)[s.AcrossLeast, s.AcrossMost, s.AlongLeast, s.AlongMost, s.Born, s.Dies]) json.WriteNumberValue(Math.Round(v, 4));
        json.WriteEndArray();
    }

    private static void Colours(Utf8JsonWriter json, Vfx3D effect, in VfxEmitter3D e, bool trail)
    {
        foreach (var c in VfxFacts.ColoursOf(effect, e, trail))
        {
            json.WriteStartArray();
            foreach (var v in (ReadOnlySpan<float>)[c.X, c.Y, c.Z, c.W]) json.WriteNumberValue(Math.Round(v, 3));
            json.WriteEndArray();
        }
    }
}
